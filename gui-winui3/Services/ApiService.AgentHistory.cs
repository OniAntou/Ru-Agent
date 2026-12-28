using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using RuAgent.Client;
using RuAgent.Protocol.Harness;
using RuApp.Models;

namespace RuApp.Services
{
    /// <summary>
    /// Replays durable run activity for transcript rebuilds. Session messages persist
    /// role/content plus source_run_id, while activity rows are transient — so a reloaded session
    /// would otherwise lose every tool row. These reads are best-effort: any failure
    /// keeps the text-only transcript instead of a partial feed.
    /// </summary>
    public partial class ApiService
    {
        /// <summary>
        /// A session run in transcript order, oldest-first.
        /// </summary>
        /// <param name="RunId">The run's id.</param>
        /// <param name="IsTerminal">Whether the run has ended.</param>
        /// <param name="Status">The wire status, verbatim: succeeded, failed, interrupted, cancelled, running.</param>
        /// <param name="CreatedAt">When the run started, or null when the host did not say.</param>
        /// <param name="TerminalAt">When the run ended, or null while it is still live.</param>
        /// <remarks>
        /// Status and the two timestamps are already on the wire - the report read them
        /// away and then had to describe a run that failed as "no provider report",
        /// which is true of every run that failed and says nothing about which.
        /// </remarks>
        public sealed record SessionRunRef(
            string RunId,
            bool IsTerminal,
            string Status,
            DateTimeOffset? CreatedAt,
            DateTimeOffset? TerminalAt,
            string? ProviderModel = null,
            string? ModelFallbackSourceCode = null,
            string? ProviderBackend = null,
            long LastSequence = 0);

        /// <summary>
        /// The stored permission preset for one session, with its monotonic
        /// version. A session with no stored selection answers null: no caller
        /// may treat the absence as any preset, because that would silently
        /// re-grade a session the user never opened under this preset.
        /// </summary>
        public sealed record SessionPresetRead(string Preset, long Version);

        /// <summary>
        /// Reads the stored session preset before a session switch takes effect.
        /// Best-effort like the other session reads: unknown means the session
        /// keeps the preset the user already chose, never a surprise swap.
        /// </summary>
        public async Task<SessionPresetRead?> GetSessionPresetAsync(string sessionId, CancellationToken cancellationToken)
        {
            try
            {
                using var response = await _httpClient.GetAsync(
                    $"{_baseUrl}/agent/v1/sessions/{Uri.EscapeDataString(sessionId)}/preset", cancellationToken);
                if (!response.IsSuccessStatusCode)
                {
                    return null;
                }

                using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
                using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
                if (!document.RootElement.TryGetProperty("preset", out var presetElement)
                    || presetElement.ValueKind != JsonValueKind.String
                    || document.RootElement.TryGetProperty("version", out var versionElement) == false
                    || versionElement.ValueKind != JsonValueKind.Number
                    || !versionElement.TryGetInt64(out var version))
                {
                    return null;
                }

                var preset = presetElement.GetString();
                if (preset is not ("plan" or "standard" or "full_access"))
                {
                    return null;
                }

                return new SessionPresetRead(preset, version);
            }
            catch (Exception ex)
            {
                LogApiError("GetSessionPresetAsync", ex);
            }

            return null;
        }

