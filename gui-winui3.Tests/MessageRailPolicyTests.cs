using System.Linq;
using RuApp.Services;
using Xunit;

namespace RuApp.Tests;

/// <summary>The transcript's message rail: tick window, geometry and hover previews.</summary>
public sealed class MessageRailPolicyTests
{
    [Theory]
    [InlineData(2, 2)]
    [InlineData(8, 8)]
    [InlineData(10, 10)]
    [InlineData(11, 10)]
    [InlineData(12, 10)]
    public void Up_to_one_window_of_messages_gets_a_tick_each_at_full_pitch(int messages, int expected)
    {
        var ticks = MessageRailPolicy.TickCount(messages, 600);
        Assert.Equal(expected, ticks);
        Assert.Equal(MessageRailPolicy.MaxPitch, MessageRailPolicy.Pitch(ticks, 600));
    }

    [Fact]
    public void A_long_transcript_is_not_compressed_into_a_dashed_column()
    {
        var ticks = MessageRailPolicy.TickCount(1000, 792);
        Assert.Equal(MessageRailPolicy.WindowSize, ticks);
        Assert.Equal(10, ticks);
        Assert.Equal(MessageRailPolicy.MaxPitch, MessageRailPolicy.Pitch(ticks, 792));
        Assert.True(ticks * MessageRailPolicy.Pitch(ticks, 792) <= 792);
    }

    [Theory]
    [InlineData(12, 3, 4)]
    [InlineData(20, 5, 4)]
    [InlineData(55, 10, 5.5)]
    public void A_host_shorter_than_ten_ticks_fits_the_window_without_overlap(double height, int expectedTicks, double expectedPitch)
    {
        var ticks = MessageRailPolicy.TickCount(1000, height);
        Assert.Equal(expectedTicks, ticks);
        Assert.Equal(expectedPitch, MessageRailPolicy.Pitch(ticks, height), 6);
        Assert.True(ticks * MessageRailPolicy.Pitch(ticks, height) <= height + 1e-9);
    }

    [Theory]
    [InlineData(0, 600)]
    [InlineData(5, 0)]
    [InlineData(5, double.NaN)]
    public void Nothing_to_draw_yields_no_ticks(int messages, double height)
    {
        Assert.Equal(0, MessageRailPolicy.TickCount(messages, height));
    }

    [Fact]
    public void The_window_ends_at_the_last_visible_message_and_follows_scrolling()
    {
        const int messages = 264;
        var ticks = MessageRailPolicy.TickCount(messages, 792);
        Assert.Equal(10, ticks);

        // At the bottom the window is the ten newest messages; the visible tail is 259–263.
        Assert.Equal(254, MessageRailPolicy.WindowStart(messages, ticks, new MessageRailSelection(259, 263)));
        // Scrolled up, the window ends at the last visible message (145) instead of the newest message.
        Assert.Equal(136, MessageRailPolicy.WindowStart(messages, ticks, new MessageRailSelection(142, 145)));
        // Near the start it still holds a full window of the first ten messages.
        Assert.Equal(0, MessageRailPolicy.WindowStart(messages, ticks, new MessageRailSelection(0, 5)));
        // A stale single-message selection at the bottom still shows the newest window.
        Assert.Equal(254, MessageRailPolicy.WindowStart(messages, ticks, new MessageRailSelection(263, 263)));
        // Before a viewport is known, the rail defaults to the newest window.
        Assert.Equal(254, MessageRailPolicy.WindowStart(messages, ticks, MessageRailSelection.Empty));
    }

    [Fact]
    public void Window_start_stays_in_bounds_for_short_sessions_and_small_rails()
    {
        Assert.Equal(0, MessageRailPolicy.WindowStart(7, 7, new MessageRailSelection(0, 6)));
        Assert.Equal(0, MessageRailPolicy.WindowStart(7, 7, new MessageRailSelection(4, 6)));
        Assert.Equal(0, MessageRailPolicy.WindowStart(1, 1, new MessageRailSelection(0, 0)));
        Assert.Equal(0, MessageRailPolicy.WindowStart(0, 0, MessageRailSelection.Empty));
        // A tiny rail caps the tick count below the window size; the window shrinks with it.
        Assert.Equal(259, MessageRailPolicy.WindowStart(264, 5, new MessageRailSelection(263, 263)));
        Assert.Equal(199, MessageRailPolicy.WindowStart(264, 5, new MessageRailSelection(200, 203)));
    }

