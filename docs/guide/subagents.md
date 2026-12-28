# Subagents

For a big task, Ru can hand part of the work to a **subagent**: a helper that works on its own and
reports back. Ru decides when this helps, or you can ask for it:

> Use a subagent to check `parser.cs` for boundary errors, then summarize what it found.

## What a subagent can do

It can research, search the web, review code or change files.

- Outside `plan` mode it works on a private copy of your project by default, and Git must be
  installed. Changes reach your project only when the main agent applies them, and nothing is
  committed or pushed. The main agent may instead run a coding subagent directly in your project
  (`workspace=shared`): its changes appear immediately, nothing is applied afterwards, and it
  remains bound by the same permissions.
- In `plan` mode it reads your workspace directly and can only read; it does not need Git.

## Follow its progress

- **Desktop:** open the **Subagents** panel on the side. The child's composer lets you send it a
  follow-up; a follow-up always starts another attempt, even after the child stopped or was
  canceled, because subagents are always continuable. There is no Interrupt or Stop button. The
  **Shared work** panel shows the chat's shared task list read-only.
- **Terminal:** type `/subagents` to list them, or `/subagents <agent-id> result` to read a result.

Applying a subagent's changes to your project is still the main agent's job; ask it in the chat.
Children run as detached background tasks: when the main task finishes normally they keep running,
and a later message in the same chat can wait for, stop or apply them. Subagents can report findings
to the main agent and message other subagents in the same chat while they work. Stopping the main
task stops its running subagents; a follow-up can revive a stopped or canceled child.

## Which model it uses

The same as the main agent. To use another, name it in your message: "use Claude Opus for the
subagent"; the host setting `subagent_model_allowlist` can also list up to 32 routes the main
agent may choose without you naming them, and the child's detail view lets you pick the model
and reasoning effort for its next attempt. If you do not have access to that model, Ru tells
you instead of picking another.

## Limits

Subagents cannot create more subagents. There is no limit on how many run at once. If you hit your
provider's rate limit, set the `RU_MAX_RUNNABLE_SUBAGENTS` environment variable to a number.

More in [Subagents in depth](../operations/subagents.md).
