# The stdio RPC bridge (`ru agent rpc`)

`ru agent rpc` exposes a Ru run to an external process — an editor extension, a script,
a program in any language — as a JSON-RPC 2.0 conversation over stdin/stdout. It is a
thin client on top of the existing CLI: it resolves the same loopback host through
`runtime_descriptor.json` and the same bearer token, reuses the same HTTP/SSE clients,
adds no HTTP route, and opens no transport beyond stdio. It runs as the current Windows
user inside the local same-user trust boundary: anyone who can spawn the CLI can drive
the host, exactly as `ru agent run` can.

Run it with no further arguments — `ru agent rpc`. The bridge owns stdin/stdout for its
whole life, so it cannot be re-invoked between the phases of a run. The TypeScript SDK
at [`sdk/ru-agent`](../../sdk/ru-agent/README.md) wraps the spawn and exposes typed
host-status, session, run, subagent and policy handles.

## Framing

- **NDJSON**: one complete JSON object per line, UTF-8, LF-terminated. A trailing
  `\r` from Windows text mode is stripped.
- **stdout carries JSON-RPC only**; diagnostics are written to stderr. Nothing else
  may write to stdout while the bridge runs.
- Inbound request lines are capped at **1 MiB of UTF-8 bytes**, measured after CR/LF
  stripping. An oversized line is answered with a `request_too_large` error (`-32600`)
  and skipped (drained through its newline) instead of guessing at content it cannot
  read.
- `run.output` enforces the same 1 MiB UTF-8 byte cap on the base64 `data` it returns,
  so a payload that would not fit fails with `output_frame_exceeds_limit` (`-32000`)
  instead of emitting a frame the client would reject; fetch those bytes with the CLI
  `agent output` command. Every other outbound frame is bounded by its method-level
  parameter and result caps.
- The TypeScript SDK caps each complete or partial frame at **1 MiB + 64 KiB of
  UTF-8 bytes**, excluding a trailing CR/LF, before parsing. Oversized frames or
  invalid JSON-RPC envelopes (including null roots or non-object notification
  params) fail all pending requests and event subscriptions and terminate the
  child. Later frames in the same read chunk are ignored after failure.
- Each SDK event iterator shares a **4,096-notification / 8 MiB serialized UTF-8**
  buffer between events arriving before attach acknowledgement and events
  waiting for the consumer. Overflow discards that iterator's backlog and throws
  `BridgeTransportError` with `lastDeliveredSequence`. Cleanup targets its exact
  subscription when peers exist; a pending attach acknowledgement defers that
  cleanup until its ID arrives, without delaying the overflow error.
  A malformed attach result fails the iterator. With peers and no usable
  subscription ID, cleanup cannot target the unknown subscription safely, so
  the SDK closes the bridge transport and fails its other iterators too. Host
  runs continue; this does not send `run.cancel`.
  Attach again using that value as `afterSequence` to replay durable events;
  transient events cannot be replayed. Detach does not cancel the Host run.
- A line that is not valid JSON is answered with `parse_error` (`-32700`) and skipped.
- Requests without an `id` are notifications and get no response.
- `$/cancelRequest` is accepted and ignored: v1 requests are short-lived, so there is no
  in-flight request to cancel.

Exit codes:

| Exit | Meaning |
| ---: | --- |
| `0` | stdin reached EOF; queued messages, including `bridge.shutdown`, were written. |
| `3` | The bounded outbound queue filled up. The bridge fails closed instead of dropping a durable event. |
| `130` | The bridge was cancelled. |

EOF on stdin shuts the bridge down cleanly; it **does not kill the run on the host**. A
run is durable, so a client that reconnects can attach again with `afterSequence` and
replay the durable events it missed.

## Handshake

The first request must be `initialize`:

```json
{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":1,"clientInfo":{"name":"my-editor","version":"1.0"}}}
```

```json
{"jsonrpc":"2.0","id":1,"result":{"protocolVersion":1,"bridge":{"version":"1.0.0.0"},"methods":["initialize","host.status","session.create","session.list","session.rewind","session.get","session.delete","model.list","model.select","reasoning.get","reasoning.set","settings.get","settings.fallback.set","settings.compaction.set","settings.webSearch.set","advisor.set","image.paste","image.check","provider.list","provider.select","provider.remove","provider.signIn.start","provider.signIn.status","provider.signIn.cancel","run.start","run.attach","run.detach","run.trust","run.approve","run.cancel","run.status","run.command","run.output","run.usage","run.steer","subagent.list","subagent.get","policy.list","policy.import","policy.remove"],"notifications":["run.event","run.transient","run.detached","bridge.shutdown"]}}
```

