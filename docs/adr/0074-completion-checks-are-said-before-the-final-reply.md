---
status: accepted
date: 2026-12-18
---

# Completion checks are said before the final reply, and a held reply is never erased

## Status

Accepted by the owner on 2026-12-18. The owner reported, more than once since 2026-11-01, that
the GUI and TUI stream the final summary, then erase it, show "Retrying after …" and write it
again, sometimes several times. The owner asked for the cause to be fixed at the root.

It amends the completion policy in [ADR 0039](0039-advisory-verification.md) and the advisor
recommendation in [ADR 0047](0047-advisor-consultation.md).

## Context

- The completion policy decides a step only after the provider has finished streaming it. When
  R4c (prose after a failed tool call or an outstanding check), R5 (source edits with no
  verification since), R6 (open todos), R7 (review after a repaired check) or R10 (advisor
  recommendation) held a final reply, the Harness reset its streamed text, recorded a retry row
  and asked the model again. These holds can stack on one summary, and R4c repeats up to three
  times.
- The owner's harness database, 3–8 November 2026: 56 runs, 23 `completion_review` holds (each
  erased a whole final reply; 18 of the 29 runs on a 32 k output reserve), 21 truncation holds
  (all on an 8 192-token reserve, since raised), and 7 `unverified_after_tool_failure` holds,
  three in a row in one run. From 11 December: 1 hold in 19 runs. Fewer, but the mechanism was
  unchanged.
- Every one of those holds is a function of context the Host already has before the model call.
  The Harness let the model write a reply it could predict it would hold.
- Provider retries inside one step (a stream that drops mid-reply) also reset text, because the
  next attempt writes the reply again. They are not recorded as durable events, and this ADR
  does not change them.

## Decision

1. **Say it first.** Every prompt carries a `before_finish` runtime reference built by
   `CompletionObligations` from the same guards and note budgets as R4c (a failed tool call that
   is not verification evidence), R5, R6 and R7. A line appears while its hold would apply and
   disappears once it would not. Outstanding declared checks stay in the existing
   `verification_state` reference.
2. **Never erase a reply the user has read.** A reply held by R4c, R5, R6, R7 or R10 keeps its
   streamed text. The step commits with model-step safe code `<kind>_held` instead of
   `<kind>_advised`, its assistant payload is readable by the client (R10 keeps model context
   too, as before), and it settles as a narration row, the shape a steer-continued reply already
   has (ADR 0056). No retry row is published for these holds. Clients rewind only `_advised`
   steps, so the reply stays in the GUI, the TUI and ACP, and replay shows it.
3. **Model history is unchanged.** The held replies of R4c to R7 stay out of model context, as
   they were, so the guards that look back past recovery notes to the last tool result read the
   same entries. The notes, their budgets, their wording and their terminal outcomes are
   unchanged: R4e still fails the run once R4c's notes are spent.
4. **What still retracts.** R1 (truncated, filtered or errored output), R8 (empty reply), R4e,
   the repetition guard and suppressed race paths keep resetting their text: that text is
   unusable, or the run fails on it. R4e in particular ends the run after R4c's three kept
   replies, and its reply usually claims the failed action worked.

## Consequences

- A coding run that ends with an unverified edit, open todos or a failed tool call usually does
  the check before it writes the summary, so it finishes once.
- R7 (review after a repaired check) and R10 (advisor) cannot be cleared by what the model does
  before their one note is issued, so they still hold one reply; it now stays visible. The owner
  chose on 2026-12-18 to keep both holds: after 17 of the 23 November R7 holds the model did more
  tool work, and only 6 were a bare re-answer.
- When a hold still fires, the user sees the first summary stay in place and the work continue
  below it, followed by the final reply. Two summaries can appear; none disappears.
- The payload store accepts an assistant step addressed to the client alone.
- `AgentRetryCopy` keeps its entries for these codes so older durable rows still read.
