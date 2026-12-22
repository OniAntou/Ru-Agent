using RuAgent.Client;
using RuAgent.Protocol.Harness;
using RuApp.Models;
using RuApp.Services;
using RuApp.Views;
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
            Item(AgentActivityState.Completed, AgentActivityKind.Edit, fileName: "LLM", durationMs: 19),
            Item(AgentActivityState.Completed, AgentActivityKind.Edit, fileName: "LLM", durationMs: 21),
            Item(AgentActivityState.Completed, AgentActivityKind.Edit, fileName: "Docs", durationMs: 9),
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

    [Fact]
    public void Consecutive_completed_reads_collapse_into_one_summary_row()
    {
        var items = new List<AgentActivityItem>
        {
            Read("a.cs", 10),
            Read("b.cs", 20),
            Read("c.cs", 30),
        };

        AgentActivityGrouper.Reconcile(items);

        Assert.True(items[0].IsVisibleInFeed);
        Assert.False(items[1].IsVisibleInFeed);
        Assert.False(items[2].IsVisibleInFeed);
        Assert.Equal("Read", items[0].RowVerb);
        Assert.Equal("3 files", items[0].RowSubject);
        Assert.Equal("Read 3 files", items[0].DisplayText);
        Assert.Equal("Read 3 files", items[0].CompletedText);
        Assert.Equal(string.Empty, items[0].RowMeta);
        Assert.Equal(60, items[0].EffectiveDurationMs);
        Assert.Equal("FeedGroupLabel", ChatView.ActivityLabelElementName(items[0]));
        Assert.Equal(new[] { "Read a.cs", "Read b.cs", "Read c.cs" },
            items[0].FeedGroupDetails.Select(detail => detail.DisplayText));
        Assert.Same(items[0], items[0].FeedGroupDetails[0].Source);
        Assert.Same(items[1], items[0].FeedGroupDetails[1].Source);
        Assert.Same(items[2], items[0].FeedGroupDetails[2].Source);
        // Hidden members keep their own data for history and later rebuilds.
        Assert.Equal("Read b.cs", items[1].CompletedText);
        Assert.Equal("Read c.cs", items[2].CompletedText);
    }

    [Fact]
    public void A_group_starts_folded_and_opens_its_original_rows()
    {
        var items = new List<AgentActivityItem> { Read("a.cs"), Read("b.cs") };
        AgentActivityGrouper.Reconcile(items);
        var leader = items[0];

        Assert.True(leader.ShowFeedGroupToggle);
        Assert.False(leader.IsFeedGroupExpanded);
        Assert.False(leader.ShowFeedGroupDetails);
        Assert.Equal("\uE76C", leader.FeedGroupChevronGlyph);
        Assert.Equal("Show details for Read 2 files", leader.FeedGroupToggleLabel);
        Assert.False(leader.ShowPlainHeader);

        var changes = new List<string?>();
        leader.PropertyChanged += (_, e) => changes.Add(e.PropertyName);
        leader.IsFeedGroupExpanded = true;

        Assert.True(leader.IsFeedGroupExpanded);
        Assert.True(leader.ShowFeedGroupDetails);
        Assert.Equal("\uE70D", leader.FeedGroupChevronGlyph);
        Assert.Equal("Collapse details for Read 2 files", leader.FeedGroupToggleLabel);
        Assert.Contains(nameof(AgentActivityItem.ShowFeedGroupDetails), changes);
        Assert.Contains(nameof(AgentActivityItem.FeedGroupChevronGlyph), changes);
        Assert.Contains(nameof(AgentActivityItem.FeedGroupToggleLabel), changes);
        Assert.Equal(new[] { "Read a.cs", "Read b.cs" },
            leader.FeedGroupDetails.Select(detail => detail.DisplayText));
    }

    [Fact]
    public void An_open_group_keeps_its_state_and_header_when_more_rows_join()
    {
        var items = new List<AgentActivityItem> { Read("a.cs"), Read("b.cs") };
        AgentActivityGrouper.Reconcile(items);
        var leader = items[0];
        leader.IsFeedGroupExpanded = true;

        items.Add(Read("c.cs"));
        AgentActivityGrouper.Reconcile(items);

        Assert.True(ReferenceEquals(leader, items[0]));
        Assert.True(leader.IsVisibleInFeed);
        Assert.False(items[1].IsVisibleInFeed);
        Assert.False(items[2].IsVisibleInFeed);
        Assert.True(leader.IsFeedGroupExpanded);
        Assert.True(leader.ShowFeedGroupDetails);
        Assert.Equal("Read 3 files", leader.DisplayText);
        Assert.Equal("Collapse details for Read 3 files", leader.FeedGroupToggleLabel);
        Assert.Equal(new[] { "Read a.cs", "Read b.cs", "Read c.cs" },
            leader.FeedGroupDetails.Select(detail => detail.DisplayText));
        Assert.Same(items[2], leader.FeedGroupDetails[2].Source);
    }

    [Fact]
    public void Expanded_details_keep_each_rows_line_range_as_meta()
    {
        var items = new List<AgentActivityItem>
        {
            Item(AgentActivityState.Completed, AgentActivityKind.Analyze, fileName: "a.cs",
                toolDisplay: "View", lineStart: 1, lineEnd: 20),
            Item(AgentActivityState.Completed, AgentActivityKind.Analyze, fileName: "b.cs",
                toolDisplay: "View", lineStart: 5, lineEnd: 7),
        };

        AgentActivityGrouper.Reconcile(items);

        // The group header stays range-free; only individual read rows carry the range.
        Assert.Equal("Read 2 files", items[0].DisplayText);
        Assert.Equal(string.Empty, items[0].RowMeta);
        Assert.Equal(new[] { "Read a.cs \u00B7 L1\u201320", "Read b.cs \u00B7 L5\u20137" },
            items[0].FeedGroupDetails.Select(detail => detail.DisplayText));
    }

    [Fact]
    public void Reads_of_the_same_file_count_once_in_the_summary()
    {
        var items = new List<AgentActivityItem>
        {
            Read("a.cs"),
            Read("a.cs"),
            Read("b.cs"),
        };

        AgentActivityGrouper.Reconcile(items);

        Assert.True(items[0].IsVisibleInFeed);
        Assert.False(items[1].IsVisibleInFeed);
        Assert.False(items[2].IsVisibleInFeed);
        Assert.Equal("Read 2 files", items[0].DisplayText);
        Assert.Equal(3, items[0].FeedGroupDetails.Count);
    }

    [Fact]
    public void Consecutive_completed_lists_collapse_into_one_summary_row()
    {
        var items = new List<AgentActivityItem>
        {
            ListRow("src", 5),
            ListRow("tests", 7),
        };

        AgentActivityGrouper.Reconcile(items);

        Assert.True(items[0].IsVisibleInFeed);
        Assert.False(items[1].IsVisibleInFeed);
        Assert.Equal("Listed", items[0].RowVerb);
        Assert.Equal("2 folders", items[0].RowSubject);
        Assert.Equal("Listed 2 folders", items[0].DisplayText);
        Assert.Equal(12, items[0].EffectiveDurationMs);
        Assert.Equal(new[] { "Listed src", "Listed tests" },
            items[0].FeedGroupDetails.Select(detail => detail.DisplayText));
    }

    [Fact]
    public void Reads_and_lists_are_grouped_separately()
    {
        var items = new List<AgentActivityItem>
        {
            Read("a.cs"),
            Read("b.cs"),
            ListRow("src"),
            ListRow("tests"),
        };

        AgentActivityGrouper.Reconcile(items);

        Assert.True(items[0].IsVisibleInFeed);
        Assert.False(items[1].IsVisibleInFeed);
        Assert.True(items[2].IsVisibleInFeed);
        Assert.False(items[3].IsVisibleInFeed);
        Assert.Equal("Read 2 files", items[0].DisplayText);
        Assert.Equal("Listed 2 folders", items[2].DisplayText);
    }

    [Fact]
    public void Running_failed_and_image_rows_stay_visible_and_break_runs()
    {
        var items = new List<AgentActivityItem>
        {
            Read("a.cs"),
            Read("running.cs", state: AgentActivityState.Started),
            Read("b.cs"),
            Read("c.cs"),
            Read("failed.cs", state: AgentActivityState.Failed),
            Read("d.cs"),
            Read("image.png", imagePayloadId: "payload_0123456789abcdef0123456789abcdef"),
            Read("e.cs"),
        };

        AgentActivityGrouper.Reconcile(items);

        Assert.True(items[0].IsVisibleInFeed);
        Assert.True(items[1].IsVisibleInFeed);
        Assert.True(items[2].IsVisibleInFeed);
        Assert.False(items[3].IsVisibleInFeed);
        Assert.Equal("Read 2 files", items[2].DisplayText);
        Assert.True(items[4].IsVisibleInFeed);
        Assert.True(items[5].IsVisibleInFeed);
        Assert.True(items[6].IsVisibleInFeed);
        Assert.True(items[7].IsVisibleInFeed);
    }

    [Fact]
    public void A_group_is_recomputed_when_the_run_no_longer_exists()
    {
        var items = new List<AgentActivityItem>
        {
            Read("a.cs"),
            Read("b.cs"),
        };
        AgentActivityGrouper.Reconcile(items);
        var leader = items[0];
        leader.IsFeedGroupExpanded = true;
        Assert.Equal("Read 2 files", leader.DisplayText);

        items.RemoveAt(1);
        AgentActivityGrouper.Reconcile(items);

        Assert.True(leader.IsVisibleInFeed);
        Assert.False(leader.IsFeedGrouped);
        Assert.False(leader.IsFeedGroupExpanded);
        Assert.False(leader.ShowFeedGroupToggle);
        Assert.False(leader.ShowFeedGroupDetails);
        Assert.True(leader.ShowPlainHeader);
        Assert.Empty(leader.FeedGroupDetails);
        Assert.Equal("Read", leader.RowVerb);
        Assert.Equal("a.cs", leader.RowSubject);
        Assert.Equal("Read a.cs", leader.DisplayText);
    }

    [Fact]
    public void Reconciling_an_unchanged_group_publishes_nothing()
    {
        var items = new List<AgentActivityItem>
        {
            Read("a.cs"),
            Read("b.cs"),
        };
        AgentActivityGrouper.Reconcile(items);
        items[0].IsFeedGroupExpanded = true;
        var changes = new List<string?>();
        foreach (var row in items) row.PropertyChanged += (_, e) => changes.Add(e.PropertyName);

        for (int i = 0; i < 10; i++) AgentActivityGrouper.Reconcile(items);

        Assert.Empty(changes);
        Assert.Equal("Read 2 files", items[0].DisplayText);
        Assert.Equal(2, items[0].FeedGroupDetails.Count);
    }

    [Fact]
    public void Help_docs_and_glob_rows_are_not_read_or_list_groups()
    {
        var docs = new List<AgentActivityItem>
        {
            Item(AgentActivityState.Completed, AgentActivityKind.Analyze, fileName: "a",
                detail: "approval reasons", toolDisplay: "Docs"),
            Item(AgentActivityState.Completed, AgentActivityKind.Analyze, fileName: "b",
                detail: "tool policy", toolDisplay: "Docs"),
        };
        var globs = new List<AgentActivityItem>
        {
            Item(AgentActivityState.Completed, AgentActivityKind.Explore, detail: "*.cs", toolDisplay: "Glob"),
            Item(AgentActivityState.Completed, AgentActivityKind.Explore, detail: "*.md", toolDisplay: "Glob"),
        };

        AgentActivityGrouper.Reconcile(docs);
        AgentActivityGrouper.Reconcile(globs);

        Assert.All(docs, item => Assert.True(item.IsVisibleInFeed));
        Assert.All(globs, item => Assert.True(item.IsVisibleInFeed));
    }

    private static AgentActivityItem Read(
        string fileName, int? durationMs = null,
        AgentActivityState state = AgentActivityState.Completed,
        string? imagePayloadId = null) =>
        Item(state, AgentActivityKind.Analyze, fileName: fileName, durationMs: durationMs,
            imagePayloadId: imagePayloadId, toolDisplay: "View");

    private static AgentActivityItem ListRow(
        string folder, int? durationMs = null,
        AgentActivityState state = AgentActivityState.Completed) =>
        Item(state, AgentActivityKind.Explore, fileName: folder, durationMs: durationMs,
            toolDisplay: "List");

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
        string? imagePayloadId = null,
        string? toolDisplay = null,
        int? lineStart = null,
        int? lineEnd = null) =>
        new(new AgentActivityModel(
            "act_11111111111111111111111111111111",
            kind,
            state,
            fileName,
            lineStart,
            lineEnd,
            symbol,
            count,
            added,
            null,
            durationMs,
            "succeeded",
            toolDisplay,
            null,
            null,
            detail,
            ImagePayloadId: imagePayloadId));
}
