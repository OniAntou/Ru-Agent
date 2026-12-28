---
status: accepted
date: 2026-10-27
---

# Computer use runs through the Broker with per-app session grants

## Context

The owner wants Ru to operate desktop applications: look at the screen, move the
pointer, click and type, the way computer-use agents do. That gives the model the
user's whole interactive session, so the design starts from the existing
invariants:

- **One execution authority.** Screen capture and synthetic input are side
  effects and run only in `BrokerExecutionRuntime` behind `IToolGateway`
  ([ADR 0009](0009-broker-execution-authority.md),
  [ADR 0014](0014-in-process-execution-and-terminal-sandbox.md)).
- **No self-approval.** Approval prompts live in Ru's own windows: the desktop
  app and the terminal that hosts the TUI. Input that reaches them would let the
  model approve its own requests.
- **No silent substitution.** A screenshot is an image. Only a pinned model that
  accepts images may receive one ([ADR 0026](0026-read-returns-workspace-images.md)).
- **Privacy.** A screenshot of the whole desktop sends every visible window, such
  as mail or a password manager, to the provider.
- **Parallel sessions.** Sessions run in parallel
  ([ADR 0020](0020-always-parallel-workspace-sessions.md)), but there is one
  pointer and one keyboard.

## Decision

1. **Pinned per run.** When a new run's provider selection is pinned with image
   input accepted, the selection carries the `_ru_computer_use_v1` marker. The
   marker is removed before any request option reaches a provider. Runs pinned
   without it never see the tool. With a model without image input, the tool is
   not advertised and the run's selection records no marker.

   *Amendment 2026-12-01: always on.* This was an opt-in Host setting,
   `computer_use_enabled`, off by default. The setting, `/computer` and the
   Customize switch are gone and the marker is pinned with every image-input run.
   What the tool may control is unchanged and still decided by the permission
   preset (`plan` denies it, `standard` asks per application, protected apps are
   never targets) and by Ctrl+Alt+Backspace. A value an older build saved is
   dropped on read, and a settings save that still sends it is refused.
2. **One `computer` tool.** `RuAgent.Protocol` gains one definition, `computer`,
   with an `action` of `list`, `request_access`, `focus`, `screenshot`, `click`,
   `move`, `drag`, `scroll`, `type` or `key`. `focus` (amended 2026-10-27) brings a
   granted app's topmost window to the front, so the model is not stuck when
   another window covers the app; it shares the foreground thread's input state
   for that one call instead of sending input to the window it replaces. It belongs to every coding profile but is
   advertised only for a run that carries the marker. Subagents and `run_code`
   programs never receive it.

   *Amendment 2026-12-28:* Coding children may receive and call `computer` directly when
   the run carries the marker and the child's role allowlist includes it; review children
   and `run_code` programs still never receive it. A coding child stays under the parent
   policy ceiling (so `standard` still requires a parent-handled approval), and a
   program-nested call is still denied with `computer_root_run_required`.
3. **Policy.** Every action is classified as a mutation, so `plan` denies all of
   them, including `list` and `screenshot`. `request_access` names applications
   by executable file name and is evaluated as the `ExternalTerminal` subject:
   `standard` asks, `full_access` allows. The approval binds the exact app list.
   Executing an approved `request_access` records a **session app grant** in the
   Broker session. Every other action is allowed by policy and checked against
   the grants when it executes. "Always allow" saves an ordinary project rule for
   the exact app list, so a later `request_access` for those apps does not ask;
   the model still has to request access in each session.
4. **Grant enforcement at execution.** Immediately before each input event the
   Broker resolves the target: the root window under the pointer for clicks,
   moves and scrolls (every interpolated move of a drag), and the foreground window for typing
   and keys. In `standard` the target process must hold a session grant
   (`computer_app_not_granted`). The target is checked again before every click
   of a multi-click and every typed character, and the action stops with
   `computer_target_changed` when another window took its place. The Windows key
   is refused unless Explorer is granted (`computer_key_not_allowed`). A UWP
   window is attributed to its app's own executable, never to
   `ApplicationFrameHost`.
   Amendment 2026-11-01: drag validates each move and button-down separately;
   scroll validates its move and each vertical/horizontal wheel event. The native
   controller checks the resolved root again immediately before injection. Drag
   between separately granted applications remains permitted. Cancellation or
   denial releases a held button without injecting another pointer movement.
