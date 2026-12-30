# Ru ASP.NET Core backend

`RuBackend` is the only public backend for Ru. When started as
`RuBackend.exe --managed-runtime`, it asks Kestrel to bind an available loopback
port and publishes the selected address in its runtime descriptor after bind.
It owns all 74 HTTP routes
(30 non-Agent routes plus 44 additive
`/agent/v1/*`). Text turns use the current in-process-model-step Agent HTTP/SSE
contract; no Chat WebSocket is exposed.

```text
RuApp / RuAgent.Cli (thin client via RuAgent.Client start-or-attach)
        |
        | bearer token or authenticated SSE
        v
ASP.NET Core Public Host 127.0.0.1:<ephemeral> (RuBackend.exe --managed-runtime, one process)
        |\
        | \-- in-process typed model step (ModelStepService behind IModelStepRunner)
        |     `-- bounded provider adapters + one-step AssistantStep
        |
        |-- in-process execution authority (BrokerExecutionRuntime behind IToolGatewayFactory)
        |     |-- policy, approvals, profile-scoped structured file tools
        |     `-- terminal/git children as the current Windows user
        |
        | durable Harness: Core + SQLite (agent_harness.db) + encrypted payloads + idempotent history
```

The Public Host is one process with no managed child; RuApp/CLI only own the
Public Host descriptor lease and long-lived SSE client leases.

There is no public Python HTTP server, forwarding catch-all, WebSocket relay, or
automatic fallback. Managed startup is unconditional.

Desktop and CLI release packages each carry the matching Host; an installed
client requires an exact software-version match before attaching. The update
maintenance handshake reuses the existing authenticated shutdown route and
refuses unfinished runs. See [distribution and updates](../docs/operations/distribution-and-updates.md).

## Ownership

ASP.NET Core directly owns authentication, request-size boundaries, settings,
credentials, sessions and their message history, activity, Agent run ordering,
metadata filtering, and every public endpoint contract. Agent generation and
tool execution run in process through the typed `ModelStepService` and the
`BrokerExecutionRuntime` composed behind `IToolGatewayFactory`; the Host starts
no managed child.

Session deletion uses the stable `DELETE /sessions/{sessionId}` route and an
application envelope. Only `status: "ok"` means that the deletion coordinator
removed the session and its owned Harness artifacts; missing or failed deletes
return a bounded `status: "error"` envelope even when the HTTP status is 200.

The model runner is private implementation code, not another public framework. Agent
replies, history,
activity, and logs keep private marker metadata out of visible and
persistent text.

## Configuration

| Setting | Default | Purpose |
| --- | --- | --- |
| `RU_DESKTOP_TOKEN` | required per run | Authenticates public REST clients. |
| `RuBackend__BindUrl` | `http://127.0.0.1:8010` standalone | Public ASP.NET bind URL; managed desktop startup uses `http://127.0.0.1:0` unless explicitly configured. |
| `RU_DATA_ROOT` | project/user data default | Isolates settings, sessions, and activity for tests. |
| `RU_MAX_BACKGROUND_TERMINAL_TASKS` | `16` | Per-session running terminal capacity (1–64), including foreground reservations. Invalid explicit values fail initialization; a full session refuses new launches without stopping existing tasks. |

