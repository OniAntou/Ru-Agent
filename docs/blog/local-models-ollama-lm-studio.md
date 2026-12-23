---
date: 2026-12-14
updated: 2026-12-24
seo_title: "Local Coding Agent on Windows: Ollama or LM Studio Setup"
description: "Set up a local coding agent on Windows with Ollama or LM Studio: pick a tool-capable model, raise the context window and check that it fits your GPU."
---

# Run a coding agent on Windows with Ollama or LM Studio

*14 December 2026 · Updated 24 December 2026 · Local models*

Ru is a coding agent for Windows that works with the model you choose, including one running on your
own PC. The desktop app can find [Ollama](https://ollama.com) and [LM Studio](https://lmstudio.ai)
for you. No API key and no Ru account are needed for a local model.

This guide covers the whole setup, from choosing a model that can call tools to checking that it
still fits in video memory once you raise the context window for agent work.

## What you need

- 64-bit Windows 10 (build 17763 or newer) or Windows 11. [Install Ru](../guide/install.md) first if
  you have not already.
- Ollama or LM Studio installed and able to start a local server.
- A model that supports **tool calling** and that fits your GPU with room for a long context. Not
  every chat model can drive an agent; a model that fits but cannot call tools is no use here.
- Patience for a first short task. How well a small local model handles multi-step coding work varies
  a lot between models and machines.

If you are unsure whether your card has enough memory at 64k tokens, do the
[VRAM calculation](will-this-model-fit-on-my-gpu.md) before downloading a larger model.

## 1. Start the local server with a tool-capable model

Open Ollama or LM Studio and load a model for coding. The important setting is tool support: a coding
agent reads files, edits them and runs commands through tools, so Ru leaves out models that report
no tool support, embedding models and Ollama's cloud-hosted entries.

Ru does not download, start or manage models. Use the server's own app or command line for that.

## 2. Let Ru find the local server

1. Open Ru's desktop app.
2. Go to **Settings → Models & Providers** and choose **Add** under **Local models**.
3. Ru looks for Ollama and LM Studio on this PC. Choose **Check again** and **Update** after the
   server is running.
4. Close Settings, pick the model beside the message box and open a project folder.

Detection only looks on this computer, at Ollama's port 11434 and LM Studio's port 1234. A server on
another port or another machine can still be used: add it by hand as a custom provider in
[Connect a provider and run your first task](../guide/first-task.md). Detection is a desktop feature;
the terminal UI does not offer it.

## 3. Raise the context window before your first task

This is the step that is easy to miss. Both servers run a short context window by default (Ollama
uses 4k on machines with less than 24 GiB of video memory) and **silently drop what does not fit**.
An agent's instructions, tool definitions and file contents outgrow that quickly, and the model then
behaves as if it forgot your request.

![A 4k context window drawn to scale next to a 64k one, which is sixteen times as long](images/local-context.svg)

Raise it to **64,000 tokens or more** if your hardware allows:

- **Ollama:** the context length setting, or the `OLLAMA_CONTEXT_LENGTH` environment variable.
- **LM Studio:** reload the model with a larger context length.

Then choose **Check again** and **Update** in Ru. Ru warns you when the window is below 64,000 tokens
or cannot be verified. For an unverified window, send one message with the model first, then check
again. Ru never changes the settings of either server.

Raising the window is not free. The KV cache grows with every token of context, so the model that
fitted comfortably at 4k may spill onto the CPU at 64k. That is why the next step is worth doing
even after Ru accepts the model.

## 4. Check that it actually fits

In Ollama, send the model something and run:

```powershell
ollama ps
```

The `PROCESSOR` column tells you where it is running:

- `100% GPU` means it fits.
- A split such as `48%/52% CPU/GPU` means part of the model is in system memory and generation will
  be much slower.

If it does not fit, you can use a smaller model or a smaller quantization, lower the context window
to something your card can hold, or quantize the KV cache where your server supports it. The
[VRAM guide](will-this-model-fit-on-my-gpu.md) works through the numbers for 8, 12 and 16 GB cards.

## 5. Run a small, read-only first task

Open a project folder, choose the local model and start in `plan` mode. Ask something that changes
nothing, such as finding where the project reads configuration and explaining it. You should see the
model call tools and read files. If it answers from memory without looking, stop and check which
model is selected and how large its context window is.

`plan` mode cannot edit files or run commands. When you are ready for edits, read
[Permissions and approvals](../guide/permissions.md) before switching modes.

## When something is not right

| What you see | What to check |
| --- | --- |
| Ru lists no local models | Is the server running? Does the loaded model support tool calling? Then choose **Check again** and **Update**. |
| The model works in its own chat window but forgets files in Ru | The context window is probably still at its default. Raise it to 64k or more, then refresh the model in Ru. |
| Ru says the context window cannot be verified | Send one message with the model first, then choose **Check again**. |
| It fits at first, then becomes very slow on longer tasks | The larger context may be spilling to the CPU. Check `ollama ps` and the calculations in the [VRAM guide](will-this-model-fit-on-my-gpu.md). |
| Your server runs on another port or machine | Add it as a custom provider by hand. Automatic detection only checks this PC on ports 11434 and 1234. |
| You use the terminal UI and see no local-model detection | Detection is only in the desktop app. Use it there to find and configure the local server first. |

## What stays local, and what does not

A local model keeps inference on your machine, and you do not need a provider API key or a Ru
account. That does not make every session offline. Web search and web fetch still use the network
when the agent calls those tools, and a local model is still an agent that can run commands with
your Windows user's access. Ru has no operating-system sandbox; start in `plan` mode and read
[what a coding agent can do on your PC](what-ru-can-do-on-your-pc.md).

## Read more

- [First task: connect a provider and run your first task](../guide/first-task.md)
- [Will this model fit on my GPU? The math for local LLMs](will-this-model-fit-on-my-gpu.md)
- [Permissions and approvals](../guide/permissions.md)
- [What can a coding agent do on your PC? Ru's answer, limits included](what-ru-can-do-on-your-pc.md)
- [How to choose a coding agent for Windows](coding-agent-for-windows.md)
- [ADR 0063: detecting Ollama and LM Studio](../adr/0063-local-model-server-detection.md)
- [Download Ru](https://github.com/OniAntou/Ru-Agent/releases)
