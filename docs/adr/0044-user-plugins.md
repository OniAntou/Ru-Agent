---
status: accepted
date: 2026-11-06
---

# User plugins: bundled skills, instructions, hooks and MCP servers

## Status

Accepted by the owner on 2026-11-06 (user-level only; no plugin slash commands).

## Context

The owner wants users to create, share and install plugins: one folder that bundles
the extension points Ru already has. Today each lives in its own fixed place:

- Skills: `SkillRoots.For/ForUser` (project, user and `%LOCALAPPDATA%\Ru\skills` roots),
  GitHub packages under ADR 0036.
- Instructions: `RuInstructionLoader` (`~/.ru/AGENTS.md`, then workspace files).
- Slash commands: `CustomPromptCommands`, expanded by the CLI only.
- Hooks: `HookConfiguration.Load` over `~/.ru/hooks.json` and, once trusted,
  `<workspace>/.ru/hooks.json`.
- MCP servers: `McpConfiguration`, the user's `~/.ru/mcp.json` only (ADR 0025).

Several documents state that plugins are not loaded or discoverable
(`runtime-behavior.md`, `harness.md`, `CONTEXT.md`).
Hooks and MCP servers run programs as the user, so a plugin is executable content
and needs the boundaries the owner chose: full contents, with consent.

## Decision

1. **A plugin is a folder with `ru-plugin.json`.** The manifest is strict (unknown
   fields rejected): `id` (`^[a-z][a-z0-9-]{0,23}$`, so `<id>-<server>` still fits the
   MCP name limit), `name`, `description`, `version`. Optional parts are found by
   fixed names: `skills/`, `AGENTS.md`, `hooks.json`, `mcp.json`, each with the same
   format and limits as today. Plugins carry no slash commands: reusable prompts are
   skills, which the model loads on demand.

2. **User-level only.** Plugins live in `~/.ru/plugins/<id>` (local and created) and
   `%LOCALAPPDATA%\Ru\plugins\<id>` (managed GitHub installs). There are no project
   plugins: they would reopen workspace-declared MCP servers (ADR 0025) and
   trust-gated workspace hooks. A plugin is off until the user enables it, and the
   enabled set is stored on the Host side, never inside the plugin folder.

3. **Each part joins its existing loader at the lowest precedence:**
   - Skills: enabled plugins' `skills/` are appended after the user roots in
     `SkillRoots.ForUser`. At most 8 enabled plugins may carry skills (the catalog
     caps roots at 16). A plugin skill shadowed by a user or project skill is reported
     in Customize, not dropped silently.
   - Instructions: a new `PromptInstructionOrigin.Plugin`, source id `plugin:<id>`, read
     after `~/.ru/AGENTS.md` and before workspace files; within the existing 64/256 KiB
     limits and block cap.
   - Hooks: plugin hooks are user-level sources, behaving exactly like
     `~/.ru/hooks.json` at all three `HookConfiguration.Load` call sites.
   - MCP: servers merge into `McpServerHost` as `<id>-<server>`. A name the user's own
     file already declares wins; the plugin's server is refused with a diagnostic.
     Per-call approval (ExternalTerminal) is unchanged.

4. **Consent for executable parts.** The executable surface of a plugin is the
   canonical list of hook events, matchers, commands and timeouts, plus each MCP
   server's transport, command, args, cwd, url and environment variable names (never
   values; the digest still covers the values, so changing one asks again). Enabling
   a plugin with an executable surface shows that list and records its SHA-256 once the
   user allows it; the approval request carries the digest the user was shown and fails
   with `plugin_changed` if the plugin changed meanwhile. A plugin hook receives its
   folder as `RU_PLUGIN_ROOT`; a plugin MCP server starts in its plugin folder unless
   its `cwd` says otherwise. Every load recomputes the digest; on a mismatch the hooks and MCP
   servers of that plugin are suspended (fail closed) and Customize shows "changed,
   approve again". Skills, commands and instructions need only enable, like today's
   files. Instructions and skills remain guidance and never grant permission.

5. **Protection.** Both plugin roots join `ProtectedPathCatalog` (version bump), so the
   agent's structured file tools cannot edit installed plugins in `plan` and
   `standard`; `full_access` stays literally full. The digest is the backstop for
   anything that changes the files outside those tools; the terminal is not confined,
   the same boundary as today.

6. **Creating a plugin.**
   - Customize → Plugins → **New plugin** scaffolds `~/.ru/plugins/<id>` from a short
     form (id, name, description, parts) and opens the folder.
   - A built-in `create-plugin` skill lets the user describe a plugin in chat. Because
     installed roots are protected, the skill writes a draft folder inside the
     workspace (a non-dot folder); the user imports it with **Add plugin from folder**,
     which copies it into `~/.ru/plugins` and goes through enable and consent. A
     plugin the agent wrote is never enabled automatically.

