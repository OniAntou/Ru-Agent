using RuApp.Services;
using Windows.System;
using Xunit;

namespace RuApp.Tests;

public sealed class TranscriptScrollControllerTests
{
    private const double Tolerance = 1e-6;

    [Fact]
    public void Follow_content_schedules_frames_and_unsubscribes_at_the_bottom()
    {
        var host = new FakeHost { Offset = 0, Maximum = 600 };
        var frames = new FakeFrames();
        var controller = new TranscriptScrollController(host, frames);

        Assert.True(controller.Following);
        Assert.True(controller.Pinned);
        Assert.Equal(new[] { true }, host.PinChanges);

        Assert.True(controller.FollowContent());
        Assert.True(frames.IsSubscribed);
        Assert.Empty(host.Changes);

        frames.Fire(TimeSpan.FromMilliseconds(16));
        Assert.Single(host.Changes);
        double expected = ChatScrollPolicy.AdvanceFollowOffset(
            0, 600, 0.016, TranscriptScrollController.SmoothingTauSeconds);
        Assert.InRange(host.Changes[0], expected - Tolerance, expected + Tolerance);
        Assert.True(frames.IsSubscribed);

        for (int index = 0; index < 120 && frames.IsSubscribed; index++)
            frames.Fire(TimeSpan.FromMilliseconds(16));

        Assert.False(frames.IsSubscribed);
        Assert.False(controller.IsAnimating);
        Assert.Equal(600, host.Changes[^1], 6);
        Assert.Equal(600, host.Offset, 6);
        Assert.Equal(1, frames.UnsubscribeCount);
    }

    [Fact]
    public void Exponential_follow_is_independent_of_frame_rate()
    {
        double tau = TranscriptScrollController.SmoothingTauSeconds;
        Assert.InRange(tau, 0.03, 0.12);

        double oneStep = ChatScrollPolicy.AdvanceFollowOffset(0, 1000, 0.5, tau);
        double at60 = 0;
        for (int frame = 0; frame < 30; frame++)
            at60 = ChatScrollPolicy.AdvanceFollowOffset(at60, 1000, 1.0 / 60.0, tau);
        double at144 = 0;
        for (int frame = 0; frame < 72; frame++)
            at144 = ChatScrollPolicy.AdvanceFollowOffset(at144, 1000, 1.0 / 144.0, tau);

        Assert.InRange(Math.Abs(at60 - oneStep), 0, 1e-6);
        Assert.InRange(Math.Abs(at144 - oneStep), 0, 1e-6);
        Assert.True(oneStep > 990);
        Assert.Equal(1000, ChatScrollPolicy.AdvanceFollowOffset(1000, 1000, 0.016, tau));
    }

    [Fact]
    public void Disabled_animations_jump_directly_in_the_next_frame()
    {
        var host = new FakeHost { Offset = 0, Maximum = 500, AnimationsEnabled = false };
        var frames = new FakeFrames();
        var controller = new TranscriptScrollController(host, frames);

        Assert.True(controller.FollowContent());
        Assert.True(frames.IsSubscribed);
        frames.Fire(TimeSpan.FromMilliseconds(16));

        Assert.Equal(new[] { 500d }, host.Changes);
        Assert.Equal(500, host.Offset);
        Assert.False(frames.IsSubscribed);
    }

    [Fact]
    public void Stop_following_unsubscribes_unpins_and_ignores_new_content()
    {
        var host = new FakeHost { Offset = 100, Maximum = 900 };
        var frames = new FakeFrames();
        var controller = new TranscriptScrollController(host, frames);

        controller.FollowContent();
        Assert.True(frames.IsSubscribed);
        controller.StopFollowing();

        Assert.False(controller.Following);
        Assert.False(controller.Pinned);
        Assert.False(frames.IsSubscribed);
        Assert.Equal(new[] { true, false }, host.PinChanges);
        Assert.Empty(host.Changes);

        Assert.False(controller.FollowContent());
        Assert.Equal(1, frames.SubscribeCount);
        Assert.Empty(host.Changes);
    }

    [Fact]
    public void Text_selection_pauses_auto_scroll_without_stealing_the_selection()
    {
        var host = new FakeHost { Offset = 0, Maximum = 500, HasTextSelection = true };
        var frames = new FakeFrames();
        var controller = new TranscriptScrollController(host, frames);

        Assert.True(controller.FollowContent());
        Assert.False(frames.IsSubscribed);
        Assert.Empty(host.Changes);

        host.HasTextSelection = false;
        controller.FollowContent();
        Assert.True(frames.IsSubscribed);
        frames.Fire(TimeSpan.FromMilliseconds(16));
        Assert.Single(host.Changes);

        // A selection that appears mid-animation ends the animation before it moves again.
        double before = host.Offset;
        host.HasTextSelection = true;
        frames.Fire(TimeSpan.FromMilliseconds(16));
        Assert.False(frames.IsSubscribed);
        Assert.Equal(before, host.Offset, 6);
        Assert.True(controller.Following);

        host.HasTextSelection = false;
        Assert.True(controller.FollowContent());
        Assert.True(frames.IsSubscribed);
    }

