# Agent performance diagnostics

The Host exposes the `RuAgent.Performance` .NET meter. The
`ru.agent.phase.duration` histogram uses milliseconds and exactly one bounded
`phase` tag. Subscribe with a .NET metrics collector, or use the existing explicit
`OTEL_EXPORTER_OTLP_ENDPOINT` configuration for OTLP metrics alongside traces.
No additional endpoint or upload is enabled by default.

| Phase | What is measured |
| --- | --- |
| `RunAccept` | Host run creation and admission inside the service, from request validation through the durable run row; excludes HTTP body read and client network |
| `ContextRead` | Model-context source load, including persisted rows, decryption/cache checks, compaction projection and current work state |
| `PromptBuild`, `RequestPrepare`, `AdmissionCommit` | Prompt context construction, exact request preparation, and the durable step-start commit |
| `ProviderGate`, `ProviderStream` | Waiting for the provider semaphore, then consuming the selected provider stream |
| `ProviderRetryWait` | Automatic retry cooldown after a rejected attempt; includes interrupted waits, excludes provider streaming |
| `FirstToken`, `FirstText`, `FirstReasoning`, `FirstTool` | Time from provider enumeration to the first nonempty token-bearing delta of each kind |
| `ToolExecution`, `FramePublish` | Each scheduled tool execution and synchronous Host publication of assistant deltas |

First-token timing excludes empty, usage-only and finish chunks. Reasoning and
tool arguments/names count as model output even before visible assistant text.
Absent output kinds produce no invented zero sample. `FramePublish` ends at the
Host buffer; it does not measure GUI receipt, layout or pixels. Some scopes nest,
so adding every histogram value is not an end-to-end duration. Tool scopes may
overlap. Durations use a monotonic clock, not wall-clock timestamps.

Only fixed phase/result tags and numeric measurements are emitted: never run or
session ids, model output, prompts, arguments, paths, key stamps or credentials.
Metrics/listener failures do not change execution outcomes.

The desktop client measures the user-visible half in its own
`RuAgent.Gui.Performance` meter, in milliseconds, with no tags or identifiers:

| Histogram | What is measured |
| --- | --- |
| `ru.gui.turn.submit_to_accepted` | Send action to the accepted run response reaching the view |
| `ru.gui.turn.accepted_to_first_delta` | Accepted run to the first non-whitespace assistant text delta accepted by the view |
| `ru.gui.turn.first_delta_to_text` | First accepted delta to non-whitespace streaming text handed to the reply renderer |
| `ru.gui.turn.submit_to_first_text` | Send action to non-whitespace streaming assistant text handed to the reply renderer (client-side time to first visible token) |

UI-thread render and resize timings join the same meter, also untagged and
content-free. They end when the handler returns; the XAML layout pass it
invalidates runs after the sample.

| Histogram | What is measured |
| --- | --- |
| `ru.gui.markdown.parse` | Markdown source parsing and block render keys for one render |
| `ru.gui.markdown.build` | Applying a rendered Markdown plan to the visible text tree on the UI thread |
| `ru.gui.markdown.decorations` | Redrawing inline-code chips and quote bars after a layout pass |
| `ru.gui.chat.root_resize` | One root/window size change through the chat input-width and composer-placement handler |
| `ru.gui.chat.width_preview` | One conversation-width drag preview over on-screen rows, composer and the rail |

Each completed turn also appends one fixed numeric line to `gui-trace.jsonl`
under the GUI log root (`[ttft] submit_to_first_text_ms=... accepted_ms=...
accepted_to_delta_ms=... delta_to_text_ms=...`). Missing stages read `na`; no
prompt, reply, run id or session id is recorded. The total ends when the text is
handed to the renderer, not at compositor scanout; the provider snapshot is
warmed at run-drive start concurrently with workspace coordination and context
assembly, and the runner awaits the same in-flight snapshot instead of reading
settings, credentials and pin metadata serially after prompt preparation.

