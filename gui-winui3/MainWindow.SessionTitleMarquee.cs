using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using RuApp.Models;
using RuApp.Services;
using Windows.Foundation;

namespace RuApp;

public sealed partial class MainWindow
{
    private sealed class SessionTitleMarqueeState
    {
        public SessionTitleMarqueeState(Grid viewport, TextBlock title, FrameworkElement? row)
        {
            Viewport = viewport;
            Title = title;
            Row = row;
        }

        public Grid Viewport { get; }
        public TextBlock Title { get; }
        public FrameworkElement? Row { get; }
        public TranslateTransform? Transform;
        public Storyboard? Storyboard;
        public DispatcherQueueTimer? HoverTimer;
        public bool PointerInside;
        public bool IsScrolling;
        public bool TooltipSuppressed;
        public object? SavedTooltip;
        public double TitleWidth;
        public double Overflow;
        public SessionInfo? Session;
        public PropertyChangedEventHandler? SessionPropertyChanged;
    }

    private readonly Dictionary<Grid, SessionTitleMarqueeState> _sessionTitleMarquees = new();
    private const double SessionTitleClipOverscan = 2;

    private void SessionTitleViewport_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is Grid viewport) AttachSessionTitleMarquee(viewport);
    }

    private void SessionTitleViewport_Unloaded(object sender, RoutedEventArgs e)
    {
        if (sender is Grid viewport) DetachSessionTitleMarquee(viewport);
    }

    private void SessionTitleViewport_DataContextChanged(FrameworkElement sender, DataContextChangedEventArgs e)
    {
        if (sender is not Grid viewport
            || !viewport.IsLoaded
            || !_sessionTitleMarquees.TryGetValue(viewport, out var state)) return;

        var session = viewport.DataContext as SessionInfo;
        if (ReferenceEquals(state.Session, session)) return;

        // Bind before stopping so restoring a suppressed tooltip uses the incoming
        // session, not the row's previous owner. A row recycled under a stationary
        // pointer re-arms the marquee once the new title binding has landed.
        BindSessionTitleMarqueeSession(state, session);
        StopSessionTitleMarquee(state);
        if (state.PointerInside)
        {
            viewport.DispatcherQueue.TryEnqueue(() =>
            {
                if (!_sessionTitleMarquees.TryGetValue(viewport, out var current)
                    || !ReferenceEquals(current, state)
                    || !ReferenceEquals(state.Session, session)
                    || !state.PointerInside) return;
                ScheduleSessionTitleMarquee(state);
            });
        }
    }

    private void SessionTitleViewport_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (sender is not Grid viewport) return;
        UpdateSessionTitleClip(viewport);
        bool tracked = _sessionTitleMarquees.TryGetValue(viewport, out var state);
        if (FindSessionTitle(viewport) is { } title && state?.IsScrolling != true)
            FitSessionTitleToSlot(viewport, title);
        if (tracked && state!.PointerInside)
            RefreshSessionTitleMarqueeLayout(state);
    }

    // A Canvas reports no desired size, so it takes its height from the title to stay centred.
    private void SessionTitleText_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (sender is TextBlock { Parent: Canvas track }) track.Height = e.NewSize.Height;
    }

    private static TextBlock? FindSessionTitle(Grid viewport) =>
        viewport.Children.OfType<Canvas>().FirstOrDefault()?.Children.OfType<TextBlock>().FirstOrDefault();

    // A Canvas offers its child unlimited width; the ellipsis at rest needs the slot's width.
    private static void FitSessionTitleToSlot(Grid viewport, TextBlock title)
    {
        if (viewport.ActualWidth > 0) title.MaxWidth = viewport.ActualWidth;
    }

    private void SessionTitle_PointerEntered(object sender, PointerRoutedEventArgs e)
    {
        if (sender is not Grid viewport) return;
        if (!_sessionTitleMarquees.TryGetValue(viewport, out var state))
        {
            AttachSessionTitleMarquee(viewport);
            if (!_sessionTitleMarquees.TryGetValue(viewport, out state)) return;
        }
        state.PointerInside = true;
        ScheduleSessionTitleMarquee(state);
    }

    private void SessionTitle_PointerExited(object sender, PointerRoutedEventArgs e)
    {
        if (sender is not Grid viewport || !_sessionTitleMarquees.TryGetValue(viewport, out var state)) return;
        state.PointerInside = false;
        StopSessionTitleMarquee(state);
    }

    private void AttachSessionTitleMarquee(Grid viewport)
    {
        DetachSessionTitleMarquee(viewport);
        if (_closed) return;
        if (FindSessionTitle(viewport) is not { } title) return;

        // The row is the first Grid ancestor: its tooltip is silenced while the title
        // scrolls, so the tooltip cannot pop over the moving text and repeat it.
        FrameworkElement? row = null;
        for (DependencyObject? node = VisualTreeHelper.GetParent(viewport); node is not null; node = VisualTreeHelper.GetParent(node))
        {
            if (node is Grid ancestor) { row = ancestor; break; }
        }

        var state = new SessionTitleMarqueeState(viewport, title, row);
        _sessionTitleMarquees[viewport] = state;
        BindSessionTitleMarqueeSession(state, viewport.DataContext as SessionInfo);
        UpdateSessionTitleClip(viewport);
        FitSessionTitleToSlot(viewport, title);
    }

    private void DetachSessionTitleMarquee(Grid viewport)
    {
        if (!_sessionTitleMarquees.Remove(viewport, out var state)) return;
        StopSessionTitleMarquee(state);
        UnbindSessionTitleMarqueeSession(state);
        state.Title.RenderTransform = null;
        state.Transform = null;
    }

    private void BindSessionTitleMarqueeSession(SessionTitleMarqueeState state, SessionInfo? session)
    {
        UnbindSessionTitleMarqueeSession(state);
        state.Session = session;
        if (session is null) return;
        PropertyChangedEventHandler handler = (_, args) =>
        {
            if (args.PropertyName == nameof(SessionInfo.Title))
            {
                // x:Bind applies the new title after PropertyChanged returns; measure on the next turn.
                state.Viewport.DispatcherQueue.TryEnqueue(() => RefreshSessionTitleAfterTitleChange(state));
            }
            if (args.PropertyName == nameof(SessionInfo.TooltipText))
            {
                // x:Bind can repopulate the row tooltip while the title is still scrolling.
                state.Viewport.DispatcherQueue.TryEnqueue(() =>
                {
                    if (!_sessionTitleMarquees.TryGetValue(state.Viewport, out var current)
                        || !ReferenceEquals(current, state)) return;
                    if (state.TooltipSuppressed && state.Row is not null)
                        ToolTipService.SetToolTip(state.Row, null);
                });
            }
        };
        state.SessionPropertyChanged = handler;
        session.PropertyChanged += handler;
    }

    private static void UnbindSessionTitleMarqueeSession(SessionTitleMarqueeState state)
    {
        if (state.Session is not null && state.SessionPropertyChanged is not null)
            state.Session.PropertyChanged -= state.SessionPropertyChanged;
        state.SessionPropertyChanged = null;
        state.Session = null;
    }

    private void RefreshSessionTitleAfterTitleChange(SessionTitleMarqueeState state)
    {
        if (!_sessionTitleMarquees.TryGetValue(state.Viewport, out var current)
            || !ReferenceEquals(current, state)
            || !state.PointerInside) return;
        RefreshSessionTitleMarqueeLayout(state);
    }

    private void ScheduleSessionTitleMarquee(SessionTitleMarqueeState state)
    {
        if (_closed || !_sessionWaveAnimationsEnabled || !state.PointerInside)
        {
            StopSessionTitleMarquee(state);
            return;
        }
        if (state.Viewport.ActualWidth <= 0) return;

        double measured = MeasureSessionTitleWidth(state.Title);
        if (!SessionTitleMarqueePlan.NeedsScroll(measured, state.Viewport.ActualWidth))
        {
            StopSessionTitleMarquee(state);
            return;
        }

        UpdateSessionTitleMarqueeMetrics(state, measured);
        SetSessionTitleTooltipSuppressed(state, true);
        if (state.IsScrolling)
        {
            PlaySessionTitleMarquee(state);
            return;
        }
        StartSessionTitleHoverTimer(state);
    }

    private void StartSessionTitleHoverTimer(SessionTitleMarqueeState state)
    {
        if (state.HoverTimer is null)
        {
            var timer = state.Viewport.DispatcherQueue.CreateTimer();
            timer.IsRepeating = false;
            timer.Tick += (_, _) => OnSessionTitleHoverDelayElapsed(state);
            state.HoverTimer = timer;
        }
        state.HoverTimer.Stop();
        state.HoverTimer.Interval = TimeSpan.FromMilliseconds(SessionTitleMarqueePlan.HoverDelayMilliseconds);
        state.HoverTimer.Start();
    }

    private void OnSessionTitleHoverDelayElapsed(SessionTitleMarqueeState state)
    {
        if (!_sessionTitleMarquees.TryGetValue(state.Viewport, out var current)
            || !ReferenceEquals(current, state)
            || _closed
            || !_sessionWaveAnimationsEnabled
            || !state.PointerInside) return;
        if (state.Viewport.ActualWidth <= 0) return;

        double measured = MeasureSessionTitleWidth(state.Title);
        if (!SessionTitleMarqueePlan.NeedsScroll(measured, state.Viewport.ActualWidth))
        {
            StopSessionTitleMarquee(state);
            return;
        }
        UpdateSessionTitleMarqueeMetrics(state, measured);
        PlaySessionTitleMarquee(state);
    }

    private void RefreshSessionTitleMarqueeLayout(SessionTitleMarqueeState state)
    {
        if (_closed || !_sessionWaveAnimationsEnabled || !state.PointerInside)
        {
            StopSessionTitleMarquee(state);
            return;
        }
        if (state.Viewport.ActualWidth <= 0) return;

        double measured = MeasureSessionTitleWidth(state.Title);
        if (!SessionTitleMarqueePlan.NeedsScroll(measured, state.Viewport.ActualWidth))
        {
            StopSessionTitleMarquee(state);
            return;
        }
        bool changed = UpdateSessionTitleMarqueeMetrics(state, measured);
        SetSessionTitleTooltipSuppressed(state, true);
        if (state.IsScrolling)
        {
            // A periodic sidebar render must not restart an animation whose geometry
            // is unchanged; only a genuine width/title change replays from the start.
            if (changed) PlaySessionTitleMarquee(state);
        }
        else if (state.HoverTimer?.IsRunning != true)
        {
            StartSessionTitleHoverTimer(state);
        }
    }

    private static bool UpdateSessionTitleMarqueeMetrics(SessionTitleMarqueeState state, double measuredWidth)
    {
        // One extra pixel keeps the last glyph inside the clip after layout rounding.
        double titleWidth = Math.Ceiling(measuredWidth) + 1;
        double overflow = Math.Max(0, titleWidth - state.Viewport.ActualWidth);
        bool changed = state.TitleWidth != titleWidth || state.Overflow != overflow;
        state.TitleWidth = titleWidth;
        state.Overflow = overflow;
        return changed;
    }

    private void PlaySessionTitleMarquee(SessionTitleMarqueeState state)
    {
        if (_closed || !_sessionWaveAnimationsEnabled || !state.PointerInside)
        {
            StopSessionTitleMarquee(state);
            return;
        }
        var frames = SessionTitleMarqueePlan.KeyFrames(state.Overflow);
        if (frames.Count == 0)
        {
            StopSessionTitleMarquee(state);
            return;
        }

        state.HoverTimer?.Stop();
        state.Storyboard?.Stop();
        UpdateSessionTitleClip(state.Viewport);
        SetSessionTitleTooltipSuppressed(state, true);
        state.Title.TextTrimming = TextTrimming.None;
        state.Title.ClearValue(FrameworkElement.MaxWidthProperty);
        state.Transform ??= new TranslateTransform();
        state.Transform.X = 0;
        state.Title.RenderTransform = state.Transform;

        var animation = new DoubleAnimationUsingKeyFrames { RepeatBehavior = RepeatBehavior.Forever };
        foreach (var frame in frames)
        {
            animation.KeyFrames.Add(new LinearDoubleKeyFrame
            {
                KeyTime = KeyTime.FromTimeSpan(TimeSpan.FromSeconds(frame.Seconds)),
                Value = frame.OffsetX,
            });
        }
        Storyboard.SetTarget(animation, state.Transform);
        Storyboard.SetTargetProperty(animation, "X");
        var storyboard = new Storyboard();
        storyboard.Children.Add(animation);
        state.Storyboard = storyboard;
        state.IsScrolling = true;
        try
        {
            storyboard.Begin();
        }
        catch (Exception error)
        {
            GuiDiagnosticWriter.AppendTraceLine($"[MainWindow] Session title marquee failed: {error.GetType().Name}");
            StopSessionTitleMarquee(state);
        }
    }

    private static void StopSessionTitleMarquee(SessionTitleMarqueeState state)
    {
        state.HoverTimer?.Stop();
        state.Storyboard?.Stop();
        state.Storyboard = null;
        state.IsScrolling = false;
        state.TitleWidth = 0;
        state.Overflow = 0;
        if (state.Transform is not null)
        {
            state.Transform.X = 0;
            state.Title.RenderTransform = null;
        }
        state.Title.TextTrimming = TextTrimming.CharacterEllipsis;
        FitSessionTitleToSlot(state.Viewport, state.Title);
        SetSessionTitleTooltipSuppressed(state, false);
    }

    private static void SetSessionTitleTooltipSuppressed(SessionTitleMarqueeState state, bool suppressed)
    {
        if (suppressed == state.TooltipSuppressed || state.Row is null) return;
        if (suppressed)
        {
            state.SavedTooltip = state.Row.GetValue(ToolTipService.ToolTipProperty);
            state.TooltipSuppressed = true;
            ToolTipService.SetToolTip(state.Row, null);
            return;
        }
        state.TooltipSuppressed = false;
        ToolTipService.SetToolTip(state.Row, state.Session?.TooltipText ?? state.SavedTooltip);
        state.SavedTooltip = null;
    }

    private static void UpdateSessionTitleClip(Grid viewport)
    {
        if (viewport.ActualWidth <= 0 || viewport.ActualHeight <= 0) return;
        // Horizontal bounds stay exact so the sliding text never paints over the
        // clock or actions; a little vertical slack keeps tall diacritics whole.
        var rect = new Rect(0, -SessionTitleClipOverscan, viewport.ActualWidth,
            viewport.ActualHeight + SessionTitleClipOverscan * 2);
        if (viewport.Clip is RectangleGeometry geometry) geometry.Rect = rect;
        else viewport.Clip = new RectangleGeometry { Rect = rect };
    }

    private static double MeasureSessionTitleWidth(TextBlock title)
    {
        if (string.IsNullOrEmpty(title.Text)) return 0;
        // TextTrimming hides the unrendered width, so measure a detached twin with
        // the title's current typography instead of trusting its laid-out width.
        var probe = new TextBlock
        {
            Text = title.Text,
            FontFamily = title.FontFamily,
            FontSize = title.FontSize,
            FontStyle = title.FontStyle,
            FontWeight = title.FontWeight,
            FontStretch = title.FontStretch,
            CharacterSpacing = title.CharacterSpacing,
            TextWrapping = TextWrapping.NoWrap,
            TextTrimming = TextTrimming.None,
            FlowDirection = title.FlowDirection,
            Language = title.Language,
        };
        probe.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return probe.DesiredSize.Width;
    }

    private void RefreshSessionTitleMarquees()
    {
        if (_closed)
        {
            StopSessionTitleMarquees();
            return;
        }
        foreach (var state in _sessionTitleMarquees.Values.ToList())
        {
            if (!_sessionWaveAnimationsEnabled || !state.PointerInside) StopSessionTitleMarquee(state);
            else RefreshSessionTitleMarqueeLayout(state);
        }
    }

    private void StopSessionTitleMarquees()
    {
        foreach (var state in _sessionTitleMarquees.Values.ToList())
        {
            StopSessionTitleMarquee(state);
            UnbindSessionTitleMarqueeSession(state);
        }
        _sessionTitleMarquees.Clear();
    }
}
