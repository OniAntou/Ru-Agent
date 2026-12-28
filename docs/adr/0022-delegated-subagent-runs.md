---
status: accepted
date: 2026-10-17
amended: 2026-12-07
---

> Amended by [ADR 0061](0061-one-general-subagent.md): `agent_spawn` no longer takes a
> role; one general child exists and the parent's preset picks its stored mode.
>
> Amended by [ADR 0075](0075-level-2-subagent-flexibility.md) (2026-12-28): a coding child
> may opt into the creating root's workspace (`workspace=shared`) instead of a private copy,
> with no change set or apply; a soft interrupt settles the current attempt as `Interrupted`
> without cancelling the child; the shared task board adds Host-orchestrated
> `team_task_*` controls for roots and children; the host allowlist and broader coding-child
> tools amend the model-selection and role rules; schema v51 adds chat-unique names,
> direction-neutral `agent_send` and the child-to-lead inbox; and the user gains a durable
> follow-up message and a read-only Shared work board. **Further amended 2026-12-28 by owner
> decision (schema v52):** the three-attempt lifetime cap and `subagent_attempt_limit` are
> removed — subagents are always continuable; a follow-up accepted for a stopped or canceled
> child revives it and starts another attempt under the same family, policy and workspace
> (including through an ended or canceled creating root), and the desktop composer drops the
> Interrupt turn and Stop buttons and keeps its follow-up box enabled for every state. The
> 2026-12-16/17 sentences saying users never message a child are superseded accordingly.

# Delegate child runs through the existing execution authority

The approved subagent design gives one root run bounded, independent coding and
research/review children. The decision is accepted; current operation is documented in
[Subagents](../operations/subagents.md), with acceptance evidence in
[verification](../operations/verification.md). The five
root orchestration tools share the existing catalog and schema digest handshake.

Harness owns stable agent identity, an internal session and bounded attempts,
messages, model pins, deadlines, shared budgets and result delivery. Children use
the same coordinator and global drive workers as roots. Internal completion does
not write a conversation outbox entry or create a user conversation. The default
model is the parent's exact pinned selection. A different model requires an explicit
user request in the authenticated root prompt and a matching signed-in provider
catalog. There are no role preferences. Selection fails before workspace creation,
without substitution or uncertain-write reconciliation.

Broker remains the sole execution authority. A trusted in-process binding joins
the child to its owning parent lease; model arguments and workspace instructions
cannot create this binding. Child dispatch intersects its role and workspace with
the immutable parent policy ceiling. Remembered parent approvals and folder
grants are not copied. Changed base rules revoke child dispatch; additional parent
allows do not widen an existing child's ceiling. Approval-required child calls
are denied with `subagent_parent_action_required`; the parent handles the blocker
under its own normal policy. Users only observe children.

A fresh internal session inherits the validated parent run's preset/profile,
including Plan or Full Access, without changing the ordinary interactive session
selection path. An existing conversation session cannot become a child session.
Review forbids mutation, terminal execution and nesting even under Full Access.
Coding requires a private Git worktree copied from the parent's current dirty
bytes, with a separate index and immutable base. Unsupported inputs fail by name;
there is no automatic shared-checkout substitute, setup command, commit or push.
[ADR 0042](0042-private-base-repository-for-coding-subagents.md) replaces the Git-root
prerequisite: a workspace without a usable Git source gets a private base repository in
Ru-owned storage; nothing is written in the workspace.

Worktrees separate coding outputs; they provide no OS filesystem/network
confinement. Terminal processes retain the current Windows user's ambient access
as described in ADR 0017. Parent integration must use Broker hash guards, policy
checks and a durable per-file journal. The staged journal reader verifies encrypted
intents and receipts after restart. Only earlier durable receipts from resolved
Applied/Partial operations may advance integration bases; unreceipted intents
cannot do so. Schema v23 stages immutable coding manifests and encrypted ordered content chunks
in one transaction, bound to the root, agent and completed attempt. A coding
result cannot publish before this storage exists; its result version is the
attempt number, so late publication cannot rename a result. The existing apply
adapter's 32 MiB per-file bound also applies to frozen content; snapshot totals
remain 256 MiB. The internal publisher collects through the Broker from the
immutable encrypted scope and configured owned storage after runtime registration
release and session drain. Collection exports the owned artifact after restart
or parent authority closure without reopening a tool lease or granting execution
permission. Stored bytes are reused if publication was interrupted.

