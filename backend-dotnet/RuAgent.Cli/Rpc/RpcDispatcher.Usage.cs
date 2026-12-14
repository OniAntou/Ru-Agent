using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using RuAgent.Client;
using RuAgent.Client.Usage;

namespace RuAgent.Cli.Rpc;

/// <summary>
/// One model request's usage, priced. A <c>model.usage_recorded</c> event names its usage
/// payload; this reads it and prices it at the catalog's current rates for the model the
/// payload names, through <see cref="UsageCost"/>, the rules the desktop app and the
/// terminal already share. A client adds the figures up; it never prices tokens itself.
/// </summary>
public sealed partial class RpcDispatcher
{
    /// <summary>Rates by backend and model, read once per bridge: the catalog changes rarely.</summary>
    private readonly ConcurrentDictionary<(string Backend, string Model), UsageRates?> _rates = new();

    private async Task<JsonNode> RunUsageAsync(RpcRequest request, CancellationToken ct)
    {
        var runId = RequireRunId(request);
        var payloadId = RequireString(request, "payloadId", 64);
        var payload = await _agentClient.GetPayloadContentAsync(runId, payloadId, ct).ConfigureAwait(false);
        if (payload.Kind != "modelusage" || payload.Encoding != "json")
        {
            throw new RpcDispatchException(RpcProtocol.ApplicationError, "not_a_usage_payload: the payload is not a model usage report.", ruCode: "not_a_usage_payload");
        }

        UsageReport report;
        try
        {
            report = UsageReport.Read(payload.Content);
        }
        catch (JsonException)
        {
            throw new RpcDispatchException(RpcProtocol.ApplicationError, "invalid_usage_payload: the usage report is not valid JSON.", ruCode: "invalid_usage_payload");
        }

        decimal? cost = null;
        if (report.Model is { } model)
        {
            var run = await _agentClient.GetRunAsync(runId, ct).ConfigureAwait(false);
            if (await RatesAsync(run.ProviderBackend, model, ct).ConfigureAwait(false) is { } rates)
            {
                cost = UsageCost.Price(report.Counts, rates);
            }
        }

        return new JsonObject
        {
            ["model"] = report.Model,
            ["output_tokens"] = report.Counts.Output,
            ["generation_ms"] = report.GenerationMs,
            // Null when the model or a billed part has no published rate: unknown, not free.
            ["cost_usd"] = cost is { } dollars ? (double)dollars : null,
        };
    }

    private async Task<UsageRates?> RatesAsync(string? backend, string model, CancellationToken ct)
    {
        var key = (backend?.Trim() ?? string.Empty, model);
        if (_rates.TryGetValue(key, out var known)) return known;
        var details = await _settingsClient.GetModelDetailsAsync(key.Item1.Length == 0 ? null : key.Item1, model, ct).ConfigureAwait(false);
        UsageRates? rates = details is null
            ? null
            : new UsageRates(details.InputCost, details.OutputCost, details.CacheReadCost, details.CacheWriteCost);
        _rates[key] = rates;
        return rates;
    }

    /// <summary>The counts, model and generation time one usage payload reports.</summary>
    private sealed record UsageReport(UsageCounts Counts, string? Model, int? GenerationMs)
    {
        public static UsageReport Read(string json)
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) throw new JsonException("usage payload is not an object");
            long? Count(string name) => root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number
                && value.TryGetInt64(out var count) && count >= 0 ? count : null;
            bool? includesCache = root.TryGetProperty("input_tokens_include_cache", out var flag)
                && flag.ValueKind is JsonValueKind.True or JsonValueKind.False ? flag.GetBoolean() : null;
            var model = root.TryGetProperty("model", out var name) && name.ValueKind == JsonValueKind.String
                && !string.IsNullOrWhiteSpace(name.GetString()) ? name.GetString()!.Trim() : null;
            var generation = Count("generation_ms") is { } ms && ms <= int.MaxValue ? (int?)ms : null;
            return new UsageReport(
                new UsageCounts(Count("input_tokens"), Count("output_tokens"), Count("cache_read_input_tokens"),
                    Count("cache_write_input_tokens"), includesCache),
                model,
                generation);
        }
    }
}
