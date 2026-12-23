---
date: 2026-12-24
seo_title: "What's New in Ru Agent 0.1.8 Preview"
description: "Ru Agent 0.1.8 Preview brings background computer use, detached subagents, session goals, an ACP server and a quieter terminal UI."
---

# What's new in Ru Agent 0.1.8 Preview

*24 December 2026 · Released 19 December*

Ru is a coding agent for Windows with a native desktop app and a terminal UI. You bring your own
model; there is no Ru account. Version 0.1.8 Preview is a large release: computer use moves into the
background, subagents become long-lived helpers, and both front ends learn to keep more of your work
visible.

## Computer use works in the background by default

Ru can drive other Windows apps when you give it a model that can read images. Until now, doing that
meant taking over your pointer and keyboard. In 0.1.8, the desktop tools reach an app's window in the
background by default, so you can keep typing elsewhere.

- **Foreground is explicit.** Actions that need to take over the desktop, such as dragging or key
  combinations, must ask for `mode: "foreground"`. Calls written for the old default need that
  change.
- **You can see which window Ru controls.** A colored border marks the granted window while Ru acts
  on it: violet in foreground mode, teal in background mode. It stays out of Ru's own screenshots.
- **Your input comes first.** Foreground input waits briefly for you to stop typing or moving the
  mouse. If you have typed or clicked in an app since Ru last took a screenshot or inspected it, input
  to that app stops with `computer_user_in_window` until Ru looks again.
- **Elements, not just coordinates.** `inspect` gives each element an id and lists the actions it
  offers, such as invoke, toggle, select, expand or scroll into view. `perform` runs one of those
  actions on an element.

Computer use still follows your permission mode: in `standard`, Ru asks before it controls an app,
and `plan` never controls apps. Screenshots show the whole screen, so close anything private first.
The [permissions guide](../guide/permissions.md) lists the details.

## Subagents stay with the chat

A subagent is a helper that works on part of a task. In 0.1.8 every subagent is **detached**: it
keeps running after the main agent answers, belongs to the chat, and a later turn can wait for it,
send a follow-up, cancel it or apply its result. Permissions are unchanged: a child gains nothing
new, never gets approvals, and an explicit stop, deleting the chat or exiting the Host ends it.

- **Stop one child without stopping the rest.** While a subagent is queued or working, its Send
  button becomes **Stop** in the panel and main view. The main run and other children keep going.
- **Open a subagent in the main view.** The child's conversation can take the chat's place with a
  breadcrumb back to the session. Escape returns to the chat rather than stopping the run.
- **Choose the next attempt's model and reasoning effort.** A subagent's composer is read-only—only
  the main agent messages it—but its model and reasoning pickers select what the child's next attempt
  uses. A running attempt keeps its current pin.
- **One fewer button that never belonged there.** The subagent detail no longer offers **Review
  changes**. Integrating what a child proposed is the main agent's job.

The [subagents guide](../guide/subagents.md) walks through how they work in practice.

## A goal that survives the session

Ask Ru to keep an objective for the chat and it can set one with the new `goal` tool. The goal is at
most 500 characters, stays in the session's work state across runs, compaction and restarts, and
shows as its own **Session goal** line beside the latest request. `/goal` in the terminal UI and the
desktop composer shows it, including after a run finishes.

The goal is a note about what you are working toward. It never makes a run continue on its own.

## Bring another session into the prompt

With `@session:<id>`, a prompt can bring another session in as background context. Ru takes a frozen
copy of at most three sessions' user and assistant text, up to 64 KiB each, and frames it as
untrusted context rather than instructions. A missing, internal or self reference is refused before
the run starts. The desktop session menu now has **Copy reference**.

A related change is easier to miss: the root-only `present` tool can show one finished workspace file
per call. It appears as a Presented row, and the desktop app opens it in its read-only preview, never
in the file's default application.

## Terminal UI and integrations

- **ACP on stdio.** `ru agent acp` is an Agent Client Protocol v1 server, so a client that already
  speaks ACP can create sessions, send text prompts, stream replies and tool rows, and ask for
  permission without a Ru-specific integration. Client MCP servers, images, a second prompt in a
  session and `ask_user` are not supported through this server.
- **Quieter panels and transcript.** Pickers, approvals and the command palette share one calmer card.
  Successful tool rows lose their tick; failures stay red. `/sessions` groups saved chats under
  Today, Yesterday, Last 7 days, Last 30 days and Older.
- **Model pickers read like providers.** A provider's models are listed under its name rather than a
  `models.dev` id in the footer.

## Reliability under the hood

- A run cancelled while it was resuming an approved call now ends **cancelled**, not failed.
- Auto-compact is less eager when its trigger is close to the fixed prompt: a checkpoint the request
  does not need waits three model steps after the latest checkpoint. A compaction required to fit
  never waits.
- A final reply is no longer streamed, erased and rewritten after a retry. Completion checks are
  described before the summary, so the model can check its work before writing it.
- Reopened sessions show each tool's own run time instead of the time of the batch that wrote it.
- Resizing a long conversation does less work per pointer move.

## Upgrading from 0.1.7

The upgrade changes three things that scripts or habits may rely on:

1. Computer use works in the background by default. A call that relied on taking over the desktop
   must pass `mode: "foreground"`.
2. Every subagent is detached. `agent_spawn` no longer accepts `detached` or `detached_request`.
3. The subagent detail no longer offers **Review changes**; the main agent integrates the child's
   proposed changes.

Ru is still a Preview, and the installers are unsigned, so Windows may warn before running them.
[Install Ru](../guide/install.md) or [download the latest release](https://github.com/OniAntou/Ru-Agent/releases).

## Read more

- [What's new in Ru Agent 0.1.7 Preview](ru-0-1-7-preview.md)
- [How to choose a coding agent for Windows](coding-agent-for-windows.md)
- [Full changelog](../../CHANGELOG.md)
