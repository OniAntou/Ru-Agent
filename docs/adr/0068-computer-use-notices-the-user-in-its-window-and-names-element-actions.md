---
status: accepted
date: 2026-12-15
---

# Computer use notices the user in its window and names element actions

## Status

Accepted by the owner on 2026-12-15 and implemented the same day. The owner asked what else
DSH could teach and left the choice of what to adopt to the agent. This ADR is that choice.

Measured on Windows 11 on 2026-12-15:
- Live input showed the attribution working: an untagged key reached the process of the
  focused window and no other, and Ru's own tagged key was ignored.
- Reading actions cost about 3 ms per element, for example 50 ms for the 15 elements of the
  Claude desktop app. It added about 30 characters per element that offers an action. The
  reader stops at 300 elements, so the worst case is about one second; the 150 listed
  elements add up to about 4,500 characters.
- `perform` ran against real UI Automation on a test window with a Win32 check box and
  trackbar:
  - `toggle` flipped the check box.
  - `set_range` moved the trackbar. The control kept 5 when asked for 7, because the app
    decides the value it takes.
  - `expand` on the check box failed with `computer_operation_unsupported`.
- Attribution records both the window's own process and its top-level root's process.
  Otherwise a UWP app, whose root belongs to ApplicationFrameHost, would never match. UWP
  attribution was not measured live.
- No large native window was measured, because the open apps exposed at most 15 elements.

It extends [ADR 0031](0031-computer-use-through-the-broker.md) and
[ADR 0067](0067-computer-use-yields-to-the-user-and-acts-on-elements.md). As with ADR 0067,
the ideas come from DeepSeek Harness (DSH) v0.3.0-rc.2 (`packages/computer-use`). The
decisions stand alone and are listed in order of value.

## Context

- **Background input does not notice the user in the same window.** Since ADR 0067,
  background mode is the default. ADR 0067's activity gate guards only foreground input,
  where Ru and the user share one pointer and keyboard. In the background they can still
  share a window. If the user types into Notepad while Ru sets a field in it, or the user
  clicks a dialog Ru is about to answer, both actions land and neither side is told. DSH
  attributes the user's raw input to its top-level window (`WindowInputMonitor.cs`) and keeps
  a watch on each window it acts on (`WindowActivity.cs`). A hit becomes a notice to the
  model, and DSH's guidance tells the model to stop and ask.
- **A click picks one UI Automation action for the model.** A background `click` uses the
  first pattern the control supports: invoke, then toggle, select, and expand or collapse
  (`WindowsDesktopController.Background.cs`). So a tree item that can be both selected and
  expanded is always selected. A list item cannot be added to a selection, and a slider
  cannot be set. `inspect` does not say what an element supports, so the model learns only
  from the result's `via`. DSH lists each element's supported actions and runs one by name
  (`performAction`, `PatternActions.cs`).
- **Some of DSH's guidance is cheap and fits Ru.** ADR 0067 kept DSH's long skill out. Three
  of its rules are each one sentence and guard the user's own work. They are listed in
  decision 3.

## Decision (proposed)

### 1. Notice the user in the window Ru acts on

- **Watch lifetime.** The watch starts when a run takes control of the desktop, before its
  first observation. It stops when the run releases the desktop or goes idle, as in ADR 0067
  decision 1. If the watch restarts after going idle, the user's input during the gap is
  unknown, so every app counts as touched by the user until Ru observes it again.
- **What it records.** For each input event, the watch records only its time and the process
  of the top-level window it reached. It never records keys, characters or positions. Ru's
  own tagged input is ignored. Ru's background input is posted messages and UI Automation
  calls, which never reach Raw Input.
- **Attribution**, as in DSH:
  - A key goes to the root of the focused window (`GetGUIThreadInfo`).
  - A button press goes to the root of the window that holds mouse capture, or else of the
    window under the press.
  - A wheel turn follows the system's wheel routing.
  - Pointer movement alone is not attributed, because passing over a window is not working
    in it.
- **The app is the unit.** Input counts for an app when it reaches any top-level window of
  that app's process, so the user answering the app's own dialog counts too. Another app's
  window does not.
- **What observing an app means.** Ru observes an app when it takes a `screenshot` or
  `inspect` of it, in either mode. A monitor `screenshot` observes every app that has a
  visible window on that monitor. Each app's baseline is the time of its latest observation.
  An app not observed since the watch started has the watch's start as its baseline, except
  after an idle restart, as above.
- **The target of an action.**
  - An action that names `app` targets that app.
  - A foreground pointer action without `app` targets the app of the window under the point,
    which Ru already resolves.
  - Foreground `type` or `key` without `app` targets the app of the foreground window.
- **Input fails when the user acted in the target app after its baseline.** Such a `click`,
  `scroll`, `move`, `drag`, `type`, `key`, `set_value` or `perform` (decision 2) fails with
  `computer_user_in_window` before anything is sent. This holds in both modes and in a
  `batch`. The message:
  - names the app and says the user is working in it;
  - tells the model to look again before acting;
  - tells it not to redo what the user changed, closed or undid, and to ask the user before
    changing what they are working on.