The shared `RuAgent.Client` starter generates a 256-bit desktop secret and
passes it as `RU_DESKTOP_TOKEN` when it launches `RuBackend.exe
--managed-runtime`; the Host generates one itself only when the variable is
absent. The Host binds loopback and, after bind, publishes an ACL-restricted
descriptor for start-or-attach. `RuApp` and `RuAgent.Cli` never start an
execution process; they validate the descriptor and the bearer on `GET
/settings` (with the installed software version checked on `GET /status`), and
poll for a valid descriptor if stale/absent. Agent v2 (in-process
one-step model generation, `/agent/v1/*` 44 routes, SSE reconnect with durable
`id:<sequence>`
and `Last-Event-ID`/`after_sequence` cursors, durable Core + SQLite
`agent_harness.db` + AES-GCM payloads, workspace trust, session permissions,
and encrypted policy snapshots) is the current path. A model step performs
exactly one provider generation per typed request and returns provider-neutral
`AssistantStep(text, tool_calls, finish_reason)`. Its model-visible surface is
selected by its pinned `coding_v5` (default), `coding_v4`, `coding_v3` or `coding_v2` inventory.
The [tool contract](../docs/operations/agent-tools.md#coding-profiles) defines
explicit file and Windows-terminal operations, reads/search, Web, questions,
MCP and subagent control. File mutations remain hash-guarded; delete recovery
is bounded and one-time (`recovery_too_large` beyond 4 MiB,
`recovery_consumed` on replay). Terminal output can be paged without rerunning.
The [canonical tool policy](../docs/operations/agent-tools.md#current-capability-matrix)
owns preset decisions and approval reasons; Protocol owns the executable catalog.
Terminal children run as the current Windows user without an OS filesystem or
network sandbox. Hard timeout, output, cancellation and process-tree bounds apply.

Workspace trust is explicit once per canonical `WorkspaceIdentity`, independent
of the session-scoped preset. The Host requires a challenge-bound decision; a
moved or recreated identity is untrusted again, and the GUI re-asks with a
one-click "trust again" prompt that names the change while `--trust-workspace`
re-approves it for scripts. The GUI presents a guarded
confirmation and CLI `run`/`chat` use `--trust-workspace`. Full Access requires
the GUI gate (once per open session; switching or reopening the session, a new chat
or a decline asks again) or CLI `--confirm-full-access`.

In Standard, read-only structured access outside the workspace (`read`, `read_file`,
`list`, `grep`, `glob`) is automatic (`external_read_allow`). External writes and other
structured mutations still ask for `external_directory_required`:
`allow_once` authorizes only the exact call with a single-use token and creates
no folder grant, so another file in the same folder asks again;
`allow_session_directory` or `allow_always` creates a session-scoped canonical
folder grant for read/list/glob/grep/write/edit; terminal intent never consumes
that grant. An external-directory approval can also be remembered with
`allow_always`: the Broker builds a durable project-scope path pattern for the
the approved path's own folder (the path itself when it is a folder, otherwise its parent, and only when that folder exists) (`<folder>\**`), and the Host saves it. The pattern covers
the same structured tools and survives
restarts and later sessions of the same workspace, and the evaluator honors a
matched allow rule for external targets (deny and ask rules keep precedence).
`allow_always` on a terminal ask remembers a bounded command pattern — the
resolved executable plus at most two leading non-flag argv tokens with the
exact launch directory — while flag-first invocations and shell-mode scripts
stay exact. `rule_asks` and `terminal_protected_path_requires_approval` never
become a reusable rule. Full Access uses an ephemeral per-call external
structured root and does not persist a reusable folder grant.
Canonical/symlink/junction/hard-link checks remain active in every preset, and
the structured protected-path denial stays active in `plan` and `standard`.

Both terminal modes run as the current Windows user, can read or change data
outside the workspace, and can open sockets. There is no OS-enforced
filesystem/network sandbox (ADR 0015); Standard authorizes the canonical
launch directory (ADR 0017). Hard timeout, output cap,
cancellation, redaction, and process-tree cleanup still apply. Web is automatic in all canonical
profiles; `web_approval_required` remains available only to an explicit ask
rule. `apply_patch` is advertised by `coding_v3` and later profiles (the default is `coding_v5`). Ru
has no Git tool: Git commands are ordinary terminal requests governed by Broker
policy.

Background terminal tasks are session-scoped and Broker-owned: `background: true`
returns immediately with an `execution_id` and `state=running`, a foreground
command that outlives its approved timeout is moved to the background instead of
being killed, and the `/tasks` command lists the session's tasks or stops one by
id.

## Conversation sessions

Ru retains its own session history, search, fork and rewind operations; a rewind can also restore the files the rewound turns changed (ADR 0059). External
agent session import/export and format adapters are no longer supported.

## Build and verification

```powershell
dotnet restore backend-dotnet/RuBackend.Tests/RuBackend.Tests.csproj
dotnet test backend-dotnet/RuBackend.Tests/RuBackend.Tests.csproj --no-restore
dotnet list backend-dotnet/RuBackend/RuBackend.csproj package --vulnerable --include-transitive
.venv\Scripts\python.exe scripts\check_aspnetcore_route_matrix.py
.\build.bat
```

The canonical public surface is
[`public-route-contract.json`](public-route-contract.json). The Python checker
validates its schema/source ownership, and `PublicRouteContractTests` compares
it with ASP.NET's live `EndpointDataSource` so a missing route cannot be hidden
by a forwarder.

Removing the HTTP proxy eliminates its measured local hop, but it does not make
model inference or cloud providers themselves
intrinsically faster. Measure those paths independently before making latency
claims.
