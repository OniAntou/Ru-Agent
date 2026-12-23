# Using the terminal UI

A full-screen chat with your project, right in your terminal. The window needs to be at least 80
columns by 24 rows.

## Start

```text
ru                                  chat in the current folder
ru agent chat --workspace C:\code\app
ru agent chat --preset plan         read-only mode
ru agent run --workspace C:\code\app "explain the build"    ask once, then exit
```

Add `--json` to `ru agent run` for scripts, or `--classic` for plain text.

## Keys

| Key | Action |
| --- | --- |
| `Enter` | Send |
| `Shift+Enter` or `Ctrl+J` | New line |
| `Esc` or `Ctrl+C` | Stop Ru (with text selected, `Ctrl+C` copies) |
| `Ctrl+P` | Open the command list |
| Click `Thought` | Show or hide the model's reasoning |
| `Ctrl+T` | Show or hide the to-do list |
| `Up` / `Down` | Earlier prompts |
| `PageUp` / `PageDown` | Scroll |
| `Ctrl+Home` / `Ctrl+End` | Jump to the top, or back to the latest |
| `Ctrl+V` | Paste text or an image |

To copy, drag over the text, then press `Ctrl+C`.

## Talk to Ru while it works

- `Enter` sends your message now. Ru reads it at its next step, without stopping.
- `Tab` saves it for after the current task (up to eight).
- `Esc` stops Ru and sends your waiting messages right away.

## Commands

Type `/` to see them.

| Command | What it does |
| --- | --- |
| `/model [name]` | Switch model |
| `/provider [name]` | Choose a provider, enter its key, pick a model |
| `/reasoning [effort]` | Set how hard the model thinks |
| `/advisor [off\|<model>\|<provider> <model>]` | Pick a second model Ru can ask for advice in this chat |
| `/preset [plan\|standard\|full_access\|rules]` | Change permissions or manage saved rules |
| `/customize [skills\|plugins\|instructions]` | Manage skills, plugins and instructions |
| `/new` | Start a new chat |
| `/sessions [query\|id:<session-id>]` | Find and reopen old chats |
| `/subagents [run-id]` | See helper tasks and their results |
| `/goal` | See the goal Ru keeps for this chat; ask Ru to set, complete or clear it |
| `/tasks [run-id]` / `/tasks kill <execution-id>` | See and stop background commands |
| `/update [--yes] [--channel stable\|preview]` | Check for or install an update |
| `/help`, `/exit` | Help, quit |

You can also [add your own commands](teach-ru.md#custom-commands).

In `/customize`, move with the arrow keys and press `Esc` to close. In the **Instructions** tab, press
`F2` or `Ctrl+S` to save.

## Attach files

Drag a file into the terminal, paste an image with `Ctrl+V`, or start with `--image PATH`. Files from
outside your project are copied into `.ru\attachments` first. To remove the last attachment, press
`Backspace` on an empty line.

## Come back to a chat

Use `/sessions` to find an old chat and reopen it. If a task stopped because of an error, such as a
billing problem, fix it and send a new message.

If a task is still running, you can join it from another terminal with `ru agent attach <run-id>`, or
stop it with `ru agent cancel <run-id>`.

## More

The [terminal UI reference](../../backend-dotnet/RuAgent.Cli/README.md) covers every command and
limit.

New to Ru? [Your first 10 minutes with a coding agent on Windows](../blog/your-first-10-minutes-with-ru.md)
walks through a first session, in the terminal or the desktop app.
