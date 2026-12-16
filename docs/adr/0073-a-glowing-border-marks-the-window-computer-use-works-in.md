---
status: accepted
date: 2026-12-16
---

# A glowing border marks the window computer use works in

## Status

Accepted by the owner on 2026-12-16. The owner asked for the glowing border that DeepSeek
Harness (DSH) v0.3.0-rc.2 draws around the window its computer use operates, in Ru's own colours,
and in the same request for a smaller agent cursor.

Measured on Windows 11 on 2026-12-16 with a throwaway WinForms window in another process. Capture
exclusion was turned off for the visual checks and left on for the screenshot check:
- The border first appeared about 0.9 s after the first `Show` of a Host process: about 0.5 s of
  shader compilation and the rest creating the device. The entrance then played from its first
  frame.
- `WindowFromPoint` inside the drawn band returned the target window, not the border.
- The border sat directly above the target in z-order, matched its visible frame (the DWM frame
  bounds, without the invisible resize border) and followed a move and resize.
- It switched from violet to teal without replaying the entrance and was gone after `Hide`.
- Through the real `ComputerUseService`, with capture exclusion on as Ru ships it, a foreground
  `screenshot` with `app` taken while the border was visible was byte-for-byte the same PNG as
  one taken before the border appeared. Cancelling the run's lease token cleared the owner and
  hid the border within 1.5 s.

It extends [ADR 0031](0031-computer-use-through-the-broker.md) (the agent cursor, amendment
2026-12-01) and follows [ADR 0068](0068-computer-use-notices-the-user-in-its-window-and-names-element-actions.md)
in taking a DSH idea that stands on its own.

## Context

- The agent cursor shows where Ru acts, but only for pointer actions and only for 20 idle
  seconds. A `type`, `inspect` or `screenshot` of an app leaves no mark, so the user cannot tell
  at a glance which window Ru is controlling.
- DSH draws a click-through cobalt border on the window it operates
  (`packages/computer-use/cua-animations`, MIT). A separate animator process paints it with a GPU
  shader into DirectComposition swap chains. It enters in two seconds, glows while held, and
  fades over one second.
- Ru's Host already draws the agent cursor in process, on its own message-loop thread, as a
  layered window excluded from capture and hit testing.

## Decision

1. **The Broker draws the border in process, like the agent cursor.** `WindowsAgentBorder` owns
   a click-through, no-activate tool window on its own thread. It is excluded from capture with
   `WDA_EXCLUDEFROMCAPTURE`, and a desktop that refuses that never shows the border: a glow in
   the model's own screenshots would be worse than none. There is no animator process and no
   new execution path. The border only displays and never takes input.
2. **DSH's look, Ru's colours.** The shader's colour function is DSH's `BorderColor.h`, copied
   with its MIT notice, which also covers the window placement, tracking and DirectComposition
   calls ported from DSH's animator. Ru changes only one thing: the three colour stops come in as arguments
   instead of DSH's fixed cobalt. The middle stop is the agent cursor's accent: violet in
   foreground mode and teal in background mode. The darker and lighter stops keep the shape of
   DSH's ramp. Rendering uses Direct3D 11 (Vortice, already a dependency of the desktop app) and
   draws only the four edge bands, each into its own premultiplied composition swap chain.
   DirectComposition is called through its COM vtables as DSH does, so it adds no package.
3. **Every window Ru acts in or looks at lights it.** A target window lights the border, in the
   mode of the action or batch step, once it passes the grant, protected-app and elevation
   checks. Those refusals never light it, and neither does a minimized window, so a window the
   user minimized to stop Ru (ADR 0068) stays unmarked. Checks that come later in the same action,
   such as user activity or a changed frame, can still fail after the border lit, because Ru is
   working in that window.
4. **One border follows Ru.** A dark border plays the entrance. A lit border moves to the next
   window, or changes colour, without replaying it, so a model that alternates between two apps
   does not restart the animation at every step. DSH keeps one border per window instead. Ru
   works in one window at a time, so a single border is simpler and enough.
5. **It follows the window.** WinEvent hooks on the target's process follow moves, resizes,
   minimizes, cloaking, closing and z-order changes. A one-second check catches a missed event.
   The border uses the DWM frame bounds and Windows 11's corner radius, and needs a window at
   least 80 logical pixels on each side. A covered target covers its border too, because the
   border sits directly above it rather than on top of everything.
6. **It goes with control.** The border fades when the run releases the desktop, when the user
   presses the stop hotkey, 60 seconds after the last action that lit it, and now also when the
   controlling run ends. The computer tool passes the run lease's revocation token to the
   service, and the run's end clears control at once instead of after the two-minute idle
   timeout. The agent cursor goes at the same time. With Windows' client-area animations off,
   the border neither enters nor fades.
7. **The agent cursor is smaller.** The arrow is about 70% of its former size, about the size of
   the system pointer at 96 DPI. The name tag's text drops from 11 to 10 points with tighter
   padding, and the click ring shrinks with the arrow.

## Not adopted from DSH

- DSH's virtual pointer: Ru keeps its agent cursor.
- The on-disk shader cache. Ru compiles the shaders once per Host process, starting in the
  background when a run takes the desktop. The cache would save about half a second on the first
  border, but it would load GPU bytecode from a writable folder.
- Stretching the previous frame while a resize settles. Ru redraws the bands on each change,
  which is cheap because only the bands are drawn.

## Consequences

- The user sees which window Ru controls for every action, not only pointer actions.
- The Broker depends on `Vortice.Direct3D11` and `Vortice.D3DCompiler`, and allows unsafe code
  for the vtable calls. The Host process carries a second overlay thread while the border is in
  use. It releases the GPU device when the border goes dark.
- The first border of a Host process can appear up to about a second after the first action, if
  the shaders have not finished compiling.
- A missed window event can leave the border out of place for up to a second.
- The cursor and border now leave when the run ends. Before, the cursor stayed until its own
  20-second idle timer and control stayed until the two-minute owner timeout.
