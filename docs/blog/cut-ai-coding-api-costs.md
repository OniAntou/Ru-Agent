---
date: 2026-12-18
updated: 2026-12-24
seo_title: "Why Coding With AI Burns So Many Tokens — and How to Pay Less"
description: "Why a coding agent sends hundreds of thousands of tokens for one small task, how prompt caching changes the bill, and six habits that lower it."
---

# Why coding with AI burns so many tokens, and how to pay for fewer

*18 December 2026 · AI coding*

You asked an agent to fix one failing test. The diff is eight lines. The usage page says 780,000
input tokens. Nothing is broken; this is how agents work, and once you see why, most of the ways to
spend less are obvious.

## The model has no memory

Each request to a model is independent. An agent works in steps: think, read a file, think, run the
tests, think, edit. **Every one of those steps is a new request, and every request carries the whole
conversation so far.**

Take a task with round numbers:

- the first request is 20,000 tokens (system prompt, tool definitions, your message)
- each step adds 2,000 tokens (a tool call and its result)
- the task takes 20 steps

The conversation ends at under 60,000 tokens. But you did not send it once. You sent it twenty times,
a little longer each time, and that adds up to **780,000 input tokens**.

![Bar chart of the input size of each of 20 requests, growing from 20,000 to 58,000 tokens. The bars add up to 780,000 tokens](images/tokens-per-step.svg)

## What caching does to that

Look at request 12. Almost all of it is byte for byte what request 11 said. Providers can keep that
prefix around and charge much less to read it again. This is **prompt caching**.

As of December 2026:

- **Anthropic** charges 1.25× the input price to write to the default 5-minute cache and, for most
  models, 0.1× to read from it. Some models read for less.
- **OpenAI** caches automatically on supported models and charges 0.1× for cached input on most
  models. On GPT-5.6 and later, cache writes cost 1.25×.

Same task, same 780,000 tokens, at a made-up price of $3 per million input tokens, with a 1.25× write
and a 0.1× read:

| | Tokens | Input cost |
| --- | ---: | ---: |
| No caching | 780,000 at full price | **$2.34** |
| Every prefix cached | 58,000 written, 722,000 read | **$0.43** |

![Two bars comparing the input cost of the same task: 2.34 dollars without caching and 43 cents with every prefix cached](images/cache-cost.svg)

That is arithmetic for a best case, not a measurement, and it leaves out output tokens. But it shows
the shape: in agent work, **the cache hit rate usually matters more than the length of your prompt**.

## Six ways to pay for less

1. **Don't break the prefix.** Caches match from the beginning and stop at the first difference. A
   timestamp at the top of a system prompt, or tools that change between requests, can turn every step
   into a full-price one. Stable things first, changing things last.
2. **Stay on one model during a task.** A cache belongs to a model. Switching halfway means writing
   the whole history again.
3. **Work in one sitting.** Caches expire. Coming back from lunch to "continue" can mean the first
   request pays full price for everything.
4. **Start a new chat for a new task.** The bug you fixed this morning is still being re-read, on
   every step, while you write CSS this afternoon.
5. **Don't feed it what it doesn't need.** A 5,000-line log pasted at step 2 is paid for again at
   steps 3 through 20. Paste the 30 lines around the error. Let the test command print failures only.
6. **Say what done looks like.** "Fix the date parsing in `invoice.ts`, the tests in
   `invoice.test.ts` should pass" skips the eight steps the agent would have spent finding out what
   you meant. The cheapest request is the one that is never sent.

## How to tell if it's working

API responses report cached input separately from uncached input. If your tool shows it, look at the
share on the second and later steps of a task. If it is low on a provider that supports caching,
something is changing the prefix.

We went hunting for exactly this in our own agent and wrote up what we found:
[how we got later turns from 45–49% to 95% cached input](prompt-cache-45-to-95.md).

## Try it on Windows

Ru Agent is the coding agent we build for Windows. It keeps the provider's prompt cache warm on later
turns. Bring your own API key and try it: [Download Ru](https://github.com/OniAntou/Ru-Agent/releases).

## Sources

Prices and multipliers change; check the current pages.

- Anthropic, [Prompt caching](https://platform.claude.com/docs/en/build-with-claude/prompt-caching)
- OpenAI, [Prompt caching](https://developers.openai.com/api/docs/guides/prompt-caching)
