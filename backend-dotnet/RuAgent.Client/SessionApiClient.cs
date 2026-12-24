using System.Text.Json;

namespace RuAgent.Client;

public sealed partial class SessionApiClient
{
    private readonly HttpClient _httpClient;
    private readonly PublicHostSession _session;
    private readonly string? _clientSource;

    public SessionApiClient(PublicHostSession session, HttpClient? httpClient = null, string? clientSource = null)
    {
        if (clientSource is not (null or "gui" or "cli"))
            throw new ArgumentException("Unknown session client source.", nameof(clientSource));
        _clientSource = clientSource;
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _httpClient = httpClient ?? new HttpClient();
        // The bearer is attached per request; a default header on a shared client
        // would leak one session's token onto another's calls.
    }

    public async Task<string> CreateAsync(CancellationToken cancellationToken = default)
    {
        var url = new Uri(_session.BaseUri, "sessions/new");
        using var request = new HttpRequestMessage(HttpMethod.Post, url);
        PublicHostHttp.Authorize(request, _session);
        if (_clientSource is not null) request.Headers.Add("X-Ru-Client-Source", _clientSource);
        using var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);

        PublicHostHttp.ThrowIfUnauthorized(response);

        if (!response.IsSuccessStatusCode)
            throw PublicHostHttp.StatusFailure(response, "session_create_failed");