- **A new observation moves the baseline**, because the model then works from what the user
  left. The observation's result carries `user_acted: true` when the user acted in the app
  since its previous baseline. If the user keeps working, the next input fails again, so Ru
  never races them in the app.
- **No watch, no input.** If the watch cannot start or stops reporting, every input action
  fails with `computer_activity_unavailable`, as foreground input already does. A guard that
  silently turns off is the failure this decision exists to prevent.

### 2. List and perform element actions

- **`inspect` reports actions.** Each listed element gains `actions` when it supports any of
  these: `invoke`, `toggle`, `select`, `expand`, `collapse`, `scroll_into_view` and
  `set_range`. To save tokens, `select` stands for `add_to_selection` and
  `remove_from_selection` too, and an expandable element lists only the one of `expand` and
  `collapse` that applies. `perform` still accepts the other one. Writable fields keep using
  `set_value`, which already exists. `toggle` adds `toggled`, `expand` and `collapse` add `expanded`, and
  `set_range` adds `min`, `max` and `value`, so the model can see the current state. Pattern
  availability is read only for the elements an inspect may list. The reader stops at twice
  `ComputerLimits.MaxInspectElements`, because duplicates are dropped only when the list is
  built. It must keep `inspect` within its eight-second limit. Measurements are under
  Status. In a `changes: true` inspect, a different `actions` list or state counts as a
  change.
- **A new `perform` action.** It takes `app`, `element` (an id from ADR 0067 decision 2),
  `operation` (one of the names above), and `value` (a number) for `set_range`. It runs
  through UI Automation only, never through pointer or keyboard input, so it works on a
  covered window. Like `set_value`, it always runs in the background, and `mode=foreground`
  fails with `computer_arguments_invalid`. It may appear in a `batch`.
- **Failures and results.**
  - An element that no longer offers the operation fails with
    `computer_operation_unsupported`, and nothing is sent.
  - A `value` outside the element's range fails with `computer_arguments_invalid`.
  - Stale ids fail as in ADR 0067.
  - The result reports `via: ui_automation:<operation>`.
  - When an app raises itself, the result reports `focus_taken` and `focus_restored`, as
    background `click` already does.
- **Policy.** `perform` is an input action that names its app. The app travels as argv, so
  protected apps are refused and `plan` denies it, as for `set_value`.
- **`click` is unchanged**, so existing calls keep their meaning. The tool description points
  to `perform` when the wanted operation is not the first one the element supports.

### 3. Guard the user's own work through hints

DSH's guidance has three rules that guard the user's own work. Ru gives each one where it
applies, not as a standing rule, because the tool description has only 16 characters left
under the catalog's 2,048-character limit:

- **Undo and redo.** The description gains one sentence: do not press undo or redo
  (`ctrl+z`, `ctrl+y`) in the user's apps, because they can revert the user's own edits;
  undo your own change by editing it back. Copy and paste stay allowed, because `ctrl+v`
  after `clipboard_write` is Ru's documented route for long text. Text elsewhere in the
  description is shortened to make room for this sentence and for `perform`.
- **A window the user minimized.** The Broker knows whether it acted in an app during the
  run. When an app it acted in is minimized, `computer_window_minimized` says that the user
  may have minimized it to stop Ru there. Ru does the rest of the task and reports the step
  as not done.
- **The user's changes stay.** The `computer_user_in_window` message (decision 1) carries
  this rule.

These are guidance, not enforcement. The model can still undo its own typing.

## Not adopted from DSH, for now

- **A live preview of the window Ru works on** (DSH's app-cast). It is valuable now that
  background is the default, because the user cannot see a covered window. It is desktop-app
  work with its own design choices, such as where the preview sits, its size and when it
  closes. Windows' DWM thumbnails (`DwmRegisterThumbnail`) could draw it without capturing
  pixels. It needs its own ADR.
- **Event-driven inspect diffs** (DSH subscribes to UI Automation structure, property and text
  events). ADR 0067's re-read-and-compare is correct. Revisit only if `changes: true` is
  measured to be slow.
- **`scroll_into_view` for items outside the view.** The reader skips offscreen elements, so
  the operation helps only items that are partly visible. After the live test on 2026-12-15
  showed it on nearly every element, `inspect` lists it only when a corner of the element is out
  of view.
- **Pointer-free `foregroundChanged`.** Background actions already report `focus_taken` and
  `focus_restored`.

## Consequences

- Background input may now fail with `computer_user_in_window` where it used to act. That is
  the intended trade: when Ru and the user share a window, Ru loses.
- The Raw Input watch runs for every computer-use run that names an app, not only for
  foreground input. It is one message-only window on its own thread, and it stops when the
  run releases the desktop.
- If the watch is unavailable, background input fails too. Background input never needed the
  watch before.
- Every input action needs an observation of its app that is newer than the user's last
  input there. Most flows already look before they act. A flow that types with no
  observation keeps working until the user touches that app.
- The `computer` schema gains `perform`, `operation` and `value`, and the golden lock changes.
- When implemented, update `docs/operations/agent-tools.md`, CHANGELOG, and an amendment line
  in ADR 0031.
