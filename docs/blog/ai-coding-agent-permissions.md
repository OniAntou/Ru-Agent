---
date: 2026-12-24
seo_title: "AI Coding Agent Permissions: Plan, Standard or Full Access?"
description: "How to choose how much an AI coding agent may do: plan, standard or full access, when approvals help, and what a missing sandbox means for your code."
---

# Plan, standard or full access? Choosing how much an AI coding agent may do

*24 December 2026 · AI coding*

A coding agent is useful because it can do things: open files, edit them, run tests. That is also
the part that deserves a decision rather than a default click. How much should it be allowed to do
without asking, and what could go wrong if it does?

Ru uses three permission modes: `plan`, `standard` and `full_access`. They are a concrete way to
look at the trade-off, whether you use Ru or another agent.

## Three questions behind every permission setting

When a tool shows you a permission choice, separate it into three questions:

1. **What may it do without asking?** Read only, or edit and run commands in some scope?
2. **How far does that scope reach?** Only the open project, anything your Windows user can reach, or
   the network as well?
3. **What stops a harmful action?** An operating-system sandbox, a separate account, a disposable
   virtual machine, or only the hope that the model asks first?

A mode with more autonomy is not more advanced. It is a different answer to those questions for a
different kind of task.

## The three modes in Ru

| Mode | What it may do without asking | What it still asks about | Reasonable first use |
| --- | --- | --- | --- |
| `plan` | Read your project and the web | Reading outside the project. It cannot edit files or run commands. | Understanding unfamiliar code, planning a change, asking a read-only question. |
| `standard` | Read, edit and run commands inside the project you opened | Using files or starting commands outside the project. Some actions, such as controlling another app, ask separately. | Day-to-day coding in a project you trust, with version control. |
| `full_access` | Anything, including outside the project and protected files | Nothing once a run is underway; starting it always needs an explicit confirmation. | Throwaway projects or a disposable virtual machine, with no secrets nearby. |

### `plan`: look, but do not touch

Plan mode is the safest place to start. Ru can read files, search the project and look things up on
the web. It cannot edit files, run terminal commands, open its browser for browsing or control other
apps. MCP calls are refused.

It is not a magical read-only sandbox for your secrets, though. Text and files Ru reads still become
context for the model and reach the provider you chose. Plan mode can answer questions about code it
can see, but it cannot prove a change works by running your tests. When you are ready to implement,
move to standard mode deliberately.

### `standard`: work inside the project

Standard is the normal working mode. Inside the project folder Ru can read, edit and run commands
without asking each time. That is what makes an agent loop practical instead of a stream of approval
dialogs.

The boundary is the project and actions Ru classifies as external. Before it uses files or starts a
command outside the project, it stops and asks. Some other actions have their own consent: in
`standard`, Ru asks before it controls another app, and the permission lasts for that session. It
asks before reading your clipboard, which may contain a password. Its separate browser opens web
pages and interacts with them without asking in standard mode, but asks before uploading a file.

You can choose the preset in the desktop app under **Settings → Permissions → Permission preset**,
or start the terminal with a `--preset`. The terminal's full-screen interface also has `/preset`.

### `full_access`: no prompts after you start

Full access lets Ru do anything without asking, including working outside the project and changing
files Ru normally treats as protected. It exists for people who understand the trade-off and want
it, for example in a dedicated virtual machine.

Starting a run in this mode needs an explicit confirmation. In the terminal it also requires the
`--confirm-full-access` flag. Treat that confirmation as the last checkpoint: after it, approval
prompts are not going to catch a mistake.

## What happens when an action goes beyond your mode

Ru stops and shows you the command or the path. You can choose:

- **Allow once**: runs that one request and nothing more.
- **Allow folder for session**: for a folder outside your project; the grant ends with the session.
- **Always allow**: saves a rule for this project until you remove it. Not every action offers this.
- **Deny**: the action does not run.

To review or remove saved rules in the terminal:

```text
ru agent policy list
ru agent policy remove <rule-id>
```

