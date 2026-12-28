# Ru domain language

Ru is a native Windows coding agent. This glossary owns definitions and authority boundaries; component pages own implementation details, limits and lifecycle ordering.

Distribution and setup: [Windows packages](docs/operations/distribution-and-updates.md). Architecture and ownership: [system overview](docs/architecture.md).

## Language

**Project Memory**:
An optional, bounded workspace-owned index at `.ru/memory/MEMORY.md`, re-read
as historical runtime context across conversations in the same workspace.
It grants no authority and is not current filesystem or verification evidence.
Implementation: [project memory](docs/operations/project-memory.md).
_Avoid_: automatic memory curation, cross-workspace authority

**File Preview**:
Read-only desktop presentation of a workspace file selected by the user. Local
renderers or installed Windows document preview handlers own its display; this
surface adds no model tool, execution permission or document-upload service.
Implementation: [GUI file preview](docs/architecture/gui.md#file-preview).
_Avoid_: document editor, model execution authority, cloud Office viewer


**Public Host**:
The authenticated loopback ASP.NET Core process that owns orchestration, persistence, in-process model generation and composition of the execution authority.
Implementation: [host](docs/architecture/host.md#public-host).
_Avoid_: Edge, proxy, FastAPI backend


**Generation Kernel**:
The module owning pinned provider selection, request projection, generation and cancellation for a model step.
Implementation: [providers](docs/architecture/providers.md#generation-kernel).
_Avoid_: ModelRunner globals, backend core


**Public Contract**:
The canonical authenticated HTTP/SSE routes declared in `backend-dotnet/public-route-contract.json`, shared by Desktop, CLI and the stdio bridge. No WebSocket or second chat-generation transport exists.
Implementation: [host](docs/architecture/host.md#public-contract).
_Avoid_: Compatibility routes


**Agent Session**:
A session scope for presets, permissions, grants and skill use. Its preset does not grant workspace trust.
Implementation: [broker](docs/architecture/broker.md#agent-session).
_Avoid_: permanent Agent mode permission or preset-implied trust

**Conversation Session**:
The Host-owned conversation and message/source history. A view may detach or switch sessions without cancelling Host work; only a confirmed application-level delete removes its artifacts.
Implementation: [gui](docs/architecture/gui.md#conversation-session).
_Avoid_: treating an HTTP 200 response as a successful delete

**Prompt Awareness Reference**:
A bounded, host-assembled runtime reference that orients a run before it explores (`workspace_snapshot`, `machine_snapshot`, `run_state`). It travels as untrusted context after history and is never execution authority, verification evidence or permission.
Implementation: [context management](docs/architecture/context-management.md#prompt-time-awareness-references).
_Avoid_: reading a snapshot as a verified check or a grant

**Chat Session Engine**:
The CLI's single conversation controller for submission admission, bounded prompt
history, queueing, turn cancellation and inspection lifetime. Terminal.Gui and
line/JSON I/O bind to this same controller. It consumes the Public Contract;
model generation, durable conversation storage and execution authority remain
Host/Broker responsibilities.
Implementation: [shared chat controller](docs/architecture/tui.md#shared-chat-controller).
_Avoid_: second model engine, client-side execution authority, separate classic chat loop

**Run Provider Intent**:
The provider identifier and model captured by an explicit run submission and
stored atomically with that run. It fixes the initial selection even if shared
defaults change before provider snapshot resolution. It contains no credentials
and confers no tool permission; the full resolved provider pin remains immutable.
Implementation: [GUI submission](docs/architecture/gui.md#model-picker-loading) · [TUI admission](docs/architecture/tui.md#shared-chat-controller).

**Provider Key Status**:
What the Host last learned about one stored provider key: `verified`,
`unchecked` or `rejected`, with when. A checked key save or a run's model step
sets it, only for the key and endpoint actually used; it holds nothing derived
from the key and grants nothing. It informs the user and never selects, blocks
or substitutes a provider.
Implementation: [key status](docs/operations/provider-catalog.md#key-status).
_Avoid_: key validity guarantee, fallback signal

**ChatGPT Plan**:
The provider `ChatGPT` (alias `chatgpt`): runs paid by the signed-in user's
ChatGPT plan through OpenAI's "Sign in with ChatGPT", with no API key. The Host
signs in through the system browser and holds the rotating refresh token. Each
model step sends a fresh one-hour access token under the run's unchanged pin. It
is a provider of its own, never a mode of `openai` and never a fallback for it.
Implementation: [ChatGPT plan](docs/architecture/providers.md#chatgpt-plan) · [ADR 0060](docs/adr/0060-chatgpt-plan-provider.md).
_Avoid_: ChatGPT API key, Codex login, subscription fallback

**Conversation Branch**:
A new conversation identity copied from a selected whole-turn prefix. The source
conversation remains intact. Branches use current workspace files and do not
inherit execution grants, approvals, active runs or workflow authority.
Implementation: [TUI history](docs/architecture/tui.md).
_Avoid_: file checkpoint, Git branch, restored execution state


**Conversation History**:
Retained, ordered message rows belonging to one Conversation Session. Source
receipts preserve delivery idempotency even after a rewind removes visible rows.
Bounded model/UI windows do not define retention. A history cursor binds its
session and rewind epoch; an append preserves older-page navigation.
Implementation: [Harness persistence](docs/architecture/harness.md#data-ownership).
_Avoid_: treating the newest display window as complete durable history


**File Checkpoint**:
The encrypted content a file held before a root run first changed it through a structured
file tool, plus the latest hash the run left. A rewind with files restores that content only
while the file still holds that hash; terminal and git changes have none.
Implementation: [ADR 0059](docs/adr/0059-session-rewind-restores-files.md).
_Avoid_: snapshot, undo history, Context Checkpoint

**Session Work State**:
A bounded encrypted workflow record for one conversation and canonical workspace identity, linking intent, tasks and receipt-backed observations. It supplies context, never authority or proof of current file state. Explicit imperative constraints retain provenance; model-facing intent follows visible history after rewind.
Implementation: [harness](docs/architecture/harness.md#session-work-state).
_Avoid_: global memory, cross-session authority, model prose as proof, or work state as permission


**Session Run Handoff**:
A bounded encrypted snapshot of earlier model-visible root-run evidence in the same conversation/workspace, eligible only while its user messages remain visible. Its size is a tenth of the pinned model's published window (16,000 characters when the window is assumed). Historical calls are quoted context, never replayed execution or inherited approval. Applicable checkpoints and separate Host-authored directory hints preserve continuity; quoted model text cannot create those private hints.
Implementation: [harness](docs/architecture/harness.md#session-run-handoff).
_Avoid_: complete memory, cross-session history, inherited approvals, automatic re-execution of unfinished calls

**Native Continuation**:
A new root run under the same pinned provider, model, account, tool set and preset reads the session's newest visible terminal root run as native history: its closed calls, receipts and summaries, with an unsettled tail replaced by a Host note. It continues exactly one predecessor, never a chain, and inherits no approval or verification evidence.
Implementation: [harness](docs/architecture/harness.md#native-continuation); decision: [ADR 0049](docs/adr/0049-native-continuation-and-window-sized-handoff.md).
_Avoid_: resuming the stopped run, synthesized receipts, cross-model native history


**RuAgentBroker**:
The in-process execution authority class library composed as `BrokerExecutionRuntime` behind `IToolGatewayFactory`. It validates policy and executes bounded tools without a public transport.
Implementation: [broker](docs/architecture/broker.md#ruagentbroker).
_Avoid_: public API route, unrestricted shell, separate broker process


**Context Checkpoint**:
A bounded, encrypted summary replacing selected model-context history while
preserving its covered ranges and original durable evidence. Provider-backed
checkpoints use the run's pinned model and consume a model-call budget; they
never transfer approvals or turn quoted instructions into execution authority.
Implementation: [context management](docs/architecture/context-management.md).
_Avoid_: complete memory, verified success inferred from model prose, inherited approval


**Execution Authority**:
The single path through `IToolGateway` to `BrokerExecutionRuntime` that can perform model-visible file, terminal and network actions. Host orchestration intercepts `ask_user` and `advisor` without dispatching them to that authority.
Implementation: [broker](docs/architecture/broker.md#execution-authority).
_Avoid_: dual execution paths, HarnessToolGateway


**Tool Manifest**:
The versioned, digested declaration of executable Broker bindings. Identity or digest mismatch refuses authority initialization.
Implementation: [broker](docs/architecture/broker.md#tool-manifest).
_Avoid_: dynamically constructed tool ID


**Tool Definition**:
The Protocol-owned model-visible schema and metadata for one tool. Advertisement does not grant execution permission.
Implementation: [broker](docs/architecture/broker.md#tool-definition).
_Avoid_: treating a Broker manifest or adapter list as the model contract

**Tool Descriptor**:
The one explicit row per model-visible tool in the Protocol descriptor table. Its Protocol definition,
Broker manifest, trusted adapter, session scopes and access class all derive from that row (ADR 0038).
Implementation: [broker](docs/architecture/broker.md#tool-manifest).
_Avoid_: hand-maintained tool lists, name-based scope or access defaults


**Tool Profile**:
The run-pinned selection of Protocol tool definitions shown to the model.
`coding_v5` (default, 37 definitions) adds read-only `agent_list` and
child-to-lead/sibling messaging to `coding_v4` (previous, 36), which added the
four `team_task_*` shared-board tools to `coding_v3` (32); `coding_v2` (30) is
the minimal profile. All four are supported for pinned runs; a run pinned to a
retired or unknown profile fails closed. This does not select an execution
authority or grant permission. See
[ADR 0029](docs/adr/0029-retire-legacy-tool-surface.md),
[ADR 0043](docs/adr/0043-single-default-coding-profile.md) and
[ADR 0075](docs/adr/0075-level-2-subagent-flexibility.md).

**Program Invocation**:
A run-bound `run_code` invocation in the `coding_v3`, `coding_v4` and
`coding_v5` profiles; a root and a coding child may invoke one under the same role
allowlist and policy ceiling. Pure computation selects data; every nested coding tool still uses Broker
authority.
Its durable intent/receipt journal is keyed by run and invocation, and an intent
without a receipt remains uncertain. This is not a child agent or a permission
grant. See [ADR 0028](docs/adr/0028-bounded-programmatic-coding-tools.md).


**Tool Output Projection**:
The bounded, paged representation of a durable tool result supplied to model context and clients. Presentation excerpts preserve receipt provenance without claiming to contain the complete result.
Implementation: [harness](docs/architecture/harness.md#tool-output-projection).
_Avoid_: treating projected output as a new receipt, complete history, or authority


**MCP Server**:
A Model Context Protocol server the user declares in their own `~/.ru/mcp.json`, reached through the single `mcp` tool. The Broker owns stdio processes or explicit Streamable HTTP connections. Connecting or calling tools retains the `ExternalTerminal` policy decision; server output is untrusted and grants nothing.
Implementation: [agent tools](docs/operations/agent-tools.md#mcp-servers), [ADR 0025](docs/adr/0025-mcp-servers-through-the-broker.md).
_Avoid_: workspace-declared servers, a per-server tool definition, or a second execution authority

**Computer Use**:
The always-on `computer` tool through which a run that pinned `_ru_computer_use_v1` sees monitors, reads the visible UI elements of granted apps and sends pointer and keyboard input as the current Windows user. Terminal scripts that drive the desktop bypass its checks, so it is the only supported path. One run controls the desktop at a time; Ctrl+Alt+Backspace (or Ctrl+Alt+Pause) stops it. `plan` denies it, and Ru's own windows, terminal hosts and credential UI are never targets in any preset.
Implementation: [agent tools](docs/operations/agent-tools.md#computer-use), [ADR 0031](docs/adr/0031-computer-use-through-the-broker.md).

**Background Mode**:
The `computer` tool's `mode: "background"`: input and capture that reach one granted app's window through window capture, UI Automation or posted window messages, covered or not, without the user's pointer, keyboard or focus. An app that accepts neither fails with `computer_background_unsupported`; Ru never falls back to foreground input.
Implementation: [agent tools](docs/operations/agent-tools.md#background-mode), [ADR 0031](docs/adr/0031-computer-use-through-the-broker.md).

**Agent Border**:
The glowing border the Broker draws around the window computer use works in, in the agent cursor's mode colour. Like the cursor it is shown only: never hit-tested, never captured, never given input.
Implementation: [agent tools](docs/operations/agent-tools.md#agent-border), [ADR 0073](docs/adr/0073-a-glowing-border-marks-the-window-computer-use-works-in.md).

**Agent Cursor**:
Ru's own on-screen pointer, drawn by the Broker where computer use acts. It is shown only: never hit-tested, never captured, never given input.
Implementation: [agent tools](docs/operations/agent-tools.md#agent-cursor), [ADR 0031](docs/adr/0031-computer-use-through-the-broker.md).
_Avoid_: input to Ru's own windows, or treating a grant as confinement

**App Grant**:
The Broker session's record that the user approved computer use for an application, by executable file name, through `request_access`. It lasts for the Agent session, gates every input target in `standard`, and never covers a protected application. Screenshots show the whole monitor in every preset.
Implementation: [ADR 0031](docs/adr/0031-computer-use-through-the-broker.md).
_Avoid_: a durable grant, a grant by window title, or a grant implied by `full_access` for protected apps

**Browser Tool**:
The built-in `browser` tool through which a run that pinned `_ru_browser_v1` (a root, or a coding child under the role allowlist) drives an installed browser over a direct protocol: the Chromium family (Microsoft Edge, Google Chrome, Brave, Vivaldi, Opera, Chromium, Arc) over the Chrome DevTools Protocol, or Mozilla Firefox over WebDriver BiDi; `RU_BROWSER_EXE` pins one. It launches one isolated browser per Host with an ephemeral profile (no user cookies or sign-ins), or Ru's own persistent profile for a run that pinned `_ru_browser_profile_v1`, gives each Agent session up to eight tabs (popups a page opens join them), and returns bounded text snapshots with element refs, plus viewport screenshots for image-capable models. JavaScript dialogs are answered as they open and reported. `open` carries the session's external-terminal approval and may be remembered; `upload` asks for its exact workspace files every time; every other action fails closed until a page exists. `plan` denies all actions, review children and `run_code` programs never receive the tool, and page content is untrusted. `batch` runs up to ten page actions in one call, sequentially and stopping at the first failure, so multi-step page work does not cost one model step per action. The separate MCP browser recipe remains the path for Playwright's full API or Chrome performance traces.
Implementation: [agent tools](docs/operations/agent-tools.md#browser), [ADR 0055](docs/adr/0055-built-in-browser-tool-through-the-broker.md).
_Avoid_: calling it an MCP server, reusing the user's own browser profile, assuming only Chrome/Edge, treating a snapshot as trusted instructions, or batching `open`/`close`, screenshots, tab actions or uploads

**Provider Web Search**:
The model provider's own hosted web search, used instead of the Broker's `web_search` by a root run that pinned `_ru_provider_web_search_v1` on first-party Anthropic or OpenAI and whose policy allows `web_search` without an approval. The provider runs the query and bills it to the user's account; answers that cite results end with a Sources list.
Implementation: [agent tools](docs/operations/agent-tools.md#provider-web-search), [ADR 0033](docs/adr/0033-provider-hosted-web-search.md).
_Avoid_: calling it a Broker tool, using it where a rule asks for `web_search` approval, or routing `web_fetch` through the provider

**Subagent**:
A delegated internal run owned and controlled by the main agent, with isolated child-private history (a coding child may opt into the parent workspace with `workspace=shared`; see Shared-Workspace Subagent). Subagents are always continuable: there is no attempt cap, and a user follow-up revives a stopped or canceled child and starts another attempt under the same family, policy and workspace (even through an ended or canceled creating root). Users observe/export it and send follow-ups; the main agent sends work, cancels children and applies results, while in `coding_v5` a child may also message the lead or a sibling (see Lead Inbox, Sibling Message). There is one general kind; the parent's preset makes it read-only under Plan.
Implementation: [harness](docs/architecture/harness.md#subagent) · [ADR 0061](docs/adr/0061-one-general-subagent.md) · [ADR 0075](docs/adr/0075-level-2-subagent-flexibility.md).
_Avoid_: a new execution authority, a user conversation, or an OS sandbox

**Agent Name**:
The optional short lowercase label (`^[a-z][a-z0-9-]{0,31}$`) chosen on `agent_spawn`, unique and immutable per chat session, with `lead`, `root` and `tasks` reserved; omitted names auto-assign `agent-1`, `agent-2`, …. The Host resolves an exact agent id first and then a name, and always authorizes by the stored id; a name is never authority. Rows expose `name` (omitted for pre-v51 children) and `run_state` shows `name=`.
Implementation: [subagents](docs/operations/subagents.md#names-and-addressing) · [ADR 0075](docs/adr/0075-level-2-subagent-flexibility.md).
_Avoid_: display-only alias as permission, renaming a child, cross-chat names

**Agent List**:
The read-only, paged `agent_list` tool in `coding_v5`: it returns the caller's visible family with full child state (names, states, usage, results, apply status, follow-up counts, workspace, detached/owned). A root sees its own family plus detached children of other roots in the chat (`owned=false`); a child sees its creating root's family plus detached children of other roots in the chat (`owned=false`). It grants nothing and is absent from `coding_v4` and earlier pins.
Implementation: [subagents](docs/operations/subagents.md#agent_list) · [ADR 0075](docs/adr/0075-level-2-subagent-flexibility.md).
_Avoid_: family roster as authority, a discovery path for other chats

**Lead Inbox**:
The chat-scoped durable store of child-to-lead messages (`agent_subagent_root_messages`, schema v51). A `coding_v5` child sends to `lead`, `root` or its creating root's run id; a live root receives up to eight pending messages at its next step boundary as typed `subagent_lead_messages` JSON (safe code `subagent_lead_messages_received`), untrusted data never treated as a user steer, and mail never starts or wakes a turn. A root parked on `agent_wait` wakes early without consuming the mail and reports `pending_lead_messages`; a later root of the same chat receives mail left pending.
Implementation: [subagents](docs/operations/subagents.md#messaging-and-the-lead-inbox) · [ADR 0075](docs/adr/0075-level-2-subagent-flexibility.md).
_Avoid_: user prompt, approval, auto-started turn, cross-chat mailbox

**Sibling Message**:
A chat-scoped message a `coding_v5` child sends with `agent_send` to another child of the same chat. It is stored in the target's durable inbox with sender attribution in `agent_subagent_message_senders`; the target sees `untrusted_subagent_messages` with `from: {kind: subagent, agent_id, name}` and resumes through the ordinary continuation flow if terminal. No cross-chat message, cancel or apply authority comes with it.
Implementation: [subagents](docs/operations/subagents.md#messaging-and-the-lead-inbox) · [ADR 0075](docs/adr/0075-level-2-subagent-flexibility.md).
_Avoid_: sibling control, shared inbox, cross-chat message

**Shared Work**:
The read-only presentation of the chat's Shared Task Board for the user: the `GET /agent/v1/runs/{runId}/subagents/tasks` route and the WinUI **Shared work** panel, showing subject, status, owner, readiness, blockers, write scopes, overlap warnings and timestamps with no mutation control. It is display only and never authority or verification evidence.
Implementation: [subagents](docs/operations/subagents.md#read-only-interfaces-and-recovery) · [gui](docs/architecture/gui.md#session-side-surface) · [ADR 0075](docs/adr/0075-level-2-subagent-flexibility.md).
_Avoid_: task mutation UI, task completion as proof, auto-apply from the board

**Shared-Workspace Subagent**:
A coding child spawned with `agent_spawn.workspace=shared` that works directly in the creating root's workspace under the same canonical root and policy snapshot instead of a private copy (schema v49 `agent_subagent_shared`). Writes are direct Broker actions under the parent policy ceiling; there is no change set and `agent_apply` refuses it with `subagent_apply_shared_workspace` (a deterministic deny before any journal work). The default stays private, under Plan `workspace=shared` is an accepted no-op on the read-only child and `workspace=private` is refused, and being shared grants no permission.
Implementation: [subagents](docs/operations/subagents.md#shared-workspace) · [ADR 0075](docs/adr/0075-level-2-subagent-flexibility.md).
_Avoid_: shared checkout by default, silent workspace sharing, applying direct writes

**Shared Task Board**:
A session-scoped durable list of delegated work items (`team_task_*` tools in `coding_v4` and `coding_v5`, schema v50) with compare-and-set revisions, a validated dependency graph, owner-or-Lead rules and advisory write scopes. It is coordination metadata only: task state never grants execution authority, wakes an agent, applies a result or counts as verification evidence. The user reads it through Shared Work; `run_state` carries no task count.
Implementation: [subagents](docs/operations/subagents.md#shared-task-board) · [ADR 0075](docs/adr/0075-level-2-subagent-flexibility.md).
_Avoid_: agent roster, mailbox, worktree lock, verification record

**Soft Interrupt**:
Stopping a child's current attempt without cancelling the child: the attempt settles as terminal `Interrupted` with code `subagent_interrupted`, leaves no child or family tombstone and gets its ordinary terminal result row (never applyable: apply requires Completed, or is refused for a shared child). A follow-up may continue the same child in a new attempt. The HTTP route `POST /agent/v1/runs/{runId}/subagents/{agentId}/interrupt` remains available to API users; there is no model-facing interrupt tool and no WinUI button. Attempts are not capped, and a follow-up can revive a canceled child too.
Implementation: [subagents](docs/operations/subagents.md#soft-interrupt) · [ADR 0075](docs/adr/0075-level-2-subagent-flexibility.md).
_Avoid_: cancel, permanent tombstone, attempt cap, WinUI Stop button

**Detached Subagent**:
A subagent that keeps running after the main agent answers; every subagent is one (ADR 0045, amended 2026-12-17). It belongs to the chat session: later turns may wait for, message, cancel or apply it; chat deletion or Host exit ends it, and a follow-up can revive a stopped or canceled child. In `coding_v5` a detached child can still message the lead or a sibling while it is live.
Implementation: [ADR 0045](docs/adr/0045-detached-background-subagents.md), [operations](docs/operations/subagents.md#detached-background-children).
_Avoid_: a cloud or background service, a setting the model can enable, or extra permission for the child

**Advisor**:
A second provider/model the user selects for one session with `/advisor` in the TUI or the desktop composer (a new session has none) and the session's new root runs pin as `_ru_advisor_v1` (or as unavailable, or as none selected). The user may instead name a model or effort in their request, which the main model relays. The main model calls the Host-intercepted `advisor` tool when it chooses, and the Host recommends a consultation once before a root run finishes, never making one itself; the Host sends the run's quoted active context, without provider-native blocks or images, to that model in one tool-less request and returns the advice as an ordinary tool result. Advice is untrusted input and grants nothing; review children never consult, and a coding child may consult only the inherited pinned advisor without naming a model or effort.
Implementation: [agent tools](docs/operations/agent-tools.md#advisor), [ADR 0047](docs/adr/0047-advisor-consultation.md).
_Avoid_: a Broker tool, a fallback model, verification evidence, or an approval source

**AI Session Title / Turn Process Summary**:
One post-turn tool-less Host call on the run's own pinned provider/model/protocol at its lowest published reasoning effort (`WithReducedEffort`), pinned by `_ru_ai_titles_v1` under global `ai_titles_and_summaries_enabled` (default on). A session title is attempted at most once after its first completed root run and writes `business_sessions.title` only by compare-and-swap while `title_source` is `'default'` or `'prompt'` (never `'ai'`/`'manual'`), in the prompt's language. A turn summary is written once per completed root run into `agent_ai_summaries` and shown on the desktop turn process header only when settled, non-error and not waiting, with deterministic duration/failed meta. Both are secret-redacted untrusted display text, never run inputs, verification or tool authority; failures end with bounded `ai_summary_*` codes and keep deterministic text. Their `ai_summary_usage` bills the session but never reads as context occupancy or reply speed.
Implementation: [ADR 0076](docs/adr/0076-ai-session-titles-and-turn-summaries.md) · [GUI](docs/architecture/gui.md#compact-agent-activity).
_Avoid_: per-tool AI descriptions, silent model fallback, replaying paid calls after crash, `AgentActivityWire` prose fields

**Steer**:
A message the user sends into a root run that is still working. The Host stores it durably and the run's coordinator delivers it as a user entry of the model context at the next step boundary, never between a tool call and its result; a steer pending when the model writes its final reply keeps the run going. A steer is a message for the pinned run: it carries what a turn can (text up to the prompt bound, files inside that text, up to ten images beside it) but no model change, passes the user's prompt hooks, and is retained by the session when the run ends without reading it: the session's next root run reads it at its first step boundary, so no client sends it again (Stop retains it too). Desktop and TUI steer on Enter by default; queueing is Tab in the TUI and a Desktop setting.
Implementation: [ADR 0056](docs/adr/0056-steer-a-working-run.md).
_Avoid_: a queued turn, an interrupt, or a new run


**Markdown Skill**:
A discovered `SKILL.md` package identified by its canonical directory ID, with metadata advertised separately from its on-demand workflow body. Explicit chat invocation captures a bounded, versioned workflow snapshot for that run; successful skill receipts can restore the same snapshot after compaction or restart. Metadata and referenced files never grant execution authority or run automatically. Built-in skills ship with Ru in `skills-builtin` next to the Host and have the lowest precedence, below plugin skills.
Implementation: [harness](docs/architecture/harness.md#markdown-skill).
_Avoid_: treating `SKILL.md` as a permission manifest or executable plugin


**User Plugin**:
A folder with a strict `ru-plugin.json` in `~/.ru/plugins` or `%LOCALAPPDATA%\Ru\plugins` that bundles skills and an `AGENTS.md` (and, behind a consent digest, hooks and MCP servers). It is off until the user enables it; enabled plugins have the lowest precedence after the user's own files and apply to new runs. Plugins are user-level only and never grant permission. A plugin draft the agent writes in the workspace becomes a User Plugin only when the user imports it, switched off and unapproved.
Implementation: [ADR 0044](docs/adr/0044-user-plugins.md).
_Avoid_: project plugins, a plugin enabling itself, plugin content as execution authority


**Session Grant**:
A Broker-checked set of scopes and skill identities bound to one Agent Session, without arbitrary filesystem, network or credential authority.
Implementation: [broker](docs/architecture/broker.md#session-grant).
_Avoid_: global allowlist


**Capability Profile**:
The session-scoped preset projected from the immutable Protocol policy catalog. `plan` is read-only, `standard` uses scoped launch/path authority, and `full_access` allows structured protected paths as ordinary targets; explicit rules and hard-invalid denials still apply.
Implementation: [broker](docs/architecture/broker.md#capability-profile).
_Avoid_: permission inferred from prompt text, repository cleanliness, or a client-local preset table


**Native Tool Batch**:
An ordered group of native calls from one model step, with optional narration. Retained approval/input work resumes the original batch through re-evaluation, never a replacement model proposal.
Implementation: [harness](docs/architecture/harness.md#native-tool-batch).
_Avoid_: one-call-per-step rule, reissuing approved calls


**Recovery Note**:
Durable bounded feedback asking the same pinned model to recover from an eligible failed or incomplete step, or to revisit a final reply held for an outstanding declared check (up to three times), for an
unverified source edit, for open checklist items or for a requirements review (the last three once each). It cannot soften an approval decision, reconciliation requirement or execution-policy denial.
Implementation: [harness](docs/architecture/harness.md#recovery-note).
_Avoid_: fallback answer, substitute model, retry on another backend


**Receipt-backed Verification**:
An advisory projection of original run-local terminal proposals and execution receipts (ADR 0039). It
rebuilds declared checks and their latest results after compaction and restart, holds final replies for
outstanding checks, and never grants or denies execution. Only structured source edits make a declared
check owe a new answer. Terminal commands and computer input do not invalidate checks, and the workspace
change journal is not read. Intent metadata grants no authority and does not prove complete correctness.
Implementation: [harness](docs/architecture/harness.md#receipt-backed-verification).
_Avoid_: treating a successful inspection, summary or model claim as a passed check


**Declared Check**:
A terminal `purpose=verification` required check, or a `purpose=expected_failure` negative test with its
exact expected exit code. Other process failures are diagnostics. The identity is the authority-derived
canonical identity when the receipt carries one.
Implementation: [harness](docs/architecture/harness.md#receipt-backed-verification).
_Avoid_: required check for inspection output, passed command as proof


**Outstanding Check**:
A declared check whose latest result is failed or pending, including an expected-exit mismatch. Only the
same identity passing later retires it. `supersedes` retires nothing.
Implementation: [harness](docs/architecture/harness.md#receipt-backed-verification).
_Avoid_: stale check, superseded check, retired obligation


**Verification State**:
The summary label `verified`, `unverified` or `not_applicable`. `verified` needs a declared check that ran
after the last structured source edit and no outstanding check. Otherwise the label is `unverified`,
including a run that completes after its holds are spent.
Implementation: [harness](docs/architecture/harness.md#receipt-backed-verification).
_Avoid_: certified completion, verified success inferred from prose


**Repeated Tool Recovery**:
A bounded repetition guard suppressing duplicate dispatch and asking the same model to change its proposal. It cannot turn a failed receipt into successful verification.
Implementation: [harness](docs/architecture/harness.md#repeated-tool-recovery).
_Avoid_: treating suppressed calls as executed or verified


**Agent Persona Source**:
The selected workspace/user instruction sources governing conversational style and workflow. Instructions remain untrusted for execution policy.
Implementation: [harness](docs/architecture/harness.md#agent-persona-source).
_Avoid_: embedded fallback persona


**Approval Token**:
A short-lived single-use authorization bound to exact canonical arguments and policy identity. Retained proposals are re-evaluated before execution; a token never transfers to a new request or run. A deny issues no token: it settles only the asked call with an `approval_denied` receipt, and the run resumes ([ADR 0048](docs/adr/0048-no-continue-gate.md)).
Implementation: [broker](docs/architecture/broker.md#approval-token).
_Avoid_: reusable confirmation flag or approval-time reissue


**Session Approval Memory**:
A bounded in-process ledger of approved intent for one Agent Session. It remains subject to Broker evaluation and protected-path policy and expires on session/Host lifetime boundaries.
Implementation: [broker](docs/architecture/broker.md#session-approval-memory).
_Avoid_: global approval cache, persisted permission


**Remembered Approval**:
The reusable scope one approval may grant, decided by the Broker from the approved call's own identity: the exact target for the Agent session on an allow, or a project allow rule for `allow_always`. An outside folder is covered by the session folder grant instead of a session entry. Only allowlisted tool classes qualify, and an identity-less allow never authorizes a process-identity tool.
Implementation: [broker](docs/architecture/broker.md#remembered-approval).
_Avoid_: Host-derived matchers, broad tool-family allows, one-time approvals stored as rules


**Run Provider Selection**:
The durable secret-free provider/model/protocol and request-option pin for one run. Reopening retains that choice; user selection changes apply to a new run.
Implementation: [providers](docs/architecture/providers.md#run-provider-selection).
_Avoid_: current settings as restart fallback


**Model Fallback**:
A new run, on the next model of the user's own fallback chain (up to two models, empty by default), that repeats the request of a run which failed on a quota, payment or rate limit. The Host decides eligibility and the model; an attached client only asks for it. Each fallback run is pinned on its own and named in the transcript; nothing inside a run is substituted.
Implementation: [providers](docs/architecture/providers.md#model-fallback).
_Avoid_: automatic retry on another backend, silent model switch, fallback within a run


**Provider Continuation**:
Encrypted internal provider-native state bound to an exact run, model step and native call batch. It is excluded from visible history, clients, portable handoffs and telemetry. The only reader outside its run is a Native Continuation of that run, under the same provider, model and account, which replays it to the provider that produced it.
Implementation: [providers](docs/architecture/providers.md#provider-continuation).
_Avoid_: hidden reasoning in chat history or reconstructed prose


**Responses Assistant Phase**:
The provider's public per-message distinction between commentary and final_answer,
with null retaining ordinary assistant-message semantics. Retained native history
preserves this metadata; commentary alone does not complete an Agent Run. Private
reasoning remains in Provider Continuation.
Implementation: [providers](docs/architecture/providers.md#provider-continuation).
_Avoid_: treating progress text as a final answer or adding phase to user messages


**Runtime Context Snapshot**:
A bounded, encrypted model-only record of current runtime and workflow context, admitted before a prepared native text model step. Retained snapshots stay durable at their historical position. A superseded snapshot is dropped from a request only when a newer one replaced it after at most one model step; one that stayed current longer keeps its position so the cached request prefix holds. New or cleared state is appended and never grants authority.
Implementation: [providers](docs/architecture/providers.md#runtime-context-snapshots).
_Avoid_: mutable context rewritten ahead of retained history or historical observations treated as current permissions


**Policy Snapshot**:
An immutable versioned canonical binding of preset, workspace identity and ordered rules, validated by the execution authority. A new version invalidates stale pending decisions.
Implementation: [broker](docs/architecture/broker.md#policy-snapshot).
_Avoid_: mutable rule set


**Policy Rule**:
A scoped allow/ask/deny record with stable identity, canonical matcher and ordering. Sensitive matcher values are encrypted at rest; repository instructions do not create rules.
Implementation: [broker](docs/architecture/broker.md#policy-rule).
_Avoid_: repository-stored authority


**Scratch Workspace**:
A Ru-owned workspace under the Ru data root for a chat that never chose a project folder. Ownership requires a matching session marker and canonical path to the non-reparse session directory; path shape alone does not establish ownership. It is ordinary workspace territory for trust, policy and tools; the GUI places its chats in Recents unless the user explicitly changes sidebar placement. It is allocated lazily for the first non-image attachment or the first run, whichever comes first; it is deleted after successful or confirmed-absent session deletion and reclaimed by a startup sweeper.
Implementation: [host](docs/architecture/host.md), [ADR 0041](docs/adr/0041-scratch-workspaces.md), [ADR 0054](docs/adr/0054-folderless-attachments-use-scratch-workspace.md).
_Avoid_: install directory or drive root as a default workspace, project-derived authority


**Workspace Trust**:
An explicit decision bound to the canonical Windows directory identity, independent of preset or repository cleanliness. Recreated or moved identities require fresh trust.
Implementation: [broker](docs/architecture/broker.md#workspace-trust).
_Avoid_: repository-marker, path-only, or preset-implied trust


**Workspace Terminal**:
A policy-authorized executable or shell launched under the current Windows user, bounded by timeout, output, cancellation and process-tree cleanup. Launch-directory permission is not OS filesystem/network confinement.
Implementation: [broker](docs/architecture/broker.md#workspace-terminal).
_Avoid_: treating repository cleanliness as authorization or terminal approvals as OS confinement


**Run Event Feed**:
The shared client subscription and reconnect path for durable SSE events and transient frames. Only durable IDs advance the resume cursor, and consumer failures remain observable.
Implementation: [host](docs/architecture/host.md#run-event-feed).
_Avoid_: replaying transient frames as durable history or hiding callback errors


**Session Side Surface**:
The GUI session summary and detail surfaces for edit history, background tasks, subagents and a user-owned terminal. Presentation state never changes workspace identity or execution permission.
Implementation: [gui](docs/architecture/gui.md#session-side-surface).
_Avoid_: treating the background-task list as the agent's todo plan


**Turn Change Summary**:
The read-only card beneath a settled assistant turn, grouping its completed edit
activities by recorded file path. Line totals sum recorded edits rather than a
net Git diff. Opening a file compares its oldest recorded version with its newest
in one diff; a record with no text before/after has nothing to expand. A file
whose latest recorded edit is a deletion is not a changed file. It never
modifies files or grants authority.
Implementation: [GUI turn summary](docs/architecture/gui.md#turn-change-summary).
_Avoid_: mixing session-wide edits or current filesystem content into an older turn.


**Multimodal Image Payload**:
A validated bounded client image persisted encrypted for authenticated-client and model-context audiences. A vision-capable pinned model receives image content; a text-only model receives an explicit notice that the attached image contents are unavailable, so the conversation can continue without dropping the stored attachment.
Implementation: [host](docs/architecture/host.md#multimodal-image-attachments).
_Avoid_: Unbounded base64 uploads, client-side raw file passthrough


**Staged Attachment**:
A copy of a file the user attached from outside the workspace, made by the client in `<workspace>\.ru\attachments` so the model opens it by workspace path with the ordinary file tools. A folderless chat gets the Host-owned scratch workspace first, then stages into it. It is the user's own action on their workspace and grants the agent nothing: Broker path rules and presets are unchanged. The folder ignores itself in git, a copy is bounded, removed with its pending attachment, and pruned after 14 days.
Implementation: [GUI](docs/architecture/gui.md), [TUI](docs/architecture/tui.md), [ADR 0053](docs/adr/0053-attachments-reach-the-model-as-paths.md), [ADR 0054](docs/adr/0054-folderless-attachments-use-scratch-workspace.md).
_Avoid_: Widening read access to a folder outside the workspace, inlining binary bytes, editing the user's `.gitignore`


**Tool Image**:
A PNG, JPEG or WebP image a tool returned beside its JSON metadata: a workspace image read by `read`, or a browser/computer screenshot. It is persisted encrypted for the authenticated-client and model-context audiences, named by the completed activity row's `image_payload_id`, shown as a picture card in the transcript, and kept until its session is deleted. It is attached to its tool result in later requests of the same run, and only a run whose pinned model accepts image input receives one; otherwise the read fails by name.
Implementation: [host](docs/architecture/host.md#multimodal-image-attachments), [ADR 0026](docs/adr/0026-read-returns-workspace-images.md).
_Avoid_: Returning image bytes as text, server-side resizing, silently dropping an image from a request


**Core TUI**:
The compact Terminal.Gui coding surface for chat, tool activity, approvals, session/model selection and recovery. Headless CLI/RPC capabilities are independent of its presentation scope.
Implementation: [tui](docs/architecture/tui.md#core-tui).
_Avoid_: Requiring GUI feature parity or treating presentation metadata as authority.


**Protected User Data**:
Settings, conversation history, activity, credentials and other active product records. Generated-output cleanup never authorizes removing these records.
Implementation: [host](docs/architecture/host.md#protected-user-data).
_Avoid_: Cleanup candidates, generated data
