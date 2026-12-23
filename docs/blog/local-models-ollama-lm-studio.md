---
date: 2026-12-14
updated: 2026-12-18
seo_title: "Run a Coding Agent on Windows With Ollama or LM Studio"
description: Run a coding agent on Windows against a local model with Ollama or LM Studio, and avoid the short default context window that silently drops your history.
---

# Run a coding agent on Windows with Ollama or LM Studio

*14 December 2026 · Ru 0.1.7 Preview*

Ru is a coding agent for Windows that works with the model you choose, including one running on your
own PC. The desktop app can find [Ollama](https://ollama.com) and [LM Studio](https://lmstudio.ai)
for you. No API key and no Ru account are needed.

## Set it up

1. [Install Ru](../guide/install.md).
2. Start the local server in Ollama or LM Studio, with a model that supports **tool calling**.
3. In Ru, open **Settings → Models & Providers** and choose **Add** under **Local models**.
4. Close Settings, pick the model beside the message box and open a project folder.

A coding agent reads files and runs commands through tools, so models that report no tool support are
left out, as are embedding models and Ollama's cloud-hosted entries.

## Raise the context window first

This is the step that is easy to miss. Both servers run a short context window by default (Ollama
uses 4k on machines with less than 24 GiB of video memory) and **silently drop what does not fit**.
An agent's instructions, tool definitions and file contents outgrow that quickly, and the model then
behaves as if it forgot your request.

![A 4k context window drawn to scale next to a 64k one, which is sixteen times as long](images/local-context.svg)

Raise it to 64,000 tokens or more if your hardware allows:

- **Ollama:** the context length setting, or the `OLLAMA_CONTEXT_LENGTH` environment variable.
- **LM Studio:** reload the model with a larger context length.

Then choose **Check again** and **Update** in Ru. Ru warns you when the window is below 64,000 tokens
or cannot be verified. For an unverified window, send one message with the model first, then check
again. Ru never changes the settings of either server.

## What to know

- Detection looks only on this PC, at Ollama's port 11434 and LM Studio's port 1234. A server on
  another port or machine can be added by hand as a custom provider.
- Detection is in the desktop app; the terminal UI does not offer it.
- Ru does not download, start or manage models.
- A local model does not make everything offline: web search and web fetch still use the network when
  the agent calls them.
- How well a small local model handles multi-step coding work varies a lot. Start with a small task.

## Read more

- [First task](../guide/first-task.md)
- [ADR 0063: detecting Ollama and LM Studio](../adr/0063-local-model-server-detection.md)
- [What can a coding agent do on your PC?](what-ru-can-do-on-your-pc.md)
- [Download Ru](https://github.com/OniAntou/Ru-Agent/releases)
