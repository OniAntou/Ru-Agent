using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace RuApp.Services;

/// <summary>
/// Bounded post-turn reader for Host-generated turn process summaries (ADR 0076).
/// One poller loop per run at a time; stops on a summary, a terminal failure status,
/// exhausted retries, cancellation or when <paramref name="isCurrent"/> turns false.
/// Pure .NET (no WinUI types); callbacks must marshal to the UI thread themselves.
/// </summary>
public sealed class TurnActivitySummaryPoller : IDisposable
{
    private static readonly TimeSpan[] DefaultDelays =
    [
        TimeSpan.FromSeconds(2),
        TimeSpan.FromSeconds(4),
        TimeSpan.FromSeconds(7),
        TimeSpan.FromSeconds(11),
    ];

    private readonly Func<string, CancellationToken, Task<ApiService.RunActivitySummarySnapshot?>> _read;
    private readonly Action<string, string> _apply;
    private readonly TimeSpan[] _delays;
    private readonly object _gate = new();
    private readonly Dictionary<string, CancellationTokenSource> _active = new(StringComparer.Ordinal);
    private bool _disposed;

    public TurnActivitySummaryPoller(
        Func<string, CancellationToken, Task<ApiService.RunActivitySummarySnapshot?>> read,
        Action<string, string> apply,
        TimeSpan[]? retryDelays = null)
    {
        _read = read ?? throw new ArgumentNullException(nameof(read));
        _apply = apply ?? throw new ArgumentNullException(nameof(apply));
        _delays = retryDelays ?? DefaultDelays;
    }

    /// <summary>Starts polling <paramref name="runId"/> once; a second Track for a live loop is a no-op.</summary>
    public void Track(string runId, Func<bool> isCurrent)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(runId);
        ArgumentNullException.ThrowIfNull(isCurrent);

        CancellationTokenSource cts;
        lock (_gate)
        {
            if (_disposed || _active.ContainsKey(runId)) return;
            cts = new CancellationTokenSource();
            _active[runId] = cts;
        }

        _ = RunAsync(runId, cts, isCurrent);
    }

    /// <summary>Cancels in-flight polls (e.g. on session switch) and allows new ones.</summary>
    public void Reset()
    {
        List<CancellationTokenSource> cancelled;
        lock (_gate)
        {
            if (_disposed) return;
            cancelled = new List<CancellationTokenSource>(_active.Values);
            _active.Clear();
        }

        foreach (var cts in cancelled) CancelQuietly(cts);
    }

    private async Task RunAsync(string runId, CancellationTokenSource cts, Func<bool> isCurrent)
    {
        var token = cts.Token;
        try
        {
            for (var attempt = 0; attempt <= _delays.Length; attempt++)
            {
                token.ThrowIfCancellationRequested();
                if (!SafeIsCurrent(isCurrent)) return;

                ApiService.RunActivitySummarySnapshot? snapshot = null;
                try
                {
                    snapshot = await _read(runId, token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    return;
                }
                catch
                {
                    // A transient read failure follows the same bounded retry budget.
                }

                token.ThrowIfCancellationRequested();
                if (!SafeIsCurrent(isCurrent)) return;

                if (snapshot?.Text is { Length: > 0 } text)
                {
                    _apply(runId, text);
                    return;
                }

                if (snapshot?.Status == "failed") return;
                if (attempt == _delays.Length) return;
                await Task.Delay(_delays[attempt], token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Cancelled by Reset/Dispose.
        }
        catch
        {
            // Poller never faults a background Task that nobody awaits.
        }
        finally
        {
            lock (_gate)
            {
                if (_active.TryGetValue(runId, out var current) && ReferenceEquals(current, cts))
                    _active.Remove(runId);
            }
            cts.Dispose();
        }
    }

    private static bool SafeIsCurrent(Func<bool> isCurrent)
    {
        try { return isCurrent(); }
        catch { return false; }
    }

    private static void CancelQuietly(CancellationTokenSource cts)
    {
        try { cts.Cancel(); }
        catch (ObjectDisposedException) { }
    }

    public void Dispose()
    {
        List<CancellationTokenSource> cancelled;
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            cancelled = new List<CancellationTokenSource>(_active.Values);
            _active.Clear();
        }

        foreach (var cts in cancelled) CancelQuietly(cts);
    }
}
