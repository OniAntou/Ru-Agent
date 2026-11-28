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
    public void Pruning_by_the_returned_list_drops_stale_entries_without_touching_another_chat()
    {
        var ledger = new WaitingSteerLedger();
        var staleA = Waiting("read while away");
        var returnedA = Waiting("still unread");
        var liveB = Waiting("b waits");
        Assert.True(ledger.TryAdd(SessionA, FirstSteer, staleA));
        Assert.True(ledger.TryAdd(SessionA, SecondSteer, returnedA));
        Assert.True(ledger.TryAdd(SessionB, ThirdSteer, liveB));

        int pruned = ledger.PruneSession(SessionA, new HashSet<string>(StringComparer.Ordinal) { SecondSteer });

        Assert.Equal(1, pruned);
        Assert.Same(returnedA, Assert.Single(ledger.ForSession(SessionA)));
        // Another chat's entry is never cleared: its run may still be waiting on it.
        Assert.Same(liveB, Assert.Single(ledger.ForSession(SessionB)));
        Assert.True(ledger.TryGet(SessionB, ThirdSteer, out var kept));
        Assert.Same(liveB, kept);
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
        Assert.Contains("Composer.ReturnToDraft(sessionId, sent.Text, sent.Attachments)", draft, StringComparison.Ordinal);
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

        string restore = GuiSource.MethodBody(code, "RestoreRetainedSteersAsync");
        // Host truth prunes only while no live run of this chat is tracked, and a list that
        // could not be read never prunes anything.
        Assert.Contains("retained is null", restore, StringComparison.Ordinal);
        Assert.Contains("HasLiveRunFor(sessionId)", restore, StringComparison.Ordinal);
        Assert.Contains("_waitingSteers.PruneSession(", restore, StringComparison.Ordinal);
    }
}
