---
status: accepted
date: 2026-12-04
---

# Keyed search providers and rendered pages for the web tools

## Context

The web tools failed often in real sessions. The local run history showed
`web_search_irrelevant_results` as the most common tool failure: the free HTML
engines refuse automated clients or return off-query pages (see ADR 0033's
measurements). `web_fetch` also failed with `web_content_empty` on pages whose HTML
is only a script shell.

The constraints:

- **One execution authority** ([ADR 0009](0009-broker-execution-authority.md)).
  Network tools execute in the Broker and every request passes `WebPolicy` and
  `WebConnectionPolicy`.
- **No silent substitution.** A failing provider must not quietly turn into
  another one: any switch is visible to the model and the user.
- **No secrets in logs, URLs, results or history.**
- **Permissions are not widened.** `web_fetch` is `network.fetch` and automatic in
  the canonical profiles; the `browser` tool is `TerminalExecute` and asks.
  Rendering under `web_fetch` must not give `network.fetch` the browser's reach.
- **Pinned profiles** (ADR 0043). Neither tool's description nor schema changes.

## Decision

1. **Keyed search providers.** The user may choose Brave Search, Tavily or Exa in
   Customize > Plugins > Web search and save its API key. The choice is the
   `web_search_provider` setting; each provider's key is its own Windows Credential
   Manager entry (`web_search_<provider>_api_key`), and a save must name the
   provider with its key, so a key only ever reaches the service it was saved for.
   `GET /settings` reports which providers have a key, never a key.
2. **Read at call time, sent in a header.** The Broker reads the choice and key
   through `IWebSearchKeySource` on every search, adds the key to the run's
   redactor, sends it only in the provider's documented header, and refuses
   redirects. Endpoints are fixed public services and still pass `WebPolicy`.
3. **A key failure falls back, and says so.** With a provider chosen it alone
   answers. When it refuses the key (`web_search_key_rejected`), its quota or rate
   limit is spent (`web_search_quota_exceeded`) or the key cannot be read
   (`web_search_key_missing`, `web_search_key_unavailable`), that search runs on the
   free engines and its result carries `fallback: {provider, code, notice, note}`.
   The note tells the model to pass the notice to the user, and the activity row
   shows it (the GUI's "free engines used" with the notice as tooltip, the TUI's
   "query — notice" with "free engines used" in the metrics a narrow row keeps).
   The row is the dependable channel: the note sits in untrusted web output, so
   the model may not relay it. The notice is the Broker's fixed sentence. If the free
   engines fail too, the search fails with the key's code. Other failures,
   `web_search_provider_failed` and `web_search_no_results`, keep their codes
   without a fallback: they say nothing about the key. Status mapping follows each
   provider's documented statuses (Brave reports an invalid key as 422). Without a
   provider, the free engine race is unchanged. The owner chose this over failing
   by name: a search keeps working while the key is fixed, and the switch is never
   silent.
4. **Provider-hosted search keeps precedence.** On a run that pinned ADR 0033's
   provider-hosted search, the model searches through its provider and the Broker's
   `web_search` is not advertised, so the key is not used there. The owner chose
   this; the Customize card says so.
5. **Rendered fetch.** When an HTML page's markup has no readable text, `web_fetch`
   renders it once in a throwaway headless Chromium (`ChromiumWebPageRenderer`):
   ephemeral profile, downloads denied, images off, one render at a time, 30 s, all
   of the page's traffic bounded to four times the download bound, and the HTML
   itself to the download bound. The result carries `"rendered": true`. Without a
   Chromium browser, or when the render fails, the original `web_content_empty`
   stands.
6. **The page's network is web_fetch's network.** The browser's only route out is
   `WebRenderProxy`, a loopback proxy owned by the render. It allows ports 80 and
   443, resolves each host itself, and connects through
   `WebConnectionPolicy.OpenValidatedConnectionAsync`, so page scripts cannot reach
   loopback or the LAN, DNS rebinding included. Chromium's implicit loopback bypass
   is removed (`--proxy-bypass-list=<-loopback>`), QUIC is off and WebRTC may not
   use unproxied UDP. A machine-wide proxy policy can override the command line, so
   the browser must first load a probe URL on a never-resolving name
   (`ru-render-probe.invalid`) that only this proxy answers, with a per-render
   nonce; without the nonce nothing is rendered. The page the render ends on must
   pass `WebPolicy` again.

## Consequences

- `web_fetch` can start a browser process without an approval. It reaches nothing
  `web_fetch` itself could not, but it does run page scripts with that reach.
  Interaction, sign-ins and persistent profiles stay with the `browser` tool.
- Terminal children are not network-sandboxed (ADR 0015), so the loopback proxy is
  not a new egress path for them.
- Keyed search adds three providers whose documented contracts the adapter
  follows; a contract change shows up as `web_search_provider_failed`.
- No tool description, schema, profile or permission changes.
