# Subagents

For a big task, Ru can hand part of the work to a **subagent**: a helper that works on its own and
reports back. Ru decides when this helps, or you can ask for it:

> Use a subagent to check `parser.cs` for boundary errors, then summarize what it found.

## What a subagent can do

It can research, search the web, review code or change files.

- It works on a private copy of your project. Changes reach your project only when the main agent
  applies them, and nothing is committed or pushed.
- Git must be installed.
- In `plan` mode it can only read.

## Follow its progress

- **Desktop:** open the **Subagents** panel on the side.
- **Terminal:** type `/subagents` to list them, or `/subagents <agent-id> result` to read a result.

To message or stop a subagent, or to use its changes, ask the main agent. Stopping the main task also
stops its subagents.

## Which model it uses

The same as the main agent. To use another, name it in your message: "use Claude Opus for the
subagent". If you do not have access to that model, Ru tells you instead of picking another.

## Limits

Subagents cannot create more subagents. There is no limit on how many run at once. If you hit your
provider's rate limit, set the `RU_MAX_RUNNABLE_SUBAGENTS` environment variable to a number.

More in [Subagents in depth](../operations/subagents.md).