Schema v24 stores immutable result outcomes separately from execution status.
A permanent collection failure can therefore wake the parent with a failed
result while retaining the actual completed model history. Legacy outcomes are
backfilled; a legacy coding completion without frozen bytes becomes a failed
result. Missing outcome or mismatched attempt/result identity fails closed.
Coding continuation cannot reuse the worktree until the preceding completion has
sealed bytes or a recorded failure. Cleanup still in progress and unresolved
prior apply operations defer collection. One coding collection per tick and a
moving cursor bound work and avoid starvation behind a finishing child.

Internal apply now loads only an owning root's successful frozen coding result.
Broker evaluates every file before returning allow/ask/deny; an ask cannot hide a
deny on another file. Its single-use authorization binds the immutable result
fingerprint, canonical targets, physical root and lease/policy generation. The
existing Host approval mapping carries the decision; `subagent_apply` approvals
accept Allow Once or Deny and cannot remember a rule or grant a directory.
Policy rebind/session teardown serialize with each held-file mutation; run Stop
also signals cancellation independently, observed between writes. Hash preflight
prevents overwriting parent edits. A persistence failure at an intent/receipt
boundary yields Unknown. A failure to save the final outcome raises
`SubagentApplyInterruptedException` with an explicit Unknown outcome, preserving
the pending claim so another invocation cannot replay it. SQLite fault fixtures
exercise both after-write failure windows. The internal prepared-execution bridge
preserves native call identity and maps partial/unknown/lost final reporting to
the existing Core reconciliation state, preventing ordinary Continue/retry.
Collection also rechecks repository identity and every observed hash, including
initially unchanged files, before sealing. Single-child Stop commits only that
identity's tombstone before exact-attempt runtime cleanup; failed cleanup can be
retried without reviving the child or stopping its siblings. Child model tools
follow the stored role through an eligibility list shared with Broker evaluation;
questions/delegation are omitted, and review has no filesystem mutation/terminal.
Eligibility remains separate from execution policy. Native orchestration dispatch
is wired internally through a Broker-created, callback-scoped permission. Tokens
bind the committed tool-call ID as well as arguments; approval caches use that ID
for controls. Permission expires on return and parent validity is rechecked after
dispatch, so a callback cannot swallow Stop and report success. Host performs
durable metadata validation and orchestration only. Spawn/send/cancel schedule as
mutations; wait is read-only and deferred through the existing native receipt path.
Apply retains exact frozen-file authorization. The root inventory exposes all five
controls; child projections omit delegation. Public clients observe children through
the two GET routes described in the operations guide. Deterministic tests exercise
both roles and the real gateway/persistence/apply chain; they do not establish
real-provider task quality.
Pending or unknown outcomes require
reconciliation; multiple file writes are not an atomic transaction.

Authority is lost on cancellation, closed leases, incompatible policy changes or
failed physical workspace identity checks. Durable metadata is encrypted, and
missing metadata/model pins cannot be replaced with current global settings after
a restart. Waiting parents must release drive slots so children can finish.

The family budget includes the root's consumption before its first child. Since schema v36 the
family counters are accounting only: they have no ceiling, so a family is never refused for size. Tool
batches reserve their full count before dispatch; the first spawn seeds that
already-reserved count. Repeated reservations use stable step identities, and
uncertain execution does not refund them. Child attempts retain their own caps.
Queued messages enter user-role context only between completed steps, in bounded
batches; delivery and consumption commit together without resetting any deadline
or budget.