        var content = await BoundedHttpResponseReader.ReadAsync(response.Content, cancellationToken).ConfigureAwait(false);
        return ParseSessionId(content);
    }

    public static string ParseSessionId(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            throw new AgentApiException("invalid_response", "Empty response");
        JsonDocument doc;
        try { doc = JsonDocument.Parse(json); }
        catch (JsonException ex) { throw new AgentApiException("invalid_response", ex.Message); }
        using (doc)
        {

        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
            throw new AgentApiException("invalid_response", "Root must be object");

        // Strict: allow only status, session_id, session (and maybe id?) but reject unknown
        var allowed = new HashSet<string>(["status", "session_id", "session", "id", "message"], StringComparer.Ordinal);
        foreach (var prop in root.EnumerateObject())
        {
            if (!allowed.Contains(prop.Name))
                throw new AgentApiException("unknown_field", $"Unexpected field {prop.Name}");
        }

        if (!root.TryGetProperty("status", out var statusProp) || statusProp.ValueKind != JsonValueKind.String)
            throw new AgentApiException("invalid_response", "Missing status");
        var status = statusProp.GetString();
        if (!string.Equals(status, "ok", StringComparison.Ordinal))
            throw new AgentApiException("invalid_response", $"Status must be ok, got {status}");

        string? sessionId = null;
        if (root.TryGetProperty("session_id", out var sidProp) && sidProp.ValueKind == JsonValueKind.String)
            sessionId = sidProp.GetString();
        else if (root.TryGetProperty("session", out var sessProp) && sessProp.ValueKind == JsonValueKind.Object && sessProp.TryGetProperty("id", out var innerId) && innerId.ValueKind == JsonValueKind.String)
            sessionId = innerId.GetString();
        else if (root.TryGetProperty("id", out var idProp) && idProp.ValueKind == JsonValueKind.String)
            sessionId = idProp.GetString();

        if (string.IsNullOrWhiteSpace(sessionId))
            throw new AgentApiException("invalid_session_id", "Missing session_id");

        // Bounded validation: 1..64 chars, pattern a-zA-Z0-9_-
        if (sessionId.Length > 64 || sessionId.Length < 1)
            throw new AgentApiException("invalid_session_id", "Length invalid");
        foreach (var c in sessionId)
        {
            if (!((c is >= 'a' and <= 'z')
                || (c is >= 'A' and <= 'Z')
                || (c is >= '0' and <= '9')
                || c is '_' or '-'))
                throw new AgentApiException("invalid_session_id", $"Invalid char {c}");
        }

        return sessionId;
        }
    }

    public async Task<JsonElement> ForkAsync(string sessionId, int keepMessages, string historyRevision, CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(_session.BaseUri, $"sessions/{Uri.EscapeDataString(sessionId)}/fork"));
        PublicHostHttp.Authorize(request, _session);
        request.Content = new StringContent(JsonSerializer.Serialize(new { keep_messages = keepMessages, history_revision = historyRevision }),
            System.Text.Encoding.UTF8, "application/json");
        using var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        PublicHostHttp.ThrowIfUnauthorized(response);
        var content = await BoundedHttpResponseReader.ReadAsync(response.Content, cancellationToken).ConfigureAwait(false);
        using var doc = JsonDocument.Parse(content);
        var root = doc.RootElement.Clone();
        EnsureOkEnvelope(root, "session_fork_failed");
        if (!response.IsSuccessStatusCode) throw new AgentApiException("session_fork_failed", $"HTTP {(int)response.StatusCode}");
        return root;
    }

    public async Task<JsonElement> ListAsync(CancellationToken cancellationToken = default)
    {
        var url = new Uri(_session.BaseUri, "sessions");
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        PublicHostHttp.Authorize(request, _session);
        using var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);

        PublicHostHttp.ThrowIfUnauthorized(response);

        if (!response.IsSuccessStatusCode)
            throw PublicHostHttp.StatusFailure(response, "session_list_failed");

        var content = await BoundedHttpResponseReader.ReadAsync(response.Content, cancellationToken).ConfigureAwait(false);
        using var doc = JsonDocument.Parse(content);
        var listRoot = doc.RootElement.Clone();
        EnsureOkEnvelope(listRoot, "session_list_failed");
        return listRoot;
    }

    public Task<JsonElement> RewindAsync(string sessionId, int toMessageIndex, CancellationToken cancellationToken = default) =>
        RewindAsync(sessionId, toMessageIndex, restoreFiles: false, cancellationToken);

    /// <summary>
    /// Rewinds the chat to a message; with <paramref name="restoreFiles"/> the files the rewound
    /// runs changed go back too and the result carries a <c>files</c> report (ADR 0059).
    /// </summary>
    public async Task<JsonElement> RewindAsync(string sessionId, int toMessageIndex, bool restoreFiles, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);
        var url = new Uri(_session.BaseUri, $"sessions/{Uri.EscapeDataString(sessionId)}/rewind");
        var payload = restoreFiles
            ? JsonSerializer.Serialize(new { to_message_index = toMessageIndex, restore_files = true })
            : JsonSerializer.Serialize(new { to_message_index = toMessageIndex });
        using var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(payload, System.Text.Encoding.UTF8, "application/json")
        };
        PublicHostHttp.Authorize(request, _session);
        using var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);

        PublicHostHttp.ThrowIfUnauthorized(response);

        if (!response.IsSuccessStatusCode)
            throw PublicHostHttp.StatusFailure(response, "session_rewind_failed");

        var content = await BoundedHttpResponseReader.ReadAsync(response.Content, cancellationToken).ConfigureAwait(false);
        using var doc = JsonDocument.Parse(content);
        var rewindRoot = doc.RootElement.Clone();
        EnsureOkEnvelope(rewindRoot, "session_rewind_failed");
        return rewindRoot;
    }

    public async Task<JsonElement> GetSessionAsync(string sessionId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);
        var url = new Uri(_session.BaseUri, $"sessions/{Uri.EscapeDataString(sessionId)}/activate");
        using var request = new HttpRequestMessage(HttpMethod.Post, url);
        PublicHostHttp.Authorize(request, _session);
        using var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);

        PublicHostHttp.ThrowIfUnauthorized(response);

        if (!response.IsSuccessStatusCode)
            throw PublicHostHttp.StatusFailure(response, "session_get_failed");

        var content = await BoundedHttpResponseReader.ReadAsync(response.Content, cancellationToken).ConfigureAwait(false);
        using var doc = JsonDocument.Parse(content);
        var root = doc.RootElement.Clone();
        EnsureOkEnvelope(root, "session_get_failed");
        return root;
    }

    /// <summary>
    /// Deletes one session (<c>DELETE /sessions/{id}</c>). A partial cleanup arrives as an
    /// HTTP 200 envelope with <c>status:"error"</c> after the session file is already gone,
    /// so the envelope is checked instead of the status code: the backend message reaches
    /// the caller bounded rather than the deletion reading as success.
    /// </summary>
    public async Task<JsonElement> DeleteAsync(string sessionId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);
        var url = new Uri(_session.BaseUri, $"sessions/{Uri.EscapeDataString(sessionId)}");
        using var request = new HttpRequestMessage(HttpMethod.Delete, url);
        PublicHostHttp.Authorize(request, _session);
        using var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);

        PublicHostHttp.ThrowIfUnauthorized(response);

        if (!response.IsSuccessStatusCode)
            throw PublicHostHttp.StatusFailure(response, "session_delete_failed");

        var content = await BoundedHttpResponseReader.ReadAsync(response.Content, cancellationToken).ConfigureAwait(false);
        using var doc = JsonDocument.Parse(content);
        var root = doc.RootElement.Clone();
        EnsureOkEnvelope(root, "session_delete_failed");
        return root;
    }

    /// <summary>
    /// Removes a session only if it still has no messages (<c>DELETE /sessions/{id}?if_empty=true</c>).
    /// The Host returns <c>status:"ok"</c> both when it deleted an empty row and when it
    /// preserved a populated session, so this reports request acceptance, not deletion.
    /// </summary>
    public async Task<bool> CleanupEmptySessionAsync(string sessionId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);
        var url = new Uri(_session.BaseUri, $"sessions/{Uri.EscapeDataString(sessionId)}?if_empty=true");
        using var request = new HttpRequestMessage(HttpMethod.Delete, url);
        PublicHostHttp.Authorize(request, _session);
        if (_clientSource is not null) request.Headers.Add("X-Ru-Client-Source", _clientSource);
        using var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);

        PublicHostHttp.ThrowIfUnauthorized(response);
        if (!response.IsSuccessStatusCode) return false;

        var content = await BoundedHttpResponseReader.ReadAsync(response.Content, cancellationToken).ConfigureAwait(false);
        try
        {
            using var doc = JsonDocument.Parse(content);
            return doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("status", out var status)
                && status.ValueKind == JsonValueKind.String
                && string.Equals(status.GetString(), "ok", StringComparison.Ordinal);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static void EnsureOkEnvelope(JsonElement root, string operation)
    {
        if (root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty("status", out var statusProp)
            || statusProp.ValueKind != JsonValueKind.String
            || !string.Equals(statusProp.GetString(), "ok", StringComparison.Ordinal))
        {
            string? message = null;
            string? code = null;
            if (root.ValueKind == JsonValueKind.Object)
            {
                if (root.TryGetProperty("message", out var msg) && msg.ValueKind == JsonValueKind.String)
                    message = msg.GetString();
                if (root.TryGetProperty("error_code", out var ec) && ec.ValueKind == JsonValueKind.String)
                    code = ec.GetString();
                if (code is null && root.TryGetProperty("code", out var historyCode) && historyCode.ValueKind == JsonValueKind.String)
                    code = historyCode.GetString();
            }

            throw new AgentApiException(
                code ?? operation,
                message ?? $"Session operation rejected (status missing or not ok).");
        }
    }
}
