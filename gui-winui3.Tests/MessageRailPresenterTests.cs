using System.Linq;
using RuApp.Services;
using Xunit;

namespace RuApp.Tests;

/// <summary>The rail's WinUI-independent window, scroll, hover and preview placement.</summary>
public sealed class MessageRailPresenterTests
{
    [Fact]
    public void A_short_transcript_shows_every_message_at_full_pitch()
    {
        var presenter = new MessageRailPresenter();
        presenter.Reset(7, 800);
        presenter.SetViewport(new MessageRailSelection(0, 6));

        Assert.Equal(7, presenter.TickCount);
        Assert.Equal(MessageRailPolicy.MaxPitch, presenter.Pitch);
        Assert.Equal(70, presenter.ViewportHeight);
        Assert.Equal(0, presenter.ScrollOffset);
        Assert.Equal(6, presenter.CurrentMessage);

        var ticks = presenter.Ticks();
        Assert.Equal(Enumerable.Range(0, 7), ticks.Select(tick => tick.Message));
        Assert.Equal(Enumerable.Range(0, 7).Select(index => 4.0 + index * 10), ticks.Select(tick => tick.Top));
        Assert.All(ticks, tick => Assert.True(tick.Visible));
        Assert.Equal(new[] { 6 }, ticks.Where(tick => tick.Emphasized).Select(tick => tick.Message));
        Assert.Equal(1.25, ticks[6].Scale, 3);
    }

    [Fact]
    public void At_the_bottom_the_window_holds_the_ten_newest_messages_and_lights_the_visible_tail()
    {
        var presenter = new MessageRailPresenter();
        presenter.Reset(264, 840);
        Assert.Equal(2540, presenter.ScrollOffset);
        Assert.Equal(-1, presenter.CurrentMessage);

        Assert.True(presenter.SetViewport(new MessageRailSelection(259, 263)));
        Assert.Equal(2540, presenter.ScrollOffset);
        Assert.False(presenter.IsBrowsing);
        Assert.Equal(263, presenter.CurrentMessage);

        var ticks = presenter.Ticks();
        Assert.Equal(Enumerable.Range(254, 10), ticks.Select(tick => tick.Message));
        Assert.Equal(new[] { 259, 260, 261, 262, 263 }, ticks.Where(tick => tick.Visible).Select(tick => tick.Message));
        Assert.Equal(new[] { 263 }, ticks.Where(tick => tick.Emphasized).Select(tick => tick.Message));
        Assert.Equal(1.25, ticks[^1].Scale, 3);
        Assert.All(ticks.SkipLast(1), tick => Assert.Equal(1.0, tick.Scale, 3));
    }

    [Fact]
    public void Reading_the_middle_keeps_a_full_window_and_lights_only_the_visible_messages()
    {
        var presenter = new MessageRailPresenter();
        presenter.Reset(264, 840);
        presenter.SetViewport(new MessageRailSelection(142, 145));

        Assert.Equal(1360, presenter.ScrollOffset);
        Assert.Equal(145, presenter.CurrentMessage);
        var ticks = presenter.Ticks();
        Assert.Equal(Enumerable.Range(136, 10), ticks.Select(tick => tick.Message));
        Assert.Equal(new[] { 142, 143, 144, 145 }, ticks.Where(tick => tick.Visible).Select(tick => tick.Message));
        Assert.Equal(new[] { 145 }, ticks.Where(tick => tick.Emphasized).Select(tick => tick.Message));
    }

    [Fact]
    public void Near_the_start_the_window_stays_full_and_lights_only_visible_messages()
    {
        var presenter = new MessageRailPresenter();
        presenter.Reset(264, 840);
        presenter.SetViewport(new MessageRailSelection(0, 5));

        Assert.Equal(0, presenter.ScrollOffset);
        Assert.Equal(5, presenter.CurrentMessage);
        var ticks = presenter.Ticks();
        Assert.Equal(Enumerable.Range(0, 10), ticks.Select(tick => tick.Message));
        Assert.Equal(new[] { 0, 1, 2, 3, 4, 5 }, ticks.Where(tick => tick.Visible).Select(tick => tick.Message));
        Assert.Equal(new[] { 5 }, ticks.Where(tick => tick.Emphasized).Select(tick => tick.Message));
        Assert.Equal(1.25, ticks[5].Scale, 3);
    }

