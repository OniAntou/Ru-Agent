---
status: accepted
date: 2026-12-09
---

# Drawings and suggested replies inside an answer

## Context

An answer could show Markdown, Mermaid and math, but not a picture the model drew
itself, and every choice it offered had to be typed back.

## Decision

- **Two fences, no new tool.** In the assistant's reply text only, a closed `svg`
  fence is drawn and a closed `choices` fence becomes buttons. User messages, tool
  output and file previews keep both as source. The system prompt names the fences.
- **Drawings are pictures.** SVG goes through the sandboxed renderer of ADR 0057:
  made inert, rasterized, never executed, no network. It sits on a white backing so
  dark ink stays readable in the dark theme.
- **A click is the user's message.** The label shown is put in the composer and sent
  by the ordinary path, so a running turn is steered or queued as the user's setting
  says. A draft or attached file blocks the click rather than being sent or replaced.
  It never answers an approval, trust or `ask_user` card and grants no authority.
- **Labels are checked.** One to eight per block, 120 characters each, no duplicates,
  nothing starting with `/ ! @ #`, no control or invisible characters. A block that
  fails stays a code card. Fences nested in a list or quote are not offered.
- **One use.** The suggested replies leave the reply once one is clicked or once any
  user message follows it, including after a reload; they are not kept greyed out. A
  click that could not be sent brings them back.
- **Terminal.** The TUI lists the choices as bullets and shows SVG as source.

## Consequences

Forms, multiple selection, interactive charts and any model-written script or HTML
stay out; they would need a different security decision.