Before approving, read the actual thing being requested. "Run the tests" is not a command; the
command is. A long pipeline that downloads a script and pipes it into a shell deserves more than a
reflexive **Allow once**, even when the project is trusted.

Folder trust is separate from the mode. The first time you open a folder, Ru asks whether you trust
it, and nothing runs until you answer. If the folder is moved or recreated, it asks again. Your
instruction files, skills and hooks can change how Ru works, but they never grant it permission to
do more. Only the mode and your answers do.

## The part a mode cannot do for you: isolation

Here is the sentence that matters more than any table: **Ru has no operating-system sandbox.** A
terminal command Ru runs has the same access as your Windows user. Even in `standard`, it can reach
files outside your project and use the network. A command could also approve its own requests,
because the Host's bearer token is stored in your Windows profile.

So approvals in `standard` protect you from mistakes. They do not make a harmful command safe. If a
model is tricked by text in a web page or a repository, an approval prompt may be the only place a
suspicious command becomes visible, and a confident explanation in the dialog proves nothing. Ru
could also be wrong about the scope of an action. Approval is a moment of human judgement, not a
security boundary.

We wrote about this directly in [why we removed our sandbox](why-we-removed-our-sandbox.md). If the
work you are running is untrusted, put the boundary where it can hold:

- **Use a virtual machine** with the project and nothing you would mind losing.
- **Use `plan` mode** when you only want questions answered and no commands run.
- **Keep secrets out of the workspace** the agent can read. A personal access token that can do
  everything you can should not be sitting in a folder you let an agent browse.

Prompt injection is not hypothetical for coding agents. Our
[plain-language guide to prompt injection](prompt-injection-coding-agents.md) shows why telling the
model to "be careful" is not a control.

## A practical way to work

Most people do not need to choose one mode forever. They move between them as the task changes.

1. **Start in `plan`** in a new or unfamiliar project. Ask it to locate the relevant code and
   explain what would change. You learn whether the model is reading the right things before it
   writes anything.
2. **Switch to `standard` for the implementation.** Use a clean Git branch or a commit you can
   return to. Give the task a check the agent can run, such as a specific test file. Read the diff
   before you accept it.
3. **Approve external actions one at a time.** Prefer **Allow once** while you are deciding. Use
   **Always allow** only for a class of action you would genuinely be comfortable running without a
   prompt every time. Review saved rules later with `ru agent policy list`.
4. **Save `full_access` for a sandbox you can discard.** A virtual machine with no personal notes,
   credentials or network shares is the place for a wide-open agent. If you cannot describe what
   you would lose, you are not ready for full access.
5. **Stop and narrow scope when something feels wrong.** `Esc` or the stop control cancels the run.
   Switching back to `plan` is always available.

## Quick checklist before you hand over a repository

- Is the folder trusted, and do you know why it is safe to trust?
- Are secrets and tokens that the agent does not need outside the folder or unavailable to it?
- Is your work committed or in a separate branch?
- Which mode did you start, and what can that mode do without asking?
- If you use hooks or plugins, have you read what they run?
- Do you know which commands will run outside the project and how to approve or deny them?

## Where Ru stands

Ru Agent is a coding agent for Windows with a desktop app and a terminal UI. It lets you bring your
own model provider and API key, or run a local model. There is no Ru account, and the source is open
under the MIT licence. It is a Preview with unsigned installers, and it deliberately has no OS
sandbox; that makes an honest permission model part of using it responsibly.

Read the full [Permissions and approvals](../guide/permissions.md) guide for every rule, or
[install Ru](../guide/install.md) and try a read-only first task in `plan` mode.

## Read more

- [Permissions and approvals](../guide/permissions.md)
- [What is a coding agent?](what-is-a-coding-agent.md)
- [How to choose a coding agent for Windows](coding-agent-for-windows.md)
- [What can a coding agent do on your PC? Ru's answer, limits included](what-ru-can-do-on-your-pc.md)
- [We built a sandbox for our coding agent, then removed it](why-we-removed-our-sandbox.md)
- [Download Ru Agent for Windows](https://github.com/OniAntou/Ru-Agent/releases)
