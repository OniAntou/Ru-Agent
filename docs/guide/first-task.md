# Connect a provider and run your first task

Ru has no account of its own. You pick an AI provider, add your API key, open a project and ask for
a change.

## Connect a provider

**Desktop app:** open **Settings → Models & Providers**.

1. Choose **Add Provider** and pick your provider (or **Add custom model API** for an
   OpenAI-compatible server).
2. Paste your **API key**. Windows stores it safely, and Ru sends it only to that provider.
3. Select **Test connection**.
4. Close Settings and pick a model next to the message box.

**Terminal:** type these commands.

```text
/provider         choose a provider and enter your API key (hidden as you type)
/model            choose a model
/reasoning        choose how hard the model thinks, if it supports that
```

You can use OpenAI, Anthropic, any OpenAI-compatible server, or any provider listed on
[models.dev](https://models.dev).

> [!NOTE]
> Ru never changes your provider or model on its own. If a request fails, it tells you and keeps your
> choice.

## No API key yet?

Sign in to [OpenRouter](https://openrouter.ai) and Ru gets a key for you:

- **Desktop:** **Settings → Models & Providers → Sign in with OpenRouter**, then pick a model marked
  `free`.
- **Terminal:** type `/provider openrouter`, then press Enter on the empty key prompt.

Free models have a daily limit. Ru sends many requests per task, so the limit runs out quickly.

## Or run a model on your own PC

1. Start the local server in [Ollama](https://ollama.com) or [LM Studio](https://lmstudio.ai).
2. In the desktop app, open **Settings → Models & Providers** and choose **Add** under
   **Local models**. The model must support tool calling.
3. Raise the model's context length to 64,000 or more, if your PC can handle it. The default is too
   small, and text that does not fit is silently dropped. In Ollama use the context length setting
   (or `OLLAMA_CONTEXT_LENGTH`); in LM Studio reload the model with a larger length.
4. Choose **Check again**, then **Update**.

## Open a project

- **Desktop:** open your project folder from the sidebar.
- **Terminal:** run `ru` inside the folder.

The first time, Ru asks if you **trust** the folder. Nothing runs until you answer.

## Start with a safe question

Try something that changes nothing:

> Find where this project handles configuration. Explain it before changing anything.

For extra safety, use the `plan` mode: Ru can read, but cannot edit or run commands. Set it in
**Settings → Permissions → Permission preset**, or start the terminal with `ru agent chat --preset plan`.
See [Permissions](permissions.md).

## Watch what Ru does

- **Desktop:** you see each step, the files it changed, and a built-in terminal.
- **Terminal:** each step is one line. Click a `Thought` line to see the model's reasoning, or press `Esc` to stop.

When Ru asks for permission, read the command or path before you approve.

## Next

- [Permissions and approvals](permissions.md)
- [Using the terminal UI](terminal-ui.md)
- [Teach Ru your project](teach-ru.md)
- [Your first 10 minutes with a coding agent on Windows](../blog/your-first-10-minutes-with-ru.md)
- [Run a coding agent on Windows with Ollama or LM Studio](../blog/local-models-ollama-lm-studio.md)
