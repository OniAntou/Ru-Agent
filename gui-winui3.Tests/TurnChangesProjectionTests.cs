using System.Collections.ObjectModel;
using RuAgent.Client;
using RuAgent.Protocol.Harness;
using RuApp.Models;
using RuApp.Services;
using Xunit;

namespace RuApp.Tests;

public sealed class TurnChangesProjectionTests
{
    [Fact]
    public void Only_completed_edits_with_a_file_identity_are_counted()
    {
        var message = Message(Edit("ok", "a.cs", 3, 1),
            Edit("failed", "b.cs", 20, 20, AgentActivityState.Failed),
            Edit("running", "c.cs", 20, 20, AgentActivityState.Started),
            Edit("missing", "", 20, 20),
            new AgentActivityItem(Wire("read", "d.cs", 20, 20) with { Kind = AgentActivityKind.Explore }));
        var summary = TurnChangesProjection.ForMessage(message);
        Assert.Equal("Edited 1 file", summary.Title);
        Assert.Equal("a.cs", Assert.Single(summary.Files).Path);
        Assert.Equal(3, summary.Added);
        Assert.Equal(1, summary.Removed);
    }

    [Fact]
    public void Repeated_files_are_grouped_and_replayed_activities_are_counted_once()
    {
        var summary = TurnChangesProjection.ForMessage(Message(
            Edit("one", @"src\A.cs", 2, 1), Edit("one", "src/A.cs", 5, 3),
            Edit("two", "SRC/a.cs", 4, 0), Edit("three", "other.cs", 1, 1)));
        Assert.Equal(2, summary.Files.Count);
        Assert.Equal(9, summary.Files[0].Added);
        Assert.Equal(3, summary.Files[0].Removed);
        Assert.Equal(2, summary.Files[0].Edits.Count);
        Assert.Equal(10, summary.Added);
        Assert.Equal(4, summary.Removed);
    }

    [Fact]
    public void The_latest_failed_activity_does_not_leave_an_old_success_in_totals()
    {
        var summary = TurnChangesProjection.ForMessage(Message(Edit("same", "a.cs", 3, 1),
            Edit("same", "a.cs", 3, 1, AgentActivityState.Failed)));
        Assert.Empty(summary.Files);
    }

    [Fact]
    public void Streaming_and_non_assistant_messages_have_no_summary()
    {
        var message = Message(Edit("one", "a.cs", 1, 0));
        message.IsStreaming = true;
        Assert.Empty(TurnChangesProjection.ForMessage(message).Files);
        message.IsStreaming = false;
        message.Role = "user";
        Assert.Empty(TurnChangesProjection.ForMessage(message).Files);
    }

    [Fact]
    public void Turns_keep_their_own_totals_after_history_replay_and_later_edits()
    {
        var first = Message(Edit("old", "a.cs", 2, 1));
        first.SourceRunId = "run-one";
        var second = Message(Edit("new", "a.cs", 8, 4));
        second.SourceRunId = "run-two";
        Assert.Equal(2, TurnChangesProjection.ForMessage(first).Added);
        Assert.Equal(8, TurnChangesProjection.ForMessage(second).Added);
    }

    [Fact]
    public void Missing_line_counts_remain_unknown_instead_of_becoming_zero()
    {
        var summary = TurnChangesProjection.ForMessage(Message(Edit("one", "a.cs", null, 0),
            Edit("two", "a.cs", 2, 0)));
        Assert.Null(summary.Added);
        Assert.Equal("—", summary.AddedText);
        Assert.Null(summary.Files[0].Added);
        Assert.Equal("−0", summary.RemovedText);
    }

    [Fact]
    public void Totals_do_not_overflow_an_int_in_large_turns()
    {
        var summary = TurnChangesProjection.ForMessage(Message(Edit("one", "a.cs", int.MaxValue, 0),
            Edit("two", "b.cs", int.MaxValue, 0)));
        Assert.Equal(2L * int.MaxValue, summary.Added);
    }

    [Fact]
    public void Multiple_hunks_keep_their_own_before_after_and_line_numbers()
    {
        var first = new AgentActivityItem(Wire("one", "a.cs", 1, 1) with
        {
            LineStart = 7, Detail = AgentEditPreviewCodec.Encode("old one", "new one"),
        });
        var second = new AgentActivityItem(Wire("two", "a.cs", 1, 1) with
        {
            LineStart = 42, Detail = AgentEditPreviewCodec.Encode("old two", "new two"),
        });
        var file = Assert.Single(TurnChangesProjection.ForMessage(Message(first, second)).Files);
        Assert.Equal(2, file.Edits.Count);
        Assert.Equal("old one", file.Edits[0].BeforeText);
        Assert.Equal("new two", file.Edits[1].AfterText);
        Assert.Equal(42, file.Edits[1].StartLine);
        Assert.True(file.Edits[0].HasPreview);
        Assert.False(Assert.Single(TurnChangesProjection.ForMessage(Message(Edit("no-preview", "b.cs", 1, 0))).Files).Edits[0].HasPreview);
    }

