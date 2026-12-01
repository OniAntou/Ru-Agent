# GitHub plugin: credits and notices

This plugin lets Ru use **GitHub MCP Server**, GitHub's official MCP server, made by **GitHub, Inc.** (MIT).

- Source and releases: https://github.com/github/github-mcp-server
- Licence: MIT, https://github.com/github/github-mcp-server/blob/main/LICENSE
- GitHub and the GitHub logo are trademarks of GitHub, Inc. `logo.svg` in this folder is the GitHub mark as drawn in Simple Icons
  (`icons/github.svg`, https://github.com/simple-icons/simple-icons, CC0-1.0). The CC0 licence covers that drawing only; the mark
  itself remains GitHub's, and its use is governed by GitHub's logo usage guidelines.

What is in this folder was written for Ru, not by GitHub: `ru-plugin.json`, `mcp.json`, `AGENTS.md` and the
`github-research` skill. This is not an official GitHub release. This plugin does not contain GitHub MCP Server.
When you turn it on, Ru downloads one pinned release (v2.3.0) from github.com, checks its size and SHA-256, and keeps
it in its own folder (`%LOCALAPPDATA%\Ru\runtimes\github-mcp-server`). The program is not code-signed by GitHub, so
the SHA-256 is the only check Ru can make. Its licence and third-party notices ship inside that download.

Your GitHub token is stored in Windows Credential Manager under `ru-mcp-github` and is passed to the server as the
environment variable `GITHUB_PERSONAL_ACCESS_TOKEN` when it starts.
