---
status: accepted
date: 2026-12-10
---

# User-configured model fallback

## Context

Ru connects many providers at once, and a turn that hits a quota, a payment limit or a
lasting rate limit simply ended. The user then had to pick another model and send the
same request again. Before this ADR, AGENTS.md forbade falling back to another
identity: a silent switch would hide which model answered. This ADR changes that rule.

## Decision

- **Off unless the user sets it.** The global setting `model_fallback_chain` is an
  ordered list of up to four `{backend, model, reasoning_effort?}` entries, empty by default. Empty means a
  run never falls back. At most five models answer one request: the selected model
  and four fallbacks. A pair equal to the run's own model is skipped. A backend must
  normalize like any provider choice, and a pair may appear only once.
- **Each fallback names its own effort.** An entry may carry `reasoning_effort`. A
  fallback run pins that level, or the provider's default when the entry names none
  or `default`. It never takes the effort saved for that model in the chat, so what
  a fallback does depends only on its row. The level travels with the chain into
  each pin's marker and `agent_run_model_fallbacks.remaining`; the fallback run reads
  it from its source run's pin. A model that no longer offers the level is skipped
  like one that cannot pin, never moved to another level.
- **Only limits trigger it.** Only these terminal codes are eligible:
  - `provider_quota_exhausted`
  - `provider_payment_required`
  - `provider_rate_limited`, after the runner's bounded retries

  Timeouts, server, transport, protocol and policy failures never trigger a fallback.
- **Each run stays pinned.** A fallback never changes a running run. A root run's pin
  records the chain at pin time (minus its own model) in the `_ru_model_fallback_v1`
  request-option marker, which is stripped before any provider sees the options. A
  fallback run pins its parent's remaining chain, not the current setting, so a chain
  is bounded once it starts.
- **The Host decides; the client asks.** `GET /agent/v1/runs/{id}` reports
  `model_fallback_available`. A client follows it by creating a run with
  `fallback_of_run_id` and no `provider_selection`.
  - **What the Host checks.** The source run must be this session's newest run and
    must have failed with an eligible code. Some candidate left in its chain must still
    resolve to a catalog model; a candidate that does not is skipped without consuming a
    hop or model slot, so a later usable candidate is still reached.
    When the source model read the request's images, a candidate that cannot read
    images is skipped the same way, so the images are never silently dropped.
  - **What the new run gets.** The Host creates a new run with the next model and the
    source run's own prompt and prompt images. It adds a `model_fallback` context note
    for the model, and records `agent_run_model_fallbacks` (`hop` 1–4, `source_code`,
    remaining chain). Schema v54 rebuilds that table for hop 1–4 and a 16 KiB
    `remaining_json` bound.
  - **Refusals.** Each ends with a named code:
    - `model_fallback_ineligible`
    - `model_fallback_unavailable`
    - `model_fallback_exhausted`
    - `model_fallback_exists`
    - `model_fallback_superseded`
    - `model_fallback_workspace_mismatch`
  - **Idempotency.** The idempotency key is derived from the source run, so a second
    attached client replays the same fallback run instead of creating another.
- **Always visible.** Each fallback run is a new run with its own pinned identity. Run
  reads and session run lists carry `model_fallback {of_run_id, hop, source_code,
  reasoning_effort}`, where `reasoning_effort` is the level the chain names for the
  run's model (`default` for the provider's own). The
  desktop app and the TUI draw the repeated request as one "switched to *model* ·
  *provider*" notice instead of a second copy of the user's message. The provider is
  named because a chain may keep the model and change only the provider. A steer the run took later is still
  shown as the user's message.
- **The chat stays on the new model.** After a fallback the client saves the
  answering model as the chat's model, and the run's `model_fallback.reasoning_effort`
  as that model's effort when its catalog offers the level, so later turns run the way
  the fallback run did (decided 2026-12-10). Turns queued under the exhausted model
  move with it. The model picker is never driven by the Host.
- **Configured in the desktop app.** Settings > General > Model fallback sets the chain,
  with a model button and a reasoning effort button on each row. The effort lists the
  levels the model's catalog offers, as the chat does; picking another model resets it
  to Default. A row says why the Host would skip its model, from firm catalog signals
  only: no working key or sign-in, a provider that was removed or does not resolve, a
  model the catalog no longer lists or Ru cannot run, or a level it no longer offers. A
  catalog that timed out or failed otherwise says nothing.
  The TUI follows a chain but adds no slash command. `GET/POST /settings` read and write
  the field.

## Consequences

- A fallback happens only while the desktop app or the interactive TUI has the session
  open; the Host never starts one on its own.
- One-shot `ru agent run`, the RPC dispatcher and `--json` chat never fall back. Their
  run ends with its limit code as before.
- Anthropic reports an empty balance as HTTP 400 "credit balance is too low". The
  adapters name that body, and the same text relayed by a gateway, as
  `provider_payment_required`, so it falls back like a 402. Any other 400 stays
  `http_error` and does not fall back.
- Subagents and the advisor never fall back; only the session's root run does.
- The rule against silent substitution still holds. Within a run nothing is
  substituted, and a switch between runs happens only through the user's chain, as a
  new run the transcript names.