    [Fact]
    public void Wheel_scrolls_the_rail_content_and_clips_ticks_at_the_viewport_edges()
    {
        var presenter = BottomRail();

        Assert.True(presenter.Wheel(55, 120));
        Assert.Equal(2495, presenter.ScrollOffset);
        Assert.True(presenter.IsBrowsing);
        Assert.Equal(263, presenter.CurrentMessage);
        Assert.Equal(255, presenter.HoverMessage);

        var ticks = presenter.Ticks();
        Assert.Equal(11, ticks.Count);
        Assert.Equal(249, ticks[0].Message);
        Assert.Equal(-1, ticks[0].Top, 6);
        Assert.Equal(259, ticks[^1].Message);
        Assert.Equal(99, ticks[^1].Top, 6);
        Assert.Equal(new[] { 259 }, ticks.Where(tick => tick.Visible).Select(tick => tick.Message));
        Assert.Equal(new[] { 255 }, ticks.Where(tick => tick.Emphasized).Select(tick => tick.Message));
        Assert.Equal(2.5, ticks.Single(tick => tick.Message == 255).Scale, 3);

        // The transcript did not move: the window here is the ten messages up to 259.
        Assert.Equal(259, presenter.MessageAt(99));
        Assert.Equal(255, presenter.MessageAt(55));
    }

    [Fact]
    public void Wheel_clamps_at_the_ends_of_the_rail_content()
    {
        var presenter = BottomRail();
        Assert.False(presenter.Wheel(55, -120));
        Assert.Equal(2540, presenter.ScrollOffset);
        Assert.False(presenter.IsBrowsing);

        presenter.Reset(264, 840);
        presenter.SetViewport(new MessageRailSelection(0, 5));
        Assert.False(presenter.Wheel(55, 120));
        Assert.Equal(0, presenter.ScrollOffset);
        Assert.True(presenter.Wheel(55, -120));
        Assert.Equal(45, presenter.ScrollOffset);
        Assert.True(presenter.IsBrowsing);
        Assert.Equal(10, presenter.HoverMessage);
    }

    [Fact]
    public void Wheeling_back_to_the_viewport_window_resumes_following()
    {
        var presenter = BottomRail();
        presenter.Wheel(55, 120);
        Assert.True(presenter.IsBrowsing);

        Assert.True(presenter.Wheel(55, -120));
        Assert.Equal(2540, presenter.ScrollOffset);
        Assert.False(presenter.IsBrowsing);
        Assert.Equal(259, presenter.HoverMessage);
        Assert.Equal(Enumerable.Range(254, 10), presenter.Ticks().Select(tick => tick.Message));
    }

    [Fact]
    public void SetViewport_resyncs_a_browsing_rail_only_when_the_viewport_changes()
    {
        var presenter = BottomRail();
        presenter.Wheel(55, 120);
        Assert.True(presenter.IsBrowsing);

        Assert.False(presenter.SetViewport(new MessageRailSelection(259, 263)));
        Assert.True(presenter.IsBrowsing);
        Assert.Equal(2495, presenter.ScrollOffset);

        Assert.True(presenter.SetViewport(new MessageRailSelection(142, 145)));
        Assert.False(presenter.IsBrowsing);
        Assert.Equal(1360, presenter.ScrollOffset);
        Assert.Equal(145, presenter.CurrentMessage);
        Assert.Equal(141, presenter.HoverMessage);
        var ticks = presenter.Ticks();
        Assert.Equal(Enumerable.Range(136, 10), ticks.Select(tick => tick.Message));
        Assert.Equal(new[] { 142, 143, 144, 145 }, ticks.Where(tick => tick.Visible).Select(tick => tick.Message));
    }

    [Fact]
    public void FollowViewport_snaps_a_manual_scroll_back_even_when_the_selection_is_unchanged()
    {
        var presenter = BottomRail();
        presenter.Wheel(55, 120);

        Assert.True(presenter.FollowViewport());
        Assert.False(presenter.IsBrowsing);
        Assert.Equal(2540, presenter.ScrollOffset);
        Assert.Equal(259, presenter.HoverMessage);
        Assert.False(presenter.FollowViewport());
    }

