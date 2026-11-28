using RuAgent.Protocol.Harness;

namespace RuApp.Services;

/// <summary>What a steer outcome must do to the chat that is on screen now.</summary>
internal enum ChatSteerOutcomeAction
{
    /// <summary>The request still owns the open chat: show the waiting copy at the tail.</summary>
    ShowWaiting,

    /// <summary>The request still owns the open chat and the delivery is new: continue the run there.</summary>
    ContinueDelivered,

    /// <summary>The run had just ended: put the message back in the composer and queue it.</summary>
    RestoreToComposerThenQueue,

    /// <summary>The Host refused it: put the message back and say why.</summary>
    RestoreToComposerThenReport,

    /// <summary>Another chat is open: keep the message in its own session's draft only.</summary>
    RestoreToDraftSilently,

    /// <summary>The live feed already showed this delivery: nothing to do.</summary>
    Ignore,
}

/// <summary>
/// Decides where a steer outcome goes when the view may have moved to another chat while
/// the POST was in flight.
/// </summary>
/// <remarks>
/// The helpers that apply an outcome here — the waiting copy at the tail, the reply split,
/// the composer restore and the turn queue — all belong to whichever chat is on screen.
/// A steer can outlive its chat, so the decision is made from the session and open
/// generation captured before the request instead of from live state read after it. A
/// request that no longer owns the view must never reach those helpers; its text and files
/// are kept for the session that sent it.
/// </remarks>
internal static class ChatSteerOutcomePresenter
{
    /// <summary>Whether the chat that sent the request is still the one open.</summary>
    internal static bool OwnsView(
        string? capturedSessionId,
        long capturedGeneration,
        string? currentSessionId,
        long currentGeneration) =>
        capturedGeneration == currentGeneration
        && string.Equals(capturedSessionId, currentSessionId, StringComparison.Ordinal);

    /// <summary>
    /// Resolves one steer answer. <paramref name="deliveryAlreadyShown"/> says whether the
    /// live feed already drew the same delivered steer (a retried POST), so it must not be
    /// drawn a second time.
    /// </summary>
    internal static ChatSteerOutcomeAction Resolve(
        string? capturedSessionId,
        long capturedGeneration,
        string? currentSessionId,
        long currentGeneration,
        AgentSteerOutcome outcome,
        bool deliveryAlreadyShown)
    {
        if (!OwnsView(capturedSessionId, capturedGeneration, currentSessionId, currentGeneration))
        {
            // The view-global transcript, composer and queue now belong to another chat.
            // A sent steer is already with the Host (ADR 0056): it is retained or delivered
            // there and recovered when that chat reopens, so keeping a draft copy would show
            // the same message twice. Only an answer that stored nothing goes back to the
            // sending session's own draft.
            return outcome.Attempt == AgentSteerAttempt.Sent
                ? ChatSteerOutcomeAction.Ignore
                : ChatSteerOutcomeAction.RestoreToDraftSilently;
        }

        return outcome.Attempt switch
        {
            // A retried send answered with the steer already read. The live feed may have
            // shown that delivery while the POST was in flight: only one copy may continue
            // the turn, or the message and the reply split appear twice.
            AgentSteerAttempt.Sent when string.Equals(
                outcome.State, AgentSteerLimits.StateDelivered, StringComparison.Ordinal) =>
                deliveryAlreadyShown
                    ? ChatSteerOutcomeAction.Ignore
                    : ChatSteerOutcomeAction.ContinueDelivered,
            // Sent with an id but not delivered yet: the Host holds it for the next step.
            AgentSteerAttempt.Sent when AgentSteerLimits.IsValidSteerId(outcome.SteerId) =>
                ChatSteerOutcomeAction.ShowWaiting,
            // Sent without a usable id: show it once at the point the Host already reached.
            AgentSteerAttempt.Sent => ChatSteerOutcomeAction.ContinueDelivered,
            // The run had just ended: this is simply the next turn.
            AgentSteerAttempt.NotSteerable => ChatSteerOutcomeAction.RestoreToComposerThenQueue,
            _ => ChatSteerOutcomeAction.RestoreToComposerThenReport,
        };
    }
}
