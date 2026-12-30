using System.Xml.Linq;
using RuApp.Services;
using Xunit;

namespace RuApp.Tests;

/// <summary>
/// Chat "follow the newest message" behaviour: the shared timing constants that
/// drive it, and the new-messages pill that lets the user jump back to the bottom.
/// Asserted against the real constants and the markup tree, so tuning a timer in
/// one place cannot silently break the contract, and reordering markup cannot
/// break the test.
/// </summary>
public sealed class ChatFollowContractTests
{
    [Fact]
    public void Follow_smoothing_is_a_usable_time_window()
    {
        // Around 60ms: slow enough to glide, fast enough to track a streaming reply,
        // and the viewport only counts as bottom within a pixel.
        Assert.InRange(TranscriptScrollController.SmoothingTauSeconds, 0.03, 0.12);
        Assert.InRange(ChatScrollPolicy.AtBottomTolerance, 0.5, 2.0);
    }

    [Fact]
    public void Batch_and_wave_timings_keep_progress_rows_readable()
    {
        // A burst of deltas is coalesced into one render pass, but the window must not
        // outlast the burst: measured against a real run the frames of a single tool
        // call span about 47ms, and a window longer than that held the whole call back
        // and rendered it in one lump. Above one 60Hz frame, below the shortest burst.
        Assert.InRange(UiTiming.ActivityFlushBatch, TimeSpan.FromMilliseconds(16), TimeSpan.FromMilliseconds(32));

        // A lone frame skips the window entirely and renders on the next dispatcher
        // turn. There is deliberately no minimum hold on a completion: holding a
        // finished row is what made the feed stand still and then jump.
        Assert.True(
            UiTiming.WaveFrame < TimeSpan.FromMilliseconds(47),
            $"WaveFrame {UiTiming.WaveFrame} must be shorter than one tool-call burst.");

        Assert.InRange(UiTiming.ActivityWavePeriodSeconds, 0.1, 5.0);
    }

    [Fact]
    public void Every_polling_interval_is_bounded_below_a_human_timescale()
    {
        // A poll faster than this would spin the backend; slower would read as broken.
        var polls = new[]
        {
            UiTiming.SessionsPoll,
            UiTiming.ReconnectPoll,
            UiTiming.ModelSaveFailure,
            UiTiming.ContextMeterDebounce,
            UiTiming.GroupedPublishCoalesce,
            UiTiming.DiagnosticFilterDebounce,
        };

        Assert.All(polls, poll =>
            Assert.InRange(poll, TimeSpan.FromMilliseconds(100), TimeSpan.FromSeconds(10)));
    }

    [Fact]
    public void Chat_has_a_new_messages_pill_bound_to_a_jump_handler()
    {
        var document = GuiSource.Xml("Views", "ChatView.xaml");
        var named = GuiSource.NamedElements(document);

        Assert.True(named.ContainsKey("NewMessagesPill"), "NewMessagesPill must exist.");

        var pill = named["NewMessagesPill"];
        Assert.True(GuiSource.HasAttribute(pill, "AutomationId"), "The pill needs an automation id.");

        // It is reachable: every click handler the markup names is defined in the
        // code-behind. Searching the file for one handler name would pass on a stale
        // definition the markup no longer points at.
        var code = GuiSource.ViewText("ChatView");
        var handlers = GuiSource.ClickHandlers(document);
        Assert.NotEmpty(handlers);
        Assert.All(handlers, handler => Assert.True(
            GuiSource.HasMember(code, handler),
            $"Markup wires Click=\"{handler}\" but the code-behind does not define it."));
    }