        public async Task<IReadOnlyList<SessionRunRef>?> ListSessionRunIdsAsync(string sessionId, CancellationToken cancellationToken)
        {
            try
            {
                using var response = await _httpClient.GetAsync(
                    $"{_baseUrl}/agent/v1/sessions/{Uri.EscapeDataString(sessionId)}/runs?limit=100", cancellationToken);
                if (!response.IsSuccessStatusCode)
                {
                    return null;
                }

                using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
                using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
                if (!document.RootElement.TryGetProperty("items", out var items)
                    || items.ValueKind != JsonValueKind.Array)
                {
                    return null;
                }

                var runs = new List<SessionRunRef>();
                foreach (var item in items.EnumerateArray())
                {
                    if (item.TryGetProperty("run_id", out var runId)
                        && runId.ValueKind == JsonValueKind.String
                        && !string.IsNullOrWhiteSpace(runId.GetString()))
                    {
                        string status = item.TryGetProperty("status", out var statusElement)
                            && statusElement.ValueKind == JsonValueKind.String
                            ? statusElement.GetString() ?? string.Empty
                            : string.Empty;
                        runs.Add(new SessionRunRef(
                            runId.GetString()!,
                            IsRunTerminal(status),
                            status,
                            ReadTimestamp(item, "created_at"),
                            ReadTimestamp(item, "terminal_at"),
                            ReadString(item, "provider_model"),
                            // A run the Host created as a model fallback (ADR 0066).
                            item.TryGetProperty("model_fallback", out var fallback)
                                && fallback.ValueKind == JsonValueKind.Object
                                ? ReadString(fallback, "source_code")
                                : null,
                            ReadString(item, "provider_backend"),
                            ReadLong(item, "last_sequence")));
                    }
                }

                // Newest-first on the wire; the transcript aligns oldest-first.
                runs.Reverse();
                return runs;
            }
            catch (Exception ex)
            {
                LogApiError("ListSessionRunIdsAsync", ex);
            }

            return null;
        }

        /// <summary>
        /// One durable run state, or null when it cannot be read. Used by the session
        /// open to adopt a run that outlived the host: any failure returns null so the
        /// session still opens, just without a run in hand.
        /// </summary>
        public async Task<AgentRunModel?> GetRunAsync(string runId, CancellationToken cancellationToken)
        {
            try
            {
                using var response = await _httpClient.GetAsync(
                    $"{_baseUrl}/agent/v1/runs/{Uri.EscapeDataString(runId)}", cancellationToken);
                if (!response.IsSuccessStatusCode)
                {
                    return null;
                }

                using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
                var payload = await JsonSerializer.DeserializeAsync<GetAgentRunResponse>(
                    stream,
                    cancellationToken: cancellationToken);
                return payload is null ? null : AgentRunModel.FromGetResponse(payload);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                LogApiError("GetRunAsync", ex);
            }

            return null;
        }

        /// <summary>A nonblank string property, or null.</summary>
        private static string? ReadString(JsonElement item, string name) =>
            item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
                && !string.IsNullOrWhiteSpace(value.GetString())
                ? value.GetString()
                : null;

        /// <summary>
        /// Reads one ISO-8601 timestamp off a wire object, or null when the field is
        /// absent, null, or not a timestamp. A malformed value is a missing value: a
        /// run with an unreadable start time still has a real duration to report.
        /// </summary>
        private static DateTimeOffset? ReadTimestamp(JsonElement item, string name) =>
            item.TryGetProperty(name, out var value)
            && value.ValueKind == JsonValueKind.String
            && DateTimeOffset.TryParse(
                value.GetString(),
                System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AssumeUniversal
                    | System.Globalization.DateTimeStyles.AdjustToUniversal,
                out var parsed)
                ? parsed
                : null;

        /// <summary>A positive integer field off the wire, or zero when absent or malformed.</summary>
        private static long ReadLong(JsonElement item, string name) =>
            item.TryGetProperty(name, out var value)
            && value.ValueKind == JsonValueKind.Number
            && value.TryGetInt64(out var parsed)
            && parsed > 0
                ? parsed
                : 0;

