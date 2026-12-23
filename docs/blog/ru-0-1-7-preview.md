---
date: 2026-12-14
updated: 2026-12-18
seo_title: "What's New in Ru Agent 0.1.7 Preview"
description: Ru 0.1.7 Preview adds model fallback, local model detection, OpenRouter browser sign-in, a new desktop theme and improved prompt caching.
---

# What's new in Ru 0.1.7 Preview

*14 December 2026 · Released 13 December*

Ru is a coding agent for Windows with a desktop app and a terminal UI. You bring your own model; there
is no Ru account.

> [!IMPORTANT]
> Upgrading to 0.1.7 requires **0.1.6 first**. If you are on an older build, install
> [0.1.6](https://github.com/OniAntou/Ru-Agent/releases/tag/v0.1.6-preview.1) and start it once before you
> move on.

## Models and providers

- **[Model fallback](model-fallback-without-surprises.md):** name up to two models Ru moves to when
  one runs out of quota or credit.
- **[Local models](local-models-ollama-lm-studio.md):** the desktop app finds Ollama and LM Studio on
  your PC.
- **OpenRouter sign-in:** sign in from the browser instead of copying an API key.
- **Quota and balance:** the desktop app shows them for supported providers.

## Speed and context

- **[Prompt caching](prompt-cache-45-to-95.md):** later turns in one measured four-turn session went
  from 45–49% to 95% cached input.
- **Auto-compact:** choose when a run compacts its context.

## Desktop and terminal

- A new **Nebula** theme, saved appearance presets and a text size setting.
- Replies can include a drawing and suggested replies.
- The terminal rings a bell when a long turn ends or Ru is waiting for you.

![The Ru desktop app in the Nebula theme, a deep navy look, showing a finished task with its steps expanded](images/nebula.png)

*The Nebula theme, captured on a development build.*

Ru is still a Preview, and the installers are unsigned, so Windows may warn before running them.

## Read more

- [Newer: What's new in Ru Agent 0.1.8 Preview](ru-0-1-8-preview.md)
- [Full changelog](../../CHANGELOG.md)
- [Install Ru](../guide/install.md)
- [Download Ru](https://github.com/OniAntou/Ru-Agent/releases)
