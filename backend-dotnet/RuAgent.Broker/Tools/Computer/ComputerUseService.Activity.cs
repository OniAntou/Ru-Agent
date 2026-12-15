using System.Diagnostics;
using RuAgent.Protocol;

namespace RuAgent.Broker.Tools.Computer;

/// <summary>
/// Foreground input waits for the user to stop (ADR 0067 decision 1). The activity watch runs
/// only while a run controls the desktop: it starts on that run's first gated action and stops
/// when control is released or after <see cref="OwnerIdleTimeout"/> without an action.
/// </summary>
public sealed partial class ComputerUseService
{
    private bool _activityRunning;
    private ITimer? _idleTimer;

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
            if (!_activityRunning)
            {
                if (!_activity.Start()) throw ActivityUnavailable();
                _activityRunning = true;
            }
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
        "Ru cannot tell whether the user is using the mouse or keyboard, so foreground input stays off. " +
        "Use mode=background with app, or set_value.");

    /// <summary>Stops the activity watch; the caller holds <c>_gate</c>.</summary>
    private void StopActivity()
    {
        if (!_activityRunning) return;
        _activityRunning = false;
        _activity.Stop();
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
