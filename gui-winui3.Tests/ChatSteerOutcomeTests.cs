using RuAgent.Protocol.Harness;
using RuApp.Models;
using RuApp.Services;
using Xunit;

namespace RuApp.Tests;

/// <summary>
/// Where a steer's answer goes. The POST can outlive its chat, so the decision is made
/// against the session and open generation captured before the request, never against
/// whichever chat happens to be on screen when the Host answers (ADR 0056).
/// </summary>
public sealed class ChatSteerOutcomePresenterTests
{
    private const string SessionA = "sess-a";
    private const string SessionB = "sess-b";
    private const long Generation = 7;
    private static readonly string PendingSteer = "steer_" + new string('1', 32);
    private static readonly string DeliveredSteer = "steer_" + new string('2', 32);

    private static AgentSteerOutcome Sent(string? steerId, string state) =>
        new(AgentSteerAttempt.Sent, SteerId: steerId, State: state);

    private static ChatSteerOutcomeAction Resolve(
        AgentSteerOutcome outcome,
        bool ownsView = true,
        bool deliveryAlreadyShown = false) =>
        ChatSteerOutcomePresenter.Resolve(
            SessionA,
            Generation,
            ownsView ? SessionA : SessionB,
            Generation,
            outcome,
            deliveryAlreadyShown);

    [Fact]
    public void A_pending_steer_waits_at_the_tail_of_its_own_chat()
    {
        Assert.Equal(
            ChatSteerOutcomeAction.ShowWaiting,
            Resolve(Sent(PendingSteer, AgentSteerLimits.StatePending)));
        Assert.Equal(
            ChatSteerOutcomeAction.ShowWaiting,
            Resolve(Sent(PendingSteer, AgentSteerLimits.StateReturned)));
    }

    [Fact]
    public void A_delivered_steer_continues_the_run_once()
    {
        Assert.Equal(
            ChatSteerOutcomeAction.ContinueDelivered,
            Resolve(Sent(DeliveredSteer, AgentSteerLimits.StateDelivered)));

        // The live feed already drew that delivery (a retried POST answered from the
        // stored row): continuing again would draw the message and split the reply twice.
        Assert.Equal(
            ChatSteerOutcomeAction.Ignore,
            Resolve(Sent(DeliveredSteer, AgentSteerLimits.StateDelivered), deliveryAlreadyShown: true));

        // Without a usable id there is nothing to match; the fallback shows it once.
        Assert.Equal(
            ChatSteerOutcomeAction.ContinueDelivered,
            Resolve(Sent("not-a-steer-id", AgentSteerLimits.StateDelivered)));
        Assert.Equal(
            ChatSteerOutcomeAction.ContinueDelivered,
            Resolve(Sent(null, AgentSteerLimits.StatePending)));
    }

    [Fact]
    public void A_run_that_ended_asks_for_the_message_back_and_a_refusal_is_reported()
    {
        Assert.Equal(
            ChatSteerOutcomeAction.RestoreToComposerThenQueue,
            Resolve(new AgentSteerOutcome(AgentSteerAttempt.NotSteerable)));
        Assert.Equal(
            ChatSteerOutcomeAction.RestoreToComposerThenReport,
            Resolve(new AgentSteerOutcome(AgentSteerAttempt.Refused, "steer_failed")));
    }

