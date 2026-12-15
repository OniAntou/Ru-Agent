---
status: accepted
date: 2026-12-15
---

# `present` declares a workspace file for the user

## Status

Accepted by the owner on 2026-12-15 ("Làm tool present"), after a comparison with DeepSeek
Harness (DSH) v0.3.0-rc.2, whose `packages/deliverables/tool-present` lets the model declare
finished files that the user then opens from a card.

## Context

When Ru writes a report, a spreadsheet or a script for the user, the result is a path somewhere
in its reply or in an edit row. The edit rows list every touched file, including scratch files,
so nothing says which file is the one the user asked for. A Markdown link in the reply already
opens a workspace file in the desktop app's read-only preview, but the model does not always
write one, and a link is easy to miss in a long answer.

DSH's `present` records paths and descriptions without reading the files, and its card opens
the file in the system's default application. That last part is execution: a `.bat`, `.lnk`
or `.exe` the model just wrote would run under a label the model chose.

## Decision

1. **A root-only `present` tool declares one existing file per call.**
   - Arguments: `path` (required) and `description` (optional, at most 200 characters).
   - One path per call, so the Broker's single-target policy applies to it exactly as it
     does to `read`: the same path rules, protected-path checks and preset decisions.
   - The file must be an existing regular file inside the run's workspace, named by its path
     relative to the workspace root. That is the path the row carries and the client opens, so
     an absolute path fails at the policy step with `present_path_not_relative`, before any
     approval prompt, and a relative path that leaves the workspace fails as any read's does.
   - The Broker resolves the final path and checks the file's attributes. It reads no bytes,
     copies nothing and records no full read. The result names the workspace-relative path,
     the file name and its size, with the description when given.
   - Failures: `present_path_not_relative`, `present_not_found`, `present_not_a_file`,
     `present_path_protected`, and `present_outside_workspace` for a final path (after links)
     outside the workspace.
   - It is read-class: every preset allows it, and it is never a remembered approval.
   - New root runs pin it with `_ru_present_v1`; runs pinned earlier and subagents never see
     it. A parent declares a file a subagent wrote.
2. **The transcript shows a deliverable row.** A new activity kind, `Deliverable`, carries the
   file name, the workspace-relative path and the description.
3. **Clients preview and reveal; they never open the file with its default application.**
   - Desktop: clicking the row opens the file in the read-only preview, the same path a
     workspace Markdown link takes, which re-checks workspace bounds, hidden paths and reparse
     points at click time. The preview's own button reveals it in Explorer.
   - Terminal UI: the row prints `presented <path>` and the description.
   - The row's title is the real file name from the resolved path; the description is
     secondary, sanitized text.
4. **No snapshot.** Like DSH, Ru keeps a declaration, not a copy. A file moved or deleted
   after the call is reported missing when the user opens it.

## Consequences

- The model has one explicit way to say "this is the file you asked for".
- Opening a file in another application stays the user's own action in Explorer.
  Revisit only with the owner: a default-app open would need its own decision on which
  file types may launch.
- Files outside the workspace cannot be presented; the model copies them in first.
- Edits after the call show in the preview, since the declaration names the live file.
