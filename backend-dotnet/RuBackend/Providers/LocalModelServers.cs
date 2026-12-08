using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace RuBackend.Providers;

/// <summary>One model a local server offers. A null window means the server did not report the one in effect.</summary>
public sealed record LocalModel(string Id, int? ContextWindow);

/// <summary>A local model server that answered on its default loopback address.</summary>
public sealed record LocalModelServer(
    string Kind, string Name, string BaseUrl, IReadOnlyList<LocalModel> Models, int SkippedWithoutTools);

/// <summary>
/// Looks for Ollama and LM Studio on this machine (ADR 0063). It only reads: it probes two
/// fixed loopback addresses, takes no address from a client, loads no model and changes no
/// setting. What it finds is added, if the user chooses, as an ordinary named custom provider.
/// </summary>
/// <remarks>
/// A model's context window is reported only when it is the one in effect (a loaded
/// instance, or Ollama's configured <c>num_ctx</c>). The model's published maximum is never
/// used: both servers run far below it by default and truncate without an error.
/// </remarks>
public sealed class LocalModelServers(HttpClient http)
{
    internal static readonly Uri OllamaRoot = new("http://127.0.0.1:11434/");
    internal static readonly Uri LmStudioRoot = new("http://127.0.0.1:1234/");

    private const int MaximumModels = 50;
    private const int MaximumResponseBytes = 4 * 1024 * 1024;
    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(5);

    public async Task<IReadOnlyList<LocalModelServer>> DetectAsync(CancellationToken ct)
    {
        var found = await Task.WhenAll(ProbeAsync(OllamaAsync, ct), ProbeAsync(LmStudioAsync, ct)).ConfigureAwait(false);
        return found.OfType<LocalModelServer>().ToArray();
    }

    private static async Task<LocalModelServer?> ProbeAsync(
        Func<CancellationToken, Task<LocalModelServer?>> probe, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(ProbeTimeout);
        try
        {
            return await probe(timeout.Token).ConfigureAwait(false);
        }
        catch (Exception error) when (!ct.IsCancellationRequested
            && error is HttpRequestException or IOException or JsonException or InvalidOperationException
                or OperationCanceledException)
        {
            // No server, or something else on the port: the ordinary case, not a failure.
            return null;
        }
    }

    private async Task<LocalModelServer?> OllamaAsync(CancellationToken ct)
    {
        if (await ReadAsync(new Uri(OllamaRoot, "api/tags"), null, ct).ConfigureAwait(false) is not { } tags
            || tags["models"] is not JsonArray listed) return null;
        var served = await ServedIdsAsync(OllamaRoot, ct).ConfigureAwait(false);
        var loaded = await ReadAsync(new Uri(OllamaRoot, "api/ps"), null, ct).ConfigureAwait(false);
        var models = new List<LocalModel>();
        var skipped = 0;
        foreach (var entry in listed.OfType<JsonObject>().Take(MaximumModels))
        {
            // A remote_host entry runs on Ollama's cloud, not on this machine.
            if (ModelId(entry["name"]) is not { } id || entry["remote_host"] is not null
                || served?.Contains(id) == false) continue;
            var show = await ReadAsync(new Uri(OllamaRoot, "api/show"), new JsonObject { ["model"] = id }, ct)
                .ConfigureAwait(false);
            if (show?["capabilities"] is JsonArray capabilities)
            {
                var names = capabilities.Select(Text).ToHashSet(StringComparer.Ordinal);
                if (names.Contains("embedding")) continue;
                if (!names.Contains("tools"))
                {
                    skipped++;
                    continue;
                }
            }

            var running = (loaded?["models"] as JsonArray)?.OfType<JsonObject>()
                .FirstOrDefault(model => Text(model["name"]) == id);
            models.Add(new(id, Window(running?["context_length"]) ?? ConfiguredWindow(Text(show?["parameters"]))));
        }

        return new("ollama", "Ollama", new Uri(OllamaRoot, "v1").AbsoluteUri, models, skipped);
    }

    private async Task<LocalModelServer?> LmStudioAsync(CancellationToken ct)
    {
        if (await ReadAsync(new Uri(LmStudioRoot, "api/v1/models"), null, ct).ConfigureAwait(false) is not { } list
            || list["models"] is not JsonArray listed) return null;
        var served = await ServedIdsAsync(LmStudioRoot, ct).ConfigureAwait(false);
        var models = new List<LocalModel>();
        var skipped = 0;
        foreach (var entry in listed.OfType<JsonObject>().Take(MaximumModels))
        {
            if (Text(entry["type"]) != "llm" || ModelId(entry["key"]) is not { } id
                || served?.Contains(id) == false) continue;
            if (entry["capabilities"]?["trained_for_tool_use"] is JsonValue flag
                && flag.TryGetValue<bool>(out var tools) && !tools)
            {
                skipped++;
                continue;
            }

            var windows = (entry["loaded_instances"] as JsonArray)?.OfType<JsonObject>()
                .Select(instance => Window(instance["config"]?["context_length"]))
                .OfType<int>().ToArray();
            models.Add(new(id, windows is { Length: > 0 } ? windows.Min() : null));
        }

        return new("lmstudio", "LM Studio", new Uri(LmStudioRoot, "v1").AbsoluteUri, models, skipped);
    }

    /// <summary>The ids the OpenAI-compatible route serves, or null when it does not say.</summary>
    private async Task<HashSet<string>?> ServedIdsAsync(Uri root, CancellationToken ct) =>
        (await ReadAsync(new Uri(root, "v1/models"), null, ct).ConfigureAwait(false))?["data"] is JsonArray data
            ? data.OfType<JsonObject>().Select(entry => Text(entry["id"])).OfType<string>().ToHashSet(StringComparer.Ordinal)
            : null;

    private async Task<JsonObject?> ReadAsync(Uri uri, JsonObject? body, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(body is null ? HttpMethod.Get : HttpMethod.Post, uri);
        if (body is not null)
            request.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct)
            .ConfigureAwait(false);
        if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength > MaximumResponseBytes) return null;
        await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var buffer = new MemoryStream();
        var chunk = new byte[16 * 1024];
        int read;
        while ((read = await stream.ReadAsync(chunk, ct).ConfigureAwait(false)) > 0)
        {
            if (buffer.Length + read > MaximumResponseBytes) return null;
            buffer.Write(chunk, 0, read);
        }

        return JsonNode.Parse(buffer.ToArray(), documentOptions: new JsonDocumentOptions { MaxDepth = 32 }) as JsonObject;
    }

    /// <summary><c>num_ctx</c> from Ollama's configured parameters, one <c>name value</c> per line.</summary>
    private static int? ConfiguredWindow(string? parameters)
    {
        foreach (var line in (parameters ?? string.Empty).Split('\n'))
        {
            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (parts is ["num_ctx", var value] && int.TryParse(value, out var tokens) && IsWindow(tokens))
                return tokens;
        }

        return null;
    }

    private static int? Window(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<int>(out var tokens) && IsWindow(tokens) ? tokens : null;

    private static bool IsWindow(int tokens) =>
        tokens is >= CustomProviders.MinimumContextWindow and <= CustomProviders.MaximumContextWindow;

    private static string? ModelId(JsonNode? node) =>
        Text(node) is { Length: > 0 and <= 256 } id && !id.Any(char.IsControl) ? id : null;

    private static string? Text(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
}
