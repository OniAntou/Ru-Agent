---
name: cua-desktop
description: Operate desktop apps through the Cua Driver MCP server (cua-driver) and verify each step
---

# Cua desktop

The plugin's server is `cua-driver`; call it with the `mcp` tool.

1. `op=list_tools` on `cua-driver` once, and read the tool descriptions before the first call. If the server is unavailable, tell the user that Ru's copy of Cua Driver is missing or damaged and that turning the plugin off and on again repairs it, then stop.
2. Observe before acting: list apps and windows, then read the target window's state or take a screenshot.
3. Act in small steps, one app at a time, and observe again after each step to confirm it did what you expected.
4. Prefer the built-in `computer` tool for tasks on a visible, focused window; use this server when the task should run in the background or the built-in tool cannot reach the app.
5. Stop and ask the user before anything destructive: closing or killing an app, deleting, sending, purchasing, or changing settings.
6. Report what you did and what you saw, not what you assumed.
