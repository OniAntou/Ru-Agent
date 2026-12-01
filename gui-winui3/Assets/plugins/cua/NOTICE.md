# Cua Driver plugin: credits and notices

This plugin lets Ru use **Cua Driver**, an open-source desktop driver with an MCP server, made by
**Cua AI, Inc.** (GitHub: trycua).

- Cua Driver and its documentation: https://github.com/trycua/cua and https://cua.ai
- Licence of the Cua repository: MIT, https://github.com/trycua/cua/blob/main/LICENSE.md
- The Cua name and logo belong to Cua AI, Inc. `logo.svg` in this folder is a copy of
  `img/logo_black.svg` from that repository. Use of the name and logo is covered by Cua's own
  trademark policy (`legal/TRADEMARKS.md` in their repository).

What is in this folder was written for Ru, not by Cua: `ru-plugin.json`, `mcp.json`, `AGENTS.md`
and the `cua-desktop` skill. This is not an official Cua release. This plugin does not contain Cua
Driver. When you turn it on, Ru downloads one pinned Cua release (cua-driver-rs-v0.70.2) from GitHub,
checks its SHA-256 and that its programs are signed by Cua AI, Inc., and keeps it in its own folder
(`%LOCALAPPDATA%\Ru\runtimes\cua-driver`). Cua Driver's own licence and third-party notices ship inside
that download as `LICENSE` and `THIRD_PARTY_NOTICES.md`. Ru turns Cua Driver's product telemetry off for
the server it starts (`CUA_DRIVER_RS_TELEMETRY_ENABLED=0`); running Cua Driver yourself leaves its own
setting in force.

## Licence of the copied Cua material

Source: https://raw.githubusercontent.com/trycua/cua/main/LICENSE.md

```
MIT License

Copyright (c) 2025 Cua AI, Inc.

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```
