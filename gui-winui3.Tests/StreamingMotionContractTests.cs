using RuApp.Services;
using Xunit;

namespace RuApp.Tests;

/// <summary>
/// Streaming motion contract: the reply renders on a cadence instead of per delta,
/// the first text arrives at full opacity with a short lift, the waiting row never draws
/// a separate three-dot indicator, and the follow scroll glides with the growing reply
/// while deliberate jumps stay instant.
/// </summary>
public sealed class StreamingMotionContractTests
{
    [Fact]
    public void Streaming_text_renders_on_the_cadence_and_defers_the_newest_text()
    {
        var code = GuiSource.ViewText("ChatView");

        var apply = GuiSource.MethodBody(code, "ApplyReplySnapshot");
        Assert.Contains("UiTiming.StreamTextRefresh", apply, StringComparison.Ordinal);
        Assert.Contains("SchedulePendingReplyText", apply, StringComparison.Ordinal);

        // The deferred render is scheduled, not dropped: each tick shows the next paced
        // slice, and the last slice goes through the flush, which re-checks that the
        // message it carries is still the active one before touching the model.
        var tick = GuiSource.MethodBody(code, "OnReplyTextApplyTick");
        Assert.Contains("StepPendingReplyText", tick, StringComparison.Ordinal);
        // ReplyTextPacing owns the decisions (ReplyTextPacingTests covers them); the view
        // must route every step and flush through it with the active message.
        var step = GuiSource.MethodBody(code, "StepPendingReplyText");
        Assert.Contains("_replyPacing.NextSlice(_activeAgentAssistantMessage", step, StringComparison.Ordinal);
        Assert.Contains("FlushPendingReplyText", step, StringComparison.Ordinal);
        Assert.Contains("SchedulePendingReplyText", step, StringComparison.Ordinal);
        Assert.Contains("UiTiming.AnimationsEnabled", step, StringComparison.Ordinal);
        var flush = GuiSource.MethodBody(code, "FlushPendingReplyText");
        Assert.Contains("_replyPacing.TakeFlush(_activeAgentAssistantMessage)", flush, StringComparison.Ordinal);
        Assert.Contains("ApplyReplyText", flush, StringComparison.Ordinal);
        var pacing = GuiSource.Text("Services", "ReplyTextPacing.cs");
        Assert.Contains("ReplyTextPacer.Next", GuiSource.MethodBody(pacing, "NextSlice"), StringComparison.Ordinal);
        Assert.Contains("ReferenceEquals(message, active)", pacing, StringComparison.Ordinal);

        // One render moves content, live tail and scroll together.
        var applyText = GuiSource.MethodBody(code, "ApplyReplyText");
        Assert.Contains("UpdateLiveTailText", applyText, StringComparison.Ordinal);
        Assert.Contains("ScrollChatToBottom", applyText, StringComparison.Ordinal);
    }

    [Fact]
    public void The_arrival_lift_is_short_gated_and_starts_at_full_opacity()
    {
        var block = GuiSource.Text("Controls", "MarkdownBlock.cs");

        var render = GuiSource.MethodBody(block, "RenderMarkdown");
        Assert.Contains("wasEmpty", render, StringComparison.Ordinal);
        Assert.Contains("PlayArrival", render, StringComparison.Ordinal);
        Assert.Contains("IsStreaming", render, StringComparison.Ordinal);

        var arrival = GuiSource.MethodBody(block, "PlayArrival");
        Assert.Contains("UiTiming.AnimationsEnabled", arrival, StringComparison.Ordinal);
        Assert.Contains("ReplyTextArrivalMilliseconds", arrival, StringComparison.Ordinal);
        Assert.Contains("StartAnimation(\"Offset\"", arrival, StringComparison.Ordinal);
        Assert.DoesNotContain("StartAnimation(\"Opacity\"", arrival, StringComparison.Ordinal);

        Assert.InRange(UiTiming.ReplyTextArrivalMilliseconds, 1, 200);
        Assert.InRange(UiTiming.StreamTextRefresh, TimeSpan.FromMilliseconds(1), TimeSpan.FromMilliseconds(150));
    }

    [Fact]
    public void No_separate_waiting_dots_are_rendered_in_the_transcript()
    {
        var document = GuiSource.Xml("Views", "ChatView.xaml");
        Assert.DoesNotContain(document.Descendants(), element => element.Name.LocalName == "TypingDotsControl");
        Assert.DoesNotContain("TypingDotsControl", GuiSource.ViewText("ChatView"), StringComparison.Ordinal);
        Assert.DoesNotContain("ShowTypingDots", GuiSource.Text("Models", "ChatModels.cs"), StringComparison.Ordinal);
        Assert.False(GuiSource.Exists("Controls", "TypingDotsControl.cs"));
    }

    [Fact]
    public void Automatic_follow_uses_one_rendering_path_and_explicit_jumps_stay_instant()
    {
        var code = GuiSource.ViewText("ChatView");

        // The single automatic follow path advances through CompositionTarget.Rendering
        // with frame-rate independent interpolation; each step is an immediate ChangeView
        // so no native animation can outlive its measured layout or session.
        var controller = GuiSource.Text("Services", "TranscriptScrollController.cs");
        var frame = GuiSource.MethodBody(controller, "OnFrame");
        Assert.Contains("AdvanceFollowOffset", frame, StringComparison.Ordinal);
        Assert.DoesNotContain("disableAnimation", controller, StringComparison.Ordinal);
        var change = GuiSource.MethodBody(code, "ChangeTranscriptOffset");
        Assert.Contains("disableAnimation: true", change, StringComparison.Ordinal);
        Assert.DoesNotContain("disableAnimation: !UiTiming", code, StringComparison.Ordinal);

        // Session opens and other explicit landings remain immediate.
        var landing = GuiSource.MethodBody(code, "ScrollTranscriptToLatest");
        Assert.Contains("disableAnimation: true", landing, StringComparison.Ordinal);
        Assert.DoesNotContain("RetryScrollAfterLayout", code, StringComparison.Ordinal);
        Assert.DoesNotContain("OnTranscriptLayoutUpdated", code, StringComparison.Ordinal);
    }
}