`ru.agent.context.cache.lookups` reports `result=hit|miss` for parsed context rows.
`ru.agent.context.projection.lookups` separately reports active-projection
`result=hit|miss` without identifiers. The row counter counts only parsed-row
lookups, not active-projection reuse: an unchanged
warm load can legitimately emit no row lookups. These Host computation caches
are unrelated to provider KV-cache hit rate.
Each context-source instance caches at most 1,024 admitted rows within an
8 MiB conservative accounting budget. Entries expire after two minutes and are
evicted on the next cache access; idle instances have no background timer.
When full, new rows bypass the cache until capacity expires, preventing sequential
scans larger than the cache from repeatedly evicting the entire admitted prefix.
The current key store is checked once per load before projection reuse.
The fingerprint covers the run, key identity and every selected encrypted-row,
context and receipt field. Key failures clear the cache; changed keys/rows cannot
reuse old parsed entries. A separate bounded active projection uses append
watermarks and mutation revisions to avoid rereading covered ciphertexts. Updates
and deletes invalidate it; cold rebuilds still check row fingerprints/audiences.
Current Session Work State and images on active receipts are refreshed. See
[context management](../architecture/context-management.md#active-context-projection)
for the per-source run, memory, lifetime and revision bounds.
Parsed values stay in managed memory only, scoped to the source lifetime;
there is no plaintext checkpoint on disk. This is not a memory-zeroization claim.

## Ru-side work between model steps

On a real workspace most wall time is the provider stream. Ru's own share is
kept off the critical path:

- The workspace baseline (file hashes for the external-change journal) is
  captured in the background with up to eight parallel reads; only tool
  dispatch waits for it, not the first model step.
- Run drive starts resolving the pinned provider snapshot before workspace
  membership, coordinator creation and context assembly finish, so settings,
  catalog and credential reads overlap that startup work; the runner awaits
  the same in-flight or cached snapshot.
- Prepared requests are measured from one UTF-8 copy: size, SHA-256 and the
  context-breakdown sections share the encoded bytes instead of each consumer
  encoding, parsing or hashing the growing body again.
- `grep`, `glob`, `list` and skill discovery resolve protected-path roots once
  per call, not once per file.
- The Git snapshot reads identity, branch and recent history concurrently, then
  status; the PATH tool inventory is probed once per drive.

## Reproducible Host benchmark

Run `scripts/benchmark_agent_loop.ps1` on Windows while other test/process
matrices are idle. It shares their machine-wide lock and exits 75 on contention.
See [the workload and commands](../../tools/agent-performance/README.md).
CI runs the same gate and preserves sample logs plus `report.json` as an artifact.

The fixture uses generated files, synthetic prompt/model data and an in-process
HTTP handler. Its SQLite, exact preparation, dispatch, Broker reads and receipts
are real. It measures Host work and message-prefix stability; it does not establish
provider latency, actual KV-cache hits, model quality or native UI performance.
Compare matched tasks/provider settings separately when investigating live delays.

### Provider retry and effort evidence

Step traces add bounded `provider.attempts` (1-5), `provider.selected_effort` and
`provider.effective_effort` on successful model results. Fixed retry diagnostics
also report attempt/code/wait duration on provider errors; do not treat one model
step as one HTTP request. Truncation reduces effort only while its repair is
pending; later ordinary steps restore the selected effort. Checkpoint calls have
separate durable admission and usage, including their one allowed format repair.
Synthetic loop measurements exclude real model/network latency; use matched
private tasks and actual verifier outcomes for coding-quality comparisons.

The benchmark script keeps structured JSONL on stdout and stores stderr in each
sample's `.stderr.log`; diagnostic lines cannot be parsed as measurement rows.

A positive Retry-After longer than the five-minute automatic wait budget fails the
step without an early retry. The original delay is retained on the exception; a
new message starts a fresh run, not an automatically scheduled cooldown.
