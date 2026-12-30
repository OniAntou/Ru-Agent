# Agent tools and truthful execution

This document is the operating contract for Ru's in-process tool authority,
session policy and headless Agent surfaces, updated 2026-12-22. It is also
embedded read-only as the `agent-tools` document returned by the `help` tool.
It distinguishes a Broker binding that can execute from a capability the model
is actually allowed to select. Those states are not interchangeable.

This page owns the operating permission matrix; the executable source is the
[Protocol policy catalog](../../backend-dotnet/RuAgent.Protocol/Harness/AgentPolicyProfileContracts.cs).
Other guides link here instead of maintaining a separate preset matrix.

This checkpoint includes declarative Skills, bounded headless terminal execution
(`powershell` and `run_process`), session rewind and dynamic model context
compaction. MCP servers the user
declares in `~/.ru/mcp.json` are reached through one `mcp` tool (see
[MCP servers](#mcp-servers)); connector libraries are not advertised Agent tools.

## Tool reference

This table is the short index of the 37 model-visible definitions. A tool appears
in a run only when its profile, role and pin make it available; the sections below
own the exact authority, approval, paging and failure rules.

| Tool | Purpose | Key arguments |
| --- | --- | --- |
| `read` | Read one workspace file: text bytes, PDF/Office text, or an image when the model accepts images. | `path`; optional `offset`, `limit`, `pages` |
| `list` | List one existing directory with entry metadata. | `path`; optional `max_entries` (default 512) |
| `help` | Search or read Ru's five bundled offline documents. Never reads workspace files. | optional `query`, `doc_id`, `section`, `max_results` (at least one selector) |
| `todo_write` | Replace the session task list; use it to plan and show progress. | `todos` (complete list; `content`, `status`) |
| `grep` | Search workspace file contents with glob filter, regex, context lines and paged modes. | `query`; optional `path`, `file_glob`, `is_regex`, `case_sensitive`, `context_lines`, `output_mode`, `offset`, `max_results` |
| `glob` | Find workspace files by name/path pattern. | `pattern`; optional `path`, `max_results` |
| `web_search` | Public web search; snippets are previews, fetch sources before relying on them. | `query`; optional `max_results` |
| `web_fetch` | Fetch one public URL as readable bounded text; page with `offset`. | `url`; optional `offset`, `limit` |
| `skill` | Search skill metadata or load a named `SKILL.md` (untrusted guidance). | optional `name`, `query`, `expected_revision`, `expected_body_sha256` |
| `ask_user` | Ask the user the one question only they can answer; the run parks for the reply. | `question`; optional `options` |
| `mcp` | List the user's MCP servers/tools or call one MCP tool. | `op` (`list_servers`, `list_tools`, `call`); optional `server`, `tool`, `arguments` |
| `computer` | Operate desktop apps in the background: inspect, click, type, wait, batch; not for websites. | `action` plus action-specific fields |
| `agent_spawn` | Delegate a focused task to a new child; private workspace copy by default, or the parent workspace with `workspace=shared`; optional chat-unique `name`. | `task`; optional `workspace`, `name`, `model`, `provider_id`, `profile`, `context` |
| `agent_send` | Message an owned child, or (v5) the lead or a sibling; accepts an id or a name. | `agent_id`, `message` |
| `agent_wait` | Wait for owned children without polling model calls; accepts ids or names and wakes early for child mail. | `agent_ids`; optional `timeout_ms` |
| `agent_cancel` | Cancel an owned or earlier-turn detached child and its active execution; accepts an id or a name. | `agent_id` |
| `agent_apply` | Apply one subagent result's file changes through guarded mutations; accepts an id or a name. | `agent_id`, `result_version` |
| `agent_list` | Read-only, paged view of owned children plus detached children of other turns in the chat (a child caller sees its creating root's family and those other chat-scoped detached children): names, states, usage, results, apply status, follow-ups, workspace and ownership; `next_cursor` is null on the last page. | optional `cursor`, `limit` |
| `run_code` | Run bounded synchronous JavaScript that calls the tool SDK and returns selected JSON. | `code`; optional `timeout_ms` |
| `apply_patch` | Apply a bounded unified diff to workspace files. | `patch` |
| `read_file` | Read line-addressed text from one workspace file (up to 1,000 lines per call). | `path`; optional `start_line`, `line_count` |
| `write_file` | Create a file or deliberately overwrite one after reading it. | `path`, `content`; optional `overwrite` |
| `edit_file` | Replace exact strings in one file; no fuzzy matching. | `path`, `edits` (`old_string`, `new_string`, optional `expected_occurrences`) |
| `file_delete` | Delete one workspace file through the reversible mutation log. | `path` |
| `file_restore` | Restore a previous file change by recovery id. | `recovery_id` |
| `powershell` | Run Windows PowerShell 5.1 command text in the workspace; use for pipelines/redirection. | `script`; optional working directory, timeout, background, network/purpose fields |
| `run_process` | Run one executable with literal argv (no shell parsing). | `executable`; optional `arguments`, working directory, timeout, background, purpose fields |
| `terminal_read` | Read or wait on retained output of a background task. | `execution_id`; optional `offset`, `limit`, `wait_ms` |
| `terminal_stop` | Stop a running terminal task by execution id. | `execution_id` |
| `advisor` | Consult the configured advisor; advertised only when the run is pinned for it. | optional `model`, `effort` (only values the user named) |
| `browser` | Drive the locked-down browser: open, snapshots, click/type, evaluate, screenshots, batch. | `action` plus action-specific fields |
| `goal` | Set, complete or clear the one durable session goal. | `action` (`set`, `complete`, `clear`); `objective` for `set` |
| `present` | Show the user a workspace file as a presented artifact. | `path`; optional `description` |
| `team_task_create` | Create an unowned pending task on the chat's shared task board (idempotent per tool call). | `subject`; optional `description`, `blocked_by`, `write_scopes`, `required_access` |
| `team_task_list` | List active shared tasks with revision, owner, blockers, readiness and advisory scope warnings; returns `{tasks, total, next_cursor}` with `next_cursor` null on the last page and `total` counted before paging. | optional `status`, `owner` (id, name or `lead`), `unowned`, `ready`, `cursor`, `limit` |
| `team_task_get` | Read one shared task's latest snapshot. | `task_id` |
| `team_task_update` | Compare-and-set a shared task: claim, release, edit, set dependencies, complete, reopen, reassign or delete. | `task_id`, `expected_revision`, `change`; optional `subject`, `description`, `blocked_by`, `write_scopes`, `owner` |

### Reading bundled documentation with `help`

`help` searches the five documents embedded in the Host: `ru-overview`,
`architecture`, `runtime`, `agent-tools` (this document) and `provider-catalog`.
It reads only that snapshot and never workspace files or the network.

- Pass `query` (1–256 characters) for ranked heading/body matches and excerpts.
- Add `doc_id` to restrict results to one embedded document.
- Pass `section` (1–160 characters) to match a heading: its full path, its final
  segment after `>`, or a partial heading. Matching sections return their full
  text in `content`; a `query` that exactly matches a heading also includes it.
- With only `doc_id`, results are that document's opening sections with full
  content. With neither `query` nor `section`, `doc_id` is required.
- `max_results` is 1–5 (default 3). `excerpt` is at most 2,000 characters;
  `truncated` is true when more matches exist, an excerpt was shortened, or the
  64 KiB output bound removed trailing results. Every result carries `doc_id`,
  `title`, `section` and `excerpt`; full-section results add `content`.

Example calls: `{"query":"approval reasons"}`,
`{"doc_id":"agent-tools","section":"Session goal"}`,
`{"doc_id":"runtime"}`.

## Coding profiles

New runs use `coding_v5` (37 definitions): the `coding_v4` inventory plus read-only
`agent_list` and child-to-lead/sibling messaging ([ADR 0043](../adr/0043-single-default-coding-profile.md),
[ADR 0075](../adr/0075-level-2-subagent-flexibility.md)). `coding_v4` (36) is the
previous supported profile: it added the four shared task-board tools
(`team_task_create`, `team_task_list`, `team_task_get`, `team_task_update`) to the
`coding_v3` inventory. `coding_v3` (32) and the minimal `coding_v2` (30) stay supported
for pinned runs. `patch_v2` and `coding_code_v1` are retired. Runs already pinned to an
older inventory keep it, so an existing run never gains `team_task_*`, `agent_list` or
child messaging. Changing the Host setting does not alter an existing run. Set
`RU_AGENT_TOOL_PROFILE=coding_v2|coding_v3|coding_v4|coding_v5` in a dedicated Host
process to choose the profile for new runs. Persisted provider selections must
include a valid profile pin: a missing pin fails as `tool_profile_required`, and
an explicit retired or unknown profile fails as `tool_profile_invalid`. Run
status reports the actual `tool_profile`. A profile changes tool presentation,
never permissions.

- **`coding_v5`** (current): adds `agent_list` (ordinal 17; `run_code` moves to 18 and
  `apply_patch` to 19) and lets children `agent_send` the lead or a sibling and list their
  family; `agent_spawn`, `agent_wait`, `agent_cancel` and `agent_apply` stay root-only.
- **`coding_v4`** (previous): keeps `agent_send` and `team_task_*` for the root, has **no**
  `agent_list`; a v4 child receives **no** `agent_*` collaboration tool at all (no
  `agent_send`, no `agent_list`).
- **`coding_v3` / `coding_v2`**: neither the task board nor `agent_list`.

Use `write_file` to create, `edit_file` with an `edits` array to modify an existing
file atomically, or `apply_patch` for unified diffs across several files. Keep
replacements exact and disjoint. Patch paths must remain inside the run workspace;
all targets are checked, and patch approval is one-time. One model tool call's argument
JSON is bounded to 1 MiB end to end; each text field (`content`, `old_string`,
`new_string`, `patch`) has a 983,040-character schema bound
(`AgentToolArgumentLimits.MaximumContentChars`), so an ASCII-heavy write or edit can
use nearly the whole bound. A call whose total encoded arguments would exceed 1 MiB,
or whose content or batch exceeds the bounds, must be split across calls; an oversized
call is rejected as non-retryable, model-repairable `model_tool_call_invalid` with a
shorten/split hint, and a schema-breaching field is refused by argument diagnostics
with the same guidance. For Windows command text
use `powershell` with `script`; for literal argv use `run_process`. Read retained
output with `terminal_read` and stop a background task with `terminal_stop`.
These operations retain terminal lifetime/output/process-tree bounds.

Prefer `read_file` with 1-based `start_line` and `line_count`; continue at
`next_line` (also updated when model context shortens the page). Use `read` for
images, files above the 4 MiB line snapshot cap, and exceptionally long lines.
Do not reinterpret line cursors as byte offsets. Both surfaces preserve Unicode.

### Programmatic coding calls

The profiles from `coding_v3` on include `run_code` and unified patches in the explicit
coding surface; a coding child may also call `run_code` in its workspace under the same
role allowlist and policy ceiling (ADR 0075). Supply a synchronous JavaScript function
body in `code`, for example:

```javascript
const page = tools.read_file({path: 'src/example.cs', start_line: 1, line_count: 100});
return {status: page.status, preview: page.output.content};
```

The SDK exposes only the coding tools listed in `run_code`'s schema description.
Each returns `{status, output, error_code}`. Use normal JavaScript loops and
filtering, then `return` the selected JSON. There is no async/Promise contract,
CLR access, module loader, direct filesystem/network API, clock or randomness.
Dynamic compilation (`eval`/`Function`) and generator syntax are unavailable;
async syntax is rejected before evaluation, including unawaited functions.
Image reads require a direct `read` call. Oversized nested output stops with
`program_tool_output_limit`; inspect the tool directly instead of rerunning
expensive commands to recover output.

`tools.parallel([{tool: 'read_file', arguments: {path: 'a'}}, …])` runs up to
eight read-only calls (`read`, `read_file`, `list`, `grep`, `glob`) concurrently
and returns results in input order. It remains a synchronous SDK call; mutations
and terminal operations cannot enter a batch. The batch shares the normal call
budget and reserves all members atomically before dispatch.

Limits: 64 KiB source, 128 total calls, 1 MiB selected result or batch result, 2 MiB trace,
100,000 statements, recursion depth 64, 32 MiB interpreter allocation and 250 ms
computation per replay. The regex timeout is 50 ms. `timeout_ms` defaults to
30 seconds and cannot exceed 120 seconds; at most two programs run per authority.
These constraints do not confine Windows terminal processes at the OS level.

Every nested call uses the current run's normal Broker policy. An operation that
requires approval stops with `program_requires_direct_call`; propose the exact
standalone operation from `blocked_call` to use the normal approval UI. Its
arguments are omitted by name above 16 KiB. Program code approvals are
one-time and cannot become remembered path/argv rules.

Prepared intent is stored before the dispatch marker and a receipt afterwards.
A replay uses stored, redacted receipts. Prepared-only calls can resume; a dispatch
marker without a receipt blocks repetition, as do changed source/policy/SDK pins.
Indexed batch receipts preserve original positions, including partial failures.
Interrupted effects can require reconciliation and workspace
inspection. Nested calls count against the shared 256-tool-call budget window.
An unresolved program trace blocks verified completion; a new run does not clear
the journal or authorize repeating it. If the effects cannot be established,
report `[BLOCKED]` and start a fresh run after inspecting the workspace.
The root's displayed model-tool counter still counts model-visible calls;
the shared family counters also count nested calls and have no ceiling. A full window opens the next one automatically.

The full trace remains encrypted audit/completion evidence. Provider context
always receives selected results without the trace, including when the response
would fit. Filtering cannot hide failed required checks, and a nested structured
source edit requires a later declared check (ADR 0039). See [ADR 0028](../adr/0028-bounded-programmatic-coding-tools.md).

### Shared task board

`coding_v4` and the current `coding_v5` also carry the four `team_task_*` tools for the
chat's durable shared task board ([Shared task board](subagents.md#shared-task-board),
[ADR 0075](../adr/0075-level-2-subagent-flexibility.md)). Both the root and its coding or
review children receive them; runs pinned to `coding_v3`, `coding_v2` or earlier never do. `team_task_create` is idempotent per tool call, every
`team_task_update` carries `expected_revision`, and the Host validates the dependency graph,
owner-or-Lead authorization, role-aware `workspace_write` access and advisory write-scope
overlap on each mutation. The tools are admitted as native subagent controls through the
same exact callback as `agent_*`; the Host owns the task table, so no Broker executor
runs them. Task state is coordination metadata only: it never grants execution authority,
wakes an agent, applies a result or counts as verification evidence. See
[Shared task board](subagents.md#shared-task-board). The user reads the same board through
`GET /agent/v1/runs/{runId}/subagents/tasks` and the
WinUI **Shared work** panel; `run_state` carries no task count.

### Subagent collaboration: names, `agent_list` and messaging

`coding_v5` adds read-only `agent_list` (schema `{cursor, limit}`, no required arguments;
output `{root_run_id, root_status, total, next_cursor, agents}` with the full `SubagentSummary`
rows and `next_cursor: null` on the last page) and direction-neutral `agent_send`. A root or child can address an agent by its id or
its chat-unique immutable `name` (`agent_spawn.name`, lowercase `^[a-z][a-z0-9-]{0,31}$`;
omitted names become `agent-1`, `agent-2`, …; `lead`, `root` and `tasks` are reserved and a name is
resolved to an id before authorization). `agent_send` lets a child message the lead
(`agent_id` `lead`, `root` or its creating root's run id) or a sibling in the same chat; the
sender is inferred from the live caller. Child-to-lead mail lands in the chat's lead inbox and
is delivered only to a live root at its next step boundary as typed `subagent_lead_messages`
JSON; it never starts a run or turn. `agent_wait` wakes early for pending lead mail and reports
`pending_lead_messages` without consuming it. A self-send fails `subagent_self_send_denied`; a
child's `agent_spawn`/`agent_wait`/`agent_cancel` fails `subagent_depth_denied`. See
[Names and addressing](subagents.md#names-and-addressing),
[agent_list](subagents.md#agent_list) and
[Messaging and the lead inbox](subagents.md#messaging-and-the-lead-inbox).

## Incomplete outcomes and model context

A final reply beginning `[BLOCKED]` reports an incomplete/partial outcome. The
Host strips that marker from durable assistant history and records a failed run
with the original tool error (or `model_reported_blocker`), so an honest blocker
report does not repeatedly consume recovery turns or masquerade as verified
success. Ordinary unsupported success claims after failed tools still receive
bounded recovery feedback. Approvals and protected paths are unchanged.

Native declarations carry full tool descriptions, schemas and argument examples;
the system prompt lists only each tool's purpose. Native history holds up to 4,096 messages / 32 MiB, with
128 Ki-character result pages; encoded prompt context has an 8 MiB cap and
128 KiB references fitted collectively. Broker tool output now has a 4 MiB ceiling; adapter-specific result, time and network bounds still apply. One model tool call's argument JSON is bounded to 1 MiB end to end
(`AgentToolArgumentLimits.MaximumArgumentBytes`); the write/edit/patch text fields
are capped at 983,040 characters (`AgentToolArgumentLimits.MaximumContentChars`),
the whole 1 MiB minus the 64 KiB envelope. An encoded call over 1 MiB is rejected as
a non-retryable, model-repairable `model_tool_call_invalid` with a shorten/split
recovery note, and a field over its schema cap is refused by argument diagnostics
with the same guidance; these are memory ceilings; exact
provider-token preflight and compaction decide how much fits the selected model.
Existing instruction files omitted for invalid encoding, size or containment
produce a safe source-ID/reason notice. Workspace guidance cannot override the
current user's explicit instructions or the system execution contract.

## Current capability matrix

Coding tools: `read`, `read_file`, `list`, `help`, `grep`, `glob`,
`write_file`, `edit_file`, `file_delete`, `file_restore`, `apply_patch`,
`powershell`, `run_process`, `terminal_read`, `terminal_stop`,
`web_search` and `web_fetch`. Profile and availability filters apply below.

The Protocol catalog contains 37 definitions; the Broker has 35 executable
bindings because `ask_user` and `advisor` are intercepted by the Host (the four
`team_task_*` tools are Host-orchestrated metadata admitted as native controls). Run-pinned
inventories contain 37 definitions in `coding_v5`, 36 in `coding_v4`, 32 in `coding_v3` and 30 in `coding_v2`,
before availability/role filtering. There is no selectable
legacy profile. The model-facing file mutation and terminal tools are
`write_file`, `edit_file`, `file_delete`, `file_restore`, `powershell`,
`run_process`, `terminal_read` and `terminal_stop`; `apply_patch` and `run_code`
are available in `coding_v3`, `coding_v4` and `coding_v5`. Internal adapter reuse does not expose a
retired tool identity. Persisted deny/ask matchers for old tool families remain
effective for policy preservation, but do not restore those tools as callable
identities. Profiles do not widen authority. `read` takes `path` with
optional `offset`/`limit` (source bytes, default 1 MiB, maximum 4 MiB) and reads
one file. A `.pdf` file returns bounded extracted text; optional `pages`
(`"1-10"`, at most 100 pages per call) selects a 1-based range, and a long
document read without it returns its first 10 pages plus the next range. Office
Open XML and OpenDocument files return text by part (paragraphs, rows or slides),
with `pages` as a part range. Legacy Office files fail as `document_unsupported`,
other binary files as `binary_file_unsupported` and non-UTF-8 text as
`invalid_utf8`; each failure names what the file is and the command that opens it
(see [Document reads](#document-reads)). A `.png`, `.jpg`, `.jpeg` or
`.webp` file is returned as an image when the run's model accepts image input
(see [Image reads](#image-reads)).
Returned JSON is fitted into 4 MiB, including escaping and metadata;
`offset + bytes_read` continues a truncated Broker page. The Host adjusts
`next_offset` to the visible page when model context clips it.
`list` takes `path` with optional
`max_entries` (1–2048, default 512); `help` takes optional `query` (1–256),
`doc_id` (one of the five embedded documents), `section` (1–160) and
`max_results` (1–5, default 3), requiring at least one of `query`, `doc_id` or
`section`; it searches the bundled offline documents and returns full `content`
for section lookups; `todo_write` replaces the
session task list (at most 64 rows of `content` plus a `status` of `pending`,
`in_progress` or `completed`) and touches neither disk nor network. For a coding
request with several explicit requirements, record each one as its own row before
editing, and mark it `completed` only after a check that exercises it passes. A failed
or unparseable call keeps the previous list.
`glob` takes `pattern`
(required) plus optional `path` and `max_results` (1–512, default 128) and returns
stable sorted relative paths without content access; `grep` takes `query`
(1–2048 chars, required) plus optional `path`, `file_glob`, `case_sensitive`
(default false), `is_regex` (default false), `max_results` (1–512, default
128), `offset` (0–1,000,000, default 0) for paging results,
`context_lines` (0–10, default 0) and `output_mode` (`content`, `files` or
`count`, default `content`). The result echoes the effective `output_mode`.
`content` returns bounded match locations with previews up to 512 characters;
with a positive `context_lines`, each match also carries `before` and `after`
arrays of up to that many neighbouring lines (each up to 512 characters), cut
short at the file's edges or when the scan is incomplete. Previews and context
lines count UTF-16 code units and never end inside a surrogate pair. Context
pages stop early when serialized results would exceed 3 MiB and return
`next_offset`, so every match stays reachable.
`files` returns each matching file's `path` once and `count` adds that file's
`count` of matching lines; both return one entry per file and page by file.
A `count` result cut short by the time or regex bound carries `partial: true`
and its `count` is a lower bound. A positive `context_lines` outside `content` fails as
`context_requires_content_mode`. In the Broker result the top-level `count` is
the number of entries on this page; a projected model view keeps that source
page count and reports its visible entries as `projection_visible_results`.
A `count` result's own `count` is its matching-line count.
The Broker also accepts a single string `pattern` as a compatibility alias for
`query` on `grep`. Supplying both fields is rejected. The same query, path and
permission checks apply.
`run_process` takes an executable, an `arguments` array and an optional working
directory; `powershell` takes a script. Both use the same Broker terminal
policy and bounded process lifecycle. `terminal_read` pages retained output and
`terminal_stop` stops a running task.

Ru has no Git tool. Run `git` through `run_process` or `powershell` like any other
command; the terminal policy above decides whether it may run, and it does what Git
does. `git commit` commits what is staged, including anything the user staged, and
runs the repository's hooks.

Every running terminal task reserves a per-session slot when launched, including
foreground tasks that may later move to background. Promotion keeps that slot;
it does not admit another process. `RU_MAX_BACKGROUND_TERMINAL_TASKS` sets this
Broker capacity at initialization (default 16, valid 1–64). Invalid explicit values
fail initialization. When full, a new launch returns
`background_task_limit_reached`; existing tasks keep running. Lifetime, output,
spool quotas and approval rules still apply, and model arguments cannot raise
the configured capacity.

A Python verification invocation has no special case. A failed `python -c` compile or a `python -m pytest`
run that exits 5 is a failed check if it was declared `purpose=verification`. It stays outstanding until the
same identity passes. A different invocation does not clear it. An undeclared failure is a diagnostic only.
Exact command identities and failed receipts are retained, and no argument or authorization changes.

`web_search` takes `query` (1–512 chars) plus optional `max_results` (1–10,
default 10); `web_fetch` takes `url` plus optional `offset` (0–4194304,
default 0) and `limit` (1–64000, default 32000); `skill` supports catalog query
or loading a canonical ID with arguments and a revision check. Its exact body,
resource base and digest remain untrusted guidance; see [skills](skills.md).
`ask_user` takes
`question` (1–2048) plus optional `options` (at most 8 strings of 512 chars) and
is Host-intercepted before gateway dispatch: it never reaches the Broker, parks
the run in `WaitingUser` with a durable `input.requested` event, and resumes when
the client answers through `POST /agent/v1/runs/{runId}/inputs/{inputId}` with
the answer as that call's durable tool result. Web tools are standalone with their own
`network.search`/`network.fetch` scopes and are automatic in the canonical
`plan`, `standard`, and `full_access` profiles. `web_approval_required` remains
available only when an explicit ordered rule asks; profile fallback does not
synthesize it.
Bing HTML (`https://www.bing.com/search`) is the primary search engine and
is raced against a fixed set of free fallback engines (DuckDuckGo HTML and
Mojeek). Google is no longer a default engine: its HTML search now answers
scripted clients with a JavaScript-only page, so it could never win. The first engine with usable results answers, so a slow or blocked
primary no longer holds the call hostage. Every engine request still passes
redirect and private-host validation, so a fallback never widens the network
boundary the call was granted under. When every engine fails, or when anchors
were present but none resolved to a usable target, the call fails closed as
`web_search_parse_failed` or the earliest engine's bounded error rather than
returning an empty answer. Known engines require their result markup; CAPTCHA
and navigation anchors cannot win the race. Bing links are decoded to the
public destination and titles/snippets come from the result block. This does
not guarantee semantic relevance or availability: free engines may still
block requests or return weak results. Known HTML engines now discard obvious
off-query candidates with no meaningful query-term overlap (accent-insensitive),
and honor explicit `site:` restrictions before accepting a winner. All discarded
candidates produce `web_search_irrelevant_results`; the race continues to other
engines. This is a lexical sanity check, not a factual accuracy score.
For a configured structured search service, set
`RU_AGENT_BROKER_WEB_SEARCH_MODE=configured_json` and an explicit public
`RU_AGENT_BROKER_WEB_SEARCH_ENDPOINT`. Existing query parameters (for example
`format=json`) are retained and `q` is appended. The endpoint must return JSON,
canonically `{ "results": [{ "title": "...", "url": "https://...", "snippet": "..." }] }`;
`content` is also accepted for snippets. This mode uses only that endpoint,
without an HTML-engine race or silent fallback. Missing endpoints/unknown modes
disable Web at startup. HTML responses fail as `web_search_json_required`,
invalid JSON as `web_json_invalid`, and unusable/empty results remain named
failures. Redirects, public-result validation and response bounds still apply.
The default `html_race` mode retains the fixed engine set above.

**Search with your own key.** Customize > Plugins > Web search picks a search API
(Brave Search, Tavily or Exa) and saves its key. The choice is the
`web_search_provider` setting (`brave`, `tavily`, `exa`, or absent); each
provider's key is its own Windows Credential Manager entry
(`web_search_<provider>_api_key`) and a save must name the provider with its key,
so a key is only ever sent to the service it was saved for. `GET /settings`
reports `web_search_provider` and `web_search_keys` (the providers with a stored
key), never a key; choosing a provider with no stored key is refused as
`web_search_key_required`. The Broker reads the choice and key on every search,
sends the key only in a request header (never a URL), refuses redirects, and
masks the key in run output. With a provider chosen, it answers alone, with no
race. When it refuses the key (`web_search_key_rejected`: 401/403, Brave
404/422), its quota or rate limit is used up (`web_search_quota_exceeded`: 402,
429, Tavily 432/433) or the key cannot be read (`web_search_key_missing`,
`web_search_key_unavailable`), that one search goes to the free engines instead
and the result carries `fallback: {provider, code, notice, note}`. The model is
told to pass the notice on; the activity row shows it too (GUI: "free engines
used" in the warning colour with the notice as tooltip; TUI: "query — notice"
with "free engines used" leading the metrics, so a narrow row keeps it).
If the free engines fail as well, the search fails with the key's code. Other
provider failures keep their codes without a fallback:
`web_search_provider_failed` (other statuses, a non-JSON or unreadable answer)
and `web_search_no_results`. Without a provider, web_search uses the free engines as above. A run that
pinned provider-hosted search (ADR 0033) keeps searching through its model provider
and does not use the key. The tool's description and schema are the same either way
([ADR 0058](../adr/0058-web-tools-keyed-search-and-rendered-fetch.md)).

HTTP failures surface as `web_http_<status>` (for example 403, 404, 429) and
connection failures as `web_network_error`, rather than generic `adapter_error`.
Use another source or report unavailable evidence; do not bypass an access error
by terminal scraping. Once a relevant source answers the question, finish.
Each web failure code carries its own next step in the result summary: a
search with no readable or relevant results suggests one retry with fewer
keywords or fetching a known authoritative URL, 401/403 says the site refuses
automated clients, 404 suggests checking the address, 429 a different source,
and an unsupported content type points to an HTML version of the document.

Web downloads default to 4 MiB, with a configurable 16 MiB ceiling.
Compressed responses are decoded before that bound is counted. `web_fetch`
identifies itself as `RuAgent/<version> (+https://github.com/OniAntou/Ru-Agent)`
and sends `Accept` and `Accept-Language`; without them ordinary sites such as
Wikipedia refused the request. It never presents a browser user agent, so a site
that turns away automated clients still fails with its HTTP status.
Fetch parses HTML locally through AngleSharp without loading resources or
executing scripts, prefers main/article content, removes navigation/scripts,
and preserves paragraphs, preformatted code and HTTP links. Each destination
is written as a link once; anchors into the same page, repeated URLs and
footnote markers keep their text only, since URLs took about half of an
article's extracted text. Markdown, JSON
and source text preserve newlines and indentation. HTTP charset and BOM are
honored; invalid encodings fail as `web_encoding_invalid`. Returned content
is explicitly untrusted and limited to 32000 extracted UTF-16 characters per
page by default (up to 64000 when `limit` asks), separate from the download bound. Output includes `offset`, `next_offset`
and `truncated`; pass `next_offset` as the next request's `offset`. Each page
fetches the source again, so a changed page can shift offsets. Offsets beyond
the extracted document fail as `web_offset_out_of_range`. Recognized challenge
forms fail as `web_page_blocked`. An HTML page whose markup has no readable
text (a JavaScript-only shell) is rendered once in a throwaway headless Chromium
(Edge, Chrome, ...): ephemeral profile with no cookies or sign-ins, downloads
denied, images off, and every connection the page opens forced through the
Broker's `WebRenderProxy`, which allows ports 80 and 443 only, resolves the host
itself and connects only to an address that passed web_fetch's private-range
checks, so page scripts cannot reach loopback or the LAN (DNS rebinding
included). Before the page, the browser must load a probe on
`ru-render-probe.invalid` that only this proxy answers with a per-render nonce, so
a machine-wide proxy policy that overrides the command line stops the render
instead of letting the page out directly. The render is bounded (30 s, four times the download bound for all
of the page's traffic, the HTML itself within the download bound), runs one at
a time, and the page it ends on must pass `WebPolicy` again. The result then
carries `"rendered": true`. Without a Chromium browser, or when the render fails,
the call keeps `web_content_empty`. A PDF (`application/pdf`) is parsed with PdfPig, which
renders and executes nothing: up to 500 pages are read in content order, and the
text pages like any other document. Scanned or malformed PDFs fail as
`web_pdf_unreadable`, password-protected ones as `web_pdf_encrypted`.
Authentication, interaction with a page and other binary formats are not
provided by these tools (`web_content_type_not_supported`); the `browser` tool
covers interaction.
Model exposure in this table applies only to profiles containing the named ID.
Modern file and terminal tools use the existing policy families and Broker
authority. Retained rules matching old tool-family names can still deny or ask;
they do not make a retired public identity executable.

| Capability family | Model exposure | Broker behavior |
| --- | --- | --- |
| `glob`, `grep`, `list` | always advertised | `plan`: trusted-workspace read auto, external read ask; `standard`: trusted/session-granted and external read auto (`external_read_allow`); `full_access`: external structured read auto, protected paths allowed |
| `read` | always advertised | same canonical read matrix; `read` carries no `op` discriminator. An image read also needs the run's pinned model to accept image input, otherwise `image_unsupported_by_model` |
| `write_file`, `edit_file`, `file_delete`, `file_restore` | present in supported coding profiles | `plan`: mutation deny; `standard`: trusted-workspace mutation auto, external structured mutation ask; `full_access`: external structured mutation auto, protected paths allowed; preimage mismatch returns `workspace_changed` |
| `apply_patch` | `coding_v3`, `coding_v4`, `coding_v5` | workspace-scoped unified patches, including renames (checked as a delete plus a create); all targets are checked under the same policy, approval is one-time, and patch rollback preserves intervening edits |
| `agent_spawn`, `agent_send`, `agent_wait`, `agent_cancel`, `agent_apply`, `agent_list` | `agent_spawn`/`agent_wait`/`agent_cancel`/`agent_apply` root-only; `agent_send` root in every supported profile (`coding_v2`–`coding_v5`), plus children in `coding_v5`; `agent_list` root and children in `coding_v5` only | Host-orchestrated native controls through the call-bound callback; names resolve to ids before authorization and sender is inferred from the live caller. `agent_list` is read-only and paged; child-to-lead mail uses the chat inbox and never starts a turn. See [Messaging and the lead inbox](subagents.md#messaging-and-the-lead-inbox) |
| `team_task_create`, `team_task_list`, `team_task_get`, `team_task_update` | `coding_v4`, `coding_v5`, roots and both child roles | Host-orchestrated metadata through the native subagent control callback; the Broker admits policy and callback binding, the Host owns the session-scoped task table. Tasks are limited to 200-character subjects, 16,384-character descriptions, 64 dependencies and 64 advisory write scopes; CAS revisions and a validated DAG guard every update. Task state never grants permission, wakes an agent, applies a result or counts as verification evidence. See [Shared task board](subagents.md#shared-task-board) |
| `powershell`, `run_process` | present in supported coding profiles | `plan`: deny; `standard`: workspace cwd executable/shell auto, external cwd asks; explicit ask/deny and long foreground rules apply; `full_access`: arbitrary current-Windows-user terminal auto. Children run as the current user without an OS filesystem/network sandbox. Obsolete sandbox arguments are rejected. Output, timeout, cancellation and process-tree bounds apply. |
| `terminal_read`, `terminal_stop` | present in supported coding profiles | read retained terminal output or stop a running task by its opaque execution ID; session ownership and existing approval rules apply |
| `web_search`, `web_fetch` | advertised when managed Web is enabled | automatic in canonical `plan`/`standard`/`full_access`, bounded, sanitized, explicitly untrusted; an explicit ask rule may still return `web_approval_required`; the primary engine races the fixed free fallbacks and the first usable result answers (a user-chosen search API answers alone, and a rejected key or spent quota falls back to the free engines with a `fallback` notice), every engine's failure is bounded rather than silently empty, and redirect targets are revalidated |
| `help` | always advertised | offline, workspace-independent, approval-free search over five embedded documents; never reads workspace files |
| `skill` (workspace SKILL.md body) | always advertised (`system.read`) | loads one name + description-listed body as untrusted prompt guidance; grants nothing |
| `ask_user` | always advertised (`user.input`) | Host-intercepted: the Broker never receives the call. Parks the run in `WaitingUser` with a durable `input.requested` event; the client answers through `POST /agent/v1/runs/{runId}/inputs/{inputId}`, a replayed or foreign id fails as `input_stale`, and the answer completes the parked call durably before the run resumes |
| `advisor` (optional `model`, `effort`) | advertised to a run pinned with the advisor marker whose role allows it: roots and coding children (ADR 0047 amended); never to review children | Host-intercepted: the Broker never receives the call. One tool-less request to the pinned advisor model with the run quoted as a transcript; the advice is an ordinary read-only receipt, and every failure is a named `advisor_*` result the run continues past. A coding child consults only the inherited pinned advisor and cannot pass `model`/`effort`. See [Advisor](#advisor) |
| `mcp` (`op=list_servers`, `list_tools`, `call`) | advertised while `~/.ru/mcp.json` declares an enabled server; roots and coding children, never review children | `list_servers` reads the user's file and is automatic; `list_tools` and `call` start or call a server and take the `ExternalTerminal` decision: `plan` deny, `standard` ask (`mcp_call_requires_approval`), `full_access` automatic; "Always allow" remembers one server and op/tool (`call` with its tool name, or `list_tools`), never a whole server or another op; the card names the server and tool. See [MCP servers](#mcp-servers) |
| `computer` (`action=list`, `request_access`, `focus`, `screenshot`, `zoom`, `inspect`, `click`, `move`, `drag`, `scroll`, `type`, `key`, `set_value`, `perform`, `wait`, `batch`, `clipboard_read`, `clipboard_write`; `mode=foreground` or `background`) | advertised to a run that pinned computer use (which needs image input) whose role allows it: roots and coding children (ADR 0031 amended); never to review children or `run_code` programs | every action is a mutation, so `plan` denies all of them; `request_access` takes the `ExternalTerminal` decision: `standard` ask (`computer_access_requires_approval`), `full_access` automatic; other actions are allowed by policy and checked against the session's app grants when they run; `clipboard_read` asks (`computer_clipboard_read_requires_approval`) until an "Always allow" rule names it; screenshots show the whole monitor in every preset. Protected apps are refused in every preset (`computer_app_protected`). See [Computer use](#computer-use) |
| `browser` (`action=open`, `navigate`, `back`, `forward`, `reload`, `snapshot`, `find`, `screenshot`, `click`, `hover`, `type`, `fill`, `select`, `press`, `scroll`, `dialog`, `eval`, `wait`, `console`, `network`, `tabs`, `new_tab`, `switch_tab`, `close_tab`, `upload`, `close`, `batch`) | advertised to a run that pinned the built-in browser marker whose role allows it: roots and coding children (ADR 0055 amended); never to review children or `run_code` programs | every action is a mutation, so `plan` denies all of them; `open` and later actions take the `WorkspaceTerminal` decision (`standard` and `full_access` allow); actions other than `open` fail closed with `browser_not_open` until this session opened a page; `upload` asks on every call (`browser_upload_requires_approval`). Chromium family over CDP, Firefox over WebDriver BiDi; `RU_BROWSER_EXE` pins one. See [Browser](#browser) |
| connector libraries | not advertised | experimental/unwired |

Large structured tool results are projected into bounded prompt references while
their durable Broker receipts stay unchanged. When a reference carries
`has_more: true`, continue the same source using
`next_offset`: `read` cursors count UTF-8 bytes, `grep` cursors count
matches (files under `output_mode` `files` or `count`) from the original query
offset (an omitted `offset` means zero),
`web_fetch` cursors count UTF-16 characters in extracted content (excluding
the untrusted wrapper/truncation marker), and `terminal_read` cursors count UTF-16 characters within the same
`execution_id`/spool. The projection names its visible unit and retains source,
receipt, and spool metadata; it does not claim older output exchanges remain in
the bounded model history. Missing call context fails closed if clipping needs
a cursor. Paging does not authorize a new operation or bypass Broker approval.

### File creation versus editing

Create a new file with `write_file` and its `path` and `content` fields.
`edit_file` never creates files: it requires an existing target and an `edits`
array whose replacements are exact, non-overlapping and resolved against the
original file. Missing-target errors direct the caller to `write_file`;
permissions and overwrite checks remain in force.

`write_file` is create-only: an existing target needs `overwrite=true`, or it fails
with `file_exists`. One exception: a file the same session has seen whole may be
written again without the flag while it still holds what the session last saw (same
SHA-256). A file is seen whole when the session created it with `write_file`, or read
it in one text page (`read` from offset 0 with `truncated: false`, or `read_file` from
line 1 with `has_more: false`) whose result is at most 96 Ki characters, so the Host's
128 Ki-character tool page cannot have clipped it. The record then follows the session's
own `write_file`/`edit_file` results. Any other change to the file, a partial or larger
read, an extracted document or image, or a Host restart falls back to create-only.
The Broker keeps this record in memory, bounded and per session; policy and approvals
are evaluated exactly as before.

Model context omits the 64-hex `sha256`, `before_sha256` and `after_sha256` fields of
file-tool results; the stored receipt keeps them for durable evidence.

### File discovery output

Both
`glob` and `grep file_glob` share pattern semantics: `**/` matches zero or more
directories, including root files; `*` and `?` do not cross a path separator,
and filename-only patterns also match nested filenames. Literal pattern text
is escaped rather than replaced through wildcard placeholders.
Glob traversal observes the tool deadline and caller cancellation while
enumerating, including after its worker has started; an expired deadline
returns `process_timed_out` rather than a successful partial result.

Content-mode previews include the match instead of always showing the line's
prefix. `column` is the absolute 1-based line column; `preview_column` names
the first column of the preview. Columns count UTF-16 code units. Results
retain ordinal path/line ordering; `files` and `count` retain ordinal path
ordering with one entry per file. Grep scans
UTF-8 files without treating a leading BOM as content or a line column, so
first-line anchored regexes behave the same with and without a BOM. It scans
ordered batches with bounded concurrency for the first page. Nonzero offsets skip
content matches, or whole matching files in `files`/`count` modes, sequentially
without retaining skipped objects; collection is bounded by the page size plus
one lookahead, stopping once the page is known. With positive `context_lines`,
the first page also stops early under the 3 MiB serialized-result budget; the
returned `next_offset` advances by the entries actually returned, so paging
continues without gaps. Discovery has no aggregate byte cutoff; per-file,
candidate, directory and time bounds still apply. Output
includes `offset`, `next_offset`, `scan_incomplete`, `discovered_files` and
`scanned_files` (the files actually searched). Files over the 64 MiB search limit
increment `excluded_by_size` and `skipped` and set `scan_incomplete=true`, including
an explicit file target. This does not imply a next page; use bounded `read` or
another appropriate approved tool for those files. A final exact-size page has no
next cursor. `truncated` can also indicate a scan/time bound, regex timeout or a
context page shortened for the byte budget. `scan_incomplete=true` means
coverage is incomplete, not proof that another
page exists. Narrow the path/query in that case. Each page re-scans files;
changing files or hitting discovery bounds can change the ordered result set.
An empty page with `scan_incomplete=false` carries a `notice` that says whether
the query matched nothing, the offset is past the available results, or files
were skipped; a scan with incomplete coverage or excluded files carries no
`notice`.
The 1,000,000-offset ceiling can prevent continuation even when more results are
known; narrow the query/path rather than exceeding it. If prompt projection
clips the returned page, use the adjusted `next_offset` in the model-visible page.

Each candidate's opened file handle must still match its previously authorized
canonical path before content is read; a junction swap is skipped instead of
being treated as an ordinary change to searchable content.

### Text paging boundaries

File `read` keeps byte offsets and never returns a non-EOF page with zero
visible bytes. If `limit` cannot hold the first complete UTF-8 character,
`read_limit_too_small` asks for a larger window (at least 4 bytes can hold any
Unicode character). An offset inside a UTF-8 character fails as
`invalid_utf8_offset`; use the returned byte count or projection cursor.
Malformed UTF-8, including an incomplete final character at EOF, fails as
`invalid_utf8` instead of producing a page that cannot advance.

### Image reads

[ADR 0026](../adr/0026-read-returns-workspace-images.md) lets `read` show the
model a workspace image, such as a UI screenshot. A file is an image only when
its extension is `.png`, `.jpg`, `.jpeg` or `.webp` and its leading bytes are a
PNG, JPEG or WebP header; the media type comes from the bytes. Any other
extension keeps the UTF-8 text path. The same path, protected-path, hard-link and
final-path checks run first.

| Condition | Result |
| --- | --- |
| Image, at most 4 MiB and 8000 px a side, model accepts image input | Success. JSON carries `path`, `media_type`, `total_bytes`, `width`, `height`, `sha256` and `duration_ms`; the image travels beside it to the model. |
| The run's pinned model does not accept image input | `image_unsupported_by_model`; no bytes are returned |
| Larger than 4 MiB | `image_too_large` (the Broker does not resize) |
| Wider or taller than 8000 px | `image_dimensions_too_large` |
| Image extension, but not a readable PNG, JPEG or WebP header | `image_format_invalid` |
| Non-zero `offset` | `image_offset_unsupported`; `limit` is ignored for images |

Whether the model accepts image input is decided once, when the run's provider
selection is pinned, by the same rule run creation uses for attachments: the
catalog's Models.dev declaration, then the model-name fallback. The Host sends
the decision to the Broker on the `tool.execute` envelope, never in the model's
arguments. The image is stored as an opaque encrypted `ToolImage` payload visible
to the authenticated client and the model; it is kept until the session is deleted
(or pruned), so a reopened transcript can still show it, and the completed activity
row names it through the optional `image_payload_id` field. Only the newest four
tool images of a run are sent with a request, and an older
result says `[image omitted from this request; read the file or take the screenshot again to view it]`.
A later run in the same session sees the metadata, not the image.

Web pages keep UTF-16 offsets but shorten a page by one character when its end
would split a surrogate pair. Their `next_offset` advances by the actual body
length. An offset inside a pair fails as `web_offset_invalid_boundary`; a
limit of 1 at an emoji fails as `web_limit_too_small` (retry with at least 2).
Follow returned cursors rather than adding the requested limit to the offset.

### Document reads

`read` extracts PDF text in process with PdfPig; nothing is rendered or executed
([ADR 0050](../adr/0050-read-extracts-pdf-and-refuses-other-documents.md)). A
1-based `pages` range is accepted as `"5"` or `"5-12"` and is capped at 100 pages
per call. Without `pages`, a document of at most ten pages is read whole; a
longer one returns its first ten pages and a `notice` naming the next range.
Extraction stops at 200,000 characters; image-only or scanned PDFs report that no
text was extractable; encrypted, malformed, oversized (larger than the 128 MiB read budget), changed while being read (`pdf_changed`), or
timed-out documents fail by name.

Office Open XML (`.docx`, `.xlsx`, `.pptx` and their macro/template variants) and
OpenDocument (`.odt`, `.ods`, `.odp`) files return `kind: "document"` with
`format`, `unit` (`paragraph`, `row` or `slide`), `part_count` and `pages`; a
spreadsheet row carries its sheet name on the sheet's first row. `pages="120-400"`
selects a part range, text stops at 200,000 characters, and a `notice` names the
next range. Password-protected, damaged, oversized (larger than the 128 MiB read budget or with an
XML part above 16 Mi characters), changed while being read (`document_changed`) or timed-out
documents fail by name. Legacy `.doc`/`.xls`/`.ppt` and iWork files fail as
`document_unsupported` with a conversion command; other binary files fail as
`binary_file_unsupported` with what the bytes look like (archive, executable,
SQLite database, UTF-16 text, …) and the command that opens them; non-UTF-8 text
fails as `invalid_utf8` with a decoding command; a path outside the workspace
fails as `outside_workspace` with how to attach the file
([ADR 0053](../adr/0053-attachments-reach-the-model-as-paths.md)). Every refusal
keeps the normal path, protected-path, hard-link and final-path checks.

### Retained terminal output and background tasks

`terminal_read` pages retained output in the same session, using `execution_id`
from a launch receipt or failure `spool_id` with an `offset`/`limit` window.
Unknown or foreign-session IDs fail closed. Output beyond the 256K-character
in-memory window spills into the session spool (1 GiB UTF-8 bytes per call,
2 GiB per session); `spool_path` and `spool_truncated` describe retention.
`background=true` returns an execution ID and `state=running` immediately;
`terminal_read` also reports live state/exit code, and `terminal_stop` stops it.
Background launches skip the foreground-window approval gate, but retain all
other policy checks and a bounded lifetime (30-minute default, 24-hour ceiling).
A foreground command exceeding its approved window moves to the background
with `moved_to_background` and the same execution ID/lifetime.

`terminal_read` takes an optional `wait_ms` (1 to 120,000): the read waits until
the task's state or output moves, then pages, so an agent that launched
background work keeps doing other work and collects the result in one call
instead of polling once per step. A task that already stopped answers at once
with `changed=false`; the deadline answering without a change also reports
`changed=false`, and both carry `waited_ms`. That wait owns its own bound: the
control-RPC deadline does not cut it, while run cancellation still does.

### Session folder grants and terminal approval

Terminal launch resolves the executable or shell runtime before registering a
foreground or background task. Resolution errors such as `executable_not_found`
retains its code instead of becoming
`process_start_failed`; an unresolved background call cannot report a task as
started. Windows children retain a native process handle before resume, so an
immediate exit still yields its actual exit code.

Failed terminal starts, nonzero exits and timeouts retain `exit_code` when
available and already-redacted stdout/stderr head/tail excerpts, each bounded
to 2,048 characters, in the private model-visible receipt. Failure status and
code remain unchanged. `terminal_read` retrieves retained output for the same
session; public SSE summaries do not expose these diagnostic excerpts.

On Windows, `powershell` takes a PowerShell script, while `run_process` takes a
separate executable and an `arguments` array (an omitted array means no
arguments). The explicit forms avoid relying on Unix shell commands or
implicit shell parsing. The executable and every argument, including the script and its fixed
prefix flags, form one Windows command line bounded to 30,000 characters
(`TerminalLimits.MaxCommandLineChars`); a longer call is refused as
`command_line_too_long` before approval or dispatch, so split a long script into several calls
or write it to a file and launch it with `run_process`. A `.cmd`/`.bat` executable is started
through `cmd.exe`, whose own command line ends at 8,191 characters, so a batch call is bounded
to 8,000 characters and refused as `command_line_too_long` too. This is well below the
32,767-character `CreateProcessW` limit, which the previous 200,000-character schema did not
enforce and which always failed as `process_start_failed`.

Canonical `plan` denies terminal and mutation. Profile version 2 makes Standard
launch-directory based: both `run_process` and `powershell` are automatic with a canonical cwd
inside the trusted workspace. External launch directories ask; explicit ask/deny
rules and long foreground approval still apply. Argument literals, inline code,
package installation, executable install location and network metadata are not
approval classifiers. PATH is sanitized and the real executable/argv/cwd are bound
to the single-use authorization token. Standard and Full Access run as the Windows
user without OS filesystem/network confinement. Full Access also permits external
launch directories. Hard timeout, output cap, cancellation, redaction and process
cleanup remain. API keys stay in credential storage. See
[ADR 0017](../adr/0017-workspace-terminal-policy.md).

In `standard`, read-only structured access to an explicit absolute path outside the
trusted root (`read`, `read_file`, `list`, `grep`, `glob`) is automatic
(`external_read_allow`) and creates no approval or grant; `plan` still asks for those
reads. A structured mutation (`write_file`, `edit_file`, `file_delete`,
`file_restore`) to an outside path asks for `external_directory_required` under
`standard`. `allow_once` authorizes exactly the call the user was
shown with a single-use token: it creates no session folder grant, so another file in the same folder
asks again. Choosing `allow_session_directory` (or `allow_always`) records a session-scoped
`CanonicalDirectoryIdentity` for structured descendants of the target's own folder, so the same session
reuses the grant on later calls. Approving with `allow_always` additionally saves
the approved path's own folder (the path itself when it is a folder, otherwise its parent, and only when that folder exists) as a durable project-scope path pattern (`<folder>\**`) that covers the same
structured tools and survives restarts and later sessions of the same workspace identity. A drive,
volume or share root is never saved; its approval is only a one-time token with no folder grant. The evaluator honors a matched allow rule for external
targets (`external_directory_rule_allow`); deny and ask rules keep precedence,
the plan read-only gate still applies, and no grant ever authorizes terminal
intent. Full Access instead selects an ephemeral nearest external
ancestor for that structured call and does not persist a folder grant.
Structured protected paths (harness key/database files, runtime descriptors and Ru hook and MCP configuration files, user plugins and their consent record,
plus user-added `RU_PROTECTED_PATHS` entries) are denied in `plan` and
`standard` and allowed in `full_access`, and canonical, symlink, junction, and
hard-link checks stay active. An ambiguous
mutation reaches the model as a failed result with `sideEffectsPossible`.

`apply_patch` is advertised only by `coding_v3`, `coding_v4` and `coding_v5`. Internal
adapter names do not create additional public model capabilities.

## Model-first selection and native batches

The Host advertises the same canonical tool definitions to the prompt and the model step.
One model generation may emit optional narration and one or more ordered native
tool calls. Native tool calling is the only protocol. When a step issues no native
call but writes one out as text (a JSON envelope or a `<tool_call>` block: leading,
trailing, glued to prose, fenced or with mangled delimiters), the model step
salvages it: a complete call to an advertised tool and version becomes an ordinary
call and takes the same scheduler and Broker policy path. An unadvertised tool or
version fails retryably as `model_tool_call_unavailable`, like a native call;
markup that cannot be read as a call fails retryably as `invalid_selection`, or is
stripped when prose remains. Raw call markup never reaches the transcript.
Mangled delimiters (`<(` for `{`, `}>` for `}`) are repaired only at structural
positions after the `<tool_call>` opener: argument strings such as a shell's
`diff <(cmd)` reach the tool exactly as the model wrote them, and prose before
the opener is never rewritten.

The runtime evaluates a complete batch before executing any call. If any
non-denied call asks, prepared authorization is discarded and the whole retained
batch pauses for one explicit decision. Resolution re-evaluates the exact durable
proposals under the current lease; the model is not asked to reissue an approved
call. An `ask_user` call parks the same way without a Broker decision: the asked
call is completed by the answer route, and the durable rehydrator resumes the
remaining retained proposals without a new model proposal. A denial may return
a repair hint. An exact repeat or short failed-call cycle is suppressed before
duplicate dispatch; up to two `[REPETITION GUARD]` notes request changed arguments,
then the run fails as `repeated_tool_call`. Suppressed calls
remain audit-only and do not create unmatched native-history tool calls. The
failed receipt remains visible behind advice, so prose alone cannot clear it. An empty or whitespace-only
final step is answered up to three times with a bounded `[HARNESS RECOVERY]` note before the run fails as
`empty_model_reply`. A runner-rejected tool call or unreadable written-out call
(`model_tool_call_invalid`, `model_tool_call_unavailable`, `invalid_selection`) is
likewise answered up to four times before failing with the original runner code.
A `Length` finish is not a completed turn: the entire step, including partial
tool calls, is suppressed before any execution and gets up to three recovery notes
requesting smaller output, then fails as `model_output_truncated`. A
`ContentFilter` or `Error` finish fails immediately as `model_content_filtered`
or `model_reply_error`. All recovery kinds share a cumulative 24-note run cap;
provider-transient failures fail the run with their code once the runner's bounded
retries are spent, and prompt failures never take the note path. A batch of more
tool calls than one window holds first gets a `model_tool_batch_too_large` note
(sharing the runner-rejection notes) asking the model to split it.

The shared budget remains 256 model-initiated tool calls per window; there is no
new low per-step cap. A window is a counter reset, not a run limit: a root run
opens the next window by itself without a cap, so one long prompt does not pause
for a click and the run ends only when the model finishes, the user stops it or a
failure does. Internal children keep their own bound. Read-only calls may execute
concurrently in chunks of at most eight while receipts retain model order.
Mutations and terminal calls are sequential and act as barriers; an unknown
mutation outcome stops later work until reconciliation. A model cannot claim
success before durable receipts.

Use the `help` tool when the user asks how Ru's own features, architecture,
configuration, tools, providers, or operating boundaries work. It searches the
five current bundled documents (`ru-overview`, `architecture`, `runtime`,
`agent-tools`, and `provider-catalog`) and returns bounded excerpts. Narrow with
`doc_id`; add `section` — or query an exact heading — to receive the full matching
section text in `content`; `doc_id` alone lists its opening sections. Excerpts
never exceed 2,000 characters and the whole output is bounded to 64 KiB. Use
runtime context or an advertised terminal tool for live machine, process,
device, and workspace state. There is no second docs alias or fallback tool;
the only model-visible bundled-help contract is `help` on tool `1.0.0`.

## One execution path

Agent turns share the same execution ownership chain:

```text
WinUI authenticated Agent composer
        -> ASP.NET Core Public Host and session grant
        -> in-process typed model step (ModelStepService)
        -> in-process execution authority policy and canonical binding (BrokerExecutionRuntime)
        -> bounded adapter plus readback verification (terminal OS confinement retired)
        -> typed receipt back to the Host
        -> visible reply
```

The Public Host keeps one active execution grant. It reuses a valid matching
session, and closes the previous grant before opening a different Agent
session. Close or open failure stops before adapter execution; the authority
continues to reject concurrent owners with `session_conflict`.

The desktop session switch also waits for the previous Harness run's
cancellation commit before creating a run for the replacement session. A
workspace-trust run that was abandoned past its 24-hour trust window is
cancelled (startup recovery and the running host's drive loop, safe code
`workspace_trust_expired`), so an interrupted prompt cannot keep the
session's active-run ownership indefinitely. The drive loop covers the long-lived
desktop host, where no restart would otherwise arrive to notice the expired
challenge. The same rule covers approvals: a run
still parked in `WaitingApproval` past the 24-hour approval lifetime (`ApprovalLimits`) fails as
`approval_expired` (startup recovery and the running host's drive loop), because
no client can resolve an older approval — the endpoint refuses it as
`approval_stale`. The gated tool call is pre-dispatch, so failing that run cannot
roll back a side effect. Different sessions always run in the same workspace
without an exclusive workspace lock. The compatibility `409 workspace_busy`
(or the session-scoped variant) for a second run in the same session
names the run that owns that session in `blocking_run_id`/`blocking_run_status`,
so a client can point the operator at the exact run to cancel
(`ru agent cancel <run-id>`) or attach to (`ru agent attach <run-id>`), which
answers a waiting approval or question.

While a run is actively driven, a dedicated heartbeat renews its workspace
membership independently of model and tool step duration. A failed renewal
cancels the active step and fails closed with `workspace_membership_expired`;
slow provider responses alone do not let a healthy membership expire.

Agent turns continue through normal streamed generation. Unrelated
conversation is never forced through a tool-selection path.

The Public Host derives `model_tools` from canonical model exposure and runtime
availability, while the execution session owns executable scopes and publishes the actual
resulting grant as `agent.session`. Managed startup enables the Host web
configuration and the default headless model loop advertises both read-only
Web bindings through the in-process gateway. Workspace `SKILL.md` roots are
prompt guidance and grant nothing by themselves. WinUI renders a received grant;
it does not infer workspace, terminal, Web, connector, or skill access.

A model step may return one or more native calls, and the Host preserves their
provider IDs and order. The Host sends only bounded enabled capabilities, exact
tool versions, and typed arguments; narration is display text, never execution.
The scheduler allows at most eight overlapping read-only executions, keeps
mutation/terminal calls sequential, and appends receipts in model order. A
visible success reply is legal only after matching durable success receipts.
Timeout, cancellation, policy denial, malformed context, or adapter failure
terminates or reconciles the action with a deterministic receipt.

If the model produces ordinary assistant prose immediately following a committed
tool batch that contains any failed or unverified receipt, the coordinator suppresses
the prose from the conversation outbox, retains the assistant step internally for audit
as an `InternalOnly` payload, and answers with a bounded durable `[HARNESS RECOVERY]`
note in the model context naming the failed receipt code, so the model can redo the
call, use a different tool, or report the blocker. The note states the reason from
the failed receipt and requires the next reply to be a repair tool call or a final
`[BLOCKED]` report; a plain final reply cannot complete the run. The unverified
case is bounded to 4 notes and every recovery case shares a cap of 24 notes
within the recovery window (the last 512 durable events, about fifty steps); once the
bound is spent the run fails with the receipt error code (falling back to `tool_failed`)
exactly as before. An unverified success claim is never displayed to the user as a
completed answer. A subsequent different tool call remains eligible for normal execution
to allow recovery. A first `policy_denied` is the exception: the run stays alive so
the model can read the failed receipt plus repair hint and adjust; only a repeated
identical deny terminates the run.

A final prose reply after an unverified source edit is held once per run. A
successful or unknown-effect `apply_patch` or `agent_apply` call, or a `write`,
`edit`, `write_file` or `edit_file` call to a non-documentation path, sets the
condition until a launched `purpose=verification` check runs. The harness retracts
that reply and asks for a verification build or test; this is advice, not a
failure, and a later final reply is not held again. A reply that starts with
`[UNVERIFIED]` followed by what was not checked and why is the model's own statement
that no applicable check can run: it is not held, keeps the marker visible, and the run
is still labelled `unverified` (ADR 0039 amendment).

Two more one-time holds can follow it, in this order, on a non-empty final reply
that the earlier checks did not take. An `open_todos` hold retracts the reply when the
latest successful `todo_write` list still has items that are not `completed`; its note
quotes up to eight of them and asks for each to be finished and checked, marked
`completed`, or removed with a stated reason. A `completion_review` hold retracts the
reply when the run edited source, no check is awaiting verification, the source-edit
hold was never issued, and the list is not fully completed; its note asks the model to
re-read the request and the changed code, confirm each explicit requirement is met and
exercised by a check, fix gaps and rerun the affected `purpose=verification` check, then
name any unchecked requirement. Neither hold fails the run or certifies verification,
and a fully completed list skips the review.

A non-success outcome, including a failure or clarification, is also kept as
one bounded in-memory value. It is isolated by session, consumed once by the
next Agent turn, and removed on session replacement, disconnect, or deletion.
It is never written to conversation history, reviewed
examples, or public payload metadata. This lets Ru answer an immediate “why?” from
the verified reason without asking the model to reconstruct or invent the
previous action state.

Legacy action-marker prose is stripped from visible output and never translated
into desktop side effects; structured selection is the only action channel.

## File and terminal boundaries

File and terminal bindings use the canonical matrix above. `plan` terminal
authority is denied. `standard` permits executable and shell launches from a canonical workspace cwd
and asks for external cwd or explicit ask rules. `full_access` may run
arbitrary terminal commands as the current Windows user against any path and may open
sockets, including outside the workspace; terminal execution has no OS
filesystem/network confinement. Repository
cleanliness is irrelevant. Full Access still has hard timeout, output cap,
cancellation, redaction, and process-tree cleanup. The structured protected
paths (harness key/database files, runtime descriptors and Ru hook and MCP configuration files, user plugins and their consent record) are denied in `plan`
and `standard` and allowed in `full_access`, but they never re-impose terminal
confinement.

Background terminal tasks are session-scoped and owned by the execution authority: at most
`TerminalLimits.MaxBackgroundTasksPerSession` run at once, a task that reaches
its lifetime is killed (`expired`), `terminal_stop` stops it (`killed`), and a
host restart drops every task (a stale id fails closed). The kill path kills
the process tree by parentage first and then the Job Object, so a descendant
created before the job assignment landed cannot survive. The model context
carries one bounded `background_tasks` reference per step naming the tasks that
appeared or changed state since the previous step, so a task that finished
while the model was working is noticed without polling; the GUI's compact
right-hand card lists the same session tasks, and its details panel stops one
through the `/tasks` command.

A zero exit is `succeeded`; non-zero exit and start failure are
`failed`; timeout is `timed_out`. Standard structured-file tools use the trusted
root, a session-scoped canonical folder grant, a remembered project folder
pattern, or the exact external target a single-use approval authorized; Full Access uses an ephemeral
per-call external root. Every structured mutation binds a Broker-captured
preimage and fails with `workspace_changed` on mismatch without writing.
Existing targets are held against competing writes and rename-over; hash
validation and update or delete use that same handle. Updates retain at most
64 MiB of original bytes for ordinary failure recovery (`file_too_large` above
that bound), write in place and flush. This does not provide crash-atomic
replacement. Missing-target creation remains staged with no overwrite.
Patch rollback restores only an applied target whose current hash still
matches that patch's result; it preserves intervening editor changes.
`file_delete` keeps its bounded recovery cap and opaque recovery ID.
Terminal children receive redirected stdin that is closed immediately; TTY/editor
requests cannot receive interactive input. Literal argv is not rejected by a
global flag list; noninteractive operation and timeout/cancellation remain.

### Skill guidance (`SKILL.md`)

The shared metadata catalog advertises canonical IDs and descriptions, and the
`skill` tool loads a workflow on demand. `/skill <id> [arguments]` explicitly
activates a workflow in GUI chat. The GUI composer picker works before a run
exists and supports local root registration, enable/disable, automatic-selection
controls and refresh. Terminal chat uses ordinary skill requests in prompts;
its `/skills` and `/skill` commands have been removed.
See [skill setup, requirements, versioning and diagnostics](skills.md).

Skill bodies are untrusted guidance. `allowed-tools` is descriptive metadata
only: it never grants a tool, scope, path, network permission, approval or Broker
capability. Relative references resolve against the returned `resource_base`,
then use normal file/terminal tools under their existing policy. Nothing in the
package executes automatically.

An optional `~/.ru/AGENTS.md` carries user-wide preferences and is read before the
workspace files. `AGENTS.md`, `CONTEXT.md`, `.ru/AGENTS.md`, and `.ru/CONTEXT.md`
are the fixed instruction candidates below the run root. Their final-path,
UTF-8, per-file and combined instruction checks remain separate from catalog
metadata and skill-body budgets. These files also grant no execution authority.

## Typed command channel

`POST /agent/v1/runs/{runId}/commands` accepts only the bounded commands
`/compact normal|aggressive`, `/help`, `/skills`, `/skill <id> [arguments]`,
`/tasks [kill <execution_id> | read <execution_id> [offset] [limit]]`, and `/goal`.
The shared `AgentActionRouter` rejects unknown or malformed slash commands with
stable `command_unknown`/`command_invalid` codes, without creating a prompt,
history entry, or outbox message. `/compact` reuses the durable compaction
contract; `/help` is static; `/skills` and `/skill` are session-scoped; `/tasks`
lists the session's background tasks, stops one, or pages one task's retained
output; `/goal` reads the session goal (see [Session goal](#session-goal)). A read answers the command code `task_output` with
`execution_id`, `state`, `exit_code`, `offset`, `limit`, `total_chars`, `page`,
`has_before` and `truncated`; an omitted offset asks for the tail page (8,000
characters) and the limit stays inside `TerminalLimits.MaxSpoolPageChars`. The
page is the same already-redacted text `terminal_read` returns, it never crosses
sessions, and one request never combines kill and read. The CLI adapter uses the
same parser and renders only bounded result metadata.

## Web tool gates

For the managed Agent path, Web tools use the search API the user chose with
their own key (see "Search with your own key"), or else the configured Bing HTML search
engine, `https://www.bing.com/search`, raced against fixed free fallbacks
(DuckDuckGo HTML, Mojeek); the first engine with usable results answers,
so one blocked or slow engine no longer delays the answer. The remaining
in-flight engine requests are cancelled once a winner is known, and every
request -- winner or loser -- still passes redirect and
private-host validation. Canonical
`plan`, `standard`, and
`full_access` all allow Web; an explicit ordered ask rule may still return the
legacy `web_approval_required` reason. Redirects are validated hop-by-hop and
private/reserved targets are rejected. Responses retain byte, UTF-8,
content-type, sanitizer, and citation caps, and all returned content stays
explicitly untrusted. These are bounded Web-tool controls: web tools run
Host-side. Terminal children also run as the current user without OS-level
filesystem/network confinement (ADR-0015).

### Provider web search

A root run on first-party Anthropic (`api.anthropic.com`) or OpenAI
(`api.openai.com`) with an eligible model searches through the provider instead
([ADR 0033](../adr/0033-provider-hosted-web-search.md)). The decision is pinned
when the run's selection is pinned (`_ru_provider_web_search_v1`, removed before
any option reaches the provider) and used only when the Broker would allow
`web_search` without an approval under the run's policy; a rule that asks for or
denies `web_search` keeps the Broker tool. Such a run advertises no Broker
`web_search`: Anthropic requests declare `web_search_20250305` with `max_uses: 5`,
OpenAI requests declare `{"type": "web_search"}`. `web_fetch` stays a Broker tool.
The provider runs the query, outside the Broker and `WebPolicy`, and bills it on
the user's account. Answers that cite results end with a `Sources:` list.
Anthropic `pause_turn` responses are continued in the same step at most three
times (`provider_search_paused` after that), and a provider refusal of the tool
fails as `provider_web_search_unavailable`. Tool steps replay their search
blocks to later requests that declare the tool; any other request receives none.
Set `provider_web_search_enabled` to `false` in settings to keep the Broker
search for new runs.

## Agent activity shown in WinUI

Agent is the only supported generation path. The desktop composer uses the
known project root and exposes one bounded preset selector (`Plan` /
`Standard` / `Full Access`) plus the model picker; there is no Chat mode switch
and no workspace editor. The `Full Access` choice needs one explicit confirmation per open session in the
desktop app (re-asked after switching or reopening the session, starting a new chat,
or declining), is stored server-side with a monotonic version, and flows into runs;
a version conflict surfaces as `preset_mismatch` / `preset_version_conflict`.
A run request that pins a preset version but names a different preset than the
stored selection is rejected as `preset_mismatch` before any run is created: the
stored selection stays authoritative, and a stale client cannot leave a live run
it is unable to bind or cancel. Legacy requests without a pinned version keep the
stored-selection rule.
The sidebar
keeps only primary conversation surfaces; Log, Diagnostics, Policy, and
Audit remain reachable from the `Công cụ` flyout. Agent prompts are
created through the authenticated `/agent/v1/*` API and observed over
SSE. The inline surface never displays raw commands, arguments, stdout,
or private payload content.

## Agent permission UX

Every Agent run is session-scoped. The chat composer offers canonical `Plan`,
`Standard` (default), and opt-in `Full Access`; the in-process execution
authority remains the only authority. The selection is stored per session: opening
a session loads its stored preset into the composer, so a `plan` session opened
later still shows `Plan` and the next send keeps it. Plan is read-only: workspace
read/Web auto, terminal/mutation denied outright, external structured reads ask.
Standard auto-allows workspace mutations, workspace executable/shell launches and
read-only external structured access; external structured mutations and external
terminal cwd ask. Terminal/git children
in both execution presets run as the current Windows user without OS
filesystem/network confinement. Full
Access is the skip-all mode: external structured files, arbitrary terminal, and
structured protected paths (harness key/database files, runtime descriptors and Ru hook and MCP configuration files, user plugins and their consent record)
are automatic, while hard-invalid requests remain denied.

Workspace trust is not a preset. It is explicit once per canonical identity:
the GUI requires a guarded Approve action, while CLI `run`/`chat` require
`--trust-workspace`. A moved or recreated identity asks again. Full Access
requires its GUI confirmation or CLI `--confirm-full-access`. Host and UI only
display the server-selected pending approval kind with one bounded message per
reason code:

- `external_directory_required` — Ru cần dùng một file/thư mục ngoài project.
  `allow_once` chỉ cấp một token dùng một lần cho đúng lời gọi đã hỏi: không
  tạo folder grant, nên file khác cùng thư mục vẫn hỏi lại. Chọn
  `allow_session_directory` (hoặc `allow_always`) mới mở session-scoped
  directory grant trong Broker cho các thư mục con của thư mục chứa target;
  cùng session dùng lại grant cho các lời gọi sau, còn session mới vẫn hỏi lại.
  `allow_always` lưu thêm rule dự án (`<folder>\**`) để các session sau không hỏi.
- `terminal_external_cwd_requires_approval` — Lệnh sẽ chạy ở thư mục ngoài
  workspace. Approval authorizes this launch; choosing always additionally
  remembers the bounded command pattern (resolved executable plus at most two
  leading non-flag argv tokens) with the launch directory and its subfolders
  (`<folder>\**`; a drive root stays exact) — vẫn không phải một folder grant
  cho mọi lệnh: lệnh khác và thư mục protected bên trong vẫn hỏi (ADR 0018
  amendment 2026-12-10).
- `rule_asks` — Rule của người dùng yêu cầu duyệt lời gọi này.
- Older delete/unknown/network command-classification reason codes remain
  readable in stored activity; profile v2 no longer emits them as fallback asks.
- `terminal_protected_path_requires_approval` — Lệnh terminal này trỏ vào một
  **file tự bảo vệ của harness** (`agent_harness*`, `harness_key*`, runtime
  descriptor) hoặc một path user tự thêm qua `RU_PROTECTED_PATHS`. Terminal vốn
  **không** bị protected-path confinement — `full_access` vẫn chạy như user
  hiện tại, đúng như `README.md` đã ghi — nên reason này **không** nâng quyền
  lên deny; nó chỉ để người duyệt thấy đúng câu hỏi thay vì một thư mục "ngoài"
  trung tính. Approval này **không thể nhớ vĩnh viễn**: GUI và CLI đều không hiện
  lựa chọn `allow_always` cho reason này, và Host cũng từ chối lưu rule (trả
  `rule_saved=false`, degrade thành `allow_once`), nên một lần duyệt không biến thành
  rule dự án; đúng như mọi allow khác, intent chính xác chỉ được nhớ cho session
  (mất khi đóng session hoặc restart Host).
- `terminal_timeout_requires_approval` — the standard-window gate: a terminal
  call above `TerminalLimits.StandardApprovalThresholdMs` asks under `standard`
  (that threshold equals the 30-minute hard maximum, so no allowed call reaches it
  unless the threshold is lowered), is automatic under `full_access`
  (the skip-all mode), and is denied under `plan` with the rest of terminal; a
  timeout above the protocol hard maximum is denied in every preset.
- `web_approval_required` — compatibility reason emitted only when an explicit
  ordered rule asks for Web. Canonical `plan`, `standard`, and `full_access`
  otherwise allow Web automatically; the returned authorization is
  single-use and exact-intent bound.

Standard auto-allows executable and shell launches from a workspace cwd; external
cwd and explicit ask rules still prompt regardless of repository cleanliness. Both presets launch terminal children as
the current Windows user without OS filesystem/network confinement. Full Access
removes those profile asks. The CLI exposes the same model through `agent approve` /
`agent deny`; `agent run` and `agent chat` accept `--preset
plan|standard|full_access`, `--trust-workspace`, and
`--confirm-full-access`. `--json` is accepted only with explicit trust and
Full Access confirmation.

The transcript activity feed is connection-local and transient. Runtime maps the
Core projection to an `agent.activity` SSE frame whose inner JSON contains only
the typed fields `activity_id`, `kind`, `state`, optional safe `file_name`
(basename/line range only), `line_start`/`line_end`, `symbol`, `count`, `added`, `removed`,
`duration_ms`, bounded `safe_code`, a bounded `tool_display` and `detail`, for a
terminal row the process `exit_code` its receipt reported, and for an edit row an
optional `relative_path` (and for a thinking row whose excerpt was cut, the
`reasoning_payload_id` described below). That path is present only when the model passed a
workspace-relative path: at most 16 segments and 512 characters, every segment a safe
basename, the last one equal to `file_name`. Rooted, drive, UNC and `..` paths give no
`relative_path`, because the projector never guesses where an absolute path lands.
History replay re-derives it from the recorded proposal, so older sessions show it too. It does not advance the durable event
cursor, append to the Harness event store, or enter session history.

The feed projects sixteen kinds: `thinking`, `explore`, `search`, `analyze`, `edit`,
`terminal`, `compaction`, `retry`, `todo`, `web` (`web_search` query, `web_fetch`
host, or a `browser` action as `action subject`: the host it opened, the element ref it
clicked, the key it pressed, how many characters it typed; never typed text, `eval`
source, a query or a URL's path), `mcp` ("server › tool"), `computer` (the action, never typed text), `skill`
(a loaded skill's name or a catalog search), `program` (`run_code`, never its source),
`advisor` (a consultation, naming only a model or effort the user's request asked for;
the transcript and the advice never cross), `deliverable` (`present`), and a generic `status` fallback for unknown tools. `tool_display` tells apart
listing from globbing (`List`, `Glob`), tool docs (`Docs`), terminal follow-ups
(`Output` for `terminal_read`, `Stop` for `terminal_stop`), the `Browser` among web rows,
`Search files` for a `grep` over `files` or `count` (whose `count` then names
files, not matches), and names the tools that keep the `status` kind (`Question` for `ask_user`, `Spawn subagent`,
`Message subagent`, `Wait for subagent`, `Cancel subagent`, `Apply subagent`, `List subagents`, `Create task`, `List tasks`, `Read task`, `Update task`). A `grep` row's
`detail` is the workspace-relative scope it searched and a `glob` row's is its pattern, each
only when it is plain path text; a subagent wait's `count` is how many subagents it covers.
Replay re-projects rows from recorded proposals (stored already redacted) and passes every
`detail` through the live frame's known-secret redaction again, so a secret configured after
the run was stored is hidden as well. `compaction`
reports the bounded number of covered context entries and the elapsed time of a
context compaction (the summary text never crosses the sink boundary); `retry`
reports a bounded tool transport retry attempt (any access kind, at most once
per call). Status rows can carry a bounded plain-text `detail`. Completed tool kinds
carry a bounded `duration_ms` measured from the scheduled execution.

Assistant text uses a separate typed `assistant.delta` transient frame. The
client validates its bounded UTF-8 text and step/execution identities, then
delivers it on the UI dispatcher with `(run, model_step, transient_sequence)`
deduplication. Raw transient JSON and tool-output deltas are never exposed to
the UI or durable audit.

A running thinking row's live line rides its own `agent.reasoning_preview`
transient frame: one redacted, single-line excerpt (first line of the newest
completed reasoning paragraph, at most 400 characters) plus the row's activity id,
or a reset that clears it. It is absolute state, not a delta — a dropped frame only
leaves the line one paragraph behind — and it is display text, never the full
reasoning; the row's fold still carries the bounded excerpt after the step settles,
while the live line disappears.

A settled thinking row's `detail` is an excerpt of at most 4,000 characters. When the
step's reasoning is longer, the excerpt ends with "…" and the row carries
`reasoning_payload_id` (only on `thinking` rows, a generated `payload_` id): the step's
whole reasoning, stored up to 512 KB (past that the head is kept and a closing note says
it was cut). The id is derived from the model step, so the live completion frame names it
before the step commits. A client reads the whole text on demand through
`GET /agent/v1/runs/{runId}/payloads/{payloadId}`, which passes `model_reasoning` text
through the same known-secret redaction as the excerpt. Reasoning used to be stored as
its last 8,000 characters and replayed as the first 4,000 of those.

A `steer` row (ADR 0056) carries `delivered_at` (only on `steer` rows, an ISO-8601
instant): when the run read the steer, the same instant live and on replay. The desktop
app times each reply part a steer splits off from it.

Each desktop row reads as one line: a glyph for the kind of work, a verb in the
row's tense ("Running", "Ran"), then the subject it acted on (file, command, query,
host, tool) and a mono tail of numbers (line range, result count, duration, line
delta), with an `exit N` badge for a non-zero terminal exit. A running verb sweeps;
failed rows turn danger-coloured and waiting rows warning-coloured. Thinking items may show only their elapsed
duration after completion. File edits and analysis show a basename and optional
line range; a line-addressed `read_file` row derives its range from the returned
`start_line`/`line_count` page, while a zero-line page carries none. A grouped
`Read N files` summary omits the range; only each individual and expanded read row
shows it. Search and exploration show bounded symbols or counts. The temporary
user prompt and activity items use separate collections, so durable assistant
history remains unchanged when the feed is cleared.

The desktop surface renders every kind. The TUI prints the newer tool kinds
(`web`, `mcp`, `computer`, `skill`, `program`, `advisor`, `deliverable`) as tool rows. It renders `thinking` through the
live status row and `compaction`, `retry` and non-`frames_dropped` `status` kinds
as transient status lines; tool kinds are settled by the durable tool events,
which remain authoritative when transient frames are dropped. Because the
durable `safe_summary` for a tool event is a bounded safe code rather than a
name, the TUI keeps the activity captured for each tool and prints one row per
tool when the durable completion arrives (`verb`, basename, line range and
`duration_ms` when the activity was delivered); a dropped frame degrades to a
code-only row instead of duplicating the event. Completed tool kinds
additionally expose their bounded `duration_ms` on the desktop item.

Before an Agent final reply is persisted, the reply policy strips private
markers. The resulting
visible text is the only assistant payload sent to the authenticated client,
model context, and conversation outbox. Assistant
activity is a post-commit effect; failures are bounded observations and do not
turn a committed run into a failed run. User activity is projected from its
outbox intent with the same preview-sanitized `agent` shape.

The feed is shown only after the first valid activity frame and is cleared on
terminal completion, cancellation, failure, disconnect, session replacement,
or reset. The inline surface still owns bounded status, workspace trust,
approval and Stop controls. Malformed, unknown, stale, or other
content-bearing transient frames are ignored. Raw commands, arguments, stdout,
or private payload content never reach the feed, durable audit, conversation
history, or public payload metadata.
The desktop entry point also creates a real 32-character session automatically
for the first Agent prompt when the empty conversation surface has no active
session; users do not need to send a preliminary message.

Agent requests use an opaque `correlation_id`, durable run identity, and SSE
cursor. The UI presents one active run, ignores stale or uncorrelated frames,
and reconnects by replaying durable events without duplicating history. A
disconnect marks an ambiguous request as a bounded retryable error; it never
silently replays a request that might already have committed. An approved run
rehydrates and re-evaluates its durable retained batch without a new model
proposal or duplicate proposal event; the model is never asked to reissue an
approved call. An ambiguous mutation outcome reaches the model as a failed result
with `sideEffectsPossible`, which it inspects before acting again.

The short-intent resolver may answer only an exact, high-confidence greeting
or acknowledgement locally. Corrections, filesystem/path, search, network,
current-fact, and uncertain text continue through the full model context; the
resolver does not select Agent capabilities. A stale Agent session is recovered
by creating a replacement session and retrying at most once before a run exists.

## Approval, privacy, and diagnostics

External-folder and dangerous-terminal requests use a pending approval bound to
session, request, tool version, canonical path/executable/argv/cwd/operation/
network, snapshot version, and intent hash with a 24-hour lifetime
(`ApprovalLimits.PendingApprovalLifetime`). Consumption is
first-writer-wins `approval_stale` (including `PendingApprovalStore` and the Host
approval ledger). A first deny keeps the run alive with a repair hint so
the model can adjust; only a repeated identical deny terminates the current
run with `approval_denied`,
so the model cannot immediately request the same permission again. Changed
fields and expired or moved-workspace replays return `approval_stale`. Before an allow commits, the
Host asks the Broker whether it still holds the approval pending; if not, the reply is `approval_stale`
(409) and nothing is committed. The
Broker reply carries the matcher preview plus one `authorization_token`
(60s); a durable project rule is produced only for the explicit
`allow_always` decision, and it carries the bounded pattern that decision
remembered, as the Broker builds it ([Remembered Approval](../architecture/broker.md#remembered-approval)):
a terminal run call stores the resolved executable plus at most two leading non-flag argv tokens with
the launch directory, or its `\**` subtree when outside the workspace (flag-first and shell-mode argv
stay exact), an external-directory ask on a
file stores the target's own folder as a path pattern (a missing folder or a drive or share root stores
nothing), and
`rule_asks` / `terminal_protected_path_requires_approval` never become a reusable rule.

Per tool, "Always allow" and session memory remember: for file tools, the canonical path, and for an
outside folder, the target's own folder as a durable pattern; for `run_process` and `powershell`,
the resolved executable, argv and canonical cwd (a `powershell` script exactly); for MCP `call` or
`list_tools`, the server and tool (a remembered listing never covers a call); for computer use, the exact
app list, so a request that names other apps is not covered (a request with `launch` is its own
identity); for a computer clipboard read, a rule naming `computer:clipboard_read` and nothing else; for the
browser, `open` only.
`apply_patch`, `file_restore`, `run_code`, terminal read and stop, subagent controls,
web and skill calls and browser uploads are never remembered, and `allow_always` on them is refused with
`invalid_approval_command`. Rules saved by earlier builds for MCP or computer use carry
no identity and no longer authorize, so those calls ask again. An allow of a rememberable call additionally remembers the approved
intent in
the Host's in-process session ledger (the durable pattern when one was saved,
the exact intent otherwise), and the runtime loop materializes those
entries as run-scope allow rules when it builds the next policy snapshot for
the session, so a later matching call — including later in the same run —
evaluates as allowed without another prompt. The ledger never widens the
approval: protected-path denials (where the preset carries them) still apply,
the Broker still decides every
call, external-directory approvals write no ledger entry: `allow_once` authorizes only that exact call,
while `allow_session_directory` and `allow_always` keep the session directory grant (plus the
durable rule for `allow_always`), each
entry expires after 24 hours (the approval lifetime) under a per-session cap, and the memory dies
with the session or a host restart. Ordering is
`consume one-time approval under snapshot N
→ execute already-authorized call under N → persist final receipt → build/bind
N+1 → invalidate other pending N decisions`; a host restart before dispatch
invalidates the ephemeral decision and causes safe re-evaluation, never
adapter invocation. File tools follow the same ordering with `tool.execution_requested`
persisted before dispatch and `FileRecoveryStore` for
recoverable deletes. The deterministic Broker approval probe uses
`write_file` (and `file_delete`/`file_restore`) only inside a fresh temporary
workspace, approves once, expects the replay to be denied as `approval_stale`,
closes the private session, and removes the workspace. Production WinUI
approval-card behavior remains covered independently by its UI contract tests.

Public Agent events and diagnostics may contain correlation ID, tool
ID/version, terminal status, stable error code, duration, verification state,
the fixed endpoint role, and an ephemeral endpoint hash. They must not contain
arguments, output values, prompts, replies, paths, scripts, stdout/stderr,
credentials, device names, or native exception text.

See [Verification](verification.md) for the separate contract, adapter, and
explicit opt-in native evidence classes. Deterministic evidence does not prove
that an arbitrary terminal command changed a live external application or
device.

## MCP servers

[ADR 0025](../adr/0025-mcp-servers-through-the-broker.md) and
[ADR 0035](../adr/0035-mcp-streamable-http.md) define this surface. Servers are
declared only in the user's own `%USERPROFILE%\.ru\mcp.json` or by an enabled user plugin whose
commands the user approved (named `<plugin>-<server>`; the user's own name wins, see
[ADR 0044](../adr/0044-user-plugins.md)); a workspace file is never read,
and the file is a structured protected path, so the agent cannot change it in `plan` or
`standard`:

```json
{"servers":{"github":{"command":"npx.cmd","args":["-y","@modelcontextprotocol/server-github"],
  "env":{"GITHUB_PERSONAL_ACCESS_TOKEN":{"credential":"ru-mcp-github"}},
  "description":"GitHub issues and pull requests","timeout_seconds":60}}}
```

Names are `[a-z][a-z0-9_-]` up to 32 characters; `cwd`, when given, must be absolute;
`"enabled": false` hides a server; at most 32 servers are read from a file of at most 256 KB,
and at most 64 servers are merged with plugin servers. Oversized, unreadable or malformed
files and server truncation add bounded diagnostic codes to `mcp list_servers`
(`mcp_config_oversized`, `mcp_config_unreadable`, `mcp_config_malformed`,
`mcp_config_servers_truncated`, `mcp_config_merged_truncated`).
An `env` value is literal text or `{"credential": "<name>"}`, a Windows Credential Manager
generic entry (for example `cmdkey /generic:ru-mcp-github /user:mcp /pass:<token>`) read
only when the server starts. Resolved credential values are redacted from every result and
error the tool returns.

For stdio, the Broker execution runtime starts a server on its first `list_tools` or `call`, at most one
instance per Host, inside a kill-on-close job object, as the current Windows user with the
credential-stripped agent environment plus its declared variables. The server starts
suspended and joins the job before its code runs, so descendants it creates are covered
by the same cleanup. A server whose
declaration changed or that exited is restarted; all servers stop with the Host. Startup is
bounded to 20 seconds and each request to the server's `timeout_seconds` (default 60,
at most 1,800, the foreground terminal maximum). `arguments` is a JSON object encoded as a string (at most 64 KB) and follows
the schema `list_tools` reports. Text, structured content and resource-link metadata
are returned within the shared 256 KB bound and marked `untrusted`; images and
other unsupported content are counted, not returned. Failures are named:
`mcp_server_unknown`, `mcp_server_unavailable` (with the server's last stderr, redacted),
`mcp_credential_missing`, `mcp_arguments_invalid`, `mcp_timeout`, `mcp_error` and
`mcp_unavailable`. Ru does not confine what a server does once it runs.

An explicit remote declaration instead uses:

```json
{"servers":{"remote":{"transport":"streamable_http","url":"https://mcp.example.com/mcp",
  "bearer_credential":"ru-mcp-remote","timeout_seconds":60}}}
```

This transport pins MCP **2025-11-25**, supports JSON POST responses and
request-scoped SSE, and retains the same `ExternalTerminal` approval decision.
Only HTTPS or loopback HTTP is accepted; redirects and transport fallback are
disabled. Session and protocol headers are validated. Authentication failure is
`mcp_auth_required`, an expired session is `mcp_session_expired`; neither replays a
tool call. Bearer credentials use the existing user credential store. OAuth login
and refresh, autonomous GET streams, prompts, resource reads and sampling are
not implemented. Resource links are metadata, not automatically fetched content.

[Browser automation](browser-automation.md) shows how to attach a Playwright or Chrome
DevTools server for DOM, console and network access, and which of its tools to keep asking for.

## Computer use

[ADR 0031](../adr/0031-computer-use-through-the-broker.md) defines this surface. It is always
on, with no setting. A new run pins it with its provider, and only a model that accepts
images gets the tool, so a run never changes mid-way. The permission preset and the
per-app grants below decide what it may control.

The Marketplace's **Cua Driver** plugin ([ADR 0044](../adr/0044-user-plugins.md)) is a separate
path: an MCP server reached through the `mcp` tool, not this tool. It follows MCP policy
(`plan` denies, `standard` asks for each call) but not the app grants, protected-app list or
`computer` stop chord described here, and Cua's own permission mode applies inside it. The plugin's
program is a pinned Cua Driver release that Ru downloads when the user turns the plugin on, checks
against a SHA-256 and Cua AI, Inc.'s signature, and keeps under `%LOCALAPPDATA%\Ru\runtimes`.

Plugin MCP servers follow the same MCP policy. A plugin may read only Credential Manager entries named `ru-mcp-…`
(its page stores them), may run a pinned download (Cua Driver, GitHub MCP Server) or a pinned-version `npx` package
(Chrome DevTools, launched as `cmd.exe /c npx`, where Node's own integrity check applies and Ru adds no hash), and a
bare `npx.cmd` command failed under Ru's launcher in a plugin (untested for `~/.ru/mcp.json`).

- `list` returns monitors (primary first) and apps with visible windows, each marked
  `granted`, `not_granted`, `full_access` or `protected`; window titles appear only for apps
  with access.
- `request_access` takes 1 to 8 executable names (`notepad.exe`; a bare name gains `.exe`)
  in canonical order. In `standard` it asks once; approving records an **app grant** for the
  rest of the Agent session. "Always allow" saves a project rule for exactly that app list, so a later request that names other apps is not covered by it.
- Actions run in the [background](#background-mode) unless they pass `mode: "foreground"`
  (ADR 0067 decision 5, 2026-12-15). Foreground mode takes over the user's pointer and keyboard;
  `move`, `drag`, `focus`, `modifiers` and key combinations exist only there, and without a mode
  they fail with `computer_foreground_required` before anything is sent. Ru never switches
  modes by itself. Input without `app` and without a mode is refused with a hint that
  `mode=foreground` takes the pointer; `screenshot` without `app` is still the whole monitor.
- `focus` (foreground only) takes one `app` and brings its topmost window to the front, restoring it when
  minimized. In `standard` the app needs a grant. Ru activates the window without sending
  any input to the window it replaces. Use it when another window covers the app.
- `screenshot` returns a PNG of one monitor, at most 1,280 px on the long edge, through the
  [image read](#image-reads) path, so only a model that accepts images receives it and only
  the newest four images reach a request. It shows the whole monitor in every preset: since
  2026-12-02 `standard` no longer blacks out apps without access (the owner's choice), so a
  screenshot can show any window on screen. With `mode: "foreground"` and a granted `app` it is a
  crop of that app's window as it shows on screen, not masked, and becomes the app's foreground
  frame: later foreground pointer actions that name the same `app` use its pixels, while the
  window's handle, process and on-screen bounds still match (`computer_display_changed`
  otherwise; `computer_screenshot_required` before the first one). The latest image sets the
  frame: a later monitor screenshot drops every app's window frame and a foreground `inspect`
  drops its app's, because both report monitor-frame coordinates, so a pointer action with `app`
  then fails with `computer_screenshot_required` instead of landing elsewhere. The Host passes the run's pinned image-input decision to
  both `read` and `computer`; before 2026-11-05 only `read` received it, so every screenshot
  failed with `image_unsupported_by_model`.
- `inspect` takes one granted `app` and lists the UI Automation elements of its top window
  (`id`, `role`, `name`, `x`, `y`, `w`, `h`, and `enabled: false` when disabled), at most 150, with
  `truncated_from` when more were visible. Without a mode it reads in the background; the rules
  below for covered parts apply with `mode: "foreground"`. It does not need image input itself, but the tool is
  still advertised only to runs whose model accepts images. The Broker reads the tree one level
  at a time and never reads below an offscreen element, so a background browser tab's subtree
  is not read; an element is then listed only when its centre lies in the window's own visible
  region before and after the read, so covered parts and other windows do not appear, in any
  preset. Coordinates use the frame of a screenshot of that monitor (`width`,
  `height` in the result): the latest screenshot's frame when one exists, otherwise `inspect`
  establishes it, so pointer actions work after `inspect` alone. A target that does not answer
  UI Automation within eight seconds fails with `computer_inspect_timeout`.
- In foreground mode `click`, `move`, `drag` and `scroll` take `x` and `y` in pixels of that
  monitor's latest screenshot or `inspect` frame, or with `app` of that app's foreground
  screenshot. `type` sends up to 2,000 characters and `key` a chord such as
  `ctrl+s` to the foreground window; with `app` they first bring that granted app to the front
  and fail with `computer_focus_refused` if it does not keep the focus. Before each input event
  the Broker resolves the target window again.
- **Element ids** (ADR 0067 decision 2). Each element `inspect` lists has an id such as `e12`,
  kept per app window while UI Automation reports the same runtime id for it, so it survives
  scrolling, moving and later inspects. `click`, `scroll`, `set_value` and `perform` (and those batch steps)
  accept `element` with `app` instead of `x`, `y`; the Broker reads the element again and acts on
  its current centre, and the result echoes `element`. An id that no longer resolves, or whose
  element is offscreen, disabled, outside the window or (in foreground mode) covered, fails with
  `computer_element_stale` and nothing is sent; ids are dropped when the window is replaced or
  the run releases the desktop. Apps that report no runtime id get an id tied to the element's
  name and bounds, which changes when it moves.
- **Element actions** (ADR 0068 decision 2).
  - **What `inspect` lists.** Each listed element that offers a UI Automation operation has
    `actions`, drawn from `invoke`, `toggle`, `select`, `expand`, `collapse`,
    `scroll_into_view` and `set_range`. It also shows the state those act on: `toggled`,
    `expanded`, and `min`, `max` and `value`.
  - **Shortened names.** `select` also stands for `add_to_selection` and
    `remove_from_selection`. An expandable element lists only the one of `expand` and
    `collapse` that applies.
  - **Read cost.** Actions are read only for the elements an inspect may list, at most 300.
    Each takes about 3 ms, so up to about one second.
  - **`scroll_into_view`.** It helps an item that is only partly visible, so `inspect` lists it
    only when a corner of the element is out of view. `perform` still accepts it on any element
    that supports it. Items scrolled fully out of view are offscreen, so `inspect` does not list
    them.
  - **`perform`.** It takes `app`, `element` and `operation`, plus `value` for `set_range`, and
    runs that operation through UI Automation on the element, found again by its runtime id. It
    always runs in the background (`mode=foreground` is refused), so a covered window works.
  - **Failures.** An operation the element no longer offers fails with
    `computer_operation_unsupported`. A `value` outside `min` to `max` fails with
    `computer_arguments_invalid`. Nothing is sent in either case.
  - **Result.** It reports `via: ui_automation:<operation>`, and `focus_taken` and
    `focus_restored` as background `click` does. `click` is unchanged: it still uses the first
    operation an element supports.
- **Changes only** (ADR 0067 decision 3). `inspect` with `changes: true` returns `changes`
  (`added` and `changed` elements in full, `removed` ids) and `full: false` when it can compare
  with that window's previous inspect in the same frame; otherwise, or when the change list would
  be longer than half the full list, it returns the full `elements` list and `full: true`.
- **Waiting for the user** (ADR 0067 decision 1). Before the first event of foreground input
  (pointer actions, `type`, `key`, `focus`, and `request_access` with `launch`), the Broker waits
  until the user has not typed or moved the mouse for 500 ms, at most 2 s, and otherwise fails
  with `computer_user_active` before sending anything. Ru reads the user's input through Raw Input
  on a message-only window while a run controls the desktop, and tells its own injected input
  apart by a tag in `dwExtraInfo`. If that watch cannot start or stops reporting, foreground input
  fails with `computer_activity_unavailable`. Background input, observation, `set_value`, `wait`
  and clipboard actions do not wait.
- **The user in the app** (ADR 0068 decision 1).
  - **When the watch runs.** From the run's first computer action until it releases the
    desktop or goes idle.
  - **What it records.** For each key, the process of the focused top-level window. For each
    button press or wheel turn, the process of the window under the pointer or holding mouse
    capture; wheel turns follow the system's routing. Pointer movement alone is not recorded,
    and neither are keys or positions.
  - **When input fails.** Input to an app fails with `computer_user_in_window` before anything
    is sent if the user acted in any of that app's windows since Ru last observed it. Input here
    means `click`, `move`, `drag`, `scroll`, `type`, `key`, `set_value` and `perform`, in either
    mode and in a batch.
  - **What counts as observing.** A `screenshot` or `inspect` of the app, or a monitor
    screenshot that shows one of its windows. An app the run never observed counts from the
    run's start. After the watch restarts from idle, every app waits for a new observation.
  - **Reporting.** A `screenshot` or `inspect` of an app reports `user_acted: true` when the user
    acted in it since the previous observation. A monitor screenshot moves the baseline without
    reporting it.
  - **False positives.** A click on the taskbar or the desktop counts as input in
    `explorer.exe`.
  - **No watch.** If the watch cannot report, every input action fails with
    `computer_activity_unavailable`. Observation still works.
  - **Minimized windows.** When an app Ru acted in turns up minimized,
    `computer_window_minimized` says the user may have minimized it to stop Ru there.
- `wait` pauses for `ms` (100 to 10,000, default 1,000) and reports the focused app, with its
  title only when the app has access. The stop hotkey ends a wait at once. With `app`, a granted
  app, it also reports `user_acted`: whether the user typed or clicked in that app since Ru last
  observed it. This does not count as observing, so input still needs a new screenshot or
  inspect after the user acted.
- `zoom` takes `x`, `y`, `w`, `h` (at least 8 px each) in pixels of a monitor's latest
  screenshot and returns that region at up to full physical resolution, to read small text on
  a high-resolution monitor. It needs a screenshot first and
  keeps the screenshot's frame, so later pointer coordinates are unchanged.
- `click`, `drag` and `scroll` accept `modifiers` (`ctrl`, `shift`, `alt`, joined with `+`),
  pressed for that action only and always released, even when it fails.
- `request_access` with `launch: true` also starts each requested app that is not running,
  with no arguments, and waits up to ten seconds for its window; the result lists `launched`,
  `launch_failed` and `not_running`. The executable is found through App Paths, the Windows
  directories, absolute PATH entries and app execution aliases, never Ru's working directory.
  Shells, interpreters and script or installer hosts (for example `python`, `node`, `wsl`,
  `wscript`, `mshta`, `msiexec`) are never started (`computer_launch_refused`). A launching
  request is approved separately from a plain grant, and "Always allow" on one does not cover
  the other. An app whose window belongs to another executable (Calculator's `calc.exe` starts
  `CalculatorApp.exe`) stays in `not_running`; call `list` and request access for that name.
- `clipboard_write` sets up to 10,000 characters of clipboard text, for example to paste a
  long text with `ctrl+v`. `clipboard_read` returns up to 10,000 characters (`truncated_from`
  when longer, `empty` when the clipboard holds no text). In `standard` it asks each time until
  the user answers "Always allow", which saves a project rule naming only `computer:clipboard_read`;
  a broader allow rule never covers it.
- `batch` runs 1 to 10 `focus`, `click`, `move`, `drag`, `scroll`, `type`, `key`, `set_value`, `wait` or
  `clipboard_write` steps in one action and stops at the first failure, naming the step
  (`Step 2 (click): …`). The last step may be a `screenshot` (foreground, or `mode: "background"`
  with `app`); its image is the batch's image, so acting and looking at the result cost one model
  step instead of two. A screenshot anywhere else is refused, and a model without image input is
  refused before any step runs. Each step checks its target as a single call does; an `app` that a
  step names is checked by policy for the whole batch.

### Background mode

Background mode, with a granted `app`, works on that app's top window while other windows
cover it, without moving the user's pointer, pressing keys on their keyboard or keeping their
focus (ADR 0031, amendment 2026-12-01). It applies to `screenshot`, `inspect`, `click`, `scroll`,
`type`, `key` and `set_value`; `set_value` always runs in the background. Since ADR 0067
(2026-12-15) it is the default whenever `mode` is omitted; `mode: "background"` still names it.

- `screenshot` captures only that window as it draws itself (`PrintWindow` with full content),
  covered or not, so it needs no masking. A minimized window draws nothing and fails with
  `computer_window_minimized`.
- `inspect` lists the window's elements that are not offscreen, covered parts included, because
  the whole window belongs to the granted app.
- Coordinates are pixels of the window's latest background `screenshot` or `inspect` frame. The
  window's handle, process and bounds must still match the frame (`computer_display_changed`
  otherwise), and grants, protected apps and elevation are checked before every action as in
  foreground mode.
- `click` (left, single) first asks UI Automation for the innermost control under the point that
  can be invoked, toggled, selected or expanded; other clicks, and points with no such control,
  are posted as window messages to the child window under the point. `scroll` uses the UI
  Automation scroll pattern, then wheel messages. `set_value` replaces the text of the editable
  field at the point. `type` and `key` post characters or one key without modifiers to the field
  at `x`, `y`, or to the window's own focused control when no point is given; an app in the
  background often has none, so pass the point. Text goes in at that field's caret.
- The result's `via` names the mechanism (`ui_automation:invoke`, `ui_automation:set_value`,
  `window_message`, …). Some apps raise themselves when UI Automation acts on them (a WinForms
  button, the UWP Calculator); Ru then gives the focus back to the window that had it and reports
  `focus_taken` and `focus_restored`.
- An app that accepts neither fails with `computer_background_unsupported` and nothing is sent;
  Ru never falls back to foreground input. UWP and WinUI input windows
  (`Windows.UI.Core.CoreWindow`, `InputSiteWindowClass`, …) and Chromium windows
  (`Chrome_WidgetWin_1` and its relatives, as in Electron apps) ignore posted messages, so only their UI Automation controls
  work in the background. A Chromium browser started normally exposes only its own toolbar to UI
  Automation, not the page, so websites belong to the [browser](#browser) tool, which never touches
  the user's pointer. Modifiers, chords, `move`, `drag` and `zoom` need foreground mode.
- Failures name the pointer-free route first: `computer_window_not_visible` points at
  background inspect, and a Chromium refusal points at the browser tool and `set_value`. The model
  follows these hints, so they never suggest foreground mode as the first step.

`via: window_message` means the messages were posted, not that the app acted on them; the next
background screenshot shows whether it did. A background screenshot holds the window itself, not
its separate popup windows such as dialogs and menus.

Measured on Windows 11 (2026-12-01) with every target fully covered by another process's
window: Notepad, Paint, Calculator and Edge captured correctly; UI Automation set Notepad's text
(spike), invoked Calculator's digits and a WinForms button, set a WinForms text box, toggled a
check box and scrolled a list; posted characters reached Notepad's editor (spike) and posted
characters and keys a WinForms text box. Calculator ignored posted clicks and Edge's window ignored
posted characters and keys, so both are refused by name (`Windows.UI.Core.CoreWindow`, the
`Chrome_WidgetWin_*` classes). UI Automation invoked a button and set a field in an Edge page only
when Edge ran with `--force-renderer-accessibility`; started normally, Edge listed no page elements,
even on a second `inspect` three seconds later. The user's pointer did not move and their
foreground window stayed in front. Firefox, DPI-unaware apps on a scaled monitor and games were not
measured.

### Agent cursor

While a run uses computer use, Ru draws its own cursor where it acts: a round-cornered arrow about the size of the system pointer, with a white rim and soft shadow, and a
pill-shaped tag with the app's name in the same colour; violet in foreground mode and teal in background mode, gliding to each new point and ringing
on a click. It is a click-through, no-activate, topmost layered window owned by the Broker (its own
thread, like the stop hotkey), excluded from screen capture (`WDA_EXCLUDEFROMCAPTURE`) and from
hit testing, so it never receives input, never covers a target for `WindowFromPoint` and never
appears in a screenshot. It hides when the run releases the desktop or ends, when the user presses the stop
hotkey, and after 20 seconds without actions. A desktop that refuses the window leaves computer use
working without it.

### Agent border

Ru also lights a glowing border around the window it works in ([ADR 0073](../adr/0073-a-glowing-border-marks-the-window-computer-use-works-in.md)),
after DeepSeek Harness's computer-use border: every action or observation of a granted window lights it, in
the cursor's colour for the mode (violet in foreground, teal in background). A dark border enters in two
seconds, the outline drawing from the side midpoints to the top and bottom centres before the glow spreads;
a lit border moves to the next window or changes colour without replaying that. It sits directly above the
target in z-order, so windows in front of the target cover it too, and it follows the window as it moves,
resizes, minimizes or closes. It fades over a second when the run releases the desktop or ends, when the user
presses the stop hotkey, and 60 seconds after the last action that lit it; with Windows' animations off it
neither enters nor fades. Like the cursor it is click-through, no-activate and excluded from capture and hit
testing, and a desktop or GPU that refuses it, or refuses capture exclusion, leaves computer use working
without it. The first border of a Host process can take about a second to appear while its shaders compile.

UWP apps such as Calculator are named by their own executable, not by
`ApplicationFrameHost.exe`, which can never be granted. The Windows 11 Start menu belongs to
`StartMenuExperienceHost.exe`, so typing into it after `win` needs that app's access too.

Named failures: `computer_app_not_granted`, `computer_app_protected` (Ru, terminal hosts,
`cmd`/`powershell`/`pwsh`, sign-in and elevation UI, and any process that hosts a running Ru
CLI, such as an editor's terminal, in every preset), `computer_target_changed` (the window
under the pointer or in front changed during a click or while typing),
`computer_target_elevated`, `computer_key_not_allowed` (the Windows key without
`explorer.exe` access), `computer_screenshot_required`, `computer_display_changed`,
`computer_point_outside_screenshot`, `computer_app_not_running` and `computer_focus_refused`
(focus found no window, or Windows kept another window in front), `computer_busy` (another run holds the desktop until it
ends or is idle for two minutes), `computer_desktop_unavailable` (locked or secure desktop),
`computer_stop_unavailable` (the stop hotkey could not be registered),
`computer_stopped_by_user`, `computer_root_run_required` (a `run_code` program; coding children call it directly under their role allowlist),
`computer_window_not_visible` (inspect found the app minimized, covered or off every monitor),
`computer_inspect_timeout`, `computer_inspect_failed`, `computer_launch_refused`,
`computer_background_unsupported`, `computer_background_failed` (the control refused, for example
while disabled), `computer_background_timeout` (the app did not answer UI Automation in eight
seconds; the action may still have happened), `computer_window_minimized`,
`computer_capture_failed`, `computer_user_active`, `computer_activity_unavailable`,
`computer_element_stale`, `computer_foreground_required`, `computer_user_in_window`,
`computer_operation_unsupported`,
`computer_clipboard_unavailable` (another program held the clipboard) and
`image_unsupported_by_model` (its detail points a text-only model at `inspect`).

The tool is the only path through which these checks apply. A `powershell` or `run_code`
script runs as the user and can drive UI Automation or synthetic input itself, which bypasses
app grants, masking, the protected-app list and the stop hotkey; the tool description tells the
model never to do that, but this is guidance, not confinement (see ADR 0031, amendment
2026-11-05).

**Ctrl+Alt+Backspace** (or **Ctrl+Alt+Pause** on keyboards that have it) stops computer use at any time: it cancels the action in flight and
cancels the controlling run. Observation actions report no side effects and may repeat;
input actions are not structured source edits and do not change verification (ADR 0039). Ru does not confine
what a granted application does with the input.

## Browser

[ADR 0055](../adr/0055-built-in-browser-tool-through-the-broker.md) defines this surface. Ru
launches an installed Chromium browser (Microsoft Edge, Google Chrome, Brave, Vivaldi, Opera,
Chromium or Arc) and drives it over the Chrome DevTools Protocol, or launches Mozilla Firefox
(129 or newer) and drives it over WebDriver BiDi, so the Agent can read a page and act on it
without an external MCP browser server. The Chromium family is preferred when several browsers
are installed; `RU_BROWSER_EXE` pins one browser explicitly. The tool is advertised to a new
root run that pinned the built-in marker; a run pinned before the marker never sees it, and
review children and `run_code` programs never receive it; coding children may use it under the
same role allowlist and parent policy ceiling.

- `open` starts the browser with an ephemeral `--user-data-dir` under
  `%LOCALAPPDATA%\Ru\browser` (Chromium family) or `-profile` under the same root (Firefox) and,
  optionally, navigates to `url`. The profile holds no cookies or sign-ins and is deleted on
  `close` and on Host exit. One browser process serves the Host, and each agent session has
  its own tabs. With **Customize → Plugins → Keep browser sign-ins** on,
  new runs use Ru's persistent profile under `%LOCALAPPDATA%\Ru\browser-profile\<family>`
  instead: Ru's own profile, never your browser's, kept between sessions so sites signed in
  there stay signed in. `open` then reports `profile: persistent`. To sign in yourself, ask Ru to
  open the browser with `headless: false`: when no page is open the browser restarts with a
  visible window, and you sign in there. A visible browser closes when its last page closes,
  so no window stays behind. Only one Ru Host can run the profile at a time
  (`browser_profile_in_use`); delete that folder to sign out of everything.
- The Chromium family (Edge, Chrome, Brave, Vivaldi, Opera, Chromium, Arc) is preferred when
  several browsers are installed and is driven over CDP. Firefox 129 or newer is driven over
  its built-in WebDriver BiDi server (no geckodriver or Selenium); an older Firefox fails as
  `browser_launch_failed`. `RU_BROWSER_EXE` pins a specific executable when needed.
- `navigate` loads an absolute `http` or `https` URL. `file:`, `javascript:`, `data:` and other
  schemes are refused (`browser_invalid_url`). Loopback and private addresses are allowed so a
  local development server can be driven.
- `snapshot` returns the title, URL, visible page text and the interactive elements with refs
  (`e1`, `e2`, …), role, name, value and state. Take a new snapshot after navigation or when
  the page changes. At most 150 elements and 20,000 text characters are returned.
- `click` clicks a snapshot ref with a trusted CDP pointer event; `type` focuses a ref (or the
  focused element when `ref` is omitted) and inserts text; `fill` sets an input, textarea or
  contenteditable value and dispatches `input`/`change`; `press` sends `Enter`, `Tab`,
  `Escape`, `Backspace`, `Delete`, arrows, `Home`, `End`, `PageUp`, `PageDown`, `Insert` or
  `Space`.
- `eval` runs one JavaScript expression in the page and returns its JSON value. `console` and
  `network` return bounded recent console entries and network requests. `wait` pauses 100 to
  10,000 ms. `close` closes the session's page; calling it again is a no-op.
- `batch` runs 1 to 10 page actions in one tool call: `steps` is an array of objects with the
  same fields as a single action. `open`, `close`, `screenshot`, the tab actions and `upload`
  cannot be nested, and a batch needs the page opened by a prior `open`. Steps run in order on
  the active tab and stop at the first failure;
  the failure detail names the step (`Step 2 (click): …`). Use it to fill a form, click and
  verify in one model step instead of paying one model step per action; take a snapshot
  before a batch when the steps need refs. The whole batch is one policy decision: `plan`
  denies it, `standard` allows it after `open` under the same session grant as a single
  action, and `full_access` allows it.
- `screenshot` returns a PNG of the viewport (1280×800 by default) or of one `ref` scrolled
  into view, through the [image read](#image-reads) path; a model that does not accept images
  gets `image_unsupported_by_model`.
- `find` takes `query` and lists up to 30 visible elements whose accessible name or text
  contains it (`truncated_from` when more match), deepest match first. Their refs are added to
  the latest snapshot's, so earlier refs stay valid; a new snapshot numbers them again.
- `hover` moves the trusted pointer over a ref. `select` picks an option of a `<select>` ref by
  `value` (its value or visible label; `browser_select_invalid` lists the options when none
  matches). `scroll` scrolls a `ref` into view, or scrolls the scrollable area under the
  viewport centre (the page when none) by `direction` and `amount` steps of 100 px (default 5);
  the result reports the new offsets and `at_end` when nothing moved.
- `back`, `forward` and `reload` move through the active tab's history and wait until another
  document or url has loaded; `browser_timeout` after 10 s (20 s for reload) usually means
  there is no page in that direction.
- JavaScript dialogs never block a page: alert and beforeunload are accepted and confirm and
  prompt dismissed, unless `dialog` with `accept` (and `text` for a prompt) set the answer for
  the next dialog. Every answered dialog appears in the next result as `dialogs` (`kind`,
  `message`, `accepted`).
- A session has up to 8 tabs. A page that opens another (`window.open`, `target=_blank`) adds a
  tab, reported as `new_tabs` (closed with `reason: tab_limit` past the limit). `tabs` lists
  them with url, title and the `active` one; `new_tab` opens one (optionally at `url`) and
  makes it active; `switch_tab` and `close_tab` take `tab` (1-based; close_tab defaults to the
  active tab and never closes the last one). Every page action works on the active tab, and
  `close` closes all of them.
- `upload` sets `paths` (1 to 10 workspace files, each at most 100 MB) on an
  `<input type=file>` ref; one path unless the input takes several. Paths outside the workspace
  are refused, a protected file is denied in `plan` and `standard`, and `standard` asks on
  every upload, bound to those exact files. The approval names the files, not the page that
  receives them, so check which page is open before you approve. An allow rule covers uploads only
  when it names `browser:upload`; a broader allow rule never does.
- A browser that dies while starting fails with `browser_launch_failed` naming the executable, the
  exit code, how long it lived, whether it used Ru's persistent profile, and the last characters it
  wrote to stdout or stderr; Chromium starts with `--enable-logging=stderr --log-level=2` so its
  errors land there.
- Named failures include `browser_unavailable` (no Edge/Chrome found), `browser_launch_failed`,
  `browser_not_open`, `browser_invalid_url`, `browser_element_not_found`, `browser_ref_invalid`,
  `browser_navigation_failed`, `browser_timeout`, `browser_eval_failed`, `browser_key_invalid`,
  `browser_arguments_invalid`, `browser_screenshot_failed`, `browser_select_invalid`,
  `browser_tab_invalid`, `browser_tab_limit`, `browser_upload_target_invalid`,
  `browser_upload_paths_required`, `browser_upload_path_invalid`, `browser_upload_file_missing`,
  `browser_upload_file_too_large` and `browser_profile_in_use`.

`plan` denies every browser action. In `standard`, `open` runs without asking (since
2026-12-02, the owner's choice; it runs Ru's own isolated profile, never the user's) and starts
the session's page; later actions are allowed by policy and fail closed until that page exists.
`upload` asks every time. The browser runs with the user's rights, and `eval` runs arbitrary page
JavaScript, so treat a snapshot or a page's content as untrusted; the `standard` and `plan`
presets are the boundary. Ru does not confine what
a visited page does. The MCP recipe below still exists for Playwright's full API, Chrome
performance traces and Lighthouse audits.

## Session goal

The `goal` tool keeps one session goal: the outcome the user wants from the whole session,
in at most 500 characters ([ADR 0069](../adr/0069-a-durable-session-goal.md)). It is
different from the latest request, which the work state shows as `User goal` and replaces on
every message. `action` is `set` (with `objective`), `complete` or `clear`. The Broker
validates the call and echoes it, touching neither disk nor network; the Host's work-state
reducer stores the goal from the successful receipt, with the run and event that set it. A
failed or unreadable call leaves the goal as it was. The goal is carried into every later run
of the session, through compaction, handoff and a Host restart, and rendered on its own
`Session goal [open|completed; …]` line above `User goal`.

The tool is advertised only to root runs whose provider selection carries `_ru_goal_v1`,
which every new run pins; runs pinned earlier and subagents never see it. It is read-class,
needs no approval and cannot be remembered as an approval rule. The description tells the
model to set a goal only when the user states or asks for one, to complete it only after
checking, and to clear it when the user drops it. Nothing continues a run because a goal is
open: the run ends as it always does ([ADR 0048](../adr/0048-no-continue-gate.md)).

The user reads the goal with `/goal` in the terminal UI or the desktop composer. The command
answers `goal` with `goal`, `status` (`open`, `completed` or `none`) and `set_in_run`, works
on a finished run, and takes no arguments: the user changes the goal by asking Ru.

## Presented files

The `present` tool shows the user one finished file per call ([ADR 0070](../adr/0070-present-declares-a-workspace-file.md)).
`path` must be relative to the workspace root (an absolute path fails as `present_path_not_relative`);
`description` is optional (at most 200 characters). The Broker checks that a regular file exists
there and returns its workspace path, name and size; it reads no bytes. Failures:
`present_not_found`, `present_not_a_file`, `present_path_protected`, `present_outside_workspace`.
It is read-class, root-only and pinned as `_ru_present_v1` for new runs. The transcript shows a
`Deliverable` row; in the desktop app clicking it opens the file in the read-only preview, and the
app never launches the file with its default application.

## Advisor

The `advisor` tool lets the main model ask a second model for guidance while it works
([ADR 0047](../adr/0047-advisor-consultation.md)). Each session has its own advisor, and a new
session has none. The user picks it with `/advisor` in the terminal UI or in the desktop
composer, where `/advisor` opens the model picker to choose it and `/advisor off` turns it
off; it applies to that session's next run. Any
configured provider works, including one different from the main model's. A new root run
pins the choice as `_ru_advisor_v1`, with the effort saved for that model by `/reasoning`
(or the model's default). With no advisor selected the run still sees the tool, so the user
can name one in their request.

When the model calls `advisor`, the Host builds a quoted transcript from the run's portable
history (the agent's model, preset, tool purposes, instructions and runtime references, then
user messages, the agent's text, tool calls and their bounded results, runtime snapshots and
compaction summaries), sends it in one tool-less request, and returns the advice as the tool
result. Ru's base agent prompt is the request's system prompt, so it is not quoted twice. Each
consultation's tokens are recorded as a usage report under the advisor's model: the desktop
usage view bills them on that model's rates and never counts them as the run's context. Provider-native blocks (reasoning, encrypted content, provider
search blocks) and images never cross; each omitted image leaves a placeholder line. The
advisor's provider therefore receives the file contents, terminal and MCP output the run has
read: selecting an advisor is consent to that for new runs.

Ru sets no cap on consultations or advice length. The remaining bounds are the advisor
model's context window (older entries between the task and the newest stretch are dropped
first, the user's latest request is always kept, and the result says `history_shortened`),
the 1,000,000-character prompt bound,
run Stop, the provider timeout and three attempts for transient failures on the same model.

`model` and `effort` are accepted only when the run's own user prompt names them, the rule
child models use; a model resolves only to an exact catalog id of a signed-in provider.
The call must be alone in its step. Review children never consult; a coding child may consult
only the inherited pinned advisor and cannot name a `model` or `effort` from its model-authored
brief. The Host never re-sends a
consultation: a run restarted mid-consultation goes through ordinary run recovery, and an
advisor call in a resumed batch returns `advisor_interrupted`, after which one identical
retry is allowed. Named results:
`advisor_not_selected`, `advisor_unavailable`, `advisor_subagent_denied`,
`advisor_must_be_alone`, `advisor_interrupted`, `advisor_arguments_invalid`,
`advisor_provider_failed`, `advisor_refused`, `advisor_incomplete`,
`advisor_context_too_large`, `advisor_model_user_request_required`,
`advisor_effort_user_request_required`, `advisor_model_unavailable`,
`advisor_model_ambiguous`, `advisor_catalog_unavailable` and `advisor_effort_unsupported`.
A failed consultation never fails the run, and finishing after one is not a failed tool. Its
hint ends with a content-free detail in parentheses (a stage and code, such as
`prepare_failed:provider_session_missing`, or the estimated and maximum token counts), so the
receipt explains the failure. A request the provider cannot be prepared for is
`advisor_provider_failed`; only a request that is too large is `advisor_context_too_large`. The
consultation carries the run's session, so providers that route by conversation (OpenCode)
accept it.
Advice is untrusted model output: it grants nothing and is not verification evidence.

The model decides when to consult; Ru recommends once. When a root run whose user selected an
advisor (one that resolved when the run was pinned) is about to finish, and the latest tool step
was not an `advisor` call, the final reply is held once with an `advisor_recommended` note
recommending a consultation. The model may call `advisor` or give its final reply again, which
completes the run. The Host never consults on the model's behalf, and children, runs without
tool work and runs with no advisor selected are never held.

## Hooks

`~/.ru/hooks.json` and `<workspace>/.ru/hooks.json` can bind shell commands to tool calls:

```json
{"hooks":{"PreToolUse":[{"matcher":"powershell|run_process|edit_file","command":"scripts\\check.cmd","timeout_seconds":30}],
          "PostToolUse":[{"matcher":"write_file|edit_file|apply_patch","command":"scripts\\after-edit.cmd"}]}}
```

`matcher` is a case-insensitive regular expression over the whole tool id (omit or `*` for all tools); `timeout_seconds` is 1-120 (default 30). The Host decorates the tool gateway: a **PreToolUse** hook runs before policy evaluation, and exit code `2` rejects the call with the code `hook_blocked` and its stderr (first 200 characters) as the model-visible hint, so no approval is requested. Any other non-zero exit, a timeout or a start failure never blocks. A **PostToolUse** hook runs after the receipt and cannot change it.

Two run-level events use the same file. **UserPromptSubmit** runs when a run is created, before anything of it is written; exit code `2` refuses the prompt with HTTP 422 `prompt_blocked_by_hook` and the hook's stderr (first 200 characters) as the message, so no run exists. It also runs for a steer sent into a working run (ADR 0056), before the steer is stored; exit code `2` refuses the steer the same way and the run is unchanged. Its stdin carries `event`, `session_id`, `workspace`, `workspace_trusted` and `prompt` (null with `prompt_omitted: true` above 32 KB). Until the workspace is trusted only the user's own `~/.ru/hooks.json` prompt hooks run, and they start in the user's profile folder so `cmd.exe` cannot resolve a bare program name against workspace files. A `plan` run never runs the workspace's prompt or Stop hooks, even when trusted, and its user hooks start in the profile folder too; stdin's `workspace` still names the workspace. **Stop** runs once when a run finishes, without being waited for, with `event`, `run_id`, `session_id`, `workspace`, `workspace_trusted`, `status` and `terminal_error_code`; it cannot change the run. Trust is checked when the hook fires: a run that finished because trust was declined or expired, or whose trust cannot be read, runs only the user's own Stop hooks, from the profile folder. Both ignore `matcher`.

The hook runs through `cmd.exe` in the workspace root (in the user's profile folder for a run that loads no workspace hooks) with the same credential-stripped environment as agent terminal children plus `RU_HOOK_EVENT`; it receives one JSON object on stdin (`event`, `tool_id`, `tool_call_id`, `run_id`, `workspace`, `arguments` unless larger than 32 KB, and for PostToolUse `outcome` and `code`). The hook starts suspended inside a kill-on-close Job Object, so a process it spawns belongs to that tree and cannot outlive the hook; a descendant that keeps the hook's pipes open ends the call as a timeout instead of a silent success. Files over 64 KB, links and malformed JSON are ignored; at most 32 hooks per event are read. A workspace `hooks.json` is workspace-supplied code that runs as your Windows user once tools are evaluated, so open only workspaces you trust. A `plan` run loads no workspace hooks even in a trusted workspace, so the read-only preset never runs hooks a repository declares; the user's and approved plugins' hooks still run, from the user's profile folder so `cmd.exe` cannot resolve a bare program name against workspace files (stdin's `workspace` still names the workspace). Hooks are loaded when a run's gateway is created, apply to subagents, and are not a security boundary. Because a hook's command runs outside terminal policy, `.ru\hooks.json` (in the workspace or the user profile) is a structured protected path: the model's `write_file`/`edit_file` are denied in `plan` and `standard`. A terminal command in `standard` can still write the file; that residual is the terminal launch authority `standard` already grants.

### Declaring terminal checks

Set `purpose` on the terminal tools (`powershell`, `run_process`) to declare intent:

- `purpose=verification` marks a required build or test. Its exit zero verifies the task.
- `purpose=expected_failure` with an exact nonzero signed 32-bit `expected_exit_code` marks a
  deliberately failing test. Only that observed exit satisfies it. A zero exit, a denial, a timeout,
  a cancellation or an unknown outcome never does.
- `purpose=inspection` marks read-only diagnostics. It is not enforced confinement.
- The default `command` is for everything else.

Verification is advisory ([ADR 0039](../adr/0039-advisory-verification.md)). It records evidence and
holds final replies, but it never grants or denies execution:

- A failed, pending or result-missing declared check is outstanding. Only the same canonical check
  passing later retires it. Unrelated reads, other passing checks and summaries do not.
- A final reply with an outstanding check is held with a recovery note up to three times per run.
  After that the run completes, and its summary verification state is `unverified`. A `[BLOCKED]`
  reply still ends the run unsuccessfully.
- An expected-exit mismatch is an outstanding failed check under the same rule. Report the observed
  exit. Do not rerun a deliberately failing command to force the expected code, and a different
  invocation does not clear the original check.
- A `verified` summary needs a declared check that ran after the last structured source edit and no
  outstanding check. Structured source edits are `write`, `edit`, `write_file`, `edit_file`,
  `apply_patch` and `agent_apply` outside documentation paths. Terminal commands, computer input,
  deletes and restores are not source edits.
- Commands do not invalidate earlier checks. A background check that is still running is pending:
  read its terminal output until it exits, and do not start a duplicate.
- `supersedes` has been removed from `powershell` and `run_process`; a call that sends it fails
  schema validation before launch. In old receipts it is ignored and retires nothing.
- A declared check rejected before launch (a malformed call, a policy denial or an unresolvable
  executable) observed nothing and creates no obligation. Its failed receipt still counts as a tool
  failure.

Delete only the scratch files a run created before final checks; caches and build output that tools
regenerate stay. Canonical identity is the resolved executable, the
exact argv and the canonical working directory, so cwd aliases resolve the same check. Authenticated
receipts identify the actual resolved invocation. Authority-derived metadata grants no execution
permission. See [receipt-backed verification](../architecture/harness.md#receipt-backed-verification).

The model-facing text describes this behavior. The `purpose` description says that a command is not a
declared check and that a failed or pending required check stays outstanding until the same check
passes.
Verification emits no repair families or repair hints, and it never emits `verification_repair_identity`
or `verification_invocation_invalid`. Receipts that still carry those fields parse, and the fields are
ignored.

### Evidence retention and model continuation

Verification retains at most 256 required checks independently from 64 recent
diagnostic checks. Passed negative tests are diagnostics; unresolved declared
checks are never evicted to admit optional failures. Recent expected-failure
receipt identities are retained for the latest bounded tool batch without
turning successful negative tests into a tracking-limit failure. Exhausting
required evidence with checks that still owe an answer reports `verification_tracking_limit`; passed checks give up their rows first.

The model receives one effective continuation per pageable result:
`next_offset` with `has_more`, or `next_line` with `has_more` for line reads.
The Host adjusts it when fitting context and preserves provenance; original
Broker receipt bytes are unchanged. A truncated incomplete scan with no source
cursor has no invented continuation: narrow the query. Offset units remain
UTF-8 bytes for read, UTF-16 characters for web/terminal output, match indices
for content-mode grep, and file indices for grep `files`/`count` modes. Raw SDK
results retain their native receipt metadata.

## Registering a model-visible tool

A model-visible tool is one row in `RuAgent.Protocol/Tools/AgentToolDescriptorTable.cs`
([ADR 0038](../adr/0038-tool-descriptor-table.md)). Its Protocol definition, Broker manifest,
trusted adapter, session scopes and access class derive from that row. To add a tool:

1. Add one row at its position in model order. Its ordinal equals its index, and it carries the
   current definition version, primary and extra scopes, risk, approval requirement, adapter,
   workspace requirement, access class, optional output bound, description and input schema builder.
   The access class is a literal on the row. Only computer observation actions are refined, in
   `ToolAccessClassification`.
2. Write the input schema as a strict object (`additionalProperties: false`). Any example must
   validate against it. The catalog rejects a non-strict schema or a failing example at construction.
3. Bind an executor in the Broker execution runtime. `ToolCatalog` rejects an executor without a row
   and a bound row without an executor.
4. Teach `PolicyContextFactory` the tool's policy identity: its operation class, its `op` value and
   whether it is target-free. Its fallback denies before execution and separates the two causes: an
   unadvertised id fails as `malformed_call`, while an advertised Broker-bound id with no branch fails
   as `tool_policy_unconfigured`, which names a host registration defect rather than a model error.
   `Every_broker_evaluated_advertised_tool_has_a_policy_branch` pins the parity; `agent_apply` and
   `ask_user` are Host-evaluated and outside it.
5. For a new risk or adapter value, add an explicit arm in `ToolDescriptorMapping`. Unmapped values
   throw. The trusted adapter allowlist follows the `AgentToolAdapter` enum automatically.
6. Add deliberate membership where the tool should be advertised: a coding profile in
   `AgentToolProfiles.Includes`, a subagent role in `SubagentRoleTools`, or a program tool in
   `ProgramToolContract.SupportedTools`. No tool is advertised by default.
7. When a schema digest, security column or definition changes, update the golden locks
   (`AgentToolGoldenLockTests`, `ToolManifestGoldenLockTests`) and the counts on this page and in
   [broker.md](../architecture/broker.md).
