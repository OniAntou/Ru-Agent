---
status: accepted
date: 2026-12-15
---

# A durable session goal

## Status

Accepted by the owner on 2026-12-15 ("làm goal luôn"), after a comparison with DeepSeek
Harness (DSH) v0.3.0-rc.2, whose `packages/goal` keeps one completion objective per session.

## Context

A Ru session already carries a work state (`SessionWorkState`) that survives new runs,
compaction and handoff. Its `UserGoal` is not a goal in DSH's sense: it holds the latest
prompt, and every new run moves it into `EarlierUserIntent`. Long work that spans several
runs ("migrate every service to the new client") has no place to keep its objective and
whether it is done, so the model rebuilds it from the conversation after each compaction.

DSH lets agents create and update the objective, and people inspect or control it with
`/goal` without spending a model turn. It keeps completion state only; automatic
continuation is a separate, opt-in package.

## Decision

1. **The work state gains an optional objective.**
   - It is task-shaped: text, status (`Open` or `Completed`), source, and the run and event
     that set it.
   - The text is at most 500 characters, so the 16 KiB state cap never has to shed it.
   - Older stored documents without the field still load. Every place that rebuilds the
     state carries it forward: a new run, every receipt, a `run_code` trace, compaction and
     handoff.
   - Its source must be a successful `tool.execution_completed` event, as for a model task.
     Session rewind (ADR 0059) restores files and leaves the work state alone, so it
     leaves the goal alone too, as it does the task list.
2. **A new root-only `goal` tool sets it.**
   - `action` is `set` (with `objective`), `complete` or `clear`. `set` replaces the
     current objective; `complete` marks it done; `clear` removes it. The Broker cannot see
     the session's state, so `complete` with no goal set still succeeds and changes
     nothing; `/goal` then still says there is none.
   - The description tells the model to set a goal only when the user states one or asks
     for it, to keep it to one outcome, and to mark it complete only after checking it.
   - Like `todo_write`, the Broker only validates and echoes the call; the receipt reducer
     stores it. It is target-free and read-class, so every preset allows it.
   - New root runs pin it with the marker `_ru_goal_v1`; runs pinned earlier never see it.
     Subagents never get it.
3. **The model sees it on its own line.** The work-state block renders
   `Session goal [open; set by the model; run; event]: …`, apart from `User goal`, and the
   block stays marked untrusted guidance. A completed goal is shown as completed until it
   is cleared or replaced.
4. **No automatic continuation.** The goal records state only. It adds no hold to the
   completion policy and starts no run (ADR 0048).
5. **`/goal` shows it.**
   - `/goal` is an Agent command through `run.command`, so the terminal chat, the desktop
     app and RPC clients share it. It reads the session's work state and works on a
     finished run.
   - It is read-only. The user changes the goal by asking Ru, which calls the tool in the
     open. A direct user write would need a durable event on an idle session, which the
     event store does not take today.

## Consequences

- The goal outlives compaction and new runs, so long work keeps its objective and status.
- Transcripts show each change as a `goal` tool call.
- The user cannot set or clear the goal without a model turn. Revisit if that proves
  awkward; it needs a user-authored work-state event.
- `/goal` is the one new slash command; the owner approved it with the feature.
