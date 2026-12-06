---
status: accepted
date: 2026-12-06
---

# ChatGPT plan provider through "Sign in with ChatGPT"

## Context

A user with a ChatGPT Plus or Pro plan wants Ru's runs to be paid by that plan
rather than by an OpenAI API key. OpenAI offers this to open-source and locally run
apps through "Sign in with ChatGPT" token sharing
(<https://developers.openai.com/siwc/token-sharing-open-source>):

- The app registers itself on the user's first sign-in. It sends
  `client_id=dynamic_agent_client`, its name as `agent_name_hint`, and a stable,
  opaque `ext_agent_host_id`. OpenAI returns an issued `client_id` (`oaiapp_...`)
  with the authorization code. Reauthorization reuses the issued id and host id.
- The flow is OAuth 2.0 authorization code with PKCE (S256), no client secret,
  `resource=https://api.openai.com/v1` and scope
  `openid profile email offline_access resource.invoke chatgpt.tokens.use.direct`.
  The redirect URI must be an HTTP loopback on `127.0.0.1`, not `localhost`.
- Access tokens live one hour. Refresh tokens live 30 days and rotate on every
  refresh, so reusing an old one (`refresh_token_reused`) revokes the sign-in.
- Inference is the public `POST https://api.openai.com/v1/responses` with the access
  token as bearer, `store: false` and `stream: true`. The plan's models come from
  `GET /v1/models`: `models[]` entries named by `slug`, offered when `visibility` is
  `list`.
- Plan usage limits are structured errors such as
  `subscription_sharing_usage_limit_exceeded` (429). OpenAI never falls back to
  another billing path.

Ru's constraints: one pinned provider, model and protocol per run, with no silent
substitution; failures end with bounded named codes; and credentials stay in
Windows Credential Manager and out of logs and history.

## Decision

**A provider of its own.** The plan is the provider `ChatGPT` (alias `chatgpt`,
"ChatGPT plan") in `ProviderAliases`, marked `SignInOnly`. It is not a mode of
`openai`. It uses the `openai_responses` protocol and the same endpoint as
`openai`, but has its own credential, catalog scope and pin. A run pinned to one
never runs on the other, and an expired sign-in never falls back to an API key.
Its model is the generic `model` setting, as for a Models.dev provider.

**The Host owns sign-in and tokens.** `ChatGptPlanSession`, a Host singleton,
does three things:

- Runs the browser flow. A raw `TcpListener` binds `127.0.0.1` (port 1455, or any
  free port) and answers only `/auth/callback`. It checks `state` in constant time,
  accepts one callback and gives up after ten minutes. A raw socket is used because
  http.sys would need a URL reservation for a `127.0.0.1` prefix.
- Exchanges the code and checks the ID token's issuer, audience, expiry and nonce.
  The ID token arrives directly from the token endpoint over TLS, which OpenID
  Connect Core 3.1.3.7 accepts in place of a signature check.
- Hands out access tokens. `GetAccessTokenAsync` is the only way to get one. It
  refreshes within five minutes of expiry, and a single gate serializes refreshes
  across runs, subagents, the advisor and the catalog. A rotated refresh token is
  stored before the new access token is used.

Clients start the flow with `POST /settings/provider/sign-in`
(`{"backend_choice":"chatgpt"}`), open the returned OpenAI URL in the system
browser, and poll `GET /settings/provider/sign-in/{flowId}`. The shared
`SettingsApiClient.SignInWithChatGptAsync` refuses to open any page that is not
`https://auth.openai.com`. Sign-out reuses `POST /settings/provider/remove`: it
tries to revoke the refresh token at the issuer's published `revocation_endpoint`,
then forgets it. If the issuer does not confirm the revocation, sign-out returns
`chatgpt_revocation_unconfirmed` so the user can disconnect Ru in ChatGPT settings.

**Storage.** Two Credential Manager accounts under service `Ru`:

- `chatgpt_plan_refresh` holds the refresh token. It is the provider's credential
  account, so it decides "signed in" and is deleted on sign-out.
- `chatgpt_plan_client` holds the registration as JSON: host id, issued client id,
  and the current sign-in's id and email. Host id and client id survive sign-out.

Access tokens live only in memory and are added to the known-secret redactor as
they are minted.

**Pins stay stable across refreshes.** A credential revision used to be the hash
of the stored key. For the plan it is the hash of the sign-in id: stable across
token refreshes and new on every sign-in. `ProviderCredentialReader` gives the
catalog and the snapshot factory one answer of (secret, revision). The snapshot
factory caches a run's pinned snapshot as before. For the plan,
`GetAsync` returns `WithCredential(current token)`, so every step sends a current
token under the unchanged pin.

**Errors.**

| Code | Meaning |
|---|---|
| `chatgpt_sign_in_required` | Signed out, or a refresh refusal that means the sign-in is gone. The refresh token is forgotten; the registration stays. |
| `chatgpt_token_unavailable` | The token endpoint failed transiently. A still-valid cached token keeps working. |
| `chatgpt_client_invalid` | The issuer refused the issued client id. Ru forgets it with the sign-in, so the next sign-in registers anew under the same host id. |
| `chatgpt_session_too_large` | The refresh token does not fit the vault. |
| `quota_exhausted` → `provider_quota_exhausted` | `subscription_sharing_usage_limit_exceeded`. Waiting for a retry does not lift a plan limit. |

Sign-in failures are named `chatgpt_sign_in_denied`, `chatgpt_sign_in_failed`,
`chatgpt_registration_incomplete`, `chatgpt_sign_in_rejected` (OpenAI refused the code),
`chatgpt_tokens_incomplete` (no refresh or ID token) and `chatgpt_plan_not_granted`.
The last one means the user signed in but OpenAI did not grant
`chatgpt.tokens.use.direct`, for example on a Free plan. OpenAI's docs say not to run
inference without that scope, so Ru stores nothing. A failure also carries a bounded
`detail`: OpenAI's OAuth error, or `http_<status>` when it named none. The detail is
shown to the user and logged, never a token.

The loopback page answers the browser only after the code exchange ends, so it shows
the real outcome. The issued client id is stored as soon as the callback brings it, so
a failed first sign-in reauthorizes on retry instead of registering Ru again.

**Clients.**

- **Terminal.** `/provider chatgpt` and `/key chatgpt` open the browser and wait;
  Esc cancels. No new slash command is added.
- **Desktop app.** Settings › Providers has a ChatGPT plan card. It offers
  "Continue with ChatGPT" when signed out. When signed in it shows "Using ChatGPT
  plan" with the account's email, a "Manage usage" link to
  `https://chatgpt.com/settings/usage`, and Sign out.
- **Both.** The plan is a fixed group in the model picker.

Provider-hosted web search is not pinned for the plan: OpenAI does not say the
hosted tool is covered, and an unsupported capability would fail the run.

## Consequences

- A ChatGPT Plus or Pro user can run Ru on their plan with no API key, and usage
  counts against the plan's own limits.
- The plan is eligible only while Ru is an open-source or personal, locally run app.
  A paid or remotely hosted distribution must join OpenAI's waitlist first.
- The flow needs a browser on the same machine as the Host. OpenAI does not offer a
  device-code flow for this program.
- Model capabilities come only from what `/v1/models` publishes. A model without
  published reasoning levels or a context window uses the shared defaults, and the
  pin records that as assumed.
- The public route surface grows by three routes, to 64.
