---
status: accepted
date: 2026-09-30
---

# Run model generation in the Host process

The private worker seam no longer earned its cost. The Public Host was its only
consumer, the renderer of every field on its wire, and the owner of the
credential store it read from. We decided that one model step runs inside the
ASP.NET Core Public Host through `InProcessModelStepRunner`
(`RuBackend/Harness/ModelRunner/`) behind the existing `IModelStepRunner` seam,
built on `RuAgent.Runtime.Model` and `RuAgent.Runtime.Adapters`. The typed
worker WebSocket protocol v2, the `RuAgent.Runtime.Worker.exe` executable and
the `RuAgent.Runtime.Worker` class library are all retired.

The runner keeps the behavior the loopback transport carried: conversation
build, bounded five-attempt retry with 2 s/5 s/10 s/20 s backoff and selection feedback,
reset-frame semantics, monotonic delta sequence, receipt validation, and the
stable failure codes. `AgentProviderSnapshotFactory` returns
`ProviderBootstrapData` directly instead of writing a single-use DPAPI handoff
file; the Host assembles the typed `ModelGenerationRequest`, so the request
shape is validated as a type, not as parsed JSON.

Amendment (2026-10-02): the bounded-retry and selection-feedback concept above
was extended past the runner's own attempts into the harness loop. A dead-end
model step now gets bounded durable `[HARNESS RECOVERY]` notes (2 unverified, 2
model-repairable, 1 empty reply, ≤6 per window) that return to the same model
and provider, and an exhausted provider-transient failure ends the run with a bounded
named failure code (the explicit-Continue park originally added here was
removed by ADR 0048). Both are bounded self-correction over the same runner,
not provider substitution.

## Trade-off accepted

The worker process was documented as isolation: it could crash without the
Host, and it was a separate address space from the credential store. Both
protections are given up. The Host already owned the credential store, the
settings transaction, and the provider catalog, and it rendered every step
result anyway, so moving generation in-process does not widen who can read a
key — the handoff protected credentials in transit between two processes, not
from the Host. A crash in the model step now fails the run in the Host process;
durable run state in SQLite, with the existing recovery scan on restart, is the
restart story.

## Consequences

- The typed worker protocol v2 is superseded: no private
  model-generation wire contract remains.
- The "owns the private Runtime Worker" clause of ADR-0001 is amended: the
  managed Public Host owns the Broker child only.
- Single execution authority is untouched: ADR-0009's authority moved
  in-process with ADR 0014 (and its terminal sandbox was retired by ADR 0015),
  but no second tool-execution path was added; all tool execution still goes
  through `IToolGateway`/`BrokerExecutionRuntime`.
- The deterministic scripted runner (`RU_SCRIPTED_MODEL`) is the only
  deterministic path; the `RU_HARNESS_WORKER_TOKEN` branch was removed with the
  worker.
