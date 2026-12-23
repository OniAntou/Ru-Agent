---
date: 2026-12-14
updated: 2026-12-24
seo_title: "What Can a Coding Agent Do on Your PC? Ru's Honest Answer"
description: What a coding agent may do on your computer, how Ru's permission modes and approvals work, and where they stop. Ru has no operating-system sandbox.
---

# What can a coding agent do on your PC? Ru's answer, limits included

*14 December 2026 · Updated 24 December 2026 · AI coding*

A coding agent edits files and runs commands on your machine. Before you give one that job, you should
know what stops it and what does not.

## There is no operating-system sandbox

Terminal commands that Ru launches run **as your Windows user**. They can reach files outside the
project and they can reach the network. Ru's permission modes decide what needs your approval; they do
not confine a child process once it runs.

We tried an AppContainer sandbox and
[retired it](why-we-removed-our-sandbox.md) in favour of coding reliability. If you need
hard isolation, run the agent inside a virtual machine that holds nothing you care about.

## Three modes

| Mode | What it allows |
| --- | --- |
| `plan` | Read-only exploration. No terminal commands and no edits. |
| `standard` | Work inside the project without asking. Paths and launch folders outside it ask first. |
| `full_access` | Skips the asking, including for protected paths. Requests that are invalid on their face are still denied. |

In `standard`, commands started from the project folder run **without a prompt**, unless one of your
rules says to ask or the command is a long foreground one. A command can also read more than the folder
it started in. That includes the file holding the token Ru's own apps use to
approve requests. So in `standard` an approval prompt guards against mistakes, not against a command
written to get around it. Use `plan` when commands must not run at all.

`full_access` means what it says. A model that is compromised or misled by text it reads could change
Ru's own records and rules, with no undo. The desktop app and the terminal both ask for explicit
confirmation before turning it on.

## Computer use follows the same rule

With a model that can read images, Ru can also click and type in other apps. In `plan` it never
controls apps. In `standard` it asks before controlling an app, and your answer lasts for the
session. With `full_access` it does not ask.

- **Screenshots show your whole screen.** Close anything private before you let Ru look.
- **Ru cannot reach its own windows, terminals, or Windows sign-in and administrator prompts.** It
  can still reach ordinary files and apps with your user's access.
- **Since 0.1.8, background control is the default.** Ru reaches an app's window without taking over
  your pointer and keyboard, and a glowing border marks the window it controls. Foreground actions
  must be requested explicitly.
- **Your input wins.** If you have typed or clicked in an app since Ru last took a screenshot or
  inspected it, input to that app is refused with `computer_user_in_window` until Ru looks again.
  Press **Ctrl+Alt+Backspace** (or **Ctrl+Alt+Pause**) to stop at once.

The border makes control visible. It is not an isolation boundary: the [permissions guide](../guide/permissions.md)
lists the current rules for computer use and the browser.

## What does hold

- **You trust a folder before anything runs in it.** In the terminal UI, pressing Enter or Esc never
  grants access.
- **Text grants nothing.** Instruction files, skills, web pages and model output can shape what Ru
  tries, but only the mode and your answers give permission.
- **You can stop and review.** Each step appears in the conversation as it happens.
- **Saved rules are yours to remove** with `ru agent policy list` and `ru agent policy remove`.

## Choosing a mode

Pick it in **Settings → Permissions** in the desktop app, or with `--preset` when you start the
terminal UI. The mode belongs to the session.

![Ru's Permissions settings with three cards: Plan, Standard (selected) and Full Access, each describing what it allows](images/settings-permissions.png)

*Screenshot from a development build.*

## Read more

- [Permissions and approvals](../guide/permissions.md), including computer use and the browser
- [Agent tools and truthful execution](../operations/agent-tools.md), the full contract
- [Download Ru](https://github.com/OniAntou/Ru-Agent/releases)