    [Fact]
    public void A_file_deleted_in_the_turn_is_not_summarized()
    {
        // The card describes what the turn left standing; a completed file_delete is
        // not a changed file and is absent from the list and the totals.
        var summary = TurnChangesProjection.ForMessage(Message(
            Edit("write", "old.txt", 5, 1),
            Delete("delete", "old.txt"),
            Edit("keep", "keep.txt", 2, 0)));

        var file = Assert.Single(summary.Files);
        Assert.Equal("keep.txt", file.Path);
        Assert.Equal(2, summary.Added);
        Assert.Equal(0, summary.Removed);
    }

    [Fact]
    public void A_file_deleted_then_written_again_is_summarized()
    {
        var summary = TurnChangesProjection.ForMessage(Message(
            Edit("one", "again.txt", 1, 0),
            Delete("delete", "again.txt"),
            Edit("two", "again.txt", 3, 0)));

        var file = Assert.Single(summary.Files);
        Assert.Equal("again.txt", file.Path);
        Assert.Equal(4, summary.Added);
    }

    [Fact]
    public void A_summary_is_a_snapshot_of_recorded_edits_not_current_filesystem_content()
    {
        var edit = Edit("one", "a.cs", 1, 0);
        var message = Message(edit);
        var before = TurnChangesProjection.ForMessage(message);
        edit.UpdateFrom(Wire("one", "a.cs", 9, 0));
        Assert.Equal(1, before.Added);
        Assert.Equal(9, TurnChangesProjection.ForMessage(message).Added);
    }

    [Fact]
    public void Rebuilt_transcript_restores_each_turn_summary_by_run_identity()
    {
        var rows = SessionTranscriptBuilder.Build(
            [new("user", "first", "one"), new("assistant", "done first", "one"),
             new("user", "second", "two"), new("assistant", "done second", "two")],
            [new SessionRunReplay("one", [Edit("one-edit", "first.cs", 2, 1)], []),
             new SessionRunReplay("two", [Edit("two-edit", "second.cs", 7, 3)], [])]);
        var summaries = rows.Where(row => row.Role == "assistant")
            .Select(TurnChangesProjection.ForMessage).ToArray();
        Assert.Equal("first.cs", Assert.Single(summaries[0].Files).Path);
        Assert.Equal(2, summaries[0].Added);
        Assert.Equal("second.cs", Assert.Single(summaries[1].Files).Path);
        Assert.Equal(7, summaries[1].Added);
    }

    [Fact]
    public void The_card_rows_draw_one_hover_so_they_do_not_flash()
    {
        // The stock list item hover and the stock button hover stacked with different timings
        // and flashed across two rows as the pointer moved; the row button now owns the hover.
        string card = GuiSource.Text("Controls", "TurnChangesSummaryControl.xaml");
        Assert.Contains("<SolidColorBrush x:Key=\"ListViewItemBackgroundPointerOver\" Color=\"Transparent\" />", card, StringComparison.Ordinal);
        Assert.Contains("<SolidColorBrush x:Key=\"ListViewItemBackgroundPressed\" Color=\"Transparent\" />", card, StringComparison.Ordinal);
        Assert.Equal(3, card.Split("Style=\"{StaticResource RuDropdownItemButtonStyle}\"").Length - 1);
    }

    [Fact]
    public void The_card_bounds_its_file_list_and_releases_native_subscriptions()
    {
        var card = GuiSource.Xml("Controls", "TurnChangesSummaryControl.xaml");
        Assert.Equal("ListView", GuiSource.Require(card, "FilesList").Name.LocalName);
        Assert.Equal("320", (string?)GuiSource.Require(card, "FilesList").Attribute("MaxHeight"));
        var code = GuiSource.Text("Controls", "TurnChangesSummaryControl.xaml.cs");
        var cleanup = GuiSource.MethodBody(code, "StopObserving");
        Assert.Contains("PropertyChanged -=", cleanup, StringComparison.Ordinal);
        Assert.Contains("CollectionChanged -=", cleanup, StringComparison.Ordinal);
        var navigation = GuiSource.Text("Controls", "TurnChangesSummaryControl.Details.cs");
        Assert.DoesNotContain("ContentDialog", navigation, StringComparison.Ordinal);
        Assert.Contains("DetailsRequested?.Invoke", GuiSource.MethodBody(navigation, "RequestDetails"), StringComparison.Ordinal);
    }

