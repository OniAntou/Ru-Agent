namespace RuAgent.Harness.Core;

/// <summary>
/// A client cancel stops a run's tools before it commits the durable cancelled state.
/// Stopping them makes the worker's in-flight call fail (a closed lease, a version the
/// cancel is about to advance), and a worker that settled that failure first ended the
/// user's cancelled run as failed. While a cancel is in flight the worker's failure paths
/// wait for it, so the run ends with the cancel's own state.
/// </summary>
public sealed partial class AgentRunCoordinator
{
    /// <summary>
    /// How long a failing worker waits for an in-flight cancel. The cancel releases its
    /// scope when it commits or gives up, so this bound only guards a scope never released.
    /// </summary>
    internal static readonly TimeSpan PendingCancelWait = TimeSpan.FromSeconds(30);

    private readonly object _pendingCancelGate = new();
    private readonly Dictionary<string, PendingCancel> _pendingCancels = new(StringComparer.Ordinal);

    /// <summary>
    /// Marks a client cancel of <paramref name="runId"/> as in flight until the returned
    /// scope is disposed. The cancel takes it before stopping the run's tools and disposes
    /// it once its durable commit has landed or failed. Concurrent cancels share one wait.
    /// </summary>
    public IDisposable BeginCancel(RunId runId)
    {
        lock (_pendingCancelGate)
        {
            if (!_pendingCancels.TryGetValue(runId.Value, out var pending))
            {
                pending = new PendingCancel();
                _pendingCancels[runId.Value] = pending;
            }

            pending.Holders++;
            return new CancelScope(this, runId.Value, pending);
        }
    }

    /// <summary>
    /// Returns once no client cancel of <paramref name="runId"/> is in flight, or after
    /// <see cref="PendingCancelWait"/>. A failure path calls this before settling the run,
    /// so a failure the cancel itself caused finds the run already cancelled.
    /// </summary>
    public async Task WaitForPendingCancelAsync(RunId runId, CancellationToken cancellationToken)
    {
        Task settled;
        lock (_pendingCancelGate)
        {
            if (!_pendingCancels.TryGetValue(runId.Value, out var pending))
            {
                return;
            }

            settled = pending.Settled.Task;
        }

        try
        {
            await settled.WaitAsync(PendingCancelWait, cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            // The cancel never released its scope; settle the failure as before.
        }
    }

    private void EndCancel(string runId, PendingCancel pending)
    {
        lock (_pendingCancelGate)
        {
            if (--pending.Holders > 0)
            {
                return;
            }

            if (_pendingCancels.TryGetValue(runId, out var current) && ReferenceEquals(current, pending))
            {
                _pendingCancels.Remove(runId);
            }
        }

        pending.Settled.TrySetResult();
    }

    private sealed class PendingCancel
    {
        public int Holders;

        public TaskCompletionSource Settled { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed class CancelScope(AgentRunCoordinator owner, string runId, PendingCancel pending) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                owner.EndCancel(runId, pending);
            }
        }
    }
}
