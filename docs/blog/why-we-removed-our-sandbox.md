---
date: 2026-12-17
updated: 2026-12-18
seo_title: "We Built a Sandbox for Our Coding Agent, Then Removed It"
description: "Ru once ran commands in a Windows AppContainer sandbox, then removed it: what the sandbox took to run, what we gave up, and how to get isolation now."
---

# We built a sandbox for our coding agent, then removed it

*17 December 2026 · Engineering notes*

"Is it sandboxed?" is the right first question to ask about any coding agent. For Ru the answer is
**no**. It used to be partly yes. This post is about that decision, including what it costs.

## What we built

A coding agent touches your machine in two quite different ways:

1. **Structured file tools**: read this path, replace this text in that file. Ru sees the exact path
   before anything happens and can check it.
2. **Terminal commands**: `npm test`, `dotnet build`, `git status`. Ru sees a command line, and then an
   arbitrary program runs.

The first kind is easy to police. The second is not, so in October 2026 we put terminal commands in
the default `standard` mode inside a
[Windows AppContainer](https://learn.microsoft.com/en-us/windows/win32/secauthz/appcontainer-isolation),
the isolation primitive behind Store apps.

## What it takes to run one

"Put it in an AppContainer" is one sentence. The implementation was a list:

- create a container profile for each workspace and session, and clean it up afterwards;
- grant that container write access to the project folder through ACLs, and take the grant away
  when the session ends;
- grant read access to the toolchains installed under your user profile, or nothing builds;
- give it a temp directory of its own;
- keep the network off, and turn it on for individual commands that were approved to use it;
- provide an escape hatch for commands that cannot run confined, with its own approval prompt;
- handle crashes, so a profile left behind never comes back with its old permissions.

Each item is reasonable. Together they put a lot of platform-specific machinery on the path of every
single command, and a coding agent's whole job is running other people's toolchains, in whatever
strange way they happen to be installed.

## The decision

We chose **coding reliability over OS confinement** and retired it. The record is
[ADR 0015](../adr/0015-retire-terminal-os-sandbox.md), and the original design is still there to read
in [ADR 0014](../adr/0014-in-process-execution-and-terminal-sandbox.md).

![Diagram of what checks each kind of action in Ru: file tools get path and protected-path checks, terminal commands get a classifier and approval rules and then run as your Windows user with no OS sandbox](images/permission-layers.svg)

## What we kept

- File tools still resolve the real path and check it, including protected paths in `plan` and
  `standard`.
- `plan` mode still refuses terminal commands entirely.
- `standard` still classifies commands and applies your approval rules.
- Every command still runs in a Job Object, so stopping a run stops its process tree, with timeouts
  and output limits.
- Known secrets are stripped from the child environment and redacted from terminal output.

## What we gave up

This is the part that should not be softened:

- A command Ru runs **can read and write anything your Windows user can**, including outside the
  project.
- It **can use the network**.
- Redaction is not a boundary. A program that wants to read a file and send it somewhere does not need
  Ru's cooperation.
- So an approval prompt protects you from **mistakes**. It does not protect you from a command that
  was written to get around it, for example one suggested by a model that was misled by text it read.

## If you need isolation

Put the boundary where it can actually hold:

1. **A virtual machine** with the project and nothing you would mind losing.
2. **`plan` mode** when you only want questions answered and no commands run.

## Read more

- [What can a coding agent do on your PC?](what-ru-can-do-on-your-pc.md)
- [Permissions and approvals](../guide/permissions.md)
