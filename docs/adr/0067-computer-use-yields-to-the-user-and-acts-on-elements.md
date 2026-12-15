---
status: accepted
date: 2026-12-15
---

# Computer use works in the background, yields to the user and acts on inspected elements

## Status

Accepted by the owner on 2026-12-15 and implemented the same day. The owner accepted decisions 1 to
4 as proposed, with the proposed defaults (500 ms quiet, 2 s wait) and Raw Input for
decision 1. The owner also asked to make background mode the default, as DSH does, which
became decision 5. The order of implementation is 1, 2, 3, 4, 5.

The ADR extends [ADR 0031](0031-computer-use-through-the-broker.md) with ideas taken from a
read of DeepSeek Harness (DSH) v0.3.0-rc.2 (`packages/computer-use`). Decision 3 needs
decision 2. The other decisions stand alone.

## Context

- **Foreground input ignores the user.** Foreground mode is still the default. It sends
  synthetic input whether or not the user is typing or moving the mouse at that moment.
  ADR 0031 decision 8 keeps other runs out, but nothing keeps the user's own input from
  interleaving with Ru's. The only defence is the stop hotkey, which works only once the
  user notices. DSH's Windows helper watches desktop input through Raw Input
  (`DesktopActivity.cs`) and tags its own injected events. Before system input it waits for
  a quiet interval, and fails with `USER_ACTIVE` before the first desktop effect.
- **Clicks are not tied to what was inspected.** `inspect` returns each element's role,
  name and centre coordinates. The model then clicks a pixel. If the layout shifts between
  the read and the click, the click lands on whatever is there now, and the result does not
  say so. DSH gives each element an ID and acts on it with `invoke(id)`.
- **Repeated inspects resend everything.** Each `inspect` returns the full list, up to
  `ComputerLimits.MaxInspectElements` elements, even when only a dialog changed. DSH offers
  `showDiff`, which returns only the changes.
- **Foreground pointer input needs a whole-monitor screenshot.** Since the 2026-12-02
  amendment a foreground `screenshot` is the unmasked monitor, and it takes no `app`.
  Ru can already narrow the image: `zoom` crops a region of the latest monitor screenshot,
  and a background `screenshot` captures one window. But foreground pointer actions use only
  a monitor frame. So a model that works in one app in the foreground must first send the
  whole monitor, including the user's other windows, to the provider. DSH captures only the
  window that was selected.

A read of DSH's Windows helper (`Applications.cs`, `ApplicationAuthorization.cs`,
`DesktopWindows.cs`) did not find anything like Ru's protected-app list. Ru keeps that list,
the stop hotkey, one controlling run, and Broker policy for every action.

## Decision (proposed)

### 1. Wait for the user to stop before foreground input

- **Mechanism.** The Broker registers for Raw Input keyboard and mouse events with
  `RIDEV_INPUTSINK`. Registration goes on a message-only window on one dedicated thread,
  like the stop hotkey's. Ru's `SendInput` sets a fixed `dwExtraInfo` tag. A raw event counts
  as user activity when it comes from a device (`hDevice != 0`) or does not carry Ru's tag.
  The reader keeps only the time of the latest such event. Raw Input is not a hook: it does
  not sit in the input path, so it adds no input latency and has no `LowLevelHooksTimeout`.
  `GetLastInputInfo` alone is not enough, because it counts Ru's own `SendInput`.
- **Lifetime.** The registration exists only while a run is the controlling run (ADR 0031
  decision 8). It is made on that run's first gated action and removed when control is
  released, when the run ends or after two idle minutes. It is not a permanent watcher in
  the backend process.
- **Gated actions.** The gate covers everything that uses the user's pointer, keyboard queue
  or foreground: foreground `click`, `move`, `drag`, `scroll`, `type` and `key` (with or
  without `app`), `focus`, and `request_access` with `launch`. Background mode,
  `set_value`, `screenshot`, `zoom`, `inspect`, `list`, `wait` and the clipboard actions are
  not gated.
- **Check point.** The check runs once before each gated action and before each gated
  `batch` step. It needs 500 ms without user activity and waits at most 2 s for that gap. If
  none comes, the action fails with `computer_user_active` before its first event. A `batch`
  stops at that step and reports the steps it completed. Inside one action (a typed string,
  a multi-click, a drag) there is no second check. ADR 0031's per-event target checks still
  stop it with `computer_target_changed` if the user moves focus away.
- **Hint.** It tells the model that the user is using the computer, and names background
  mode, `set_value` and asking the user. It never suggests retrying in a loop.
- **Fails closed.** If registration fails, `GetRawInputData` fails, or the reader does not
  see Ru's own tagged events after a gated action injected some, the gate counts as
  unavailable. Gated actions then fail with `computer_activity_unavailable` instead of running
  unchecked.
- **Scope.** The gate applies in every preset. It is a courtesy, not a security boundary,
  and adds no setting. The stop hotkey and grants remain the boundary.

### 2. Act on inspected elements by ID

- `DesktopElement` gains the UI Automation `RuntimeId`. Each element that `inspect` lists
  (foreground or background) gains a short `id`, such as `e12`.
- The Broker keeps one ID map per inspected window, keyed by the app and the window handle.
  It is separate from the coordinate frames, because a foreground inspect reuses the
  monitor's frame and a background inspect uses the app's window frame. An element keeps its
  ID across inspects of the same window for as long as UI Automation reports the same
  `RuntimeId`. The map is dropped when the window handle changes or the run releases control.
  IDs never cross apps or windows.
