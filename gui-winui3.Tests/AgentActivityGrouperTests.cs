using RuAgent.Client;
using RuAgent.Protocol.Harness;
using RuApp.Models;
using RuApp.Services;
using Xunit;

namespace RuApp.Tests;

public sealed class AgentActivityGrouperTests
{
    [Fact]
    public void Completed_thoughts_stay_in_the_feed_with_duration()
    {
        var items = new List<AgentActivityItem>
        {
            Item(AgentActivityState.Completed, AgentActivityKind.Thinking, durationMs: 4000),
            Item(AgentActivityState.Completed, AgentActivityKind.Thinking, durationMs: 4000),
            Item(AgentActivityState.Completed, AgentActivityKind.Thinking, durationMs: 3000),
        };

        AgentActivityGrouper.Reconcile(items);

        Assert.All(items, item => Assert.True(item.IsVisibleInFeed));
        Assert.Equal("Thought for 4 seconds", items[0].DisplayText);
    }

    [Fact]
    public void Running_thought_stays_visible_alongside_completed_ones()
    {
        var items = new List<AgentActivityItem>
        {
            Item(AgentActivityState.Completed, AgentActivityKind.Thinking, durationMs: 4000),
            Item(AgentActivityState.Started, AgentActivityKind.Thinking),
        };

        AgentActivityGrouper.Reconcile(items);

        Assert.True(items[0].IsVisibleInFeed);
        Assert.True(items[1].IsVisibleInFeed);
        Assert.Equal("Thinking", items[1].DisplayText);
    }

    [Fact]
    public void Identical_completed_tool_rows_keep_only_the_last()
    {
        var items = new List<AgentActivityItem>
        {
            Item(AgentActivityState.Completed, AgentActivityKind.Explore, fileName: "LLM", durationMs: 19),
            Item(AgentActivityState.Completed, AgentActivityKind.Explore, fileName: "LLM", durationMs: 21),
            Item(AgentActivityState.Completed, AgentActivityKind.Explore, fileName: "Docs", durationMs: 9),
        };

        AgentActivityGrouper.Reconcile(items);

        Assert.False(items[0].IsVisibleInFeed);
        Assert.True(items[1].IsVisibleInFeed);
        Assert.True(items[2].IsVisibleInFeed);
    }

    [Fact]
    public void Narration_rows_hide_because_the_prose_already_says_the_sentence()
    {
        var items = new List<AgentActivityItem>
        {
            Item(AgentActivityState.Completed, AgentActivityKind.Thinking, durationMs: 4000),
            Item(AgentActivityState.Completed, AgentActivityKind.Narration),
            Item(AgentActivityState.Completed, AgentActivityKind.Explore, fileName: "LLM"),
        };

        AgentActivityGrouper.Reconcile(items);

        Assert.True(items[0].IsVisibleInFeed);
        Assert.False(items[1].IsVisibleInFeed);
        Assert.True(items[2].IsVisibleInFeed);
    }

    [Fact]
    public void Failed_and_waiting_rows_are_never_collapsed()
    {
        var items = new List<AgentActivityItem>
        {
            Item(AgentActivityState.Failed, AgentActivityKind.Explore, fileName: "LLM"),
            Item(AgentActivityState.Waiting, AgentActivityKind.Edit, fileName: "obsolete.txt"),
        };

        AgentActivityGrouper.Reconcile(items);

        Assert.True(items[0].IsVisibleInFeed);
        Assert.True(items[1].IsVisibleInFeed);
    }

    [Fact]
    public void Settling_a_finished_run_stops_rows_that_never_completed()
    {
        var items = new List<AgentActivityItem>
        {
            Item(AgentActivityState.Started, AgentActivityKind.Thinking),
            Item(AgentActivityState.Started, AgentActivityKind.Edit, fileName: "index.html"),
            Item(AgentActivityState.Completed, AgentActivityKind.Explore, fileName: "LLM", durationMs: 19),
        };

        AgentActivityGrouper.SettleRunningRows(items);
        AgentActivityGrouper.Reconcile(items);

        Assert.Equal(AgentActivityState.Failed, items[0].State);
        Assert.Equal("interrupted", items[0].SafeCode);

        // "Failed" alone left the reader unable to tell a stopped row from a refused one.
        Assert.Equal("Stopped before finishing", items[0].DisplayText);
        Assert.True(items[0].IsVisibleInFeed);
        Assert.Equal(AgentActivityState.Failed, items[1].State);
        Assert.Equal(AgentActivityState.Completed, items[2].State);
    }

    [Fact]
    public void Rows_with_different_counts_or_details_are_never_collapsed()
    {
        var items = new List<AgentActivityItem>
        {
            Item(AgentActivityState.Completed, AgentActivityKind.Search, symbol: "OnSearch", count: 3),
            Item(AgentActivityState.Completed, AgentActivityKind.Search, symbol: "OnSearch", count: 5),
            Item(AgentActivityState.Completed, AgentActivityKind.Edit, fileName: "a.txt", added: 1),
            Item(AgentActivityState.Completed, AgentActivityKind.Edit, fileName: "a.txt", added: 2),
        };

        AgentActivityGrouper.Reconcile(items);

        Assert.All(items, item => Assert.True(item.IsVisibleInFeed));
    }

    [Fact]
    public void Collapsing_folds_hidden_duration_into_the_survivor()
    {
        var items = new List<AgentActivityItem>
        {
            Item(AgentActivityState.Completed, AgentActivityKind.Explore, fileName: "LLM", durationMs: 19),
            Item(AgentActivityState.Completed, AgentActivityKind.Explore, fileName: "LLM", durationMs: 21),
        };

        AgentActivityGrouper.Reconcile(items);

        Assert.False(items[0].IsVisibleInFeed);
        Assert.Equal(40, items[1].EffectiveDurationMs);
    }

