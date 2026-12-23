---
date: 2026-12-14
updated: 2026-12-18
seo_title: "Teach a Coding Agent Your Project: AGENTS.md, Skills, Hooks"
description: Stop repeating yourself to your coding agent. Use AGENTS.md, skills and custom commands to teach Ru how your project works.
---

# Stop repeating yourself: teach your coding agent the project

*14 December 2026 · Ru 0.1.7 Preview*

If you start every task with "use this test command" and "don't touch that folder", write it down
once. Ru reads plain files from your project.

![Three kinds of file: AGENTS.md for things that are always true, a SKILL.md for steps you repeat, and a command file for prompts you retype](images/project-guidance.svg)

## 1. `AGENTS.md`: the things that are always true

Put it at the project root. Say what the code does not make obvious:

```markdown
# Working on this project

- Build with `npm run build`, test with `npm test`.
- Never edit files under `generated/`.
- Keep commits small and use Conventional Commits.
```

In a monorepo, a component folder can have its own `AGENTS.md`. Ru loads it after it reads or edits a
file there.

## 2. Skills: steps you repeat

A skill is a folder with a `SKILL.md`. Save a project skill as `skills\release-notes\SKILL.md`:

```markdown
---
name: release-notes
description: Draft release notes from the commits since the last tag
---

1. List the commits since the latest tag.
2. Group them by area and write short, factual bullets.
```

Then ask: `Use the release-notes skill`.

## 3. Custom commands: prompts you retype

Save `.ru\commands\review.md`:

```markdown
---
description: Review the staged changes
---
Review the staged changes. Focus on: $ARGUMENTS
```

Now `/review error handling` sends that prompt.

## Guidance is not permission

None of these files can grant a tool, a folder or network access. Only the
[permission mode](what-ru-can-do-on-your-pc.md) and your approvals do that.

Ru also supports plugins and hooks. Hooks and some plugins run programs on your machine, so read them
like any script.

## Read more

- [Teach Ru your project](../guide/teach-ru.md), the full guide
- [Download Ru](https://github.com/OniAntou/Ru-Agent/releases)
