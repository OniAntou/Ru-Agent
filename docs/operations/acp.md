# The ACP server (`ru agent acp`)

`ru agent acp` lets a client that speaks the [Agent Client Protocol](https://agentclientprotocol.com)
(v1) drive Ru as an agent over stdin/stdout. It is a thin translator beside
[`ru agent rpc`](rpc.md): same loopback Host, same bearer, same HTTP/SSE clients, no new HTTP
route, and every tool still runs in the Broker. The decision record is
[ADR 0072](../adr/0072-an-acp-server-on-stdio.md).

```powershell
ru agent acp --trust-workspace
ru agent acp --preset plan
ru agent acp --preset full_access --confirm-full-access --trust-workspace
```

| Flag | Meaning |
| --- | --- |
| `--preset plan\|standard\|full_access` | The preset of every run the server starts. Default `standard`. |
| `--confirm-full-access` | Required with `full_access`; without it the server does not start. |
| `--trust-workspace` | Trusts each session's `cwd` on first use, whatever folder the client names; without it an untrusted `cwd` refuses the prompt with `workspace_trust_required`. |

The client cannot change the preset or approve a tool call. It does choose each session's
folder, so start the server with `--trust-workspace` only for a client you would let open any
folder.

## Framing

NDJSON: one JSON-RPC 2.0 object per line, UTF-8, at most 1 MiB per inbound line. stdout
carries protocol frames only; diagnostics go to stderr.

## Methods

| Method | Answer |
| --- | --- |
| `initialize` | `protocolVersion: 1`, `agentInfo`, `loadSession: false`, text-only `promptCapabilities`, no MCP transports, no `authMethods`. Must come first. |
| `authenticate` | `{}` (no methods are advertised). |
| `session/new {cwd, mcpServers}` | `{sessionId}`, a new Ru session. `cwd` must be an existing absolute path; `mcpServers` must be empty. |
| `session/prompt {sessionId, prompt}` | Starts one run and answers `{stopReason}` when it ends: `end_turn`, or `cancelled` after `session/cancel`. |
| `session/cancel {sessionId}` (notification) | Cancels the prompt's run and releases an open permission question as denied. |

Prompt blocks: `text`, and `resource_link`, which reaches the model as
`[resource_link name=… uri=…]`. Images, audio and embedded resources are refused.

## Updates and permission

While a prompt runs the server sends `session/update` notifications:

- `agent_message_chunk` with each committed reply's text, and with what the model says beside
  a tool call (best effort: that text is not stored, so a client far behind can miss it);
- `tool_call` when a tool row first appears and `tool_call_update` when its state changes,
  with kind `read`, `search`, `edit`, `execute`, `fetch` or `other`.

Held and steer-continued replies are read from their durable assistant-step payload when
present, so a client that missed the transient narration still receives the text. Durable
reply text and its narration row are paired by model step id (the narration activity id is
derived from that step), not by adjacency: an interleaved narration from another step
neither repeats the paired sentence nor suppresses a later reply with the same text. An
audit-only or otherwise unreadable payload contributes no text and does not fail the prompt.

When the Broker asks for approval the server sends `session/request_permission` with two
options, `allow-once` and `reject-once`, and the reason in its `content`. When one tool row is
waiting, the question uses that row's `toolCallId` and title. Only a selected `allow-once`
approves, and only that one call; anything else denies.

A prompt that ends in an error while its run still works cancels the run, so the session's
next prompt never runs beside it.

## Errors

Errors are JSON-RPC errors whose `data.code` names the reason:

| Code | When |
| --- | --- |
| `not_initialized` | A method before `initialize`. |
| `invalid_cwd`, `mcp_servers_unsupported` | `session/new` refused. |
| `session_not_found`, `prompt_content_unsupported`, `prompt_empty`, `prompt_too_long` | `session/prompt` refused before a run starts. |
| `prompt_in_progress` | The session already has a prompt running. |
| `workspace_trust_required`, `full_access_confirmation_required`, … | The run could not start; the code is the CLI's. |
| `input_unsupported` | The agent asked the user a question; the run was cancelled. |
| `reconciliation_required` | The workspace needs the user's review; the run was cancelled. |
| the run's terminal code, or `run_<status>` | The run failed, or was cancelled or interrupted without a `session/cancel`. |
| `stream_interrupted` | The event stream ended four times in a row without new events before the run did. |
| `method_not_found` | Any method not listed above, including `session/load`. |

## Not supported

Session load, list or resume; images and audio; client file system, terminal and MCP
servers; steering; answering `ask_user`; subagents and policy. Use `ru agent rpc` for those.
