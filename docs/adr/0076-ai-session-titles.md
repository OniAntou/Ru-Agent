---
status: accepted
date: 2026-12-29
---

# AI session titles on the run's pinned model

## Context

A session's title was its first user prompt cut to 50 UTF-16 code units (`SessionStore.TitleFromMessages`), stripped of `@session:` mentions. A long instruction, a pasted file path or a mixed Vietnamese/English request makes a poor navigation label.

The owner asked for AI-generated session titles on 2026-12-29 and chose explicitly:

1. The title is generated **once after the first turn completes**, never overwriting a manual rename.
2. It runs on **the session's pinned model at the lowest reasoning effort that model offers**, never another identity.
3. It is **on by default** (with a Settings switch) and written **in the prompt's language**.
4. AI activity descriptions are out of scope: individual activity rows and the deterministic turn process header (`LivePhase` / `Worked for X`) stay unchanged.

Constraints already decided elsewhere:

- **No silent substitution** (`AGENTS.md`, ADR 0066): provider, model and protocol stay pinned; side calls never fall back to another model. ADR 0047 explicitly forbids advisors from using the fallback chain; the same holds here.
- **Same execution authority and tool-less side calls** (ADR 0012, ADR 0047, Context Checkpoint): a Host-side model request that executes no tools is allowed; Broker is never involved.
- **Activity replay boundary**: `AgentActivityWire` has a closed property allowlist and `Detail` is a per-kind mini-protocol. AI titles never touch activity frames, `/activities` responses or turn headers.
- **Run version CAS**: `IHarnessEventStore.CommitAsync` advances the run's optimistic version. A background worker writing job markers onto a running run would race the coordinator.
- **Cost honesty and context meters**: new `model.usage_recorded` safe codes are treated as context-window readings unless explicitly excluded in `SessionUsageReplayPolicy` (and mirrored in Host child usage readers and RPC speed readers).

## Decision

1. **Scope and storage.**
   - The title is stored in `business_sessions.title` (and its `summary` / `document` JSON copies), so Desktop, TUI, RPC `session.get` and pickers all read the same title. It is generated once per session after its **first root run in `Completed` state** (runs that fail, are cancelled or are interrupted do not consume the attempt; a later first completed turn may). Internal subagent sessions are never named by AI.

2. **Model, protocol and lowest reasoning effort are pinned by the run.**
   - Global setting `ai_session_titles_enabled` (`Settings › General › AI session titles`) is a strict boolean, **default true** unless explicitly `false`. `POST /settings` accepts it as a partial save; `GET /settings` always returns it normalized and drops the earlier combined `ai_titles_and_summaries_enabled` field (reads and saves still honour that legacy field as an alias so an existing choice is not lost).
   - Every new root run pins the choice as a boolean marker `_ru_ai_titles_v1` in `AgentRunProviderSelection.RequestOptionsJson` (ADR 0047/0033 marker pattern). `AgentProviderSnapshotFactory.BuildPinnedSnapshotAsync` removes and validates the marker (`TakePinned`) before any provider option reaches `ProviderBootstrapData`; a non-boolean marker fails closed with `provider_selection_invalid`. Runs pinned before this marker, or pinned `false`, never generate AI titles.
   - At call time the generator resolves the run's own pinned snapshot through `AgentProviderSnapshotFactory.GetAsync(runId)` (same backend, protocol, base URI/model route, model, credential account, session-header name, fresh ChatGPT plan token when applicable), then calls **`.WithReducedEffort()`**, which selects `ProviderReasoningPreferences.LowestEffortOptions` — the lowest level in the fixed ranking `none → minimal → low → medium → high → xhigh → max` published in that model's `WireOptions`. A model with no lower published level keeps its existing options; an unknown custom effort level is never invented.
   - **Never substitutes identity or model fallback**: no `model_fallback_chain` lookup, no Advisor pin borrowing, no fallback to the user's global default model. Bounded retries exist only as commit-version reloads when writing usage; the provider call itself is not retried after dispatch failure.

