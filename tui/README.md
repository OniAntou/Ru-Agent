# Ru TUI (OpenTUI, experimental)

A from-scratch terminal UI for Ru built on [OpenTUI](https://github.com/anomalyco/opentui)
(React renderer, Bun). It replaces nothing yet: the Terminal.Gui CLI stays the shipped TUI.

The UI speaks only the stdio JSON-RPC bridge (`RuAgent.Cli agent rpc`, protocol 1).
The bridge owns Host attach, authentication and the Broker boundary, so this app adds
no execution path of its own.

## Run

```powershell
bun install
bun run start      # TUI with the tui folder as workspace
bun run smoke      # headless bridge check, no model call
bun run typecheck
bun test           # UI behavior against a fake bridge
bun run preview    # scripted screens as colored HTML on http://localhost:4790
```

To work on another project, pass its folder: `bun <path>\tui\src\index.tsx D:\proj`
(default: the current folder). `-c`/`--continue` resumes that folder's newest session,
`-s`/`--session <id>` a given one, `--plan` starts in plan mode, `--help` lists them.

The CLI is found via `RU_CLI`, else the Release publish output of this checkout or
of the main checkout when run from a linked worktree (`build.bat` produces it).

## Design

The palette is black (`src/theme.ts`): a neutral black base with blue and violet accents.
The transcript shows the Host's own safe activity stream (`agent.activity`): a thinking
row with its duration, one row per tool call with its target, result and time, a
terminal call's live output tail, and a summary row when the turn ends. The header
carries the workspace, model, context use (`agent.usage_estimate`) and the preset;
approvals and workspace trust open as cards above the composer.

The interface is English. Every visible string lives in `src/strings.ts`, so a
language setting can swap that table later.

## Keys

`enter` send (steers a working run) · `ctrl+j` new line (also `alt+enter`, and
`shift+enter` where the terminal reports shift; ConPTY does not) · `↑↓` earlier prompts
in a one-line draft · `tab` plan/standard ·
`ctrl+n` new session · `esc` cancel run · `pgup/pgdn` scroll, `ctrl+home/end` top or
bottom · `ctrl+c` clears the draft, and twice on an empty one quits.

Approval and trust cards: `←→` choose, `enter` confirms, or `1/2/3` and `y/n` directly.
They start on deny / don't trust, so a stray `enter` grants nothing.

The header (workspace, model, context, preset) appears once the session has a message;
the welcome screen shows the preset beside its key hints.

## Commands

Type `/` to list them; `↑↓` moves, `tab` completes, `enter` opens, `esc` clears.

- `/model` picks the provider and model, grouped as the CLI's `/model` groups them.
- `/provider` sets up a provider, grouped as Signed in (a saved key or sign-in), OAuth
  (browser sign-in) and Providers. A key provider asks for its key in a masked prompt
  (typed or pasted; it is sent to Ru's Host on this computer, saved in Windows
  Credential Manager and never shown again). The ChatGPT plan and OpenRouter sign in
  through the browser. `ctrl+d` twice removes a saved key. Then `/model` opens on its
  models.
- `/reasoning` picks the selected model's reasoning effort.
- `/sessions` resumes an earlier session: its last messages show and the next prompt
  continues it, in the folder it last used.
  `ctrl+d` twice deletes a session; deleting the open one goes back to the start screen.
- `/new` goes back to the start screen, like `ctrl+n`; the next prompt starts a new
  session.

Each opens a filterable panel above the composer. Changes go through the bridge's
`model.select`, `provider.*` and `reasoning.set` and apply to the next run.

## Known gaps

- No `full_access` (needs its own confirmation flow), attachments or prompt history yet.
