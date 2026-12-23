# Teach Ru your project

Save your preferences in a few simple files, so you do not repeat them in every prompt. These files
change *how* Ru works. They never give it [permission](permissions.md) to do more.

| You want to | Use |
| --- | --- |
| Set rules Ru should always follow | [Instructions](#instructions-agentsmd) |
| Save the steps of a task you repeat | [Skills](#skills) |
| Bundle skills and rules together | [Plugins](#plugins) |
| Reuse a prompt | [Custom commands](#custom-commands) |
| Run your own script when Ru acts | [Hooks](#hooks) |

## Instructions: `AGENTS.md`

Write your rules in a file named `AGENTS.md`. For example: how to build and test, style rules, and
things to avoid.

| File | Applies to |
| --- | --- |
| `~/.ru/AGENTS.md` | All your projects |
| `AGENTS.md` and `CONTEXT.md` | This project |
| `.ru/AGENTS.md` and `.ru/CONTEXT.md` | This project, tucked inside the `.ru` folder |

Project rules win over your personal ones. In a large project, you can add an `AGENTS.md` inside a
subfolder; Ru reads it when it works on files there.

In the desktop app, **Customize → Instructions** lets you edit your own files. Changes apply from
your next message. Each file can be up to 64 KiB.

## Skills

A skill is a folder with a `SKILL.md` file that describes how to do a task:

```markdown
---
name: release-notes
description: Draft release notes from the commits since the last tag
---

# Release notes

1. List the commits since the latest tag.
2. Group them by area and write short, factual bullets.
```

Put it in `<project>\.ru\skills\` for one project, or `~\.ru\skills\` for all projects. Then ask for
it: `Use the release-notes skill for this change`. You can also turn skills on and off under
**Customize**.

See [Skills](../operations/skills.md) for every folder Ru searches and all the options.

## Plugins

A plugin bundles skills and instructions so you can switch them on and off together, or share them.

**Make one:** open **Customize → Plugins → Add → New plugin…**, or ask Ru, for example "make
me a plugin with our review checklist". Ru writes a draft in your project under `ru-plugin-drafts\`.
Check it, then choose **Add → Add from folder…**.

**Install one:** choose **Add → Install from GitHub…** and paste a folder link that includes
the full commit:

```text
https://github.com/owner/repo/tree/<40-character commit>/plugins/team-rules
```

A new plugin stays off until you turn it on.

> [!WARNING]
> A plugin can include commands that run on your PC with your access. Ru shows them and asks before
> running any. Read them, or choose **Without commands**.

The file format is described in [ADR 0044](../adr/0044-user-plugins.md).

## Custom commands

Save a prompt as a Markdown file and run it with `/`. For example, `.ru\commands\review.md` becomes
`/review`:

```markdown
---
description: Review the staged changes
---
Review the staged changes. Focus on: $ARGUMENTS
```

Typing `/review error handling` puts `error handling` in place of `$ARGUMENTS`. Files in
`~\.ru\commands\` work in every project.

## Hooks

A hook is your own command that Ru runs before or after it does something. Add it to
`.ru\hooks.json` (one project) or `~\.ru\hooks.json` (all projects):

```json
{
  "hooks": {
    "PreToolUse": [
      { "matcher": "powershell|run_process|edit_file", "command": "scripts\\check-command.cmd", "timeout_seconds": 10 }
    ],
    "PostToolUse": [
      { "matcher": "write_file|edit_file|apply_patch", "command": "scripts\\format-changed.cmd" }
    ]
  }
}
```

| Hook | When it runs |
| --- | --- |
| `PreToolUse` | Before a tool. Exit code **2** blocks it, and your error message goes to the model. |
| `PostToolUse` | After a tool. It can only watch. |
| `UserPromptSubmit` | When you send a message. Exit code **2** rejects the message. |
| `Stop` | When a task finishes, for example to notify you. |

`matcher` picks which tools the hook applies to; leave it out to match all. A hook that fails in any
other way, or runs too long (30 seconds by default, 120 at most), blocks nothing.

Your project's hooks run only after you trust the folder, and never in `plan` mode.

> [!NOTE]
> Hooks are programs on your PC, so check them like any script. In `standard`, a command Ru runs can
> change `.ru\hooks.json`. Review it after a task you did not watch.

## More

[Agent tools and policy](../operations/agent-tools.md) covers skills, instructions and hooks in full.

For the reasoning behind these files, read [Stop repeating yourself: teach your coding agent the project](../blog/teach-ru-your-project.md).
