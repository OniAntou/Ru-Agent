using System.Diagnostics;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media.Animation;
using RuApp.Services;

namespace RuApp.Controls;

public sealed partial class WelcomeOverlay
{
    public const double ExitMilliseconds = 180;
    private static readonly TimeSpan StatusDelay = TimeSpan.FromSeconds(2);
    private readonly Stopwatch _clock = new();
    private DispatcherQueueTimer? _watchTimer;
    private Storyboard? _exitAnimation;
    private TaskCompletionSource<bool>? _exitCompletion;

    private void OnLoaded(object sender, RoutedEventArgs args)
    {
        if (_disposed || _isDismissed) return;
        BindViewportRoot();
        if (_isReady)
        {
            if (_hasError) _continueButton.Focus(FocusState.Programmatic);
            return;
        }
        _clock.Start();
        StartBrandLoop();
        _watchTimer ??= DispatcherQueue.CreateTimer();
        _watchTimer.Interval = TimeSpan.FromMilliseconds(250);
        _watchTimer.Tick -= OnWatchTick;
        _watchTimer.Tick += OnWatchTick;
        _watchTimer.Start();
    }

    private void OnWatchTick(DispatcherQueueTimer sender, object args)
    {
        if (_disposed || _isDismissed || _isReady) { sender.Stop(); return; }
        if (UiTiming.AnimationsEnabled) StartBrandLoop();
        else StopBrandMotion();
        if (_clock.Elapsed >= StatusDelay) _statusLabel.Opacity = 1;
        if (_clock.Elapsed >= TimeSpan.FromSeconds(8)) _slowHint.Visibility = Visibility.Visible;
    }

    private Task PlayExitAsync()
    {
        if (_isDismissed || _disposed) return Task.CompletedTask;
        if (_exitCompletion is not null) return _exitCompletion.Task;
        _exitCompletion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _watchTimer?.Stop();
        _clock.Stop();
        if (!UiTiming.AnimationsEnabled || !IsLoaded)
        {
            CompleteDismiss();
            return _exitCompletion.Task;
        }
        var fade = new DoubleAnimation { To = 0, Duration = TimeSpan.FromMilliseconds(ExitMilliseconds) };
        Storyboard.SetTarget(fade, this);
        Storyboard.SetTargetProperty(fade, "Opacity");
        var animation = new Storyboard();
        animation.Children.Add(fade);
        animation.Completed += (_, _) =>
        {
            if (ReferenceEquals(_exitAnimation, animation)) CompleteDismiss();
        };
        _exitAnimation = animation;
        animation.Begin();
        return _exitCompletion.Task;
    }

    private void CompleteDismiss()
    {
        if (_isDismissed) return;
        _isDismissed = true;
        StopBrandMotion();
        _exitAnimation?.Stop();
        _exitAnimation = null;
        Visibility = Visibility.Collapsed;
        _exitCompletion?.TrySetResult(true);
        Dismissed?.Invoke(this, EventArgs.Empty);
    }

    private void OnUnloaded(object sender, RoutedEventArgs args)
    {
        UnbindViewportRoot();
        _watchTimer?.Stop();
        _clock.Stop();
        StopBrandMotion();
        if (_exitCompletion is not null) CompleteDismiss();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        UnbindViewportRoot();
        _watchTimer?.Stop();
        if (_watchTimer is not null) _watchTimer.Tick -= OnWatchTick;
        _watchTimer = null;
        _clock.Stop();
        StopBrandMotion();
        CompleteDismiss();
    }
}