- `protocolVersion` must be `1`. Any other value is rejected with `-32000` and
  `data.ruCode: "unsupported_protocol"`.
- `clientInfo` is accepted and ignored by v1.
- Any method other than `initialize` before the handshake is rejected with
  `not_initialized` (`-32001`), including its own retry path.
- Calling `initialize` a second time in the same process is rejected with
  `already_initialized` (`-32002`).
- `methods` and `notifications` are the exact v1 surface. Clients use them to detect
  protocol drift early instead of discovering it on the first failing call.

## Methods v1

`runId` is always `run_` followed by 32 lowercase hex characters. String parameters are
bounded; the bridge rejects anything over the limit as `invalid_params` rather than
truncating it.

| Method | Params (main) | Result | Host call |
| --- | --- | --- | --- |
| `initialize` | `protocolVersion` | handshake payload above | internal |
| `host.status` | — | `{ "ready": true, "base_url": "http://127.0.0.1:..." }` | `GET /settings` |
| `session.create` | — | `{ "session_id": "..." }` | `POST /sessions/new` |
| `session.list` | — | session list (passthrough) | `GET /sessions` |
| `session.rewind` | `sessionId`, `index`, `restoreFiles`? (also restores the files the rewound turns changed; ADR 0059) | rewind payload (passthrough), with a `files` report when `restoreFiles` is set | `POST /sessions/{sessionId}/rewind` |
| `session.get` | `sessionId` | `{ "session_id", "title", "messages": [{ "role": "user" \| "assistant", "text" }], "hidden", "shortened" }`: the last 20 messages, each cut to 6,000 characters; other roles are counted in `hidden`. `turns` (when the run record reads) holds the newest 12 turns as ordered items: `user`, `text` and `note` with `text`, `activity` with the live `agent.activity` wire object, and `end` with `status`, `error_code`, `started_at`, `ended_at`; oldest turns drop first to stay inside the frame. `context` (when one of the last three runs recorded usage) is `{ "used", "max" }`: the prompt tokens of the newest usage report and that run's context window. A read: the route's name is historical | `POST /sessions/{sessionId}/activate`, `GET /sessions/{sessionId}/messages`, `GET /agent/v1/runs/{runId}`, `GET /agent/v1/runs/{runId}/activities` |
| `session.delete` | `sessionId` | `{ "status": "ok" }`, with `artifacts_pending: true` when the session went but its artifacts need another delete; a Host refusal comes back as an error with its message | `DELETE /sessions/{sessionId}` |
| `model.list` | — | `{ "backend", "model", "groups": [{ "backend", "wire_choice", "display", "current", "error", "models": [{ "id", "supported" }] }] }`: the active provider, then every connected one (at most 8), as `/model` shows them; a catalog that failed keeps its group with `error` | `GET /settings`, `GET /models?backend=…` per provider |
| `model.select` | `wireChoice`, `model` | `{ "wire_choice", "model" }`; applies to the next run | `POST /settings` (`backend_choice`, `selected_model`) |
| `reasoning.get` | — | `{ "identity", "model", "effort", "state", "options" }` for the selected model | `GET /settings`, `GET /models` |
| `provider.list` | none | `{ "current", "catalog_unavailable", "items": [{ "choice", "label", "section" (`signed_in` for a saved key or sign-in, `oauth` for a browser sign-in, `providers`; listed in that order), "current", "has_key", "sign_in_only", "key_optional", "can_sign_in" }] }`, the providers `/provider` offers | `GET /settings`, the key-state and models.dev routes `/provider` reads |
| `provider.select` | `choice`, optional `key` (at most 4096 characters) | `{ "choice", "display_name", "key_unchecked" }`. A key is checked and stored first; a refused one leaves the key and provider unchanged. Every failure after a key arrives answers with a fixed code (`provider_key_rejected`, `provider_key_unverified`, `provider_key_malformed`, `provider_key_too_long`, `provider_key_required`, `sign_in_required`, `provider_setup_failed`) and fixed text: never the Host's message, which can quote the key | `POST /settings/provider/key`, then `POST /settings` (exactly `backend`) |
| `provider.remove` | `choice` | `{ "choice", "display_name", "has_key", "can_sign_in", "section" }`, the row's flags without its key | `POST /settings/provider/remove` |
| `provider.signIn.start` | `choice` (`chatgpt` or `models.dev:openrouter`) | `{ "choice", "url" }` once the bridge has opened the provider's page (its host is checked first); the flow runs on in the background so other requests are served. Starting again cancels a flow in progress | `POST /settings/provider/sign-in` |
| `provider.signIn.status` | none | `{ "state": "pending" }`, then once `{ "state", "code", "message" }` (`signed_in`, `failed`, `canceled`, …) | `GET /settings/provider/sign-in/{flowId}` |
| `provider.signIn.cancel` | none | `{ "state": "canceled" }`; the bridge also cancels a flow in progress when it shuts down | `POST /settings/provider/sign-in/{flowId}/cancel` |
| `reasoning.set` | `effort`, `model`, `identity` (echo `reasoning.get`; the Host rejects a stale one; `default` is always accepted) | `{ "effort", "model" }` | `POST /settings` (exactly `reasoning_effort`, `reasoning_model`, `reasoning_identity`) |
| `settings.get` | `sessionId`? | `{ "fallback": [{ "backend", "model", "reasoning_effort"? }], "compaction": { "run", "subagent" } (null is automatic), "web_search": { "provider" (null: the free engines), "keys" (providers with a stored key; names only, never a key), "providers" } }`, plus `advisor` (`{ "backend", "model" }` or null) when `sessionId` is given | `GET /settings`, `GET /agent/v1/sessions/{sessionId}/advisor` |
| `settings.fallback.set` | `chain`: at most 2 `{ backend, model, reasoning_effort? }`; empty clears it. Send each entry's effort as read, so changing one keeps the other's | `{ "fallback" }` | `POST /settings` (exactly `model_fallback_chain`) |
| `settings.compaction.set` | `agent` (`run` or `subagent`), `tokens` (null: automatic; the Host checks the range) | `{ "agent", "tokens" }` | `POST /settings` (exactly `compaction_trigger_tokens` or `subagent_compaction_trigger_tokens`) |
| `settings.webSearch.set` | `provider` (`brave`, `tavily`, `exa` or null), `key`? (at most 4096 characters, only with a provider; none keeps the stored key) | `{ "provider" }`. A failure answers with a fixed code and text (`web_search_key_required`, `provider_key_malformed`, `web_search_save_failed`, `invalid_search_provider`, `web_search_key_needs_provider`): never the Host's message | `POST /settings` (exactly `web_search_provider` and `web_search_api_key`) |
| `advisor.set` | `sessionId`, `backend` and `model` together, both null to turn it off (ADR 0047: a session's own, applies to its next run) | `{ "advisor": { "backend", "model" } \| null }` | `PUT /agent/v1/sessions/{sessionId}/advisor` |
| `image.paste` | none: saves the Windows clipboard's image (a copied image file, or a screenshot written to a temp `ru-img-*.png`) | `{ "path", "name", "width", "height", "bytes" }`; no image is `clipboard_has_no_image` | none (bridge-local) |
| `image.check` | `path`, `workspace`? (a relative path resolves against it) | `{ "path", "name", "width", "height", "bytes" }`, or the loader's code when the file is not a readable image | none (bridge-local) |
| `run.start` | `workspace`, `prompt`, `preset`?, `sessionId`?, `trustWorkspace`?, `confirmFullAccess`?, `images`? (up to 10 image file paths; `prompt` may then be empty); `prompt` is bounded to 1,000,000 characters and 1 MiB of UTF-8 text (`AgentRunLimits.MaxPromptChars` / `MaxPromptBytes`; one RPC frame is 1 MiB, so over RPC the frame bound applies first) | `{ "run_id", "session_id", "status", "workspace_id" }` | `POST /agent/v1/runs` |
| `run.attach` | `runId`, `afterSequence`?, `includeTransient`? | `{ "subscription_id", "run_id", "include_transient" }` | `GET /agent/v1/runs/{runId}/events` (SSE) |
| `run.detach` | `subscriptionId` (or `runId` for cleanup) | `{ "detached": "<subscriptionId>" }` or `{ "detached": <count>, "run_id": "<runId>" }` | internal |
| `run.trust` | `runId`, `approve`? | `{ "run_id", "status" }` | `POST /agent/v1/runs/{runId}/trust` |
| `run.approve` | `runId`, `approvalId`, `decision` | approval payload (passthrough) | `POST /agent/v1/runs/{runId}/approvals/{approvalId}` |
| `run.cancel` | `runId` | `{ "cancelled": "<runId>" }` | `POST /agent/v1/runs/{runId}/cancel` |
| `run.status` | `runId` | run record (passthrough) | `GET /agent/v1/runs/{runId}` |
| `run.command` | `runId`, `command` | command payload (passthrough) | `POST /agent/v1/runs/{runId}/commands` |
| `run.output` | `runId`, `payloadId` | `{ "encoding": "base64", "data", "byte_length" }` | `GET /agent/v1/runs/{runId}/payloads/{payloadId}` |
| `run.usage` | `runId`, `payloadId` (a `model.usage_recorded` event's `payload_ref`) | `{ "model", "output_tokens", "generation_ms", "cost_usd" }`; `cost_usd` is null when the model or a billed part has no published rate | `GET /agent/v1/runs/{runId}/payloads/{payloadId}`, `GET /agent/v1/runs/{runId}`, `GET /models?backend=` |
| `run.steer` | `runId`, `text` (1-1,000,000 chars and at most 1 MiB UTF-8; may be empty with `images`), `steerId`?, `images`? (up to 10 image file paths) | `{ "runId", "steerId", "state": "pending" \| "delivered" \| "returned", "deliveredPayloadId" }` | `POST /agent/v1/runs/{runId}/steers` (ADR 0056) |
| `subagent.list` | `runId` (root) | root-owned snapshot and usage | `GET /agent/v1/runs/{runId}/subagents` |
| `subagent.get` | `runId`, `agentId`, `resultVersion`?, `offset`?, `limit`? | child detail and optional UTF-8 result page | `GET .../subagents/{agentId}` |
| `policy.list` | `scope`? | array of policy rules | `GET /agent/v1/policies` |
| `policy.import` | `file`, `confirm` | `{ "imported": [ ... ] }` | `POST /agent/v1/policies` (one request per rule) |
| `policy.remove` | `ruleId`, `confirm` | `{ "removed": "<ruleId>" }` | `DELETE /agent/v1/policies/{ruleId}` |

Details that are easy to get wrong:

- `run.start` — `preset` defaults to `standard` and accepts `plan`, `standard` or
  `full_access`. `full_access` requires `confirmFullAccess: true`; without it the call
  fails with `full_access_confirmation_required`. `trustWorkspace` defaults to `false`.
  The returned `status` is the host's state at creation time —
  `waiting_workspace_trust` on a workspace that is not trusted yet, `waiting_history`
  when it already is; granting trust only moves the run forward afterwards, so the
  example below still reports the creation state.
- `run.attach` — `afterSequence` defaults to `0` and must be a non-negative integer;
  `includeTransient` defaults to `false`. Each call returns a fresh
  `subscription_id`; `run.detach` takes that id, not the run id. A client whose attach
  response never arrived may call `run.detach` with `runId` instead: every
  subscription for that run is cancelled and the answer reports how many
  (`detached: 0` is a valid no-op, not an error).
- `run.trust` — `approve` defaults to `false`, which sends `deny`.
- `run.approve` — `decision` is one of `allow_once`, `allow_session_directory`,
  `allow_always`, `deny`. `allow_once` is single-use for the exact call (an
  external-directory ask included); `allow_session_directory` (external folders
  only) grants the target's folder for the session; `allow_always` authorizes
  once and saves the bounded durable pattern.
- `run.command` — `command` text is bounded to 8192 characters.
- `images` on `run.start` and `run.steer` — file paths, never bytes, since one frame is
  1 MiB. The bridge reads each file when the request is sent, checks its type from its
  content, shrinks it to the Host's image bounds and sends data URLs; a path that does not
  load fails the request before anything reaches the Host. Whether the model can view
  images is the Host's to decide: a run on a text-only model still starts, and the model is
  told it cannot see them. A clipboard screenshot from `image.paste` is deleted once a run
  or steer carrying it is sent, and at bridge shutdown.
- `run.steer` — `text` is 1 to 1,000,000 characters and at most 1 MiB of UTF-8 text (the run
  prompt bounds; one RPC frame is 1 MiB); `steerId` is optional (`steer_` and 32
  lowercase hex) and makes a retry safe. An absent or JSON `null` `steerId` is generated; a
  present value that is not a string is `invalid_params` rather than silently replaced, so a
  malformed retry cannot append the message twice. A run that is not working fails with
  `run_not_steerable`; send the text as a new run instead. A retried send is answered from
  the stored row with its state: `pending`, `delivered` or `returned`.
- `policy.import` and `policy.remove` require `confirm: true`; without it the call is
  rejected as `invalid_params`.

`run.start`:

```json
{"jsonrpc":"2.0","id":3,"method":"run.start","params":{"workspace":"C:\\work\\repo","prompt":"fix the failing test","preset":"standard","sessionId":"7b1e4f5a9c2d4e6f8a0b1c2d3e4f5061","trustWorkspace":true}}
```

```json
{"jsonrpc":"2.0","id":3,"result":{"run_id":"run_0123456789abcdef0123456789abcdef","session_id":"7b1e4f5a9c2d4e6f8a0b1c2d3e4f5061","status":"waiting_workspace_trust","workspace_id":"a1b2c3d4e5f60718293a4b5c6d7e8f90"}}
```

`run.attach`, then the first durable event arrives as an unsolicited notification:

```json
{"jsonrpc":"2.0","id":4,"method":"run.attach","params":{"runId":"run_0123456789abcdef0123456789abcdef","afterSequence":0}}
```

```json
{"jsonrpc":"2.0","id":4,"result":{"subscription_id":"sub_1","run_id":"run_0123456789abcdef0123456789abcdef","include_transient":false}}
```

```json
{"jsonrpc":"2.0","method":"run.event","params":{"subscription_id":"sub_1","protocol_version":1,"event_id":"4d5e6f708192a3b4c5d6e7f8091a2b3c","run_id":"run_0123456789abcdef0123456789abcdef","session_id":"7b1e4f5a9c2d4e6f8a0b1c2d3e4f5061","sequence":1,"event_type":"run.state_changed","occurred_at":"2026-09-30T00:00:00Z","status":"running","safe_summary":"Run is running.","payload_ref":null,"approval_id":null,"model_step_id":null,"input_tokens":null,"output_tokens":null,"total_tokens":null,"cache_read_input_tokens":null,"cache_write_input_tokens":null}}
```

## Notifications

- **`run.event`** — one durable event per run, replayed from `afterSequence`. Params:
  `subscription_id`, `protocol_version`, `event_id`, `run_id`, `session_id`, `sequence`,
  `event_type`, `occurred_at`, `status`, `safe_summary`, `payload_ref`, `approval_id`,
  `model_step_id`, `input_tokens`, `output_tokens`, `total_tokens`,
  `cache_read_input_tokens`, `cache_write_input_tokens`. `approval_id` is set on
  `approval.requested` and is the id `run.approve` takes; `model_step_id` names the
  model step an event belongs to, the same id its `assistant.delta` frames carry.
  Both are `null` when the event has none.
  Token counts are run totals so far; `null` means no step reported that count. Cache
  counts follow the run's protocol: `chat_completions` and `openai_responses` include
  them in `input_tokens`, `anthropic_messages` reports them as separate buckets. The envelope is safe by construction: it carries a
  summary and a payload reference, never raw model or tool text. The bridge never
  follows `payload_ref` on its own — a client that wants the bytes calls `run.output`.
- **`run.transient`** — live frames delivered **only** when the subscription was
  created with `includeTransient: true`. The SSE wire tags every one of them
  `event: transient`, so `event_type` is always `"transient"`; the actual kind
  (`assistant.delta`, `tool.output.delta`, `agent.activity`, `agent.summary`,
  `agent.usage_estimate`, `agent.reasoning_preview`) rides
  inside `data` as a `{"kind":"...","data":"..."}` JSON string. Params:
  `subscription_id`, `transient_sequence`, `event_type`, `data`. Transient frames are
  never replayed and never buffered, so a reconnect starts without them.
  `agent.reasoning_preview` carries one absolute line of a running thinking row
  (`{activity_id, model_step_id, text}`) or a reset that clears it
  (`{activity_id, reset:true}`; the `text` field may be absent or null on a reset); it is
  display text, never the model's reasoning, and a reconnect simply leaves the row without
  its live line.
  `transient.frames_dropped` is **not** one of these — it is a durable event and
  arrives as `run.event`.
- **`run.detached`** — the subscription pump ended before the run reached a terminal
  state. Params: `subscription_id`, `reason` (`stream_interrupted` when transport reads
  failed past the retry budget or the SSE client failed, `subscription_ended` when the
  stream ended cleanly and the run was not confirmed terminal or a durable frame
  could not be read, `event_filtered` when the privacy guard rejected a durable
  frame — the frame cannot be delivered, and skipping it silently could suppress the
  terminal event a consumer waits on). A client that called
  `run.detach`, or a bridge that is shutting down, cancels the pump instead and gets no
  notification. A full outbound queue skips it too: that path already fails closed with
  `bridge.shutdown`. The reason set is bounded so clients can branch on it.
- **`bridge.shutdown`** — written best-effort immediately before the process exits.
  Params: `reason` (`stdin_closed`, `backpressure`, or `cancelled`), matching the exit
  code.

## Errors

Standard JSON-RPC codes:

| Code | Meaning |
| ---: | --- |
| `-32700` | Parse error. |
| `-32600` | Invalid request, including `request_too_large`. |
| `-32601` | Unknown method. |
| `-32602` | Invalid or missing params. |
| `-32603` | Internal bridge failure. |

Bridge-level codes: `-32001` `not_initialized`, `-32002` `already_initialized`.

Application errors use `-32000` with `data.ruCode` carrying the host's error catalog
code and, when the failure came from an HTTP response, `data.httpStatus`. The
`message` mirrors the host's bounded error body rather than a reworded summary:

```json
{"jsonrpc":"2.0","id":9,"error":{"code":-32000,"message":"{\"error_code\":\"approval_stale\",\"message\":\"Approval is missing, expired, or already used.\"}","data":{"ruCode":"approval_stale","httpStatus":409}}}
```

Codes such as `approval_stale`, `workspace_trust_required`, `trust_failed`,
`run_not_steerable`, `full_access_confirmation_required`,
`invalid_payload_encoding` and `unsupported_payload_encoding` all arrive this way. The
bridge does not retry, rewrite or fall back on host failures; the mapped code is the
original one.

`-32602` can also carry `data.ruCode` when the rejection has a named cause: `run.start`
rejects an unknown preset with `-32602` plus `data.ruCode: "invalid_preset"`, and
`policy.import` maps file failures the same way (`file_error` and the policy codec's
own codes).

## Security notes

- **The bearer token never crosses the bridge.** No method returns it; `host.status`
  exposes only the loopback `base_url`.
- **`run.output` is an explicit action.** Payload bytes are fetched only when the client
  asks for a specific `payloadId` it already saw in `payload_ref`, and are returned as
  base64. Nothing is fetched in the background.
- **Transient text is opt-in.** Model deltas and tool output stay off the wire unless the
  client attaches with `includeTransient: true` — the same deliberate default as the
  `--json` trace renderer, which never carries raw text.
- **Fail closed.** Oversized frames are rejected, the outbound queue is bounded, and a
  queue overflow exits instead of dropping a durable event silently.

## TypeScript SDK

```ts
import { RuAgent } from "@ru/agent-sdk";

const ru = await RuAgent.start();
const run = await ru.runs.start({ workspace: "C:\\work\\repo", prompt: "fix the failing test" });

for await (const event of run.events()) {
  console.log(event.sequence, event.event_type);
}

await ru.close();
```

The SDK spawns the bridge, manages request ids and cancellation, and surfaces
`data.ruCode` as a typed error field. It exposes host status, sessions, runs
(including trust, commands and output), subagent observation and
policy rules; `policies.import` and `policies.remove` require an explicit
confirmation. `RuAgent.start()` checks the `methods` handshake list against what
the wrapper can call and rejects with `bridge_method_missing` on drift. `run.events()` ends on a terminal event and
throws a bounded `BridgeTransportError` if the subscription ends first
(`run.detached`) or the bridge shuts down/exits, instead of waiting forever. See
[`sdk/ru-agent/README.md`](../../sdk/ru-agent/README.md) for the full API.

Subagent methods are read-only. Only the parent model's orchestration tools send,
cancel or apply. Generic child run mutations (including approval) are refused.
Pages use returned UTF-8 byte offsets and immutable result versions. Root
`run.transient` frames may contain `subagent.changed` hints; fetch snapshots after
attach/reconnect because hints are not durable. See [Subagents](subagents.md) for bounds and recovery.
