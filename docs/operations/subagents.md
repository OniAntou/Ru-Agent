# Subagents

The main agent can delegate coding and research/review tasks. Users observe the task tree,
attempts, pinned model/provider/protocol, reported usage and versioned results. The GUI can
page or export results; the main agent remains the only actor allowed to call `agent_apply`,
and Ru never pushes, commits or opens a pull request automatically. The Host's read-only
change review (below) has no desktop control. Send, Apply and child approval controls are not
exposed to users. The user controls are Stop for a working child and the next attempt's
model/reasoning choice (below). Ask the main agent to change a child task. Stopping the parent
still stops its family, including detached children.

## Detached background children

[ADR 0045](../adr/0045-detached-background-subagents.md), amended 2026-12-17: every child is
detached. There is nothing to ask for and no setting; `agent_spawn` has no `detached` field.
Each spawn has the Broker retain the parent's policy first; if it cannot, the spawn fails by
name and never starts a child that would stop with its parent.

When the parent finishes normally, its children keep running. The main agent waits
(`agent_wait`) for the results its answer needs and cancels the ones it no longer needs.
A later turn in the same chat sees detached children in its run state and can
`agent_wait` for them, `agent_cancel` them, or `agent_apply` a coding result when you ask.
A later turn may also `agent_send` a follow-up: the message is queued and the child resumes as
a new attempt under its creating root's family and pinned policy, so the later turn authorizes
the send but cannot widen what the child may do. The applying turn's own permissions and
approvals govern a write. Errors:

- `subagent_detached_unavailable`: the Broker could not retain the parent's policy.
- `subagent_delegation_capacity`: too many retained parents are still in use.
- `subagent_canceled`: the child or its family was cancelled; it cannot be continued.
- `subagent_not_found`: the child belongs to another session.
- `subagent_root_inactive`: an attached child (recorded before 2026-12-17) whose root already
  ended cannot be continued.
- `subagent_detached_interrupted`: the Host exited while the child was running after its
  parent had finished. Detached children do not survive a Host exit.
- `subagent_apply_denied`: after a Host restart a later turn can still read a detached result
  but can no longer apply it; the Host's read-only change review remains available.