7. **Installing from GitHub.** A `PluginPackageInstaller` reuses ADR 0036's mechanics:
   tree URLs pinned to a full commit, codeload with redirects disabled, size and file
   limits, an exclusive lock, staging and rollback, and per-file hashes in a managed
   manifest. It never runs scripts or installs dependencies. An update that changes the
   executable-surface digest asks for consent again. New routes join
   `public-route-contract.json`.

8. **Lifecycle.** Enabling, disabling, consent and updates apply to new runs; run-local
   skill snapshots (ADR 0032) are unchanged. Disabling a plugin stops its MCP servers.

## Alternatives and consequences

- Project plugins were rejected for v1 (decision 2).
- Safe-only plugins (no hooks or MCP) were the owner's alternative; they chose full
  contents with consent.
- Plugin slash commands were dropped: the owner wants the model, not a composer
  shortcut, to use a plugin's prompts, which skills already provide. `.ru/commands`
  stays a CLI feature.
- Skill ids stay un-namespaced to keep `/skill <id>` and existing preferences
  working; shadowing is reported instead.
- This amends "plugins are not loaded" in `runtime-behavior.md`, `harness.md`,
  `CONTEXT.md` and the CLI README, and extends
  ADR 0025 (a second, user-level MCP source behind consent) and ADR 0036 (a second
  managed package kind).

## Implementation phases

Each phase is built, tested and committed on its own.

1. Manifest and loader; user plugins with skills and instructions; the plugin list
   with enable/disable in Customize → Plugins (Computer use stays); New plugin
   scaffolding. Done.
2. Hooks and MCP with the consent digest and path protection (policy change: full
   matrix). Done.
3. GitHub install and update (new routes: full matrix and route guards). Done:
   `SkillPackageInstaller` takes a package kind; a plugin package needs `ru-plugin.json`
   (whose id must match the folder), writes `.ru-plugin-package.json`, reports `plugin_*`
   codes, and installs under `%LOCALAPPDATA%\Ru\plugins`. A local plugin with the same id
   refuses the install (`plugin_target_exists`).
4. `create-plugin` skill and Add plugin from folder. Done: Ru ships built-in skills in
   `skills-builtin` next to the Host (`BuiltInSkills.Root`), searched after plugin skills so
   any other skill with the same id wins. `create-plugin` writes a draft under
   `ru-plugin-drafts\<id>` in the workspace. The `import` action on
   `POST /agent/v1/plugins/settings` (no new route) copies a draft into `~/.ru/plugins/<id>`
   after checking the manifest, refusing links, more than 256 files or 64 MiB, and any id
   already installed locally or managed; it skips `.git` and installer metadata, copies through
   a staging folder, and never enables the plugin: importing (or freshly installing from GitHub)
   an id clears any enable flag and approval left from an earlier plugin with that id.

## Amendment 2026-12-01: removing a plugin

The Customize page can remove a plugin. `POST /agent/v1/plugins/settings` with `action: "remove"` turns
the plugin off and withdraws its approval before deleting its folder, so its hooks and MCP servers stop
first, and a plugin added again later with the same id starts off and unapproved. The folder must be a
plain folder under a plugin root; a link or junction in it, or as the root, is refused and nothing is
deleted. Only the user reaches this route; the agent still cannot write the plugin roots.

## Amendment 2026-12-01: a pinned program a plugin's MCP server runs

Context: a plugin that wraps an existing tool (the Cua Driver plugin) is useless until the user has installed
that tool by hand. The owner chose that turning the plugin on should be enough, which means Ru fetches a program.

Decision:

1. **The pin lives in Host code.** `PluginRuntimes` holds, per runtime name and CPU, the version, the https URL,
   the archive size and SHA-256, the publisher whose Authenticode signature every executable must carry, and the
   executable's name. A plugin's `mcp.json` can only refer to a name, as `${ru_runtime:name}` in a server's command
   or arguments. A plugin can never supply a URL or a hash, so an imported or agent-drafted plugin cannot make Ru
   download anything. An unknown name, or a name with no build for this CPU, leaves the server out with a reason.
   The first runtime is Cua Driver 0.70.2 (`cua-driver-rs-v0.70.2`, a GitHub pre-release by Cua AI, Inc., MIT):
   x64 was run end to end; the arm64 pin is the release's published digest and has not been run.
2. **The pin is part of the consent.** The consent lines say what is downloaded, from where, its size and the
   start of its SHA-256, the signer, and where it is kept. The consent digest includes the pin, so a plugin that
   uses a runtime is approved for that exact build and a bumped pin shows as "changed, review again". A plugin
   without a runtime keeps the digest it had.
