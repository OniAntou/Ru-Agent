---
status: accepted
date: 2026-12-07
---

> **Amended 2026-12-28 by [ADR 0075](0075-level-2-subagent-flexibility.md):** outside
> Plan a coding child may be spawned with `workspace=shared` to work directly in the
> parent workspace under the same policy snapshot (no change set or apply); its tool set
> also includes `run_code`, `mcp`, `computer`, `browser`, the inherited pinned `advisor`
> and the shared task-board tools, still bounded by the role allowlist and parent policy
> ceiling; in `coding_v5` a child may also `agent_send` the lead or a sibling and call
> `agent_list`, when its live profile admits them.

# One general subagent

## Context

[ADR 0022](0022-delegated-subagent-runs.md) gave `agent_spawn` a required `role`:
`review` children read the parent workspace, `coding` children work in a private copy.
In practice the parent model had to guess the kind before the task was understood, a
review child could not try a fix, and profiles carried a role that could contradict the
spawn. The split also showed up as two kinds in the CLI, the desktop app and the docs.

## Decision

1. There is one general subagent. `agent_spawn` no longer advertises `role`; the Host
   derives the child's mode from the parent's preset.
2. Outside the Plan preset the child is stored as `coding`: it gets the full child tool
   set in a private workspace copy ([ADR 0042](0042-private-base-repository-for-coding-subagents.md)),
   and its changes reach the workspace only through `agent_apply`. A child that changed
   nothing publishes a result without a change set.
3. Under Plan the child is stored as `review`: it reads the parent workspace and cannot
   write or launch terminals.
4. The stored mode keeps the wire names `coding`/`review`, so persisted rows, events and
   clients need no migration.
5. A legacy `role` argument is still accepted so earlier spawn envelopes stay valid and
   readable, but it is ignored. The Broker still refuses `role=coding` under Plan, and
   binding still refuses a `coding` child of a Plan parent.
6. A profile's `role` field is ignored; profiles only add instructions.

## Consequences

- The parent never chooses permissions for a child; the user's preset does.
- Outside Plan every child provisions a private copy, so read-only work costs disk and
  provisioning time it did not before, and needs Git installed.
- A reviewer profile now gets write tools outside Plan. Its changes still need
  `agent_apply` to reach the workspace.
