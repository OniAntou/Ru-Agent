using System.Text;
using RuBackend.Harness;
using Xunit;

namespace RuBackend.Tests.Harness;

public sealed class WorkspaceWatchRegistryTests
{
    [Fact]
    public async Task Known_file_write_is_journaled_before_return_and_late_watcher_event_does_not_repeat_it()
    {
        var root = Path.Combine(Path.GetTempPath(), "ru-watch-known-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var path = Path.Combine(root, "app.txt");
            await File.WriteAllTextAsync(path, "original");
            var monitor = new WorkspaceExternalChangeMonitor();
            var registry = new WorkspaceWatchRegistry(monitor);
            var changes = new System.Collections.Concurrent.ConcurrentQueue<WorkspaceExternalChangeEvent>();
            using var lease = registry.Acquire(root, change => { changes.Enqueue(change); return Task.FromResult(true); });
            await lease.Ready;
            await File.WriteAllTextAsync(path, "tool edit");
            await registry.ObserveKnownPathAsync(root, "app.txt", default);
            Assert.Single(changes);
            await Task.Delay(300); // Allow the OS event's normal debounce callback to arrive.
            Assert.Single(changes);
            await File.WriteAllTextAsync(path, "later external edit");
            await WaitForAsync(() => changes.Count == 2);
            Assert.Equal(2, changes.Count);
            Assert.NotEqual(changes.First().ObservedSha256, changes.Last().ObservedSha256);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public async Task Failed_known_write_journaling_does_not_acknowledge_the_new_baseline()
    {
        var root = Path.Combine(Path.GetTempPath(), "ru-watch-rejected-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var path = Path.Combine(root, "app.txt");
            await File.WriteAllTextAsync(path, "original");
            var monitor = new WorkspaceExternalChangeMonitor();
            var registry = new WorkspaceWatchRegistry(monitor);
            using var lease = registry.Acquire(root, _ => Task.FromResult(false));
            await lease.Ready;
            await File.WriteAllTextAsync(path, "tool edit");
            var error = await Assert.ThrowsAsync<RuAgent.Harness.Persistence.HarnessStoreException>(() =>
                registry.ObserveKnownPathAsync(root, "app.txt", default));
            Assert.Equal("workspace_change_store_failed", error.Code);
            Assert.True(monitor.TryGetExpectedContent(root, "app.txt", out var bytes));
            Assert.Equal("original", Encoding.UTF8.GetString(bytes!));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public async Task Peer_leases_share_original_content_until_the_last_release_then_recapture()
    {
        var root = Path.Combine(Path.GetTempPath(), "ru-watch-lease-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var path = Path.Combine(root, "app.txt");
            File.WriteAllText(path, "original");
            var monitor = new WorkspaceExternalChangeMonitor();
            var registry = new WorkspaceWatchRegistry(monitor);
            using var first = registry.Acquire(root, _ => Task.FromResult(false));
            await first.Ready;
            File.WriteAllText(path, "external edit");
            using var second = registry.Acquire(root + Path.DirectorySeparatorChar, _ => Task.FromResult(false));
            Assert.Same(first.Ready, second.Ready);
            Assert.True(monitor.TryGetExpectedContent(root, "app.txt", out var original));
            Assert.Equal("original", Encoding.UTF8.GetString(original!));

            first.Dispose();
            first.Dispose();
            Assert.True(monitor.TryGetExpectedContent(root, "app.txt", out _));
            second.Dispose();
            await registry.WhenSettledAsync(root);
            Assert.False(monitor.TryGetExpectedContent(root, "app.txt", out _));

            using var replacement = registry.Acquire(root, _ => Task.FromResult(false));
            await replacement.Ready;
            Assert.True(monitor.TryGetExpectedContent(root, "app.txt", out var updated));
            Assert.Equal("external edit", Encoding.UTF8.GetString(updated!));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public async Task Change_that_failed_to_persist_is_reported_again_for_identical_content()
    {
        var root = Path.Combine(Path.GetTempPath(), "ru-watch-retry-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var path = Path.Combine(root, "app.txt");
            File.WriteAllText(path, "original");
            var monitor = new WorkspaceExternalChangeMonitor();
            var registry = new WorkspaceWatchRegistry(monitor);
            var calls = 0;
            using var lease = registry.Acquire(root, _ => Task.FromResult(Interlocked.Increment(ref calls) > 1));
            await lease.Ready;

            File.WriteAllText(path, "external edit");
            await WaitForAsync(() => Volatile.Read(ref calls) >= 1);
            await Task.Delay(300);
            File.WriteAllText(path, "external edit");
            await WaitForAsync(() => Volatile.Read(ref calls) >= 2);

            Assert.True(Volatile.Read(ref calls) >= 2);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    private static async Task WaitForAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!condition() && DateTime.UtcNow < deadline) await Task.Delay(25);
    }

    [Fact]
    public async Task Concurrent_acquisitions_keep_the_baseline_until_every_lease_is_released()
    {
        var root = Path.Combine(Path.GetTempPath(), "ru-watch-concurrent-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            File.WriteAllText(Path.Combine(root, "app.txt"), "original");
            var monitor = new WorkspaceExternalChangeMonitor();
            var registry = new WorkspaceWatchRegistry(monitor);
            var leases = await Task.WhenAll(Enumerable.Range(0, 16).Select(_ =>
                Task.Run(() => registry.Acquire(root, _ => Task.FromResult(false)))));
            try
            {
                await Task.WhenAll(leases.Select(lease => lease.Ready));
                await Task.WhenAll(leases.Take(15).Select(lease => Task.Run(lease.Dispose)));
                await registry.WhenSettledAsync(root);
                Assert.True(monitor.TryGetExpectedContent(root, "app.txt", out _));
            }
            finally { foreach (var lease in leases) lease.Dispose(); }
            await registry.WhenSettledAsync(root);
            Assert.False(monitor.TryGetExpectedContent(root, "app.txt", out _));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public async Task Acquire_returns_before_the_baseline_and_ready_completes_after_it()
    {
        var root = Path.Combine(Path.GetTempPath(), "ru-watch-ready-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            File.WriteAllText(Path.Combine(root, "app.txt"), "original");
            var monitor = new WorkspaceExternalChangeMonitor();
            var gate = new ManualResetEventSlim();
            var registry = new WorkspaceWatchRegistry(monitor, captureBaseline: path =>
            {
                gate.Wait(TimeSpan.FromSeconds(10));
                return monitor.CaptureExpectedHashes(path);
            });

            using var lease = registry.Acquire(root, _ => Task.FromResult(true));

            Assert.False(lease.Ready.IsCompleted);
            Assert.False(monitor.TryGetExpectedContent(root, "app.txt", out _));
            gate.Set();
            await lease.WaitReadyAsync(default).WaitAsync(TimeSpan.FromSeconds(10));
            Assert.True(monitor.TryGetExpectedContent(root, "app.txt", out _));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public async Task A_release_during_capture_never_clears_the_next_drives_baseline()
    {
        var root = Path.Combine(Path.GetTempPath(), "ru-watch-reacquire-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            File.WriteAllText(Path.Combine(root, "app.txt"), "original");
            var monitor = new WorkspaceExternalChangeMonitor();
            var gate = new ManualResetEventSlim();
            var firstCaptureEntered = new ManualResetEventSlim();
            var captures = 0;
            var registry = new WorkspaceWatchRegistry(monitor, captureBaseline: path =>
            {
                if (Interlocked.Increment(ref captures) == 1)
                {
                    firstCaptureEntered.Set();
                    gate.Wait(TimeSpan.FromSeconds(10));
                }

                return monitor.CaptureExpectedHashes(path);
            });

            var first = registry.Acquire(root, _ => Task.FromResult(true));
            Assert.True(firstCaptureEntered.Wait(TimeSpan.FromSeconds(10)));
            first.Dispose();
            using var second = registry.Acquire(root, _ => Task.FromResult(true));
            Assert.NotSame(first.Ready, second.Ready);
            gate.Set();
            await second.WaitReadyAsync(default).WaitAsync(TimeSpan.FromSeconds(10));
            await registry.WhenSettledAsync(root);

            // The first drive's cleanup ran before the second capture, not after it.
            Assert.Equal(2, Volatile.Read(ref captures));
            Assert.True(monitor.TryGetExpectedContent(root, "app.txt", out _));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public async Task A_failed_baseline_ends_the_wait_with_a_named_code()
    {
        var root = Path.Combine(Path.GetTempPath(), "ru-watch-failed-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var captures = 0;
            var registry = new WorkspaceWatchRegistry(new WorkspaceExternalChangeMonitor(),
                captureBaseline: _ =>
                {
                    Interlocked.Increment(ref captures);
                    throw new InvalidOperationException("capture failed");
                });

            using var lease = registry.Acquire(root, _ => Task.FromResult(true));

            var error = await Assert.ThrowsAsync<RuAgent.Harness.Persistence.HarnessStoreException>(
                () => lease.WaitReadyAsync(default));
            Assert.Equal("workspace_baseline_unavailable", error.Code);
            // The failure was retried exactly once before the run was told.
            Assert.Equal(2, Volatile.Read(ref captures));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public async Task A_failed_baseline_is_retried_once_and_the_retry_is_used()
    {
        var root = Path.Combine(Path.GetTempPath(), "ru-watch-retry-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            File.WriteAllText(Path.Combine(root, "app.txt"), "original");
            var monitor = new WorkspaceExternalChangeMonitor();
            var captures = 0;
            var registry = new WorkspaceWatchRegistry(monitor, captureBaseline: path =>
            {
                if (Interlocked.Increment(ref captures) == 1)
                    throw new IOException("transient");
                return monitor.CaptureExpectedHashes(path);
            });

            using var lease = registry.Acquire(root, _ => Task.FromResult(true));
            await Assert.ThrowsAnyAsync<Exception>(() => lease.Ready);

            await lease.WaitReadyAsync(default).WaitAsync(TimeSpan.FromSeconds(10));

            Assert.Equal(2, Volatile.Read(ref captures));
            Assert.True(lease.Ready.IsCompletedSuccessfully);
            Assert.True(monitor.TryGetExpectedContent(root, "app.txt", out _));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public async Task Peers_waiting_on_one_failure_share_a_single_retry()
    {
        var root = Path.Combine(Path.GetTempPath(), "ru-watch-peer-retry-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var monitor = new WorkspaceExternalChangeMonitor();
            var retryGate = new ManualResetEventSlim();
            var captures = 0;
            var registry = new WorkspaceWatchRegistry(monitor, captureBaseline: path =>
            {
                if (Interlocked.Increment(ref captures) == 1)
                    throw new IOException("transient");
                retryGate.Wait(TimeSpan.FromSeconds(10));
                return monitor.CaptureExpectedHashes(path);
            });

            using var first = registry.Acquire(root, _ => Task.FromResult(true));
            using var second = registry.Acquire(root, _ => Task.FromResult(true));
            await Assert.ThrowsAnyAsync<Exception>(() => first.Ready);

            var firstWait = first.WaitReadyAsync(default);
            var secondWait = second.WaitReadyAsync(default);
            retryGate.Set();
            await Task.WhenAll(firstWait, secondWait).WaitAsync(TimeSpan.FromSeconds(10));

            Assert.Equal(2, Volatile.Read(ref captures));
            Assert.Same(first.Ready, second.Ready);

            // A drive that joins after the retry gets the retried baseline, not the failure.
            using var later = registry.Acquire(root, _ => Task.FromResult(true));
            await later.WaitReadyAsync(default).WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(2, Volatile.Read(ref captures));
        }
        finally { Directory.Delete(root, recursive: true); }
    }
}