        /// <summary>
        /// The newest step usage report for a session. The run list is normalized
        /// oldest-first, so the walk starts at the newest run that reported.
        /// This restores the context meter's system-plus-tools row on open,
        /// rather than measuring cumulative billing. Best-effort:
        /// any failure returns null and the meter falls back to its estimate.
        /// </summary>
        public async Task<AgentModelUsage?> GetLatestSessionUsageAsync(string sessionId, CancellationToken cancellationToken)
        {
            try
            {
                var runs = await ListSessionRunIdsAsync(sessionId, cancellationToken);
                return runs is null ? null : await GetLatestSessionUsageAsync(runs, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
            }
            catch (Exception ex)
            {
                LogApiError("GetLatestSessionUsageAsync", ex);
            }

            return null;
        }

        /// <summary>
        /// The newest step usage report for a session whose run list the caller already
        /// read (the session-open replay uses the same list for replay, usage and adoption).
        /// Walking newest-first avoids repeating the session runs read on every open.
        /// </summary>
        public async Task<AgentModelUsage?> GetLatestSessionUsageAsync(
            IReadOnlyList<SessionRunRef> runs, CancellationToken cancellationToken)
        {
            try
            {
                for (int index = runs.Count - 1; index >= 0; index--)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var usage = await GetLatestRunUsageAsync(runs[index], cancellationToken).ConfigureAwait(false);
                    if (usage is not null)
                    {
                        return usage.ContextTokens is null ? usage
                            : usage with { ContextSnapshotRun = await GetRunAsync(runs[index].RunId, cancellationToken).ConfigureAwait(false) };
                    }
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
            }
            catch (Exception ex)
            {
                LogApiError("GetLatestSessionUsageAsync", ex);
            }

            return null;
        }

        /// <summary>
        /// The newest runs of a session with the usage each one reported, oldest
        /// first, so the panel can sum their totals.
        ///
        /// Bounded on purpose: each run reads its events and distinct step-usage
        /// payloads, so the walk covers a tail of the session rather than all of it.
        /// A run that cannot be read contributes no report instead of taking the
        /// panel down, and a transport failure returns null so the panel can say
        /// it could not read rather than claim there was nothing to read.
        /// </summary>
        public async Task<IReadOnlyList<SessionUsageRow>?> ListSessionUsageAsync(
            string sessionId,
            CancellationToken cancellationToken)
        {
            try
            {
                var runs = await ListSessionRunIdsAsync(sessionId, cancellationToken);
                if (runs is null)
                {
                    return null;
                }

                int firstIndex = Math.Max(0, runs.Count - SessionUsagePolicy.MaxReportedRuns);
                var rows = new List<SessionUsageRow>(runs.Count - firstIndex);
                for (int index = firstIndex; index < runs.Count; index++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var run = runs[index];

                    // Completed steps of live runs already have durable usage too.
                    AgentModelUsage? usage = null;
                    AgentModelUsage? advisorUsage = null;
                    if (run.IsTerminal || run.Status is not ("created" or "waiting_workspace_trust"))
                    {
                        try
                        {
                            (usage, advisorUsage) = await GetRunUsageTotalAsync(run.RunId, cancellationToken);
                        }
                        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                        {
                            throw;
                        }
                        catch (Exception ex)
                        {
                            LogApiError("GetRunUsageTotalAsync", ex);
                        }
                    }

                    rows.Add(new SessionUsageRow(
                        run.RunId,
                        run.IsTerminal,
                        run.Status,
                        run.CreatedAt,
                        run.TerminalAt,
                        usage,
                        advisorUsage));
                }

                return rows;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
            }
            catch (Exception ex)
            {
                LogApiError("ListSessionUsageAsync", ex);
            }

            return null;
        }

        /// <summary>How many trailing durable events the usage restore replays before falling back to the full log.</summary>
        internal const int UsageReplayTailEvents = 128;

        /// <summary>
        /// Reads the latest usage report for a run. When the run listing named its last
        /// durable sequence, the tail is replayed first because the report for the newest
        /// step sits near the end; a missing report falls back to the complete log so the
        /// result never depends on that estimate.
        /// </summary>
        private async Task<AgentModelUsage?> GetLatestRunUsageAsync(SessionRunRef run, CancellationToken cancellationToken)
        {
            long tailStart = run.LastSequence > UsageReplayTailEvents ? run.LastSequence - UsageReplayTailEvents : 0;
            var usage = await TryReadLatestRunUsageAsync(run.RunId, tailStart, cancellationToken).ConfigureAwait(false);
            if (usage is null && tailStart > 0)
            {
                usage = await TryReadLatestRunUsageAsync(run.RunId, 0, cancellationToken).ConfigureAwait(false);
            }

            return usage;
        }

        private async Task<AgentModelUsage?> TryReadLatestRunUsageAsync(
            string runId, long afterSequence, CancellationToken cancellationToken)
        {
            using var response = await _httpClient.GetAsync(
                $"{_baseUrl}/agent/v1/runs/{Uri.EscapeDataString(runId)}/events?live=0&after_sequence={afterSequence.ToString(System.Globalization.CultureInfo.InvariantCulture)}", cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            // Bounded read: the replay body is a run's whole event log and an
            // unbounded string would let a large one pin memory on the UI thread.
            var body = await BoundedHttpResponseReader.ReadAsync(response.Content, cancellationToken);
            var lines = body.Split('\n');
            string? payloadRef = SessionUsageReplayPolicy.FindLatestUsagePayloadRef(lines);
            if (string.IsNullOrWhiteSpace(payloadRef))
            {
                return null;
            }

            return await ReadUsagePayloadAsync(runId, payloadRef, cancellationToken);
        }

        /// <summary>
        /// The run's own model usage and its advisor consultations' usage (ADR 0047), each
        /// summed separately: they bill different models, and only the run's own requests
        /// say how full its context was.
        /// </summary>
        private async Task<(AgentModelUsage? Usage, AgentModelUsage? Advisor)> GetRunUsageTotalAsync(string runId, CancellationToken cancellationToken)
        {
            using var response = await _httpClient.GetAsync(
                $"{_baseUrl}/agent/v1/runs/{Uri.EscapeDataString(runId)}/events?live=0&after_sequence=0", cancellationToken);
            if (!response.IsSuccessStatusCode) return (null, null);
            var body = await BoundedHttpResponseReader.ReadAsync(response.Content, cancellationToken);
            var references = SessionUsageReplayPolicy.FindUsageReports(body.Split('\n'));
            var reports = new AgentModelUsage?[references.Count];
            await Parallel.ForEachAsync(Enumerable.Range(0, references.Count),
                new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = cancellationToken },
                async (index, token) => reports[index] = await ReadUsagePayloadAsync(runId, references[index].PayloadRef, token));
            // A failed read makes the run unknown, never a cheaper partial total.
            if (reports.Any(report => report is null)) return (null, null);
            var own = Sum(advisor: false);
            // A compaction checkpoint bills the run's own model but is a separate request, so
            // the run's peak context comes only from its own context readings.
            if (own is not null)
            {
                var readings = reports.Where((_, index) => references[index].IsContextReading).Select(report => report!.ResolvedTotal).ToArray();
                own = own with { PeakStepTokens = readings.Length > 0 ? readings.Max() : null };
            }
            return (own, Sum(advisor: true));

            AgentModelUsage? Sum(bool advisor) => RunUsageAccumulator.Sum(
                reports.Where((_, index) => references[index].Advisor == advisor).Select(report => report!).ToArray());
        }

        private async Task<AgentModelUsage?> ReadUsagePayloadAsync(string runId, string payloadRef, CancellationToken cancellationToken)
        {

            using var payloadResponse = await _httpClient.GetAsync(
                $"{_baseUrl}/agent/v1/runs/{Uri.EscapeDataString(runId)}/payloads/{Uri.EscapeDataString(payloadRef)}", cancellationToken);
            if (!payloadResponse.IsSuccessStatusCode)
            {
                return null;
            }

            using var stream = await payloadResponse.Content.ReadAsStreamAsync(cancellationToken);
            using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
            string content;
            if (document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("content", out var contentElement)
                && contentElement.ValueKind == JsonValueKind.String)
            {
                content = contentElement.GetString() ?? string.Empty;
            }
            else
            {
                content = document.RootElement.GetRawText();
            }

            return AgentModelUsage.Parse(content);
        }

        /// <summary>
        /// The images a run's user messages carried, each with the steer that brought it
        /// (none for the run's own prompt). Null when the run has none or cannot be read.
        /// </summary>
        internal async Task<IReadOnlyList<RuAgent.Protocol.Harness.AgentRunImagePayload>?> GetRunImagePayloadsAsync(
            string runId, CancellationToken cancellationToken)
        {
            try
            {
                using var response = await _httpClient.GetAsync(
                    $"{_baseUrl}/agent/v1/runs/{Uri.EscapeDataString(runId)}", cancellationToken);
                if (!response.IsSuccessStatusCode) return null;
                var body = await BoundedHttpResponseReader.ReadAsync(response.Content, cancellationToken);
                var run = JsonSerializer.Deserialize<RuAgent.Protocol.Harness.GetAgentRunResponse>(body);
                return run?.ImagePayloads;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                LogApiError("GetRunImagePayloadsAsync", ex);
                return null;
            }
        }

        /// <summary>One stored text payload of a run (a step's whole reasoning), or null when it cannot be read.</summary>
        internal async Task<string?> ReadPayloadTextAsync(string runId, string payloadId, CancellationToken cancellationToken)
        {
            try
            {
                using var response = await _httpClient.GetAsync(
                    $"{_baseUrl}/agent/v1/runs/{Uri.EscapeDataString(runId)}/payloads/{Uri.EscapeDataString(payloadId)}",
                    cancellationToken);
                if (!response.IsSuccessStatusCode) return null;
                var body = await BoundedHttpResponseReader.ReadAsync(response.Content, cancellationToken);
                var content = ReadPayloadContent(body);
                return string.IsNullOrEmpty(content) ? null : content;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                LogApiError("ReadPayloadTextAsync", ex);
                return null;
            }
        }

        /// <summary>
        /// One stored binary payload of a run (the image a tool returned), or null when it
        /// cannot be read. Tool images are opaque payloads, so the envelope's content is plain
        /// base64; a host that wraps it as a data URL is still understood.
        /// </summary>
        internal async Task<byte[]?> ReadPayloadBytesAsync(string runId, string payloadId, CancellationToken cancellationToken)
        {
            try
            {
                using var response = await _httpClient.GetAsync(
                    $"{_baseUrl}/agent/v1/runs/{Uri.EscapeDataString(runId)}/payloads/{Uri.EscapeDataString(payloadId)}",
                    cancellationToken);
                if (!response.IsSuccessStatusCode) return null;
                var body = await BoundedHttpResponseReader.ReadAsync(response.Content, cancellationToken);
                var content = ReadPayloadContent(body);
                if (content.Length == 0) return null;

                try
                {
                    byte[]? bytes = content.StartsWith("data:image/", StringComparison.Ordinal)
                        ? ReplayImageAssignment.DecodeDataUrl(content)?.Bytes
                        : Convert.FromBase64String(content);
                    return bytes is { Length: > 0 } ? bytes : null;
                }
                catch (FormatException)
                {
                    // A payload that is not the expected encoding is a missing image, not a crash.
                    return null;
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                LogApiError("ReadPayloadBytesAsync", ex);
                return null;
            }
        }

        /// <summary>One stored image of a run as its data URL, or null when it cannot be read.</summary>
        internal async Task<string?> ReadImageDataUrlAsync(string runId, string payloadId, CancellationToken cancellationToken)
        {
            try
            {
                using var response = await _httpClient.GetAsync(
                    $"{_baseUrl}/agent/v1/runs/{Uri.EscapeDataString(runId)}/payloads/{Uri.EscapeDataString(payloadId)}",
                    cancellationToken);
                if (!response.IsSuccessStatusCode) return null;
                var body = await BoundedHttpResponseReader.ReadAsync(response.Content, cancellationToken);
                return ReadPayloadContent(body);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                LogApiError("ReadImageDataUrlAsync", ex);
                return null;
            }
        }

        /// <summary>
        /// The question a waiting_input run is parked on, reconstructed from its
        /// replayed durable events and the request payload they point at. Best
        /// effort: any failure returns null and the session still opens, just
        /// without the card.
        /// </summary>
        internal async Task<AgentInputRequest.PendingInput?> GetPendingRunInputAsync(
            string runId,
            CancellationToken cancellationToken)
        {
            try
            {
                using var response = await _httpClient.GetAsync(
                    $"{_baseUrl}/agent/v1/runs/{Uri.EscapeDataString(runId)}/events?live=0&after_sequence=0",
                    cancellationToken);
                if (!response.IsSuccessStatusCode)
                {
                    return null;
                }

                var body = await BoundedHttpResponseReader.ReadAsync(response.Content, cancellationToken);
                var payloadRef = AgentInputReplayPolicy.FindPendingInputPayloadRef(body.Split('\n'));
                if (string.IsNullOrWhiteSpace(payloadRef))
                {
                    return null;
                }

                using var payloadResponse = await _httpClient.GetAsync(
                    $"{_baseUrl}/agent/v1/runs/{Uri.EscapeDataString(runId)}/payloads/{Uri.EscapeDataString(payloadRef)}",
                    cancellationToken);
                if (!payloadResponse.IsSuccessStatusCode)
                {
                    return null;
                }

                var payloadBody = await BoundedHttpResponseReader.ReadAsync(payloadResponse.Content, cancellationToken);
                return AgentInputRequest.Parse(ReadPayloadContent(payloadBody));
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                LogApiError("GetPendingRunInputAsync", ex);
            }

            return null;
        }

        /// <summary>
        /// The payload text from a payload envelope, falling back to the raw body
        /// for hosts that return the content unwrapped.
        /// </summary>
        private static string ReadPayloadContent(string body)
        {
            try
            {
                using var document = JsonDocument.Parse(body);
                if (document.RootElement.ValueKind == JsonValueKind.Object
                    && document.RootElement.TryGetProperty("content", out var content)
                    && content.ValueKind == JsonValueKind.String)
                {
                    return content.GetString() ?? string.Empty;
                }
            }
            catch (JsonException)
            {
            }

            return body;
        }

        private static bool IsRunTerminal(string status) =>
            string.Equals(status, "completed", StringComparison.Ordinal)
            || string.Equals(status, "failed", StringComparison.Ordinal)
            || string.Equals(status, "cancelled", StringComparison.Ordinal)
            || string.Equals(status, "interrupted", StringComparison.Ordinal);

        /// <summary>A steer a session's runs never read, as a reopened chat shows it.</summary>
        public sealed record RetainedSteerMessage(string SteerId, string Text, int ImageCount);

        /// <summary>
        /// The steers this session's runs never read, so a reopened chat can show them. They
        /// stay with the session and its next run reads them; this window sends nothing again.
        /// Null when the list could not be read: callers must not mistake a failed read for
        /// "this session has no unread steers".
        /// </summary>
        public async Task<IReadOnlyList<RetainedSteerMessage>?> ListSessionReturnedSteersAsync(
            string sessionId, CancellationToken cancellationToken)
        {
            try
            {
                using var response = await _httpClient.GetAsync(
                    $"{_baseUrl}/agent/v1/sessions/{Uri.EscapeDataString(sessionId)}/steers", cancellationToken);
                if (!response.IsSuccessStatusCode) return null;
                using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
                using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
                if (!document.RootElement.TryGetProperty("steers", out var steers)
                    || steers.ValueKind != JsonValueKind.Array)
                {
                    return null;
                }

                var returned = new List<RetainedSteerMessage>();
                foreach (var steer in steers.EnumerateArray())
                {
                    var id = steer.TryGetProperty("steer_id", out var idNode) ? idNode.GetString() : null;
                    if (string.IsNullOrWhiteSpace(id) || !AgentSteerLimits.IsValidSteerId(id)) continue;
                    // An image-only steer has no words to draw; the next run still reads it.
                    var text = steer.TryGetProperty("text", out var textNode) ? textNode.GetString() ?? string.Empty : string.Empty;
                    if (text.Length == 0) continue;
                    var images = steer.TryGetProperty("image_count", out var count)
                        && count.TryGetInt32(out var parsed) ? parsed : 0;
                    returned.Add(new RetainedSteerMessage(id, text, images));
                }

                return returned;
            }
            catch (Exception error) when (error is HttpRequestException or TaskCanceledException or JsonException)
            {
                return null;
            }
        }

        public Task<RunActivityReplay?> ListRunActivitiesAsync(string runId, CancellationToken cancellationToken) =>
            ListRunActivitiesAsync(runId, beforeSequence: null, cancellationToken);

        /// <summary>
        /// One page of a run's replay: the newest without <paramref name="beforeSequence"/>,
        /// otherwise the page just older than that durable sequence.
        /// </summary>
        public async Task<RunActivityReplay?> ListRunActivitiesAsync(
            string runId, long? beforeSequence, CancellationToken cancellationToken)
        {
            try
            {
                var cursor = beforeSequence is > 0
                    ? "?before_sequence=" + beforeSequence.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    : string.Empty;
                using var response = await _httpClient.GetAsync(
                    $"{_baseUrl}/agent/v1/runs/{Uri.EscapeDataString(runId)}/activities{cursor}", cancellationToken);
                if (!response.IsSuccessStatusCode)
                {
                    return null;
                }

                using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
                using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
                if (!document.RootElement.TryGetProperty("activities", out var items)
                    || items.ValueKind != JsonValueKind.Array)
                {
                    return null;
                }

                var rows = new List<AgentActivityModel>();
                foreach (var item in items.EnumerateArray())
                {
                    AgentActivityWire wire;
                    try
                    {
                        wire = AgentActivityWireCodec.Parse(item.GetRawText());
                    }
                    catch (JsonException)
                    {
                        continue;
                    }

                    rows.Add(new AgentActivityModel(
                        wire.ActivityId,
                        wire.Kind,
                        wire.State,
                        wire.FileName,
                        wire.LineStart,
                        wire.LineEnd,
                        wire.Symbol,
                        wire.Count,
                        wire.Added,
                        wire.Removed,
                        wire.DurationMs,
                        wire.SafeCode,
                        wire.ToolDisplay,
                        DurableSequence: wire.DurableSequence,
                        TransientSequence: null,
                        wire.Detail,
                        wire.Todos,
                        wire.ExitCode,
                        wire.RelativePath,
                        wire.ReasoningPayloadId,
                        wire.ImagePayloadId,
                        wire.DeliveredAt));
                }

                var summary = ReadTurnSummary(document.RootElement, out var summaryStatus);
                return ReadPaging(document.RootElement) is { } paging
                    ? new RunActivityReplay(rows, ReadTranscript(document.RootElement), paging.Next, paging.Older, summary, summaryStatus)
                    : new RunActivityReplay(rows, ReadTranscript(document.RootElement), ActivitySummary: summary, ActivitySummaryStatus: summaryStatus);
            }
            catch (Exception ex)
            {
                LogApiError("ListRunActivitiesAsync", ex);
            }

            return null;
        }

        /// <summary>One run's post-turn AI process summary and its job status (ADR 0076).</summary>
        public sealed record RunActivitySummarySnapshot(string? Text, string? Status);

        /// <summary>
        /// Lightweight read of a run's AI turn summary (<c>summary_only=1</c>): no activity
        /// rows are replayed. Used after a turn finishes until the Host's summary job settles.
        /// </summary>
        public async Task<RunActivitySummarySnapshot?> GetRunActivitySummaryAsync(
            string runId, CancellationToken cancellationToken)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(runId)) return null;
                using var response = await _httpClient.GetAsync(
                    $"{_baseUrl}/agent/v1/runs/{Uri.EscapeDataString(runId)}/activities?summary_only=1", cancellationToken)
                    .ConfigureAwait(false);
                if (!response.IsSuccessStatusCode) return null;
                using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
                using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
                return new RunActivitySummarySnapshot(
                    ReadTurnSummary(document.RootElement, out var status), status);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
            {
                LogApiError("GetRunActivitySummaryAsync", ex);
                return null;
            }
        }