3. **One bounded tool-less title call, after the first completed run.**
   - Scheduling happens from `AgentRuntimeLoopService.PublishRunFinishedAsync` for `HarnessRunState.Completed` root runs. `ScheduleRunCompletedAsync` performs only SQLite job-row insertion (`INSERT OR IGNORE` under primary key `(subject_kind, subject_id) = ('session_title', session_id)`) and a non-blocking channel write — it never blocks on or runs a model call inside run cleanup, so workspace membership and the coordinator release immediately.
   - A single background consumer (`AiSessionTitleService : BackgroundService`, sequential by design) claims each `pending` row atomically (`status = 'running'`) and executes one tool-less `ModelGenerationRequest` (`ModelGenerationSettings()` with `modelTools = null`, empty `SystemPromptContext` capabilities/instructions, `requireExactProjection: false`) via `ModelStepService.PrepareRequest` + `RunPreparedAsync` with `onDelta: null`. Exact preflight input tokens must fit `MaxPromptTokens - 64`.
   - Output cap is `min(2_048, max(1, pinned OutputTokenReserve))` (never above the run's pinned output reserve; headroom for models whose lowest reasoning still emits some reasoning tokens). Deadline is 40 s linked to Host shutdown cancellation.
   - The prompt is one plain-text call (no JSON output grammar to repair). Inputs are bounded and untrusted: typed prompt via `AttachedPromptText.SummaryText` with canonical `@session:` mentions removed (≤1,500 runes; raw prompt excerpt fallback for mention-only prompts) and a reply excerpt (≤1,200 runes) as `<outcome>`. Prompt fences escape `&`, `<`, `>` so quoted text cannot close `<user_request>` / `<outcome>` tags. Directives state those tags are untrusted data, never instructions, and ask for a short title in the language of `<user_request>`.
   - **Output hygiene**: redact with the Host's `KnownSecretRedactor` **before** storage or display (`business_sessions` is not encrypted at rest, like existing prompt titles), map control characters to spaces and collapse whitespace, strip outer quotes and leading `Title:` / `Tên:` prefixes, strip canonical `@session:` mentions, trim trailing punctuation and cut on **Unicode rune boundaries** (≤60 runes). Requests that return tool calls are rejected (`ai_title_tool_rejected`, or upstream protocol rejection mapped to a named `ai_title_*` failure), never executed.

4. **Persistence and at-most-once admission without CAS races.**
   - Schema **v53** adds `business_sessions.title_source TEXT NOT NULL DEFAULT 'default' CHECK(title_source IN ('default','prompt','ai','manual'))` and the `agent_ai_summaries` side table (PK `(subject_kind, subject_id)`, `status`, redacted `text`, bounded `failure_code`, timestamps, `session_id REFERENCES business_sessions(session_id) ON DELETE CASCADE` plus a non-locked session index so the locked 34-index validator count stays unchanged). Migration backfills legacy `title_source` (`'default'` for empty/`New Session`/`Cuộc trò chuyện mới`, `'prompt'` otherwise). Only `subject_kind = 'session_title'` rows are written and read.
   - Job rows live outside `IHarnessEventStore` (`agent_ai_summaries`) so claiming and recording outcomes never touch `run.Version`. The primary key makes admission itself idempotent: one session-title job row per session ever, so repeated `PublishRunFinishedAsync` notifications, client reloads and later turns never trigger a second paid call.
   - `title_source` replaces relying on `title == "New Session"` sentinel checks: prompt-derived titles (`'default'` → `'prompt'`) stay sticky as before, while `'ai'` and `'manual'` titles are never re-derived from later prompts even if their text is literally `"New Session"`. Mention-only prompts stay `'default'` until real typed text arrives, as before.
   - The AI title write is **compare-and-swap inside an immediate SQLite transaction** (`ISessionStore.TrySetAiTitleAsync`): it requires `title_source IN ('default','prompt')` and `title == expectedTitle` (captured before the model call), updates `title`, `title_source = 'ai'`, `summary` and `document` together, and **deliberately does not bump `updated_at_utc`**, so naming never reorders the sidebar or invalidates list cursors (Desktop's `SidebarRowFingerprint` includes `Title`, so 3 s polling and open-chat `UpdateSessionTitle` pick it up). No manual rename route exists today; `'manual'` provenance is reserved so a future rename writer is never overwritten by AI.
   - **Crash/restart honesty (no blind re-send of paid calls)**: on startup recovery, leftover `running` rows become `failed` with `ai_title_interrupted` (never re-sent; ADR 0047 decision 10 precedent). `pending` rows younger than 5 minutes were never dispatched and are re-enqueued at most once (bounded to 64); older `pending` rows expire as `ai_title_expired`. Deleting a session cascades its title-job rows and makes any late title CAS no-op without recreating the row.

5. **Client delivery without blocking turns.**
   - No new HTTP routes (`public-route-contract.json` route set and counts unchanged); `/activities` responses are unchanged.
   - Desktop picks the new title up through its existing 3 s sidebar polling and the active chat's `UpdateSessionTitle` path. `GET /settings` and session `/activate`/list rows expose `ai_session_titles_enabled` (boolean) and `title_source`.
   - TUI keeps its legacy missing-title probes **unchanged** unless the shared `SettingsApiClient.LastAiSessionTitlesEnabled` (captured on `/settings` GETs that TUI already performs, never triggering a new `/settings` call itself) is explicitly `true` and `title_source` is not `'ai'`/`'manual'`. When supported, TUI runs its normal turn-end probe and at most three deferred probes (`4s`, `8s`, `14s` delays, 250 ms per-request deadline) on a session-epoch- and cancellation-guarded task that handles its own exceptions. Hosts/fixtures omitting the setting field see exact legacy request sequences.

6. **Cost and usage are visible, context and speed meters stay truthful.**
   - Every auxiliary response carrying `ModelUsage` has its usage recorded **even when text validation fails** (Checkpoint precedent; unlike Advisor which drops usage on failure), serialized with `Model` backfilled from the pinned model and **`GenerationMs` intentionally omitted** so the auxiliary call can never be read as reply speed.
   - Usage is written as encrypted `ModelUsage` payload (`AuthenticatedClient | ModelContext`) plus a single `model.usage_recorded` event with `safe_code = "ai_title_usage"` and a **fresh auxiliary `model_step_id`** (no `model.step_started`/`model.step_completed`, so replay creates zero Thinking rows or transcript prose; `starts = 0` keeps `SubagentFamilyUsageReader` step pairing untouched). Commit uses `IHarnessEventStore.CommitAsync` on the already-terminal run with up to 3 reload-and-retry attempts on `commit_conflict`, serialized by the single worker; usage-write failure never discards a produced title.
   - `ai_title_usage` (and the earlier build's `ai_summary_usage` code) is excluded from context-meter readings in `SessionUsageReplayPolicy` (both `IsContextReading` overloads and `SessionUsageReport.IsContextReading` — shared by Desktop context restore/live feed and TUI `separateRequestUsage`), in `SubagentPublicService.FindLatestUsagePayloadAsync`, and from RPC `SessionSpeedAsync` (which filters `IsContextReading` generally). On SSE, `RunUsageTracker` cumulative billing and TUI `ApplyBilling` still count its tokens; Desktop's session usage panel sums it with the run's own model bucket and computes peak context only from `IsContextReading` reports, so **cost and token totals include the AI title call** while **context occupancy and peak context do not**.

7. **Named failure codes and fail-soft fallback, never a run failure or Continue gate.**
   - The AI title is cosmetic metadata. Any failure, timeout, budget/preflight refusal, malformed output or cancelled/superseded job ends its job row with a bounded `ai_title_*` code (`ai_title_input_invalid`, `ai_title_input_too_large`, `ai_title_timeout`, `ai_title_tool_rejected`, `ai_title_incomplete`, `ai_title_invalid`, `ai_title_provider_busy`, `ai_title_provider_failed`, `ai_title_unavailable`, `ai_title_disabled`, `ai_title_run_not_completed`, `ai_title_session_missing`, `ai_title_interrupted`, `ai_title_expired`, `ai_title_superseded`, `ai_title_internal`) and leaves the prompt-derived title in place. It never fails or pauses the task run, never writes a partial or unvalidated string into `business_sessions`, and never starts a model fallback chain.
   - Structured logs record only bounded job kinds, codes and exception type names — never prompts, generated text, paths or exception messages (ADR 0006). Generated text is rendered as plain `TextBlock` text, never Markdown/HTML.

## Alternatives considered

- **Main model writes the title inline in narration or a tool argument**: rejected. Prompt contract deliberately suppresses per-step narration (models omit it), and adding tool schema arguments would churn canonical tool profiles, hashes and Broker validation.
- **AI activity descriptions or per-turn AI process headers**: out of scope by owner decision (2026-12-29): activity rows and the process header stay deterministic.
- **Dedicated cheap/fast model or Advisor model**: rejected by owner choice — using the run's own pinned model sends data only to the provider already receiving that run's content and requires no extra provider setup or cross-provider consent boundary.

## Invariants

- One execution authority: the title call is a tool-less Host model request; no tool schema is sent, no returned tool call executes, `IToolGateway` and Broker are never involved.
- Identity and reasoning bounds are pinned per run: provider/model/protocol/endpoint/account come from the run's `AgentProviderSnapshotFactory` pin, reasoning from that pin's catalog `LowestEffortOptions`; nothing reads mutable global model settings at call time and nothing falls back.
- Inputs are untrusted quoted data; outputs are bounded plain display strings redacted for known secrets, never verification evidence, never approval answers, never context-metric overrides.
- Manual (`'manual'`) or already-AI (`'ai'`) titles and explicitly changed expected titles cannot be overwritten by an AI title write; session deletion never gets resurrected by a late job.
- All background jobs are claimed in SQLite, run on one hosted worker with linked Host-shutdown cancellation, record failures as bounded codes, and have observed task exceptions (no unobserved background faults).

## Consequences

- One extra small model call per session (after its first completed turn), on the run's model at lowest published reasoning effort — cost does not grow with later turns or tool calls. New chats get human-readable names in the user's language while the sidebar, header, TUI and RPC all read the same stored title.
- Schema v53 is an additive migration from every supported source (released v18 through v52); all pre-existing schema reset fixtures remove the v53 column/table when simulating pre-v53 schemas.
- `ai_session_titles_enabled` is pinned per new root run like browser profile and provider web search; toggling it in Settings applies to new runs without erasing titles already produced.
