using RuAgent.Protocol.Harness;

namespace RuBackend.Harness;

/// <summary>
/// Cộng dồn usage per SSE request. Thiếu field nào thì cộng đúng field đó,
/// không suy diễn. Chưa có số nào thì Snapshot trả null.
/// </summary>
public sealed class RunUsageTracker
{
    private long _input;
    private long _output;
    private long _total;
    private long _cacheRead;
    private long _cacheWrite;
    private bool _hasInput;
    private bool _hasOutput;
    private bool _hasTotal;
    private bool _hasCacheRead;
    private bool _hasCacheWrite;

    public void Track(RuAgent.Harness.Core.ModelUsage? usage)
    {
        if (usage is null) return;
        if (usage.InputTokens is { } input) { _input += input; _hasInput = true; }
        if (usage.OutputTokens is { } output) { _output += output; _hasOutput = true; }
        if (usage.TotalTokens is { } total) { _total += total; _hasTotal = true; }
        if (usage.CacheReadInputTokens is { } read) { _cacheRead += read; _hasCacheRead = true; }
        if (usage.CacheWriteInputTokens is { } write) { _cacheWrite += write; _hasCacheWrite = true; }
    }

    public (long? InputTokens, long? OutputTokens, long? TotalTokens) Snapshot() =>
        (_hasInput ? _input : null, _hasOutput ? _output : null, _hasTotal ? _total : null);

    public (long? CacheReadInputTokens, long? CacheWriteInputTokens) CacheSnapshot() =>
        (_hasCacheRead ? _cacheRead : null, _hasCacheWrite ? _cacheWrite : null);

    /// <summary>Stamps the totals so far on an outgoing envelope; an envelope stays untouched until some count exists.</summary>
    public HarnessSafeEventEnvelope Enrich(HarnessSafeEventEnvelope envelope)
    {
        if (!(_hasInput || _hasOutput || _hasTotal || _hasCacheRead || _hasCacheWrite)) return envelope;
        var (input, output, total) = Snapshot();
        var (read, write) = CacheSnapshot();
        return envelope with
        {
            InputTokens = input,
            OutputTokens = output,
            TotalTokens = total,
            CacheReadInputTokens = read,
            CacheWriteInputTokens = write,
        };
    }
}