3. **Download only on the user's action.** `POST /agent/v1/plugins/settings` with `action: "install_runtime"`
   downloads the runtimes of a plugin whose current commands were approved. The Customize page calls it right after
   approval and before turning the plugin on, and again if the program is missing or damaged. The model has no route
   to it, and starting a server never downloads.
4. **Download and unpack rules.** Redirects are followed by hand, only to `github.com`,
   `release-assets.githubusercontent.com` and `objects.githubusercontent.com` over https. The download must have the
   pinned size and SHA-256; every `.exe` must pass `WinVerifyTrust` (no UI, no revocation lookup) and be signed by the
   pinned publisher. The archive unpack accepts plain files only, refuses rooted, `..`, drive and reserved paths, and
   is capped in file count and unpacked size. The result is staged and renamed into
   `%LOCALAPPDATA%\Ru\runtimes\<name>\<version>-<arch>`; other builds of that runtime are removed.
5. **Check before use.** A receipt records every file's size and SHA-256. Servers that run a runtime start only
   while every file still matches it (hashing is skipped when names, sizes and write times are unchanged since the
   last pass in the process). A missing or changed runtime suspends the server. Ru never runs a program of the same
   name found on `PATH`. The runtimes folder is a protected path, so the model cannot write it in `plan` or `standard`.
6. **No installer, no system change.** Ru does not run the vendor's installer or its `connect`, `test`, autostart or
   update commands, creates no scheduled task and does not touch `PATH`. Cua Driver's product telemetry is on by
   default; Ru starts its server with `CUA_DRIVER_RS_TELEMETRY_ENABLED=0` (checked with `cua-driver telemetry status`).

Consequences: Ru can now download an executable, which ADR 0036 does not allow for packages. The surface is narrow
(pinned names, hosts, size, hash and signer; user action only) but it is real, and each new runtime needs its pin
reviewed and checked by hand, as Cua Driver's was with `scripts/check_cua_driver.ps1`. Cua publishes new releases
almost daily and marks them pre-release, so Ru stays on the pinned build until a person bumps it. Cua Driver's own
tools (`install_ffmpeg`, `install_extension`, `check_for_update`) can fetch more, but only when called through the
`mcp` tool, which takes the `ExternalTerminal` decision: `plan` denies, `standard` asks each call.

## Amendment 2026-12-01 (2): plugin credentials, unsigned pins and Node-based servers

1. **A plugin may only use `ru-mcp-*` credentials.** A server's environment or bearer credential in a plugin's
   `mcp.json` is read from Windows Credential Manager when the server starts. Until now a plugin could name any entry,
   including a provider key or another program's login, and receive its value as an environment variable; the consent
   shows only environment variable names. A server whose credential name does not match `^ru-mcp-[a-z0-9][a-z0-9-]{0,47}$`
   is now left out with a reason. (The user's own `~/.ru/mcp.json` is unchanged: it is the user's own file.)
2. **The page stores those secrets, write-only.** `POST /agent/v1/plugins/settings` with `action: "set_credential"` or
   `"clear_credential"` and `name` writes or deletes one entry, only if that plugin's current servers declare it,
   under the account `mcp`, up to 1024 characters. The value is never returned; the plugin list reports only
   whether each declared entry is stored. The model has no route to it.
3. **A pin may have no signer.** `PluginRuntimePin.SignerName` is null when the publisher does not code-sign, and the
   SHA-256 pin alone vouches for the bytes. The consent says so in words ("its publisher does not code-sign, so this is
   the only check"). GitHub MCP Server 2.3.0 is the first such pin (`github/github-mcp-server`, a stable release;
   the executable is `NotSigned`; x64 was run end to end with `stdio --read-only`, arm64 was not).
4. **Node-based servers are not pinned by hash.** The Chrome DevTools plugin runs `npx -y chrome-devtools-mcp@1.14.0`, so
   Node downloads that exact version from npm on first start and npm's own integrity check applies; Ru adds no hash. It is
   a package with no dependencies, started with `--isolated` (fresh profile) and with usage statistics, Chrome UX Report
   lookups and update checks off. It is launched as `cmd.exe /c npx …` because a bare `npx.cmd` started by Ru's launcher
   resolves its own folder from the working directory and fails (seen with a plugin; the MCP documentation's `npx.cmd`
   example probably fails the same way, which has not been tested). Node.js 20.19+ and Google Chrome must be installed.
5. **Defaults.** The GitHub plugin starts with `--read-only` (27 read tools were listed and none that writes); making it
   writable means editing its `mcp.json`, which asks the user to approve again.