    [Fact]
    public void Already_at_bottom_content_settles_layout_one_frame_before_releasing()
    {
        var host = new FakeHost { Offset = 500, Maximum = 500 };
        var frames = new FakeFrames();
        var controller = new TranscriptScrollController(host, frames);

        controller.FollowContent();
        frames.Fire(TimeSpan.FromMilliseconds(16));
        Assert.True(frames.IsSubscribed);
        Assert.Empty(host.Changes);

        frames.Fire(TimeSpan.FromMilliseconds(16));
        Assert.False(frames.IsSubscribed);
        Assert.Empty(host.Changes);
    }

    [Fact]
    public void Scrollbar_or_touch_drag_up_stops_follow_and_bottom_rearms_on_release()
    {
        var host = new FakeHost { Offset = 1000, Maximum = 1000 };
        var frames = new FakeFrames();
        var controller = new TranscriptScrollController(host, frames);

        // Dragging up (intermediate view change away from the bottom) detaches follow.
        Assert.False(controller.ObserveViewChanged(intermediate: true, offset: 900, maximum: 1000));
        Assert.False(controller.Following);
        Assert.False(controller.Pinned);

        // Holding a drag at the bottom does not re-arm until the gesture settles.
        Assert.False(controller.ObserveViewChanged(intermediate: true, offset: 1000, maximum: 1000));
        Assert.False(controller.Following);
        Assert.True(controller.ObserveViewChanged(intermediate: false, offset: 1000, maximum: 1000));
        Assert.True(controller.Following);
        Assert.True(controller.Pinned);
    }

    [Fact]
    public void Reaching_the_bottom_re_enables_follow_but_near_bottom_does_not()
    {
        var host = new FakeHost { Offset = 100, Maximum = 1000 };
        var frames = new FakeFrames();
        var controller = new TranscriptScrollController(host, frames);
        controller.StopFollowing();

        Assert.False(controller.ObserveViewChanged(intermediate: false, offset: 900, maximum: 1000));
        Assert.False(controller.Following);

        Assert.False(controller.ObserveViewChanged(intermediate: false, offset: 998, maximum: 1000));
        Assert.False(controller.Following);

        Assert.True(controller.ObserveViewChanged(intermediate: false, offset: 999.5, maximum: 1000));
        Assert.True(controller.Following);
        Assert.True(controller.Pinned);
        Assert.Equal(new[] { true, false, true }, host.PinChanges);
    }

    [Fact]
    public void Inconsistent_view_readings_never_change_follow_state()
    {
        var host = new FakeHost { Offset = 100, Maximum = 1000 };
        var controller = new TranscriptScrollController(host, new FakeFrames());
        controller.StopFollowing();

        Assert.False(controller.ObserveViewChanged(intermediate: false, offset: double.NaN, maximum: 1000));
        Assert.False(controller.ObserveViewChanged(intermediate: true, offset: 1200, maximum: 1000));
        Assert.False(controller.Following);
    }

    [Fact]
    public void Wheel_and_keyboard_policies_only_detach_on_upward_reader_gestures()
    {
        Assert.True(ChatScrollPolicy.StopsFollowOnKey(VirtualKey.Up));
        Assert.True(ChatScrollPolicy.StopsFollowOnKey(VirtualKey.PageUp));
        Assert.True(ChatScrollPolicy.StopsFollowOnKey(VirtualKey.Home));
        Assert.False(ChatScrollPolicy.StopsFollowOnKey(VirtualKey.Down));
        Assert.False(ChatScrollPolicy.StopsFollowOnKey(VirtualKey.PageDown));
        Assert.False(ChatScrollPolicy.StopsFollowOnKey(VirtualKey.End));

        Assert.True(ChatScrollPolicy.StopsFollowOnWheelDelta(120));
        Assert.False(ChatScrollPolicy.StopsFollowOnWheelDelta(0));
        Assert.False(ChatScrollPolicy.StopsFollowOnWheelDelta(-120));
    }

