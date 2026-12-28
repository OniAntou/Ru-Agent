# ASP.NET Core public route contract

The canonical public surface is
[`backend-dotnet/public-route-contract.json`](../backend-dotnet/public-route-contract.json):
74 HTTP method/path pairs and no WebSocket route. ASP.NET Core is the only
public owner, and every entry is `aspnet-direct`. The 44 Agent v1 routes under
`/agent/v1/*` (including the run-independent skills catalog/preferences and the user plugin list, settings and pinned GitHub install)
and the `POST /host/shutdown` route are active alongside the
settings, session rewind, activity, status, and model routes. They cover
run creation, policy/approval/input/trust, cancellation, typed command dispatch and SSE
replay; this is not a read-only tracer surface.

`POST /agent/v1/runs/selected` requires a provider/model intent and commits it
with the root run. The native TUI and GUI use this route so an older Host rejects the
request instead of silently ignoring a new field. The legacy create route
remains available to existing clients.

`GET /models-local` (ADR 0063) and `GET /models-quota` (ADR 0064) are read-only. The first
takes no input and reports local model servers; the second takes a `backend` naming which
provider's quota to read, never an address.

`POST /settings/provider/key` validates a candidate OpenAI, Anthropic,
Models.dev or custom endpoint credential with the provider before committing it,
preserving an existing key on rejection or unavailable validation, and records
the outcome in `provider_key_status`.
It shares the normal loopback/bearer boundary and settings transaction gate. GUI
does not fall back to `POST /settings` when an older Host lacks this route.

`POST /settings/provider/sign-in` with `{"backend_choice":"chatgpt"}` starts the
ChatGPT plan's browser sign-in (ADR 0060), and `models.dev:openrouter` starts OpenRouter's
(ADR 0062); any other provider is refused with
`provider_sign_in_unsupported`. It returns a flow id with OpenAI's authorize URL; the client
opens it in the system browser. `GET /settings/provider/sign-in/{flowId}`
reports `pending`, `signed_in`, `failed` (with a bounded code) or `canceled`, and
`POST /settings/provider/sign-in/{flowId}/cancel` abandons it. The Host owns
the loopback callback and every token; sign-out uses `POST /settings/provider/remove`.

Session history adds `/sessions/page` for paged summaries,
`/sessions/{sessionId}/messages` for bounded retained-message pages and
`/sessions/search` for literal full-text hits. `POST /sessions/{sessionId}/rewind/preview`
lists the files a rewind would restore without changing anything (ADR 0059). `POST /sessions/{sessionId}/workspace/scratch`
allocates the marked Host-owned scratch folder a folderless chat needs before its first
run, so a client can stage an attachment there and send the same path with the run. These
share bearer/loopback checks and do not expose database maintenance over HTTP.

Each entry contains:

- `method`, `path`, and `transport` — the stable public wire identity;
- `source` — the ASP.NET source file that maps the endpoint;
- `classification` — `aspnet-direct`;
- `winui_callers` — known desktop call sites, which may be empty for routes
  without a WinUI caller.

`aspnet-direct` means ASP.NET performs the business operation itself, including
`GET /status` and the `GET /models` provider catalog read from the host settings
store. There is no worker-backed or Python-backed public route left; the media
surfaces (voice, STT, VTS, observation) were removed in the 2026-09-13 passes.

There are no feature-selected owners, shadow reads, public forwarding routes,
or alternate host mode. Unknown public paths are never sent to Python.

## Reserved routes

26 entries intentionally have empty `winui_callers`: the message search route
`GET /sessions/search` driven by the CLI; the TUI conversation branch route
(`POST /sessions/{sessionId}/fork`); 18 additive `/agent/v1/*` routes —
the 13 run routes (legacy and selected creation, run read, event stream, payload read, approvals,
inputs, steers read and send, trust, cancel, compact, and commands) and the three policy
routes (`GET`/`POST /agent/v1/policies` and `DELETE /agent/v1/policies/{ruleId}`)
— which are driven through the Agent harness flow rather than direct WinUI
callers; the API-only subagent cancel and interrupt routes (`POST .../cancel` and
`POST .../interrupt`, ADR 0075); the read-only subagent change review
(`GET /agent/v1/runs/{runId}/subagents/{agentId}/changes`), which the desktop app no
longer offers and HTTP clients may still read; and the five workspace coordination
routes, which external clients drive over HTTP. The remaining `/agent/v1/*` routes (run activities, session
run listing, and the session preset read) do have direct `ApiService` callers.
Eight subagent routes have `AgentRunClientAdapter` callers through the typed
Client library and drive the chat's Subagents panel: the list read and the read-only
`GET .../subagents/tasks` Shared work board read; the detail read; the read-only
attempt `activity` and `context` reads that fill the child's conversation and context
meter through the creating root; `PUT`/`DELETE .../model`, the user's model and
reasoning effort for a child's next attempt (ADR 0022 amendment), which sends the child
nothing and grants no execution authority; and `POST .../message` (the user's durable
follow-up, ADR 0075). `POST .../cancel` and `POST .../interrupt` remain public API
routes (ADR 0075) but the desktop panel no longer calls them. The read-only child-attempt
`activity` and `context` routes and the change review are listed alongside them; the
change review still has no desktop caller.
The three skill catalog/preferences/package routes have `CustomizeView` callers
through `SkillsApiClient`, before a run exists. Package installation is an
explicit user action, not an advertised model tool.

Empty `winui_callers` is therefore expected for these reserved routes and is not a dead-route signal.

## Verification

```powershell
& (Join-Path $env:RU_ROOT ".venv\Scripts\python.exe") scripts\check_aspnetcore_route_matrix.py
dotnet test backend-dotnet/RuBackend.Tests/RuBackend.Tests.csproj --no-restore `
  --filter FullyQualifiedName~PublicRouteContractTests
```

The checker validates count, uniqueness, schema, final classification, source
existence, and route literals. The .NET test starts the real application and
compares the contract against ASP.NET's `EndpointDataSource`; WebSocket routes
are represented by their HTTP upgrade endpoints during this comparison.

Any public route change must update its endpoint tests, this JSON contract, and
the WinUI caller list in the same change.