        private static string? ReadTurnSummary(JsonElement root, out string? status)
        {
            status = root.TryGetProperty("activity_summary_status", out var statusElement)
                && statusElement.ValueKind == JsonValueKind.String
                ? statusElement.GetString() : null;
            if (status is not ("pending" or "running" or "succeeded" or "failed")) status = null;
            var text = root.TryGetProperty("activity_summary", out var textElement)
                && textElement.ValueKind == JsonValueKind.String ? textElement.GetString() : null;
            if (string.IsNullOrWhiteSpace(text) || text.Length > 400 || text.Contains('\0')) return null;
            return text.Trim();
        }

        /// <summary>
        /// One ordered replay unit from the run transcript: narration the model spoke
        /// between tool rows. Lenient by design: a malformed entry is skipped and a
        /// missing array means the host predates the transcript, which the caller
        /// renders as the legacy grouped feed.
        /// </summary>
        public sealed record RunTranscriptEntry(long Sequence, string Kind, string? Text, string? ActivityId);

        /// <summary>
        /// A run's durable replay: its activity rows plus the narration transcript
        /// that interleaves them. The transcript is additive: older hosts omit it
        /// and the transcript rebuild falls back to the grouped layout.
        /// </summary>
        public sealed record RunActivityReplay(
            IReadOnlyList<AgentActivityModel> Activities,
            IReadOnlyList<RunTranscriptEntry> Transcript,
            long? NextBeforeSequence = null,
            int OlderCount = 0,
            string? ActivitySummary = null,
            string? ActivitySummaryStatus = null)
        {
            /// <summary>Older activity remains; <see cref="NextBeforeSequence"/> reads it.</summary>
            public bool HasMore => NextBeforeSequence is not null;
        }

