---
status: accepted
date: 2026-12-05
---

# Session rewind restores the files the rewound turns changed

## Context

Rewind used to remove only the messages after the chosen one. The files the agent
had changed after that point stayed as they were, so a rewound chat no longer
matched the workspace. Ru had no durable record of what a file held before a run
changed it. Tool receipts keep only hashes. `FileMutationJournal` and the delete
recovery store live in memory. The workspace change journal records the watcher's
view of a workspace, not a run's own changes.

The constraints:

- **One execution authority** ([ADR 0009](0009-broker-execution-authority.md)).
  Files change only through the Broker's guarded write path. The Host has no
  writer of its own for rewind.
- **No silent loss.** A rewind never overwrites a change made by anyone other than
  the agent, and never reports a file as restored when it was not.
- **No secrets.** Saved pre-images are workspace content and are stored encrypted,
  like the workspace journal.
- **Permissions are not widened.** A rewind writes only files the agent itself
  changed, and never a catalog-protected path.

## Decision

**Capture.** `FileMutationGuard`, the held-handle and hash-checked path behind
`write_file`, `edit_file`, `apply_patch`, `file_delete`, restore, and the subagent
apply, reports each change it verifies to an ambient capture scope. The scope
records the path, the hash before and after, and the previous bytes (up to 4 MiB).
`ToolExecutionService` opens a scope for every tool call of a run, and a subagent
apply opens one for its root run. Each scope is flushed to an `IFileCheckpointSink`
after the call, including failed, cancelled and timed-out calls. Each change carries
an order value that is monotonic across restarts.

**Storage (schema v44).** `agent_file_checkpoints` keeps one row per root run and
file: the earliest pre-image and the latest after-hash. The pre-image is encrypted
with the workspace journal key and bound to the workspace, the run and the
workspace-relative path. If a later change's before-hash does not match the row's
after-hash, something else changed the file between the agent's writes, and the
row is marked broken.

The following are kept as hashes only and reported:

- pre-images over a run's 64 MiB budget;
- files outside the workspace;
- internal (delegated) runs, which are not recorded at all, since their changes
  reach the workspace through the root run's apply.

A failed flush writes an `agent_file_checkpoint_gaps` row, so a rewind reports the
run as incomplete. Retention drops pre-images after 30 days and keeps the rows, so
the file is still reported. Both tables cascade with their run.

**Rewind.** `POST /sessions/{id}/rewind` with `restore_files: true` does the following:

1. Reads the runs of the messages it removes.
2. Undoes every root run of the session created at or after the earliest of them.
   This includes a run that left no message.
3. Refuses with `session_run_active` while any root run of the session is working.
4. Rewinds the chat first. If the chat rewind fails, nothing has changed.
5. Restores each file through `FileCheckpointRestorer` in the Broker. The file
   returns to the earliest pre-image only when it still holds exactly the latest
   hash the agent left and the chain between runs is unbroken. A file the agent
   created is deleted, and one it deleted is created again.
6. Leaves a file unchanged and reports it with a named code when another change got
   there first (`changed_since_agent`, `changed_outside_agent`), when it is a
   protected or outside path, or when its saved copy is unavailable or expired.
7. Drops the checkpoints of the rewound runs afterwards, so they are never replayed
   against files they no longer describe.

`POST /sessions/{id}/rewind/preview` reports the same plan without writing. A rewind
without `restore_files` keeps the earlier chat-only behavior and keeps the
checkpoints.

**Surfaces.**

- GUI: "Rewind to here" previews the rewind. When files are involved it offers
  "Rewind chat and files", "Rewind chat only" or Cancel, and lists each file.
- CLI: `session rewind --files`.
- RPC: `session.rewind` with `restoreFiles`.
- TUI: no new command.

## Consequences

- Changes made by terminal commands, git and other processes are not attributable
  to a tool call. They are not restored, and the GUI says so.
- A rewind needs the checkpoints recorded from this version on. Older turns
  rewind the chat only.
- Each first change of a file in a run costs one encrypted copy of its previous
  content (up to 4 MiB per file and 64 MiB per run).
- A fork does not carry checkpoints. Rewinding a fork rewinds its chat only.
- Directories the agent created stay after their files are deleted.