    [Fact]
    public void Bulk_reload_never_scrolls_on_pre_reset_numbers()
    {
        // A ReplaceAll drops the virtualized panel before it measures: offsets
        // read before layout belong to the old content. A fresh open flushes
        // reset/realization before paint; a turn-end reload restores its anchor.
        var code = GuiSource.ViewText("ChatView");

        var open = GuiSource.MethodBody(code, "OpenSessionAsync");
        Assert.Contains("Messages.ReplaceAll(opened)", open, StringComparison.Ordinal);
        Assert.Contains("PositionOpenedTranscript()", open, StringComparison.Ordinal);
        Assert.DoesNotContain("RunAfterLayout(ScrollToLatestAfterLayout)", open, StringComparison.Ordinal);
        Assert.DoesNotContain("ScrollChatToBottom()", open, StringComparison.Ordinal);

        // A turn-end reload merges rows instead of resetting the list: the Reset
        // painted the top of the transcript before its scroll came back.
        var reload = GuiSource.MethodBody(code, "ReloadSessionHistoryAsync");
        Assert.DoesNotContain("Messages.ReplaceAll(", reload, StringComparison.Ordinal);
        Assert.Contains("TranscriptReconciler.Apply(", reload, StringComparison.Ordinal);
        Assert.Contains("wasFollowing", reload, StringComparison.Ordinal);
        Assert.Contains("RunAfterLayout(ScrollChatToBottom)", reload, StringComparison.Ordinal);
        // Kept rows must leave the run's live collection, and only after the merge
        // decided which rows stay.
        Assert.True(reload.IndexOf("TranscriptReconciler.Apply(", StringComparison.Ordinal)
            < reload.LastIndexOf("DetachAgentActivitiesFromMessages()", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("AgentActivitySegments")]
    [InlineData("AgentActivityFeed")]
    public void Lists_inside_a_transcript_row_measure_in_one_pass(string automationId)
    {
        // The ListView virtualizes rows; a virtualizing panel nested in one waits for the
        // outer viewport before realizing its slices, so the row would measure late.
        var document = GuiSource.Xml("Views", "ChatView.xaml");
        var list = document.Descendants().Single(element => element.Name.LocalName == "ItemsControl"
            && (string?)element.Attribute("AutomationProperties.AutomationId") == automationId);
        var panel = list.Descendants().Single(element => element.Parent?.Name.LocalName == "ItemsPanelTemplate");
        Assert.Equal("StackPanel", panel.Name.LocalName);
    }

    [Fact]
    public void Transcript_rows_expand_their_templates_when_realized()
    {
        // Scrolling placeholders let a reset paint empty minimum-height rows and fill
        // them on later frames, which made an opened session grow under the reader.
        var document = GuiSource.Xml("Views", "ChatView.xaml");
        var list = GuiSource.NamedElements(document)["ChatListView"];
        Assert.Equal("False", (string?)list.Attribute("ShowsScrollingPlaceholders"));
    }

    [Fact]
    public void Session_open_lays_out_the_side_panel_with_the_incoming_transcript()
    {
        var code = GuiSource.ViewText("ChatView");
        var open = GuiSource.MethodBody(code, "OpenSessionAsync");
        int defer = open.IndexOf("DeferSidePanelLayout()", StringComparison.Ordinal);
        int firstAwait = open.IndexOf("await _apiService.ActivateSessionAsync", StringComparison.Ordinal);
        int replace = open.IndexOf("Messages.ReplaceAll(opened)", StringComparison.Ordinal);
        int end = open.IndexOf("EndSidePanelLayoutDeferral()", replace, StringComparison.Ordinal);
        int position = open.IndexOf("PositionOpenedTranscript()", StringComparison.Ordinal);
        Assert.True(defer >= 0 && defer < firstAwait);
        Assert.True(end > replace && end < position);
        // Every exit of a current open ends the deferral, failures included.
        var final = open[open.IndexOf("finally", StringComparison.Ordinal)..];
        Assert.Contains("EndSidePanelLayoutDeferral()", final, StringComparison.Ordinal);
        var layout = GuiSource.MethodBody(code, "UpdateSidePanelLayout");
        Assert.Contains("IsSidePanelLayoutDeferred", layout, StringComparison.Ordinal);
        // A panel the incoming session hides leaves at once: its exit fade would keep
        // the width reserved and widen the new rows after they painted.
        var ending = GuiSource.MethodBody(code, "EndSidePanelLayoutDeferral");
        Assert.Contains("CancelVisibilityAnimations()", ending, StringComparison.Ordinal);
        Assert.DoesNotContain("PlayVisibilityExit", ending, StringComparison.Ordinal);
    }

    [Fact]
    public void Near_bottom_requires_a_consistent_read()
    {
        // maxOffset - verticalOffset is also true when the offset reads past
        // the extent: a shrinking transcript (bulk reload, row recycle) then
        // reads as "near bottom" and every scroll call yanks the reader upward
        // to a transient extent. All three nearness sites share one helper.
        var code = GuiSource.ViewText("ChatView");

        // Behaviour is tested on the shared policy; this pins the controller entry
        // points to it so a following flag cannot bypass validity again.
        var controller = GuiSource.Text("Services", "TranscriptScrollController.cs");
        foreach (var member in new[] { "ObserveViewChanged", "OnFrame" })
        {
            Assert.Contains(
                "ChatScrollPolicy.",
                GuiSource.MethodBody(controller, member),
                StringComparison.Ordinal);
        }
        Assert.Contains(
            "ObserveViewChanged",
            GuiSource.MethodBody(code, "OnChatScrollViewChanged"),
            StringComparison.Ordinal);
    }

    [Fact]
    public void Deferred_layout_work_runs_low_priority_and_never_throws()
    {
        // MethodBody cannot tell the declaration apart from a call site that
        // passes a lambda, so this locates the declaration itself and reads a
        // bounded window: the three markers below are jointly distinctive of
        // the helper and of nothing else.
        var code = GuiSource.ViewText("ChatView");
        int declaration = code.IndexOf("private void RunAfterLayout(Action action)", StringComparison.Ordinal);
        Assert.True(declaration >= 0, "RunAfterLayout must be declared.");

        string window = code.Substring(declaration, Math.Min(1500, code.Length - declaration));
        Assert.Contains("DispatcherQueuePriority.Low", window, StringComparison.Ordinal);
        Assert.Contains("AppendTraceLine", window, StringComparison.Ordinal);
        Assert.Contains("ArgumentNullException.ThrowIfNull(action)", window, StringComparison.Ordinal);
    }

    [Fact]
    public void Restoring_a_draft_is_scoped_per_session()
    {
        // Composer drafts are keyed by session, so switching chats must not carry
        // one session's half-typed message into another. The rule lives in
        // ComposerDraftStore behind ChatComposerViewModel and is asserted by
        // ChatComposerViewModelTests; this checks the view reaches it rather than
        // keeping a map of its own.
        var code = GuiSource.ViewText("ChatView");

        Assert.DoesNotContain("ComposerDraftStore", code, StringComparison.Ordinal);
        Assert.Contains("Composer.RestoreDraft", GuiSource.MethodBody(code, "RestoreComposerDraft"), StringComparison.Ordinal);
        Assert.Contains("Composer.EditDraft", GuiSource.MethodBody(code, "OnChatInputTyping"), StringComparison.Ordinal);
        // The outgoing save names the incoming session as the destination, so the
        // draft of the session being switched to is never evicted to make room.
        string open = GuiSource.MethodBody(code, "OpenSessionAsync");
        Assert.Contains("RetainComposerDraft(checkOnly: true, destinationSessionId: sessionId)", open, StringComparison.Ordinal);
        Assert.Contains("RetainComposerDraft(checkOnly: false, destinationSessionId: sessionId)", open, StringComparison.Ordinal);
        Assert.Contains("Composer.RetainDraft", GuiSource.MethodBody(code, "RetainComposerDraft"), StringComparison.Ordinal);
        Assert.Contains("destinationSessionId", GuiSource.MethodBody(code, "RetainComposerDraft"), StringComparison.Ordinal);
    }
}