    [Fact]
    public void A_chat_that_is_no_longer_open_never_gets_a_live_view_action()
    {
        // A sent steer is already with the Host and is recovered when its chat reopens, so
        // the answer must not also write it into that chat's draft.
        foreach (var sent in new[]
                 {
                     Sent(PendingSteer, AgentSteerLimits.StatePending),
                     Sent(DeliveredSteer, AgentSteerLimits.StateDelivered),
                     Sent(PendingSteer, AgentSteerLimits.StateReturned),
                     Sent(null, AgentSteerLimits.StatePending),
                 })
        {
            Assert.Equal(
                ChatSteerOutcomeAction.Ignore,
                ChatSteerOutcomePresenter.Resolve(
                    SessionA, Generation, SessionB, Generation, sent, deliveryAlreadyShown: false));
            // The same chat reopened in a later generation is a different view too.
            Assert.Equal(
                ChatSteerOutcomeAction.Ignore,
                ChatSteerOutcomePresenter.Resolve(
                    SessionA, Generation, SessionA, Generation + 1, sent, deliveryAlreadyShown: false));
        }

        // An answer that stored nothing returns to the sending session's own draft only.
        foreach (var unsent in new AgentSteerOutcome[]
                 {
                     new(AgentSteerAttempt.NotSteerable),
                     new(AgentSteerAttempt.Refused, "steer_failed"),
                 })
        {
            Assert.Equal(
                ChatSteerOutcomeAction.RestoreToDraftSilently,
                ChatSteerOutcomePresenter.Resolve(
                    SessionA, Generation, SessionB, Generation, unsent, deliveryAlreadyShown: false));
            Assert.Equal(
                ChatSteerOutcomeAction.RestoreToDraftSilently,
                ChatSteerOutcomePresenter.Resolve(
                    SessionA, Generation, SessionA, Generation + 1, unsent, deliveryAlreadyShown: false));
        }
    }

    [Fact]
    public void The_owning_session_and_open_generation_decide_ownership()
    {
        Assert.True(ChatSteerOutcomePresenter.OwnsView(SessionA, Generation, SessionA, Generation));
        Assert.False(ChatSteerOutcomePresenter.OwnsView(SessionA, Generation, SessionB, Generation));
        Assert.False(ChatSteerOutcomePresenter.OwnsView(SessionA, Generation, SessionA, Generation + 1));
        Assert.False(ChatSteerOutcomePresenter.OwnsView(null, Generation, SessionA, Generation));
    }
}

/// <summary>
/// A chat's waiting copies are its own: a switch keeps a live run's pending message but
/// never shows, counts or positions it in another chat's transcript.
/// </summary>
public sealed class WaitingSteerLedgerTests
{
    private const string SessionA = "sess-a";
    private const string SessionB = "sess-b";
    private static readonly string FirstSteer = "steer_" + new string('1', 32);
    private static readonly string SecondSteer = "steer_" + new string('2', 32);
    private static readonly string ThirdSteer = "steer_" + new string('3', 32);

    private static ChatMessageItem Waiting(string text) => new() { Role = "user", Content = text };

    [Fact]
    public void Waiting_copies_are_seen_only_by_the_chat_they_belong_to()
    {
        var ledger = new WaitingSteerLedger();
        var forA = Waiting("for a");
        var forB = Waiting("for b");
        Assert.True(ledger.TryAdd(SessionA, FirstSteer, forA));
        Assert.True(ledger.TryAdd(SessionB, SecondSteer, forB));

        Assert.Same(forA, Assert.Single(ledger.ForSession(SessionA)));
        Assert.Same(forB, Assert.Single(ledger.ForSession(SessionB)));
        Assert.Equal(1, ledger.CountForSession(SessionA));
        Assert.Equal(0, ledger.CountForSession("sess-c"));
        Assert.Empty(ledger.ForSession("sess-c"));
        Assert.False(ledger.TryAdd(SessionA, FirstSteer, Waiting("duplicate")));

        // Reading a delivery removes exactly that chat's copy.
        Assert.True(ledger.TryTake(SecondSteer, out var read));
        Assert.Same(forB, read);
        Assert.Empty(ledger.ForSession(SessionB));
        Assert.Single(ledger.ForSession(SessionA));
        Assert.False(ledger.TryTake(ThirdSteer, out _));
    }

    [Fact]
    public void Rows_are_positioned_above_the_open_chats_waiting_copy_only()
    {
        var ledger = new WaitingSteerLedger();
        var forA = Waiting("for a");
        var forB = Waiting("for b");
        Assert.True(ledger.TryAdd(SessionA, FirstSteer, forA));
        Assert.True(ledger.TryAdd(SessionB, SecondSteer, forB));
        var messages = new List<ChatMessageItem> { Waiting("one"), forB, Waiting("two"), forA };

        Assert.Equal(3, ledger.FirstMessageIndex(messages, SessionA));
        Assert.Equal(1, ledger.FirstMessageIndex(messages, SessionB));
        Assert.Equal(-1, ledger.FirstMessageIndex(messages, "sess-c"));
    }