    [Fact]
    public void Each_window_tick_names_one_consecutive_message()
    {
        const int messages = 264;
        var ticks = MessageRailPolicy.TickCount(messages, 792);
        var start = MessageRailPolicy.WindowStart(messages, ticks, new MessageRailSelection(259, 263));

        Assert.Equal(Enumerable.Range(254, 10), Enumerable.Range(0, ticks).Select(tick => MessageRailPolicy.MessageOfTick(tick, start, ticks, messages)));
        Assert.Equal(0, MessageRailPolicy.TickOfMessage(254, start, ticks, messages));
        Assert.Equal(9, MessageRailPolicy.TickOfMessage(263, start, ticks, messages));
        Assert.Equal(-1, MessageRailPolicy.TickOfMessage(253, start, ticks, messages));
        Assert.Equal(-1, MessageRailPolicy.TickOfMessage(264, start, ticks, messages));
        Assert.Equal(-1, MessageRailPolicy.MessageOfTick(10, start, ticks, messages));
        Assert.Equal(-1, MessageRailPolicy.MessageOfTick(-1, start, ticks, messages));
    }

    [Theory]
    [InlineData(-5, 0)]
    [InlineData(0, 0)]
    [InlineData(9.9, 0)]
    [InlineData(10, 1)]
    [InlineData(55, 5)]
    [InlineData(10_000, 9)]
    public void The_pointer_picks_the_tick_under_it_clamped_to_the_rail(double y, int expected)
    {
        Assert.Equal(expected, MessageRailPolicy.TickAt(y, 10, 10));
    }

    [Fact]
    public void Ticks_rest_at_one_length_and_only_lift_around_the_hovered_one()
    {
        Assert.All(new[] { 0, 3, 9 }, tick => Assert.Equal(1.0, MessageRailPolicy.TickScale(tick, hoverTick: -1, currentTick: -1)));
        Assert.True(MessageRailPolicy.TickScale(5, -1, currentTick: 5) > 1.0);

        var lifts = Enumerable.Range(0, 10).Select(tick => MessageRailPolicy.TickScale(tick, hoverTick: 5, currentTick: -1)).ToArray();
        Assert.Equal(lifts.Max(), lifts[5]);
        Assert.True(lifts[5] > lifts[4] && lifts[4] > lifts[3] && lifts[3] > lifts[2]);
        Assert.Equal(lifts[4], lifts[6]);
        Assert.Equal(1.0, lifts[2]);
        Assert.Equal(1.0, lifts[8]);
    }

    [Theory]
    [InlineData(1280, 6, true)]
    [InlineData(899, 6, false)]
    [InlineData(1280, 1, false)]
    public void The_rail_shows_only_with_a_gutter_and_more_than_one_message(double width, int messages, bool expected)
    {
        Assert.Equal(expected, MessageRailPolicy.HasRoom(width, 820, messages));
    }

    [Fact]
    public void Rail_scroll_range_is_its_content_overflow_past_the_window()
    {
        Assert.Equal(2540, MessageRailPolicy.ScrollMaximum(264, 10, 10));
        Assert.Equal(0, MessageRailPolicy.ScrollMaximum(7, 7, 10));
        Assert.Equal(1036, MessageRailPolicy.ScrollMaximum(264, 5, 4));
        Assert.Equal(0, MessageRailPolicy.ScrollMaximum(0, 10, 10));
        Assert.Equal(0, MessageRailPolicy.ScrollMaximum(20, 10, 0));
    }

