using RuAgent.Broker.Tools.Files;

namespace RuAgent.Broker.Tools;

public sealed partial class ToolExecutionService
{
    private IFileCheckpointSink? _fileCheckpoints;

    /// <summary>Records every structured file change of a run for session rewind (ADR 0059).</summary>
    public void UseFileCheckpoints(IFileCheckpointSink sink) =>
        _fileCheckpoints = sink ?? throw new ArgumentNullException(nameof(sink));

    private FileCheckpointCapture.Scope? BeginFileCheckpoints(ToolExecutionContext context) =>
        _fileCheckpoints is null || string.IsNullOrEmpty(context.RunId)
            ? null
            : FileCheckpointCapture.Begin(ToolsFor(context).CanonicalRoot);

    /// <summary>Runs work that writes into a run's workspace outside a tool call (a subagent apply) under a capture.</summary>
    internal async Task<T> WithFileCheckpointsAsync<T>(string runId, string workspaceRoot, Func<Task<T>> work)
    {
        ArgumentNullException.ThrowIfNull(work);
        if (_fileCheckpoints is null || string.IsNullOrEmpty(runId)) return await work().ConfigureAwait(false);
        using var scope = FileCheckpointCapture.Begin(workspaceRoot);
        try
        {
            return await work().ConfigureAwait(false);
        }
        finally
        {
            await FlushFileCheckpointsAsync(runId, scope).ConfigureAwait(false);
        }
    }

    private async Task FlushFileCheckpointsAsync(string runId, FileCheckpointCapture.Scope? scope)
    {
        if (scope is null || _fileCheckpoints is not { } sink) return;
        var observations = scope.Drain();
        if (observations.Count == 0) return;
        // The change already happened, so its record must not be lost to the caller's cancellation.
        await sink.RecordAsync(runId, observations, CancellationToken.None).ConfigureAwait(false);
    }
}
