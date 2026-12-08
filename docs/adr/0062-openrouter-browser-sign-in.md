---
status: accepted
date: 2026-12-08
---

# OpenRouter sign-in through the browser

## Context

A new user without an API key cannot run anything. OpenRouter offers models that
cost nothing (ids ending in `:free`) and an OAuth PKCE flow that hands an app a
user-owned API key, with `http://localhost` callbacks on any port
(<https://openrouter.ai/docs/guides/overview/auth/oauth>). The free tier is
limited per account (20 requests a minute and 50 a day at the time of writing,
more after buying credits), and failed requests count.

## Decision

- **Same provider.** The sign-in only obtains a key for `models.dev:openrouter`.
  It is saved like a pasted key; nothing about runs, pins or sign-out changes.
- **Host owns the flow**, on the existing `/settings/provider/sign-in` routes. The
  callback path is random, so approval and refusal can only come from the page the
  flow opened. Only the code and the exception type are logged.
- **No new command.** The desktop app has a card under Models & Providers while no
  OpenRouter key is saved; afterwards OpenRouter is an ordinary provider row, signed
  out from its editor. In the terminal, Enter on an empty OpenRouter key prompt signs
  in.
- **Choosing stays with the user.** Free models are listed first. Ru never picks
  or switches a model, and a rate limit ends the turn under the existing codes.
- **Tools are required.** A model that OpenRouter lists without `tools` support is
  offered as unsupported.

## Consequences

- A user can start with a browser sign-in and no copied key, but needs an
  OpenRouter account.
- The free tier is small for an agent that calls tools repeatedly.
- Signing out removes the key from this machine only; revoking it happens in the
  user's OpenRouter account.

## Alternatives considered

- **A key shipped with Ru.** It could be extracted and would share one quota.
- **A relay run by the project.** It adds cost and abuse handling, and sends users'
  code through another server.
- **Rotating several free providers.** It would substitute provider or model
  identity, which Ru does not do.
