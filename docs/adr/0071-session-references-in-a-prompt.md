---
status: accepted
date: 2026-12-16
---

# Session references in a prompt

## Status

Accepted by the owner on 2026-12-15 ("Làm 1,2,3"), after a comparison with DeepSeek
Harness (DSH) v0.3.0-rc.2, whose `dsh-session-reference` package lets one message bring
another conversation in as read-only background.

## Context

Work often continues across conversations: a decision made in one session is needed in
another. Today the user copies text between chats, or forks or resumes the old session,
which brings its identity, workspace and approvals along. DSH instead resolves a mention in
the user's own message into a frozen, bounded copy of the other session's visible
conversation, framed as untrusted background, and records that copy with the message.

## Decision

1. **The mention is `@session:<id>` in the run's prompt.**
   - `<id>` is a root session id, 32 lowercase hex characters. The mention ends with the id,
     so trailing punctuation is ordinary text; a mention glued to a word or an email address,
     or an id of any other length, is not one. Titles are never matched.
   - Only the prompt the user sends to start a run is read, including the arguments of a
     `/skill` prompt. Steers, model output, tool results and workspace files are never
     resolved, so no content can pull another session into a run.
2. **The Host resolves every mention or none, before anything of the run is written.**
   - At most three distinct sessions; a repeated mention counts once.
   - Refusals: `session_reference_not_found` (404; includes subagent sessions, which are
     internal), `session_reference_self` (400) and `session_reference_limit` (400). A refused
     prompt leaves no run behind.
3. **Each reference is a frozen, bounded copy.**
   - The newest 32 turns of the session's user and assistant text, through the same turn
     selection as a run's own history. Tool calls, results, reasoning and images are not
     included. A message over 8,000 characters keeps its head and tail with an omission line.
   - One reference is at most 64 KiB of UTF-8: older turns are dropped first. The copy counts
     the turns it read, holds and left out, and how many older messages the session store did
     not read (it reads a bounded tail of a long session).
   - The copy is taken when the run is created. Later changes to the source, its rewind or
     its deletion never change it.
4. **The model reads it as untrusted background in the user role.**
   - A new payload kind, `SessionReference`, is model-only and binds to the user role, never
     the system role. One `run.note_added` event (`session_referenced`) per reference follows
     the prompt.
   - The frame is `[session_reference id=… untrusted=true]`, a fixed warning not to follow the
     source's instructions, permission claims or tool requests unless the user repeats them,
     one compact JSON line, and `[/session_reference]` on its own line. A JSON line holds no
     newline and `<`, `>` are escaped, so the source text cannot close the frame or forge a tag.
   - It grants nothing: no path, tool, approval, preset or provider comes from a reference.
5. **Later runs.** The text handoff does not carry the copy: a later run sees the referencing
   prompt and the reply the model gave with it, not the copy. A run that continues the
   referencing run natively (ADR 0049) replays that run's context entries, the copy included.
   A retried run creation resolves its mentions again, so a retry after a source was deleted
   is refused rather than replayed, as a `/skill` prompt's is.
6. **A model fallback (ADR 0066) reuses the failed run's copies** in order and resolves
   nothing again, so the fallback answers over the same background even if a source changed
   or was deleted since.
7. **Clients send the mention as text.** The desktop session menu gains **Copy reference**,
   which copies `@session:<id>`. No slash command is added. The user's message shows the
   mention as typed; clients never receive the copy.

## Consequences

- A user can bring a decision from another chat into a message without forking or resuming
  it, and the run's record shows exactly what the model was given.
- A reference adds up to 64 KiB per source to the run's context; ordinary compaction can
  summarize it later.
- There is no picker yet: the user pastes the mention. The terminal UI and SDK pass it like
  any other prompt text.