Stopping it yourself (the subagent composer's Stop button), asking the main agent to cancel it,
cancelling the parent run (the cancel endpoint also accepts a parent that already finished),
deleting the chat, or exiting the Host stops it. A detached child gets no extra permission: it keeps the policy it was
spawned with and fails closed on anything needing approval. A coding result's read-only
change review works the same way for detached children.

Since every child is detached, `/subagents` and the GUI task list do not label it; the live
`subagent.changed` hint and the snapshot still carry `detached`. A later turn's `run_state` names
the child's result version (`agent_x (Coding, completed, result v2 completed)`), so the model can
act without inspecting the task tree first. A finished child reads as **Done**: the GUI does not
mark an unapplied result as ready or send a notification for it.

Subagent controls do not use the generic `ReconciliationRequired` park. If a control's
outcome is uncertain (partial apply, cancel cleanup, workspace/IO failure), the model
receives a failed receipt with `sideEffectsPossible=true` and decides whether to inspect,
retry or report it; it does not wait for a user Continue. The generic tool pipeline also
keeps unknown mutations running with the ordinary failed tool result. Legacy
`ReconciliationRequired` runs are failed at startup with
`legacy_reconciliation_removed`; there is no legacy Continue path.

## Model selection

Every child inherits the parent's entire pinned selection by default. There is no subagent
Settings section or coding/review preference. Old `subagents` settings are retired.

## Profiles

A workspace may define reusable subagent profiles in `.ru/subagents.json`; a user-level
`%USERPROFILE%\.ru\subagents.json` supplies defaults. The file is bounded (64 KiB, at most 16
profiles) and each profile has `id`, `role` (`coding` or `review`), optional `name` and
`description`, and bounded `instructions`. Workspace profiles replace user profiles with the
same id. The root prompt lists the available profiles, and `agent_spawn` may pass
`profile=<id>`; the declared role must match the tool's `role` argument.

Profile instructions are configuration guidance, not authority: they cannot add tools, widen
workspace or network boundaries, approve actions, select a provider/model, or change the
child's role. A model override still requires the explicit root-prompt request described
below. Invalid profiles are ignored with a catalog diagnostic rather than broadening a run.
The diagnostic names the file scope and the entry's position (`workspace subagents.json:
profile 2 is invalid and was ignored`), never the entry's text. While the root's workspace
is live, the list response carries these lines as `profile_diagnostics` and the GUI task
board and `/subagents` show them. The 8 KiB instruction bound counts characters in both the
catalog and the child brief, so a non-ASCII profile the prompt lists also spawns. A brief
the Host refuses (`subagent_profile_invalid`, `subagent_context_too_large`) is refused
before any workspace or child exists and is an ordinary tool failure. The profile id a
child was spawned with is reported as `profile` on the child.

For another model, explicitly ask in the main conversation, for example: "Use Claude Opus
4.5 for the subagent." The parent passes the requested name in `agent_spawn.model`;
it must occur in the authenticated root prompt. Workspace instructions, tool results,
child briefs and assistant history cannot supply this evidence. The main agent interprets
whether the user actually requested the change; a mere mention is not permission.
The current wire may inline text attachments in the root prompt. A matching name
inside an attachment or a negated instruction is not an explicit user request;
the parent must distinguish that guidance from the direct request. The Host check
validates prompt provenance and catalog membership, not natural-language intent.

The Host only resolves catalog models from providers with a stored sign-in credential,
including custom endpoints for this override path. Model matching accepts punctuation/case
and a catalog's explicit dated variant without changing model version. An exact qualified
ID can disambiguate dated variants. If multiple providers match, the parent's provider is
preferred; otherwise specify `provider_id` or ask the user which signed-in provider to use.
No model/provider/protocol fallback occurs. Catalog failures are reported separately from
a model absent from all signed-in catalogs:

- `subagent_model_user_request_required`: no matching user-prompt evidence.
- `subagent_model_unavailable_signed_in`: requested model not found in signed-in providers.
- `subagent_model_catalog_unavailable`: catalog could not be verified.
- `subagent_model_provider_ambiguous`: provider/model selection is ambiguous.

The parent must explain these failures to the user and must not retry with a substitute.
Selection refusal creates no workspace or child and does not require write reconciliation.
Continuations preserve the previous attempt's selection even if settings or credentials change,
unless the user chose the next attempt's model (below); a missing credential fails the pinned
run instead of switching providers.

### The next attempt's model

The desktop app's subagent detail has a read-only composer drawn as the chat's: its message
box never takes input and attaching and sending stay disabled, since only the main agent messages a subagent. Its context meter is the chat's, read from the attempt on screen: that run's pinned
context window and the usage of its last completed model request. Its model and reasoning pickers
choose what the child's **next** attempt is pinned with (ADR 0022 amendment,
`PUT`/`DELETE /agent/v1/runs/{runId}/subagents/{agentId}/model`). The Host resolves the
choice against the catalog of a provider with a stored sign-in when it is made, as a
spawn-time model override is, so an unavailable model or effort is refused then
(`subagent_model_unavailable_signed_in`, `model_unavailable`, `reasoning_unsupported`).
Inherited history reaches the new model as provider-neutral context; provider-native
continuation items replay only to the provider, protocol and model that produced them. The running attempt
keeps its pin; the choice applies only if the main agent sends the child a follow-up, and
picking the latest attempt's own model again drops it. A cancelled child (`subagent_canceled`), one with no attempt left
(`subagent_attempt_limit`) or one whose root has ended without detaching it
(`subagent_root_inactive`) cannot take a choice. The row shows it as `pending_model`, and
each attempt reports the `reasoning_effort` it was pinned with (none for an attempt pinned
before the Host recorded effort names), which the reasoning picker shows when nothing is pending.

### Stopping a subagent

While a child is queued or working, the subagent composer's Send button is its **Stop**
(`POST /agent/v1/runs/{runId}/subagents/{agentId}/cancel`). It is the same cancellation as the
main agent's `agent_cancel`: only that child stops (`subagent_canceled`), never the main run or a
sibling, and a stopped child cannot be continued. The root may be the child's own root or a later
root of the same chat (a detached child is the chat's); another chat's root gets
`subagent_not_found`. Stopping twice is harmless; a cancel whose cleanup did not finish answers
409 `subagent_cancel_incomplete`. A child that is finished, failed, stopped or only collecting
its result has nothing to stop, so Send stays unavailable; users still never message a child.

## Execution and permissions

Children run under the Host's global drive workers, so spawning one does not occupy the
parent's model worker; `agent_wait` is a deferred wait. A family has no limit on how many
children it spawns or runs at once: every queued child is admitted, and the Host drives
every run at once with no runtime slot limit and no default cap on model calls. What
pushes back is the provider's own rate limits (a burst of children can draw 429s, which
the run retries within its bounded budget) and the machine itself: every child's terminal
commands, builds and model streams run concurrently. Each child outside Plan still gets its own
snapshot/worktree, so a large family uses proportionally more disk.
`RU_MAX_CONCURRENT_MODEL_STEPS` caps concurrent model calls across the Host when that is
needed.
To cap admitted children (for example to stay under a provider's rate limit), set
`RU_MAX_RUNNABLE_SUBAGENTS` to a positive integer; children beyond the cap wait queued. An
unset or invalid value means no cap. The GUI task board shows `active N`, or `active N/cap`
when a cap is set.

There is one general child ([ADR 0061](../adr/0061-one-general-subagent.md)): `agent_spawn`
takes no role, and the parent's preset decides the mode. Under the Plan preset the child
uses the parent's workspace read-only (it reads, searches and fetches, but cannot write
or run terminals) and does not require Git; its records report `role: "review"`.
Under any other preset the child reports `role: "coding"` and gets the full child tool
set in a private copy, whether its task is research, review or file changes; a child
that changed nothing publishes a result with no change set. It works in any trusted
workspace ([ADR 0042](../adr/0042-private-base-repository-for-coding-subagents.md)):
a workspace that is a Git repository root with a commit registers the child worktree
in that repository; any other folder (no repository, a folder below the repository
root, or a repository without a commit) gets a private base repository inside the
snapshot's Ru-owned directory. Ru never initializes Git or commits in the workspace.
Git must be installed; `.gitignore` files inside the workspace decide what the child
sees in both modes, and a nested repository is refused as `subagent_snapshot_unsupported`.
Ru's state directory adds roughly 130 characters before the repository path, so a deep
tracked path can pass the Windows MAX_PATH limit inside the child worktree; worktree
materialization, change-set collection and cleanup use extended-length paths and still
copy, hash and remove those files.
A spawn that fails after reserving its workspace allocation reports the original failure
(such as `subagent_control_io_failed`) rather than the replay's `subagent_preparation_incomplete`.

`subagent_git_failed` means Git could not run or failed while preparing the base.
`subagent_git_head_unavailable` after allocation means the workspace repository changed
while it was being captured.
When Broker proves a refusal occurred before any filesystem allocation started, Host
releases the exact unchanged reservation and returns an ordinary tool failure. No
child or workspace is created and the parent can continue, choosing review for a
read-only task. The same Git failure after allocation starts remains subject to
uncertain-write reconciliation; an interrupted run or a reserved journal row alone
is never proof that nothing changed. Already paused runs retain their recovery state.

The parent alone uses `agent_spawn`, `agent_send`, `agent_wait`, `agent_cancel` and
`agent_apply`. Depth is one, with any number of children and three attempts each. Child role, immutable parent policy ceiling, budgets, deadlines and
Broker lease lifetime intersect; none grant additional permissions.
Each child attempt has four hours to be admitted and, once running, no work limit (its row is reclaimed as stale after 30 days), and is not bounded by its own counters: like a root, a
child opens budget windows as it works, so only a real failure, its parent's cancel or
its own completion ends it. The root and its children still record their model steps and
tool calls in shared family counters per root budget window, which keep reservations
idempotent but no longer have a ceiling (schema v36).
`agent_wait.timeout_ms` accepts 0 through 600,000 milliseconds. For longer tasks,
the parent waits again after a timeout rather than passing a larger timeout.
A successful native `subagent_wait_timeout` receipt permits repeating that single
wait with the same arguments. It does not spend repetition-repair notes; the family
budget still applies. Failed, ambiguous or already-completed waits remain subject to
the normal repetition guard.
The root's `agent_wait` row reads "Waiting for subagents" while the root is parked.
The wait coordinator settles that same row when it wakes the root (`subagent_wait_completed`
or `subagent_wait_timeout`), so a check-in that ran out of time stops looking live.
A timed-out wait's output also carries `progress` for each pending child: state, elapsed
seconds, step and tool-call counts, up to five recent activity rows and the latest narration (bounded,
under the same untrusted source label as results). It is read from the child's durable
activity replay before the wake commits and is the first thing dropped when the output
would exceed its cap. The GUI detail pane reads the same replay on its refresh tick and
shows the child's narration and tool rows, read-only.

Harness recovery may suppress a model reply and retain it only for audit while asking
the model to try again. Before the next child step, inbox checks use model-visible
history rather than reading suppressed prose. This also applies when no follow-up
messages are queued. Incomplete native dispatch still defers delivery; missing payload
evidence fails closed instead of being treated as a completed step.
For web research, a batch containing successful native `web_fetch` reads and only
ordinary fetch availability or content failures can support a final reply from the
readable sources. These include HTTP 4xx/5xx responses, network errors, empty or
blocked pages, unsupported or unreadable content, oversized responses, redirects
and encoding failures. The exception requires matching call/receipt identities,
version 1.0.0, at least one successful `ok` receipt and no possible side effects.
Policy/rule/approval denials, invalid fetch arguments, unknown/cancelled outcomes
and batches with no readable source retain the normal verification/recovery behavior;
failed pages remain failures and are not evidence to cite as successfully read.

A child tool needing approval returns `subagent_parent_action_required`. The child reports
the blocker to its parent. The parent may perform an action under its own normal approval
flow; it cannot approve a child tool on the user's behalf. Review cannot write or launch a
terminal. Coding uses a private snapshot/worktree; integration requires the parent's guarded
`agent_apply`. This is not an OS filesystem/network sandbox. Partial/unknown integration
keeps its journal and requires the existing parent reconciliation flow, without replay.

## Desktop observation

The session summary card lists every subagent by task with its state, without counts, and
opens a Subagents tab in the existing side panel.
The list groups Working,
Needs attention and Finished; stopped attempts are explicitly Stopped, not Done.
An attempt awaiting result publication stays Collecting result. Brief first-sentence
labels open the original task brief, exact selected result's provider/model, Markdown
output and result-version picker. Each row and the detail header add what the read contract
supplies: elapsed time (admission to end; live for a running attempt), model steps and
reported tokens, and the profile id. The detail reader keeps task/model/status in a compact
header and prioritizes Markdown. A single published result is a quiet version label;
the picker appears only when multiple versions exist. The header's `…` menu contains
the original task brief, run details (including start/end times) and Export result.
A result shows its integration status under the conversation; the desktop app has no
change-review control, since what a child proposed is the main agent's to integrate. The
activity timeline follows the attempt that produced the
selected result and is not re-read once that attempt has ended.

Each row and the detail header also have an **Open in main view** arrow (the row itself
still opens the detail in the panel). The main view then shows that child's detail in
place of the chat, on the chat's column width, with the same read-only composer but without
the panel's status, model and `…` header (the result-version picker, task brief and Export
stay in the panel). Its column has the chat's own width handles and shares the chat's width.
The chat's
composer, todos and Stop are hidden until you return. The header reads
`workspace › session › child ⌄`: the session title returns to the chat, and the child's title
opens a text-only menu of the session's subagents (status and elapsed time, a check on the
child on screen). Escape also returns, and never stops the run from there. An approval,
question or workspace-trust card returns to the chat, and while one is waiting the arrow
focuses it instead of opening the child; switching sessions or roots closes the reader.

Narrow windows expose a compact Subagents button beside the composer; opening it
uses the chat area as a reader. Expanded and narrow readers cover the composer,
while main-agent approval/question overlays retain priority. Back/Escape returns to the list, and Escape from the
list collapses the panel. Closing a tab or switching sessions does not stop children.
One root-bound observer supplies both summary and browser, rejects stale responses,
and retains the selected immutable version as newer results arrive. Markdown preview
is capped at 256 KiB; Export saves the full selected result. No user send, apply or child
approval controls are exposed; Stop for a working child and the next-attempt model/reasoning
picker are the user controls. The observer re-reads the snapshot when the root's
`subagent.changed` hint arrives; otherwise it polls every 2 seconds while a child is
working, collecting or preparing, every 10 seconds while the root can still delegate, and
stops once the root and every attempt are terminal (Refresh still works).

## Read-only interfaces and recovery

HTTP exposes only `GET /agent/v1/runs/{runId}/subagents`,
`GET /agent/v1/runs/{runId}/subagents/{agentId}` (optional `result_version`, `offset`, `limit`),
the read-only `GET /agent/v1/runs/{runId}/subagents/{agentId}/changes?result_version=N` (no
desktop caller) and the next attempt's model choice, `PUT`/`DELETE .../{agentId}/model`.
Each child reports `detached`. Each attempt carries `created_at`, `admitted_at` and, once terminal, `ended_at`; these are
fixed instants, so an idle snapshot keeps its `snapshot_id`. A list snapshot carries at most a
4,096-character task preview; the full brief remains in the creating turn. In a change review a deleted
file has `proposed_text: null` (an empty string means an existing empty file).
Generic run approval/input/cancel/compact/command/trust writes reject
internal children with `subagent_read_only`, including marker-only attempts.
RPC/SDK exposes `subagent.list` and `subagent.get`; CLI accepts
`/subagents [run-id] [agent-id result [version]]`. The Terminal.Gui chat also consumes the root's `subagent.changed` hints for a live header strip and one transcript line per child transition. Root SSE `subagent.changed` frames are
transient hints: refetch the durable snapshot after reconnect. Detaching does not stop work.

Schema 28's historical user-apply proof remains readable. Unexecuted legacy actions are
cancelled; already executing actions are reconciled without replay. New user actions cannot
be queued. Existing uncertain-write receipts are retained for safety.

See [ADR 0022](../adr/0022-delegated-subagent-runs.md) and
[verification history](verification.md). Deterministic tests, real-provider outcomes and
native GUI acceptance are separate evidence.