- `click`, `scroll` and `set_value` accept `element` in place of `x` and `y`, also inside a
  `batch`. Execution looks up the element again by `RuntimeId` in the same window. It fails
  with `computer_element_stale` and sends nothing when the element is gone, offscreen or
  disabled. In foreground mode it also fails when the element's centre is no longer in the
  window's visible region. In background mode a covered element is allowed, as the
  2026-12-01 amendment allows today.
- Otherwise the action targets the element's *current* centre and proceeds exactly as the
  coordinate form does: the same target resolution, grant, protected-app and elevation
  checks, and in background mode the same UI Automation patterns and window messages. The
  element form needs no screenshot frame. The result reports `element`.
  The policy is the same as for the coordinate form, so this adds no authority.

### 3. Changes-only inspect (needs decision 2)

- `inspect` accepts `changes: true`. It returns the elements added, removed or changed
  (name, enabled state or bounds) since that window's latest inspect, matched by
  `RuntimeId`, with their IDs. Unchanged elements keep their IDs from decision 2, so the model
  can still act on them. The change list is computed by comparing two reads, not by
  subscribing to UI Automation events, so it adds no long-lived subscription.
- The full list is returned instead, marked `full: true`, when there is no earlier read of
  that window, the window handle changed, or the change list would be longer than half the
  full list.

### 4. Window-sized foreground screenshot

- A `screenshot` with `mode=foreground` may name a granted `app`. The image is then the
  bounds of that app's top window, cropped from the monitor capture. It is *not* masked: a
  window that covers the app still shows, as it does today. This does not restore the masking
  dropped on 2026-12-02. A `screenshot` without `app` stays the whole monitor. Under
  decision 5, a `screenshot` that names `app` without `mode` is a background capture.
- The crop becomes a foreground frame for that app. A foreground pointer action that names
  `app` uses that frame. One without `app` uses the monitor frame as today. When the window
  moves or resizes, the frame fails with `computer_display_changed`.

### 5. Background is the default mode

- **Default.** When `mode` is omitted, an action that has a background form runs in
  background mode: `click`, `scroll`, `type`, `key`, `set_value`, and `screenshot` and
  `inspect` that name `app`. These need `app`. An input action without `app` fails with
  `computer_arguments_invalid`. Its message names `app` and says that `mode=foreground` takes
  over the user's pointer and keyboard.
- **Unchanged actions.** A `screenshot` without `app` stays the whole monitor, because it is an
  observation and takes nothing from the user. `zoom`, `list`, `wait`, `request_access` and the
  clipboard actions do not change.
- **Foreground only when asked.** `move`, `drag` and `focus`, `click`, `drag` and `scroll` with
  `modifiers`, and `key` chords that hold a modifier exist only in foreground mode. They run
  only with an explicit `mode=foreground`. Otherwise they fail with
  `computer_foreground_required` and send nothing. Every `batch` step takes its default
  separately, by the same rule.
- **No silent substitution.** A background failure such as `computer_background_unsupported`
  never falls back to foreground input. The model has to choose `mode=foreground` explicitly,
  and then decision 1's gate applies.
- **Description and hints.** The tool description and the failure hints describe background as
  the normal route. They describe foreground mode as taking over the user's pointer and
  keyboard. They still send websites to the `browser` tool, because background mode cannot
  reach a normally started Chromium page.
- **Difference from DSH.** DSH also puts system input behind a setting that is off by
  default, and asks for approval once per session. Ru adds neither, by the owner's choice on
  2026-12-15. An explicit `mode=foreground`, the existing grants and decision 1's gate are
  the conditions.

## Not adopted from DSH

- **A code-mode API** (`cua_run_code` with retained objects). ADR 0031 keeps `computer` out of
  `run_code` and subagents, and `batch` already covers short sequences.
- **Holding keys or buttons across calls.** Releasing modifiers in a `finally` is safer than
  reminders about held input.
- **A consent store separate from tool policy.** Grants stay in Broker policy and in
  remembered project rules.
- **Subagent access.** It stays off.
- **Relative (0–999) coordinates.** These add little over pixels of a known frame.
- **A long behaviour skill.** DSH's rules cost about 3,300 tokens per load. Ru keeps its
  guidance in the tool description and hints. Revisit only with evidence from sessions.

## Consequences

- **Security expectation (accepted by the owner).** With decision 1, the Broker process
  receives every keyboard and mouse event on the desktop while a run controls it, including
  the keys of the user's passwords. Ru reads only the event's source and time and stores one
  timestamp. It never stores or logs keys, positions or text.
- `IDesktopController` gains a last-user-input reading and an element lookup by `RuntimeId`.
  `WindowsDesktopController` owns the Raw Input window and tags its `SendInput`.
  `ComputerUseTests` gain a fake activity clock and fake element trees for the gate, stale IDs
  and change lists.
- Decision 1 can delay a foreground action by up to 2 s while the user is active, and fails
  more often on a busy desktop. That is the intent.
- Decisions 2 to 5 add arguments to the `computer` schema, change the `inspect` output and
  change the meaning of an omitted `mode`. So the tool description,
  `docs/operations/agent-tools.md` and CHANGELOG change with them when they are implemented.
- Decision 5 reverses the "foreground (default)" rule of ADR 0031's 2026-12-01 amendment.
  ADR 0031 gets an amendment that points here when decision 5 ships.
- With decision 5, calls that name no `app`, and calls to apps that refuse background input,
  fail more often. That is the intent: taking the user's pointer becomes an explicit choice.