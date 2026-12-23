---
date: 2026-12-14
updated: 2026-12-18
seo_title: "How Prompt Caching Rose From 45–49% to 95% on Later Turns"
description: How Ru 0.1.7 keeps its provider's prompt cache warm across turns, including a measured move from 45-49% to 95% cached input on later turns.
---

# How we got later turns from 45–49% to 95% cached input

*14 December 2026 · Ru 0.1.7 Preview*

A coding agent sends the same long history to the model again and again. Providers that support
prompt caching can reuse the part of a request that matches an earlier one, but only as a **prefix**:
change or move something early in the request, and everything after it is read again from scratch.

In Ru 0.1.7 we found three places where our own harness was breaking that prefix.

## 1. A snapshot that was resent for no reason

Ru tells the model about its run in a small context snapshot, which includes counters such as the
model step and the number of tool calls used. Those counters change on every step, so a new snapshot
went to the end of every request.

On two measured OpenCode Go runs, this left about 1–2.5K input tokens per step uncached, while each
step added only a few hundred.

The snapshot is now resent only when its other content changes, after compaction, or once when a
budget window is nearly full. The trade-off is that the counters the model sees can be stale in
between.

## 2. A new turn that moved everything

When you send a follow-up to the same model, Ru continues the previous run natively: its messages,
tool calls and results go back as they were. It did not carry the snapshots that run had sent, so
every later entry shifted position and the first request of the new turn missed almost the whole
previous turn.

Carrying those snapshots at their original positions brought step 1 of the second turn back to 93%
cached.

## 3. Older turns rewritten as text

From the third turn on, only the immediately previous run was carried natively. Older turns were
rendered again as a text summary, so the cache stopped matching where the older history began.

Ru now carries the whole chain as it was sent. On a four-turn session, step 1 of turns 3 and 4 went
from **45–49% to 95% cached**.

![Bar chart: input read from cache on step 1 of turns 3 and 4 rose from 45–49% to 95% in one measured four-turn session](images/prompt-cache.svg)

## The limits

- The chain applies only when the model, endpoint, account, tools and permission preset are the same.
  Switching models falls back to a shorter text handoff.
- The carried history is capped at 256 entries, half of the model's context window and 16 runs. A
  chain that no longer fits starts over and misses the cache once.
- These are measurements of specific sessions, not a benchmark. Your provider, model and task decide
  what you see.

## Anthropic-protocol routes

Some gateways cache only requests that are explicitly marked. Ru 0.1.7 marks the system prompt and
the newest message block for Anthropic-protocol models on OpenCode Zen and Go. A Claude Haiku 5.5 run
went from no cache reads to 82% of its input read from cache. Other models on that route were not
measured.

## Read more

- [ADR 0049: native continuation](../adr/0049-native-continuation-and-window-sized-handoff.md), the
  design and its amendments
- [Context management](../architecture/context-management.md)
- [Download Ru](https://github.com/OniAntou/Ru-Agent/releases)
