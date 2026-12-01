---
name: debug-web-page
description: Reproduce and diagnose a web page problem with Chrome DevTools: console errors, failed requests and slow loads
---

# Debug a web page

The plugin's server is `chrome-devtools-mcp`; call it with the `mcp` tool.

1. `op=list_tools` on `chrome-devtools-mcp` once and read the tool descriptions. If the server is unavailable, tell the user it needs Node.js 20.19 or newer and Google Chrome, then stop.
2. Open the page, reproduce the problem, and read the console messages and failed network requests first. They usually name the cause.
3. For a slow page, record a performance trace and report the biggest costs with the numbers you saw, not guesses.
4. Change one thing at a time in the user's code, reload, and check the same signals again.
5. Report what you saw (message text, status codes, timings) and what changed after your fix.
