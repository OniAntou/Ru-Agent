using System.Collections.ObjectModel;
using RuAgent.Client;
using RuAgent.Protocol.Harness;
using RuApp.Models;
using Xunit;

namespace RuApp.Tests;

public sealed class ProcessRevealTests
{
    private static ChatMessageItem Turn(int rows, out TextSegment answer)
    {
        var segments = new ObservableCollection<AssistantSegment>();
        for (int index = 0; index < rows; index++) segments.Add(Row(index));
        answer = new TextSegment("done");
        segments.Add(answer);
        return new ChatMessageItem { Role = "assistant", CompactAgentActivity = true, Segments = segments };
    }

    private static ActivitySegment Row(int index) => new($"a{index}", new AgentActivityItem(new AgentActivityModel(
        $"a{index}", AgentActivityKind.Explore, AgentActivityState.Completed,
        null, null, null, null, null, null, null, null, "succeeded", null, null, null)));

    [Fact]
    public void A_long_process_opens_in_batches_with_the_answer_kept_in_view()
    {
        var turn = Turn(100, out var answer);
        Assert.True(turn.BeginReveal());
        turn.IsActivityDetailsExpanded = true;

        var shown = turn.DisplayedSegments!;
        Assert.Equal(ChatMessageItem.RevealFirstBatch + 1, shown.Count);
        Assert.Same(answer, shown[^1]);

        while (turn.RevealMore()) Assert.Same(answer, shown[^1]);

        // Same collection throughout, so the rows already built are kept.
        Assert.Same(shown, turn.DisplayedSegments);
        Assert.Equal(turn.Segments, shown);
    }

    [Fact]
    public void Rows_appended_during_and_after_the_reveal_are_not_lost()
    {
        var turn = Turn(80, out _);
        Assert.True(turn.BeginReveal());
        turn.IsActivityDetailsExpanded = true;

        turn.Segments!.Add(Row(900));
        while (turn.RevealMore()) { }
        turn.Segments!.Add(Row(901));

        Assert.Equal(turn.Segments, turn.DisplayedSegments);
    }

    [Fact]
    public void Closing_stops_the_reveal_and_a_short_process_opens_at_once()
    {
        var turn = Turn(100, out _);
        Assert.True(turn.BeginReveal());
        turn.IsActivityDetailsExpanded = true;
        turn.IsActivityDetailsExpanded = false;
        Assert.False(turn.RevealMore());

        var small = Turn(10, out _);
        Assert.False(small.BeginReveal());
        small.IsActivityDetailsExpanded = true;
        Assert.Same(small.Segments, small.DisplayedSegments);
    }

    [Fact]
    public void Replacing_the_timeline_of_an_open_process_reveals_it_again()
    {
        var turn = Turn(100, out _);
        Assert.True(turn.BeginReveal());
        turn.IsActivityDetailsExpanded = true;
        while (turn.RevealMore()) { }
        int restarts = 0;
        turn.RevealRestarted = () => restarts++;

        turn.Segments = Turn(100, out _).Segments;

        Assert.Equal(1, restarts);
        Assert.Equal(ChatMessageItem.RevealFirstBatch + 1, turn.DisplayedSegments!.Count);
        while (turn.RevealMore()) { }
        Assert.Equal(turn.Segments, turn.DisplayedSegments);
    }

    [Fact]
    public void A_long_settled_verbose_turn_is_cut_into_batches_on_first_display()
    {
        var turn = Turn(100, out var answer);
        turn.CompactAgentActivity = false;

        var shown = turn.DisplayedSegments!;
        Assert.True(turn.RevealPending);
        Assert.Equal(ChatMessageItem.RevealFirstBatch + 1, shown.Count);
        Assert.Same(answer, shown[^1]);
        while (turn.RevealMore()) { }
        Assert.Equal(turn.Segments, shown);
        Assert.Same(shown, turn.DisplayedSegments);
    }

    [Fact]
    public void A_short_or_running_verbose_turn_shows_every_row_at_once()
    {
        var small = Turn(10, out _);
        small.CompactAgentActivity = false;
        Assert.Same(small.Segments, small.DisplayedSegments);
        Assert.False(small.RevealPending);

        var running = Turn(100, out _);
        running.CompactAgentActivity = false;
        running.IsStreaming = true;
        Assert.Same(running.Segments, running.DisplayedSegments);
        Assert.False(running.RevealPending);
    }

    [Fact]
    public void Rules_and_blocks_keep_one_rhythm()
    {
        var rule = GuiSource.MethodBody(GuiSource.Text("Controls", "MarkdownBlock.RichBlocks.cs"), "Rule");
        Assert.Contains("Height = 1", rule);
        Assert.DoesNotContain("\\u2500", rule);
        foreach (var file in new[] { "MarkdownBlock.CodeCard.cs", "MarkdownBlock.RichBlocks.cs" })
            Assert.Contains("new Thickness(indent * 20, 4, 0, 14)", GuiSource.Text("Controls", file));
    }

    [Fact]
    public void Row_cards_are_built_only_once_they_have_something_to_show()
    {
        var row = GuiSource.Xml("Views", "ChatView.xaml");
        foreach (var name in new[] { "RowEditPreview", "RowTerminalCard", "RowToolImage" })
            Assert.Contains(row.Descendants(), element =>
                element.Attribute(GuiSource.Xaml + "Name")?.Value == name
                && element.Attribute(GuiSource.Xaml + "Load") is not null);
    }
}
