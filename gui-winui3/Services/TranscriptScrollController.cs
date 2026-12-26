using System;

namespace RuApp.Services;

/// <summary>The first visible transcript row and its top edge in viewport coordinates.</summary>
public readonly record struct TranscriptAnchor(int Index, double ViewportY);

/// <summary>One observation of the transcript scroll host.</summary>
public readonly record struct TranscriptScrollMetrics(
    double VerticalOffset, double ScrollableHeight, double ViewportHeight);

/// <summary>
/// UI adapter the controller drives. Tests implement this interface with a fake so
/// follow, pin and anchor decisions stay testable without a window.
/// </summary>
public interface ITranscriptScrollHost
{
    bool AnimationsEnabled { get; }
    bool HasTextSelection { get; }
    bool TryGetMetrics(out TranscriptScrollMetrics metrics);
    void ChangeView(double offset);
    void SetPinned(bool pinned);
    bool TryCaptureAnchor(out TranscriptAnchor anchor);
    void RestoreAnchor(TranscriptAnchor? anchor, double fallbackOffset);
    void ScrollToLatest();
}

/// <summary>Frame source the controller subscribes to only while a follow is active.</summary>
public interface ITranscriptFrameSource
{
    void Subscribe(Action<TimeSpan> onFrame);
    void Unsubscribe();
}

/// <summary>
/// Owns the transcript's follow state, tail pin and reading anchor. The only automatic
/// bottom-follow path is an exponential approach driven by the injected frame source;
/// explicit jumps call <see cref="ITranscriptScrollHost.ScrollToLatest"/> directly.
/// </summary>
public sealed class TranscriptScrollController
{
    public const double SmoothingTauSeconds = 0.06;
    private const double SnapEpsilon = 0.5;
    private const double UserScrollAwayEpsilon = 0.5;

    private readonly ITranscriptScrollHost _host;
    private readonly ITranscriptFrameSource _frames;
    private bool _following = true;
    private bool _pinned = true;
    private bool _subscribed;
    private int _pendingLayoutFrames;
    private bool _disposed;
    private TranscriptAnchor? _anchor;

    public TranscriptScrollController(ITranscriptScrollHost host, ITranscriptFrameSource frames)
    {
        _host = host ?? throw new ArgumentNullException(nameof(host));
        _frames = frames ?? throw new ArgumentNullException(nameof(frames));
        // Pin the tail from the start; the host applies it once its panel exists.
        _host.SetPinned(true);
    }

    public bool Following => _following;
    public bool Pinned => _pinned;
    public bool IsAnimating => _subscribed;
    public TranscriptAnchor? Anchor => _anchor;

    /// <summary>
    /// Requests following newly added content. Returns false when the reader has
    /// detached, so the view can offer the new-messages pill.
    /// </summary>
    public bool FollowContent()
    {
        if (_disposed) return true;
        if (!_following) return false;
        if (_host.HasTextSelection)
        {
            // Moving the viewport while text is selected would move or scroll the
            // selection away; keep the reader's place instead.
            Unsubscribe();
            return true;
        }

        // A content update may not have been laid out yet; keep the subscription
        // for one extra frame before concluding the tail is already fully visible.
        _pendingLayoutFrames = 1;
        Subscribe();
        return true;
    }

    /// <summary>Stops automatic following until the reader returns to the bottom or resumes it.</summary>
    public void StopFollowing()
    {
        if (_disposed) return;
        Unsubscribe();
        _following = false;
        ApplyPin(false);
    }

    /// <summary>Re-enables following for a new turn, a pill jump or a session reset.</summary>
    public void ResumeFollowing()
    {
        if (_disposed) return;
        Unsubscribe();
        _following = true;
        _anchor = null;
        ApplyPin(true);
    }

    /// <summary>An explicit instant landing on the latest row: session open or pill click.</summary>
    public void JumpToLatest()
    {
        if (_disposed) return;
        Unsubscribe();
        _following = true;
        _anchor = null;
        ApplyPin(true);
        _host.ScrollToLatest();
    }

