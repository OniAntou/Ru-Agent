using RuApp.Models;
using RuApp.Services;
using Xunit;

namespace RuApp.Tests;

public sealed class ConversationWidthStateTests
{
    [Theory]
    [InlineData(1200, 840)]
    [InlineData(2000, 840)]
    [InlineData(800, 720)]
    [InlineData(700, 640)]
    public void Default_width_is_840_and_clamps_to_the_window(double viewport, double expected)
    {
        var state = new ConversationWidthState();
        state.SetViewportWidth(viewport);
        Assert.Equal(expected, state.ContentWidth);
    }

    [Fact]
    public void Dragging_is_capped_at_1120_and_shrinking_the_window_clamps_it_temporarily()
    {
        var state = new ConversationWidthState();
        state.SetViewportWidth(2000);
        state.BeginDrag();
        state.PreviewWidth(2000);
        Assert.Equal(1120, state.ContentWidth);
        Assert.Equal(1120 + ConversationWidthState.HandleOutset * 2, state.HandleLayerWidth);
        Assert.Equal(1120 + ConversationWidthState.ComposerGutter, state.ComposerWidth);

        state.SetViewportWidth(800);
        Assert.Equal(720, state.ContentWidth);

        state.SetViewportWidth(2000);
        Assert.Equal(1120, state.ContentWidth);
    }

    [Fact]
    public void Cancel_restores_the_width_from_before_the_drag()
    {
        var state = new ConversationWidthState();
        state.SetViewportWidth(1200);
        state.BeginDrag();
        state.PreviewWidth(900);
        state.CancelDrag();
        Assert.Equal(840, state.ContentWidth);
    }

    [Fact]
    public void New_message_items_start_at_the_default_conversation_width()
    {
        Assert.Equal(ConversationWidthState.DefaultWidth, new ChatMessageItem().ContentWidth);
    }

    [Fact]
    public void Dragging_coalesces_pointer_moves_instead_of_applying_every_one()
    {
        // Pointer reports arrive far faster than frames. The moved handler must
        // only record the latest target and queue one apply; PreviewWidth runs
        // once per queued callback, and the drag path applies only the preview
        // layout (realized rows), never the whole-history fan-out.
        string moved = GuiSource.MethodBody(GuiSource.ViewText("ChatView"), "OnConversationWidthHandlePointerMoved");
        Assert.DoesNotContain("PreviewWidth(", moved, StringComparison.Ordinal);
        Assert.Contains("QueueConversationWidthPreview", moved, StringComparison.Ordinal);

        string changed = GuiSource.MethodBody(GuiSource.ViewText("ChatView"), "OnConversationWidthChanged");
        Assert.Contains("ApplyConversationWidthPreview", changed, StringComparison.Ordinal);
    }

    [Fact]
    public void A_long_session_resizes_in_work_that_follows_the_screen_not_the_history()
    {
        string chat = GuiSource.ViewText("ChatView");

        // Rows are found through the panel's realized children (or the visible range),
        // never by asking for a container at every index of the history.
        string realized = GuiSource.MethodBody(chat, "LayoutRealizedMessageColumns");
        Assert.DoesNotContain("Messages.Count;", realized, StringComparison.Ordinal);
        Assert.Contains("panel.Children", realized, StringComparison.Ordinal);
        Assert.Contains("panel.FirstVisibleIndex", realized, StringComparison.Ordinal);
        // A drag preview lays out only the rows on screen.
        Assert.Contains("LayoutRealizedMessageColumns(onScreenOnly: true)",
            GuiSource.MethodBody(chat, "ApplyConversationWidthPreview"), StringComparison.Ordinal);

        // A width change outside a drag reaches realized rows only; the history syncs on realization.
        string changed = GuiSource.MethodBody(chat, "OnConversationWidthChanged");
        Assert.Contains("ApplyConversationWidth(null)", changed, StringComparison.Ordinal);
        Assert.DoesNotContain("ApplyConversationWidth(Messages)", changed, StringComparison.Ordinal);
        Assert.Contains("message.ContentWidth = ", GuiSource.MethodBody(chat, "LayoutMessageColumn"), StringComparison.Ordinal);

        // The side panel's grip queues one pass per frame and leaves the full layout to the commit.
        string panelMoved = GuiSource.MethodBody(chat, "OnSidePanelWidthChanged");
        Assert.Contains("DispatcherQueue.TryEnqueue(ApplySidePanelWidthPreview)", panelMoved, StringComparison.Ordinal);
        Assert.DoesNotContain("ApplyInputWidth", panelMoved, StringComparison.Ordinal);
        Assert.Contains("ApplyConversationWidthPreview", GuiSource.MethodBody(chat, "ApplySidePanelWidthPreview"), StringComparison.Ordinal);
        Assert.Contains("ApplyInputWidth", GuiSource.MethodBody(chat, "OnSidePanelWidthCommitted"), StringComparison.Ordinal);
    }

