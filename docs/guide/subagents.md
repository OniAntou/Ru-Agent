# Subagents

For a big task, Ru can hand part of the work to a **subagent**: a helper that works on its own and
reports back. Ru decides when this helps, or you can ask for it:

> Use a subagent to check `parser.cs` for boundary errors, then summarize what it found.

## What a subagent can do

It can research, search the web, review code or change files.

- Outside `plan` mode it works on a private copy of your project, and Git must be installed. Changes
  reach your project only when the main agent applies them, and nothing is committed or pushed.
- In `plan` mode it reads your workspace directly and can only read; it does not need Git.

## Follow its progress

- **Desktop:** open the **Subagents** panel on the side. A working child can be stopped from its
  detail view.
- **Terminal:** type `/subagents` to list them, or `/subagents <agent-id> result` to read a result.

To message a subagent or apply its changes, ask the main agent. Children run as detached background
tasks: when the main task finishes normally they keep running, and a later message in the same chat
can wait for, stop or apply them. Stopping the main task stops its subagents.

## Which model it uses

The same as the main agent. To use another, name it in your message: "use Claude Opus for the
subagent"; the child's detail view also lets you pick the model and reasoning effort for its next
attempt. If you do not have access to that model, Ru tells you instead of picking another.

## Limits

Subagents cannot create more subagents. There is no limit on how many run at once. If you hit your
provider's rate limit, set the `RU_MAX_RUNNABLE_SUBAGENTS` environment variable to a number.

More in [Subagents in depth](../operations/subagents.md).
