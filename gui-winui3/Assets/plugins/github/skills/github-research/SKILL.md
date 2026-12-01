---
name: github-research
description: Answer questions about a GitHub repository, issue or pull request by reading it through the GitHub MCP server
---

# GitHub research

The plugin's server is `github-mcp`; call it with the `mcp` tool.

1. `op=list_tools` on `github-mcp` once and read the tool descriptions. If the server reports a missing credential, tell the user to paste a GitHub token on the plugin's page, then stop.
2. Find before you read: search repositories, code, issues or pull requests, then open only the few results that matter.
3. Read an issue or pull request with its own read tool, including its comments and review state, before summarising it.
4. Quote file paths, issue and pull request numbers, and commit hashes so the user can check each claim.
5. This plugin starts read-only. If the user asks you to create or change something on GitHub, say that the plugin is read-only and how to change it (remove `--read-only` from the plugin's `mcp.json`, which asks them to approve again), rather than looking for a way around it.
