# Native terminal input acceptance

Run `scripts/test_terminal_input.ps1` on Windows. It builds this probe and uses
an isolated ConPTY with the production `TgTerminalInput`, chat window and paste
route. It never reads or overwrites the clipboard and never sends keys to an
existing window. The script shares the repository's test-matrix mutex.

The eight cases are: a plain-console Unicode control; BMP multilingual paste;
emoji paste; UTF-8 split into single-byte writes; cursor editing after a resize;
a typed emoji before paste; an empty bracketed paste routed to the image-paste
handler; and drag-to-copy of a transcript selection with Ctrl+C. Paste cases
require one bracketed paste and no submitted prompt; the image case requires one
clipboard-paste handler call and no raw paste; the copy case requires the selected
transcript text and no paste or submission. All cases require the expected text
and natural child shutdown within five seconds. Each evidence directory must be
fresh. A failed case stays failed and stops the run; the JSON result and raw
terminal log remain available for investigation.

Paste TUI children also render a structured transcript containing Markdown
emphasis, Unicode, a table and highlighted code before accepting input. The
result records the committed transcript row count so input acceptance cannot pass
on an empty screen.
