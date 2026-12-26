using System.ComponentModel;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using RuApp.Models;
using RuApp.Services;
using Windows.UI.ViewManagement;

namespace RuApp;

public sealed partial class MainWindow
{
    private const double SessionTitlePulsePeriodSeconds = 1.8;
    private sealed record SessionTitleBinding(SessionInfo Session, Brush Normal);
    private readonly Dictionary<TextBlock, SessionTitleBinding> _sessionTitleBindings = new();
    private readonly HashSet<TextBlock> _pulsingSessionTitles = new();
    private bool _sessionWaveAnimationsEnabled = UiTiming.AnimationsEnabled;
    private UISettings? _sessionMotionSettings;
    private DispatcherQueueTimer? _sessionMotionPoll;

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
        InitializeSidebarMotion();
        RefreshSessionTitleWaves();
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
        _sessionTitleBindings[title] = new(session, title.Foreground);
        session.PropertyChanged += OnSessionWaveStateChanged;
        RefreshSessionTitleWaves();
    }

    private void DetachSessionTitle(TextBlock title)
    {
        if (!_sessionTitleBindings.Remove(title, out var binding)) return;
        binding.Session.PropertyChanged -= OnSessionWaveStateChanged;
        StopTitlePulse(title);
        title.Foreground = binding.Normal;
        RefreshSessionTitleWaves();
    }

    private void OnSessionWaveStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SessionInfo.IsAgentRunning)) RefreshSessionTitleWaves();
    }

    private void RefreshSessionTitleWaves()
    {
        foreach (var (title, binding) in _sessionTitleBindings)
        {
            if (!binding.Session.IsAgentRunning)
            {
                StopTitlePulse(title);
                title.Foreground = binding.Normal;
                continue;
            }

            title.Foreground = (Brush)Application.Current.Resources["RuInfoBrush"];
            if (_sessionWaveAnimationsEnabled && !_closed)
            {
                if (_pulsingSessionTitles.Add(title))
                {
                    CompositionPulse.Start(title, TimeSpan.FromSeconds(SessionTitlePulsePeriodSeconds));
                }
            }
            else
            {
                StopTitlePulse(title);
            }
        }
    }

    private void StopTitlePulse(TextBlock title)
    {
        if (_pulsingSessionTitles.Remove(title)) CompositionPulse.Stop(title);
    }

    private void StopSessionTitleWaves()
    {
        if (_sessionMotionSettings is not null && OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041))
            _sessionMotionSettings.AnimationsEnabledChanged -= OnSessionAnimationsChanged;
        _sessionMotionPoll?.Stop();
        _sessionMotionPoll = null;
        _sessionMotionSettings = null;
        foreach (var (title, binding) in _sessionTitleBindings)
        {
            binding.Session.PropertyChanged -= OnSessionWaveStateChanged;
            StopTitlePulse(title);
            title.Foreground = binding.Normal;
        }
        _sessionTitleBindings.Clear();
        _pulsingSessionTitles.Clear();
    }
}
