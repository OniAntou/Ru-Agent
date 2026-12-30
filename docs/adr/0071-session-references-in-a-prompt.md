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
   - At most eight distinct sessions; a repeated mention counts once.
   - Refusals: `session_reference_not_found` (404; includes subagent sessions, which are
     internal), `session_reference_self` (400) and `session_reference_limit` (400). A refused
     prompt leaves no run behind.
3. **Each reference is a frozen, bounded copy.**
   - The newest 64 turns of the session's user and assistant text, through the same turn
     selection as a run's own history. Tool calls, results, reasoning and images are not
     included. A message over 16,000 characters keeps its head and tail with an omission line.
   - One reference is at most 128 KiB of UTF-8: older turns are dropped first. The copy counts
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
8. **The desktop composer shows referenced chats as inline title links and composes mentions
   at send time (amended 2026-12-24).** Typing `@` at a word boundary opens a picker of other
   root chats that have a stored exchange; the composer adds no button. The picker is a compact
   one-line list like the slash menu — title only, no header, quota pill, icon, context line or
   dimmed rows — with a short key/limit hint in its footer. It filters by
   title or workspace, puts recent chats from the current workspace first, and leaves the
   current chat out. Choosing one replaces the typed `@query` with that chat's title **in the
   sentence at the caret**, styled as a tinted inline link with a two-pixel accent rule aligned
   to the text box's border and padding. There is no separate reference row,
   capsule, badge or session id: the user reads and edits the actual message, for example
   `So sánh Kế hoạch ra mắt giúp anh`. Structured spans map each visible title run to its chat
   id; inserting or deleting text around it moves the span, editing through the title detaches
   the id, and Backspace or Delete beside a link removes that whole link and its adjacent
   space. A title link opens its source chat. A self, unavailable or over-limit chat is shown
   in place as a warning instead of a clickable link, while the Host remains the authority on
   refusal. The outgoing prompt is still ordinary text: only at send or queue time is each valid
   title span replaced **in place** by its canonical
   `@session:<id>` mention. A `/skill` command still begins the prompt when it was typed first,
   and a span whose visible title no longer matches the draft is left as plain words. A raw
   mention pasted from **Copy reference** or typed by hand becomes an inline title link and is
   removed from the visible text; an id still being looked up shows a neutral placeholder,
   never the raw id. Titles, anchors and attachments belong to the session draft, queue snapshot
   and declined-send restoration. Because the Host reads mentions only when it creates a run, a
   message with inline references is queued as the next turn when a run is in hand, never sent
   as a steer. The session menu also gains **Reference in new chat**, which places the title
   link inline at the caret in a fresh draft and sends nothing until the user asks. Prompt
   titles omit canonical mentions so a session is named by the typed question, not by an id.
   Stored user prompts still carry the canonical mentions for later runs and native
   continuations, but the desktop transcript renders a known mention as an <c>@</c>-prefixed,
   underlined chat-title link that opens the source chat, and drops an unknown one with an
   adjacent space, so reloading a finished run never exposes a raw id. Copy and rail preview
   keep the readable sentence.

## Consequences

- A user can bring a decision from another chat into a message without forking or resuming
  it, and the run's record shows exactly what the model was given.
- A reference adds up to 128 KiB per source to the run's context; ordinary compaction can
  summarize it later.
- The desktop picker and inline title links are presentation over the same protocol: the
  terminal UI and SDK pass the mention like any other prompt text. Inline links are readable
  labels and warnings only; the Host still resolves the canonical mention at its position in
  the prompt and takes the frozen copy at run creation.
