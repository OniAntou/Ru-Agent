---
status: accepted
date: 2026-12-09
---

# Showing a provider's quota

## Context

Subscription and free-tier providers stop answering when a window is used up, and
the user could only see how close that was on the provider's website. Two providers
document a read of it with the same API key Ru already holds: OpenCode Go
(`/inference/go/v1/usage`) and OpenRouter (`/api/v1/key`).

## Decision

- **Display only.** `GET /models-quota` returns meters (label, share used, wording,
  reset time). It never selects, blocks or switches a model (no silent substitution).
- **Fixed addresses, Host-only key.** One HTTPS endpoint per provider, written in the
  Host. Nothing comes from the client or the Models.dev catalog, redirects are not
  followed, time and bytes are bounded, and a provider without a stored key is not
  asked. The response carries only Ru's meter fields, never the provider's.
- **Quiet when unreadable.** A refused key, no subscription, an unexpected shape or
  no network leaves that provider out. It is not an error and does not affect runs.
- **Its own card.** The desktop app draws it under the floating session card, for the
  provider in use only, and shows and hides with that card. It is the only place the
  figures appear: not in Models & Providers and not in the context window flyout.
- **Read on change.** The app asks when the card appears and when the session, the
  provider or a run's start or end changes. Nothing polls; a timer only redraws the
  time left from what was already read.

## Consequences

Other providers show nothing until they document such a read; unofficial endpoints
are not used. The terminal client does not show quotas.
