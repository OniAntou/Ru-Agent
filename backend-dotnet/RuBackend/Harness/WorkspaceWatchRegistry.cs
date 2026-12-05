using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace RuBackend.Harness;

/// <summary>
/// A drive's hold on its workspace baseline and watcher. <see cref="Ready"/> completes once
/// the baseline is captured and the watcher runs; tools wait for it before they are prepared.
/// </summary>
internal sealed class WorkspaceWatchLease(
    Func<Task> ready,
    Func<CancellationToken, Task> waitReady,
    Action release) : IDisposable
{
    private Action? _release = release;

    /// <summary>The workspace's current baseline work, shared by every peer lease.</summary>
    public Task Ready => ready();

    /// <summary>
    /// Waits for the baseline. A failed capture or watcher start is retried once; a second
    /// failure ends the run with <c>workspace_baseline_unavailable</c> at its first tool
    /// request. A drive that requests no tool only logs the failure.
    /// </summary>
    public Task WaitReadyAsync(CancellationToken cancellationToken) => waitReady(cancellationToken);

    public void Dispose() => Interlocked.Exchange(ref _release, null)?.Invoke();
}

/// <summary>Owns one baseline and watcher until the last drive leaves a workspace.</summary>
/// <remarks>
/// The baseline is captured in the background so the first model step does not wait for
/// thousands of file reads; tools wait on <see cref="WorkspaceWatchLease.Ready"/> instead.
/// Capture, watcher start and the cleanup after the last release run one after another per
/// workspace root, so a cleanup can never clear a later drive's baseline.
/// </remarks>
internal sealed class WorkspaceWatchRegistry
{
    private readonly WorkspaceExternalChangeMonitor _monitor;
    private readonly Func<string, int> _captureBaseline;
    private readonly ILogger _logger;
    private readonly ConcurrentDictionary<string, Entry> _workspaces = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Task> _baselineWork = new(StringComparer.OrdinalIgnoreCase);

    public WorkspaceWatchRegistry(
        WorkspaceExternalChangeMonitor monitor,
        ILogger? logger = null,
        Func<string, int>? captureBaseline = null)
    {
        _monitor = monitor ?? throw new ArgumentNullException(nameof(monitor));
        _logger = logger ?? NullLogger.Instance;
        _captureBaseline = captureBaseline ?? (root => monitor.CaptureExpectedHashes(root));
    }

