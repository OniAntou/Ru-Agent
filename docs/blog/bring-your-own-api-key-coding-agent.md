---
date: 2026-12-24
seo_title: "Bring Your Own API Key (BYOK) to an AI Coding Agent"
description: "What BYOK means for an AI coding agent: who pays for tokens, where your key goes, how to use local models, and what bring-your-own-key does not solve."
---

# Bring your own API key: what BYOK means for a coding agent

*24 December 2026 · AI coding*

You will see **BYOK**, short for *bring your own key*, on more AI coding tools every month. It sounds
like a billing detail. It is really a question about who sits between your code and the model: the
tool vendor, or the provider you chose?

Here is what BYOK means in practice for a coding agent, what it does and does not protect, and how
Ru implements it.

## Who pays for what

With a bundled AI subscription, you pay one company and it decides how many requests you get and
often which models you can use. With BYOK, the pieces are separate:

| Piece | Who provides it | What it costs |
| --- | --- | --- |
| The coding agent | The application vendor, or an open-source project such as Ru Agent | Ru is MIT-licensed and free to use. |
| The model | The provider you choose: OpenAI, Anthropic, OpenRouter and many others | Usage is billed to your provider account under that provider's prices and terms. |
| The API key | You create it in your provider's dashboard | The key is a credential, not a prepaid balance. You still need credit or quota behind it. |
| A local model, if you prefer | You, on your own PC with Ollama, LM Studio or another compatible server | No hosted token bill. The cost is hardware, electricity and your time. |

A key by itself buys no inference. It lets the software you installed ask your provider for it.

## Where the key goes

A BYOK tool has to sign requests to your provider. The reasonable questions are where it stores the
key and whether it sends it anywhere else.

Ru has no user account to hold your credentials. API keys live in **Windows Credential Manager**.
Ru sends a key only to the provider you selected for it, and does not print keys in its diagnostics.
The desktop app has fields for adding a provider; in the terminal UI, `/provider` asks for the key
with the input hidden.

That is separate from what you send to the model. When Ru asks a provider to work on your task, the
prompt, relevant file contents and tool results go to that provider so it can answer. Local-first
does not mean anonymous: your provider's data policy applies to what reaches it. If you point Ru at a
custom OpenAI-compatible endpoint or gateway, requests go there. If the model runs locally, the
inference request stays on your machine, although web tools may still make their own network calls.

- [What can a coding agent do on your PC? Ru's answer, limits included](what-ru-can-do-on-your-pc.md)
- [Run a coding agent on Windows with Ollama or LM Studio](local-models-ollama-lm-studio.md)

## What BYOK gives you

**You pick the model, and can change it.** Ru works with OpenAI, Anthropic, providers listed on
[models.dev](https://models.dev) such as OpenRouter or OpenCode, any OpenAI-compatible endpoint, and
local servers. A different model is a selection, not a different edition of the app.

**The application markup is separated from the model bill.** Ru itself is free and open source. Your
variable cost is what your provider charges for the tokens you use, at prices you can check on your
own account rather than inside someone else's subscription tiers.

**Your existing provider relationship still counts.** If you already have an account and quota with a
provider, you can bring a key for it. Your provider's limits, rate limits and terms still apply.

**You can start small or spend nothing on tokens.** There is an optional OpenRouter browser sign-in
in Ru if you do not have a key yet; free models have daily limits that a multi-step coding task can
exhaust quickly. Or run a tool-capable model locally and pay for no hosted tokens at all.

**Failures are explicit.** Ru does not silently swap your provider or model. If you want a backup for
quota failures, you configure the fallback chain yourself. Ru starts a separately pinned run on the
next model in your chain and shows the switch in the chat.

- [Connect a provider and run your first task](../guide/first-task.md)
- [Out of quota mid-task? Switch models without surprises](model-fallback-without-surprises.md)

## What BYOK does not solve

**It is not free or anonymous inference.** Someone still pays for hosted GPU time: you, through your
provider account. That provider also receives the content of the requests.

**It does not make agent work cheap by itself.** A coding agent re-sends the conversation on every
step. Long sessions, large logs and broken prompt caches cost more than a careful workflow. BYOK gives
you the bill directly; it does not shrink it automatically. Our
[guide to token costs](cut-ai-coding-api-costs.md) explains why a small diff can consume hundreds of
thousands of input tokens, and what lowers it.

**It is not a security model.** Choosing your own provider says nothing about what commands the
agent may run on your PC. Ru's approvals and permission modes are a separate control, and they are
not an operating-system sandbox. Read [Permissions and approvals](../guide/permissions.md) and
[why we removed our sandbox](why-we-removed-our-sandbox.md).

**It is more setup than signing into one subscription.** You create keys, keep them safe and watch
usage at each provider. If you use several providers, that is several dashboards. Ru's optional
fallback chain is user-configured for that reason; it is not an automatic shopping service.

**A local model is not a like-for-like substitute.** It removes the token bill, but it needs enough
GPU memory for a long context, and smaller models vary in how well they follow multi-step coding
tasks. Check the [VRAM math](will-this-model-fit-on-my-gpu.md) and set expectations accordingly.

## How to judge a BYOK coding agent

Ask these questions before putting a key into any tool:

1. **Where is the key stored?** An OS credential store with clear documentation is easier to reason
   about than a plain-text settings file in a synced folder.
2. **Who receives the key?** You want the provider you chose, not the app vendor's proxy, unless the
   vendor explains that role and you accept it.
3. **Can you use the provider and endpoint you actually want?** Check hosted providers, custom
   OpenAI-compatible base URLs and local models, not only a short list of launch partners.
4. **Can you revoke access easily?** You should be able to delete or rotate the key at the provider,
   and remove it from the app.
5. **What happens when quota runs out?** A named error and a visible, user-configured fallback are
   clearer than an unexplained switch to a model you did not choose.
6. **Can you inspect the client?** Ru's source is public under the MIT licence. It is still Preview
   software with unsigned installers, so read the permissions model and test on a small project.

## Trying it with Ru

Ru is a native Windows coding agent: a WinUI 3 desktop app and a terminal UI, with your choice of
provider and key. There is no Ru account. Bring an existing key, sign in to OpenRouter for a key, or
run a local model.

- [How to choose a coding agent for Windows](coding-agent-for-windows.md), the wider buying checklist
- [Install Ru on Windows](../guide/install.md)
- [Download Ru Agent for Windows](https://github.com/OniAntou/Ru-Agent/releases)
- [How we test a coding agent's UI without calling a model](testing-an-agent-without-a-model.md), if you want to see how the client is exercised without spending tokens