    [Fact]
    public void Jump_resume_and_dispose_manage_subscription_and_pin()
    {
        var host = new FakeHost { Offset = 200, Maximum = 800 };
        var frames = new FakeFrames();
        var controller = new TranscriptScrollController(host, frames);

        controller.FollowContent();
        Assert.True(frames.IsSubscribed);
        controller.JumpToLatest();

        Assert.False(frames.IsSubscribed);
        Assert.Equal(1, host.ScrollToLatestCalls);
        Assert.True(controller.Following);
        Assert.True(controller.Pinned);

        controller.StopFollowing();
        controller.ResumeFollowing();
        Assert.True(controller.Following);
        Assert.True(controller.Pinned);
        controller.FollowContent();
        Assert.True(frames.IsSubscribed);
        controller.ResumeFollowing();
        Assert.False(frames.IsSubscribed);
        Assert.True(controller.Following);
        Assert.True(controller.Pinned);

        controller.FollowContent();
        controller.Dispose();
        Assert.False(frames.IsSubscribed);
        Assert.True(controller.FollowContent());
        controller.JumpToLatest();
        Assert.Equal(1, host.ScrollToLatestCalls);
        Assert.False(controller.ObserveViewChanged(false, 0, 1000));
    }

    [Fact]
    public void Anchors_are_captured_shifted_and_restored_by_the_controller()
    {
        var host = new FakeHost
        {
            AnchorToCapture = new TranscriptAnchor(5, 12),
        };
        var controller = new TranscriptScrollController(host, new FakeFrames());

        controller.CaptureAnchor();
        Assert.Equal(new TranscriptAnchor(5, 12), controller.Anchor);
        controller.RestoreCapturedAnchor(insertedAbove: 3, fallbackOffset: 44);

        Assert.Equal(new TranscriptAnchor(8, 12), host.RestoredAnchor);
        Assert.Equal(44, host.RestoredFallback);
        Assert.Null(controller.Anchor);

        host.HasAnchor = false;
        controller.CaptureAnchor();
        Assert.Null(controller.Anchor);
        controller.RestoreCapturedAnchor(insertedAbove: 3, fallbackOffset: 77);
        Assert.Null(host.RestoredAnchor);
        Assert.Equal(77, host.RestoredFallback);

        controller.JumpToAnchor(9, 12, 120);
        Assert.Equal(new TranscriptAnchor(9, 12), host.RestoredAnchor);
        Assert.Equal(120, host.RestoredFallback);
    }

    private sealed class FakeHost : ITranscriptScrollHost
    {
        public bool AnimationsEnabled { get; set; } = true;
        public bool HasTextSelection { get; set; }
        public double Offset { get; set; }
        public double Maximum { get; set; }
        public double ViewportHeight { get; set; } = 500;
        public bool MetricsAvailable { get; set; } = true;
        public List<bool> PinChanges { get; } = new();
        public List<double> Changes { get; } = new();
        public int ScrollToLatestCalls { get; private set; }
        public bool HasAnchor { get; set; } = true;
        public TranscriptAnchor? AnchorToCapture { get; set; }
        public TranscriptAnchor? RestoredAnchor { get; private set; }
        public double? RestoredFallback { get; private set; }

        public bool TryGetMetrics(out TranscriptScrollMetrics metrics)
        {
            if (!MetricsAvailable)
            {
                metrics = default;
                return false;
            }
            metrics = new TranscriptScrollMetrics(Offset, Maximum, ViewportHeight);
            return true;
        }

        public void ChangeView(double offset)
        {
            Changes.Add(offset);
            Offset = Math.Min(offset, Maximum);
        }

        public void SetPinned(bool pinned) => PinChanges.Add(pinned);

        public bool TryCaptureAnchor(out TranscriptAnchor anchor)
        {
            if (!HasAnchor)
            {
                anchor = default;
                return false;
            }
            anchor = AnchorToCapture ?? new TranscriptAnchor(0, 0);
            return true;
        }

        public void RestoreAnchor(TranscriptAnchor? anchor, double fallbackOffset)
        {
            RestoredAnchor = anchor;
            RestoredFallback = fallbackOffset;
        }

        public void ScrollToLatest() => ScrollToLatestCalls++;
    }

    private sealed class FakeFrames : ITranscriptFrameSource
    {
        public Action<TimeSpan>? OnFrame { get; private set; }
        public int SubscribeCount { get; private set; }
        public int UnsubscribeCount { get; private set; }
        public bool IsSubscribed => OnFrame is not null;

        public void Subscribe(Action<TimeSpan> onFrame)
        {
            SubscribeCount++;
            OnFrame = onFrame;
        }

        public void Unsubscribe()
        {
            if (OnFrame is null) return;
            UnsubscribeCount++;
            OnFrame = null;
        }

        public void Fire(TimeSpan elapsed) => OnFrame?.Invoke(elapsed);
    }
}