    public WorkspaceWatchLease Acquire(string workspaceRoot, Func<WorkspaceExternalChangeEvent, Task<bool>> persistChange)
    {
        ArgumentNullException.ThrowIfNull(persistChange);
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(workspaceRoot));
        while (true)
        {
            var entry = _workspaces.GetOrAdd(root, _ => new Entry());
            lock (entry.Gate)
            {
                // A retired entry has already left the map, so the next pass makes a new one.
                if (entry.Retired) continue;
                if (entry.References == 0)
                {
                    entry.PersistChange = persistChange;
                    entry.Ready = Enqueue(root, () => Start(root, entry));
                }

                entry.References++;
                return new WorkspaceWatchLease(
                    () => CurrentReady(entry),
                    cancellationToken => WaitReadyAsync(root, entry, cancellationToken),
                    () => Release(root, entry));
            }
        }
    }

    public async Task ObserveKnownPathAsync(string workspaceRoot, string path, CancellationToken ct)
    {
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(workspaceRoot));
        if (!_workspaces.TryGetValue(root, out var entry)) return;
        var change = new WorkspaceExternalChangeEvent("workspace_tool_change_detected", path, null,
            new string('0', 64), "ru_tool");
        if (!await PersistObservedAsync(root, entry, change, ct).ConfigureAwait(false))
            throw new RuAgent.Harness.Persistence.HarnessStoreException("workspace_change_store_failed");
    }

    /// <summary>Completes when the baseline work queued so far for the root has run.</summary>
    internal Task WhenSettledAsync(string workspaceRoot)
    {
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(workspaceRoot));
        lock (_baselineWork)
            return (_baselineWork.GetValueOrDefault(root) ?? Task.CompletedTask)
                .ContinueWith(_ => { }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    private static Task CurrentReady(Entry entry)
    {
        lock (entry.Gate) return entry.Ready!;
    }

    private async Task WaitReadyAsync(string root, Entry entry, CancellationToken cancellationToken)
    {
        var ready = CurrentReady(entry);
        try
        {
            await ready.WaitAsync(cancellationToken).ConfigureAwait(false);
            return;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            // Retried below; the queued work already logged the failure.
        }

        // One retry per failure: the first waiter to see this failure queues a fresh capture
        // and replaces the shared task, so peers and later drives wait on the retry instead
        // of inheriting the failure until every lease is released.
        Task retry;
        lock (entry.Gate)
        {
            if (entry.Retired)
                throw new RuAgent.Harness.Persistence.HarnessStoreException("workspace_baseline_unavailable");
            if (ReferenceEquals(entry.Ready, ready))
                entry.Ready = Enqueue(root, () => Start(root, entry));
            retry = entry.Ready!;
        }

        try
        {
            await retry.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception error) when (error is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            throw new RuAgent.Harness.Persistence.HarnessStoreException("workspace_baseline_unavailable");
        }
    }

    private void Start(string root, Entry entry)
    {
        lock (entry.Gate) { if (entry.Retired) return; }
        _captureBaseline(root);
        lock (entry.Gate)
        {
            // Released while the capture ran: the cleanup queued behind this work clears it.
            if (entry.Retired) return;
            entry.Watcher = _monitor.StartWatchingAsync(root, async change =>
            {
                try { await PersistObservedAsync(root, entry, change, CancellationToken.None).ConfigureAwait(false); }
                catch
                {
                    _monitor.ForgetObservation(root, change.NormalizedPath);
                    throw;
                }
            });
        }
    }

    private Task Enqueue(string root, Action work)
    {
        lock (_baselineWork)
        {
            var previous = _baselineWork.GetValueOrDefault(root) ?? Task.CompletedTask;
            // Runs whatever the previous work's outcome: a cleanup must follow a failed capture.
            var next = previous.ContinueWith(
                _ => work(),
                CancellationToken.None,
                TaskContinuationOptions.DenyChildAttach,
                TaskScheduler.Default);
            _baselineWork[root] = next;
            _ = next.ContinueWith(
                failed => _logger.LogWarning(failed.Exception?.GetBaseException(),
                    "workspace baseline work failed for a workspace"),
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
            _ = next.ContinueWith(
                _ =>
                {
                    lock (_baselineWork)
                    {
                        if (_baselineWork.TryGetValue(root, out var tail) && ReferenceEquals(tail, next))
                            _baselineWork.Remove(root);
                    }
                },
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
            return next;
        }
    }

    private async Task<bool> PersistObservedAsync(string root, Entry entry, WorkspaceExternalChangeEvent candidate, CancellationToken ct)
    {
        await entry.ChangeGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            lock (entry.Gate) { if (entry.Retired) return true; }
            // A queued watcher event may describe an already acknowledged tool
            // write. Re-read just this path under the shared persistence gate.
            var change = _monitor.RefreshObservation(root, candidate);
            if (change is null) return true;
            if (!await entry.PersistChange!(change).ConfigureAwait(false))
            {
                _monitor.ForgetObservation(root, change.NormalizedPath);
                return false;
            }
            lock (entry.Gate)
                if (!entry.Retired) _monitor.RegisterExpectedHash(root, change.NormalizedPath, change.ObservedSha256);
            return true;
        }
        finally { entry.ChangeGate.Release(); }
    }

    private void Release(string root, Entry entry)
    {
        lock (entry.Gate)
        {
            if (--entry.References != 0) return;
            entry.Retired = true;
            _workspaces.TryRemove(new KeyValuePair<string, Entry>(root, entry));
        }

        // Queued behind this entry's capture, and ahead of any later drive's capture.
        _ = Enqueue(root, () =>
        {
            try { entry.Watcher?.Dispose(); }
            finally { _monitor.ClearExpectedHashes(root); }
        });
    }

    private sealed class Entry
    {
        public object Gate { get; } = new();
        public SemaphoreSlim ChangeGate { get; } = new(1, 1);
        public Func<WorkspaceExternalChangeEvent, Task<bool>>? PersistChange;
        public Task? Ready;
        public int References;
        public bool Retired;
        public IDisposable? Watcher;
    }
}