    [Fact]
    public void Activity_ids_are_reported_only_for_the_chat_that_owns_them()
    {
        var ledger = new WaitingSteerLedger();
        Assert.True(ledger.TryAdd(SessionA, FirstSteer, Waiting("a one")));
        Assert.True(ledger.TryAdd(SessionA, SecondSteer, Waiting("a two")));
        Assert.True(ledger.TryAdd(SessionB, ThirdSteer, Waiting("b one")));

        Assert.Equal(2, ledger.ActivityIdsForSession(SessionA).Count);
        Assert.Contains(FirstSteer, ledger.ActivityIdsForSession(SessionA));
        Assert.Contains(SecondSteer, ledger.ActivityIdsForSession(SessionA));
        Assert.Equal(new[] { ThirdSteer }, ledger.ActivityIdsForSession(SessionB).ToArray());
        Assert.Empty(ledger.ActivityIdsForSession("sess-c"));
    }

    [Fact]
    public void Keep_set_pruning_drops_a_delivered_entry_and_never_touches_another_chat()
    {
        var ledger = new WaitingSteerLedger();
        var pendingA = Waiting("still unread");
        var deliveredA = Waiting("read while away");
        var pendingB = Waiting("b waits");
        Assert.True(ledger.TryAdd(SessionA, FirstSteer, pendingA));
        Assert.True(ledger.TryAdd(SessionA, SecondSteer, deliveredA));
        Assert.True(ledger.TryAdd(SessionB, ThirdSteer, pendingB));

        // The delivered steer is the one the transcript now draws: only the pending one is kept.
        int pruned = ledger.PruneSession(SessionA, new HashSet<string>(StringComparer.Ordinal) { FirstSteer });

        Assert.Equal(1, pruned);
        Assert.Same(pendingA, Assert.Single(ledger.ForSession(SessionA)));
        // Another chat's entry is never cleared: its run may still be waiting on it.
        Assert.Same(pendingB, Assert.Single(ledger.ForSession(SessionB)));
        Assert.True(ledger.TryGet(SessionB, ThirdSteer, out var kept));
        Assert.Same(pendingB, kept);
    }

    [Fact]
    public void A_pending_entry_survives_a_reopen_whose_returned_list_is_empty()
    {
        // The Host's returned list holds only what a terminal-ish run never read, so a live
        // run's pending steer is absent from it and has no transcript row yet. The reopened
        // chat must keep its waiting copy: the run may still read it.
        var ledger = new WaitingSteerLedger();
        var pending = Waiting("sent into the live run");
        Assert.True(ledger.TryAdd(SessionA, FirstSteer, pending));

        int pruned = ledger.PruneSession(
            SessionA, ledger.ActivityIdsForSession(SessionA).ToHashSet(StringComparer.Ordinal));

        Assert.Equal(0, pruned);
        Assert.Same(pending, Assert.Single(ledger.ForSession(SessionA)));
    }
}

