using System.Linq;
using RuApp.Services;
using Xunit;

namespace RuApp.Tests;

public sealed class MessageRailViewportTests
{
    [Fact]
    public void A_chat_that_fits_the_screen_marks_all_visible_messages_and_emphasizes_the_tail()
    {
        var selection = MessageRailPolicy.SelectViewport(7, 0, 6, 0, 0);
        Assert.Equal(new MessageRailSelection(0, 6), selection);
    }

    [Fact]
    public void Reading_the_middle_tracks_the_visible_range_instead_of_the_first_row_only()
    {
        var selection = MessageRailPolicy.SelectViewport(20, 8, 11, 400, 1000);
        Assert.Equal(new MessageRailSelection(8, 11), selection);
    }

    [Fact]
    public void Being_near_the_bottom_does_not_light_an_offscreen_tail()
    {
        var selection = MessageRailPolicy.SelectViewport(20, 14, 17, 950, 1000);
        Assert.Equal(new MessageRailSelection(14, 17), selection);
    }

    [Fact]
    public void Settling_at_the_bottom_prioritizes_the_tail_when_panel_indices_still_belong_to_old_layout()
    {
        var selection = MessageRailPolicy.SelectViewport(20, 0, 3, 1000, 1000);
        Assert.Equal(new MessageRailSelection(19, 19), selection);
    }

    [Theory]
    [InlineData(0, 0, 0, 0, 0)]
    [InlineData(20, -1, -1, 0, 1000)]
    [InlineData(20, 25, 28, 0, 1000)]
    [InlineData(20, 5, 3, 0, 1000)]
    [InlineData(20, 0, 3, double.NaN, 1000)]
    public void Missing_or_stale_viewport_data_clears_the_highlight(int count, int first, int last, double offset, double maximum)
        => Assert.Equal(MessageRailSelection.Empty, MessageRailPolicy.SelectViewport(count, first, last, offset, maximum));

    [Fact]
    public void At_the_bottom_the_window_holds_the_ten_newest_messages_and_lights_the_visible_tail()
    {
        var selection = MessageRailPolicy.SelectViewport(264, 259, 263, 100, 100);
        var ticks = MessageRailPolicy.TickCount(264, 792);
        var start = MessageRailPolicy.WindowStart(264, ticks, selection);
        Assert.Equal(new MessageRailSelection(259, 263), selection);
        Assert.Equal(254, start);
        Assert.True(MessageRailPolicy.IsVisibleMessage(259, selection));
        Assert.False(MessageRailPolicy.IsVisibleMessage(258, selection));
        var lit = Enumerable.Range(0, ticks).Where(tick => MessageRailPolicy.IsVisibleTick(tick, ticks, start, 264, selection));
        Assert.Equal(new[] { 5, 6, 7, 8, 9 }, lit);
        Assert.Equal(9, MessageRailPolicy.TickOfMessage(selection.LastMessage, start, ticks, 264));
    }

    [Fact]
    public void Reading_the_middle_lights_only_the_visible_messages_in_the_window()
    {
        var selection = MessageRailPolicy.SelectViewport(1000, 505, 523, 5000, 10000);
        var ticks = MessageRailPolicy.TickCount(1000, 792);
        var start = MessageRailPolicy.WindowStart(1000, ticks, selection);
        Assert.Equal(514, start);
        var lit = Enumerable.Range(0, ticks).Where(tick => MessageRailPolicy.IsVisibleTick(tick, ticks, start, 1000, selection));
        Assert.Equal(Enumerable.Range(0, 10), lit);
        Assert.False(MessageRailPolicy.IsVisibleTick(0, ticks, start, 1000, MessageRailSelection.Empty));
    }

    [Fact]
    public void Scrolling_up_slides_the_window_and_hides_messages_outside_it()
    {
        var selection = MessageRailPolicy.SelectViewport(264, 142, 145, 300, 1000);
        var ticks = MessageRailPolicy.TickCount(264, 792);
        var start = MessageRailPolicy.WindowStart(264, ticks, selection);
        Assert.Equal(136, start);
        var lit = Enumerable.Range(0, ticks).Where(tick => MessageRailPolicy.IsVisibleTick(tick, ticks, start, 264, selection));
        Assert.Equal(new[] { 6, 7, 8, 9 }, lit);
        Assert.Equal(-1, MessageRailPolicy.TickOfMessage(135, start, ticks, 264));
        Assert.Equal(-1, MessageRailPolicy.TickOfMessage(146, start, ticks, 264));
        Assert.Equal(9, MessageRailPolicy.TickOfMessage(selection.LastMessage, start, ticks, 264));
    }

    [Fact]
    public void Near_the_start_the_window_stays_full_and_lights_only_visible_messages()
    {
        var selection = MessageRailPolicy.SelectViewport(264, 0, 5, 0, 1000);
        var ticks = MessageRailPolicy.TickCount(264, 792);
        var start = MessageRailPolicy.WindowStart(264, ticks, selection);
        Assert.Equal(0, start);
        var lit = Enumerable.Range(0, ticks).Where(tick => MessageRailPolicy.IsVisibleTick(tick, ticks, start, 264, selection));
        Assert.Equal(new[] { 0, 1, 2, 3, 4, 5 }, lit);
        Assert.Equal(6, MessageRailPolicy.TickOfMessage(6, start, ticks, 264));
        Assert.False(MessageRailPolicy.IsVisibleTick(6, ticks, start, 264, selection));
        Assert.Equal(-1, MessageRailPolicy.TickOfMessage(10, start, ticks, 264));
        Assert.Equal(5, MessageRailPolicy.TickOfMessage(selection.LastMessage, start, ticks, 264));
    }

    [Fact]
    public void A_short_transcript_shows_all_of_its_messages_in_the_window()
    {
        var selection = MessageRailPolicy.SelectViewport(7, 0, 6, 0, 0);
        var ticks = MessageRailPolicy.TickCount(7, 792);
        var start = MessageRailPolicy.WindowStart(7, ticks, selection);
        Assert.Equal(7, ticks);
        Assert.Equal(0, start);
        Assert.All(Enumerable.Range(0, ticks), tick => Assert.True(MessageRailPolicy.IsVisibleTick(tick, ticks, start, 7, selection)));
    }

    [Fact]
    public void Resize_and_history_replacement_recompute_the_visible_marks_from_the_latest_snapshot()
    {
        var original = MessageRailPolicy.SelectViewport(20, 8, 11, 400, 1000);
        var resized = MessageRailPolicy.SelectViewport(20, 8, 14, 400, 1000);
        var newChat = MessageRailPolicy.SelectViewport(2, 0, 1, 0, 0);
        Assert.Equal(11, original.LastMessage);
        Assert.Equal(14, resized.LastMessage);
        Assert.Equal(new MessageRailSelection(0, 1), newChat);
    }
}