    /// <summary>
    /// Observes one scroll-host view change. Intermediate changes come from the
    /// reader dragging the scrollbar, touch panning or an inertia glide; a final
    /// change that lands at the bottom restores following.
    /// </summary>
    /// <returns>True when this change restored following.</returns>
    public bool ObserveViewChanged(bool intermediate, double offset, double maximum)
    {
        if (_disposed || !ChatScrollPolicy.IsConsistent(offset, maximum)) return false;
        if (intermediate)
        {
            if (maximum - offset > UserScrollAwayEpsilon) StopFollowing();
            return false;
        }

        bool wasFollowing = _following;
        bool following = ChatScrollPolicy.FollowAfterViewChange(offset, maximum, _following);
        if (following != _following)
        {
            _following = following;
            ApplyPin(following);
        }
        if (_following && ChatScrollPolicy.IsAtBottom(offset, maximum)) Unsubscribe();
        return !wasFollowing && following;
    }

    /// <summary>Remembers the first visible row so a prepend can restore its place.</summary>
    public void CaptureAnchor()
    {
        if (_disposed) return;
        _anchor = _host.TryCaptureAnchor(out var anchor) ? anchor : null;
    }

    /// <summary>Restores the captured anchor after <paramref name="insertedAbove"/> rows were prepended.</summary>
    public void RestoreCapturedAnchor(int insertedAbove, double fallbackOffset)
    {
        if (_disposed) return;
        TranscriptAnchor? anchor = _anchor is { } saved
            ? saved with { Index = saved.Index + insertedAbove }
            : null;
        _anchor = null;
        _host.RestoreAnchor(anchor, fallbackOffset);
    }

    /// <summary>Moves a specific row to a viewport position, used by the message rail.</summary>
    public void JumpToAnchor(int index, double viewportY, double fallbackOffset)
    {
        if (_disposed) return;
        _anchor = null;
        _host.RestoreAnchor(new TranscriptAnchor(index, viewportY), fallbackOffset);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Unsubscribe();
        _anchor = null;
    }

    private void Subscribe()
    {
        if (_subscribed) return;
        _subscribed = true;
        _frames.Subscribe(OnFrame);
    }

    private void Unsubscribe()
    {
        if (!_subscribed) return;
        _subscribed = false;
        _pendingLayoutFrames = 0;
        _frames.Unsubscribe();
    }

    private void ApplyPin(bool pinned)
    {
        if (_pinned == pinned) return;
        _pinned = pinned;
        _host.SetPinned(pinned);
    }

    private void OnFrame(TimeSpan elapsed)
    {
        if (!_subscribed || _disposed) return;
        if (!_following || _host.HasTextSelection)
        {
            Unsubscribe();
            return;
        }
        if (!_host.TryGetMetrics(out var metrics))
        {
            Unsubscribe();
            return;
        }
        if (!ChatScrollPolicy.IsConsistent(metrics.VerticalOffset, metrics.ScrollableHeight))
            return;

        double maximum = metrics.ScrollableHeight;
        if (maximum <= 0)
        {
            Unsubscribe();
            return;
        }

        double offset = metrics.VerticalOffset;
        double remaining = maximum - offset;
        if (remaining <= ChatScrollPolicy.AtBottomTolerance)
        {
            if (_pendingLayoutFrames > 0)
            {
                _pendingLayoutFrames--;
                return;
            }
            if (remaining > SnapEpsilon) _host.ChangeView(maximum);
            Unsubscribe();
            return;
        }

        _pendingLayoutFrames = 0;
        double next;
        if (!_host.AnimationsEnabled)
        {
            next = maximum;
        }
        else
        {
            next = ChatScrollPolicy.AdvanceFollowOffset(offset, maximum, elapsed.TotalSeconds, SmoothingTauSeconds);
            if (maximum - next <= SnapEpsilon) next = maximum;
        }
        _host.ChangeView(next);
        if (maximum - next <= SnapEpsilon) Unsubscribe();
    }
}
