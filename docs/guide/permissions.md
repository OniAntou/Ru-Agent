# Permissions and approvals

Ru can read files, edit them and run commands. You decide how much it may do without asking, and you
can stop it at any time.

> [!WARNING]
> **Commands Ru runs have the same access as your Windows user. There is no sandbox.** A command can
> reach files outside your project and use the network, even in `standard`.
>
> It could also approve its own requests, because the Host's bearer token is stored in
> `%LOCALAPPDATA%\Ru\runtime_descriptor.json` in your Windows profile.
> So in `standard`, approval prompts protect you from mistakes, not from a harmful command. Use
> `plan` when no commands should run.

## Permission modes

| Mode | What Ru may do |
| --- | --- |
| `plan` | Look, but not touch. It reads your project and the web. It cannot edit files or run commands, and asks before reading outside the project. |
| `standard` | Work in your project. It edits and runs commands without asking. It also reads files outside the project without asking, but asks before changing files outside the project or starting commands outside it. |
| `full_access` | Do anything without asking, including outside your project and in protected files. |

Choose a mode in **Settings → Permissions → Permission preset** (desktop), or with `--preset` in the
terminal. In the terminal, `full_access` also needs you to confirm:

```text
ru agent chat --preset full_access --confirm-full-access
```

In the desktop app, Full Access asks for confirmation when you first send in an open
session. Later sends in that same session do not ask again; switching away and reopening
the session, starting a new chat, or declining asks again.

## Trusting a folder

The first time you open a folder, Ru asks whether you trust it. Nothing runs until you say yes.

- In the terminal, pressing `Enter` or `Esc` does **not** grant trust.
- An unanswered question expires after 24 hours.
- If you move or recreate the folder, Ru asks again.

## When Ru asks

If an action goes beyond your mode, Ru stops and asks. Read the command or path, then choose:

- **Allow once**: only this request.
- **Allow folder for session**: for a folder outside your project.
- **Always allow**: saves a rule for this project until you remove it. Not every action offers it.
- **Deny**.

To see or remove saved rules:

```text
ru agent policy list
ru agent policy remove <rule-id>
```

## Controlling your apps (computer use)

With a model that can read images, Ru can click and type in other apps.

- In `standard`, Ru asks before it controls an app, and your answer lasts for the session.
  `full_access` does not ask, and `plan` never controls apps.
- In `standard`, Ru also asks before reading your clipboard, which may hold a password.
- **Screenshots show your whole screen.** Close anything private first.
- Ru cannot reach its own windows, terminals, or sign-in and admin prompts.
- Press **Ctrl+Alt+Backspace** (or **Ctrl+Alt+Pause**) to stop it at once.

More in [Computer use](../operations/agent-tools.md#computer-use).

## Browsing websites

Ru has its own browser, separate from yours. It uses a browser already installed on your PC.

- By default it starts with no cookies or sign-ins. To stay signed in, turn on **Customize →
  Plugins → Keep browser sign-ins** in the desktop app or terminal chat. Then ask Ru to open the
  browser in a visible window and sign in there.
- In `standard`, Ru opens pages, clicks, types and runs scripts on them without asking. It does ask
  before uploading a file.
- `plan` never opens a browser.
- A web page cannot give Ru any permission, whatever it says.

More in [Browser](../operations/agent-tools.md#browser).

## Notifications

When Ru is in the background, it flashes its taskbar button and plays a sound when a run finishes or
needs your answer. To get pop-up banners too, turn on **Windows notifications** in **Settings →
General → Notifications**.

## Instructions do not grant permission

Your instruction files, skills and hooks change *how* Ru works. Only the permission mode and your
answers decide *what* it is allowed to do. See [Teach Ru your project](teach-ru.md).

## Full details

[Agent tools and policy](../operations/agent-tools.md) lists every tool and the exact limits of each
mode.

## Next

[Using the terminal UI](terminal-ui.md)

## Related reading

- [Plan, standard or full access? Choosing how much an AI coding agent may do](../blog/ai-coding-agent-permissions.md)
- [What can a coding agent do on your PC? Ru's answer, limits included](../blog/what-ru-can-do-on-your-pc.md)
- [Prompt injection, for people who let an AI run commands](../blog/prompt-injection-coding-agents.md)
- [We built a sandbox for our coding agent, then removed it](../blog/why-we-removed-our-sandbox.md)