5. **Protected applications are never targets.** Ru itself (`RuApp`, `RuBackend`,
   `RuAgent.Cli`, `ru`), terminal hosts (`WindowsTerminal`, `OpenConsole`,
   `conhost`), and credential and elevation UI (`consent`, `CredentialUIBroker`,
   `LogonUI`), and every process that hosts a running Ru CLI (for example an
   editor's integrated terminal) cannot be requested or targeted in any preset,
   including
   `full_access` (`computer_app_protected`). This is a deliberate exception to
   "full_access is literally full": without it, any explicit ask rule could be
   clicked through. Elevated windows are refused (`computer_target_elevated`)
   because Windows drops input to them without reporting an error.
6. **Screenshots show granted windows only.** In `standard` the Broker captures a
   monitor, then blacks out every pixel that is not the visible part of a granted
   top-level window, using the z-order, DWM frame bounds, and skipping cloaked
   and minimized windows. The window list is read before and after the capture,
   and a pixel stays only when both lists allow it. `full_access` returns the
   unmasked monitor. Images are
   PNG, at most 1,280 pixels on the long edge, and travel through the ADR 0026
   `ToolImage` path, so only the newest four reach a request. `list` returns
   monitors and applications; window titles appear only for granted apps.
7. **All monitors, screenshot-relative coordinates.** `screenshot` takes a
   monitor index. Pointer actions name the monitor and use pixel coordinates in
   that monitor's last screenshot. An action without a screenshot of its monitor
   fails (`computer_screenshot_required`), and so does an action after the
   monitor's geometry changed (`computer_display_changed`).
8. **One controller.** One run at a time controls the desktop. Another run's
   action fails with `computer_busy` until the controlling run ends or stays idle
   for two minutes. Every action is a tool-batch barrier. Input receipts report
   possible side effects, so earlier verification becomes stale, as after any
   terminal command. Superseded by ADR 0039: computer-use input no longer affects verification.
   Observation actions (`list`, `screenshot`) are exempt from
   the repeated-tool-call guard.
9. **Emergency stop.** While computer use is enabled, the Broker registers the
   global hotkey **Ctrl+Alt+Backspace** (or **Ctrl+Alt+Pause** on keyboards that have it). Pressing it cancels the action in flight and
   asks the Host to cancel the controlling run. Ctrl+Alt+Backspace is the
   fallback for keyboards without a Pause key (amended 2026-10-27). If Ctrl+Alt+Backspace
   cannot be registered, every action fails with `computer_stop_unavailable`. A locked or
   secure desktop fails with `computer_desktop_unavailable`.

Amendment 2026-11-05 (requested by the owner after reviewing a computer-use session; awaiting
the owner's acceptance):

- The Host now passes the run's pinned image-input decision to `computer` as well as `read`.
  Before this, only `read` received it, so every screenshot failed with
  `image_unsupported_by_model` even for vision models.
- `inspect` (decision 2) lists the UI Automation elements of one granted app's top window. It
  is an observation action like `screenshot`. Privacy follows decision 6: the tree is read one
  level at a time and never below an offscreen element, because a browser's background tabs
  keep documents with the same bounds as the visible one; an element is then listed only when
  its centre lies in that window's own visible region before and after the read, so covered
  parts and other windows do not appear. Decision 1 is unchanged: the tool is still advertised
  only to runs whose model accepts images.
  Protected apps are refused by policy and at execution. A read that does not finish in eight
  seconds fails with `computer_inspect_timeout`; the blocked COM call may keep its background
  thread until the target answers.
- Coordinates (decision 7) are pixels of a monitor's latest screenshot **or inspect** frame. An
  `inspect` reuses the latest screenshot's frame for that monitor and otherwise establishes one
  of the same size a screenshot would have, so pointer input works after `inspect` alone.
- `type` and `key` accept an optional granted `app`, which is brought to the front in the same
  action and must still hold the focus before input (`computer_focus_refused`). The app travels
  as argv, so protected apps are denied by policy as with `focus`.
- `wait` pauses up to ten seconds, is cancelled by the stop hotkey, and reports the focused app,
  with its title only where access is granted.
- Boundary note: a terminal or `run_code` script runs as the user and can drive UI Automation or
  synthetic input itself, bypassing grants, masking, the protected-app list and the stop hotkey.
  The reviewed session did exactly that when screenshots failed. The tool description now tells
  the model to operate the desktop only through `computer`; this is guidance, not confinement,
  and terminal launch policy is unchanged.

Amendment 2026-11-25 (owner asked to upgrade computer use and chose the launch and clipboard
options):

- `zoom` returns one region of a monitor's latest screenshot (`x`, `y`, `w`, `h` in its pixels)
  at up to full physical resolution, masked exactly like a screenshot (decision 6). It keeps
  the screenshot's frame, so pointer coordinates do not shift (decision 7).
- `batch` runs 1 to 10 `focus`, `click`, `move`, `drag`, `scroll`, `type`, `key`, `wait` or
  `clipboard_write` steps inside one action: one controlling run, the stop hotkey cancels it,
  and every step resolves and checks its target as a single call does (decision 4). Every app a
  step names travels as argv, so a protected app denies the whole batch. `request_access`,
  `clipboard_read` and the image actions are not batchable.
- `click`, `drag` and `scroll` accept `modifiers` (ctrl, shift, alt). They are pressed for that
  one action and released in a `finally`, so no key stays held across calls, a stop, a denial
  or a target change. The Windows key is not a modifier.
- `request_access` with `launch: true` also starts each requested app that is not running, by
  executable name with no arguments. The Broker finds the executable through App Paths, the
  Windows directories, absolute PATH entries and app execution aliases, never the current
  directory, and checks the resolved file name too. Shells, interpreters and script or
  installer hosts are never started, in any preset (`computer_launch_refused`), because typed
  input would then run commands outside terminal policy. A launching request is its own
  approval identity (`computer:request_access:launch`), so an approval or remembered grant
  without launch never starts a program. The action waits up to ten seconds for each window.
- `clipboard_write` sets clipboard text. `clipboard_read` returns up to 10,000 characters and
  takes the `ExternalTerminal` decision on every call (`standard` asks with
  `computer_clipboard_read_requires_approval`, `full_access` allows); it is never remembered,
  because the clipboard may hold anything the user copied, such as a password. An allow rule
  covers it only when it names `computer:clipboard_read`; a broad allow rule never does.

Amendment 2026-12-01 (owner asked for an agent with its own cursor and keyboard that works
behind other windows without taking the user's; owner chose UI Automation and window messages,
an explicit mode, and a Broker-drawn cursor):

- **Limit.** One Windows desktop has one pointer and one input queue, and synthetic input goes
  to the foreground window or the window under the pointer. A pointer and keyboard of Ru's own
  for every app needs a separate session (a child session, loopback RDP, Windows Sandbox or a
  VM), which Windows 11 Home, the owner's edition, does not offer. Ru instead reaches one window
  at a time, for the apps that support it.
- **Background mode.** `mode` is `foreground` (default, decisions 4 to 7 unchanged) or
  `background`. Background mode applies to `screenshot`, `inspect`, `click`, `scroll`, `type`,
  `key` and the new `set_value`, which always runs in the background. It requires `app`, which
  travels as argv, so protected apps are denied by policy; execution resolves the granted app's
  top window and applies the grant, protected-app and elevation checks of decision 4 before every
  action. A minimized window is refused (`computer_window_minimized`).
- **Capture.** A background screenshot is `PrintWindow` with full content of that window only,
  covered or not. Decision 6 is met by construction: no other window draws into it. A background
  `inspect` lists every element of that window that is not offscreen, covered parts included.
- **Coordinates.** Decision 7 gains a window frame per app: pixels of the window's latest
  background screenshot or inspect. The window's handle, process and bounds must still match it,
  otherwise `computer_display_changed`.
- **Input without the pointer.** This narrows the 2026-11-05 note that input goes "only through
  pixels and synthetic events". A left single click asks UI Automation for the innermost control
  under the point that supports invoke, toggle, selection or expand/collapse; `scroll` uses the
  scroll pattern; `set_value` the value pattern. Otherwise, and for other buttons and counts,
  input is posted as window messages to the child window under the point; `type` and `key` post
  to the field at `x`, `y` or the window's own focused control. Only the target window's own UI
  Automation subtree and child windows are reached, and every posted message re-checks that its
  control still belongs to the target window. Posted keys cannot hold modifiers, so chords,
  `modifiers`, `move`, `drag` and `zoom` need foreground mode. The result names the mechanism in
  `via`.
- **No silent substitution.** An app that accepts neither fails with
  `computer_background_unsupported` and nothing is sent; background mode never falls back to
  foreground input. The model chooses foreground mode explicitly.
- **Focus.** Some apps raise themselves when UI Automation acts on them. Ru then returns the
  foreground to the window that held it and reports `focus_taken` and `focus_restored`.
- **Agent cursor.** The Broker draws Ru's own cursor where computer use acts: a click-through,
  no-activate, topmost layered window on its own thread, excluded from capture and hit testing,
  so it cannot take input, change decision 4's target resolution or appear in decision 6's
  screenshots. It hides on release, stop and after 20 idle seconds.
- Decisions 1, 3, 5, 8 and 9 are unchanged: one controlling run, the stop hotkey, and the same
  policy for both modes.
- **A batch may end with a screenshot.** In the owner's first live session the model spent 95%
  of 11 minutes in model steps, and every scroll took two of them: one to act, one to look. The
  last `batch` step may now be a `screenshot` (foreground or background, with the usual masking,
  grants and image-input check); its image becomes the batch's one image. A screenshot elsewhere
  in a batch is refused by policy and at execution, and a text-only model is refused before any
  step runs. Its app travels as argv like every other step's, so a protected app denies the
  whole batch. This narrows the 2026-11-25 rule that image actions are not batchable; `zoom`
  stays a call of its own.
- **Hints steer away from the user's pointer.** The owner's first live session (Shopee, 26 model
  steps) showed the model following each failure hint: `computer_window_not_visible` said "call
  focus", which pulled Chrome over the user's window, and the Chromium refusal said "use foreground
  mode", which took the pointer for five minutes. Hints now name the pointer-free route first
  (`mode=background`, `set_value`, the `browser` tool) and describe foreground mode as taking over
  the user's pointer and keyboard. The tool description sends websites to the `browser` tool.
- Measured on the owner's Windows 11 machine, with each target fully covered by another
  process's window: capture worked for Notepad, Paint, Calculator and Edge; UI Automation set
  text in Notepad (spike) and a WinForms box and invoked buttons in Calculator and WinForms,
  toggled a check box and scrolled a list; posted characters reached Notepad (spike) and posted
  characters and keys a WinForms box. Calculator's UWP input window ignored posted clicks and
  Edge's window ignored posted characters and keys; both window classes are refused by name.
  Correction (same day, after the owner's first live session): UI Automation reached an Edge
  page's button and field only with `--force-renderer-accessibility`. A normally started Chromium
  browser exposes its toolbar, not the page, so background mode does not operate websites; the
  `browser` tool does, and the tool description and the refusal hints now say so. `via: window_message` means posted, not confirmed, for apps not on that
  list. The user's pointer never moved and the covering window stayed in front. Firefox,
  DPI-unaware apps on scaled monitors and popup windows (dialogs, menus), which a window capture
  does not include, were not measured.

Amendment 2026-12-02 (owner asked to remove part of the security layers and chose which):

- **Screenshots are no longer masked.** Decision 6's blacking-out in `standard` is gone: a
  screenshot and a `zoom` show the whole monitor in every preset, as `full_access` already did,
  so a model may see windows of apps without a grant (mail, a password manager). Grants still
  decide which windows input reaches (decision 4), `inspect` still lists only the named app's
  visible elements, and window titles in `list` still appear only for apps with access.
- **A clipboard read can be remembered.** `clipboard_read` still takes the `ExternalTerminal`
  decision, but "Always allow" now saves a project rule that names `computer:clipboard_read` and
  nothing else; a broad allow rule still never covers it.
- **Kept, against the owner's first choice.** The owner also asked to drop the protected-app list
  (decision 5). It stays: Ru's approval buttons live in its own windows and in the terminal that
  hosts the TUI, so input reaching them would let model output approve its own requests, which
  AGENTS.md forbids ("model output never grants execution authority"). The stop hotkey stays too.

Amendment 2026-12-15 (owner accepted [ADR 0067](0067-computer-use-yields-to-the-user-and-acts-on-elements.md)):
background mode is now the default when `mode` is omitted, which replaces the 2026-12-01 default
of foreground. Foreground input is explicit (`mode: "foreground"`), waits for the user to stop
typing or moving the mouse, and fails with `computer_user_active` rather than racing them;
`move`, `drag`, `focus`, modifiers and key combinations without a mode fail with
`computer_foreground_required`. Ru never falls back from one mode to the other. ADR 0067 also
adds element ids, changes-only inspect and a foreground screenshot of one app's window.

Amendment 2026-12-15, later (owner accepted [ADR 0068](0068-computer-use-notices-the-user-in-its-window-and-names-element-actions.md)):
- The activity watch now runs while a run controls the desktop.
- Input to an app fails with `computer_user_in_window` when the user typed or clicked in that
  app since Ru last observed it.
- Background input also fails with `computer_activity_unavailable` when the watch cannot
  report.
- `inspect` lists each element's UI Automation actions, and a new `perform` action runs one of
  them by name.

## Alternatives and consequences

- Asking on every click is safe but unusable for multi-step tasks; the owner
  chose per-app grants.
- An unmasked screenshot in `standard` would make the grant meaningless for
  privacy, so masking costs some context: the model sees black where it has no
  grant and must request access to see more.
- UI Automation trees would give exact element names, but they are a second,
  much larger surface. Pixels and synthetic input match the providers'
  computer-use training and keep one bounded adapter. (Amended 2026-11-05: a read-only,
  visibility-filtered `inspect` was added because models reached UI Automation through
  terminal scripts anyway; input still goes only through pixels and synthetic events.)

Synthetic input runs with the user's rights. A granted application can do
anything that application can do, and Ru does not confine it. The grant, the
protected-app list and the stop hotkey are the boundary. The owner accepted this
decision on 2026-10-27.