    [Fact]
    public void Settling_a_finished_run_stops_waiting_rows_too()
    {
        var items = new List<AgentActivityItem>
        {
            Item(AgentActivityState.Waiting, AgentActivityKind.Edit, fileName: "obsolete.txt"),
        };

        AgentActivityGrouper.SettleRunningRows(items);

        Assert.Equal(AgentActivityState.Failed, items[0].State);
        Assert.Equal("interrupted", items[0].SafeCode);
    }

    [Fact]
    public void Rows_carrying_a_tool_image_are_never_collapsed()
    {
        // Two screenshots of the same page read identically; folding one into the other
        // would take a picture out of the feed, so an image on either side keeps both.
        const string firstImage = "payload_0123456789abcdef0123456789abcdef";
        const string secondImage = "payload_fedcba9876543210fedcba9876543210";
        var items = new List<AgentActivityItem>
        {
            Item(AgentActivityState.Completed, AgentActivityKind.Web, detail: "screenshot", imagePayloadId: firstImage),
            Item(AgentActivityState.Completed, AgentActivityKind.Web, detail: "screenshot", imagePayloadId: secondImage),
        };

        AgentActivityGrouper.Reconcile(items);

        Assert.All(items, item => Assert.True(item.IsVisibleInFeed));
    }

    [Fact]
    public void An_image_row_keeps_its_plain_neighbour_too()
    {
        // The pair only differs by the image: collapsing would hide one of the two rows,
        // and the one it keeps would drop either the picture or the step that had none.
        var items = new List<AgentActivityItem>
        {
            Item(AgentActivityState.Completed, AgentActivityKind.Web, detail: "screenshot"),
            Item(AgentActivityState.Completed, AgentActivityKind.Web, detail: "screenshot",
                imagePayloadId: "payload_0123456789abcdef0123456789abcdef"),
        };

        AgentActivityGrouper.Reconcile(items);

        Assert.All(items, item => Assert.True(item.IsVisibleInFeed));
    }

    [Fact]
    public void A_run_of_screenshots_keeps_only_the_newest_at_card_size()
    {
        var items = ScreenshotRun(AgentActivityGrouper.CompactScreenshotThreshold);

        AgentActivityGrouper.Reconcile(items);

        Assert.All(items.Take(items.Count - 1), item => Assert.True(item.IsToolImageCompact));
        Assert.False(items[^1].IsToolImageCompact);
        // Compacting only changes how a card draws; every row stays in the feed.
        Assert.All(items, item => Assert.True(item.IsVisibleInFeed));
    }

    [Fact]
    public void A_before_and_after_pair_of_screenshots_stays_expanded()
    {
        var items = ScreenshotRun(AgentActivityGrouper.CompactScreenshotThreshold - 1);

        AgentActivityGrouper.Reconcile(items);

        Assert.All(items, item => Assert.False(item.IsToolImageCompact));
    }

    [Fact]
    public void A_read_image_is_never_compacted_and_does_not_count_toward_the_run()
    {
        var items = ScreenshotRun(AgentActivityGrouper.CompactScreenshotThreshold - 1);
        items.Insert(1, Item(
            AgentActivityState.Completed, AgentActivityKind.Analyze, detail: "diagram.png",
            imagePayloadId: "payload_aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"));

        AgentActivityGrouper.Reconcile(items);

        Assert.All(items, item => Assert.False(item.IsToolImageCompact));
    }

    [Fact]
    public void The_run_re_expands_when_a_row_leaves_it_and_compacts_as_a_new_one_arrives()
    {
        var items = ScreenshotRun(AgentActivityGrouper.CompactScreenshotThreshold);
        AgentActivityGrouper.Reconcile(items);
        Assert.True(items[0].IsToolImageCompact);

        // The previously newest screenshot is now one of the older ones.
        items.Add(Item(
            AgentActivityState.Completed, AgentActivityKind.Computer, detail: "step 9",
            imagePayloadId: "payload_99999999999999999999999999999999"));
        AgentActivityGrouper.Reconcile(items);

        Assert.True(items[^2].IsToolImageCompact);
        Assert.False(items[^1].IsToolImageCompact);

        items.RemoveRange(1, items.Count - 2);
        AgentActivityGrouper.Reconcile(items);

        Assert.All(items, item => Assert.False(item.IsToolImageCompact));
    }

    private static List<AgentActivityItem> ScreenshotRun(int count)
    {
        var items = new List<AgentActivityItem>();
        for (var i = 0; i < count; i++)
        {
            items.Add(Item(
                AgentActivityState.Completed,
                AgentActivityKind.Computer,
                detail: $"step {i}",
                imagePayloadId: $"payload_{i:x32}"));
        }

        return items;
    }

    private static AgentActivityItem Item(
        AgentActivityState state,
        AgentActivityKind kind,
        string? fileName = null,
        int? durationMs = null,
        string? symbol = null,
        int? count = null,
        int? added = null,
        string? detail = null,
        string? imagePayloadId = null) =>
        new(new AgentActivityModel(
            "act_11111111111111111111111111111111",
            kind,
            state,
            fileName,
            null,
            null,
            symbol,
            count,
            added,
            null,
            durationMs,
            "succeeded",
            null,
            null,
            null,
            detail,
            ImagePayloadId: imagePayloadId));
}
