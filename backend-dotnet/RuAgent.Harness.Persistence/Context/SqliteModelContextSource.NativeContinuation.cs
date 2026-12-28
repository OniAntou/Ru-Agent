using RuAgent.Harness.Core;
using RuAgent.Harness.Core.Context;

namespace RuAgent.Harness.Persistence.Context;

public sealed partial class SqliteModelContextSource
{
    /// <summary>
    /// Reads the closed part of one terminal root run's projected history (ADR 0049). The read
    /// does not cache. A single read takes only that run's own history; a chained read also
    /// follows the run's own continuation, up to <see cref="NativeRunContinuation.MaximumChainDepth"/> links.
    /// </summary>
    /// <param name="chained">
    /// True to read the source's whole history as the source's own requests sent it: its base,
    /// what it carried from its own source (followed link by link) and its run-local entries.
    /// </param>
    /// <param name="chainDepth">How many chained links lead to this read; bounded.</param>
    internal static async Task<NativeRunContinuation.Slice> ReadContinuationSliceAsync(
        HarnessSqliteOptions options, HarnessPayloadStore payloadStore, RunId sourceRunId, CancellationToken ct,
        bool chained = false, int chainDepth = 1)
    {
        if (chainDepth > NativeRunContinuation.MaximumChainDepth)
            throw new HarnessStoreException("native_continuation_chain_too_deep");
        var reader = new SqliteModelContextSource(options, payloadStore, followsContinuation: chained, chainDepth);
        var source = await reader.LoadAsync(sourceRunId, ct, inheritSubagentContext: true).ConfigureAwait(false);
        return NativeRunContinuation.Close(chained ? [.. source.SessionBase, .. source.RunLocal] : source.RunLocal);
    }

    /// <summary>
    /// Appends the source run's carried history after the captured base, with base sequences
    /// following it. The marker was written once at capture, so every load of this run
    /// rebuilds the same entries from the same immutable source.
    /// </summary>
    private async Task AppendNativeContinuationAsync(List<ModelContextEntry> sessionBase, CancellationToken ct)
    {
        var marker = sessionBase.FirstOrDefault(entry => entry.SourceId == NativeRunContinuation.MarkerSourceId);
        if (marker is null) return;
        var sourceRunId = NativeRunContinuation.DecodeMarker(marker)
            ?? throw new HarnessStoreException("native_continuation_marker_invalid");
        var slice = await ReadContinuationSliceAsync(_options, _payloadStore, sourceRunId, ct,
            NativeRunContinuation.IsChainedMarker(marker), _chainDepth + 1).ConfigureAwait(false);
        long sequence = sessionBase.Count == 0 ? 0 : sessionBase.Max(entry => entry.Sequence);
        foreach (var entry in slice.Entries)
        {
            sequence++;
            // A chained slice can hold the note an earlier link added; it stays where the source
            // sent it, under its own id, so this run's own note cannot collide with it.
            var sourceId = entry.SourceId.StartsWith(NativeRunContinuation.NoteSourceId, StringComparison.Ordinal)
                ? NativeRunContinuation.NoteSourceId + ":" + sequence.ToString(System.Globalization.CultureInfo.InvariantCulture)
                : entry.SourceId;
            sessionBase.Add(entry.Kind switch
            {
                ModelContextEntryKind.Text => ModelContextEntry.Text(sourceId, sequence, entry.Role, entry.Content!),
                ModelContextEntryKind.AssistantStep => ModelContextEntry.Assistant(entry.SourceId, sequence, entry.AssistantStep!),
                ModelContextEntryKind.ToolResult => ModelContextEntry.ToolResult(entry.SourceId, sequence, entry.ToolReceipt!,
                    entry.Content!),
                ModelContextEntryKind.Summary => ModelContextEntry.Summary(entry.SourceId, sequence, entry.Content!,
                    entry.SummaryRanges!),
                _ => throw new HarnessStoreException("native_continuation_entry_invalid"),
            });
        }
        if (slice.UnsettledNote is { } note)
            sessionBase.Add(ModelContextEntry.Text(NativeRunContinuation.NoteSourceId, ++sequence,
                ModelContextRole.User, note));
    }
}
