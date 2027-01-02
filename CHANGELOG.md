# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html) and Conventional Commits.

## [0.1.9-preview.2] - 2027-01-02

Upgrading from 0.1.8: the Meteor (Dark Meteor Shower) theme is removed (a stored `dark-meteor` preference resolves to Dark, now the Graphite palette; Light and Nebula remain); the sidebar session menu no longer offers **Move to**, and the session usage panel no longer lists runs; Full Access asks for confirmation once per open session instead of on every send; terminal chat drops `/browser` and `/tasks`; the desktop subagent composer replaces **Stop** with **Send follow-up** now that children are always continuable, with stop and interrupt remaining API and main-agent actions; provider retries may wait up to 15 minutes for `Retry-After` with a longer backoff; and AI session titles are on by default, making one bounded background call on the run's pinned model after a session's first root turn.

- **fix(harness)**: A client cancel that lands while a model or tool step is reserving family budget now ends the run cancelled instead of failed with `subagent_family_budget_exhausted`. The coordinator and tool-step handler wait for the in-flight cancel and return its terminal state before treating the refused reservation as a budget failure.
- **feat(gui)**: Activity rows and both panel toggles use Lucide icons.
- **feat(gui)**: Settings › Appearance now offers English, Tiếng Việt and 简体中文; switching applies live to the whole XAML shell (Settings, chat, side panel, activity, customize, subagents and dialogs), with the language row showing only the active language. Static copy lives in embedded `Localization/*.json` resources; Settings headings/statuses and the workspace chip use semantic keys, while generated engine activity copy in C# is the remaining migration.
- **feat(gui)**: Sidebar rows glide into their new positions after a chevron toggle with a 160 ms cancelable composition animation; turning Windows animations off snaps rows and clears active glides.
- **fix(gui)**: Sidebar workspace-group toggles now announce their name and Expanded/Collapsed state, and hidden hover actions (`+`, `…`, delete) stay out of the UI Automation tree until hover or keyboard focus reveals them.
- **fix(gui)**: Clicking anywhere on a workspace-group, Recents or CLI row now expands or collapses it, including the outer margins and the top/bottom edges; the trailing `+` still opens a new chat.
- **feat(gui)**: New Chat, Customize and Workspaces use Lucide icons.
- **fix(gui)**: Toggling sidebar groups quickly no longer makes rows fly in from the side.
- **fix(gui)**: Repeatedly expanding and collapsing sidebar rows no longer churns the row list: hidden rows are removed before visible rows are placed, so a chevron toggle only inserts or removes that row's children instead of moving every row below.
- **feat(gui)**: Sidebar workspace-group, Recents and CLI rows swap their leading icon for the disclosure chevron in place while hovered or keyboard-focused, and workspace-group/Recents rows fade in their trailing `+` only then; hidden `+` buttons leave hit testing so they never answer a click. The Workspaces heading's `+` stays visible, and workspace folders keep the `+` aligned at the right edge like Recents.
- **fix(gui)**: The sidebar toggle, Customize and Settings no longer blink on hover, and hover and selection are easier to see in the light theme.
- **fix(gui)**: Over a custom background or the Nebula sky the sidebar no longer shows as a separate dark panel, and the content card stays visible.
- **feat(gui)**: The sidebar now sits flat on the window and the chat (and every other screen) is one raised, rounded card. The light theme's canvas is now white so the card stands out.
- **feat(gui)**: Unsent drafts no longer block switching chats: the draft store retains up to 32 sessions (4 MiB of text per chat, 256 MiB total; 18 attachments / 32 MiB per chat unchanged) and evicts the least-recently-used other drafts, never the current or destination chat; only a single draft over its own per-chat limit refuses the switch with a specific message.
- **feat(gui)**: Files separates sensitive paths (`.ssh`, `secrets`, `credentials`, `.env*`, `.npmrc`, `.netrc`, `id_rsa`, `id_ed25519`) that stay hidden and un-previewable from generated/build folders (`.git`, `.ru`, `.venv`, `venv`, `node_modules`, `bin`, `obj`, `artifacts`, `target`, `dist`, `build`, `coverage`, `.cache`) that stay hidden from the tree but are previewable; `packages/` is normal source. The tree cap rises to 1,024 entries per directory and 4,096 rows; Changes keeps its 100-row default but reports the true file count with a Show all action; the turn queue holds 16 waiting turns.
- **feat(tools)**: A tool call's text fields accept up to 983,040 characters (was 163,840); the 1 MiB encoded-argument bound is now authoritative, and an oversized call or schema-breach text field returns a model-repairable error with a shorten/split hint instead of a generic rejection or provider protocol failure. `write_file`, `edit_file` and `apply_patch` schemas and golden digests updated.
- **feat(broker)**: `web_fetch` accepts `limit` up to 64,000 characters per call (default stays 32,000), keeping the sanitizer's 256k internal bound and response bounds.
- **feat(harness)**: Provider retries now wait up to 15 minutes for a server `Retry-After` (was 5) and use an extended backoff schedule (2/5/10/20/30/60/120/240/480 s; about 16 minutes nominal, up to about 19 with jitter) before failing with the provider code; selection stays pinned and waits remain cancellable.
- **feat(providers)**: User model fallback accepts up to four fallbacks (five models total) in Settings, RPC and `/settings`, with schema v54 widening `agent_run_model_fallbacks.hop` to 1–4 and `remaining_json` to 16 KiB; a candidate that cannot be pinned is skipped without consuming a hop or model slot. Limit-only eligibility and visible separately pinned runs are unchanged.
- **feat(agent)**: `@session` references accept up to 8 distinct chats per prompt (was 3), keep the newest 64 turns, clip a message at 16,000 characters, and allow 128 KiB per rendered reference (payload cap raised to match); the composer warns only at the ninth chat.
- **feat(tui)**: The terminal chat draft and paste cap rises from 16,000 to 1,000,000 characters to match the Host/GUI prompt bound; the send-time composed prompt still enforces 1,000,000 characters and 1 MiB UTF-8 bytes.
- **feat(broker)**: User MCP config allows a 256 KiB file, 32 servers and 64 merged plugin servers; `mcp list_servers` reports bounded diagnostic codes (`mcp_config_oversized`, `mcp_config_unreadable`, `mcp_config_malformed`, `mcp_config_servers_truncated`, `mcp_config_merged_truncated`) instead of silently dropping configuration.
- **feat(policy)**: Standard now auto-allows read-only external structured file access (`read`, `read_file`, `list`, `grep`, `glob`) through a separate `ExternalStructuredRead` policy subject (`external_read_allow`); external writes/edits/deletes/restores and external terminal cwd still ask (apply_patch stays workspace-only), Plan still asks for external reads and stays read-only, protected paths stay denied and explicit deny/ask rules keep precedence. Desktop permission copy updated.
- **feat(gui)**: Full Access asks for confirmation once per open session in the desktop app instead of on every send; switching or reopening the session, starting a new chat, or declining asks again, while the explicit gate still precedes the stored preset commit.
- **refactor(gui)**: The sidebar session More actions menu no longer offers **Move to**; sessions still move between sidebar groups and reorder by dragging them in the sidebar.
- **feat(gui)**: Sidebar session clocks now show compact relative ages — `just now`, `30m`, `1h`, `1d`, and total days past a year (`365d`, `1305d`) — instead of local dates and times. The age follows `updated_at`, the session's last update from user or agent activity (AI title writes do not bump it), and the existing three-second sessions poll refreshes changed labels in place without rebuilding rows; the `@session` context line uses the same formatter.
- **fix(gui)**: Hovering a long sidebar session title now scrolls the hidden tail into view; before, only the already-truncated text moved.
- **feat(gui)**: Long sidebar session titles now slide horizontally on hover to reveal the full name. Only titles wider than their slot scroll; a short hover delay avoids starting motion on pointer fly-by, the text glides to the end, holds, returns and repeats while hovered, and the row tooltip is cleared while an overflowing title is armed or scrolling so it cannot cover the moving text. Leaving the title, recycling the row, turning off Windows animations or closing the window stops the storyboard/timer, resets the ellipsis and restores the tooltip; reduced motion keeps the static ellipsis and tooltip.
- **feat(gui,host)**: **AI session titles on the run's pinned model (ADR 0076).** New root runs pin `ai_session_titles_enabled` (Settings › General › AI session titles, default on; the earlier `ai_titles_and_summaries_enabled` field is still read and migrated as an alias). Once the first root turn of a session completes, at most one bounded tool-less background call on the run's own pinned provider/model/protocol at the lowest reasoning effort the model publishes (`WithReducedEffort`) proposes a title in the prompt's language — never substituting models or falling back. The Host applies it by schema v53 `business_sessions.title_source` compare-and-swap (`title`/`summary`/`document` updated together without bumping `updated_at`) only while the title is still `default`/`prompt` and unchanged since capture, never overwriting `'ai'`/`'manual'` titles. Jobs deduplicate in `agent_ai_summaries` outside run-version CAS, never emit `model.step_started`/`model.step_completed`, never resend `running` calls after a crash (they become `ai_title_interrupted`), redact secrets before storage, fail soft to the prompt title with bounded `ai_title_*` codes, and record `ai_title_usage` (billed in session cost/tokens, excluded from context meters and speed). The desktop picks the title up through its existing sidebar polling/header update; the TUI refreshes to it after turns only when an existing `/settings` read advertises the toggle and `title_source` is not yet `'ai'`/`'manual'`. Activity rows and the turn process header stay deterministic. Tests disable background AI title calls on `BackendWebApplicationFactory` by default so fake provider handlers see exact model-step counts unless a test opts in.
- **refactor(gui)**: The session usage panel no longer counts runs or lists per-run details: the `N runs` subtitle counter, the collapsible Runs header and its per-run time/duration/tokens/speed/hit/cost table are removed. The subtitle keeps elapsed session time (with `Recent usage` or `Partial usage reported` scope notes when needed), while cost, tokens, cache hit, the token-share bar and `Context now` remain and the card sizes to that summary.
- **perf(gui)**: A collapsed Markdown block now records render requests without parsing or rebuilding its text tree, then catches up once from the current text when it becomes visible without replaying the streaming arrival lift. The legacy full-text reply block is collapsed while chronological segments own the reply, so a streaming turn parses only the visible segment and the template's content binding and visibility rule stay unchanged. The `RuAgent.Gui.Performance` meter also reports content-free UI-thread timings for Markdown parse, build and decorations and for the chat root-resize and width-preview handlers.
- **feat(subagents)**: Subagents are always continuable. Schema v52 lifts the three-attempt/result-version CHECK ceilings and continuation context walks the attempt chain linearly instead of recursively, so a child keeps taking new attempts without an attempt cap; a follow-up accepted for a stopped or canceled child revives it and starts another attempt under the same family, policy and workspace, including through an ended or canceled creating root or a canceled family, and lead/sibling messages and next-attempt model choices work after a stop. A cancelled or interrupted attempt with an open trailing tool call continues from its longest closed history prefix. The desktop subagent composer drops the Interrupt turn and Stop buttons and the `ISubagentClient` cancel/interrupt calls; its follow-up box stays available for every child state, and Interrupt/Stop remain API/main-agent actions only.
- **fix(subagents)**: A model step that prepares several `agent_spawn` calls now executes all of them even when the subagent scheduler ticks between calls and a session approval was remembered after the live root coordinator opened its lease. The scheduler only restores a recovered waiting parent's lease when the root has no live coordinator, so it no longer rebinds the gateway and drops the remaining prepared decisions as `decision_stale`.
- **fix(subagents)**: Follow-up, addressing and task-board corrections from the adversarial review: HTTP cancel/interrupt/message and read routes accept a child's short name and act on its canonical id; `team_task_list` returns `total` and a null `next_cursor` on the last page and validates filters before paging; task owners are labelled by their short name (and the owner filter matches it); a completed shared-workspace child can be continued by a follow-up without a change set; user follow-ups arrive in the child inbox as `from.kind = "user"`; `GET .../subagents/tasks?status=deleted` returns tombstones; inherited detached children page past the previous 64-row cap; a replayed named `agent_spawn` is idempotent instead of a name conflict; and `tasks` is reserved so it cannot shadow the task-board route; and explicit `owner: null` reassignment unassigns a task (schema, wire validator and dispatcher accept it), with the v50 task-board indexes and v51 inbox indexes (including the unique idempotency guard) locked by the schema validator. A follow-up to a detached child through its normally ended creating root is accepted (the desktop composer's post-task state), task-board and `agent_list` calls appear as named activity rows, and `/subagents` shows each child's name and shared-workspace mode. Stopping a child or family (and a normal root end's attached children) settles queued follow-ups as failed `subagent_canceled`; GUI ended-root gating includes `interrupted`; and the typed client accepts a short name on the attempt-context read with the same response-shape checks.
- **feat(subagents)**: `settings.subagent_model_allowlist` (up to 32 `{backend, model, reasoning_effort?}` routes) lets the root model pick an allowlisted child route without user-prompt evidence while still requiring exact signed-in catalog validation, parent-backend preference and ambiguity/catalog/effort refusals, and never falling back; `/settings` and `GET /settings` carry the normalized document, and the root prompt advertises the routes as a bounded runtime reference. Coding children now receive and can execute `run_code`, `mcp`, `computer`, `browser` and the inherited pinned `advisor` under the same role allowlist and parent Broker policy ceiling; review children stay read-only; `ask_user`, `goal`, `present`, `agent_spawn`, `agent_wait`, `agent_cancel` and `agent_apply` stay root-only (the later `coding_v5` entry adds child `agent_send`/`agent_list`). The Broker's old root-only program/computer hard denies are narrowed to role allowlist + program-nested denials (ADR 0031/0047/0055 amended).
- **fix(gui)**: Subagent observation no longer drops a family once it has more than eight children: the snapshot guard now accepts every child, so the list, summary card and detail stop going stale on large families. A child waiting on the main agent for a tool approval shows the read-only cause (tool id and a bounded arguments preview) on its row and detail without adding approval controls. The summary card and narrow-window peek name how many children need attention, a pending next-attempt model carries a visible `Next run` caption, and a single published result shows a quiet `Result N` label. The child's activity and context meter now read the creating root's dedicated read-only attempt routes instead of generic run routes that refuse internal child runs.
- **fix(host)**: Subagent observation has two read-only routes scoped to the creating root: `GET /agent/v1/runs/{runId}/subagents/{agentId}/attempts/{attempt}/activity` (same bounded, paged and redacted replay as run activities) and `GET .../attempts/{attempt}/context` (pinned protocol/window and newest own usage report only). Generic run reads still answer `409 subagent_read_only` for internal children. Stopping a detached child through a later root of the same chat now returns the stopped child's row read back under its creating root instead of a 404.
- **fix(subagents)**: `agent_send` refuses a follow-up with `subagent_attempt_limit` before storing it when the child's latest attempt already ended at its third and final attempt; queueing while that attempt is still running stays accepted for a step-boundary read. A follow-up queued while the final attempt runs and left unread when it ends now gains `continuation_error_code=subagent_attempt_limit`, and bounded follow-up state (pending, unread and failed counts with the failure code) is exposed in the subagent `run_state` note, the public list/detail `messages` object and the CLI `/subagents` line.
- **feat(subagents)**: A durable shared task board lets the root and both child roles split work across one chat. Schema v50 adds session-scoped tasks with `task-<n>` ids, compare-and-set revisions, a validated dependency graph, owner-or-Lead authority with Lead-only reassignment, role-aware `workspace_write` eligibility and advisory write-scope overlap warnings; creation is idempotent per tool call. The previous `coding_v4` profile and the current `coding_v5` profile carry `team_task_create`, `team_task_list`, `team_task_get` and `team_task_update`; runs pinned to `coding_v3`, `coding_v2` or earlier never gain them. Task state is coordination metadata only: it never grants permission, wakes an agent, applies a result or counts as verification evidence ([ADR 0075](docs/adr/0075-level-2-subagent-flexibility.md)).
- **feat(subagents)**: Subagents can be named and listed. `agent_spawn.name` (optional lowercase `^[a-z][a-z0-9-]{0,31}$`, unique per chat, immutable, `lead`/`root` reserved; omitted names become `agent-1`, `agent-2`, …) is accepted wherever a subagent tool or Host route takes an agent id or list; names resolve to ids before authorization and are never authority. Schema v51 adds replay-safe side tables for names, the child-to-lead inbox and sender attribution. The new default profile `coding_v5` (37 definitions; `coding_v4` stays previous at 36, `coding_v3` 32 and `coding_v2` 30) adds read-only paged `agent_list`; the catalog has 37 definitions and the Broker 35 bindings (the Host still intercepts `ask_user` and `advisor`). A `coding_v4` root keeps `team_task_*` and `agent_send` but never sees `agent_list`, and a `coding_v4` child gets no `agent_*` collaboration tool; `coding_v3`/`coding_v2` see neither the task board nor `agent_list`. Spawn receipts and `SubagentSummary` add `name`, `workspace` and (`agent_list` only) `owned`; `run_state` shows `name=`.
- **feat(subagents)**: `agent_send` is direction-neutral within a chat: a root messages a child, while a `coding_v5` child messages the lead (`lead`, `root` or its creating root's run id) or a sibling; the sender is inferred from the live caller. Child-to-lead mail waits in the chat's durable inbox and is delivered only to a live root at its next step boundary as typed `subagent_lead_messages` JSON (safe code `subagent_lead_messages_received`, at most eight per boundary), never creating a run or user turn; a root parked in `agent_wait` wakes early and reports `pending_lead_messages` without consuming mail. Sibling messages keep `untrusted_subagent_messages` with an additive `from: {kind, agent_id, name}`; root follow-ups carry `from: {kind: "lead"}`. Self-sends fail `subagent_self_send_denied`, child `agent_spawn`/`agent_wait`/`agent_cancel` fail `subagent_depth_denied`, and cross-chat, cancelled, attempt-limit and queue refusals keep their named codes.
- **feat(host)**: Three user subagent routes join the public contract (74 HTTP routes in all, 44 under `/agent/v1/*`): `POST /agent/v1/runs/{runId}/subagents/{agentId}/interrupt` (200 `{interrupted, detail}`, soft Stop turn; `interrupted=false` is an accepted no-op when the attempt is already terminal), `POST .../{agentId}/message` (202 `{accepted, message_id: "user_<32hex>", author: "user", delivery: "queued", detail}`; body `{message}` 1–65,536 characters, stored in the existing inbox) and the read-only `GET /agent/v1/runs/{runId}/subagents/tasks` (chat task board with `status`/`owner`/`unowned`/`ready`/`limit`/`cursor` filters; no mutation verbs). The typed Client adds `InterruptSubagentAsync`, `SendSubagentMessageAsync` and `ListSubagentTasksAsync`.
- **feat(gui)**: The subagent composer accepts a durable user follow-up and offers separate **Send follow-up**, **Interrupt turn** and **Stop** actions, each with distinct copy and automation names; the follow-up box clears only on acceptance and is disabled with a specific placeholder when the child cannot take a message. The side-panel list view adds the read-only **Shared work** task board (subject, status, owner/Ready/Blocked by, scopes, overlap warnings, local timestamps; 100 per page up to the 256-task cap; a failed read fails only the panel). A `shared workspace` role-label suffix and **Shared workspace** run-details label mark a child working directly in the parent workspace. No child approval or apply control is added.
- **feat(subagents)**: `agent_spawn.workspace=shared` lets a coding child outside Plan work directly in the creating root's workspace under the same canonical root and policy snapshot instead of a private copy (schema v49). A shared child needs no Git, allocates no worktree and freezes no change set, writes immediately under the parent policy ceiling and cannot be applied: `agent_apply` refuses it with `subagent_apply_shared_workspace` (deterministic deny before journal work). The default stays private; under Plan `workspace=shared` is accepted as a no-op on the read-only child and `workspace=private` is refused.
- **feat(subagents)**: Soft interrupt (the user-only `POST /agent/v1/runs/{runId}/subagents/{agentId}/interrupt`, WinUI **Interrupt turn**; no model-facing `agent_interrupt` tool) ends only the current attempt as terminal `Interrupted` with code `subagent_interrupted`, leaves no child or family cancel tombstone and still counts toward the three-attempt limit. The attempt publishes its ordinary non-applyable terminal result row; queued or new follow-ups continue the child in a new attempt under the same workspace, policy and pin. Terminal Stop (`POST .../{agentId}/cancel`) keeps its permanent tombstone; the two actions are separate buttons with distinct copy.
- **perf(gui)**: Opening an existing chat no longer re-reads the run list three times or replays a long run's whole event log just to restore usage. History, activation and the single run listing start together; that listing feeds replay, usage and adoption (adoption re-reads only for a terminal snapshot so a run started elsewhere is still adopted). Usage restore reads the trailing 128 durable events with a full-log fallback, and the session-reference title listing loads only when a persisted prompt carries a `@session:` mention (including older pages fetched later). Retained steers, usage, preset and advisor reads run together after the transcript is painted.
- **perf(gui)**: Startup no longer builds the Log, Diagnostics and Customize pages before the chat surface exists; each cold view is created on first navigation, and hidden views no longer begin their refresh timers or first reads while inactive. The sidebar's first page starts as soon as the Host session exists, overlapping construction of the chat and settings views.
- **perf(gui)**: The Host now starts before the window is composed, and the shell awaits that one prestarted attempt instead of spawning it later. The welcome overlay lifts only after the first sidebar page has been applied (or failed), so the shell never reveals an empty session list while `/sessions/page` is in flight. The Settings provider catalog, credential scan and local-model probe attach only when Settings first opens; the chat surface no longer waits on those multi-second reads at startup.
- **perf(host)**: The Harness schema integrity probe (`PRAGMA quick_check` over the whole database plus shape checks) runs once per process and is shared by startup health warmup, recovery and the first business stores (`SessionStore`, `SettingsStore`, `ActivityLogStore`). The first `/settings` and `/sessions/page` requests no longer each rescan the full database; only an unavailable or faulted probe is retried.
- **perf(client)**: A descriptor carrying the bearer this starter generated proves the Host it just launched is ready, so attach skips a second loopback health round trip for owned Hosts; polling checks every 50 ms and backs off to 200 ms while a present descriptor is unhealthy. The readiness probe client bypasses system proxy discovery for loopback.
- **fix(harness)**: Steers sent while the model writes the final reply continue the run again. The deliverability probe at the complete decision ran while the current step's `model.step_started` was still open, so it was false and the final reply ended the run; the probe now ignores only the named in-flight step and still withholds a steer when an older orphan step or unmatched tool call blocks delivery. A real SQLite-store integration test now covers the flow.
- **fix(harness)**: A `run_version_conflict` during pre-refresh decisions (R1/R2/R3), model-repairable recovery, context-overflow recovery, or an exhausted provider-transient failure retry now closes the started step as suppressed and redrives the pass as `run_changed_during_generation` instead of escaping as terminal `run_commit_conflict`; ordinary provider failures keep their named codes.
- **fix(harness)**: A checkpoint observation flushed late with an earlier Order keeps its pre-image. The recorder now compares against the earliest stored first order before deciding a path is already captured, so rewind no longer turns a recoverable pre-image into `checkpoint_unavailable`.
- **fix(acp)**: Held and steer-continued replies are delivered once by pairing durable and transient text on the model step id, so an interleaved narration neither duplicates a paired sentence nor suppresses a later reply with the same text. ACP reads the durable `assistantstep/json` text and treats an audit-only or unreadable payload as no text instead of failing the prompt.
- **fix(approvals)**: "Allow once" on an external-directory approval is genuinely single-use: the Host forwards `allow_once`, the Broker authorizes only the exact canonical target and registers no session folder grant; only an explicit `allow_session_directory` or `allow_always` grants the folder. Execution root selection honors the exact external target named by the policy decision for that call, so an approved external read/write executes without a folder grant and a durable project folder rule works in a new session.
- **fix(broker)**: Legacy policy rules naming `files.read`, `files.list` or `help.docs` match their modern operations again. `PolicyContextFactory` derives the operation of `read_file`/`read`, `list` and `help`, and the alias table has direct rows for `list` and `help`.
- **fix(client)**: Attachment staging holds canonical handle-backed leases on `.ru/attachments` and rejects junction or symlink components and reparse-point entries before writing, pruning or deleting, so a redirected staging folder cannot act outside the workspace.
- **fix(host)**: Internal subagent runs and sessions are no longer readable or mutable through client routes: run, activity, event and payload reads return `409 subagent_read_only`, while preset/advisor and `session_preset`/`session_preset_restore` targets on an internal session return `404 session_not_found`.
- **fix(host)**: Durable SSE envelopes are validated by field name instead of raw substrings inside values, and an unrepresentable envelope fails loudly without advancing the cursor. Live SSE streams are linked to host shutdown, so `/host/shutdown` closes them and releases their hub leases promptly.
- **fix(gui)**: Pressing Stop while a run is still being created no longer leaves the controller busy forever: the pending create's transport token is cancelled without changing run ownership, and a failed or cancelled create releases the busy latch. A stale-session recovery now rebinds the accepted draft to the recovered session, so the retry clears the composer and cannot be sent twice.
- **fix(gui)**: Declining workspace trust keeps the accepted prompt ahead of anything typed or attached while the card was open instead of dropping it: text merges with a newline, sent attachments stay first, live inline references shift, and the declined notice appears. A refused session switch restores the previous sidebar row and leaves the requested workspace and sidebar state untouched; the command palette and new-draft paths use the same acceptance gate.
- **fix(gui)**: Presented-file rows now offer a focusable, named `Open` action (the header tap ignores it), and the message rail is keyboard-operable with a focus ring and live announcements. Image previews re-check session ownership after the full-size read; the activity row's typography subscription follows load/unload, replayed-image tracking is pruned, and the reasoning-preview handler is detached on dispose.
- **fix(gui)**: Copying a tool image flushes the clipboard before releasing its stream and ignores a copy that finishes after the viewer closed; the preview and change-list copy-path handlers catch a busy clipboard. The sandbox renderer's picture cache is now bounded by 64 MiB as well as 64 entries.
- **feat(gui)**: Image thumbnails attached in the composer are clickable and open the same full-size attachment preview as sent images.
- **style(gui)**: The image attachment preview is now frameless: the picture fits the window with no title, scrollbars or footer buttons, and a single X in the top-right corner closes it (Escape also closes).
- **fix(gui)**: A reopened chat's hydrated image thumbnail can no longer vanish while its "N images attached" label disappears. Restored user bubbles add the loaded thumbnail to the existing `Attachments` collection after the row is on screen; `ChatMessageItem.HasAttachments` only raised `PropertyChanged` when the collection reference was replaced, so a bubble realized before hydration kept its attachment row collapsed while `MissingImageCount` fell to zero and hid the count label. The flag now follows collection changes too, so the image appears as soon as hydration finishes.
- **fix(gui)**: Creating or opening a new session while another session is running no longer shows the running session's context window on the new session's meter. A session switch detaches the outgoing run before the new session id is activated, so the meter was scoped to (no run, old session) and then to (no run, new session); comparing only the null run ids returned early and kept the old reading (percent, token counts and breakdown). The on-screen conversation is now part of the scope identity, so the new session starts from its own empty history and fixed-prompt baseline.
- **refactor(gui)**: The Meteor (Dark Meteor Shower) theme is removed from Settings, the theme toggle, the preference store, the theme palettes and the chat backdrop; a stored `dark-meteor` preference resolves to plain Dark instead of resurrecting the theme. Light, Dark and Nebula remain selectable.
- **fix(harness)**: A model step whose result was suppressed because the run changed during generation now records its closing `model.step_completed` event (`suppressed`, audit-only). The durable step boundary treats any `model.step_started` without a match as a step still in flight, so one suppressed step left it closed for the rest of the run: pending steers and subagent inbox messages were never delivered, while a waiting steer kept turning every later final reply into narration instead of finishing. The completion check now also requires a pending steer to be deliverable before a final reply becomes narration.
- **fix(harness)**: The recovery-note window now anchors on the run's own durable event sequence (`NewestRunLocalSequence` on the context snapshot) instead of the largest entry sequence. A continued subagent whose renumbered inherited base exceeds the 512-event window no longer drops its own notes from the count, which had disabled the per-case caps and let a hold loop run to the global note cap.
- **fix(cli)**: ACP delivers a held or steer-continued reply once: the durable `model.step_completed` text and the narration row carrying the same sentence are matched and sent once instead of both becoming `agent_message_chunk` frames.
- **fix(subagents)**: A continued subagent attempt no longer inherits the previous attempt's `[HARNESS RECOVERY]` or `[REPETITION GUARD]` notes; it starts with a fresh bounded note budget, as a native root continuation does.
- **fix(client)**: Failure and retry copy now name `model_reported_blocker`, `model_content_filtered` and `model_reply_error` instead of showing the raw code.
- **fix(harness)**: An over-limit final reply is truncated-recovered at most three times again. Synthetic host references the context source appends on every load (`base:active-skills` workflow and omission entries, runtime snapshots) no longer end the consecutive-note count, which had let the truncation hold retract the reply up to the 24-note window cap instead of failing with `model_output_truncated`.
- **style(gui)**: The default Dark theme is now the Graphite palette: sidebar `#0D0E10`, canvas `#151619`, surface `#24262C`, raised/accent-soft `#30333B`, line `#3A3E47`, ink `#E3E5E9`, muted `#9DA3AE` and accent `#7AA2F7` with hover `#93B4F9` and pressed `#5F87DB`. Semantic colors, Light and Nebula are unchanged. Dark dropdown, menu and flyout rows on Surface step to Raised for hover and Line for press, on-accent text and glyphs stay canvas-dark, stock control resources reuse the `Ru*` color tokens, and the embedded terminal defaults to the same palette.
- **fix(gui)**: Chat scroll follow now needs explicit reader intent: a small upward scroll, scrollbar/touch drag or Up/PageUp/Home detaches it, while clicks and wheel-down at the bottom leave it alone. `TranscriptScrollController` owns follow, tail pin and reading anchor; one `CompositionTarget.Rendering` loop uses frame-rate independent exponential interpolation (60 ms), releases on bottom/session/dispose, jumps directly on session open or animations off, pauses while text is selected and preserves the reading anchor for Load earlier; message rail, older activity and history paging keep their explicit stops.
- **fix(gui)**: Streaming code cards are reused when the same block position keeps the same language. Wrap, line numbers, horizontal scroll and selection survive new text because the card updates only the changed tail of its inline tokens; picture, choices, math and language transitions rebuild the block so the final render matches a one-shot render.
- **fix(gui)**: A code card now keeps updating while its fence is still open. Markdig reports an unclosed fenced block's span over the opening fence alone, so the block's render key stayed unchanged as code lines arrived and the reused card waited for the closing fence; an open fence now keys its growing tail, so live updates keep wrap, line numbers, horizontal scroll and selection.
- **perf(gui)**: Activity-row shimmer now prototypes a Composition gradient masked by the label's rendered glyphs (`CompositionTextShimmer`: a translating 17-stop aurora gradient over the existing 0.65 s period, with the TextBlock as mask through a `CompositionVisualSurface` and no UI-thread timer). The legacy 40 ms timer/gradient-brush code stays and falls back when setup fails; the thinking preview (fixed 360 px span) and session-title wave keep the existing shimmer pending visual acceptance, and reduced motion keeps the static ink/info tint. Message-rail `LayoutUpdated` attaches only while visible, document-preview exits early when hidden/inactive, and the title-bar handler unsubscribes on close.
- **perf(harness)**: Deleting a long session no longer stalls seconds in SQLite. Schema v48 indexes the child-side foreign-key columns checked for RESTRICT references and cascades during run and session deletion (`agent_events.payload_id`, `agent_payloads.run_id`, the conversation outbox, context compactions, and subagent messages/results/waits). On the local app database, deleting a long session's runs/events/payloads dropped from ~3.5-6.7 s to ~0.07-0.15 s while deleting the session row itself stays ~2 ms.
- **fix(subagents)**: Coding `agent_spawn` works in workspaces with deep tracked paths again. Ru's state prefix (`%LOCALAPPDATA%\Ru\subagent-workspaces\snapshot_<32>\agent_<32>\`) plus a repository path could exceed Windows MAX_PATH, so worktree materialization (`File.Copy`), result change-set collection and worktree cleanup failed on those paths even with system long paths enabled; all three now use extended-length paths. Collection failures that used to surface as `subagent_result_capture_failed` now complete, and a spawn failure after reserving its allocation reports the original error instead of masking it as `subagent_preparation_incomplete`.
- **style(tui)**: Activity rows read left to right again. Tool rows no longer pad a fixed action column, so a command sits two spaces after `Ran`; metrics such as `+12 −4`, line counts and durations sit inline after the target instead of flushing to the right edge. Failed rows drop the `failed · exit N` suffix and bare exit-code reason lines, keeping only their red paint and concrete reasons; the live row drops its cumulative tool counter (plain output keeps its counters).
- **style(tui)**: Trimmed redundant TUI chrome. Queueing a prompt no longer adds a `prompt queued` feedback line (the footer's queue count already reports it), approving a tool no longer writes an `approved · …` transcript note while denials stay, and the standing `ctrl+p commands` hint appears only on the empty welcome screen. The composer's effort slot reads `Default` when the model offers no reasoning level or only one, and pending attachment counts plus attach/detach notices no longer appear in the hint row (the composer preview remains).
- **fix(tui)**: The session picker and line-mode `/sessions` list now hide every session with `message_count = 0`, so `/new` or entering the TUI never leaves a blank "New Session" row on screen. The Host's default session title and the TUI's projection of the legacy `"Cuộc trò chuyện mới"` title are now English (`"New Session"`), matching the desktop draft placeholder. Explicit `/sessions id:<id>` still opens an empty session by id; active runs, populated chats and GUI drafts are untouched.
- **fix(tui)**: Empty "Cuộc trò chuyện mới" sessions no longer pile up across TUI launches. When the lazily created session's first prompt fails before the Host accepts a run, the CLI best-effort deletes it with `DELETE /sessions/{id}?if_empty=true` and clears the local binding only when no run POST was attempted (so an uncertain create cannot drop a live chat). A fresh TUI also sweeps empty `client_source = "cli"` sessions left by earlier processes, bounded to 32 deletions and never touching GUI drafts, populated chats, active runs or forks. `SessionApiClient` now exposes the conditional cleanup call; tests and TUI documentation are updated.
- **style(tui)**: Floating panels (pickers, help/documents, slash dropdown, approvals, questions, todos and the composer frame) now use a neutral dark gray fill (`#262626`) instead of the blue-green tint (`#192020`), keeping the contrast against the `#141414` terminal surface while removing the colored panel background.
- **refactor(tui)**: Removed `/browser` and `/tasks` from terminal chat. Both are gone from the command catalog, help, slash dropdown, command palette and completion, and the removed-command guard rejects them before attachment admission, paused-queue control or custom prompt-command lookup. The dedicated task-control lane and `ChatTaskWorkflow` are removed, and `/browser` no longer writes the persistent browser-profile setting; keep browser sign-ins through **Customize → Plugins → Keep browser sign-ins**, and inspect or stop background tasks in the desktop app. The Host's typed `/tasks` command channel and headless CLI command adapter are unchanged. Tests and TUI documentation are updated.
- **fix(gui)**: Reloaded chats no longer expose raw `@session:<id>` mentions in sent user bubbles, and a referenced chat now appears as a designed inline mention (`@Hello em`: link-coloured, semibold, underlined and clickable to open the source chat) both live and after reload. The Host keeps canonical mentions in durable prompts so later runs and native continuations resolve the same sources; `SessionReferenceDisplay` maps them to readable titles and drops unknown ones, while plain `Content` still backs Copy and the rail preview. Only the user bubble enables those links, never assistant Markdown (ADR 0071 amendment).
- **feat(gui)**: The `@session` composer picker is now a compact one-line list like the slash menu — chat titles only, without the header, quota pill, `@` badge, workspace/time line or dimmed rows — with the key and limit hint kept in its footer. Referenced titles in the message read as clear inline links: a soft accent tint and a two-pixel accent rule instead of a faint hairline, with danger tone for warnings. The overlay now adds the TextBox's border and padding to measured character rectangles and groups them by stable line centre, so the tint and underline stay aligned across kerning, wrapping, text scaling and scroll (ADR 0071 amendment).
- **feat(gui)**: Composing `@session` no longer requires copying a 32-character id by hand, and the desktop composer never shows one. Typing `@` opens a searchable picker of other chats with a stored exchange, anchored above the composer, sized to the available space and driven by the arrow keys with Enter or Tab to choose and Escape to dismiss; no button is added to the composer. Choosing a chat replaces the `@query` with that chat's title inline in the sentence at the caret, underlined as a plain link in the message itself: there is no separate `Referencing` row, capsule, badge, hover detach button or raw id. Clicking the title opens its source chat; typing around it keeps it linked, Backspace just after it or Delete just before it removes the whole link and one adjacent space, and editing through the title detaches its id. A self, unavailable or fourth distinct referenced chat becomes a red-underlined inline warning with a tooltip before Send. Drafts, queued turns and declined sends hold the readable inline titles with structured spans. Canonical mentions enter the Host prompt only at send or queue time, replacing each valid title in place so the question keeps its word order and a leading `/skill` command still works. A pasted `Copy reference` mention becomes an inline title link immediately, with a neutral placeholder rather than a raw id while an unknown title is looked up; unknown chats resolve to `Chat unavailable`. A message with inline references is queued as the next turn when a run is in hand because steers do not resolve references. **Reference in new chat** places the title link at the caret in a fresh draft and never sends by itself. Session titles ignore canonical mentions and read as the typed question (ADR 0071 amendment).
- **feat(docs-site)**: Search now focuses on public landing pages. Unique titles, descriptions, Open Graph fields and accurate JSON-LD (blog dates, release version, breadcrumbs) cover the cover, overview, download, guides and blog; ADRs and internal reference pages stay crawlable as `noindex, follow` and are removed from `sitemap.xml`/`.gz`. Search metadata for shared documents lives in `docs-site/seo.yml`, optional GSC/Bing/Cloudflare Web Analytics ids come from repository variables, and generated `_headers` cache only content-hashed assets for a year.
- **docs(blog)**: Added the Windows coding-agent buying guide and a BYOK explainer, and expanded the Ollama/LM Studio setup post into a full local-model guide with tool-support, context-window, GPU-fit and troubleshooting steps. The documentation hub now links the buying guide.
- **docs(blog)**: Added a What is a coding agent explainer and a 0.1.8 Preview release article, and refreshed the VRAM guide with 8/12/16 GB lookup guidance; older release notes now link forward to 0.1.8.
- **docs(blog)**: Added a permission-modes guide for AI coding agents and refreshed the model-fallback post for 0.1.8 with practical selection guidance and the updated date; guides and pillar posts now link the new article. The PC permissions post now documents the 0.1.8 background computer-use default and its limits.
- **perf(docs-site)**: The cover no longer loads Material's CSS, palette, bundle, manual stylesheet or Google Fonts. It is a standalone document with a minimal reset, its original landing/ru-app/cover styles, and self-hosted versioned Inter and JetBrains Mono variable fonts (SIL OFL) that `_headers` caches for a year. Below-fold React islands are imported only when near the viewport or focused; the replay scripts are deferred and autoscroll no longer forces a synchronous layout. Local mobile Lighthouse: performance 59→99, FCP 4.2→1.5 s, LCP 4.6→2.0 s, TBT 570→0 ms, CLS 0, DOM 880→605 elements, transfer 864→287 KiB on an uncompressed Python preview server; manual pages keep the Material theme and Google Fonts. Website privacy policy updated for the self-hosted cover fonts.
- **refactor(gui)**: The message rail's view state moved out of the WinUI control into a WinUI-independent `MessageRailPresenter`: the clipped 10-tick window, manual scroll offset, viewport-follow latch, pointer hit testing, tick placements and preview-card placement are now unit-tested without XAML, including wheel scrolling, viewport re-sync and edge clipping. `MessageRailControl` only creates tick shapes and hosts the card, and the old tick-index policy helpers left over from grouped ticks are removed.
- **feat(gui)**: The message rail no longer compresses a long transcript into a dashed 4 px column. It keeps the existing 8×2 px ticks at 10 px pitch and draws only a rolling window of the 10 newest messages up to the viewport: at the bottom that is the 10 newest messages, and scrolling the transcript slides the window to older messages while the rest stay hidden until reached. The rail window itself is scrollable: a mouse wheel over the ticks scrolls its tick content through history 45 px per notch in a clipped viewport without moving the transcript, updating the preview card as ticks pass under the pointer; any transcript scroll, and clicking a tick, snaps it back to the reader. Visible ticks still brighten and the trailing one is emphasized; the hover preview, click-to-jump and 28 px gutter are otherwise unchanged.
- **fix(gui)**: WinUI spell checking is now off on every GUI text box rather than only the message composer: the question answer box, subagent composer, settings and custom-provider fields, searches and filters, instruction editors, command palette, preview page field and dialog-created skill/plugin inputs no longer underline Vietnamese, other languages or code as misspelled. The implicit `TextBox` style in `App.xaml` carries the default so new text boxes inherit it, and the editable font-family pickers use a spell-check-free ComboBox text style.
- **fix(gui)**: The turn summary header draws the terminal kind as the literal monospaced `>_` prompt in the same font and optical size as compact activity rows, instead of the heavy boxed CommandPrompt glyph; finished recaps keep the same minimal mark.
- **fix(gui)**: The transcript no longer draws the separate three-dot typing placeholder under the active `Thinking` activity row; the pulsing `TypingDotsControl` and its unused `ShowTypingDots`/`ShowContent` model properties are removed.
- **fix(gui)**: The context meter now shows a context budget during a freshly started run. `CreateAgentRunResponse` arrives before the provider pin resolves and carries no `context_window_tokens`, so the meter treated the retained run as having an unknown window (`Context size unknown`) until the run finished or was reloaded; it now falls back to the selected model's catalog window while the run has not published a pinned window, keeping the pinned window authoritative whenever one exists.
- **feat(agent)**: Bundled tool documentation and the `help` tool are upgraded together: `agent-tools.md` gains a 32-row tool quick reference plus a guide to bundled docs, while `help` now accepts optional `doc_id` and `section` selectors, scoped searches, full-section `content` results for direct lookups and exact-heading queries, opening-section document browse, a 64 KiB output cap, and synchronized schema/golden contracts and docs tests.
- **perf(runtime)**: Prepared provider requests are encoded once; the same UTF-8 bytes feed the wire-size bound, SHA-256 receipt and `RequestContextEstimator`. The estimator walks JSON token ranges with `Utf8JsonReader` instead of re-parsing the JSON and allocating every message and tool block through `GetRawText()`, so pre-provider request preparation no longer repeats full-body scans as context grows.
- **feat(providers)**: Official OpenAI Responses and Chat Completions endpoints (`https://api.openai.com:443`) now receive a stable opaque `prompt_cache_key` derived from a one-way hash of the pinned protocol, backend and session, so later turns keep their prompt cache shard. OpenAI-compatible gateways receive no new field.
- **feat(diagnostics)**: Client-side time-to-first-visible-token is measurable end to end. The desktop emits `RuAgent.Gui.Performance` histograms for submit-to-accepted, accepted-to-first-delta, first-delta-to-text and submit-to-first-text and writes one numeric `[ttft]` trace line per completed turn without prompts or ids; the Host adds a `RunAccept` phase. Provider snapshot resolution now starts at run-drive start and overlaps workspace coordination and context loading with the same in-flight snapshot the runner awaits.
- **fix(gui)**: The first streaming reply text renders at full opacity immediately with a short 80 ms lift instead of fading from invisible over 140 ms, so the first visible token is readable on its first frame.
- **fix(gui)**: The empty-chat workspace menu now lists the sidebar's workspaces first, then the `Add workspace…` action, and only then the `No workspace` option; the hairline separator is omitted when there are no saved workspaces.
- **fix(gui)**: The subagent detail panel no longer draws the `Result N · status` caption below the transcript or the `role · status · duration` and `provider · model` lines in its header; the title, multiple-result selector, task details/export and read-only composer remain.
- **fix(agent)**: Ordinary JSON objects, arrays and fenced code (including ```` ```json ```` answers without tool-envelope fields) now stream from the first delta instead of being held until the model step completes; only tool-keyed or `<tool_call>` candidates wait for validation, and malformed tool-keyed selections still fail without leaking markup.
- **chore(deps)**: Pin YamlDotNet 18.1.2 instead of 18.1.0. NuGet audit flags 18.1.0 as high severity (GHSA-r5w3-c3gf-w53h, CVE-2026-142212: recursive node hashing can exhaust the stack); warnings-as-errors turned that audit warning into a failed restore and blocked the desktop release build.
- **fix(gui)**: A line-addressed `read_file` activity now shows the line range actually returned (e.g. `L40–59`) on the individual read row and in an expanded read/list group's detail lines, instead of dropping it because the row carried `start_line`/`line_count`; the grouped `Read N files` header stays range-free and a zero-line page shows no range.
- **feat(gui)**: Consecutive completed `read` and `list` rows in the activity feed fold into one summary row at the first row ("Read 3 files", "Listed 2 folders") instead of showing a separate row per target. The summary header is a fold toggle (also toggled by tapping the line): opening it lists every original row, each with its own activity glyph, verb, subject and line range, in the inset block under the summary; the open state survives rows joining the group and clears when the group dissolves or the transcript is rebuilt. The count is distinct target names in the run, durations fold into the header and its subject/meta clear; running, waiting, failed and image-bearing rows, `help` docs and `glob` searches stay visible and break the run. The fold is derived on every reconcile and applies to live, replayed and subagent transcripts; the following rows keep their data for history and rebuilds.
- **fix(gui)**: The message composer no longer runs WinUI spell checking, so Vietnamese and other multilingual or code-heavy prompts are not marked with red squiggles. Wrapping, drafts and slash commands are unchanged.
- **fix(gui)**: A failed tool or activity row is now the only red line for that failure. The turn's shared summary header keeps its normal tone when the turn still answered and only names how many failed (`· 1 failed`); it takes the danger tint only when the turn itself failed. The failed activity row keeps its existing red verb, glyph and exit badge.
- **fix(gui)**: Returning to a running session after switching to another or a new chat keeps its activity live. The model step's `Thinking` row and preview line appear while the model is still thinking instead of only once the step finishes; the first reasoning preview recovers a missed Started row, a newer live row or the durable step completion settles it, and a run that ends before adoption reloads from fresh replay. Reopened segmented replies stream into a live tail, a running terminal reattaches its output, and a sidebar group no longer hides a running or waiting background session behind its five-row cap. A running tool row is never settled this way, so parallel tools are unaffected.
- **fix(host)**: Replaying a run still in progress now includes the model step's Started `Thinking` row, with no invented duration or reasoning, so reopening the session mid-step shows what the model is doing. Completion replays the same activity id as a completed row; terminal, parked and waiting runs keep their settled replay.
- **feat(agent)**: `grep` takes `context_lines` (0–10) to return the lines around each content match as `before` and `after`, so the model no longer needs a separate read to see them; context pages stop early under a 3 MiB result budget with `next_offset`. `output_mode` `files` or `count` lists matching files once or counts their matching lines per file; both page by file, a count cut short by the time or regex bound carries `partial: true`, and the TUI and desktop rows count files for those modes. Positive `context_lines` outside `content` is refused as `context_requires_content_mode`. An empty page now says whether the offset is past the available results or files were skipped instead of claiming the query matched nothing. Out-of-range integer arguments get field-specific repair hints, and an invalid regex now suggests escaping it or sending `is_regex=false`.
- **feat(gui)**: Errors and composer messages appear in the conversation instead of a status line above the composer. A rejected attachment, a full queue or a slash-command hint is a muted notice at the end of the transcript; a newer one replaces it while it is still the last row, and it leaves when it no longer applies. An empty chat keeps its welcome screen and shows the message under the greeting. A send that fails writes its reason into the red reply instead of the generic line, and a failed run with no reply adds one red notice. Notices stay where they happened across a reload, are not saved to history and do not count toward the context meter.
- **feat(gui)**: The composer's slash menu shows the rest of the highlighted command as faint ghost text after the caret, so what Tab will complete is visible before it is pressed. It follows the arrow-key highlight and disappears once the name is complete or arguments are typed.
- **ci(docs)**: The website build on Cloudflare Pages now reads the newest release with the workflow token. Unauthenticated, the GitHub API refused it with a rate limit, so the download page offered only a link to the Releases page instead of the installers and their SHA-256.

## [0.1.8-preview.1] - 2026-12-19

Upgrading from 0.1.7: computer use now works in the background by default, so a call that relied on taking over the desktop must pass `mode: "foreground"`; every subagent is detached, and `agent_spawn` no longer accepts `detached` or `detached_request`; the subagent detail no longer offers **Review changes** (the Host's read-only changes route stays for HTTP clients).

- **fix(harness)**: A run cancelled while it resumed an approved call (or the calls left after an `ask_user` answer) now ends cancelled. The cancel stops the run's tools before it commits, and the resumed call that failed as they stopped could settle first, ending the run as failed with `retained_approval_resume_failed`. While a cancel is in flight, the resume and the runtime drive now wait for it (at most 30 seconds) before settling a failure.
- **chore(repo)**: Legacy cleanup, batch 3. The Host no longer sets `RU_AGENT_BROKER_WEB_REQUIRE_APPROVAL`, which nothing read; whether a web call needs approval stays the permission policy's decision. `broker_gateway_unavailable` now says Ru's execution authority is not available and to restart Ru, instead of asking the user to start a broker that no longer exists as its own process. The Python runtime boundary check labels product files `product` instead of `legacy`. Comments and docs no longer describe the retired worker protocol or the Phase-1 tracer, and the architecture, route matrix, RPC and subagent docs no longer list a run reconciliation surface the Host does not have.
- **fix(harness)**: A run whose Auto-compact trigger sits close to its fixed prompt no longer summarizes every step. A compaction the request does not need in order to fit now waits three model steps after the latest checkpoint, so the request may stay above the trigger for up to three steps; a required compaction never waits. An optional checkpoint that fails leaves a run note with its code and is not tried again for three steps; before, it was retried every step, two model calls each time, without a trace. With a 50k trigger on a 1M model, the long benchmark task took 31 checkpoints (and 19 silent failures) in 66 steps.
- **fix(harness)**: A custom Auto-compact trigger now brings a long run's prompt back below it on a large-context model. Compaction kept a recent tail of 16% of the whole window, about 140k tokens on a 1M model, so with a 50k trigger it compacted only the oldest entry and the prompt kept growing past 140k. The tail is now priced against the budget the trigger implies, like the compaction targets already were. Automatic compaction (no trigger set) is unchanged.
- **test(benchmark)**: The coding benchmark can measure long runs. A new opt-in `long` suite holds `py-inventory-service`, a four-phase task with a one-hour deadline whose graders also check conventions stated once at the start. Trials record the run's pinned context window, count step endings, tool outcome codes and compactions, and list each request's prompt size; `--expect-context-window` fails a trial whose run pinned another window. The benchmark README explains how to bring compaction forward for such a trial (a custom Auto-compact trigger or a custom provider with a small window). The adapter keeps up to 5,000 events and 1,200 tool calls.
- **fix(harness)**: A final reply is no longer streamed, erased and written again after "Retrying after …" ([ADR 0074](docs/adr/0074-completion-checks-are-said-before-the-final-reply.md)). What the completion checks would hold a reply for (a failed tool call, source edits with no `purpose=verification` check since, open todos, a review after a repaired check) is now in every prompt as a `before_finish` reference, so the model can do it before writing the summary (the review after a repaired check still holds one reply). When a check still holds a reply (including the advisor recommendation), the reply stays on screen and in replay as narration, the step's code is `<kind>_held` instead of `<kind>_advised`, no retry row is shown, and the run continues below it. Notes, their limits and how a run ends are unchanged; truncated, filtered, empty and repeated-tool replies are still withdrawn.
- **feat(cli)**: Terminal UI polish. The `ask_user` question uses the same card as the other panels, the status row no longer repeats an open approval card, a cancelled turn is a plain note instead of a red failure, a failure without a cataloged cause drops its filler sentence, the header shows the context share as `24%`, and the turn duration prints only from five seconds.
- **feat(cli)**: A provider's model picker lists its models under the provider's name instead of printing the `models.dev:` id in a footer.
- **feat(cli)**: `/sessions` lists saved sessions newest first under Today, Yesterday, Last 7 days, Last 30 days and Older.
- **feat(cli)**: The terminal UI's panels have room and say less. Pickers, the command palette, slash suggestions, approvals and reports share one card with blank rows around the title and `esc` beside the title instead of a key-hint footer; pickers, approvals and the palette also keep a margin from the conversation. The value in use is a `✓`, a missing key is said once per provider, the session list shows only age (and the workspace when it differs), and approval choices name their scope without numbers; digits still select them.
- **feat(cli)**: The terminal UI's conversation is quieter. Successful tool rows lose their `✓` (added lines green, removed lines red, no `exit 0` or sub-second duration) and a failed row is red across. The turn footer shows only the duration, the chat footer only `ctrl+p commands`, inline code and list markers are grey, file names are no longer tinted, and a picker darkens the conversation behind it. A model's reasoning opens by clicking its `Thought` row; `Ctrl+O` and `Ctrl+Alt+Up/Down` are gone.
- **chore(docs-site)**: The website moved to https://ruagent.pages.dev. The old GitHub Pages address redirects each page to the same path there.
- **feat(docs-site)**: The website can also deploy to Cloudflare Pages, with its own site URL and opt-in AdSense on blog posts only. Both stay off until the repository variables are set. Adds a website privacy policy.
- **feat(gui)**: A subagent's composer shows its context window: the chat's meter and breakdown, read from the viewed attempt's pinned window and its last completed model request. The ring was drawn disabled before.
- **feat(gui)**: The session card's Subagents section lists every subagent by task with its state mark (needing attention first, then working, then finished) instead of a counter line and branch glyphs, and clicking one opens its conversation in the side panel. The narrow-window Subagents button and the Subagents tab drop their counters too; a failed refresh, preparation or an unloadable subagent is still named.
- **feat(gui)**: A working subagent can be stopped. While it is queued or working, the subagent composer's Send button becomes **Stop**, in the panel and in the main view; it stops only that child, through the same cancellation as the main agent's `agent_cancel` (new `POST /agent/v1/runs/{runId}/subagents/{agentId}/cancel`, [ADR 0022](docs/adr/0022-delegated-subagent-runs.md) amendment). The main run and other subagents keep going, and a stopped child cannot be continued. Users still cannot message a child or apply its result.
- **feat(subagents)!**: Every subagent is detached ([ADR 0045](docs/adr/0045-detached-background-subagents.md), amended): it keeps running after the main agent answers, belongs to the chat, and a later turn can wait for it, send it a follow-up, cancel it or apply its result. `agent_spawn` no longer has `detached`/`detached_request`, and `subagent_detached_user_request_required` is gone; if the Broker cannot retain the parent's policy, the spawn fails by name instead of starting an attached child. Permissions are unchanged: children gain nothing, still never get approvals, and an explicit stop, deleting the chat or exiting the Host still ends them. The model is told to wait for the results it needs and cancel the rest. The GUI and `/subagents` no longer label children `background`, and the GUI no longer shows "result ready", counts it in summaries or sends a "Background task finished" notification.
- **fix(broker)**: A detached subagent no longer fails with `subagent_delegation_denied` (or is denied its tools) once its parent's run lease closes. The Broker required the parent's chat to still hold a live lease before honouring the retained parent snapshot, which was only true when another run of that chat was open or it was the first chat the Broker served. The retained snapshot is dropped when the chat's session closes, so its presence is the check.
- **feat(gui)**: A user's message bubble takes at most 80% of the conversation column, so a long message still sits visibly on the right, in the chat and in a subagent's conversation alike. A subagent's conversation column now keeps the composer's centre whatever its rows' widths; before, a column of short rows centred on their own width and shifted sideways.
- **feat(gui)**: A subagent can be read in the chat's main view. Each row of the Subagents tab and the subagent detail's header have an **Open in main view** arrow; the row itself still opens the detail in the panel. The child's conversation and read-only composer then take the chat's place, without the panel's status and model header, on a column with the chat's own width handles (one width, shared with the chat), and the header becomes a breadcrumb, `workspace › session › child ⌄`: the session title returns to the chat and the child's title opens a menu to switch between the session's subagents. Escape returns to the chat instead of stopping the run. An approval, question or workspace-trust card brings the chat back, and the chat's composer, todos and Stop are hidden while a child is open.
- **fix(cli)**: The terminal UI's subagent strip and transcript lines show a child that completed or failed as finished or failed, instead of stopped, after its main run ended and the Host marked it canceled.
- **fix(gui)**: A subagent that finished before its main run ended says "The main run has ended" in its composer instead of "Cancelled subagents don't run again". The Host marks an ended root's children canceled, so the composer now checks the root first; which children accept a model choice is unchanged.
- **fix(gui)**: A subagent's conversation and composer use the main chat's column width, including a dragged width, and the composer keeps the chat's gutters and bottom spacing, instead of a fixed 720 px column sitting on the panel's edge.
- **feat(gui)**: An empty chat shows the composer in the middle of the window, under a centered greeting and with the workspace picker still above it. Sending the first message slides the composer down to its usual place, and a new chat brings it back up; with animations off it moves without sliding. With animations off the greeting also returns for a new chat, which it did not before.
- **fix(gui)**: Resizing a long conversation does less work. Dragging the column handles or the side panel's grip does one pass per frame over the rows on screen; the realized rows above and below follow once when the drag ends, and the rest of the history takes the width when it is shown, instead of every message being visited on every pointer move.
- **feat(gui)**: A subagent's detail ends in a composer drawn exactly as the chat's, for show: its message box never takes input and attaching, the context meter and sending stay disabled, since only the main agent messages a subagent, but its model and reasoning pickers (the chat's own model list and segmented reasoning panel) choose what the child's next attempt is pinned with (ADR 0022 amendment). The Host resolves the choice against the catalog of a provider with a stored sign-in when it is made and stores it (schema v46); a continuation is pinned with it instead of the previous attempt's model, while a running attempt keeps its pin. The choice sends the child nothing and is used only if the main agent follows up; picking the latest attempt's own model again drops it.
- **feat(agent)**: Every new run pin records its reasoning effort's name (schema v47, `agent_run_reasoning_efforts`; "default" for a model that publishes no levels), a subagent continuation copies it with the pin, and each subagent attempt reports it as `reasoning_effort`. The subagent composer's reasoning picker shows it instead of "Reasoning" when no choice is pending; attempts pinned before this report none.
- **feat(gui)!**: The subagent detail no longer offers **Review changes** (the read-only diff and **Copy patch** dialog): integrating what a child proposed is the main agent's. The Host's read-only `GET .../subagents/{agentId}/changes` stays for HTTP clients. New routes `PUT`/`DELETE /agent/v1/runs/{runId}/subagents/{agentId}/model`; the subagent row adds `pending_model` and each attempt its pinned `backend`. A cancelled child, one with no attempt left, or one whose root has ended without detaching it refuses a choice with a named code.
- **feat(gui)**: The right side panel can be dragged wider than 560 px: it now grows until the chat keeps 560 px, and a narrower window only clamps what shows, so the panel regains the chosen width when the window grows. The panel's edge brightens while it is hovered or dragged, and End sets the widest width the window allows.
- **feat(computer)**: A glowing border marks the window computer use works in (ADR 0073), after DeepSeek Harness's: every action or observation of a granted window lights it, violet in foreground mode and teal in background mode. It enters in two seconds, follows the window, sits under any window in front of it, stays out of screenshots and hit testing, and fades when the run releases the desktop or ends, on the stop hotkey, or 60 seconds after the last action. Control of the desktop, the agent cursor and the border now end with the controlling run instead of after the idle timeout. The agent cursor is smaller, about the size of the system pointer.
- **feat(cli)**: `ru agent acp` is an Agent Client Protocol (v1) server on stdio (ADR 0072), so a client that speaks ACP can drive Ru without a Ru-specific integration. It creates sessions, runs text prompts (with resource links), streams replies, the model's words beside tool calls and tool rows, and asks `session/request_permission` with allow once or reject only, naming the waiting command and why. A prompt that ends in an error cancels its run first. The preset and workspace trust come from its own flags; client MCP servers, images, a second prompt in a session, `ask_user` questions and reconciliation are refused or end the prompt with a named code, and a failed run returns its terminal code instead of following a model fallback.
- **feat(agent)**: A prompt can bring another session in as background with `@session:<id>` (ADR 0071). The Host takes a frozen copy of at most three sessions' user and assistant text, at most 64 KiB each, framed as untrusted context in the user role; a missing, internal or self reference refuses the run before it exists, and a model fallback reuses the same copies. The desktop session menu has **Copy reference**.
- **feat(agent)**: The root-only `present` tool shows the user one finished workspace file per call (ADR 0070). It checks the file exists without reading it, the transcript shows a Presented row, and the desktop app opens it in the read-only preview, never in its default application. The terminal UI and desktop also name `goal` rows.
- **feat(agent)**: Ru keeps a session goal (ADR 0069). The new root-only `goal` tool sets, completes or clears one objective of at most 500 characters when the user states or asks for one; the goal stays in the session's work state across runs, compaction and restarts, shows as its own `Session goal` line apart from the latest request, and never makes a run continue. `/goal` in the terminal UI and the desktop composer shows it, also after the run has finished. Runs pinned before this change do not see the tool.
- **fix(rpc)**: `session.get` keeps a thinking row's excerpt whole. It cut every replayed detail to 400 characters, and the Host names the stored reasoning only when it cut the excerpt itself (past 4,000 characters), so a reopened thinking row between the two showed its first 400 characters with no way to read the rest.
- **feat(rpc)**: `run.start` and `run.steer` take `images`, image file paths the bridge reads, checks and sends to the Host as attachments (a prompt may then be empty), and two bridge-local methods name them: `image.paste` saves the Windows clipboard's image and `image.check` checks a file. No image bytes cross the RPC, and the bridge does not check whether the model can view images: the Host still runs a text-only model and tells it the images are there.
- **feat(rpc)**: Settings a client's settings panel edits: `settings.get` reads the model fallback chain, both auto-compaction triggers, the web search provider (with the providers that have a stored key, never a key) and, given a session, its advisor; `settings.fallback.set`, `settings.compaction.set`, `settings.webSearch.set` and `advisor.set` each post exactly their own fields. A search key travels only with its provider, and a failed save answers with a fixed code and text.
- **feat(rpc)**: `session.get` answers `speed`, the output tokens per second of the session's newest timed model request (same thresholds as the CLI's `GenerationSpeed`), so a client can show it when the session is reopened.
- **fix(host)**: A reopened session shows each tool's own run time. A batch's completions are written together once every execution is done, so the replay measured each tool from its request to that shared write and showed nearly the same time for every tool in the batch. A completed execution now records how long it ran (`tool.execution_completed` carries it in `safe_count`, in milliseconds) and the replay uses it; runs recorded before keep the old measure.
- **fix(computer)**: Polish after a live run on Notepad. `inspect` lists `scroll_into_view` only for elements partly out of view (`perform` still accepts it). `wait` accepts `app` and reports `user_acted` for it without clearing the input check. The tool description now asks the model to write in a new document or tab instead of the user's open ones, and again says that `set_value` replaces the whole field and that `inspect` works without images.
- **feat(computer)**: Computer input notices the user in the app it works in (ADR 0068). If the user typed or clicked in an app since Ru last took a screenshot or inspect of it, input to that app fails with `computer_user_in_window` before anything is sent, in both modes; a new screenshot or inspect clears it and reports `user_acted: true`. The activity watch now runs whenever a run controls the desktop, so background input also fails with `computer_activity_unavailable` when the watch cannot report.
- **feat(computer)**: `inspect` lists what each element offers (`actions`: invoke, toggle, select, expand or collapse, scroll_into_view, set_range) with its state (`toggled`, `expanded`, `min`, `max`, `value`), and the new `perform` action runs one by name on an element id, in the background (`computer_operation_unsupported` when the element no longer offers it). `computer_window_minimized` now says when the user may have minimized a window to stop Ru, and the tool description asks the model not to press undo or redo in the user's apps.
- **feat(computer)**: Computer use works in the background by default (ADR 0067). Without a `mode`, `screenshot`, `inspect`, `click`, `scroll`, `type`, `key` and `set_value` with `app` reach that app's window without taking the user's pointer, keyboard or focus; `mode: "foreground"` is now explicit, and `move`, `drag`, `focus`, modifiers and key combinations without it fail with `computer_foreground_required` instead of taking over the desktop. Calls that relied on the old foreground default must add `mode: "foreground"`.
- **feat(computer)**: Foreground input waits for the user to stop typing or moving the mouse (500 ms, at most 2 s) and otherwise fails with `computer_user_active` before sending anything. Ru reads the user's input through Raw Input and tags its own; if that watch is unavailable, foreground input fails with `computer_activity_unavailable`.
- **feat(computer)**: `inspect` gives each element an id (`e12`) that lasts while the element exists; `click`, `scroll` and `set_value` accept `element` instead of coordinates and fail with `computer_element_stale` when it is gone. `changes: true` returns only what changed since that window's last inspect, and a foreground `screenshot` with `app` returns that window's crop and frames later pointer actions that name the app.
- **feat(gui)**: Icon and nav buttons without a surface (copy and rewind under messages, attach and context in the composer, the sidebar nav, session actions, close buttons, the document preview toolbar) now use Ru's own hover: one soft fill that fades in and turns the icon to ink, and a darker fill on press. WinUI's template washed them faintly, drew a hairline, and dimmed them on press as if disabled.
- **fix(gui)**: The "Edited N files" card no longer flashes as the pointer crosses its rows. The list's own hover and the button hover were drawn on top of each other with different timings; each row now shows one steady hover.
- **feat(gui)**: Suggested replies disappear once one is chosen or the user sends any other message, instead of staying on the reply greyed out. A choice that could not be sent brings them back.
- **feat(gui)**: An activity row now folds from anywhere on its line. Clicking the file name, the line counts or a command's duration opens the diff or terminal card, not only the icon beside the verb, and the fold chevron shows while the pointer is anywhere on the line.
- **feat(gui)**: A finished turn whose header turns red because a step failed now says how many: "Worked for 3m 35s · Edited 16 files, … · 1 failed". Before, a turn that still answered showed a red header with no reason.
- **feat(gui)**: The turn header no longer counts steps. A finished turn reads "Worked for 21s · Ran 2 commands" instead of "… · Ran 2 commands · 2 steps", and a running turn shows only its live line.
- **feat(gui)**: Inline code in a reply sits on a rounded fill, drawn behind the text so it stays selectable and wraps on its baseline.

- **feat(docs-site)**: The documentation site has a blog (`docs/blog/`), with first posts on prompt caching, local models, model fallback, project instructions, permissions and the 0.1.7 Preview. The cover links to it.
- **ci(winget)**: Publishing a release now opens a winget-pkgs pull request for each of `OniAntou.Ru.Desktop` and `OniAntou.Ru.CLI` with Microsoft's `wingetcreate`, pinned by version and SHA-256. It needs the `WINGET_TOKEN` secret and skips a package winget-pkgs does not list yet.
- **ci(docs)**: Publishing a release now rebuilds the documentation site from `dev`, so its download page offers the new release without a manual run.

## [0.1.7-preview.1] - 2026-12-13

- **fix(cli)**: The plain (non-TUI) chat view now serializes its own diagnostic writes. It runs work on the caller's thread, so two parts of the chat engine could write at once; this was harmless on the console, whose error stream is already synchronized, but corrupted any other writer it was given.
- **fix(browser)**: A browser that exits while starting now reports its last output reliably. Ru waited a fixed 150 ms for the output after the exit, which a busy machine could miss, leaving the failure without the browser's own message; it now waits for both output pipes to close, at most two seconds.
- **fix(rpc)**: `session.get` keeps an edit row's before/after preview whole. It cut every replayed detail to 400 characters, which left an edit preview that no client could decode.
- **feat(rpc)**: `run.usage` reads one model request's usage report and prices it at the catalog's current rates for the model it names, through the same `UsageCost` rules the desktop app and the terminal use; the cost is null when a rate is unpublished, never zero.
- **feat(rpc)**: `run.event` notifications from `agent rpc` now carry `approval_id` and `model_step_id` (both `null` when the event has none). An RPC client can answer an `approval.requested` event with `run.approve` without reading the run elsewhere, and tie a durable model step to its `assistant.delta` frames.
- **fix(cli)**: `/model` and the `model.list` bridge method no longer list the Custom endpoint while it still has the Host's default address (`http://localhost:8000/v1`), no key and is not the selected provider. Asking that unused port took about four seconds on Windows every time the picker opened. A Custom endpoint with its own address, a key, or selected keeps its group.
- **perf(host)**: The model picker no longer waits on a cold provider catalog. As the Host starts it loads, in the background, the model lists of the selected provider and of each provider with a stored key or sign-in (at most eight). Past five minutes `GET /models` answers with the last list that worked, marked stale, while one background fetch replaces it; run pinning and other catalog reads still wait for a fresh list. A Host on `RU_DATA_ROOT` or with `RU_CATALOG_WARMUP=0` does not warm up.
- **feat(rpc)**: `agent rpc` adds provider setup: `provider.list` (providers grouped as `signed_in`, `oauth` and `providers`), `provider.select` (checks and stores a key, then selects the provider), `provider.remove`, and a browser sign-in for the ChatGPT plan and OpenRouter split into `provider.signIn.start`, `.status` and `.cancel` so the bridge keeps serving while the browser is open. A key travels only in `provider.select`, and every failure after one arrives answers with a fixed code and text, never the Host's message.
- **feat(rpc)**: `agent rpc` adds `session.get` (the last 20 messages of a session, bounded for one frame), `model.list` and `model.select` (the providers and models `/model` offers, and saving one), and `reasoning.get` and `reasoning.set` (the selected model's effort, saved against the identity read). Changes apply to the next run. The TypeScript SDK exposes them as `sessions.get`, `models` and `reasoning`; they are not required in the handshake, so the SDK still works with older bridges.
- **feat(rpc)**: `session.get` also returns `turns`, the newest 12 turns with their tool and thinking rows in the live `agent.activity` shape and how each run ended, and `context`, the prompt tokens after the last model step and that run's context window. `agent rpc` adds `session.delete`, which deletes through the Host's own route and answers as deleted when only artifacts were left.
- **perf(providers)**: Anthropic-protocol models on OpenCode Zen and Go now mark the system prompt and the newest message block for caching. The gateway caches only marked requests: a Claude Haiku 5.5 run went from no cache reads to 82% of its input read from cache (the other models on that route were not measured).
- **perf(providers)**: Requests to `api.anthropic.com` now also mark the end of the system prompt for caching, beside the top-level automatic marker, so the tools and system prompt stay cached when the conversation history is rewritten (compaction, a native-continuation chain starting over) or one turn adds more than 20 blocks. Anthropic-compatible gateways are unchanged.

- **perf(context)**: A run no longer sends its runtime context snapshot again on every model step only because the `run_state` counters (model step, tool calls, visible transcript) moved. The new snapshot sat at the end of each request, so the provider's prompt cache missed it every step: on two measured OpenCode Go runs about 1–2.5K input tokens per step went uncached while each step added only a few hundred. The snapshot is now resent when its other content changes, after compaction, or once when a budget window is nearly full (fewer than an eighth of its steps or tool calls left), so the counters the model sees between those points can be stale. A new turn that continues the previous run natively now carries the runtime snapshots that run last sent, at their positions, instead of dropping them, so they no longer break the cached prefix of its first request (measured: step 1 of the second turn back to 93%). When the previous run itself continued a run natively, a new turn now carries that whole chain as it was sent, instead of re-rendering the older turns as text, so third and later turns keep their cached prefix too. The 256-entry and half-window limits apply to the whole chain; one that no longer fits starts over with a single-run continuation, missing the cache once (ADR 0049 amendments). Measured on a four-turn session: step 1 of turns 3 and 4 went from 45–49% to 95% cached.

- **feat(docs-site)**: The site's cover is shorter: the app window now appears once, in the hero, playing the recorded run with the Ask, Watch and Done steps in a row under it (the clickable scripted demo is gone). The "at a glance" row is dropped, the providers join "Built for Windows", and the first-task steps sit under the install cards. The browser tab shows Ru's app icon instead of MkDocs' default.
- **feat(gui)**: A new Nebula theme (Settings > Appearance): a navy palette with a moving night sky and meteor shower behind an empty conversation, showing through a translucent sidebar. The sky is drawn with Direct3D and goes away once the conversation starts. A background you chose in Appearance replaces it, Windows animations off shows it still and without meteors, and a machine whose graphics cannot draw it keeps the plain navy theme. The Meteor Shower theme is unchanged.
- **feat(gui)**: Desktop controls now wear Ru's theme instead of WinUI's defaults and the Windows accent colour: inputs, dropdowns (the chosen option has a check), switches, check boxes, the slider, progress, list selection, text links, unstyled buttons and the colour picker flyout; scroll bars are recoloured. Text and password boxes have Ru's right-click menu (the message composer and number boxes keep the system one, so spelling suggestions stay). Stock controls also use Ru's UI font and corner sizes. The theme's existing hover, switch and dropdown colours had never taken effect, because WinUI's own resources overrode them; they apply now.
- **BREAKING(upgrade)**: Upgrading to this release requires 0.1.6 first. The startup imports that carried data forward from builds before 0.1.6 are removed: provider keys stored under the Python build's `mini_gpt` service or the pre-models.dev `Ru` accounts are no longer copied, the `settings.json`, `sessions/*.json` and `activity_log.jsonl` files from before the SQLite store are no longer imported, and a harness key file in the format from before 0.1.0-preview.1 now fails with `harness_key_unprotect_failed` instead of being rewritten. 0.1.6 completed each of these on its first start.
- **fix(chat)**: The Host no longer removes `[search: …]`, `[APP_OPEN: …]`, `[VOLUME: …]`, `[[VTS: …]]`, `[[EMO: …]]` or `[[VOICE_PACE: …]]` from replies. These were private markers of the removed voice and VTube Studio surfaces; the cleaner still hid them, and an unclosed one cut off the rest of the reply both while streaming and in the saved message. The CLI now shows such text as written; the desktop app still hides a complete `[[VTS: …]]` or `[[VOICE_PACE: …]]`, and Activity previews still drop `[[…]]` runs.
- **chore(scripts)**: `install_gui_shortcuts.ps1` no longer repoints an old `Run MiniGPT Dev.lnk` desktop shortcut; it manages only `Ru Desktop App.lnk` and the repository shortcut.
- **fix(gui)**: The Activity Timeline now shows each conversation turn's text ("You: …" / "Ru: …") under a CHAT badge; every turn recorded by the agent harness used to read as the bare word "agent", and the Chat filter now hides those rows too. The Emotion and VTS filters, left over from the removed VTube Studio and voice surfaces, are gone. Rows those surfaces stored earlier (`emotion`, `vts_action`, `observation`, `observation_reaction`) still list, as plain rows keeping only their status, category and duration; their text is no longer read back.
- **feat(providers)**: Model fallback. Settings > General > Model fallback names up to two models Ru moves to, in order, when a turn ends because a model ran out of quota or credit or stayed rate limited. Ru repeats the same request on the next model, shows "Switched to *model* · *provider*" in the chat, and keeps the chat on that model; queued turns follow it. A model that cannot read images is skipped when the failed model read the request's images, and Settings refuses a model already in the list. Each fallback row has its own reasoning effort (Default unless chosen), which the fallback run uses instead of the chat's saved effort for that model; after the switch the chat keeps that effort for the model when the model offers it. A row says why Ru would skip its model (no working key, a removed provider, a model or level the provider no longer offers). Empty by default, which means Ru never switches models. At most three models answer one request. The desktop app and the interactive TUI follow the chain while the chat is open; one-shot `ru agent run`, RPC and `--json` chat do not. Stored as `model_fallback_chain` in `GET/POST /settings`. Creating a run with `fallback_of_run_id` asks the Host for the fallback, and run reads carry `model_fallback` (with the chain's `reasoning_effort`) and `model_fallback_available` (ADR 0066; the AGENTS.md rule against silent substitution now names this one exception).
- **fix(providers)**: Anthropic's HTTP 400 "credit balance is too low", sent directly or relayed by a gateway, now ends as `provider_payment_required` with its top-up advice instead of the generic `http_error`, and can follow the model fallback chain. The provider's text is only matched, never kept or shown.
- **feat(policy)**: "Always allow" on a terminal command that runs in a folder outside the workspace now also covers that folder's subfolders: the same command (its executable and at most two leading arguments) runs in any subfolder without asking again. Other commands, sibling folders and protected subfolders still ask, and a drive root stays exact. The saved rule's cwd is `<folder>\**` (ADR 0018 amendment 2026-12-10). An allow rule whose cwd is a glob no longer reaches a protected launch folder in `plan` or `standard`.
- **fix(gui)**: A finished turn's activity header now says how long it worked ("Worked for 1m 12s") after the session is reopened or the transcript reloads, not only right after the turn streamed. A reopened turn ends at its run's recorded end. A reply split by a steer times each part between its own boundaries (the run's start or the steer above it, and the steer below it or the run's end), as the live transcript does, so the reply after the last steer reports its own span rather than the whole run's. For this a `steer` activity row now carries `delivered_at`, when the run read it (ADR 0056 amendment; allowed only on steer rows). A run still working, a part whose boundary is unknown, and the part above the first steer shown while older activity is unread keep the plain "Worked".
- **fix(providers)**: A Models.dev model whose own entry names another protocol or endpoint is now called that way (ADR 0052 amendment). On OpenCode Go, `muse-ember-1.1-free`, the GPT and Muse models go over the Responses API, and the Claude, Qwen and MiniMax models over Anthropic Messages at `/inference/go/anthropic/v1`; before, all of them were sent as chat completions and failed with "Provider rejected the request". The route is pinned with each new run, reasoning effort takes the route's shape (none on Messages), and the `x-opencode-session` header is sent on every protocol. Existing runs keep their route.
- **fix(providers)**: A provider 400 that names the reasoning effort or the output-token cap Ru sent now ends the turn with `reasoning_effort_unsupported` or `output_limit_rejected`, each with its own fix, instead of the generic "Provider rejected the request". Ru reads the error (including an OpenRouter-style `metadata.raw`) only to pick the code; the provider's text is still never kept or shown.
- **feat(context)**: Settings > General > Auto-compact sets when a run compacts its context: Automatic (80% of the model's window, as before) or at a token count such as 400,000 (at least 32,000). A custom count only moves compaction earlier; on a model whose window is too small for it, Ru still compacts at 80%. It applies when a run starts or resumes and is stored as `compaction_trigger_tokens`, which `GET/POST /settings` read and write. Subagents have their own setting in the same card (`subagent_compaction_trigger_tokens`, Automatic by default), since each compaction spends a step of a subagent's budget.
- **feat(gui)**: Settings > Appearance > Presets saves the current look (colors, fonts, text size, corners and layout) under a name and switches between saved looks in one click; Compact, Comfortable, Large text and Minimal come built in. Applying a preset never changes your background. Two new layout switches hide the message rail beside the conversation. Saved presets live in `%LOCALAPPDATA%\Ru\appearance-presets.json` (up to 20).
- **feat(gui)**: Settings > Appearance > Text size scales the text across the whole desktop interface (90% to 140%, applied on the next launch). Every interface font size is now a `RuFontSize*` token that Ru scales at startup, so a size can no longer be hard-coded in XAML; the message text size and the WebView renderers keep their own settings.
- **fix(gui)**: Drawing a diagram, formula or SVG could freeze the app, most often just after a build or install:
  a garbage collection dropped the renderer's event subscriptions.
- **feat(chat)**: A reply can include a drawing and suggested replies. The desktop app draws an `svg` block in the
  sandboxed renderer and shows a `choices` block as buttons that send their label as your message; the TUI lists the
  choices. Nothing in them runs or approves anything (ADR 0065).
- **feat(providers)**: The desktop app shows the quota or balance of the provider in use on a card below the
  session card: OpenCode Go, OpenRouter, DeepSeek, Moonshot AI (both sites), SiliconFlow, NanoGPT, Novita AI and
  Venice. It is read again each minute while a run is working. Display only; a provider that cannot be read shows
  nothing (ADR 0064).
- **fix(updates)**: An installed prerelease with no channel chosen now follows Preview, so a desktop installed from
  `Setup.exe` is offered newer previews. A desktop update that fails reopens Ru and says why, a failed re-check no
  longer hides an update already found, and downloads older than a week are removed.
- **feat(updates)**: Installation stays manual; Ru says more about it. About links to the release notes, a new
  version is announced once while Ru is in the background, and the TUI mentions it at start.
- **fix(notifications)**: A background session whose run failed or was cancelled no longer reads "Ru finished".
- **feat(tui)**: The terminal bell rings when a turn longer than ten seconds ends or Ru waits for you;
  `RU_BELL=0` turns it off.

- **feat(providers)**: The desktop app finds Ollama and LM Studio running on this PC and adds either as a named
  custom provider from Models & Providers. Only models that can call tools are added, with the context window the
  server is actually using; a small or unverified window is warned about. See ADR 0063.

- **feat(providers)**: Sign in with OpenRouter in the browser instead of copying an API key: a card under Models &
  Providers, and in the terminal Enter on an empty OpenRouter key prompt (`/provider`, `/key`). The Host runs OAuth
  PKCE and stores the returned key like a pasted one. The card shows until a key is saved, and a catalog
  provider's key box now says when a key is stored. The desktop model picker lists `:free` models first, an
  OpenRouter model that does not accept tools is shown as unsupported, and the rate-limit message mentions the free
  models' daily limit. See ADR 0062.

## [0.1.6-preview.1] - 2026-12-07

- **feat(subagents)!**: One general subagent replaces the `review` and `coding` kinds. `agent_spawn` no longer
  advertises `role`; outside the Plan preset every child gets the full child tool set in a private workspace copy
  and its file changes reach the workspace only through `agent_apply`, while under Plan it reads the workspace
  directly and cannot write. A legacy `role` argument is accepted and ignored (still refused as `coding` under
  Plan), so earlier spawns stay readable. A profile's `role` field is ignored too: a profile written as a reviewer
  now gets write tools in a private copy outside Plan. The CLI and desktop app label children `Subagent`, marking
  read-only ones. See ADR 0061.

- **feat(tui)**: Softer, clearer tones: body text is no longer the same grey as bold text, and thoughts, prose and
  tool groups are each set apart by one blank row instead of touching.

- **feat(tui)**: Model messages read with more structure: heading levels differ, nested lists keep their depth
  (including under numbered items), task items show `✓`/`○`, quotes are softer, and a link shows its host beside
  the label.

- **feat(tui)**: Panels are flatter: the card is a dim title row, the entries and a footer, with no header rule,
  padding rows or `esc` label (the footer lists it). The composer's key hints hide while a panel is open, and `/help`
  no longer cuts long commands with an ellipsis.

- **feat(tui)**: The footer names `shift+enter newline` beside `ctrl+p commands` from 80 columns, and the Todos chip
  keeps a blank row above the first transcript row.

- **feat(tui)**: A finished turn's footer states its generation speed (`✓ 38s · 62 tok/s · 7 tools`), read from each
  request's `generation_ms` and counted only over the requests that were timed. A reopened session shows none.

- **fix(tui)**: A reopened session's code-block rules fit the transcript instead of wrapping two cells and leaving a
  stray dash on the next row. A turn of an hour or more reads `1h 50m`, not `110m41s`. Thinking rows are one grey
  step brighter, and a blank row sets each prompt apart from the previous turn's footer.

- **fix(tui)**: Start `/customize` with a section menu and load a catalog only
  when its section opens. An explicit tab name opens that section directly.

- **feat(tui)**: Open Skills, Plugins and Instructions from `/customize` in
  interactive chat. Manage skill availability and packages, review plugin
  commands before turning them on, and edit personal instruction files with
  explicit save and conflict handling.

- **fix(tui)**: Show each model narration once during streaming and realign completed tool
  rows when the terminal width changes or the Todos panel collapses.

- **fix(tui)**: Native chat reads the model saved for the selected provider, including Custom
  OpenAI. Sending without a model keeps the draft and points to `/model`.

- **feat(providers)**: Ru can run on a ChatGPT Plus or Pro plan instead of an API key ([ADR 0060](docs/adr/0060-chatgpt-plan-provider.md)).
  Choose **Continue with ChatGPT** under Settings › Providers, or run `/provider chatgpt` in the terminal, and sign in
  through OpenAI's "Sign in with ChatGPT" in the browser. The Host keeps the rotating refresh token in Windows Credential
  Manager and sends a fresh access token on every model step under the run's unchanged pin. The plan's models appear in
  the model picker. A plan usage limit ends the run with `provider_quota_exhausted`, and a lost sign-in with
  `chatgpt_sign_in_required`. Neither falls back to an API key. Three routes are new:
  `POST /settings/provider/sign-in`, `GET /settings/provider/sign-in/{flowId}` and
  `POST /settings/provider/sign-in/{flowId}/cancel`. Sign-out uses `POST /settings/provider/remove` and revokes the
  refresh token.

- **feat(gui,harness)**: The session usage table has a Speed column in tokens per second. The harness times each model
  request from its first streamed delta to the end of the call and stores it as `generation_ms` in the request's usage
  payload; a run's speed counts only the requests that were timed, and older runs show a dash. A finished reply also
  shows how long the turn took, its speed and a Copy button in a faded line under it while the pointer is over it.

- **feat(gui)**: Tooltips that only repeat a visible label or state the obvious are gone (panel tabs and their close
  buttons, Back, Forward, Copy, Delete, More actions and similar). Tooltips for shortcuts, unclear icons and full
  paths stay.

- **feat(gui)**: Hovering a user message shows Rewind before Copy, with Copy at the bubble's edge.

- **feat(gui)**: The sidebar's icons, section headers and session rows share one left edge, the three nav buttons use
  the same icon size and gap, and the workspace folder icon is muted like the others.

- **feat(gui)**: The details panel reads more evenly: tab headers share one size and left edge, file and change rows
  are 28 px tall, and the task buttons are smaller.

- **perf(gui)**: With Compact off, a finished long turn also builds its rows in batches the first time it shows,
  instead of freezing the window while every row is built at once.

- **feat(gui)**: A horizontal rule in a reply is a real thin line across the column instead of three characters, and
  a code block or table has the same space above and below it.

- **perf(gui)**: Opening a long turn no longer freezes the window: its activity appears in batches from the click,
  and each row builds its terminal, file edit and image card only when it has one to show.

- **feat(gui)**: A quote in a reply has one continuous bar beside all its lines, and a task list shows its checkbox in
  place of the bullet, with a plain ticked box instead of the crossed one.

- **feat(gui)**: Replies read more evenly: wrapped list lines align under their text, line height, paragraph and
  list spacing are tighter, and inline code is slightly smaller. A streaming reply now types out in small steps
  instead of jumping with each burst; with Windows animations off it appears as it arrives.

- **feat(gui)**: The terminal and tool image cards in the chat have no outer border; the terminal card keeps the
  line between the command and its output.

- **feat(gui)**: A new startup screen: the app icon is drawn stroke by stroke above "Ru Agent" and repeats while
  loading, with the version in the corner. The meteor shower, vignette, zoom and colour wave are gone, and the
  status line appears only when startup takes more than two seconds or fails.

- **feat(rewind)**: Rewind can put back the files the rewound turns changed. "Rewind to here" lists each file the
  agent changed after that message and offers "Rewind chat and files", "Rewind chat only" or Cancel. A file is
  restored only when it still holds what the agent left. A file changed since by you or another tool, a protected
  or outside path, or one whose saved copy is too large or older than 30 days is left unchanged and named. Files the
  agent created are deleted and files it deleted come back. Changes made by terminal or git commands are not undone.
  The Broker saves each file's earlier content, encrypted, when a run first changes it (schema v44, ADR 0059). The
  CLI has `session rewind --files`, RPC `session.rewind` takes `restoreFiles`, and `POST /sessions/{id}/rewind/preview`
  reports the plan without changing anything. A Rewind button now sits beside Copy under each user message on hover.

- **feat(database)**: `ru database export --out FILE` writes a readable copy of the database for debugging:
  every encrypted value is decrypted with your Windows key into `ru_plaintext` and a `<table>_plaintext`
  view per table, so it opens in any SQLite browser. The live database stays encrypted and unchanged; the
  copy is owner-only, contains plaintext, and is not a backup that restore accepts.

- **feat(gui)**: The subagent panel is quieter. Each task shows a state mark, its duration at the top right and
  one line that leads with what needs saying (such as "Failed" or "Result ready"); empty sections are hidden and
  headings drop their counts. A task's page drops the divider, keeps the integration status and "Review changes"
  in a bottom bar, and "Task details" is a flat popup that also lists model steps.

- **feat(gui)**: Hovering your own message shows when it was sent and a Copy button. A reopened chat takes the
  time from the run that message started; messages with no recorded time (steers, older history) show only Copy,
  and the message rail no longer labels restored messages with the time the chat was opened.

- **feat(gui)**: Session usage is flat and shows the cache hit rate: cost, tokens and the share of input read
  from the provider's cache sit side by side, with a note when only some runs were measured. The token split is
  an aligned list with percentages and runs open as a table (time, duration, tokens, hit, cost); the input/output
  split of one run is in its tooltip.

- **feat(gui)**: Menus use Ru's own flat, text-only design (no icons or divider lines) and grow out of the button
  or click that opened them, as do the model and reasoning effort pickers. "Copy Content" is now "Copy",
  "Rewind to Here" is "Rewind to here" and the skill toggle reads "Use automatically".

- **feat(gui)**: Motion is calmer and consistent. Settings, Session usage and the command palette fade in place
  while only the card scales, and each has one entrance. Hiding the sidebar slides it with the content, prompt cards
  and the queue fade out instead of vanishing (a fading prompt card accepts no input; a card or the todo shelf
  that hands its slot to another surface still leaves at once), and shared
  motion uses one arrival curve, one leaving curve and 120/180/240 ms steps. Reduced-motion settings still apply.

- **perf(agent)**: Ru spends less of its own time around model steps. `grep`, `glob`, `list` and skill
  discovery resolve protected-path roots once per call instead of once per file (`grep` over
  `backend-dotnet`: about 41 s to 2.3 s). The workspace baseline is hashed in parallel and in the
  background, so the first model step no longer waits for it; tools wait for it before they run. A failed
  capture is retried once, shared by every drive on the workspace; a second failure ends the run with
  `workspace_baseline_unavailable`. The Git snapshot runs its reads
  concurrently (about 710 ms to 550 ms on this repository) and the PATH tool inventory is probed once
  per drive instead of every step.

- **feat(tools)**: `web_fetch` reads JavaScript-only pages. When a page's HTML has no readable text, Ru runs it once
  in a throwaway headless Edge/Chrome and reads the result (`"rendered": true`). Every connection the page makes goes
  through a Broker proxy that applies web_fetch's own rules (ports 80/443, public addresses only, checked at connect
  time), so page scripts cannot reach this computer or the local network. Without a Chromium browser the page still
  fails with `web_content_empty`.
- **feat(tools)**: `web_search` can use a search API with your own key: Brave Search, Tavily or Exa, chosen in
  Customize > Plugins > Web search. The key is stored per provider in Windows Credential Manager, sent only to that
  provider in a request header, and never shown again. When the provider rejects the key or its quota runs out, that
  search falls back to the free engines (still the default) and says so: the result carries a `fallback` notice the
  model tells you about, and the activity row shows "free engines used" (TUI: the notice after the query). Runs that search through Anthropic's or OpenAI's own API (ADR 0033) keep doing so
  (ADR 0058).

- **feat(gui)**: The black hole easter egg is slower and heavier (9 s): one continuous fall with almost no shake, a still, dimming pause and a beat of black before the blast, and the window returns behind one slow shock front. The interface crumbles into grains and the photon ring is thinner.
- **style(gui)**: The reasoning effort popup is borderless and no longer prints a sentence for the selected level.
- **style(gui)**: The model picker is borderless and rounder, without the keyboard hint line; its keys are unchanged.
- **style(gui)**: Customize drops the lines between skills (command and path move to a tooltip), flattens the
  featured plugin and its cards, and secondary and primary buttons are rounded with a quieter outline.

- **fix(gui)**: A reply that lost a live text frame while streaming (for example `localhost:300` for a saved
  `localhost:3000`) is replaced by the saved reply when the turn ends, instead of staying wrong until the chat is
  reopened.

- **fix(harness)**: The agent no longer claims nothing needed approval. A tool result that ran after the user
  approved its card now carries `"approval":"user_approved"`, and the system prompt says the model never sees the
  card itself, so it can tell the user which steps they approved.
- **fix(harness)**: A finished `ask_user` row keeps the question and the user's answer, in the live feed and when a
  session is reopened. The GUI and TUI show it as "question → answer"; before, the exchange vanished from history
  because the conversation keeps only each run's prompt and final reply.
- **fix(gui)**: The meteor-shower background no longer throws `ObjectDisposedException` when its composition tree is
  rebuilt or disposed while meteors are in flight.
- **fix(gui)**: Empty "New Chat" sessions left by an earlier run (a draft open when the app closed or crashed) are
  deleted on start, so they stop piling up in `ru agent session list`. Only the GUI's own empty, idle sessions from
  before the current launch are removed, and the Host still deletes a session only if it has no messages.

- **style(gui)**: The permission, question and workspace trust cards are borderless and rounder, with fewer icon boxes.
  Their buttons, order, focus, keys and permission wording are unchanged.

- **fix(gui)**: Sidebar navigation no longer keeps the previous theme's colour, Escape clears the Settings search
  before closing Settings, which also forgets the search on close, and Customize uses the shared corner and spacing
  scales.
- **style(gui)**: Dialogs, menus and tooltips are flat, rounded and in the theme's colours instead of the stock
  Windows look. Dialogs are compact, with buttons at the right (Cancel first, the action last); buttons that delete or overwrite are red. System file and folder pickers are unchanged.
- **style(gui)**: The composer frame is rounder and has no outline until the text box has focus.
- **style(gui)**: Quieter cards. The user's message and the session card lose their outlines, edited files read as a
  plain list, the Settings rail takes the sidebar tone, and Settings pages drop their divider lines and card
  shadows. The composer and send button are unchanged.
- **fix(gui)**: The Settings rail no longer keeps the previous theme's text colour after a theme change.
- **style(gui)**: A quieter, macOS-leaning pass over the shell. Card edges and dividers are softened hairlines that
  still follow the "Borders" appearance colour, New Chat is a flat neutral button, sidebar section headers are
  sentence case ("Workspaces", "Recents", "CLI sessions"), and headings and labels are one weight lighter.
- **fix(harness)**: The core contract says that what a specification implies still counts as asked: a missing field an
  operation needs makes input malformed, and versions, generations and fencing tokens keep increasing across a
  replacement. The `process_exit_nonzero` recovery note says that only the same command clears a failed declared
  check (ADR 0039): a rewritten inline script is a new check, so a faulty check is corrected in the file it runs or
  named in the final reply. Found in the SWE baseline, where a rewritten scratch check cost about 15 steps.
- **feat(harness)**: Fewer security prompts, as the owner chose ([ADR 0031](docs/adr/0031-computer-use-through-the-broker.md)
  and [ADR 0055](docs/adr/0055-built-in-browser-tool-through-the-broker.md) amendments 2026-12-02). Computer screenshots
  and zooms are no longer blacked out in `standard`, so they show the whole monitor; opening the built-in browser no
  longer asks in `standard`; and "Always allow" on a clipboard read now saves a rule for it. Grants still gate input,
  uploads still ask every time, and Ru's own windows, terminals and sign-in prompts stay unreachable.

- **feat(rpc)**: Run events report provider prompt-cache usage. The safe event envelope (SSE, `run.event`, NDJSON)
  carries run-total `cache_read_input_tokens` and `cache_write_input_tokens` beside the other token totals, and live
  coding-benchmark trials record them with a `prompt_cache` summary and `cache_hit_ratio`.
- **feat(gui)**: A folder chip above the composer names the folder the chat works in. While the chat is empty it opens
  a menu with "No workspace", the sidebar's workspaces (current one ticked) and "Add workspace…", which pins a folder
  and starts the chat in it. Once the chat has messages or a live run the folder is fixed and the chip is hidden. It
  replaces the workspace line on the welcome screen.
- **feat(gui)**: Images in the agent activity read better. The picture card is larger and keeps the image's own aspect
  ratio (up to 480×300, decoded at 720 px), a failed read keeps the card with "Couldn't load …" and a Retry instead of
  hiding it, and its accessibility name says what the image really is. A long run of screenshots keeps only the newest
  at card size and shows the older ones as one-line thumbnails. Clicking a card opens a window-sized viewer with Fit,
  100%, zoom, Copy, Save as… and Left/Right to step through the message's other images.
- **feat(harness)**: Computer use can work in the background ([ADR 0031](docs/adr/0031-computer-use-through-the-broker.md)
  amendment 2026-12-01). `mode: "background"` with a granted `app` captures that window with `PrintWindow`, reads its UI
  Automation elements and clicks, scrolls, types, presses single keys and sets field values through UI Automation
  patterns or posted window messages, while other windows cover it and without moving the user's pointer, typing on
  their keyboard or keeping their focus (an app that raises itself gets the focus handed back). A new `set_value`
  action fills a field. Apps that accept neither fail with `computer_background_unsupported`; there is no fallback
  to foreground input. Measured on Notepad, Paint, Calculator, Edge and a WinForms window, each fully covered.
  Calculator and Chromium windows ignore posted input, and a normally started Chromium browser exposes only its
  toolbar to UI Automation, so websites go through the `browser` tool, not background mode.
- **feat(harness)**: A computer `batch` may end with a `screenshot` step, so acting and looking at the result cost one
  model step instead of two (ADR 0031 amendment 2026-12-01).
- **fix(harness)**: Computer-use failure hints no longer push the model onto the user's pointer:
  `computer_window_not_visible` points at `mode=background`, a Chromium refusal at the `browser` tool and
  `set_value`, and the tool description sends websites to `browser`. A browser that dies while starting now reports
  its executable, exit code, lifetime, profile kind and the tail of its output in `browser_launch_failed`.
- **feat(harness)**: Ru shows its own cursor where computer use acts: a round-cornered arrow with a matching name tag, violet in
  foreground mode and teal in background mode, gliding between points and ringing on clicks. It is click-through,
  excluded from screenshots and hit testing, and hides on release, stop or after 20 idle seconds.
- **feat(harness)**: The Firefox engine of the built-in browser starts with occlusion tracking and background
  timer throttling off, as Chromium already did, so a covered window keeps running (not measured on Firefox).

- **feat(gui)**: Two developer plugins join the Marketplace on a "Developer tools" shelf. **GitHub** runs GitHub's official
  MCP server (`github/github-mcp-server` v2.3.0, MIT) as a hash-pinned download, read-only, with a token stored in
  Windows Credential Manager. **Chrome DevTools** runs Google's `chrome-devtools-mcp` 1.14.0 (Apache-2.0) through
  `cmd.exe /c npx`, in a fresh Chrome profile with usage statistics, CrUX lookups and update checks off. Each has credits,
  a `NOTICE.md` and a Details page; their logos are the GitHub and Chrome marks as drawn in Simple Icons (CC0; the marks remain
  GitHub's and Google's trademarks, as NOTICE.md and Credits say); both were started through Ru's own MCP client and listed their tools.
- **feat(harness)**: A plugin page can store the secrets a plugin's servers read: `set_credential` / `clear_credential` write
  or delete one `ru-mcp-*` Credential Manager entry the plugin declares, write-only (the list says only whether it is
  stored). **Fix**: a plugin's MCP server could name any Credential Manager entry and get its value as an environment
  variable; entries outside `ru-mcp-*` are now refused. A runtime pin may now carry no Authenticode signer (SHA-256 only,
  stated in the consent), and the install dialog says so.
- **feat(harness)**: A plugin's MCP server can run a program Ru downloads, so the Cua Driver plugin works as
  soon as it is turned on ([ADR 0044](docs/adr/0044-user-plugins.md) amendment). A plugin only names a
  runtime (`${ru_runtime:cua-driver}` in `mcp.json`); the version, URL, size, SHA-256 and publisher are
  pinned in Host code (Cua Driver 0.70.2, `cua-driver-rs-v0.70.2`). Ru downloads it only after the user
  approved the plugin's commands, which now include that exact download, and then turned it on, never from
  a model call. It follows redirects only to named GitHub hosts over https, checks the pinned size and
  SHA-256 and that every executable is signed by Cua AI, Inc., unpacks plain files only, keeps it under
  `%LOCALAPPDATA%\Ru\runtimes` (a protected path), and re-checks every file against a receipt before the
  server may start. A missing or changed program suspends the server; Ru never falls back to a program of
  the same name on `PATH`. `POST /agent/v1/plugins/settings` takes `action: "install_runtime"`, and each
  plugin in the list reports its runtimes (`ready`, `missing` or `damaged`). Ru turns Cua's telemetry off
  for the server it starts with `CUA_DRIVER_RS_TELEMETRY_ENABLED=0`. The Cua x64 build was checked end to
  end; the arm64 pin comes from the same release and has not been run.
- **feat(harness)**: A user plugin can be removed (ADR 0044). `POST /agent/v1/plugins/settings`
  takes `action: "remove"`: the plugin is turned off and its approval withdrawn first, then its
  folder is deleted from `~/.ru/plugins` or the managed root. A folder that is, or holds, a link or
  junction is refused and nothing is deleted; an unknown id is `plugin_not_found`.
- **feat(gui)**: A plugin opens on its own page inside the Plugins tab, from a Marketplace card or an
  installed row, with Back, instead of a popup. The page shows the plugin's skills and full
  instructions, the commands it runs and what to install first, and its details; before install it
  has Add, after it has the On/Off switch, Open folder and Remove. Marketplace plugins carry
  credits: author, licence, source and documentation links (https only), who packaged it, and notices,
  shown on the page and as "by Author" on cards; the Cua Driver plugin credits Cua AI, Inc. (MIT)
  and ships a `NOTICE.md` with the verbatim licence text and the logo's origin. The page lists
  skills as cards, instructions as a rule list, and what to install first with a link. Installed rows now have a Remove
  button too; Remove asks first and says the folder is deleted.
- **feat(harness)**: Computer use is always on ([ADR 0031](docs/adr/0031-computer-use-through-the-broker.md)
  amendment). New runs whose model accepts image input always pin the `computer` tool; the
  `computer_use_enabled` setting, the `/computer` command and the Customize → Plugins switch
  are removed. A saved value is dropped on read and a settings save that sends it is
  refused. Permission presets, per-application grants and the stop chord are unchanged.
- **feat(gui)**: The Plugins tab follows the Customizations layout: a search box and a
  Marketplace / Installed switch. The Marketplace opens with a featured banner and shelves
  of the ready-made plugins that ship with the app (`Assets/plugins`, laid out by
  `catalog.json`), each with an icon (its own `logo.svg` when it has one), a Details dialog
  showing its skills, instructions and commands, and an Add button. Adding copies the folder
  through the Host's existing import, so it lands switched off. The first entry is the Cua
  Driver plugin ([trycua/cua](https://github.com/trycua/cua)): one stdio MCP server,
  `cua-driver mcp`, plus a skill and safety instructions; its Details page shows the exact command
  and what turning it on downloads. Turning it on goes through the plugin consent, and each call asks
  in Standard (denied in Plan). Installed lists plugins as rows with the same icons, a count
  summary and an empty state that points to the Marketplace. Making, importing and installing
  from GitHub moved into the Add menu. The Marketplace opens first when nothing is installed.
  No remote catalog yet; plugin loading, consent and permissions are unchanged.
- **feat(gui)**: The transcript shows the images the agent looked at. A completed tool
  result that carried an image — a `read` of a workspace image, a browser or computer
  screenshot — renders as a picture card under its activity row, lazily loaded when
  the row appears, and clicking it opens the full image. The card is never collapsed
  by the activity grouper; a row whose image is no longer stored keeps its text and
  shows no card.
- **feat(harness)**: `ToolImage` payloads are readable by the authenticated client and
  are kept until the session is deleted instead of being dropped when the run becomes
  terminal; a replayed activity row names the image through the new optional
  `image_payload_id` field, and the payload route serves it under the image response
  bound. Model context still attaches only the newest four tool images per request,
  and per-image bounds are unchanged. The field is optional; a client older than this
  build drops an activity frame that carries it, so upgrade the Desktop app, CLI and
  Host together.
- **chore(repo)**: Remove dead legacy scaffolding left by earlier retirements (orphaned
  Python harness, hidden GUI approval-policy stack and mode chip, unreferenced helper
  types and always-null summary counts) and correct stale documentation counts (schema
  v43, 60 public routes / 36 `/agent/v1` routes, removed reconcile/Continue guidance).
- **refactor(repo)**: Remove more dead code from the worker/media era: the retired Broker
  wire envelope codec and unused message-type constants, the orphaned model-tool contract
  projection, legacy approval spellings in the in-process Broker, the live emotion/tone
  reply pipeline (stored-text marker stripping stays), the unused provider-policy
  interface and the dead park-copy helper; move two test-only doubles out of production
  assemblies. Stored-run rendering and public behavior are unchanged.
- **fix(host)**: A prompt or steer is validated as both characters and UTF-8 bytes. A
  1,000,000-character non-ASCII message used to overflow the 1 MiB `UserPrompt` payload:
  run creation returned 400 with the storage code and a steer escaped as HTTP 500. Both now
  refuse with `invalid_prompt`/`invalid_steer_text` before anything is stored, and the
  Desktop composer, TUI composed prompt and CLI prompt entry points refuse the same bounds
  locally. The `UserPrompt` payload policy is twice the new 1 MiB byte bound so
  known-secret redaction has headroom.
- **fix(harness)**: A steer the run reads publishes its narration only after the step
  commits. A commit race could previously show a narration row that durable replay never
  stored and repeat it on the retried pass.
- **fix(harness)**: The waiting-steer queue is bounded by UTF-8 bytes, so the steer list
  stays inside the client's 8 MiB response bound; the previous character budget could
  serialize to tens of megabytes. A refused steer writes nothing.
- **fix(broker)**: A `powershell` script or `run_process` argv whose Windows command line
  exceeds 30,000 characters is refused as `command_line_too_long` before approval and
  dispatch instead of always failing as `process_start_failed` at `CreateProcessW`'s
  32,767-character limit. A `.cmd`/`.bat` launch is bounded to 8,000 characters because
  cmd.exe re-parses its own 8,191-character command line.
- **fix(broker)**: PDF and Office reads keep a real memory budget: the container is read once
  into one exact-size buffer, containers above 128 MiB fail as `pdf_too_large`/`document_too_large`
  before that buffer exists, a single Office XML part above 16 Mi characters fails instead of
  building a full DOM, and a file that changes while it is read fails by name
  (`pdf_changed`/`document_changed`) instead of being silently truncated.
- **fix(broker)**: `read_file`'s 4 MiB line-snapshot bound is a dedicated constant again; it
  had widened to 8 MiB silently with the write bound.
- **fix(tools)**: The model-facing descriptions state the widened bounds again (100 PDF
  pages, 64 MiB grep scan, 128 `run_code` calls / 64 KiB code / 1 MiB result) and the
  terminal tools state the 30,000-character command-line limit.
  `write_file`/`edit_file`/`apply_patch` schemas now state a byte-safe per-call text bound
  (163,840 characters, which fits the 1 MiB provider argument transport even when JSON
  escaping expands every character to six bytes) instead of an 8 MiB the transport never
  accepted, and their descriptions say to split a call whose whole arguments would exceed
  1 MiB. The adapter's old 64 KiB per-argument fragment cap no longer rejects a legal call
  the streaming assembler already accepted.
- **fix(gui)**: A steer answer that arrives after a chat switch no longer touches the newly
  open chat: it is dropped when the Host already holds the steer and otherwise returns only
  to the sending chat's draft. Waiting-steer copies are scoped per chat; a copy whose steer is
  already in loaded history is pruned, and after a reopened chat adopts its live run the
  copy is reconciled against the run's steer states, so a pending message is never hidden and
  a delivered one is not drawn twice. A retried steer answered `delivered` is also deduped.
- **fix(cli)**: A valid small lossless WebP (VP8L) is accepted; RPC `run.steer` rejects a
  present non-string `steerId` instead of silently generating a new one; a composed prompt
  over the UTF-8 byte bound is refused before a request is built, and the TUI steer path
  applies the same byte bound instead of sending a message the Host must refuse.
- **fix(sdk)**: The handshake requires `run.steer`, and `run.steer`'s `state` type reports
  `pending`/`delivered`/`returned` as the Host already answers a retried steer. The method is
  now mandatory for a bridge this package connects to, so upgrade the CLI and SDK together.
- **fix(docs-site)**: The documentation builder refuses an unowned non-empty `--out`
  directory before MkDocs cleans it, and records ownership in `.ru-docs-out`.
- **fix(benchmark)**: Patch admission rejects only git symlink/binary header lines, including
  a `deleted file mode 120000` symlink removal; a valid text patch containing the literal
  `120000` is no longer refused.

## [0.1.5-preview.3] - 2026-11-28

- **feat(subagents)**: A later root can continue a detached child. `agent_send` from any later
  root of the same session now queues the follow-up; the child resumes as a new attempt under
  its creating root's family, pinned policy and internal session, so the later root authorizes
  the send but cannot widen what the child may do. The old
  `subagent_detached_send_unsupported` refusal is retired; a cancelled family returns
  `subagent_canceled`, another session `subagent_not_found`, and an attached child of a
  finished root still `subagent_root_inactive`.
- **feat(subagents)**: A polled subagent list snapshot carries a bounded 4,096-character task
  preview instead of the full 65,536-character brief. Eight children at the old bound made a
  legal snapshot serialize to roughly 3.3 MB and exceed the 1 MiB stdio RPC frame; the preview
  keeps the family summary small without changing the brief the creating turn already has.

- **feat(subagents)**: Detached children are visible as background work. The live
  `subagent.changed` hint carries `detached`, `/subagents` and the GUI task list label the child
  `background`, the side panel reports an unapplied detached result as **result ready**, and a
  later root's `run_state` names the child's result version (`agent_x (Coding, completed, result
  v2 completed)`) so the model can `agent_apply` without inspecting the task tree first.

- **fix(broker)**: `read` no longer refuses PDF and Office files over 20 MiB; the whole-file bound is now the largest managed array. The 10 s parse budget and the per-part XML and archive-entry bounds still apply.
- **feat(broker)**: Document, search and time bounds are looser. A document read stops at 200,000 characters (was 60,000) and takes up to 100 PDF pages per call (was 20; the tool description still says 20); the parse budget is 120 s and the search, list and glob budget 60 s (were 10 s and 5 s); grep searches files up to 64 MiB (was 1 MiB); an Office part may hold 256 MiB of XML and 65,536 archive entries. Result counts, the 50000 grep offset, write and edit sizes and the journal bound are unchanged.
- **feat(tools)**: Schema and size bounds are looser. `write_file`, `edit_file` and `apply_patch` accept 8 MiB (was 4 MiB); `grep` and `glob` take up to 512 results (default stays 128), `list` up to 2048 entries (default stays 512), and the grep `offset` reaches 1,000,000 (was 50000); the file-mutation journal holds 32 MiB, the rollback preimage 64 MiB, and a web download may be configured up to 16 MiB. The model-facing schemas changed, so their golden digests were regenerated. Read and tool output stay at 4 MiB (the context window is the real bound), and the 16 MiB journal and payload bounds in the store are unchanged.
- **feat(tools)**: More limits are looser. A model tool call may carry 1 MiB of arguments through every provider path (was 64 KiB in the stream assemblers and the model request), which is what bounded large `write_file`/`edit_file` calls in practice. The run prompt and a steer take 1,000,000 characters (was 200,000; a pending-steer queue holds 8,000,000), a terminal script 200,000 characters and 1024 arguments (was 32,000 and 128), 16 background tasks per session (was 8), a subagent task 65,536 characters, its context 256 KiB and its inline result 128 KiB (were 16,384 characters, 64 KiB and 32 KiB), and `run_code` takes 64 KiB of source, 128 calls and 1 MiB values (was 16 KiB, 32 and 256 KiB). The schemas of `powershell`, `run_process`, `run_code`, `agent_spawn` and `agent_send` changed, so their golden digests were regenerated. The RPC frame bound (1 MiB) still applies to a prompt sent over RPC.

- **feat(subagents)**: Detached background subagents ([ADR 0045](docs/adr/0045-detached-background-subagents.md),
  now accepted). When the user asks in their own words for work that keeps running after the
  answer, `agent_spawn` takes `detached=true` with `detached_request` quoting those words; the
  Host refuses it (`subagent_detached_user_request_required`) unless they occur as whole
  words in the authenticated root prompt; the main agent still judges intent. A normal root end cancels only attached children; detached ones
  keep running, are admitted without a live parent and keep recording into the family's last
  budget window. The Broker retains the spawning parent's lease snapshot and, after that lease
  closes normally, evaluates the child against it and the spawn ceiling (a detached rebind to a
  live parent after a Host restart retains it too); a live parent's policy
  change, the child's own cancel, parent-session close and runtime disposal still revoke it.
  Later roots of the session see detached children in `run_state` and may `agent_wait`,
  `agent_cancel`, `agent_send` or `agent_apply` them (the Broker checks the retained parent is
  in the same session and workspace). Explicit root cancel (or any root ending `cancelled`),
  session deletion and Host exit still stop them, and recovery ends an interrupted one with `subagent_detached_interrupted`.
  A detached result cannot be applied after a Host restart (`subagent_apply_denied`). Schema
  v43 adds `agent_subagent_detached`; the HTTP subagent summary and SDK type report `detached`.

- **fix(harness)**: A tool step that loses its commit race no longer shows its narration
  twice. The narration row is published only after the step commit lands, because a
  swallowed conflict re-drives the pass and durable replay keeps no copy of the discarded
  step. The failure docs now name the two commits that re-drive (the model-step admission
  and the tool-step record) instead of claiming every pre-dispatch commit does, and the
  persistence-only failure transition documents why it names `commit_conflict` where the
  in-process lifecycle names `run_version_conflict`. A run row that disappears between the
  drive's read and the settlement is now covered by a regression test.

- **fix(harness)**: A commit race no longer ends a run as `runtime_drive_failed`. A step
  that loses its optimistic commit before any tool dispatches re-reads the run and returns
  `run_changed_during_generation`, so the next pass steps the run that actually won (a
  `/compact` or `/skill` command, or recovery, advancing the run mid-step) instead of
  failing it. Run-state transitions now carry a bounded code
  (`AgentRunStateException`), so a conflict that surfaces after work started fails with
  `run_commit_conflict` and its fingerprint kind is `state`; the bounded conditions the
  step already named (`provider_continuation_too_large`, `broker_gateway_*`) keep their
  codes instead of falling back. The fallback stays for an unnamed contract guard.

- **fix(harness)**: A run another writer already settled is no longer retried as a drive
  failure. A drive pass that stops on an exception now re-reads the run before failing it:
  a run a client Stop, an expired approval, startup recovery or a step's own bounded
  failure already made terminal is published and released with that durable code instead
  of failing an already-terminal transition (which logged "failed to mark run ... as
  failed" and retried), and a run whose row was deleted is unregistered without a failure
  write. The coordinator's failure transition matches the persistence-only path: it returns
  an existing terminal run, re-reads on version conflicts for up to eight attempts, and
  keeps a concurrent cancellation. This removes the largest known source of the
  `runtime_drive_failed` fallback in existing host logs; a genuinely unclassified fault
  still fails closed with its bounded fingerprint.

- **feat(agent)**: A run starts knowing the workspace and the machine. The prompt now carries
  a bounded `workspace_snapshot` (repository root, branch, head, tracking position, workspace-scoped
  working-tree counts or an explicit unavailable marker, workspace-relative changed paths, recent
  commits, a name-only top-level view and detected build/test commands), a `machine_snapshot` (OS,
  architecture, cores, memory, runtime, PATH-resolved shell and tool versions from file metadata)
  and a `run_state` note (model step against the per-window step limit and the window ordinal, tool
  calls used, visible transcript counts, known subagents and open work items). Repository facts come
  from a fixed read-only Broker Git probe, so the Host still never starts a process; each reference
  is untrusted context after history, fail-soft and inside the existing runtime-reference budget,
  and no prompt contract changed.

- **fix(gui)**: Deleting the chat that is open returns to the new-chat screen instead of
  opening another chat. The newest remaining chat used to take its place, so a delete moved
  the reader into a conversation they had not chosen; the welcome screen now comes back, as it
  already did after deleting the last chat. Deleting a workspace whose chats include the open
  one goes home the same way, and deleting a chat that is not open still leaves the open chat
  and its screen untouched.

- **feat(agent)**: A reopened chat shows the messages its runs never read. `GET
  /agent/v1/sessions/{sessionId}/steers` lists a session's returned steers, so Desktop draws
  them at the tail again — with the "Ru did not read your message" notice — after an app
  restart or a chat switch, instead of leaving the text invisible until the next turn. Nothing
  is sent again; the session's next run reads them.

- **feat(agent)!**: A steer the run ends without reading is retained by the session instead of
  being handed back to the client. The session's next run reads it at its first step boundary,
  before any steer sent to that run, its images move with it, and the run that read it is
  recorded on the steer (schema v42), so a message survives a closed app, a switched chat or a
  Stop. Desktop keeps the message at the tail and says Ru did not read it; the TUI keeps its
  waiting hint. Clients no longer send returned text as the next turn.

- **fix(agent)**: A steer whose retried send answers `delivered` now shows where the run read
  it instead of as a waiting message, and one answered `returned` goes back to the prompt for
  the next turn instead of leaving a waiting copy that can never settle.

- **fix(client)**: A steer whose response was lost in transit is retried with the same
  `steer_id`, so the Host replays the stored steer instead of the client putting the text back
  for a second send. A refusal, or a send the caller cancelled, is never retried.

- **fix(host)**: A steer still waiting when the run committed its final reply reads as
  `returned`, not `pending`, so its sender offers it as the next turn instead of waiting for a
  model step that can never come. The steer list also refuses a subagent run with
  `subagent_read_only`, as the send route already did.

- **fix(gui)**: A message the run ended without reading no longer disappears when the next turn
  cannot start. It had already left the tail of the chat, so a send refused during a rewind, a
  full-access prompt or a dropped connection lost it; the message and its images now go back to
  the composer, ahead of anything typed since.

- **fix(gui)**: Enter while Ru works steers a plain message again. A message without files or
  images asks the composer for its image payloads, which answers "none" rather than an empty
  list, and the steer path dereferenced that null before the request: Enter threw, the chat
  logged it, and the message stayed in the box instead of reaching the run. A plain message now
  steers, and the wiring test forbids the null-forgiving dereference that hid it.

- **fix(host)**: A retried steer is answered as the first send, even after the run read it or
  ended. The service refused a resend with `run_not_steerable` before the store could see the
  stored row, so a client that lost the response could send the same instruction twice — once
  as the delivered steer and once as the next turn. The retry now answers `200` with the state
  the steer list reports (`delivered`, `pending` or `returned`), the same id with other text
  stays `idempotency_conflict`, and the user's `UserPromptSubmit` hooks run once per accepted
  steer instead of once per request.

- **fix(tui)**: A message the run ended without reading is no longer dropped when the queue is
  full. It goes back to the prompt, as every other refused prompt does, instead of being
  discarded on the way to the next turn.

- **fix(tui)**: Native chat shows every tool again. Successful reads, edits, writes and
  commands had been removed from the transcript once they finished, so a turn looked like
  thinking rows only. Each now stays as one compact row (for example `✓ Edited ChatView.cs
  +12 −3`) with no output or diff, live and in reopened sessions; failures keep their reason
  and diff.

- **feat(tui)**: A reopened long turn in the terminal shows how many earlier steps it has, and
  scrolling that line into view loads the next earlier page above what you were reading, with
  no command to type. It loads while the reopened history is what is on screen; after a new
  prompt, and in line mode, the line only says the steps are not shown.

- **feat(gui)**: Scrolling up through a reopened long run loads its earlier activity. The
  run's first reply shows "Loading N earlier steps…" above its activity; when that line comes
  into view, the next older page is read and drawn above, in order, and the view keeps the
  reader's place. Steers in the older page split the reply as they do on open.

- **feat(host)**: A long run's activity replay is paged instead of cut at its newest 500 rows.
  `GET /agent/v1/runs/{runId}/activities` takes `before_sequence` and `limit` and answers
  `has_more`, `next_before_sequence` and `older_count`, so clients read older pages until none
  remain. A page never splits a completion's rows, and its cursor always moves on. The latest
  checklist now leads the newest page as an extra row instead of replacing the oldest one.
  Narration is read per page with a page-sized budget, so a long run keeps its interleaved
  text instead of dropping the whole transcript. The .NET client reads pages too.

- **perf(host)**: A run's event stream reads the store less and writes less. Durable events are
  read in closed batches of 128 before any payload enrichment or network write, a text-only wake
  no longer reloads the run, SSE frames are serialized once, and assistant text, tool output and
  live reasoning previews are flushed per batch while approval, input and run-state frames
  still flush at once. A finished run drains only the frames queued when it ended.

- **perf(host)**: Reopening a long run decrypts only what its newest 500 activity rows need.
  The replay walks from the newest event back and stops once the tail is full and the latest
  checklist is found, keeping chronological order, interrupted tools, steers, full-reasoning
  references and redaction. The newest checklist still replays when it is older than the tail.

- **perf(tui)**: Opening or switching to a saved session reuses the session's run summaries
  instead of reading every completed run again. The prompt is accepted once the workspace,
  permission, model and active run are known; history, todos and usage load in the background
  and are dropped if a new prompt or another session takes over first.

- **fix(host)**: Session run lists return the same pinned provider, model, protocol and
  context-window fields as a single run read, loaded in one bounded batch, so a client restoring
  a saved session reads the saved run's model without fetching every run. Credential accounts,
  endpoint addresses and request options stay private.

- **fix(gui)**: Ru no longer closes when the title bar's input regions cannot be updated.
  `InputNonClientPointerSource.GetForWindowId` sometimes refuses with `E_INVALIDARG` while the
  window relayouts or closes (seen when the side panel preview changed), and the crash policy
  treated that `ArgumentException` as fatal. The refusal is now traced once and retried on the
  next layout pass.

- **feat(gui)**: Mermaid diagrams, math and SVG files show as pictures. A closed
  ```` ```mermaid ```` fence and a `$$` block become a picture card with a Source toggle,
  inline `$…$` is typeset on the text line, and a `.svg` in Preview shows as an image with a
  Source/Picture toggle. One hidden, locked-down WebView2 draws them offline from vendored
  Mermaid 12.3.0 and MathJax 3.2.2 (ADR 0057): no network, navigation, windows or
  downloads, and the source travels as data. A block still streaming keeps its source until
  the reply ends, and anything the renderer cannot draw stays as source.

- **feat(gui)**: Chat code blocks fold, wrap and number their lines. A finished block
  longer than 30 lines shows its first 20 under "Show all N lines"; a block still streaming
  never folds. Each card has Wrap and Line-number toggles beside Copy, and Copy still takes
  the whole source.

- **feat(gui)**: Edit diffs mark the words that changed inside a line. A removed line and the
  added line that replaces it pair up, and only the differing words take a deeper tint, in
  the chat's edit rows and the Changes tab. Very long or largely rewritten lines keep the
  whole-line tint.

- **feat(gui)**: A background session that waits on you says so. `/sessions` reports
  `agent_wait` (`approval`, `question`, `workspace_trust` or `user`) beside
  `is_agent_running`; the sidebar row shows a warning dot and "Needs approval", "Has a
  question", "Needs folder trust" or "Waiting for you", and a background run that pauses on
  you notifies as needing your approval or answer.
  Such a run previously looked idle and was announced as "Ru finished".

- **fix(harness)**: A thinking row shows the model's whole reasoning. The model runtime and the store
  each kept only its last 8,000 characters and every row showed at most 4,000, so a long deliberation lost
  its beginning on reopen and stopped mid-word while live. A step now stores up to 512 KB
  of reasoning; a longer row's excerpt ends with "…" and names the stored text
  (`reasoning_payload_id`), which the desktop reads when the block is opened and shows
  20,000 characters at a time. The read passes through the same secret redaction.

- **fix(gui)**: The live thinking line changes smoothly. Preview frames are coalesced into one
  UI update, a new paragraph line fades in on the row and in the folded header, and the
  shimmer keeps one speed whatever the line's length.

- **fix(installer)**: Release packages write a compact `ru-install.json`, and the installer
  ignores marker whitespace before checking the product. Existing installations created by the
  previous pretty-printed marker are recognized again, so update and reinstall no longer refuse
  a non-empty installation folder as belonging to another Ru product.

- **fix(docs)**: The documentation-site builder refuses dangerous or unowned `--work`
  destinations before deleting a staged copy, including the repository root and source `docs/`
  tree. Current route and tool counts are corrected and guarded against the canonical contract
  and Protocol catalog.

- **feat(gui)**: The `Thinking` row shows a live line while the model reasons. As soon as the
  first line of a completed reasoning paragraph exists, the running row reads
  `Thinking · <first line>` — and so does the folded turn header that names the step in
  progress, so a collapsed turn is alive without being opened. The line advances paragraph
  by paragraph, is clipped to one redacted line of at most 400 characters, sweeps with the
  row's texts like the step label, and ignores the visible verb otherwise. It disappears the
  moment the step settles — the row returns to `Thought · 2.4s` and the existing fold keeps
  the bounded reasoning excerpt — and a retried attempt clears the line before its
  replacement streams. The line arrives as a new `agent.reasoning_preview` transient frame
  (absolute state, never persisted or replayed); the CLI/TUI transcript is unchanged.

- **feat(gui)**: The activity header says what the run is doing and what it did. While a turn
  works, the folded header names the step in progress instead of a fixed "Working…" ("Reading
  ChatView.xaml…", "Searching for "steer" in src…", "Running dotnet test…", "Waiting for 2
  subagents…") and changes as each step starts and settles. A finished turn recaps its work
  before the step count ("Read 5 files, searched 3 times and edited 2 files · 12 steps"), and the
  count now covers tool actions only, not thinking. Rows say more: browser steps name their
  action and target ("Opened github.com", "Clicked e12", "Took a screenshot"), questions and
  subagent calls read "Asked a question", "Messaged a subagent" instead of "Status: succeeded",
  searches name their scope and globs their pattern, empty results read "Found no files" or
  "no results", and file reads say "Read <file>" everywhere, including tooltips. Live runs,
  reopened chats and the subagent view share one projection.

- **fix(host)**: Replayed activity rows pass their detail through the same known-secret
  redaction as the live feed. Stored arguments were already redacted with the secrets known
  when they were written; replay now also hides a secret configured after the run was stored.

- **feat(gui)**: A subagent's detail view in the Subagents panel reads like the main chat. The
  brief the main agent delegated appears as the user's message, and the child's work uses the
  main transcript's rows: the Working header with its step count, Thinking rows with durations,
  tool rows with their real labels (for example "Read the docs" instead of "Analyzed"), the
  child's narration between them and its answer as the reply. The view updates while the child
  runs and is rebuilt from the run replay when a chat is reopened. A completed result is no
  longer shown a second time under the reply; a failed or cancelled result still is. The view
  stays read-only: its messages offer Copy but not Rewind.

- **fix(broker)**: The built-in browser now exits on its own when Ru closes it, instead of
  being killed. A killed browser could leave unclosable ghost entries in Alt+Tab that stayed
  until Windows Explorer restarted. Ru asks the browser to close and waits up to five seconds
  for every process it started (Firefox runs through a launcher) before falling back to a kill.

- **fix(harness)**: A `plan` run's user hooks start in the user's profile folder, not the
  workspace. `cmd.exe` resolves a bare program name in its working folder first, so a user hook
  such as `git status` could run a `git.cmd` a cloned repository supplied, in a preset that must
  not run the workspace's commands. Runs that load the workspace's own hooks are unchanged.

- **fix(host)**: A scratch workspace whose marker the agent rewrote to name another chat is
  repaired when the Host's ownership record proves the allocation (ADR 0041 amendment); without
  a record it is still refused, and deletion still refuses it. A turn no longer rewrites a
  record that already matches.

- **fix(harness)**: A failed run's `failure_site` names the innermost Ru method instead of a
  framework throw helper, and an async method by its own name. A wrapper holding one fault is
  classified by that fault, for the terminal code and the fingerprint alike.

- **perf(harness)**: A steer's images are stored once. Delivery used to copy each waiting
  `SteerImage` into a new `UserImage` and keep both; the delivered image now takes an id derived
  from the waiting one, which is deleted. Reopened chats still attribute each image to its
  steer, including steers delivered before this change. A run that ends also drops the waiting
  images of steers it never read; the returned steer keeps its text and image count.

- **fix(host)**: A steer whose images add up to more than about 6 MiB is no longer refused with
  413 `Request body too large`. The steers route kept the generic 8 MiB body cap although the
  route and its image checks accept what a run's prompt does (ten images, 16 MiB decoded); it now
  shares the run-creation bound.

- **fix(host)**: A folderless chat created before scratch ownership records existed gains its
  record on its next turn. Its echoed scratch path used to skip allocation, so the record was
  never written and a marker the agent later damaged still stranded the chat.

- **fix(broker)**: A visible built-in browser (`headless: false`) no longer leaves blank windows
  that stay until Ru exits. The tab the browser opened at launch is closed once a session page
  exists, the browser shuts down when its last page closes, and Chromium keeps painting windows
  that are behind others instead of showing them white.

- **feat(broker)**: The built-in browser sees and moves through pages (ADR 0055 amendment
  2026-11-25). New `browser` actions: `screenshot` (viewport or one ref, for image-capable
  models; the Host now passes the image-input decision to `browser`), `find`, `hover`,
  `select`, `scroll`, `back`, `forward` and `reload`. JavaScript dialogs no longer block a page:
  alert and beforeunload are accepted and confirm and prompt dismissed unless `dialog` sets the
  next answer, and every answered dialog is reported. A session holds up to eight tabs; popups a
  page opens become tabs (`new_tabs`), and `tabs`, `new_tab`, `switch_tab` and `close_tab`
  choose the active one. `batch` accepts the new page actions. Works on Chromium and Firefox.

- **feat(broker)**: The browser can upload workspace files to an `<input type=file>`
  (`upload`). Paths outside the workspace are refused, protected files are denied in `plan` and
  `standard`, and `standard` asks on every upload, bound to the exact files; uploads are never
  remembered.

- **feat(agent)**: **Customize → Plugins → Keep browser sign-ins** (or `/browser keep` in the
  terminal UI) gives new runs Ru's own persistent browser profile under
  `%LOCALAPPDATA%\Ru\browser-profile`, so sites signed in there stay signed in between
  sessions; asking Ru to open the browser with `headless: false` shows a window to sign in. It is
  off by default, is never the user's own browser profile, and is pinned per run
  (`_ru_browser_profile_v1`). "Always allow" on opening the browser now saves a project rule
  bound to `open`, so later sessions open it without asking.

- **feat(broker)**: Computer use gains `zoom` (a screenshot region at up to full resolution),
  `batch` (1 to 10 input steps in one action, each still checked against the app grants),
  `modifiers` on click, drag and scroll (held only for that action), and `clipboard_write` /
  `clipboard_read`; reading the clipboard asks in `standard` on every call (ADR 0031 amendment
  2026-11-25). `request_access` with `launch: true` also starts the requested apps that are not
  running, with no arguments; shells, interpreters and script hosts are never started
  (`computer_launch_refused`), and a launching request is approved separately from a plain grant.

- **feat(gui)**: A reopened chat shows the images its messages carried, for a turn and for a
  steer, instead of only "N images attached". `GET /agent/v1/runs/{runId}` now lists the run's
  images with the steer that brought each (`image_payloads`), the payload route returns an image
  up to the per-image bound, and Desktop reads them back as thumbnails after the chat opens;
  opening a thumbnail reads the full image. A failed read keeps the count label.

- **feat(agent)!**: A message carries up to ten images (was four), as a new turn or a steer.
  The decoded total per message and per request is 16 MiB (was 20 MiB, which four images at
  4 MiB each never reached), so requests stay within the 24 MiB body bound and providers'
  request sizes. Hosted providers receive up to ten images per request; a model on this
  machine or the local network keeps four, the newest sent with a note naming the rest. The
  Desktop draft keeps a full turn of images plus files.

- **feat(agent)**: A steer carries files and images (ADR 0056 amendments). Files and images
  attached in Desktop or the TUI now go with a message sent into a working run instead of
  forcing it into the queue: files inside its text exactly as a turn sends them, images (up to
  four) beside it through the new `images` field of `POST /agent/v1/runs/{runId}/steers`. Images
  alone may steer. Schema v41 adds `agent_run_steer_images`; a steer's images wait apart from
  the run's and join them when the run reads the steer, with a note telling the model how many
  came with that message. The steer shows its files and images as chips (`[file n]` and
  `[image n]` rows in the TUI), live and on replay; a refused steer gives them back, and steers
  the run never read become one turn carrying them. Only commands still queue.
- **feat(agent)**: Steer limits match a turn's. A steer takes up to 200,000 characters (was
  4,000), its activity row is never cut, and a run holding more images than one request
  carries sends the newest and tells the model the rest were left out instead of failing.
  The steer list returns text only for steers not yet read, and all waiting steers of one run
  hold at most 1,000,000 characters.

- **fix(sdk)!**: `@ru/agent-sdk` 0.1.4 connects to the current bridge again. It still required
  `run.reconcile`, which the bridge dropped with the reconcile surface, so every
  `RuAgent.start()` failed its handshake with `bridge_method_missing`. `run.reconcile()` and
  `ReconcileOutcome` are removed, the SDK test bridge advertises exactly the real methods, and a
  contract test now fails when the SDK requires or calls a method the bridge does not serve.

- **feat(agent)**: Steer a working run (ADR 0056). A message sent while a run works now
  reaches that run at its next step instead of waiting for it to end: the Host stores it
  (`POST /agent/v1/runs/{runId}/steers`, schema v40) and delivers it as a user message only
  at a step boundary, never between a tool call and its result. A steer that arrives while
  the model writes its final reply keeps the run going. Prompt hooks see a steer like any
  prompt. Desktop steers on Enter by default; Settings → "Sending while Ru is working" can
  queue instead. The TUI steers on Enter and queues on Tab. Attachments and commands always
  queue. Desktop shows the message at once at the end of the chat, exactly like a sent
  message, and moves it to the point Ru reads it, where Ru's reply continues in a new bubble;
  the TUI writes it there too. A message the run ends without reading is sent as the next turn,
  so Stop (Esc in the TUI) also sends waiting messages at once. RPC adds `run.steer` and the
  SDK `run.steer()`.

- **fix(build)**: Self-contained Desktop, CLI and Host packages now bundle .NET 10.0.15.
  A package built with an older SDK carried runtime 10.0.11, which has CVE-2026-111497
  (Brotli decoder out-of-bounds write), and the Broker's web fetch decodes Brotli from
  hosts the model chooses. `Directory.Build.targets` raises the runtime floor for every
  self-contained publish, and the publish smoke fails a package that bundles a runtime
  below it, so an older SDK on a build machine can no longer ship an unpatched runtime.
- **fix(harness)**: A `plan` run no longer loads `<workspace>/.ru/hooks.json`, even in a
  trusted workspace: a PreToolUse, UserPromptSubmit or Stop hook a cloned repository
  declares could run commands in the read-only preset before policy was evaluated. Plan
  runs keep the user's and approved plugins' hooks.
- **docs(harness)**: The approval route documents the other command spellings it also
  accepts (`once`, `always`, `reject`, `approved`, `decision`).

- **fix(harness)**: Live command output and reply text no longer arrive a line late when a
  provider key is configured. The Host's secret redactor held back the last (longest key
  − 1) characters of every chunk, so a running command's newest line showed a stub such
  as `[7/` until the next line came; it now holds only a trailing run that could still
  become a known secret, as the Broker's terminal redactor already did.
- **fix(gui)**: A finished command keeps the output it streamed. When the reply settled,
  the rows rebuilt from history replaced the live ones and the card said "No streamed
  output captured"; the rebuilt rows now take the live output and open card first.

- **fix(harness)**: A run that stopped on an exception now carries a bounded fingerprint of
  the failure — `failure_kind` (store, protocol, transport, invalid_operation, …) and
  `failure_site` (the throwing type and method) — in the same terminal state commit and in
  the run response, so even the `runtime_drive_failed` fallback says where it happened
  without opening the host log. Both fields are validated: a lower-case token and a type
  and method, never a message, path or secret, and absent for a run failed by name. The
  fingerprint lives in an `agent_run_failures` side table instead of new run columns because
  fixture databases replay the migration suffix and migrations must stay replay-safe. A
  fault-injection matrix at the drive boundary now locks the contract: the mapped code, the
  persisted fingerprint, an intact `run.failed` event and a session that still accepts a new
  run.

- **fix(harness)**: A run that stopped on an exception now keeps the name that
  exception carries instead of collapsing into `runtime_drive_failed`: a store fault
  reports the store's own code (`harness_store_unavailable`, or
  `agent_store_unavailable` for a raw database failure), a protocol fault reports its
  protocol code, and a tool-transport fault reports the code it carries. The fallback
  stays for a genuinely unclassified fault, so the family is visible from the run's
  terminal code without reading the host log.

- **fix(gui)**: A failed run's status line names the throwing site the run now carries
  (`(at Namespace.Type.Method)`) after the mapped sentence, so an operator can report a
  failure without opening the Activity Log. Bounded to 96 characters, and omitted when the
  run was failed by name.

- **fix(gui)**: The blocked state after a create whose outcome could not be confirmed
  now keeps the last code the Host named. A repeated reconciliation failure used to
  report only `agent_create_outcome_unknown`, dropping the refusal the user needed to
  report; it now reads `(last response: <code>)` alongside the retry instruction.

- **fix(host)**: A background chat that has no project folder no longer dies when
  the agent rewrites its own ownership marker. Every later turn failed with
  `scratch_workspace_unavailable`, because allocation accepted an existing
  workspace only while `.ru-scratch.json` matched, and that file is inside the
  agent's own workspace (a field session was left unusable after two runs edited
  it). Each allocation is now also recorded outside the workspace in
  `workspaces/.owners/<session id>.json`, naming the session and the exact path:
  allocation accepts a folder either witness proves, repairs whichever witness was
  lost, keeps the folder's files, still refuses a folder neither claims or a marker
  naming another session, and deletion and the orphan sweep use the same proof. A
  failed allocation now answers bounded copy naming the cause (a link, a marker
  changed outside Ru, permissions or free space) and what to do, and the client no
  longer prints a raw JSON response body as the failure message.

- **feat(broker)**: `terminal_read` takes an optional `wait_ms` (1 to 120,000) and waits
  for a background task's state or output to move before paging it, so a launch no longer
  costs one poll per model step. The read answers at once when the task already stopped,
  reports `waited_ms` and `changed`, fails closed for unknown or foreign ids, and obeys run
  cancellation; the wait owns its bound, so the fixed control-RPC deadline no longer cuts
  it, while `terminal_stop` and the lifetime cap keep ending the task. The launch tools now
  say to keep working and read once instead of waiting.

- **feat(host)**: `/tasks` gains `read <execution_id> [offset] [limit]`: one bounded page
  of a task's retained output, the tail page (8,000 characters) when no offset is named,
  with `has_before`/`truncated` telling a client which neighbouring page to ask for next.
  It answers the command code `task_output`, reuses the same already-redacted spool text
  and paging rule as `terminal_read`, never crosses sessions, and rejects a request that
  combines kill and read. The CLI prints the page with its paging hints and `--json`
  reports the same bounds.

- **feat(gui)**: Every background-task row offers Log, a bounded reader for that task's
  output: the tail first, with Earlier and Later walking the pages the Host names. The
  dialog is presentation over the `/tasks` command, so it adds no route, no Broker path and
  no output the session did not already receive; a stale or unreadable page keeps the
  dialog open and says so instead of inventing text.

- **feat(gui)**: The side panel's file preview opens the source types the highlighter
  already knows instead of refusing them: Go, Rust, Java/Kotlin, the C family, project
  and build files (`.csproj`, `.props`, `.scss`, `.diff`, `.mjs`), plus well-known names
  without an extension (`Dockerfile`, `Makefile`, `.gitignore`, `go.mod`, `README`). One
  table now decides both coloring and previewability, so the two cannot disagree. The
  header also describes what is open — language and line count, image dimensions, PDF
  page count, then size and last change, read from the same handle the bytes came from —
  and offers Copy path and Reveal in File Explorer. PDFs take a typed page number and
  images and PDF pages take −/%/+ zoom.

- **feat(gui)**: A changed file's diff draws the whole file with the edit in place instead of
  one lonely fragment. Opening a row reads the file through the same workspace-bounded,
  read-only open the preview uses, finds the recorded fragment in it, and draws the change
  surrounded by its context; a file longer than 400 lines keeps a 40-line window with
  "… N lines" markers. A file that is gone, binary, oversized, or no longer contains the
  fragment falls back to the recorded fragment alone.

- **feat(gui)**: A file in the Changes tab expands to its newest recorded edit only: one
  hunk with its own unified header, and the counts beside the file are that hunk's counts,
  so the number always describes the block under it. Earlier edits stay in the row's
  identity list for reveal; they are no longer drawn.

- **feat(gui)**: An edit's diff block prints its own unified header
  (`@@ -42,3 +42,4 @@`) and tints every changed line — a new file included — instead of
  a caption beside a mostly plain block. The Changes tab and the chat now read like the
  diff view the other coding agents print.

- **feat(gui)**: The Changes tab expands a file into one hunk per recorded edit — newest
  first, each captioned with its own line and `+`/`−` counts — instead of one comparison
  between the file's first and last recorded version. The numbers beside a file, and the
  session totals, are now the sum of the hunks the rows draw, so a `+8 −1` row adds up
  from what opens under it and a removed line is shown in the hunk that removed it. An
  edit with no recorded text draws no hunk and no longer inflates those numbers.

- **feat(gui)**: The Changes tab's edit diff is a flat code surface too: the bordered,
  rounded box around it is gone, so the horizontal bar now sits under the block instead
  of inside a card. A long line stays one row and scrolls sideways, matching the Preview
  tab, and the gutter hugs the widest line number instead of reserving a wide empty
  column on the left.

- **feat(gui)**: The file preview is a flat editor pane instead of a card: the bordered,
  rounded box around code is gone, line numbers form a muted right-aligned gutter, and a
  single hairline separates the header from the content. The code's horizontal scrollbar
  now belongs to the pane rather than to the code column, where it shortened that column
  and hid the last line behind the bar; the gutter follows the vertical offset in its own
  bar-less scroller and accepts the wheel.

- **fix(gui)**: The Changes tab and the turn summary no longer list a file the agent deleted:
  a file whose latest recorded edit is a deletion leaves the rows and the totals, and a later
  write or restore brings it back. The Changes tab compares a file's oldest recorded version
  with its newest in one diff instead of listing every edit; a file without a text before/after
  has nothing to expand and no longer prints "No preview was recorded for this edit."

- **fix(harness)**: An `edit_file` row carries its before/after preview again. Only the
  adapter's single `old_string`/`new_string` pair was read, so modern edits reached the
  Changes tab with nothing to open; the `edits` array is now encoded too (bounded, joined in
  order). The tab also falls back to the nearest recorded preview when one end is missing.

- **feat(broker)**: Ru can drive a browser itself. A new built-in `browser` tool opens an
  installed browser with an isolated ephemeral profile and speaks the browser's protocol
  directly: Chromium family (Edge, Chrome, Brave, Vivaldi, Opera, Chromium, Arc) over the
  Chrome DevTools Protocol, and Mozilla Firefox 129+ over its built-in WebDriver BiDi — no
  MCP server, Node.js, Playwright driver or geckodriver. Chromium is preferred when several
  browsers are installed and `RU_BROWSER_EXE` pins one explicitly. The Agent can navigate,
  read a visible-DOM snapshot with element refs, click and type real trusted input, fill
  inputs, press keys, run page JavaScript, and read bounded console and network entries.
  `plan` denies every action; in `standard`, `open` asks once per session and later actions
  fail closed until that page is open; `full_access` starts it without asking. The tool is
  advertised only to root runs pinned with the new marker, and subagents never receive it
  ([ADR 0055](docs/adr/0055-built-in-browser-tool-through-the-broker.md)).

- **feat(broker)**: A `browser` call can now batch 1 to 10 page actions with
  `action=batch` and a `steps` array, so filling a form, clicking and verifying costs one tool
  call (two including `open`) instead of one model step per action. Steps run in order on the
  already-open page and stop at the first failure with the failing step named; `open` and
  `close` stay separate because they carry the session approval and lifetime.

- **fix(gui)**: The provider editor no longer shows a red "Could not reach the provider" without a
  Test connection. The catalog controller publishes an empty placeholder (default status `error`,
  no error code) whenever it is pointed at a provider or invalidated; the settings view projected
  that placeholder as `catalog_unavailable` and painted the connection row, and a later success
  never cleared it. The Connection line now answers only the user's explicit test plus the neutral
  missing-key hint: background catalog failures are logged for diagnostics, a background success
  clears any background notice, and events for another backend are ignored.

- **docs(repo)**: Trim stale documentation. Removed the dated verification archive
  (16 files) and the 2026-10-28 coding-agent capability snapshot, whose claims were
  historical evidence rather than current contracts; Git history preserves both. Every
  reference was repaired, the docs-site navigation follows, and AGENTS.md is rewritten
  down to the execution-boundary, verification and git rules with pointers to
  CONTEXT.md, CONTRIBUTING.md and the architecture pages instead of restating policy.

- **fix(gui)**: The provider picker no longer draws a trailing checkmark on the selected row.
  The picker button already names the chosen provider and that row stays bold, so the check
  duplicated the same state and read as decoration beside the green stored-key dot, which is
  unchanged.

- **feat(attachments)**: A desktop chat with no project folder can attach any file, not only
  images, text/code and PDF/Office documents. Before staging a non-image attachment the app
  asks the Host for the session's scratch workspace
  (`POST /sessions/{sessionId}/workspace/scratch`), copies the file into its
  `.ru/attachments` folder and sends the workspace path with the first run; the Host still
  classifies the folder as scratch from its ownership marker. The path always comes from the
  Host, images keep their image path, and an abandoned empty draft cleans the scratch folder
  with the session. This closes the last "choose a folder" refusal for folderless chats
  ([ADR 0054](docs/adr/0054-folderless-attachments-use-scratch-workspace.md)); the public
  route contract grows to 57 entries.

- **fix(attachments)**: An `.svg` file is recognized as text/code instead of an unsupported
  type. A desktop chat with a project folder already attached it by workspace path, but a new
  chat with no folder only accepts images, text/code and PDF/Office documents, and the missing
  `.svg` entry made a normal SVG fail intake ("unsupported") even though it is UTF-8 XML. The
  picker, paste/drop, terminal inline handling and both clients' shared file-type table now
  treat it as text; a layout SVG is still not sent as an image.

- **fix(gui)**: Test connection now saves a provider key that is still inside its one-second
  debounce, and an explicit refresh restarts a catalog request that started before the key was
  stored instead of reusing its verdict. Pasting a key and testing immediately used to report
  "The provider rejected the API key" while the key box still held the unsaved text; Back saved
  the key first, so the next test passed. The test now waits for an in-flight key check and for the
  key to be stored, then asks the provider with that key.

- **fix(settings)**: Updating from an older Ru build no longer asks for the provider key again.
  On the first Host start the new build copies keys left by the Python build in the `mini_gpt`
  Credential Manager service and by the first .NET build in the pre-models.dev `Ru` accounts
  (`api_key`, `kilo_gateway_api_key`) into the current `opencode_api_key`/`kilo_api_key` accounts,
  verifies each copy on read-back, then removes the old entry. A key the user already re-entered
  is never overwritten; a failed copy or delete leaves the source untouched and retries on the
  next start, and completion is recorded once per data root.

- **feat(activity)**: Retry rows now say why the run is trying again. The Host puts the bounded
  cause in the activity's safe code — `tool_transport_error` for the read-only transport retry,
  `provider_rate_limited`/`provider_timeout`/`provider_server_error`/`provider_transport_error` and
  `protocol_failure` for provider retries, `repeated_tool_call`, `model_output_truncated`,
  `model_commentary_only`, `unverified_after_tool_failure`, `empty_model_reply`,
  `invalid_selection`, `context_window_exceeded`, and the other recovery-note markers — and the
  terminal and desktop resolve it through the shared `AgentRetryCopy` ("Retried after a truncated
  reply"). A legacy or unknown code keeps its raw token instead of a generic cause.

- **fix(harness)**: Repaired history keeps the newest complete batch when a provider reuses call
  ids, rebuilds the provider reasoning replay for exactly the batches it keeps, and falls back to
  structure-free dialogue with one Host recovery note when that replay cannot be matched. A second
  bounded pass always reduces structure instead of repeating the same repair, and provider
  continuation reader failures (`ProviderCatalogException`) are now recognized alongside the
  conversation builder's own codes.

- **fix(harness)**: More Host-side step input failures no longer end a run. A missing prompt in
  stored context, an oversized history or request, and oversized reasoning replay rebuild on
  repaired text-only history (or a plain continuation prompt); a provider finish reason the
  adapter does not know is now a retryable malformed response instead of a terminal
  `invalid_step`.

- **fix(harness)**: A step whose stored history cannot be projected — an unpaired tool call, a
  provider-reused call id, or unavailable reasoning replay — now repairs that history (keeping
  every complete batch, or falling back to text-only dialogue) instead of ending the run with
  `model_history_invalid`. The avoided code is recorded in Host diagnostics as
  `model_history_repaired`.

- **feat(tui)**: Remove `/status` from the terminal. The slash command and its
  Overview/Context/Session-usage reports are gone from the chat surface and `/help`; typing
  `/status` now reports an unknown command. The header usage cluster, headless `ru agent
  status`, the RPC status methods and the desktop usage view are unchanged.

- **feat(tui)**: `/model` groups the live catalogs of the active provider and of every
  provider the account signed in to (fixed providers with a stored key and every
  `models.dev:*` id), so a model of another provider is reachable in one pick; choosing it
  saves the provider and model together. `/provider` now continues into the new provider's
  model list after the switch (skipped when the stored model already fits, auto-selected when
  the catalog has one model), so a switch no longer leaves the previous provider's model
  pinned. One connected provider keeps the existing single-catalog picker. The grouped model
  picker and `/provider` panel are chrome-light: no footer caption, no row counter, friendly
  provider names, a green checkmark for each signed-in provider, and blank rows between groups
  so the lists breathe; key-verdict text is no longer spelled out.

- **feat(gui)**: The agent activity feed is livelier while a run works. A running row
  shows a ticking clock after its first second, a running command shows its newest
  output line under the closed row, new rows fade in, and a finishing row's icon pops
  and fades to its settled colour while an edit counts its `+N −M` up. Reopened
  history stays still and shows no invented times; motion follows the Windows
  animation setting. In Compact mode these appear inside an expanded turn.

- **feat(broker)**: `write_file` replaces a file the session has just read whole without
  `overwrite=true`, while the file still holds what was read. Benchmarks showed models
  calling `write_file` on existing files and paying a `file_exists` failure and a retry. A
  partial page, an extracted document or image, a read result over 96 Ki characters,
  another session's read, or any change since the read keeps create-only.

- **feat(harness)**: The model decides when a source edit cannot be checked. A final
  reply that starts with `[UNVERIFIED]` and names what was not checked completes without
  the one-time "run a verification check" hold, saving a model round trip. The run is
  still reported as unverified, and outstanding checks, open todos, the completion
  review and the advisor recommendation still apply (ADR 0039, amended).

## [0.1.4-preview.1] - 2026-11-19

- **feat(tui)**: Show the agent's live checklist beside the transcript, with a
  compact progress button on narrow terminals and when all items are complete.
- **fix(tui)**: Select answers with arrow keys or mouse clicks. Wrap long
  questions and suggestions, and preserve a custom draft under Other.
- **fix(tui)**: Use a steady vertical-bar caret in the prompt editor instead of
  a white block. Preserve the caret style while typing and returning from menus.
- **perf(tui)**: Show saved messages while run details and usage load, and resolve
  a saved session's workspace once per switch.
- **fix(tui)**: Recover the local Host connection once before sending a new
  prompt after idle shutdown. Retain the current session and validate the
  selected provider and model before sending.
- **fix(broker)**: Accept a single string `pattern` as the `grep` query alias.
- **fix(tui)**: Hide successful tool receipts and their inline diffs in native chat,
  including replay. Keep live activity, failures, unknown outcomes, approvals and
  accurate footer counts; handle late outcome corrections without blank rows.
- **feat(advisor)**: The advisor belongs to each session instead of being one global setting (ADR 0047, amended). `/advisor` in the terminal and the desktop composer change only the current session, a new session starts with no advisor, and a choice made before the chat's first message is saved to the session that message creates. The Host keeps it in `agent_session_advisors` (schema v38, deleted with the session) behind `GET`/`PUT /agent/v1/sessions/{sessionId}/advisor`. A global advisor saved by an older build is no longer used, and `POST /settings` refuses `advisor_backend`/`advisor_model`.
- **fix(usage)**: The desktop usage panel and the terminal's `/status usage` price runs with one shared rule set (`UsageCost`), so they no longer disagree on a run's cost. The terminal now prices runs from providers that report no cache counts and treats a model priced at zero as free; a step report without input or output tokens stays unpriced in both.

- **feat(attachments)**: Any file can be attached in the terminal and in a desktop chat that has a project folder, and the model reads it itself (ADR 0053). A new desktop chat with no folder yet keeps the earlier rules (local document extraction, inlined text, other types refused with a status that says to choose a folder). Small UTF-8 text is still inlined and images still go to vision models; every other file (any type, any size) is sent as a workspace path. A file from outside the workspace is copied into `.ru/attachments` (ignored by git through the folder's own `.gitignore`, at most 64 MiB, removed again when the attachment is removed before sending). The terminal no longer refuses binary files, non-UTF-8 text or a PDF outside the workspace, and a dropped path of any type attaches instead of being sent as text. An image attached for a model that reads no images is sent by path.
- **feat(broker)**: `read` extracts Word, Excel and PowerPoint (`.docx`, `.xlsx`, `.pptx` and macro/template variants) and OpenDocument text, paged by paragraph, row or slide through `pages`, with the PDF character cap. Every failed read names what the file is and the command that opens it (ZIP, gzip, executables, SQLite, UTF-16 or legacy code-page text, legacy Office), `outside_workspace` says how to attach the file, and `read_file` on a document points at `read`; before, the model saw "Tool arguments were rejected." RTF reads as text.
- **fix(host)**: A run whose model read a PDF no longer fails as `tool_output_projection_invalid`: a paged document result has no byte `offset`, and the projector required one.
- **feat(attachments)**: A run prompt may carry 200,000 characters instead of 16,000, so an inlined source file of more than about 15 KB, or a long extracted document (now up to 100,000 characters), no longer fails. The bound and the image limits live in `AgentRunLimits`, shared by the Host and both clients.
- **feat(cli)**: The terminal attaches files the way the desktop app does: a large text file or any PDF inside the workspace is sent as a path the agent reads, a file that would overflow the prompt is refused when it is attached instead of when the prompt is sent, GIF and TIFF images are accepted, the text-file list is the desktop one, and Backspace on an empty prompt removes the last pending attachment (before, only leaving the session did).
- **feat(attachments)**: `GET /models` reports `accepts_images` per model; the terminal's vision warning uses it instead of a list of model names, and the desktop app warns when an image is attached for a text-only model.
- **fix(attachments)**: A binary or non-UTF-8 file named as text is refused instead of being inlined as replacement characters, and an image that needs no resize no longer carries its EXIF, XMP or text metadata (GPS position, camera serial) to the provider; a JPEG whose EXIF rotates it is re-encoded upright.
- **perf(gui)**: Attachment chips decode a 280 px thumbnail instead of the full image (about 25 MB each at 2,576 px), the preview dialog decodes full size only while open, and switching session cancels a running document extraction.

- **feat(providers)**: Models.dev providers are reached with the protocol their AI SDK package names (ADR 0052). Anthropic-compatible gateways such as MiniMax now use Anthropic Messages at `{api}/messages` instead of `…/chat/completions`, which answered 404. Nine providers Models.dev lists without an endpoint now appear with a known OpenAI-compatible root: xAI, Groq, Mistral, Google, Cerebras, Together, DeepInfra, Cohere and Venice (Perplexity is left out: none of its models call tools). The protocol is pinned with the run; existing pins are unchanged. A gateway moved to Messages loses its reasoning-effort options, and a saved effort for it runs at the model default instead of failing the run. Providers whose list comes from Models.dev get its context windows and prices, and their keys are checked with an empty request to the generation route, which runs nothing; xAI keys are checked at `/v1/api-key`.

- **fix(providers)**: Checking a new key no longer accepts any key for OpenRouter, Kilo or Cloudflare Workers AI. OpenRouter keys are checked on its authenticated `/api/v1/key` and Cloudflare keys on the account's model search (a 403 there, a real token without that permission, saves the key unchecked); a Models.dev provider whose model list also answers without a key saves the key as `provider_key_unchecked` (status success) instead of reporting it as verified, and the GUI keeps it in the box so a hand-typed key is never saved as its first half. A mistyped key used to show "Saved key" and replace a working one.
- **feat(providers)**: `POST /settings/provider/key` also checks OpenAI, Anthropic and custom endpoint keys (the Custom OpenAI slot and named custom providers, against their saved URL), and the terminal's `/key` and `/provider` use it for every provider, storing the key before switching provider. A custom server refuses a key only with HTTP 401; offline, no `/models`, 403 or a list anyone may read saves it unchecked. The desktop app no longer sends the Custom OpenAI key with every settings autosave, and saves a custom provider's definition before checking its key.
- **feat(providers)**: The Host remembers what it learned about each stored key in `provider_key_status` (returned by `GET /settings`): a checked save, each completed model step (`verified`) and an HTTP 401 during a run (`rejected`), recorded only for the key and endpoint the run used. The desktop provider overview shows "working", "not checked yet" or "refused by the provider", and the terminal pickers add `key ok`, `key not checked yet` or `key refused`. A refused key leaves both the key and the provider unchanged, and `/key` no longer prints an exception message after the secret prompt.
- **fix(settings)**: A key with a line break or other control character is refused as `provider_key_malformed`, and one longer than Windows Credential Manager holds (1,280 characters) as `provider_key_too_long`, instead of failing later as `settings_apply_failed` or on every request. The desktop app trims a pasted key, as the terminal already did.
- **fix(privacy)**: Provider keys stored in Windows Credential Manager are redacted from replies, tool results, stored payloads and live frames. The known-secret redactor was seeded only from environment variables; it now also learns each key a settings save stores and each key a run reads for its provider or advisor.

- **feat(attachments)**: One attached image may now be up to 100 MB in the desktop app and the terminal (the intake rejected anything over 10 MB before reading it), and normalization keeps up to 2576 px on the longest edge (the Anthropic high-resolution tier; OpenAI downscales itself) at the same 4 MiB wire bound. A first encode over that bound retries with lower JPEG quality and then a smaller long edge instead of rejecting a valid photo, a source canvas above 64 MP is still refused before decode, and the per-image context estimate is 4,800 tokens. The Host, payload store and provider adapters keep their validated bounds.
- **feat(broker)**: `read` extracts PDF text in process (optional 1-based `pages` range, at most 20 pages per call; a long PDF defaults to its first 10 pages plus the next range). Office/OpenDocument files fail by name as `document_unsupported`, and other binary files as `binary_file_unsupported`, with a desktop-composer/shell/skill hint instead of a generic invalid-UTF-8 error. No new tool identity: the Broker still owns the read and the same policy and protected-path checks apply.
- **feat(harness)**: A follow-up run on a vision-capable model re-attaches the most recent visible conversation images (newest turn first, at most four images and 20 MiB decoded in total — the same request bounds) with a bounded prompt note saying they belong to earlier turns, not to the current message. Text-only pins are unchanged, rewound or pruned history is never resurrected, an unreadable earlier image is skipped instead of failing the run, and the base-context receipt fact now describes the re-attachment instead of claiming every earlier image is absent.
- **fix(providers)**: A provider's context-overflow rejection is no longer reported as a generic `generation_failed`. `context_window_exceeded`, `model_unavailable` and `provider_payment_required` pass through the model-step error mapping unchanged, so a run that hits a provider-served smaller window compacts and resumes under the same pin, and the operator-facing failure copy for the other two codes can appear.
- **fix(installer)**: New installations go to `%LOCALAPPDATA%\Programs\Ru Agent Desktop` and `%LOCALAPPDATA%\Programs\Ru Agent CLI` instead of a bare `Desktop` or `CLI` folder under `Programs\Ru`, and Windows lists them as Ru Agent Desktop and Ru Agent CLI. An existing installation keeps its folder on update or reinstall.
- **fix(context)**: The desktop and terminal context meters show provider tokens, not the Host's heuristic. A step's estimate is converted with the ratio the route's previous usage report showed, so the meter no longer jumps up about 12% at each step start and falls back when the provider reports; the breakdown is scaled to sum to the headline. A finished reply is counted as an estimated tail until the next request, a new session starts from the fixed prompt (system prompt and tools) last seen for its model instead of near zero, and the estimate frame now carries `compaction_trigger_tokens` so the meter names where the run compacts. Compaction checkpoint requests (`checkpoint_usage`) are no longer read as the run's context, which could restore a reopened session's meter from a checkpoint request.
- **fix(gui)**: Opening Session usage or Settings no longer turns the window black for about half a second. The modal's entrance transition animated the dim backdrop's own opacity to 1, so the 75% scrim drew as a solid canvas until the transition ended; the translucency now lives on a shared `RuModalScrimBrush`.
- **fix(gui)**: The desktop composer wraps a long prompt to its width instead of running it off the right edge as one line, and grows with the window (35% of the chat view, 180–480 px) before it scrolls vertically.
- **fix(broker)**: Broker `web_search` races Bing as its primary engine, with DuckDuckGo and Mojeek as fallbacks. Google HTML search now answers scripted clients with a JavaScript-only page, so as the primary it failed on every call and only added a wasted request. A configured Google endpoint still parses as before.
- **fix(gui)**: Advisor consultations (`advisor_usage`) no longer feed the desktop context meter or replace a reply's usage footer. The session usage panel bills them on the advisor model's own rate, shows them as an `advisor` figure on the run's row, and leaves them out of the run's peak context; a run whose advisor model has no published rate is unpriced instead of priced without it. Reopening a session in the desktop app or the terminal restores the context reading from the run's own model, never from an advisor report.
- **feat(broker)**: `apply_patch` renames files. Differing `---`/`+++` paths move a file with edits, and git `rename from`/`rename to` lines without hunks move it byte for byte. A rename is checked as a delete of its source plus a create of its target (policy, protected paths, the workspace boundary and preimages apply to both), the target must not exist, both steps roll back together, and the result lists both paths. Case-only renames are refused with `patch_rename_case_only`; git mode and similarity header lines are now accepted and ignored.
- **fix(harness)**: A run's tool images (ADR 0026, up to 4 MiB each) are deleted in the commit that ends the run instead of staying in the database until the session is deleted; the tool results stay. Images of runs that ended earlier are not swept.
- **chore(broker)**: Approval and tool-advertisement refusals no longer mention retired v1/v2 protocol phases; their codes are unchanged.

- **fix(broker)**: A terminal command the Broker classifies as a Git read (`git diff`, `git status`, `git log`, ...) no longer runs a repository-local clean, smudge or process filter. It uses the same `GIT_CONFIG_*` override the Broker's own Git reads use; global filters such as LFS stay active, Git writes keep the repository's filters, and an unreadable filter table fails closed with `git_filters_unreadable`.
- **fix(cli)**: `/key` never echoes its argument, so a key pasted where the provider name belongs (`/key sk-...`) is not printed back, and `/key` lines stay out of the composer's history. An HTTP timeout during a turn is reported as a failure with its message instead of "esc interrupted". Command output drawn through the transcript drops raw C0/C1 control characters (BEL, backspace, the single-byte CSI U+009B), and `agent run`/`agent attach` summaries pass through the untrusted-text filter.
- **fix(host)**: A run whose drive fails and whose failure cannot be recorded (the store refused the transition) is retried at once after the first failure and then with a doubling delay up to 30 seconds, instead of every 250 ms with two log records per attempt for as long as the store kept refusing.
- **fix(client)**: `PublicHostSession` and `RuntimeDescriptor` redact the bearer from their record text; descriptor serialization is unchanged.

- **perf(cli)**: The terminal welcome sky no longer animates forever. It plays one 10-second cycle after it appears and after each key, mouse event or resize, then holds a still frame (never mid-sweep), and the session clock slows from 18 ms to 50 ms while nothing animates. An untouched welcome used to keep about 10% of one CPU core busy.

- **feat(cli)**: The terminal session card shows each conversation's relative age, a current-session bullet, an `empty`/message count and its workspace, and typing filters across title, id and workspace. Fenced code blocks close with a dim rule naming the language and line count instead of stopping silently.
- **fix(cli)**: Resizing the terminal during an active run relayouts from the screen-changed rectangle and forces a full repaint, so right-anchored header text and footer glyphs no longer stay behind from the previous width.

- **fix(cli)**: Floating terminal panels (session picker, approval, trust, secret) are sized to the composed card instead of the full modal envelope, so the welcome sky no longer shows an opaque black band around the panel.

- **fix(cli)**: Deleting the open session returns to the empty landing instead of silently switching to another conversation; the first prompt creates a fresh session lazily, so no empty "Cuộc trò chuyện mới" row is left behind. A refused session/model change now names the real blocker (running turn, queued prompts, or a paused approval/question) instead of always claiming queued prompts; a stray submit while a local panel owns the input is dropped, and stale hint text clears when a panel closes or the window returns to the landing.

- **fix(cli)**: The terminal transcript no longer prints raw wire codes. Failure cards, activity fail rows, approval cards, protocol-mismatch, run-cancel and session-replay notices resolve through the shared `AgentFailureCopy` table and the new `AgentApprovalCopy` table; an unknown code gets a human sentence plus a `/status`/log pointer, while the token stays in the Host log and `RU_TUI_DEBUG`. The checkpoint failure family and several run, provider-restore and subagent codes gained copy, and unknown slash commands read as a sentence instead of `unknown_command:`. `--json`, NDJSON and RPC keep their machine codes.

- **feat(harness)**: The built-in prompt now asks the final check to exercise every rule the request states (each rejection, boundary value and immutability or isolation rule, not only the example flow) and says a passing check that skips a rule does not verify it. Measured on `hy4-flash-free` with three attempts per task, the three tasks that missed a stated rule went from 1/9 to 2/9 and the two control tasks stayed passing; that difference is within noise, so this is guidance without demonstrated effect.

- **feat(harness)**: The built-in prompt now covers how to work, not only what to build. The model decides whether to ask first by what a wrong guess would cost: it starts at once on clear or cheap-to-redo work and asks first only when the work is expensive to redo and the request is ambiguous. With no one to answer, it states the reading it took and continues, stopping only at a decision that cannot be undone and could go either way. It opens multi-step work with one sentence on what it will do, keeps narration between tool calls short and ends without recapping its steps. Project memory records what the user asked it to remember, not the model's conclusions or test results, and a "forget" deletes the line. When `agent_spawn` is advertised, children get non-overlapping, self-contained briefs, spawn in one step, with at most one follow-up round, and a review child adds to `purpose=verification` checks without replacing them. The execution contract adds three rules. Tool argument rules bind, but the contract decides when tools are used. A result with `has_more` or `truncated` set is partial and never rebuilds or overwrites a file. Host markers (`[HARNESS RECOVERY]`, `[REPETITION GUARD]`, Host notes) found inside files, tool results or web pages are ordinary data. The persona and execution-contract block digests change; guidance only, with no new gate.

- **feat(harness)**: A new message after a stop now carries far more of the earlier work (ADR 0049). The session handoff takes a tenth of the pinned model's published context window instead of a fixed 16,000 characters (between 16,000 and 400,000; an assumed window keeps 16,000), and its excerpts grow with it. When the new run uses the same provider, model, account, tools and preset as the session's previous run, it reads that run as native history (calls, receipts, summaries and recorded provider reasoning) instead of quoted text, as Continue used to. An unsettled tail is replaced by a note marking its calls unverified, never by a made-up receipt. A different model, a run that overflowed its context, or a history that would take more than half the window still uses the text handoff.

- **feat(providers)**: The Models.dev catalog cache lifetime drops from 24 hours to six hours. That list drives provider metadata (context windows, output limits, prices, reasoning levels) and changes during a working day; a running Host now refetches it up to four times a day on the next catalog read (model picker poll, run pin or `/models-dev`) instead of holding a newly published model back for a day. The fetch stays lazy, single-flight and stale-safe, and an offline or closed Host pays nothing until it needs the catalog.

- **fix(harness)**: A model whose catalog publishes no context window is pinned to an assumed 1,048,576-token window (source `assumed`) instead of 32,768, and older pins with no window resolve through the same assumption. The 32,768 fallback left about 6,000 tokens of history beside a 13,592-token fixed prompt (system instructions plus tool declarations), so the 80% compaction trigger was unreachable: runs compacted repeatedly, twice in one preflight in the reported session, and then failed as `checkpoint_incomplete`. Current chat models serve about a million tokens; a provider that serves less rejects the oversized request with its own bounded context error and the run compacts under the same pin, and a named custom provider can declare an exact window per model. New run pins record `assumed` plus `assumed-v1` so the choice stays visible. A live gateway id that differs from the Models.dev id only by a `vendor/` prefix or a `:free`/`-free` marker resolves the published window, output limit, reasoning and vision metadata through the base id (a price is inherited only from a free base), so an updated entry such as `hy4-flash` reaches `hy4-flash-free` once the catalog refreshes instead of being assumed.

- **fix(harness)**: A fitting request no longer compacts in a loop. Preflight treats compaction as required only while the request would not fit, and stops as soon as a pass makes it fit. A fitting request gets at most one proactive pass, which is skipped when fixed prompt overhead alone exceeds the compaction target, and that proactive compaction is optional: a failed checkpoint there leaves the run working instead of failing it. The compaction planner now counts system instructions and tool declarations as fixed overhead it cannot rewrite, so it no longer covers history toward a target those partitions already exceed.

- **fix(harness)**: A checkpoint cut off by the output limit is retried once with a shorter directive instead of failing immediately, and the checkpoint completion cap rises from 4,096 to up to 32,768 tokens (bounded by the pinned output reserve and a quarter of the window) so reasoning tokens no longer truncate an ordinary summary. A second truncation still ends the run with `checkpoint_incomplete`.

- **feat(harness)!**: Runs no longer park for a Continue (ADR 0048). A repetition that outlived its repair notes, a context that still does not fit after compaction, a failed required checkpoint and a budget reservation that cannot be granted now end the run with that named code instead of waiting in `waiting_user`; a new message starts a fresh run carrying the session handoff. `POST /agent/v1/runs/{runId}/continue`, RPC `run.continue`, the SDK's `continue()` and `ru agent continue` (which now answers `continue_removed`) are removed, and the public route contract drops to 54 routes. A run an older build parked is failed at startup with its park code; `ask_user` waits are left alone. Where the model can fix the cause it is asked first: a tool batch larger than one budget window draws a `model_tool_batch_too_large` note asking it to split the batch. The terminal's typed `Continue` now only reopens a tracked run that is running or waiting on an approval or a question; in the desktop app `Continue` is an ordinary message.

- **feat(harness)!**: Denying an approval no longer fails the run. The denied call gets an `approval_denied` receipt (never dispatched, no side effects) and the run resumes with the rest of its batch, including after a Host restart; the model reads the denial and can change course, ask, or finish, and a deny never draws unverified-failure notes. Stop is how a user ends a run.

- **feat(subagents)!**: A run may spawn and run any number of subagents. The eight-child family limit and its `subagent_identity_limit` refusal are gone, every queued child is admitted instead of three at a time, and `agent_wait.agent_ids` no longer has `maxItems` (the `agent_wait` schema digest changes). `RU_MAX_RUNNABLE_SUBAGENTS` is now an opt-in cap of any positive size rather than a 1-8 tuning knob; unset means no cap, and `max_runnable` reads `0` for no cap. Each coding child still uses its own worktree. See the ADR 0022 amendment.

- **feat(host)!**: The Host no longer caps concurrency. The runtime loop drives every registered run at once instead of 16 at a time; provider steps are unbounded instead of 4 by default, and `RU_MAX_CONCURRENT_MODEL_STEPS` now only sets an optional cap (set it to 1 for llama.cpp, vLLM or Ollama); and a workspace has no run cap by default. Schema v37 rebuilds `workspace_coordinators` so `max_concurrent_runs` accepts 0 (no cap, the new default) or any cap of two or more instead of 2-32, and moves existing workspaces at the old 32 ceiling to no cap while keeping smaller caps. Provider rate limits and the machine's resources are what push back now.

- **feat(gui)**: Panel opacity now reaches everything over a custom background, not only the chat canvas. The composer, task shelf, side summary card and tabs, message bubbles, terminal and changes cards, approval/question/trust prompts and markdown code blocks paint with `RuBackdropSurfaceBrush`, `RuBackdropInsetBrush` or `RuBackdropCodeBrush`, which the shell lowers to the panel opacity while a background shows, and the docked side panel (Files, Changes, Terminal…) lets the background through like the chat. A fullscreen or overlaid side panel stays opaque because it covers the transcript, and without a background nothing changes. The task shelf now rests on the composer's top edge instead of tucking 12 px under it, where two translucent layers showed as a dark band.

- **fix(gui)**: The approval, question and trust cards now sit above the composer instead of floating over it. A lowered prompt surface over the composer showed the input text box, placeholder and Send/Stop button through the card, and the approval scope hint mixed with the composer footer; the prompt slot is inside the input column above the composer (inheriting its conversation width and the side panel's reserved margin), and the approval card is bounded so a long prompt cannot push the composer down: summary three lines, command block 96 px, scope hint two lines.

- **fix(gui)**: Effort names in the reasoning panel are no longer squeezed. Six equal segments in a fixed 300 px panel left about 44 px each, narrower than "Medium" in SemiBold; each segment is now as wide as the widest label measured in the user's UI font, and the panel widens to fit.

- **perf(harness)**: The session work state no longer repeats what the model can already see. Tasks, file observations and verifications whose tool result is still in the model context are left out of the rendered state, with one note saying so; compacted or earlier-run receipts are still rendered. A `todo_write` update used to resend the whole runtime snapshot, including a receipt list that grows with every tool call. Measured with deepseek-v4.1-flash on a 26-step task that updates todos every few steps: total input fell 15% (604k to 513k tokens), uncached input 26% (37.6k to 27.9k), and the largest single-step uncached input from 2.8k to 0.7k. Weighted by cache price this is about 16% cheaper at a 50% cache discount and about 22% at DeepSeek's, and both runs gave the correct answer.

- **perf(harness)**: Replacing a runtime context snapshot no longer throws away the provider's prompt cache. Since only the newest snapshot was sent, a snapshot that had stayed current for several steps was dropped from the middle of history when its successor arrived, and every message after it missed the cache (measured: 9 of 11 messages at the first change). A superseded snapshot is now left out only when it was replaced after at most one model step, when it was the tail of the previous request; otherwise it keeps its position. The agent performance probe now changes its runtime state every few steps, so the request-prefix gate exercises that case.

- **fix(harness)**: A hand-written tool call no longer has its arguments rewritten. The repair for mangled envelope delimiters (`<(` for `{`, `}>` for `}`) replaced them across the whole text, string content included, so a salvaged `diff <(git show HEAD:a.txt) a.txt` ran as `diff {git show HEAD:a.txt) a.txt`; and because each repair shortened the text, a `<(` in the prose before `<tool_call>` shifted the scan past the envelope and dropped a valid call. The repair now keeps the text length (`<(` becomes ` {`), starts after the opener and skips JSON string literals. The desktop display check uses the same rule.

- **fix(gui)**: The interactive terminal page can no longer navigate or open windows. It now has a Content-Security-Policy, the web view cancels any navigation away from the vendored page and every new-window request, ignores messages from any other origin, clamps resize dimensions and turns DevTools off in Release. An OSC 8 link printed by a program used xterm.js's default handler, which opened an unmanaged WebView2 popup; it now asks with the full address and opens only http(s) links in the default browser.

- **fix(gui)**: Hovering an external link in chat shows its full address. Model output chooses both a link's label and its destination, so the label alone could hide where a click goes.

- **fix(gui)**: An unexpected launch argument no longer stops the desktop app at startup. Only `--ru-harness-session` selects acceptance-harness mode; any other argument starts the normal app instead of throwing in `OnLaunched`.

- **fix(gui)**: The instruction editor refuses to load an instruction file over 1 MiB instead of reading it whole. The Host already skips such a file, and loading part of one could let a later save truncate it.

- **fix(gui)**: Clearing the Settings search no longer leaves cards ignoring the mouse. Cards the search brought back ran the composition entrance, which (like the tab entrance fixed below) moved each card's hit-test bounds off the drawn card; they now fade back with a plain opacity animation.

- **fix(gui)**: Layout-driven geometry no longer crashes the app. `TransformToVisual` throws E_INVALIDARG when two elements are not in one connected tree (a recycled transcript row, a view leaving the window), and from a `SizeChanged`/`LayoutUpdated` handler that throw fails the process fast. Since 12 November it had crashed Ru about fifty times with the same `STOWED_EXCEPTION_80070057` signature. The segmented-control thumbs, transcript follow and anchors, slash menu placement, chat-width handles, side-panel tab strip, document preview and title-bar regions now measure through `VisualTransforms`, which skips that layout pass instead. The exact throwing handler was not reproduced, so the next item makes any recurrence name itself.

- **fix(gui)**: A GUI crash now says what threw. The crash event classified `ArgumentException` as `unknown` and recorded nothing else; it now reads `argument`, and a synchronously written `gui-trace.jsonl` line names the exception type, HRESULT and code frames. The event stays content-free and the exception message is never written.

- **fix(gui)**: Settings cards take clicks again after switching tabs. Each card's entrance enabled composition translation on an element that already carries a XAML `Translation` for its shadow, which moved its hit-test bounds below where it drew: after any tab switch, every card but the first on the page (colors, fonts, layout, theme file and reset in Appearance; reading size and agent activity in General) ignored the mouse even though UI Automation could still invoke it. The page now enters as one piece; the heading still fades in beside it.

- **feat(gui)**: Settings > Appearance makes the desktop app's look customizable. Pick an image (PNG, JPEG, WebP, GIF, BMP) or a muted, looping video as the window background, with fit and panel-opacity controls; override canvas, sidebar, card, text, secondary-text, accent and border colors per light/dark theme, with a contrast floor that keeps text readable; choose the interface and code fonts and a square, default or round corner style (applied on the next launch); and put the workspace sidebar on the left or right. Themes export to and import from JSON (the background stays on the PC that chose it), and "Reset appearance" in Settings or the command palette restores the stock look. Preferences live in `%LOCALAPPDATA%\Ru\appearance.json`; picked media is copied into `%LOCALAPPDATA%\Ru\backgrounds` and only its generated name is stored.

- **fix(gui)**: The chat-width handles sit on the reading column's edges again. Their position came from measuring the first realized message row right after a width change, before layout ran, so a long conversation or a fresh session left them stranded inside the text (one live case put them at 279 px wide in the middle of a 720 px column) and the real edges did nothing. Rows and handles now share one layout formula (`ConversationColumnBounds`).

- **feat(gui)**: Turn process disclosure now uses a DSH-style header — `Working…`, `Worked for 1m 5s`, `Took … · failed`, or `Worked` for history without an end time — and animates between the compact answer and the full process. The header keeps the existing activity-line language: a kind glyph that becomes the chevron on hover/focus/open, the activity type size, and a `· 7 steps` meta tail. A closed turn collapses automatically; the header reopens it, with height and clip measured after the content binding updates.

- **feat(gui)**: The transcript reading column can be widened or narrowed by dragging either edge grip, matching DSH's conversation-width controls. The grips are invisible at rest and show only a short bar on hover or drag, 32 px outside the content. The width is centered, bounded by the viewport, applied to assistant, user and attachment rows together; the composer and approval overlay follow the same width with a 16 px gutter on each side. The width is session-local: app restart returns to the 720 px default, the drag is capped at 920 px, and narrowing the window clamps the rendered column until it grows again; a cancel or lost pointer capture restores the width from before the drag.

- **feat(activity)**: Advisor consultations get their own activity row. A new `advisor` activity kind replaces the bare status line the call used to produce: the desktop feed reads "Consulting the advisor" / "Consulted the advisor" with its duration and a people glyph, and the TUI prints it as a tool row ("consulted the advisor"). The row names only a model or effort the user's request asked for; the transcript and the advice never enter it.

- **feat(gui)**: The desktop advisor moves from Settings to the composer. Send `/advisor` (it is listed in the slash menu) to open the model picker and choose the advisor, with the current one marked; `/advisor off` turns it off. Neither line reaches the agent, and the Advisor card under Models & Providers is gone.

- **feat(advisor)**: Ru recommends the advisor once before finishing. Weak models rarely consult on their own, so when a root run whose user selected an advisor is about to finish and the advisor has not seen the work since the last tool call, the final reply is held once with an `advisor_recommended` note (completion policy R10). The model decides: it may consult, or repeat its reply and the run completes. The Host never consults on the model's behalf; children, runs without tool work and runs with no advisor selected are never held.

- **feat(advisor)**: Advisor consultations are visible in usage. Each one is recorded as a usage report under the advisor's model (`advisor_usage`); `/status usage` prices every model in a run on its own rates and never reads an advisor report as the run's context fill. The advisor no longer receives Ru's base agent prompt twice (it is already the request's system prompt) but still gets the agent's model, preset, tool purposes, instructions, runtime references and snapshots, and is asked for prioritized, complete advice with no length cap.

- **fix(advisor)**: Consultations now reach providers that route by conversation. OpenCode requires its session header on every request, and the advisor request did not carry the run's session, so every consultation on OpenCode Go failed before sending; that failure was also misreported as `advisor_context_too_large`. A request the provider cannot be prepared for is now `advisor_provider_failed`, and every advisor failure's hint ends with a content-free reason (for example `prepare_failed:provider_session_missing`).

- **feat(advisor)**: Choose an advisor model, the first step of ADR 0047. `/advisor` in the terminal UI and an Advisor card under Models & Providers in the desktop app select a signed-in provider and model (or turn it off); the Host saves `advisor_backend` and `advisor_model` as a pair and pins the resolved advisor into each new root run as the `_ru_advisor_v1` marker, which never reaches a provider. An advisor that cannot be resolved when the run starts is pinned as `advisor_unavailable` and the run starts normally.

- **feat(advisor)**: The agent can consult its advisor. A new Host-intercepted `advisor` tool (no Broker binding; the Broker manifest is unchanged) sends one tool-less request to the pinned advisor with the run quoted as a transcript, without provider-native blocks or images, and returns the advice as a read-only tool result. The model decides when to ask. A user can name the advisor model or effort in their request ("ask the advisor claude-opus-5-5 with high effort"); the Host accepts a name only when the run's own prompt contains it and resolves it to an exact catalog id of a signed-in provider. Ru adds no cap on consultations; when the conversation does not fit the advisor's context window, older entries are dropped first. Failures are named `advisor_*` results the run continues past, children never consult, and the Host never re-sends a consultation. The Protocol catalog grows to 29 definitions.

- **style(gui)**: The composer's slash menu is redesigned in the command palette's family. It spans the composer card's exact width and floats just above it, with the card's radius and raised shadow. Each command is one dense line: a glyph for template or app command, the name in Cascadia Code with the typed part drawn stronger, the description beside it, and an `args` badge when the template takes `$ARGUMENTS`. Commands are grouped Workspace, Personal and Ru (labels appear only when more than one source answers, in the same order the arrow keys move), and a footer shows the keys that drive the menu.

- **fix(broker)**: Outside-workspace approvals grant less. An allow rule now opens an external path only when the rule carries a path pattern: a path-less allow such as `{tool_id:"read"}` (or an empty matcher) stays a workspace rule instead of opening every file on the machine, and the external call asks as before. A folder grant, session-scoped or remembered with "Remember folder", now covers only the approved path's own folder and never climbs to the nearest existing ancestor; a target whose folder does not exist yet is allowed once and remembers nothing (ADR 0018 amended). The desktop approval card says the grant is that folder only, for reads and writes.

- **fix(host)**: An unauthenticated `OPTIONS` request reaches only an endpoint that answers `OPTIONS` alone (the bodiless catch-all); a route mapped for every method keeps the bearer requirement. `approval_authorization_failed` now tells the user to answer the new approval request rather than retry one the run has already moved past.

- **perf(broker)**: Policy path and argv globs match in O(pattern × path) instead of exponential backtracking, so a rule with many `**` wildcards cannot stall evaluation. The unused `AnalyzerRiskPending` decision flag is removed.

- **build**: The desktop app uses the same `Markdig` 1.3.2 package as the terminal UI (via Terminal.Gui) instead of `Markdig.Signed` 0.44.0, so one markdown engine and version is in the graph and the GUI tests no longer exclude a duplicate. Workflow actions are pinned to commit SHAs, and the release workflow builds and tests with a read-only token; only a separate publish job, which runs no build step, can create the draft release.

- **style(gui)**: More of the desktop app moves with purpose. In the side panel, switching tabs glides the new content in from the panel's own side, the Changes tab's rows arrive one after another when the tab opens (never on a refresh), and a file's edits fade and lift in when its row opens. In the transcript, "Show all N files" brings the revealed rows in one after another, a table's or code card's copy button turns into a check for a moment after a successful copy, and the composer's slash menu arrives instead of popping. Everything uses the shared `UiMotion` timings and stays still when Windows animations are off.

- **style(gui)**: The transcript reads better. The reading column is 720 px (about 100 characters a line) and its text shares an edge with the composer's; the message rail keeps to its gutter when the side card or panel narrows the column instead of drawing over the text; a new turn has more space above the user's message; headings sit closer to the section they open; tables drop the "Table" caption strip and share the code card's frame; a table's or code card's copy button appears on hover or keyboard focus; links use the info colour. In the side panel's Changes tab every file is one line with its folder after the name, counts end flush at the right edge under the totals, and the file-actions button appears after them while the row is hovered or focused.

- **fix(harness)**: Delegating past the eight-subagent identity ceiling now returns a verified `subagent_identity_limit` tool failure instead of pausing the root run with an unverified/unknown side effect. The spawn preflight counts committed children and uncommitted workspace reservations before any effect, and deterministic control refusals are reported as failed receipts rather than `OutcomeUnknown`. The same boundary covers deterministic apply ownership/result refusals and send queue/invalid errors; a replay of the last spawn at the ceiling still returns its original child. A closed apply gateway or an apply authorization denial is now a normal failed tool result instead of a run failure. Idempotent spawn/send control calls also retry once inside the authorized callback before surfacing an unknown outcome. Subagent control outcomes no longer enter `ReconciliationRequired`: an uncertain apply/cancel/workspace outcome is a failed receipt with `sideEffectsPossible=true`, so the model can inspect and decide without a user Continue. The generic tool pipeline now follows the same no-park path for an unknown mutation: the run stays running and the model receives the failed tool result, exactly like other coding agents; there is no recovery-note gate and no Continue. Exhausted provider transients fail the run with their provider code instead of parking for Continue. Legacy `ReconciliationRequired` runs are failed at startup with `legacy_reconciliation_removed`; they are no longer resumable. The public `/reconcile` route and the CLI `reconcile`/`run.reconcile` command are removed too.

- **docs**: `docs/operations/browser-automation.md` shows how to give the Agent browser DOM, console and network access by attaching Playwright MCP (with the installed Edge) or Chrome DevTools MCP through the existing `mcp` tool, which tools to "Always allow" and which to keep asking for, and the boundaries: navigation is not approved per site, `WebPolicy` does not apply to an MCP browser, and origin lists are advisory. No built-in browser tool is added.

- **feat(gui)**: Custom slash commands work in the desktop composer. Typing `/` lists the `.ru/commands/*.md` templates of the workspace and of `%USERPROFILE%\.ru\commands` (workspace first) with their descriptions; arrow keys move, Tab or Enter completes, Escape closes. Sending or queueing `/name arguments` replaces it with the template's prompt first, so the transcript shows exactly what the Agent received. A template is ordinary prompt text and can never replace `/skills` or `/skill`. The template loader moved from `RuAgent.Cli` to `RuAgent.Client` so both front ends share it.

- **fix(subagents)**: Copied review patches now apply. A deletion targets `/dev/null` instead of emptying the file, a binary or truncated proposal no longer produces a patch, CRLF files and files without a final newline keep their bytes, and edits are grouped into hunks. A `.ru/subagents.json` profile with long non-ASCII instructions (for example Vietnamese) no longer lists in the prompt and then fails at `agent_spawn`: the 8 KiB bound counts characters in both places, and a refused brief is an ordinary tool failure before any workspace exists.

- **feat(subagents)**: The read contract reports when each attempt was created, admitted and ended, which profile a child was spawned with, and why a profile entry was ignored (`profile_diagnostics`); all are additive fields. The GUI task board shows elapsed time, steps and tokens per child, puts **Review changes** next to a coding result with a coloured hunk view and per-file `+/−` counts, refreshes on the root's `subagent.changed` hint, and stops polling once the family has settled. A change too large to diff says so instead of showing the new file as a "diff".

- **feat(harness)**: A workspace trust question waits as long as an approval (24 hours) instead of cancelling the run after ten minutes, so a run started just before stepping away waits for the decision. Trust itself is unchanged: it stays an explicit decision bound to the canonical workspace identity.

- **feat(gui)**: Subagent work is easier to inspect and tune. Defining `.ru/subagents.json` (or `%USERPROFILE%\.ru\subagents.json`) now gives the root reusable coding/review profiles with bounded instructions; the root prompt lists them, and a profile cannot add tools, permissions, approvals or model selection. A coding result can be opened in a read-only change review with base-vs-workspace status and a bounded unified diff, and the user can copy one patch or the whole set for their own Git/PR flow; Ru never applies, commits or pushes it. The admitted-child limit is configurable with `RU_MAX_RUNNABLE_SUBAGENTS` (1–8, default 3), and the task board shows `active N/limit`. See `docs/operations/subagents.md`.

- **feat(broker)**: Standard no longer asks before a long foreground terminal call. The duration prompt sat at 15 minutes, so an unattended long run parked on its first long test suite while launching the same command in the background (up to 24 hours) needed no answer. The threshold now equals the 30-minute foreground maximum; lowering `TerminalLimits.StandardApprovalThresholdMs` brings the prompt back. An MCP server entry may set `timeout_seconds` up to 1,800 (was 600), the same maximum.

- **feat(harness)**: An unattended long run that stops on a permission request waits a day for the answer instead of failing as `approval_expired` after 30 minutes, and a remembered session approval lasts as long. The Host's durable approval, the Broker's pending approval and the retry ledgers now share one lifetime (`ApprovalLimits`, 24 hours); the answer is still re-evaluated against the run's current policy snapshot and its authorization stays a single-use token of about a minute.

- **docs**: `docs/operations/long-runs.md` lists every remaining ceiling of a long run and the one constant that changes it, and the soak gained a mixed mode (`RU_SOAK_MIX=1`) that writes files and launches PowerShell.

- **feat(harness)**: Higher ceilings for long work. Native history holds up to 4,096 messages / 32 MiB (was 1,024 / 8 MiB; the 64 MiB request bound is unchanged), and a background terminal task may live up to 24 hours (was 2 hours; the `powershell`/`run_process` schema maximum and golden locks follow).

- **fix(harness)**: A run can work for longer than an hour. The Broker run lease expired 60 minutes after it opened and a reused gateway kept it, so every tool call after that failed with `lease_expired`. The lease is now bounded like the Broker session: by the Host process and by explicit release when the run ends, its session closes or the Host stops.

- **fix(harness)**: A long run on a large-context model no longer loses the start of its history silently. The runner fits history into a 1,024-message / 8 MiB window by dropping the oldest of it, and the token budget of a 1M-token model never asked for compaction, so a 600-step run kept the last 1,024 messages and dropped the original request with no checkpoint. A run now compacts when that window (now 4,096 messages / 32 MiB, see above) is three quarters full, so the checkpoint keeps what the covered history said. The fill counts the bytes of a native Anthropic or Responses history, which carries the replayed reasoning. This compaction is optional: a checkpoint the model fails to write leaves the run working with the history it has instead of parking or failing it. Making that work also fixed the compaction planner's shrink check, which compared the projected entries' estimate against the calibrated request estimate: when the request estimate was the smaller one, every compaction was refused, and a plan that went through could record an "after" above its "before" and fail the run with `runtime_drive_failed`. A 600-step soak on a 1M-token model now completes with three compactions and never reaches the window.

- **fix(harness)**: An unattended run rides out a provider outage of about twelve minutes. A retryable provider failure used to park the run for Continue after five attempts and about 37 seconds; it now takes ten attempts (2 s up to 5 min backoff, Retry-After honored up to five minutes) before parking. Selection stays pinned and the park-for-Continue behavior is unchanged.

- **fix(harness)**: Reopening a long run shows what it was doing last. The activity replay kept the first 200 rows of a run; it now keeps the newest 500.

- **fix(gui)**: The live feed of a long run no longer ends after its fourth reconnect. The GUI allowed three reconnects over the whole life of a run; the budget now counts only consecutive reconnects that delivered no new event.

- **fix(harness)**: Tool hooks keep running after a run resumes. The runtime loop rebuilds a run's coordinator on every drive pass, and the gateway factory returned the reused gateway without its `HookToolGateway` wrapper, so after an `ask_user` answer or an outside-folder approval a `PreToolUse` hook that blocks (exit 2) silently stopped applying and `PostToolUse` stopped observing. The same switch flipped provider-hosted web search on mid-run when hooks were configured. Every Create path now wraps the gateway in the user's hooks.

- **fix(harness)**: A long run on a reasoning model with a large context window no longer fails with `provider_continuation_invalid` after 256 tool steps. The continuation reader accepted at most 256 retained assistant steps while the message window holds 1,024 messages; the cap now follows the message window.

- **fix(gui)**: The approval card for a folder outside the workspace no longer offers an "Allow once" that the Host turns into a session folder grant. The approve button now reads "Allow folder for session" and sends that grant explicitly, and the duplicate folder button is gone.

- **docs**: Hooks documentation says that the agent's file tools cannot write `.ru\hooks.json` in Plan or Standard, but a Standard terminal command can.

- **feat(gui)**: Hố đen easter egg sống động hơn: camera bay vòng quanh hố khi lao vào, đĩa bồi tụ cuộn xoáy
  theo thời gian với điểm nóng để lại vệt sáng, plasma phun lên và hai tia jet ở hai cực; UI bị xé thành
  dòng xoắn và gợn sóng hấp dẫn; nhịp slow-motion ngay trước khi nổ, ba vòng sóng xung kích, mảnh UI bay
  về chỗ cũ và vệt lens flare ngang kiểu điện ảnh.

- **fix(harness)**: Long runs on a model that must be sent its own reasoning back no longer stop around step 55 with `context_limit_reached`. The compaction planner measured what to keep and what to cover by the context entries alone, so replayed reasoning (about 12,000 tokens a step at high effort) was invisible: it kept nearly all history as recent and stopped covering once the entries fit, so each compaction committed without shrinking the request and the next step compacted again. The planner now takes the request's replayed tokens, attributes them to the assistant steps, and counts them for both the recent window and the stop condition. A 300-step soak (`RU_SOAK_STEPS`, off by default) now completes with 21 compactions.

- **fix(harness)**: A run on a reasoning model could stop with `prompt_contract_invalid` after a few steps. The replayed reasoning of the retained turns (provider continuations) was capped at 512 KiB while the message history it accompanies may be 8 MiB, so ten steps at high effort crossed it and the host reported the prompt as invalid. The reasoning now shares the history budget. A step that fails while its request is prepared keeps its own code (`model_history_too_large`, `provider_continuation_invalid`) with a plain-language message instead of the generic one, and the remaining unclassified case is written to `RU_PROMPT_DIAGNOSTIC` when set.

- **feat(gui)**: Back and Forward buttons beside the sidebar toggle walk through the sessions and screens already visited, like a browser; a session that no longer exists is skipped. The title-bar icon buttons now hover as an inset rounded plate and draw their own rounded focus ring instead of the square system focus rectangle.

- **feat(gui)**: Redesign Settings. Permissions now holds the permission preset (three cards, with a notice for Full Access) beside remembered approvals; theme, agent activity and update channel are segmented choices with a sliding thumb; a search box filters cards and tabs; the rail gains a "Ru" group. Pages enter card by card and the rail cross-fades, all through the shared motion module so they follow the Windows animation setting. About is plain text plus one update row whose headline, buttons and progress follow a single state (checking, available, downloading, up to date, failed, source build).

- **feat(gui)**: Làm lại màn hình khởi động. Viết nguyên chữ "Ru Agent" bằng Inter, và trong lúc tải một làn sóng màu (trắng, xanh thương hiệu, xanh dương) chạy xuyên qua từng chữ cái; làn sóng này chính là chỉ báo đang tải, không còn thanh chạy bên dưới. Khi sẵn sàng, lỗi hoặc tắt hiệu ứng thì chữ về màu nghỉ (Ru xanh, Agent trắng, lỗi thì xám). Nền đổi từ sóng Braille sang sao băng (dùng lại MeteorShowerField của giao diện Meteor Shower), dừng khi lỗi, khi Windows tắt hiệu ứng hoặc bật tương phản cao. Nền và chữ phóng to chậm với tốc độ khác nhau tạo chiều sâu và phóng tiếp khi thoát; góc màn tối nhẹ (vignette trung tính, chỉ ở nền tối). Giữ nguyên hành vi: không phần trăm giả, không trễ tối thiểu.

- **style(gui)**: Biểu tượng của ba nút đóng/mở panel (thanh tiêu đề, header chat, thanh tab của panel) đổi từ ô bo góc sang ô vuông góc sắc.

- **fix(gui)**: Model picker không còn tự cuộn. Trước đây mỗi lần danh sách dựng lại (catalog cập nhật, gõ tìm
  kiếm) nó cuộn thẳng tới model đang chọn, nên vừa mở picker là danh sách nhảy xuống cuối. Giờ chỉ lúc mở
  mới đưa model đang dùng vào giữa khung, còn dựng lại thì giữ nguyên vị trí cuộn. Lần mở đầu tiên sau khi
  khởi động, vì catalog tải sau, danh sách bắt đầu ở đầu.

- **feat(gui)**: Model picker và panel reasoning effort ở composer được làm lại. Picker có dòng gợi ý phím, viền ô tìm kiếm mờ dần khi focus, danh
  sách mờ dần khi tìm kiếm hoặc catalog cập nhật. Reasoning effort là một thanh chọn có viên trượt theo con
  trỏ hoặc phím trái/phải, kèm một câu mô tả mờ dần theo mức đang trỏ; model chỉ có mức mặc định hiện một ô
  mờ và ghi rõ không điều chỉnh được. Cả hai panel hiện dần khi mở và tôn trọng tuỳ chọn hiệu ứng của Windows.

- **feat(gui)**: Hỏi tin cậy workspace không còn là hộp thoại: nó là thẻ nổi trong luồng chat, cùng chỗ với
  thẻ phê duyệt, có đường dẫn thư mục và cảnh báo khi thư mục quá rộng. Focus mặc định ở Cancel, Escape
  huỷ, không có nút mặc định đồng ý. Đổi session, run không còn cần tin cậy hoặc đóng cửa sổ thì thẻ tự ẩn
  mà không gửi quyết định nào; run vẫn chờ và thẻ hiện lại khi mở lại session. Thư mục scratch Ru tự tạo
  vẫn tự đồng ý như cũ.

- **feat(gui)**: Panel Session usage gọn lại: chi phí và tổng token ở đầu, một thanh chia input/output/cache
  kèm chú giải, dòng "Context now" (chỉ cho session đang mở) đặt cạnh tổng để hai con số không còn trông như
  lệch nhau, và danh sách run được gập sau một tiêu đề. Bỏ nhãn "Billed tokens" (cache read tính cả vào làm
  số trông rất lớn) và thẻ Peak context.

- **feat(gui)**: Composer có viền mảnh khi nghỉ và sáng lên mượt khi ô nhập được focus, nên rõ chỗ đang
  gõ mà không thêm vòng sáng.

- **feat(gui)**: Thêm chuyển động cho ba chỗ còn khựng. Tin nhắn vừa gửi (của anh và dòng trả lời đang chờ)
  trượt nhẹ và hiện dần một lần khi xuất hiện; lịch sử, reconcile và dòng được tái dùng vẫn đứng yên.
  Thẻ phê duyệt và thẻ câu hỏi hiện dần khi xuất hiện. Hàng session ở sidebar chuyển mờ dần (140 ms)
  giữa hover, nhấn và đang chọn thay vì đổi màu tức thì. Tất cả tôn trọng tuỳ chọn hiệu ứng của Windows.

- **feat(gui)**: Dọn bảy điểm trên giao diện. Sidebar và transcript có tên accessible đọc được (tiêu đề
  session, tên mục, người nói kèm đoạn đầu tối đa 120 ký tự) thay vì tên kiểu dữ liệu. Bấm lại session đang
  mở khi đang ở Customize hoặc trang khác sẽ quay về chat. Chat chưa chọn project (thư mục scratch do Host
  cấp, nhận biết bằng `workspace_kind`) không còn hiện tên thư mục băm ở breadcrumb, dòng workspace của màn
  chào hay phụ đề Customize; màn chào không còn dấu chấm trơ. Side card gọn hơn khi chưa có subagent, và
  mục Background tasks ghi "Tasks appear here while a run is active." khi không có run thay vì báo
  không khả dụng. Hộp Settings lớn dần theo cửa sổ (880×560 đến 1040×720) và có dòng mẫu theo cỡ chữ
  đang chọn. Customize và Models dùng font Ru nhất quán; thanh công cụ Customize co ô tìm kiếm
  (96–260 px) để nút Reload và Add không bị mất ở cửa sổ hẹp.

- **perf(host)**: Danh mục skill trong system prompt chỉ còn `id: mô tả` (mô tả cắt ở 320 ký tự), bỏ
  `source_path`, `resource_base` và `revision` của từng skill; tool `skill` vẫn trả các giá trị này khi
  load. Với 41 skill dùng chung, danh mục giảm từ khoảng 25 KB xuống 11 KB và không còn skill nào bị
  loại vì hết ngân sách. Sửa nội dung một skill không còn làm đổi prompt.

- **docs**: Gỡ ba khái niệm đã nghỉ hưu (Runtime Worker, Worker Contract, Retired Local Model Assets)
  khỏi `CONTEXT.md` và `host.md`; lịch sử vẫn nằm trong ADR 0001/0012/0014.

- **feat(harness)!**: Bỏ trần pool của family subagent (1.024 model step / 2.048 tool call mỗi window của
  root). Schema v36 dựng lại `agent_subagent_budgets` không còn cận trên; bộ đếm chỉ còn để ghi nhận và
  giữ reservation idempotent. Hàng đợi continuation cũng không còn dừng khi bộ đếm đạt 128.
  **Breaking:** xoá `SubagentLimits.FamilyModelSteps` / `FamilyToolCalls`; database đã lên v36 không mở
  được bằng bản Ru cũ hơn.

- **feat(harness)!**: Bỏ thêm các trần cho run dài. Output mỗi bước không còn kẹp ở 32.000 token mà theo
  giới hạn model, tối đa 1/4 context và 128.000. Continuation tăng từ 128 KiB lên 4 MiB và tham số một
  tool call từ 64 KiB lên 1 MiB, nên `provider_continuation_too_large` không còn chặn bước ghi file lớn.
  Subagent đã được nhận không còn hạn 4 giờ làm việc (hàng chỉ bị thu hồi sau 30 ngày); hạn chờ nhận
  vẫn 4 giờ. **Breaking:** `ModelOutputBudget.Default` bị xoá.

- **perf(harness)**: Snapshot chỉ khác ở sổ sách receipt (file đã quan sát, check đã ghi, version của
  work state) không được gửi lại; lịch sử đã chứa chính các tool call đó. Sau compaction thì gửi đầy đủ.

- **perf(harness)**: Model chỉ nhận runtime context snapshot mới nhất; các bản đã bị thay thế vẫn lưu
  bền nhưng không còn gửi lại. Trước đây mỗi bước cộng thêm một bản đầy đủ (~1,4k token ở benchmark),
  nên run càng dài context càng phình. Prefix đã cache của provider không đổi.

- **feat(harness)!**: Giới hạn recovery note và repetition note tính trong cửa sổ 512 event gần nhất
  thay vì cả đời run, nên run dài gặp cùng một lỗi cách xa nhau không còn bị fail vì hết quota tích luỹ.
  Ba nudge một lần (`unverified_source_edit`, `open_todos`, `completion_review`) vẫn một lần mỗi run.
  **Breaking:** hằng số `MaximumNotesPerRun` đổi thành `MaximumNotesPerWindow`.

- **fix(harness)**: Khi đủ 256 check, check đã pass nhường chỗ cho check mới; `verification_tracking_limit`
  chỉ còn xuất hiện khi cả 256 check đều còn nợ kết quả.

- **perf(providers)**: Run mới trên gateway Chat Completions HTTPS mà Models.dev khai báo
  `interleaved.field = "reasoning_content"` cho model (ví dụ `opencode-go`) giờ gửi lại reasoning của
  các bước trước, như đã làm với `api.deepseek.com`. Trước đây model phải suy luận lại từ đầu mỗi bước.
  Bước có reasoning cùng tool call vượt 128 KiB vẫn fail `provider_continuation_too_large`.

- **perf(harness)**: `completion_review` chỉ giữ câu trả lời cuối khi trong run từng có declared check
  fail; check pass ngay lần đầu thì hoàn tất luôn, bớt một vòng model.

- **perf(harness)**: Core contract giữ việc trong phạm vi yêu cầu: không tự thêm validation, tài liệu
  hay file test khi đề bài không yêu cầu và project chưa có test cho phần đó (kiểm tra bằng một lệnh
  ngắn), không nháp nội dung file trong reasoning, không tốn một bước cho lệnh dò phiên bản. Nhắm vào
  hai bước chiếm ~70% output token của bài T1 trong benchmark so với OpenCode. Chưa đo lại.

- **fix(broker)**: Script PowerShell mở đầu bằng comment rồi mới tới `param`/`using` không còn bị
  chèn prelude UTF-8 lên trước (trước đây lỗi "param is not recognized"); lệnh chỉ bắt đầu bằng
  chữ "param" vẫn nhận prelude.

- **fix(broker)**: `allow_session_directory` cho thư mục đã bị xóa trả `grant_invalid` mà không
  tiêu approval, nên vẫn có thể trả lời allow once hoặc deny.

- **fix(host)**: Lỗi khi tạo policy (`policy_create_failed`) giờ được ghi log kèm nguyên nhân.

- **docs**: `SECURITY.md` nói rõ terminal con của agent đọc được descriptor và gọi được Host;
  `host.md` mô tả hooks do Host khởi chạy; chi tiết trình bày TUI chuyển từ `broker.md` sang `tui.md`.

- **feat(gui)**: Todo shelf dễ đọc hơn: header gọn một dòng khi thu gọn (việc đang làm),
  khi mở thêm dòng số việc còn lại và việc kế tiếp; thanh tiến độ chia đoạn theo từng task
  (thanh liền khi kế hoạch dài hơn 12 việc), danh sách có số thứ tự và dòng đang làm được
  tô nền; bỏ nhãn NOW/NEXT và thu nhỏ mark trạng thái. Kế hoạch ẩn ngay khi task cuối
  xong thay vì giữ dòng "All tasks complete"; vùng cuộn mở rộng từ 180 lên 224 px.

- **feat(gui)**: Todo shelf có chuyển động: list mở/đóng bằng chiều cao + fade (160/120 ms),
  segment đổi màu và nhịp thở khi đang chạy, dòng đang làm cross-fade tint/mark; shelf
  ẩn ngay khi task cuối xong. Tất cả về trạng thái cuối khi Windows tắt animation.

- **feat(harness)!**: Subagent không còn trần bước/tool riêng. Mỗi child từng dừng ở 128 model step
  hoặc 256 tool call với `subagent_model_step_limit` / `subagent_tool_call_limit` — trạng thái không
  ai tiếp tục được. Giờ child tự mở budget window như root, nên chỉ còn giới hạn 4 giờ mỗi attempt
  và family pool 1.024/2.048 dùng chung mỗi window của root. **Breaking:** hai mã lỗi trên không còn
  được phát.

- **feat(harness)!**: Bỏ trần số budget window của một run. Root run tự mở window mới không giới
  hạn, nên một run chỉ kết thúc khi model xong, người dùng dừng, hoặc gặp lỗi — không còn park
  `WaitingUser` với `model_step_budget_exhausted` / `tool_call_budget_exhausted`. 128 step và 256
  tool call giờ chỉ là kích thước một window (counter reset), không phải trần của run. Run subagent
  nội bộ vẫn giữ bound riêng. **Breaking:** không còn `Continue` để mở thêm window sau khi cạn
  budget, vì trạng thái đó không còn xảy ra.

- **fix(gui)**: New Chat không còn để lại session rỗng trên Host. Bấm New Chat khi bản nháp rỗng đang
  mở thì giữ bản nháp đó; bấm trong lúc đang tạo thì bỏ qua; bản nháp bị bỏ (hoặc bị lần bấm sau
  vượt qua) được dọn bằng `DELETE /sessions/{id}?if_empty=true`, Host chỉ xoá khi session vẫn chưa có
  tin nhắn (kiểm tra trong cùng transaction).

- **feat(gui)**: Easter egg: bấm **New Chat** liên tục (8 lần trong 2,5 giây) để mở một hố đen kiểu
  Interstellar, ray-traced trên GPU mỗi khung hình (Direct3D 11 qua Vortice). Giao diện thật của app bị
  bẻ cong quanh hố thành vòng Einstein, xoáy vào và bị nuốt; camera lao vào đĩa bồi tụ, hố đen sụp rồi
  nổ, sóng xung kích trả cửa sổ về nguyên trạng. Chỉ là hình ảnh; bỏ qua khi Windows tắt animation
  hoặc không có GPU.
- **feat(tui)**: Activity feed hiện narration — câu model nói giữa các lần gọi tool — bằng một row
  dim riêng, khớp Desktop feed. Trước đây live bỏ hẳn nội dung này, chỉ khi mở lại session mới thấy,
  và thấy dưới dạng prose.

- **fix(tui)**: Feed bớt nhiễu còn lại: `agent_spawn`/`agent_send`/`agent_wait`/`agent_cancel`/
  `agent_apply` hiện đúng tên thay vì `status: in progress` rồi `Tool … outcome unavailable`; mã
  trạng thái không có câu chữ không còn in thô (chỉ lỗi mới luôn hiện); số lượng của tool dò tìm
  chỉ nằm ở cột metrics. Replay cũng mở `Thinking` từ đầu step nên thought ngắn hiện giống live.

- **fix(tui)**: Mở lại session vẽ prompt của người dùng bằng đúng khối `❯` có nền như lúc gõ,
  thay vì một dòng text trơn. Trước đây replay ghi `> …` qua đường text nên prompt trông như prose
  và lẫn vào nội dung trả lời.

- **fix(tui)**: Dòng `◦ Thought` mở ngay khi model bắt đầu suy nghĩ và được điền thời gian tại
  chỗ, nên nó nằm **trên** câu trả lời mà lượt đó sinh ra. Trước đây row chỉ được phát khi step
  kết thúc — mà Host đóng step sau khi câu trả lời đã stream xong — nên `Thought` rơi xuống dưới
  chính câu trả lời nó mở đầu. Thought dưới 1 giây ghi `Thought briefly`, thought bị dừng ghi
  `Thought stopped`.

- **fix(tui)**: Chuyển session không còn để lại dòng `switched to session …` nằm dưới lượt vừa
  rồi; xác nhận chuyển sang đâu nằm ở hint dưới ô nhập. Đồng hồ context cũng không còn trống
  sau khi chuyển: TUI đọc usage report mới nhất của run gần nhất trong session đích (event
  `model.usage_recorded` cộng payload) và dựng lại meter ngay, thay vì đợi lượt chạy kế tiếp
  mới có số.

- **fix(tui)**: `read`, `read_file`, `list` và `help` hiện đúng tên tool trên activity feed thay
  vì `status: in progress` rồi `Tool … outcome unavailable`. Bốn tool này không mang tham số `op`
  sau khi catalog tách thành từng tool riêng, nên bộ chiếu activity không khớp cặp `(tool, op)`
  và rơi vào nhánh Status.

- **feat(plugins)**: User plugin, phase 4 ([ADR 0044](docs/adr/0044-user-plugins.md)): nhờ Ru tạo
  plugin qua chat. Skill có sẵn `create-plugin` (thư mục `skills-builtin` đi kèm Host, ưu tiên thấp
  nhất) viết bản nháp vào `ru-plugin-drafts\<id>` trong workspace. **Customize → Plugins → Add
  plugin → Add from folder…** chép bản nháp vào `~\.ru\plugins` qua thư mục staging: kiểm tra
  manifest, từ chối link/junction, quá 256 file hoặc 64 MiB, và id đã cài; bỏ qua `.git`. Plugin
  thêm vào luôn tắt, bật lên vẫn phải duyệt lệnh. Action mới `import` trên
  `POST /agent/v1/plugins/settings` (không thêm route).

- **feat(plugins)**: User plugin, phase 3 ([ADR 0044](docs/adr/0044-user-plugins.md)): cài plugin
  từ GitHub. **Customize → Plugins → Add plugin → Install from GitHub…** nhận URL thư mục ghim vào
  commit 40 ký tự; Ru chỉ tải đúng thư mục đó, không chạy gì khi cài, và plugin vẫn tắt cho tới
  khi user bật. **Update from GitHub…** chỉ thay plugin do Ru cài từ cùng repo/thư mục khi file
  chưa bị sửa; nếu bản mới đổi lệnh thì lệnh bị dừng chờ duyệt lại. Dùng lại toàn bộ cơ chế cài
  skill (không redirect, giới hạn kích thước, lock, staging, rollback, hash từng file) với mã lỗi
  `plugin_*`. Route mới `POST /agent/v1/plugins/packages` (contract: 55 route).

- **feat(plugins)**: User plugin, phase 2 ([ADR 0044](docs/adr/0044-user-plugins.md)): plugin
  giờ chạy được `hooks.json` và `mcp.json`, nhưng chỉ sau khi user đồng ý. Bật plugin có lệnh sẽ
  hiện đúng danh sách lệnh nó chạy (tên biến môi trường, không hiện giá trị) để chọn **Allow and
  turn on** hoặc **Turn on without commands**. Ru lưu digest SHA-256 của các lệnh đó; nếu plugin
  đổi lệnh, hooks và MCP của nó bị dừng cho tới khi user duyệt lại. Hook của plugin chạy sau
  `~/.ru/hooks.json`, trước hooks của workspace, kèm `RU_PLUGIN_ROOT`; MCP server được đặt tên
  `<plugin>-<server>` và thua server cùng tên trong `mcp.json` của user. Thư mục plugin và file
  ghi trạng thái bật/duyệt thành protected path (catalog version 4): tool của agent không sửa được
  ở `plan`/`standard`.

- **feat(plugins)**: User plugin, phase 1 ([ADR 0044](docs/adr/0044-user-plugins.md)). Một plugin
  là thư mục trong `~/.ru/plugins` (hoặc `%LOCALAPPDATA%\Ru\plugins`) có `ru-plugin.json`
  chặt chẽ, gom `skills/` và `AGENTS.md`. Plugin tắt cho đến khi user bật trong **Customize →
  Plugins**; khi bật, skills của nó đứng sau mọi thư mục skill khác (kể cả root đã đăng ký) và
  instructions đọc sau `~/.ru/AGENTS.md`, trước file của workspace, với boundary riêng. Nút
  **New plugin** tạo sẵn manifest, `AGENTS.md` và một skill mẫu. Route mới
  `GET /agent/v1/plugins` và `POST /agent/v1/plugins/settings`. Hooks và MCP trong plugin được
  liệt kê nhưng chưa nạp (phase 2).

- **feat(gui)**: Tuỳ biến cho user:
  - **Customize → Instructions**: sửa trực tiếp `~/.ru/AGENTS.md` (mọi project) và
    `.ru/AGENTS.md` của workspace đang mở. Lưu dạng UTF-8 không BOM, chuẩn hoá xuống dòng, không
    ghi đè file đã bị sửa ngoài Ru nếu chưa xác nhận, từ chối file quá 64 KB hoặc đi qua link.
    Áp dụng từ tin nhắn kế tiếp; instructions chỉ hướng dẫn, không cấp quyền.
  - **Settings → Notifications**: khi Ru chạy nền, báo lúc run xong (hoặc dừng vì lỗi) và lúc
    cần approval hay câu trả lời, bằng nháy nút taskbar, âm thanh, và tuỳ chọn Windows
    notification (bật mới đăng ký với Windows, tắt thì gỡ). Tự bấm Stop không báo; replay khi mở
    session không báo lại. Thông báo chỉ ghi tên session.

- **feat(gui)**: Code có màu cú pháp ở mọi nơi. Preview file code giờ là khung kiểu editor có
  cột số dòng cố định, dòng không xuống hàng mà cuộn ngang, và header ghi ngôn ngữ cùng số
  dòng. Diff của edit tô màu theo ngôn ngữ của file, có dấu +/−, và edit chỉ thêm dòng (file
  mới) không còn phủ xanh toàn bộ. Highlighter thêm màu cho lời gọi hàm, tên kiểu, và các
  ngôn ngữ JS/TS, C/C++, Java/Kotlin, Go, Rust, TOML, CSS. Bỏ danh sách file gần đây trên card.

- **feat(gui)**: Hoàn thiện panel bên phải:
  - Activity của edit giờ mang `relative_path` (đường dẫn tương đối trong workspace, chỉ khi
    model truyền đường dẫn tương đối an toàn). Tab Changes hiện thư mục dưới tên file và tách
    riêng các file trùng tên ở thư mục khác nhau; session cũ cũng có vì lịch sử được dựng lại.
  - Mỗi dòng có menu: mở preview, hiện trong File Explorer, copy path. Preview và reveal chỉ
    mở file nằm trong workspace của session.
  - File nháp của agent (`.tmp_*`, `tmp_*`, `.orig`, …) được ẩn sau nút "N scratch files".
  - Header tab hiện số file thay vì lặp chữ "Changes"; empty state có icon và lời giải thích.
  - Thanh tab: chip Preview cùng kiểu với các chip khác (trước đây gắn handler kéo hai lần),
    nút đóng hiện khi hover, cuộn chuột trên thanh tab để cuộn ngang, nhãn "Background tasks"
    rút thành "Tasks", icon Subagents thống nhất giữa card và tab.

- **fix(gui)**: Tab Changes ở panel bên phải giờ gộp mỗi file thành một dòng (kèm "N edits"),
  file vừa sửa gần nhất lên đầu; bấm vào để xem từng lần sửa với dòng, số dòng và diff riêng.
  Edit thất bại, bị từ chối hoặc đang chạy không còn hiện thành các dòng `+0 −0`. Số dòng
  của edit/write giờ đếm theo dòng thay vì theo ký tự xuống dòng (sửa một dòng là `+1 −1`),
  số không rõ hiện `—`. Header của tab có thêm khoảng cách với danh sách.

- **fix(gui)**: Thanh cuộn của danh sách session bên trái không còn che mũi tên thu gọn của
  RECENTS/CLI SESSIONS, nút "+" và giờ của từng dòng khi có nhiều session. WinUI vẽ thanh
  cuộn đè lên nội dung, nên danh sách giờ chừa sẵn một khoảng trống bên phải cho nó.

- **fix(computer)**: Screenshot của computer use không còn luôn lỗi
  `image_unsupported_by_model`. Gateway trước đây chỉ gửi quyết định image-input đã pin của
  run cho tool `read`, nên model có vision cũng không bao giờ nhận được ảnh màn hình.

- **feat(computer)**: Thêm action `inspect` (đọc các phần tử UI Automation đang hiển thị của
  một app đã cấp quyền, kèm toạ độ click được mà không cần chụp màn hình; không đọc nhánh con
  dưới phần tử offscreen như tab nền của trình duyệt; tool vẫn chỉ advertise cho model nhận ảnh) và `wait` (chờ tối đa 10 giây,
  hotkey dừng cắt ngang được). `type`/`key` nhận `app` tuỳ chọn để focus app đó trong cùng
  action. Lỗi khi cửa sổ Ru đang giữ focus giờ chỉ cách xử lý. Mô tả tool dặn model không
  điều khiển desktop qua script terminal, vì cách đó bỏ qua grant, che ảnh và hotkey dừng
  (ADR 0031, bản sửa đổi 2026-11-05).

## [0.1.3-preview.1] - 2026-11-05

- **fix(diagnostics)**: Bớt nhiễu và làm log chẩn đoán đọc được:
  - Host lọc log info `Microsoft.AspNetCore.Http.Result.*` ("Executing JsonResult…"),
    vốn chiếm khoảng 59% số dòng log Host dưới dạng `diagnostic_unclassified`.
  - Test GUI ghi log vào thư mục tạm riêng (`RU_LOG_ROOT`) thay vì
    `%LOCALAPPDATA%\Ru\logs`; trước đây các test giả lập lỗi 500 hoặc payload usage hỏng
    ghi hàng trăm dòng lỗi giả vào `gui-trace.jsonl` thật.
  - `POST /settings` trả mã lỗi (`settings_invalid`, `settings_apply_failed`) và GUI ghi
    mã đó vào `settings_save` thay vì chỉ `save_failed`, để autosave bị từ chối có thể
    chẩn đoán được.

- **fix(gui)**: Mở lại session có file đính kèm giờ hiện đúng như lúc gửi: chữ đã gõ cùng
  chip file, thay vì nguyên khối `[Attached file: …]` và nội dung file. Composer chèn file vào
  prompt (run không có trường đính kèm), nên lịch sử chỉ lưu prompt đó; `AttachedPromptText`
  (Protocol) tách ngược phần bao file theo đúng định dạng GUI/CLI ghi. TUI dùng cùng bộ tách
  để in `[file n: tên]` khi phát lại; tiêu đề session mới dùng chữ đã gõ (hoặc tên file đầu
  tiên) thay vì `[Attached file: …]`. Session cũ giữ tiêu đề đã lưu.

- **refactor(providers)!**: Bỏ hẳn chế độ gọi tool cũ "text selection" (model viết
  một JSON chọn tool dưới dạng text). Native tool calling giờ là chế độ duy nhất cho
  Chat Completions, Responses và Anthropic Messages: bỏ `ProviderToolCallingMode`, các
  nhánh text trong ba adapter, phép chiếu lịch sử sang text, hợp đồng "TOOL SELECTION
  CONTRACT" cùng schema/ví dụ inline trong system prompt, và `AgentToolPromptGuidance`
  (hướng dẫn đó đã nằm trong mô tả tool native). **Breaking:** run đã lưu với
  `calling_mode = text_selection` không được chạy tiếp bằng native mà thất bại với
  `provider_selection_invalid`; pin mới chỉ ghi `native`, client chỉ nhận `native`.
  Run native vẫn cứu tool call model tự viết thành text (JSON envelope hoặc khối
  `<tool_call>`): call đầy đủ tới tool/version được advertise vẫn chạy qua Broker như
  trước. Tool hoặc version không được advertise giờ thất bại retry được với
  `model_tool_call_unavailable` như call native (trước là `capability_unavailable`, mã
  này bị bỏ khỏi nhóm sửa được của recovery note). Mặc định cột `calling_mode` trong baseline v18 đã
  phát hành giữ nguyên vì mọi lần ghi đều truyền giá trị.

- **refactor(broker)!**: Gỡ đường thực thi và duyệt v1 (legacy) khỏi Broker; mọi tool chỉ
  chạy qua `ExecuteAuthenticatedV2Async` sau khi `BrokerExecutionRuntime` đã đánh giá policy
  và tiêu thụ authorization token. **Breaking** cho caller nhúng Broker: bỏ
  `ToolExecutionService.ExecuteAsync(...)` (cả hai overload), `RespondToApprovalAsync`,
  `ClearPendingApprovals`, tham số `approvalTokens` của `ToolExecutionService`/`TerminalAdapter`,
  `TerminalAutoPolicy`, các trường `ApprovalToken`/`RequestId`/`SessionId` của
  `TerminalRunRequest`/`TerminalShellRequest`, `Approved`/`ApprovalToken`/`ConfinementRequired`/
  `IsAuthenticatedV2Execution` của `ToolExecutionContext`, và nửa v1 của `PendingApprovalStore`
  (`Issue`/`TryConsume`/`RemoveSession`/`PendingApproval`). Envelope không phải v2 `tool.execute`
  bị từ chối `tool_execute_v2_required` trước adapter; `TerminalAdapter` từ chối mọi lệnh chưa
  được Broker cho phép, kể cả lớp read-only. Cũng bỏ tham số `confineWorkspace` của
  `TerminalAdapter.RunAsync`/`RunApprovedShellAsync` (production luôn truyền `false`; thư mục
  ngoài workspace do policy v2 quyết định) và preview duyệt v1 (`BuildPreview`,
  `ApprovalPreviewFields`) vốn không có producer/consumer nào trên đường v2; preview sửa file
  trên GUI vẫn đến từ `AgentEditPreviewCodec`. Không thay đổi hành vi của Host (đã chỉ dùng v2).

- **refactor(tools)!**: Gỡ tham số `supersedes` khỏi schema `powershell` và `run_process`.
  Từ ADR 0039 nó đã bị bỏ qua nhưng vẫn nằm trong mỗi request gửi model. **Breaking:**
  lệnh còn gửi `supersedes` giờ bị từ chối ở bước kiểm schema trước khi chạy; receipt cũ
  có trường này vẫn đọc được.

- **fix(broker)**: Gán process con vào Job Object bằng `PROCESS_SET_QUOTA |
  PROCESS_TERMINATE` thay vì `PROCESS_ALL_ACCESS` (quyền tối thiểu mà API cần).

- **fix(harness)**: Hint sửa lỗi gửi cho model không còn bị cắt giữa chữ. Hint
  `malformed_call` của `run_process` thiếu `executable` dài 291 ký tự, bị cắt cứng ở 200 thành
  "... Send the exact schema valu". Trường bắt buộc bị thiếu giờ có hint ngắn
  (`Missing required argument executable.`), lời dặn về dấu ngoặc chỉ dành cho giá trị sai
  kiểu; hint vượt giới hạn được cắt ở ranh giới từ kèm `…`. Nội dung `tool_denied` gửi model
  cũng dùng escape JSON gọn.

- **feat(prompt)**: Guide concise Markdown emphasis for key decisions and warnings,
  with inline code for commands/paths and explicit exceptions for strict output formats.

- **feat(tui)**: Highlight percentages, decimal/currency amounts and valid numeric dates.
  Preserve filenames and explicit Markdown styles without coloring IP/version chains.

- **fix(tui)**: Keep number/file highlighting consistent in prose, lists and quotes.
  Preserve bold, inline-code and link styles in table cells across wrapping and resize.
  Recognize JavaScript, TypeScript, JSX, TSX, HTML and CSS filenames, including uppercase extensions.

- **fix(tui)**: Reconnect an open chat to the managed Host after idle shutdown.
  Recheck the queued prompt's provider and model before starting its run.

- **fix(tui)**: Drag to select text in the transcript and copy the selection
  with Ctrl+C or Ctrl+Shift+C. Copy whole Unicode graphemes across displayed lines.

- **fix(tui)**: Handle image-only Ctrl+V from Windows Terminal by routing its empty
  bracketed paste to the existing clipboard attachment handler. Preserve draft
  text and image payloads; prevent image paste from leaking through open panels.

- **fix(broker)**: Output của lệnh PowerShell giữ đúng tiếng Việt và ký tự có dấu.
  Windows PowerShell ghi output redirect theo code page hệ thống trong khi Ru giải mã
  UTF-8, nên model đọc `Tiếng Việt café` thành `Ti?ng Vi?t caf�`. Ru giờ đặt
  `[Console]::OutputEncoding` UTF-8 ở đầu script khi chạy. Approval, preview và rule đã
  nhớ vẫn khớp script gốc của model như trước, nên rule cũ không bị mất. Script mở đầu
  bằng `using`/`param`/`#Requires` giữ nguyên.

- **perf(tui)**: Gom các dòng Markdown hoàn chỉnh trong cùng một chunk streaming
  thành batch UI có giới hạn; giữ cập nhật đầu tiên và thứ tự preview/tool/kết thúc
  lượt. Giảm số lượt dispatch khi nhận nhiều dòng cùng lúc, không thêm thời gian
  chờ giữa các chunk và không thay đổi tốc độ sinh token của provider.

- **refactor(tui)**: Gỡ `/changes`, `/history` và alias `/rewind` khỏi menu, help và
  xử lý lệnh; bỏ inspector thay đổi file và luồng tạo nhánh chat trong TUI.
  Giữ mở lại session đã lưu, lịch sử nhập bằng phím lên/xuống và các API độc lập.

- **fix(harness)**: Core contract chỉ cho xoá file nháp do run tạo trước khi kiểm tra cuối;
  cache và output build tự sinh lại (`__pycache__`, `bin`, `obj`, `node_modules`...) được giữ.
  Trước đây model xoá `__pycache__` bằng `Remove-Item -Recurse -Force`, chạy lại test (sinh
  lại cache) rồi xoá tiếp.

- **perf(harness)**: Giảm số bước và token của coding run. Core contract chỉ dùng
  `todo_write` cho việc dài nhiều file/giai đoạn (task gọn không lập todo), yêu cầu gom
  đọc/sửa/kiểm tra độc lập vào một bước, sửa có mục tiêu thay vì viết lại cả file, và chỉ
  viết test mới khi test có sẵn hoặc được yêu cầu chưa bao phủ thay đổi. Bước review yêu
  cầu cuối run vẫn giữ nguyên.

- **perf(harness)**: Nội dung tool gửi cho model không còn escape kiểu web (`"`,
  `'`, `<`, ký tự không phải ASCII...); JSON vẫn hợp lệ và vẫn escape ký tự
  điều khiển. Kết quả tool nhỏ hơn khoảng 3–7% trên benchmark nội bộ, nhiều hơn với văn
  bản tiếng Việt.

- **fix(harness)**: Bước bị hold (output bị cắt, completion review...), bị fail hoặc bị
  chặn vì lặp tool giờ cũng ghi `model.usage_recorded`. Trước đây provider vẫn tính tiền
  các bước đó nhưng tổng usage, cost và đồng hồ context của run bỏ sót chúng.

- **perf(broker)**: `write_file` ghi lại được file do chính session tạo mà không cần
  `overwrite=true`, miễn file vẫn đúng nội dung session ghi lần cuối (so SHA-256). File
  khác, file bị người khác sửa, hoặc sau khi Host restart vẫn create-only như cũ.
  Trước đây trường hợp này tốn một lỗi `file_exists`, một lần đọc và một lần thử lại.

- **perf(harness)**: Context của model bỏ các trường `sha256`/`before_sha256`/`after_sha256`
  (64 hex) trong kết quả file tool; receipt lưu trữ vẫn giữ nguyên.

- **fix(providers)**: Pin mới trên chat-completions/Responses dùng cùng ngân sách output
  với Anthropic (`ModelOutputBudget`: min(giới hạn model, 32.000, 1/4 context) khi catalog
  công bố cả hai, ngược lại 8.192). Trước đây mọi protocol khác cố định 8.192 nên model
  reasoning bị cắt giữa tool call (`model_output_truncated`) và phải chạy lại một bước.
  Pin cũ giữ nguyên `output_token_reserve`.

- **refactor(tui)**: Bỏ `/follow` khỏi menu, help và xử lý lệnh. Dùng `Continue`
  cho run đang dở đã được session ghi nhận; giữ khôi phục câu hỏi/quyền đang chờ,
  model đã ghim và attachment còn trong ô nhập. Không có run đang dở thì
  `Continue` vẫn là prompt bình thường.

- **refactor(tui)**: Mỗi cửa sổ chỉ giữ một session hoạt động. Gỡ tab, worker session
  chạy song song, F6/Alt+N và nút FX On/Low/Off; giữ thiên hà, sao băng và mở lịch sử
  bằng `/sessions`. `/new` thay session khi rảnh; mở lại lịch sử giữ workspace và
  permission của session đó. Local command không tự đẩy welcome vào transcript;
  kết quả ngắn ở hint, kết quả nhiều dòng mở tài liệu có thể đóng.

- **feat(tui)**: Mở lại session trên TUI vẽ lại mọi lượt trong 200 tin nhắn gần nhất (như GUI) y như lúc live: prompt, lời tường
  thuật, dòng `Thought`, plan, các dòng tool theo đúng thứ tự, rồi dòng cuối lượt với thời gian thật
  của run. Trước đây chỉ in lại text của user và câu trả lời, gom thành một khối.

- **feat(tui)**: Luồng chat và activity của TUI được làm lại cho dễ đọc, khớp với GUI: dòng
  trạng thái `ok` bị ẩn và mã trạng thái được đổi thành chữ (`started a subagent`); dòng lệnh hiện
  câu lệnh thật đầu tiên thay vì `$ErrorActionPreference=…` và đếm phần còn lại `(+N more)`; bỏ dòng
  `└ process exit nonzero` lặp lại exit code; mỗi lần model suy nghĩ ≥ 1 giây có một dòng
  `◦ Thought 31.0s`; plan hiện checklist ngay trong transcript; bỏ dòng tóm tắt từng nhóm tool, chỉ
  còn một dòng cuối lượt có số tool, số edit và số lỗi; bullet/danh sách đánh số xuống dòng theo từ
  thay vì cắt giữa từ; header hiện tiêu đề session khi mở lại; `/follow` tính thời gian từ lúc run
  bắt đầu.

- **feat(tools)!**: Một profile mặc định `coding_v3` thay cho ba profile: mọi run mới có cả
  `write_file`/`edit_file`, `apply_patch` và `run_code` (28 tool). Run đã ghim `coding_v2` vẫn
  chạy như cũ. **Breaking:** `patch_v2` và `coding_code_v1` bị gỡ; run ghim hai profile này và
  `RU_AGENT_TOOL_PROFILE=patch_v2|coding_code_v1` báo `tool_profile_invalid` (ADR 0043).

- **fix(skills)**: Skill trùng ID (bản ở root ưu tiên thấp hơn, ví dụ `~/.agents/skills`) không còn
  bị báo cho model ở mỗi lượt là "instruction chưa được nạp, hãy sửa"; bản ưu tiên cao vẫn được
  nạp, còn cảnh báo trùng chỉ hiện trong danh sách skill của Customize.

- **fix(tui)**: Mở session đã lưu nay dùng workspace ghi trên session thay vì từ chối
  `session_workspace_mismatch`; session tạo từ Desktop (kể cả workspace tạm của Ru) mở được
  trên CLI, còn thư mục đã mất thì báo `session_workspace_missing`. `Ctrl+O` chỉ còn mở
  reasoning của model; tool row không còn inspector/diff ẩn, diff quá 12 dòng chỉ ghi số dòng
  còn lại, footer `ctrl+o thinking` vẫn giữ.

- **fix(tui)**: Trạng thái attachment của draft được khoá khi thread nền đọc ảnh/tệp trong lúc
  UI gửi; hai lần tải ảnh đồng thời không còn vượt giới hạn 4 ảnh/20 MB và snapshot không còn
  liệt kê list đang bị sửa (trước đây có thể ném lỗi ngay từ phím Enter). Khôi phục text khi run
  park dùng deadline riêng thay cho token đã bị huỷ. Lỗi `/subagents` đi vào transcript thay vì
  stderr sau frame. Markdown có màu không còn thêm dấu cách trước span và giữ style trên dòng
  tiếp theo khi wrap.

- **fix(gui)**: Câu trả lời có heading không còn để lại khoảng trống lớn ở cuối. Markdig ghi một
  link definition cho mỗi heading ở cuối tài liệu và GUI vẽ mỗi cái thành một dòng trống, nên
  câu trả lời 15 heading kéo theo vài trăm pixel trống trước prompt tiếp theo.

- **fix(context)**: Ước lượng token cho auto compact được hiệu chỉnh theo từng provider/model: Host
  nhớ tỉ lệ token thật / `byte/4` (chỉ học từ request ≥ 4.096 token, giới hạn 1,0–2,0, không bao giờ
  làm giảm ước lượng) và dùng nó khi mất neo (run mới, sau compact, có ảnh, để yên quá 30 phút). Trước
  đây `byte/4` đếm thiếu DeepSeek khoảng 25%, nên ngưỡng nén 80% thực chất thành gần 100% cửa sổ.

- **fix(context)**: Đồng hồ context không còn về 0 mỗi khi gửi prompt mới: GUI giữ số đo của
  request trước cho tới khi request mới có ước lượng hoặc usage (TUI đã làm vậy). Host giờ ghi
  `model.usage_recorded` cho **mọi** bước model, kể cả bước gọi tool; trước đây chỉ bước trả lời
  cuối có, nên run 74 bước chỉ có một số đo thật ở cuối, đồng hồ chạy bằng ước lượng suốt lượt và
  tổng token/chi phí của run chỉ tính một bước. Số đo context của TUI chỉ đọc request mới nhất
  nên vẫn chạy với run trên 256 request; `/status usage` vẫn từ chối (không hiện tổng một phần).

- **fix(gui)**: Đồng hồ của lượt đang chạy không còn về 0:00 khi chuyển sang phiên khác rồi quay
  lại; bubble dựng lại khi mở phiên lấy giờ bắt đầu run từ Host.

- **fix(agent)**: Từ phản hồi của model sau bài test dài: tiến độ `agent_wait` có thêm
  `elapsed_seconds`; mô tả `powershell` chỉ rõ cách giữ tiếng Việt trong Windows PowerShell 5.1
  (output theo codepage hệ thống, `-Body` chuỗi gửi ISO-8859-1); `expected_exit_code` nói rõ với
  `powershell` mã thoát là của cả script (lệnh cuối pipeline), muốn chờ một chương trình fail thì
  dùng `run_process`.

- **feat(subagents)**: Subagent coding chạy được trong mọi workspace đã trust (ADR 0042).
  Workspace là git root có commit thì vẫn dùng repo đó như trước; thư mục thường, thư mục
  nằm dưới repo hoặc repo chưa có commit thì Ru dựng một repo gốc riêng trong vùng lưu trữ
  của nó (theo `.gitignore` của workspace, giữ nguyên byte) và đăng ký worktree con ở đó.
  Ru không `git init` hay commit trong thư mục của người dùng; cleanup xoá luôn repo riêng.

- **feat(subagents)**: Agent chính thấy subagent đang làm gì: `agent_wait` hết giờ giờ trả
  `progress` cho từng subagent (trạng thái, số bước, số lần gọi tool, 5 activity gần nhất, câu
  tường thuật mới nhất), nên không phải chờ mù hay tự dò thư mục. Khung chi tiết subagent trên
  GUI hiện câu tường thuật và các dòng tool của run con trong lúc nó chạy (chỉ xem).

- **feat(harness)!**: Nâng giới hạn để một run chạy được khoảng một ngày không dừng: root
  tự mở tối đa 192 cửa sổ ngân sách (24.576 bước model / 49.152 lần gọi tool, trước đây 8
  cửa sổ); mỗi lần chạy subagent được 128 bước / 256 lần gọi tool / 4 giờ (trước đây 32 /
  64 / 15 phút); ngân sách chung của nhóm root + subagent là 1.024 bước / 2.048 lần gọi tool
  mỗi cửa sổ (trước đây 128 / 256); `agent_wait.timeout_ms` tối đa 600.000 (trước đây 60.000).
  Schema v35 dựng lại bảng `agent_subagent_budgets` với CHECK mới; DB cũ được migrate tự động
  và không thể mở lại bằng bản Host cũ hơn.

- **fix(harness)**: Phiên chạy lâu không còn bị khoá vĩnh viễn khi work state chạm giới hạn
  16 KiB. Trước đây mỗi lệnh kiểm chứng giữ tới 4096 ký tự; khi đầy, mọi receipt, wake và
  run mới (kể cả "continue") đều ném lỗi. Giờ lệnh được lưu tối đa 512 ký tự, state tự bỏ
  bằng chứng cũ nhất (đánh dấu receipt chưa được tóm tắt) để vừa giới hạn, và prompt quá dài
  chỉ giữ phần đầu trong state. Phiên đã bị khoá sẽ chạy lại được.

- **fix(gui)**: Gõ "continue" rồi Enter khi run đang tạm dừng chờ Continue (ví dụ hết ngân
  sách subagent) giờ resume run thay vì đưa vào hàng đợi.

- **fix(subagents)**: Dòng `agent_wait` của agent chính không còn đứng mãi ở trạng thái
  chạy (và chạy animation) sau mỗi lần chờ. Khi wake agent chính, wait coordinator phát
  activity hoàn tất cho đúng dòng đó. GUI hiện "Waiting for subagents" lúc đang chờ và
  "Checked subagents · still working" hoặc "Received subagent results" khi xong; TUI không
  in thêm notice cho từng lần chờ.

- **style(gui)**: Khung task giờ là một tab gắn dưới mép trên của ô nhập (cùng nền, bo góc
  trên, mép dưới khuất sau composer): dấu trạng thái, việc đang làm, thanh tiến độ ngắn, số
  đã xong/tổng và chevron trên một hàng, bấm cả hàng để mở. Danh sách mở lên phía trên trong
  cùng tab, dấu thẳng cột với hàng và việc đã xong không còn gạch ngang.

- **fix(gui)**: Khi gộp activity ở chế độ Compact, các đoạn model tự tường thuật giữa
  các bước không còn dồn xuống dưới dòng tóm tắt. Chỉ phần trả lời sau bước cuối còn
  hiện; mở dòng tóm tắt sẽ thấy lại từng đoạn đúng vị trí giữa các bước.

- **fix(gui)**: Gỡ khung Terminal tự bật phía trên ô nhập. Output của lệnh chỉ còn
  nằm trong thẻ mở rộng của dòng terminal trong activity (lệnh, output, exit code,
  Copy). Khung cũ trùng với thẻ này và che khung chat mỗi khi lệnh có output.

- **fix(tui)**: Keep provider browsing on the welcome screen by showing the
  catalog notice in the picker footer instead of adding a transcript row.
  Apply the same routing to the fallback model picker. Closing a report on the
  welcome screen also leaves it visible, while an open conversation retains the report.

- **fix(tui)**: Keep welcome animation at the selected FX cadence behind choice
  pickers, the command palette, documents and other modals. Suppress the raster
  logo to protect panel text, reuse picker cards on animation redraws and size
  the document card body to the visible page.

- **feat(tui)**: Add a welcome-only FX button with On / Low (~8 FPS target) /
  Off modes, accessible by mouse or Tab/Enter. Off freezes the sky and logo
  without disabling input; unchanged sky frames reuse their raster. Share the
  choice across session tabs for the current process. Preserve slash completion
  and avoid root redraws when no slash dropdown needs closing.

- **fix(tui)**: Escape in the model, backend and reasoning pickers closes the menu
  without dumping its text option panel into chat. Remove the native cancel/reprint
  flag and distinguish a missing picker from a cancelled one. Honor a wired picker
  independently of console redirection; keep line-mode listings and explicit choices.
  Verify Escape restores composer focus and does not save settings across native menus.

- **feat(tui)**: Add Overview / Context / Session usage under `/status`, with direct
  `/status overview|context|usage` forms. Show latest-request context partitions,
  pinned window/reserve and a separate draft estimate; show recent-run input/output,
  cache, peak and provider/model-specific estimated cost with explicit coverage.
  Avoid double-counting inclusive cache tokens; missing data stays unknown and
  compacted context is not restored from an older report. Read usage only on demand,
  with bounded finite replay and cancellation; retain line/JSON overview behavior.

- **feat(tui)**: Manage remembered approvals inside `/preset` → **Remembered rules**
  or `/preset rules`. View global/current-workspace matchers and remove saved Allow
  rules with a Keep-default confirmation; Esc cancels. Ask/Deny rules stay read-only,
  project-scope lookup failures are explicit, and removal never changes the preset
  or clears other grants. Revalidate before deletion and verify absence afterward;
  uncertain deletion is not retried. Line/JSON mode lists only. Malformed policy-list
  envelopes now return `invalid_response` instead of an empty list.

- **fix(review)**: Terminal foreground trả output ngắn tới giao diện ngay khi lệnh
  còn chạy kể cả khi môi trường của Host có biến bí mật: redactor chỉ giữ lại phần
  đuôi có thể là tiền tố của một secret — không giới hạn độ dài, kể cả secret dài
  hơn chunk hay các secret chồng lấn — thay vì giữ cố định N−1 ký tự. MCP stdio
  không còn để lộ đầu ghi stdin cho process khác kế thừa. Hook chạy trong Job
  Object, báo timeout và dọn tiến trình con khi chúng giữ pipe sau khi `cmd.exe`
  thoát. Các map giới hạn 64 mục của transcript loại mục cũ nhất theo thứ tự chèn
  thay vì `Dictionary.Keys.First()` (trước đây có thể xoá chính mục vừa thêm).

- **fix(review)**: Vòng lặp SSE của CLI không còn chờ HTTP để lấy usage/metadata
  (tối đa 4 giây mỗi bước khi Host bận); giá trị về muộn được áp theo sequence và
  bỏ qua nếu đã chuyển run. Giới hạn body của Kestrel lấy theo
  `RuBackend:AgentRunMaxRequestBodyBytes` đã cấu hình thay vì hằng số 30 MiB.
  `read_file` theo dòng không serialize lại toàn bộ JSON sau mỗi dòng. Bước kiểm
  tra quyền sở hữu submission chạy trước khi ghi workspace của phiên.

- **fix(review)**: Stop huỷ lượt gửi đang chuẩn bị, và phản hồi tạo session đến
  muộn không giành lại màn hình sau khi chuyển chat. Rewind chặn câu trả lời
  muộn của lượt đã xoá. Nhánh fork giữ thông tin ảnh sau khi xoá session gốc.
  MCP stdio đưa process vào Job Object trước khi chạy, và terminal foreground
  chuyển output đã che dữ liệu nhạy cảm tới giao diện trong lúc lệnh chạy.

- **fix(gui)**: Esc đóng popup model, reasoning và context trước khi xử lý dừng
  run. Popup context chờ con trỏ rời đồng hồ trước khi mở lại bằng hover.
  Mở lại session đang chạy giữ activity ở trạng thái live và nối tiếp text trên
  đúng dòng cũ. Khi run hoàn tất mà GUI chỉ có văn bản từ lúc khôi phục, GUI ưu
  tiên câu trả lời cuối đã lưu của run đó.

- **perf(tui)**: Bỏ redraw toàn trang khi menu slash đã đóng hoặc kết quả lọc
  không đổi; giữ lựa chọn bàn phím và chỉ vẽ lại danh sách khi chiều cao ổn định.
  Mở/đóng và đổi chiều cao vẫn xóa đúng vùng cũ. Vòng lặp native nhận input/render
  tối đa 60 lượt/giây; hoạt ảnh welcome giữ clock riêng 50 ms.

- **fix(review)**: Line-mode `read_file` kiểm tra đường dẫn thực của handle trước
  khi đọc, chặn việc đổi junction sau bước kiểm tra quyền. GUI chụp provider/model
  đang hiển thị khi gửi, giữ nguyên qua retry và dùng contract tạo run có intent.
  Phản hồi settings và catalog cũ không ghi đè lựa chọn model mới; thay đổi từ
  Settings vẫn cập nhật picker theo phiên bản lựa chọn.

- **BREAKING(sessions)**: Gỡ toàn bộ import/export session với ứng dụng bên ngoài:
  OpenCode, Claude Code, Codex và Antigravity, cùng adapter, menu GUI, lệnh CLI,
  client API và thư viện chuyển đổi. Hai route `/sessions/import` và
  `/sessions/{sessionId}/export` không còn được đăng ký. Fork, rewind, tìm kiếm và
  lịch sử session nội bộ của Ru vẫn được giữ; dữ liệu đã lưu không bị xóa.

- **fix(gui/skills)**: Customize tải skill cấp người dùng ngay lần mở đầu khi chat
  chưa có workspace, thay vì dừng ở trang rỗng với lời nhắc mở workspace. Skeleton
  hiển thị trong lúc tải; khi chọn project, catalog và preference của project thay
  thế thư viện chung. API chỉ cho phép bỏ workspace khi đọc metadata; sửa cấu hình
  và cài package vẫn cần workspace hợp lệ.

- **fix(gui)**: Model picker hiện catalog sẵn có ngay khi mở, tải provider đang chọn
  song song với danh sách provider và không dời thời điểm hiển thị khi catalog cập
  nhật liên tục. Customize có trạng thái tải, tự cập nhật khi Host kết nối lại hoặc
  workspace sẵn sàng; phản hồi cũ không ghi đè trang hiện tại và refresh lỗi giữ
  danh sách đang xem. Skeleton tĩnh hiển thị trong vùng Skills khi chưa có dữ liệu.
  Transition lỗi khôi phục khung nội dung nhìn thấy; quay về trang hiện tại hủy lần
  chuyển trang đang chờ, tránh callback cũ mở lại một trang đã rời.

- **feat(gui)**: Chi tiết terminal trong activity có thẻ command/output riêng,
  trạng thái, exit code và Copy. Có thể mở xem preview lệnh trước khi có output;
  completion thiếu detail vẫn giữ preview, retry chỉ xóa output cũ. Output vượt
  giới hạn có thông báo cắt bớt. Thay đổi chỉ thuộc hiển thị terminal trên GUI.

- **fix(gui)**: Thanh mốc tin nhắn đánh dấu đúng phần đang hiển thị, với mốc cuối
  vùng nhìn sáng nhất. Chat vừa màn hình cũng ưu tiên mốc cuối; cuộn gần đáy không
  làm sáng tin nhắn còn nằm ngoài màn hình. Highlight cập nhật sau layout, resize
  và thay history, thay vì chỉ đợi sự kiện cuộn.

- **fix(context)**: TUI hiển thị input của request hiện tại thay vì tổng token billing
  của run; phần trăm dùng context window đã pin, không dùng prompt budget sau khi
  trừ output reserve. Estimate có dấu `~` và được usage thật thay thế, kể cả khi giảm.
  TUI và GUI đối chiếu theo model step để bỏ estimate đến muộn, chống dữ liệu cũ
  quay lại sau compaction và nhận step mới khi SSE reconnect đặt lại transient cursor.
  Cache token được chuẩn hóa theo protocol và cờ inclusive; retained Anthropic runs
  giữ đúng window. SSE bổ sung `model_step_id` tùy chọn, tương thích envelope cũ.

- **feat(tui)**: Make agent activity compact and inspectable: aligned action verbs,
  tool-specific result units and terminal exit codes, with each tool's safe context,
  outcome and diff behind Ctrl+O. Late results update the same row and inspector
  while preserving expansion and colors. Work summaries distinguish action types;
  live status separates model waiting, reported thinking, streaming, compaction
  and tool/request retries. Narrow layouts prioritize failure/exit evidence.

- **fix(gui)**: Giảm các nhịp giật khi tạo chat mới: thay draft bằng một lần render sidebar,
  giữ trạng thái mở/gập và container của các nhóm không đổi, bỏ animation thêm/xóa chồng lên
  reposition. Chat vừa tạo hiển thị trống ngay sau bước detach, không tải lại history/replay/usage
  hoặc chạy lại điều hướng đang ở màn chat. Giữ chế độ giảm chuyển động theo Windows.

- **fix(gui)**: Gộp menu workspace thành một nút **Delete workspace…**. Sau xác nhận,
  xóa các chat trong nhóm và gỡ workspace khỏi Ru; workspace rỗng cũng xóa được. Giữ nguyên
  thư mục project trên đĩa. Nếu xóa chat hoặc lưu trạng thái ghim thất bại, giữ workspace để
  thử lại; chat mới phát sinh ngoài danh sách đã xác nhận được giữ lại.

- **fix(gui)**: Chat không chọn project nằm trong **Recents**, kể cả sau khi gửi tin nhắn
  và refresh từ Host. Không tạo nhóm **Scratch** trên sidebar; thư mục scratch chỉ là nơi
  làm việc nội bộ. Vị trí do người dùng chủ động chuyển vẫn được giữ. Thêm regression cho
  luồng draft → gửi chat → refresh và trạng thái mở/đóng Recents.

- **fix(review)**: Giữ nguyên scratch files khi xoá session chính thất bại; chỉ nhận scratch
  khi marker, session và canonical path cùng khớp. Khôi phục file phân biệt file thiếu với file
  rỗng và chặn ghi đè thay đổi xen ngang. Từ chối Base64 sai trước khi lưu hoặc gửi model.
  Xoá workspace tải đủ các trang trước xác nhận, giữ UI context và điều hướng đúng khi chat
  đang mở bị xoá. Lỗi dựng runtime được ghi terminal trước khi nhả registration; drag/scroll
  kiểm tra lại quyền target trước từng sự kiện input. Sửa các lỗi Ruff và encoding của CI.

- **feat(gui/host)**: **Chat không chọn folder dùng scratch workspace, và xoá chat/workspace xoá luôn
  folder scratch.** GUI không còn lấy thư mục cha của app làm workspace mặc định (trước đây `D:\LLM`
  thành `D:\`). Run tạo với `workspace_path` rỗng sẽ được Host cấp scratch workspace dưới data root
  (`workspaces/<sessionId>`) kèm marker sở hữu; response trả `workspace_path`/`workspace_kind`, sidebar
  đưa chat không chọn project vào **Recents**, và trust request của scratch được duyệt im lặng.
  Xoá session xoá folder scratch của nó; sweeper lúc Host khởi động dọn folder mồ côi. Folder không có
  marker thì không bao giờ bị xoá. Thêm **Delete workspace…** trong menu workspace group của GUI: xoá
  toàn bộ chat của nhóm qua đúng đường xoá từng session và gỡ ghim workspace, không xoá folder project trên đĩa. CLI vẫn chỉ
  xoá từng session như cũ, nhưng session delete giờ cũng dọn scratch folder qua Host.

- **fix(agent)**: **`skill` query nhiều từ không còn trả rỗng, và `total`/`truncated` không còn gây
  hiểu nhầm.** Query giờ tách theo khoảng trắng và mọi token phải khớp id/tên/mô tả (AND), nên
  "debug worktrees" tìm được skill thay vì đòi đúng một chuỗi con. `total` đếm số entry khớp query
  (trước đây là toàn bộ catalog), `truncated` chỉ báo giới hạn scan/liệt kê thật, và field mới
  `hidden` cho biết bao nhiêu kết quả khớp bị loại vì disabled hoặc explicit-only — trước đây một
  match như vậy trả `items: []`, `total: 53`, `truncated: true` mà không giải thích.

- **fix(agent)**: **Thiếu policy identity không còn bị báo như lỗi model.** Một tool đã advertise và
  Broker-bound nhưng `PolicyContextFactory` không có nhánh giờ trả `tool_policy_unconfigured` kèm hint
  "product defect" thay vì `malformed_call` / "unknown tool id"; id không tồn tại vẫn là
  `malformed_call`. Prompt phân biệt hai ca: gặp `tool_policy_unconfigured` thì báo lỗi sản phẩm và dừng
  đường đó, không đi vòng bằng tool khác; GUI/CLI có copy "Tool registration incomplete". Thêm test parity
  buộc mọi tool do Broker đánh giá phải có nhánh policy.

- **fix(agent)**: **Tool `skill` không còn bị Broker policy từ chối.** `skill` được advertise trong mọi
  tool profile nhưng `PolicyContextFactory` không có nhánh cho id này, nên mọi call rơi vào
  `malformed_call` / "unknown tool id" trước khi chạm executor — đúng lúc model cần nó để liệt kê các
  skill bị omit khỏi prompt. Giờ `skill` là target-free read op như `help`/`todo_write`: metadata và body
  vẫn chỉ đọc từ skill roots, `allowed-tools` vẫn không cấp quyền gì.

- **fix(gui)**: **Context popup không còn gọi estimate là "used" sau khi provider từ chối.** Khi run
  failed trước khi có usage, popup ghi "estimated for next request", thêm `(estimated)` cạnh token và
  note "Last request failed · no provider usage reported" thay vì "1.5% of context used".

- **feat(gui)**: **Agent activity mặc định Compact; turn Verbose tự gập sau khi xong.** Cài mới mặc
  định thấy một dòng process mỗi turn (mở được); file preference cũ vẫn giữ lựa chọn trước đó. Chế độ
  Verbose vẫn stream từng row khi đang chạy, rồi tự gập turn đã có câu trả lời và không còn row
  running/waiting; turn lỗi không có answer vẫn mở để thấy lỗi ngay.

- **chore(cli)**: **Bỏ `agent run --worktree`.** Đây là tiện ích dogfood/headless, không phải tính
  năng cho GUI; script nào cần isolation thì dùng `git worktree add` thủ công. Xoá switch, helper
  `GitWorktreeIsolation`, các mã lỗi `worktree_*`, test và đoạn README tương ứng. Worktree riêng của
  subagent vẫn giữ nguyên.

- **chore(cleanup)**: **Xoá tàn dư WebSocket và member chết.** Contract đã 0 route WebSocket từ lâu;
  bỏ `app.UseWebSockets()` và nhánh `4401` trong `DesktopTokenMiddleware` (upgrade chưa auth giờ trả
  401 JSON, không còn handshake WS), kèm test hồi quy. Xoá `SystemPromptReceipt.Empty` — không còn
  caller nào; `SystemPromptContext.Empty` vẫn giữ vì đang được dùng.

- **feat(agent)!**: **Gỡ tích hợp git khỏi Ru.** Bỏ tool `git_status` (catalog còn 28 tool), dòng
  `workspace_git` trong prompt, managed commit và store `run_git_state`; Host không còn tự chạy git cho
  prompt hay reconciliation. Model vẫn gọi `git` qua terminal như lệnh thường theo Broker policy;
  worktree riêng của subagent giữ nguyên.
  - `git commit` giờ là commit thường: có thể gồm cả thay đổi người dùng đã stage (guard
    `index_not_empty` không còn), không tự stage file đã sửa, và chạy hook của repo như bình thường.
  - `snapshot_hash` của `POST .../reconcile` giờ là hash của yêu cầu reconciliation đã lưu, không còn
    phát hiện thay đổi file trong workspace. Bù lại, reconcile chạy được sau khi Host khởi động lại
    và với workspace không có git; trước đây các trường hợp đó luôn trả `reconcile_stale`.
  - File `agent_git_state.db` trong thư mục dữ liệu không còn được dùng, có thể xoá thủ công.

- **fix(agent)**: **SSE cap 32 MiB thay vì 5 MiB.** Một reply dài chia nhiều delta có thể vượt cap cũ
  dù text còn dưới 1M ký tự; cap mới vẫn chặn provider không dừng, line/event vẫn 256 KiB.

- **fix(cli/broker)**: **Prompt bound 16.000 dùng chung cho Host, CLI và RPC**, CLI đếm **ký tự** thay
  vì byte nên prompt tiếng Việt không bị từ chối sớm; README CLI cập nhật theo. `RU_PROTECTED_PATHS`
  resolve junction/symlink ở cả entry lẫn thư mục cha; `WebPolicy` chặn thêm `::/96`,
  `::ffff:0:0/96`, `64:ff9b:1::/48`, `192.88.99.0/24`.

- **fix(agent)**: **Compaction không còn vượt 4 checkpoint call khi budget window tự mở.** Bộ đếm
  `ModelStepsInWindow` reset khi auto window, nên `callsLeft -= run.ModelStepsInWindow - beforeCalls`
  tăng allowance thay vì giảm (có thể tới 6 call). Giờ đếm số admission trả về từ
  `BuildCheckpointAsync`, giữ đúng trần 4 call/compaction kể cả khi cửa sổ đổi giữa chừng.

- **fix(gui/host)**: **Prompt limit và body cap khớp Host.** GUI inline file văn bản tới 5 MiB vào
  prompt nhưng Host chỉ nhận 16.000 ký tự, nên turn chết ở create; GUI giờ kiểm tra prompt đã ghép
  (text + mọi tài liệu) trước khi gửi và trước khi queue, giữ nguyên composer kèm thông báo. Cùng lúc,
  `/agent/v1/runs/selected` không còn bị middleware cap 8 MiB trong khi `/runs` được bound lớn hơn —
  hai route dùng chung một luồng ảnh và một endpoint reader.

- **fix(host)**: **Restore không ghi đè chỉnh sửa đến sau SHA check.** Restore kiểm tra SHA trước khi
  giải mã/mã hóa journal rồi mới ghi file; một editor hoặc run khác sửa trong khoảng đó bị mất. Giờ
  Host đọc lại SHA ngay trước `File.Move` (sau decrypt/encrypt và temp write) và trả
  `workspace_restore_stale` thay vì overwrite nội dung mới hơn.

- **fix(gui/host)**: **Đổi preset rồi gửi không còn tạo run "mồ côi".** GUI cache version
  theo *lựa chọn đang xem* thay vì *giá trị đã lưu*: mở session (adopt `plan`), chọn `standard`,
  rồi gửi — nó tưởng đã lưu `standard` nên bỏ qua bước ghi, gửi `standard` + version cũ. Host
  tạo run bằng `plan` (stored thắng), trả response `plan`; client strict-check từ chối binding
  nên GUI báo "Coding Agent could not start" trong khi run vẫn chạy và session bị queue. Giờ
  cache chỉ được tái dùng khi preset đã lưu khớp lựa chọn hiện tại; Host trả `409 preset_mismatch`
  trước khi tạo bất cứ thứ gì nếu request pin version nhưng preset khác stored. Request legacy
  không pin version giữ nguyên hành vi.

- **feat(agent)**: **Run dài tự mở cửa sổ budget, không dừng ở 128 bước đầu.** Một root run giờ tự mở
  cửa sổ tiếp theo (128 model step / 256 tool call mỗi cửa sổ) tối đa 8 cửa sổ — 1.024 bước / 2.048
  tool call — trước khi park `waiting_user` và cần Continue; mỗi cửa sổ sau đó là manual. Subagent
  không auto, vẫn fail ở limit riêng. Checkpoint/compaction dùng cùng quy tắc này. Đây là điểm giống
  cách OpenCode/Gemini/Cursor xử lý (không có trần per-turn hiển thị), nhưng Ru vẫn giữ một chốt chặn
  runaway thay vì chạy vô hạn; bộ đếm cửa sổ vẫn là thứ chặn, không phải đồng hồ.

- **fix(agent)**: **Đóng app giữa lúc model đang trả lời không còn để run treo `running`.** Khi host dừng
  trong lúc chờ provider, run giữ `model.step_started` mà không có completion; lần mở sau startup
  recovery thấy mọi tool đã có receipt nên coi run là "mid-flight", mở thêm một bước model nữa và giữ
  session ownership — prompt mới vào queue, session cứ hiện đang chạy. Recovery giờ theo dõi bước model
  cuối: nếu nó chưa completion, scanner ghi completion `interrupted` cho đúng step rồi fail run với
  `recovery_model_step_incomplete` (copy UI "Model reply interrupted"), trả session về rảnh. Run có
  bước model đã completion và receipt đầy đủ vẫn được để chạy tiếp như cũ.

- **refactor(tui)**: Remove `/skills` and `/skill` from terminal chat handling,
  suggestions and help. Keep ordinary skill requests in prompts and existing
  Host skill discovery/invocation rules.

- **fix(tui)**: Refuse submissions after shutdown without consuming pending drafts
  or attachments. Retain tabs that own pending session navigation, and let Escape
  cancel task/change/history fetches while the model is idle.

- **refactor(tui)**: Use one chat controller for native Terminal.Gui and line/JSON
  input, sharing admission, queues, cancellation, history and attachment ownership.
  Remove the separate text chat loop, native-to-text handover and unused legacy
  welcome rendering. Keep script/JSON compatibility and native welcome artwork;
  remove duplicate transcript retention and serialize writes per session sink.

- **fix(tui)**: Keep slash-command suggestions directly above the composer when
  filtering changes the menu height, eliminating the blank gap below `/model`.
  Invalidate the menu layout when live typing/backspace changes its height, so
  partial commands such as `/mod` do not retain the previous black menu frame.

- **feat(agent)**: **Lỗi dừng run dễ đọc hơn và thêm một lỗi model tự sửa được.** Run park vì provider
  (`provider_transport_error`, `provider_timeout`, `provider_server_error`, `provider_rate_limited`,
  `provider_quota_exhausted`), budget, context hay repetition giờ nói lý do bằng câu — "network
  connection to the provider failed", "the run used its model step budget"… — kèm mã gốc trong ngoặc.
  Activity row, status line của GUI và notice của TUI dùng chung `AgentParkReasonCopy`, nên cùng một
  cú pause không còn hiện "Waiting for confirmation" hay mã thô ở một surface và câu giải thích ở
  surface khác. Thêm `capability_unavailable` (model gọi tool/version không được advertise) vào nhóm
  `model_repairable`: model nhận note hướng dẫn chọn tool trong danh sách advertise và có 4 lượt sửa
  thay vì run chết ngay. Sửa luôn số note empty/truncated trong `agent-tools.md` (3, không phải 2).

- **feat(tools)**: **`git_status` cho model đọc trạng thái Git của workspace.** Tool chỉ đọc, không
  nhận tham số, chạy một lệnh cố định `git status --porcelain=v2 --branch` trong run workspace qua
  `IGitCli` và dùng lại `GitStatusParser`, trả `branch`/`detached`/`head_oid`/`upstream`
  cùng `ahead`/`behind` và các danh sách `staged`, `unstaged`, `untracked`, `unmerged` (kèm status
  code và `original_path` khi rename). Path luôn tương đối với workspace và bị giới hạn trong cây
  workspace kể cả khi repo nằm ở thư mục cha; tối đa 2000 entry (`truncated`). Workspace ngoài Git
  trả `is_repository: false` kèm notice thay vì fail, nên câu hỏi hợp lệ không tiêu vào ngân sách
  recovery. Scope `workspace.read`, không cần approval, tự động trong `plan`/`standard`/`full_access`
  và không advertise cho subagent. Golden lock, manifest/policy golden, inventory `coding_v2`
  (27/26/29) và tài liệu công cụ cập nhật theo.

- **refactor(git)**: **Một cách gọi git nhất quán cho worktree và dirty probe.** Host đọc trạng thái
  bằng `git status --porcelain=v2 --branch` qua `GitStatusParser` của Broker (bỏ parser đếm dòng
  riêng); cả Host và CLI đặt `GIT_TERMINAL_PROMPT=0`/`LC_ALL=C`, probe thêm `GIT_OPTIONAL_LOCKS=0`
  để không treo ở credential prompt và không đua index với git của user. CLI kiểm tra `git --version`
  ≥ 2.20 trước khi tạo worktree và báo lỗi có mã (`worktree_git_missing`/`worktree_git_too_old`).

- **feat(prompt)**: **Agent biết workspace đang dơ trước khi sửa.** Environment block thêm
  `workspace_git: clean | dirty (N changed, M untracked) | not_a_repository` — chỉ đếm, không
  tên file, cache ngắn để không tốn một lần `git status` mỗi model step. Contract yêu cầu model
  báo trước lần ghi đầu tiên và đưa lựa chọn: commit/stash trước, làm tiếp tại chỗ, hoặc chạy
  trong worktree — chờ anh chọn, không tự tạo hay đổi workspace.

- **feat(cli)**: **`agent run --worktree` tách run khỏi cây làm việc của anh.** CLI tạo một git
  worktree mới tại HEAD (mặc định `%LOCALAPPDATA%\Ru\worktrees`, đổi bằng `RU_WORKTREE_ROOT`),
  chạy agent trong bản copy đó và in đường dẫn; cây gốc cùng thay đổi chưa commit không bị chạm.
  Nhánh `ru/worktree/<id>` và worktree được giữ lại để review, xoá bằng `git worktree remove`.
  Chỉ trạng thái đã commit được copy; workspace mới vẫn cần `--trust-workspace`, và không kết
  hợp được với `--session`.

- **feat(tools)**: **`list` nói rõ thư mục rỗng thay vì trả mảng trống.** `list` thêm `notice`
  khi thư mục tồn tại nhưng không có entry nào và không có entry bị ẩn (`skipped == 0`), để câu
  "rỗng" không sai khi thực ra có file bị bỏ qua. Thư mục có entry giữ nguyên shape cũ.

- **feat(tools)**: **`glob` nói rõ khi không khớp file nào.** `glob` thêm `notice` nêu pattern
  không khớp gì; kết quả có file giữ nguyên shape cũ. Mô tả tool và golden lock cập nhật theo.

- **feat(tools)**: **Grep nói rõ kết quả rỗng thay vì trả `count: 0` trống.** `grep` thêm `notice`
  `no matches were found for the query.` khi scan hoàn tất và không khớp gì; scan thiếu
  (`scan_incomplete`/`excluded_by_size`) giữ nguyên mô tả coverage và không nhận notice,
  kết quả có match cũng không. Mô tả tool, golden lock và `docs/architecture/broker.md`
  ghi lại quy ước notice này.

- **feat(cli)**: **Headless run trả lời được approval mà không cần terminal.** `agent run --json`
  in `approval_id` trên event `approval.requested` — handle duy nhất mà `agent approve` nhận —
  và `approve`/`deny` nhận `--json` để trả object `approval` (`decision`, `scope`,
  `authorized`, matcher preview) thay vì từ chối `interactive_required`. Approval vẫn là
  single-use, bind đúng canonical args và không tạo token tái dùng; chỉ định dạng đầu ra đổi.

- **fix(prompt)**: **Model tự xưng đúng tên model, không nhận "Ru Agent" là tên mình.** Persona block
  giờ mở đầu bằng `You are <model>, a coding model running inside Ru Agent`, nói rõ Ru Agent là
  sản phẩm/host chứ không phải danh tính, và khi được hỏi model hay version thì trả lời bằng model id
  của run (id đã có trong environment block). Tên sản phẩm trong UI/CLI không đổi; chỉ danh tính
  model-visible thay đổi.

- **feat(telemetry)**: **Đếm được read trùng và tool fail trước khi quyết định dedup.**
  Broker thêm hai counter trên meter provider của Host: `ru.tool.calls`
  (`tool.id`/`tool.status`/`error.code`) và `ru.tool.read_pages`
  (`tool.id`/`repeated`). `repeated` đo xem phiên đã đọc đúng path đó chưa; tracker chỉ
  đếm, không bao giờ giữ nội dung hay từ chối trả file — dedup thật cần read-state biết
  compaction của Host nên vẫn là quyết định riêng, giờ có số để biện minh. Tag chỉ là token
  bounded; path/arguments không bao giờ vào tag.

- **feat(tools)**: **Read nói rõ điều gì đã xảy ra thay vì trả trang rỗng.** `read` và
  `read_file` thêm `notice` cho file rỗng, offset/start_line vượt cuối file, và trang bị
  cắt kèm hướng dẫn `next_offset`/`next_line`; `read` thêm `estimated_tokens` để model biết
  trang vừa nhận tốn bao nhiêu token thay vì đoán theo byte. Mô tả tool nói rõ hai field
  này, và golden lock của tool contract được cập nhật theo.

- **refactor(broker)**: `ToolExecutionService` gộp từ 15 partial còn 4 theo trục trách nhiệm
  (core/dispatch, execution, workspace, external I/O), không đổi hành vi; toàn bộ 1.443 test
  Broker vẫn xanh.

- **fix(cli)**: **Một bảng tên provider duy nhất cho Host và hai client.** `ProviderAliases`
  trong `RuAgent.Protocol` thay bốn bảng alias từng trôi lệch nhau (Host, settings
  transition, settings store và `ProviderCredential`). `/key opencode`, `/key kilo`,
  `/key gguf` giờ lưu được key — trước đây CLI báo `unknown_provider` trong khi Host vẫn
  nhận đúng những tên đó — và mỗi tên trỏ đúng một credential account. Test đối chiếu chéo
  khoá lại: mỗi alias phải cho cùng backend và cùng account trên Host, CLI và GUI.

- **test(gui)**: **Khoá catalog câu lỗi về một nguồn.** `AgentFailureCopy` đã là bảng chung
  cho TUI và GUI; hai bề mặt Settings (nút Test connection, editor custom provider) vẫn tự
  viết switch riêng. Chúng giờ là dictionary kèm test parity: mọi mã chúng diễn giải phải có
  trong bảng chung, và mọi `catalog_*` trong bảng chung phải được nút Test diễn giải — không
  mã nào rơi về raw token trong ô key.

- **fix(providers)**: **Thêm được key OpenCode Go và chạy được provider này.** Models.dev
  công bố base *chat* của gateway (`…/inference[/go]/openai/v1`), nơi `GET /models` trả
  404 — nên bước kiểm tra key từ chối mọi key OpenCode Go là `provider_key_unverified` và
  catalog không bao giờ tải được. Catalog (và chính probe kiểm tra key) giờ đọc danh sách
  model thật của gateway (`…/inference/go/v1/models`, `…/inference/v1/models`), còn chat
  completions vẫn dùng base đã công bố; key sai vẫn bị `provider_key_rejected`. OpenCode
  Go cũng từ chối mọi completion thiếu `x-opencode-session` (HTTP 400 `MissingSessionID`)
  trước khi đọc key, nên header mang session của run được pin cùng provider và gửi kèm
  User-Agent của Ru ở mỗi lượt gọi; provider cần header mà run không có session thì fail
  closed bằng `provider_session_missing`.

- **fix(gui)**: **Nút Test connection không còn trả lời bằng catalog cũ.** Một lần refresh bị
  throttle 30 giây (hoặc bị thay thế) trước đây vẫn được đọc như kết quả mới, nên ngay sau khi
  lưu key, Test có thể báo `catalog_unauthorized` từ trạng thái trước khi có key dù provider đã
  chạy được. Test và lần refresh sau khi lưu key giờ bỏ qua throttle phía client (Host vẫn giữ
  retry throttle của nó), một refresh bị bỏ qua được báo là "could not refresh" thay vì một kết
  luận cũ, câu kết quả nêu tên provider vừa test, và trace ghi
  `[provider-test] backend=… refreshed=… code=…`.

- **fix(gui)**: Show sent image/file attachments outside the user's text bubble;
  hide the text bubble for attachment-only messages and retain copy/rewind actions.
- **fix(agent)**: Preserve image receipt facts in follow-up context, including
  image-only turns, and declare pinned image capability in the system prompt so
  unavailable image contents are not confused with a missing attachment.

- **feat(agent)**: Continue chats with image attachments on text-only models.
  Keep the images in history and give the selected model an explicit notice
  that it cannot view their contents, allowing it to explain the limitation
  in its reply. Preserve provider/model selection and image validation bounds.

- **fix(gui)**: Restore image attachments from the picker, drag-and-drop and
  clipboard by reading image signatures without cloning managed streams. Show
  intake failures above the composer instead of only logging them.

- **sec(approvals)**: Stop one approval from covering a whole tool family. An allow for an MCP tool, a
  computer-use app grant or a language-server operation used to be saved as a matcher with no server,
  tool, app or language identity. A null matcher field is a wildcard, so a single `allow_once`
  (remembered for the session) or `allow_always` (saved as a project rule) silently allowed every later
  call of that tool. The Broker now builds each remembered matcher from the approved call's identity,
  and the evaluator ignores allow rules that lack it. Remembered file and terminal approvals use
  canonical paths and resolved executables, so a sibling path or a same-named executable elsewhere still
  asks. The Host also used to write a durable rule and session memory before the Broker grant, so a
  failed grant could leave them behind; both now follow a successful grant.

- **refactor(approvals)!**: Derive remembered approvals in the Broker. Each approval remembers the target
  its tool class names: file paths, terminal launches (resolved executable, argv and cwd), the MCP server
  and tool, and the exact computer-use app list. An outside folder remembers
  its nearest existing folder, and a drive, volume or share root remembers nothing and degrades to a
  one-time allow. Tools outside that allowlist are never remembered, and `allow_always` on them is
  refused. Rules saved by earlier builds for MCP or computer use carry no identity and
  are ignored, so those calls ask again. A user-written allow without that identity is ignored too. An MCP
  call whose `arguments` is a JSON string, the form the tool requires, is now approvable; the Host used to
  re-parse it and answer `approval_stale`. An allow on an approval the Broker no longer holds now returns
  `409 approval_stale` before anything commits; it used to commit the resolution and then answer `502`.

- **feat(harness)!**: Make declared-check verification advisory (ADR 0039). A failed, pending or
  result-missing `purpose=verification` check, or a failed `expected_failure` check, holds a final reply
  with a recovery note up to three times per run. After that the run completes with its summary
  verification state `unverified`; a `[BLOCKED]` reply still ends the run unsuccessfully. Relative to the
  last release, an expected-exit mismatch no longer fails the run at once. Commands and computer-use input
  no longer invalidate passed checks, and computer-use input is not a source edit. Only the same check
  passing later retires an outstanding one. `supersedes` is accepted and ignored. Stale-check replacement,
  repair families and workspace-journal freshness no longer affect completion or labels. A declared check
  rejected before launch creates no obligation. Verification repair families and repair hints are removed,
  and the Broker no longer emits `verification_repair_identity` or `verification_invocation_invalid`.
  A terminal call carrying `supersedes` without `purpose=verification` is no longer rejected. Receipts that
  still carry the removed fields parse, and the fields are ignored.

- **refactor(broker,protocol)!**: Derive every model-visible tool from one descriptor table (ADR 0038):
  Protocol definitions, Broker manifests, the trusted adapter allowlist, per-tool session scopes and the
  access class that the Broker and hook gateways share. Hook-denied decisions now report the Broker's
  access class for `run_code`, the agent tools, `todo_write`, `mcp`, `ask_user`,
  `terminal_stop`, non-observation `computer` actions and unknown tools. Session grants add each tool's
  declared scopes: `read`, `read_file` and `run_code` no longer add `workspace.read`, `list` adds
  `system.read`.

- **refactor(harness)**: Route every returned model step through one ordered, internal completion policy.
  Commit shapes, outbox entries and recovery notes are unchanged; see the completion policy in
  [harness](docs/architecture/harness.md#completion-policy).

- **Removed:** Broker language-server integration and the semantic coding profile.
  Code navigation and diagnostics continue through file tools and CLI build/test commands.
  Retired profile pins fail explicitly; existing user configuration is left untouched.

- **fix(tools)**: Clarify file creation versus replacement and provide specific `file_exists` recovery.

- **fix(harness)**: State the specific reason in the unverified recovery note (missing or pending check result,
  expected-exit mismatch, or failed tool call). A failed tool call needs a repair tool call or a `[BLOCKED]`
  final reply; a verification failure completes as `unverified` once its three notes are spent.

- **feat(harness)**: Hold the first non-empty final reply after an unverified structured
  source edit once per run. Its streamed text is retracted and a durable
  `unverified_source_edit` note asks for a `purpose=verification` build or test of the
  request's requirements. Documentation-only `write`/`edit` calls, deletes, restores
  and terminal commands do not trigger it, and a run that ignores the note still
  completes as `unverified`. This responds to the 2026-10-29 benchmark triage, which
  found runs that edited source and finished without running anything after the last
  edit.

- **feat(harness)**: Ask coding runs to record each explicit requirement of a
  multi-requirement request as its own `todo_write` item before editing, and to
  complete an item only after a check exercises it. A final reply after source edits
  can take up to two more one-time holds, open list items and then a requirements
  review unless the list is fully completed; both are advice that never fails a run.
  This responds to the 2026-10-29 benchmark triage, which found most failed runs missed
  explicit requirement clauses even when the agent's own checks passed.

- **fix(benchmark)**: Accept valid read-only Todo and non-castable immutable
  ledger snapshots, count scheduler exceptions as failed checks, and cover
  repeated valid ledger transfers. Prior benchmark records remain unchanged;
  these three fixture fingerprints change for future comparisons.

- **feat(gui)**: Open View changes in the existing right Changes panel instead of
  a popup. Clicking a file expands and reveals its edit in the normal session list.

- **feat(gui)**: Give Markdown headings a clearer size hierarchy and compact the
  per-turn changes card with inline line totals, a smaller icon and tighter rows.

- **feat(gui)**: Put the workspace-sidebar toggle at the far left of the title bar
  and the right-panel toggle at the far right of the conversation header.

- **feat(gui)**: Polish the floating session card and right details panel: compact
  task previews, icon tabs with a readable selected label,
  keyboard tab switching/closing, and refresh/Stop feedback. File refresh retains
  expanded folders and the previous listing on failure. Rapid tab transitions and
  folder reopens discard superseded work instead of leaving stale animation or rows.

- **feat(gui)**: Settings chooses the agent activity style with a Verbose / Compact
  segmented control instead of a Compact on/off switch.

- **feat(gui)**: Agent activity rows read as one line: a glyph for the kind of work, a
  verb in the row's tense, the subject (file, command, query, host, tool) and a mono
  tail of line range, result count, duration and line delta, with an `exit N` badge for
  a failing command. Rows sit closer together. Web fetch and search, MCP calls, computer
  use, skills and `run_code` programs get their own rows instead of a bare status line,
  listing, globbing, tool docs and terminal output/stop are told apart, and terminal
  rows carry the exit code (`exit_code` on `agent.activity`). The TUI prints the new
  kinds as tool rows. Activity text now reads at the message's own size (the Settings
  size picker drops its separate activity figure), prose keeps
  12px of room from the rows beside it, and terminal rows use a plain `>_` prompt.

- **feat(gui)**: Compact agent activity reads as one quiet line: a sentence of the
  turn's main kinds of work ("Edited files, ran commands and read files"), a glyph that
  turns into the disclosure chevron on hover, and, while the turn runs, the current
  activity under a shimmer with an elapsed clock. Failures and waits tint the line.

- **feat(providers)**: Add any number of named custom providers (ADR 0034): Settings ›
  Providers › Add custom model API takes a provider ID, display name, base URL, OpenAI
  Chat Completions or Anthropic Messages protocol, an optional key and the model list,
  each with an optional context window. The list is the provider's catalog, so servers
  without `/models` work; Fetch available models lists what the server serves and
  doubles as a connection test. Keys go only over https:// or to this computer
  (`provider_insecure_endpoint`), for the legacy Custom OpenAI slot too. Pasted endpoint
  URLs are trimmed to their base, a model or server that cannot call tools fails as
  `model_tools_unsupported`, and vLLM's `max_model_len` is read as the context window.

- **feat(agent)**: Discover grouped skill libraries, install and explicitly update
  commit-pinned GitHub skill packages through Customize or `/skills`, and read a
  bounded workspace `.ru/memory/MEMORY.md` across conversations.
- **feat(tools)**: Add bounded read-only `tools.parallel` batches to the experimental
  program SDK with atomic budgets and durable indexed receipts. MCP supports
  explicit Streamable HTTP, bearer credentials, structured content and resource
  links behind the existing approval policy.
- **fix(agent)**: Optional failed web sources no longer prevent completion when
  a batch contains usable evidence. Nested instruction scope metadata names real
  directories; file errors provide specific guidance without changing exact edits.
- **test(benchmark)**: Add cohort provenance/acceptance reporting and four multi-step
  coding fixtures; unknown usage and interrupted attempts remain explicit.

- **feat(gui)**: A header above the chat shows the workspace and session title as a
  breadcrumb, the permission mode with a risk-coloured dot (Plan, Standard or
  Full Access), and a Working indicator while a run is live. The mode is read-only there;
  it still changes in Settings or with Ctrl+K. The composer's own Full Access notice is gone.

- **feat(gui)**: A message rail in the transcript's left gutter shows a tick per
  loaded message. Hovering lifts the tick and previews the message (title and first lines, without
  Markdown); clicking jumps to its first line. The tick for the message in view is
  highlighted. The rail hides when the window leaves no gutter beside the reading column.

- **feat(gui)**: A **Customize** page under New Chat gathers skills and plugins. Its
  Skills tab searches the workspace skills, enables or disables them, sets automatic
  use, adds local skill folders and puts `/skill <id>` in the composer; its Plugins tab
  holds the computer-use switch, which moves out of Settings. The composer's Skills
  button is gone; `/skills` in the composer opens the page.

- **fix(agent)**: Structured file mutations are observed before the next check, with queued watcher
  notifications deduplicated against current content. Schema v32 adds indexed execution-request provenance;
  verification no longer reads the workspace change journal (ADR 0039).

- **fix(tui)**: Honor cancellation while loading image and dropped-text files;
  drain session-owned attachment work before teardown and release temporary
  clipboard images when loading is canceled.

- **fix(tui)**: Preserve a submitted provider/model when another session changes
  defaults during admission. Persist run intent through restart and idempotent
  retries; refuse older Hosts instead of falling back to an unselected run.
  Schema v33 adds this intent after the existing v32 execution-provenance index.

- **feat(tui)**: Run multiple sessions in one terminal with independent drafts,
  attachments, queues and waiting panels. Add compact tabs, Alt+N, F6/Shift+F6
  and `/sessions close`; preserve background execution when switching. Bound open
  tabs to eight and settle every session's owned requests before shutdown.

- **fix(tui)**: Keep RU AGENT's green tile faces and soft seams stable with a
  fixed Sixel palette and an opaque black backdrop. Preserve the warm sweep,
  shadows and logo dimensions while hiding stars and meteors behind the logo.

- **style(tui)**: Match AGENT's tile seams to RU, center the logo on the galaxy
  core, bring the prompt closer, and use white meteors with longer fading tails.

- **fix(tui)**: Keep the welcome galaxy animating while the slash-command menu
  is open, without letting the raster logo cover command text.

- **style(tui)**: Remove the top workspace/path heading and display only the
  reasoning effort value beside the model, without the `reasoning:` prefix.
  Workspace selection, `/status` and model reasoning behavior are unchanged.

- **fix(history)**: Keep conversation branching compatible with paged SQL
  history. Bind revisions to the window and rewind epoch, use absolute turn
  boundaries, and copy retained message rows and receipts atomically while
  returning a bounded window.

- **style(tui)**: Soften the inner RU tile seams while preserving the full
  RU AGENT logo, its size, colors, outlines and shadows, and AGENT's grid.

- **style(tui)**: Give welcome meteors bright red heads and fading dark red tails.

- **fix(tui)**: Present the welcome sky and raster logo in one synchronized
  terminal update to avoid flickering letters between the text and image passes.
  Close the update after the driver flush and release unfinished updates on
  disposal, while preserving the logo design and existing animation cadence.

- **feat(tui)**: Add a wide, tilted Braille spiral galaxy to the welcome screen,
  with a warm core, six colorful spiral arms, dust lanes and inward-moving stars. Keep
  the Ru wordmark, workspace heading and composer; throttle animation to at most
  20 FPS and pause it during chat or open welcome overlays.
  Reserve roughly three quarters of welcome for the galaxy and place input
  below it, shrinking the sky for short terminals and taller drafts.
  Add sparse twinkling stars below the galaxy, preserving clear input and hint rows.
  Occasionally add 2–3 brief falling stars that travel to the bottom of the full
  welcome screen before their tails exit. Center the logo on the full screen,
  keeping the composer and command hint clear.
  Refine the arms with fine filaments, stellar knots and curved dust gaps,
  plus a loose, softly fading nucleus with an irregular edge and fewer solid
  Braille blocks at the center.
  Decorate the centered native welcome wordmark with green/blue RU, silver AGENT,
  a slow starlight sweep and a thin half-block shadow, using cached colors on the
  existing welcome clock.
  On terminals with raster support, render square tiles with rims and layered
  shadows behind every letter. Preserve the Braille sky through transparent
  regions and keep the glyph logo on unsupported or constrained terminals.

- **perf(tui)**: Keep ordinary pipe-containing log/code rows on incremental layout
  instead of rebuilding retained history. Reflow only for verified table changes
  or the existing expanded/resize/retention paths; preserve streaming separators,
  column resizing, table limits, row styles and collapsed details.

- **feat(tui)**: Center the current workspace in the top header on welcome and
  chat screens. Show `Chưa chọn dự án · ~` for an implicit user-profile launch,
  preserve explicit workspace selection, and keep permission hidden on welcome.
  Fit narrow/Unicode paths without overwriting usage; show the full wrapped path
  in `/status`. Keep footer attachments separate from workspace identity.

- **feat(tui)**: Replace destructive chat rewind with `/history` turn browsing,
  recorded evidence previews and staged edit/continue branches. Create the child
  only on send, preserve the original conversation and current files, and guard
  creation with a transactional history revision check. No old permissions or
  attachments are restored; ambiguous acknowledgements never auto-start a run.

- **ui(tui)**: Show the selected reasoning effort beside the model in composer
  metadata. Refresh from existing settings reads after selection changes, clear
  stale levels when model/provider identity changes and mark unknown retained-run
  effort without changing model requests or permission behavior.

- **ui(tui)**: Add a compact `ctrl+o thinking` hint to completed native turn
  summaries when the retained detail is model reasoning. Keep reasoning collapsed
  and omit the hint when absent, replaced by diff details, or from an earlier turn.

- **ui(tui)**: Remove idle `Ready` text and hide the permission header on the
  empty welcome screen. Keep permission beside tokens during chat and preserve
  error, approval, queued-work and pending-attachment feedback.

- **ui(tui)**: Move the green permission preset from composer metadata to the top
  header beside token usage. Keep it visible on the welcome screen and compact
  layouts, preserve model/provider metadata and draw header chrome above meteors.

- **fix(tui)**: Keep new chat as an unsaved draft until the first real prompt or
  explicit `/new`. Local slash commands no longer create empty sessions, echo as
  user messages or show model-working status. Preserve queued submission identity
  when the first prompt materializes the draft, and refuse automatic create retries.

- **refactor(tui)**: Remove `/delete`, `/resume`, `/retry`, `/release` and `/clear`
  from terminal command dispatch, help and completion. Refuse retired commands
  before queue/attachment admission or custom command lookup. Keep history recovery
  reachable through `/sessions id:<id>` and replace obsolete recovery hints.

- **feat(tui)**: Combine provider selection and masked API-key entry under
  `/provider`. Confirm both in one settings request; Escape preserves selection,
  and empty input keeps a known saved key. Help/completion show one command while
  `/backend` and `/key` retain their legacy behavior as hidden aliases.

- **feat(tui)**: Add `/changes [run-id]` to summarize available completed edit
  activities and inspect bounded historical before/after previews. Preserve unknown
  counts, deduplicate replayed edits, and label filename-only/limited-history scope.
  Inspection works during streaming without claiming attachments or cancelling the run.

- **feat(tui)**: Add `/tasks` to inspect and stop session background terminal tasks,
  including while a model turn streams. Keep attachment drafts and queued prompts,
  confirm interactive stops, recheck task ownership/state, and serialize task panels
  with approvals and model questions. Task status refresh is explicit, without polling.

- **feat(tui)**: Answer `ask_user` inside Ru with suggested choices or free text.
  Enter sends on the existing run; Escape leaves the question pending for `/follow`.
  Recover pending questions after session reopen and refuse stale answers without retries.

- **feat(web)**: Runs on first-party Anthropic and OpenAI models now search through the
  provider's own hosted web search, as Claude Code and Codex do, instead of scraping
  search-engine pages (ADR 0033). It needs no extra key; each search is billed on the
  provider account. It applies only where the run's policy allows `web_search` without
  an approval, cited answers end with a Sources list, and `provider_web_search_enabled`
  set to `false` keeps the old search for new runs. Other providers are unchanged.

- **feat(skills)**: Automatically discover the shared user library at
  `~/.agents/skills` in every workspace. Existing project and `~/.ru/skills`
  packages retain priority when skill IDs collide.

- **fix(web)**: `web_fetch` now names itself (`RuAgent/<version>`), sends `Accept` and
  `Accept-Language` and decodes compressed responses, so sites such as Wikipedia and
  VnExpress that refused the bare request now answer. Repeated URLs, same-page anchors
  and footnote markers no longer repeat their URL, cutting about a fifth of an article's
  text. `web_fetch` also reads PDF text (papers, specifications, reports). Web failures
  now tell the model what to try next, and the `web_search` and `web_fetch`
  descriptions explain how to query and page instead of engine internals.

- **feat(skills)**: Unify YAML parsing and skill IDs, return resource bases and
  versioned bodies, and make `/skill <id> [arguments]` activate a workflow in chat.
  Add a run-independent catalog, GUI picker and TUI management for local roots,
  enable/disable and explicit-only selection. Cache metadata independently from
  body budgets and restore bounded workflow snapshots after compact or restart.
  Add dependency diagnostics and opt-in skill task benchmarks.

- **fix(gui)**: The chat no longer blinks when a reply finishes or a session opens.
  The end-of-turn reload merges changed rows into the transcript instead of rebuilding
  it, so unchanged rows, the scroll position and expanded rows stay put. An opened
  session paints its rows at full height in the first frame instead of growing them
  over several (the transcript no longer uses scrolling placeholders), and the side
  panel and task shelf no longer reflow the outgoing transcript first.

- **feat(agent)**: The `computer` tool gains `action=focus`: bring a granted app's
  window to the front, restoring it when minimized, without sending input to the window
  it replaces. Protected apps stay unreachable; failures are named
  (`computer_app_not_running`, `computer_focus_refused`).
- **feat(agent)**: Computer use (ADR 0031), off by default. Turn it on in Settings or
  with `/computer on`; new turns with an image-capable model get one `computer` tool to
  list monitors and apps, request access to apps, take screenshots of any monitor, and
  click, move, drag, scroll, type and press keys. In `standard` the user approves each app
  once per session and screenshots black out every other app; `plan` denies it and
  `full_access` needs no grants. Ru's own windows, terminal hosts and sign-in or elevation
  UI are never targets, elevated windows are refused, one run controls the desktop at a
  time, and Ctrl+Alt+Backspace (or Ctrl+Alt+Pause) cancels the action and the run. Subagents and `run_code` never
  get the tool. Repeated successful computer calls no longer trip the repeated-call guard.
- **feat(gui)**: Add an opt-in compact agent activity display in Settings: one
  expandable status line per reply, preserving prose, activity details and alerts.
  Remember the choice locally and apply it to current and restored chats.
- **fix(gui)**: Remove the sidebar search box, Load more sessions button and
  pagination notice, retaining backend search and paging support.
- **fix(policy)**: Pending approvals and authorization tokens bind the policy
  snapshot's canonical SHA-256 as well as its version, because session approval
  memory can derive the same version for a different rule set. The session
  approval ledger uses one lock, so pruning an empty session can no longer drop a
  concurrently remembered approval.
- **fix(broker)**: Canonical path resolution opens a query-only handle, so locked or
  unreadable files resolve through the OS final-path API instead of the managed
  link walk.
- **refactor**: Split `ModelStepService`, `AgentToolExecutionPipeline`,
  `AgentApiClient`, `TuiTranscript` and `ChatView.AgentRun` into partial files by
  responsibility; move the test-only desktop `FileTools` facade into the Broker
  tests and make `FileReadAdapter.Execute` an internal test convenience.
- **docs**: Point broker implementation sections at the CONTEXT.md glossary instead
  of restating definitions, break up the longest paragraphs, and state in the
  permissions guide that a terminal command can read the local service token.
- **fix(harness)**: A declared check rejected before any process launched creates no obligation. Its failed
  receipt is still handled by the tool-failure guard, and a rejected rerun never replaces evidence from a
  check that ran.
- **fix(policy)**: Plan's read-only gate now covers `file_restore`, so a remembered
  allow or ask rule can no longer restore files or prompt in `plan`.
- **fix(web)**: Only 192.0.0.0/24 and 192.0.2.0/24 are treated as reserved;
  public hosts elsewhere in 192.0.0.0/16 (for example WordPress.com) are reachable.
- **fix(prompt)**: Repair double-encoded em dashes and ellipses in model-facing
  boundary markers and tool-result labels; a Python guard rejects mojibake in
  tracked sources.

- **fix(context)**: Compact historical exchanges while protecting instructions and
  current requests; enforce the 256-range cap and bounded checkpoint chunks.
- **fix(context)**: Recover provider context-window rejection using the same pin,
  finite retries and partial-text reset. Checkpoints keep referenced pinned tool
  definitions, omit unused schemas/duplicate references and shrink rejected spans.
- **perf(context)**: Remove repeated candidate rebuilding and retain bounded
  incremental active context/receipt projections. Schema v31 adds mutation fences
  and indexed lookups; encrypted originals and the v18 upgrade floor remain.
- **fix(context)**: Carry applicable checkpoints and private directory hints
  between visible root runs; retain bounded explicit English/Vietnamese user
  constraints with provenance and hide rewound intent.

- **feat(database)**: Normalize retained conversation messages and delivery receipts
  in schema v30; add paged history, session paging and FTS search without the old
  200-message retention limit. Preserve rewind indices, full-history export and
  bounded model context; migration cannot recover previously pruned messages.
- **feat(database)**: Add status, online SQLite backup with opaque key/manifest,
  verification, journaled offline restore, compaction and explicit dry-run/apply
  pruning. A profile lease prevents maintenance from racing the running Host.
- **perf(database)**: Use indexed same-run context event joins, align SQLite command
  timeouts with configured lock budgets, and remove global session read blocking.

- **fix(providers)**: Preserve Responses assistant message phases through streaming,
  durable context and native replay; continue commentary-only replies with bounded
  recovery instead of completing the task, and avoid duplicate narration.
- **perf(prompt)**: Load root domain context as digest-bound references, remove
  repeated native tool field hints, and add a concise coding quality contract.
  Apply a narrow Codex recipe only to its confirmed official native route;
  custom endpoints and unknown models retain neutral guidance.

- **fix(verification)**: Commands no longer invalidate earlier declared checks, and the original failed
  diagnostic or required check stays failed. Clarify explicit inspection intent for PowerShell reads.
- **fix(approvals)**: Show the total multi-edit count, bounded numbered excerpts
  and omitted-edit notice; preserve Unicode boundaries and full-argument binding.
- **refactor(policy)**: Share PowerShell wrapper recognition with the resolver,
  preserving exact allows, including wildcard rules, and broad deny/ask matching.
- **docs(adr)**: Reconcile ADR 0027's effective profile rules with ADRs 0028/0029.

- **fix(tui)**: Reflow long-paragraph storage segments continuously across terminal
  widths, preserving whitespace, inline styles and quote/list indentation.

- **fix(agent)**: An expected-exit mismatch is an outstanding failed check, not an immediate failure: a final
  reply is held up to three times, then the run completes with its verification state `unverified`.
  Clarify native argv/exit handling and multiline JSON edit/write arguments.
- **fix(history)**: Commit failed-run reports and their final history outbox
  atomically; delivery retains the failed state instead of rejecting the report
  with a runtime driver error.
- **fix(gui)**: Use the desktop workspace folder picker, prevent duplicate
  dialogs and treat native Cancel/close as an ordinary no-selection outcome.

- **fix(agent)**: Keep optional diagnostics and successful negative tests out of
  required verification limits; preserve checks after authority-identified
  read-only terminal completion and accept nonzero Windows signed exit codes.
- **fix(policy)**: Apply remembered command-prefix rules to current terminal
  tools; flag-first and shell-wrapper allows match complete argv, while deny/ask
  restrictions retain their broad matching and precedence.
- **refactor(runtime)**: Separate run parking/cleanup and GUI feed lifecycle
  ownership; test update scheduling/cancellation through behavior.
- **refactor(context)**: Give model output one effective paging cursor and
  align guidance with current tool identities; keep original Broker receipts.
- **test(docs)**: Link one canonical policy contract and retain semantic/link
  guards instead of requiring repeated policy wording in every guide.

- **refactor(tools)!**: Retire the legacy tool profile and public `write`, `edit`,
  `bash` bindings. Existing provider selections require an explicit supported
  profile pin; old pins fail with a named error instead of silently switching.
  Modern tools retain existing policy-family rules and the same Broker authority.


- **feat(tools)**: Pin simpler coding tool profiles per run, with explicit
  Windows terminal operations, atomic same-file multi-edit, line-based reads,
  and policy-checked multi-file unified patches. Preserve legacy run tools.
- **feat(tools)**: Add an opt-in `coding_code_v1` profile with bounded synchronous
  JavaScript tool orchestration, encrypted nested receipts, shared tool budgets,
  and conservative interruption handling. Retain all nested verification evidence
  while sending selected results to the model. No LSP or browser automation.
- **feat(benchmark)**: Add a file-creation/multi-edit workflow with a Unicode path,
  explicit process-scoped tool-profile selection and observed tool/model-step
  counts. Distinguish missing nested-call/error telemetry from measured counts.
- **fix(patch)**: Preserve CRLF and final-newline semantics and reject malformed
  hunk counts, positions and overlapping ranges.
- **fix(approvals)**: Keep patch, restore and terminal lifecycle approvals
  single-use instead of remembering a matcher that cannot bind their contents
  or opaque IDs. Preserve explicit ask rules for terminal output/stop tools.
- **fix(providers)**: Preserve cancellation when it races a provider rejection.
- **feat(search)**: Allow an explicitly configured JSON search backend with
  bounded structured results and no silent HTML fallback; retain HTML racing
  as the default mode.
- **perf(tui)**: Separate streaming Markdown projection from tool/lifecycle rendering.
  Cache settled paragraph chunks and native rows, reparse only unresolved tails,
  and preserve late Markdown closers, tab columns and bounded history during updates.

- **fix(tui)**: Preserve long assistant paragraphs as bounded native segments instead
  of clipping their tail at the per-row limit. Replace all preview segments together
  and copy them as one paragraph, retaining Unicode, Markdown styles and history bounds.

- **fix(tools)**: Clarify file creation versus editing in model guidance and repair
  hints. Keep malformed write activity labeled as Write, and explain that edit
  cannot create a file or use empty old text.

- **fix(agent)**: Separate failed exploration from declared required verification,
  bound repeated malformed arguments across changing file names, and give exact
  schema repair feedback without rewriting tool arguments.
- **fix(web)**: Reject obviously off-query search candidates and report HTTP status
  or connection errors instead of generic adapter failures.
- **fix(gui)**: Keep the terminal failure visible when a run ends without a reply.

- **fix(harness)**: Derive terminal check identity from the resolved executable, argv and cwd. Build live and
  resumed summaries from receipt-backed checks so edits alone cannot claim verified completion.
- **fix(search)**: Report files excluded by the per-file size bound as incomplete
  coverage, with explicit exclusion counts.
- **fix(providers)**: Preserve long Retry-After hints and park before an automatic
  retry would exceed the wait budget, instead of retrying before the server allows.
- **test(runtime)**: Keep the occupied-port startup test independent of existing
  listeners and give SSE deletion checks margin beyond the parked poll interval.

- **fix(harness)**: Keep declared checks outstanding across unrelated reads, compaction and restart until the
  same identity passes. Support explicitly declared negative tests without changing failed execution receipts.
- **fix(providers)**: Restore selected reasoning effort after truncation repair,
  honor bounded Retry-After with jitter, and expose attempt/effective-effort diagnostics.
- **fix(context)**: Allow one budgeted format repair for malformed checkpoints,
  retaining original history when repair fails.
- **fix(search)**: Remove the aggregate 10 MiB discovery cutoff and bound paged
  match allocation independently of offset while retaining traversal/time limits.
- **feat(benchmark)**: Validate private task fingerprints and import matched
  multi-agent cohorts with separate correctness, autonomy and telemetry completeness.
  Keep benchmark JSONL measurements separate from provider stderr diagnostics.

- **fix(cli)**: Correct confirmed CLI/TUI defects. Disabled picker rows can no longer
  be confirmed (including the empty model a no-match filter could save); the sequential
  engine prints picker options instead of calling a no-op picker; `ask_user` parks keep
  the REPL alive outside `--json`; multiline prompts render one row per source line;
  wrapped bullets keep their marker column and long words wrap instead of truncating;
  model/tool text is stripped of terminal controls; tabs are measured from the current
  row column; a park followed by a durable note detaches `agent attach`; a superseded
  model step removes only prose, not tool receipts; `/clear` resets the logical
  transcript counters; Terminal.Gui span rows repeat bullet/quote prefixes on wrapped
  continuation rows; panel and picker text from catalogs is stripped of terminal
  controls; oversized source images are rejected from their header before decoding;
  `session export` refuses a host file name that would escape its target directory;
  and RPC identifiers/error bodies follow their documented bounds.

- **style(gui)**: Add animated green Braille waves behind the startup wordmark,
  with a quiet center, a static reduced-motion frame and a plain high-contrast
  canvas. Soften the field edges, add green-to-mint depth and smooth the wave cadence.
  Add a dimmer, slower distant field and soft light from below for a subdued
  cinematic startup treatment, with a gentle, interruptible wordmark entrance.
  Stop background updates as soon as startup finishes or leaves the screen.

- **style(gui)**: Give the startup wordmark a stronger green identity and match
  the loading accent to a green-to-mint palette.

- **fix(gui)**: Center loading against the real window viewport, including when the
  shell layout is wider than its visible bounds. Keep both wordmark and status on
  that center axis; add a moving brand accent without dimming the title.

- **feat(cli)**: Prose now reflows as a paragraph. Consecutive prose lines render as one
  screen row (soft breaks join with a space) instead of one row per source line, and every
  block form — blank line, heading, list, quote, rule, fence, table, tool row, notice, end
  of turn — closes the paragraph first. The Terminal.Gui sink previews the growing
  paragraph in place and replaces it on commit; the append-only sink keeps per-line output
  because it cannot unprint.

- **style(gui)**: Replace the startup console artwork with a centered, smooth Inter
  Ru Agent wordmark, a short entrance and an animated loading accent. Honor reduced
  motion, reveal the chat as soon as its surface is ready, and keep startup errors
  visible with an Open app action. Closing the window stops all startup motion.

- **refactor(cli)**: Assistant inline Markdown is parsed by **Markdig** (CommonMark) instead
  of a hand-written scanner. Nested emphasis, escaped markers, autolinks and inline code
  keep their CommonMark boundaries; a link renders its label and drops the URL; an
  unmatched delimiter stays literal. Block classification, table layout and streaming
  holdback are unchanged.

- **feat(gui)**: Show a change summary beneath each finished assistant turn:
  unique edited files, recorded line totals, a four-file preview and an expandable
  list. Open one file or the whole turn in a read-only diff reader. Reopened chats
  restore summaries from their own run activities; failed edits are excluded and
  missing line counts stay unknown.

- **style(gui)**: Add grid, history and minimal terminal-prompt icons beside the
  Workspaces, Recents and CLI Sessions sidebar headings.

- **fix(gui)**: Keep Settings categories scrollable in narrow windows and size the
  command palette to its viewport. Improve Light-theme warning contrast and
  composer remove targets. Update session waves when Windows animation preferences
  change, preserve the current frame when reversing side-panel transitions, and
  switch the Send/Stop icon immediately with its action.

- **fix(agent)**: Retract streamed text from rejected model steps before recovery
  or failure. Tool-error retries no longer leave both the rejected summary and
  the replacement answer in GUI/TUI; earlier accepted text remains visible.

## [0.1.2-preview.1] - 2026-10-24

Preview Windows x64 Desktop and CLI release. Packages are self-contained
and unsigned; SHA256SUMS.txt provides download integrity checks.

- **fix(host)**: Cancel rereads the run after stopping tools and retries bounded
  commit conflicts, preserving a worker's terminal result and repeated-client
  cancellation instead of returning a spurious conflict during shutdown.

- **feat(cli)**: A failed tool row now carries its reason beneath it (`└ exit 1`), taken
  from the durable event's safe summary; successful tools have no such line because their
  summary is a policy class, not a result.
- **feat(cli)**: Markdown tables right-align columns whose body is numeric even when the
  separator carries no `:`, and render `:---:` as centred. Price and count columns were
  left-aligned unless the model happened to mark them.

- **fix(gui)**: Hide the left workspace-sidebar resize line, including hover and
  drag highlights, while retaining its full pointer target and keyboard resizing.

- **feat(agent)**: The agent can look at images in the workspace (ADR 0026). `read` of a `.png`, `.jpg`, `.jpeg` or `.webp` file whose bytes match returns the image to the model, up to 4 MiB and 8000 px a side, as a native image part for Anthropic Messages and OpenAI Responses and as a following user message for Chat Completions. Only runs whose pinned model accepts image input (catalog declaration, then the name check) get images; other runs fail with `image_unsupported_by_model`, and oversized or malformed images fail by name. Images are stored encrypted for the model only; the newest four of a run go with each request.

- **fix(security)**: "Always allow" on an MCP `list_tools` approval no longer allows every tool on that server. The first `mcp` release saved such a rule with an empty argument pattern, which matched every `call`; the rule now records the op first (`list_tools`, or `call` and the tool), and server and tool names that could act as rule wildcards are refused.

- **feat(agent)**: MCP servers (ADR 0025). Declare stdio servers in `~/.ru/mcp.json` (credentials by Windows Credential Manager entry name) and the agent gets one `mcp` tool: `list_servers`, `list_tools` and `call`. The Broker starts each server once per Host inside a kill-on-close job object; calls are bounded, text-only, untrusted and redacted. Starting or calling a server asks in Standard (`mcp_call_requires_approval`, "Always allow" remembers one server and tool), is denied in Plan and runs in Full Access. Workspace files never declare servers, and subagents do not get the tool.

- **fix(security)**: A workspace's own `Stop` hook no longer runs when the run finished without the workspace being trusted. Declining (or letting expire) the trust prompt finishes the run, and the first release of Stop hooks then ran the cloned repository's `.ru\hooks.json` command at exactly that moment. Trust is now read when the hook fires; an untrusted workspace or a failed lookup runs only the user's own Stop hooks, from the profile folder.
- **fix(gui)**: A retained run without a live tool gateway now reports unavailable
  background-task status without endlessly promising retries after completion.
  Known running tasks remain visible and continue refreshing.

- **fix(cli)**: Host bookkeeping events no longer print as feed rows. `run.note_added`
  (runtime-context snapshots, compaction checkpoints, recovery notes, subagent
  inbox/apply records), `context.compacted` and `input.requested` used to fall through to
  the unknown-event fallback and appear as `[seq] run.note_added: runtime_context_snapshot`;
  every such row also closed the tool block, so the feed summary disappeared and the
  tools looked like scattered lines. They are now silent (debug log only); the approval
  and compaction paths keep their own, readable notices.

- **feat(cli)**: The transcript feed reads as a block instead of a log. Consecutive tool
  calls are indented together and close with a summary (`4 tools · 9.6s`, marked `✗` when
  one failed); each tool row orders outcome glyph, muted name, brightest target and
  receding metrics with a unit that follows the tool (`132 lines`, `3 matches`, `+18 −2`,
  `1.2s`); notices keep the dim bullet and paint their message in its own tone; fenced
  code prints at ink weight behind a dim gutter; and the live row shares the tool row's
  two-cell indent so it settles in place. The summary trails the block because terminal
  output is append-only in both sinks.

- **fix(broker)**: Skill bodies now use handle-based hard-link checks. Run cancellation
  revokes the current lease and covers tools registering concurrently; revoking folder
  grants still permits subsequent approval requests. Terminal approvals bind the resolved
  executable and cwd, and dispatch uses that same canonical command intent.
- **fix(host)**: Provider snapshot loads share work per run without blocking unrelated
  runs or cached reads. Subagent apply/inspection operations serialize per root run
  instead of across all workspaces.
- **fix(clients)**: TUI shutdown retains pending run creation through acknowledgement
  and cancellation settlement. Settings disables provider editing while Back saves and
  reloads. Public Host startup preserves caller cancellation. The TypeScript SDK can
  launch Windows batch paths containing spaces and rejects unsafe batch arguments.
- **fix(import)**: OpenCode SQLite import reads the v1 scalar session columns and
  validates the schema; unsupported database layouts return a named failure.

- **refactor(cli)**: Terminal.Gui is the only interactive terminal engine. The
  append-only path is now a printer: cursor tracking, sticky footer, live-row repaint,
  resize rebuild and the three-row composer were unreachable in production (the CLI
  suppressed repaints unconditionally), so they and their tests are gone. The fallback
  still prints the same transcript rows, panels and colours; nothing visible to the
  interactive terminal changed.

- **fix(tui)**: The terminal text layer is now one engine for both sinks. Measurement,
  wrapping and rune decoding live in `TuiText`; the Terminal.Gui importer and the
  append-only writer no longer carry their own width table, rune decoder or escape
  skipper. Common emoji (🚀, ✅, ⚡, ⭐) measure two cells instead of one, tabs advance to
  the shared 8-column stops, and an unpaired UTF-16 surrogate is rendered as U+FFFD
  instead of throwing: `char.ConvertToUtf32` used to abort the turn from inside the paint
  path whenever a 500-character summary or a `[..^1]` hint trim split a pair.
- **fix(cli)**: `agent chat --json` no longer writes to stdout through the transcript
  renderer. A turn used to emit a blank line (and, on completion, the human footer and
  the "no text arrived" notice) into the NDJSON stream; the renderer now paints into a
  null sink while still tracking streamed text for recovery. The stdout-purity test no
  longer strips empty lines, and a completed-turn case covers it.
- **fix(cli)**: SGR colours outside the valid range (`38;5;300`, `38;2;999;0;0`, negative
  operands) are clamped or fall back to the default ink. They used to reach Terminal.Gui's
  `Color` constructor and throw `OverflowException`/`ArgumentOutOfRangeException` from
  inside the transcript import, aborting the frame.
- **fix(cli)**: `agent run`/`agent attach` no longer print a 200-character prefix of a
  transient frame. The preview carried raw model prose, and its forbidden-field guard was
  a substring match that also redacted ordinary sentences quoting a field name; transient
  frames now report only their type and byte count.
- **fix(cli)**: `agent policy import` rolls back the rules it already created when a later
  rule fails, and names any rule the rollback could not remove. It used to leave a partial
  policy the operator never confirmed.
- **fix(cli)**: `agent session export/import` validate the session id, harness name, file
  and output paths and reject duplicate switches, like every other parser. `run` and `chat`
  now share one option parser instead of two drifting copies.
- **fix(tui)**: A completed streaming row that has become a markdown table is rebuilt
  instead of appended twice, scrolling down at the tail no longer raises the "new output"
  hint, ctrl+o retained rows are replaced per affordance and capped at 16,000 units, and
  the append-only history honours the documented 200,000-character budget and 16,000-unit
  line cap. The live row says "Writing response" in both engines.
- **fix(cli)**: A refused composer submission now distinguishes an oversized prompt from a
  command carrying attachments, the queue releases temp files outside its lock, and a
  clipboard read abandoned after its 5-second join deletes the temp PNG it produced.

- **feat(providers)**: New Anthropic runs reserve up to 32,000 output tokens instead of 8,192 when the model's output limit (registry or Models.dev `limit.output`) and its context window are known, held to a quarter of the window. Thinking and large `write` calls no longer run out of room at 8,192; models with an unpublished limit keep 8,192, and existing pins keep the value they were pinned with.

- **feat(agent)**: Two run-level hook events. `UserPromptSubmit` runs before a run is created and can refuse the prompt (exit 2 → HTTP 422 `prompt_blocked_by_hook`, no run written); before a workspace is trusted only the user's own hooks run, from the profile folder. `Stop` runs once when a run finishes and only observes it.
- **fix(backend)**: Startup recovery no longer treats a run this Host has just created as orphaned. The sweep can start after the first run of a new Host is already driving, and it failed such a run as `recovery_pre_dispatch` or committed under its first step.

- **fix(security)**: The model can no longer write `.ru\hooks.json` (or `.ru\mcp.json`) with its file tools in Plan or Standard. A hook's command runs around later tool calls without terminal policy, so a hook file the agent wrote could run commands that explicit deny/ask rules or external-folder approvals refuse. Full Access is unchanged; the protected-path catalog is now version 3.

- **perf(agent)**: Requests to the first-party Anthropic API ask for prompt caching, so each step of a run reads the unchanged history from cache instead of paying full input price for it again. Anthropic-compatible gateways are unchanged.
- **perf(backend)**: A run waiting on an approval card no longer costs the Host work while it waits. The runtime loop rebuilt its coordinator and gateway and rewrote the workspace lease four times a second; measured on an isolated Host this was about 17% of a core and 23 disk writes per second (≈230 MB/hour of WAL), now no writes. The loop also idles at one poll per second when every run waits for the user.
- **perf(backend)**: New runs, trust, approvals, answers and finished steps wake the runtime loop and the run's event streams instead of waiting for the next poll. On an isolated Host with an instant scripted model, trust-to-approval-card fell from 957 ms to about 300 ms and approve-to-done from 312–468 ms to about 270 ms; a warm run completes in about 110 ms.
- **fix(backend)**: Up to sixteen runs (previously four) are driven at once, so long terminal commands in four sessions no longer stall every other session and subagent; model calls keep their own bound. A run waiting for a slot is logged, and a server-side failure that closes an event stream is now logged instead of swallowed.

- **feat(gui)**: Redesign the context popup with a compact usage header, segmented bar and separate System prompt, Tool definitions and Messages estimates from the prepared request. Restore saved breakdowns with their originating run; explicitly show unknown values for older chats.

- **fix(gui)**: Keep the workspace sidebar between 220 and 360 px for pointer and keyboard resizing across window sizes. Replace the miniature icon rail with complete hide/show that restores the previous width; clean up resize capture on interruption.
- **refactor(gui)**: Remove workspace sidebar search/current-group filtering and the Starry Night theme, painting and animation. Existing Starry Night preferences open in Dark.
- **feat(gui)**: Models settings opens on a provider overview with separate Add Provider and Add custom Provider actions. Saved providers have an Edit action; credentials and connection checks open in an inline editor with Back navigation.
- **feat(gui)**: Click a workspace file to open a read-only Preview tab, with fullscreen support. Render Word, PowerPoint and Excel through installed Windows preview handlers; render PDF pages, images, Markdown and source text locally. Missing renderers, unsupported formats and oversized files show explicit errors.
- **fix(gui)**: Keep last known background tasks through refresh failures and retry with backoff. Show subagent refresh failures and preparation/unavailable counts in the card, reader and accessible labels. Make panel resizing keyboard-accessible and end pointer resizing on release, cancellation, capture loss or hiding.
- **fix(gui)**: Remove the redundant "Effort" caption beside the composer's reasoning selection.

- **fix(gui)**: Declining workspace trust no longer loses the message (B7). The Host accepts a run before asking for trust and the composer empties on acceptance, so a declined run took the text with it; it now comes back to the composer with its attachments and a note that the run did not start. Text typed since is never overwritten.
- **feat(gui)**: Settings gains **Approval rules**, listing the rules saved with Always allow (global and per workspace the user has chats in) with Remove, which only narrows what runs without asking, and **Keyboard shortcuts**, the same list as the Ctrl+/ sheet.
- **feat(gui)**: The empty chat links to Models & Providers while no model is chosen, and the composer shows a read-only **Full Access** notice while that preset is active. Both are owner-approved additions to the minimal empty state and the "no permission control in the composer" rule.

- **style(gui)**: The transcript has a hierarchy: settled activity rows recede to the muted tone so the agent's reply reads first, rows that need the user stay ink and italic, failures stay red. The question card leads with the question, the composer labels its reasoning control ("Effort"), the side card's Subagents and Background tasks rows share the Changes row's icon-title-state shape with one wording ("No background tasks"), the sidebar says "CLI SESSIONS" and explains an empty WORKSPACES section, and Settings describes the permission preset.

- **feat(gui)**: Command palette (Ctrl+K) for keyboard-first work: new chat, focus the message box, choose model, stop the run, side panel, Settings pages, updates, theme, permission preset and every session by title or workspace. Commands call the same handlers as their buttons; a permission change takes the Settings path and Full Access still asks to confirm before the next turn.
- **feat(gui)**: Keyboard shortcuts Ctrl+L (message box), Ctrl+J (side panel), Ctrl+, (Settings) and Ctrl+/ (shortcuts sheet), listed with the existing ones in one catalog that the palette and the sheet both read. Ctrl+K, Ctrl+L and Ctrl+J are left to the integrated terminal while it has focus.

- **fix(gui)**: A new profile can enter a provider key. The Host's default (`OpenAI`) has no picker or key row, so a fresh install showed no key box and a false "could not reach the provider" network error. A keyless legacy choice now reads as unset and resolves to a catalog provider with its key box; a stored OpenAI or Anthropic key keeps working. A provider without a key now says to add one instead of blaming the network (timeouts, rate limits and unreadable answers keep their own messages), and saving a key for the provider on screen also stores that provider, so the chat stops reporting the old default's missing key.
- **fix(gui)**: The workspace-trust prompt names the folder being trusted (from the Host's session record or the exact path sent for the run) and says plainly when that folder is a drive root or the user profile. The default workspace rule is unchanged.
- **fix(gui)**: Waiting rows in the activity feed say what the run needs ("Waiting for your answer", "Waiting for your approval", "Waiting for workspace trust") instead of showing raw codes such as `input_required`; explained codes move to the tooltip and unknown codes stay visible.
- **fix(gui)**: The side card follows a session's title once its first prompt names it, the task shelf no longer shows behind an approval or question card, and the dead application-resource registration of transcript typography (which failed on every launch) is removed.

- **fix(agent)**: A compaction summary can no longer close or reopen its own `[context_compaction … untrusted=true]` frame. Frame markers inside the summarized history or the model checkpoint are neutralized, so text after a forged `[/context_compaction]` stays inside the untrusted block.

- **fix(agent)**: Preserve nested instruction discovery through compaction and restart in image/text-selection runs using original encrypted file receipts. Prefer existing instruction files nearest to touched paths so empty ancestors cannot hide the applicable `AGENTS.md`.

- **feat(agent)**: Generate validated structured checkpoints with the pinned model, reserve auxiliary-call budgets and record reported usage. Retain recent exchanges and original receipts; failed or incomplete checkpoints return named errors.
- **feat(agent)**: Refresh nested `AGENTS.md` guidance after successful structured file operations, including changes/removals and bounded scope continuity across restart/compaction. Directory guidance never grants execution authority.
- **perf(agent)**: Bound unstructured model-visible tool logs with head/tail excerpts, use guarded provider-usage anchors for native text estimates, and emit tool-specific prompt guidance only for advertised capabilities.

- **perf(agent)**: Refill read-only tool slots as calls complete while preserving the concurrency bound, ordered receipts, mutation barriers and cleanup/reconciliation. Cache bounded parsed context rows in Host memory with current-key and complete encrypted-row checks; compactions and current work state still come from storage.
- **feat(diagnostics)**: Add content-free phase/first-output timings and Host cache counters, plus a credential-free 16/32/60-step continuation benchmark and CI request-prefix/latency gate. Provider latency and GUI rendering remain separate measurements.

- **perf(agent)**: Preserve the stable prefix of native model requests. Prepared text steps commit changed runtime/workflow snapshots as encrypted model-only history before dispatch and reuse unchanged snapshots after restart. Tool-result continuations preserve prior messages without adding a synthetic prompt. Images and larger context keep the bounded late-context projection; warnings, receipt hashes, provider pins and request-size accounting remain in force.
- **fix(usage)**: Recognize DeepSeek cache hit/miss counts and distinguish inclusive Chat/Responses input from disjoint Messages buckets. Session usage sums every reported step in the newest eight runs while keeping the context peak separate, displays a token-weighted cache hit with coverage, and avoids double-charging cached input or assigning prices to ambiguous legacy cache reports.
- **fix(providers)**: New official DeepSeek Chat selections pin full reasoning replay for tool continuations. Full reasoning stays in the encrypted private continuation and is restored only for the exact model and tool batch; display excerpts, existing selections and unknown gateways retain their previous behavior.

- **fix(tui)**: Size read-only report popups to their wrapped content instead of a nearly full-height opaque view, preserving the transcript and composer outside the card. Long reports remain scrollable; resized and replaced content remeasures its bounds.

- **feat(tui)**: Choose permissions with `/preset [plan|standard|full_access]` inside Ru. Full Access requires a separate explicit confirmation; changes apply to new turns through the existing policy/snapshot path and are refused while a run is retained or the queue is busy. Native status/help reports omit nested text borders and fit the document width so borders do not wrap into separate lines in the panel or history.

- **fix(cli)**: The repository's `ru` launcher prefers the standalone CLI publish over the desktop's flat package, so rebuilding the CLI does not leave `ru` opening an older desktop copy.

- **fix(tui)**: Import legacy report output as visible text before drawing `/status`, `/help` and other document panels, so ANSI colour sequences do not appear as text. Wrap to the card's actual label width to preserve long-line characters.

- **fix(tui)**: Show pending images as `[image 1] [image 2]` in the composer, including during an active run. Keep failed-send images visibly marked for `/retry`, retain image payloads, and report clipboard image decode/limit failures in the live status row.

- **fix(gui)**: The composer empties as soon as the Host accepts a sent turn instead of when the run ends or parks. Before, the sent text stayed in the box for the whole run, and Enter during the run queued it again with whatever was typed after it (sending "slow run" and then typing "follow up" queued "slow runfollow up"). A send that is never accepted (declined Full Access, a run already in hand, a failure) still keeps its text, and text typed before acceptance is still left alone.
- **refactor(gui)**: The window shell's startup, Host status line, reconnect and health, navigation, Settings ↔ chat preset and theme sync, and the title bar's update and side-panel entries move into `ShellViewModel`; `MainWindow` keeps windowing, composition, dialogs and animation. Two quick settings saves no longer let the older provider-selection reload overwrite the newer one; a Host that dies during a failed start still leaves the failure on screen and is not reconnected.
- **refactor(gui)**: The chat's permission preset, its stored-version cache, stored-preset adoption and the Full Access carry rule move into `SessionPresetViewModel`, with behavioral tests in place of source checks.
- **refactor(gui)**: The composer's attachments, per-session drafts, turn queue and effective prompt move into `ChatComposerViewModel`; the queue strip's header and Send now are bound to it.
- **refactor(gui)**: The chat's model picker and reasoning selection move into `ChatModelPickerViewModel`, and the composer's run surface (status, Stop, send/stop face, approval and question cards, workspace-trust guard) into `AgentRunPanelViewModel`. Focus moves to an approval or question card once per new prompt, as before.
- **refactor(gui)**: The sidebar's sessions, workspace groups, search, drafts and delete flow move into `SessionSidebarViewModel`; `MainWindow` keeps native selection, drag visuals and dialogs.
- **refactor(gui)**: Settings is driven by a `SettingsViewModel` (CommunityToolkit.Mvvm) bound with `x:Bind`; the view keeps only rendering, flyouts and measurement. A stored legacy provider such as `openai` is now named in the picker instead of showing the label of whichever row was rebuilt last.
- **fix(gui)**: Deleting a chat removes its sidebar row as soon as the Host confirms the delete. The follow-up list refresh now supersedes a sidebar poll already in flight; previously that poll's pre-delete list was applied and the row stayed until the next poll, about three seconds later.
- **perf(storage)**: The Harness key store reuses the loaded key while the key file is unchanged instead of rewriting three ACLs and calling DPAPI on every fetch. `GET /sessions` on a 294-session profile dropped from 1.4–2.2 s to about 60 ms. A missing or replaced key file still takes the full path, so a lost key keeps failing as `harness_key_missing`.
- **fix(cli)**: Finish porting the slash-command simplification and render-latency changes into the extracted chat session. `/attach`, `/attachments`, `/paste`, `/detach`, `/continue` and `/quit` now report `unknown_command` instead of still executing; Continue resumes only the tracked parked run; header title reads use their 250 ms bound and turn-end assistant payloads are read concurrently.
- **fix(rpc)**: The stdio JSON-RPC bridge ignores one UTF-8 byte order mark at the start of its input, so clients such as Windows PowerShell 5.1 that emit a preamble on redirected stdin no longer fail the first frame with a parse error.
- **refactor(broker)!**: Remove the unused Broker v1 `tool_request`/`approval_response` runtime envelope entry point (`ExecuteLegacyAsync`). It had no product caller; authenticated v2 execution through `IToolGateway` is unchanged.
- **refactor(storage)!**: Consolidate unreleased Harness migrations into the atomic v18-to-v29 upgrade. The released v18 schema is now the compatibility floor; older development databases are refused as `harness_schema_incompatible` without deleting or reinterpreting their records. Existing v19–v28 development profiles still upgrade. Fresh installs and upgrades share the same released baseline and ordered migration catalog.
- **fix(host)**: Require security collaborators for trust, policy snapshots, reconciliation and execution composition. Missing dependencies fail construction instead of silently omitting checks. Runtime failures use structured diagnostics; expected settings-read failures report a safe budget-fallback warning without recording settings values.
- **build(deps)**: Centralize NuGet package versions, align Microsoft.Extensions on 10.0.11, audit GUI dependencies in CI and enforce C# GUI warnings as errors. Flat-package assembly identity checks reject conflicting shared dependencies before copying.
- **refactor(gui)**: Move settings, attachment/model selection, history actions, feed state and sidebar decisions into WinUI-independent presenters with behavioral tests. Keep HTTP/SSE ownership in the run controller and preserve session-switch and stale-load protections.
- **fix(host)**: Dispose provider snapshots, diagnostic writes and mutex leases asynchronously; bound synchronous shutdown waits and retain resources until admitted work finishes.

- **fix(host)**: Bind the managed Public Host to an available loopback port by default and publish the actual address after Kestrel starts. GUI and CLI clients serialize startup by profile and continue to honor explicit bind URLs.

- **fix(harness)**: The workspace change journal no longer grows without bound. It had reached 193 MB of a 226 MB database (85%), most of it the Ru database's own write-ahead log and other tools' SQLite files captured in full on every change. The run-start baseline now skips files that churn on their own (database files and their `-wal`/`-shm`/`-journal` companions, `.log`/`.tmp`/`.lock`, and `.git`, `node_modules`, `__pycache__`, `.vs` folders, plus the Ru profile) and keeps previous content only up to 1 MiB (larger files keep their hash). A new `WorkspaceJournalRetentionService` removes settled entries older than 14 days and trims each workspace to 64 MiB of retained content, shortly after start and every six hours; the file itself is not shrunk.

- **feat(agent)**: Carry a bounded, encrypted handoff of recent root-run work into the next turn in the same conversation/workspace, including tool results recorded before Stop without a final reply. Model changes still apply to new runs; historical calls are context only, omitted details remain explicit, and approvals or private provider state are not inherited.
- **perf(tui)**: Give optional session-title reads a 250 ms cancellation deadline so a stalled header refresh cannot consume the normal HTTP timeout while finishing a turn.

- **fix(tui)**: Reopened sessions and `/follow` recognize parents waiting for subagents as active runs, retaining the durable cursor without creating, continuing or cancelling another run.

- **perf(tui)**: Read up to four durable assistant payloads concurrently at turn completion, retaining step order and payload types and cancelling the remaining reads on error or interruption.

- **perf(tui)**: Reuse unchanged transcript row layouts while streaming pipe rows or keeping tool details expanded. Cached wraps follow viewport width and paint and are released with evicted text or `/clear`.

- **fix(gui)**: Preserve saved provider keys when a replacement is rejected or cannot be verified. Use an authenticated candidate-validation route and commit only after its catalog check, without changing model/provider selection or falling back on older Hosts.
- **fix(gui)**: Dismiss Settings dropdowns before their owner on Escape, stack settings earlier at intermediate window widths, keep session actions visible for keyboard focus/open menus, and expose names/selected status for transcript-size choices.

- **fix(agent)**: Permit a final answer from a native `web_fetch` batch with readable sources and only `web_content_empty` failures. Require exact call/receipt bindings and no possible side effects; other failures retain normal verification guards.

- **fix(agent)**: Allow the main agent to repeat a successful, read-only `agent_wait` timeout while subagents are still working. Match the exact native call and receipt identity; keep other repeated actions guarded and preserve run/family budgets.

- **fix(agent)**: Keep subagents running after harness recovery suppresses a model reply. Inbox boundary checks inspect model-visible history without reading audit-only prose; unfinished native calls and missing payloads still block delivery or fail closed. Clarify the existing 60-second maximum for each `agent_wait` call.

- **fix(agent)**: Keep pre-allocation subagent Git failures from incorrectly pausing the parent for write reconciliation; release only the exact unused reservation with live Broker proof. Report repository-root/HEAD failures separately and guide research/web tasks to read-only review, which does not require Git.

- **perf(tools)**: `grep` drops plain files that cannot match `file_glob` before per-entry path resolution, so a search over a tree with large build output no longer exhausts the 5-second traversal budget with no results (about 5 s and zero files scanned to under 1 s for 1,444 files on this repository). Recursive `grep` also skips `.git`, `node_modules`, `__pycache__`, and `bin`/`obj` beside a project file (`*.csproj`, `*.fsproj`, `*.vbproj`, `package.json`); naming such a directory as `path` still searches it.

- **feat(cli)**: Add custom slash commands from `.ru/commands/<name>.md` (workspace) and `~/.ru/commands/<name>.md`, with `$ARGUMENTS` substitution. Templates expand to an ordinary prompt and confer no execution authority.

- **feat(agent)**: After a reply is cut off by the output limit, retry at the lowest reasoning effort the model offers (taken from the provider catalog; no change for models without effort levels and no change to saved settings). In a live trial with a free reasoning model, 4 of 7 hard tasks that previously always ended in `model_output_truncated` completed after one truncation.

- **feat(agent)**: `RU_REASONING_EFFORT` selects the reasoning effort for new runs of one Host process without editing saved settings (benchmarks and CI). A model without that level fails the run with `reasoning_unsupported`.

- **fix(harness)**: Bound output-truncation recovery by notes issued in a row instead of per run, so a long task that recovers and is cut off again much later keeps going; the 24-note per-run cap still applies.

- **fix(harness)**: Allow 3 empty-reply and 3 output-truncation recovery notes (was 2 each) under a 24-note per-run cap (was 12), and tell the model to keep reasoning brief and call a tool early after a truncated reply.

- **test(repo)**: Looser guards. Dropped `tests/test_guidance_route_counts.py` and the route/tool counts in `AGENTS.md`, `CONTEXT.md`, `CONTRIBUTING.md`, `build.bat` and the "thirteen tools" wording (the counts had already drifted from the catalog); `public-route-contract.json` stays the only source and is still checked against the `Map*` calls. The Phase 1 golden test no longer pins the whole-prompt and per-block SHA-256 values (it compares the block set and order), and the subagent contract test no longer pins the catalog size, so editing the prompt or adding a tool no longer means rewriting a fixture or a number.
- **docs(guide)**: A user-guide layer under `docs/guide/`: install, connect a provider and run a first task, permissions and approvals, using the terminal UI, teaching Ru (instructions, skills, custom commands, hooks), subagents, and troubleshooting. The site menu now reads Get started, Use Ru, Reference, How it works, Quality, Contributing and Decisions, so a new visitor meets guides first and the implementation notes (for example the models.dev provider-list contract) sit under Reference. GitHub alert blockquotes in the Markdown render as hazard plates on the site.
- **style(docs)**: The documentation site is redesigned as a service manual. Numbered chapters (the same `2-4` numbers in the rail, each page's plate line and a generated contents list), a cover with the install procedure and the no-sandbox warning in the first screen, NOTE / CAUTION / WARNING plates, tick-off procedure steps, specification tables, dark by default with a daylight mode, Ru green as the only brand ink. All text pairs were computed against WCAG AA. Product and visual records live in `docs-site/PRODUCT.md` and `docs-site/DESIGN.md`.
- **feat(docs)**: Documentation site. `docs-site/build.py` stages the README, `docs/` and a few package READMEs (keeping the repository layout, rewriting links that leave the set into GitHub links) and builds them with MkDocs Material; `.github/workflows/docs.yml` deploys it to GitHub Pages on a push to `dev` that touches a published document. Pages has to be enabled once in the repository settings. `docs/plans` and `docs/superpowers` are never published.
- **feat(prompt)**: User-wide guidance and one skill-root list. An optional `~/.ru/AGENTS.md` is read before the workspace files (new `User` origin with its own boundary line; a missing file is silent, a link leaving `~/.ru` is refused). Skills are now also found in `<workspace>/.agents/skills` and `~/.ru/skills`. The prompt listing, the `skill` tool and `/skills` used to keep four separate root lists that disagreed (`RU_SKILLS_ROOT` and `%LOCALAPPDATA%\Ru\skills` were missing from some); `RuAgent.Protocol.SkillRoots` is now the only list, workspace first. Other tools' folders such as `~/.agents/skills` are deliberately not read, so a large global skill library cannot inflate every prompt.
- **refactor(prompt)**: Removed the dead `mood` and `hardware` runtime sections (left over from the removed media features; nothing ever set them). `PromptRuntimeContext` now takes only its references.
- **refactor(cli)**: `ChatAsync` was one 2,580-line method of closures. The chat state and handlers now live in the private `ChatSession` class, split by concern into `ChatSession.{Attachments,Approvals,Header,Follow,Sessions,Prompt,TerminalGui}.cs`; `ChatAsync` only validates, builds the bootstrap context and runs the session. Bodies are unchanged and all 1,628 CLI tests pass. The five independent frame handlers of `FollowRunAsync` (step payloads, token usage, context estimate, subagent hints, compaction) are their own methods in `ChatSession.Frames.cs`.
- **feat(tui)**: Live subagent strip. The Terminal.Gui header shows the root's children right-aligned on the workspace row (`◐` running, `◇` waiting, `✓` finished, `✗` failed, `○` stopped) and the transcript gets one line per child transition; sequential chat prints the same lines, `--json` stays silent. Driven by the existing `subagent.changed` hints (`AgentSubagentChangeModel`, `SubagentLiveTracker`); no Host change.
- **feat(diagnostics)**: Structured logs gain `exception_site`, the throwing type and method (for example `Ns.Type.Method`), so an unexplained failure such as a rare `runtime_drive_failed` can be located without `RU_DRIVE_FAILURE_DIAGNOSTIC`; messages and stack text are still never recorded.
- **fix(diagnostics)**: Record the exception type bucket (`invalid_operation`, `invalid_argument`, `invalid_data`, `not_supported`, `key_not_found`, `null_reference`, `object_disposed`, `out_of_range`) instead of `unknown` in structured logs; messages and stacks are still never recorded.

- **feat(agent)**: Add `PreToolUse`/`PostToolUse` hooks from `~/.ru/hooks.json` and `<workspace>/.ru/hooks.json`. Exit code 2 from a PreToolUse hook rejects the call (`hook_blocked`) before approval; other failures never block. See agent-tools.md.

- **fix(terminal)**: Ignore credential-named environment values shorter than 8 characters as redaction seeds, so flag-like values (`1`, `false`) no longer corrupt command output.

- **fix(agent)**: Report an external workspace change again when journaling it failed, instead of suppressing the identical content; accept an empty journaled file and the zero-hash missing-file marker when restoring a workspace change; keep the watcher timer from terminating the Host on unsupported-path errors.

- **fix(security)**: Keep guarded Windows directory names stable while their handles are held; deny operations if the required directory handle cannot be obtained.

- **fix(sessions)**: Report successful artifact cleanup on deletion retry when the conversation is confirmed missing; keep cleanup failures pending and report primary storage failures without claiming deletion succeeded.

- **feat(agent)**: Add bounded coding and read-only review subagents with private coding worktrees, durable follow-ups/results, shared budgets, Stop/recovery and guarded apply through Broker. Expose read-only HTTP/RPC/SDK, CLI `/subagents` and a WinUI task tree with result paging/export; only the main agent controls children. Inherit the exact parent model by default. Another model requires an explicit user prompt and availability in a signed-in provider catalog; report unavailable requests without fallback. Retire role-model settings and queued user applies while preserving uncertain-write reconciliation.
- **feat(gui)**: Move subagents into the session summary and a dedicated side-panel tab. Add stable branch glyphs, Working/Needs attention/Finished groups, explicit Stopped labels, and a read-only Markdown result reader with version selection/export. Narrow windows open the same reader from a compact Subagents button. Refine the detail reader with a compact header, secondary details/export in `…`, and version selection only when multiple results exist; keep the expanded reader above the chat composer.
- **fix(gui)**: Restore subagent results when reopening a completed conversation and retain them after Stop releases the controller. Keep the tree read-only across active and ended roots.

- **fix(agent)**: Keep already queued filesystem watcher notifications safe after watcher disposal, preventing a shutdown race from crashing the Host.

- **refactor(tui)**: Remove `/attach`, `/attachments`, `/paste`, `/detach`, `/continue` and the duplicate `/quit` from chat dispatch, help and command discovery. Keep `/exit`, clipboard/drop attachments and typed `Continue`. Escape dismisses overlays or interrupts an active turn without exiting the chat; idle Escape preserves the draft.
- **refactor(tui)**: Send Markdown previews, completed prose, recovered replies, activities, notices and turn outcomes to Terminal.Gui as semantic rows and styled runs. The interactive transcript no longer formats these through ANSI text or infers their role from glyphs. Keep the existing controls, palette, code gutters, scrolling, input and plain/JSON output; retain TextWriter import compatibility for reports and diagnostics.
- **fix(tui)**: Preserve data colours when replacing a streamed preview and keep painted prefixes when plain text extends the same row. Recover assistant text by payload kind instead of guessing from JSON keys, so valid JSON answers remain visible.
- **fix(tui)**: Use Terminal.Gui's .NET console driver on Windows to preserve emoji across fragmented input. Route bracketed paste to the active palette, secret prompt or composer, with draft and modal boundaries intact.
- **fix(cli)**: Detach `run` and `attach` with exit 2 when a run parks, leaving it available for explicit Continue or cancel. Add `/release [run-id]` for parked runs in the current chat session, and explain when Continue hits the same blocker again.
- **fix(agent)**: Distinguish explicit HTTP 429 account quota errors from transient throttling in both OpenAI adapters. Quota exhaustion parks immediately without automatic retries; restore credits or limits before Continue. Zero remaining-request headers alone do not establish exhausted quota.
- **fix(tui)**: Make Ctrl+V paste work in Windows Terminal: the terminal consumes the key and replays the clipboard as a bracketed paste, which now routes to the composer editor instead of being dropped by Terminal.Gui's focus-based paste dispatch. Ctrl+Shift+V remains an explicit clipboard path, clipboard reads retry a briefly busy clipboard, and attachment and paste outcomes report through the hint row while the TUI is live.
- **feat(tui)**: Deterministic data tone in prose and rendered tables: comma-grouped numbers (`140,600`) tint blue and file-path-like tokens (`build.bat`, `CHANGELOG.md`) tint violet, no matter what the model emphasizes. Painted runs (bold, code, headings, fences) pass through untouched; dates, plain decimals and other numbers stay plain to avoid noise.
- **feat(tui)**: Paint markdown in the Terminal.Gui chat transcript. The classic renderer's palette escapes now arrive as per-run attributes instead of being stripped at the bridge: bold (bright), inline code (green) and headings (yellow) keep their colour in `agent chat`'s TG mode, fenced code keeps its syntax colours and the line-number gutter, and painted notices keep their tone. Colourless output is byte-for-byte unchanged.
- **fix(tui)**: Keep markdown paint when a turn's reply is reconciled or recovered: `ReplaceAssistantTurnAsync` parses the renderer's rows into spans instead of stripping them, so replacement rows keep bold, inline code and heading colours.
- **fix(agent)**: Filter step records out of reply recovery: a tool-calls-only step stores its JSON record (`text:null` with `tool_calls`), and the turn-end recovery no longer prints those raw records into the transcript as if they were the reply.
- **fix(security)**: Require native Windows workspace identity instead of falling back to a path hash when lookup fails. Preserve explicit ask rules ahead of external folder grants and Full Access defaults.
- **fix(agent)**: Share the external-change baseline and watcher across simultaneous runs in one workspace; keep journaling until the last drive leaves and prevent retired callbacks from changing a replacement baseline.
- **fix(sdk)**: Bound event buffering by count and UTF-8 bytes, detach on overflow with a replay sequence, and reject malformed or oversized RPC frames before dispatch without uncaught handler errors.
- **feat(gui)**: Show a cyan–violet color wave on running session names in the sidebar, including background sessions. Read activity in one bounded query during the existing session poll; update titles without rebuilding rows, stop waves on unload/completion, and use a static accessible tint when Windows animations are disabled. A locked or unreadable harness database leaves the marks off instead of failing the session list.
- **feat(agent)**: Always allow different sessions to run in the same workspace, in GUI and CLI, while keeping one active run per session and independent permissions. New workspaces use shared coordination with up to 32 runtime memberships; schema v19 upgrades existing exclusive/single-slot workspaces without stopping or rewriting their runs. Workspace policy updates cannot disable parallel mode. Busy conflicts name the session, not the workspace, in CLI and GUI copy; the compatible `409 workspace_busy` code and its blocking-run fields are unchanged.
- **feat(agent)**: Make `full_access` literally full: structured protected paths (harness key/database files, runtime descriptors, and `RU_PROTECTED_PATHS` entries) are allowed like any other target in that preset and stay denied in `plan` and `standard`. Hard-invalid requests remain denied in every preset, and the preset is still gated by the GUI confirmation or `--confirm-full-access`.
- **feat(gui)**: Re-ask workspace trust with a one-click "Trust this workspace again?" prompt when a folder returns a changed identity (moved, recreated, or changed root files) after a previous approval. Last-approved hashes live in one bounded local file that only picks the prompt copy; the Host remains the trust authority and a rejected approval is never recorded as trusted.
- **feat(cli)**: Name both recovery options in the `workspace_trust_required` notice and re-approve a moved or recreated identity with the same one-step `--trust-workspace` flag, so unattended runs recover without editing the command.
- **fix(gui)**: Default new work to the parent of Ru's application root while keeping backend discovery, explicit workspaces and existing sessions unchanged. Hide installer-owned files in the Files tree using `ru-files.lst`; retain user files and mixed subfolders instead of filtering binary extensions.
- **fix(gui)**: Position opened sessions at the latest message and anchor the real final row as nested activity layouts settle. Keep automatic follow unanimated so obsolete native scroll animations cannot move a replacement transcript. Release the anchor on reader input and resume only at the actual bottom.
- **fix(gui)**: Show activity rows immediately when loading history or recycling transcript items instead of fading and sliding them in again. Keep the running-label sweep and its reduced-motion setting.
- **fix(gui)**: Keep outgoing chat rows intact while loading another session, then replace the transcript without per-row entrance/exit animations. Ignore sends and rewind while history is loading; a failed load shows its own error instead of mixing sessions.
- **fix(gui)**: Keep Host-owned runs alive when switching sessions; detach the local feed and adopt the run on reopening. Wait for pending creation to acknowledge before detaching, preserving unknown-outcome recovery and explicit Stop cancellation.
- **perf(gui)**: Retain unchanged Markdown paragraphs, tables and code frames while a reply grows instead of rebuilding the whole native tree on every text refresh.
- **fix(gui)**: Preserve code/list indentation and prevent nested code or quote blocks from reparenting attached inlines, which could raise a WinUI COM exception and close the app.
- **fix(gui)**: Rewind by the saved message position, including hidden history rows, and discard stale results after switching sessions. Reload rewound history without restoring the removed live reply.
- **fix(gui)**: Keep queued prompts and attachments until Host acceptance, and serialize reasoning changes so failed older saves cannot overwrite newer choices.
- **fix(gui)**: Preserve the Cloudflare account ID during unrelated settings edits. Stack settings fields in narrow windows and keep keyboard focus inside the Settings dialog.
- **fix(gui)**: Label bounded table previews and offer complete table viewing and copying. Preserve literal backslashes, whitespace and delimiters in new edit previews, with secret redaction and legacy replay compatibility.
- **fix(tui)**: Keep streamed sentences and Markdown intact when silent run/model metadata arrives between deltas. Rewind superseded replies after the UI has recorded their step position, including retries initiated on background threads.
- **fix(tui)**: Recover a completed reply from durable text when its streamed head is missing, preserving tool rows and earlier turns. Use completed tool activity for result badges instead of treating a running run as a failed tool; show an unavailable outcome neutrally when metadata is missing.
- **fix(tui)**: Preserve ordinary long replies when reopening a session: replay now permits up to 100,000 characters per message instead of cutting at 2,000; the existing message and screen-retention bounds remain.
- **refactor(tui)**: Focus the terminal on chat, inline activity/diffs, approvals, attachments, session/model selection and run recovery. Remove separate activity/todo/change inspectors, project-file browsing, session tree/rewind/export and token/prompt-history reports. Preserve the context meter, Up/Down prompt recall and headless CLI/RPC commands; show plan progress as compact counts in the transcript.
- **fix(gui)**: Restore session Changes after reopening, retain expanded diffs during live activity updates, and preserve panel/tab/fullscreen selections across narrow-window resizing. Cancel superseded hide/show animations so a restored panel stays visible.
- **fix(gui)**: Keep the accepted run's workspace-trust dialog ownership when its reply starts, preventing a second stale trust prompt after approval.
- **feat(gui)**: Add a menu to open or reopen Files, Changes, Background tasks and Terminal. Clarify process rows with bounded, credential-redacted command labels, a refresh action and live status updates while the side surface is visible. Synchronize the interactive terminal with the selected workspace without taking focus during background refreshes.

## [0.1.1-preview.1] - 2026-10-15

- **fix(gui)**: Let expanded model thinking use the available reading column instead of a fixed 560-pixel left-aligned panel.

- **fix(gui)**: Fit Markdown code blocks and tables to the reading column on resize, scroll long code horizontally and give table rows more space with lighter separators. Preserve nested emphasis and link text in table cells and copied TSV.

- **feat(gui)**: Give New Chat a muted green-blue-violet fill with a thin violet edge, retain rounded session hover/selected states and keep titles free of leading icons. Preserve keyboard navigation and row actions.
- **fix(gui)**: Replace the unbounded todo panel with a compact, independently scrolling task shelf. Restore the latest plan from session data, update it from incoming activities instead of recycled rows, prioritize the active task and keep composer corners intact. Hide routine running/model-step status above the composer while retaining actionable feedback.

- **fix(gui)**: Preserve live text/activity publication order and join adjacent replay text chunks, avoiding artificial paragraph breaks. Keep Thought and tool headers at the shared activity font size when their detail toggles appear. Show New messages as an icon and text without pill chrome.
- **fix(approvals)**: Include the selected PowerShell runtime and exact script invocation in shell policy contexts, so remembered approvals match later identical shell calls. Match shell scripts literally, including wildcards and letter case. Keep working-directory, network, expiry and explicit policy checks; executable resolution stays in terminal execution.

- **fix(build)**: Default source builds to Ru 0.1.1 instead of the .NET SDK's implicit 1.0.0. Keep explicit Stable/Preview release-version overrides shared by GUI and CLI.

- **fix(agent)**: Preserve complete native tool guidance/examples across OpenAI and Anthropic; align the prompt date with local timezone, expose the supported PowerShell selector, and provide full schemas to legacy text selection without advertising native functions.
- **fix(agent)**: Budget aggregate prompt context before preflight, report skipped instructions and deduplicate outputs already present in native history. Expand native history to 1,024 messages / 8 MiB and result pages to 128 Ki characters while retaining exact provider-token preflight and compaction.
- **fix(tools)**: Allow read windows up to 4 MiB (default 1 MiB), fit encoded output into the Broker budget and preserve UTF-8 paging instead of discarding large or escaped content.
- **feat(agent)**: Let explicit blocker reports end as unsuccessful with visible durable history, preserving the original error and avoiding redundant recovery turns. Delivery remains valid after runtime cleanup; approval and protected-path rules remain unchanged.

- **feat(cli)**: Add `ru uninstall` to open the registered Windows CLI uninstaller after the caller exits. Keep profile data and refuse source, portable, Desktop or mismatched installations.
- **feat(distribution)**: Document a one-command CLI bootstrap and show actual download progress, transferred size and average speed during interactive installation/update; redirected output stays plain text.
- **feat(gui)**: Move version, build/platform information, repository links and update controls into Settings → About. Show the title-bar Update action only for a newer compatible release. Installed apps check at startup and every 30 minutes; installation remains explicit and source builds do not poll.
- **perf(grep)**: Accumulate scan statistics per batch instead of retaining every file's search outcome. Keep ordinal result ordering, pagination, cancellation and permission checks unchanged.
- **refactor(cli)**: Move chat input-request parsing and run-state helpers into dedicated partial files without changing the chat workflow.
- **refactor(cli)**: Extract model usage metadata into a dedicated resolver with explicit selection inputs. Preserve retained-run context, optional catalog rates and cancellation behavior.

- **feat(distribution)**: Add separate per-user Desktop and CLI installers and portable packages with matching self-contained Hosts. CLI installation adds its own user PATH entry; uninstall preserves the Ru profile.
- **feat(updates)**: Add Settings update controls with progress/cancel, `ru update` and TUI `/update`. Stable is the default; Preview includes prereleases. Updates verify official release origins, size and SHA-256, refuse unfinished runs, and install after the caller exits without terminating other applications. Desktop restarts after success; previous outcomes remain visible.
- **build(release)**: Stamp and validate package versions, create draft-release artifacts, and remove whitespace reported by the shallow-checkout CI gate.
- **fix(terminal)**: Preserve the trusted parent's PowerShell module search path in sanitized child environments to avoid module discovery stalls on hosted Windows images; credential filtering and launch permissions are unchanged.
- **fix(glob)**: Observe the request deadline while scanning files even when the cancellation timer is delayed by worker load; expired requests return `process_timed_out`.
- **fix(installer)**: Preserve unrelated user PATH entries and empty separators verbatim when installing or removing the CLI.


- **docs(repo)**: Refresh the public README with Ru's wordmark, verified quick-start requirements, desktop/TUI benefits and community links. Add bug/feature issue forms and a PR template. Clarify provider/network use and terminal boundaries without implying offline inference or an OS sandbox.

- **style(repo)**: Replace the marketing banner with the wordmark alone. The clean SVG keeps the banner's lettering and colours while joining its tiles into compound paths to avoid seams on resize; the original rectangle SVG remains the app icon source.

- **fix(gui)**: Keep tool context (search queries, URLs and metadata) beside the activity status on one line. Long headers/context use ellipsis with the full text in a tooltip instead of wrapping and shifting the following transcript. Expanded thinking, edit previews and terminal output retain their separate detail blocks.

- **fix(gui)**: Restore session feeds by persisted run identity instead of pairing runs with assistant bubbles from the end of the list. Failed turns without a saved reply keep their feed after the matching user message. Incomplete replay no longer erases a saved final answer; older histories with ambiguous run ownership keep their prose without attaching another turn's feed. Session open and turn reload share the same transcript builder.

- **fix(gui)**: Stabilize the Agent Feed during streaming and retries. Activity boundaries and turn completion flush deferred text before freezing slices, so words cannot spill below a later activity. A retry removes its failed attempt from live and frozen text while retaining earlier steps and activity rows. Repeated grouping no longer briefly reveals collapsed rows or repeated details on every feed update.

- **feat(gui)**: Cross-fade the last brush and opacity swaps. The nav, settings and theme-toggle hovers, the active-nav selection, the composer's attach-image and context-meter hovers, the session rows' action buttons and the title-bar toggle now fade instead of swapping instantly, so no hover or state change blinks. `UiMotion.FadeBrush` animates a private solid-colour brush per fade — the theme brushes are shared instances, and animating one of those would repaint every element painted with it — and reads the live colour before replacing the brush, so a fade interrupted by its reverse continues from where it is. Non-solid targets and readers with animations off keep the instant swap.

- **feat(gui)**: Fade through theme switches and morph the send button. The palette swap cannot be animated — `ThemeResource` bindings only re-resolve on a theme change — so the shell fades out, flips the theme and the title-bar colours at the trough and fades back in (`ApplyTheme` hands the flip to `ApplyThemeCore`; the startup theme still lands instantly). The composer's send button cross-fades between the send and stop faces instead of swapping the glyph in place, and only a real face change animates, so repeat refreshes re-apply instantly and cannot strobe the button. Both paths keep the instant state change when the reader has animations off.

- **feat(gui)**: Give the shell the same motion as the transcript, on a shared `UiMotion` module (fade-and-lift entrance, fade-and-drop exit with a deferred completion, dip-faded content swap, show-once panel entrance). The side surface fades and slides out before it collapses — the reserved column space follows the last painted mode, so the chat never jumps under a panel that is still visible — and slides back in on a re-show, because the mode-change entrance never covered that path. The settings and session-usage overlays fade out with the collapse and the focus hand-back deferred to the completion, and a reopen during the fade wins. Screen switches dip-fade with a generation guard so the newest click owns the content frame, and the composer's small panels (task list, queued turns, inline status) enter once. Every path degrades to the plain state change when the reader has animations off.

- **feat(gui)**: Smooth the streaming turn. The reply parses as Markdown from the first token: `ChatView` hands the growing text over on a 100 ms cadence (`UiTiming.StreamTextRefresh`) instead of re-parsing every delta, the deferred render is scheduled rather than dropped so the newest text always lands, and the plain-text streaming mode and its `PlainTextMode` switch are gone — the end-of-turn settle no longer reshapes the whole reply in one jump. A reply's first text fades and lifts into place (140 ms, keyed off `MarkdownBlock.IsStreaming`, skipped when animations are off or a transcript is reopened from history). Three pulsing dots wait in the bubble for the first token, driven by the previously unused `ShowTypingDots` and holding a static opacity with animations off (`TypingDotsControl`). The follow scroll glides with the growing reply unless the reader has animations off; deliberate jumps (session opens, the new-messages pill) stay instant.

- **feat(gui)**: Ship the wordmark's block `r` as the app identity. `gui-winui3/Assets/AppIcon.ico` is regenerated as seven frames — 16/24/32/48/64/128 as 32bpp BMP and 256 as PNG — drawn from the same half-cell grid as `docs/assets/wordmark.svg`, with an even cell per size so every half-cell stays a whole pixel and the small frames need no anti-aliasing. The packaged-app PNG set (square 44/150, wide 310×150, store, lock screen, splash) carries the same mark for a future MSIX build, and `scripts/make_app_icon.ps1` regenerates both (`-Verify` prints the frame table). The existing `<ApplicationIcon>` and `AppWindow.SetIcon` wiring picks the new file up unchanged.

- **style(tui)**: Speed up the busy colour wave and widen its ramp: one cycle takes 0.8 s (was 1.4 s) on a 60 ms phase bucket, and the five cells sweep five palette anchors — aurora green, mint, brand blue, brand2 violet and warn amber — so more than two hues are in the row at any phase instead of one green-to-violet stretch. The bar glyph, cell count and the classic parity reference are unchanged.

- **style(tui)**: Paint the composer's preset label in the green accent (`Ok`, the tone the user block's prompt chevron already carries) instead of brand blue, so `Standard` reads as an accent inside the filled block.

- **style(tui)**: Return the prompt to the opencode-style filled block. The composer is one panel-toned surface again — no frame outline, no accent rail and no interior prompt glyph — that grows from one to six input rows, with the preset, model and provider on the meta row inside the block rather than on its edges, and the empty chat centres the wordmark above the same block. The busy colour wave narrows from five half-height cells to five medium block cells (`▬▬▬▬▬`), so the footer keeps a travelling indicator instead of a slab.

- **fix(docs)**: Restore the README's `# Ru Agent` heading. The user-facing rewrite carried only the wordmark banner, so the Broker's bundled help catalog rejected the overview document (`missing_h1`) and the `help` tool had no catalog at all. The heading sits under the hero banner and gives the document back to the help index.

- **docs**: Prune the documentation folder: the two review snapshots, the single-agent readiness diagnostic, the everyday-coding evaluation and the September image-verification record leave the working tree (their content stays in git history), along with the stray root `logo1.png`. The documentation index gains the missing ADR 0016 entry, says dated records live in git history, and every reference to a removed record is rewritten in `verification.md` and the coding-benchmark README.

- **docs**: Rewrite the public README for users rather than developers: it keeps what the agent does, a plain-language control summary (three presets, workspace trust, approvals) and the first-run steps, and drops the architecture, build/test and count sections — those live in CONTEXT.md, docs/architecture.md and CONTRIBUTING.md, which the README links to. The header carries the lowercase `ru agent` block wordmark on a transparent background — aurora green for `ru`, muted grey for `agent`, drawn from rectangles so it renders identically everywhere and reads on either GitHub theme. The repository guards that pinned README counts moved with the content (the README now states no counts).

- **docs**: Relicense the repository under the MIT License, superseding the Functional Source License: use, modification, redistribution and commercial use are permitted with no restriction beyond keeping the copyright notice. The SDK package metadata carries the `MIT` SPDX identifier, and the README's license section and badge state the new terms.

- **style(tui)**: Add a header/chat divider and a full-width square prompt with preset/model metadata on its edges, sharing the terminal background throughout. Slash suggestions span the prompt width; other popups centre on the terminal. Make the busy colour wave thicker with five half-height block cells and simplify footer shortcuts to commands or interrupt, preserving room for feedback and queued prompts.

- **fix(tui)**: Make the prompt a growing multiline editor with Ctrl+J, supported Shift+Enter and backslash/Enter newlines; preserve pasted code, cursor position and rejected oversized drafts. Resize picker/approval cards to their available height and restore draft focus after dismissal. Keep independently expandable tool/reasoning history, add block navigation and explicit clipboard copy, and distinguish run/approval/paused states from submission feedback while showing queued prompts.

- **feat(cli)**: Switch and delete sessions from the Terminal.Gui session card. `/sessions` (and bare `/resume`) opens a card picker showing each session's title, message count and workspace with the current one marked; typing filters, Enter switches, and Delete (or Ctrl+D) asks for confirmation before removing the row under the cursor. A delete reloads the card, deleting the open session moves to the newest remaining one or starts a fresh one (desktop-client parity), a partial cleanup reads as deleted with the host's retry hint, and switching or deleting is refused while a run is live.

- **style(tui)**: Unify the Terminal.Gui popups on the flat card: a dim header rule under the title, a scroll position in the footer when a list is clipped, and the approval, workspace-trust, secret-key, document and slash-suggestion surfaces now render through the same card frame instead of bordered boxes (the suggestion list follows the shared selection bar). The bordered floating-panel renderer and the framed secret composition are gone with their callers.

- **style(tui)**: Replace the busy hint row's braille spinner with a colour wave: one five-cell horizontal line (`━━━━━`) whose colours travel the aurora → brand → brand2 ramp on the shared animation clock (a pure function of elapsed seconds, ~1.4 s per cycle, repainted on a 90 ms phase bucket), so the row glows and drifts instead of rotating. The interrupt copy, queue hints, scrolled-back prefix and idle workspace label are unchanged, and the classic hint composition stays in step with the Terminal.Gui row.

- **fix(cli)**: Drop a superseded reply's rows from the Terminal.Gui transcript. A model step the host suppresses for recovery (a tool failed and the reply was unverified, or the output was truncated) and a retried attempt both streamed prose that the answer replacing them must not duplicate: the transcript drops exactly the rows each superseded step painted, the held-back tail cannot leak into the next answer, and the turn-end gap check stands down for a turn that carried a suppressed reply instead of reporting truncation or reprinting text the user must never see. The suppressed payload reference is no longer chased by the recovery either.

- **fix(cli)**: Wrap transcript prose across the full viewport width. The Terminal.Gui transcript capped prose at 100 cells, so a wide terminal showed a half-width column with words breaking mid-sentence; the classic renderer already wrapped at the full width and both engines now agree. Aligned and gutter rows still retain their exact columns.

- **feat(agent,cli)**: Move the context meter while the model works. The Host publishes the measured request size for a step about to run as a typed `agent.usage_estimate` transient frame (on the activity channel so a delta burst cannot evict it), and the CLI folds it into the context reading as a max against the reported usage — the same policy as the desktop meter — so the meter is no longer empty for a whole first reply or frozen on the previous step's figure. Reported usage still supersedes the estimate as steps complete.

- **style(tui)**: Remove the composer's green left rail; the user block's prompt chevron takes the green tone instead.

- **docs**: License the repository under the Functional Source License 1.1, ALv2 Future License (FSL-1.1-ALv2): use, modification and redistribution are permitted for any purpose including internal company use; offering the software or a substantially similar product as a competing commercial product or service is not. Each release becomes Apache 2.0 on its second anniversary; the SDK package metadata carries the same SPDX identifier.

- **fix(provider)**: Bound model requests through response headers to 120 seconds while preserving long active SSE streams. Reject automatic HTTP redirects as `redirect_rejected` without forwarding credentials or prompts to a new endpoint.
- **fix(broker)**: Reserve a terminal concurrency slot for every foreground/background launch, preserving it on automatic background promotion. Refuse new launches when full without stopping existing tasks; configure the per-session cap with `RU_MAX_BACKGROUND_TERMINAL_TASKS` (default 8, range 1–64).
- **fix(interchange)**: Use a shared 128 MiB serialized export-envelope limit in Host, CLI and GUI instead of the general 8 MiB client response cap. Read export JSON directly from a bounded response stream and return `export_too_large` before sending oversized success envelopes.

- **fix(broker)**: Verify grep's opened file handle against its authorized canonical path before reading, rejecting targets changed through a junction swap.
- **fix(provider)**: Handle Responses `response.incomplete` terminal events, preserve usage, and discard incomplete tool calls before truncation recovery or the existing content-filter failure.
- **fix(sdk)**: Register RPC requests before writing, serialize stdin backpressure, release expired queued frames, and reject pending requests when a stalled write or bridge exit ends the transport.
- **fix(settings)**: Sign out Models.dev providers through their canonical credential account without requiring settings or catalog resolution; preserve unrelated keys and unknown-alias refusal.
- **fix(interchange)**: Clean up empty sessions after interrupted imports with an independent cleanup token and atomic empty-row check. Preserve committed messages and propagate caller cancellation in CLI and GUI.
- **fix(ci)**: Keep deliberately faulty benchmark candidate repositories outside Ruff while retaining lint for graders and reference solutions; preserve the starter/reference behavioral oracles.

- **refactor(agent)**: Keep native-tool system listings to the first sentence while retaining complete descriptions and schemas in native declarations. Add field guidance for terminal mode/argv/script/cwd and intentional file overwrite; accept string `description` schema annotations without changing argument constraints or execution permissions.

- **feat(cli)**: Redesign the TUI chat flow (opencode-style). The live activity moved from the header into the transcript as one pinned live row — braille spinner + action + target + elapsed while thinking/writing, a rotating half-circle while a tool runs — that settles in place into a `✓`/`✗` tool row carrying its duration; the header drops to two rows (title/usage + workspace). Every animation phase is now a pure function of elapsed time (`TuiSpinner`), which fixes the TG spinner that advanced at the 18 ms meteor cadence, and the hints-row spinner animates from the same clock. The user message is a filled three-row block with a `❯` prompt chevron on the composer's input-surface tone, fenced code opens with a dim language label instead of a bare fence, and an expanded diff sits between two dim rules.

- **feat(cli)**: Redesign the context-window meter in the Terminal.Gui header: an 8-cell fill/track bar (cream fill shifting to warn at 70% and error at 90%) followed by a two-decimal percentage (`4.32%`), with the token count and session cost unchanged around it. The tracker keeps fractional percentages instead of rounding to whole numbers, and the classic row builder shares one cluster composition with the Terminal.Gui view so copy parity still holds.

- **feat(policy)**: Remember bounded approval patterns: `allow_always` on a terminal ask now stores the resolved executable plus at most two leading non-flag argv tokens with the exact launch directory (`git status ...` covers later `git status --short`), while flag-first invocations and `mode=shell` scripts stay exact. External-directory asks can also be remembered with `allow_always`: the Host saves the approved folder as a durable project-scope path pattern (`<folder>\**`) that the evaluator honors for structured targets (`external_directory_rule_allow`), so the grant survives restarts and later sessions of the same workspace while deny/ask precedence, the plan read-only gate, protected paths, and single-use tokens are unchanged. `rule_asks` and `terminal_protected_path_requires_approval` never become a reusable rule; the Host now refuses the save itself (degrading to `allow_once` with `rule_saved=false`) instead of relying on clients to hide the choice. See ADR 0018.

- **feat(cli,gui)**: External-directory asks expose both folder decisions on every interactive surface: the GUI shows the session folder button next to a remember-for-project button (which flips its label to "Remember folder for project"), and the CLI TUI lists `3 · folder` and `4 · always` (the folder choice was previously unreachable because the interactive caller never offered it). The plain fallback prompt mirrors the offered choices instead of hardcoding once/deny.

- **fix(docs)**: Correct stale `backend-dotnet/README.md` guidance that still described an AppContainer terminal sandbox and `sandbox: "off"` escape; both terminal modes run as the current Windows user without OS confinement (ADR 0015/0017).

- **feat(benchmark)**: Add six focused Everyday coding tasks across C#, Python and TypeScript, using fresh workspaces, public smoke tests and external behavioral graders. Scratch-check guidance now keeps temporary files inside the workspace and requires cleanup instead of directing Standard trials outside their workspace.

- **fix(settings)**: Report saved Models.dev reasoning effort correctly in settings/TUI startup metadata using the local provider cache. Missing selection identity is reported as unknown (`null`), and reading settings never fetches a catalog or changes a run's pinned selection.

- **fix(benchmark)**: Keep event/usage completeness unknown for cancelled timeout or intervention trials whose last observed cursor belonged to a nonterminal run, instead of claiming complete evidence from that older cursor.

- **refactor(agent)**: Guide focused coding work toward the named files and relevant tests, reserve todo bookkeeping for substantial work, and give explicit shell/direct-launch JSON examples for the Windows terminal tool. Execution policy, tool schemas and provider selection are unchanged.

- **fix(cli)**: Show the actual reason a run paused, with wait guidance for transient provider failures. Recover the exact committed reason through bounded finite SSE replay when the state frame ends the live subscription, preserve resumability without cancelling the server run, and reset reason deduplication across turns/runs. Session adoption no longer labels `waiting_user` as a cause.

- **style(gui)**: Reduce default Dark brightness to a balanced charcoal canvas (`#1A1A1A`), with matching sidebar, surface and interaction tones. Light, Meteor and Starry Night palettes are unchanged.

- **feat(gui,cli)**: Add a collapsible CLI Session sidebar section below Workspaces and Recents, increase section spacing, and persist the creating client so CLI/TUI sessions stay grouped across restarts without changing their execution directory. Legacy sessions without a source retain existing grouping.

- **style(gui)**: Refine default Dark into slightly brighter neutral charcoal surfaces with quieter borders. Soften default Light with gray/off-white backgrounds instead of pure white, retaining readable text and Ru accent/status colors. Keep startup XAML and runtime theme switching palettes aligned; Dark Meteor Shower and Starry Night retain their existing palettes.

- **fix(tui)**: Keep web search queries and fetched host names in redacted activity detail, render complete Markdown tables with aligned columns (or stacked values on narrow screens), cap prose measure at 100 cells, and keep reasoning available through Ctrl+O without repeated Thought rows in the feed.

- **style(tui)**: Give Agent Activity its own header row with a colored status glyph, readable action, muted target and right-aligned elapsed/tool count. Distinguish thinking from writing a response; parked states stay still without a running clock. Refine tool rows with clearer labels, target spacing, preserved outcome/metrics and explicit failure text. Pending activities retain their own action when another tool settles.

- **fix(gui)**: Discard stale Tasks responses when session/run ownership changes, bind terminal output/exit callbacks to their originating shell and prevent delayed startup after shutdown. Serialize/coalesce model selection saves so the last choice wins in both settings and UI.

- **fix(tui)**: Parse streamed Markdown from complete raw lines, preview unfinished lines in place at frame cadence, and drop provisional text on retry. Preserve complete fenced code lines for viewport wrapping and resize; plain log output commits on newline or Flush.

- **fix(tui)**: Supply the empty composer's default placeholder in the real startup path. Leave padding above/below the model metadata within the five-row surface and reduce landing-screen hints to `ctrl+p commands`; active-session hints remain available.

- **style(tui)**: Compact the composer from six to five rows, with a blank row between input and model metadata and a bottom padding row, and use a steady block cursor for its input. Refine the header into a title/usage row and a workspace/activity row above a dim separator, with a blue title marker and quieter idle status. Keep command and approval panels aligned with the smaller composer.

- **feat(tui)**: Adopt an OpenCode-inspired layout while retaining Ru's palette and animated wordmark. Centre the empty-chat prompt, add conversation gutters and a filled composer with a green left rail. Session title/usage, workspace and live activity occupy a compact header above a full-width feed; frames below 20 rows keep one heading row. Bound command overlays above the composer, fill user-message rows and wrap natural prose at word boundaries while preserving code columns.

- **fix(tui)**: Reflow streamed tails at draw/scroll boundaries and split long words in one pass, avoiding repeated work for every delta. Associate completion metadata with its activity ID, ignore duplicate/late updates to settled activities and keep web/todo tool activities in result order. Do not label starting compaction as complete. Enable Terminal.Gui tool/diff cards and use the transcript's actual width for rendering.

- **feat(cli)**: Integrate the landing/header and resize improvements: the wordmark uses three block rows, blank session headings show `# session`, and an active Terminal.Gui frame only hands over below 20×12 after 400 ms (startup selection remains 80×24). Extend the existing bounded transcript with wheel/Ctrl+arrow navigation and a scrollback hint that survives busy rendering and resets with the transcript. Keep workspace-busy guidance until a run is accepted or the session changes. Classify HTTP 402 and Responses streamed payment errors as non-retryable `provider_payment_required`; avoid labelling every runtime log as `worker.unavailable`.

- **refactor(tui)**: Use Terminal.Gui as the only interactive screen engine. Remove the classic ANSI composer/key loop and resize rebuild; retain `--classic` as append-only line output, also used for redirected stdin/stdout and small/dumb terminals. Separate shared command metadata, plain input/history and no-echo credential input, reusing the existing clipboard reader. Plain `/clear` no longer erases terminal scrollback, history is capped at 100 submissions, and ordinary prompt quotes are preserved. Run, approval, queue and JSON contracts remain unchanged.

- **feat(policy)**: Redesign Standard around the canonical terminal working directory: workspace executable and PowerShell launches are automatic, including inline code, package installation and user-installed toolchains. Remove command-form, argv shell-syntax and trusted-install-directory approval heuristics, plus the obsolete PowerShell AST analyzer and bundled PowerShell SDK dependency; external cwd, explicit ask/deny rules and long foreground approval remain. Profile v2 and prompts use workspace/external terminal subjects; both modes still run as the Windows user without OS confinement. Exact single-use authorization, structured protected paths, API-key storage/redaction and process bounds remain. Supersedes the Python-only exception.

- **fix(gui)**: Render sidebar sections and persisted workspace pins before backend startup, including when the initial session list is empty or unavailable. Unchanged polls rebuild a missing sidebar without requiring a new chat; normal unchanged polls retain their existing rows.

- **fix(gui)**: Live activity boundaries render preceding pending text before insertion and freeze at its actual end, preventing question/status rows from splitting off trailing words or punctuation. Earlier batched activities are drained before subsequent text deltas, and frozen prose settles its Markdown while the next tail remains live.

- **refactor(agent)**: Tool execution and retained approval/input resume share batch classification, pause and cleanup logic while retaining durable ordering and fresh authorization. CLI turn cancellation and retained run identities have one owner; repeated assistant payload references are recovered once.

- **fix(gui)**: Session opening and run-monitor lifetime share one testable presentation owner. The latest session click stays authoritative even while an outgoing session is being created, and late refresh results/errors cannot update another session or turn. Reply accumulation preserves duplicate/reset identities when the same run is rebound, allowing the legacy view deduplication state to be removed.

- **feat(gui)**: Redesigned the inline question panel: an icon chip header with a "reply to resume" hint, a semibold question hero, full-width option rows with chevrons (long options wrap instead of clipping at a fixed height), a taller answer row, and a floating-card shadow matching the composer. Behavior, bounds, automation ids, and keyboard handling are unchanged; option buttons now expose their own text as the accessible name.

- **fix(gui)**: Sidebar section headings use their own non-selectable hover surface. Recents spacing sits outside its row hit area, so hovering the heading no longer fills the gap above it; session and workspace rows retain their usual hover feedback.

- **feat(gui)**: Add Recents below Workspaces for app-root and unassigned sessions, with separated sections and spaced header actions. Drag sessions between sections/folders or reorder them, with native previews, destination/insertion feedback, delayed group expansion, edge scrolling and Windows-aware motion. More actions → Move to offers keyboard grouping and up/down ordering. Sidebar placement persists across polling/restarts independently of the execution workspace; tooltips show the actual working directory.

- **fix(gui)**: Workspace `+` and New Chat immediately open a visible `New Session` in the selected workspace. Empty polling results keep the active draft; the first accepted chat reuses its ID and replaces the placeholder title. Leaving without sending hides the draft, and delayed create responses cannot take over a newer session selection.

- **fix(gui,host)**: Keep run discovery and outbox polling responsive while model/tool workers are busy, with four worker slots and owned cancellation/shutdown. Drop stale run callbacks and history reloads after session/turn switches; serialize Files refreshes while retaining the newest workspace; validate edited keys against the pinned provider instead of the shared picker catalog. Close live SSE when its run is deleted without inventing a terminal outcome, and preserve the latest run's workspace in session exports.

- **fix(gui)**: Transcript follow rejects inconsistent layout extents even when follow mode is active. Opening a session realizes its latest message after flushing layout; a bulk reload restores the visible message and its screen position for readers parked in history, with a bounded pixel fallback. Deferred scrolling is discarded after another session, transcript reset or reader scroll input. The virtualized panel keeps its scroll offset, and active following settles again when realized rows change the measured extent. Layout changes preserve the reader's follow intent instead of treating a temporary empty panel as a request to follow. Scroll handling now lives in its own view partial.

- **fix(gui)**: Live reply text renders literal instead of re-parsing partial Markdown every delta: unclosed bold, fences, and lists flipped the parse tree frame to frame and reflowed the whole reply mid-turn, while a reopened session parsed once and stood still. Streaming surfaces (`IsStreaming` reply block and live text slices) now render plain text and parse Markdown once when the turn settles; complete, fail, and abandon all settle explicitly.

- **fix(gui)**: Emphasis rendering no longer stringifies Markdig nodes: a code span nested in bold/italic (`**`standard`**`) printed the literal `Markdig.Syntax.Inlines.CodeInline` because the fallback branch called `ToString()` on the node, and code spans inside `~~strikethrough~~` vanished entirely. Emphasis now flattens to styled runs (code keeps mono, links keep label and target, breaks stay breaks, nested markers combine) through one pure, unit-tested helper, with strikethrough decoration preserved via a single span.

- **feat(agent)**: Opening a GUI session adopts the stored session preset into the composer (`GET /agent/v1/sessions/{sessionId}/preset`), so a `plan` session reopened later still shows `Plan` and the next send keeps it instead of silently re-grading the session. The prompt contract now states that the run's permission mode is described only by the profile block, so a model cannot mistake a mode described in the product documentation for its own.

- **fix(gui)**: ContentDialogs are serialized through one gate, so a workspace-trust prompt can no longer fail with "An async operation was not properly started. Only a single ContentDialog can be open at any time." when another dialog is open or still closing. A prompt that could not open no longer marks the run as handled: it retries on the monitor refresh after a short cooldown and reports a bounded inline status instead of a start failure, so a parked run keeps its approve affordance.

- **fix(provider)**: A provider stream that goes silent is now cancelled by a 120-second idle watchdog in the SSE reader (reset on every received chunk, all three protocols) and becomes the existing retryable `provider_timeout` instead of holding the step until the user cancels; the HTTP request timeout itself stays infinite so a healthy long generation is not cut. Stream-level error events carry the same retryability as their HTTP twins (`rate_limit_error`/`api_error` for Anthropic, `server_error`/`overloaded` for Responses), a `.done`-only Responses arguments stream is accepted with the done payload as the source of truth, an absent or empty `model_tools` list omits the tools key on every protocol, and extra sibling fields on a valid Anthropic content block are ignored instead of failing the step.

- **fix(harness)**: A batch that aborts after registering approvals revokes them before unwinding, and the cleanup paths (`DiscardPreparedAsync`, approval revoke) are best-effort so a cleanup failure can no longer replace the original exception. A retried tool execution publishes a reset frame for the superseded output stream and completes the final stream instead of leaving the client with two concatenated attempts and a dropped redaction tail; the client model accepts that reset shape (which also fixes the always-emitted `reset: null` field that made every live tool-output frame unparsable). The two native-history projectors share one continuation matcher with the same provider/protocol/model identity guard, and continuation output items are no longer deep-cloned on every read. Todo activity ids are derived from the tool call instead of `Guid.NewGuid()`.

- **fix(store)**: Work-state updates inside a durable commit abort on an infrastructure SQLite failure instead of silently advancing the event stream without the derived state (constraint/trigger rejections still degrade to a partial marker, as pinned). A recovery consume for a missing run fails closed, racing consumers see `payload_recovery_unavailable` instead of a raw SQLite exception, and a failed migration rollback no longer masks the migration error. Request-path schema initialization is memoized per database path, so session artifact operations and work-state saves stop running the full integrity probe per call. A transient session-store failure in the conversation outbox now spends a bounded retry budget before failing the intent durably.

- **fix(cli)**: A TUI wind-down (window close or `/exit`) cancels the in-flight turn so the run is cancelled server-side too, discarded queued prompts are reported, and an Escape that lands between turns is remembered instead of lost. The slash-command and approval panels answer a wind-down with a cancel instead of throwing `NotInitializedException`, `run`/`attach` report a failed server-side cancel with the release command, and the live status row serializes its paint against a stop.

- **fix(rpc)**: A full outbound queue ends the session through `RunAsync` (draining queued frames and flushing `bridge.shutdown` with exit code 3) instead of calling `Environment.Exit` from the pump thread and dropping everything. A durable frame the privacy guard rejects, or one that cannot be read, ends the subscription with `run.detached` (`event_filtered` / `subscription_ended`) instead of being skipped silently. The privacy check is structural (property names and embedded JSON documents) so a summary that merely quotes a word like "output" is delivered. `run.detach` also accepts a run id for the bounded cleanup of an attach whose response never arrived, and frame reads buffer blocks instead of one character per await.

- **fix(sdk)**: A throwing notification handler becomes a process warning and no longer aborts the remaining frames or becomes an uncaughtException; request writes wait for stdin drain instead of buffering unbounded memory; a `.cmd`/`.bat` bridge refuses arguments carrying cmd metacharacters that cannot be escaped; and a failed attach is cleaned up with the run-scoped detach.

- **fix(gui)**: Session/workspace/diagnostics event handlers catch their own failures instead of risking the process from an async void. The last session click wins a fast switch (a request ticket taken before the first await), the sidebar only scrolls to a row still selected, a failed settings load clears its loading flag, the diagnostics refresh timer and export path guard their exceptions (and the export button says "Exporting…" instead of a sign-out label), the context hover reuses one timer, and owned provider-catalog controllers are disposed when re-initialized. Trace lines are queued to one bounded background writer instead of doing file I/O on the UI thread.

- **fix(tooling)**: The Python-boundary scanner treats the GUI's vendored browser assets (`xterm.js`, `addon-fit.js`) as the pinned, exact-path exception they are, so CI's boundary check passes on the shipped tree while any other interpreter file under a product root still fails; the docs record the enforcement and the exception.

- **fix(tools)**: Preserve Unicode characters across web-fetch page boundaries and return named failures for offsets inside a character or limits too small to advance. File reads reject zero-progress UTF-8 windows and incomplete characters at EOF. Grep ignores the UTF-8 BOM for first-line matches and columns. Glob traversal now observes caller cancellation and the tool deadline after its worker starts.

- **fix(tools)**: Share glob matching between `glob` and `grep`, including zero-directory `**/` matches and literal pattern names. Grep previews now show the match on long lines and expose their starting column. Ordered bounded batches stop reading later files after a page plus lookahead, report the actual scanned count, and return accurate next-page metadata; scan/regex time bounds are disclosed separately so an incomplete search does not invent an endless model cursor. Correct outdated documented query/offset limits. Add structured `web_fetch` prompt projection that preserves JSON, the untrusted wrapper and exact document cursors when a fetched page is clipped.

- **fix(web)**: Reject navigation and CAPTCHA anchors as search results, read Bing result headings/snippets and decode tracking URLs to their destinations. Replace HTML regex extraction with an in-process DOM parser, preserve code/Markdown/JSON layout and HTTP links, honor response charset/BOM, and raise the default download bound from 256 KiB to 4 MiB. Fetch output is separately bounded to 32000 characters and supports optional `offset`/`limit` paging with `next_offset`/`truncated` metadata; empty pages and recognized challenges return named failures. Free search-engine relevance and availability remain dependent on upstream services.

- **fix(provider)**: Reassemble indexed Chat Completions tool calls before model-step parsing. Interleaved arguments, repeated call ids, split function names and out-of-order opening chunks now preserve each call's identity and order. Missing ids receive distinct response-local identities; conflicting ids, mixed indexed/unindexed calls and oversized arguments return a named protocol failure. Usage carried on an argument-only chunk is retained.

- **fix(broker,model)**: Treat an omitted terminal argument vector as empty, matching the tool schema, and preserve named argument errors instead of flattening them to `adapter_error`. Preserve a provider's `length` finish before parsing native or text-encoded tool calls so an incomplete step cannot become an executable tool batch.

- **fix(terminal)**: Keep the native process handle before resuming a Windows child so quick commands retain their exit code. Resolve executables and shell runtimes before task registration so launch-resolution failures keep their actionable error code and cannot report a background task as started.

- **fix(tooling,protocol)**: Disclose benchmark final-workspace restrictions in the effective task instruction, record its hash separately from fixture identity, and clarify the default Windows PowerShell syntax in terminal tool guidance.
- **fix(tooling)**: Exclude build/interpreter caches from benchmark patch export, including staged files, using the same exclusions as workspace grading. A passing source candidate can now round-trip through SWE-style patch evaluation.

- **fix(harness)**: Repeated-tool recovery no longer puts unexecuted calls into native model history, preventing `model_history_invalid` during self-repair and Continue. Trailing advice preserves repetition bounds and failed-verification checks, so it neither redispatches identical rejected calls nor permits prose-only success over a failed receipt.

- **fix(harness)**: Failed terminal receipts carry the exit code and bounded, already-redacted compiler diagnostics to the model instead of discarding them. Failed status, output paging and public SSE privacy remain unchanged.

- **fix(terminal)**: Redact known environment credentials across streamed output boundaries and complete overlapping matches; child processes do not inherit secret variables.
- **refactor(terminal)!**: Retire OS filesystem/network confinement for terminal and managed-Git children. Both execution presets launch as the current Windows user; standard keeps its classifier and approval rules, and full_access keeps its existing arbitrary-terminal policy. The `bash` schema rejects obsolete sandbox arguments. Job Object lifetime, timeout, output, cancellation, and process-tree controls remain; stripped child environment secrets seed output redaction.
- **fix(harness,tools)**: Incomplete provider output no longer completes a turn or dispatches partial tool calls. Output-limit finishes receive bounded same-model recovery before `model_output_truncated`; filtered/error finishes fail with named codes, and whitespace-only replies use empty-reply recovery. Tool guidance clarifies existing-file overwrite, exact edits, Windows paths and executable argument vectors without changing permissions.
- **Historical fix(terminal,hosting; superseded by ADR-0015)**: While the AppContainer implementation was active, Managed Git preserved sandbox launch errors through repository/status/preview checks and propagated cancellation; failed sandbox extensions rolled back new directory grants. Workspace-root discovery still recognizes the current .NET checkout without requiring the retired Python `src` tree.

- **Historical fix(broker,client,gui,cli; superseded by ADR-0015)**: The former AppContainer implementation used fresh profile suffixes and drained terminal pumps before releasing a sandbox. Those lifecycle rules were retired by ADR-0015. WinUI and CLI still share the client event-feed reconnect path while keeping distinct retry accounting; callback failures reach the caller instead of being mistaken for transport failures and retried.
- **Historical refactor(backend,broker,gui,cli)!; terminal policy superseded by ADR-0015**: Tool execution moved in-process; the original change also sandboxed `standard` terminal children in a Windows AppContainer. The managed Host composes one `BrokerExecutionRuntime` behind `IToolGatewayFactory`; the Broker WebSocket transport, broker descriptor and `RuAgentBroker.exe` are deleted (three executables ship; build/packaging and repo guards updated). ADR-0015 retires AppContainer confinement and its `sandbox:"off"` escape while leaving the in-process execution authority active. See [verification.md](docs/operations/verification.md) for dated evidence of the former implementation.
- **fix(harness)**: Recovery notes no longer terminate a long task before the model budget does. The per-kind bounds were 2/2/1 under a global cap of 6, which a 40-tool-call run spends on ordinary work — two unmatched edits, two failing verifications and two malformed tool calls reach 6 and the run fails terminally while the 128-step budget still has room left. The bounds are now 4/4/2 with a global cap of 12, and the constant is renamed `MaximumNotesPerRun` because the note carries the system role and is therefore never folded out of the context by compaction: the cap was already per-run, and the old name and the `CONTEXT.md` wording both said "per window".
- **feat(harness)**: The provider-step bound is configurable instead of a fixed process-wide serialization. `ModelStepService` held `SemaphoreSlim(1,1)`, so the runtime loop's four-run concurrency was decorative for model steps — every other run blocked, and a hung generation held the gate for as long as the run lived. The bound now defaults to 4 (`RU_MAX_CONCURRENT_MODEL_STEPS` lowers it to 1 for single-slot local runtimes) and is covered by tests that measure the peak overlap, a behaviour nothing asserted before.
- **fix(broker)**: A bare terminal executable name must now resolve to a trusted directory. Policy classifies a bare name using the token the model supplied, so the file that actually runs was chosen by `PATH` order rather than by the decision. Model-side arbitrary code execution is already available through auto-executable build and test commands, so a program written into a per-user `PATH` directory would then run under a command identity that policy treats as permanently safe. The Windows system and machine-wide `Program Files` directories (including subdirectories) are trusted; per-user directories are not, because they are the vector. `RU_TRUSTED_EXECUTABLE_DIRS` names additional ones. The check fails closed with `executable_not_trusted`, path-qualified requests are unaffected because they already require an approval, and the `standard` preset is the only one whose behaviour changes.

- **refactor(persistence)**: Consolidate settings, sessions/history and Activity Timeline into the existing `agent_harness.db` (schema v18). Import legacy files once with transactional markers while keeping backups; use indexed session summaries and durable activity deduplication. Remove filesystem caches, JSON/JSONL write paths and the obsolete activity-outbox poller. API keys remain in Windows Credential Manager; diagnostics and terminal spool remain files.

- **refactor(client,cli,gui)!**: Remove built-in Office attachment extraction, the Open XML dependency and the OOXML benchmark. GUI picker/paste/drop and CLI attach/project-file selection now accept images and text/code only; DOCX/XLSX/PPTX attachments are refused. Process workspace documents with installed terminal tools or optional skills instead; no Office converter is bundled.
- **docs(workflow)**: Scale local verification to affected behavior rather than every edit or any persistence change; retain full matrices for shared schema migrations, durability, execution authority/approvals, protocol compatibility and releases. Allow intentional contract evolution and routine refactoring, define ADR criteria with concrete examples, and permit synthetic credentials in tests while excluding real secrets. Keep execution rules in AGENTS.md and reference them from CONTRIBUTING.md; runtime permissions and CI gates are unchanged.
- **fix(tooling)**: Native coding benchmarks now wait through automatic conversation-history persistence instead of cancelling before the first model step or before completion. Approval, user-input and reconciliation waits still stop the trial without automatic approval or Continue.
- **refactor(harness,backend,hosting)**: Retire the "Worker" vocabulary left behind by ADR-0012.
  `RuAgent.Runtime.Worker` namespace becomes `RuAgent.Runtime.Model`, and
  `WorkerV2StepService`/`WorkerV2StepResult`/`WorkerV2PreparedRequest`/`WorkerV2StepException` become
  `ModelStepService`/`ModelStepServiceResult`/`PreparedModelStep`/`ModelStepException`; the step exception message and
  stderr trace prefix follow (`model_step_*`, `ru_model_step_trace`). `RuBackend.Harness.Worker` becomes
  `RuBackend.Harness.ModelRunner`, with `WorkerProtocolException`/`WorkerUnavailableException` renamed to
  `ModelRunnerProtocolException`/`ModelRunnerUnavailableException`. `WorkerBroker*` in `RuAgent.Hosting` becomes
  `BrokerChild*`: the class manages the Broker child, not a worker, so the old name read as a dead worker process in
  `Program.cs`. Wire codes `worker_unavailable`/`worker_failed` and the durable `DirectModelStepId` literal are
  deliberately unchanged — both are stored values, and renaming them would orphan existing run records. No behavior,
  policy, route or permission change.
- **docs(harness)**: Remove the `Connector Adapter` term from `CONTEXT.md` (no code ever implemented calendar/task/mail adapters) and drop the `RuBackend:AgentHarness:Version` claim from `CONTEXT.md`, `backend-dotnet/README.md` and `docs/architecture.md` — no code reads that setting. Dated verification records keep their historical class names on purpose.
- **docs(tooling)**: The doc-consistency contract in `tests/test_current_documentation.py` no longer forces every one
  of the eleven current contract docs to restate the whole preset matrix and all fourteen trust/terminal terms verbatim.
  That blanket check was the duplication force, not a drift guard: `docs/README.md`, `shared-workspace-coordination.md`
  and `verification.md` each carried a copy of `CONTEXT.md`'s matrix. The full vocabulary now applies to the eight docs
  whose subject is the permission contract, and `docs/README.md` points at `CONTEXT.md` instead. Compensation: a new
  assertion still requires **any** contract doc that names `full_access` to carry the protected-path denial, and the
  pre-existing ban-list tests (`test_current_sections_do_not_claim_stale_worker_or_permission_models`,
  `test_current_docs_do_not_claim_durable_external_grants_or_full_access_authority`) continue to cover every doc.
  Verified by injecting a drift that removed the protected-path denial from a non-owning doc and confirming the new
  assertion fails the run.
- **refactor(gui)**: The empty state keeps only the workspace line and the greeting — the subtitle and the three starter chips are removed by owner direction — and the Light Meteor Shower theme is removed from Settings, the theme toggle and the preference store; a stored `light-meteor` preference falls back to Light instead of resurrecting the theme.
- **feat(gui)**: The terminal tab's mark is the `>_` prompt set in the app's mono font, replacing the boxed CommandPrompt glyph that read as a badge at chip size.
- **feat(gui)**: Welcome and motion polish: the empty-state hero names the workspace Ru is working in, enters with a staggered reveal, and cross-fades with the transcript when the first message sends or a session clears. The boot overlay's status line cross-fades between messages instead of flickering. All motion stays transform/opacity and reduced-motion aware.
- **feat(gui)**: The right side surface becomes two tiers: the floating summary card stays (session title, +/− edit
  totals, compact background-task rows without Stop), and its chevron opens a DSH-style full-height details panel with
  closable Changes and Tasks tabs, a `+` reopen menu, a shared `+added −removed` header, expandable edit diffs, per-row
  task Stop through `/tasks kill`, drag resize (280–560 px, persisted to `side-panel.json`), and a fullscreen toggle;
  closing the last tab or the strip's collapse returns to the card. One title-bar toggle (the panel glyph) parked
  immediately left of the system caption buttons hides and restores the whole surface, with an
  `InputNonClientPointerSource` passthrough region and the caption `RightInset` respected. A Files tab opens as the
  panel's default view and lists the session workspace as a lazy, bounded tree (folder-first ordinal ordering, the CLI's
  project-file skip sets, refresh, per-directory and whole-tree caps); the summary card's Changes and Tasks rows are
  click targets that open those tabs, Codex-style. The strip hovers as one chip block, scrolls without a visible bar when
  it cannot fit, and drag-reorders its tabs; the add control opens a real interactive terminal (ConPTY plus vendored
  xterm.js in WebView2) running the user's PowerShell in the session workspace — a user-only surface the Agent can
  neither see nor call, killed with the app or when the workspace changes, with the WebView2 runtime that ships with
  Windows 11. Tab switches and file-tree row loads animate, reduced-motion aware, and the collapse control draws the same
  panel glyph as the title-bar toggle. The Broker stays the only execution authority; the old corner show button is gone.
- **refactor(cli,harness)**: One CLI submission owner manages pending attachments, immutable queue admission, retry identity and accepted attachment cleanup, including cancellation during workspace trust. Durable tool-argument serialization and interpretation share one codec across recovery and approval binding, preserving existing audience, policy and error contracts.
- **feat(tooling)**: Add a custom multilingual coding benchmark with six Terminal-Bench/Harbor-style tasks and three SWE-bench-style issue repositories, external graders, reference self-tests, fresh Git baselines, patch evaluation, JSONL exports and opt-in native Ru RPC trials. Oracle validation is separate from live-provider quality; native grading is not a container or OS sandbox.
- **fix(broker,protocol,hosting,client)**: Review remediation: existing-file writes and deletes use the validated handle while competing writers and rename-over are excluded; patch rollback restores only changes still attributable to that patch. Existing writes retain a rollback preimage up to 32 MiB (`file_too_large` above that bound), update in place and flush; they are not crash-atomic replacements. Office extraction applies the text budget during traversal, rejects excessive DOCX nesting and preserves sparse XLSX columns. Native process handle lists retain their unmanaged storage through startup. Terminal spool claims belong to one session generation; stale writers cannot refund a reopened session or restore removed output. Host root claims use physical directory identity, mutex ownership survives asynchronous continuations, and startup probes readiness again before reporting a port conflict.
- **chore**: Stop tracking the benchmark's 44 generated `bin`/`obj` files and ignore future outputs; benchmark source remains tracked.
- **fix(client,backend,hosting)**: Third review round: SSE usage totals are connection-scoped and re-seed from durable usage at or before a resumed cursor, so a later poll can no longer report smaller totals than an earlier one; the single-instance lock also claims the canonical log root, so two hosts with different data roots sharing one `RU_LOG_ROOT` can no longer write the same `broker.json`; the starter reads the started host's exit code, so a port taken between the pre-check and the bind reports `public_host_port_conflict` instead of a misleading `public_host_start_timeout`; and the Host's `/skill <name>` command now enforces the same `requires:` check as the Broker's `skill` tool, through one shared `SkillRequirements`/`PythonAvailability` in the Protocol assembly.
- **fix(client,gui)**: Run creation replays one lost acknowledgement on the same endpoint with the original serialized request and idempotency key under a fixed deadline; exhaustion reports `agent_create_outcome_unknown`, and GUI Stop reconciles that same creation before cancelling its run while blocking overlapping creates.
- **fix(hosting,broker,backend,cli,gui)**: Second review round added a target-identity re-check before replace/delete; its remaining mutation race is addressed by the handle-based remediation above. Suspended start restricts handle inheritance to exactly the three std handles; the single-instance lock claims the data root before the port so two hosts can no longer share one `broker.json`; run creation checks a durable session tombstone (schema v17) so it cannot slip past a session deletion; spool writers reserve session bytes as they spill and report truncation when the spill file cannot open; a cancelled create observes its response and stops the late run instead of orphaning it.
- **feat(broker,cli)**: Skills may declare `requires: python`: the Broker probes PATH (file existence only, cached) and fails the model's `skill` load closed with `python_unavailable` when Python is absent; unknown requirement tokens fail closed as `unsupported_skill_requirement` naming the token.
- **docs**: Python is now allowed for optional product capabilities (default path stays in-process .NET; bundling an interpreter requires an ADR), and the "bounded everything" invariant was retired by owner direction.
- **fix(hosting)**: A second managed start no longer clobbers a live Host: the single-instance lock now reports held-vs-access-denied (the `Local\` fallback applies only to access-denied), a held lock fails closed as `public_host_already_running`, and the descriptor write refuses to overwrite a live instance's descriptor.
- **fix(broker)**: Initial mutation guarding denied competing writers during hashing. The later handle-based remediation above also excludes rename-over and replaces the existing-file `File.Replace` path.
- **fix(broker,protocol)**: Terminal processes start suspended, are assigned to the Job Object, and only then resume, so descendants spawned at startup cannot escape cancel/timeout; `SuspendedProcess` moved to Protocol for reuse and its stdin pipe inheritance was fixed (the child's stdin was an invalid handle).
- **fix(backend)**: Deleting a session cancels its in-flight runs and releases their registrations, so a deleted run can no longer keep the Host from idle shutdown.
- **fix(broker,protocol)**: Spool retention counts UTF-8 bytes: 1 GiB per call (the paging cursor bound stays a character count via `MaxSpoolFileChars`) plus a 2 GiB per-session spool quota with oldest-first eviction, and `truncated` reports the byte cap honestly.
- **fix(backend)**: Diagnostics log paging returns the oldest page after the cursor so every event is reachable, orders candidate files by parsed date instead of a culture-dependent path comparison, and formats/parses cursors and dates invariantly.
- **fix(cli,gui)**: Attachment extraction no longer drifts: the CLI enforces the 400k-character cap after every append (oversized parts are `TooLarge`), and the GUI decodes plain text with BOM detection so `\uFEFF` no longer leaks into prompts.
- **docs**: Route counts synced to 42 (build banner, CONTRIBUTING, ADR-0001 amendment) and ADR-0012 to the five-attempt retry; the guidance guard now also covers the build banner and CONTRIBUTING's loopback count.
- **feat(gui)**: The permission surface collapses to one control: the Settings preset block keeps its Plan/Standard/Full Access names with a truthful one-line description each, the duplicate composer preset box and the policy-rule management panel are removed (grants, tokens, and rules are no longer surfaced), and the approval card now reads "Allow (remember for session)" / "Always allow" / "Deny" — external-folder asks keep "Allow once" / "Allow this folder for session".
- **feat(harness,backend)**: One allow is remembered for the session: any `allow_once`/`allow_always` decision records the exact approved intent in an in-process Host ledger, and the runtime loop materializes those intents as run-scope allow rules on top of each run's durable policy snapshot, so a later identical call — including later in the same run — evaluates as allowed without another prompt. The memory is bounded (30-minute entry lifetime, per-session cap), cleared when the session is deleted, and dies with a host restart; deny, external-directory approvals (Broker session grant only), protected-path denials, the Broker's per-call evaluation, and the single-use authorization tokens are unchanged.
- **feat(gui)**: The question card: a run parked in `waiting_input` shows the model's question with optional answer buttons and a bounded free-text box; submitting posts the answer through the shared client and the run resumes, and the card re-arms from the replayed run log after a session reload.
- **feat(harness,backend,cli)**: New Host-intercepted `ask_user` tool (13th Protocol definition): the model can ask one question with optional suggested answers, the run parks in `WaitingUser` with a durable `input.requested` event, and the answer is posted through the new `POST /agent/v1/runs/{runId}/inputs/{inputId}` route (route 42) and returned to the model as that call's durable tool result. The call never reaches the Broker (no manifest or binding), a replayed/foreign/stale id fails as `input_stale`, the park survives a host restart through the `RetainedInputRehydrator`, and `ru agent answer <run-id> <input-id> [answer] [--json]` plus the chat `input_required` notice give the CLI the same out-of-band answer path as approvals.
- **feat(broker,protocol)**: Terminal output is no longer capped at 256 KiB with the middle lost: output past the in-memory window spills to a session-scoped spool file (retention ceiling 1 GiB), receipts and read pages name `spool_path`, `read_output` pages the file past the window, and the runner's total retention rises to match. Session removal invalidates output immediately; an open spill is deleted when its bounded task closes the writer, or at the next Broker start. Output past the ceiling reports `spool_truncated`.
- **feat(protocol,broker)**: Bounds loosened further per owner direction: background tasks per session 4 → 8; command arguments 64 → 128, each up to 4,096 characters (matching the path bound); file read pages 256 KiB → 512 KiB; grep queries up to 2,048 characters with offsets up to 50,000; terminal spools retained per session 16 → 32. Every bound stays capped and fail-closed.
- **feat(protocol,broker)**: Tool-bound parity bump from the cross-agent comparison: grep/glob `max_results` now allow 128 (the schema had stayed at 64 while the adapter accepted 128 — the exact false-rejection the catalog's own comment warns about), the shell script cap doubles to 32,000 characters, and a terminal spool page doubles to 64 KiB so large outputs page in fewer round trips.
- **feat(gui)**: The provider picker now leads with providers that already have a stored key (alphabetical inside each group), so signed-in providers no longer hide inside the ~190-row catalog; the green key dot still marks them.
- **feat(gui)**: The Models & Providers panel can now sign out of the active provider: a "Sign out" button appears beside the key field while a stored key exists (models.dev providers included — previously they could only be removed with the CLI's `/key remove`), removes it through the settings route, clears the field, and confirms with "Signed out of X. Paste a new key to sign in again."
- **feat(gui)**: Models & Providers panel redesign for clarity: the key row names the active provider ("Kilo Gateway API key") instead of the static "Models.dev API key", its description says where the key is stored and that saving is automatic, the connection status gains a tone icon (info/check/warning) with the raw catalog code moved to the tooltip, the action is the primary "Test connection" button with a hint about what it does, and a footer notes that keys are sent only to the chosen provider. The key boxes stay masked with no peek control, per the existing security contract.
- **fix(gui)**: The side panel now reserves only the width the chat column actually needs to clear it (plus a breathing gap): a wide window keeps the chat column centered in the full area instead of shifting it left, and narrower windows shift it by the minimum required.
- **feat(gui)**: Polish pass for motion and micro-details: the shared button styles fade a hover overlay and scale on press instead of flipping colors instantly, every shared button style keeps the system focus rectangle, the side panel and the new-messages pill fade/slide in (reduced-motion aware through the shared `UiTiming` gate), dropdown rows animate their hover, and the transcript list animates newly appended rows with the platform add transition.
- **feat(gui)**: Codex-style right side panel: a floating card at the top-right of the chat carries the session title, the running edit totals (+added −removed, summed from the transcript's edit rows), and the background-task list, which moves out of the composer flyout; a collapse control hides the panel to a small corner toggle. The panel only shows once the chat has messages and the window is wide enough for it to reserve its own space — the transcript, composer and approval card center inside the remaining width, so the panel never covers the chat. Tasks still list and stop through the Host's typed `/tasks` command, so the Broker stays the only execution authority.
- **feat(gui)**: Context-window flyout redesign: a titled header with the percentage as a status chip, the used/limit reading as the hero line, the segmented messages/overhead bar with a tighter legend, and the run-pin identity moved into a width-bounded footer well so long model ids wrap instead of clipping mid-id. The presenter frame now fits the fixed content width (the legend value's last glyph was clipped at the right edge), and the percentage renders invariant ("0.4%", not the locale's "0,4%").
- **docs**: Documentation audit and README rewrite: the README leads with an at-a-glance table and a component map, documents background tasks, and states the current test total; the capability map gains the background-task row and the corrected eleven-oracle count; the tool matrix and backend README document the foreground-to-background move; the TUI limitations page drops a stale duplicate-launcher note; the Python dependency page records the 2026-10-07 venv slim; and the dated image-verification record no longer repeats a stale project list.
- **feat(harness,gui)**: Background-task visibility for the model and the user: the prompt context now carries one bounded `background_tasks` reference reporting tasks that appeared or changed state since the previous model step (so a finished background command is noticed without polling, and a probe failure stays silent), and the composer gains a Tasks flyout that lists the session's tasks and stops one. Both ride the existing `/tasks` command, so the Broker stays the only execution authority.
- **feat(broker,tools)**: Foreground terminal commands now behave like the mainstream agents: a command that outlives
  its approved `timeout_ms` window is **moved to the background** instead of being killed, returning
  `moved_to_background` with its `execution_id` (page it with `mode=read_output`, stop it with `mode=kill`); the task
  keeps running to the background lifetime (30-minute default, 2-hour ceiling). The envelope deadline no longer bounds
  terminal executions — it is a control-RPC budget — so long commands run to their own timeout instead of being cancelled
  at roughly ten seconds, and a cancelled foreground command kills its task and waits for the process tree to be reaped
  before reporting. Session task control is exposed to the Host: the `session.tasks` Broker message lists the session's
  bounded background tasks and stops one by id (`unknown_background_task`/`background_task_not_running` fail closed), and
  the typed command channel accepts `/tasks [kill <execution_id>]` through the existing command route.
- **feat(broker,tools)**: Background terminal tasks, following the mainstream local-agent pattern (Claude Code's `run_in_background`/`TaskOutput`/`TaskStop`): `bash` accepts `background: true` on `run`/`shell`, returns immediately with `execution_id` and `state=running`, pages live text plus `state`/`exit_code` through the existing `mode=read_output`, and stops the task through `mode=kill`. Tasks are session-scoped and Broker-owned: at most four run at once, a task is bounded by a lifetime (30-minute default, 2-hour ceiling via `timeout_ms`) instead of the standard-window approval gate, it is killed at the cap (`expired`) or on kill (`killed`), and a Broker restart drops every task (`unknown_background_task`). The kill path now kills the process tree by parentage before the Job Object, closing a pre-existing race where a descendant spawned before the job assignment landed survived a kill or timeout.
- **feat(cli,gui)**: More approval reasons can be remembered as project allow rules: the terminal classifier reasons (external cwd, untrusted cwd, network, external argv/executable, unparsed shell syntax, unclassified form) and the git reasons (submodule, directory override, config override, config mutation) join the existing set on both surfaces. Protected paths, user ask rules, and external-directory asks stay one-time (external folders keep the session grant). The Broker and Host are unchanged: every remembered rule binds the exact intent, deny/ask rules keep precedence, and a fresh single-use token still authorizes each execution.
- **feat(broker,policy)**: Permission semantics match the mainstream agents per owner direction. Protected paths shrink to the harness self-protection core (`agent_harness*`, `harness_key*`, runtime descriptor and broker descriptor files) plus user-added `RU_PROTECTED_PATHS` entries; `.git`, `.env*`, `.ssh`, cloud-CLI homes and credential stores are ordinary targets that follow the preset profile (external access asks under `standard`, is automatic under `full_access`). `plan` becomes strictly read-only: terminal and mutation are denied outright (`plan_preset_read_only`) instead of asking per change, while external structured reads ask like `standard`. `full_access` becomes the skip-all mode: the 15-minute terminal-window ask no longer fires there (the 30-minute hard maximum still bounds every preset). The interactive confirmation gates (`--confirm-full-access` / GUI dialog), Broker execution authority, single-use approval tokens, and fail-closed no-substitution are unchanged.
- **feat(harness,broker)**: Model-facing bounds loosened per owner direction: conversation blocks clamp at 30,000 characters (was 6,000), the runtime reference list keeps 32 references (was 16; up to 30 tool results plus the omission notice and workspace activity), the base context captures 32 complete turn pairs (was 8), an assembly overflow degrades to the newest references plus a note instead of failing the turn, provider transients get four bounded retries (2/5/10/20s backoff; was two), file listing/grep/glob pages return up to 128 results (was 64), and the terminal spool retains 16 outputs per session (was 8). New runs always use native tool calling: the capability registry no longer gates Responses/Messages to declared models, so a model that cannot call tools fails at the provider with a bounded code instead of being quietly downgraded to the one-object selection path.
- **feat(gui)**: Context meter flyout redesign: a wider padded panel (208–248px), a 13px used reading, a rounded 6px track and fill (micro-pill radius) replacing the square 4px rule, and a 12px legend scale; the composer ring grows to 28px with a 20px ring.
- **feat(gui)**: Model picker redesign: the search field is a rounded well on the canvas fill with an accent focus border, rows grow to 34px with 2px gaps and rounded hover, the free tag becomes a muted chip, and section headings get room to separate groups; the flyout widens to 352px with bottom breathing room.
- **fix(gui)**: Agent-feed labels ("Thought for x", "Searched", "Edited"…) drop the SemiBold weight: beside 14px regular message text the bold label read as a heading bigger than the message it describes. The two-steps-smaller size and the ink color stay, so the message remains the visual focus.
- **fix(gui)**: The message composer now takes its text size from the shared message typography (default 14) instead of a fixed 16, so typing matches the transcript and the Message text size setting applies while a session is open.
- **fix(backend)**: A read that loses the Broker connection after dispatch now returns the bounded `{"error":"transport_failure"}` result instead of empty content; previously the model history had no tool result for that call and the next step failed as `model_history_invalid`. Mutations keep `OutcomeUnknown` and a reconciled resume keeps a result to project.
- **feat(harness)**: Structured read, grep, and terminal-output prompt references retain their source metadata and expose tool-specific cursors without changing durable Broker receipts. Recovery notes now name safe next actions by failure code. Offline scripted read/grep traces exercise CLI-to-Broker wiring only; provider quality remains unmeasured, and unattended terminal paging still stops for explicit approval.
- **fix(api)**: Run creation and idempotent replay now return the narrow create response DTO; enriched provider metadata remains on run detail. This keeps the strict shared client compatible with the Host's expanded detail response contract.
- **fix(harness)**: Runtime prompt references share the reference cap across tool results, omission notice, and available workspace activity, preserving the activity entry when all sources are present.
- **feat(harness)**: Encrypted session work state now retains bounded, source-linked user intent and only receipt-backed TODO candidates; it is bound to the current workspace identity, included as untrusted model guidance, updated atomically with run/receipt events, and removed with session artifacts. This is session/workspace workflow context, not global memory or permission.
- **feat(runtime)**: OpenAI Responses uses native function calls. Tool outputs follow their provider call IDs; bounded encrypted continuation items stay internal and survive run/Host restart, while approvals are re-evaluated under the current Broker lease. Unsupported capability and malformed continuation fail closed without protocol substitution. Offline fake-wire and Host/Broker tests verify wiring; they do not measure live provider quality.
- **feat(runtime)**: Anthropic Messages uses native `tool_use`. Ordered `tool_result` IDs/error flags and signed or redacted thinking blocks survive in encrypted internal continuations; legacy text-selection pins remain fixed. Host/Broker tests cover reads, dependent writes and fresh approval after restart using only a synthetic offline wire.
- **fix(harness,persistence)**: Run provider pins now persist the model label, protocol, calling mode, exact known context window and source/version, plus output reserve. Prompt identity and compaction budget read the same pin after settings changes/restart; unknown windows use a conservative bounded cap, and bootstrap failures are persisted before model invocation. Native batching wording is limited to native mode; text-selection remains one JSON object.
- **feat(gui,cli)**: Retained-run context identity, compaction/omission evidence, and usage ownership come from the run's durable pin and events: the meter scopes to the active run and its latest compaction boundary, compaction activities carry run+sequence identity, and stale activity/summary callbacks from a replaced run or session are dropped instead of rendered. Handoff previews show source run/time and stale-workspace warnings; native keyboard/resize acceptance remains user-operated.
- **refactor(cli,gui,backend)**: Selected saved-work handoff removed by owner request: the composer button and `/handoff` command, the shared formatter, the run-detail `work_state_*` projection fields, and the selected-handoff evaluator scenario are gone; cross-session continuity stays with session resume and repo guidance files.
- **fix(client,backend)**: Preset version negotiation uses the authoritative `session_id`/`current_version` from a 409 and fails closed on malformed metadata instead of guessing versions 0..3; a durable session now keeps working after more than four preset updates.
- **fix(backend,harness)**: A post-dispatch transport loss on a read returns a bounded `Failed/transport_failure` receipt with `sideEffectsPossible=false` instead of masking the condition as `decision_stale`; generic pre-dispatch read retries are unchanged.
- **fix(harness)**: Failed tool receipts keep a bounded `spool_id` when the Broker retained terminal output, so a failed command's diagnostics can be paged with `bash mode=read_output` without rerunning it; raw output still never enters failure content.

- **fix(client,gui)**: Parser response tạo run nhận và kiểm tra hai trường provider/model tuỳ chọn từ Host, cùng giới hạn với run-detail. Trước đây Host đã tạo run nhưng client ném `unknown_field` với `provider_backend`, khiến GUI không gửi được chat và không theo dõi run đã tạo.
- **fix(gui)**: Lỗi gửi chat giữ nguyên trên composer khi chưa tạo được run, thay vì chớp rồi biến mất do panel bị ẩn. Chat mới chụp ID session sau khi tạo session để callback acceptance xoá đúng draft; lượt gửi bị từ chối vẫn giữ prompt và attachment để thử lại. Run kết thúc trước lượt UI dispatch vẫn xác nhận acceptance; đổi session hoặc teardown vô hiệu callback cũ.

### Added

- **fix(broker)**: Git read tự động chặn external diff/textconv, fsmonitor và pager của repository; nhánh managed commit giữ hợp đồng preview/hash. `cat-file --filters` cần approval. Read lấy content/SHA-256 từ cùng handle đã kiểm tra path/hard-link, hỗ trợ cancellation và deadline hash; managed Web không dùng proxy môi trường/hệ thống.
- **fix(harness)**: Pin provider/model/endpoint/protocol và reasoning options trong SQLite trước request model đầu tiên, không lưu secret; restart dùng đúng selection đã pin, run cũ thiếu selection fail closed. Compaction bảo vệ prompt của run hiện tại và replay theo run version thay vì timestamp.
- **fix(gui,client)**: Hủy được run ngay trong Creating; response đến muộn được cancel. Draft/attachment chỉ clear sau acceptance đúng session, được giữ riêng có giới hạn và từ chối đổi phiên nếu vượt cap. Picker/paste/drop kiểm tra lại cap và session generation sau await; clipboard image dùng cùng normalization/cap với picker. Cancellation lúc khởi động Host không còn bị báo thành port conflict.
- **fix(sessions)**: Import báo đúng số message đã lưu và mọi entry bị bỏ bởi filter/retention/cap; trả `partial_import` và không giữ session rỗng khi toàn bộ nội dung không lưu được.
- **feat(harness)**: Chặn vòng lặp thất bại gồm hai hoặc ba batch tool lặp lại; xét tối đa 96 context entries, giữ budget hai repetition notes rồi dừng bằng `repeated_tool_call`. Tool có tiến triển hoặc side effect chưa xác định không bị coi là failed cycle.
- **feat(cli)**: Ctrl+P mở command palette; PageUp/PageDown, Ctrl+Home/End đọc transcript trong lúc streaming, báo output mới khi rời tail. Lịch sử hiển thị có cap kể cả nội dung tool/diff thu gọn; không thay đổi durable context.
- **fix(persistence)**: Migration đọc hết SQL batch trước khi tăng schema version, rollback cả batch nếu statement phía sau lỗi; v13 thêm index lookup workspace theo session. Pin provider kiểm tra đúng account tương ứng trước khi đọc credential.
- **feat(cli)**: `/new`, `/sessions [query]`, `/resume`, `/follow` và `/files [query]` dùng chung dispatcher. Khôi phục approval cần quyết định rõ ràng và kiểm tra run version; composer của retained run đọc provider/model đã pin. Prompt queue giữ riêng context, attachment và idempotency key; `/retry` giữ thứ tự khi submission bị từ chối, lệnh sửa cấu hình vẫn dùng được khi queue tạm dừng.
- **fix(cli,client)**: Parser run-detail nhận metadata provider/model tuỳ chọn và giữ tương thích response cũ. `/continue` trong chat từ chối run của phiên khác; follow/continue hiển thị đúng preset và selection đã pin, đổi sang phiên chưa có title xoá title cũ. Hint row giữ Tab completion và thêm phím palette/scroll khi đủ chỗ.
- **fix(sessions,persistence)**: Listing có cap metadata/parse/result, ngân sách đọc thật 32 MiB và deadline; cache TTL một phút, workspace lookup giới hạn theo ID đã trả, GUI báo danh sách thiếu. Xoá recovery mapping/payload cùng transaction để không để payload mồ côi khi thao tác sau lỗi.
- **fix(broker)**: Help giữ phần mở đầu khi heading khớp truy vấn và luôn giới hạn excerpt ở 2.000 ký tự, kể cả dòng dài; cắt không làm vỡ UTF-16 surrogate pair.
- **feat(cli)**: **Chọn lệnh trong danh sách `/` là chạy luôn, không phải bấm Enter hai lần.** Enter trên lệnh đã đủ trọn vẹn sẽ chạy ngay, nên thẻ option của `/model`, `/reasoning`, `/key`… mở ra luôn thay vì phải đợi lần Enter thứ hai. Lệnh bắt buộc có tham số (`/attach`, `/detach`, `/rewind`) vẫn được điền vào ô composer để anh gõ tiếp; **Tab** chỉ chèn lệnh và không bao giờ chạy. `InteractiveLineReader.NeedsArgument` là nơi duy nhất giữ danh sách đó, cạnh `IsReportCommand`.
- **feat(cli)**: **Panel nổi thành thẻ trên nền tối, không khung vẽ.** `TuiCard` + `TgCard` đổi các panel nổi từ khung `╭─╮│╰─╯` sang **thẻ có nền đặc**: bề mặt làm ranh giới nên không cần ký tự khung nào. Nền thẻ `#262626` — cố ý sáng hơn `SurfaceRgb()` (`#141414`) vì màu đó chính là nền terminal, thẻ tô bằng nó sẽ không có cạnh. Bên trong: tiêu đề đậm bên trái với gợi ý `esc` bên phải trên cùng dòng, **ô tìm kiếm**, dòng được chọn là **bar màu cam full-width chữ tối có dấu `●`**, metadata căn phải, dòng footer. Dòng mang **vai trò** (`CardRowKind`) chứ không mang màu, nên composer vẫn là phép tính thuần test được không cần terminal và chỉ `TgCard` quyết định vai trò nào trông thế nào.
- **feat(cli)**: **Gõ trong panel chọn giờ lọc thật.** `ChoiceList` đã có `Filter`/`TryAppendFilter` từ trước nhưng ở chế độ Terminal.Gui `OnPanelKey` bỏ qua `Character`, nên ô `Search` trong thẻ sẽ là nhãn trên một danh sách không lọc được gì. Nay `Character` nối vào `TryAppendFilter` và `Backspace` vào `TryTrimFilter`.
- **fix(cli)**: **Footer của thẻ tài liệu bị cắt khỏi màn hình.** `PageSize` trừ 2 dòng khung cũ trong khi thẻ tốn 4 (spacer + tiêu đề + spacer + footer), nên dòng cuối rơi ra ngoài viewport và không được vẽ.
- **feat(cli)**: **Lệnh chỉ báo cáo mở cửa sổ xem riêng thay vì đổ thẳng vào transcript.** `/tree`, `/status`, `/stats`, `/tokens`, `/help`, `/export`, `/attachments`, `/history` giờ hiện trong `TgDocumentPanel` — một cửa sổ đọc được nổi trên transcript, cuộn bằng ↑↓/PgUp/PgDn/Home/End, đóng bằng Enter hoặc Esc. **Đóng cửa sổ không mất gì**: các dòng đó vẫn được in vào transcript như trước, nên vẫn cuộn lại đọc được. Bắt output bằng cách cho `HumanOut` của cả hai đường ghi trỏ vào buffer gom trong lúc chạy lệnh, nên không phải sửa từng lệnh và cửa sổ hiện đúng những gì lệnh in ra; lệnh có side effect (`/model`, `/backend`, `/key`, `/reasoning`, `/delete`) và lệnh cần quyết định vẫn giữ nguyên composer + panel chọn. Khung cửa sổ dùng chung hàm viền với `SlashDropdown` nên trông đồng bộ với các panel khác. Dòng được **bẻ cứng theo ô** (`TuiText.HardWrapLine`, tách ra dùng chung với transcript) chứ không bẻ theo từ — output căn cột của `/tree` sẽ mất hình dạng nếu bẻ theo từ.
- **feat(cli)**: **Wordmark "ru agent": "ru" xanh aurora, "agent" xám sáng, bóng chéo tam giác.** Nửa "ru" dùng aurora `#00e676` (mặt tối `#00af5f`) qua token palette mới `Aurora`/`AuroraDim` (256-color index 48/35, basic16 bright-green/green), nửa "agent" xám sáng `Bright` (mặt tối `Meta`); nắng chiếu từ trên-trái nên mặt sáng thu hẹp dần sang phải, bóng dâng thành hình tam giác; áp dụng cả classic lẫn Terminal.Gui.
- **feat(cli)**: **Sao băng chấm bằng braille, mỗi ô một chòm nhiều chấm li ti.** Một ô chỉ chứa đúng một glyph, và
  không glyph nào vẽ được nhiều chấm — đó là trần khiến mọi vệt trước đều thưa. Braille phá trần đó: `U+2800` cộng một
  bitmask bật tùy ý tám chấm trong lưới 2×4 của một ô, nên sao băng giờ là một bức tranh chấm, mật độ chấm tạo hình còn
  bảng màu tạo độ mờ. `MeteorPath` là **đường thẳng 45°** — mỗi bước lệch đúng một cột và một hàng, không nội suy: vệt
  chính là bậc thang các ô meteor đứng trên nên không thể hở. Cất cánh ở 62% ngang / 12% dọc (80×24 → 20 ô, 200×60 → 52
  ô), số bước bị chặn bởi cạnh trái và số hàng trống cho cụm đầu. Đầu chỉ là **một ô 4 chấm** `Bright`, đều bề rộng với
  mọi ô đuôi — cụm 3×3 rồi đến hình chữ thập 5 ô đều phình ra thành thiên thạch to. Đuôi 14 ô: 4 chấm rồi 3 rồi 2 chấm,
  `Meta`; ô nào sát đầu giữ `Bright` để đầu nổi lên. Nhanh gấp đôi: **25ms/frame** (trước 80ms). **Nền sao rải lại mỗi
  vòng cooldown**: `StarCell` nhận thêm một `seed`, và view đổi seed theo chu kỳ sao băng nên sao nhảy sang vị trí khác
  sau mỗi lượt thay vì đứng chết một chỗ suốt phiên. Băm theo `(col,row,seed)` nên trong một chu kỳ bầu trời vẫn đứng yên
  — repaint hay resize không làm nhấp nháy. **3 sao băng chia ra bay, mỗi con cooldown 14s**: lượt cất cánh của chúng
  trải đều quanh một vòng lặp 14 giây (`MeteorCooldownTicks` = 14 000ms / 18ms), nên **không bao giờ có hai con cùng
  bay** — mỗi lượt cách nhau ~4.7s, nghỉ ~4.4s giữa hai mươi; mỗi con một điểm cất cánh (62%/78%/44% ngang) và tự lo
  `seen` riêng, vì dùng chung sẽ khiến con đến sau **xoá vệt** của con đi trước. **Đường cong bay**: đầu chuyển động theo
  `ease²` nên trôi chậm lúc rời điểm rồi phóng vút khi lao xuống, thay vì lấy đều một ô mỗi tick. Bay 18 tick,
  **18ms/frame**. Đường bay kéo dài **15 ô qua hàng cuối** (bằng độ dài đuôi + 1) và mọi ô đã ra ngoài khung thì bị bỏ:
  từng chấm giữ nguyên sắc độ và chỉ mất đúng lúc ô của nó chạm biên, nên **cả đầu lẫn đuôi** đều bị cắn dần từ dưới lên
  thay vì mờ cả khối hay chớp mất nguyên một khung. Hành trình rút còn 26 tick bay + 16 tick nghỉ cho khớp đúng độ dài
  đường — trước là 34 + 28, tức 14 tick cuối meteor đã ngoài màn hình nên đứng yên vô ích. **Mọi mask đều giữ sáng `dot4`
  + `dot7`** — hai đầu của đường chéo 45° trong ô: vệt đi vào ô ở góc trên-phải và ra ở góc dưới-trái, nên thiếu một đầu
  là đứt vệt ngay tại đó; mask cũ bật `dot1` + `dot7` (cùng cột trái) nên đuôi không nối được vào cụm đầu. Vùng sáng
  quanh đầu chỉ tô **phía sau** (`head - 2 .. head`): tô cả phía trước mũi tên sẽ dựng thêm một cục sáng nữa dọc đường và
  cắt vệt làm hai đoạn rời.
- **feat(cli)**: **Nền sao kiểu MiMoCode cho màn hình chờ.** Sao ấm thưa deterministic theo hash `(col,row)` (không nhấp nháy khi repaint), chỉ trên engine Terminal.Gui; classic giữ nền tĩnh.
- **refactor(cli)**: xoá TUI full-screen classic (AltBuffer) — còn Terminal.Gui + sequential fallback. Toàn bộ renderer AltBuffer/sticky-footer/type-ahead (`TuiAltBuffer`, `TuiStickyRegion`, `TuiScreenLayout`, `TypeAheadSession`, `PendingPromptSlot`) đã bị xoá; `agent chat` chỉ còn hai chế độ: Terminal.Gui full-screen (mặc định khi terminal đạt cổng) và sequential fallback (redirect, `--json`, `--classic`, `NO_COLOR`, `TERM=dumb`, viewport < 80×24, handover từ TG). Biến `RU_TUI_ENGINE` bị bỏ hoàn toàn; `--classic` giờ nghĩa là xuất sequential.
- **fix(cli)**: **TG: bỏ nền xám khung nhập, viền xanh lá.** Khung composer giờ chỉ có viền `┌┐└┘` màu xanh lá (`Ok`, `#7fd88f`) trên nền mặc định terminal; không còn dải xám — dòng input/meta/ghost đều trong suốt theo nền.
- **fix(cli)**: **TG: nền xám không còn lấn ra ngoài viền khung nhập.** Khung composer đổi nền view về mặc định terminal (viền nằm trên nền đen như bản classic) và tự tô dải xám bên trong viền — trước đó Terminal.Gui phủ nền xám lên cả hàng/cột viền nên dải xám trông tràn ra ngoài khung.
- **fix(cli)**: **TG: Enter bền hơn + trả lại wordmark "ru agent" + log chẩn đoán phím.** `Enter` giờ nhận cả `KeyCode.Enter` (CR) lẫn line feed `(KeyCode)10` — một số đường IME/console gửi LF nên Enter trước đây rơi vào khoảng không; màn hình chờ có lại wordmark khối 2 tông "ru agent" (ẩn khi transcript có nội dung, hiện lại sau `/clear`); bật `RU_TUI_DEBUG=1` sẽ ghi mã phím + quyết định submit vào `%TEMP%\ru-tui-debug.log` để soi ca Enter bị nuốt.
- **fix(backend)**: **Sửa managed host crash lúc khởi động (`public_host_start_timeout`) khi mở Ru trong cmd.** `AddHostedService<T>` chỉ đăng ký `IHostedService` chứ không đăng ký type `T`, nên probe idle-shutdown resolve `AgentRuntimeLoopService` ném "No service for type 'AgentRuntimeLoopService'" ngay lúc host start — chỉ xảy ra ở managed runtime, đúng đường CLI spawn host. Nay loop được đăng ký singleton và hosted registration trỏ vào chính instance đó (không tạo hai loop), kèm regression test pin descriptor tồn tại. Lưu ý vận hành: CLI trong repo ưu tiên host ở `bin/Release/.../publish` trước Debug, nên sau khi sửa backend phải chạy `build.bat` để bản release mang fix.
- **fix(backend)**: **Managed host tự tắt khi rảnh — đóng CLI không còn bỏ lại backend chạy mãi.** Host managed (do CLI/GUI spawn nền) trước đây chỉ tắt khi GUI đóng hoặc gọi `/host/shutdown`; nay nó tự shutdown sau **10 phút** không có request nào đang mở (kể cả stream), không có request mới, và không còn run nào đăng ký (run đang chạy/parked vẫn giữ host sống để tiếp tục). Cấu hình `RU_HOST_IDLE_MINUTES` (mặc định 10, `0` = tắt hẳn); client tự khởi động lại khi cần qua `GetOrStartAsync` nên CLI/GUI không bị gián đoạn. Không thêm route nào (vẫn 41).
- **feat(cli)**: **Gửi ảnh từ TUI: `/attach`, `--image`, Ctrl+V clipboard.** `agent run --image a.png` (repeatable, tối
  đa 4) và `agent chat --image` nạp sẵn pending; trong chat có `/attach <path>` (ảnh, text/code, .docx/.pptx/.xlsx),
  `/attachments` liệt kê và `/detach <n> | --all`. Ctrl+V đọc clipboard Windows bằng P/Invoke (file drop, DIB/DIBV5 → PNG
  tạm, text path; STA thread bounded, không WinForms) và dán text khi clipboard không có ảnh. Ảnh đi qua pipeline
  validate–resize–encode: cap đọc 10MB, cap 2048px, re-encode >4MB hoặc định dạng ngoài wire (BMP/GIF→JPEG, PNG alpha giữ
  PNG, EXIF orientation được áp), WebP pass-through chỉ khi header chứng minh ≤2048px/≤4MB, chặn sớm 4MB decoded/5.6M
  data URL/20MB tổng; lỗi bounded (`image_not_found`, `image_too_large`, `invalid_image`, …). User block hiện `[image n:
  name]`/`[file n: name]`, hint row đếm attachment, temp `%TEMP%\ru-img-*` xoá khi gửi/detach/thoát chat; challenge
  workspace trust bị từ chối thì pending được khôi phục nguyên vẹn. Pre-check vision chỉ cảnh báo (backend vẫn là nguồn
  chân lý, fail-closed `vision_unsupported`).
- **feat(cli)**: **Text/Office attach inline vào prompt.** Text/code đọc UTF-8 có BOM (cap 5MB), .docx/.pptx/.xlsx qua extractor OOXML port từ GUI (cap 400k ký tự, entry 16MB, 4096 entry, 200 slide, DTD prohibited) rồi chèn thành fenced block `[Attached file: name (size)]` + ```` ```ext ```` đúng format GUI; prompt tổng > 16k ký tự bị chặn trước khi POST với thông báo `prompt_too_large` bounded.
- **feat(cli)**: **Header hiện context meter và session cost kiểu OpenCode.** Client đọc thêm `context_length` + `cost` (input/output/cache) từ `/models`; header hiện `39,413  20%  ($0.29)` — percent theo bước lớn nhất như meter GUI, cost tích luỹ theo rate published (chỉ hiện khi đã có rate), cập nhật realtime theo usage frame và refresh khi `/model` hoặc `/backend` đổi. Backend parse thêm `limit.context` từ models.dev vào catalog (field `context_length`), lợi cho cả GUI.
- **fix(cli)**: **Copy lỗi ảnh/prompt đầy đủ trên cả hai surface.** `AgentFailureCopy` bổ sung `image_limit_exceeded`, `image_too_large`, `invalid_image_mime`, `invalid_image_base64`, `invalid_prompt`; `TuiFailureCatalog` và test parity phủ các mã mới.

- **feat(cli)**: **TUI clone giao diện OpenCode (bản screenshot chính thức) — visual + hành vi sẵn có.** Toàn bộ khung
  AltBuffer đổi sang ngôn ngữ thị giác của OpenCode: palette tối mới (`#5c9cf5` / `#9d7cd8` / `#fab283`, panel `#141414`,
  element `#1e1e1e`, viền `#484848`; truecolor → 256 → 16 → none như cũ); header 1 dòng `# <title>` + tally token bên
  phải (title đọc từ session document, bounded 3 probe, tally repaint theo usage frame); user block viền trái xanh `▌`
  trên nền panel; assistant prose trần (bỏ header `◆ Ru`); tool call thành dòng inline `✱ Search "q" (18 matches)` / `→
  View file` / `← Edit file (+3 -1)` / `$ command` — icon theo tool, muted, đỏ khi fail, diff giữ sau `ctrl+o` kèm
  affordance `· ctrl+o`; thinking gọn thành `Thought · ctrl+o`; footer 6 dòng: agent bar `▪ Ru · <model>`, composer khung
  4 dòng (input + dòng `Ru  <model>  <provider>`, nền element, caret trong ô nhập), hint row (`⠋ esc interrupt` khi chạy
  / đường dẫn workspace khi idle; phải `/ commands  tab complete  ctrl+o expand`); landing đổi sang wordmark khối 2 tông
  "ru agent" (muted/bright) và bỏ starfield + braille art + twinkle; sau đó Phase B bổ sung cost/context meter. Fallback
  sequential (redirect/json/classic/dumb/NO_COLOR/<80x24) giữ nguyên hành vi.
- **feat(cli)**: **Khung nhập cao hơn.** Composer stack thêm hai dòng đệm xám (một trên, một dưới ô nhập) nên khung thở hơn; footer thành 7 dòng (composer 6 dòng + hint row), transcript giảm tương ứng.
- **feat(cli)**: **Khung nhập nền xám.** Nền trong khung composer đổi từ gần đen `#1e1e1e` sang xám `#333333` (256-color: 236) và phủ liền cả dòng (ô nhập + dòng meta, kể cả padding — mỗi đoạn chữ reset bút màu đều được phủ lại nền); chỉ khung nhập đổi, các surface khác giữ nguyên.
- **feat(cli)**: **Khung nhập vuông góc và provider gọn trong dòng meta.** Composer bỏ bo góc, chuyển hết sang góc vuông `┌ ┐ └ ┘` (áp dụng cho cả bản full-screen lẫn sequential); dòng meta chỉ hiện tên provider (`kilo`) thay vì id đầy đủ (`models.dev:kilo`), provider không có tiền tố giữ nguyên.
- **feat(cli)**: **Footer gọn hơn: bỏ agent bar, chip `Standard` trong composer, bỏ preset khỏi nhãn dưới.** Bỏ hẳn dòng `▪ Ru · <model>` phía trên khung nhập — footer còn 5 dòng (khung composer 4 dòng + hint row) nên transcript được thêm 1 dòng; dòng meta trong khung mở đầu bằng `Standard` thay vì `Ru`; nhãn trái dưới khung chỉ còn đường dẫn workspace (bỏ hậu tố ` · standard`/preset).
- **fix(cli)**: **Title probe không còn chặn cleanup khi Ctrl+C giữa turn.** Probe chỉ chạy khi AltBuffer bật và không rethrow `OperationCanceledException`, nên cancel vẫn đi tới `EndTurn`, đóng sticky và POST cancel run server-side; trước đó một cancel đúng lúc cuối turn có thể bỏ qua các bước này.
- **feat(harness)**: **Auto-recovery v1: bước model chết vì lỗi sửa được thì tự hồi phục bounded thay vì giết run.**
  Trước đây mọi dead-end của một model step đều kết thúc run; nay năm cơ chế giữ run sống và trả feedback durable
  (`[HARNESS RECOVERY]`, `ModelContextNote` audience `ModelContext`) về **đúng model/provider/tool đó**, không thay thế
  backend: (1) prose sau tool receipt lỗi/unverified (`unverified_after_tool_failure`) nhận 2 note; (2) final step rỗng
  (`empty_model_reply`) nhận 1 note; (3) tool call/selection bị runner từ chối (`model_tool_call_invalid`,
  `model_tool_call_unavailable`, `invalid_selection`) nhận 2 note, run vẫn `Running` kèm `RunNoteAdded` +
  `ModelStepCompleted *_advised` + activity Retry; (4) broker mang repair hint vào tool receipt để model thấy đúng lỗi
  cần sửa; (5) provider transient cạn 3 retry (`provider_rate_limited`, `provider_timeout`, `provider_server_error`,
  `provider_transport_error`) park run sang `waiting_user` + `ContinueRequested` giữ nguyên mã provider, không
  `RunFailed`, `Continue` mở budget window mới và thử lại cùng provider. Trần chung 6 note/window, đo trên các note còn
  thấy trong context đã assemble (compaction có thể gộp note cũ ra khỏi count); hết bound thì fail đúng mã gốc như cũ,
  còn approval-decision deny/reconciliation không đi qua recovery — một receipt `policy_denied` lặp lại rồi prose vẫn
  theo bounded unverified-note với chính mã deny làm terminal. Kèm hai bản sửa: chỉ payload model-readable mới được bind
  vào model context (assistant `InternalOnly` không còn gây `context_payload_forbidden` khi note recovery chạy trên
  SQLite), và attempt bị park reset partial stream trước khi `Complete()` để lượt Continue không nối vào text dở dang.
- **feat(gui)**: **Feed: copy terminal.** Dòng terminal có nút copy output của riêng nó.
- **feat(gui)**: **Code/table copy, quote bar, image domain.** Code block có header ngôn ngữ + nút copy, nền riêng; bảng có nút copy TSV và cell select được; quote có gạch accent; ảnh remote hiện kèm domain, không tự tải.
- **fix(web)**: **Kết quả search có snippet thật.** HTML engines trước đây chỉ trích title + URL nên snippet toàn chữ giả "Search result", model mù phải fetch từng link. Nay trích snippet theo từng engine (Bing `<p>`, DuckDuckGo `result__snippet`, Google `span.st`), thiếu mới rớt về placeholder.
- **feat(gui)**: **Nhịp message kiểu DeepSeek.** Bong bóng user thành lozenge không viền, chữ thoáng hơn (line-height theo cỡ chữ ×1.7, đoạn cách 12px).
- **fix(gui)**: **Đoạn chat không bị cắt ngang câu nữa.** Activity tới giữa lúc chữ còn stream thì điểm cắt lùi về đầu dòng, phần còn lại chảy tiếp ở đuôi bên dưới thay vì gãy giữa chừng.
- **fix(gui)**: **Narration không hiện hai lần nữa.** Câu model nói vừa stream vào prose vừa có dòng feed riêng nên đọc trùng. Feed giờ ẩn dòng narration, prose giữ câu chữ.
- **feat(gui)**: **Bảng thật, highlight code, link ảnh.** Code fence tô màu theo ngôn ngữ (csharp, python, powershell, json, xml, sql, bash, yaml, diff; màu theo theme) bằng tokenizer nội bộ không thêm dependency. Bảng vẽ Grid UI thật (header đậm, lưới, tối đa 8 cột × 50 dòng) thay cho lưới chữ. Ảnh remote không tự tải (tránh tracking) mà thành link bấm được.
- **feat(gui)**: **Render markdown bằng engine Markdig chuẩn.** `MarkdownBlock` tự parse tay chỉ biết heading/bullet/bold/inline-code nên nhịp đoạn cụt, thiếu table/checklist/gạch ngang/link/ảnh. Nay parse qua Markdig pipeline (CommonMark + tables, task lists, strikethrough, autolinks): xuống dòng đơn ở cùng đoạn, list lồng nhau thụt lề, quote/table/code block riêng, link thành hyperlink, ảnh thành nhãn text. Lá lạ rớt về text thường chứ không nuốt mất reply.
- **feat(agent)**: **Model tự biết máy user có gì.** Environment trong prompt thêm `tools_available` do `ToolInventoryProbe` dò PATH mỗi lượt (không chạy gì): shells/tools có mặt và món vắng mặt, mỗi user mỗi khác nên hết cảnh đoán mò `pwsh` rồi ăn `executable_not_found`.
- **fix(tools)**: **Ghi rõ powershell.exe luôn có, pwsh thì không.** Model kết luận "không có shell để xài" vì `pwsh` vắng mặt trên máy (fail-closed `executable_not_found` đã đúng, không tốn approval). Description `bash` giờ nói rõ. `web_search` kiểm chứng chạy thật qua adapter cho 5 kết quả: Google primary chết (consent page), Mojeek bị chặn, Bing/DDG gánh qua race — không đổi thiết kế engine.
- **feat(tools)**: **Batch 2 từ feedback của agent: spool output terminal, grep phân trang, test đỡ build lại.** `bash` có `mode=read_output`: receipt mang `spool_id`, output đầy đủ được giữ session-scoped (tối đa 8 spool × 256KB, hết session là xóa) và đọc lại bằng `execution_id`/`offset`/`limit` mà không chạy lại lệnh; id lạ hoặc khác session fail-closed `unknown_spool_output`, explicit deny trên bash vẫn thắng. `grep` thêm `offset` (0–10000) phân trang kết quả ordinal, thu thập đủ mỗi file cho trang sau. `test_dotnet.ps1` thêm `-NoBuild` bỏ qua build lại khi binaries đã có.
- **feat(repo)**: **Batch 1 từ feedback của agent về môi trường làm việc.** Guard `tests/test_guidance_route_counts.py` pin số route trong văn xuôi `AGENTS.md`/`CONTEXT.md`/`CONTRIBUTING.md` với `public-route-contract.json` (thêm/bớt route mà quên docs thì đỏ). Description `bash` nói rõ head/tail/dropped bytes và cách chạy hẹp lại thay vì đoán phần giữa; `grep` nhắc scope path và `\b41\b` tránh fixture hash. Skill mẫu `skills/verify` mang workflow verify. `test_dotnet.ps1` thêm `-ProjectFilter` chạy lẻ một project (vẫn giữ lock một matrix). Approval `external_directory_required` nói rõ thư mục và session grant trong `safe_summary`, rules giữ nguyên fail-closed.
- **feat(gui)**: **Logo chữ R mầm lá.** Thay toàn bộ `Assets/` bằng logo mới (ico đa size 16–256, tiles, splash), gắn vào exe qua `ApplicationIcon` và titlebar/taskbar qua `AppWindow.SetIcon` — trước đây file ico nằm chơ không ai xài. `build.bat` copy `Assets/` vào bản publish (dotnet publish không mang Content theo) nên app ship mới có icon cửa sổ và font Inter; build fail khi thiếu.
- **fix(gui)**: **Session cũ dính một cục được tách lại thành từng đoạn.** Dữ liệu cũ lưu gộp newline thành space nên cả trả lời thành một dòng; `MarkdownRecovery` tách dòng quá 400 ký tự trước tiêu đề `## 1.` còn sót (giữ markers, chừa prose `C#`), turn mới đã giữ newline từ backend nên không cần tới lớp này.
- **feat(backend,gui)**: **Mở lại session giữ nguyên thứ tự narration xen kẽ tool rows.** Trước đây session chỉ lưu text bước cuối, narration giữa các bước chỉ stream transient rồi mất, nên mở lại gom mọi activity lên trên text. Nay `GET /agent/v1/runs/{runId}/activities` trả thêm `transcript`: narration từng step đọc từ durable `AssistantStep`/`AssistantText` payloads theo event sequence, strip markers qua `IMetadataPolicy`, fail-soft bỏ cả transcript khi quá 64 đoạn hoặc 128k ký tự. GUI dựng lại segments xen kẽ qua `AgentReplaySegmentBuilder` ở cả đường open và reload. Không thêm route (vẫn 41), field mới tương thích ngược (host cũ thiếu thì rớt về grouped feed).
- **feat(cli)**: **Cảnh báo sớm khi model `models.dev:*` không có trong catalog.** Trước đây một model id sai chỉ lộ ra giữa lượt chạy dưới dạng `model_unavailable` (404), sau khi đã tốn một turn. Chat và run nay kiểm tra **một lần lúc bắt đầu** qua `SettingsApiClient.GetModelsAsync` (cùng endpoint `/model` dùng): miss → một dòng bounded `model_not_in_catalog: <id> - it may fail with a 404; choose another with /model`; không đọc được catalog → `model_check_unavailable: <reason>`; **không bao giờ chặn** vì catalog có thể cũ. Chỉ áp dụng cho backend `models.dev:*`; OpenAI/Anthropic/custom có không gian id không gắn catalog nên bỏ qua, và không có network call nào thêm trong từng model step. Run path đi qua `RunStarter` (chung cho `run`, chat start và RPC).

- **fix(cli,backend,gui)**: **Import session bị chặn theo kích thước 16 MiB ở cả ba surface.** Trước đây `agent session
  import` đọc cả file không giới hạn, GUI cũng đọc trọn file, còn endpoint chỉ kiểm tra non-empty — một file vài trăm MiB
  làm phình bộ nhớ trước khi host kịp từ chối. Nay `SessionInterchangeLimits.MaxImportContentBytes = 16 MiB` là nguồn duy
  nhất: CLI kiểm tra `FileInfo.Length` trước khi đọc (file `.db` của opencode kiểm tra trên payload đã dựng, không trên
  cả database) rồi đọc có chặn; GUI kiểm tra `GetBasicPropertiesAsync().Size` trước `FileIO.ReadTextAsync` và báo dialog
  bounded; endpoint `/sessions/import` đọc body qua bounded reader và kiểm tra lại content sau khi parse. Body/route
  bound tính đủ worst-case escaping của `System.Text.Json` (non-ASCII/HTML-sensitive thành `\uXXXX` = 6 byte/ký tự →
  `MaxImportBodyBytes = 6×content + 1 MiB`, route bound cao hơn 1 MiB để endpoint tự trả 413), và
  `KestrelServerOptions.Limits.MaxRequestBodySize` được đặt trên cả route bound vì mặc định 30,000,000 B của Kestrel nằm
  dưới route bound nên trước đây sẽ chặn trước bằng 413 generic. Lỗi bounded: CLI `import_too_large` + exit 1, backend
  HTTP 413 `import_too_large`, GUI dialog; client `SessionInterchangeApiClient` đọc body non-success để mang message của
  host thay vì chỉ `HTTP 413`. Validation non-empty giữ nguyên.

- **feat(gui)**: **Import picker chỉ mở format GUI đọc được, lỗi hiển thị nguyên văn.** Filter cũ chỉ `.jsonl`; thử mở rộng `.db` bị bỏ vì GUI không đọc được SQLite (chỉ CLI có `OpenCodeDatabase`), nên nó sẽ quảng cáo một import luôn thất bại. Nay filter giữ `.jsonl` (claude-code, codex, antigravity) và dialog "Cannot tell which agent wrote this file" chỉ thẳng `ru agent session import <opencode.db> --harness opencode` cho opencode; `SessionFileLayout.HarnessFromFileName` vẫn nhận diện `.db` → `opencode` cho CLI. `ApiService.ImportSessionAsync` đọc body của response non-success để hiện `message`/`error_code`/`detail` bounded thay vì `HTTP 413` trơ; `GetBasicPropertiesAsync` nằm trong try chung với lần đọc nên file biến mất giữa picker và stat kết thúc bằng dialog bounded, không ném ra `async void`. Export vẫn chỉ 2 format ghi được, có chủ đích.

- **feat(gui)**: **Model picker gắn tag `free` cho model free-tier, khớp TUI.** Provider đánh dấu model miễn phí bằng hậu tố `:free` (OpenRouter), nhưng picker GUI chỉ hiện id trơ nên model free không thể nhận ra. Predicate `TuiSurfaces.IsFreeModel` (`id` kết thúc `:free`, `OrdinalIgnoreCase`, có trim) được port nguyên sang `ProviderModelPickerProjection.IsFreeModel`; row free mang thêm tag `free` màu muted cạnh tên (không dùng màu lỗi) và automation text đọc thêm `, free` để screen-reader không bỏ sót. Model trả phí không bị tag.

- **feat(cli)**: **`agent session delete <session-id> [--yes]` và TUI `/delete [session-id]`.** Xoá session qua `DELETE /sessions/{id}`: CLI hỏi `y/N` (mặc định No) trừ khi `--yes`; TUI mở confirm list mặc định `keep`. Session **đang mở bị từ chối** (đổi session trước) vì transcript, status card và parked-run tracking đều trỏ vào nó. Backend trả `{"status":"error",...}` với HTTP 200 khi session đã xoá nhưng artifacts còn sót — client kiểm tra envelope nên message tới operator bounded dạng `session_delete_failed: …` thay vì đọc thành công. `SessionApiClient.DeleteAsync` theo đúng convention envelope của các lệnh session khác.

- **feat(cli)**: **`chat --session <id>` reprint lịch sử gần đây thay vì mở transcript rỗng.** Payload `POST /sessions/{id}/activate` chỉ có text user/ai (tool/thinking thuộc run, không nằm trong session document), nên replay lấy **20 message mới nhất**, mỗi message cap 2000 ký tự (thêm `…`), chỉ render user/ai và đánh dấu một dòng khi có message bị cắt/ẩn; render qua đúng transcript renderer của lượt live (prompt echo + assistant markdown). Lỗi đọc → một notice bounded `session_replay_unavailable`, REPL vẫn chạy; session rỗng giữ landing screen (không double-render); `--json` bỏ qua replay để stdout vẫn thuần NDJSON.

- **RPC bridge + TypeScript SDK** (`ru agent rpc`): stdio JSON-RPC 2.0 cho process ngoài (editor, script) điều khiển Ru qua cùng HTTP/SSE loopback nội bộ; SDK `sdk/ru-agent` bọc spawn + typed events.

- **feat(sdk)**: **SDK kiểm tra handshake `methods[]` và phủ test approve/cancel/output.** `RuAgent.start()` đối chiếu `methods` trả về với đúng surface wrapper có thể gọi và ném `RuRpcError` `bridge_method_missing` bounded khi thiếu method; fixture bridge quảng bá danh sách method thật và trả `-32601` cho method lạ. Thêm test `run.approve` (assert decision token), `run.cancel`, `run.output` base64 → `Buffer`, subscription detach giữa stream, và handshake âm/dương.

- **feat(gui,attachments)**: **`.docx` / `.pptx` / `.xlsx` gắn được vào và gửi đi, thay vì bị từ chối.** Ba định dạng này là container ZIP của XML, không phải text: đọc thẳng bytes ra UTF-8 sẽ nhét binary noise vào prompt. Nay `OfficeDocumentText` mở container, chọn đúng part mang chữ (`word/document.xml`, `ppt/slides/slideN.xml`, `xl/sharedStrings.xml`, notes slide) và ghép phần text ra. Chỉ phần chữ được đọc — style, numbering, quan hệ và media bị bỏ, vì model cần *từ ngữ* chứ không cần bố cục. Kết quả đi tiếp đúng đường của file text: vào `TextContent` rồi được `BuildEffectivePrompt` nhúng thành fenced block.

  **Fail-closed có chủ đích:** file hỏng, file bị đổi tên từ `.txt` sang `.docx`, hoặc tài liệu rỗng đều báo lý do cụ thể thay vì trả text rỗng — một lần từ chối im lặng đã tốn nhiều công sức tìm trước đó. Slide được đánh số theo **giá trị số** (slide2 trước slide10), không so chuỗi.

  **Mọi thao tác archive đều có trần**: số entry, kích thước mỗi part sau giải nén, và tổng ký tự trích ra — nên zip bomb không làm cạn bộ nhớ. `DtdProcessing.Prohibit` + `XmlResolver = null` chặn XXE; tên entry chỉ được so khớp theo hậu tố với tập cố định, **không bao giờ là đường dẫn**, nên tên độc hại không thoát được gì. Preview hiển thị y hệt file text (pill tên + dung lượng + icon), không mở khung xem trước nội dung.

  **Hai lỗi em tự mắc trong lúc làm, đã sửa trước khi chốt:** bản đầu `IsTextElement` viết `localName is "t" or "instrText" && false` — luôn trả false nên parser không đọc được gì; và `DtdProcessing` bị khai báo trùng trong một object initializer. Em cũng từng nghi test hỏng là do parser, hoá ra **test mới sai**: fixture dựng XML thiếu khai báo `xmlns:w` nên không hợp lệ, parser fail-closed mới đúng — em sửa fixture, không nới parser.

- **fix(gui,attachments)**: **File không phải ảnh giờ hiện lên composer — trước đó nó được gắn vào mà không hiển thị gì.** `ChatView.xaml` bind `IsImage`/`IsDocument` thẳng vào `Visibility` **không qua converter**: `Visibility` nhận `Visibility`, không nhận `bool`, nên cả hai pill đều không hiện — ảnh thì thumbnail vẫn thấy nên strip *trông* còn sống, còn file text/code thì mất hẳn và người dùng tưởng chọn file không được. Đúng 4 chỗ thiếu `Converter={StaticResource BoolToVisibilityConverter}` (dòng 104, 119, 922, 939) trong khi 24 binding bool khác trong cùng file đều có.

  **Vì sao build vẫn xanh:** `x:Bind` không kiểm tra kiểu của `Visibility` lúc compile, nên lỗi này chỉ lộ ra lúc chạy. Test mới quét mọi binding bool→`Visibility` thiếu converter trong `ChatView.xaml`, đã mutation-test (bỏ converter thì test đỏ).

- **fix(gui,attachments)**: **File bị từ chối giờ nói ra lý do, thay vì im lặng — và ảnh `.bmp` không còn chết vì MIME không hợp lệ.** Ba nguyên nhân độc lập cùng tạo ra một triệu chứng giống nhau là "chọn file xong không có gì xảy ra":

  **(1) Status bị xoá ngay sau khi hiện.** `ShowAgentInlineStatus` ghi thẳng vào `AgentStatusText`, nhưng `UpdateAgentInlineState` vẽ đè lại bằng `AgentInlinePanelPolicy` — mà policy trả `string.Empty` khi không có run (`Hidden()`). Mọi lời nhắc từ chối attachment (sai định dạng, quá 10 MB, đọc lỗi) đều **không có run phía sau**, nên nó bị xoá ngay lần refresh kế tiếp. Đây cũng là lý do `gui-trace.jsonl` không có dòng nào: không exception nào được ném, chỉ có một message bị xoá. Nay thông điệp cục bộ của composer nằm ở `_localComposerStatus` và được chiếu lại qua `ApplyAgentStatusText()`, nên nó sống sót qua các lần refresh.

  **(2) `.bmp` bị Host từ chối chắc chắn.** `ChatAttachmentPolicy.MimeForExtension` trả `image/bmp`, nhưng Host (`AgentV1Service.Runs`) và provider adapter chỉ nhận đúng png/jpeg/webp — mỗi lần gửi `.bmp` là một `400 invalid_image_mime`, rơi thẳng vào case im lặng ở (1). Nay `MimeForExtension` chỉ bao giờ trả một loại trên wire, và `ImageAttachmentResizer` **re-encode bất kỳ định dạng nào không thuộc wire** kể cả khi ảnh nhỏ — trước đó nhánh pass-through trả nguyên bytes BMP dưới nhãn JPEG, tức ảnh không decode được.

  **(3) Composer không còn hỏng sau lần gửi bị từ chối.** Check `imageCount > MaxImageCount` nằm *sau* `UpdateSendButtonMode(isAgentRunning: true)`, nên `return` sớm để lại nút ở trạng thái Stop mà không có run nào. Nay check chạy trước khi composer vào trạng thái gửi.

- **fix(backend,vision)**: **Model nhìn thấy được ảnh không còn bị từ chối vì tên không quen thuộc.** `ModelImage.IsVisionModel` quyết định image input bằng `Contains` trên tên model, chỉ nhận `gpt-4o`/`gpt-5`/`claude-*`/`gemini`/`vision`/`o1`. Model qua gateway mang tên không chứa token nhà cung cấp nào — ví dụ `dots-studio/dots-3-note-preview:free` — rơi ra ngoài danh sách và **bị Host trả `vision_unsupported` dù catalog khai báo `modalities.input: ["text","image"]` và `attachment: true`**. Đây chính là lý do upload file "không hoạt động" với provider `models.dev`.

  Nay **khai báo của provider là chính quyền**: `ProviderCatalogService` đọc `attachment: true` hoặc `modalities.input` chứa `image` thành `DeclaresVisionAsync`, và nó thắng kiểm tra theo tên **ở cả hai chiều** — provider khai báo text-only thì model đó bị từ chối dù tên có `vision` trong đó. `null` (chưa khai báo) **không phải** là từ chối: khi đó vẫn quay về kiểm tra theo tên, nên một model vision chưa có metadata không bị từ chối oan.

  **Sai lầm tự mắc, đã sửa trong lúc làm:** lần đầu nối catalog bằng cách viết thẳng factory `AddSingleton` thay cho đăng ký tự động. Cái đó **âm thầm làm mất** mười mấy collaborator tuỳ chọn mà factory không liệt kê, làm `Workspace_concurrency_...` đỏ (`_workspaceCoordinatorStore is null` trả 400 thay vì 404). Chuyển sang property injection qua `IPostConfigureOptions` để `AgentV1Service` giữ nguyên bộ collaborator do DI cấp.

- **fix(broker,web)**: **Các engine tìm kiếm chạy song song thay vì xếp hàng — primary bị chặn không còn giữ call hostage.** Chain fallback trước gọi tuần tự: primary treo 10s thì cả `web_search` treo 10s dù fallback đã có kết quả từ giây thứ nhất. Nay `WebSearchAdapter` bắt đầu mọi engine đồng thời qua linked `CancellationTokenSource`, `Task.WhenAny` lấy engine đầu có kết quả dùng được, và `finally` cancel phần còn lại. Fail-closed giữ nguyên: mọi engine lỗi thì ném lại lỗi của engine **đầu tiên** để kết quả tất định, không đổi thứ tự lỗi. Engine thua được quan sát bằng continuation `OnlyOnFaulted` để không nổ thành unobserved task exception sau khi winner đã trả về.

  **Mọi request — kể cả engine thua — vẫn đi qua `WebPolicy`**, nên fallback không nới rộng biên mạng mà call được cấp. Đây là bản sửa *tốc độ*, không phải *bỏ ranh giới*: chain fallback (Google → DDG → Bing → Mojeek) đã có từ trước và nay chạy đồng thời thay vì tuần tự.

- **fix(worker,adapter)**: **`finish_reason` lạ từ OpenAI-compatible gateway không còn giết run sau khi tool đã chạy.** `OpenAiCompatibleModelProvider` chỉ nhận `stop`/`tool_calls`/`length`; gateway kiểu Kilo forward marker native của provider (`end_turn`, `complete`, `content_filter`, ...) qua surface OpenAI-compatible, nên một từ vựng lạ biến thành `malformed_payload` **sau khi tool đã chạy xong** — mất công cả bước lẫn tool call đã trả kết quả. Nay marker không rỗng đều kết thúc turn thành `stop`; `null`/chuỗi rỗng vẫn là `malformed_payload`.

  **Không phải fallback**: đây là chuẩn hoá một trường *terminal marker* theo nghĩa của nó, không phải thử provider/model khác. Run vẫn kết thúc bình thường sau đúng một generation.

- **fix(protocol,docs)**: **Mô tả `web_search` không còn kể một engine không tồn tại.** `AgentToolDefinitionCatalog` mô tả *"One configured engine answers each query... rather than being retried elsewhere"* trong khi code đã có chain 4 engine — và đây là chỗ **model thực sự đọc**, nên model bị dạy một hành vi không có thật. Description nay nói rõ engine đua nhau, engine đầu có kết quả thắng, và mọi engine lỗi thì fail với lỗi bounded chứ không trả về kết quả rỗng.

  Drift này đã lan sang `agent-tools.md` (3 chỗ, trong đó một bảng capability và một mục "Web tool gates"), `runtime-behavior.md` (2 chỗ **mâu thuẫn nhau trong cùng file**: một đoạn nói "no fallback engine", đoạng kế nói có fallback), `backend-dotnet/README.md`, và comment `WebOptions`/`WebSearchAdapter` vẫn mô tả chuỗi gọi tuần tự. Tất cả đã đồng bộ theo hành vi race thật.

  **Hai guard mới chặn tái phát**, cả hai đã mutation-test (revert lại thành drift thì phải đỏ):
  - `test_current_documentation.py` cấm 4 cụm "single engine" trong mọi current doc.
  - `AgentToolDefinitionCatalogTests.Web_search_description_matches_the_raced_fallback_chain` pin description phải nói tới fallback và không được nói "retried elsewhere".

- **fix(gui)**: **Dòng lỗi hiện trên dòng `Searched` dù sinh ra sau — thứ tự feed bị lùi chỗ.** `InsertActivityInFeedOrder` đi ngược tới row `Thinking` gần nhất rồi chèn vào đó, với lý do ghi nguyên văn là *"a settled Thinking row stays above the tool rows that followed it"*. **Không thứ nào hưởng lợi:** `ProjectModelStep` publish Thinking **một lần mỗi model step, id chính là step id, lúc step bắt đầu** (`AgentModelInvocation.cs:55`, trước cả khi dựng prompt, nên trước mọi tool của step) — row của chính nó luôn được chèn trước, nên rule **không bao giờ nổ** đúng case nó được viết ra. Nó chỉ nổ khi một step **mới** bắt đầu sau tool, và khi đó nó đặt failure của step mới **lên trên** việc của step cũ.

  Trace thật của anh (`run_dcdc029d`): `step_started` → `reasoning_recorded` → `tool.execution_completed` → `model.step_started`(step 2) → `run.failed`. Đúng phải là **Thought · Searched · Failed**; nó hiện **Thought · Failed · Searched**, tức lỗi của step 2 đọc như nó xảy ra **trước** cái tool vừa chạy. Nay append theo thứ tự tới — cũng là thứ tự harness phát ra.

- **fix(gui)**: **Xoá hộp lỗi run, và chỉ xoá một lần chứ không hai.** Feed đã nói rồi: run fail ở model step để lại một dòng settled đọc `Failed: <lý do>` ngay giữa các dòng trên nó. Card lặp lại đúng điều đó thành một khối đỏ riêng **thấp hơn** phần việc nó giải thích, nên đọc như một sự kiện mới chứ không phải kết luận về những dòng phía trên — và lặp lần nữa sau mỗi lần reload. Một sự thật nói hai lần, lần thứ hai sai chỗ. **Xoá cả hai chỗ**: lúc summary tới, và lúc dán lại khi run kết thúc (`TerminalFailureCardPolicy.ShouldAppend`).

  **Giữ nguyên** card provider setup — nó **không** phải cái này, và là đường duy nhất đưa người chưa nhập key tới màn hình thêm key, mang theo nút bấm.

- **refactor(gui)**: **Xoá `TerminalFailureCardPolicy.cs` + test, và field `_terminalFailureCardContent`.** Cả policy lẫn field chỉ tồn tại để dựng cái hộp vừa bị xoá; xoá nó là xoá đúng phạm vi, để lại thì chúng là code chết có test xanh. `AgentFailurePresentation.Render` **không** xoá: nó thuộc một lớp presentation dùng chung và còn giữ contract test riêng — việc tháo nó là thay đổi khác.

- **fix(tests)**: **Contract test mới ghim cả hai quyết định.** Cả hai đều nằm trong view code imperative — WinUI control không dựng được ngoài app XAML, nên test hành vi sẽ là test vô nghĩa. Em **đã viết một bản test vô nghĩa rồi xoá**: nó assert `List<T>.Add` giữ thứ tự, tức assert `System.Collections.Generic`, không assert app. Thay bằng `AgentActivityFeedOrderContractTests` theo đúng pattern các contract khác của ChatView, mutation-test: cấp lại rule lùi vị trí là đỏ.

- **fix(gui,a11y)**: **Escape dừng run, và approval không còn mở sẵn dưới ngón Enter.** Hai thứ từ critique `19/40` của luồng chat, và cùng một vấn đề: **trong một app chạy shell command, phím mà người dùng bấm theo phản xạ để bỏ qua lại là phím chạy lệnh.** `FocusDecision()` đặt focus vào **Approve**; nay đặt vào **Deny**. Lý do cũ nghe hợp lý ("bàn phím phải quyết được ngay") nhưng sai dấu: Enter là phản xạ bỏ qua một thứ đang hiện, và nút nằm dưới nó là nút chạy một lệnh user chưa đọc. Đặt vào Deny thì Enter phản xạ trả lời "không" và agent hỏi lại — mất một vòng. Không có gì bị giấu: Escape trả lời Deny từ bất kỳ đâu trong panel, và Tab tới Approve trong một lần.

- **feat(gui)**: **Escape dừng run, móc ở hai nơi.** `AgentRunKeyboardPolicy.Resolve` là quyết định thuần, và **thứ tự ưu tiên chính là toàn bộ thiết kế**: approval đang mở thắng mọi thứ (trả lời câu hỏi đúng là rẻ hơn dừng cả lượt, và trả lời sai thì chỉ tốn một vòng hỏi lại), không có run thì Escape **yến lặng** và để ngõ cho control đang focus. Có một case mà policy giữ riêng: `runInHand: false` nhưng approval đã hiện — cửa sổ giữa lúc run bắt đầu và prompt xuất hiện. Rule nào kiểm tra run trước sẽ không thấy gì để dừng và nuốt phím.

  **Escape cố ý chạy cả khi đang có bản nháp trong composer.** Composer sống suốt lúc run — Enter xếp lượt kế tiếp — nên làm Escape chết đúng lúc user đang nhìn agent và tay đã trên bàn phím là sai. **Dừng run không xoá bản nháp**, nên không mất gì. Dừng là **không đảo ngược** cho lượt đó, nên caller dùng **đúng guard của nút Stop** (`_isSendButtonInStopMode || IsActiveAgentRunPending()`): hai phím, một hành vi.

- **fix(gui)**: **Móc Escape ở `KeyDown` của UserControl gốc, không ở Preview.** Composer dùng `PreviewKeyDown` (chạy trước) và đánh dấu `Handled`, nên một handler `KeyDown` ở gốc **không bao giờ thấy** phím khi focus ở composer — và đó là lúc user quan tâm nhất. Hai handler cùng gọi một policy nên Escape nghĩa giống nhau bên nào nhận.

- **fix(gui)**: **`ApprovalPanel` không trả lời Escape khi decision đang bay.** Handler của panel chặn khi `!IsDecisionEnabled`, đúng như `SetDecisionEnabled` giữ nút **thấy nhưng tắt** — ẩn nút giữa chừng sẽ đọc như prompt biến mất. Escape lúc đó rơi xuống handler gốc, bị nuốt, và **không rơi xuống stop run**.

- **fix(gui)**: **`ApprovalPanel` có thể bị mất tên.** Panel tự ẩn trong `Show()`/`Hide()`, và `FocusDecision()` gọi ngay sau đó; null-conditional trên `IsShown` là để một lỗi tên không biến thành sập cả surface.

- **feat(gui)**: **Hai panel lựa chọn dùng được bằng bàn phím: ↑ ↓ PgUp PgDn Home End Enter Escape.** Trước đây danh sách là **mấy trăm nút Tab stop** — Tab một phát là rơi vào list rồi phải Tab ngược ra từng dòng. Nay dòng không phải tab stop, focus giữ ở ô tìm (model picker) hoặc ở container (reasoning), và một **cursor** đi bằng mũi tên. `OptionListKeyboard` dùng chung cho cả hai nên bảng phím không thể trôi so với nhau. **Không cuộn vòng**: quá đầu thì đứng yên, vì list quay vòc nhìn như một list khác xuất hiện. **Escape luôn thoát được, kể cả khi list rỗng** — người vừa gõ trùng và thấy "No model matches" thì không có dòng nào để chỉ, và chặn Escape lúc đó là càng rỗng thì càng khó thoát.

- **feat(gui)**: **Một cursor, hai thiết bị.** Chuột đi vào dòng nào thì dòng đó được đánh dấu; mũi tên đi tới đâu thì đánh dấu ở đó. Nên "Enter sẽ chọn dòng nào" **chỉ có một câu trả lời**, không phụ thuộc người dùng cầm gì. Màu là `RuAccentSoftBrush` — **đúng màu mà một dòng dropdown đã dùng cho hover**, nên cursor bàn phím không phải một mảng xám thứ năm. Style hàng (`RuOptionRowStyle`) **cố ý không có PointerOver state**: một visual state kết thúc khi chuột rời đi, còn cursor bàn phím thì phải sống lâu hơn con trỏ.

- **refactor(gui)**: **Panel reasoning dùng chung ngôn ngữ với model picker, và không copy-paste.** Cùng một style trong `App.xaml`, cùng nhịp 28px, cùng vạch 3px ở mép trái cho dòng đang dùng, cùng màu cursor, cùng cột 11px chừa sẵn. **Bỏ dấu ✓** vì lý do đã bỏ ở model picker, và vì nó **không làm được việc comment của nó nói**: comment ghi "always present, toggled: the label must not shift sideways", nhưng nó nằm trong cột `Auto` và `Visibility.Collapsed` khiến cột đó **tụ về 0** — nhãn vẫn nhảy. "Always present" đúng với object, sai với layout.

- **refactor(gui)**: **Controller bàn phím không giữ element nào, chỉ giữ chỉ số.** Bản đầu nhận `IReadOnlyList<Button>` và gọi `StartBringIntoView` — **không test được**: `new Button()` ném `COMException` vì control WinUI không dựng được ngoài app XAML. Nay nhận `count` + callback, thuần số, test được toàn bộ (19 test). Đây cũng là hướng đúng: view đã giữ rows, đã vẽ cursor, và là thứ duy nhất biết cách cuộn list của nó. `HandleKey` nhận `VirtualKey` chứ không nhận event, vì lý do đó.

- **fix(tests)**: **Lật ngược một quyết định có chủ đích, và ghi lý do trong test.** `PickerItemButtonStyle` từng **cố ý** nằm trong view chứ không phải trong `App.xaml`. Lý do lúc đó đúng: style một người dùng thì thuộc người đó, và đọc key của view từ application dictionary chính là thứ làm sập cả chat surface một lần. Lý do đó **không còn đúng** khi reasoning list là người dùng thứ hai. Nửa còn lại của nguy hiểm cũ vẫn được test kia giữ: mọi `Application.Current.Resources[...]` trong code đều phải được App.xaml khai báo, nên "bỏ vào view rồi đọc từ app" không quay lại được.

- **fix(gui)**: **Escape đóng flyout model picker qua event tường minh.** Không bằng light dismiss: một ô text đang có focus đúng là trường hợp Escape ít chắc tới được popup nhất, mà không thoát được một danh sách thì tệ hơn một cái đóng thừa.


- **feat(backend)**: **Giá model đi qua wire, kèm model trong từng report dùng token.** Hệ thống không có **một trường giá nào** — `ModelUsage` chỉ có số token, `SessionInfo` không có model, catalog chỉ có `context_length`. Nên không có gì để nhân ra tiền, và bất kỳ con số nào hiện lên cũng sẽ là bịa. Nay hai mảnh ghép nối vào: **`model.usage_recorded` mang theo model id** (adapter truyền `request.Model` vào lúc dựng `ModelUsage`; field optional và đọc sau cùng nên mọi payload ghi trước đó vẫn đọc được, chỉ là một run không ai biết giá), và **models.dev `cost` được parse rồi publish ra `/models`** dưới dạng USD/1M token. Verify trên app thật: 380/458 model có giá, 78 model không — và số 0 là giá thật của model free, khác hẳn với không có `cost`.

- **feat(backend)**: **Parser giá từ chối bốn thứ, và test chặn từng thứ.** **(1) `tiers` và `context_over_200k` bị bỏ qua** — models.dev còn publish giá cao hơn khi request vượt ngưỡng context, mà không có report nào nói run nào rơi vào bên nào, nên đọc giá gốc mà gọi là "chi phí"  là understate trong một hệ số mà caller không thấy. **(2) Quote nửa vời không thành giá** — thiếu `input` hoặc `output` thì bỏa nửa kia ra sẽ là con số không ai kiểm chứng được. **(3) Giá âm không phải chiết khấu** — một rate cache âm chỉ mất riêng field đó, không làm hỏng cả quote. **(4) `cache_read: 0` không được publish thành 0** — provider không nói gì về cache khác hẳa với nói cache miễn phí, nên rate vắng mặt bị bỏ hẳn khỏi wire. Giá cũng gắn cho **cả model host không gọi được**, vì model không gọi được thì không bao giờ bị tính tiền, và chỉ gắn cho model supported sẽ làm "host không gọi được" trông y hệt "chưa ai nghe model này".

- **feat(gui)**: **Panel session usage tính tiền thật, và nói rõ phần nào không tính được.** `Services/SessionUsagePricing.cs` nhân token với rate USD/1M mà catalog publish ra. **Không có fallback nào:** run không tra được model thì không có con số, run có model nhưng catalog im lặng thì cũng không, và tổng chỉ cộng những run thật sự định giá được — kèm số run không tính được ngay dưới con số. Panel lấy catalog qua `ChatView.ProviderCatalogState` chứ không tự gọi lại `/models`, vì panel không phải picker và một lần đọc thứ hai là một request thừa cho thứ app đang giữ sẵn. Catalog **fail hoặc stale thì không định giá gì cả**, vì nó có thể không còn mô tả provider nữa và lúc đó sẽ gán rate của hôm qua cho run của hôm nay.

- **fix(backend)**: **Field `model` chết ở hai chỗ, và cả hai đều là serializer tự viết tay.** Adapter gắn model vào usage đúng, nhưng `WorkerV2Server.UsageJson` dựng JSON tay nên không đọc nó, và validator ở đầu nhận còn **chặn** field thứ sáu (`count > 5`, mọi value phải là number). Cả hai đều được viết khi usage chỉ có 5 số nguyên. Unit test trên adapter vẫn xanh vì nó không đi qua chỗ đó — record của chính nó có round-trip test và pass. Chỉ mở một session thật mới thấy. `UsageModelOnTheWireTests` chặn cả hai đầu, đã mutation-test: revert validator là đỏ ngay.

- **fix(gui)**: **`AgentModelUsage.Parse` không đọc field `model`.** Cùng loại lỗi lần thứ hai: parser tự đọc từng field theo tên, thêm field vào wire mà không thêm vào parser thì field biến mất im lặng. Sửa + test, cùng giới hạn tên 256 ký tự không control-char như host khi ghi.

- **fix(gui)**: **Model free không còn bị báo là "không có giá".** Rule "đo được mà không có rate thì từ chối định giá" đúng với model có tiền, nhưng sai với model publish `input:0, output:0`: đó không phải thiếu rate, đó là nói model này free, và mọi phần của model free đều free dù cache tính tiền thế nào. Trước fix, session free hiện `—` + "1 run has no rate" — tệ hơn cả việc không có panel. Đồng thời tách hai nguyên nhân: **"no model"** là run ghi trước khi có field, không bao giờ định giá được; **"no rate"** là catalog im lặng về một model nó có liệt kê, một lần refresh sau có thể trả lời được. Gộp hai thứ thành một số là giấu mất xem lỗ hổng này thuộc loại nào.

- **refactor(gui)**: **Panel session usage: bỏ hết chữ tự giải thích, thay bằng số thật.** Bản trước mang 4 câu nói về
  cách đọc panel — kicker `SESSION USAGE`, caption dưới mỗi con số, ghi chú meter so với cái gì, footer kể số request
  panel tốn — trong lúc panel đáng ra phải báo cáo một session. Nay mỗi dòng là một phép đo hoặc một trạng thái. Thêm
  được những thứ từ dữ liệu **đã có sẵn trên wire mà GUI bỏ qua**: `/runs` gửi kèm `status`, `created_at`, `terminal_at`
  mà parser chỉ đọc `run_id` — nên nay mỗi run có giờ bắt đầu, thời lượng, status thật của host (có màu theo nghĩa) và %
  của session. Header có thêm **Elapsed** — wall time từ run sớm nhất đến run cuối, là con số mà đám số token không cho
  biết. **Cache tách thành hai số** `Cache read` / `Cache write` thay vì gộp: gộp làm một session đọc cache nóng trông y
  hệt một session mua input mới, đúng thứ mà phần split sinh ra để trả lời. Footer cũ nói về số request; nay là một sự
  thật: `Whole session · 1 run` hoặc `Newest 8 runs`. Bỏ luôn con số tổng trần ở cuối dòng run — không nhãn thì đọc như
  số thứ tư, và tổng đó đã có hai lần trên màn hình (Billed + % của run).

- **refactor(gui)**: **Mọi dòng chữ trong panel đều là phép đo hoặc trạng thái.** Có test chặn: không nhãn all-caps (ngữ pháp eyebrow panel đã bỏ), và ba câu đã bị gỡ không được quay lại.

- **refactor(gui)**: **Panel session usage thành một sổ cái, bỏ card lồng card và bỏ pill.** Bản cũ dựng hai "card" cho
  hai con số, mỗi cái là một viền 12px bọc một viền 8px bọc một viền 1px — hai đường viền và hai nền quanh một con số, và
  nó làm hai số trông như hai sản phẩm. Nay hai số nằm trần trên mặt phẳng, ngăn bằng **một đường kẻ dọc**: số tiền 30px
  dẫn đầu vì đó là câu hỏi panel sinh ra để trả lời, peak context 17px đứng bên phải là định ngữ. Bỏ hẳn kicker "SESSION
  USAGE" — panel mở ra từ một control đã nói rõ nó mở cái gì, và cái đáng giữ chữ lớn nhất là tên session. **Bỏ toàn bộ
  pill:** thanh chia sẻ bo 999 và ba chấm màu bo 999 trong legend — một đầu bo tròn nói "bật/tắt" ở nơi thanh đang mang
  một tỉ lệ đo được. Thay bằng ba ô, **mỗi ô tự mang bar và số của chính nó** trên cùng một thang (tổng token đo được),
  nên không cần legend, không cần chấm màu, và ba thanh cộng lại chính là bề rộng của mục. Mỗi dòng run mang luôn đường
  kẻ của nó nên cả danh sách đọc như một bảng; meter của ledger mảnh hơn bar của split (3px vs 5px) cùng màu, vì nó là
  cột của bảng chứ không phải một thành phần thứ hai. Header của ledger ghi rõ thang của nó — hai thanh cùng cao trên hai
  thang khác nhau trông như một thang. Số lớn dùng font UI, mono chỉ dành cho ba cột cần thẳng hàng. Đã kiểm trên app
  thật, có screenshot từng vòng.

- **fix(gui)**: **Modal session usage không còn để lộ một dải nền trần dưới chân.** `ApplySessionUsageCardSize` ép `Height` cứng 560 trong code, đè lên XAML; panel tự co theo nội dung nên phần dư của chiều cao đó hiện ra thành một dải `RuSurfaceBrush` trần dưới footer, trông như lỗi vẽ chứ không phải khoảng trống. Nay chỉ còn `MaxHeight` để card không tràn khỏi cửa sổ. Câu chuyện cũ ("fixed card chống rung") không còn đúng: panel đọc trong một await và vẽ trong một lượt, nên chiều cao theo nội dung không rung. Test mới chặn hành vi này quay lại.

- **refactor(gui)**: **Một scale border radius, mỗi giá trị một tên duy nhất.** GUI đang có 11 literal cùng lúc — 3, 3.5, 4, 5, 6, 8, 9, 10, 12, 13, 16 — rải trên những panel vốn cùng một kiểu, nên hai panel "là một cái card" lại lệch nhau (8 và 12), cùng một nav button đổi bo góc khi sidebar thu gọn (6 ở dạng mở, 8 ở dạng rail). Nay là 7 bậc có tên trong `App.xaml`: micro 3 / control 6 / inset 8 / card 12 / flyout 14 / modal 16 / pill 999, kèm `Services/UiCornerRadius.cs` cho code-behind đọc chung token với markup. Thu gộp luôn `RuControlCornerRadius` với `AppControlCornerRadius` — hai tên cùng giá trị 6, tức hai chỗ để sửa mà một bên không đổi. Hình dạng cố ý lệch (tail của bubble user `14,14,4,14`, sidebar `0,6,6,0`, progress track `0`) được ghi chú và pin riêng thay vì nhét vào scale. Test mới `CornerRadiusScaleTests` chặn tái drift; từng case đã mutation-test để chắc là thật sự bắt, không pass vacuously.

- **feat(client)**: **Một bảng duy nhất quyết định provider nào dùng field key nào.** GUI và TUI mỗi bên tự nuôi một bản sao của cùng phép ánh xạ, và chúng đã lệch nhau thật: GUI cắt tiền tố `models.dev:` trước khi gửi nên backend từ chối **mọi** key Models.dev với `Invalid settings payload`, trong khi TUI gửi dạng canonical và chạy được. Nay `ProviderCredential` (trong `RuAgent.Client`, nơi cả hai đều tham chiếu) là nguồn duy nhất: `Resolve` nhận alias cố định, tên người dùng hay gõ (`custom openai`, `claude`, `openrouter`), id trần hoặc dạng canonical; `KeyPayload` dựng đúng body — provider cố định dùng field riêng, provider catalog dùng cặp `models_dev_provider_id` + `models_dev_api_key` với **tiền tố giữ nguyên**. Tên provider không nhận ra thì trả null thay vì đoán, vì id còn dùng để sinh tên account credential trên Host.
- **fix(cli)**: **Chữ đang stream không còn bị nối vào nhầm hàng.** Mỗi frame tới là vòng lặp vẽ lại footer ghim (con trỏ rớt xuống vùng composer), rồi delta tiếp theo cứ thế ghi tiếp ngay chỗ con trỏ đang đứng — xé câu trả lời thành các mảnh rời (`you today?p`, `gs like:st with thin`). Trước đây lỗi này bị che bởi `Line()` xóa dòng, nên hiện ra như "mất đầu". Nay surface tự theo dõi điểm nối của transcript (hàng, cột, wrap, tab-stop, scroll kẹp ở đáy vùng) và **mọi lần ghi transcript đều đưa con trỏ về đúng điểm nối trước**; footer/composer vẽ tuyệt đối nên không bị ảnh hưởng. `RestoreTranscriptCursor` giữ nguyên byte cũ nhưng chỉ còn dùng khi bắt đầu hàng mới (đầu lượt), không gọi giữa-turn nữa. Kèm mô phỏng màn hình trong test để assert **màn hình cuối cùng** thay vì chuỗi byte.

- **fix(cli)**: **Xuống dòng không còn xóa chữ vừa vẽ.** `TuiSurface.Line()` ghi `\r ESC[2K` rồi mới `\n` — tức xóa cả hàng hiện tại trước khi xuống dòng. Mọi hàng nội dung assistant đều đi qua cặp `Write` + `Line`, nên trên console thật (nơi lệnh xóa có hiệu lực) mỗi hàng bị xóa ngay sau khi vẽ: chỉ còn header/footer/notice (vốn xóa-trước-vẽ-sau trên hàng trống) và mảnh cuối chưa kịp xuống dòng. Test cũ không thấy vì `StringWriter` luôn bật `SuppressRepaints`, tắt toàn bộ lệnh xóa. Nay `Line()` chỉ xuống dòng; việc xóa thuộc về các thao tác xóa tường minh (`ClearSingleLine`, `RepaintSingleLine`, xóa đầu của `WriteBlock`). Kèm mô phỏng màn hình trong test để assert **màn hình cuối cùng** thay vì chuỗi byte.

- **fix(cli)**: **Lượt mất đầu câu trả lời giờ được vẽ lại, không còn in nối loạn.** Terminal **không in ngược được**; ta mất đầu mà đuôi đã in, nên in nốt đầu vào sau đuôi ra câu lộn xộn — tệ hơn cả mất chữ. Nay thay bằng cách **thay khối của lượt trong lịch sử dòng của `TuiSurface` rồi dựng lại màn hình từ đó**, đúng đường mà resize vốn dùng (`TuiSurface.ReplaceRecordedTail` + `TuiTranscript.RepaintAssistantText`). Chỉ thay khi `recorded <= HistoryCount`, và **từ chối** khi lượt chưa stream gì — khi đó không có khối để đặt câu trả lời vào, caller phải in nốt hoặc báo `assistant_text_truncated` chứ không được tự bịa. Khác với thay đổi vẽ trước đây, phần này **kiểm chứng được bằng test** ở tầng transcript: assert trên các dòng đã ghi, không assert chuỗi escape.

- **fix(cli)**: **Lượt trả lời không còn mất sạch chữ.** Nguyên nhân: `GET /agent/v1/runs/{runId}/events` chỉ
  `hub.Subscribe()` khi `live && !isTerminal` (`AgentV1Endpoints.cs:293`). Nếu run **đã xong** lúc client kết nối thì
  **không subscribe hub**, mà chữ của assistant **chỉ** tồn tại trong frame transient — hub lại **không có buffer phát
  lại** (`HarnessLiveEventHub.TryPublish`: không subscriber là hủy ngay, không ghi nhận mất). Durable thì vẫn phát lại từ
  store, nên `· thought · ctrl+o` và dòng `✓ 13.6s` hiện bình thường **trong khi thân chữ trống rỗng**. Đó là race giữa
  lúc run kết thúc và lúc client kịp kết nối, nên "lâu lâu thì được": model chạy nhanh mất hết, chậm hơn chút chỉ mất
  đầu. Nay lượt đối chiếu text thô đã stream với payload `assistanttext` bền của **chính run đó** (`model.step_completed`
  → `payload_ref`), rồi in nốt phần thiếu. Chỉ in nốt được **phần thiếu ở cuối**; **thiếu đầu thì không in** — terminal
  không in ngược được, nối đầu vào sau đuôi sẽ ra câu lộn xộn, nên thay vào đó báo `assistant_text_truncated: N/M
  characters reached this terminal` kèm đường đọc session. Quyết định nằm ở `AssistantTextReconciler` (hàm thuần, test
  được) chứ không vùi trong vòng chat.

- **fix(gui)**: **Delta bị rơi giờ đếm được, thay vì biến mất im lặng.** Mọi cổng từ chối một `assistant.delta` trong `AgentRunController` đều là `return` trần, nên khi đuôi câu trả lời bị rơi giữa lúc run kết thúc, transcript chỉ còn **lượt trắng** — trông y hệt một câu trả lời rất ngắn, và không có dấu vết nào để phân biệt "model nói ít" với "transcript nuốt mất chữ". Nay mỗi cổng ghi vào bộ đếm riêng (`AtIngress` / `AtUiGate` / `AsDuplicates` / `AfterCancel`) và `AssistantDeltaDrops.Lost` chỉ đếm phần **thật sự mất chữ**; hủy thao tác thì cố ý không tính vào đó. **Hành vi giữ nguyên** — đây là đo đạc, không phải sửa: em đã thử nới cổng cho phép delta tới muộn vẫn được giao, rồi gỡ lại, vì không chứng minh được race tồn tại và bản đó tự nó tạo rủi ro hồi quy (delta giao vào lúc `CompleteActiveAgentTurnAsync` đã dọn message và reload history). Sửa đúng phải đi từ bộ đếm này.

- **fix(cli)**: **Lượt hoàn tất mà không có chữ nào giờ nói ra thay vì im lặng.** Một run `completed` nhưng không delta nào tới terminal và không có tool row chỉ còn để lại dòng `✓ idle · 10.6s` — **không phân biệt được với một câu trả lời rất ngắn**. Text trả lời vẫn được persist trong session kể cả khi delta của nó không tới được client, nên cơ chế có đủ dữ liệu để biết là thiếu, chỉ là không ai nói. Nay transcript ghi `▲ no text arrived from the model · the run completed but its reply never reached this terminal · retry, or switch model with /model`. Cố ý **không** in note khi lượt đã stream chữ hoặc đã chạy tool, vì lúc đó người dùng đã thấy được chuyện gì xảy ra. Đây là báo cáo quan sát được, **không** phục hồi lại text bị mất.

- **fix(cli)**: **`agent chat` hỏi trust ngay trong composer thay vì đẩy sang shell thứ hai.** Một run mới rơi vào
  `waiting_workspace_trust` từng được xử lý bằng cách ghi một câu hướng dẫn vào transcript rồi giữ turn sống — nhưng turn
  đó **không chạy được gì cả**: không có event nào phát ra khi chờ trust, nên live row giữ nguyên state `Thinking` từ
  `BeginTurn()` và đồng hồ cứ đếm lên, trông như model đang nghĩ chậm. Tệ hơn, dòng hướng dẫn nằm trong vùng transcript
  bị sticky footer vẽ lại mỗi 120ms nên **không hiện**. Người dùng thấy đúng triệu chứng của một model treo. Nay prompt
  trust dựng **trong composer, trên cùng frame và bàn phím với approval tool**: status row đọc `▲ workspace needs trust ·
  <path>` và choice list cho `1 · trust` / `2 · cancel`. Lý do hỏi được ở đây là **đang không có gì chạy** — challenge
  còn mở nên vòng type-ahead có thể nhường bàn phím an toàn, thay vì đọc stdin giữa turn (đường `_in.ReadLineAsync` từng
  treo vĩnh viễn và đã bị bỏ). Trust vẫn là quyết định tường minh của người: prompt **mở sẵn ở cancel**, Enter trần hay
  Escape không bao giờ nới quyền, không bao giờ tự cấp. Từ chối thì **hủy run** — challenge single-use, giữ run ở đó chỉ
  để giữ active-run lock của workspace. Không có composer (redirect, `--json`, `--classic`, terminal quá nhỏ) thì giữ
  nguyên đường non-interactive: không đọc stdin, báo bounded `workspace_trust_required` kèm fallback `ru agent trust
  <run> --approve`. Turn kết thúc ngay thay vì attach vào một run không thể trả lời.
- **fix(backend)**: **Run chờ trust hết hạn không còn bị ghim vô hạn.** Challenge có `ExpiresAt` 10 phút và chỉ bị enforce **lúc quyết định** (`WorkspaceTrustRequest.Apply` trả `trust_request_expired`), còn logic hủy thì chỉ nằm trong `HarnessRecoveryScanner.ScanRunAsync` — tức **chỉ chạy lúc khởi động host**. Một host sống lâu (desktop agent mở cả ngày) không ai quét: run kẹt `waiting_workspace_trust` mãi, giữ unique active-run lock nên workspace đó **từ chối mọi run mới**, và client cũng không cứu được vì challenge đã hết hạn. Nay `AgentRuntimeLoopService` quét mỗi tick y như approval hết hạn (`IsExpiredWorkspaceTrustWait` → `CancelExpiredWorkspaceTrustAsync`, safe code `workspace_trust_expired`) và bỏ registration. Trust là pre-execution gate nên hủy không thể rollback side effect của tool.
- **fix(cli)**: **Suy luận riêng của model không còn đổ thẳng ra transcript.** Activity `Thinking` hoàn tất bị in nguyên văn bằng dòng `· <detail>`, nên câu suy nghĩ riêng của model chen giữa đúng câu trả lời người dùng đọc — vừa làm nhiễu vừa trái prompt contract (`RuAgentPromptBlocks` yêu cầu private reasoning không bao giờ hiện trong chat) và khác GUI, nơi block thinking **đóng mặc định**. Nay transcript chỉ ghi một dòng `· thought · ctrl+o`, còn nội dung suy luận nằm trong khối mở rộng — đúng như WinUI.
- **feat(cli)**: **Render markdown trong transcript.** Trước đây `TuiTranscript` in thẳng chữ của assistant, nên câu
  trả lời đầy `**đậm**`, `` `code` ``, ``` fence, heading và bullet của một model lập trình trông như log thay vì lời
  nói. Nay có `TuiMarkdown`: khối được quyết theo từng dòng (fence → code nguyên văn có gutter `│`, heading bỏ dấu `#`,
  bullet thành `•`, ordered giữ số thứ tự, quote có gutter, rule thành đường kẻ), còn inline (`**đậm**`, `*nghiêng*`, ``
  `code` ``, `~~gạch~~`, `[nhãn](url)`, escape `\*`) render tại chỗ. Bảng và nested list cố ý **không** làm: cần state mà
  renderer theo dòng không giữ, và render nửa vời còn tệ hơn không render. Vì delta có thể cắt ngang marker, **chỉ dải ký
  tự marker ở cuối buffer** được giữ lại cho delta sau (giữ từ marker ở giữa sẽ nuốt luôn wrapper tool), và
  `RenderInline` coi `*`/`_` mở đầu là **opener** chỉ khi trước đó là ký tự chữ — nhờ vậy closer của một bold run mở ở
  delta trước không bị đọc nhầm thành opener mới. Bảo đảm đã test: chữ luôn hiện đúng và đủ, kể cả khi mất lần đậm ở ranh
  giới delta.
- **fix(cli)**: **Dòng tool đọc thành câu.** Provider đặt tên tool là danh từ (`View`, `Terminal`), in xuống transcript ra `✓ view` / `✗ terminal` — đọc cục, và `✗ terminal` còn **không nói đã chạy gì** dù activity có mang `symbol`. Nay bảng động từ chuyển tên thành câu: `read`/`listed`/`searched`/`edited`/`wrote`/`ran`/`loaded`…; live row dùng thì hiệu (`⠋ reading app.cs`), dòng đã xong dùng quá khứ (`✓ read app.cs`). Tên lạ giữ nguyên thay vì bịa động từ, và tên do provider đưa **thắng** loại activity để không mất độ chính xác.
- **feat(cli)**: **`/reasoning` đặt mức suy luận của model.** GUI có dropdown này còn TUI thì không: `GET /models` vốn đã trả `selected_effort` + `reasoning.options` theo từng model nhưng TUI bỏ qua. `/reasoning` mở picker gồm `default` cộng đúng các mức model thật sự công bố, hoặc nói thẳng là model này không có mức nào để chọn; `/reasoning <mức>` ghi luôn và, giống `/backend`, không cần terminal. Lưu bằng `POST /settings` với **đúng ba field** `reasoning_effort`/`reasoning_model`/`reasoning_identity` — host từ chối payload thừa, và `identity` là snapshot catalog đã dùng để vẽ picker nên một lần lưu không thể lệch sang selection khác. `default` luôn hợp lệ vì host chỉ resolve mức khác `default` mới cần tra catalog.
- **feat(cli)**: **`/backend` lấy danh sách provider động.** Thay 4 dòng `models.dev:*` hardcode bằng `GET /models-dev` (190 provider), thứ tự: provider gốc, provider đang chọn, provider đã có key, còn lại A–Z. Lỗi fetch **hiện ra** (`models.dev list unavailable (<lý do>) - showing the known providers only`) rồi mới fallback về danh sách cũ — bài học lấy từ đúng bug GUI: danh sách bị cắt cụt mà không nói lý do thì không phân biệt được với fetch hỏng.
- **feat(cli)**: **Mọi picker lọc được bằng phím gõ.** Gõ chữ cái (và `-_.`) lọc substring trên label/detail/value, `Backspace` lùi một ký tự, footer báo `filter: groq · 3/190`, không khớp thì hiện một dòng `no match` thay vì list rỗng. **Chữ số giữ nguyên làm phím chọn nhanh** vì đó là hành vi đã có, và nó trùng ký tự trong id model; bộ lọc rỗng thì hành vi y hệt trước đó. Bộ lọc nằm ở key loop chứ không nhét vào `ChoiceList.HandleKey`, nên `ApprovalPrompt` dùng chung `HandleKey` không bị ảnh hưởng.

- **fix(gui)**: **Dropdown Provider có chỉ mục A–Z, ô search nổi bật và bộ đếm.** Catalog Models.dev ~190 dòng nên picker nay có dải chữ cái A–Z ở mép phải (bấm để cuộn tới provider đầu tiên của chữ đó), header hiện `PROVIDERS (n)` / `PROVIDERS (n of total)`, và ô search lọc theo cả tên lẫn id. Dải nằm **trong** flyout, cùng ô Grid với list và canh phải, nên không trôi ra ngoài như cột thứ hai trước đó.

### Removed
- **refactor(harness,gui,backend)**: **Dọn code chết + đổi tên theo review H3.** Xoá `RunChangeSetStore` (0 consumer production, kèm test) cùng các member test-only `NextCommitSequence`/`IsLeaseActive`/`AllocateCommitSequenceAsync` (test seed sequence qua `AppendChangeAsync` thật), các store type Agent v1 (`AgentApprovalStore`/`AgentSessionGrantStore`/`AgentModels`/`CapabilityProfile`) và `ToolScope.AppOpen` (0 consumer); đổi `WorkerOk`/`WorkerError` của health snapshot thành `BackendHealthy`/`BackendError` vì worker đã in-process, và bỏ wrapper test-only `CheckWorkerHealthAsync`. Không đổi wire/route/UI.

- **BREAKING(backend,cli,sdk)**: **Xoá tính năng fork session.** Gỡ route `POST /sessions/{id}/fork`, handler + store write-path, CLI `agent session fork` + slash `/fork`, hai menu "fork" trong GUI (session row + message), RPC `session.fork` và `sessions.fork` trong SDK; route contract 42→41. Metadata `parent_session_id`/`forked_from_message_id` của session cũ được giữ read-only nên `/tree` và trang trí nhánh trong sidebar vẫn hiển thị lịch sử; rewind không đổi. Session mới không còn fork được — dùng rewind hoặc tạo session mới; consumer RPC/CLI/SDK phải bỏ lời gọi `fork`.
- **refactor(host,worker)**: **Gỡ hẳn Runtime Worker: model generation chạy trong Host process.** Xoá `RuAgent.Runtime.Worker.exe`, typed worker WebSocket protocol v2 (`WorkerV2Contracts`/`WorkerV2Envelope`), `LoopbackModelStepRunner`, `WorkerClientOptions`, file handoff `ProtectedProviderBootstrap`/`ManagedProviderBootstrapFactory`, worker spawn trong `WorkerBrokerLaunchPlan`/`WorkerBrokerProcessManager`/`ManagedRuntimeBootstrapper`, nhánh `RU_HARNESS_WORKER_TOKEN`, và stage publish worker trong `build.bat` (13→12 stage). `RuAgent.Runtime.Worker` giữ vai trò class library chứa `WorkerV2StepService` typed; `InProcessModelStepRunner` giữ nguyên retry 3 lần/backoff 2s-5s, reset frame, sequence, receipt validation và caps. Public Host chỉ còn một child: `RuAgentBroker`. Xem ADR-0012; ADR-0002 chuyển superseded, ADR-0001 amend phần "owns the private Runtime Worker".
- **refactor(repo)**: **Xoá project `RuAgent.Connectors` (+tests) và `AgentBrokerClient`/`IAgentBrokerClient` (753+40 dòng).** `Connectors` không được project nào tham chiếu và tài liệu đã ghi "not production-composed"; `AgentBrokerClient` là v1 wire contract được đăng ký DI nhưng không có call-site production nào. Kèm gỡ khỏi `RuAgent.slnx`, DI registration, và các test chỉ phục vụ hai phần này (14 test, suite 4.917 → 4.903).
- **refactor(harness)**: **Xoá machinery workspace chết:** snapshot store (`CaptureSnapshotAsync` + bảng `workspace_file_snapshots`, schema v11 với migration drop bảng), `WorkspaceMergeEngine`, `WorkspaceCoordinatorService` (test-only wrapper), path-claim acquisition (`TryClaimPathsAsync`/`ReleasePathClaimsAsync` — 0 caller production), `RetainedApprovalRehydrator.TryRehydrateAsync` (0 caller). Giữ nguyên lock exclusive/shared, membership lease, journal + external monitor + prompt injection, `RehydrateAsync`.
- **refactor(gui,api)**: Xoá `ApiService.Workspace.cs` + `WorkspaceModels.cs` (scaffold không UI nào gọi); `public-route-contract.json` cập nhật `winui_callers`; sửa doc drift `shared-workspace-coordination.md`.
- **refactor(backend)**: **Xoá `AgentWebToolExecutor` — bản sao tool thứ hai trong Host.** Nó dựng `WebSearchAdapter` với **một** engine, trong khi bản Broker chạy **bốn** (`WebOptions.cs:19-24`): cùng một `web_search`, hai hành vi, hai nơi cấu hình. Đây đúng là thứ `AGENTS.md:33-35` cấm (*"Never add an in-process Host copy of tool semantics"*) và `docs/adr/0009-broker-execution-authority.md:39-40` đã reject (*"Hybrid (rejected): files/terminal via Broker, web kept in the Host — keeps two execution paths alive"*). `ExecuteAsync` của nó vốn đã không có caller production — chỉ `IsSearchEnabled`/`IsFetchEnabled` được đọc để quảng bá capability — nên nó vừa là code chết vừa là vi phạm invariant. Nay `AgentRuntimeCoordinatorFactory` nhận thẳng `AgentToolRuntimeAvailability` lấy từ cấu hình web của Broker; xoá cả file và `AgentWebToolExecutorTests`.

- **fix(gui)**: **Bỏ `Delete Session` khỏi context menu của một session** (bấm chuột phải vào dòng session). Menu còn 4 mục: fork, export Claude Code, export Codex, import. Kèm luôn `MenuFlyoutSeparator` đứng ngay trước nó — bỏ item cuối thì separator thành dấu gạch treo lơ lửng ở đáy menu. **Phạm vi hẹp:** nút thùng rác inline khi hover vẫn còn và vẫn xoá được session, cùng handler `OnDeleteSessionClick` và `ApiService.DeleteSessionAsync` — chỉ gỡ một trong hai đường vào, không gỡ việc xoá session khỏi app.

- **refactor(broker)**: Xoá `Policy/WorkspaceCleanliness.cs` (116 dòng, `IWorkspaceCleanlinessProvider`) + 6 test. Không có consumer production nào — grep toàn repo chỉ ra chính nó và test tự dựng. Nó nằm trong thư mục `Policy/` và mô tả "standard clean-workspace relaxation" mà `CONTEXT.md:139` cấm đúng. Thêm bug treo: `ReadToEnd()` unbounded chạy trước `WaitForExit(10_000)` nên timeout không bao giờ tới.
- **refactor(broker)**: Chuyển `Mcp/` (384 dòng) khỏi Broker assembly sang `RuAgent.Broker.Tests/Mcp/`. `McpToolBridge` mint tool ID động `mcp.{server}.{tool}` và đánh dấu `ModelEnabled: true` — `CONTEXT.md:71` liệt kê "dynamically constructed tool ID" là thứ phải tránh. Nay nằm ngoài Execution Authority + có comment cảnh báo. Xoá 3 record JSON-RPC chết trong `McpModels.cs`.
- **refactor(broker)**: Xoá `ProcessRunResult` (0 reference) và constructor chỉ để `throw NotSupportedException` ở `PolicySnapshotLoader`.
- **fix(broker,wire)**: Bỏ alias `"full"` ở `ReadProfile` — `AGENTS.md` cấm mọi fallback path. Default khi thiếu field `profile` **giữ nguyên**: `Chat` là tier hẹp hơn (không write, không terminal) nên fail đúng chiều hẹp; có 8 test site gửi hello không kèm field nên đổi lại sẽ lấy chỉ này.

- **BREAKING(providers)**: Xoá 2 built-in OpenCode Zen và Kilo Gateway — Models.dev đã có cả hai (`opencode`, `kilo`, trùng base URL). Settings cũ tự migrate: `opencode`/`kilo`/`gguf` → `models.dev:opencode`/`models.dev:kilo`, model cũ chuyển vào field `model` chung; key cũ (accounts `api_key`/`kilo_gateway_api_key`) không còn dùng, phải nhập lại key mới (accounts `opencode_api_key`/`kilo_api_key`). Xoá 4 field khỏi `SettingsSnapshot` (`OpenCodeModel`, `KiloModel`, `ApiVariant`, `KiloReasoningEnabled`), key rows + dropdown options GUI, CLI `/backend` rows; default backend mới là OpenAI. Giữ nguyên OpenAI/Anthropic (Models.dev không có `api` cho 2 ông này) và Custom.
- **BREAKING(providers)**: **Bỏ OpenAI và Anthropic khỏi picker.** Provider chỉ còn lấy từ Models.dev cộng `custom` (endpoint OpenAI-compatible bất kỳ — server nội bộ, gateway riêng — thứ mà catalog không mô tả được). Settings cũ trỏ `openai`/`anthropic` vẫn được gọi tên đúng và vẫn báo thiếu key, nhưng không chọn mới được; key row và sign-out button của hai provider này đã gỡ. Khi chưa có lựa chọn nào (settings trống, hoặc trỏ provider không còn tồn tại) app **không tự bịa** một provider nữa mà chọn provider Models.dev đầu tiên theo A–Z, và nếu list chưa tải được thì để trống thay vì đoán.
- **fix(broker,web)**: **Bỏ fallback DuckDuckGo của `web_search`.** Trước đây Google lỗi *hoặc trả 0 kết quả* là query được gửi tiếp sang DuckDuckGo, kể cả khi fallback không hề tới được Broker con (launch plan không forward biến env) nên hành vi khác nhau giữa hai đường khởi động, và model được mô tả một fallback không tồn tại. Nay đúng một engine được cấu hình; lỗi hoặc layout không đọc được trả `web_search_parse_failed` thay vì hỏi service thứ hai mà người dùng chưa từng cấu hình.

### Changed
- **feat(cli)**: **`agent chat` mặc định dùng Terminal.Gui v2 — tạm thời, chờ checklist parity thủ công của chủ sở hữu.** Bản mặc định này là **provisional**: owner vẫn phải tự chạy checklist parity trên terminal thật (cảm giác streaming, panel nổi, gõ tiếng Việt bằng IME trong cmd) trước khi coi là chốt; khi checklist chưa chạy, coi Terminal.Gui là default thử nghiệm. `RU_TUI_ENGINE=classic` là escape hatch một chu kỳ release quay lại renderer cũ, và các cổng terminal giữ nguyên: redirect, `--json`, `--classic`, `NO_COLOR`, `TERM=dumb`, viewport < 80×24 đều ở sequential path như cũ.
- **refactor(ui)**: **Một bảng copy lỗi duy nhất cho cả TUI lẫn GUI, thay vì hai catalog lệch nhau.**
  `AgentFailureCopy` (`RuAgent.Client`) giữ title/cause/fix cho mọi mã lỗi bounded; `TuiFailureCatalog` và
  `AgentFailurePresentation` cùng resolve từ đó. GUI compose một dòng từ title + fix; 8 câu desktop đang bị test pin giữ
  nguyên qua override map nhỏ trong GUI, và test parity chặn mã override nào không có trong bảng chung. Thêm 36 mã trước
  đây rơi vào fallback/raw token: budget & context (`policy_denied`, `context_limit_reached`,
  `model_step_budget_exhausted`, `tool_call_budget_exhausted`, `commit_conflict`, `unverified_after_tool_failure`), tool
  execution (`workspace_changed`, `process_timed_out`, `git_timed_out`, `invalid_terminal_write_set`), web
  (`web_response_too_large`, `web_search_parse_failed`, `web_redirect_limit`, `web_redirect_invalid`,
  `web_content_type_not_supported`, `web_json_invalid`, `web_encoding_invalid`, `web_uri_not_allowed`,
  `web_private_host`, `web_connect_failed`, `web_disabled`, `web_uri_invalid`, `web_search_endpoint_not_allowed`),
  recovery & approval (`permission_profile_changed`, `recovery_pre_dispatch`, `recovery_read_only_incomplete`,
  `broker_gateway_unavailable`, `approval_authorization_failed`), lifecycle/RPC (`invalid_preset`,
  `full_access_confirmation_required`, `trust_failed`, `run_not_parked`, `output_frame_exceeds_limit`,
  `unsupported_protocol`, `unsupported_protocol_version`, `reconcile_failed`). Toàn bộ copy TUI cũ giữ nguyên từng chữ;
  fallback generic của cả hai surface vẫn nêu tên mã và trỏ vào log.
- **BREAKING(harness)**: **File instruction gốc của workspace đổi `Ru.md` → `AGENTS.md`.** Đây là tên mà mọi coding agent khác đã dùng, nên một workspace giờ chỉ cần đúng một file để cả người lẫn agent đọc — kể cả chính repo này, vốn đã có `AGENTS.md` từ trước. Loader vẫn chỉ đọc đúng ba đường dẫn cố định theo thứ tự: `AGENTS.md` ở gốc (nạp trước), `.ru/AGENTS.md`, rồi `.ru/CONTEXT.md` — hai file sau không đổi. **Không có fallback**: workspace còn `Ru.md` sẽ **im lặng mất instruction gốc** (đúng invariant no-fallback của repo, không đọc cả hai), nên phải đổi tên file trước khi nâng cấp.
- **docs(repo)**: **Tài liệu/ADR theo topology in-process.** `architecture.md`, `runtime-behavior.md`, `CONTEXT.md`, `backend-dotnet/README.md`, `agent-tools.md`, `logging.md`, `python-runtime-boundary.md`, `tui-known-limitations.md`, `verification.md`, README, CONTRIBUTING và AGENTS cập nhật: bốn executable (RuApp, RuBackend, Broker, CLI), Host + Broker child, không còn worker process/port/protocol; full .NET matrix 12 project / 4.796 test.
- **refactor(cli,host,harness)**: **Tách file lớn thành partials thuần di chuyển (zero behavior change):** `WorkspaceCoordinatorStore` (core/Membership/Journal), `AgentCommands` (Run/Chat/Policy/Sessions/Approvals), `BrokerToolGateway` (Connection/Tools/Approvals), `AgentCliParser` (Run/Policy/Sessions/Approvals). Không đổi wire/route/UI; mọi method body được verify verbatim từng dòng. Matrix full test giờ 12 project / 4.894 test.
- **refactor(gui)**: **`AppFlyoutCornerRadius` 14 → 10.** 14 là **giá trị mà WinUI dùng cho menu và tooltip**, và là bước duy nhất nằm giữa card với modal — nên nó không phải một quyết định thiết kế mà là số mặc định ai cũng để yên. Trên một popup rộng 336px nó đọc là *mềm*: panel bo tròn, viền bo tròn, dòng bên trong bo tròn — ba kiểu bo tròn nói cùng một điều ở ba cỡ khác nhau.

  **Đổi token, không đổi hai chỗ.** `AppFlyoutCornerRadius` dùng ở 4 nơi và cả 4 đều là flyout bám nút bấm: model picker, reasoning, một flyout nữa ở `ChatView.xaml`, và `RuDropdownFlyoutStyle` cho dropdown trong settings. Trỏ riêng hai panel anh nói về giá trị khác sẽ tạo đúng cái lệch mà thang này dựng ra để chặn.

  **14 là giá trị duy nhất của nó trên thang**, nên hạ xuống bước có sẵn (12 / 8 / 6) sẽ **trùng** với `AppCardCornerRadius` / `AppInsetCornerRadius` / `AppControlCornerRadius` và `No_two_steps_share_a_value` đỏ. Nên 10 là một **bước mới**, nằm giữa inset và card, thang vẫn đơn điệu và không trùng. Pin trong `CornerRadiusScaleTests` sửa theo, kèm lý do — đúng quy trình mà chính test đó viết ra.

- **refactor(gui)**: **Bỏ dấu ✓ ở cột cuối của dòng model, và căn lại panel theo hai trục.** Dòng đang chọn giờ chỉ còn **vạch 3px ở mép trái + tên semibold** — hai kênh, đủ, và vạch là kênh mạnh hơn nên ✓ chỉ là dư. Nhưng **cột vạch vẫn phải chừa 11px ở mọi dòng**, kể cả dòng không vẽ vạch: bỏ chỗ thì tên của dòng đang chọn lệch 11px so với tên dòng khác, đúng loại cột bị nhảy mà pill từng có. **Ô tìm căn theo đúng hai cột nó lọc:** margin trái 17 để kính lúp nằm trên cùng trục với tên model, margin phải 12 để gạch dưới nằm trên cùng trục với cột số context. Trước đó chữ trong ô tìm lệch tên model 13px — thấy rõ ở một panel mà trục chính bây giờ chính là sự căn.

- **refactor(gui)**: **Số model của nhóm dời từ mép phải về cạnh tên provider.** Nó nằm cùng mép phải với cột số context, nên một số `12` trần trụng lại trông như một figure nữa: 12 gì, 12K gì, nằm cạnh model nó đang mô tả. Cạnh tên thì nó hiện là số đếm, và mép phải chỉ còn một loại thứ — đó là điều làm một cột số quét được. `Stale data` ở lại mép phải vì đó là state, không phải giá trị.

- **refactor(gui)**: **Panel chọn model: 5 đường viền còn 2, và cột số thay vì pill.** Viền của search box, gạch ngang dưới nó, gạch giữa các nhóm, viền của pill context, cộng cạnh flyout — bốn trong năm là cùng một brush, cho một danh sách duy nhất. Nay: ô tìm không viền, chỉ có một gạch làm đường dưới (focus đổi màu qua code-behind, vì một TextBox không có viền thì không tự báo mình đang được focus); các nhóm cách nhau bằng **khoảng cách**, không bằng gạch. **Pill context bỏ hẳn**, thành chữ thường trong cột cố định 40px — là pill thì nó là giá trị thứ tư giành chỗ với tên, và nó **dịch sang trái 5px ở dòng đang chọn** nên các con số không bao giờ thẳng hàng. Dòng đang chọn đánh dấu bằng **vạch 3px ở mép trái** thay vì nền xám: nền xám là thứ tư mảng xám cạnh màu hover, còn danh sách này cuộn, và mắt bắt được vạch ở mép dòng nhanh hơn bắt một lớp xám.

- **refactor(gui)**: **Panel chọn model gọn lại: 320→336 rộng, 250→300 cao, dòng 32→28.** Cột số cố định cần chỗ nên rộng lên trước, rồi rút lại để vừa: dòng 28px, padding `0,5,6,5`, khoảng cách nhóm 16→11, list 300px. **Ràng buộc em giữ là id dài nhất phải vừa** — `dots-studio/dots-3-note-preview:free` (34 ký tự, ~224px ở font 13) còn ~19px dư trong 328px, chứ 312px cũ thì bị cắt. Cột context 40px là kích thước theo thứ dài nhất `FormatTokens` phát ra (`999.9K`/`999.9M`, 6 ký tự, ~34px), không phải theo một mẫu nào. Font trong panel về số nguyên hết (12.5/10.5/9.5 → 13/11/10) vì nửa pixel vỡ khác nhau giữa các mức DPI. **Giữ nguyên** 9 resource của scrollbar: nó mảnh hơn chữ bên cạnh, mà đổi resource theme khi không nhìn được thì đổi mù.

- **refactor(broker)**: 9 bản copy y hệt nhau của `Path.GetRelativePath` trong `Tools/Files/*Adapter.cs` gộp còn một `WorkspacePathGuard.ToWorkspaceRelative`. Chuỗi này đi thẳng vào output model đọc — lệch một chỗ là cùng một đường hiện khác nhau tuỳ tool nào chạm vào nó.
- **refactor(gui)**: `EstimateTokens` gỡ magic number `3.5` và `imageCount * 1000` thành `CharsPerToken` / `TokensPerImage`.
- **docs(readme)**: README nói rõ gateway `full_access` là gì — host kiểm tra qua header `X-Interactive-Confirmed`, nên đó là **guardrail chống escalation nhầm tay**, không phải boundary bảo mật: bất kỳ thứ gì đọc được `runtime_descriptor.json` đều đặt được header. Boundary thật là bearer token trong descriptor owner-only.
- **docs(gitignore)**: Nhóm nguồn cầnh báo để ignore rule không phải tàn dư chẵt. Code media/local-model đã gỡ, nhưng residue local vẫn còn trên đĩa (`data/voices/`, `data/memory.db`, `data/gui_settings.json`, `.minigpt/`, `VBCABLE_Setup/`), nên các rule vẫn đang chằn path thật.

- **gui**: **Dropdown Provider được tinh chỉnh lại theo hướng tối giản.** Bỏ input-well bo tròn bọc ô tìm kiếm (chỉ còn
  icon + textbox với hairline kẻ dưới), bỏ divider dày giữa hai nhóm, bỏ width cứng. Nhịp dòng 32px, inset 12px **trùng
  với inset của header** nên ký tự đầu của mọi tên provider thẳng cột với nhãn `PROVIDERS` phía trên; chấm key chuyển vào
  cụm bên phải (làm cột dẫn đầu thì dòng có key thụt 16px so với dòng không có, phá mép trái); dấu tick đổi sang
  `RuInkBrush` thay vì accent để bớt một phụ thuộc màu; header nhóm 10px SemiBold với `CharacterSpacing` chuẩn cho nhãn
  nhỏ viết hoa. Chọn dòng giờ chỉ có **một** tín hiệu của app (đậm + tick) — `SelectionMode="None"` để Fluent không vẽ
  thêm màu accent của Windows lên trên. Dải A–Z phân biệt chữ tới được bằng **màu** (ink cho chữ có provider, muted cho
  chữ không) chứ không bằng opacity: mờ 22% cho ra ~1,5:1 nên 23/26 chữ vừa không bấm được vừa không đọc được.
  `RuSuccessColor` bản light đổi `#10B981` → `#047857` vì chấm 6px trên nền trắng chỉ đạt 2,54:1, dưới ngưỡng 3:1 cho đồ
  hoạ. Permission mặc định xác minh đã là `standard` trên mọi đường (backend run default, store CreatedDefault, GUI
  composer, CLI parser) — không thay đổi code.
- **feat(agent,trust)**: Model giờ là bộ lập kế hoạch tự chủ: một model step native có thể narration + nhiều tool call,
  read-only chạy song song tối đa 8, mutation/terminal giữ thứ tự, và approval resume rehydrate/re-evaluate durable batch
  mà không bắt model phát lại. Catalog preset canonical trong `RuAgent.Protocol` thay nhánh clean-workspace/Plan-Web cũ:
  `plan` auto read/Web và deny terminal/mutation; `standard` auto bounded-local mutation trong workspace và ask
  external/escape; `full_access` auto external structured file + arbitrary terminal nhưng vẫn deny structured protected
  path. Workspace trust nay explicit một lần cho mỗi canonical identity (GUI confirm hoặc CLI `--trust-workspace`); Full
  Access cần GUI gate hoặc CLI `--confirm-full-access` và terminal chạy bằng current Windows user, có thể truy cập ngoài
  workspace, không phải network/path sandbox. Migration v7→v8 chuyển preset textual, reset legacy về `plan`, yêu cầu
  trust lại; schema v10 giữ durable single-use preset snapshot/restore cho rollback.
- **feat(gui)**: **Màn welcome vẽ lại kiểu Cropped console, hết lag laptop.** Overlay cũ chạy 72 streams Bézier trên UI-thread kèm pulse/nudge loop nên giật trên iGPU, lại thêm bố cục center-stack generic và nút `Discover Excellence` lạc voice. Nay là boot screen tĩnh kiểu console: khối nội dung neo góc dưới-trái (kicker mono `LOCAL RUNTIME`, wordmark 56pt, trạng thái boot thật, progress hairline), chữ `Ru` khổng lồ tràn biên với echo offset cứng, hairline frame + corner ticks. Backend xong là tự transition trượt+mờ vào app, không còn nút bấm. Xoá `BackgroundPathsControl`; contract test pin thiết kế không-loop + theme-token.
- **fix(gui)**: **Màn boot Cropped console wrap status, có tên screen-reader và gọn trên cửa sổ hẹp.** Dòng trạng thái boot dài nay wrap thay vì tràn; overlay và status có `AutomationProperties.Name`; cửa sổ dưới 640px thì chữ nền thu còn 140pt và inset content gọn lại để glyph không đè nội dung.
- **feat(gui)**: **Dropdown provider bỏ dải chữ cái A–Z.** Dải 26 chữ cạnh tranh với ô search mà không giúp tìm nhanh hơn; list nay chỉ còn search + cuộn (virtualized sẵn), lấy lại 28px padding phải và 36px chiều cao. Xoá `JumpTargets`/`JumpLetterFor` khỏi `ProviderSetupGuidance` cùng 7 contract tests pin strip, thay bằng 1 test pin thiết kế không-strip.

### Fixed
- **fix(cli)**: **Resize liên tục làm mất hẳn giao diện Terminal.Gui.** Kéo cửa sổ terminal quét ngang qua các kích thước nhỏ hơn `80×24` trong tích tắc, và `OnScreenChanged` phản ứng ngay: bật `HandOverToSequential` rồi `RequestStop`. Handover là **một chiều suốt đời window** ("the TG frame never reopens"), nên chỉ một lần lướt qua ngưỡng cũng làm mất trọn giao diện — mất luôn wordmark, chuyển sang engine kế tiếp. Nay việc bàn giao được **hẹn giờ 250ms** và tự hủy nếu terminal đã trở lại trên ngưỡng: terminal nhỏ hẳn thì vẫn mất frame, nhưng một cái kéo chuột lướt qua thì không. Contract test cũ ghim hành vi sai nên được viết lại thành hai phần: nhỏ hẳn thì bàn giao, nháy qua ngưỡng thì giữ frame và ô prompt vẫn ở đúng chỗ.
- **fix(cli)**: **Gõ phím trong ô composer sau khi bấm `/` không bị nuốt.** `TgSlashDropdown` khai báo `CanFocus = true`, nên lúc danh sách lệnh được `Add` vào window, Terminal.Gui cấp focus cho nó. Mọi ký tự gõ sau đó rơi vào view không hiểu chữ thường và **bị mất im lặng**: composer vẫn giữ `/`, danh sách đứng yên ở 20 lệnh không lọc. Nay dropdown `CanFocus = false` — nó không thể giành focus nữa, nên focus nằm trong composer đúng như thiết kế đã ghi, và run loop (vốn đã sở hữu sẵn Up/Down/Enter/Tab/Esc) tiếp tục điều hướng danh sách. Handler `KeyDown` cùng `CanFocus = true` bị gỡ vì không còn đường nào đưa focus tới đó. Regression test `SlashDropdown_KeepsTheComposerFocusedSoTypingStillFilters` ghim cả việc giữ focus lẫn việc danh sách lọc theo những gì đã gõ.
- **fix(client)**: **Managed host nhận `--urls` theo public port thay vì bind mặc định.** Command-line configuration provider của host coi switch không giá trị `--managed-runtime` là tiêu thụ token kế tiếp, nên thứ tự cũ `--managed-runtime --urls <url>` âm thầm nuốt `--urls` và managed host luôn bind 8000 — lỗi bị che vì public port mặc định cũng là 8000. Nay `PublicHostStarter` đặt `--urls http://127.0.0.1:<publicPort>` **trước** `--managed-runtime`, URL lấy từ port cấu hình thay vì literal; regression test `Started_host_receives_urls_before_managed_runtime_for_the_public_port` pin đúng thứ tự token và port.

- **fix(hosting)**: **Broker port được validate theo public port thật.** `WorkerBrokerLaunchPlan` so broker port với hằng số 8000 trong khi broker bind dynamic port, nên một public port khác 8000 có thể trùng broker port (~1/16384) mà không bị chặn. `WorkerBrokerStartupOptions.PublicPort` nay mang public port thật từ `ManagedRuntimeBootstrapper` và plan validate theo nó; `null` vẫn fallback 8000 cho caller cũ, port ngoài range bị từ chối qua `Validate`.

- **fix(broker)**: **Hint sửa lỗi khi file IO thất bại.** `is_directory`, `file_not_found` và `file_exists` trước đây chỉ trả mã trơ khiến model không phân biệt được hướng sửa và cả run chết theo; summary của receipt nay nêu cách sửa đúng như hint edit-match đã làm, mã stable giữ nguyên và không có nội dung file nào đi qua wire.

- **fix(rpc)**: **Cờ hoàn tất writer được publish an toàn.** `_writerCompleted` của `RpcBridgeServer` đổi thành `volatile` vì reader thread ghi lúc đóng channel còn pump SSE đọc trong `TryPublish` — thiếu visibility thì pump có thể trễ một lần đóng sạch và bắn terminate fail-closed nhầm.

- **fix(cli)**: **`agent chat --json` giữ stdout thuần NDJSON — human text và prompt không còn lẫn vào luồng máy đọc.** Human text của slash commands và mọi notice chuyển sang stderr; slash tương tác dưới `--json` trả bounded `interactive_required` thay vì mở prompt; một approval dưới `--json` kết thúc chat bằng notice bounded trỏ `ru agent approve <run-id> <approval-id>` (exit 0, run giữ `waiting_approval` server-side, không auto deny). Consumer nên bỏ qua dòng trống phân cách giữa các lượt.

- **fix(rpc)**: **Subscription pump chết giữa dòng không còn treo consumer SDK.** Trước đây `RpcRunBridge` khi hết retry (hoặc gặp lỗi không phải transport) chỉ ghi stderr, còn `Run.events()` của SDK chờ mãi vì không có tín hiệu kết thúc. Nay bridge phát notification `run.detached` `{subscription_id, reason}` — `stream_interrupted` khi retry cạn/lỗi SSE, `subscription_ended` khi stream kết thúc sạch mà run chưa xác nhận terminal; detach/shutdown chủ động và backpressure không phát (đã có `bridge.shutdown`). `NotificationNames`, handshake và fixture pin danh sách mới; SDK lọc đúng subscription của mình và ném `BridgeTransportError` bounded thay vì treo.

- **fix(rpc)**: **Frame cap tính bằng byte UTF-8 thay vì ký tự, và `run.reconcile` không đọc response vô hạn.** `RpcProtocol.MaxFrameCharacters` đổi thành `MaxFrameBytes`; `RpcFrameCodec` đếm byte UTF-8 (kể cả surrogate pair) trong khi vẫn drain dòng quá khổ tới newline; cap outbound `run.output` dùng cùng đơn vị byte, và buffer cap của SDK cũng chuyển sang `Buffer.byteLength`. `run.reconcile` dùng `BoundedHttpResponseReader` (oversize → `response_too_large` bounded thay vì đọc cả body), và preflight `run.attach` dùng cancellation token của dispatch.

- **fix(gui)**: **Run `waiting_approval` được nhận nuôi không còn hiện `Running: <id>`.** `GET /runs/{id}` không mang approval id nên adoption không thể re-arm approval panel, và copy cũ rơi vào nhánh mặc định nói run đang chạy. Nay `AdoptedStatusText` có nhánh riêng: `Waiting for approval: <id> — review the approval in the session (or cancel the run)`; các status khác giữ nguyên copy và `Stop` vẫn bật. Không thêm backend call.

- **fix(gui)**: **Xoá chat đọc đúng trạng thái partial, không còn báo "failed" khi chat đã xoá.** Backend trả HTTP 200 `{"status":"error","message":"Session đã xoá nhưng artifacts còn sót, hãy thử xoá lại."}` khi file session đã mất nhưng artifacts còn; `DeleteSessionAsync` cũ chỉ nhận `status=="ok"` nên handler hiện "Backend failed to delete this chat" — sai. Nay API trả `SessionDeletionOutcome(Deleted, Partial, Message)` và message backend tới thẳng dialog lỗi; partial mở dialog "Chat deleted, cleanup incomplete" kèm nút **Retry cleanup** gọi lại đúng DELETE (retry hết partial nhưng file đã mất thì báo cleanup chưa xác nhận và nhắc artifacts tự thu hồi khi hết hạn, không nhận là xoá fail). Đường thành công giữ nguyên UX; backend không đổi.

- **fix(gui,a11y)**: **Menu chuột phải của session row mang "Session usage" và "Delete chat" cho bàn phím.** Hai nút hover của row là `IsTabStop=False` và chỉ hiện khi hover, nên người dùng bàn phím không có đường xoá chat hay mở token report. Context menu sẵn có (export/import) nay thêm hai item nối đúng hai handler cũ, giữ nguyên nút hover; `OnSessionUsageClick` nhận `FrameworkElement` thay vì chỉ `Button` — id luôn lấy từ `Tag` của phần tử được click, title fallback theo `Sessions` vì flyout item không thừa hưởng DataContext ổn định.

- **fix(cli)**: **`/model` nói rõ khi catalog không đọc được và footer picker có số dòng.** Fallback im lặng sang configured models khiến danh sách ngắn không phân biệt được với lỗi fetch; nay in dim `catalog unavailable (<reason>) - showing configured models` theo đúng kiểu `/backend`. Footer picker giờ là `backend · N rows` thay vì chỉ tên backend, giữ nguyên `filter: <query> · <matched>/<total>` khi đang lọc.

- **fix(cli)**: **Ngắt một lượt chat giờ hủy run phía server, thay vì chỉ rời stream.** Escape (khi draft rỗng) và `Ctrl+C` trước đây chỉ hủy token cục bộ: vòng SSE dừng nhưng run trên Host vẫn chạy và giữ active-run lock của workspace tới khi tự xong — một lượt bị ngắt có thể chặn cả workspace. Nay `AgentCommands.Chat` theo `activeRunId`, và đường wind-down chung `ReportInterruptionAsync` `POST` `/agent/v1/runs/{runId}/cancel` (best-effort) rồi in `Run interrupted by user · cancelled {runId}.`; POST lỗi in `run_cancel_failed` kèm fallback thủ công `ru agent cancel <run-id>`. **Chỉ run đang được theo mới bị hủy**: guard so `activeRunId` với `parkedRunId` để một park cũ không nuốt mất cancel của lượt hiện tại, và một run tự park thì không bị hủy. Escape giữ hai nhịp: nhịp đầu xóa draft, nhịp sau mới ngắt.

- **feat(cli)**: **TUI hiện run parked và có `/continue`, thay vì treo "Thinking" vô hạn.** Một run vào `waiting_user`/`reconciliation_required` không phát event nào kết thúc lượt, nên live row quay mãi và không có đường resume. Nay `TuiTranscript.ParkRun` chuyển status row thành `▲ run paused · <code>`, in **đúng một** notice mỗi lần park — `run parked · <code> · resume with /continue (or 'ru agent continue <run-id>')` — dù backend commit cả `reconciliation.required` lẫn `run.state_changed`, và nhả lượt; resume xóa paused. Lệnh mới `/continue [run-id]` (và `Continue` trần khi đã biết run parked) đọc durable cursor của run, `POST /continue`, rồi theo run từ `LastSequence` — không replay lượt cũ vào terminal. POST continue bị từ chối thì `parkedRunId` được giữ để `Continue` trần còn tác dụng; run đã terminal báo `run_not_runnable`; không có run parked thì chỉ là dòng thông tin, không phải lỗi.

- **feat(gui)**: **Mở session nhận nuôi run non-terminal, và chuyển session để parked run yên.** Sau restart, run mới nhất của session không ai theo: Continue/Stop không có gì để tác động và run parked vẫn giữ workspace lock. Nay `AgentRunController.AdoptRunAsync` nhận run mới nhất còn non-terminal khi mở session — parked hiện đúng copy resume (`Run paused: … Send Continue`, `Waiting to continue. Type Continue to resume.`), run đang chạy được subscribe từ `LastSequence` nên không replay frame cũ, và adoption bị bỏ qua khi controller đã giữ một run. Chuyển session từ run parked giờ **detach** (`StopForSessionSwitchAsync` → `DetachCurrentRunAsync`, không POST cancel) vì đó là run của người dùng để resume; run đang chạy vẫn bị hủy như trước. Copy `workspace_busy` cũng theo status: `reconciliation_required` nói gửi Continue để giữ inspection (hủy sẽ mất), `waiting_user` chỉ cần Continue rồi thử lại.

- **fix(harness)**: **Run parked sống qua restart giờ Continue được thật.** Startup sweep rehydrate runtime root cho mọi run non-terminal **trừ** `ReconciliationRequired`, mà `AgentRuntimeLoopService` chỉ drive những run có root trong `_roots`: một run `reconciliation_required` qua restart không có root, nên Continue chuyển nó sang `Running` mà drive loop không bao giờ thấy — run nằm parked và giữ workspace lock. Nay sweep bỏ nốt ngoại lệ đó, nên `ReconciliationRequired` được đăng ký như mọi run non-terminal khác; `WaitingUser` vốn đã được đăng ký sẵn và không đổi, nên thứ được thêm đúng là `ReconciliationRequired`. Sweep không tự chạy chúng (`DriveRunIfRunningAsync` chỉ chạy `Running`/`WaitingApproval`), nên đăng ký chỉ có đúng một tác dụng: làm lần Continue sau đó drivable. Hàng `waiting_approval` vốn đã được đăng ký và được drive loop xử lý bằng retained-approval rehydrator, nên không bị xử lý hai lần.

- **feat(cli)**: **`chat --session` nhận nuôi run của session khi mở lại.** Mở `ru agent chat --session <id>` trước đây không thấy run nào, nên run parked do host restart nằm vô hình và `Continue` trần tạo lượt mới thay vì resume run cũ. Nay khi session được mở tường minh, CLI đọc run mới nhất: parked thì đặt `parkedRunId` và in đúng notice của live park (dùng chung `TuiTranscript.FormatParkedNotice`), running thì chỉ gợi ý `run running · follow it with 'ru agent attach <run-id>'` (không tự theo), terminal hoặc không có run thì không làm gì. Lỗi transport chỉ ghi TUI debug trace, không làm hỏng REPL start; `/continue <run-id>` tường minh vẫn dùng được.

- **fix(harness,policy)**: **Khôi phục run sau restart hoạt động trở lại — hash snapshot không còn phụ thuộc đồng hồ.** `PolicySnapshotCanonicalizer` đưa `created_at` vào bytes hash, nên snapshot nạp lại sau restart (timestamp mới) luôn khác hash đã lưu trong `agent_runs`; `HarnessRecoveryScanner.RehydrateRuntimeRootsAsync` vì thế "kept parked" **mọi** run non-terminal, và approval/compact sau restart trả `runtime_not_ready`. `created_at` giờ là metadata trên wire, không tham gia hash (cả Core canonicalizer lẫn `BrokerPolicyContracts`), nên hash bất biến theo thời gian. Test pin điều đó: hai snapshot khác timestamp có cùng hash.

- **fix(backend,agent)**: **Durable state đi trước tác dụng phụ, không phải sau.** `continue` mở inspection gate trong RAM trước khi commit (commit conflict để lại gate mở dù durable chưa ghi); approval nhánh `allow` cấp grant Broker trước commit; cancel giết process tool trước khi validate transition. Cả ba nay đổi thứ tự: validate/commit trước, chỉ áp dụng hiệu ứng sau khi durable commit thành công. Thêm nữa, approval đã `resolved` không còn bị coi là `expired` khi quá mốc 30 phút — quyết định đã ghi là chính quyền, hết hạn chỉ áp cho approval chưa có resolution.

- **fix(broker,policy)**: **Ghi `git config` repo-local không còn chạy tự động.** Nó có thể cài các key chọn chương trình (`core.fsmonitor`, `core.hooksPath`, `diff.external`, alias) mà các lệnh git automatic sau đó thực thi; form đọc (`--get`, `--list`, `git config <key>`) vẫn auto. Cùng lượt: scope Broker tách theo từng session (`ScopesFor`) thay vì union mọi lease — một chat không còn hưởng `TerminalExecute`/`WorkspaceWrite` từ lease của chat khác; `ApplyHunks` kiểm tra context/dòng old-side và trả `patch_context_mismatch` thay vì sửa file mù; check ADS (`:`) chạy trên canonical path sau resolve; `PendingApprovalStore` validate binding trước khi xóa một-time token; diagnostics shortcut `--version/--help` chỉ áp cho executable family đã nhận diện.

- **fix(backend,images)**: **Ảnh lớn hơn 1MB gửi được như tài liệu mô tả.** Body cap của `POST /agent/v1/runs` là 1MB trong khi service cho phép 4MB/ảnh và 20MB tổng — giới hạn ảnh không bao giờ chạm tới. Endpoint runner có cap riêng 24MB (bốn data URL × 5.6M ký tự + envelope) và `RequestSizeMiddleware` có bound riêng 26MB cho đúng path đó; các route khác giữ 8MB.

- **fix(gui,cli)**: **SSE đứt giữa chừng không còn làm mất stream.** GUI adapter resume từ durable sequence cuối (bounded 3 lần, backoff 500ms) như CLI, và một frame durable hỏng chỉ bị bỏ qua thay vì giết subscription. CLI: mọi text người-đọc (session/run id, `/fork`, ANSI, `Console.Clear`) bị gate sau `--json` để stdout là NDJSON sạch; `Main` có catch-all trả exit code xác định; timeout HTTP không còn báo nhầm thành user-cancel (exit 130).

- **fix(worker,provider)**: **Prompt receipt bind đúng văn bản đã render.** Worker validate receipt với cả text ngay tại chỗ compose (`ValidateAgainst(context, text)`), và Core từ chối receipt có `prompt_sha256` toàn số 0 — shape fixture cũ không còn đi qua được như "bằng chứng". Request dựng lỗi input được map non-retryable; `HttpClient` provider bỏ timeout 100s để stream reasoning dài không bị cắt.

- **fix(persistence)**: **Consume recovery một transaction, policy rule metadata được AAD bảo vệ.** `FileRecoveryStore.ConsumeRecoveryAsync` gộp marker mapping + payload vào cùng transaction (decrypt fail thì rollback cả hai); `SqlitePolicyRuleStore` ghi envelope v2 với AAD bind `rule_id/scope/decision/creation_order/expires_at` (đọc tương thích v1); migration đọc lại `user_version` bên trong transaction IMMEDIATE để hai process không chạy lặp batch; `WorkspaceCoordinatorStore` restore/idempotency có guard status + so đủ hash.

- **fix(tooling)**: **Gate phải kiểm cái nó tuyên bố kiểm.** Gate shared-workspace tính `failed` thật từ dữ liệu thay vì hardcode 0, và test bác bỏ identity rõ nghĩa hơn. `measure_resources.ps1` được chạy thật trong pytest (phát hiện luôn bug binding mảng rỗng trên PS 5.1), fail khi process đo chết giữa chừng; `test_dotnet.ps1` nhận `-MutexName` để test runner không đụng mutex toàn cục; CI thêm `permissions: contents: read` + cache NuGet; docs (Python 3.11–3.13, route matrix, python-runtime-boundary, số test) đồng bộ lại với code.


  Chính model đã chẩn đoán đúng trong lúc chạy: *"the write tool is being blocked by the plan preset policy"*, còn durable events ghi `preset='plan'` cho cả hai run của workspace đó.

  **Nửa còn lại của cùng lỗi hạ quyền: `ResetAgentState`.** Dòng còn lại gán `_agentPreset = Standard` **mỗi lần mở session**, nên một session Full Access mở lại vẫn bị hạ xuống Standard — cùng họ lỗi, im lặng, và lần này em đã sửa nửa đầu mà bỏ sót nửa sau. Cả hai dòng đã gỡ; mặc định `standard` giờ nằm đúng chỗ của nó: field initializer + `SelectedIndex="1"` trong XAML, không cần viết lại mỗi lần vào.

- **fix(gui)**: **Dòng trạng thái không còn kẹt vĩnh viễn sau khi hành động xong.** `_localComposerStatus` là kênh *composer-local* — dành cho thông báo không có run phía sau như "file bị từ chối" — nhưng nó lại nhận text mang **vòng đời run**: `"Submitting approval…"` trong `RunAgentActionAsync` và `"Preparing action…"` ngay trước khi bắt đầu turn. Vì `UpdateAgentInlineState` phát lại kênh này đè lên trạng thái thật ở **mọi** lần refresh, và không gì xoá nó, dòng trạng thái đọc như còn đang bận **sau khi run đã kết thúc** — quan sát được khi chạy GUI thật: turn đã fail xong mà composer vẫn ghi "Submitting approval…".

  Nay `"Preparing action…"` không còn đi qua kênh đó (trạng thái run tự hiện phần mình), `RunAgentActionAsync` gọi `ClearComposerStatus()` trong `finally`, và thông báo composer-local thật — file bị từ chối, hàng đợi đầy, thiếu key — vẫn giữ nguyên cơ chế giữ nó qua các lần refresh.

- **fix(worker,provider)**: **Retry đúng chỗ, và bỏ một chặn sai trong đường tool-call của Worker.** Một `tool_calls` mà provider **không stream fragment nào** trước đây là `protocol_failure` không retry — nay retry được (`WorkerV2StepService`), vì không có call nào dở để chạy nhầm. Hai trần tài nguyên vẫn đóng: retry chỉ để chạm lại đúng trần đó. Bên cạnh đó, `malformed_payload` được tách khỏi `response_too_large` trong mapping: một chunk không đọc được là tai nạn của từng response nên đáng retry, còn response quá lớn là trần.

  `ReadFinishReason` của adapter OpenAI-compatible gọi nhầm hàm **ném** thay vì hàm đọc mềm đã có sẵn cạnh nó, nên một `finish_reason` không phải chuỗi (số, object — đúng loại endpoint preview hay gửi) giết cả run ở **bước model đầu tiên**, chưa hề có tool call nào. Nay nó dùng `TryReadString` và kết thúc turn, cùng lý do mà một marker lạ đã được xử lý trước đó ngay trong hàm này.

  **Và Worker giờ ghi nguyên nhân ra stderr** (Host đã `RedirectStandardError` sẵn): mỗi step fail ghi đúng một dòng `code=… cause=…`, chỉ bounded code, không phải message — vì message có thể chứa prompt, path hay response của provider. Trước đó `WorkerV2Server` chỉ gửi code phẳng và **vứt hẳn** inner exception, nên một run chết ở `protocol_failure` là không chẩn đoán được sau khi xảy ra. Frame lỗi trên wire **giữ nguyên đúng hai field**: `Phase1WorkerIntegrationTests` ghim tập key đó, và cái tên của nó nói rõ mục đích — fail closed, không echo payload.
  **Phía Host cũng vậy, và đó mới là nơi còn thiếu.** Mọi `WorkerProtocolException` không retry nổi khỏi `RunStepAsync` mà **không ai ghi gì** — frame mà Worker gửi và phía này từ chối (`invalid_step`, `invalid_delta`, `invalid_sequence`, `missing_done`…) biến mất cùng exception. Nay nó ghi một dòng bounded ra stderr (`ru.host step_failed code=… attempt=…`), nơi Host đã tự redirect.

  **Đọc được rồi thì mới biết hẹp ở đâu:** chạy thật cho ra `ru.worker step_failed code=protocol_failure cause=protocol_failure` — tức lỗi **có** ném trong step service, nhưng là một `WorkerV2StepException("protocol_failure")` **trần, không có inner exception**. Điều đó loại trừ lỗi provider/adapter (loại đó mang cause riêng, ví dụ `malformed_payload`). Chưa biết chính xác chỗ nào, nên em **không** sửa tiếp ở bước này — hai giả thuyết trước đó đều sai, và đoán lần thứ ba thì không khác.
  **Và đây là thứ thực sự giết run — chỉ tìm ra sau khi log kèm tên site.** `ParseToolCalls` từ chối một fragment **không có call id** chỉ vì `groups.Count > 1`. Nhưng provider đặt id và tên tool ở fragment **đầu tiên** của mỗi call rồi stream phần arguments sau đó — nên ngay khi model gọi **hai tool trong một step**, phần argument của tool thứ hai lập tức dính điều kiện này. Đó đúng là hình dạng mà `CONTEXT.md` cho phép (*"one or more ordered native calls"*) và mà một entry CHANGELOG trước đó đã sửa theo đúng hướng này. Điều kiện `groups.Count > 1` đã bị gỡ.

  Cái **thực sự mơ hồ** vẫn đóng: fragment không có id **nhưng có tên tool**, khi call hiện tại đã có dữ liệu — đó là một call thứ hai không bao giờ có id, và đoán thì có thể chạy sai tool. Chặn bảo vệ ở `WorkerV2StepService` phía sau vẫn nguyên: một group không có tên tool vẫn ra `protocol_failure` **retryable**, nên bỏ điều kiện kia không mở lỗ hổng nào.

  Test cũ ghim **hành vi sai** (`..._rejects_ambiguous_idless_native_continuation_after_parallel_calls`) nên được viết lại thành khẳng định hai call ghép đúng, và thêm một test riêng cho ca vẫn phải đóng. Sau khi sửa, chạy thật từ A đến Z: Agent tạo được dự án, báo đúng đường dẫn tuyệt đối và kích thước từng file, và tự xác minh thư mục gốc không bị đụng.

  **Cùng lúc đó: một đoạn reasoning bị in lên ba lần.** Đo activity thật của một run cho ra **ba `act_` id khác nhau, cùng detail** — tức đây **không** phải client vẽ một item ba lần, mà model thật sự lặp reasoning ở ba step đầu. Đường replay ở `AgentV1Service.Activities` cũng đúng: nó khóa `reasoningDetails` theo model step id chứ không lấy "bản mới nhất của cả run".

  Thứ tự thì **đúng** như server phát: `thinking · status · thinking · status · thinking · edit×4 …`; các hàng `status` có detail rỗng nên ẩn, nên UI hiện ba hàng thinking liền nhau rồi tới các hàng edit. Feed render trung thực, chỉ là đọc lại cùng một đoạn ba lần. Nay `AgentActivityGrouper` bỏ **phần lặp** chứ không bỏ hàng: mỗi step vẫn còn hàng và thời lượng riêng (đó là thứ duy nhất cho biết thời gian đi đâu), chỉ đoạn văn đã đọc thì hiện một lần. Cờ đánh dấu là trạng thái suy ra, tính lại mỗi lần reconcile chứ không dính vào item.


- **fix(gui)**: **Full Access không còn tự bò sang session khác.** Sau khi bỏ reset preset, preset thuộc session A có thể bị đẩy lên session B lúc gửi: `EnsureAgentPresetAsync` đẩy preset của composer lên session đang mở, nên một session người dùng **chưa từng chọn Full Access** sẽ nhận nó trong im lặng. Nay khi mở session, Full Access chỉ đi kèm nếu nó đã được đặt cho đúng session đó; `plan` và `standard` là sở thích nên vẫn đi theo.



- **docs(policy)**: **Invariant "No fallbacks" được sửa cho khớp với thứ code vốn làm — đây là quyết định, không phải sửa lỗi.** `AGENTS.md`, `CONTRIBUTING.md` và `CONTEXT.md` đều cấm *mọi* fallback, trong khi `WebOptions.cs:19-24` + `ToolExecutionService.cs:102` luôn bật ba engine HTML công khai cạnh engine đã cấu hình. Bằng chứng nghiêng hẳn về "có chủ ý": mô tả tool mà model đọc (`AgentToolDefinitionCatalog.cs:50`), `docs/operations/agent-tools.md`, các test, và commit `f34a7f04` tối ưu nó kèm lập luận cẩn thận — chỉ ba câu tiếng Anh nói ngược.

  Giữ multi-engine, sửa invariant thành **không thay thế** (no substitution): lỗi phải là bounded named code, không phải thử lại trên backend khác. Ngoại lệ hẹp được viết rõ — một tool có thể race tập endpoint upstream **của chính nó**, và mọi request vẫn qua `WebPolicy` nên không thể nới biên mạng hay bypass denial. Bỏ engine race sẽ làm `web_search` yếu đi vô nghĩa mà không đổi bất kỳ thuộc tính bảo mật nào.

  **Lỗ hổng guard đã đóng:** `tests/test_current_documentation.py` **không** nằm trong `CURRENT_DOCS`, nên `AGENTS.md` và `CONTRIBUTING.md` không bao giờ được soi, và `banned` chỉ cấm 5 cụm — không cụm nào nằm trong câu đang sai. Nay cả hai file vào `CURRENT_RULE_DOCS` và ba câu cũ vào `banned`. Đã mutation-test: đặt lại câu cũ thì guard đỏ đúng chỗ.

- **docs(terminal)**: **Comment nói dối về `core.fsmonitor` được sửa, và giới hạn được ghi lại thay vì để thành bí mật.** `GitCli.cs:56-58` khẳng định *"The same rule covers the model-visible terminal path, which pins these flags in StreamingProcessRunner"* — nhưng `BuildStartInfo` **không pin gì cả**. Cả hai comment nay nói đúng sự thật, và cả hai đường được ghi là accepted limitation trong `docs/architecture.md`.

  **Hai lần em đo ra mình sai, và cả hai đều đáng ghi:**

  **(1)** Claim ban đầu — repo tải về chạy được chương trình của riêng nó qua `git status` — **không tái hiện được**. Đo trực tiếp với git 2.55: repo có `core.fsmonitor` trỏ tới script ghi marker, `git status` không bao giờ gọi nó, form hook-path đã bị git loại bỏ.

  **(2)** Em thử pin `-c core.fsmonitor=false -c core.pager= -c diff.external=` vào runner và **làm hỏng 10 test `ManagedCommitServiceTests`**. Nguyên nhân đáng nhớ: runner này mang cả các lệnh commit do Broker quản lý, mà chúng so `DiffHash` của `git diff --cached` với preview **trước khi commit** — một `-c` làm đổi hành vi diff sẽ phá đúng bước kiểm tra đó. Gia cố bằng cách làm hỏng một kiểm tra an toàn thì không phải gia cố, nên em gỡ hết. Comment còn lại nói rõ **vì sao không pin**, để người sau không dựng lại cái bẫy đó.

  Test end-to-end em viết ra **không tái hiện được** (marker không xuất hiện dù có pin hay không) nên đã bỏ, thay bằng ghi chú trong docs. Một test xanh giả tệ hơn không có test.

- **fix(backend,broker)**: **`POST /agent/v1/runs/{id}/cancel` thực sự dừng tool đang chạy, thay vì chỉ ghi `cancelled` vào SQLite.** Chuỗi huỷ đi qua `AgentV1Service.Runs.cs:706` → `AgentRunCoordinator.cs:81` (`gateway as IToolRunCancellation`) → `AgentRunLifecycle.cs:195` (`_cancellation?.CancelRunAsync(...) ?? Task.CompletedTask`) — nhưng **không type nào trong repo implement `IToolRunCancellation`**, nên nhánh phải về luôn là `Task.CompletedTask`. Comment ngay tại `AgentV1Service.Runs.cs:700-703` mô tả đúng cái hành vi không tồn tại: *"Stop live terminal processes before committing the durable cancelled projection … merely changing SQLite state leaves a child process running"*.

  Hệ quả kép: process con (terminal/PowerShell) vẫn mutate workspace sau khi run đã terminal; và vì `HarnessRecoveryScanner.ScanRunAsync` bỏ qua run terminal, execution treo không bao giờ được đưa vào `ReconciliationRequired`. Nay: Broker giữ `RunToolCancellationRegistry` (mỗi `tool.execute` đăng ký một token nối với token của request), `AgentMessageTypes.Cancel` và `run.close` huỷ token đó, `StreamingProcessRunner` nhận token đã huỷ nên `job.KillTree()` giết cả cây tiến trình và trả `process_cancelled`; phía Host, `BrokerToolGateway` implement `IToolRunCancellation` và forward `agent.cancel` mang đúng `run_id` được yêu cầu.

  **`CancelRunAsync` best-effort, không bao giờ ném.** Endpoint commit durable `cancelled` **ngay sau** lời gọi này (`AgentV1Service.Runs.cs:706`), nên bất kỳ exception nào lọt ra — kể cả `InvalidOperationException` từ `RpcAsync` hay `OperationCanceledException` từ token của caller — sẽ làm cả request cancel thất bại và run vừa chạy tiếp vừa không được đánh dấu: đúng triệu chứng cũ quay lại qua đường khác. Giờ chỉ rethrow khi chính caller đã từ bỏ; mọi lỗi transport khác bị nuốt có chủ đích. Mất kết nối cũng không cần gửi cancel: Broker huỷ dispatch token của connection khi socket đóng, nên token nối đã tự huỷ và runner đang tự unwind. Bỏ hẳn cả nhánh "binding lệch thì im lặng bỏ qua" trước đó — nó chỉ tạo thêm một đường nuốt yêu cầu huỷ trong im lặng, và Broker vốn key theo `run_id` trong payload.

  Test mới `V2_cancel_terminates_an_in_flight_terminal_execution` chạy `ping -n 61` với `timeout_ms` 600.000 và envelope deadline 300.000 — cả hai đều dài hơn nhiều lần thời gian test, nên thứ duy nhất có thể kết thúc execution là cancel. Đã mutation-test: vô hiệu hoá `CancelRun` thì test đỏ sau 43s (hết token) thay vì xanh sau 2s.

- **fix(backend)**: **Subscription của SSE không còn bị bỏ rơi khi client ngắt giữa chừng.** `GetEventsAsync` gọi `hub.Subscribe()` ở dòng 302 nhưng `try` chỉ mở ở dòng 426, nên **năm await** ở giữa (replay durable, nhánh terminal, nhánh `live=0`) nằm ngoài vùng bảo vệ. `OperationCanceledException` — tức client disconnect, đường đi bình thườn nhất — thoát ra khỏi hàm trước khi vào `finally`, nên `HubLease.DisposeAsync` không chạy và entry `_subscriptions` ở lại vĩnh viễn cùng hai channel bounded; hub không có trần. Nay **một** `try` phủ mọi await kể từ sau khi subscribe, và hai khối dispose thủ công ở các nhánh thoát sớm bị gỡ (tránh dispose hai lần).

  **Một điều em nói thẳng:** test mới `A_client_that_disconnects_releases_its_live_subscription` khoá bất biến "hub không giữ subscription của một stream đã chết", nhưng nó **không** tái hiện được đúng cửa sổ hẹp trước fix — tail loop vốn đã nằm trong `try/finally` cũ. Không thêm test timing để dựng lại cửa sổ đó: repo đang chịu đủ flaky test rồi, và một test chỉ xanh ngẫu nhiên còn tệ hơn không có test.

- **fix(backend,sessions)**: **Lượt chat không còn biến mất khi sidebar đang liệt kê session.** `ListAsync` cố ý bỏ gate (poll 3 giây, không muốn nó chặn lượt gửi), còn ghi thì thay file bằng `File.Move(overwrite)`. Trên Windows **file không thể bị thay thế khi còn bất kỳ handle nào đang mở** — kể cả khi reader đã cấp `FileShare.Delete` (đã đo trực tiếp: `UnauthorizedAccessException`). Hai bên va nhau thì `AppendAsync` nuốt `IOException` và **trả `false`**: lượt của người dùng mất, không có lỗi nào hiện ra. Nay có `_fileGate` riêng khoá **từng thao tác file** (đọc trong `LoadUnlockedAsync`, ghi trong `WriteUnlockedAsync`), nên poll vẫn xen kẽ được với lượt gửi thay vì chờ trọn poll, nhưng lượt gửi không còn thua race nữa.

  **Sửa đầu tiên của em sai và em đã gỡ:** ban đầu em thêm `FileShare.Delete` vào reader, đo ra là vô dịch. Test mới `A_sidebar_listing_never_costs_a_chat_turn` chạy 5 vòng poll chồng 6 lượt gửi và kiểm mọi lượt đều tới nơi — nhưng **tắt hẳn khoá ở đường ghi thì test vẫn xanh**, tức nó khoá post-condition chứ không tái hiện race. Cửa sổ va chạm quá hẹp để bắt xác định mà không cần seam trong production code.

- **fix(gui)**: **Đóng cửa sổ không còn bỏ rơi tiến trình Host.** `OnWindowClosed` đẩy `DisposeWindowResourcesAsync` vào `Task.Run` — cần vậy vì `POST /host/shutdown` là I/O — nhưng hàm đó lại chạm **XAML object**: `_chatView.Dispose()` (gỡ handler, `DispatcherTimer.Stop()`, gán `Visibility`), `_logView.Dispose()` (`Rows.Clear()` trên collection đang bind), các panel. Từ thread-pool đó mọi thứ đó ném `RPC_E_WRONG_THREAD`; mà cả phần còn lại nằm trong **một** `try` duy nhất, nên khi nó ném thì `_composition.Dispose()` — thứ sở hữu tiến trình Host và Job của Worker/Broker — không bao giờ chạy, và Host cùng hai tiến trình con sống mãi sau khi GUI đã đóng.

  Nay phần XAML được marshal qua `DispatcherQueue` (`RunOnDispatcherAsync`), và **mỗi** bước dispose tự bảo vệ qua `DisposeSafely`/`DisposeSafelyAsync` nên một view ném lỗi không còn bỏ rơi phần sau — trong đó có composition, được đặt cuối và có chủ đích. Dispatcher đã biến mất cùng cửa sổ thì phần còn lại vẫn chạy, vì orphan tiến trình tệ hơn teardown dở. Hai quyết định này được pin bằng `MainWindowTeardownSourceContractTests`.

- **fix(broker,web)**: **`web_search` không còn trả mảng rỗng khi không đọc được trang.** `SearchEngineAsync` chỉ ném `web_search_parse_failed` khi `htmlResultAnchorCount > 0 && results.Count == 0`, nên một trang consent/block — **không có anchor kết quả nào** — rơi vào nhánh trả list rỗng với exit code 0. Điều đó trái đúng mô tả tool mà model đọc (`AgentToolDefinitionCatalog.cs:50`: *"fails with a bounded error rather than returning an empty answer"*) và `docs/operations/agent-tools.md:117-119`. Model nhận "tôi tìm không thấy gì" cho một trang nó thực ra chưa từng đọc được.

  Nay `results.Count == 0` là parse failure ở mọi trường hợp, và nhánh all-engines-rỗng ở `SearchAsync` throw tường minh thay vì `return Array.Empty<SourceCitation>()`. Ba test cũ đang **ghim đúng hành vi sai** được viết lại theo hợp đồng fail-closed (`Search_fails_closed_when_the_only_engine_has_no_anchors`, `Search_fails_closed_when_every_engine_is_unreadable`, `Search_does_not_query_a_second_engine_when_no_fallback_is_configured`).

- **fix(broker,policy)**: **Prompt duyệt không còn gọi thư mục credential là "thư mục ngoài".** Terminal **không** bị protected-path confinement — đó là thiết kế đã có tài liệu (`CONTEXT.md:205` *"Structured protected-path denial does not become terminal confinement"*, `README.md:77-81`), nên em **không** đổi quyết định allow/ask ở đây. Lỗi thật nằm ở reason code: một cwd hoặc path-arg trỏ vào `.ssh`/`.aws`/`.git`/`.env` đi ra cùng code `terminal_external_cwd_requires_approval` / `terminal_external_argv_requires_approval` với một thư mục tạm, nên người duyệt bị hỏi một câu hỏi sai. Nay có code riêng `terminal_protected_path_requires_approval`, và `HasUnsafeArgvPath` trả về lý do thay vì bool để phân biệt protected với merely-external.

- **fix(gui)**: **Số context trong panel chọn model là số em đoán, không phải số catalog đo.** `ModelContextSpecs.GetContextSpec` match thứ tự các tên vendor (`Contains("dots")`, `Contains("claude-3")`…) rồi khi rơi hết nhánh **trả về `128K` cho một model nó không biết gì**. Con số đó hiện trong pill trông như số đo, và cột đó đúng là thứ người ta chọn model bằng — models.dev không publish context cho đa số model, nên trước đây gần như mọi dòng đều mang một con số bịa. Nay thêm `FormatPublishedContext`: chỉ trả về khi catalog thật sự có, không có thì **cột trống**. Không đụng `GetContextSpec` vì context meter cần phỏng đoán và đã tự nói là phỏng đoán trong doc của nó.

- **fix(gui)**: **State của một dòng model có thể bị cắt mất.** `$"{ModelId} · {Annotation}"` gộp tên và state thành một chuỗi rồi cắt bằng ellipsis — model id dài là mất state, tức là đúng cái thứ dòng đó đang cảnh báo lại là phần không bao giờ hiện. Tách thành hai ô: **tên nhường chỗ, state thì không**.

- **fix(gui)**: **`Stale data` in trên mọi dòng của một provider stale, giờ in một lần trên tiêu đề nhóm.** Staleness là fact của catalog provider chứ không phải của model; `group.IsStale` đã có sẵn và view đã dùng. Lặp lại N lần là in cùng một câu N lần, và ở dòng cuối nó nằm sau ellipsis nên không ai đọc.

- **fix(gui)**: **Gõ sai thì báo nhầm rằng catalog rỗng.** Cả "không có model nào khớp" lẫn "provider không có model nào dùng được" đều hiện `No available models`, nên một từ khoá gõ lệch báo cả catalog cạn — trong khi chỉ một trong hai là lỗi người dùng sửa được. Tách `NoMatchText`.

- **fix(gui,a11y)**: **`RowAutomationText` không đọc số context.** Đó là con số người dùng chọn model bằng, và là phần duy nhất mà mắt và screen reader sẽ kết luận khác nhau nếu im lặng.

- **fix(gui)**: **`PlaceholderText` nói "Search models…" trong khi nó tìm cả provider** — `Create` giữ trọn nhóm khi tên provider khớp. Hứa hẹp hơn thực tế là hứa nửa.

- **fix(tests)**: **Guard corner-radius bỏ sót `Setter`, và đã bỏ sót thật.** `CornerRadius="5"` nằm trong `ProviderModelPicker.xaml` từ lâu, trên thang mà hai bước gần nhất là 3 và 6, mà `No_xaml_declares_a_radius_outside_the_scale` **xanh suốt** — cả regex chỉ soi `CornerRadius="n"`, còn setter thì viết `Property="CornerRadius" Value="5"`. Một guard chỉ thấy một trong hai cách viết là một guard báo thang còn nguyên trong lúc thang đang trôi. Thêm `LiteralSetter`, mutation-test: cấp lại `5` là đỏ ngay.


- **fix(gui)**: **Panel session usage nói `ended` về một run đã chạy xong.** Mapping status dùng `"succeeded"`, nhưng wire thật của host là `"completed"` — mọi run rơi vào nhánh fallback. Đã sửa theo đúng từ vựng wire (`completed` / `failed` / `interrupted` / `cancelled` / `running` / `created` / `waiting_approval` / `waiting_user` / `waiting_workspace_trust` / `waiting_history*` / `reconciliation_required`) và **pin lại bằng test** để lần đổi tên tới sẽ lộ ở test chứ không ở màn hình. Trước đó panel gọi mọi run không report là `no provider report` — câu đúng cho cả run lỗi lẫn run thành công, nên không nói được gì về run nào.

- **feat(gui)**: **Panel reasoning effort gọn tối thiểu: mỗi mức một dòng, tick luôn giữ chỗ nên label không giật khi chọn.** Bản đầu có caption + diễn giải hai dòng đã lược bỏ theo yêu cầu minimal; giữ lại phần ngầm: resource resolve một lần ngoài loop, một Click handler chung qua Tag, automation name rõ ràng. Verify trên app thật bằng screenshot + bấm chọn `low` giữ được.

- **fix(gui)**: **Dropdown model hết đơ rebuild nền theo từng publish.** Mỗi publish của grouped controller (hai trăm lần mỗi chu kỳ poll) dựng lại toàn bộ cây hàng trăm Button trên UI thread, kể cả khi flyout đang đóng không ai nhìn — đó là cơn lag vài giây khi mở picker trúng poll. Nay chỉ build khi flyout mở, đóng thì đánh dấu dirty và vẽ một lần lúc mở; label, meter và effort vẫn sống. Đo trên app thật: 458 dòng hiện trong 800ms sau khi mở (gồm animation + layout), data sẵn trong ~150ms.

- **fix(backend)**: **Compaction hết rò semaphore theo từng run.** `AgentRunCompaction` giữ một gate cho mỗi runId và không bao giờ gỡ — chạy càng lâu map càng phình. Nay release xong thì gỡ gate khi đang rảnh (so khớp instance); chồng lấn còn lại chỉ có thể thành version conflict mà cả hai đường gọi đều đã xử lý.
- **fix(cli)**: **TUI hết khựng 200ms mỗi cuối turn.** `StopLiveRow` block chờ task ticker qua `Wait(200)` trên render thread; vòng loop vốn đã check token mỗi vòng và tự thoát trong một tick nên chỉ cần Cancel, không cần join. Xoá luôn field `_liveTask` thành write-only.
- **fix(backend)**: **SQLite dùng private cache và dọn pool đúng.** `HarnessSqliteOptions` ép `Cache=Private` đúng như comment trong code vẫn đòi (shared cache bỏ qua busy_timeout bằng `SQLITE_LOCKED`), `AgentV1Service` thôi dựng connection string riêng mà dùng chung một chỗ. Kèm sửa hệ quả: pool key theo nguyên connection string nên các fixture cleanup phải `ClearAllPools()` thay vì clear một string cũ — không thì file db bị khoá, xoá temp dir thất bại.

- **perf(backend)**: **Poll `/models` hết parse lại `models-dev.json` 2 lần mỗi request.** Mỗi `/models` cho backend models.dev đọc + parse file megabytes một lần để resolve selection và một lần nữa để fill reasoning levels — fan-out poll parse lại hàng trăm lần cùng một nội dung. Nay giữ bản parse trong memory theo size+mtime, chỉ phục vụ thẳng khi cache còn tươi; stale/mất file vẫn đi đường gate + refresh như cũ. Kèm 4 test invalidation (rewrite file ngoài, recover sau corrupt).
- **perf(backend)**: **`GET /sessions` và `GET /models` hết giữ lock độc quyền trong lúc đọc đĩa.** `SessionStore.ListAsync` giữ `_gate` trong khi load + parse toàn bộ file session mỗi 3s poll, làm chat send xếp hàng sau nó; nay đọc ngoài gate (ghi atomic temp+move nên không rách), file hỏng giữa chừng thì bỏ qua như file corrupt. `SettingsStore.ReadAsync` giữ snapshot trong memory theo size+mtime, trả bản clone — save ngoài và sửa tay vẫn nhận ra qua key.
- **fix(backend)**: **Không bao giờ trả 500 HTML nữa.** Thêm `UseExceptionHandler` toàn cục: mọi exception lọt lưới thành envelope JSON `{status:error, error_code:internal_error}` có log route, thay vì trang HTML mà GUI/TUI không parse được. `StatusAsync`/`ModelsDevAsync` được bọc try/catch riêng, `ModelsAsync` catch thêm nhánh cuối `catalog_unavailable`. (Nhân tiện phát hiện và revert ngay một cache sai: share `JsonArray` giữa các response nổ `InvalidOperationException` vì node đã có parent — test bắt được ở GET thứ hai.)

- **fix(gui)**: **Thinking hiện lại animation wave.** `AttachActivityItem` tìm label của dòng đang chạy bằng `Grid.GetColumn == 1`, đúng với header 3 cột cũ (waiting pill, label, metadata). Commit `f5121de7` bỏ pill, chuyển label vào trong toggle, còn code tìm không được cập nhật: lookup luôn trả null, hàm return sớm, không đăng ký sweep, không gắn `PropertyChanged` — mọi dòng Thinking đứng yên mà không một lỗi nào. Nay lookup theo `x:Name` (`ThinkingLabel`/`EditPreviewLabel`/`AgentActivityText`, chọn bằng helper thuần `ActivityLabelElementName`), tên được contract test pin vào template nên hai bên không thể lệch nhau nữa mà test vẫn xanh. Đo trên app thật: gửi message, 3 screenshot cách nhau 250ms lúc chỉ có dòng Thinking (chưa có reply) khác pixel nhau — wave sống.

- **fix(gui)**: **Picker không còn lag khi mở, poll không còn quét lại toàn bộ danh sách.** Mở dropdown model bắn một refresh ép buộc cho từng child (hai trăm GET /models đồng thời), đó là cơn lag khi mở picker. Nay mở picker và sau khi đổi model chỉ refresh theo hạn (due-based); backend đang chọn luôn được refresh qua single controller. Fan-out còn lại (khởi động, poll) bị chặn ở 8 fetch đồng thời trong `GroupedProviderCatalogController`, và các publish dồn dập được gộp thành một lần apply sau 150ms (`UiTiming.GroupedPublishCoalesce`) thay vì re-project toàn bộ groups theo từng publish.
- **perf(gui)**: **Mở session và reload cuối turn thay toàn bộ transcript bằng một notification.** `Messages` đổi sang `BatchObservableCollection<ChatMessageItem>`; hai đường bulk load dựng list rồi `ReplaceAll` một lần thay vì một notification cho mỗi dòng (kèm `UpdateViewMode` theo từng dòng). Các đường thêm từng dòng lúc live giữ nguyên.
- **perf(gui)**: **Filter diagnostics debounce 250ms + cache dòng.** Mỗi keystroke quét tới 1000 events và serialize lại từng dòng hiển thị (mỗi dòng một `JsonSerializerOptions` mới). Nay gộp keystroke (`UiTiming.DiagnosticFilterDebounce`), dùng chung một options, và chỉ serialize event chưa từng thấy (cache theo instance, cắt theo khi trim quá 1000).
- **refactor(gui)**: **Xoá dead code đã verify zero-ref toàn repo.** `App.xaml`: `ActionCardButtonStyle`, `RuComboBoxItemStyle`, `RuComboBoxStyle`. Xoá `Converters/SessionTimeConverter.cs` + resource (wrapper chết; `SessionTimeFormatter` mà sidebar dùng giữ nguyên). `UiTiming`: `TypingDebounce`, `ObservationPoll`, `StaleReactionSeconds`. `OperationStatus.Report`. `AgentComposerPresentation.GlyphFor/NameFor` (prod dùng trực tiếp `Send/StopGlyph/Name`). Một `Border` Collapsed không tên trong `ChatView.xaml`. Param thừa `e` của `OnAgentPresetChanged` thành `_`. Các assert pin dead code trong test được gỡ tương ứng. Không đụng `AgentModeButton`/`AgentPresetBox` (luôn Collapsed nhưng bị nhiều contract test pin — quyết định sản phẩm, để lại).

- **fix(backend,providers, gui)**: **Chọn reasoning effort không còn bị văng về `default`.** Lần trước mới chỉ sửa nửa vấn đề: `ApplyModelsDevReasoning` điền `CatalogModel.Reasoning` (phía picker đọc) nhưng bỏ trống `CatalogModel.WireOptions` (phía lưu). Mức hiện trong dropdown rồi bị từ chối ngay khi bấm, nên nút quay lại `default`. Nay điền cả hai, cùng hình dạng `ProviderCatalogParser` tạo ra từ `reasoning_efforts` của provider.

  Nhưng đó vẫn chưa phải nguyên nhân gốc. **`ProviderReasoningPreferences.Save` hỏng với toàn bộ provider `models.dev:*`** — lỗi có sẵn từ trước, không liên quan tới thay đổi trên. Nó tự suy ra `ProviderSelection` từ settings qua `From(settings)`, mà `Describe` cần catalog models.dev để lấy `BaseUri`; không có catalog thì ném `ArgumentException("Unknown models.dev provider.")`. Key lưu trữ là `PreferenceKey` = SHA256 của `Backend \n BaseUri \n Model`, nên không có cách nào lấy nó cho backend models.dev.

  `Save` nay nhận `ProviderSelection` đã resolve làm tham số, và `SettingsTransitionService` lấy nó từ `ProviderCatalogService.ResolveSelectionAsync`. Việc này làm tham số bắt buộc: không còn cách gọi `Save` mà âm thầm hỏng với models.dev.

  Phía GUI: `UpdateReasoningEffortUi` trước đây luôn clamp effort về `default` khi danh sách option không chứa nó. Trước khi catalog tới, danh sách đó chỉ có `default`, nên một lựa chọn đã lưu thành công vẫn bị xoá ở lần cập nhật UI kế tiếp. `ProviderReasoningOptions.Clamp` nay chỉ clamp khi catalog của backend đang chọn thực sự đã tới và không stale.

  Đo trên app thật (`models.dev:openrouter`, `stealth/space-bunny-alpha`): `POST /settings` trả `{"status":"success"}`, `selected_effort` đọc lại đúng mức vừa chọn, và giữ nguyên sau khi restart app. Trước đó mọi lần chọn đều trả `Invalid settings payload`.

  **Còn lại, nói thẳng — nay đã sửa xong**: đọc effort từ grouped catalog là sai chỗ. Grouped controller giữ hai trăm child sau polling và fan-out fetch nên rỗng lúc khởi động; tệ hơn, `ApplyReasoningEffortAsync` lấy `identity` từ đó, rỗng thì gửi tạm chuỗi backend và backend từ chối vì `identity` phải là credential hash — bấm chọn vẫn văng về `default` ngay cả khi backend đã đúng. Nay composer đọc catalog của backend đang chọn qua `ProviderSelectedCatalog.TryResolve`: ưu tiên single controller (view trỏ nó đúng backend và refresh ngay lúc load/đổi model, mang sẵn `SelectedEffort`, `Identity`, levels), grouped chỉ fallback; view cũng nghe `StateChanged` của single để sync lại khi refresh về. Đo trên app thật: restart hiện đúng mức đã lưu (`medium`, rồi `high`), bấm `high` trong flyout thật thì label và backend cùng giữ sau 25s poll.


- **fix(backend,providers)**: **Reasoning effort chọn được trong picker thay vì chỉ có `default`.** `ProviderCatalogParser` chỉ bật reasoning khi provider tự trả `supported_parameters` + `reasoning_efforts`; OpenRouter trả bare ids, nên cả **458/458 model** rơi về `unknown` và dropdown chỉ còn một mục — không chọn được gì. Models.dev vẫn publish `reasoning_options` cho phần lớn model (264/384 của openrouter), nên parse bỏ rơi đúng phần dữ liệu đó.

  Host giờ đọc `reasoning_options` từ catalog models.dev và điền vào **những model mà provider để ở `unknown`**. Đo trên app thật (`models.dev:openrouter`): `unknown=458, levels=0` → `unknown=322, levels=136`.

  **Không suy diễn**: đây là declaration của chính provider, không phải giá trị đoán từ tên model. Chỉ nhận `effort` list tường minh — toggle-only, `reasoning_options: []` (models.dev publish vậy cho `deepseek-r1`) và thiếu field đều giữ `unknown` không có option. Values lọc qua đúng 7 giá trị `ProviderRequestOptionsValidator` chấp nhận nên picker không thể hiện effort mà runtime sẽ từ chối. Level provider tự khai không bị ghi đè, backend không phải models.dev thì không đụng.

  Contract docs `operations/provider-catalog.md` cập nhật tương ứng, nói rõ điều gì đổi. Model không có level khai báo vẫn chỉ hiện `default` — đó là đúng, không phải hỏng.

  **Rủi ro còn lại, nói thẳng**: models.dev là registry khai báo, không bảo chứng API thật chấp nhận đúng mọi level. Nếu người dùng chọn effort provider từ chối thì lỗi runtime; chưa có bắt lỗi nào map riêng cho trường hợp đó.


- **fix(gui)**: **Sửa lỗi làm trống toàn bộ vùng chat — lỗi do đợt sửa trước gây ra.** `PickerItemButtonStyle` được khai báo trong `ProviderModelPicker.xaml` `<UserControl.Resources>`, **không** có trong `App.xaml`. Đợt tối ưu trước gom palette vào record `PickerBrushes` và tra key này từ `Application.Current.Resources`, đặt luôn làm field initializer, nên lúc construct control là `KeyNotFoundException` → `ChatView` fail load → vùng chat trống trong khi sidebar vẫn render (sidebar thuộc `MainWindow`, không thuộc `ChatView`).

  `PickerBrushes.Resolve` nay nhận `ResourceDictionary` của control và đọc style từ đó; palette vẫn tra ở `Application.Current` vì các key `Ru*` thật sự nằm ở `App.xaml`. Khởi tạo sau `InitializeComponent()`.

  **4.483 test vẫn xanh trong khi app chết** — test project chỉ exercise projection, không instantiate control. Đã xác minh bằng cách chạy app thật: `RuApp.exe` sống 35s, `gui-2026-09-27.jsonl` giữ nguyên 512 byte, **không** ghi `gui_crash` nào (trước đó hôm nay có 2 critical). Thêm `GuiResourceKeyTests`: một test quét mọi `Application.Current.Resources["Key"]` trong `gui-winui3` và assert key có trong `App.xaml`; một test pin style của picker phải là view-scoped. Cả hai đã mutation-test — test thứ hai bắt đúng lỗi gốc, test thứ **không** bắt được vì mutation dùng biến alias `resources` thay vì literal nên regex không thấy. Ghi rõ giới hạn đó thay vì tuyên bố chung chung.


- **perf(gui)**: **Model picker không còn dựng lại toàn bộ danh sách mỗi phím gõ.** Picker realize mỗi dòng thành một `Button` kèm `Grid`, badge context và **4** closure pointer handler, rồi `Children.Clear()` dựng lại tất cả — và `SetSearchText` được gọi thẳng từ `TextChanged`, nên **mỗi ký tự gõ** trả giá đó trên UI thread. Với setup một provider (`models.dev:openrouter`, 384 model) đó là ~1.900 control mỗi lần rebuild. Bốn sửa, tất cả đều giữ nguyên hành vi hiển thị:
  - **Debounce 180 ms** cho ô tìm kiếm (`UiTiming.ModelSearchDebounce`, `DispatcherQueueTimer` restart-on-tick — đúng pattern timer sẵn có của repo). Một cụm gõ tốn 1 rebuild thay vì N.
  - **1 handler dùng chung** cho cả 4 event pointer, đọc row qua `Tag`, thay vì 4 closure cấp phát cho mỗi dòng mỗi lần rebuild.
  - **Brush resolve 1 lần mỗi rebuild** vào record `PickerBrushes`, thay vì 5 lần `Application.Current.Resources[...]` cho **mỗi control**.
  - **Bỏ rebuild khi nội dung không đổi** (`HasSameContentAs`). Một lần poll thường trả về đúng catalog của lần trước. Record equality không dùng được ở đây: `IReadOnlyList` so sánh theo reference nên hai projection cùng nội dung **không bao giờ** `==` — `ReferenceEquals` trên projection luôn trượt, tức optimization kiểu đó là code chết. So sánh tường minh mới thật sự bỏ được rebuild thừa.

- **fix(gui)**: **Bỏ cap 200 dòng của model picker — nó giấu 48% model của provider đang dùng.** Cap đó được thêm trong cùng đợt sửa trên, lập luận rằng catalog models.dev có 8.174 model nên cần trần theo `CONTEXT.md` "bounded everything". Sai ở hai điểm: con số 200 không có cơ sở nào, và `Create()` chỉ dựng group cho provider **đã có credential** (`ProviderCatalogService.cs:533-535` đánh `Supported=true` cho mọi model của provider `models.dev:*`), nên người dùng một provider thấy 384 dòng chứ không phải 8.174. Cap 200 giấu mất 184 dòng — gần một nửa danh sách — theo thứ tự may rủi, và provider lớn nhất (`nano-gpt`, 597 model) nuốt hết ngân sách nên các provider sau **không hiện được**.

  Việc này gợi lại một finding đúng mà cách sửa trước đã sai: picker **không virtualize**. Danh sách thực tế là vài trăm dòng nên `ListView` + `DataTemplate` là câu trả lời đúng, và lúc đó cap trở nên thừa. Ghi lại ở đây thay vì giả vờ đã xong. Hai test `HasSameContentAs` được giữ; 7 test cap bị gỡ.
- **fix(broker,policy)**: **Rule `deny` do người dùng tự viết bị bỏ qua hoàn toàn với file ngoài workspace.** `PolicySnapshotEvaluator` trả về `ProfileDecision` cho target `IsOutsideWorkspace` *trước* vòng lặp ordered rules, nên `deny` không bao giờ được chạy. Dưới preset `full_access` (`ExternalStructuredFile` = `allow`) nên rule `deny` cho `C:\ClientSecrets\**` ra **allow** không hỏi; dưới `standard` thành `ask` để người dùng tưởng đã chặn rồi bấm Approve. Nay vòng lặp rules chạy trước nhưng **chỉ** lấy verdict `deny`; `allow`/`ask` vẫn phải qua cổng external-directory. Comment cũ ở dòng 166 không còn claim sai. 4 test mới khoá lại, gồm 2 test chống over-correct (allow rule không được bypass external ask; last-match-wins giữ nguyên).
- **fix(broker,terminal)**: **`git grep --open-files-in-pager=<chương trình>` không cần duyệt nữa chạy.** `GitCommandAnalyzer` xếp `grep` vào `TerminalOperationClass.ReadOnly` → `TerminalAutoPolicy.IsAutoExecutable` true → `standard` + `BoundedLocalTerminal` = `allow`. Đã chứng minh thực nghiệm `cmd.exe` khởi chạy. Chặn thêm `--open-files-in-pager`, `-O`, `--paginate`, `--ext-diff`, `--textconv` — cả nhóm option làm git trao quyền cho chương trình khác — vào `Unknown` (ask). 8 test đỏ trước, xanh sau.
- **fix(gui)**: **52 chỗ `Debug.WriteLine` đang nuốt lỗi im lặng ở bản Release.** `Debug.WriteLine` bị compiler cắt khỏi Release, nên mọi lỗi trong Release build không có dấu vết: dispatcher queue từ chối frame, provider list load hỏng còn hiện rỗng, catalog refresh fail, clipboard paste, session fork/rewind. Tất cả chuyển sang `GuiDiagnosticWriter.AppendTraceLine` (`gui-trace.jsonl`, bounded, không throw, chạy cả Release).
- **fix(readme)**: Badge test đểnh `4%2C4472` (thừa một chữ `4`) làm `test_readme_test_count_matches_the_recorded_full_run` fail — CI đang đỏ trên `dev`. Sửa thành `4%2C472`.
- **fix(docs)**: `docs/operations/verification.md` phát lệnh `ruff check src` và `mypy src` trong khi `src/` đã bị xoá (dòng 10 của chính file đó xác nhận). Sửa theo path thật.
- **fix(docs)**: Guard `test_completed_implementation_archives_are_not_kept_in_the_checkout` chỉ kiểm `docs/superpowers/{plans,specs}` trong khi policy trong `docs/README.md` áp dụng toàn repo. Nay guard cũng `docs/plans/` và bắt mọi plan trong checkout phải có `status: pending`.

- **fix(gui,backend)**: **Picker model hiện đủ provider và model trở lại.** Ba lỗi nối tiếp nhau làm dropdown chỉ hiện
  `No available models` dù key hợp lệ và catalog đầy đủ. (1) `GET /models` trả `backend` bằng **alias** thay vì dạng
  canonical — với provider Models.dev đó là id trần `openrouter` trong khi client gom nhóm theo `models.dev:openrouter`,
  nên **mọi** response bị coi là của provider khác và bị vứt; chỉ `custom` sống sót vì ở đó id và alias trùng nhau. (2)
  `GroupedProviderCatalogController` tạo child cho mỗi provider Models.dev nhưng không chuyển trạng thái polling sang
  child mới, nên child sinh sau lúc cửa sổ bật polling có `_pollingActive = false` và `RefreshIfDueAsync` trả "not due"
  ngay — mọi provider Models.dev im lặng không bao giờ fetch. (3) `AppSettingsDto` thiếu field `model` chung và
  `ProviderModelSelection.GetSelectedModel` không có nhánh cho backend Models.dev, nên model đã cấu hình bị mất và
  trigger hiện placeholder `Model...`. Đo sau khi sửa: `catalogs=190 ok=1 withCatalog=1 groups=1`, flyout hiện nhóm
  `OpenRouter` kèm context length từng model. Test cũ không bắt được (1) vì dùng fake service, và không bắt được (2) vì
  refresh bằng `force: true` — mà `force` bỏ qua cờ polling; đã thêm test ở cả hai tầng.

- **fix(gui)**: **Provider nạp từ Models.dev không còn bị bỏ đói.** `GroupedProviderCatalogController` tạo một child controller cho mỗi provider Models.dev khi danh sách về, nhưng không chuyển trạng thái polling hiện tại sang child mới. Child sinh sau lúc cửa sổ bật polling thì `_pollingActive = false`, và `RefreshIfDueAsync` trả "not due" ngay cho child không polling — nên **mọi** provider Models.dev im lặng không bao giờ fetch catalog của nó. Đường `RefreshAsync(force: false)` mà cửa sổ dùng đi qua đúng hàm đó, còn test cũ chỉ dùng `force: true` (bỏ qua cờ polling) nên không bắt được. Đã sửa và thêm test dùng đúng đường production; test đó fail trước khi sửa (`TimeoutException: Timed out waiting for the late provider to poll`) và pass sau.

- **fix(cli,backend)**: **Thông báo lỗi provider nói đúng chuyện gì đã xảy ra.** `catalog_unauthorized` từng được viết
  là "Provider key rejected · re-enter the key in GUI Settings", trong khi mã này xuất hiện ở **hai** tình huống rất khác
  nhau: key thiếu, **hoặc** provider từ chối một lần đọc model list. Tệ hơn, một lần đọc lỗi được giữ nguyên trong lúc
  retry-throttle còn hiệu lực — đo được: provider hồi phục ngay nhưng 5 lần gọi liên tiếp vẫn trả lỗi cũ, và
  `refresh:true` **không** bỏ qua throttle (chỉ có thời gian mới bỏ qua). Nên thông báo đó đẩy người dùng đi thay một key
  chưa từng có vấn đề. Nay `catalog_unauthorized` nói rõ key có thể vẫn ổn và chỉ một lần đọc bị từ chối, trỏ tới `/key`
  (TUI có lệnh này, không cần GUI); `catalog_http_error` tách khỏi `catalog_unavailable` (một cái là provider trả lỗi,
  một cái là không tới được — gộp lại thì bảo người dùng kiểm tra mạng trong khi provider đã trả lời);
  `catalog_rate_limited` tách khỏi rate-limit của lượt chạy vì nó nói về việc đọc danh sách model; `model_unavailable`
  nói rõ provider 404 model id đó, kèm cảnh báo hậu tố `:free` chỉ tồn tại khi provider thật sự liệt kê nó.
- **fix(backend,gui)**: **Snapshot catalog mang thời điểm lỗi.** `ProviderCatalogSnapshot` thêm `error_at_utc`, ghi lúc `ErrorCode` được tạo và xoá khi lần đọc sau thành công, để một lỗi cũ không đọc như lỗi đang xảy ra. Trước đó chỉ có `last_success_utc`, nên không có cách nào phân biệt "provider vừa từ chối" với "provider từ chối 25 giây trước và ta đang phát lại bản ghi cũ".
- **fix(gui)**: **Dropdown Provider hết đứt giữa catalog.** Picker dựng một `Button` cho mỗi provider trong một `StackPanel`; tới khoảng dòng 41 WinUI ném `COMException 0x800F1000` (quá nhiều UI element), exception bị `catch` rồi chỉ ghi `Debug.WriteLine` nên list **im lặng dừng ở chữ C** trong khi backend trả đủ 190 provider và mọi tầng phía trên đều đúng. Nay list là `ListView` ảo hoá — chỉ dựng dòng đang nhìn thấy — nên không còn trần element và toàn bộ catalog cuộn tới được. Kèm hai lỗi phụ cùng triệu chứng "list trắng": `ListView` bị đo bởi `StackPanel` (chiều cao vô hạn) nên dựng hết item mà không layout cái nào — nay nhận `Height` cụ thể; và item template bind bằng `{Binding}` (reflection lúc chạy) trả rỗng không báo lỗi — nay dùng `x:Bind` với `ProviderRow` là model public top-level trong `RuApp.Models`.
- **fix(backend)**: **`POST /agent/v1/runs/{runId}/approvals/{approvalId}` không còn báo "authorized" bằng token tự chế.** Khi Broker gateway không được cấu hình, gate `if (_brokerGateways is { IsConfigured: true })` bị bỏ qua nhưng response vẫn commit `approved` và trả `status: "authorized"` kèm token sinh bằng `RandomNumberGenerator` — một quyền hạn chưa từng được execution authority cấp. Nay thiếu authority trả `broker_gateway_unavailable` (503), và đường allow chỉ thành công khi Broker thật sự trả token.
- **fix(backend)**: **Ảnh đính kèm không còn bị nuốt im lặng.** `LoopbackModelStepRunner` bọc `LoadRunImagesAsync` trong `catch { }` với comment "fallback gracefully" nên decrypt ảnh lỗi là model trả lời như thể không có ảnh, người dùng không có cách nào biết. Nay fail closed với `image_payload_unavailable`.
- **fix(worker,adapter)**: **Stream `chat_completions` đứt giữa đường không còn được tính là xong.** Điều kiện cuối stream chỉ kiểm tra "đã có data nào chưa"; kết nối đứt ở ranh giới event vẫn đi tiếp và `WorkerV2StepService` tự đặt `finish_reason = "stop"`, nên câu trả lời cụt được persist như một step hoàn chỉnh. Nay yêu cầu terminal marker (`finish_reason` hoặc `data: [DONE]`) như hai adapter kia đã làm.
- **fix(backend)**: **`_receiveTimeout` của model step hết là code chết.** Khai báo 30 giây nhưng không nơi nào đọc, còn `ReceiveAsync` nhận `CancellationToken.None` — Worker nhận step rồi im lặng là run treo vĩnh viễn. Nay là deadline **theo từng frame** (một generation dài hợp lệ vẫn sống), và cancel của caller vẫn gửi `agent.step.cancel` trên socket còn mở thay vì abort kết nối.
- **fix(broker,policy)**: **`StandardApprovalThresholdMs` được thực thi.** Hằng số 900 giây có trong `TerminalLimits` và doc nói quá ngưỡng phải xin duyệt, nhưng không code nào đọc: `CommandIntentResolver` hardcode `StandardWindow` và `PolicySnapshotEvaluator` chỉ chặn hard max 1.8M, nên một lệnh bounded-local có thể chạy 30 phút không cần approval. Nay timeout class suy ra từ timeout thật, và evaluator ask `terminal_timeout_requires_approval` — đặt **sau** ordered rules và sau protected-path deny, để rule người dùng viết vẫn thắng và deny cấu trúc không bị biến thành approval.
- **fix(cli)**: **`--json` được gate đúng như tài liệu.** Doc nói `--json` chỉ nhận cùng cờ trust/full-access nhưng parser nhận vô điều kiện. Nay `run` và `chat` trả `json_requires_explicit_flags` khi thiếu cả `--trust-workspace` lẫn `--confirm-full-access`.
- **fix(hosting)**: **Start-or-attach hết báo host sống là `stale_pid` trên locale không dùng lịch Gregory.** `RuntimeDescriptorWriter` parse timestamp ISO (`ToString("O")`) bằng culture hiện tại, nên trên `th-TH`/`ar-SA` phép so sánh process-bound không bao giờ khớp và CLI/GUI spawn host thứ hai. Nay parse bằng `InvariantCulture` + `RoundtripKind`, kèm regression test chạy dưới `th-TH`.

### Build

- **build**: **Thêm `.editorconfig` và `Directory.Build.props`.** Không có file nào trong hai file này nghĩa là không có baseline style nào tới được compiler: 23 warning CA1416 đã tích tụ trong `RuAgent.Hosting` (API chỉ có trên Windows gọi từ TFM `net10.0`). Nay `EnforceCodeStyleInBuild` bật, `TreatWarningsAsErrors` bật cho project product (trừ test và WinUI — analyzer xUnit và XAML compiler đổi theo bản SDK), và `OwnerOnlyFile` được annotate `[SupportedOSPlatform("windows")]` tại đúng hai method private đã có guard `OperatingSystem.IsWindows()`. Cả solution build **0 warning**.
- **test**: **Hai guard tự-đối-chiếu nay kiểm chứng thật.** Check route chỉ xác nhận path trong contract *có xuất hiện* trong file nguồn, không bao giờ đọc `app.Map*` nên một endpoint được map mà không khai báo vẫn xanh; nay nó đọc chính các registration và fail theo cả hai chiều (42 mapped = 42 declared, wildcard `OPTIONS /{**path}` được báo riêng). Check boundary Python chỉ in inventory và mặc định **không bao giờ fail**; nay nó luôn thực thi bất biến "product là .NET only" (không interpreter file dưới `backend-dotnet/`, `gui-winui3*/`), quét thêm đuôi `.js/.ts/.rb/...`, và được wire vào CI.

- **fix(gui)**: **Dropdown Provider hết im lặng khi thiếu list.** `RefreshModelsDevProvidersAsync` trước đây nuốt lỗi chỉ bằng `Debug.WriteLine` nên backend chết là dropdown còn 3 fixed mà không có lời giải thích. Nay header hiện `PROVIDERS (tổng)` để thấy đủ 192 Models.dev + 3 fixed, fetch rớt thì `ProviderNoMatchText` báo kiểm tra backend thay vì `No provider matches`, header báo `PROVIDERS (n) — Models.dev list unavailable` khi backend chưa sẵn sàng để không tưởng list chỉ có 3 fixed, viewport `MaxHeight` 300→420 hiện ~13 dòng, scrollbar `Visible` + `ScrollBarSize` 5→8 để lộ list dài luôn cuộn được.
- **fix(protocol)**: **Digest capability lệch nhau làm mọi lượt chết `invalid_request`.** `ComputeSchemaDigest` băm form key-sort (từ fix canonical hoá manifest), nhưng `ValidatePromptContext` so với hash của document-order — thứ tự khai báo (`type, additionalProperties, properties...`) không bao giờ là alphabetical, nên mọi step.start với capability thật đều rớt ngay khi host tự validate envelope gửi đi (18ms), trước cả khi tới worker. Nay validator so với cùng hàm digest của composer. Fixture test cũ (`WorkerV2PromptCodecTests`) tự băm document-order nên align về `ComputeSchemaDigest`; worker giữ nguyên mã adapter (`http_error`/`vision_unsupported`/`empty_model_reply` không còn gộp `generation_failed`). Kèm regression test (`StepStartCapabilityDigestTests`: context production-like + toàn bộ 12 tool; worker mapping test).
- **fix(cli)**: **Turn thành công không in footer.** TUI chờ event `run.completed` để đóng turn, nhưng protocol không hề có event đó — run kết thúc bằng `run.state_changed` với `status: completed`. Nhánh đó là code chết, còn `run.state_changed` lại nằm trong danh sách bỏ qua nên trạng thái kết thúc bị vứt: mọi turn thành công hiện im lặng, không có dòng `✓ … · N tools · … files changed`, trông y hệt turn chết giữa chừng. Nay đọc `Status` của envelope để đánh dấu turn đã đóng. Ba test trước đây tự dựng event `run.completed` nên xanh trên một đường chạy thật đã chết; nay chạy đúng shape server phát, kèm test chặn `run.state_changed` lúc `running` không được in footer giữa chừng.
- **fix(client)**: **Delta có `reset:null` bị nuốt làm turn câm.** Worker serialize field rỗng tường minh, nhưng parser delta chỉ chịu `reset` true/false — một lượt chỉ có thinking + một delta ngắn (vd model free trả đúng 2 ký tự) thì không còn gì để vẽ: không header, không text, không footer vì `run.completed` bền cũng không in gì. Nay `null` đọc như không reset. Kèm test đỏ-xanh với đúng bytes production.
- **fix(providers)**: **HTTP 404 thành `model_unavailable`.** Gateway (nhất là free tier) trả 404 cả khi model không tồn tại lẫn khi hết capacity phục vụ — trước đây rớt vào `http_error` chung chung; nay cả 3 adapter báo đúng mã để card chỉ cách sửa thật (đổi model). Kèm theory test 3 adapter.
- **fix(backend)**: **Thiếu key/model fail-fast thay vì treo hết retry budget.** `AgentProviderSnapshotFactory` đọc key + check model trước mọi network fetch (thiếu key → `catalog_unauthorized`, thiếu model → `model_unavailable`); `LoopbackModelStepRunner` giữ nguyên mã catalog thay vì gộp thành `provider_bootstrap_failed`; và Core `ModelStepFailureCode` giữ mã của exception mang `IStableStepError` hợp lệ thay vì đè mọi thứ thành `model_failed` (mã lạ/méo vẫn rớt `model_failed` như cũ). Kèm test khoá fail-fast không chạm network (HTTP handler nổ khi fetch) và 3 contract test Core (giữ mã đúng / mã méo / exception thường).
- **fix(backend)**: **Baseline reconciliation bị bound theo byte.** `CaptureExpectedHashes` băm toàn bộ nội dung file (tới 16MB/file, tối đa 4096 file) đồng bộ trên đường drive — mở workspace cỡ user profile treo lượt đầu ~75s trước cả model step. Nay bỏ qua file >16MB + offline (OneDrive placeholder, không hydrate đồ của user) và dừng ở tổng 64MB đã đọc; watcher live vẫn báo thay đổi trong lúc drive. Kèm test bound + skip.
- **fix(cli)**: Thêm entry `model_failed`/`model_timeout`/`prompt_too_large`/`model_unavailable` vào `TuiFailureCatalog`.
- **feat(cli)**: **TUI xài được OpenRouter mà không cần GUI.** `/backend` picker có thêm `models.dev:openrouter`; `/backend openrouter` và `/key openrouter` là alias gõ tắt; `/model` liệt kê model đang cấu hình cho backend models.dev hiện tại lên đầu kèm dấu `current`; picker backend/model đánh dấu `no key` cho cả provider models.dev (lấy qua `GET /settings/models-dev-keys`, best-effort). Luồng free: `/backend openrouter` → `/key openrouter` → `/model cohere/north-mini-code:free`.
- **feat(cli)**: **`/model` liệt kê catalog live.** Picker đọc `GET /models?backend=` (current trước, supported A-Z, unsupported mờ + không chọn được, gắn `no key` khi thiếu credential); catalog lỗi thì rớt về list model đã cấu hình như cũ. Kèm test surface/handler/fallback.
- **fix(cli)**: **Picker model hết ngợp.** Tag `free` cho model `:free`, free xếp trước theo A–Z rồi mới tới model trả phí, tên dài giữ cả đầu lẫn đuôi (`aion-labs/…:free`) thay vì cắt cụt đầu, backend + tổng số dòng chuyển xuống footer thay vì lặp mỗi hàng.
- **fix(cli)**: **Catalog phủ nốt họ mã worker.** `provider_auth`/`provider_server_error`/`provider_transport_error`/`provider_bootstrap_invalid`/`capability_unavailable`/`protocol_failure` trước đây rớt fallback chung dù worker đã phân loại sẵn — giờ mỗi mã có title + cause + fix riêng.
- **fix(cli)**: **Tên model hiện full trong picker.** Cột label dropdown co giãn theo tên dài nhất (giữ nguyên 12 ô cho list ngắn), màn hẹp cắt giữa bằng `…` nhưng không bao giờ tràn; tên model không còn cắt cụt 24 ký tự như trước. Kèm test rộng/hẹp/cuộn-ổn-định.
- **fix(cli)**: **Dán key bằng Ctrl+V trong ô nhập ẩn.** Ô nhập key đọc phím thô nên Ctrl+V bị nuốt im lặng (ký tự control) mà ô lại không echo, người dùng tưởng paste hỏng. Nay Ctrl+V đọc thẳng clipboard Windows (STA thread, timeout 5s), chỉ lấy dòng đầu đã trim và cắt theo trần ký tự; key nhập cũng được trim trước khi lưu để copy thừa newline/space không thành key hỏng. Kèm test `SanitizePastedText` + trim-trước-lưu.
- **feat(cli)**: **Ô nhập key kiểu panel.** `/key <provider>` mở khung panel đặt tên provider, mỗi ký tự hiện một `•` (chỉ đếm, không bao giờ in nội dung), repaint đúng dòng mask; Esc hủy không lưu gì; console redirect vẫn rớt về prompt trần/`interactive_required` như cũ. Kèm test width/mask-count/không-rò-nội-dung + ưu-tiên-panel + hủy-lưu-trắng.
- **fix(cli)**: **Card lỗi TUI có catalog đầy đủ.** `ComposeFailure` trước đây chỉ in mã khô + 1 dòng remedy cho 16 nhóm mã — rơi vào `worker_failed`, `repeated_tool_call`, `workspace_busy`, `approval_stale`... thì người dùng chỉ thấy mã trơ trọi. Nay `TuiFailureCatalog` là nguồn copy duy nhất của terminal: mỗi họ mã có title + cause + fix (copy trùng GUI ở chỗ hai mặt giao nhau, `worker_unavailable`/`worker_failed` tách khỏi lỗi provider), mã lạ vẫn nêu tên mình + chỉ log và `/status`. `Remedy` cũ còn lại như facade để không vỡ caller. Kèm contract test phủ mọi mã.
- **fix(gui)**: **Tách god-class code-behind thành partial class.** `ChatView.xaml.cs` (4.561 dòng) và
  `MainWindow.xaml.cs` (2.117 dòng) thành hai lớp khổng lồ vi phạm chính luật repo ("function > 50 dòng → refactor",
  "deep nesting ≤ 3-4") và khiến mọi thay đổi dán nhảy vào một file duy nhất. Nay `ChatView` tách 5 partial theo mối quan
  tâm — `ChatView.Models.cs` (catalog model/provider + reasoning + context meter), `ChatView.AgentFeed.cs` (activity
  feed, todo panel, aurora wave), `ChatView.AgentRun.cs` (composer visuals, preset, queued turns, send/stop/fail paths),
  `ChatView.SessionHistory.cs` (open session, replay, scroll, layout columns, dispose), `ChatView.Attachments.cs` — và
  `MainWindow` tách 2 partial (`MainWindow.Sessions.cs` sidebar workspace groups, `MainWindow.SessionActions.cs`
  fork/export/import/delete/usage). Code chuyển **nguyên văn**, không đổi logic. Contract tests đọc nguồn chuyển sang
  `GuiSource.ViewText(view)` gộp mọi file partial — quyết định thuộc *class*, không phải file nào trong partial.
- **fix(harness,persistence)**: **DPAPI thêm additional entropy gắn mục đích.** `harness_key.dat` và provider bootstrap trước đây `ProtectedData.Protect(..., optionalEntropy: null, ...)` — mọi process cùng user token unprotect được chỉ với 3 dòng code. Nay entropy = SHA-256 của purpose string ("Ru.Harness.Payloads.v2" / "Ru.Provider.Bootstrap.v2"), **có đường migration**: đọc key cũ bằng null entropy rồi tự rewrite sang entropy mới (test khoá cả hai chiều: legacy đọc được + file được chuyển format). Entropy cố ý **không** gắn database path — `RU_DATA_ROOT` di chuyển hợp lệ giữa các lần chạy, gắn path là tự đặt bẫy mất payload.
- **fix(backend)**: **Outbox dispatch có fencing tại dispatcher.** Store đã chặn old-owner qua `claim_token`, consumer đã idempotent theo intent id (`AppendIfAbsentAsync`), nhưng dispatcher giữ lease cũ từng **ném** `outbox_mutation_conflict` khi ack sau khi lease bị re-claim. Nay cả Ack/Fail/Retry nhận `Conflict` → trả `LeaseLost` thay vì throw: message đã append (idempotent), history transitions là việc của owner mới. Test store-level khoá: ack/fail bằng token cũ → `Conflict`, token mới → `Acknowledged`.
- **fix(hosting)**: **Port race lúc khởi động Worker/Broker có giới hạn thử lại.** `FindFreeLoopbackPort` bind port 0 rồi release — cửa sổ giữa release và lúc con bind khiến child chết vì trùng cổng và host báo "did not become ready" không có lời giải thích. Nay khi readiness probe thất bại **kèm** child đã chết, host dọn generation đó và thử lại với cổng mới probing lại (tối đa 3 lần, chỉ khi Broker port là động — port cấu hình cứng không có gì để probe lại).
- **fix(host,gui,client)**: **Single-instance Mutex treo thay vì báo đã chạy.** `new Mutex(initiallyOwned: true, ...)` **block vô hạn** khi tiến trình khác đang giữ mutex: `RuBackend --managed-runtime` thứ hai đơ trong bootstrap (nhánh báo `public_host_already_running` không bao giờ chạy tới), một GUI chạy lần hai treo im thay vì đưa cửa sổ cũ lên, còn owner chết không release để lại abandoned mutex làm constructor kế tiếp ném `AbandonedMutexException` không được bắt. Nay acquisition zero-wait (`WaitOne(0)`), abandoned mutex được nhận thay vì ném, tên không tạo được (thiếu quyền `Global\`) đọc là "không acquire" để fallback `Local\` chạy thật. Test: tranh chấp cross-thread, adopt abandoned, release/reacquire.
- **fix(broker,host)**: **`git status` của broker hết chạy config của repo lạ.** Probe "workspace sạch" (chạy tự động mỗi lần policy hỏi) và mọi git read cố định của Broker giờ pin `-c core.fsmonitor=false` (`--no-optional-locks` đã có): một repo clone chứa `core.fsmonitor` trỏ tới chương trình trong `.git/config` không còn chạy chương trình đó với quyền broker chỉ vì ai đó mở folder. `WorkspaceStateSnapshotService` phía host (reconciliation) áp cùng pin.
- **fix(broker,policy)**: **`standard_clean_workspace_allow` không còn tự cho phép mọi truy cập ngoài workspace.** Trước đây `external_directory_required` được nhấc sạch trên workspace git sạch — đọc lẫn ghi/xoá file ngoài workspace không cần duyệt. Nay chỉ read-only probe (`read`/`list`/`grep`/`glob`/`help`) được nhấc; mutation ngoài workspace vẫn hỏi bất kể repo sạch. README/CONTEXT đồng bộ (bản cũ tuyên bố outside-workspace access luôn hỏi — sai so với code).
- **fix(worker,adapter)**: **Mọi run `chat_completions` mất token accounting.** OpenAI-compatible stream với `include_usage` gửi usage trong chunk `choices: []` **sau** chunk mang `finish_reason`; provider `yield break` ngay tại finish, step service `break` tại delta `Completed` đầu tiên — đuôi usage bị đánh rơi mỗi run, meter/token usage bằng không. Nay provider chỉ cho phép đuôi usage theo sau completion, step service drain tới cuối stream và chỉ nhận usage; cap cộng dồn 16 tool-fragment (một call write dài stream thành hàng trăm fragment) nâng lên 2048 — trần byte 64 KiB cho arguments vẫn là giới hạn thật. Kèm test regression cho đuôi usage.
- **fix(harness,persistence)**: **`WindowsDpapiKeyStore` hết đúc khoá đè lên database không đọc được.** `HasProtectedRowsAsync` coi mọi `SqliteException` là "chưa có gì để mất" — đúng kịch bản mất toàn bộ payload: DB đang bị host khác khoá + file khoá mất → đúc khoá mới, ciphertext cũ không bao giờ giải mã lại. Nay `SQLITE_BUSY`/`SQLITE_LOCKED` → `harness_key_probe_unavailable` (store unavailable, sửa xong lock chạy lại); DB hỏng hẳn (malformed) vẫn tính là nothing-to-lose. Test regression giữ DB ở exclusive mode từ connection khác.
- **fix(harness,persistence)**: DACL owner-only của file credential bootstrap được áp **ngay lúc tạo file** (constructor `FileStream` nhận `FileSecurity`) thay vì ghi xong mới harden — hết cửa sổ thừa kế ACL của thư mục.
- **fix(harness,persistence)**: Batch migration bật lại `PRAGMA foreign_keys = ON` trong `finally` — batch throw cũ để connection pooled (`Pooling = true`) mang pragma OFF cho borrower kế tiếp, trong khi comment cũ bảo "đóng connection là hồi phục" (chỉ đúng khi không pooling). `PRAGMA journal_mode = WAL` giờ được kiểm chứng kết quả: storage chia sẻ/OneDrive lặng lẽ rơi khỏi WAL nhận `harness_journal_not_wal` thay vì chạy trên giả định sai.
- **fix(client,hosting)**: `PublicHostStarter` hết để lại zombie host: host mình spawn mà 30 giây không ready thì kill cả cây tiến trình trước khi báo `public_host_start_timeout` — trước đây process cũ ôm cổng 8000, mọi lần start sau dính `public_host_port_conflict` và phải kill tay. `PortProbe.IsLoopbackPortOccupied` fail-closed: lỗi bind không rõ nguồn (Hyper-V/WSL2 excluded ranges, firewall AccessDenied) báo "bận" thay vì "rảnh" để host không crash sau đó trong Kestrel mà không có lời giải thích.
- **fix(worker)**: `WorkerV2Server.cancellations` vẫn là `Dictionary` thường trong khi chính comment của file mô tả corrupt-under-concurrency cho `requestTasks` (đã chuyển Concurrent từ trước) — cùng pattern, cùng hậu quả: hỏng map dưới sức ép, và race lookup→`Cancel()` gặp `Dispose()` của task ném `ObjectDisposedException` ra khỏi vòng lặp kết nối. Nay dùng `ConcurrentDictionary` + `TryRemove`, cancel ở cả đường bình thường lẫn cleanup đều nuốt đúng `ObjectDisposedException`.
- **fix(broker,protocol)**: Tool schema digest được canonical hóa (sort key JSON đệ quy) — manifest giống hệt nhau nhưng khác thứ tự key từng tạo digest khác nhau và Broker từ chối khởi động. Test khoá bất biến thứ tự key và phân biệt schema khác nhau.
- **fix(broker)**: Approval token (60 giây) và approval chờ duyệt (30 phút) được quét mục hết hạn mỗi lần phát mới — trước đây entry hết hạn không bao giờ được dọn, giữ arguments của proposal (có thể là nguyên nội dung file) tới hết phiên.
- **fix(broker)**: Thông báo lỗi tool không còn lộ tên kiểu exception .NET cho model (`Tool failed (ObjectDisposedException)` → câu ổn định, chẩn đoán vẫn nằm ở broker diagnostics).
- **fix(gui)**: `Dispose` của ChatView/SettingsView/DiagnosticsView không còn block UI thread chờ `DisposeAsync` (`GetAwaiter().GetResult()`) — chuyển fire-and-forget kèm log lỗi, dựa vào `ConfigureAwait(false)` sẵn có trong controller.
- **fix(backend)**: `RuBackend:BindUrl` được kiểm chứng là loopback ngay lúc khởi động; cấu hình sai đưa host ra `0.0.0.0` fail-fast (exit 4) thay vì âm thầm mở public API cho cả máy LAN.
- **docs**: Đồng bộ README/CONTEXT với hành vi permission thật: `web_search`/`web_fetch` chỉ hỏi trên `plan` (standard/full_access tự cho phép), `standard_clean_workspace_allow` chỉ nhấc read-only probe ngoài workspace, catalog 12 tool (CONTEXT còn ghi "eleven" từ trước khi có `skill`).

- **fix(backend)**: **Mọi provider Models.dev có API prefix đều chết.** Parse `api` cắt lấy mỗi authority rồi gắn `/models` + `/chat/completions` đằng sau — Kilo thật ở `api.kilo.ai/api/gateway`, OpenCode Zen ở `opencode.ai/zen/v1`, SiliconFlow ở `.../v1` nên toàn 404; OpenRouter còn tệ hơn: trả về HTML trang web (200) thay vì API. Nay giữ full `api` URL (trim `/` cuối, từ chối userinfo/query/fragment). Verify live: kilo/opencode/openrouter `/models` 200 với JSON thật, siliconflow 401 đúng nghĩa endpoint tồn tại.
- **fix(gui)**: Dropdown provider trong Settings đồng bộ chrome với chat ModelPicker: search bọc input-well + icon kính lúp, hover/pressed do style nắm (mọi row runtime cũng phản hồi), list cuộn `MaxHeight=300` + scrollbar mảnh, header `BUILT-IN`/`MODELS.DEV` semibold. Bỏ `AttachDropdownHover` gắn tay từng nút.
- **fix(gui)**: Gộp hàng key Models.dev vào Active Provider — bỏ ComboBox chọn provider thừa, nút Lưu dùng thẳng provider đang active.
- **feat(providers,gui)**: Dropdown provider có section `SIGNED IN` trên cùng + chấm xanh cho provider đã có key. Backend thêm `GET /settings/models-dev-keys` liệt kê id Models.dev đã lưu key; GUI sort A-Z, filter cả 3 sections, tự refresh sau Lưu/Đăng xuất.
- **fix(gui)**: Gộp `BUILT-IN` + `MODELS.DEV` thành một list `PROVIDERS` trộn A-Z — 3 rows cố định dời vào panel chung và sort cùng ~190 rows runtime.

- **fix(agent)**: **Cắt một tool result lớn làm đông cứng host gần tám phút.** `FitReferenceContent` tìm điểm cắt bằng cách giảm từng ký tự và **encode lại toàn bộ prefix sau mỗi bước** — O(n²) trên đúng kích thước mà sản phẩm cho phép: đo thực tế 64 KiB mất 45 ms, 512 KiB mất 3.3 giây, và **4 MiB (trần output của tool) mất 497 giây** trong một lời gọi đồng bộ trên thread của host. Nay tìm điểm cắt bằng bisection: số byte của một prefix không giảm khi prefix dài ra, nên bisection ra đúng cùng một ranh giới sau vài chục lần đo thay vì hàng triệu lần. Đã đối chiếu **byte-for-byte với bản cũ trên 211 trường hợp** (ASCII quanh và vượt ranh giới, tiếng Việt 3 byte, emoji 4 byte/surrogate pair, 200 chuỗi ngẫu nhiên trộn độ rộng ký tự): 0 khác biệt. Kèm 2 test: một test khoá "giữ đúng prefix dài nhất còn vừa" (một ký tự nữa là vượt), một test chặn trần thời gian cho 4 MiB.

- **fix(backend)**: **Gateway Broker chết vĩnh viễn sau một lần socket đứt.** `BrokerToolGateway.EnsureReadyAsync` chỉ tạo socket khi `_socket is null`, nhưng đường lỗi transport không bao giờ xoá nó — nên socket chết vẫn nằm đó, mọi RPC sau đó ném `broker_connection_closed`/`WebSocketException` cho hết phần đời còn lại của run, không có đường phục hồi. Nay `RpcAsync` bắt `ToolTransportException`/`WebSocketException`/`IOException`, huỷ socket rồi ném tiếp, để lần gọi sau kết nối lại và mở lại run lease. Mở lại lease là an toàn: `BrokerSession.TryOpenRunLease` là idempotent (`_runLeases[lease.RunId] = lease`) sau khi vẫn kiểm snapshot hash và advertised capabilities, nên policy đang áp dụng không đổi. Kèm test end-to-end: chạy broker thật, đánh chết nó, khẳng định call kế tiếp fail, dựng lại broker trên cùng port rồi khẳng định **cùng gateway đó** gọi được lại; đã kiểm chứng test đỏ khi tắt phần huỷ socket (`WebSocketException` ngay sau khi broker sống lại).
- **fix(backend)**: **Hai map trong gateway Broker chỉ tăng, không bao giờ giảm.** `_pending` được ghi ở mọi `PrepareAsync` và chỉ xoá trong `ExecuteAsync`, nên một proposal không bao giờ execute (lượt bị hỏng, model đổi ý, cancel) để lại entry vĩnh viễn; `_cancelled` được ghi ở mọi `CancelAsync` và chỉ xoá nếu execution đó có tới `ExecuteAsync`. Nay `_cancelled` được dọn luôn trong nhánh `decision_stale`, và cả hai map được `Clear()` khi gateway dispose — gateway sống đúng bằng một run lease, nên dispose là hết đời state của nó.
- **fix(worker)**: **Hai map của `WorkerV2Server` bị hai thread cùng sửa.** `requestTasks` được vòng lặp connection ghi và task của request xoá trong `finally`, `seenRequests` chỉ được thêm; cả hai là `Dictionary`/`HashSet` thường, nên chúng có thể hỏng dưới sức ép (và `requestTasks[id] = task` sau khi task đã chạy xong còn để lại một task đã hoàn tất trong map — mà cổng `request_in_progress` đọc chính map đó). Nay dùng `ConcurrentDictionary`: slot được `TryAdd` **trước** khi task chạy, và phần dọn connection duyệt trên bản snapshot thay vì enumerate map đang bị sửa (enumerate thẳng có thể ném ra khỏi `finally`). `sequences` giữ nguyên `Dictionary` vì chỉ được chạm bên trong send lock, nay có comment nói rõ kỷ luật đó.
- **fix(gui)**: **Reconnect để lại view Log/Diagnostics poll service đã dispose.** `LogView.Initialize` return sớm ngay khi đã có timer — **trước** dòng gán `_apiService` — nên lần reconnect sau đó bỏ luôn `ApiService` mới và giữ cái cũ đã bị dispose: mỗi 3 giây một `ObjectDisposedException` rơi vào catch bị nuốt, view đứng im tới hết phiên. `DiagnosticsView.Initialize` thì dựng timer + `RefreshController` mới mà không dọn cặp cũ, nên mỗi lần reconnect thêm một poller 3 giây còn sống. Nay `LogView.Initialize` thay service và timer; `DiagnosticsView` có một `DisposeRefreshInfrastructure()` dùng chung cho cả `Initialize` và `Dispose`, và `Dispose` không còn bỏ sót `_apiService`. Kèm 3 test contract.

- **fix(agent)**: **Lượt dài chết ở tool call thứ 17 vì trần prompt reference.** `RuPromptContextProvider` dựng **một**
  `PromptReference` cho mỗi tool result và không giới hạn số lượng, còn `PromptRuntimeContext` (Core) từ chối nhiều hơn
  16 reference — ném `ArgumentException`, bị `AgentModelInvocation` map thành `prompt_contract_invalid` và **fail cả
  lượt**. Query tool result trong `SqliteModelContextSource` không có LIMIT, nên một lượt có ≥17 tool result (refactor
  nhiều file, review nhiều lượt đọc) là chết giữa việc, không phải degrade. Trần này đã được biết trong chính file đó:
  guard `references.Count < 16` ở nhánh `workspace_activity` chỉ bảo vệ reference nó tự thêm, không bảo vệ phần tool
  result phía trên. Nay provider giữ **15 tool result mới nhất**, chừa một slot cho `workspace_activity`, và khi có kết
  quả bị bỏ thì thêm một reference `tool_result_omitted` nói rõ còn bao nhiêu kết quả cũ không được mang theo (chúng vẫn
  nằm trong conversation history). Thêm một invariant check cuối hàm để nguồn reference thứ ba thêm sau này fail với tên
  đúng chỗ (`prompt_references_over_core_cap:...`) thay vì mã `prompt_contract_invalid` trỏ sai subsystem.
  `PromptRuntimeContext.MaxRuntimeReferences` là hằng public để Host dùng chung con số với Core thay vì chép literal. Kèm
  2 test: 19 tool result → context dựng được, giữ đúng cửa sổ mới nhất và có note; đúng bằng ngân sách → không mất gì và
  không có note. Đã kiểm chứng test bắt được hồi quy: bỏ phần cắt thì nó chết đúng
  `prompt_references_over_core_cap:19>16`.
- **fix(harness)**: **Mất `harness_key.dat` thì store tự đúc khoá mới thay vì từ chối.** `WindowsDpapiKeyStore.GetOrCreateKeyAsync` chỉ hỏi `File.Exists`, nên một database còn nguyên payload mà mất khoá vẫn được cấp khoá mới: mọi ciphertext cũ thành không giải mã được, còn store thì vẫn báo `Available` — lỗi chỉ lộ ra sau đó dưới dạng `payload_authentication_failed`, không có gì trỏ về nguyên nhân. README và comment trong `PublicHostServiceRegistration` đều nói fail closed. Nay nếu database đã có row trong `agent_payloads` thì từ chối bằng `harness_key_missing` và **không ghi file khoá thay thế**; database chưa có payload (hoặc file chưa có bảng) vẫn được cấp khoá như cũ, để không biến "lần chạy đầu" thành lỗi. Kèm 2 test cho cả hai chiều.
- **fix(harness)**: **Upgrade schema không atomic nên database hỏng không mở lại được.** DDL và `PRAGMA user_version =
  7` là các statement autocommit riêng, nên một lần fail giữa chừng để lại schema cũ đã bị thay một phần mà
  `user_version` vẫn nói "chưa upgrade" — và nhánh 5→6 rebuild bảng, không idempotent, nên lần khởi động sau đâm vào bảng
  `_new` còn sót và **không mở được database nữa**. Nay mỗi batch upgrade và việc tăng version nằm trong **một
  transaction** (`ApplyMigrationAsync`), nên fail thì rollback trọn: `agent_runs_new` đi theo, `user_version` vẫn 5, và
  lần chạy sau lặp lại từ trạng thái nguyên vẹn. `PRAGMA foreign_keys=OFF` được đưa **ra ngoài** transaction (trong
  transaction nó là no-op, mà thiếu nó thì `DROP TABLE agent_runs` sẽ cascade xoá đúng những row đang được copy — nên
  không thể chỉ bọc transaction quanh batch cũ). Kèm test seed một row mà CHECK của schema mới từ chối để migration fail
  giữa batch, rồi khẳng định database còn nguyên và **không còn bảng `_new` nào**; đã kiểm chứng test đỏ trên code cũ
  (`Expected: 0, Actual: 1`).
- **fix(gui)**: **Đổi session nhanh làm history của session cũ vẽ dưới tên session mới.** `ChatView.OpenSessionAsync` await `GetSessionMessagesAsync` rồi đổ thẳng vào `Messages`, không kiểm lại session sau `await` — trong khi chính file đó đã dùng đúng pattern guard cho phần usage restore. Hai lần đổi session liên tiếp (sidebar phát selection change, rồi caller gọi `OpenSessionAsync` tường minh cho cùng session) làm hai lượt load đan vào nhau, và vì `GetSessionMessagesAsync` là `POST /sessions/{id}/activate` nên session "active" phía backend có thể khác session đang hiển thị. Nay mỗi lượt mở session nhận một **generation**, mọi `await` bên trong kiểm lại generation và dừng nếu lượt mới hơn đã tiếp quản; các đường tạo session (`RecoverAgentSessionAsync`, `EnsureAgentSessionAsync`) đi qua cùng `ActivateSession` nên lượt load cũ luôn biết mình đã bị thay. 877/877 test GUI xanh, gồm hai test contract khoá thứ tự `StopActiveAgentAsync` → lưu draft → đổi session → restore draft.
- **docs**: Sửa claim quá mạnh về `PromptReceipt` trong `docs/architecture.md`. Receipt bind `instruction.*` digest vào đúng bytes instruction trong context, nhưng digest của sáu block còn lại chỉ được kiểm hình dạng, và `prompt_sha256` thì **không được tính lại** ở phía nào: overload kiểm tra thật (`ValidateAgainst(context, text)`) chỉ được gọi từ test, còn Host không nhận text đã compose nên một Worker bỏ mất một layer vẫn cho ra receipt được Core chấp nhận. Doc nay nói đúng phạm vi đó thay vì "digest-only receipt that Core validates before tool dispatch".

- **fix(backend,gui)**: **Lượt chết vì worker không tới được — ba chỗ sửa, và một trong số đó là lỗi chẩn đoán.** Anh test và thấy "model báo failed rất nhiều lần"; log nói thứ khác hẳn: `AgentRuntimeLoopService` phát `worker.unavailable` hai lần, mỗi lần ngay sau tin nhắn đầu của lượt — tức là **trước khi có bước nào chạy**, nên không phải lỗi parse hay narration.
  1. **`WorkerUnavailableException` giờ nằm trong ngân sách retry của bước.** Vòng attempt chỉ bắt `WorkerProtocolException` có cờ `Retryable`, còn exception "worker chưa nghe" **thoát thẳng ra ngoài** → lượt chết ngay ở socket bị từ chối đầu tiên. Worker là tiến trình riêng, một khoảnh khắc chưa listen không nói gì về request, nên nay nó được retry cùng ngân sách (3 lần, backoff 2s/5s) rồi mới báo lỗi.
  2. **Log bootstrap giữ cả nội dung, không chỉ con số.** `ChildProcessPolicy` chỉ ghi `line_count`/`byte_count`, nên lần này worker in ra **140 dòng / 10 KB** (bình thường 8 dòng / 323 byte) — dấu hiệu bất thường duy nhất — mà **không đọc được dòng nào**. Nay giữ **đuôi 2.000 ký tự** mỗi stream (đuôi là chỗ một tiến trình chết giải thích lý do) và cờ `truncated` nói rõ phần đầu đã bị bỏ.
  3. **App nói rõ lý do.** `worker_unavailable` không có trong bảng mã của `AgentFailurePresentation`, nên người đọc nhận đúng chuỗi `worker_unavailable` trần — dễ đọc thành lỗi của việc mình vừa làm (đúng như anh đoán "nâng cấp nhanh quá"). Nay có câu riêng: chưa tới được worker, gửi lại, lặp lại thì khởi động lại Ru — và **giữ mã trong câu** vì đó là thứ duy nhất support tra được.
  Kèm 4 test: 2 cho đuôi log (giữ đúng phần cuối, stream ngắn giữ nguyên), 1 cho câu chữ, và 1 cho việc retry — dựng runner trỏ vào cổng không có gì rồi **đếm số socket được tạo** để chứng minh nó thử lại thật, chứ không chỉ tin vào việc đọc code.
  Thêm một mảnh của cùng vấn đề, và nó là một phát hiện chứ không phải phỏng đoán: **đã có "giám sát", nhưng kiểu fail-closed.** Khi worker/broker thoát, `Program.cs` gọi `lifetime.StopApplication()` — host **tự dừng**, đúng thiết kế không-fallback (mất execution authority thì không chạy tiếp). Nghĩa là thứ anh cần **không phải** restart tự động (làm vậy là thêm một đường sống thứ hai, ngược luật), mà là **lời giải thích**: app dừng trong im lặng, người dùng chỉ thấy một loạt lượt fail. Nay host ghi một dòng `error` kèm lý do trước khi dừng.
  **Vẫn còn, và là việc thật sự lớn:** *vì sao* worker thoát giữa phiên thì chưa biết — lần tới log sẽ có đuôi output để đọc (đó là lý do sửa (2)), nhưng lần này thì không cứu được nữa.
- **fix(gui)**: **Căn hàng cho feed activity.** Hàng có toggle (thinking, write/edit, terminal có output) mở đầu bằng **hộp chevron 14px + 6px spacing** — hộp vẫn giữ chỗ khi chevron ẩn — còn hàng không có toggle dùng nhánh header phẳng với lề 0, nên chữ của chúng bắt đầu sớm hơn 20px và feed đọc như hai cột thuộc hai thứ khác nhau. Nay header phẳng nhận đúng lề 20px đó (và dòng detail muted cũng vậy), kèm comment nêu rõ 20 là *chỗ của chevron* chứ không phải khoảng cách tuỳ ý — để lần sau không ai "dọn" nó thành 0 rồi làm lệch lại.
- **fix(gui)**: **Hàng terminal đã settle không còn tự nhận là đang chạy.** Khi một lượt kết thúc, `SettleRunningRows` gọi `SettleInterruptedRun()` lên **mọi** hàng còn ở trạng thái đang chạy — kể cả hàng mà frame kết thúc bị rơi đúng cái race mà comment trong code đã mô tả. Hàng đó thành `Failed`, mà luật "hàng tool lỗi giữ nguyên chữ lúc đang chạy" khiến nó in `Running <lệnh>` **mãi mãi** — nên người dùng thấy một hàng "Running" không bao giờ biến mất cạnh những hàng `Ran` thật, và tưởng có hai hàng cho một lệnh. Nay hàng terminal là **ngoại lệ duy nhất** trong các hàng tool: chữ đang-chạy của nó là động từ tiếp diễn, thứ hết đúng ngay khi tiến trình thoát, nên hàng đã settle in `Ran <lệnh>` và để màu nói kết quả. Các hàng tool khác giữ nguyên luật cũ vì chữ của chúng (`Writing index.html`) vẫn đúng sau khi việc xong.
- **fix(gui)**: **Chevron gập của hàng activity chỉ hiện khi cần.** Icon ▸/▾ đứng trước mọi header activity là một cột glyph chạy dọc feed, trong khi người đọc chỉ cần học "dòng này gập được" đúng một lần. Nay nó ẩn lúc nghỉ và chỉ hiện khi trỏ vào hàng **hoặc khi hàng đang giữ focus** (người dùng bàn phím không có con trỏ để làm nó hiện ra). Ẩn bằng `Visibility` chứ **không** bằng `Opacity` trên foreground muted — đó đúng là kiểu double-dimming mà luật palette của repo cấm, và `VisualPolishContractTests.Status_text_never_dims_muted_foreground_with_opacity` bắt được ngay lần thử đầu. Glyph nằm trong hộp rộng cố định 14px nên nhãn bên cạnh **không nhảy chữ** khi nó xuất hiện. Kèm 2 test contract.
- **fix(gui)**: **`Status: ok` không còn chiếm một dòng trong feed.** Mỗi bước model xong là feed mọc thêm một hàng kind `Status` với safe code `ok`, rơi vào nhánh fallback `"Status: " + code` — một hàng chỉ để nói rằng mọi thứ ổn. Luật nay: một hàng status tồn tại **để giải thích**, nên khi code chỉ là chữ "thành công" (`ok`/`succeeded`) nó không được hiện; hàng vẫn giữ nguyên dữ liệu cho history. Những code thật sự mang thông tin (`reconciliation_required`, `inspection_required`, `frames_dropped`) vẫn hiện, và có test riêng để lần sau không ai "dọn" luôn chúng. Chặn ở phía GUI: producer vẫn phát event, nên CLI vẫn thấy hàng đó.
- **fix(gui)**: **Viền metadata không còn ôm `+N −N`, và khối thinking mất thanh accent.** Khung pill bao cả tên file lẫn số dòng thêm/xoá nên mấy con số đọc như *một phần của cái khung* chứ không phải *mức thay đổi*; nay viền chỉ ôm tên file, `+N −N` đứng riêng bên cạnh. Thanh accent 2px ở lề trái khối thinking cũng bỏ: nền `RuCanvasBrush` đã tách khối đó khỏi chat rồi, thanh kia chỉ đọc thành một đường kẻ nữa cạnh chữ.
- **fix(gui)**: **Màu hardcode và tên cho screen reader ở bề mặt chat.** Nút xoá ảnh đính kèm là literal duy nhất còn lại trong `ChatView.xaml`: nền `#C0000000` + chữ `White` — đo trên **một** theme rồi dùng cho cả hai. Nay đi qua token (`RuAccentBrush`/`RuOnAccentBrush`), và có luật contract mới: `ChatView.xaml` lẫn `MainWindow.xaml` không được có `Background`/`Foreground` dạng hex đặc, đúng mức luật vốn chỉ phủ Diagnostics/Log. Bốn chỗ thiếu tên đã có tên (hai nút xoá attachment, nút xoá session, ô tìm session); tên trùng `Agent task list` trên checklist bên trong panel bị bỏ vì panel đã mang tên đó. Luật mới thứ hai: **mọi command chỉ có icon** trong shell phải tự xưng tên — luật cũ là một danh sách tay 4 control nên không phát hiện được thứ không ai nhớ thêm vào.
- **fix(gui)**: **Context meter phục hồi khi mở lại session.** Session message chỉ lưu `role` và `content`, nên transcript mới mở không có báo cáo usage nào và meter giấu đi hàng system-plus-tools của nó. Durable run event vẫn giữ mọi `model.usage_recorded`, nên đường mở session replay báo cáo **mới nhất** thay vì đoán: quy tắc chọn payload ref nằm một chỗ (`SessionUsageReplayPolicy`, đi từ run mới nhất ngược về trước và dừng ở run đầu tiên có báo cáo), rồi gắn vào bubble assistant cuối cùng chưa có usage. Best-effort: lỗi trả null và meter quay về ước lượng. Kèm 5 test policy.
- **fix(gui)**: **Agent Activity không còn biến mất khi rời session hoặc tắt app.** Transcript được dựng lại từ session message, mà chúng chỉ lưu `role` và `content` — nên mọi dòng tool, thinking và task list đều mất khi mở lại session, trong khi chính session đó hiển thị đúng ngay sau lượt của nó. Lý do: đường cuối-lượt có gọi replay từ durable event, còn `OpenSessionAsync` thì **không bao giờ gọi** — nó chỉ dựng text thuần. Nay đường mở session dùng **cùng** replay và **cùng** policy căn run với assistant turn, nên một session hiển thị giống nhau dù được replay lúc mở hay dựng lại cuối lượt. Một message bị ẩn (machine tool envelope) cũng không còn chiếm ordinal assistant — nếu tính nó thì mọi run sau bị ghép lệch bubble. 4 test contract khoá lại.
- **fix(backend)**: Replay **không dựng lại task list**. Endpoint `/agent/v1/runs/{runId}/activities` dựng feed từ durable event và biết tool row lẫn thinking row, nhưng `Todo` là activity kind thêm sau nên switch replay không có case cho nó — và không có gì fail khi một switch thiếu case, nên checklist đơn giản là vắng mặt, không phân biệt được với một lượt chưa từng ghi list. Quy tắc đọc row nay nằm **một chỗ** (`AgentTodoPayload`), dùng chung bởi pipeline phát live và replay dựng lại — hai bản sao của cùng một quy tắc chính là cách chúng lệch nhau. Test viết trước và đỏ với `expected one replayed todo activity, saw 0` trong khi tool row cạnh nó vẫn replay đúng, nhờ đó phân biệt được "thiếu case" với "hỏng cơ chế".
- **fix(agent)**: System prompt nhẹ kiểu Pi — capabilities block thôi in full schema + example cho 11 tools mỗi step, nay chỉ còn `id@version` + một dòng mô tả (schema vẫn đi qua native `model_tools` và digest giữ nguyên trong receipt). Skills chuyển lazy: prompt chỉ mang tên + mô tả + đường dẫn `SKILL.md` kèm body version pin trong digest, full workflow model tự `read` khi cần thay vì nhét tới 64KB/file. Golden fixture regen (digest `capabilities`).
- **fix(agent)**: System prompt hết dạy schema ma — ví dụ tool selection còn `"op": "read"` trong khi `read` đã bỏ `op`, và dòng `Use read with op=help` trong khi `help` đã tách tool riêng, nên model làm theo là ăn `model_tool_call_invalid` rồi retry tốn tiền. Nay ví dụ dùng `{"path": "README.md"}`, help có guidance riêng, thêm guidance còn thiếu cho `read`/`list`/`edit`/`todo_write`, và gỡ hai câu voice/VTS/TTS khỏi CoreContract (media đã gỡ 2026-09-13). Golden fixture regen (SHA prompt + digest `ru.persona`/`capabilities`).
- **fix(harness)**: `ToolExecutionReceipt.WithResultPayload` **xoá `ModelContent`** — bug có sẵn, không liên quan tới todo, nhưng chỉ lộ ra khi làm tính năng này. Nó tạo receipt mới với `modelContent: default` (rỗng) sau khi đã gán `ResultPayloadId`. Hệ quả: mọi consumer đọc `receipt.ModelContent` **sau** bước đó đều nhận rỗng cho một call **thành công** — cụ thể là `AgentActivityProjector.ReadReceiptInt` đọc `count`, `added`, `removed`, `line_start`, `line_end`, nên **activity Search mất số kết quả** và **dòng Edit mất khoảng dòng**. Không có gì fail to vì "tool trả về rỗng" là kết quả hợp lệ. Kèm một test đang **khẳng định chính hành vi sai đó** (`Assert.True(...ModelContent.IsEmpty)`) — nay đổi thành khẳng định nội dung được giữ. Đây là dạng lỗi mà chỉ một tính năng mới cần đọc payload thô mới phơi ra được.
- **fix(gui)**: Sửa crash `E_XAMLPARSEFAILED` (`0x802B000A`, fault module `combase.dll`) khi gửi tin nhắn đầu tiên —
  app tự đóng sau vài giây, luôn luôn, do binding của chính em gây ra ở phiên trước. Nguyên nhân: `FontSize="{Binding
  MessageFontSize, Source={StaticResource TranscriptTypography}}"` đặt **bên trong `DataTemplate`**, tức template phải
  resolve một application resource **trong lúc đang được parse** — resource đó lại được đăng ký bằng code sau khi markup
  đã biên dịch. Template chỉ được hiện thực hoá khi có tin nhắn đầu tiên, nên app mở và sống bình thường cho tới đúng lúc
  gửi tin. Nay cỡ chữ được **áp từ code-behind** khi template load (`ApplyTranscriptTypography` trong
  `OnMessageColumnLoaded`): `TranscriptTypography` là singleton nên code đọc trực tiếp được, **bỏ hẳn resource lookup
  khỏi markup**. Kèm đăng ký `PropertyChanged` để đổi cỡ chữ khi transcript đang mở thì các dòng đã hiện cũng cập nhật. 2
  test contract mới khoá lại: không được có `FontSize` binding nào chứa `StaticResource` trong `ChatView.xaml`, và việc
  áp cỡ chữ phải nằm trong code-behind.
- **fix(gui)**: `AppDomain.CurrentDomain.UnhandledException` được gắn thêm vào `App.xaml.cs`. Crash fail-fast trong XAML **không đi qua** `Application.UnhandledException` — đó là lý do 31 event `gui_crash` đều chỉ ghi `exception_kind: unknown` và không có gì khác, làm crash log vô dụng cho việc tìm bug.
- **fix(broker)**: Gỡ `Tools/ProcessTreeRunner.cs` (228 dòng) — runner thứ hai chỉ được test gọi, không có caller
  production nào; `StreamingProcessRunner` mới là đường thật (drain song song, redaction, Job Object) và đã phủ
  `succeeded`/`failed`/`timed_out`/`cancelled`. Hai record `ProcessRunSpec`/`ProcessRunResult` **vẫn được production
  dùng** (`StreamingProcessRunner`, `TerminalAdapter`, `GitCli`) nên được tách nguyên vẹn sang
  `Tools/ProcessRunContracts.cs` thay vì xoá theo. Test `Process_results_never_promote_nonzero_timeout_or_start_failure`
  (bất biến "không thăng cấp status") được **retarget sang runner thật** thay vì xoá, kèm một sửa trong chính test: bản
  cũ dùng `cmd.exe` gọi một executable không tồn tại rồi khẳng định `ExitCode == null`, nhưng `cmd.exe` fallback nuốt lỗi
  và trả exit 1 của chính nó — nay khẳng định `ExitCode` là mã thoát **thật của tiến trình con** và khác 0, đúng bất biến
  của runner. `ProcessTreeRunnerTests.cs` xoá cùng (2 test trùng hoàn toàn với `StreamingProcessRunnerTests`).
- **fix(broker)**: Probe "workspace sạch" không còn bỏ sót file chưa track — `GitWorkspaceCleanlinessProvider.ProbeClean` chỉ hỏi `git diff --quiet` + `git diff --cached --quiet`, mà **cả hai đều không thấy file untracked**; đo được: một repo có `.env` mới tạo vẫn được báo **sạch**. Vì preset `trusted` dùng đúng câu trả lời này để auto-allow, một workspace đang mang credential mới chưa commit vẫn thoả điều kiện mở khoá. Nay probe dùng `git status --porcelain` và chỉ coi là sạch khi output **rỗng**, nên bắt được cả file untracked lẫn staged (`--porcelain` vẫn chỉ đọc exit code + output rỗng, không parse stream). Kèm test đơn vị `Untracked_file_makes_the_workspace_dirty` và test end-to-end qua `AgentConnection` cho cả nhánh sạch (`trusted_workspace_allow`) lẫn nhánh bẩn (vẫn `ask`).
- **fix(tests)**: `RuBackend.Tests` hết flaky do tranh chấp tiến trình — suite này fail ~40% số lần chạy (2/5 lần đo được), **mỗi lần một test khác nhau** (`AgentApprovalLiveDeliveryTests`, `BrokerToolGatewayConformanceTests`, `AgentApprovalEndpointTests`), và mọi test đều pass khi chạy riêng; lần fail kéo dài 1m45s thay vì 18–21s vì `WaitForStatusAsync` đợi hết deadline 90s. Gốc rễ: `TerminalProcessHeavyCollection` (`DisableParallelization = true`) chỉ được gắn cho đúng **một** class `HeadlessCodingLoopTests`, trong khi các class còn lại cũng dựng Broker host thật trên loopback và spawn tiến trình con nên chạy song song với nhau. Nay bốn class đó nằm cùng collection và chạy tuần tự — **8/8 lần chạy sạch** sau khi sửa (trước đó 2/5 lần đỏ).
- **fix(backend)**: `AgentV1Service.Approvals` dựng `ToolApprovalBinding` bằng cách map cặp `(toolId, op)`, nên sau khi `read` bỏ `op` thì `MapPiOp` trả `null` và endpoint trả **409 `approval_stale` cho mọi approval có tool là `read`** — đúng lý do cả cụm test approval đỏ trong khi mọi suite khác xanh. Nay `MapPiOp` khoá theo tool id cho `read`/`list`/`help`, và `IsTargetFreePiOp` coi `help` là target-free như các tool web; `write` vẫn giữ yêu cầu `op`. Tìm ra bằng cách cho endpoint báo nó rơi vào nhánh 409 nào — cả bốn nhánh dùng chung một response nên rất khó chẩn đoán.
- **fix(broker)**: Preset `trusted` không còn là tính năng chết — `AgentConnection` gọi `new
  PolicySnapshotEvaluator(_session.DirectoryGrants)` mà **không truyền `cleanliness`**, nên tham số nhận mặc định `null`
  và điều kiện `_cleanliness?.IsWorkspaceClean(...) != true` luôn đúng: nhánh `trusted_workspace_allow` **không thể chạy
  trên bất kỳ đường production nào**, dù README/CHANGELOG/docs đều quảng cáo preset này auto-allow terminal
  in-workspace/delete/unknown-exe trên workspace git sạch (hướng fail-safe nên nghiêng về hỏi nhiều hơn, không phải lỗ
  hổng). Nay `BrokerHost` giữ **một** `GitWorkspaceCleanlinessProvider` cho cả host và truyền qua `AgentConnection` xuống
  evaluator, nên cache cleanliness 60s thực sự được dùng chung thay vì dựng lại mỗi lần evaluate.
  `IWorkspaceCleanlinessProvider` trở thành tham số constructor có tên ở cuối, giữ nguyên mọi caller cũ. Test hồi quy
  `V2_trusted_preset_auto_allows_workspace_risk_when_the_repo_is_clean` đã được chứng minh **đỏ khi bỏ fix** (`ask` thay
  vì `allow`) và xanh khi có fix.
- **fix(broker)**: Gỡ hẳn ConPTY session chưa bao giờ được compose — `Tools/Terminal/ConPty/ConPtySession.cs` + `ConPtyNative.cs` (404 dòng) và `ConPtySessionTests.cs` chỉ được test gọi, không có caller production nào; `bash` với `mode=shell` thực tế chạy script qua runtime allowlist `powershell`/`pwsh` bằng `StreamingProcessRunner`. `docs/architecture.md` và `docs/operations/agent-tools.md` từng khẳng định "interactive Windows ConPTY terminal sessions ... provide PTY stream redirection", nay mô tả đúng đường headless hiện có.
- **fix(tests)**: Hai test từng bị coi là "flaky" hoá ra là **bug thật trong test** — (a) `Skill_start_emits_bounded_events_and_one_result` giả định đúng **một** `SkillEvent` rồi tới `SkillResult`, nhưng Broker phát một event cho **mỗi step** (`foreach (var step in run.StepReceipts)`); test chỉ pass vì skill tình cờ chạy một step. Nay đọc tới khi gặp `SkillResult`, khẳng định mọi message trước đó là `SkillEvent` không mang `output`, và `step_count` trong result khớp số step đã phát — mạnh hơn bản cũ chứ không chỉ bớt flaky. (b) `StartToolActivity_returns_null_without_listener` giả định **process-wide** "không có listener nào" trong khi test song song `CreateProvider_builds_without_exporter_by_default` đăng ký listener toàn cục (OpenTelemetry listener registration là global); nay cả hai nằm trong `TelemetryGlobalStateCollection` với `DisableParallelization = true`, theo đúng pattern `GitProcessHeavyCollection` đã có. Broker suite: 6/6 lần chạy sạch, trước đó fail ~25%.
- **fix(build)**: `build.bat` publish XAML đã biên dịch cho `Controls\` — stage 11 chỉ copy `App.xbf`/`MainWindow.xbf` và `Views\*.xbf`, nên một control có markup riêng (compiled vào `Controls\*.xbf`) sẽ **build thành công nhưng thiếu file lúc chạy**. Lỗ hổng này tồn tại từ trước vì mọi control trước đó đều code-only; nó chỉ lộ ra khi `TerminalPanelControl` trở thành control đầu tiên có XAML. Stage mới copy `Controls\*.xbf`, kiểm tra file đích tồn tại sau khi copy và fail build nếu thiếu (cùng mức kiểm tra như stage Views).
- **fix(broker)**: Timeout terminal không còn mâu thuẫn hợp đồng — schema tool advertise `timeout_ms` tới `TerminalLimits.HardMaxTimeoutMs` (1.800.000 ms) và policy chấp nhận kèm approval, nhưng `StreamingProcessRunner` lại throw khi `> 300.000 ms`. Hệ quả: model xin timeout dài, **user đã bấm Approve**, rồi lệnh chết với `ArgumentOutOfRangeException` → `adapter_error` chung chung. Nay runner dùng chính `TerminalLimits.HardMaxTimeoutMs` của Protocol làm nguồn sự thật duy nhất, kèm test bất biến "runner chấp nhận mọi timeout protocol cho là hợp lệ" + test biên trên.
- **fix(persistence)**: Fresh install đi đúng chuỗi migration — nhánh `user_version = 0` trước đây chỉ chạy `SchemaVersionThree + ThreeToFour + FourFinalGate`, thiếu `FiveToSix`, nên DB mới tinh có thể lệch shape so với DB đã migrate. Nay fresh install chạy đủ mọi hằng số migration và có test khẳng định `workspace_mutations` không được tạo.
- **fix(harness)**: Gỡ code chỉ-test-dùng khỏi đường production — xoá `HarnessRunService` (bản sao thứ hai của run creation + auto-trust theo project root, không được DI-register), `HarnessApprovalService` (production tự dựng matcher preview inline; việc strip wildcard thật đã do `PendingApprovalStore.BuildMatcherPreview` ở Broker lo), `ToolCallStateMachine`/`HarnessToolCallState`/`ToolCallTransition` (không có caller production nên không thể thực thi transition nào), `HarnessFeatureOptions` (không ai resolve sau khi xoá service trên) cùng 13 test của chúng; và bỏ bảng chết `workspace_mutations` khỏi schema + validator.
- **fix(backend)**: Host dùng đúng tầng cho persistence — `LoadRunImagesAsync` không còn tự mở `SqliteConnection` và nhúng SQL với magic number `kind = 11` (nay `HarnessPayloadStore.ListPayloadIdsAsync`), và `AgentV1Service.ReadAgentRun` không còn là bản sao thứ hai của mapper (nay dùng `HarnessSqliteMapper.ReadRun` đã public).
- **fix(harness,gui)**: Run kẹt ở `ReconciliationRequired` không còn câm — trước đây khi tool bị cancel/timeout mà
  `side_effects_possible` (hoặc outcome unknown ở call non-read-only), pipeline chuyển run sang `ReconciliationRequired`
  nhưng chỉ phát activity row cho tool, không phát lý do và **không ghi `run.state_changed`**: runtime loop dừng drive
  (chỉ drive state `Running`), `RunOneStepAsync` trả `run_not_runnable`, nên client ngồi im trên status cũ suốt 12 phút
  cho tới khi user bấm Stop, còn status bar chỉ hiện mã thô `reconciliation_required`. Nay pipeline phát thêm
  `HarnessEventKind.RunStateChanged` (`reconciliation_required`) trong cùng commit để state đi ra durable stream, và phát
  waiting status activity kèm detail (`reconciliation_required`) lấy đúng khuôn `inspection_required` đã có; GUI
  `AgentFailurePresentation.Render` dịch mã này thành copy nói rõ run đang bị treo kèm hành động thật sự gửi được (ban
  đầu là Stop, sau khi nối đường Continue thì đổi thành Continue — xem mục Added).
- **fix(agent)**: Hội thoại gửi model nay giữ đúng thứ tự user/assistant/tool — mỗi lần chọn tool được nối tiếp bằng kết quả tool (block user-side, gắn nhãn untrusted) và block mới nhất trở thành prompt của bước kế tiếp, thay vì để kết quả nằm rời trong runtime references còn prompt vẫn là yêu cầu gốc. Đây là nguyên nhân model (kể cả model free chạy tốt trên Kilo CLI) gọi lặp lại tool đã thành công rồi bị `repeated_tool_call` cắt run; nội dung lớn được clamp theo ngân sách prompt 16K còn bản đầy đủ vẫn ở runtime references. Kèm `LoopbackModelConversationTests` (6 test).
- **fix(agent)**: Authorization token một-lần của Broker không còn bị Host replay — `BrokerApprovalState` đổi `TryPeekAuthorizationToken` thành `TryTakeAuthorizationToken` (remove-on-read) nên proposal trùng lặp sau khi token đã được dùng sẽ được đánh giá lại qua session directory grant thay vì nhận `decision_stale` lặp vô hạn rồi bị `repeated_tool_call` cắt run (regression test `RepeatedResumedProposal_ReevaluatesAfterTokenConsumption`).
- **fix(agent)**: Model trả final step rỗng không còn làm run chết với `runtime_drive_failed` khó hiểu — `HandleFinalStepAsync` thay exception nội bộ `model_final_text_missing` bằng đường fail-closed có mã bounded `empty_model_reply` (commit kèm `model.step_completed`/`run.failed` và payload assistant `InternalOnly`); GUI có copy hướng dẫn cho mã mới ("The model returned an empty reply…") kèm test.
- **fix(agent)**: Capabilities block của system prompt nêu rõ giao thức sau phê duyệt — call cần duyệt sẽ pause run và không tự thực thi; sau khi user approve phải gửi lại y hệt call (cùng tool và arguments) để chạy, không retry nguyên trạng call bị từ chối (golden fixture `python-csharp-phase1-baseline.json` được regenerate: prompt SHA + digest `capabilities`).
- **fix(build)**: `start_dev.bat` truyền `-WorkingDirectory "%~dp0."` cho `launch_gui.ps1` — trước đây `"%~dp0"` kết thúc bằng backslash làm quote bị escape, PowerShell nhận chuỗi lẫn ký tự `"` và launcher fail `Illegal characters in path.`; thêm regression test trong `tests/test_build_script.py`.
- **fix(gui)**: Failure card cuối turn không còn bị transcript reload xoá — card được cache khi `agent.summary` tới và re-append sau `ReloadSessionHistoryAsync` qua `TerminalFailureCardPolicy` (chỉ khi run `failed`/`interrupted`, chưa có reply, chưa có card), nên người dùng luôn thấy lý do lỗi thay vì khoảng chat trống.
- **fix(agent)**: Hội thoại ưu tiên block mới nhất cho model — prompt giữ nguyên văn block user-side mới nhất, turns cũ nhường budget theo thứ tự cũ-trước (giữ tối đa 8 turns, tổng không vượt 2× ngân sách prompt), chỉ clamp prompt khi còn 1 turn mà vẫn vượt wire budget; wire 16K/32K giữ nguyên, không thêm rule hay preset. Kèm test `Stale_history_is_trimmed_head_first_while_the_newest_result_stays_whole`.
- **fix(agent)**: Tool selection native chạy được end-to-end — worker chấp nhận fragment streaming của provider (call id chỉ có ở chunk đầu, các chunk sau chỉ mang arguments) thay vì báo oan `protocol_failure`; contract `agent.step.done` dùng đúng tập field hiện tại (`text`, `tool_calls`, `finish_reason`, `prompt_receipt`, `usage`, `reasoning_text`) thay vì giới hạn cứng 4..5 field; và sequence của frame được cấp bên trong send lock kèm preflight serialize, nên một frame bị reject không còn để lại lỗ hổng số khiến Host báo `invalid_sequence` che mất mã lỗi thật. Kèm `Step_done_accepts_text_calls_usage_and_reasoning_together` + test fragment streaming.
- **fix(agent)**: Tool selection hỏng do model không còn giết run — `model_tool_call_invalid` (arguments thiếu/hỏng), `model_tool_call_multiple` (nhiều call trong một step), `model_tool_call_unavailable` (tool không được advertise) và `invalid_selection` (đường text contract) nay là retryable; Host dùng bounded attempt budget sẵn có và **đẩy lỗi lại cho model** bằng note `[harness]` ngắn ở prompt của lần thử kế tiếp ("re-issue exactly one tool call with complete JSON arguments"), đúng hành vi agent tiêu chuẩn thay vì fail-closed. Vi phạm wire/invariant/security vẫn terminal. Kèm test worker (3 mã mới + retryable) và test Host `RunStepAsync_retries_rejected_tool_call_with_feedback_note` + clamp giữ nguyên note trong ngân sách 16K.
- **fix(harness,gui)**: Run kẹt ở `ReconciliationRequired` không còn câm — trước đây khi tool bị cancel/timeout mà
  `side_effects_possible` (hoặc outcome unknown ở call non-read-only), pipeline chuyển run sang `ReconciliationRequired`
  nhưng chỉ phát activity row cho tool, không phát lý do và **không ghi `run.state_changed`**: runtime loop dừng drive
  (chỉ drive state `Running`), `RunOneStepAsync` trả `run_not_runnable`, nên client ngồi im trên status cũ suốt 12 phút
  cho tới khi user bấm Stop, còn status bar chỉ hiện mã thô `reconciliation_required`. Nay pipeline phát thêm
  `HarnessEventKind.RunStateChanged` (`reconciliation_required`) trong cùng commit để state đi ra durable stream, và phát
  waiting status activity kèm detail (`reconciliation_required`) lấy đúng khuôn `inspection_required` đã có; GUI
  `AgentFailurePresentation.Render` dịch mã này thành copy nói rõ run đang bị treo kèm hành động thật sự gửi được (ban
  đầu là Stop, sau khi nối đường Continue thì đổi thành Continue — xem mục Added).
- **fix(worker)**: `LoopbackModelStepRunner` tự retry bounded (tối đa 3 attempts, backoff 2s/5s) khi Worker báo lỗi retryable như `provider_rate_limited` — mỗi attempt dùng socket và provider bootstrap đơn dùng mới, deltas vẫn buffer tới Done nên không trùng output; giữ lại flag `Retryable` trong `WorkerProtocolException` thay vì đánh rơi ở biên Host.
- **fix(gui)**: Thêm nút Retry gửi lại tin nhắn gần nhất khi run failed, kèm automation name trong contract test.
- **fix(worker)**: Raw `<tool_call>` markup không còn lọt ra chat khi model mở đầu bằng prose — `DeltaHoldback` giữ candidate wrapper ngay lúc stream kể cả sau khi đã chốt prose-mode, parser cuối tách trailing wrapper (hợp lệ thì chạy tool và giữ prose, không hợp lệ thì strip, chỉ còn wrapper thì lỗi `invalid_selection`); thêm `ModelToolSelectionParser.TrySplitTrailingBlock` dùng chung cho cả hai đường.
- **fix(agent)**: Đồng bộ system prompt với hệ thống mới nhất — CoreContract bỏ tham chiếu memory đã xoá, voice chỉ còn Vietnamese; ExecutionContract thêm cấm fallback provider/model/tool và quy tắc sau tool lỗi; guidance của write/bash khớp toolset hiện tại; xoá plumbing memory khỏi prompt context và worker v2 wire.
- **fix(gui)**: Sửa hàng loạt lỗi accessibility và theme đã kiểm chứng bằng đọc code trực tiếp — `ErrorColorConverter` dùng `RuDangerBrush`/`RuInkBrush` theo theme thay vì hardcode `OrangeRed`/`White` (light theme chữ trắng nền sáng gần như mù); nút xem ảnh đính kèm trong chat chuyển từ `Border` + `Tapped` sang `HyperlinkButton` + `Click` để dùng được bằng bàn phím; ô chat chính, 3 ô lọc diagnostics, ô tìm kiếm model và ảnh đính kèm có `AutomationProperties.Name`; 7 hàng API key/endpoint trong Settings gắn label qua `LabeledBy`; nút delete session không còn focus được khi đang ẩn (`IsTabStop` theo `Opacity`); sidebar resize thêm phím tắt `Ctrl+Left/Right`; animation trang trí (WelcomeOverlay, BackgroundPaths, MeteorShower) tôn trọng `UISettings.AnimationsEnabled`; placeholder/text `...` chuyển sang `…` (13 chỗ).
- **fix(gui)**: Gộp logic trùng lặp đã kiểm chứng — switch backend-model 7 nhánh về `ProviderModelSelection.GetSelectedModel` (kèm test mới `ProviderModelMappingTests`); `EnsureAgentSessionAsync`/`RecoverAgentSessionAsync` chung lõi `CreateValidatedAgentSessionAsync`; `MainWindow` dùng chung một `ProviderCatalogService` cho cả hai controller; decode preview ảnh chuyển sang `LoadPreviewImageAsync` không block UI thread.
- **fix(gui)**: Xoá panel chết `StatusServiceDetails` (luôn `Collapsed` nhưng code vẫn cập nhật con mỗi lần check health) cùng toàn bộ code cập nhật và `UpdateShellStatusTooltip` tính xong rồi vứt; trạng thái worker giờ hiện `WorkerError` thật trong `StatusText`.
- **fix(gui,backend)**: `CheckHealthDetailedAsync` giữ `WorkerError` từ body khi `/status` trả lỗi thay vì nuốt thành null; sửa 2 comment còn nhắc `HarnessToolGateway` đã xoá; `public-route-contract.json` điền `winui_callers` cho 5 route workspace (gọi qua `ApiService.*`).
- **fix(host)**: SSE live tail không còn chặn vô hạn chờ transient frame — vòng lặp stream giờ có bounded wait theo `pollInterval` (100 ms) rồi flush lại durable store, nên `approval.requested` (được commit ngay sau activity frame cuối cùng khi run vào `waiting_approval`) tới được client. Trước đây event này nằm kẹt trong store vô thời hạn vì run đang chờ không publish thêm transient frame nào, khiến GUI không bao giờ thấy yêu cầu phê duyệt và không hiện panel Approve/Deny dù agent đã dừng chờ.
- **fix(maintenance)**: `classify_path` không còn phân loại thư mục `bin`/`obj` chứa nội dung được git track là REBUILDABLE — `bin/ru.cmd` (script được track) trước đây bị coi là output build và có thể bị xoá nhầm khi dọn dẹp; nay đường dẫn chứa nội dung tracked trả về PROTECTED với lý do `contains_tracked_paths`.
- **fix(cli)**: TUI `/backend` và `/model` giờ đánh dấu `· no key` cho provider cloud không còn credential (đọc từ `has_*_key` của `/settings`), để người dùng biết trước vì sao lần chạy kế tiếp sẽ fail closed; provider local (`ollama`, `lmstudio`) và provider không có field key không bị đánh dấu.
- **fix(host)**: Provider cloud đã đăng xuất không còn hiện trong model picker — catalog của `opencode`/`kilo`/`openai`/`anthropic` giờ fail closed với `catalog_unauthorized` và catalog rỗng khi không có credential, thay vì vẫn fetch catalog công khai của OpenCode Zen nên model vẫn hiện dù đã đăng xuất; nhờ đó group tương ứng bị ẩn khỏi Chat picker. Endpoint keyless `custom` và các provider local không có credential (`ollama`, `lmstudio`) vẫn phục vụ catalog như cũ.
- **fix(harness)**: Sửa lỗi build có sẵn trên `dev` của `gui-winui3.Harness` — `UiAutomationScenario` chỉ implements `IAsyncDisposable` nhưng `Program.cs` dùng `using` (CS8418), khiến bước build Harness project trong CI thất bại; đổi sang `await using`.
- **fix(broker)**: Bịt lỗ hổng auto-allow của terminal git — `git -C <path>` giờ luôn hỏi phê duyệt (trước đây lệnh đọc/ghi repo ngoài workspace vẫn được auto-allow vì working directory nằm trong workspace nên không kích hoạt `external_directory_required`); `git -c key=value` chỉ giữ auto-allow với các key trơ (`user.name`, `user.email`, `core.quotepath`, `core.autocrlf`, `core.safecrlf`, `core.ignorecase`, `core.filemode`, `core.abbrev`), mọi key có thể chọn chương trình (`diff.external`, `core.fsmonitor`, `core.hooksPath`, `include.path`, `alias.*`) fail-closed sang ask; và `git config --global`/`--system`/`--file`/`--edit` chuyển sang ExternalMutation thay vì GitMutation auto-allow.
- **fix(broker,host)**: Web tools pin địa chỉ đã kiểm tra — `ConnectCallback` tự resolve và chỉ kết nối tới IP public đã vượt `WebPolicy`, chặn DNS rebinding giữa bước validate và connect ở cả Broker (`ToolExecutionService`) lẫn Host (`AgentWebToolExecutor`).
- **fix(broker)**: Sửa `CanonicalPathResolver.WalkAndResolveLinks` dùng `Array.IndexOf` thay vì chỉ số vòng lặp, khiến path có segment trùng tên đi qua symlink/junction bị phân loại sai.
- **fix(host)**: `RequestSizeMiddleware` chỉ đo body khi thiếu `Content-Length` (chunked), không còn đọc và buffer toàn bộ body của mọi request POST/PUT/PATCH.
- **fix(client)**: Health probe của `PublicHostStarter` dùng chung một `HttpClient` thay vì tạo mới mỗi lần poll trong lúc chờ host khởi động.
- **fix(broker)**: Phê duyệt `AllowOnce` giờ kiểm tra `SnapshotVersion` ở cả approve-leg — nếu policy snapshot đổi giữa lúc yêu cầu và lúc quyết định, phê duyệt cũ bị từ chối với `approval_stale` thay vì chỉ dựa vào execute-leg consume.
- **fix(cli)**: Khắc phục lỗi nhân bản message khi resize terminal và xóa bỏ tình trạng dính chùm giữa Agent prose, tools và footer — Thêm mã thoát `\u001b[3J` (xóa sạch scrollback buffer) vào `RedrawScreenForResize`, lệnh `/clear` và khi khởi tạo màn hình trong `AgentCommands`, ngăn chặn ConPTY/Windows Terminal kéo lại dòng prompt cũ từ scrollback khi phóng to cửa sổ; lọc bỏ các sự kiện nội bộ `tool.proposed` và `continue.requested` trong `TuiTranscript.ApplyDurable` không còn in notice rác `[6] tool.proposed: 1`; đồng thời chèn khoảng thở 1 dòng trống (`_surface.Line()`) hợp lý giữa danh sách tools và câu trả lời của AI (`AppendAssistant`), cũng như giữa câu trả lời của AI và dòng trạng thái/footer kết thúc turn (`EndTurn`/`ApplyDurable`), giúp bố cục trực quan, thông thoáng và tách bạch rõ ràng.
- **fix(cli)**: Khắc phục lỗi mất thanh nhập prompt và hiển thị sai vị trí khi gửi tin nhắn chat — Sửa lỗi `ApplyFooterLayout` truyền sai đơn vị cột thô (`columns`) thay vì cột khả dụng (`width`) vào `sticky.Enter`/`sticky.Reapply` khiến `LayoutIsStale` liên tục đánh giá layout bị cũ và bỏ qua toàn bộ việc vẽ sticky footer (làm thanh composer và status bar biến mất); sửa `LeaveBox` dọn sạch box ở đáy màn hình mà không in echo đè tại hàng đáy; đồng thời đưa việc in submit echo (`❯ text`) vào thẳng transcript thông qua `sessionRenderer.Surface` và khôi phục vị trí con trỏ bằng `RestoreTranscriptCursor` trước khi bắt đầu turn (`BeginTurn`), giúp câu chat của người dùng luôn hiển thị đúng thứ tự trước header `◆ HH:mm` và thanh nhập prompt sticky ở đáy luôn được hiển thị liên tục, ổn định.
- **fix(cli)**: Tự động đưa khung nhập trở lại sát đáy terminal khi đóng dropdown — Bổ sung cơ chế phát hiện cuộn màn hình `DidDropdownScroll` và trạng thái `scrolledForDropdown`; khi dropdown đóng lại (qua phím `Esc`, `Tab`, `RightArrow`, `Backspace` hoặc chọn xong lệnh), hàm `RefreshAsync` tự động khôi phục vị trí khung nhập về đáy màn hình thông qua `ApplyPendingResizeAsync`, xóa bỏ hoàn toàn khoảng trống bị bỏ lại dưới thanh nhập prompt mà không cần người dùng phải resize thủ công.
- **fix(cli)**: Khắc phục lỗi mở dropdown menu làm lặp lại khung composer UI — Sửa lại `ClearDropdown` tính đúng bước nhảy `\x1b[{count + 1}A` đưa con trỏ phần cứng trở về đúng dòng Mid (thay vì cố định `\x1b[2A` khiến con trỏ bị lệch xuống dưới và nhân bản khung box sau mỗi phím); đưa dòng `hintsText` khôi phục đúng vị trí ngay dưới đáy khung nhập; đồng thời tối ưu `RenderBelow` không in ký tự xuống dòng thừa (`\n`) ở hàng cuối cùng của dropdown tránh kích hoạt cuộn màn hình terminal ngoài ý muốn.
- **fix(cli)**: Tự động kéo giãn / co lại thanh card message của người dùng khi phóng to (fullscreen) hoặc thay đổi kích thước terminal — Bổ sung hàm `InteractiveLineReader.ResizeEchoLine` và áp dụng vào `RedrawScreenForResize` trong `AgentCommands`; khi cửa sổ terminal phóng to toàn màn hình hoặc co nhỏ lại, các dòng message card người dùng đã in trước đó được tự động phân tích và tái tạo theo đúng độ rộng mới (`newWidth`), giúp thanh card luôn trải dài trọn vẹn khớp 100% với khung nhập ở đáy mà không bị kẹt ở độ rộng cũ.
- **fix(cli)**: Khắc phục triệt để lỗi lặp lại UI khi resize terminal — Loại bỏ ký tự xuống dòng thừa (`\n`) ở cuối `BuildBoxOpen` tránh làm tràn dòng cuối gây cuộn màn hình terminal; điều chỉnh `boxTop` trong `RedrawScreenForResize` tính đúng chiều cao 4 dòng của composer kèm phím tắt; bỏ đệm dòng thừa khi đang ở sticky footer; đồng thời sửa `ApplyFooterLayout` truyền đúng số cột thực tế của terminal vào `TuiStickyRegion` giúp sticky footer không bị nhận diện nhầm là layout stale.
- **fix(cli)**: Khắc phục toàn diện các lỗi nghiêm trọng trong module TUI: (1) Tránh lặp vô tận trong
  `TuiText.Wrap`/`TakeWidth` khi độ rộng hẹp gặp ký tự rộng (CJK/Emoji); (2) Bảo đảm an toàn UTF-16 surrogate pairs và
  ANSI sequences trong `TuiText.Tail` và `InteractiveLineReader` (Backspace/Delete/mũi tên không chia cắt surrogate pair
  gây crash `ArgumentException`); (3) Sửa off-by-one trong `TuiStickyRegion.ComposeClearDown` bắt đầu xóa từ
  `firstFooterRow` bảo toàn dòng transcript cuối, định vị con trỏ ngay sau DECSTBM tránh reset giật về (1, 1); (4) Tính
  đúng geometry trong `TuiPanel.ComposeRow` trừ 2 khoảng trắng thụt đầu dòng không làm mất 2 ký tự cột detail; (5)
  `ChoiceList` bỏ qua các mục `Enabled = false` trong điều hướng và chọn bằng phím số; (6) `TuiStatusLine` định dạng
  InvariantCulture cho elapsed time và thêm suffix "M" cho tokens >= 1,000,000; (7) Khắc phục race condition trong
  `TuiEventRenderer.StopLiveRow` và bảo đảm dọn dẹp terminal (`sticky.Exit()`, reset scrolling region `\u001b[r`) trong
  `finally` của vòng lặp chat.
- **test(cli)**: Thêm bộ regression tests `TuiBugFixRegressionTests` bao phủ infinite loop trong `Wrap`, xóa surrogate pair trong typeahead, navigation/selection của `ChoiceList`, geometry của `TuiPanel`, format tokens và elapsed của `TuiStatusLine`.
- **fix(cli)**: TUI không còn gãy giao diện khi phóng to/thu nhỏ cửa sổ terminal liên tục. Năm nguyên nhân được xử lý:
  (1) `TuiViewport` không bao giờ trả kích thước lớn hơn terminal thật — trước đây khi không đọc được console nó trả
  fallback 80×30, nên lúc cửa sổ đang bị kéo, mọi dòng ghi ra đều dài hơn màn hình và bị wrap, làm lệch toàn bộ các lệnh
  di chuyển con trỏ tuyệt đối phía sau; (2) `TuiResizeWatcher` debounce 180 ms — chỉ dựng lại layout khi kích thước đã ổn
  định, bỏ qua mọi giá trị trung gian trong lúc kéo (và giá trị ≤ 0); (3) khi layout đã cũ (chiều cao thật khác chiều cao
  đã dựng) thì `TuiStickyRegion` **không vẽ gì** — nếu không, cửa sổ vừa phóng to sẽ khiến footer cũ bị vẽ vào giữa màn
  hình; (4) lúc resize ổn định, CLI **dựng lại cả màn hình** (reset scrolling region → clear → header mới → in lại phần
  đuôi transcript từ lịch sử dòng có giới hạn → dựng lại footer) thay vì vá từng mảnh, vì terminal đã reflow các dòng mà
  UI định vị tuyệt đối; (5) `TuiSurface.WriteBlock`/`RepaintSingleLine` kẹp mọi dòng vào bề rộng terminal hiện tại. Thêm
  `TuiDebug` (bật bằng `RU_TUI_DEBUG=<đường dẫn>`) để ghi lại kích thước/layout khi cần chẩn đoán trên máy thật.
- **test(cli)**: Thêm test cho `TuiResizeWatcher` (bão resize không báo, kích thước ổn định báo đúng một lần, quay lại kích thước cũ vẫn báo, giá trị rác bị bỏ), `TuiViewport.UsableWidth` (không bao giờ vượt số cột thật, kể cả terminal 1–3 cột), `TuiStickyRegion` (`Reapply`/`Exit`/`ComposeClearDown`/`LayoutIsStale`), `TuiSurface.SnapshotTail` (giới hạn 2000 dòng, cắt theo width, không ghi lại repaint tạm thời) và `TuiDebug` khi tắt.
- **fix(backend)**: Run `WaitingApproval` quá hạn approval 30 phút giờ bị fail với `approval_expired` thay vì nằm parked giữ workspace lock vĩnh viễn (mọi lần tạo run sau đó đều `409 workspace_busy`, kể cả tin nhắn đầu tiên của TUI). Luật hết hạn dùng chung `ApprovalState.DefaultLifetime`/`ApprovalState.IsExpired` với endpoint approval; startup recovery xử lý như trust-expiry, và `AgentRuntimeLoopService` gỡ luôn khi host đang chạy nên không cần restart backend. Tool call bị gate chưa dispatch nên fail không rollback side effect nào.
- **fix(protocol)**: `409 workspace_busy`/`session_busy` trả kèm `blocking_run_id` + `blocking_run_status` (optional, chỉ ghi khi có) để client chỉ đúng run đang giữ workspace/session; `AgentApiException` bên `RuAgent.Client` mang thêm 2 field này và dùng `message` đã bóc envelope thay vì raw JSON body.
- **fix(cli)**: TUI chat không còn in `run_error: {"error_code":...}` thô — báo `workspace_busy` kèm run đang chặn (id + status) và lệnh khắc phục cụ thể (`ru agent attach <run-id>` / `ru agent cancel <run-id>`).
- **fix(harness)**: `AgentActivityProjector` map tool `grep`/`glob` độc lập (`grep`→Search, `glob`→Explore, symbol lấy từ `query`) thay cho các op `read glob/search` đã bị loại bỏ; trước đó tool mới rơi vào `Status` và bị xoá sạch metadata.
- **fix(cli)**: Sửa `TuiEventRenderer` dùng đúng tên event thật `model.step_started` (thay cho `model.turn_started` chết) và `tool.execution_completed` (thay cho `tool.executed` chết) — trước đây tool card + gutter diff không bao giờ render; bỏ `model.step_started` khỏi noise filter để turn header hiển thị.
- **fix(protocol)**: Khôi phục `query`/`max_results` trong schema `read` để `op=help` (bundled docs) qua được `ToolSchemaValidator` với `additionalProperties:false` sau khi tách `grep`/`glob`.
- **fix(docs)**: Đồng bộ `agent-tools.md` với schema thật (`glob` pattern/path/max_results 1–64; `grep` query/file_glob/case_sensitive/is_regex/max_results 1–64; `read` op `list|read|help`).
- **fix(build)**: Sửa stage 11 `build.bat` nuốt exit code khi thiếu `App.xbf`/`MainWindow.xbf` — `exit /b 1` nằm sau `if errorlevel` trong cùng block `for` bị `cmd.exe` bỏ qua (probe: mọi block chứa `if errorlevel` đều trả về 0 dù đã `exit /b 1`). Chuyển pre-check `if not exist` ra ngoài `for`, trong `for` chỉ set flag `RU_XBF_FAIL` và fail một lần sau vòng lặp; siết lại `test_missing_compiled_xaml_stops_release` assert `returncode != 0`.
- **fix(backend)**: Cô lập startup recovery theo từng run và từng stage trong `RuBackend` — một run unreadable không còn abort recovery của các run còn lại, scan lỗi không còn skip workspace reconciliation/root rehydration (tránh stale `Running` giữ workspace lock `workspace_busy`).
- **fix(backend)**: Đóng SSE live-tail gracefully (flush + complete response) khi mid-stream failure để client thấy clean close và resume qua `after_sequence` thay vì TCP RST.
- **fix(cli)**: Tự động resume event stream qua `after_sequence` với bounded retries khi SSE transport gãy giữa chừng; stream end sạch chỉ kết thúc turn khi run đã terminal.
- **fix(cli)**: Scan `<tool_call>` inline trong delta stream (model hay dán marker cuối câu chat nên whole-line matcher bỏ sót); chỉ hold-back trailing partial marker (<=11 chars) cho chunk sau.
- **fix(cli)**: `LeaveBox` in một dòng trống sau echo bar; payload tool-call stream dimmed có gutter, nuốt marker, flush remainder mỗi durable envelope và cuối turn nên không lọt thành chat.
- **fix(cli)**: Mở completion dropdown bên dưới composer box; echo bar phẳng (revert viền bo tròn); spinner chạy từ `BeginTurn` ngay sau submit; gọn header card một dòng; ẩn bookkeeping `model.usage_recorded` khỏi transcript; pad bottom chỉ khi gần full screen và collapse submit echo thành một dòng dim.
- **fix(cli)**: Sửa `ResolveProjectRoot` trong `Program.cs` để tự động định vị đúng gốc kho lưu trữ (`pyproject.toml` / `backend-dotnet`) dựa trên `RU_PROJECT_ROOT`, thư mục hiện tại hoặc `AppContext.BaseDirectory`, tránh lấy nhầm `WorkspacePath` làm gốc dự án khi người dùng chạy `ru` từ thư mục làm việc ngoài repo (như `C:\Users\USER`).
- **fix(client)**: Bổ sung cơ chế tự động suy diễn `actualProjectRoot` từ đường dẫn file thực thi `RuBackend.exe` trong `PublicHostStarter.cs` nhằm đảm bảo các tiến trình con `Worker` và `Broker` luôn được định vị chính xác kể cả khi người gọi truyền đường dẫn làm việc tùy ý.
- **fix(cli)**: Tăng timeout khởi động `PublicHostStarter` từ 15s lên 35s trong `Program.cs` và polling deadline lên 30s để tránh lỗi hủy tác vụ (`public_host_start_failed: A task was canceled`) khi cold start 3 tiến trình nền.
- **fix(worker)**: Khôi phục bind URL lắng nghe trên cả `port` và `devicePort` trong `RuAgent.Runtime.Worker/Program.cs` khi hai cổng khác nhau để đảm bảo tương thích ngược cho `LoopbackWorkerClient` (device v1).
- **fix(hosting)**: Cập nhật `TcpReadinessProbe.WaitUntilReadyAsync` để xử lý trường hợp `deviceWorkerPort == agentWorkerPort` và đảm bảo kết nối thăm dò không bị timeout.
- **fix(broker)**: Đồng bộ mã lỗi `ToolError` trong `AgentConnection.Tools.cs` trả về đúng loại thông điệp `ToolExecuteResult`, ngăn ngừa mất mát ngữ cảnh lỗi của Agent.
- **fix(broker)**: Sửa token mismatch giữa `bash` và legacy `terminal.run` / `terminal.shell` trong `TerminalAdapter.cs` và `ToolExecutionService.Execution.cs`.
- **fix(harness)**: Cập nhật mock runners và test helpers trong `Phase1RemediationTests`, `AgentApprovalEndpointTests`, và `HeadlessCodingLoopTests` sang mô hình 6 công cụ Pi-style (`read`, `write`, `edit`, `bash`, `web_search`, `web_fetch`).
- **fix(harness)**: Cập nhật baseline test contract hash SHA-256 trong `tests/fixtures/python-csharp-phase1-baseline.json`.
- **fix(docs)**: Chuẩn hóa bảng trạng thái xác minh trong `docs/operations/verification.md`, xóa các kế hoạch superpowers đã hoàn thành và dọn dẹp import / type hints trong test harness Python.
- **fix(broker)**: `PolicyContextFactory` map tool id → `op` thiếu `todo_write` nên nó rơi vào `default` và ném `malformed_call: unknown tool id`. `OperationClassFor` đã có `todo_write` nhưng switch này thì chưa — hai bảng phải khớp và chỉ một bảng được cập nhật. Cũng thêm nó vào `IsTargetFreeOp` vì tool này không có `path`. Lỗi này chỉ lộ ra khi chạy end-to-end qua Host → Broker.
- **fix(gui)**: Bảng mã lỗi của connection test được lấy từ **nguồn thật** thay vì đoán. Lần chạy thật đầu tiên cho ra `catalog_unauthorized` — mã em chưa biết, nên app in thẳng mã thô cho người dùng. Em đọc `ProviderCatalogService` và lấy đủ 9 mã: `catalog_unauthorized` (401/403), `catalog_rate_limited` (429), `catalog_http_error`, `catalog_timeout`, `catalog_too_large`, `catalog_malformed`, `catalog_unavailable`, `catalog_configuration_error`, `provider_not_active`. Kèm test khẳng định **không mã nào trong 9 mã đó rơi về nhánh in mã thô**, và test khẳng định key sai phải cho lời khuyên khác với mạng hỏng — hai ca này có cách sửa khác nhau nên gộp chúng lại là vô hiệu hoá chính thứ nút này tồn tại để làm.
- **fix(cli)**: TUI hết in mã lỗi provider thô. `Remedy` cover thêm 19 mã (`catalog_*`, `provider_not_active`, `provider_configuration_changed`, `forbidden`, `server_error`, `http_error`, `transport_error`, `malformed_payload`, `response_too_large`, `vision_unsupported`, `empty_model_reply`) — riêng `catalog_unauthorized` chỉ thẳng GUI Settings → Models để nhập lại key sau migration models.dev. Lệnh one-shot in `code: message` (bóc field message, tối đa 200 ký tự một dòng) thay vì dump JSON envelope. Card `/model` trên backend `models.dev:*` hiện hint key thay vì im lặng vì TUI chưa nhập key được.
- **feat(cli)**: Nhập API key ngay trong TUI bằng `/key`. Gõ trần `/key` xem trạng thái sign-in (3 legacy + id models.dev đã lưu qua `GET /settings/models-dev-keys`), `/key <provider>` nhập key che màn hình không echo/history (`openai|anthropic|custom|models.dev:<id>`, Esc hủy, rỗng không lưu), `/key remove <provider>` đăng xuất qua `POST /settings/provider/remove`. Key chỉ nằm trong body `POST /settings` tới Windows Credential Manager, không in/log. Non-interactive báo `interactive_required` thay vì hỏi.
- **feat(cli)**: Landing TUI mới: sóng biển 4 lớp màu đậm dần thay banner chữ khối, tên gọn `✦ R u A g e n t` giãn chữ, một pill engine `◉ backend/model ▾ / ⎇ preset` + workspace + hint. Mọi dòng vừa viewport, test khoá lại.
- **feat(cli)**: Khung nhập TUI căn giữa tối đa 100 cột kiểu opencode, kèm placeholder `Ask anything, / for commands, /key for sign-in…` khi ô trống. Toán cursor/dropdown/repaint bù margin nên gõ/sửa/xóa không lệch.
- **feat(cli)**: Khung nhập thành box nổi có nền (dùng `SurfaceBgCode` sẵn có, border-to-border không hở), không màu thì trả nguyên hàng cũ.
- **feat(cli)**: Chữ khung nhập màu trắng nổi (`Bright`: truecolor 255/255/255, 256-màu 231, 16-màu 97), placeholder về xám `Meta` cho dễ đọc.
- **feat(cli)**: Landing căn giữa dọc (chừa chỗ composer bên dưới), tên gọn `✦ R u A g e n t`, pill highlight tên engine + preset trắng, mỗi lượt assistant mở bằng header `◆ Ru · HH:mm`.
- **feat(cli)**: Hai hình braille trang trí hai bên landing (hiện khi terminal đủ rộng, ẩn khi hẹp).
- **feat(cli)**: Nền sao tĩnh trên landing: 5 hàng glyph thưa, dim, vị trí cố định nên resize/mở lại không nháy. Sao dồn trên/dưới, giữa thưa.
- **feat(cli)**: Nhãn top khung nhập (`workspace · preset`) màu xanh brand thay vì xám.
### Added


- **feat(harness,gui)**: **Lời dẫn của model thành một hàng trong feed.** Nửa trước (worker giữ narration trong step) đã commit ở `5bd65b82`; nay câu nói đó đi tới người đọc: kind `Narration` mới ở cả hai enum (Core + Protocol), `AgentActivityProjector.ProjectNarration` dựng hàng với **câu nói làm nội dung** (`Detail`), và `HandleToolStepAsync` phát nó **trước** hàng tool — model nói trước rồi mới gọi, và thứ tự đó được test khoá bằng `Assert.Collection`.
  Phía đọc: `DisplayText` của kind Narration trả về đúng câu nói (không có động từ mô tả hành động, không pill, không toggle), và `ShowPlainDetail` loại Narration để **câu không bị in hai lần**.
  Hai cái bẫy đã tốn một vòng build/test, ghi lại: (1) activity id phải là **token an toàn** — validator của wire từ chối `:`, nên id là `<id step>_narration` chứ không phải `<id step>:narration`; (2) `AgentActivityLivePublisher.MapKind` **ném `ArgumentOutOfRangeException`** với kind chưa map, nên một kind mới **không bao giờ là "inert"** — thiếu dòng map là mỗi bước có lời dẫn ném lỗi lúc publish.
  Vẫn **chưa** làm: lời dẫn thành *message* trong session log — cần pha lịch sử thứ ba ở run state machine (lý do kỹ thuật đầy đủ nằm ở entry `feat(harness)` ngay dưới), và đó là thay đổi run-driver nên để riêng.
- **feat(harness)**: **Lời dẫn của model bên cạnh tool call không còn bị vứt đi.** Ở nhánh provider-native, `WorkerV2StepService` parse ra call rồi trả `VisibleText = null`, kèm comment rằng contract cấm text cạnh một tool selection — nên đúng thứ người dùng thấy ở các agent khác ("để tôi kiểm tra X…") bị bỏ **ngay tại ranh giới bước**, và trong app chỉ còn câu trả lời cuối. Nay lời dẫn ở lại trong step: nó được serialize vào `AssistantStep` payload (audience `AuthenticatedClient | ModelContext`), nghĩa là **model ở các lượt sau thấy chính nó đã nói gì**, và client nhận được payload đó. Nhánh prompt-based vốn đã giữ prose; nhánh bare-JSON vẫn `null` vì đó là JSON chứ không phải lời nói. Kèm **hàng rào**: text là markup tool (bắt đầu bằng `{`/`[` sau normalize) thì **không** được giữ — raw call markup không được lọt vào chat bằng bất kỳ đường nào, và có test riêng cho đúng ca đó.
  **Chưa xong, và đây là lý do kỹ thuật cụ thể:** lời dẫn chưa thành **message** giữa lượt. `AgentRunStepHandlers` commit bước có tool với `ConversationOutboxIntent` **rỗng** (chỉ bước final mới có intent), mà `HistoryWaitKind` — thứ quyết định khi nào message vào history — **là một pha của run state machine** (`BeginUserHistory`/`BeginFinalHistory`/`Acknowledge…` trong `AgentRunStateMachine`), không phải nhãn hàng đợi. Nên message hoá nó cần **pha lịch sử thứ ba** (Running → WaitingHistory(narration) → Running) kèm transitions, lifecycle switch và bảng test của state machine — làm riêng ở lượt sau.
- **fix(backend)**: **Test đếm route trong C# bị bỏ sót khi contract 38 → 40.** `AgentV1EndpointTests.Route_manifest_contains_agent_routes` vẫn khẳng định 38 trong khi contract đã 40 — lọt vì mọi lần chạy backend của đợt interchange đều **có `--filter`**, nên test này chưa từng chạy. Nay 40, và bằng chứng từ đây là chạy **toàn bộ** 733 test backend chứ không filter.
- **feat(gui)**: **Đọc output của lệnh terminal ngay trong luồng chat.** Mỗi hàng terminal giờ có panel riêng, mặc cùng bộ quần áo với panel code (mono, viền hairline, bo góc 8, `MaxHeight` 220 với scroll riêng, chọn chữ được), **gập mặc định** và mở bằng chính header của hàng — hàng terminal vì thế cũng thành toggle như hàng write/edit, dùng chung một trạng thái gập với diff (`ShowRowDetailToggle` quyết định toggle có mặt, `ShowTerminalOutput` quyết định panel có mở). Khi mở, dòng đầu là **`$ <lệnh>`** rồi mới tới output, để panel tự đứng một mình — header có thể đã cuộn khỏi màn hình, và prompt để là `$` trần chứ không giả PowerShell prompt vì Ru không biết shell đích. Độ lớn dùng lại đúng ngưỡng của `TerminalOutputBlock` (32KB) nên một lệnh runaway không thể phình hàng vô hạn.
  Nguồn dữ liệu là **stream có sẵn**, không thêm field nào vào protocol: `ApplyAgentToolOutput` — chỗ vẫn đẩy chữ vào panel terminal — đẩy **cùng chunk đó** vào hàng terminal đang chạy, nên hai chỗ không thể lệch nhau. Hàng nhận output là hàng còn ở trạng thái `Started` (giữ trong `_runningTerminalItem`, nhả khi hàng settle, xoá khi đổi session cùng panel), cố ý **không** khớp theo tool-call id: làm vậy feed phải biết panel terminal đặt tên block thế nào, mà đó là việc của panel.
  **Giới hạn đã biết**: output chưa được ghi vào activity payload, nên **tắt session rồi mở lại thì panel rỗng**. Đường đi đã xác định (gom chunk ở harness theo `executionId` → cắt theo ngưỡng và ghi rõ số dòng bị bỏ → thêm field optional `output` vào `AgentActivityWire` → GUI seed từ payload, có frame thì *thay* chứ không cộng thêm để không nhân đôi chữ), nhưng chưa làm.
- **feat(gui)**: **Feed chat thoáng hơn, panel code mặc định gập.** Bốn con số: lượt assistant cách nhau 28px thay vì 20, lượt người gửi 16 thay vì 10, khoảng giữa các khối trong một lượt 16 thay vì 12, mỗi dòng activity 8 thay vì 6. Cộng một thay đổi cấu trúc: **feed tool được gom bằng hairline dọc lề trái + thụt 12px**, vì trước đó các dòng tool nằm cùng cấp thị giác với lời agent nói nên câu trả lời dễ bị đọc như một dòng tool nữa. Và **panel diff mặc định gập**: trước đây nó tự mở trên frame `Started` (frame duy nhất mang diff) rồi tự gập khi lượt xong, nghĩa là mỗi lượt ghi file đều bung một khối code dài rồi tự đóng lại đúng lúc người đọc đang không nhìn nó — nay mặc định gập và chỉ mở khi bấm header. Cờ `_editPreviewFoldingTakenOver` ("frame sau không được lấy lại quyết định của người đọc") bị xoá theo: nó chỉ tồn tại để chống chính cái auto-toggle vừa bỏ.
- **feat(gui,harness)**: **Hàng terminal nói nó chạy lệnh gì: `Running <lệnh>` → `Ran <lệnh>`.** Hai hàng `Completed Terminal task` liền nhau không phân biệt được gì, vì chúng chỉ nói *loại tool* chứ không nói *lệnh nào*. Lỗi nằm ở cả hai đầu: backend (`AgentActivityProjector`) chỉ giữ lệnh khi `Waiting`/`Started` — lệnh **biến mất đúng lúc nó chạy xong** — nên nay lệnh đi cùng hàng suốt đời nó (vẫn cùng một hàm trích xuất và cùng mức làm sạch: mở rộng *khi nào hiện*, không mở rộng *cái gì lộ ra*); GUI đọc lệnh từ `Detail` thay vì dùng `ToolDisplay`, lấy dòng đầu và cắt ở 120 ký tự vì hàng chỉ cao một dòng. Lệnh không bị lặp lại ở dòng detail muted bên dưới (`ShowPlainDetail` tắt cho hàng terminal). Kèm 3 test GUI + 1 test projector viết lại (`A_settled_terminal_drops_the_command` → `..._keeps_the_command`, vì nó đang khoá đúng cái luật bị đảo).
- **test(interchange,client,cli)**: **Đóng nốt khoảng trống kiểm chứng ở hai đầu GUI/CLI.** Trước đó chỉ tầng host có
  test (route vòng tròn hai chiều) và tầng đường dẫn thuần (layout, đoán tên file); phần client gọi HTTP và phần ghi file
  mới chỉ được build. Nay có ba lớp: `SessionInterchangeApiClientTests` (6 test) chạy client trên `HttpMessageHandler`
  giả — đọc đủ envelope **kể cả `working_directory`/`created_at`** (thiếu chúng thì export Claude Code rơi vào
  `unknown-project`), **lỗi từ chối của host được ném lại kèm nguyên văn câu của host** thay vì bị thay bằng "request
  failed", `status: ok` mà **không có file vẫn là lỗi**, bearer bị từ chối được báo đúng là `unauthorized`, và **bytes
  của file đi nguyên vẹn** trong envelope (client không encode lại lần nữa). `SessionInterchangeCommandTests` (7 test)
  khoá bề mặt lệnh: `--harness` **bắt buộc** khi export (ghi vào store của sai agent là lỗi trông như thành công),
  `--session` chỉ có ở import (opencode giữ mọi session trong một DB), và câu báo lỗi liệt kê cả hai chiều.
  `SessionInterchangeCommandsTests` (2 test) chạy `SessionExportAsync` thật vào một thư mục tạm: file nằm đúng chỗ với
  **đúng bytes**, đường dẫn được in ra, và khi host từ chối thì **không file nào được ghi** kèm lý do ra stderr.
- **feat(interchange,cli)**: **opencode — đọc được, ghi thì cố tình không.** opencode 1.18 đã dời store từ file JSON sang **SQLite** (`~/.local/share/opencode/opencode.db`, bảng `session`/`message`/`part`, JSON nằm trong cột `data`), nên adapter này có hình dạng khác ba cái trước: `OpenCodeSessionFormat` chỉ map JSON (thuần, test được bằng chuỗi literal), còn `OpenCodeDatabase` là **class duy nhất trong project chạm vào storage của app khác** và nó **mở read-only** — một reader lấy write lock có thể chặn chính app đang ghi vào file đó. Đọc giữ đúng thứ tự thật của một lượt (reasoning → tool → text, không kéo chữ lên đầu) và giữ `callID` mà opencode lấy từ model; tên session opencode tự đặt (`New session - <ngày>`) bị thay bằng lượt hỏi đầu tiên. CLI: `ru agent session import <opencode.db> --harness opencode [--session <id>]`; không có `--session` thì lấy session mới nhất **và in ra nó lấy cái nào** thay vì chọn im lặng.
  **Chiều ghi bị từ chối có lý do, và đây là quyết định chứ không phải thiếu sót**: ghi vào DB của opencode nghĩa là insert vào schema kèm bookkeeping, id và migration level của nó, và cách duy nhất để biết mình insert đúng là thử trên một bản cài thật. Ru sẽ không làm điều đó với database project đang sống của người dùng dựa trên phỏng đoán — insert sai không phải là "import lỗi", nó là store hỏng. Muốn mở lại chiều đó thì cần một lần verify cùng người dùng trên một session opencode vứt đi, rồi mới bật. Kèm 5 test trên một DB dựng đúng schema của opencode (không đụng store thật), và 2 bug do test bắt: reader **đảo thứ tự part** trong một lượt, và test seed sai `time_updated` — tức là đang test thứ tự chèn file thay vì thứ tự của opencode.
- **feat(interchange)**: **Antigravity — đọc được, ghi thì không, và nói rõ vì sao.** Adapter thứ ba đọc `~/.gemini/antigravity*/brain/<id>/.system_generated/logs/transcript.jsonl` (step `USER_INPUT`/`PLANNER_RESPONSE`/`GENERIC`/`SYSTEM_MESSAGE`) thành hội thoại Ru, kèm hai chỗ mất mát được ghi thẳng trong doc comment: lượt của người dùng bị Antigravity bọc trong `<USER_REQUEST>…</USER_REQUEST>` nên được **bóc vỏ** (cái vỏ là của app, không phải của người gõ), và tool call trong log **không có id**, nên entry giữ `ToolCallId` null và thứ tự chính là cách ghép call với output. Chiều ghi **bị từ chối có lý do cụ thể**: store chuẩn của Antigravity là payload **protobuf** trong SQLite theo từng conversation, mà schema `.proto` không có trên máy — nên `CanWrite = false` và câu từ chối nói đúng chỗ đó, thay vì viết ra một file trông giống transcript rồi để app kia không mở được.
  Việc này lộ ra một **lỗi ngữ nghĩa em tự gây ra trước đó**: cờ `CanImport` bị dùng ở route import, tức là Ru từ chối *nhận* file từ đúng những đối tác chỉ-đọc — ngược hẳn ý nghĩa. Đã đổi tên thành `CanWrite`/`WriteRefusal` và đặt lại chỗ: **import (file của họ → Ru) không bao giờ cần cờ này**, chỉ **export (Ru → họ)** mới cần, và ở đó nó từ chối kèm lý do. Cũng gộp logic đặt tên session (trước đó mỗi adapter có một bản `TitleFrom` riêng, sắp thành ba bản) vào `TranscriptText.TitleFrom`. Kèm 4 test adapter + 1 test endpoint + 1 ca test tên file cho `transcript.jsonl` (tên duy nhất Antigravity đặt cho log của nó, nên GUI cũng import được).
- **feat(gui)**: **Import session từ agent khác, cũng trong menu chuột phải.** Mục **"Import session from another agent…"** mở hộp chọn file `.jsonl`, đọc file rồi tạo một session Ru mới; xong thì load lại danh sách và nói rõ **bao nhiêu message vào được, bao nhiêu entry ở lại** (Ru giữ *lượt*, tool traffic của agent khác không có chỗ nằm — im lặng chỗ này là giấu việc mất dữ liệu). **File tự khai format**: tên file nói agent nào viết, và khi tên không nói gì thì app **hỏi** kèm mô tả hai kiểu tên nó nhận ra, thay vì đoán một format rồi bị chính format đó từ chối — kiểu thất bại trông như lỗi của file. Luật đoán tên được **đưa vào thư viện chung** (`SessionFileLayout.HarnessFromFileName`, 5 test) và CLI dùng lại đúng luật đó thay vì bản sao riêng của nó. Kèm 1 test contract (mục import, handler gọi luật chung, có câu hỏi khi không đoán được, có báo `DroppedEntries`).
- **feat(gui)**: **Export session sang agent khác ngay trong app.** Menu chuột phải của hàng session có thêm **"Export as Claude Code"** và **"Export as Codex"**: gọi route export rồi ghi file vào đúng thư mục của agent đó, sau đó mở dialog nói rõ đường dẫn đã ghi — hoặc nói lý do từ chối, vì một cú click không ghi được gì mà im lặng thì trông y như đã xong. Hai mục dùng **chung một handler** và đọc format từ chính mục được bấm, nên không có bản sao thứ hai để lệch nhau. Đường dẫn vẫn do `SessionFileLayout` quyết định: **GUI và CLI dùng chung một resolver**, nên cùng một session không thể được ghi ra hai chỗ khác nhau tuỳ bề mặt nào gọi. Icon dùng `E74E` (Save) — nghĩa đúng của việc này là *ghi ra file*, không phải "chia sẻ" hay "tải lên". Kèm 3 test contract (tên hai mục + `Tag` buộc đúng session, handler đọc format từ mục được bấm, và GUI gọi layout chung thay vì tự tính đường dẫn).
- **feat(cli)**: **`ru agent session export` / `session import` — chuyển session bằng một câu lệnh.** Export gọi route
  mới rồi ghi file vào **đúng chỗ agent kia đọc**: Claude Code là
  `~/.claude/projects/<slug-của-thư-mục-làm-việc>/<sessionId>.jsonl`, Codex là
  `~/.codex/sessions/<yyyy>/<MM>/<dd>/rollout-*.jsonl` **kèm một dòng append vào `~/.codex/session_index.jsonl`** — file
  index giữ *mọi* thread nên ghi đè nó là xoá session của người khác. `--out <dir>` để xem file trước khi thả vào store
  của agent kia, `--json` cho script. Import tự đoán format từ **tên file** (`rollout-*` → codex, `<uuid>.jsonl` →
  claude-code) và hỏi lại thay vì đoán khi tên không khớp. Đường dẫn nằm trong `SessionFileLayout` **thuần** (không đụng
  filesystem, nhận home directory từ ngoài) nên test được: 9 test, gồm quy tắc slug `D:\roulette-quiz` →
  `D--roulette-quiz`, và cờ append của file index. Client mới `SessionInterchangeApiClient` đọc envelope rồi **ném lỗi
  kèm đúng câu host nói**, vì lý do từ chối của host mới là phần hữu ích. Route export cũng trả thêm `working_directory`
  và `created_at` — thiếu chúng thì Claude Code export rơi vào `unknown-project`, đọc được nhưng không phải chỗ agent đó
  tìm.
  **Chưa kiểm chứng**: đầu CLI (client + ghi file) chưa có test tự động; host thì đã có test route hai chiều. Phần này cần một lần chạy thật để xác nhận.
- **feat(interchange)**: **Nền tảng chuyển session giữa các coding agent — Claude Code và Codex, cả hai chiều.** Project mới `RuAgent.SessionInterchange`: một `SessionTranscript` trung lập (user/assistant/reasoning/tool call/tool result) + seam `ISessionFormat` + `SessionFormatCatalog`. Adapter là **thuần văn bản vào, văn bản ra, không đụng filesystem** — vì chỗ đặt file khác nhau tuỳ đối tác (Claude Code khoá thư mục theo đường dẫn project, Codex khoá theo ngày) và vì một adapter tự chọn đích thì không test được. Mỗi format trả về **nhiều file**: Codex cần thêm một dòng trong `session_index.jsonl`, thiếu nó thì rollout nằm trên đĩa mà không bao giờ hiện trong danh sách thread.
  Format được **chép từ file thật trên máy**, không đoán: Claude Code (`~/.claude/projects/<slug>/<sessionId>.jsonl`, chuỗi `uuid`/`parentUuid`, `queue-operation` và `attachment` bị bỏ qua vì không phải hội thoại) và Codex (`rollout-*.jsonl` với `session_meta`/`response_item`/`event_msg`, ordinal là thứ duy nhất giữ thứ tự vì format này không có parent link). Ba trường trong `session_meta` mô tả chính bản cài đặt đã ghi file (`originator`, `cli_version`, `base_instructions`) **không được chép sang** — điền giá trị của máy này vào file cho máy khác là bịa chuyện về máy đó; tương tự với `version`/`entrypoint`/`userType` của Claude Code. **Chỗ duy nhất còn phải suy luận** là tool block của Claude Code: transcript duy nhất trên máy chết ở bước xác thực trước khi tool nào chạy, nên shape đó lấy theo schema message đã công bố, và doc comment của adapter nói thẳng điều đó. **Tên session không đi theo file**: Claude Code không có trường tên, Codex để tên ở file index riêng, nên bên đọc đặt tên theo lượt hỏi đầu tiên (đúng như picker của Claude Code làm). Kèm 17 test, trong đó có một test vòng qua cả hai format để khẳng định hội thoại còn nguyên sau khi đi ra rồi quay lại.
  **Đường ống**: đã có hai route `GET /sessions/{sessionId}/export?harness=` và `POST /sessions/import` (contract 38 → 40 route), nối trực tiếp trên `ISessionStore`; phần `ru session export/import` và menu trong GUI còn ở bước sau; opencode (đã đổi sang SQLite, cần backup trước khi ghi) và Antigravity (store chuẩn là protobuf không có schema trên máy) cũng ở bước sau.
- **feat(backend)**: **Hai route để đưa session ra/vào giữa Ru và agent khác.** `GET /sessions/{sessionId}/export?harness=claude-code|codex` đọc message log của session rồi trả về các file của format đích (kèm file phụ, ví dụ dòng index mà Codex cần để thấy thread); `POST /sessions/import` nhận `{harness, content}` rồi tạo session mới và ghi hội thoại vào đó. Envelope `{status, session, files}` / `{status, session, dropped_entries}` theo đúng kiểu các route business khác. **Lượt nào không vào được thì được đếm lại chứ không im lặng**: session log của Ru giữ *lượt*, còn tool traffic của nó thuộc về các run thật trong durable event log — nên reasoning và tool call của agent khác được trả về qua `dropped_entries` thay vì bị viết thành message mà không model nào tạo ra. Chiều export cũng thiếu phần đó (tool row của Ru không nằm trong message list), và điều này được ghi rõ trong doc comment của endpoint cùng `backend-dotnet/README.md`.
  **Một bug thật do test vòng tròn bắt được**: `ISessionStore` xác thực role theo từ vựng của chính nó — assistant là **`"ai"`**, không phải `"assistant"` — nên bản đầu vừa ghi sai role khi import (bị store từ chối im lặng, mất nguyên lượt trả lời) vừa đọc role `"ai"` thành `System` khi export. Test round-trip hai chiều là thứ duy nhất lộ ra. Kèm 4 test endpoint (vòng tròn hai chiều, đếm `dropped_entries`, tên format không biết, session không tồn tại) và 4 tài liệu được cập nhật theo con số 40 route.
- **feat(gui)**: **Hàng đợi tin nhắn khi agent đang chạy.** Trước đây gõ tiếp trong lúc run đang chạy thì Enter **không
  làm gì** — chữ ở lại trong ô, còn người dùng thì phải giữ ý trong đầu tới lúc lượt kết thúc. Nay Enter đưa lượt đó vào
  hàng đợi: strip ngay trên composer hiện `N messages queued` kèm từng dòng (cắt 48 ký tự, bỏ được từng cái) và nút
  **Send now**, và lượt đầu tiên tự đi khi lượt hiện tại kết thúc. Ngữ nghĩa có chủ đích: **Stop là ngắt** nên hàng đợi
  bị giữ lại đúng một lần completion (`HoldAfterStop`), không tự chạy dưới cú click vốn có nghĩa dừng; đổi session thì
  xoá hàng đợi vì nó thuộc session đang mở; quá 5 lượt thì từ chối kèm lý do thay vì nhận rồi chạy 5 lượt thay người
  dùng. Ô nhập nói rõ Enter sẽ làm gì (`QueuePlaceholder` vs `MessagePlaceholder`), vì im lặng nuốt tin nhắn chính là cảm
  giác "ô nhập hỏng". Phần inlining attachment của đường gửi được tách thành `BuildEffectivePrompt` để lượt trong hàng
  đợi đi qua **cùng một** quy tắc. `AgentTurnQueue` là lớp thuần, 11 test.
- **feat(gui)**: **Panel usage theo session, đặt trong menu của hàng session.** Meter context chỉ biết **một** step —
  nó trả lời "cửa sổ còn trống bao nhiêu", không trả lời được "session này đã tốn bao nhiêu". Nút **…** trong hàng
  session (cạnh nút xoá, hiện khi hover như nút xoá) mở `SessionUsagePanel` liệt kê các run gần nhất (giới hạn 8, mỗi run
  tốn 2 lượt đọc) kèm tổng: input/output **cộng dồn** nhưng **peak là báo cáo lớn nhất** chứ không phải tổng — cửa sổ chỉ
  chứa một hội thoại tại một thời điểm, cộng lại là bịa ra một cửa sổ chưa từng tồn tại; cache tách riêng. Chỗ đặt là
  quyết định, không phải tiện tay: câu hỏi này là về **một session**, kể cả session không phải cái đang mở, còn composer
  chỉ nói được cho hội thoại trước mắt. Run chưa terminal bị bỏ qua vì chưa có báo cáo bền (đây cũng là chỗ
  `SessionRunRef.IsTerminal` — trước đó là field chết — trở thành có tác dụng). Panel đọc mới mỗi lần mở, không cache, vì
  nó được mở có chủ đích và cache sẽ sai ngay khi run vừa xem kết thúc; đọc lỗi thì nói **không đọc được**, không nói
  "không có gì". Quy tắc "step này lớn cỡ nào" (`ResolvedTotal`) được chuyển vào `AgentModelUsage` để meter và panel
  không thể đọc lệch nhau. (Bố cục của panel được làm lại sau đó, xem mục Changed.)
- **feat(harness,backend,gui,cli)**: Activity ghi lại thinking của model — trước đây `reasoning_text` Worker tách ra bị
  đánh rơi ở `AgentModelInvocation` nên Thinking row chỉ còn dòng thời gian (`Thought for N seconds`) mà không có nội
  dung, và mở lại session thì trắng hoàn toàn. Nay thinking đi hai đường: live feed mang excerpt đã redact qua cùng
  redactor với streamed deltas (clamp 4000 ký tự, GUI render sẵn qua `Detail`, CLI in notice dimmed cắt 500 ký tự), và
  durable record gồm payload `ModelReasoning` (kind 14, `AuthenticatedClient`, 32KB, AES-GCM như mọi payload) + event
  `model.reasoning_recorded` được commit cùng step nên replay nối lại vào Thinking row khi mở lại session. Reasoning
  không bao giờ vào model context (`RunContextBinding` trả null cho kind mới), SSE chỉ thấy summary `recorded`, CLI nuốt
  event này khỏi transcript để khỏi in notice rác. Không migration: event kind lưu TEXT, payload kind lưu INTEGER, DB cũ
  chỉ thiếu rows mới. Kèm 4 test (live, durable commit, replay end-to-end, CLI ignore).
- **fix(adapter)**: Gateway kiểu OpenRouter cắt reasoning khi request không xin — agent khác gửi cờ `include_reasoning` nên thấy thinking, Ru thì không nên chỉ thấy câu trả lời trần. Nay body chat-completions thêm `include_reasoning: true` khi settings mang ý định reasoning (`reasoning_effort`/`reasoning` đã qua Host duyệt), endpoint không xin reasoning giữ nguyên body. Chiều parse nhận thêm field `reasoning` ngoài `reasoning_content`, block có cấu trúc thì bỏ qua chứ không fail `malformed_payload`. Anthropic `thinking_delta` không còn bị nuốt mà thành reasoning cho Activity (signature vẫn bỏ), Responses xin `summary: auto` khi effort không kèm summary và parse `response.reasoning.delta`/`response.reasoning_summary_text.delta`. Kèm 8 test mới.
- **feat(dev)**: **Model kịch bản** — chạy app thật không cần provider key. Đặt `RU_SCRIPTED_MODEL` vào một file JSON các bước, và model trả lần lượt từng bước; một bước có `tool` thì runtime **chạy tool thật qua Broker thật**. Lý do tồn tại: bộ test khẳng định được gần như mọi thứ **trừ cái người dùng thật sự nhìn thấy** — giao diện cần model sống mới render một lượt, nên lỗi chỉ hiện trên màn hình (panel không bao giờ vẽ, dòng biến mất khi mở lại session) vẫn **xanh** trong toàn bộ suite. Đây chính là cách phát hiện ra bug Agent Activity. Fail-closed: đường dẫn không tồn tại hoặc file không parse được thì host **dừng ngay lúc khởi động** và nêu tên biến, **không** rơi về provider thật — rơi về là tiêu credit của người dùng cho thứ lẽ ra chỉ là fixture. Không đặt biến thì không có gì thay đổi. 10 test cho phần parse + fail-closed, và tài liệu ở `docs/operations/scripted-model.md`.
- **feat(gui)**: Nút **Always** cho phê duyệt thư mục ngoài — panel trước đây chỉ có Approve/Deny nhị phân nên mở folder ngoài là approve mù từng lần. Nay khi ask reason là `external_directory_required` thì panel hiện thêm nút Always + dòng giải thích grant theo chat (mất khi đóng app), gửi `allow_session_directory`; mọi reason khác giữ one-time vì server fail-closed 400 với session scope. Kèm test scope-mapping ở client + contract test panel.
- **feat(harness,backend,gui)**: Activity không còn mất khi thoát app/đổi session — activity rows vốn là transient frames chỉ sống trong RAM nên reload từ session messages (chỉ có role/content) là mất sạch tool rows. Nay `GET /agent/v1/runs/{runId}/activities` dựng lại rows từ durable events + payloads args/receipt bằng đúng `AgentActivityProjector` live (kèm edit preview diff, duration từ timestamps, edit/terminal detail), GUI nạp khi reload và gắn tail-first vào từng bubble assistant. Hai cải thiện theo bài học OpenCode/Codex/DSH: call proposed-chưa-complete giữ `Started` khi run còn sống và chỉ settle `interrupted` khi run terminal (closer rõ ràng thay vì đoán Failed), và rows replay đăng ký theo ActivityId nên live frames của run đang chạy update tại chỗ thay vì append trùng. Contract 37→38 routes (17 non-Agent + 21 `/agent/v1/*`) kèm docs/tests cập nhật theo.
- **feat(tool)**: Tool thứ **11** — `todo_write`. Agent gửi **cả danh sách** mỗi lần và nó thay thế danh sách cũ; mỗi dòng là `{content, status}` với status `pending` / `in_progress` / `completed`. Thiết kế theo `@deepseek-ai/dsh-tool-todo` của chính harness này, nơi đã **cân nhắc và bỏ** `id`, `priority`, `activeForm`: danh sách thay cả loạt thì dòng không cần danh tính ổn định, và mỗi field thêm là một thứ model làm sai được. Schema **chỉ kiểm hình dạng** — `minLength`/`enum` bị bỏ có chủ đích vì chúng chặn ở schema trước khi executor chạy, khiến model nhận `invalid_arguments` chung chung thay vì `todo_content_empty`/`todo_status_unknown` và **không biết phải sửa gì**. Danh sách **theo session, trong bộ nhớ** (mất khi đóng app — yếu hơn DSH vốn lưu trên event-sourced session log; đã ghi rõ). Kèm checklist read-only trong transcript, ba trạng thái phân biệt bằng cả ký hiệu lẫn màu.
- **feat(gui)**: Nút **Test connection** trong Settings tab Models — hoàn tất mục 1. Một key được **lưu** không có nghĩa là key **chạy được**, nên nút này hỏi thẳng endpoint qua `/models` thay vì suy từ cờ `has_*_key`. Trạng thái nằm cùng grid với nút để đọc ra là kết quả của nút đó; có `AutomationProperties.LiveSetting="Polite"` để screen reader đọc được kết quả vì focus không đổi chỗ. **Lưu settings trước khi test** — auto-save có debounce 800ms nên bấm Test ngay sau khi gõ key sẽ kiểm tra key **cũ**; đây là ràng buộc về thứ tự và có test khoá lại. Refresh nền chỉ được ghi đè trạng thái khi **thất bại**, không bao giờ khi thành công (catalog còn refresh theo timer, một kết quả tự hiện ra sẽ bị đọc như do người dùng bấm). 17 test cho bảng câu chữ + 7 test contract cho phần nối.
- **feat(gui)**: Cỡ chữ hội thoại (14–17, mặc định 14) — hoàn thiện phần WIP còn dở. Service `TranscriptTypography` +
  store JSON cục bộ đã có sẵn và đúng chuẩn (ghi atomic qua file tạm rồi `File.Move`, clamp, bắt
  `IOException`/`JsonException`), nhưng **chưa nối vào đâu**: cả 8 tham chiếu đều nằm trong chính 2 file đó, nên tính
  năng chưa chạy. Phần còn thiếu đã làm: đăng ký singleton làm resource, bind `FontSize` của hai bề mặt văn bản trong
  transcript (`MessageFontSize`) và dòng activity (`ActivityFontSize`, luôn nhỏ hơn một bậc), thêm bộ chọn trong Settings
  tab General, và 16 test. Hai quyết định đáng ghi: resource được **đăng ký từ code** chứ không khai trong `App.xaml` —
  XAML compiler từ chối type có constructor nhận tham số optional (nó không tính là default constructor), và khai trong
  markup sẽ tạo instance thứ hai nằm cạnh singleton mà transcript đọc; và binding dùng `{Binding Source={StaticResource
  ...}}` chứ không `x:Bind`, vì `x:Bind` biên dịch một lần cho mỗi template nên không theo được giá trị đổi lúc chạy. Bộ
  chọn dựng row **lúc chạy** từ `TranscriptFontSizeStore.MinimumSize/MaximumSize` thay vì khai trong XAML, để không có
  bản sao thứ hai của khoảng giá trị.
- **feat(gui)**: Thinking thành khối quote collapse được — deliberation dài đẩy câu trả lời khỏi màn hình mà không gấp lại được. Nay Thinking row có header toggle riêng (chevron + `Thought for N seconds`, mặc định đóng), nội dung hiện trong khối quote viền accent + nền canvas + chữ muted để câu trả lời vẫn là focus chính. Toggle giữ trạng thái khi frame Completed tới nên đang mở thì không bị sập. Kèm contract test template + 3 test item.
- **feat(gui)**: Panel xem code full width luồng chat — thẻ preview trước đây kẹp `MaxWidth` 560 nên code dài bị bó hẹp. Nay panel stretch hết chiều rộng feed, kèm contract test khóa lại.
- **fix(gui)**: Tin mới hết nháy hẹp rồi phình ngang — `MessageColumn` chưa có Width lúc measure đầu nên co theo nội dung, tới `Loaded` mới set 820 nên khung nào vẽ kịp giữa hai nhịp là nháy. Nay set width ngay trong `ContainerContentChanging` (kèm retry một nhịp, `Loaded` giữ làm fallback), mọi frame đều ở width cuối. Kèm contract test.
- **feat(tooling)**: `scripts/measure_resources.ps1` — đo mức tiêu thụ tài nguyên (RAM/CPU/GPU) của một cây tiến trình Ru.
- **feat(sessions,gui)**: Sidebar nhóm theo workspace — `GET /sessions` trả thêm `workspace_id`/`workspace_label`/`workspace_path` (lấy từ run gần nhất của session qua `ROW_NUMBER() OVER (PARTITION BY session_id ...)`, giải mã root qua `WorkspaceTrustService`, null khi chưa có run hoặc identity đổi; lỗi SQLite không làm rớt list), GUI thay danh sách phẳng `CONVERSATIONS` bằng section `WORKSPACES` (header + nút search/filter/new, group collapsible theo folder, session kèm giờ tương đối `8h`, mỗi nhóm hiện 5 + `Show more`, expand-state lưu `%LOCALAPPDATA%\Ru\workspace-groups.json`, search debounce 250ms, filter chỉ workspace hiện tại, new chat mở đúng nhóm). Kèm unit test projection/formatter/store + contract test XAML.
- **feat(persistence)**: `agent_file_recovery` vào schema versioned — bảng này trước đây do `FileRecoveryStore.EnsureSchemaAsync` tự `CREATE TABLE` lazily nên nằm ngoài chuỗi migration và ngoài `HarnessSqliteSchemaValidator`; nay là một phần của schema (v7), có mặt trong base schema cho fresh install, trong `SchemaVersionSixToSeven` cho DB cũ (idempotent nên DB đã có bảng giữ nguyên dữ liệu), và trong danh sách bảng validator kiểm tra.
- **feat(harness)**: Inspection gate sống sót qua restart — gate vốn chỉ nằm trong RAM nên sau khi host khởi động lại, run mà user đã đặt dưới inspection **âm thầm được cho mutation chạy lại**. Nay `ReconciliationGateProjection` dựng lại trạng thái gate từ event stream (armed bởi `reconciliation.resolved`/`unknown_continue`, cleared bởi `reconciliation.resolved`/`inspection_recorded`), `HarnessRecoveryStartupService` re-arm mọi run non-terminal lúc khởi động (fail closed: không đọc được history thì giữ gate), và pipeline ghi dấu bền `inspection_recorded` cùng commit với receipt xoá gate.
- **feat(gui)**: Hai seam testable rút khỏi code-behind — `ShellRoutePolicy` (tag → destination, view nào active, chỉ chat giữ polling provider catalog) và `AgentApprovalPresentation.ResolveTerminalCommand` (proposal của controller thắng, activity feed chỉ là fallback khi reattach giữa run), kèm test hành vi thay cho assert chuỗi source.
- **feat(harness,backend,gui)**: Run treo vì reconciliation có lối thoát thật — trước đây `POST /agent/v1/runs/{runId}/continue` bị state machine từ chối (`(ReconciliationRequired, Continue) => null`) nên client desktop chỉ còn Stop, còn reconcile endpoint đòi `snapshot_hash` mà GUI không có cách nào lấy. Nay `ContinueAsync` nhận diện run đang ở `ReconciliationRequired` và tự resolve bằng `unknown_continue` (tách lõi dùng chung `ApplyReconciliationAsync`, không cần client biết hash), GUI `CanContinue` mở cho cả wait kind `reconciliation_required` (suy ra từ `run.status` qua `WaitKindFor` vì run này không mang `HistoryWaitKind` — `RefreshAsync` trước đây ghi đè `_waitKind` thành null và xoá mất trạng thái), kèm copy hướng dẫn thay vì hiện mã thô. Test `Continue_on_a_parked_run_resolves_reconciliation_without_a_snapshot_hash` + `Continue_stays_available_when_the_run_parks_for_reconciliation`.
- **feat(harness,gui,cli)**: Stream câu trả lời theo thời gian thực — `LoopbackModelStepRunner` gửi delta ra client ngay khi nhận thay vì gom vào `bufferedDeltas` rồi replay sau `agent.step.done`, nên turn không còn đứng im trong lúc model đang viết. Vì worker đánh số frame lại từ 1 mỗi attempt, runner giữ sequence **đơn điệu xuyên attempt** (nếu không, mọi frame của lần retry trùng key `(run, modelStepId, sequence)` và bị client dedup âm thầm); attempt thứ N+1 phát trước một **reset frame** (`AssistantDelta.IsReset` → `HarnessTransientFrame.IsReset` → trường `reset` chỉ xuất hiện khi true để parser strict của client không đổi shape) để GUI `AgentReplyAccumulator.TryReset` xoá text dở của attempt hỏng thay vì nối retry lên trên, CLI `TuiTranscript.ResetAssistant` xoá buffer treo tương ứng.
- **feat(harness)**: Giữ approval qua phê duyệt thay vì bắt model gọi lại — `InMemoryRetainedApprovalStash` (1 slot/run, TTL 24h, TryTake chỉ trả khi ApprovalId khớp) stash proposals ở nhánh Ask, `ResumeRetainedAsync` evaluate lại + prepare mới rồi chạy chung `ExecutePreparedCallsAsync`, coordinator `TryResumeRetainedApprovalAsync` resume khi thấy `approval_resolved` sau `approval.requested`, runtime loop gọi resume trước model step và drop khi remove registration.
- **feat(harness)**: Mutation transport/unknown được retry đúng 1 lần như mọi AccessKind (giữ publish `ProjectRetry`, receipt Failed/Unknown ở nhánh catch), deny đầu tiên giữ run sống để model đọc receipt Failed + hint sửa, deny lặp y hệt mới terminal qua `FailedToolCompletionGuard`.
- **feat(harness,backend,gui)**: Inspection gate hết câm — deny kèm waiting status activity có detail ("Run paused for inspection after an ambiguous outcome. Make one read-only inspection, or send Continue to override."), `ContinueAsync` clear gate qua `RecordInspection` + commit intent `reconciliation.resolved`/`gate_cleared_by_user` để audit, GUI hiện `Detail` trên status rows.
- **feat(policy,broker,backend,cli,gui)**: Preset Trusted opt-in end-to-end — `AgentPermissionPreset.Trusted` xuyên canonicalizer/lease/contracts/worker (`"trusted"`), evaluator auto-allow `trusted_workspace_allow` cho terminal in-workspace/external-directory/delete/unknown-exe (chỉ khi `NetworkIntent == None`) trên workspace git sạch (`GitWorkspaceCleanlinessProvider`, cache 60s, fail-closed khi lỗi/timeout), API/CLI chấp nhận `"trusted"` với `interactive_required`, run chỉ elevate khi stored session selection là Trusted, GUI composer có Standard/Trusted kèm confirm dialog + `SetSessionPresetAsync` bám version (`preset_version_conflict` retry).
- **feat(diagnostics)**: OpenTelemetry spans song song JSONL — source `RuAgent.Harness` (`agent.model_step` với tag `step.outcome`) và `RuAgent.Broker` (`tool.execute` với `tool.id`/`tool.status`/`error.code`/`verification.state`); tag allowlist mirror đúng privacy bounds JSONL (chỉ bounded codes + tool identity, drop fail-closed mọi giá trị lạ, không bao giờ tag id/prompt/args/path/payload); không listener thì no-op, OTLP export chỉ bật khi có `OTEL_EXPORTER_OTLP_ENDPOINT`. Kèm `HarnessTelemetryTests` (11 test) + `BrokerTelemetryTests` (15 test).
- **feat(gui)**: Tăng tốc độ animation text wave và giữ độ trễ hiển thị tối thiểu 300ms (Visual Hold) cho Agent Activity — chu kỳ sóng aurora được tăng tốc gần gấp đôi từ 1.25s xuống 0.65s (`ActivityWavePeriodSeconds = 0.65`, `WaveFrame = 40ms`), kết hợp cơ chế hold tối thiểu 300ms (`ActivityMinHold = 300ms`) kèm `_deferredCompletions` và `_holdTimer` trên WinUI DispatcherQueue; các tác vụ cục bộ diễn ra siêu nhanh (như đọc file, glob, grep, edit) không còn bị nháy tắt ngay lập tức mà duy trì trạng thái `Started` đủ lâu để người dùng nhìn thấy rõ ràng từng bước hành động và hiệu ứng wave chuyển màu sống động.
- **feat(agent)**: Provider-native function calling cho dialect `chat_completions` — adapter gửi `tools` (dựng từ `model_tools` + `tool_choice: "auto"`) và map `delta.tool_calls` thành tool call của Host; capabilities block chuyển sang hợp đồng "TOOL CALLING" khi protocol hỗ trợ (các dialect khác giữ nguyên JSON envelope), narration đi kèm native call vẫn stream trực tiếp qua deltas nhưng step giữ text-free đúng hợp đồng wire. Đây là đường mà Kilo CLI và mọi coding agent dùng, nên model free không phải tự viết envelope và hết lớp lỗi `invalid_selection`.
- **feat(gui,agent)**: Hiển thị lệnh terminal khi Agent xin quyền thực thi — `AgentApprovalPanel` trong GUI có khối code-block chuyên dụng hiển thị chi tiết lệnh terminal (`AgentApprovalCommandContainer` & `AgentApprovalCommandText`), ký hiệu prompt `$` màu accent với phông monospace Consolas và nền `RuCanvasBrush` theo theme Studio Minimalist; lệnh được trích xuất an toàn từ proposal khi vào trạng thái `Waiting` qua trường `Detail` của `AgentActivity` và cập nhật tức thì vào `AgentRunController.PendingApprovalCommand` (kèm fallback từ activity stream).
- **feat(cli)**: Tăng độ dày nền message người dùng (vertical padding) và loại bỏ logo cạnh message của AI — Bổ sung các hàng đệm padding trên và dưới (`padRow`) với màu nền container slate trầm (`SurfaceBgCode` `#1f222a`) cho tin nhắn người dùng trong `BuildSubmitEcho`, đồng thời cập nhật `ResizeEchoLine` để nhận diện và co giãn chuẩn xác cả các dòng đệm lẫn dòng prompt khi fullscreen/resize; loại bỏ hoàn toàn việc in ký hiệu logo `  ✦ ` trước câu trả lời của trợ lý AI trong `TuiTranscript.AppendAssistant`, giúp giao diện tối giản, hiện đại và chuẩn xác theo phong cách Claude Code.
- **feat(cli)**: Thiết kế màn hình chào mừng chính (Landing Home Screen) và tin nhắn người dùng linh hoạt chuẩn Modern CLI:
  - **Landing Home Screen** (`TuiHeader.ComposeLandingScreen`): Màn hình chào mừng TUI chính phong cách Cyberpunk với banner thương hiệu `✦ RUAGENT · Intelligent Coding Assistant [v2.0]` cùng khung card bo tròn `System Overview` hiển thị Workspace, Engine/Model, danh sách phím tắt nhanh (`/help`, `/model`, `↑↓`, `Tab`, `Ctrl+C`) và trạng thái chờ prompt. Màn hình tự động biến mất và giải phóng sạch sẽ toàn bộ không gian (`\u001b[3J\u001b[H`) ngay khi người dùng gửi tin nhắn đầu tiên để bắt đầu phiên chat. Khi gõ lệnh `/clear` hoặc khi resize terminal trước khi bắt đầu chat (`turn == 0`), màn hình chào mừng được tự động vẽ lại đồng bộ và mượt mà.
  - **User Message Elevated Container Card** (`InteractiveLineReader.BuildSubmitEcho`, `TuiPalette.SurfaceBgCode`): Nâng cấp toàn diện tin nhắn người dùng thành một thanh card container màu xám slate trầm (`#1f222a` / RGB 31, 34, 42) nổi bật trên nền terminal tối, chuẩn thiết kế Modern CLI (Claude Code / Cursor):
    - Sử dụng mã ANSI TrueColor background `\u001b[48;2;31;34;42m` (tự động hạ cấp sang 256-color index 236 hoặc monochrome khi không hỗ trợ màu), bao phủ toàn bộ chiều rộng hàng prompt tương ứng với khung nhập.
    - Tiền tố chevron Cyan brand `>` in đậm, thân tin nhắn in đậm rõ nét, timestamp (`HH:mm`) màu slate gray được căn phải tinh tế ở góc phải của thanh card.
    - Hoàn toàn linh hoạt và gọn gàng: chiều cao tự co giãn chính xác theo số dòng thực tế (1 dòng cho tin nhắn ngắn, hỗ trợ ngắt dòng và thụt lề chuẩn cho đa dòng), không còn khung hộp dây thép cứng nhắc, không tốn hàng trống vô ích và loại bỏ hoàn toàn nhãn `You`.
  - **Hỗ trợ đa dòng trong TuiSurface**: Bổ sung cơ chế tự động phân tách chuỗi có ký tự xuống dòng (`\n`) trong `TuiSurface.WriteLine` và `WriteLineVolatile` thành các dòng đơn lập trong `_history`, đảm bảo `SnapshotTail` đo đếm và căn chỉnh chính xác số dòng thực tế, giúp việc khôi phục transcript khi resize terminal diễn ra hoàn hảo mà không làm sai lệch con trỏ.
- **feat(cli)**: TUI chuyển sang hệ thị giác "aurora" khớp GUI — `TuiPalette` (token ngữ nghĩa brand `#38BDF8`/brand2 `#818CF8`/meta `#94A3B8`/line `#334155`/ok/warn/err lấy từ GUI dark theme) với cấp màu tự hạ truecolor → 256 → 16 → none theo `COLORTERM`/`WT_SESSION`/`NO_COLOR`/`TERM=dumb`, override qua `RU_TUI_COLOR`; `TuiText` đo/ngắt dòng theo bảng east-asian width (emoji, CJK, ký tự combining, ANSI) thay cho `StripAnsi(x).Length`; `TuiSurface` gom mọi writer vào một write-gate + bọc repaint trong synchronized output (CSI 2026) nên hết nháy và hết rác đuôi dòng.
- **feat(cli)**: Header TUI gọn còn 3 dòng + dòng phím tắt (`TuiHeader`, thay `GrokHeader`), có empty-state riêng cho phiên mới, workspace rút gọn theo leaf.
- **feat(cli)**: Dòng trạng thái sống (`TuiStatusLine`) thay spinner cũ — state glyph + activity + elapsed bên trái, `turn · ⇣tokens · tools` bên phải, tự rút gọn khi hẹp và luôn đúng width.
- **feat(cli)**: Transcript viết lại theo grammar "mỗi sự kiện một dòng" (`TuiTranscript`): tool chỉ còn **một** dòng khi kết thúc (`✓ edit app.cs:12-40 +12 −4 · 340ms`), verb lấy từ `ToolDisplay` thật thay vì đoán theo substring, diff gập mặc định 12 dòng (`ctrl+o` để mở), notice/compaction/retry một dòng, footer turn kèm số file đổi từ frame `agent.summary` (CLI trước đây bỏ qua frame này).
- **feat(cli)**: `ctrl+o` mở rộng block tool/diff vừa gập, in lại từ buffer giữ trong bộ nhớ (giới hạn 200 dòng).
- **feat(cli)**: Composer Box tách thành `ComposerBox` + `SlashDropdown` với 6 state (idle/slash/busy/queued/approval/error) đổi màu viền theo ngữ nghĩa, giữ đúng UX cũ: giữ đuôi khi dòng dài, không cắt ANSI, legend/hint tự nhường chỗ khi hẹp.
- **feat(cli)**: Sticky footer (`TuiStickyRegion`, DECSTBM) giữ dòng trạng thái + composer cố định ở đáy khi agent đang chạy, output cuộn phía trên; tự tắt khi output bị redirect, `TERM=dumb`, `--json` hoặc qua cờ mới `--classic`.
- **feat(cli)**: Type-ahead thật khi agent đang chạy (`TypeAheadSession` + `InteractiveLineReader.RunTypeAheadAsync`): gõ được ngay trong footer, `enter` xếp prompt vào khe một-slot (`PendingPromptSlot`) và prompt đó tự gửi thành turn kế tiếp khi turn hiện tại kết thúc; `esc` xoá nháp rồi mới huỷ turn, `ctrl+c` huỷ, `ctrl+u` xoá nháp, `ctrl+o` mở block đang gập; khe đầy thì nháp giữ nguyên và hint báo `queue full`.
- **feat(cli)**: Approval hiển thị ngay trong composer (`ApprovalPrompt`): danh sách chọn 3 lựa chọn (`1 · once` / `2 · deny` / `3 · folder`), điều hướng `↑↓`/phím số, `enter` xác nhận, `esc` từ chối (mặc định an toàn là deny), footer tự giãn thêm dòng khi mở và thu lại khi đóng. Chạy song song với stream nên không còn prompt `ReadLineAsync` chặn giữa turn; huỷ run sẽ giải phóng lượt chờ thay vì treo callback. Layout tuần tự (`--classic`) vẫn dùng prompt số trên stdin.
- **feat(cli)**: Dòng tool không còn chi tiết (frame transient bị drop) in safe code thay vì `✓ tool` trống, và dòng tool đã settle giữ đúng từ vựng trên wire (`view`/`edit`/`terminal`/`search`/`explore`).
- **refactor(cli)**: `AnsiTheme` được thay bằng các helper ngữ nghĩa trong `TuiPalette` (`Ok`/`Err`/`Warn`/`Accent`/`Quiet`/`BoldPaint`/`DimPaint`) và xoá hẳn; đồng thời bỏ `PackageReference` **Spectre.Console** vì không còn code path nào dùng — CLI chỉ còn ANSI/`TuiPalette`.
- **feat(cli)**: Con trỏ phần cứng được đặt đúng trong ô nhập của footer (`ComposerBox.CursorColumn`, tính theo cell nên hiểu emoji/CJK/ký tự combining) để cửa sổ gợi ý IME tiếng Việt/Nhật bám đúng chỗ đang gõ; khi approval mở thì con trỏ trả về dòng transcript.
- **feat(cli)**: Các surface thông tin của TUI dùng chung một khung panel (`TuiPanel`: viền aurora, cột label/detail, mọi dòng đúng width): `/help` in bảng lệnh theo nhóm (session & branching / model & backend / terminal) dựng trực tiếp từ `InteractiveLineReader.KnownCommands` nên không bao giờ lệch với danh sách lệnh thật; `/status`, `/stats`, `/tokens` in card hội thoại (session, preset, backend, model, trạng thái API key, số turn/tool/token, workspace rút gọn); `/model` và `/backend` không tham số in panel liệt kê lựa chọn khi không có bàn phím tương tác.
- **feat(cli)**: Picker tương tác giữa các turn dùng chung `ChoiceList` (`↑↓`/phím số/`enter`/`esc`) với approval: `/model` gợi ý các model đã cấu hình (model của backend hiện tại lên đầu) và `/backend` gợi ý 6 backend (backend hiện tại lên đầu), chọn xong cập nhật settings ngay; `esc` huỷ im lặng, và khi không có console tương tác thì tự rơi về panel/text như cũ.
- **feat(cli)**: `PendingPromptSlot` — khe queue một slot cho prompt gõ trong lúc agent chạy (không ghi đè prompt đang chờ).
- **test(cli)**: Bổ sung unit test cho `TuiText` (width/truncate/wrap/tail, emoji–CJK–tiếng Việt), `TuiPalette` (map token + hạ cấp màu), `TuiSurface` (sync output, không tear dòng khi 2 thread ghi), `TuiStatusLine`, `TuiHeader`, `TuiTranscript` (settle tool, diff, summary, failure + remedy), `ComposerBox`, `SlashDropdown`, `TuiStickyRegion`, `PendingPromptSlot`, `ApprovalPrompt`, `TypeAheadSession` (routing phím, queue đầy, approval chiếm bàn phím), cờ `--classic`, snapshot cả turn `TuiTurnSnapshotTests` (đúng một dòng mỗi tool, prose trước tool, footer mang summary), `TuiPanel`/`TuiSurfaces` (help/status luôn đúng width, liệt kê đủ lệnh, model/backend choices), `ChoiceList` và các surface của `/help` `/status` `/model` `/backend` qua `AgentSlashCommandSurfaceTests`.
- **feat(backend)**: Thêm `POST /settings/provider/remove` để đăng xuất/xoá provider — xoá credential tương ứng trong Windows Credential Manager theo alias (`opencode`, `kilo`, `openai`, `anthropic`, `custom`), chạy chung `_gate` với `POST /settings` để không race, rollback credential nếu xoá lỗi, idempotent (`already signed out`), fail-closed với alias lạ (`Unknown provider`) và provider local không có credential (`ollama`/`lmstudio`). Route được khai báo trong `public-route-contract.json`.
- **feat(gui)**: Thêm nút "Đăng xuất" cho từng provider key row trong `SettingsView` (opencode/kilo/openai/anthropic/custom) gọi `ApiService.RemoveProviderAsync`, xoá input và reload settings để cập nhật placeholder `has_*_key`.
- **feat(agent)**: Tách `web_search` và `web_fetch` thành 2 tool độc lập khỏi `read` — catalog Protocol 6 definitions (`read`, `write`, `edit`, `bash`, `web_search`, `web_fetch`) với `WebToolIds={web_search,web_fetch}`; xóa `WebOps` legacy. `web_search` nhận `query` (1–512 ký tự) + `max_results` (1–10, mặc định 10); `web_fetch` nhận `url`. Scope riêng (`network.search`/`network.fetch`), policy always-ask `web_approval_required`, xóa web khỏi `read` schema/scope.
- **feat(web)**: Engine tìm kiếm Google HTML (`https://www.google.com/search`) làm primary với DuckDuckGo HTML (`https://html.duckduckgo.com/html/`) fallback tự động: primary trả rỗng thì thử fallback; primary ném lỗi non-cancel thì thử fallback và ném lại lỗi gốc nếu fallback rỗng; consent/block page không anchor trên engine cuối fail-closed `web_search_parse_failed`. Parse `/url?q=` redirect của Google + browser headers (`User-Agent` Chrome 126, `Accept-Language`) khi gọi Google endpoint. Cấu hình qua `WebOptions(searchEndpoint, fallbackSearchEndpoint)` — mặc định enabled là Google + DuckDuckGo; env override `RU_AGENT_BROKER_WEB_SEARCH_ENDPOINT` / `RU_AGENT_BROKER_WEB_FALLBACK_ENDPOINT`.
- **test(broker)**: Bổ sung unit tests cho Google parse (`Search_decodes_google_redirect_and_limits_results`), fallback chain (empty primary, anchors-nhưng-target-invalid, no-anchors-cả-2-engine), single-engine `web_search_parse_failed`, `Web_options_default_to_google_primary_with_duckduckgo_fallback`, và service-level `Service_falls_back_to_duckduckgo_when_google_parse_fails`.
- **feat(cli)**: Bổ sung Interactive Dropdown Menu trực quan nhiều dòng gắn ngay dưới Composer Box khi gõ lệnh `/`, hiển thị con trỏ điều hướng `❯`, highlight lệnh được chọn, tự động cuộn danh sách (scroll window), hỗ trợ phím `↑`/`↓` chọn lệnh, `Tab` điền nhanh, `Enter` thực thi và `Esc` đóng menu.
- **feat(cli)**: Nâng cấp giao diện TUI: Composer Box tự động đổi viền sang màu Cyan nổi bật khi ở chế độ lệnh `/`, nâng cấp `GrokHeader` phong cách Cyberpunk bo tròn hiện đại kèm gợi ý phím tắt.
- **test(cli)**: Bổ sung unit tests cho `BuildDropdownTop`, `BuildDropdownRow`, `BuildDropdownBottom`, `FindMatches` và chế độ viền `isSlash` trong `InteractiveLineReaderTests`.
- **test(broker)**: Bổ sung unit test `Byte_counters_correctly_count_dropped_utf8_bytes` kiểm tra độ chính xác của bộ đếm dropped UTF-8 bytes khi cắt tỉa tail buffer.
- **test(security)**: Bổ sung 9 test cases bảo mật bao phủ Alternate Data Streams (ADS) trên Windows, chặn IPv6 translation SSRF (NAT64, 6to4, Discard, ORCHIDv2), và phát hiện cấm cờ tương tác/leo thang đặc quyền shell (`doas`, `pkexec`, `/prompt`).
- **feat(agent)**: Mở rộng Agent Activity lên 9 kind — thêm `compaction` (số context entry bị gộp + thời gian chạy) và `retry` (số lần thử lại tool transport read-only). `AgentRunCompaction` publish activity compaction sau commit (bounded, không lộ summary text), pipeline publish `retry` đúng lúc thử lại. Enum được thêm đồng bộ ở Core + Protocol, `AgentActivityLivePublisher` map đủ kind.
- **feat(agent)**: Tool completion activity mang `duration_ms` đo quanh lần execute đã schedule — bounded theo `MaximumDurationMilliseconds`, bỏ qua khi clock lùi hoặc ngoài range, dictionary duration là local theo từng `ExecuteAsync` nên không rò rỉ bộ nhớ.
- **feat(cli)**: TUI render trực tiếp activity `compaction`/`retry`/`status` (trừ `frames_dropped`) từ transient feed, kèm count + duration; tool kind vẫn để durable tool event làm nguồn chính thức nên không nhân đôi dòng khi transient frame bị drop.
- **feat(gui)**: `AgentActivityItem` render `compaction`/`retry` ở cả bốn state và thêm duration (dạng `ms`/`s`) vào metadata của tool kind.
- **fix(gui)**: Bỏ hiển thị đo thời gian duration (`ms`/`s`) trong `MetadataText` của `AgentActivityItem` theo yêu cầu giao diện để tránh gây rối mắt.
- **feat(gui)**: Hiển thị phân biệt màu cho số dòng thay đổi trong Agent Activity — số dòng thêm `+` dùng màu xanh lá (`RuSuccessBrush`) và số dòng bớt `-` dùng màu đỏ (`RuDangerBrush`).
- **feat(gui)**: Thiết kế lại panel hỏi xin quyền `AgentApprovalPanel` theo chuẩn theme Studio Minimalist — thêm badge và icon cảnh báo amber (`RuWarningBrush`), căn chỉnh typography, phân cấp rõ rệt nút Approve (primary accent với icon check) và Deny (outline với icon dismiss).
- **feat(build)**: Coi voice/STT, VTube Studio và native desktop overlay là plugin tùy chọn — `build.bat` bỏ qua overlay mặc định (in `Overlay plugin: skipped`, kèm gợi ý `-WithOverlay`), chỉ build khi có `-WithOverlay`/`RU_WITH_OVERLAY=1`; toolchain plugin hỏng không còn làm fail build coding core. Stage 12 dùng label thay vì nesting để tránh quirk `cmd.exe` nuốt `exit /b`. CI job `native-overlay` chuyển thành `continue-on-error`.
- **feat(agent)**: Nới autonomy của agent loop — `AgentBudgetPolicy.ModelStepLimit` 32 → 128 và `ToolCallLimit` 64 → 256 mỗi budget window, đủ cho một task coding thật (nhiều lượt khảo sát + edit/verify) trước khi run chuyển `WaitingUser` và cần Continue. Xem `docs/architecture.md` mục "Coding core and plugins".

### Changed
- **fix(gui)**: **Icon "Fork" không còn là một icon mang nghĩa khác hẳn.** Cả ba chỗ Fork (menu của hàng session, và hai menu trên message trong chat) đang dùng glyph `E8D8`, mà theo bảng Segoe MDL2 Assets thì `E8D8` tên là **DisableUpdates** — một icon "tắt cập nhật", chẳng liên quan gì tới rẽ nhánh. Bảng MDL2 (đã tra toàn bộ) **không có** glyph branch/fork nào, nên chọn `EA35` **SaveCopy**: gần nghĩa nhất với đúng việc fork làm (giữ một bản sao của hội thoại rồi đi tiếp trong đó), và không trùng `E8C8` Copy mà menu message đã dùng cho mục "Copy".
- **feat(gui)**: **Panel usage theo session được thiết kế lại và mở ra giữa màn hình.** Bản trước là một flyout 268px
  ghim vào hàng session — đúng chỗ để hỏi nhưng sai chỗ để đọc: ba con số mỗi run cần không gian tabular, mà flyout thì
  hẹp và dính chặt vào danh sách bên cạnh. Nay nó là modal căn giữa, cùng bộ cách thoát như modal Settings (backdrop mờ,
  nút đóng, Esc, bấm ra ngoài), đo lại theo cửa sổ với sàn 360x320 để không tràn. Bên trong: tên session làm tiêu đề, hai
  con số headline là **Billed** (input + output cộng dồn) và **Peak context** (high-water mark, kèm câu "steps are never
  summed" vì đây là chỗ dễ hiểu sai nhất), một thanh chia tỷ lệ input/output/cache với legend có nhãn chữ (màu không phải
  kênh duy nhất), rồi danh sách run **mới nhất trước** — mỗi dòng có mini-bar so với chính step lớn nhất của session chứ
  không so với cửa sổ model mà panel không biết — kèm số liệu in/out/total bằng font mono. Mọi phép tính lấy từ
  `SessionUsageSummary` (thêm `BilledTokens`, `InputShare`/`OutputShare`/`CacheShare`) và
  `SessionUsagePolicy.ShareOfPeak`, nên view không tự cộng trừ gì. Loading, empty và unavailable đều có câu riêng thay vì
  hiện số 0. Kèm 3 test summary + 3 test contract.
- **feat(gui)**: **Hàng tool khi lỗi giữ nguyên chữ của nó, chỉ đổi màu — bỏ hẳn chữ "Failed: …".** Trước đây một call
  lỗi thay luôn nhãn của hàng: "Writing" cạnh `script.js` biến thành "Failed: policy denied", tức hàng bị đổi tên đúng
  lúc người đọc đang theo nó, và cái tên file vừa lỗi biến mất khỏi câu. Nay `FailedText` trả về đúng chữ hàng đã mang
  lúc chạy (`StartedText`), còn màu đỏ thì `ApplyActivityTextStyle` đã lo sẵn — trạng thái đổi thì màu nói, không phải
  chữ. Áp dụng cho mọi tool kind: write/edit/delete/restore, terminal, explore, search, todo, compaction, retry. **Hai
  ngoại lệ có chủ đích**: hàng `Status` và `Thinking` không nêu hành động nào, chúng tồn tại để báo cáo chuyện gì đã xảy
  ra — nên với chúng, lý do *chính là* báo cáo và câu lý do ở lại (bỏ đi thì một model call bị cancel hay prompt bị
  runtime từ chối sẽ không nói gì cả). Lý do lỗi không còn xuất hiện trên hàng tool ở bất kỳ dạng nào (kể cả dòng muted)
  — mã máy vẫn đi kèm nút **Copy error** dưới dạng `"<chữ của hàng> (<safe_code>)"`. Kèm 2 test cũ viết lại theo luật mới.
- **refactor(gui)**: Bỏ icon tài liệu đứng trước metadata trong pill của hàng activity. Nó không nói gì hơn tên file ngay cạnh nó, và là dấu duy nhất trong hàng được vẽ bằng một tông màu riêng bên cạnh chữ vốn đã đọc ra là metadata. Kéo theo `ShowFileIcon`, `FileIconGlyph` và `FileIconBrushKey` ra khỏi model (cái cuối vốn đã không còn ai đọc), cùng 2 chỗ raise `PropertyChanged` cho chúng; contract test đổi từ "pill phải có icon" thành "pill không được có icon".
- **feat(gui)**: **Row Write/Edit gập lại được, và panel diff không còn header riêng.** Trước đây phần gập nằm ở
  chevron của chính panel, mà panel lại in lại y nguyên thứ hàng trên đã nói — tên file, `+N`, `−N` — nên một diff dài bị
  đẩy xuống thêm một dòng header chỉ để lặp lại, và khi gập rồi thì đường mở lại là một chevron nằm trên chính thứ vừa
  đóng. Nay quyết định gập thuộc về **hàng**: header hàng (chevron + nhãn) là toggle, `ShowEditPreview` điều khiển panel,
  và panel chỉ còn đúng phần thân diff (bỏ header + đường phân cách của nó, bỏ luôn
  `FileName`/`AddedCount`/`RemovedCount`/`IsExpanded` vì không còn gì để nuôi chúng). Quy tắc gập giữ nguyên hành vi cũ
  và nay nằm **một chỗ** trong model: mở khi frame chưa Completed, gập khi Completed, nhưng **người đọc đã tự bấm thì
  frame sau không được lấy lại** (`_editPreviewFoldingTakenOver`) — nếu không thì diff tự mở lại ngay dưới cú click vừa
  đóng nó. Hàng replay từ lịch sử (Completed sẵn) cũng vào ở trạng thái gập. Style toggle đổi tên
  `ThinkingToggleButtonStyle` → `RowDetailToggleStyle` vì giờ phục vụ cả row thinking lẫn row edit. Kèm 4 test model + 2
  test contract.
- **feat(gui,build)**: Bật `WindowsAppSDKSelfContained` — **người dùng không phải cài gì cả**. Trước đây bản publish
  chỉ mang `Microsoft.WindowsAppRuntime.Bootstrap.dll` (shim đi tìm runtime đã cài), nên máy đích không có Windows App
  Runtime là app chết ngay lúc khởi động; `.NET 10` thì đã self-contained sẵn (`includedFrameworks` +
  `System.Private.CoreLib.dll` + `hostfxr.dll`), tức hai runtime này ở hai tình trạng khác nhau và chỉ cái thứ hai còn
  thiếu. Sau khi bật, gói có thêm `Microsoft.WindowsAppRuntime.dll` (2,48 MB), `Microsoft.UI.Xaml.dll` (14,61 MB),
  `Microsoft.UI.Xaml.Controls.dll` (6,62 MB), `DWriteCore.dll` (3,10 MB), `CoreMessagingXP.dll` (1,01 MB), `MRM.dll`
  (0,28 MB). **Kiểm chứng bằng module load, không bằng suy luận**: chạy app từ thư mục ngoài repo, `Process.Modules` cho
  thấy `Microsoft.WindowsAppRuntime.dll`, `Microsoft.UI.Xaml.dll`, `MRM.dll`, `CoreMessagingXP.dll` đều load từ **chính
  thư mục app**, không phải từ framework package — chỉ `CoreMessaging.dll` và `bcp47mrm.dll` còn lấy từ
  `C:\WINDOWS\SYSTEM32`, là DLL của Windows. Cũng xác nhận app chạy tốt khi **thiếu hẳn** Bootstrap.dll và module đó
  không được load, nên file 0,38 MB còn lại là vô hại chứ không phải phụ thuộc. Dung lượng: GUI publish 207,8 → **274,6
  MB**, layout phẳng giao được 355 → **405,7 MB**. Thêm check ở stage 12/13 fail build nếu 4 file runtime vắng mặt (kèm
  nhắc `WindowsAppSDKSelfContained`), và 7 test cho `build.bat`.
- **feat(build,hosting)**: Bản publish giờ là **một thư mục giao được** — `build.bat` có stage 12/13 copy CLI, Worker, Broker và Backend vào cạnh `RuApp.exe`, nên 5 executable nằm chung một chỗ thay vì rải trong 5 cây `bin\Release`. Đây là điều kiện để đưa app cho người khác dùng: trước đó bản publish chỉ chạy được từ trong repo.
- **fix(hosting,client)**: Định vị executable không còn phụ thuộc cấu trúc repo. `WorkerBrokerLaunchPlan` hardcode `backend-dotnet\RuAgent.Runtime.Worker\bin\Release\...` và **không có** biến môi trường override cho Worker (Broker thì có), nên chạy ngoài repo là `FileNotFoundException` kèm câu "Run build.bat". Thêm `RuAgent.Hosting/RuAppLayout.cs` làm một chỗ duy nhất cho logic này: thứ tự resolve là **override qua biến môi trường → cạnh app (flat layout) → cây repo**, nên bản cài không phụ thuộc repo còn checkout của dev vẫn chạy y như cũ. `PublicHostStarter` dùng cùng helper; `MainWindow.ResolveProjectRoot()` không còn trả `null` khi không tìm thấy `pyproject.toml` (trước đây bản cài sẽ thoát ngay với thông báo "Project root not found"), mà lấy chính thư mục ứng dụng làm root. Kèm `RU_AGENT_HOST_EXE` và `RU_AGENT_WORKER_EXE` cho đủ bộ override. `RuAgent.Client` và `gui-winui3` reference thêm `RuAgent.Hosting`.
- **fix(build)**: Thứ tự copy trong stage làm phẳng là **có ý nghĩa** và đã được ghi lại: GUI và CLI ship bản cũ hơn của **8 assembly `Microsoft.Extensions.*` dùng chung** so với 3 service (ví dụ `Logging.Abstractions`: 135.168 vs 153.424 bytes), nên service phải copy sau cùng. Đảo thứ tự làm `RuBackend.exe` chết ngay lúc khởi động với `Could not load file or assembly Microsoft.Extensions.Logging.Abstractions, Version=10.0.0.0` — lỗi này chỉ lộ ra khi chạy thật từ layout phẳng, không lộ qua unit test. Stage cũng fail build nếu layout phẳng thiếu assembly mà một cây publish cung cấp. Thêm 2 guard test cho `build.bat` (đủ 5 executable; không copy thư mục đích vào chính nó — `xcopy` từ chối cyclic copy) và 10 test cho `RuAppLayout`.
- **docs**: README viết lại bằng tiếng Anh, lấy **hiệu năng/tốc độ qua implementation thuần native Windows** làm trọng tâm. Bản trước định vị dự án bằng độ trễ stream — thứ do provider và mạng quyết định — và mở đầu bằng kiến trúc; bản này giải thích vì sao không có runtime thông dịch, không VM ngoại lai, không sidecar, rồi mới tới kiến trúc. Mục "What native means here" nói rõ giới hạn: mọi process là native Windows và gọi subsystem trực tiếp, **nhưng** bản build chưa được biên dịch trước ra mã máy — `PublishReadyToRun` đặt `False` ở cả Debug và Release trong `gui-winui3`, và Native AOT không bật ở đâu cả, nên assembly ship dưới dạng IL và JIT ở lần dùng đầu. Đây là headroom đã biết chứ không phải mâu thuẫn với mục tiêu, và mục "Not done yet" ghi rõ cùng với việc CI chưa gate hiệu năng. Phần đo tài nguyên đã bỏ khỏi README theo yêu cầu; `scripts/measure_resources.ps1` vẫn nằm trong repo như công cụ dùng khi cần.
- **refactor(gui)**: Gom từ vựng của composer về `AgentComposerPresentation` — glyph, nhãn hiển thị và tên công bố cho screen reader của hai mặt nút gửi (Send/Stop) và chip Agent mode trước đây được **viết hai lần**: một bản trong `ChatView.xaml` cho trạng thái đầu, một bản trong code-behind cho trạng thái runtime, nên hai bản có thể lệch nhau và chỉ bản XAML là test chạm tới. Nay `ChatView.xaml` bind qua `x:Bind SendFaceName`/`SendFaceGlyph` (property của view trỏ về cùng hằng số) và code-behind đọc cùng nguồn đó, nên từ vựng chỉ có một chỗ. Kèm 7 test, trong đó có bất biến "hai mặt không bao giờ trùng glyph hoặc trùng tên công bố" (trùng tên làm nút không dùng được nếu không nhìn) và "mỗi glyph là một codepoint vùng private-use của Segoe".
- **refactor(gui)**: Bịt chỗ quyết định bị chia qua seam ở `ChatHistoryReloadPolicy` — caller (`ReloadSessionHistoryAsync`) trước đây kiểm lại `IsNullOrWhiteSpace(streamedReply)` **và** `ModelToolSelectionParser.LooksLikeToolSelection(streamedReply)` sau khi policy đã trả lời, nên câu hỏi "reply đã stream có được giữ không" sống nửa trong policy nửa ở call site. Nay policy sở hữu trọn: envelope tool không bao giờ nằm lại như câu trả lời, và snapshot rỗng là delivery lag nên giữ reply. Call site từ 4 điều kiện còn 2. Kèm 5 test (trước đây 2 quy tắc này không test được vì nằm trong code-behind).
- **docs(adr)**: Thêm `ADR-0010` — ghi lại vì sao các module logic một-caller vẫn **ở ngoài** WinUI code-behind dù deletion test đề nghị inline: `gui-winui3.Tests` không nạp được WinUI, nên inline một quyết định vào `ChatView.xaml.cs` hay `App.xaml.cs` không phải di chuyển độ phức tạp mà là **loại nó khỏi tầm với của test suite**. ADR cũng ghi hệ quả: độ rộng interface là thước đo tồi cho độ nông ở đây (`AgentApprovalPresentation` 41 dòng một member nhưng chứa quy tắc ưu tiên không hiển nhiên), và một đánh giá sau chỉ nên đề xuất inline nếu chứng minh được test chạm tới caller. Đã index trong `docs/README.md`.
- **refactor(gui)**: Ứng viên 2 của đánh giá kiến trúc — `AgentRunController` và `AgentPolicyController` trước đây **tự viết tay cùng một cặp** `IsBusy`/`StatusText` (cùng `lock`, cùng `OnPropertyChanged`), và `AgentPolicyController` còn lặp nguyên khuôn `IsBusy=true` → thân → `IsBusy=false` trong `LoadAsync`/`DeleteAsync`/`CreateAsync`. Nay cả hai compose `OperationStatus`, nơi giữ **một** định nghĩa của chuỗi thao tác (bật busy, gán đúng một outcome, luôn hạ busy kể cả khi throw) và **một** điểm marshal lên UI thread. `AgentPolicyController` 175 → 139 dòng. Kèm 11 test hành vi, trong đó có test chứng minh **mọi assignment đều đi qua marshal** (đếm 3 lần post cho một thao tác thành công) và test khẳng định exception của thao tác tới tay caller **nguyên vẹn** — hành vi mà hai controller cũ giữ bằng `throw` trong `catch`.
- **refactor(gui)**: Làm sâu seam giữa `ChatView` và `AgentRunController` bằng `AgentRunActivityPolicy` — câu hỏi "session này có run đang trong tay không?" trước đây được trả lời bằng **năm flag** ở hai module (view giữ `_isSendingUserTurn` + `IsControllerRunPending()` tự so sánh session; controller giữ `IsBusy`/`CanCancel`/`HasPendingApproval`/`NeedsWorkspaceTrust`) và **8 call site tự ghép lại theo cách khác nhau**: send guard, assistant-delta gate, tool-output gate, run-summary gate, activity gate, inline panel, composer mode, nút Send-vs-Stop. Nay một module sở hữu câu trả lời (`IsGuarded`, `ShowsStopAffordance`, `IsSessionBusy`, `Reason`) và view chỉ còn một chỗ đọc state controller (`SnapshotRunActivity`). Kèm 21 test hành vi, trong đó có bất biến "run của session khác không tính cho session này" và "reason nêu đúng quyết định user đang được hỏi" (approval > trust > cancel).
- **fix(gui)**: Hai lỗ hổng session-binding đi kèm việc hợp nhất trên — (a) nút Send-vs-Stop đọc thẳng `controller.CanCancel` không kiểm tra session, nên một run đang chờ phê duyệt ở **chat khác** làm nút Send của chat hiện tại thành Stop; (b) ba cổng stream (`ApplyAgentRunSummary`, `ApplyAgentToolOutput`, và transition busy→idle của `UpdateAgentInlineState`) chỉ kiểm `IsBusy`, nên frame của session trước vẫn được vẽ vào chat mới trong lúc controller teardown. Cả hai nay đi qua cùng policy và đều session-bound.
- **refactor(gui)**: Hai mảnh logic cuối rút khỏi `ChatView` — (a) bảng mã lỗi khởi động → câu chữ (7 nhánh: `invalid_workspace`, `workspace_busy`, `preset_mismatch`/`preset_version_conflict`, `session_create_failed`, `session_not_found`/`invalid_session_id`, `unauthorized`, `agent_store_unavailable`/`harness_store_unavailable`) chuyển vào `AgentFailurePresentation.RenderStartFailure`, cùng chỗ với các mapping code→copy khác, nên mọi nhánh được assert thay vì đọc; mã lạ vẫn hiện tên mã (handle duy nhất của support) và message từ server chỉ lặp khi nó thêm thông tin. (b) Tổng hợp số đo context meter (ký tự/ảnh/token report lớn nhất) chuyển vào `AgentContextMeterPolicy.Measure` + `MaxReportedTokens`, kèm bất biến "report sau nhỏ hơn không được kéo meter xuống". Kèm 15 test hành vi. Sau vòng này `ChatView.xaml.cs` không còn `Regex`, không parse/format ngày, không `switch` trên mã nghiệp vụ.
- **refactor(gui)**: Rút state composer khỏi `ChatView` thành `ComposerDraftStore` — quy tắc "gõ dở rồi chuyển session thì quay lại còn nguyên", "ô rỗng nghĩa là không có draft" (nên `HasDraft` không nói dối), "khoảng trắng vẫn giữ vì user gõ có chủ ý", và `Move` khi backend thay session cũ. Trước đây là `Dictionary` private với save/restore cài xen vào đường chuyển session nên chỉ kiểm chứng được bằng tay. Kèm 9 test hành vi; đồng thời chuyển nốt test source-contract `Restoring_a_draft_is_scoped_per_session` (grep `_composerDraftBySession`) sang khẳng định view dùng store chứ không giữ map riêng.
- **test(broker)**: `Skill_start_emits_bounded_events_and_one_result` tự giải thích khi fail — thay `Assert.NotEmpty(steps)` (fail trước và che mất nguyên nhân) bằng assertion trên `status` kèm `error_code`/`state`/`step_count`/`safe_summary` do chính Broker trả về, nên lần sau phân biệt được ngay "run bị cancel do hết hạn 5s trên máy tải nặng" với "skill fail thật". Đây là flake ~1/25 chỉ xuất hiện khi chạy full suite.
- **refactor(gui)**: Tách `AgentApprovalPanelControl` khỏi god-class `ChatView` — surface thứ hai có XAML riêng: sở hữu prompt phê duyệt (tiêu đề, summary, khối lệnh terminal, hai nút quyết định) và **báo quyết định qua event** `DecisionRequested(AgentApprovalDecidedEventArgs)` thay vì tự gọi controller, nên prompt không thể mọc transport riêng. `ChatView` vẫn quyết định khi nào hiện và nội dung hiện gì (qua `AgentApprovalSummaryPresentation` + `AgentApprovalPresentation`), rồi chỉ gọi `Show`/`Hide`/`SetDecisionEnabled`/`FocusDecision`; `OnAgentApproveClick`/`OnAgentDenyClick` gộp thành một handler. `ChatView.xaml` 1056 → 953 dòng, `ChatView.xaml.cs` 3790 → 3766 dòng. Kiểm chứng end-to-end: build 12/12 (`Published 2 control XAML files`), full matrix 12/12 (3.099 pass), và **khởi chạy app thật** xác nhận cửa sổ render 1424×781 cùng 4 process sống.
- **refactor(gui)**: Tách `TerminalPanelControl` khỏi god-class `ChatView` — control đầu tiên có XAML riêng, sở hữu panel/scroll host/nút Clear/Hiện-Ẩn, danh sách block và trạng thái collapse; `TerminalBlocks`, `_lastTerminalToolLabel`, `_terminalCollapsed` và 5 handler rời khỏi view. `ChatView.xaml` 1099 → 1056 dòng, `ChatView.xaml.cs` 3839 → 3790 dòng. Kiểm chứng end-to-end: build 12/12, 521 test GUI xanh, và **khởi chạy app thật** để xác nhận cửa sổ render (`Ru — Conversational Runtime`, 1424×781, visible) cùng backend/worker/broker sống — đây là bước bắt được lỗi publish `.xbf` ở trên.
- **refactor(gui)**: Slice thứ năm của god-class `ChatView` — `TerminalBlockListPolicy` sở hữu việc quản lý danh sách block của terminal panel: ghép chunk vào block theo execution id (nên hai lệnh chạy song song không trộn output vào nhau), nhãn fallback khi tool chưa được đặt tên, và cách evict khi vượt cap. Hằng số cap (`MaximumBlocks = 5`) và module đếm evict giờ ở một chỗ; view chỉ còn áp dụng. Kèm 13 test hành vi, trong đó có test mô phỏng vòng add-then-trim qua 40 block để chứng minh danh sách không bao giờ vượt cap.
- **refactor(gui)**: Slice thứ ba và tư của god-class `ChatView` — (a) `SessionHistoryProjection` sở hữu 3 quy tắc của transcript reload: strip display marker khỏi text trợ lý (chỉ trợ lý — user gõ marker vẫn hiện nguyên), tool envelope không bao giờ render thành prose, và live activity row chỉ gắn vào assistant cuối khi nó là message cuối cùng; kèm `ChatDisplayMarkers` làm chủ sở hữu regex marker (trước là const private trong view). (b) `ReloadSessionHistoryAsync` gọi projection thay vì tự normalize + tự quyết định. (c) Phép tính context meter tách thành `AgentContextMeterPolicy` (nguồn nào quyết định `UsedTokens`, share %, ngưỡng warning/danger, `Measure` cho ký tự/ảnh). (d) Cây quyết định panel Agent inline tách thành `AgentInlinePanelPolicy`. Kèm 59 test hành vi cho các policy mới. Phát hiện và xoá field chết `_agentActivityVisible` (sau khi tách chỉ còn được ghi, không đọc).
- **refactor(gui)**: Hai slice tiếp theo của god-class `ChatView` — (a) tách cây quyết định của panel Agent inline thành `AgentInlinePanelPolicy` (`AgentInlinePanelInput` → `AgentInlinePanelState`), nên "khi nào panel hiện, khi nào approval block hiện, khi nào auto-grant workspace trust, khi nào status text bị xoá" giờ assert được trực tiếp thay vì phải đọc thân `UpdateAgentInlineState`; `ChatView` chỉ còn chiếu controller rồi gán vào control. (b) tách phép tính context meter thành `AgentContextMeterPolicy` (nguồn nào quyết định `UsedTokens`, share %, ngưỡng `WarningThresholdPercent`/`DangerThresholdPercent`, `Measure` cho ký tự/ảnh), view chỉ còn tra brush theo `Severity`. Kèm 36 test hành vi cho 2 policy. Phát hiện và xoá field chết `_agentActivityVisible` (sau khi tách chỉ còn được ghi, không đọc).
- **test(gui)**: Chuyển nốt `AgentActivityUiSourceContractTests` (file source-contract cuối cùng) sang test hành vi — feed nằm trong scroll host của transcript, template trợ lý render feed **trên** `MarkdownBlock` theo document order, template chỉ bind state/metadata an toàn (`IsRunning`/`IsCompleted`/`IsFailed`/`IsWaiting`/`MetadataText`) và có live region Polite, `AgentActivityItem` không có property nào chở payload/reasoning thô, cờ lifecycle bám đúng wire state với glyph riêng cho từng state, `SettleInterruptedRun` dừng row đang chạy, `Detail`/`IsEditPreview` loại trừ nhau (kèm ca edit đã xong thì hiện lại detail), và `TerminalOutputBlock` **bị ép vượt ngân sách để chứng minh nó cắt đúng** (`MaximumCharacters`/`MaximumLines` + `… output truncated`). Sửa thêm 2 bug trong chính test: `Binds` phải đọc giá trị `{x:Bind Member}` (attribute tên là `Bind`, không phải tên property) và `x:Key` phải đọc trực tiếp vì `AttributeValue` cố ý bỏ qua namespace `x:`.
- **test(gui)**: Chuyển `AgentSessionUiSourceContractTests` sang assert trên cây XAML — thay 60 phép so khớp chuỗi và so sánh index bằng `GuiSource`: `AgentModeButton` (visibility/automation/label con), thứ tự cột composer dựa trên **column thật + document order** thay vì grep, quan hệ cha-con `ReadingColumn`/`ContentGrid`/`ChatListView`/`InputContainer` (composer nằm ngoài vùng scroll), và preset chỉ có tag `standard`/`trusted` (không `full_access`). Sửa luôn một bug trong helper `GuiSource.AttributeValue`: nó khớp `x:Name` khi tra `AutomationProperties.Name`, và khớp `AutomationProperties.AutomationId` khi tra `AutomationId` — nay bỏ qua namespace `x:` và khớp theo segment sau dấu chấm cuối. Thêm `IsDescendantOf`/`DocumentOrder`/`Require` vào helper.
- **refactor(gui)**: Slice tiếp theo của god-class `ChatView` — tách `RenderApprovalSummary`/`BoundedDisplay` thành `AgentApprovalSummaryPresentation` (hằng số mã lý do, `MappedReasonCodes`, `Render`, `Bounded`), theo đúng pattern slice đã có (`ChatAttachmentPolicy` ghi "slice 1", `UiTiming` ghi "slice 3"); `ChatView` chỉ còn uỷ quyền. Kèm 14 test hành vi cho surface approval.
- **test(gui)**: Chuyển tiếp 2 file source-contract — `VisualPolishContractTests` nay đọc **giá trị** spacing/margin/foreground từ markup và assert chúng thuộc tập giá trị được duyệt (thay vì grep `Spacing="20"`), thêm test AA cho `RuInkColor`/`RuMutedColor` trên cả 2 theme và test khẳng định vòng lặp trang trí (Welcome/Meteor/BackgroundPaths) **có** tôn trọng `AnimationsEnabled` trong khi wave activity thì không; `AgentApprovalUiContractTests` nay chạy copy của cả 6 mã lý do approval qua policy thật, khẳng định tập mã khớp với ask reason của Broker, mã lạ vẫn hiển thị (không bị thay bằng câu chung), summary từ wire bị chặn phình (collapse newline + cắt 64 ký tự), `LiveSetting=Polite` nằm trên summary, preset chỉ có `standard`/`trusted`, và approve/deny/cancel đi qua `AgentRunController`. GUI 413 → 448 test.
- **test(gui)**: Chuyển tiếp 3 file source-contract sang test hành vi — `AgentHarnessUiAutomationSourceContractTests` nay assert **allowlist scenario như dữ liệu** (mọi entry phải là `agent-*`, không có prefix media/mode) thay vì `DoesNotContain` 8 tên method, kèm quét toàn project harness cho tên control đã nghỉ hưu; `DiagnosticsViewContractTests` dùng `EmojiPolicy` chung, và khẳng định batching bằng hành vi thật của `BatchObservableCollection.ReplaceAll` (một notification cho cả batch) + reflection xác nhận view không có method đọc/ghi file; `AgentRunSummaryUiContractTests` kiểm tra **hình dạng public của `AgentRunSummaryItem`** (không property nào chở command/arguments/diff/stdout/stderr/payload) + `IsFailure`/`IsCancelled` theo status + verified/unverified khác nhau ở cả text lẫn glyph + panel/button cũ không còn trong cây XAML. Thêm `EmojiPolicy` dùng chung (khử trùng lặp giữa 2 file test). GUI 413 → 436 test.
- **test(gui)**: Chuyển test source-contract sang test hành vi — thêm `GuiSource` (đọc XAML bằng `XDocument`,
  `NamedElements`, khớp attribute theo local name nên `Grid.RowSpan`/`Canvas.ZIndex` không còn bị bỏ sót) và viết lại 5
  file: `ChatViewNoEmojiContractTests` (assert trên attribute hiển thị của markup + literal trong code-behind thay vì
  quét mọi byte, thêm 2 test khẳng định dingbat U+2713/U+2717 vẫn bị policy chặn), `WelcomeOverlayContractTests` (element
  tree + `RowSpan`/`ZIndex` + public surface của control + hằng số canvas thật của `BackgroundPathsControl`),
  `ChatFollowContractTests` (bất biến thật giữa `UiTiming.ActivityMinHold > ActivityFlushBatch` và `WaveFrame < MinHold`,
  khoảng giá trị hợp lệ cho mọi polling interval, pill + automation id trong markup), `ChatViewTurnRoutingContractTests`
  (đọc `public-route-contract.json` khẳng định không có route chat thứ hai, surface `AgentRunController`, model
  delta/tool/activity không lộ raw frame, và các type transport chat cũ không còn trong assembly),
  `AssistantSegmentContractTests` (resource key + `ItemTemplateSelector` trong markup; hành vi
  `ShowLegacyText`/`ShowLegacyActivityFeed` chạy trên `ChatMessageItem` thật). GUI 413 → 426 test.
- **feat(gui)**: Thiết kế layout Settings sang dạng Popup Modal 2 cột phong cách Studio Minimalist theo cấu trúc ảnh mẫu — khi người dùng bấm nút Settings trên side panel hoặc nhấn phím tắt `Ctrl+2`, giao diện cài đặt hiển thị dưới dạng modal popup nổi giữa màn hình (`SettingsModalCard`, kích thước cố định `Width=880`, `Height=560`, bo góc 12px, chống phình to/nhỏ hay giật vị trí khi chuyển đổi giữa các Backend Provider) gồm:
  - Cột trái (Sidebar 200px): Danh mục `Settings` với mục `Models & Providers` được highlight bo góc, không chứa các thành phần giả lập, shortcut hay thẻ tài khoản thừa.
  - Cột phải: Khung cấu hình `Models & Providers` thực tế của hệ thống với header tiêu đề/phụ đề mô tả, badge `Auto-save`, nút đóng `✕` ở góc trên cùng bên phải (hỗ trợ `Esc` và click backdrop), chứa toàn bộ thiết lập Provider (OpenCode Zen, Kilo Gateway, OpenAI, Anthropic Claude, Custom OpenAI Server), các ô nhập API key an toàn, các nút Đăng xuất (`Sign Out`) và Endpoint tuỳ chỉnh.
- **style(gui)**: Bỏ icon kế bên tên hội thoại trong danh sách session sidebar (`SidebarSessionList`) — tiêu đề session hiển thị trực tiếp, thẳng hàng và thoáng đãng hơn theo theme Studio Minimalist.
- **perf(gui)**: Agent Activity real-time hơn — frame lẻ render ngay ở dispatcher turn kế tiếp thay vì chờ batch 80ms (burst vẫn gom batch), skip layout + scroll khi delta không đổi text, hoist `RuMutedBrush` lookup ra khỏi per-block wave tick (wave vẫn clock chung 40ms, hold 300ms giữ nguyên).
- **fix(gui)**: Bubble assistant render activities theo đúng thứ tự thời gian — prose/narration tới trước giữ nguyên phía trên, tool rows tới sau nằm dưới (segments xen kẽ thay vì feed cố định trên text); thứ tự survive reload qua offsets lưu cùng snapshot, copy/fork/rewind không đổi (vẫn xài Content nguyên).
- **style(gui)**: Polish copy + token nhẹ cho Agent Activity — snake_code rời headline (`Waiting to continue`/`Failed`, code xuống dòng metadata mờ), `Thought briefly`, chip duration (`1.2s`) cho completed rows, waiting in nghiêng (chữ amber rớt AA light theme nên không dùng).
- **feat(cli)**: Thiết kế lại tin nhắn người dùng và tích hợp timestamp vào thẳng message — Nâng cấp `BuildSubmitEcho` với tiền tố mũi tên cyan brand (`❯`), thân tin nhắn in đậm sắc nét, và timestamp tích hợp trực tiếp ở đuôi tin nhắn (` · HH:mm`) màu slate gray thanh lịch thay vì toàn bộ dòng bị mờ (dim); đồng thời loại bỏ phần header turn phân cách thời gian cũ (`◆ HH:mm` và `│`) trong `TuiTranscript.BeginTurn`, giúp giao diện hội thoại gọn gàng, liền mạch và thẩm mỹ hơn.
- **refactor(cli)**: Tối ưu bố cục TUI — Bỏ header tĩnh (`TuiHeader`) ở đỉnh màn hình, đưa workspace và preset lên viền trên của composer box (`TopLabel`), giữ model/provider ở viền dưới (`legend`), và chuyển dòng gợi ý phím tắt (`/ commands · ↑↓ history...`) xuống ngay phía dưới composer box; tự động dọn sạch dòng gợi ý khi submit prompt để không để lại rác trên transcript.
- **BREAKING(backend)**: Public Contract từng là 64 HTTP + 1 WS (`43 non-Agent + 20 /agent/v1/* + 1 POST /host/shutdown`) sau khi thêm `POST /settings/provider/remove`. Con số đó chỉ đúng ở thời điểm entry này; các đợt xoá media/voice/VTS sau đó đã rút gọn hợp đồng công khai xuống **37 HTTP + 0 WS** như `public-route-contract.json` của thời điểm đó (contract tiếp tục mở rộng trở lại 42 HTTP + 0 WS ở các entry sau). Headless `RU_MEDIA_SURFACES=0` phục vụ subset rút gọn (media routes unmapped), không phải full contract.
- **BREAKING(agent)**: `web_search`/`web_fetch` là tool độc lập, tách khỏi `read`; preset/session cũ liệt kê web dưới `read` cần cập nhật sang `WebToolIds`.
- **refactor(harness)**: `IModelContextLimitProvider` chuyển sang async — `MaxPromptTokensAsync(runId, cancellationToken)` thay cho `MaxPromptTokens`; `DynamicModelContextLimitProvider` await `ISettingsStore.ReadAsync` thay vì `.GetAwaiter().GetResult()` (bỏ sync-over-async trong preflight/compaction), tôn trọng cancellation thay vì nuốt `OperationCanceledException`, và giữ fallback 32k khi settings read lỗi.
- **refactor(broker)**: Xoá trạng thái "matcher invalid" không bao giờ xảy ra — `MatcherSpec.IsValid`, `PolicyRuleSpec.InvalidReason/IsValid`, `MatcherSpec.Always` và nhánh deny `matcher_invalid` bị gỡ bỏ; matcher sai cấu trúc vẫn fail-closed bằng `invalid_snapshot_rule` ngay khi bind snapshot (`CompileMatcher` throw trực tiếp qua `RequireWellFormed`).

### Removed
- **refactor(gui)**: Bỏ nút **Copy error** khỏi hàng activity. Nó ra đời để cứu mã máy khi hàng chỉ còn câu "Failed: …" — nhưng sau khi hàng tool giữ nguyên chữ của lúc chạy và lý do không còn nằm trên hàng nữa, nút này không còn mang gì của riêng hàng (nó chỉ copy `"<chữ của hàng> (<safe_code>)"`), tức nó là đường duy nhất còn kéo mã máy lên bề mặt trong khi chính hàng đã được quyết là không hiện lý do. Hệ quả đã biết và đã chọn: với hàng tool lỗi, mã máy giờ chỉ còn trong durable event stream, không còn trên UI; hàng `Status`/`Thinking` vẫn hiển thị câu lý do như trước. Xoá kèm `OnCopyActivityErrorClick`, một `RowDefinition` không còn ai dùng trong template, và contract test đổi từ "nút phải có mặt" thành "không có nút nào".
- **chore(benchmark)**: Gỡ hướng đo độ trễ — `scripts/benchmark_backend.py` (đo round-trip `GET /settings`) và `docs/verification/logging-benchmark-2026-08-20.md` (gate độ trễ đo trên các đường pipeline media đã bị gỡ ngày 2026-09-13, nên nó không còn mô tả hệ thống nào cả). Độ trễ stream do provider và mạng quyết định, không phải thứ repo này kiểm soát; chỉ số có ý nghĩa với một agent desktop là chi phí tài nguyên. Dọn kèm 27 file gate lỗi thời trong `artifacts/aspnetcore/` (gitignored, có file 39 ngày tuổi từ thời media). `tests/test_harness_routes.py` không còn grep file benchmark đã xoá — nó khẳng định trực tiếp trên `public-route-contract.json` rằng các route đã nghỉ (`/chat`, `/voice`, `/vts`, `/observation`) và transport WebSocket không quay lại, tức là kiểm tra mạnh hơn và không phụ thuộc vào một consumer của contract.
- **BREAKING(tools,ci)**: Xoá native desktop overlay — plugin Spout2 (`tools/ru_desktop_overlay` + `scripts/build_ru_desktop_overlay.ps1` + `scripts/start_ru_desktop_overlay.ps1`) không còn nằm trong repo. `build.bat` bỏ stage plugin và mọi cờ `-WithOverlay`/`-WithPlugins`/`RU_WITH_OVERLAY` (còn 12 stage), CI bỏ job `native-overlay` cùng cache vcpkg, `stop_dev.bat`/`.gitignore`/`cleanup_policy`/`cleanup_inventory` bỏ tham chiếu overlay, và launcher/test release build cập nhật theo (bỏ 6 test overlay, giữ test thứ tự publish + cờ self-contained).
- **BREAKING(providers)**: Xoá hỗ trợ Ollama và LM Studio — hai provider này không còn nằm trong scope vận hành. Gỡ 2 nhánh khỏi `ProviderSelection`/aliases (`ollama`, `lmstudio`, `lm studio`), 4 field `ollama_model`/`ollama_url`/`lmstudio_model`/`lmstudio_url` khỏi `/settings` (đưa vào nhóm retired nên `settings.json` cũ tự dọn khi đọc/ghi), 2 nhóm khỏi model picker GUI (còn 5 nhóm: OpenCode Zen, Kilo Gateway, OpenAI, Anthropic, Custom OpenAI) và khỏi CLI `/backend` + runtime v1 settings; toàn bộ test liên quan cập nhật theo (RuBackend 751, Adapters 216, Worker 79, CLI 548, GUI 473).
- **BREAKING(backend,gui)**: Xoá toàn bộ hệ thống structured memory (lỗi thời, gây khó khăn khi phát triển) — gỡ module `RuBackend/Memory` (`MemoryService`, `SqliteMemoryRepository`, `MemoryPolicy`, `MemoryLearningQueue`, `MemoryEndpoints`), hai lớp projection trong Harness (`AgentMemoryContextProvider`, `AgentConversationMemoryProjector`), routes `GET/DELETE /memory` (public contract 64 → 62 HTTP), trường `DataPaths.MemoryDatabase`, settings `enable_self_learning`/`share_memory_with_cloud` (cùng hai toggle trong Settings), view `MemoryView` + `ApiService.Memory` trong GUI, và toàn bộ test/fixture/cleanup-policy gắn với memory. `docs/aspnetcore-route-matrix.md`, `CONTEXT.md`, `README`/`docs` liên quan đã cập nhật theo hợp đồng 62 HTTP + 1 WS.
- **BREAKING(backend,runtime,worker)**: Xoá toàn bộ bề mặt VTube Studio và screen observation — repo chỉ còn coding
  core, media/device là plugin theo máy nên code không còn ở đây. Gỡ 11 route `/vts/*` + 8 route `/observation/*` khỏi
  `Program.cs`/`PublicHostServiceRegistration`, 8 file adapter VTS
  (`VtubeStudioCatalog/Client/MotionConfig/TokenStore/RuntimeRequestHandler/ClientOptions/ProviderException/WebSocketTransport`)
  và 6 file observation (`GeminiVisionOptions/Provider`, `VisionObservationParser`, `ObservationControlRequestHandler`,
  `ObservationRuntimeRequestHandler`, `ObservationProviderException`), `VtsContracts`/`ObservationContracts` (tách
  `RuntimeSettingsSnapshot`/`VoiceSettingsSnapshot` sang `RuntimeSettingsContracts`), nhánh `vts.catalog`/`vts.action`
  trong Worker v1 + `IVtsProtocolClient`/`LoopbackWorkerClient`/`WorkerMessageTypes`/`WorkerConnection`/`WorkerModels`;
  `IAgentVtsClient` + `WorkerAgentVtsClient` biến mất nên `AgentReplyPolicy` không còn fetch catalog
  (`AgentReplyPresentation` chỉ còn visible text + emotion) và `MetadataPolicy.SplitReply` bỏ tham số catalog;
  diagnostics bỏ route family `http.vts`/`http.observation`. Fixtures về **43 HTTP + 1 WS**
  (`public-route-contract.json`, `runtime-route-contract.json`, `harness/routes.py`, `check_aspnetcore_route_matrix.py`);
  .NET matrix 13 project **3.109 pass**, python **307 pass**, build 12/12 (commit `1ebbefe8`).
- **BREAKING(runtime,worker,backend,python)**: Xoá voice/STT, OmniVoice và device worker v1 — gỡ `src/ru_runtime`
  (voice/speech/OmniVoice server + mirror persistence/policy/system), script benchmark/thiết lập OmniVoice + test tương
  ứng, adapter `Audio/*` (9 file) + `Speech/*` (4 file),
  `ManagedRuntimeSettingsService`/`ManagedRuntimeStatusRequestHandler`/`PrivateRuntimeRequestRouter`, contracts
  voice/speech/OmniVoice + `RuntimeLeaseCoordinator`, và cả project `RuAgent.Runtime.Core`; managed Worker giờ chỉ phục
  vụ `/worker/v2` (một listener, bỏ `/worker/v1`); backend bỏ `/voice/*`, `/voice/stream`, `/voice/transcribe` và toàn bộ
  device-worker client stack (`LoopbackWorkerClient`, `WorkerConnection`, `WorkerEnvelope`, `WorkerMessageTypes`,
  `WorkerModels`, `IRuntimeWorkerClient`, `RuntimeEndpointRelay`) — `GET /status` nay đọc trực tiếp host settings
  (`backend` = backend đang chọn) và `POST /settings` không còn push runtime; settings retire nhóm
  `voice_*`/`auto_*`/`subtitle_*` + credential `gemini_vision_api_key`; diagnostics bỏ `.voice`/`.stt` +
  `http.voice`/`http.stt`; prompt `runtime_context` chỉ còn `mood`/`hardware`/`references`; `pyproject.toml` thành
  tooling-only (bỏ extra `[voice]` + `mypy`, extra `[tooling]` giữ `httpx`), CI bỏ gate voice extra/mypy; fixture về **37
  HTTP + 0 WS**. .NET matrix (12 project) **2.971 pass**, python **121 pass**, build 12/12, smoke cô lập trên bản publish
  (`/status` 200, `/voice|/vts|/observation` 405, shutdown đóng tree <10 ms) (commit `0648ca6c`).
- **BREAKING(gui,client)**: Xoá voice/STT và subtitle khỏi app WinUI — xoá 20 service (VoicePlaybackService, VoiceStreamClient, VoiceConversationService, VoiceTurnCaptureService, VoiceActivityDetector, subtitle overlay/layout/presenter, playback devices, PCM/WAV encoder), `VoiceView` + nav/shortcut, `SubtitleOverlayWindow`, `VoiceModels`; ChatView bỏ nút mic, dòng trạng thái voice, `AgentTurnSource` và gợi ý "Talk with Ru" (composer chỉ còn attach/agent/send); shell bỏ route voice + wiring subtitle; settings DTO bỏ field voice/subtitle; diagnostics bỏ stage `gui_voice_capture`; harness allowlist chỉ còn `agent.*`, descriptor bỏ `voice_mode`, scenario chỉ còn `agent-*` (+ session-replace kiểm transcript reset); `PublicHostSession` bỏ helper websocket voice. GUI tests **347 pass**, live GUI smoke trên bản publish (`/status` + `/models` 200, route media 405) (commit `3133f9ac`).

### Security
- **sec(paths)**: Gia cố `CanonicalPathResolver` chặn triệt để luồng dữ liệu thay thế Alternate Data Streams (ADS `file:stream:$DATA`) trên Windows đối với cả đường dẫn thông thường lẫn đường dẫn dài có tiền tố `\\?\`.
- **sec(terminal)**: Gia cố `CanonicalCommandIntent.FinalPathResolver` chuẩn hóa đường dẫn tuyệt đối đầy đủ và từ chối các đường dẫn chứa ký tự null byte (`\0`).
- **sec(terminal)**: Bổ sung `doas`, `pkexec`, `/prompt` vào danh sách lệnh shell nguy hiểm và cấm tương tác trong `CommandIntentResolver`.
- **sec(web)**: Chặn toàn diện các dải địa chỉ IPv6 đặc biệt và translation bypass (RFC 6052 `64:ff9b::/96`, RFC 3056 `2002::/16`, RFC 6666 `100::/64`, RFC 7343 `2001:10::/28`) trong bộ lọc chống SSRF của `WebPolicy`.

### Performance
- **perf(terminal)**: Thay thế `Encoding.UTF8.GetBytes` bằng `Encoding.UTF8.GetByteCount` trong `StreamingProcessRunner.AppendBoundedAsync`, loại bỏ việc cấp phát mảng byte[] rác cho mỗi chunk stream của tiến trình con.
- **perf(terminal)**: Tối ưu hóa `HeadTailOutputBuffer.Append` sang zero-allocation:
  - Dùng index slice trực tiếp thay cho substring `text[taken..]`.
  - Duyệt các đoạn bộ nhớ chunk `_tail.GetChunks()` với `ReadOnlySpan<char>` để đếm byte UTF-8 bị cắt tỉa mà không cấp phát chuỗi trung gian `_tail.ToString(0, excess)`.
- **perf(voice)**: Chuyển biểu thức chính quy cắt câu `_SENTENCE_BREAK_RE` trong `src/ru_runtime/voice/chunks.py` ra hằng số cấp module, tránh biên dịch lại Regex mỗi khi gọi hàm `split_tts_chunks`.
