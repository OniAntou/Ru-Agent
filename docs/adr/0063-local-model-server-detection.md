---
status: accepted
date: 2026-12-09
---

# Detecting Ollama and LM Studio

## Context

A local model could already be used as a named custom provider (ADR 0034), but the
user had to type its address, model ids and context window. A blank window is
pinned as the assumed 1,048,576 tokens, while Ollama and LM Studio run far smaller
windows by default (Ollama: 4k below 24 GiB of video memory) and drop what does not
fit without an error.

## Decision

- **Detection only.** `GET /models-local` probes `127.0.0.1:11434` (Ollama) and
  `127.0.0.1:1234` (LM Studio). It takes no address from the client, follows no
  redirect, uses no proxy, bounds time, bytes and model count, loads no model and
  stores nothing. A closed port is the ordinary answer.
- **Same provider.** The desktop app adds what was found as an ordinary custom
  provider (`chat_completions`). Runs, pins and permissions do not change.
- **Only the window in effect.** A loaded instance's length, or Ollama's configured
  `num_ctx`. Never the model's published maximum, and never a guess from its name.
  An unreported window is added blank with a warning.
- **Tool calling.** Embedding models, models reporting no tool support, and
  Ollama's cloud-hosted entries are left out. Unreported support is not a refusal.
- **Warnings, not changes.** Below 64,000 tokens (Ollama's recommendation for
  agents) or unverified, Settings says so and how to raise it. Ru changes no setting
  of either server, and a stored provider changes only when the user chooses Update.

## Consequences

Ru does not download, start or manage models. A server on another port or machine
is still added by hand. The terminal client does not offer detection.
