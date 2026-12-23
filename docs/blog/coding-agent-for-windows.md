---
date: 2026-12-24
seo_title: "Coding Agent for Windows: What to Check Before You Choose"
description: "A practical checklist for choosing a coding agent on Windows: native app or WSL, bring-your-own API keys, local data, permissions and real costs."
---

# How to choose a coding agent for Windows

*24 December 2026 · AI coding*

Most "AI for Windows" tools are an editor autocomplete, a chat window, or a terminal program written
for macOS and run through WSL. A **coding agent** is different: it reads your project, edits files,
runs commands and keeps going until the task is done or it needs your approval.

On Windows, the differences between agents matter as much as the model behind them. Here is a
practical checklist, with a straight answer about where Ru stands on each point, including the
places it may not fit.

## 1. Does it run natively on Windows, or only through WSL?

A layer that translates between Linux and Windows can work well. If your toolchain already lives in
WSL, staying there makes sense. But if your SDKs, scripts, terminals and GPU drivers are Windows
software, an agent that meets them where they are removes a whole category of setup.

Ru ships two native front ends: a **WinUI 3 desktop app** and a **full-screen terminal UI**. Both
drive the same coding loop on Windows x64. The desktop app puts chat, file changes and a terminal in
one window; the terminal version is keyboard-first and supports saved sessions. Ru runs on 64-bit
Windows 10 (build 17763 or newer) and Windows 11. It is not a macOS or Linux desktop app.

- [Install Ru on Windows](../guide/install.md)
- [Using the terminal UI](../guide/terminal-ui.md)

## 2. Can you bring the model and API key you already use?

Some agents bundle a subscription and choose your model for you. Others are a client for a provider
you already pay. Ru is the second kind. There is **no Ru account**, and the model is yours to pick.

