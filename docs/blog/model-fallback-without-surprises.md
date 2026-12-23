---
date: 2026-12-14
updated: 2026-12-24
seo_title: "Out of Quota Mid-Task? Switch AI Models Without Surprises"
description: "When a model runs out of quota or credit, Ru Agent can repeat your request on the next model you chose, and the chat shows that it switched."
---

# Out of quota mid-task? Switch models without surprises

*14 December 2026 · Updated 24 December 2026 · AI coding*

A turn that hits a quota, an empty balance or a lasting rate limit used to just end. You picked
another model and sent the same message again. Silently switching for you would be worse: you would
not know which model answered.

Ru 0.1.7 added a fallback chain that you write yourself, and it works the same way in 0.1.8
Preview.

## Set it up

In the desktop app, open **Settings → General → Model fallback** and add up to two models, in order.
Each row has its own reasoning effort. The terminal UI follows the chain but has no
command to edit it. The list is empty by default, and an empty list means Ru never
switches.

![Ru's General settings, showing the Model fallback card with slots for a first and a second fallback model](images/settings-general.png)

*Screenshot from a development build.*

## What happens at a limit

1. The turn ends on the model you chose.
2. Ru starts a **new run** on the next model in your list, with the same prompt.
3. The chat shows **Switched to *model* · *provider***.
4. The chat stays on that model for later turns.

Only three things trigger it: quota used up, payment required, and a rate limit that is still there
after Ru's retries. Timeouts, server errors, network errors and policy failures do not.

## What it will not do

- It never changes a model in the middle of a run.
- If the failed model read your images, a model that cannot read them is skipped.
- It never runs a model that is not in your list. At most three models answer one request.
- It does not apply to subagents, the advisor, one-shot `ru agent run`, RPC or `--json` chat.
- It needs the desktop app or the interactive terminal UI to have the chat open.

A fallback model is a separate provider request, billed by that provider. Order your list with cost in
mind.

## When a fallback helps, and when it does not

Fallback is for one specific interruption: the model you picked stopped because its quota, balance or
a lasting rate limit ran out. It is a resilience feature, not an automatic model chooser or a cost
optimizer.

- **Useful when** you have a second model or provider you are willing to pay for the same task, and
  you would rather keep the chat moving than retype the prompt after topping up. Later turns stay on
  the fallback model, so you can finish the task there or switch back deliberately.
- **No help for other failures.** Timeouts, server errors, network errors and policy refusals do not
  trigger it. If the provider is down rather than out of quota, you still choose what to do.
- **Check capabilities first.** A new run on another model can behave differently. If the failed
  model had read images, Ru skips a fallback that cannot view them. A backup that cannot call the
  tools your task needs will not get far either.
- **Expect a separate bill and a cooler cache.** The fallback request is billed by its own provider.
  A different model also cannot reuse the previous model's prompt cache, so the first run on it pays
  the normal uncached input price.

Keep the chain short and ordered by what you actually want to pay for and trust, not by what is
cheapest at 3 a.m.

## Read more

- [ADR 0066: user-configured model fallback](../adr/0066-user-configured-model-fallback.md)
- [Run a coding agent on Windows with Ollama or LM Studio](local-models-ollama-lm-studio.md)
- [Download Ru](https://github.com/OniAntou/Ru-Agent/releases)