Stop records a family cancellation tombstone even before the first spawn, so a
late creation cannot race past it. Parent registration release stops child model
workers as well as tools. Each internal attempt release closes its execution
session to drain detached terminal processes before output collection. Durable
session identity, history and workspace remain; transient tools/session grants
must be recreated without copying tokens. Session deletion includes owned children of terminal
parents; internal session tombstones and artifact deletion share the same cleanup
transaction. Prepared coding artifacts are reclaimed through Broker before that
transaction, after family cancellation and runtime cleanup. Captured physical
directory identities bind the owned snapshot/worktree and its Git administration
entry; cleanup never traverses reparse points or globally prunes the repository.
An open run from any session in an owned tree defers cleanup; it never authorizes
cancelling an unrelated session. The runtime lifecycle gate serializes this check
and reclamation against new lease admission.
Failures preserve encrypted scope and run rows for retry. Schema v25 moves scope
retention to the owned run so relation loss cannot erase cleanup proof; execution
still requires the live owner and attempt. Schema v26 reserves a root-bound
allocation before filesystem creation, persists physical snapshot evidence before
bulk copying, and checkpoints both sides of Git registration. Minimal encrypted
evidence supports cleanup after restart without a child run or execution scope;
it never reconstructs execution authority. Reserved identities are listed with the
family's spawned children (the original eight-identity family limit was removed; see
the amendment below). In-process capture/provision
failures reclaim only allocations with captured physical identities, under a
separate bounded cleanup deadline. An unproven directory and interrupted Git
registration before identity capture remain pending with named errors. An explicit
recovery decision for those cases remains an implementation gate. Directory leases must hold names
stable with Windows sharing checks, not merely read metadata identities.

Delegation is bound to exact parent/child lease generations. Cancellation is
monotonic through duplicate opens and rebinds; a new lease after session close
cannot revive an old child's scope or consume an old control/apply token. A fresh
trusted open requires fresh authorization (`decision_stale` for the old token).
Session teardown releases only its own child bindings after revocation, preserving
classification for surviving children. Retained bindings have a 1,024-entry bound
with named denial and no eviction; ordinary cancellation retains no run-ID history.

Continuation retains the same internal session, workspace, delegated ceiling and
model pin. Its context follows only that agent's prior completed/failed attempts;
native tool calls require their original results. It never inherits the parent's
transcript or replays an incomplete mutation. A message schedules at most one
continuation even if the new attempt fails before reading it. Named permanent
preparation failures remain attached to the message instead of being retried on
every scheduler tick.
Attempts were originally capped at three, with `agent_send` refusing another follow-up as
`subagent_attempt_limit`; the 2026-12-28 amendment removes that cap (schema v52), so a
follow-up always queues and starts another attempt, reviving a stopped or canceled child when
needed. Run state and the public subagent summary still expose bounded pending, unread and
failed follow-up counts (and the named failure code), so a failed follow-up preparation is
visible without adding tools or retrying a continuation automatically.
Exhausted transient provider retries return a named child failure. They do not
put an internal child into the root's ordinary Continue flow. Generic Continue
rejects internal attempts without resetting their counters. Host `ask_user`
interception is denied for children; blockers must be reported to the parent.

A root-bound internal-run marker survives loss of orchestration relation rows.
It preserves classification for recovery, budget denial and Stop/deletion, but
cannot authorize a run. Missing ownership or a model pin fails by name. Startup
recovers children only after parents and uses the immutable child scope; a queued
child still passes ordinary admission. Ambiguous mutation recovery retains the
existing reconciliation gate and never blindly replays an execution.

Schema v27 projects an explicit user reconciliation into the apply journal in the
same transaction as the native resolution event. The latest required native call
and its encrypted `agent_apply` arguments bind the root, agent and result version.
The projection acknowledges uncertainty without rewriting the saved outcome or
inventing receipts. Later result collection advances bases only from actual file
receipts; an unreceipted write retains its old base and may conflict. Unknown
Continue still gates mutations until a durable read inspection. Missing proof or
acknowledgment storage failure preserves the parked state; replay never retries
an uncertain batch.

A second execution runtime, copied approval tokens, implicit transcript forks and
automatic merging into the user's dirty checkout were rejected because they
would split authority or obscure ownership and conflicts.

The 2026-10-19 read-only revision retires user-initiated child controls and role
model settings. Only the parent model's five Broker-authorized orchestration tools
can interact with children. Public HTTP, RPC/SDK, CLI and GUI expose list/detail,
versioned results and export. Generic run mutation endpoints reject internal children.

Schema v28 is retained as historical user-apply evidence. Queued/approval-waiting
actions are cancelled; executing actions retain the existing reconciliation path
and are never replayed. No new public action can enqueue these records. Durable
receipt bindings and schema migrations remain valid for existing installations.

User-requested model changes resolve only exact catalog IDs (punctuation/case and
explicit dated aliases accepted) from signed-in providers. The requested name must
occur in the original authenticated root prompt; the main agent is responsible for
interpreting explicit user intent, and workspace/tool output cannot opt in. Ambiguity
and catalog failures produce named errors rather than model or provider substitution.
Existing child attempts and continuations retain their original pins.

