using System.Diagnostics;
using RuAgent.Protocol;

namespace RuAgent.Broker.Tools.Computer;

/// <summary>
/// Ru yields to the user. Foreground input waits for the user to stop (ADR 0067 decision 1), and
/// input to an app fails when the user acted in that app since Ru last observed it (ADR 0068
/// decision 1). The activity watch runs while a run controls the desktop: it starts with the run's
/// first action and stops when control is released or after <see cref="OwnerIdleTimeout"/>
/// without an action.
/// </summary>
public sealed partial class ComputerUseService
{
    private bool _activityRunning;
    private ITimer? _idleTimer;

    // Where the watch stood when this run first started it, and for each process when Ru last
    // observed one of its windows. After an idle restart both belong to an older generation, so
    // every app counts as touched until it is observed again.
    private ActivityMark? _runMark;
    private readonly Dictionary<int, ActivityMark> _observedAt = [];

    // Apps that received input during this run, so a later minimized window can be read as the
    // user asking Ru to stop there (ADR 0068 decision 3).
    private readonly HashSet<string> _actedApps = new(StringComparer.Ordinal);

    /// <summary>Starts the watch when it is not running; the caller holds <c>_gate</c>.</summary>
    private bool EnsureWatch()
    {
        if (!_activityRunning) _activityRunning = _activity.Start();
        if (_activityRunning && _runMark is null) _runMark = _activity.Mark();
        return _activityRunning;
    }

    /// <summary>The watch's position before an observation reads the screen, or null when it is not reporting.</summary>
    private ActivityMark? ObservationMark()
    {
        lock (_gate) return EnsureWatch() ? _activity.Mark() : null;
    }

    /// <summary>
    /// Records that Ru observed these processes' windows as they were at <paramref name="mark"/>.
    /// Returns whether the user acted in any of them since the previous observation, for the
    /// result's <c>user_acted</c>.
    /// </summary>
    private bool Observed(ActivityMark? mark, IEnumerable<int> processes)
    {
        if (mark is not { } now) return false;
        var acted = false;
        lock (_gate)
        {
            foreach (var process in processes.Distinct())
            {
                var baseline = _observedAt.TryGetValue(process, out var seen) ? seen : _runMark;
                if (baseline is { } since && _activity.ActedSince((uint)process, since) == true) acted = true;
                _observedAt[process] = now;
            }
        }

        return acted;
    }

    /// <summary>
    /// Fails before any input when the user acted in the target's app since Ru last observed it, or
    /// when the watch cannot tell (ADR 0068 decision 1). A new screenshot or inspect of the app
    /// clears the check, because the model then works from what the user left.
    /// </summary>
    private void RequireUserAway(DesktopWindow target)
    {
        lock (_gate)
        {
            var acted = UserActedSinceLook(target) ?? throw ActivityUnavailable();
            if (acted)
                throw new ComputerUseException("computer_user_in_window",
                    $"The user typed or clicked in {target.AppName} since you last looked at it, so nothing was sent. Take a new " +
                    $"screenshot or inspect of {target.AppName} and continue from what they left: do not redo what they changed, " +
                    "closed or undid, and ask the user before changing what they are working on.");
            _actedApps.Add(target.AppName);
        }
    }

    /// <summary>
    /// Whether the user typed or clicked in the target's app since Ru last observed it, or since the
    /// run started when it never did; null when the watch cannot tell. Moves no baseline.
    /// </summary>
    private bool? UserActedSinceLook(DesktopWindow target)
    {
        lock (_gate)
        {
            if (!EnsureWatch()) return null;
            var baseline = _observedAt.TryGetValue(target.ProcessId, out var seen) ? seen : _runMark;
            return baseline is { } since ? _activity.ActedSince((uint)target.ProcessId, since) : null;
        }
    }

    /// <summary>Whether the run sent input to the app, for the minimized-window hint.</summary>
    private bool ActedIn(string app)
    {
        lock (_gate) return _actedApps.Contains(app);
    }

    /// <summary>
    /// Waits until the user has not used the keyboard or mouse for
    /// <see cref="ComputerLimits.UserQuietMilliseconds"/>, at most
    /// <see cref="ComputerLimits.UserQuietWaitMilliseconds"/>. Called once before each foreground
    /// action that takes the user's pointer, keyboard queue or foreground, before its first event.
    /// </summary>
    private void AwaitUserQuiet(CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (!EnsureWatch()) throw ActivityUnavailable();
        }

        var waited = Stopwatch.StartNew();
        while (true)
        {
            var quiet = _activity.QuietMilliseconds() ?? throw ActivityUnavailable();
            if (quiet >= ComputerLimits.UserQuietMilliseconds) return;
            var left = ComputerLimits.UserQuietWaitMilliseconds - waited.ElapsedMilliseconds;
            if (left <= 0)
                throw new ComputerUseException("computer_user_active",
                    "The user is using the mouse or keyboard right now, so no foreground input was sent. Use mode=background " +
                    "with app, set_value, or ask the user; do not retry in a loop.");
            cancellationToken.WaitHandle.WaitOne(TimeSpan.FromMilliseconds(Math.Min(left, ComputerLimits.UserQuietMilliseconds - quiet)));
            cancellationToken.ThrowIfCancellationRequested();
        }
    }

    private static ComputerUseException ActivityUnavailable() => new("computer_activity_unavailable",
        "Ru cannot tell whether the user is using the mouse or keyboard, so no input was sent. Observation still works; " +
        "ask the user to do the step, or try again later.");

    /// <summary>Stops the activity watch; the caller holds <c>_gate</c>.</summary>
    private void StopActivity()
    {
        if (!_activityRunning) return;
        _activityRunning = false;
        _activity.Stop();
    }

    /// <summary>Forgets the run's watch marks when it releases the desktop; the caller holds <c>_gate</c>.</summary>
    private void ForgetActivity()
    {
        StopActivity();
        _runMark = null;
        _observedAt.Clear();
        _actedApps.Clear();
    }

    /// <summary>Re-arms the idle check after an action; the caller holds <c>_gate</c>.</summary>
    private void ArmIdleTimer()
    {
        if (!_activityRunning) return;
        _idleTimer ??= _time.CreateTimer(_ => OnIdle(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        _idleTimer.Change(OwnerIdleTimeout, Timeout.InfiniteTimeSpan);
    }

    private void OnIdle()
    {
        lock (_gate)
        {
            if (_inFlight is null && _time.GetUtcNow() - _ownerLastUse >= OwnerIdleTimeout) StopActivity();
        }
    }
}
