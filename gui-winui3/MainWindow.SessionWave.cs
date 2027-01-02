using System.ComponentModel;
using System.Diagnostics;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using RuApp.Models;
using RuApp.Services;
using Windows.Foundation;
using Windows.UI.ViewManagement;

namespace RuApp;

public sealed partial class MainWindow
{
    private const double SessionWavePeriodSeconds = 1.8;
    private sealed record SessionWaveBinding(SessionInfo Session, Brush Normal, LinearGradientBrush Wave);
    private readonly Dictionary<TextBlock, SessionWaveBinding> _sessionTitleWaves = new();
    private readonly Stopwatch _sessionWaveClock = new();
    private DispatcherQueueTimer? _sessionWaveTimer;
    private bool _sessionWaveAnimationsEnabled = UiTiming.AnimationsEnabled;
    private bool _sessionWaveWindowVisible = true;
    private Windows.UI.Color? _sessionWaveInkColor;
    private UISettings? _sessionMotionSettings;
    private DispatcherQueueTimer? _sessionMotionPoll;

    private void SetSessionWaveWindowVisible(bool visible)
    {
        if (_sessionWaveWindowVisible == visible) return;
        _sessionWaveWindowVisible = visible;
        RefreshSessionTitleWaves();
    }

    private void InvalidateSessionWaveThemeColor() => _sessionWaveInkColor = null;

    private void InitializeSessionTitleMotion()
    {
        _sessionMotionSettings = new UISettings();
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041))
        {
            _sessionMotionSettings.AnimationsEnabledChanged += OnSessionAnimationsChanged;
        }
        else
        {
            // The app also supports older Windows builds without this event.
            _sessionMotionPoll = DispatcherQueue.CreateTimer();
            _sessionMotionPoll.Interval = TimeSpan.FromSeconds(1);
            _sessionMotionPoll.Tick += (_, _) => RefreshSessionMotionPreference();
            _sessionMotionPoll.Start();
        }
        _sessionWaveAnimationsEnabled = _sessionMotionSettings.AnimationsEnabled;
        RefreshSessionTitleWaves();
    }

    private void OnSessionAnimationsChanged(UISettings sender, object args)
    {
        // Windows delivers preference changes off the window dispatcher. Read the
        // latest value on delivery so queued changes cannot restore an older one.
        DispatcherQueue.TryEnqueue(RefreshSessionMotionPreference);
    }

    private void RefreshSessionMotionPreference()
    {
        if (_closed || _sessionMotionSettings is null) return;
        bool enabled = _sessionMotionSettings.AnimationsEnabled;
        if (enabled == _sessionWaveAnimationsEnabled) return;
        _sessionWaveAnimationsEnabled = enabled;
        if (!enabled) ResetSidebarRowMotion();
        RefreshSessionTitleWaves();
        RefreshSessionTitleMarquees();
    }

    private void OnSessionTitleLoaded(object sender, RoutedEventArgs e) => AttachSessionTitle((TextBlock)sender);
    private void OnSessionTitleUnloaded(object sender, RoutedEventArgs e) => DetachSessionTitle((TextBlock)sender);
    private void OnSessionTitleDataContextChanged(FrameworkElement sender, DataContextChangedEventArgs e)
    {
        if (sender is TextBlock { IsLoaded: true } title) AttachSessionTitle(title);
    }

    private void AttachSessionTitle(TextBlock title)
    {
        DetachSessionTitle(title);
        if (_closed || title.DataContext is not SessionInfo session) return;
        var gradient = new LinearGradientBrush { StartPoint = new Point(0, 0.5), EndPoint = new Point(1, 0.5) };
        for (int index = 0; index < 5; index++) gradient.GradientStops.Add(new GradientStop { Offset = index / 4.0 });
        _sessionTitleWaves[title] = new(session, title.Foreground, gradient);
        session.PropertyChanged += OnSessionWaveStateChanged;
        RefreshSessionTitleWaves();
    }

    private void DetachSessionTitle(TextBlock title)
    {
        if (!_sessionTitleWaves.Remove(title, out var binding)) return;
        binding.Session.PropertyChanged -= OnSessionWaveStateChanged;
        title.Foreground = binding.Normal;
        RefreshSessionTitleWaves();
    }

    private void OnSessionWaveStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SessionInfo.IsAgentRunning)) RefreshSessionTitleWaves();
    }

    private void RefreshSessionTitleWaves()
    {
        bool animate = false;
        _sessionWaveInkColor = null;
        foreach (var (title, binding) in _sessionTitleWaves)
        {
            title.Foreground = binding.Session.IsAgentRunning
                ? _sessionWaveAnimationsEnabled ? binding.Wave : (Brush)Application.Current.Resources["RuInfoBrush"]
                : binding.Normal;
            animate |= binding.Session.IsAgentRunning;
        }
        if (!animate || !_sessionWaveAnimationsEnabled || !_sessionWaveWindowVisible || _closed)
        {
            _sessionWaveTimer?.Stop();
            _sessionWaveClock.Reset();
            return;
        }
        if (_sessionWaveTimer is null)
        {
            _sessionWaveTimer = DispatcherQueue.CreateTimer();
            _sessionWaveTimer.Interval = UiTiming.WaveFrame;
            _sessionWaveTimer.Tick += OnSessionWaveTick;
        }
        if (!_sessionWaveTimer.IsRunning)
        {
            _sessionWaveClock.Restart();
            _sessionWaveTimer.Start();
        }
        PaintSessionTitleWaves();
    }

    private void OnSessionWaveTick(DispatcherQueueTimer sender, object args) => PaintSessionTitleWaves();

    private void PaintSessionTitleWaves()
    {
        if (!_sessionWaveWindowVisible) return;
        double phase = (_sessionWaveClock.Elapsed.TotalSeconds / SessionWavePeriodSeconds) % 1.0;
        double center = -0.35 + 1.70 * phase;
        var color = _sessionWaveInkColor ??= ((SolidColorBrush)Application.Current.Resources["RuInkBrush"]).Color;
        foreach (var (title, binding) in _sessionTitleWaves)
        {
            if (!binding.Session.IsAgentRunning || title.XamlRoot is null || title.ActualWidth <= 0) continue;
            foreach (var stop in binding.Wave.GradientStops)
                stop.Color = AgentActivityPalette.SampleSidebarAuroraColor(stop.Offset, center, color);
        }
    }

    private void StopSessionTitleWaves()
    {
        if (_sessionMotionSettings is not null && OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041))
            _sessionMotionSettings.AnimationsEnabledChanged -= OnSessionAnimationsChanged;
        _sessionMotionPoll?.Stop();
        _sessionMotionPoll = null;
        _sessionMotionSettings = null;
        _sessionWaveTimer?.Stop();
        if (_sessionWaveTimer is not null) _sessionWaveTimer.Tick -= OnSessionWaveTick;
        _sessionWaveTimer = null;
        _sessionWaveClock.Reset();
        foreach (var (title, binding) in _sessionTitleWaves)
        {
            binding.Session.PropertyChanged -= OnSessionWaveStateChanged;
            title.Foreground = binding.Normal;
        }
        _sessionTitleWaves.Clear();
        StopSessionTitleMarquees();
    }
}
