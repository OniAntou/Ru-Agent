---
date: 2026-12-17
updated: 2026-12-18
seo_title: "What Happens When a Coding Agent Runs Out of Context?"
description: "What happens when a coding session fills the model's context window, how Ru compacts older history into a summary, and how to work so it matters less."
---

# What happens when your coding agent runs out of context

*17 December 2026 · Ru 0.1.7 Preview*

You have been working with an agent for an hour. It has read thirty files, run the tests nine times
and argued with a stack trace. All of that is text, all of it goes back to the model on every step,
and the model's context window is finite.

Something has to give. The question is what, and whether you find out.

## Three ways to handle it

**Drop the oldest messages.** Simple, and often what a server does underneath you. The trouble is that
the oldest message is usually the one where you said what you wanted. This is why a
[local model with a 4k default window](local-models-ollama-lm-studio.md) can seem to forget your
request halfway through.

**Stop and make the user deal with it.** Honest, but it interrupts exactly the long tasks an agent is
supposed to be good for.

**Summarize the old part and keep going.** This is compaction, and it is what Ru does.

## What Ru keeps and what it summarizes

![Diagram of a conversation before and after compaction: the system prompt and recent steps stay as they are, while the older files, commands and discussion are replaced by one structured summary](images/compaction.svg)

By default a run compacts when its context reaches **80% of the model's window**. Ru then:

1. keeps the system instructions, your latest request and the most recent work as they are;
2. keeps tool calls together with their results, so the model never sees half of one;
3. asks **the same model the run is using** to summarize the older part;
4. checks the summary before using it, then continues with the summary in place of that history.

## The summary has a shape

"Summarize this conversation" produces a pleasant paragraph that has lost the one file name you
needed. So the summary is required to have eight sections, in order:

| Section | The question it answers |
| --- | --- |
| Request and intent | What was asked for? |
| Decisions and constraints | What did we agree, including what not to do? |
| Files and changes | What has been touched? |
| Results and failures | What worked, and what was tried and failed? |
| Pending work | What is still owed? |
| Current work | What was happening a moment ago? |
| Next step | What happens now? |
| Critical context | What would be expensive to rediscover? |

A summary with a missing or empty section is rejected. If no usable summary can be produced and the
request cannot fit without one, the run ends with a named error. Ru does not quietly cut text and
carry on as if nothing happened.

The original history is not deleted either. Compaction changes what is **sent to the model**; the
session's records stay in Ru's encrypted storage.

## You choose when

In the desktop app, **Settings → General → Auto-compact** sets the trigger: *Automatic* (the 80%
default) or a token count, from 32,000 up. A count can only move compaction earlier. Subagents have
their own setting.

![Ru's General settings, with the Auto-compact option set to Automatic and a separate Auto-compact setting for subagents](images/settings-general.png)

*Screenshot from a development build.*

Why compact earlier than you have to? A model with a million-token window will happily accept 600,000
tokens of history, but that history goes back with every step, and you pay for it.

There is a trade-off in the other direction too. Compacting rewrites the older history, so the
provider's [prompt cache](prompt-cache-45-to-95.md) stops matching from that point on, and each
summary is itself a model call.

## Working so it matters less

- **One task per chat.** When the bug is fixed, start a new chat for the next one.
- **Put durable rules in `AGENTS.md`**, not in message three.
  [It is loaded as instructions](teach-ru-your-project.md) instead of depending on a summary to
  survive.
- **Say constraints once, clearly.** "Do not change the public API" is much more likely to survive
  summarizing than a hint spread over four messages.
- **Point at files instead of pasting them.** The agent can read the part it needs.

## Read more

- [Context management](../architecture/context-management.md), the full implementation
- [How we got later turns from 45–49% to 95% cached input](prompt-cache-45-to-95.md)
