---
status: accepted
date: 2026-12-09
---

# Showing a provider's quota

## Context

Subscription, free-tier and prepaid providers stop answering when a window or a
balance is used up, and the user could only see how close that was on the provider's
website. Several providers document a read of it with the same API key Ru already
holds.

## Decision

- **Display only.** `GET /models-quota?backend=…` returns meters (label, share used,
  wording, reset time). It never selects, blocks or switches a model (no silent
  substitution).
- **Documented reads only.** OpenCode Go, OpenRouter, DeepSeek, Moonshot AI (global
  and China), SiliconFlow (global), NanoGPT, Novita AI and Venice. No unofficial
  endpoint, and nothing that needs an admin or management key or a web session.
- **Fixed addresses, Host-only key.** The Host holds each address. The client names a
  provider and nothing else, so only the provider in use is asked, and only when its
  key is stored. Nothing comes from the Models.dev catalog, redirects are not
  followed, and time and bytes are bounded. The response carries only Ru's meter
  fields, never the provider's.
- **No invented figures.** A prepaid balance has no size, so it has no percentage; its
  bar appears only once it is spent. A currency is shown only when the provider
  documents it.
- **Quiet when unreadable.** A refused key, no subscription, an unexpected shape or
  no network leaves the card hidden. It is not an error and does not affect runs.
- **Its own card.** The desktop app draws it under the floating session card, for the
  provider in use only, and shows and hides with that card. It is the only place the
  figures appear: not in Models & Providers and not in the context window flyout.
- **Read on change, and once a minute while working.** The app asks when the card
  appears and when the session, the provider or a run's start or end changes. While a
  run is working it asks again every 60 seconds; an idle run, or one waiting on the
  user, is not polled. A read that returns nothing keeps the provider's last figures.

## Consequences

Other providers show nothing until they document such a read. The terminal client
does not show quotas.