/// <summary>
/// Pins the seam in the view: the outcome decision happens before anything touches the
/// open chat, and waiting copies are shown and reconciled per session.
/// </summary>
public sealed class ChatSteerWiringTests
{
    [Fact]
    public void A_steer_outcome_is_decided_before_anything_touches_the_open_chat()
    {
        string code = GuiSource.ViewText("ChatView");
        string steer = GuiSource.MethodBody(code, "SteerOrQueueCurrentComposerTurnAsync");

        // The chat and its open generation are captured before the POST, so a late answer
        // cannot be applied to the chat that replaced it.
        Assert.Contains("var sessionGeneration = _sessionOpenGeneration;", steer, StringComparison.Ordinal);
        int decision = steer.IndexOf("ChatSteerOutcomePresenter.Resolve(", StringComparison.Ordinal);
        Assert.True(decision >= 0, "the steer path must resolve its outcome against the captured chat");
        foreach (string liveViewCall in new[]
                 {
                     "ShowWaitingSteer(",
                     "ContinueTurnAfterSteer(",
                     "RestoreUnsentSteer(",
                     "RestoreSteerToDraft(",
                 })
        {
            int call = steer.IndexOf(liveViewCall, StringComparison.Ordinal);
            Assert.True(call >= 0, $"the steer path must handle {liveViewCall}");
            Assert.True(decision < call, $"{liveViewCall} must run only after the ownership decision");
        }

        // Queueing stays available for the pre-send fallbacks, but the post-answer path
        // must not switch on the Host attempt directly any more.
        Assert.True(decision < steer.LastIndexOf("QueueCurrentComposerTurn()", StringComparison.Ordinal));
        Assert.DoesNotContain("switch (outcome.Attempt)", steer, StringComparison.Ordinal);

        // The pre-send bounds mirror the Host: characters and UTF-8 bytes, both before the
        // composer is cleared and the request starts.
        int clear = steer.IndexOf("Composer.ClearAfterSend(", StringComparison.Ordinal);
        Assert.True(clear > 0);
        Assert.Contains("AgentSteerLimits.MaxCharacters", steer, StringComparison.Ordinal);
        int byteBound = steer.IndexOf("AgentSteerLimits.MaxBytes", StringComparison.Ordinal);
        Assert.True(byteBound >= 0, "the steer path must check the Host's UTF-8 byte bound");
        Assert.True(byteBound < clear, "the byte bound must be checked before the composer is cleared");

        // The other chat's share of the outcome keeps text and files in its own draft.
        string draft = GuiSource.MethodBody(code, "RestoreSteerToDraft");
        Assert.Contains("Composer.ReturnToDraft(sessionId, sent.Text, sent.Attachments, sent.References)", draft, StringComparison.Ordinal);
        Assert.DoesNotContain("ChatInputTextBox", draft, StringComparison.Ordinal);
    }

    [Fact]
    public void A_retried_delivered_steer_is_shown_once()
    {
        string code = GuiSource.ViewText("ChatView");
        string steer = GuiSource.MethodBody(code, "SteerOrQueueCurrentComposerTurnAsync");

        Assert.Contains("_liveSteerActivityIds.Contains(deliveredActivityId)", steer, StringComparison.Ordinal);
        Assert.Contains("!_liveSteerActivityIds.Add(deliveredActivityId)", steer, StringComparison.Ordinal);
        Assert.True(
            steer.IndexOf("_liveSteerActivityIds.Add(deliveredActivityId)", StringComparison.Ordinal)
            < steer.IndexOf("ContinueTurnAfterSteer(", StringComparison.Ordinal),
            "the delivery must be recorded before the turn continues");
        // The activity id comes from the Host's steer id, as the feed's delivery does.
        Assert.Contains(
            "SteerActivityId(outcome.SteerId!)",
            GuiSource.MethodBody(code, "DeliveredSteerActivityId"),
            StringComparison.Ordinal);
    }

    [Fact]
    public void Waiting_copies_are_shown_counted_and_positioned_for_the_open_chat_only()
    {
        string code = GuiSource.ViewText("ChatView");
        Assert.Contains(
            "_waitingSteers.ForSession(_activeSessionId)",
            GuiSource.MethodBody(code, "RestoreWaitingSteerCopies"),
            StringComparison.Ordinal);
        Assert.Contains(
            "_waitingSteers.CountForSession(_activeSessionId)",
            GuiSource.MethodBody(code, "ShowRetainedSteerNotice"),
            StringComparison.Ordinal);
        Assert.Contains(
            "_waitingSteers.FirstMessageIndex(Messages, _activeSessionId)",
            GuiSource.MethodBody(code, "AddAboveWaitingSteers"),
            StringComparison.Ordinal);
    }

