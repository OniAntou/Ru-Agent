---
status: accepted
date: 2026-12-16
---

# An ACP server on stdio

## Status

Accepted by the owner on 2026-12-15 ("Làm 1,2,3"), after a comparison with DeepSeek
Harness (DSH) v0.3.0-rc.2, whose `dsh acp` lets an editor that speaks the Agent Client
Protocol drive it as an agent.

## Context

`ru agent rpc` (see [the RPC bridge](../operations/rpc.md)) is Ru's own JSON-RPC surface:
complete, but every client has to be written for it. The Agent Client Protocol (ACP, v1) is
a published JSON-RPC protocol that several editors and automation tools already speak. An
ACP agent answers `initialize`, creates sessions, takes prompts, streams `session/update`
notifications, and asks the client `session/request_permission` before a gated action.
ACP also lets a client lend the agent its own file system, terminal and MCP servers, and
send images, audio and embedded resources.

Ru's non-negotiables bound what an ACP server may take from the client: one execution
authority, no silent substitution, explicit scoped approvals, and no authority from content.

## Decision

1. **`ru agent acp` is a thin translator, beside `ru agent rpc`.** It speaks ACP v1 as NDJSON
   on stdin/stdout and drives the same loopback Public Host through the same descriptor,
   bearer and HTTP/SSE clients as every other CLI command. It adds no HTTP route, no
   transport beyond stdio, and no tool semantics: every tool still runs in the Broker.
   stdout carries protocol frames only; the run starter's notices go to stderr.
2. **Preset and trust come from the spawn, never from the client.** `--preset
   plan|standard|full_access` (default `standard`), `--trust-workspace` and
   `--confirm-full-access` are read once at start; `full_access` without the confirm flag is
   refused before the server starts. The client chooses each session's `cwd`: with
   `--trust-workspace` the server trusts whatever folder that is on first use, exactly as
   `ru agent run --trust-workspace` does; without it an untrusted folder refuses the prompt
   with `workspace_trust_required`. Nothing in a session or prompt can change the preset or
   approve a tool call.
3. **Only what is wired is advertised.** `initialize` answers protocol version 1, no
   authentication methods, `loadSession: false`, text-only prompts and no MCP transports.
   The methods are `initialize`, `authenticate` (a no-op), `session/new`, `session/prompt`
   and `session/cancel`; the server sends `session/update` and
   `session/request_permission`. Anything else is `method_not_found`.
4. **What Ru does not accept is refused by name, never dropped.**
   - `session/new` with a relative or missing `cwd` is `invalid_cwd`; with any `mcpServers`
     it is `mcp_servers_unsupported` — Ru uses the user's own MCP configuration.
   - A prompt block other than `text` or `resource_link` is `prompt_content_unsupported`;
     an empty prompt is `prompt_empty`. A resource link becomes the text
     `[resource_link name=… uri=…]` for the model to open with its own tools.
   - A second prompt while one is in progress in the session is `prompt_in_progress`; it is
     never turned into steering.
5. **A prompt is one run in the session's Ru session.** The server starts the run, follows
   its events, and answers `session/prompt` when the run ends:
   - each committed reply (`model.step_completed` with assistant text) is an
     `agent_message_chunk`; a suppressed reply (`*_advised`) is never shown;
   - what the model says beside a tool call (its narration row) is also an
     `agent_message_chunk`, once per step. It travels on the transient stream, so a client
     that falls far behind can miss it; the final reply is durable;
   - each tool activity row is a `tool_call` when first seen and a `tool_call_update` when
     its state changes (`in_progress`, `pending`, `completed`, `failed`), with a generic
     kind (`read`, `search`, `edit`, `execute`, `fetch`, `other`) and a short title;
     thinking, narration and notes are not tool calls;
   - `completed` ends with `end_turn`; a run cancelled after `session/cancel` ends with
     `cancelled`; a failed, cancelled or interrupted run otherwise answers a JSON-RPC error
     whose `data.code` is the run's terminal code. A model fallback (ADR 0066) is not
     followed: a fallback is a new run a client asks for (`fallback_of_run_id`), so the
     prompt reports the failure with its code and the client may send a new prompt.
6. **A permission question is one-shot.** An `approval.requested` event becomes
   `session/request_permission` with exactly two options, `allow-once` and `reject-once`.
   Only a selected `allow-once` approves (`allow_once`); a rejection, an unknown option, a
   cancelled outcome or an error response denies. No ACP answer is ever remembered as a
   grant. The question carries the reason in plain words. The safe event names no tool
   call, so the question is tied to the tool row that waits when exactly one does (its id
   and title, the command or file); otherwise it stands on its own under the approval id.
7. **States that need a person end the prompt.** ACP has no way to carry Ru's `ask_user`
   question or a reconciliation review, so `input.requested` cancels the run and answers
   `input_unsupported`, and `reconciliation.required` cancels it and answers
   `reconciliation_required`, instead of waiting forever.
8. **A prompt never leaves its run working.** A prompt answered with an error while its run
   has not ended (a failed read, an approval the Host refused, an event stream that ends
   four times in a row without bringing anything) cancels the run first. A stream that
   drops is resumed from the last handled event, so an event in flight is handled again.
9. **Cancellation and shutdown settle every prompt.** `session/cancel` cancels the run and
   releases an open permission question as denied without approving anything. When stdin
   closes, every running prompt's run is cancelled, open questions are released, and each
   prompt is answered before the server exits.

## Consequences

- An ACP client drives Ru without a Ru-specific integration, under the preset and trust the
  user chose when spawning it, with every tool still in the Broker.
- ACP clients get less than RPC clients: no session load or history, no images, no steering,
  no `ask_user` answers, no subagent or policy surface, and tool rows carry no diff or
  output content. `ru agent rpc` remains the complete surface.
- A client that relies on its own MCP servers or file system must be configured to use Ru's
  instead; the refusal names why.
- Tested with a scripted ACP client against a fake host, and live against a Host running the
  scripted model (`RU_SCRIPTED_MODEL`), including a real approval. It has not been tested
  with a third-party editor.