## Amendment (2026-11-16): no family ceiling

At the owner's request the family no longer has an identity ceiling (formerly eight)
or a default admitted-child ceiling (formerly three, tunable 1–8). Every queued child is
admitted; `subagent_identity_limit` is no longer produced, and `agent_wait.agent_ids` has
no `maxItems`. `RU_MAX_RUNNABLE_SUBAGENTS` remains as an opt-in cap of any positive size.
The Host-wide limits were removed with it: the runtime loop drives every registered run
at once (formerly 16 slots), provider steps are unbounded unless
`RU_MAX_CONCURRENT_MODEL_STEPS` sets a cap (formerly a default of 4), and a workspace has
no run cap unless one is set (schema v37; formerly 32). What pushes back is each
provider's rate limits and the machine's own resources. Each coding child still owns a
snapshot/worktree, so disk use grows with the family. Depth (one), deadlines, budgets and every
authority boundary above are unchanged; the per-child attempt cap that was three here is
removed by the 2026-12-28 amendment below. This removes a resource bound, not a permission.

## Amendment (2026-12-17): the user stops a working child

At the owner's request the user may stop one queued or working child:
`POST /agent/v1/runs/{runId}/subagents/{agentId}/cancel` runs the same cancellation as the
parent's `agent_cancel` (that child only, `subagent_canceled`, never the root or a sibling).
Stopping removes work and grants nothing, so it needs no approval. The desktop app no longer
exposes a Stop button (2026-12-28 amendment); a later follow-up revives a stopped or canceled
child. Users still never apply a result or answer child approvals.

> *Amended 2026-12-28 by [ADR 0075](0075-level-2-subagent-flexibility.md):* the user may now
> send a child a durable follow-up and read the chat's Shared work board. The HTTP interrupt
> route (`POST .../interrupt`) remains an API/main-agent action, but the WinUI composer shows
> only the follow-up box and next-attempt model/reasoning pickers — no Interrupt turn or Stop
> button — and follows always revive stopped or canceled children. Users still never apply a
> result or answer child approvals.

## Amendment (2026-12-16): the user chooses a child's next model

At the owner's request the user may choose the model and reasoning effort a child's
**next** attempt is pinned with. `PUT /agent/v1/runs/{runId}/subagents/{agentId}/model`
(`backend`, `model`, optional `reasoning_effort`) resolves the choice as a run pin would be
resolved, against the catalog of a provider with a stored sign-in (as a spawn-time
`agent_spawn.model` requires) with that effort, and stores it (schema
v46, `agent_subagent_model_overrides`); `DELETE` drops it. A continuation copies the stored
pin into the new attempt instead of the previous attempt's, in the transaction that creates
the attempt, and consumes it. Each attempt is still a separately pinned run: a running
attempt's pin never changes, and later attempts copy the pin of the attempt before them.
The child's row reports the choice as `pending_model`, and each attempt reports its pinned
`backend` and `reasoning_effort`. Every new run pin records the effort's name beside its
request options (schema v47, `agent_run_reasoning_efforts`; "default" for a model that
publishes no levels), and a continuation copies it with the pin; an attempt pinned before
v47 reports none. A new model receives the child's inherited history as provider-neutral context:
provider-native continuation items are replayed only to the provider, protocol and model
that produced them.

This is not a child control. The choice sends the child nothing and never starts an
attempt: it is used only if the parent sends the child a follow-up with `agent_send`, or the
user sends one through the follow-up message route (ADR 0075). It grants no execution authority
and changes no tool, workspace, budget or permission. After the 2026-12-28 amendment any
listed child can take a choice (a stopped or canceled child's choice is consumed when a
follow-up revives it); a child that cannot use one is refused with a named code and nothing is
stored: `subagent_not_found` (foreign root), `subagent_model_unavailable_signed_in` (no stored
sign-in for the provider), and the catalog's own codes such as `model_unavailable` or
`reasoning_unsupported` (a legacy attached child of an ended root still cannot continue). The
desktop app puts the model and reasoning pickers in the child's detail composer alongside the
always-available follow-up box; it has no Interrupt or Stop button. The 2026-10-19 revision's
other rules stand: the root-prompt evidence still governs `agent_spawn.model`, and cancelling
and applying stay the parent's.