    [Fact]
    public void A_reopen_prunes_what_the_transcript_shows_as_delivered_not_what_the_host_returned()
    {
        string code = GuiSource.ViewText("ChatView");
        string restore = GuiSource.MethodBody(code, "RestoreRetainedSteersAsync");

        // A list that could not be read never prunes anything.
        Assert.Contains("retained is null", restore, StringComparison.Ordinal);
        // The prune truth is the transcript that just loaded: a delivered steer is drawn there
        // as a user message naming its SourceSteerId. The returned list only re-adds steers no
        // run read, and a live run is not tracked yet at this point of the open.
        Assert.DoesNotContain("HasLiveRunFor", code, StringComparison.Ordinal);
        Assert.DoesNotContain("retained.Select(", restore, StringComparison.Ordinal);
        Assert.Contains("PruneDeliveredWaitingSteers(sessionId, DeliveredSteerActivityIds());", restore, StringComparison.Ordinal);

        string delivered = GuiSource.MethodBody(code, "DeliveredSteerActivityIds");
        Assert.Contains("SourceSteerId", delivered, StringComparison.Ordinal);
        Assert.Contains("SteerActivityId(message.SourceSteerId!)", delivered, StringComparison.Ordinal);

        // The ledger's second argument is the set to keep, built from this chat's own entries
        // minus the delivered ones, so a pending steer is never in the pruned set.
        string prune = GuiSource.MethodBody(code, "PruneDeliveredWaitingSteers");
        Assert.Contains("_waitingSteers.ActivityIdsForSession(sessionId)", prune, StringComparison.Ordinal);
        Assert.Contains("_waitingSteers.PruneSession(sessionId, keep)", prune, StringComparison.Ordinal);
    }

    [Fact]
    public void A_run_adopted_on_reopen_reconciles_its_steer_list_after_adoption()
    {
        string code = GuiSource.ViewText("ChatView");

        // The reconcile runs only once the open's run is on hand, never before adoption.
        string adopt = GuiSource.MethodBody(code, "TryAdoptSessionRunAsync");
        Assert.Contains(
            "await ReconcileAdoptedRunSteersAsync(sessionId, run.RunId, generation, cancellationToken);",
            adopt,
            StringComparison.Ordinal);

        string reconcile = GuiSource.MethodBody(code, "ReconcileAdoptedRunSteersAsync");
        Assert.Contains("ListSteersAsync(runId, cancellationToken)", reconcile, StringComparison.Ordinal);
        Assert.Contains("IsCurrentOpen(generation)", reconcile, StringComparison.Ordinal);
        Assert.Contains("_activeSessionId", reconcile, StringComparison.Ordinal);
        // Only a delivered steer has a transcript row; a pending one is still the run's to read.
        Assert.Contains("AgentSteerLimits.StateDelivered", reconcile, StringComparison.Ordinal);
        Assert.Contains("PruneDeliveredWaitingSteers(sessionId, delivered)", reconcile, StringComparison.Ordinal);
        // The copies kept for this run's pending steers are drawn at the tail again, after the
        // delivered ones were dropped: the rebuilt transcript has no row for them yet.
        Assert.Contains("AgentSteerLimits.StatePending", reconcile, StringComparison.Ordinal);
        Assert.Contains("Messages.Add(waiting)", reconcile, StringComparison.Ordinal);
        Assert.True(
            reconcile.IndexOf("PruneDeliveredWaitingSteers(sessionId, delivered)", StringComparison.Ordinal)
                < reconcile.IndexOf("Messages.Add(waiting)", StringComparison.Ordinal),
            "delivered copies must be dropped before the kept ones are drawn");

        // The view reads the run's list through the controller, never through its client.
        string controller = GuiSource.Text("Services", "AgentRunController.Steering.cs");
        Assert.Contains("_client.ListSteersAsync(runId, cancellationToken)", controller, StringComparison.Ordinal);
    }

    [Fact]
    public void A_steer_whose_chat_is_back_on_screen_waits_in_the_live_composer()
    {
        string code = GuiSource.ViewText("ChatView");
        string draft = GuiSource.MethodBody(code, "RestoreSteerToDraft");

        // The sending chat can be reopened before the POST settles. Its draft is only read on
        // open, so the message must go back to the live composer or the next keystroke would
        // replace the draft that holds it.
        Assert.Contains(
            "string.Equals(sessionId, _activeSessionId, StringComparison.Ordinal)",
            draft,
            StringComparison.Ordinal);
        Assert.Contains("RestoreUnsentSteer(sessionId, sent);", draft, StringComparison.Ordinal);
        // A chat that is still away keeps its message in its own draft only.
        Assert.Contains("Composer.ReturnToDraft(sessionId, sent.Text, sent.Attachments, sent.References)", draft, StringComparison.Ordinal);
    }
}
