# Chrome DevTools plugin: credits and notices

This plugin lets Ru use **Chrome DevTools MCP** (`chrome-devtools-mcp`), made by **Google LLC** (Apache-2.0).

- Source: https://github.com/ChromeDevTools/chrome-devtools-mcp
- Licence: Apache-2.0, https://github.com/ChromeDevTools/chrome-devtools-mcp/blob/main/LICENSE
- Google and Chrome are trademarks of Google LLC. `logo.svg` in this folder is the Chrome mark as drawn in Simple Icons
  (`icons/googlechrome.svg`, https://github.com/simple-icons/simple-icons, CC0-1.0). The CC0 licence covers that drawing only; the
  mark itself remains Google's. It stands for the Chrome browser this plugin drives; it is not a Chrome DevTools logo.

What is in this folder was written for Ru, not by Google: `ru-plugin.json`, `mcp.json`, `AGENTS.md` and the
`debug-web-page` skill. This is not an official Google release. This plugin does not contain Chrome DevTools MCP: it runs
`npx -y chrome-devtools-mcp@1.14.0`, so Node.js downloads that exact version from the npm registry the first time the
server starts. Unlike Cua Driver and GitHub MCP Server, Ru does not pin a hash for it; npm's own integrity check applies.

The server starts with `--isolated` (a fresh temporary Chrome profile), `--no-usage-statistics` and
`--no-performance-crux`, and with update checks off, so it does not send usage statistics to Google, does not send page
URLs to the Chrome UX Report during performance traces, and does not look for updates. Chrome DevTools MCP exposes the
content of the browser it controls to the agent.