    [Theory]
    [InlineData(2540, 264, 10, 10, 120, 2495)]
    [InlineData(2495, 264, 10, 10, 120, 2450)]
    [InlineData(2540, 264, 10, 10, -120, 2540)]
    [InlineData(0, 264, 10, 10, 120, 0)]
    [InlineData(0, 264, 10, 10, -120, 45)]
    [InlineData(2540, 264, 10, 10, 60, 2517.5)]
    [InlineData(2540, 264, 10, 10, 0, 2540)]
    public void Wheel_notches_scroll_the_rail_content_by_forty_five_pixels_and_clamp(double offset, int messages, int ticks, double pitch, int delta, double expected)
    {
        Assert.Equal(expected, MessageRailPolicy.ScrollOffset(offset, messages, ticks, pitch, delta), 6);
    }

    [Fact]
    public void Rail_wheel_is_ignored_when_the_rail_metrics_are_not_usable()
    {
        Assert.True(double.IsNaN(MessageRailPolicy.ScrollOffset(double.NaN, 264, 10, 10, 120)));
        Assert.Equal(100, MessageRailPolicy.ScrollOffset(100, 0, 10, 10, 120));
        Assert.Equal(100, MessageRailPolicy.ScrollOffset(100, 264, 0, 10, 120));
        Assert.Equal(100, MessageRailPolicy.ScrollOffset(100, 264, 10, 0, 120));
        Assert.Equal(100, MessageRailPolicy.ScrollOffset(100, 264, 10, 10, 0));
    }

    [Fact]
    public void The_preview_drops_markdown_and_splits_title_from_body()
    {
        var preview = MessageRailPolicy.Preview(
            "**Benchmark on the real GUI:** plan first\n\n- The trace showed `two` bugs\n- See [the log](https://example.test/log)",
            isUser: false);

        Assert.Equal("Benchmark on the real GUI: plan first", preview.Title);
        Assert.Equal("The trace showed two bugs See the log", preview.Body);
    }

    [Fact]
    public void Headings_and_snake_case_survive_emphasis_stripping()
    {
        var preview = MessageRailPolicy.Preview("## Fix edit_file\nCall *edit_file* with old_str", isUser: false);
        Assert.Equal("Fix edit_file", preview.Title);
        Assert.Equal("Call edit_file with old_str", preview.Body);
    }

    [Fact]
    public void Long_titles_do_not_split_an_astral_character_at_the_cut()
    {
        string title = new string('a', 118) + "\U0001F600" + "b";

        var preview = MessageRailPolicy.Preview(title, isUser: true);

        Assert.Equal(new string('a', 118) + "…", preview.Title);
    }

    [Fact]
    public void Long_text_is_trimmed_and_an_empty_reply_reads_as_work_in_progress()
    {
        var preview = MessageRailPolicy.Preview(new string('a', 500) + "\n" + new string('b', 900), isUser: true);
        Assert.Equal(MessageRailPolicy.TitleMaxLength, preview.Title.Length);
        Assert.EndsWith("…", preview.Title);
        Assert.Equal(MessageRailPolicy.BodyMaxLength, preview.Body.Length);

        Assert.Equal("Working…", MessageRailPolicy.Preview("", isUser: false).Title);
        Assert.Equal("Message", MessageRailPolicy.Preview(null, isUser: true).Title);
    }

    [Fact]
    public void The_rail_sits_outside_the_scrolling_list_and_forwards_wheel_input()
    {
        var document = GuiSource.Xml("Views", "ChatView.xaml");
        var rail = GuiSource.Require(document, "MessageRail");
        var list = GuiSource.Require(document, "ChatListView");
        Assert.Same(list.Parent, rail.Parent);
        Assert.Equal("ChatContentGrid", (string?)rail.Parent?.Attribute(GuiSource.Xaml + "Name"));
        var control = GuiSource.Text("Controls", "MessageRailControl.cs");
        var view = GuiSource.Text("Views", "ChatView.MessageRail.cs");
        Assert.Contains("IsHitTestVisible = false", control);
        Assert.Contains("PointerWheelChanged", control);
        Assert.Contains("MessageRailPolicy.ScrollOffset", control);
        Assert.Contains("MessageRail.FollowViewport", view);
    }
}