    [Fact]
    public void Hover_tapers_the_neighbours_and_exit_restores_the_current_tick()
    {
        var presenter = new MessageRailPresenter();
        presenter.Reset(20, 800);
        presenter.SetViewport(new MessageRailSelection(0, 19));

        Assert.True(presenter.PointerMoved(55));
        Assert.False(presenter.PointerMoved(56));
        Assert.Equal(15, presenter.HoverMessage);
        var ticks = presenter.Ticks();
        var scales = ticks.ToDictionary(tick => tick.Message, tick => tick.Scale);
        Assert.Equal(2.5, scales[15], 3);
        Assert.Equal(1.75, scales[14], 3);
        Assert.Equal(1.75, scales[16], 3);
        Assert.Equal(1.3, scales[13], 3);
        Assert.Equal(1.3, scales[17], 3);
        Assert.Equal(1.0, scales[12], 3);
        Assert.Equal(1.0, scales[18], 3);
        Assert.Equal(1.25, scales[19], 3);
        Assert.Equal(new[] { 15, 19 }, ticks.Where(tick => tick.Emphasized).Select(tick => tick.Message));

        presenter.PointerExited();
        Assert.Equal(-1, presenter.HoverMessage);
        Assert.False(presenter.PointerInside);
        ticks = presenter.Ticks();
        scales = ticks.ToDictionary(tick => tick.Message, tick => tick.Scale);
        Assert.Equal(1.0, scales[15], 3);
        Assert.Equal(1.25, scales[19], 3);
        Assert.Equal(new[] { 19 }, ticks.Where(tick => tick.Emphasized).Select(tick => tick.Message));
    }

    [Fact]
    public void Card_top_centres_on_the_tick_and_is_clamped_inside_the_rail()
    {
        var presenter = BottomRail();
        Assert.True(presenter.PointerMoved(55));
        Assert.Equal(259, presenter.HoverMessage);
        Assert.Equal(375, presenter.CardTop(259, 100, 840), 6);

        Assert.True(presenter.PointerMoved(95));
        Assert.Equal(263, presenter.HoverMessage);
        Assert.Equal(415, presenter.CardTop(263, 100, 840), 6);

        // A card taller than the rail still starts at the top inset rather than throwing.
        Assert.Equal(8, presenter.CardTop(263, 900, 840), 6);
    }

    [Fact]
    public void Layout_keeps_a_browse_offset_when_it_still_fits_and_clamps_it_on_a_smaller_rail()
    {
        var presenter = BottomRail();
        presenter.Wheel(55, 120);
        Assert.True(presenter.IsBrowsing);

        presenter.Layout(264, 500);
        Assert.True(presenter.IsBrowsing);
        Assert.Equal(2495, presenter.ScrollOffset);
        Assert.Equal(10, presenter.TickCount);
        Assert.Equal(10, presenter.Pitch);

        presenter.Layout(264, 80);
        Assert.False(presenter.IsBrowsing);
        Assert.Equal(1024, presenter.ScrollOffset);
        Assert.Equal(8, presenter.TickCount);
        Assert.Equal(4, presenter.Pitch);
        Assert.Equal(32, presenter.ViewportHeight);
        Assert.Equal(Enumerable.Range(256, 8), presenter.Ticks().Select(tick => tick.Message));
        Assert.Equal(-1, presenter.HoverMessage);
        Assert.False(presenter.PointerInside);
    }

    [Fact]
    public void An_empty_rail_draws_nothing_and_ignores_the_pointer()
    {
        var presenter = new MessageRailPresenter();
        presenter.Reset(0, 840);

        Assert.Equal(0, presenter.TickCount);
        Assert.Equal(0, presenter.ViewportHeight);
        Assert.Empty(presenter.Ticks());
        Assert.Equal(-1, presenter.MessageAt(10));
        Assert.False(presenter.PointerMoved(10));
        Assert.Equal(8, presenter.CardTop(0, 100, 840), 6);
    }

    private static MessageRailPresenter BottomRail()
    {
        var presenter = new MessageRailPresenter();
        presenter.Reset(264, 840);
        presenter.SetViewport(new MessageRailSelection(259, 263));
        return presenter;
    }
}