    [Fact]
    public void Minimum_is_640()
    {
        var state = new ConversationWidthState();
        state.SetViewportWidth(700);
        state.BeginDrag();
        state.PreviewWidth(2000);
        Assert.Equal(640, state.ContentWidth);
    }

    [Fact]
    public void A_heavy_visible_transcript_defers_reflow_during_a_gesture_and_settles_once()
    {
        string chat = GuiSource.ViewText("ChatView");

        // A column or panel drag measures the visible rows once, at the start of the
        // gesture; heavy rows keep their old width while handles and composer follow.
        string pressed = GuiSource.MethodBody(chat, "OnConversationWidthHandlePointerPressed");
        Assert.Contains("ShouldDeferTranscriptReflow()", pressed, StringComparison.Ordinal);
        string preview = GuiSource.MethodBody(chat, "ApplyConversationWidthPreview");
        int deferred = preview.IndexOf("PositionRealizedMessageColumnsForReserve()", StringComparison.Ordinal);
        int live = preview.IndexOf("LayoutRealizedMessageColumns(onScreenOnly: true)", StringComparison.Ordinal);
        Assert.True(deferred >= 0 && live > deferred, "Heavy rows defer, ordinary rows keep the live preview.");

        // The side panel's grip makes the same decision before its first preview pass.
        string panelMoved = GuiSource.MethodBody(chat, "OnSidePanelWidthChanged");
        Assert.Contains("ShouldDeferTranscriptReflow()", panelMoved, StringComparison.Ordinal);
        Assert.Contains("_sidePanelDeferTranscript = false;",
            GuiSource.MethodBody(chat, "OnSidePanelWidthCommitted"), StringComparison.Ordinal);

        // A root/window resize debounces the heavy reflow and settles it once the size
        // stops changing, including while a clamped content width fires a property change.
        string root = GuiSource.MethodBody(chat, "OnRootGridSizeChanged");
        Assert.Contains("ShouldDeferTranscriptReflow()", root, StringComparison.Ordinal);
        Assert.Contains("deferTranscriptLayout: deferTranscript", root, StringComparison.Ordinal);
        Assert.Contains("ScheduleDeferredTranscriptReflow()", root, StringComparison.Ordinal);
        Assert.Contains("CancelDeferredTranscriptReflow()", root, StringComparison.Ordinal);
        Assert.Contains("_rootResizeDeferring",
            GuiSource.MethodBody(chat, "OnConversationWidthChanged"), StringComparison.Ordinal);

        string apply = GuiSource.MethodBody(chat, "ApplyInputWidth");
        Assert.Contains("deferTranscriptLayout", apply, StringComparison.Ordinal);
        Assert.Contains("PositionRealizedMessageColumnsForReserve()", apply, StringComparison.Ordinal);
    }

    [Fact]
    public void Deferred_layout_stops_with_the_view_and_uses_a_bounded_delay()
    {
        string chat = GuiSource.ViewText("ChatView");
        Assert.Contains("TranscriptResizePolicy.DeferredReflowDelayMilliseconds",
            GuiSource.MethodBody(chat, "ScheduleDeferredTranscriptReflow"), StringComparison.Ordinal);
        Assert.Contains("StopDeferredTranscriptReflow();",
            GuiSource.MethodBody(chat, "Dispose"), StringComparison.Ordinal);
        Assert.Contains("PositionRealizedMessageColumnsForReserve()",
            GuiSource.MethodBody(chat, "ApplyInputWidth"), StringComparison.Ordinal);
        Assert.Contains("Math.Abs(column.Margin.Right - _sidePanelReserveWidth)",
            GuiSource.MethodBody(chat, "PositionRealizedMessageColumnsForReserve"), StringComparison.Ordinal);
    }
}