        /// <summary>
        /// The next older page, when the Host says one remains and names a usable cursor.
        /// A host that predates paging, or a claim without a cursor, ends the replay here.
        /// </summary>
        private static (long Next, int Older)? ReadPaging(JsonElement root)
        {
            if (!root.TryGetProperty("has_more", out var more) || more.ValueKind != JsonValueKind.True
                || !root.TryGetProperty("next_before_sequence", out var cursor)
                || !cursor.TryGetInt64(out var next) || next <= 0)
            {
                return null;
            }

            var older = root.TryGetProperty("older_count", out var count) && count.TryGetInt32(out var rows) && rows > 0
                ? rows
                : 0;
            return (next, older);
        }

        private static IReadOnlyList<RunTranscriptEntry> ReadTranscript(JsonElement root)
        {
            var entries = new List<RunTranscriptEntry>();
            if (!root.TryGetProperty("transcript", out var items)
                || items.ValueKind != JsonValueKind.Array)
            {
                return entries;
            }

            foreach (var item in items.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                long sequence = item.TryGetProperty("sequence", out var sequenceElement)
                    && sequenceElement.ValueKind == JsonValueKind.Number
                    && sequenceElement.TryGetInt64(out var parsed)
                    ? parsed
                    : 0;
                string kind = item.TryGetProperty("kind", out var kindElement)
                    && kindElement.ValueKind == JsonValueKind.String
                    ? kindElement.GetString() ?? string.Empty
                    : string.Empty;
                string? text = item.TryGetProperty("text", out var textElement)
                    && textElement.ValueKind == JsonValueKind.String
                    ? textElement.GetString()
                    : null;
                string? activityId = item.TryGetProperty("activity_id", out var activityElement)
                    && activityElement.ValueKind == JsonValueKind.String
                    ? activityElement.GetString()
                    : null;

                if (string.Equals(kind, "text", StringComparison.Ordinal)
                    && !string.IsNullOrEmpty(text))
                {
                    entries.Add(new RunTranscriptEntry(sequence, kind, text, null));
                }
                else if (string.Equals(kind, "activity", StringComparison.Ordinal)
                    && !string.IsNullOrWhiteSpace(activityId))
                {
                    entries.Add(new RunTranscriptEntry(sequence, kind, null, activityId));
                }
            }

            return entries;
        }
    }
}
