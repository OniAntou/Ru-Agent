---
date: 2026-12-24
seo_title: "What Is a Coding Agent? How AI Reads, Edits and Runs Code"
description: "A plain explanation of coding agents: how a model, tools and a feedback loop work together, where the code runs, and why permissions and review still matter."
---

# What is a coding agent?

*24 December 2026 · AI coding*

A **coding agent** is a program that uses a language model to work on a software project through
tools. It can read files, search a repository, edit code, run commands and look at what happened
next. Then it decides what to do again.

That feedback loop is the difference between an agent and an autocomplete.

## Autocomplete, chat and an agent

All three can use the same underlying model. What changes is what the model is allowed to do with the
answer.

| Tool | What it produces | What happens next |
| --- | --- | --- |
| **Editor autocomplete** | The next few lines or a suggested function inside your editor | You accept or reject the suggestion. |
| **Chat assistant** | Text in a conversation | You copy the answer into your project yourself. |
| **Coding agent** | Tool calls that read, change and run things in a workspace | The program executes them, returns the results to the model, and the loop continues. |

Ask a chatbot to fix a failing test and it may give you a plausible patch. A coding agent can open
the test file, find the implementation, make an edit, run the test command, read the failure and try
again. It can also get that wrong, which is why the loop stays visible and you stay in control.

## One task, step by step

Suppose you ask an agent to fix a date parsing bug.

1. **Understand.** The model reads your request and its instructions. It searches for the parser and
   the tests, perhaps listing folders or matching a symbol.
2. **Act.** It calls a tool: read this file, edit these lines, run this command. Each call has
   arguments you can inspect.
3. **Observe.** The harness returns the file contents, a diff, exit code or test output. That result
   is added to the model's context.
4. **Repeat.** The model chooses the next step. Maybe the test now passes and it summarizes. Maybe
   it failed, and the error message changes the plan.

A small fix can take many turns. At every turn the model receives the conversation so far, which is
why agent work uses more input tokens than a single question. We explain that arithmetic in
[why coding with AI burns so many tokens](cut-ai-coding-api-costs.md).

## The parts inside

You do not need to know the internals to use an agent, but knowing the pieces makes product claims
easier to judge.

- **The model.** It generates the next step from text and images. It may run at a provider such as
  OpenAI or Anthropic, through a gateway, or locally on your GPU. The model is good at language and
  code; it does not automatically know your files until a tool shows them.
- **The harness or agent loop.** This is the program that builds requests, offers tools, executes
  calls and tracks a run. Ru's shared Host and Harness own orchestration; the desktop app and terminal
  are two front ends to it.
- **The tools.** Reading and searching files, editing or patching them, running terminal commands,
  browsing the web, calling MCP servers. Each tool has a schema the model can call and a policy that
  decides whether the call is allowed.
- **The context.** Instructions, conversation, file contents and tool results share a limited window.
  Long sessions fill it. Agents compact older history, drop irrelevant detail or hand off to a new
  run. [What happens when the context window fills up](when-the-context-window-fills-up.md) covers
  that trade-off.
- **The permission layer.** Tools act on your computer, so something has to decide what runs
  automatically and what waits for you. That is policy and approval, not model intelligence.

In Ru, the execution authority is the Broker, a single in-process component every tool call passes
through. A model can request an action; it cannot grant itself permission. The
[architecture overview](../architecture.md) shows how the parts fit.

## Where the model runs, and who sees your code

With a hosted model, the agent sends the request to a provider: your prompt plus whatever files and
tool results the context includes. The provider returns the next step. Your project stays on your PC,
but the parts the model needs are not private from that provider. Their retention and billing terms
apply.

With a local model, inference runs on your own hardware. There is no hosted token bill, but you need
enough GPU memory for a useful context window, and local-first is not offline if the agent also uses
web tools. [Bring your own API key](bring-your-own-api-key-coding-agent.md) explains the hosted
model, and [the VRAM guide](will-this-model-fit-on-my-gpu.md) explains the local one.

## Why permissions are part of the definition

A useful coding agent must be able to change files and run builds and tests. That is also what makes
a bad instruction or a manipulated web page dangerous. Prompt injection is the name for one risk:
text the model reads can look like an instruction. If the agent can run commands, a convincing
instruction in a README, issue or web page may steer those commands.

There are two separate controls, and it helps not to confuse them:

1. **Approvals decide when you are asked.** Ru's `plan` mode reads and cannot edit or run commands.
   `standard` works inside your project and asks before going beyond it. `full_access` stops asking
   and requires explicit confirmation to start. A folder must be trusted before anything runs.
2. **Isolation decides what a command could do if it runs.** A sandbox contains an executed command.
   Approval prompts do not. Ru has no operating-system sandbox: a command it runs has your Windows
   user's access. If you need that boundary, put the work in a virtual machine, or stay in `plan`
   mode when no commands should run. Read [why we removed our sandbox](why-we-removed-our-sandbox.md)
   before relying on approvals for security.

The [permissions guide](../guide/permissions.md) lists every mode and when Ru asks.

## What coding agents are good at, and what they are not

They are useful when a task can be described, attempted, checked and revised. That includes finding
where something is implemented, making a multi-file change with a clear specification, adding tests,
fixing a failing build and reviewing a diff. They are also useful as a second pair of eyes when you
verify the claims.

They are not a substitute for knowing what "done" means. A model can produce a confident explanation
that is wrong, edit more than necessary, or make tests pass without fixing the real problem. Smaller
local models may handle a single file but lose a multi-step task. The agent's tools only show it what
it asks for; missing context leads to plausible guesses.

The practical habits are boring: keep your work in version control, read the diff, check the commands
it wants to run, and give it a test or other observable definition of done. Those habits work better
with an agent than any magic prompt.

## How to try one safely

You do not need to hand over your main repository. Pick a small project, or a clean branch you do not
mind resetting, and start in a read-only mode. Ask something whose answer you can check:

> Find where this project handles configuration. Explain it before changing anything.

Then inspect the steps. Did it read the right files? Did it cite the actual setting or guess? Only
after that move to a small edit with a check the agent can run. Ru's
[first task guide](../guide/first-task.md) walks through this in the desktop app or terminal.

## Where Ru fits

Ru Agent is a coding agent for Windows: a native WinUI 3 desktop app plus a full-screen terminal UI.
It brings your own provider and API key (or a local Ollama or LM Studio model), has no Ru account,
and is open source under the MIT licence. It is still a Preview with unsigned installers and no OS
sandbox. Our [buyer's guide](coding-agent-for-windows.md) covers those trade-offs in more detail.

## Read more

- [How to choose a coding agent for Windows](coding-agent-for-windows.md)
- [Plan, standard or full access? Choosing how much an AI coding agent may do](ai-coding-agent-permissions.md)
- [What is MCP, and do you actually need it?](what-is-mcp.md)
- [Prompt injection, for people who let an AI run commands](prompt-injection-coding-agents.md)
- [Teach Ru your project](../guide/teach-ru.md)
- [Install Ru on Windows](../guide/install.md)
- [Download Ru Agent for Windows](https://github.com/OniAntou/Ru-Agent/releases)
