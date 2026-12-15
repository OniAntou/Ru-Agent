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
    public void Minimum_is_640()
    {
        var state = new ConversationWidthState();
        state.SetViewportWidth(700);
        state.BeginDrag();
        state.PreviewWidth(2000);
        Assert.Equal(640, state.ContentWidth);
    }
}
