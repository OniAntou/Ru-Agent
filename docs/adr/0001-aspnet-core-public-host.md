---
status: accepted
date: 2026-08-13
---

# ASP.NET Core is Ru's only public host

Ru keeps the authenticated public contract in ASP.NET Core. The route count
lives in `backend-dotnet/public-route-contract.json`, not in this record; the
Python documentation guards fail when docs and contract drift. There is no
WebSocket route; the media surfaces were removed on 2026-09-13. Python product
processes no longer exist; any future private adapter may not expose a public
HTTP fallback, because dual public ownership previously added latency, route
drift, and ambiguous lifecycle ownership.

The ASP.NET Core process is the only public host. It composes the Broker
in-process (ADR 0014); there is no Broker child process. RuApp starts or
attaches to that host through its validated descriptor. The Broker is the
execution boundary for local action adapters, not a second public host.
Unknown public paths fail in ASP.NET Core rather than being forwarded to Python.

Clarification (2026-09-01): disposing a GUI/CLI starter releases its local
process handle only. It does not terminate the shared Public Host or place
that Host in a client-owned kill-on-close job. Graceful Host shutdown remains
owned by the Host.

Amendment (2026-09-30): the Host no longer owns a Runtime Worker child. Model
generation runs in the Host process behind `IModelStepRunner` (see
[ADR 0012](0012-in-process-model-runner.md)). Tool execution likewise moved
in-process with ADR 0014; the Host starts no managed child.