    [Fact]
    public void Turn_cards_navigate_to_the_existing_changes_list_without_a_separate_reader()
    {
        var transcript = GuiSource.Xml("Views", "ChatView.xaml");
        var card = Assert.Single(transcript.Descendants(), element => element.Name.LocalName == "TurnChangesSummaryControl");
        Assert.Equal("OnTurnChangesRequested", (string?)card.Attribute("DetailsRequested"));

        var panel = GuiSource.Xml("Controls", "AgentSidePanelControl.xaml");
        var changes = GuiSource.Require(panel, "ChangesBody");
        Assert.Contains(changes, GuiSource.Require(panel, "ChangesList").Ancestors());
        Assert.DoesNotContain(changes.Descendants(), element => element.Name.LocalName is "ComboBox" or "TurnChangesDetailsControl");
        Assert.DoesNotContain(changes.Descendants(), element => (string?)element.Attribute("Click") == "OnSessionChangesClick");

        var view = GuiSource.ViewText("ChatView");
        var open = GuiSource.MethodBody(view, "OnTurnChangesRequested");
        Assert.Contains("Messages.Contains(owner)", open, StringComparison.Ordinal);
        Assert.Contains("owner.SessionId, _activeSessionId", open, StringComparison.Ordinal);
        Assert.Contains("TurnChangesProjection.ForMessage(owner)", open, StringComparison.Ordinal);
        Assert.Contains("OpenSidePanelTab(SidePanelTabKind.Changes)", open, StringComparison.Ordinal);
        Assert.Contains("SidePanel.RevealChange(_focusedChangeActivityId)", open, StringComparison.Ordinal);
        Assert.Contains("ClearChangeNavigation", GuiSource.MethodBody(view, "ResetAgentState"), StringComparison.Ordinal);
        Assert.Contains("ClearChangeNavigation", GuiSource.MethodBody(view, "Dispose"), StringComparison.Ordinal);
        // Changes now uses the same overlay as every tab whenever the chat cannot dock:
        // narrow or empty chats open it over the conversation instead of only when a
        // turn card explicitly asked for it.
        string overlay = GuiSource.MethodBody(view, "IsSidePanelOverlay");
        Assert.Contains("AgentSidePanelMode.Panel", overlay, StringComparison.Ordinal);
        Assert.Contains("!CanShowSidePanel()", overlay, StringComparison.Ordinal);
        Assert.Contains("HasSidePanelContent()", overlay, StringComparison.Ordinal);
    }

    [Fact]
    public void Transcript_places_the_card_after_reply_text_and_before_message_actions()
    {
        var doc = GuiSource.Xml("Views", "ChatView.xaml");
        var reply = GuiSource.Require(doc, "AgentReplyTextBlock");
        var children = reply.Parent!.Elements().ToArray();
        int textIndex = Array.IndexOf(children, reply);
        Assert.Equal("TurnChangesSummaryControl", children[textIndex + 1].Name.LocalName);
        Assert.Equal("{x:Bind}", (string?)children[textIndex + 1].Attribute("Message"));
    }

    [Fact]
    public void A_run_split_by_a_steer_shows_one_card_with_every_change_on_its_last_reply()
    {
        var first = Edit("act_1", "file_1.txt", 2, 0);
        var steer = new AgentActivityItem(new AgentActivityModel("act_" + new string('8', 32) + "_steer",
            AgentActivityKind.Steer, AgentActivityState.Completed, null, null, null, null, null, null, null, null,
            "succeeded", null, null, null, Detail: "5 more"));
        var second = Edit("act_2", "file_6.txt", 2, 0);
        var message = new ChatMessageItem
        {
            Role = "assistant",
            Segments = new ObservableCollection<AssistantSegment>
            {
                new ActivitySegment(first.ActivityId, first), new TextSegment("Created."),
                new ActivitySegment(steer.ActivityId, steer),
                new ActivitySegment(second.ActivityId, second), new TextSegment("Five more created."),
            },
        };

        var shown = TranscriptSteerSplitter.Split(message);

        Assert.Equal(new[] { "assistant", "user", "assistant" }, shown.Select(item => item.Role));
        Assert.Empty(TurnChangesProjection.ForMessage(shown[0]).Files);
        Assert.Equal(new[] { "file_1.txt", "file_6.txt" },
            TurnChangesProjection.ForMessage(shown[2]).Files.Select(file => file.Path));
    }

    private static ChatMessageItem Message(params AgentActivityItem[] edits) => new()
    {
        Role = "assistant", AgentActivities = new ObservableCollection<AgentActivityItem>(edits),
    };

    private static AgentActivityItem Edit(string id, string path, int? added, int? removed,
        AgentActivityState state = AgentActivityState.Completed) => new(Wire(id, path, added, removed) with { State = state });

    private static AgentActivityItem Delete(string id, string path) =>
        new(Wire(id, path, null, null) with { ToolDisplay = "Delete" });

    private static AgentActivityModel Wire(string id, string path, int? added, int? removed) => new(
        id, AgentActivityKind.Edit, AgentActivityState.Completed, path, null, null, null,
        null, added, removed, null, "succeeded", null, null, null);
}
