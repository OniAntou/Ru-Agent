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

- [A provider route table for Models.dev providers](adr/0052-provider-route-table.md)
- [Native continuation under the same model and a window-sized handoff](adr/0049-native-continuation-and-window-sized-handoff.md)
- [No Continue gate; a deny settles the call, not the run](adr/0048-no-continue-gate.md)
- [Advisor: the main model consults a second pinned model on any provider](adr/0047-advisor-consultation.md) (proposed)
- [Rejected: self-evolution runs](adr/0046-self-evolution-runs.md) (rejected)
- [Detached background subagents and manual PR integration](adr/0045-detached-background-subagents.md)
- [Advisory verification of declared checks](adr/0039-advisory-verification.md)
- [Tool descriptor table](adr/0038-tool-descriptor-table.md)
- [Broker-owned language-server tools](adr/0037-language-server-tools.md)
- [Explicit pinned GitHub skill package installation](adr/0036-explicit-skill-package-installation.md)
- [Explicit MCP Streamable HTTP behind the existing Broker authority](adr/0035-mcp-streamable-http.md)

- [Shared skill catalog and run-local workflow snapshots](adr/0032-skill-catalog-and-workflow-snapshots.md)

- [Retire the legacy tool surface](adr/0029-retire-legacy-tool-surface.md)
- [Bounded programmatic coding tools](adr/0028-bounded-programmatic-coding-tools.md)
- [Pinned coding tool profiles](adr/0027-pinned-coding-tool-profiles.md) (legacy compatibility superseded by 0029)

- [`read` returns workspace images to vision models](adr/0026-read-returns-workspace-images.md)
- [MCP servers through the Broker behind one `mcp` tool](adr/0025-mcp-servers-through-the-broker.md)
- [Bounded session-run handoff across model changes](adr/0023-bounded-session-run-handoff.md)
- [Full access is literally full](adr/0021-full-access-is-literally-full.md)
- [Always allow parallel sessions in one workspace](adr/0020-always-parallel-workspace-sessions.md)
- [Product packages and explicit updates](adr/0019-product-packages-and-explicit-updates.md)
- [Architecture decision records](adr/)
- [ASP.NET Core Public Host](adr/0001-aspnet-core-public-host.md)
- [Canonical Ru data location](adr/0004-canonical-ru-data-location.md)
- [Local conversational-model retirement](adr/0005-retire-legacy-llama-line.md)
- [Structured logging and activity](adr/0006-structured-logging-and-activity-boundaries.md)
- [Shared workspace coordination](adr/0008-shared-workspace-coordination.md)
- [Broker execution authority (superseded in part by 0014)](adr/0009-broker-execution-authority.md)
- [Product logic outside WinUI code-behind](adr/0010-product-logic-outside-winui-code-behind.md)
- [Model autonomy and workspace trust boundary](adr/0011-model-autonomy-and-workspace-trust-boundary.md)
- [In-process model runner](adr/0012-in-process-model-runner.md)
- [SQLite business persistence](adr/0013-consolidate-business-persistence-in-sqlite.md)
- [In-process execution (terminal sandbox portion superseded)](adr/0014-in-process-execution-and-terminal-sandbox.md)
- [Retire terminal OS sandbox](adr/0015-retire-terminal-os-sandbox.md)
- [Workspace terminal policy](adr/0017-workspace-terminal-policy.md)
- [Approval patterns and durable folder grants](adr/0018-approval-patterns-and-durable-folder-grants.md)
- [Delegated subagent runs](adr/0022-delegated-subagent-runs.md)

- [Relational history and database maintenance](adr/0030-relational-history-and-database-maintenance.md)
- [Computer use through the Broker](adr/0031-computer-use-through-the-broker.md)
- [Provider-hosted web search](adr/0033-provider-hosted-web-search.md)
- [Named custom providers](adr/0034-named-custom-providers.md)
- [Built-in browser tool through the Broker](adr/0055-built-in-browser-tool-through-the-broker.md)
- [Computer use in the background, yielding to the user](adr/0067-computer-use-yields-to-the-user-and-acts-on-elements.md)
- [Computer use notices the user in its window and names element actions](adr/0068-computer-use-notices-the-user-in-its-window-and-names-element-actions.md)
- [A durable session goal](adr/0069-a-durable-session-goal.md)
- [`present` declares a workspace file for the user](adr/0070-present-declares-a-workspace-file.md)
- [Session references in a prompt](adr/0071-session-references-in-a-prompt.md)
- [An ACP server on stdio](adr/0072-an-acp-server-on-stdio.md)
- [A glowing border marks the window computer use works in](adr/0073-a-glowing-border-marks-the-window-computer-use-works-in.md)
- [Completion checks are said before the final reply](adr/0074-completion-checks-are-said-before-the-final-reply.md)

Git history is the recovery source for removed dated plans, specifications,
reviews and verification records.

Agent permissions use the canonical, session-scoped `plan` / `standard` /
`full_access` profiles defined by the Protocol catalog and described in
[tool policy](operations/agent-tools.md); [CONTEXT.md](../CONTEXT.md) defines the
domain terms. This index does not restate the matrix.

- [Subagents](operations/subagents.md): coding/review task browser, explicit model requests, main-agent controls and guarded integration.
