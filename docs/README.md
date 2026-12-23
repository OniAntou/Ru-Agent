# Ru documentation

Current operating documentation and accepted architecture decisions live here.
Dated reviews, verification snapshots and completed implementation plans belong
in Git history; `tests/test_current_documentation.py` keeps these locations from
accumulating stale drafts.

## Guides

Task-oriented pages for people using Ru; start here before the reference material below.

- [Install Ru](guide/install.md)
- [Connect a provider and run your first task](guide/first-task.md)
- [Permissions and approvals](guide/permissions.md)
- [Using the terminal UI](guide/terminal-ui.md)
- [Teach Ru your project](guide/teach-ru.md)
- [Subagents](guide/subagents.md)
- [Troubleshooting](guide/troubleshooting.md)

New to coding agents? [What is a coding agent?](blog/what-is-a-coding-agent.md) explains the loop.
Evaluating Ru or another one? [How to choose a coding agent for Windows](blog/coding-agent-for-windows.md)
covers the questions worth asking about native support, provider keys, data and permissions.

## Current system

- [Windows distributions and updates](operations/distribution-and-updates.md)
- [Architecture and ownership](architecture.md)
- Component implementation: [Host](architecture/host.md), [Harness](architecture/harness.md),
  [Broker](architecture/broker.md), [GUI](architecture/gui.md), [TUI](architecture/tui.md),
  [Providers](architecture/providers.md)
- [Domain language](../CONTEXT.md)
- [Context management and checkpoints](architecture/context-management.md)
- [Database history, backup and maintenance](operations/database-maintenance.md)
- [Current runtime behavior](operations/runtime-behavior.md)
- [Long runs and their ceilings](operations/long-runs.md)
- [Agent performance diagnostics and offline benchmark](operations/agent-performance.md)
- [The stdio RPC bridge](operations/rpc.md)
- [The ACP server](operations/acp.md)
- [TypeScript SDK for the bridge](../sdk/ru-agent/README.md)
- [TUI known limitations and debugging](operations/tui-known-limitations.md)
- [Provider catalogs and model-specific reasoning](operations/provider-catalog.md)
- [Operations and verification](operations/verification.md)
- [Agent tools and truthful execution](operations/agent-tools.md)
- [Browser DOM and DevTools automation through MCP](operations/browser-automation.md)
- [Skill setup, invocation and continuity](operations/skills.md)
- [Workspace project memory](operations/project-memory.md)
- [Custom Terminal/SWE/Everyday coding benchmark](../tools/coding-benchmark/README.md)
- [Logging and diagnostics](operations/logging.md)
- [Python runtime boundary](operations/python-runtime-boundary.md)
- [Shared workspace coordination](operations/shared-workspace-coordination.md)
- [Driving Ru without a provider](operations/scripted-model.md)
- [ASP.NET Core public route contract](aspnetcore-route-matrix.md)
- [Canonical route data](../backend-dotnet/public-route-contract.json)
- [Contributing](../CONTRIBUTING.md)
- [Documentation site](../docs-site/README.md): how these pages are published
- [Agent guidance](../AGENTS.md)

## Decisions

Architecture decision records live in the [decision register](adr/): one dated file per decision, each with its own status. The register is the full list; the architecture and component references link the records that govern current behavior.

Git history is the recovery source for removed dated plans, specifications,
reviews and verification records.

Agent permissions use the canonical, session-scoped `plan` / `standard` /
`full_access` profiles defined by the Protocol catalog and described in
[tool policy](operations/agent-tools.md); [CONTEXT.md](../CONTEXT.md) defines the
domain terms. This index does not restate the matrix.

- [Subagents](operations/subagents.md): coding/review task browser, explicit model requests, main-agent controls and guarded integration.