You can use OpenAI, Anthropic, any provider listed on [models.dev](https://models.dev) such as
OpenRouter or OpenCode, or any OpenAI-compatible endpoint. You can also run a model locally through
Ollama or LM Studio. You need at least one of those; Ru does not include model credits.

Keys are stored in Windows Credential Manager and sent to the provider you chose, not to a Ru
account. If a provider runs out of quota mid-task, you can configure a fallback chain. Ru starts a
new run on the next model in your chain and shows the switch in the chat; it never silently picks a
different provider or model.

- [Connect a provider and run your first task](../guide/first-task.md)
- [Bring your own API key: what BYOK means for a coding agent](bring-your-own-api-key-coding-agent.md)
- [Out of quota mid-task? Switch models without surprises](model-fallback-without-surprises.md)

## 3. Where do your code, chats and keys live?

"Local-first" is used loosely, so ask what actually stays on the PC. For Ru, projects, chats,
settings and sessions are local to your Windows machine. Keys sit in Credential Manager. There is
no Ru-hosted account holding your history.

Local-first does **not** mean offline. When Ru sends a request to a frontier model, the prompt, the
files and tool results it includes go to the provider you selected. Web search and fetch make
network requests when the agent uses them. A local model keeps inference on your own machine, but
the agent can still use network tools. If you need a hard data boundary, choose your provider and
tools with that in mind.

- [What can a coding agent do on your PC? Ru's answer, limits included](what-ru-can-do-on-your-pc.md)
- [Run a coding agent on Windows with Ollama or LM Studio](local-models-ollama-lm-studio.md)

## 4. Can you see what it does, and is there a real boundary?

An agent that edits files and runs commands needs a permission model you understand. Ru has three
modes:

| Mode | What it may do without asking |
| --- | --- |
| `plan` | Read your project and the web. It cannot edit files or run commands. |
| `standard` | Read, edit and run commands inside your project. It asks before going outside it. |
| `full_access` | Do anything, including outside the project and in protected files. It needs an explicit confirmation to start. |

The first time you open a folder, Ru asks whether you trust it. When an action goes beyond your mode,
it stops and shows the command or path. You can allow it once, allow a folder for the session, deny
it, or save a project rule for actions that offer that choice.

Here is the part marketing pages tend to leave out: **Ru has no operating-system sandbox.** A
command it runs has the same access as your Windows user. In `standard` mode, approvals protect you
from mistakes, not from a command written to get around them. If you need isolation from untrusted
code, put it in a virtual machine, or stay in `plan` mode when no commands should run. Ru's own
write-up explains [why we removed our sandbox](why-we-removed-our-sandbox.md) and
[how prompt injection applies to a coding agent](prompt-injection-coding-agents.md).

- [Permissions and approvals](../guide/permissions.md)
- [Plan, standard or full access? Choosing how much an AI coding agent may do](ai-coding-agent-permissions.md)

## 5. Can you teach it how your project works?

The best agent is not the one with the longest prompt box. It is the one that needs fewer
instructions every day. Ru reads `AGENTS.md` files for project rules, supports reusable skills,
plugins, custom slash commands and hooks. Instructions change how Ru works; they never grant it
permission to do more. That boundary is enforced by the permission mode and your answers.

Long sessions are the other half. Ru compacts older history when a run approaches the model's
context limit, and you can steer a working run or stop it at any point. For large tasks it can hand
part of the work to subagents. Outside `plan` mode, with Git installed, a subagent works on a private
copy of your project. Its changes reach your project only when the main agent applies them, and the
subagent does not commit or push them.

- [Teach Ru your project](../guide/teach-ru.md)
- [Subagents](../guide/subagents.md)
- [What happens when your coding agent runs out of context](when-the-context-window-fills-up.md)

## 6. What does it really cost?

The application and the intelligence are separate bills. Ru is open source under the MIT licence,
so the app itself is free. You pay your model provider for tokens, or you pay in hardware and
electricity if you run a local model.

With a hosted provider, agent work is token-hungry because every step re-sends the conversation so
far. Prompt caching can lower that bill a lot, but only if the tool keeps the prompt prefix stable.
We measured later turns in our own agent going from 45–49% to 95% cached input. The
[token cost guide](cut-ai-coding-api-costs.md) explains the arithmetic and six habits that reduce it.

With a local model, the constraint is usually GPU memory, not an invoice. A model that fits for
chat at a short context length may not fit for an agent at 64k tokens. Our
[VRAM guide](will-this-model-fit-on-my-gpu.md) shows the calculation before you buy or downgrade
anything.

## 7. Can you try it without committing your main repository?

Yes. Start with a small project and a read-only request. Ru's first task guide suggests:

> Find where this project handles configuration. Explain it before changing anything.

Use `plan` mode for that first run. You will see whether the model follows your provider and model
choice, whether the steps are visible, and whether the answers are useful on your own code. If
something goes wrong, the [troubleshooting guide](../guide/troubleshooting.md) maps error messages to
fixes.

Ru is a **Preview**. The installers are unsigned, so Windows SmartScreen may warn you. Expect rough
edges and keep work in version control.

## Where Ru fits, and where it does not

| Ru may suit you if… | Look elsewhere, or wait, if… |
| --- | --- |
| You work on Windows x64 and want a native desktop app, a terminal UI, or both. | You need a macOS or Linux desktop app from the same vendor. |
| You already pay for a model provider, prefer your own key, or want to run a local model. | You want one bundled subscription with no provider or key setup. |
| You value visible steps, project-level controls and an MIT-licensed codebase you can inspect. | You need a signed installer and a stable release with an SLA today. |
| You accept that approvals are not a sandbox and can isolate risky work yourself. | You need a hard OS sandbox around an agent that runs untrusted commands. |

The checklist works for any coding agent on Windows, not only ours. Native fit, provider choice,
data location, permission boundaries and real cost are the questions worth asking before you hand
an agent your repository.

If the answers point to Ru, [download Ru Agent for Windows](https://github.com/OniAntou/Ru-Agent/releases)
or [install the terminal UI](../guide/install.md), then [run your first task](../guide/first-task.md).

## Read more

- [What is a coding agent?](what-is-a-coding-agent.md)
- [Your first 10 minutes with a coding agent on Windows](your-first-10-minutes-with-ru.md)
- [What is MCP, and do you actually need it?](what-is-mcp.md)
- [Ru Agent architecture](../architecture.md), for how the desktop app, terminal and local Host fit together
