# Gui implementation

Chat Escape first dismisses an open model, reasoning or context flyout through
its `FlyoutBase` owner and consumes that key. Other open flyout/menu presenters
defer run handling to the popup. With no popup, the shared keyboard policy keeps
approval/question precedence and stops an active run from the composer or chat
surface. The three flyouts also register Escape on their content root while
open, including already-handled routed keys, because popup focus has a separate
route from the chat surface. Per-owner subscriptions detach on close and survive
a stale close callback after reopening. Dismissing the context flyout cancels
the pending hover timer and suppresses reopening until the pointer leaves the
meter. The Host may await another model response after a terminal tool exits.
Live file/task panels show work so far. Terminal run state owns normal
transcript settlement.

When adopting an active run after history replay, `ActiveRunTranscriptProjection`
reattaches the assistant row with the same `SourceRunId` to the live activity
collection. Completed earlier turns remain settled. The reply accumulator starts
with that row's durable text, so subsequent deltas append without discarding the
replayed prefix; a retry reset truncates only text from its live model step.
Replayed rows include the Started Thinking row and pending tools of a run still
in progress, and their item identities remain the live ones. The adopted segmented
bubble receives an empty live tail after its replayed prose or activity so text
streamed after return replaces only that tail. Normal terminal completion and
cancellation settle that same row. A stale or already-terminal adoption cannot
rearm it, and a repeat adoption preserves pending deltas. A run that ended between
the replay read and the adoption check is rebuilt from fresh history and replay
instead of keeping its Started projection. If the view only has the replay seed
when the run settles,
history reload uses the persisted assistant reply for that same run once it
is available.

Activity recovery does not rely on a transient frame surviving detachment. The
first `agent.reasoning_preview` for a running row whose Started frame was missed
(an older Host or a feed race) creates that Thinking row only for the active
session's actually Running run, and never from a reset frame or for a parked or
terminal run. A lightweight preview frame is stamped with its run and session
when received; switching sessions clears queued previews. A later live activity
row settles any still-running Thinking row as a plain completion, without
inventing a duration or detail and without closing it to a real Completed frame
(which can follow a Retry row). The durable `model.step_completed` event settles
the matching running Thinking row when its transient completion frame was lost
and no newer row follows; an already-completed replayed row keeps its duration,
reasoning and detail. Running tool rows are never settled by this rule because
parallel tools may run together. Adopting a still-running terminal row restores
the output target of the reopened live stream instead of leaving it on the
previous session's row.

Workspace selection uses the desktop Windows App SDK folder picker, associated
with the owning window's `WindowId`. `WorkspaceFolderPicker` permits one dialog
at a time and treats native Cancel/close as no selection. Unexpected failures
reach the existing inline error and bounded exception-category/HRESULT trace.
The selected path is pinned through the existing sidebar store; selecting a
folder does not grant workspace trust or execution permission.

A new chat has no implicit project. The app never falls back to its install
directory or that directory's parent: the run request carries an empty
`workspace_path`, the Host allocates a scratch workspace for the session, and
the client adopts the returned canonical path for execution. Chats without a
chosen project stay in **Recents**, including after the Host returns scratch
metadata. Scratch storage never creates a workspace header in the sidebar.
An explicit manual move to a project group controls presentation without
rewriting the execution workspace. Only Host-confirmed scratch ownership permits silent
trust approval; the explicit trust endpoint still records the decision. Path
shape alone does not authorize it. Refresh merges `workspace_kind` into existing
rows and includes it in their change fingerprint.
The Recents `+` creates a session with no chosen project; the Host allocates its
private scratch directory when a run starts. The first durable history refresh
keeps the chat in Recents. CLI-origin chats retain the separate CLI section.
The workspace menu has one **Delete workspace…** action. After confirmation it
deletes the group's chats through the single-session endpoint, then removes the
workspace pin and clears its new-chat selection. The project folder and its files
stay on disk. Empty pinned workspaces use the same action with zero chat deletes.
Before confirmation it enumerates the unfiltered session listing (at most 100
pages and 10,000 sessions), with a frozen grouping snapshot; missing pages,
duplicate sessions, repeated cursors or exceeded bounds abort planning. Bulk
planning preserves local workspace hints for open drafts whose Host summaries
do not yet have workspace paths, without overriding known durable paths. Bulk
deletion retains the UI context and returns an explicit navigation outcome when
the active chat is deleted: the new-chat screen, unless a later user navigation
takes precedence. A complete
listing is checked again before unpinning: a failed delete, a new chat outside the
confirmed plan, an unavailable listing or a failed preference write retains the
workspace for retry. Named partial artifact cleanup stays visible in the result.

App and composer messages are transcript notices (`ChatNotices`, role `notice`),
not a status line above the composer. A composer message (a rejected attachment, a
full queue, a slash-command hint) is a muted row at the end of the conversation; like
the old line it is transient: a new one rewrites the previous one while that is still
the last row, and clearing it removes it from there. In an empty chat it is one line
under the greeting instead, so the welcome and the workspace chip stay. A send that
fails in the app writes its reason into the red reply in place of the generic line;
a terminal run failure with no such reply adds one danger-coloured notice per run, so
settled thinking rows alone never hide a failed run. Notices are local to the window:
history does not hold them, a reload takes them out before merging rows by position
and puts them back after the row they followed (by instance, history index, then row
count), a rewind drops those whose row is gone, and neither the context meter nor the
empty-chat layout counts them.
Write activity retains its `Write` label even when its required operation field
is missing; rejected creation attempts must not appear as `Editing`.

Current reference. [System ownership](../architecture.md) · [Domain glossary](../../CONTEXT.md) · [Tool policy](../operations/agent-tools.md).

## Startup screen

The startup screen is the app icon above "Ru Agent" in Inter on the plain canvas, with the
software version in the bottom-left corner. The icon is five rectangles on a 4 × 6 grid
(`WelcomeOverlay.Mark.cs`), filled with the brand green and grey after an error. While loading,
a Composition inset clip draws each block along its stroke, holds the mark, retracts each block
the same way and repeats every 3.2 s. There is no fade, movement, glow or backdrop. The complete
mark is the resting state, used on errors and for reduced motion.

`WelcomeOverlay` owns layout/status, its Mark partial the loop and its Motion partial the watch
timer and the 180 ms fade out. Real startup readiness does not wait for a cycle; there is no
minimum display time, invented percentage or completion delay. The status line is laid out and
exposed to automation from the start but only drawn after two seconds or on an error. The content
StackPanel explicitly centers on both axes inside a scrollable host, and short windows use a
smaller mark. The overlay is pinned to the actual `XamlRoot.Size`, aligned top-left, and follows
viewport changes rather than inheriting a possibly wider shell layout. Its Layout partial
releases the XamlRoot subscription on unload/close.

`StartupScreenPresentation` maps the shell's startup phase to reader-facing copy.
`App` starts the Host before building the window and the shell awaits that one
prestarted attempt. Host readiness waits for `MainWindow` to compose the chat surface
and for the first sidebar page to be applied (or its read to fail) before dismissal,
so the shell never appears with an empty session list; catalog and health refreshes
do not hold the usable surface behind the screen. Slow startup shows a factual hint
after eight seconds. Missing-root, Host failure and unexpected startup exceptions
stop motion and remain visible with an Open app action; Enter/Space also dismiss
those settled error states.

The chat surface waits only for the chat and settings composition: `LogView`,
`DiagnosticsView` and `CustomizeView` are cold surfaces built on first navigation, and
hidden views do not start their refresh timers or first reads before activation. The
sidebar's first page starts as soon as the Host session exists, so its loopback read
overlaps constructing the chat and settings views. The Settings API is attached only
when Settings first opens: its provider catalog, credential scan and local-model probe
are several seconds of startup work the chat surface and sidebar do not wait behind.

The loading watch checks the shared OS animation gate every 250 ms, stopping or resuming the
loop on live changes. Dismissal, errors, unloading and window close stop the loop; repeated
dismissal shares the in-flight completion. Ready/error status is applied immediately and
announced politely rather than delayed by a fade.
## Model picker loading

`ChatModelPickerViewModel` refreshes the selected provider in parallel with the
Models.dev directory. Opening the picker projects available catalog data immediately;
the selected provider's catalog supplies its group until the grouped controller has
a result. An empty result or reported failure from that group is preserved. With no rows yet, an
in-flight refresh shows **Loading models…**. Provider publications share a fixed
150 ms window that applies the newest snapshot without extending the deadline;
continuous updates therefore cannot delay the first results until the full refresh
finishes. The existing projection still determines supported protocols and rows.

Settings reads carry a read generation and selection version. A newer read,
manual save (both start and successful completion), rebind, or authoritative
settings selection prevents an older response from adopting stale settings.
Grouped catalog publications carry `SelectionVersion`: Settings-origin changes
advance it; local picker synchronization and availability updates do not. This
preserves Settings adoption without letting delayed catalog callbacks own the
choice, including when the selection callback is still queued on the dispatcher.

Submission snapshots the displayed backend/model before asynchronous session,
preset or confirmation work and sends `CreateRunProviderSelection` through the
selected-run contract. Queued turns retain the snapshot captured at enqueue.
Reconciliation and session recovery retain that snapshot. A missing
choice refuses submission while preserving the draft. Another client's default
settings therefore cannot silently choose the provider/model for that turn.
The in-flight submission owns a cancellation token from preparation through run
creation. Stop and session navigation cancel it; a newly created session is
adopted only while the captured open generation remains current, and the final
create checks that the submission still owns the visible session. A stale-session
recovery may replace that snapshot only while the original session still owns the
recovery; Stop also waits for the create to settle before reconciling an ambiguous
create outcome. Stopping a create that has no run id yet cancels only its transport
token without advancing the run ownership generation, and that create's own
settlement always releases the busy latch: a failed or cancelled create leaves the
next send available. A recovered session rebinds the accepted draft to the recovered
id, so the retry clears the sent text and attachments once acceptance lands.

## Context window popup

The compact composer popup shows used/context capacity, a thin segmented bar and
three rows: System prompt, Tool definitions and Messages. `ChatView.Context.cs`
keeps native painting; `ContextPanelPresenter` formats numeric estimates.
Categories come from the prepared request, never from subtracting provider usage.
They are approximate (`~`); the current draft is included in Messages. Images use
a fixed 4,800-token allowance per image rather than provider image tokenization.
Category proportions describe that estimate; the overall fill follows reported
prompt usage when available, so category sums need not equal the provider total.

The existing transient usage-estimate frame supplies categories during a run;
optional metadata on durable model usage restores them when a chat is reopened.
Restoration reads the originating run's pinned identity and context capacity.
A model whose catalog publishes no window is pinned with the assumed 1,048,576-token
window (`assumed`), so the popup names that capacity instead of refusing to show
a fill. Missing legacy metadata shows `—` for System prompt and Tool definitions, with
only a visible-message estimate available. Unknown capacity on an older run is stated explicitly.
When the last request failed before reporting provider usage, the same numbers are
labelled as an estimate for the next request and the note says the last request
failed; the popup never calls those tokens "used".
Run/session ownership, sequence guards and compaction invalidate stale categories.
Provider billing and cache counters remain independent of these display estimates.

`RetainedContextMeterPresenter` uses the shared `RequestContextReading` to correlate
durable `model.step_started`/`model.usage_recorded` events with transient estimates
through optional `model_step_id`. Reported usage takes precedence over a delayed
estimate for the same step; compaction retires old steps, and a new durable step
accepts the transient cursor restarting after reconnect. Raw provider input is
normalized using the exact pinned protocol and `input_tokens_include_cache`, so
inclusive cache buckets are not added twice. Older envelopes without the optional
step identity remain readable and retain durable-sequence guards. A new run in the
same conversation keeps the previous reading as its floor until the new request's
estimate or usage arrives; only switching conversations clears it.
The meter button's accessible help includes the total and all three values, so
the reading remains available even when the flyout opens as a transient hover.

## Model picker and reasoning panel

The composer's model picker lists models under their provider heading; a footer names the keys. Opening the picker centres the model in use by offset, without animation; a catalog update or a
search rebuild keeps the reader's scroll offset (a new search starts at the top), so the list never
jumps while it is open. The first open after launch can only do this once the catalog has arrived, so
that open starts at the top. The marked row is painted instantly (a fade there read as lag); the search well's focus
border fades (`UiMotion.FadeBrush`); a changed list fades in, and both panels enter with `UiMotion.Enter`.
The reasoning panel is one segmented choice. The segments are equal, each as wide as the widest
label measured in SemiBold and the user's UI font, and the panel widens past its 300 px minimum
to fit them. A pill (`UiMotion.SlideX`) marks the segment under
the pointer or the keys (Left/Right or Up/Down), and the sentence below it, from
`ReasoningEffortDescriptions`, fades when it changes. Click or Enter commits and closes; leaving
changes nothing. The sentences say what a level asks of the model, not how a provider behaves,
and an unknown level is named as "Provider setting". A model that offers only its default shows
one dimmed segment and says it has no adjustable reasoning effort. Everything applies instantly
when Windows animations are off.

## Workspace trust card

The first run in a folder the user chose waits for explicit workspace trust. The prompt is a
card above the composer (`WorkspaceTrustPanelControl`), in the prompt slot shared with the
approval and question cards, not a modal dialog. It shows the policy copy, the folder in a mono inset and,
for a drive root or the user profile, a scope warning. Focus lands on Cancel, Escape cancels, and
nothing approves by default; Approve and Cancel are the only paths to `TrustAsync`, and the decision
stays the Host's. Because the card does not block the window it can go away unanswered: a session
change, a run that no longer needs trust, a new guard owner or window close completes the pending wait
with no decision (`DismissWorkspaceTrustCard`), the run stays parked, and the prompt returns when the
session is shown again. A declined send still returns to the composer. Chat Escape does not stop
the run while the card is showing, and the native preview hides under it like under approvals.
A Host-confirmed scratch workspace is still approved silently and never shows the card.

## Prompt slot above the composer

The approval, question and trust cards share one slot in the input column, in its
free first row: above the composer, not over it. A card used
to float over the composer from the root grid; when the prompt fills became
translucent over a background, the composer's text box, placeholder and Send/Stop
button showed through the card and the card's scope hint mixed with the composer
footer. The slot is inside `InputContainer`, so it inherits the composer's
conversation width and the side panel's reserved margin, and the composer stays
whole underneath. The cards are mutually exclusive because a run waits on one
prompt at a time. Showing a card grows the input block and shrinks the transcript
row instead of moving the composer. The approval card is bounded so a long prompt
cannot take the window: the summary caps at three lines, the command block scrolls
past 96 px and the scope hint at two lines.

## User message actions

Hovering a user message (or tabbing to its buttons) fades in a row under the bubble with the
sent time, Copy and Rewind (the same rewind as the context menu's "Rewind to here"; hidden for
an observed run's message). The row is always laid out, so hover moves nothing. Session history stores
no per-message time: a restored message takes the start of the run it began
(`SessionRunReplay.StartedAt`), and a steer or a message without a known run shows only Copy.

## Session usage panel

Opened from a session row's menu, the panel summarizes what recent session usage cost: price,
token total and cache hit rate side by side, and one four-segment bar (input, output, cache read,
cache write) with an aligned list of figures and shares. It shows no run count and no per-run
table. The subtitle shows only elapsed time, adding `Recent usage` when the bounded read covers
just the newest runs or `Partial usage reported` when some covered runs reported no usage; a
failed or empty read states that below the figures instead of showing zeroes. The hit rate is
share of input, unlike the list's shares of all tokens; it shows a dash when unmeasured and
says when only some reporting runs were measured. The total counts every
model step, and each step re-sends the context, so it is many windows, not one. For the
session open in the chat the panel therefore shows "Context now" (the composer meter's
reading, `ChatView.ContextReadingFor`) beside it; any other session shows no current window.
The label says "tokens", not "billed": cache reads are the cheap part and dominated the figure.

A settled reply with text shows how long the turn took, its speed and a Copy button in a faded 24 px line under it
(`AssistantMessageSpeed`), revealed by the pointer or keyboard focus like the user bubble's actions and laid out even
when hidden, so hovering never moves the chat. The speed is omitted for a reply the backend did not time; the row is
absent while streaming and for an error.

## Activity rows

Terminal row details use `TerminalActivityCard`: the existing row disclosure opens
separate monospace command-preview and output areas, with a status dot, reported
exit code and Copy action. Horizontal scrolling and selectable text preserve
multiline scripts and aligned output. The card opens before any output arrives;
missing captured output is labelled explicitly, and clipped output has a notice.
`AgentActivityItem.Terminal` keeps the Host's existing display-safe preview when
a completion frame omits detail. Resetting a retried attempt clears only captured
output and preserves the disclosure state. History keeps no streamed output, so
before a reload's rows are kept or replace the ones on screen, `TranscriptReconciler`
copies each shown terminal row's output and open card onto its rebuilt twin by
activity id; a reopened session still shows "No streamed output captured". Copy
carries that card's preview and captured output through the existing handler. This introduces no raw-argument
fetch, execution path, context-meter change or new activity-grouping policy.
This card is the only place streamed command output appears: there is no
separate docked terminal panel above the composer.

Each row of the detailed timeline is one line built from three parts. The verb stays
the named label (`AgentActivityText`, `ThinkingLabel` or `EditPreviewLabel`) that the
running sweep and settled tone find by name; `ActivityRowGlyph` puts the kind's glyph
before it (danger or warning when the row failed or waits), and `ActivityRowTail`
puts the subject, a mono tail and an `exit N` badge after it. The words come from
`AgentActivityItem.RowVerb`, `RowSubject` and `RowMeta`; `DisplayText` remains the
whole sentence for tooltips, automation names and the compact summary. Only the
subject trims, to whatever width the other parts leave of the header's remaining width
(the tail's own auto-sized width would let a long command push the numbers off the row). Rows use
`TranscriptTypography.ActivityFontSize`, which equals the message size; muted ink, not
size, sets them apart. `ChatMessageItem.UpdateActivityGaps` gives each displayed prose
slice 12px on the side where an activity row sits.

A presented file row also carries a focusable `Open` action in a trailing auto column,
named "Open <file> in preview". Clicking it and tapping the row header both open the
read-only preview once (the header shortcut ignores inner buttons), so the deliverable
action is reachable by keyboard and assistive technology.

Consecutive completed `read` rows or `list` rows fold into their first row, which
reads `Read 3 files` or `Listed 2 folders` instead of repeating one row per target.
`AgentActivityGrouper.Reconcile` hides the following rows (they keep their data and
wording for history and rebuilds), counts distinct target names in the run (a row
without a name counts once, so reading one file twice reads `Read 1 file`) and folds
their durations into the first row. Reads and lists group separately; a run of one
distinct target falls through to the existing identical-row collapse. Running,
waiting and failed rows, rows carrying a tool image, `help` docs and `glob`
searches stay visible and break the run. The first row stays the group header when
more rows join and carries every original row as `FeedGroupDetails` (each with its
source row, ungrouped verb, subject and metadata, e.g. `Read a.cs · L1–20`). The
summary header itself carries no range; only an individual read row and its opened
detail line show `Lx–y` from the returned `read_file` page, and a zero-line page
shows none. The
group is folded by default: its `FeedGroupToggle` or a tap on the header line opens
an inset list of all original rows, each drawn with its original activity glyph
(`ActivityRowGlyph`), including repeated targets and the header's own row. The open
state survives more rows joining and clears when the group dissolves (or the
transcript is rebuilt). The group is derived on every reconcile, so a run that
stops being consecutive clears its header back to its own row.

Rows the live feed watched happen also move and keep time
(`AgentActivityItem.Live.cs`). Only `AgentActivityFeedPresenter` marks a row as
watched: it records when the row arrived and, when the feed saw it start running,
when it started. Rows loaded from history carry neither, and a later live frame for

Retry rows name their cause. The Host keeps the bounded cause in the activity's
`safe_code` — `tool_transport_error` for the one read-only transport retry,
`provider_rate_limited`/`provider_timeout`/`provider_server_error` and `protocol_failure`
for provider retries, `repeated_tool_call`, `model_output_truncated`,
`model_commentary_only`, `unverified_after_tool_failure`, `empty_model_reply`,
`invalid_selection`, `context_window_exceeded` and the other recovery-note markers — and
`AgentRetryCopy` turns it into "Retried after a truncated reply" for both the desktop row
and the terminal notice. A legacy or future code keeps its raw token instead of being
replaced by a generic cause.
such a row starts no clock, so a reopened transcript does not replay motion or count
from the moment it was reopened.

- **Running clock.** The tail adds `· 12s`, then `· 1m 05s`, to a running row once
  it has run a full second, from one shared once-a-second `ActivityRowClock` that
  stops when nothing runs. It changes text only, so it keeps ticking with Windows
  animations off; the settled duration replaces it.
- **Output line.** `ActivityRowTicker` shows a running command's newest non-empty
  output line (carriage-return redraws resolved, control characters blanked, 200
  characters) under its collapsed row, at most four times a second. It hides when the
  command settles or its card opens, and is hidden from assistive technology because
  the card carries the same output.
- **Entrance.** A row delivered by the live feed fades and rises in (`UiMotion.Enter`)
  the first time it is realized within two seconds of arriving; later realizations
  and recycling are still.
- **Settle.** When a shown row stops running, its glyph pops once (scale 1.18 over
  260 ms) and cross-fades to its settled tint, and its verb fades from ink to its
  settled tone before taking the shared theme brush back. An edit that settles in view
  counts its `+N −M` up from zero over 300 ms.

With Windows animations off, the entrance, pop, fades and count-up are skipped; the
clock and the output line still update, because they change text only. These are parts
of the row template, so in Compact mode they show only inside an expanded turn.

## Compact agent activity

Settings › General › Agent activity offers a two-part **Verbose / Compact** choice
(`SettingsView.ActivityStyle.cs`) rather than an on/off switch, so neither style reads
as "off". Compact (one grouped process line per turn) is the default for a new
install; an existing preference file keeps the user's last choice. The device-local
`Ru/activity-display.json` preference applies to open transcripts and newly loaded
messages; it does not enter backend settings, model context, durable activity records
or execution policy.

Below that card, **Settings › General › AI session titles** toggles Host setting
`ai_session_titles_enabled` (default on, partial save via `GET`/`POST /settings` with
read-back after each save; ADR 0076). It is pinned on new root runs as `_ru_ai_titles_v1` and
controls the one-time AI session title only.

Verbose still streams every row while a turn runs, then auto-collapses that turn once
it has an answer and no row remains running or waiting. A failed turn without an
answer stays expanded so the failure is visible without a click; expanding a collapsed
turn is per-message and survives new activity.

Each assistant message with activity gets one quiet disclosure line in compact mode,
with no surface or border of its own. A finished turn reads as a sentence of its
three most frequent kinds of work, ranked by count with ties in first-appearance
order and no counts ("Edited files, ran commands and read files", "… and more" past
three); thinking, status and narration rows do not rank. A live turn shows the
running activity's own text under the aurora shimmer (activity rows use a
Composition gradient-mask prototype with the legacy timer/brush fallback; off when
Windows animations are off, with a static ink tint), holds each title at least 150 ms so fast tool bursts do not flicker, and
ends in an elapsed clock measured from the reply's creation. Waits add a tail
("waiting for you · 1 failed") and tint the line warning. Only a failed turn tints
the shared summary line danger; a failed activity row keeps its own danger tone and
adds its count to the tail, so one tool error does not repaint the whole recap. The
leading glyph names the main kind of work and turns into the disclosure chevron on
hover, keyboard focus or while open. No total duration is shown for a finished turn,
because the transcript does not record when a turn ended. The reply text after the
last activity row stays visible; narration written between rows folds into the line
with those rows instead of stacking under it. A settled turn that ended on a row
shows its last prose. Expanding the line restores the original interleaved
text/activity timeline; collapsing reuses the same live text objects.
The legacy replay layout uses the same disclosure. Expansion is per message and
is not reset when more activity arrives. Existing approval/question surfaces and
file-change summaries stay outside this disclosure.

A thinking row's opened block shows its excerpt until the row names a
`reasoning_payload_id`; then `ChatView` reads the whole reasoning once, on open, through
the run's payload route (the row's owning run comes from replay, the live feed or the
subagent view) and `AgentActivityItem` shows it 20,000 characters at a time behind
"Show more", with a note while it loads or if it could not be read. The live thinking
line keeps its paragraph rule: preview frames are coalesced into one dispatcher turn
(the activity batch is flushed only for a row the feed has not seen), a new line fades
in on the row and in the folded header's tail, and its shimmer is measured in pixels so
a line of another length does not move or speed up the beam.

`AgentActivitySummaryProjection` owns the process header's wording for live runs,
replay and the subagent view alike. While a turn streams the header names the step in
progress with its row's verb and subject (`Reading ChatView.xaml…`, `Searching for "steer"
in src…`, `Running dotnet test…`, `Waiting for 2 subagents…`, `Thinking…`), subjects cut to
60 characters; `ChatMessageItem` follows each row's `PropertyChanged`, so a row that settles
in place moves the header too. A finished turn keeps `Worked for …` and follows it with a counted recap
of its three most frequent kinds of work (`Read 5 files, searched 3 times and edited 2
files`), with no step count; files count once however often they were opened. A turn
where a step failed adds how many (`· 1 failed`) so the reader can find the red row;
the shared header only takes the danger tone when the turn itself failed (`IsError`). Only tool
actions are recapped: thinking, narration, steers, retries, compaction and status rows
that name no tool are not counted. `ChatMessageItem.ActivityDisplay` keeps the text-only projection,
using incremental appends for live segments. The disclosure uses a keyboard-operable
button with an accessible action and expanded/collapsed status; it adds no motion.
The stored preference is bounded and written atomically; absent/invalid preferences
fall back to detailed mode.

## Customize page

**Customize**, directly under New Chat in the sidebar, opens a page in place of the
chat (`ShellDestination.Customize`); selecting a session or New Chat returns to the
chat, and `/skills` typed in the composer opens it. The composer carries no skills
button. Typing `/` in the composer opens a slash menu (`ComposerSlashCommands`,
`ChatView.SlashCommands.cs`): up to eight `.ru/commands/*.md` templates from the
workspace and the user profile, then `/skills`. It is a non-light-dismiss `Popup`, so
focus stays in the text box; arrow keys move, Tab or Enter completes, Escape closes,
and it closes at the first space. Send and queue both expand a typed custom command
into its prompt in the composer before the draft is snapshotted, so the prompt-limit
check, the transcript and the Agent see the same text. `skill` and `skills` are
reserved names a template cannot replace. The page has three tabs:

- **Skills** lists the active workspace's catalog through `SkillsApiClient`, with
  search, reload, an enable switch per skill, automatic-selection in each row's
  menu, and adding or removing local skill folders. **Use in chat** goes back to the
  open chat with `/skill <id>` in the composer (`ChatView.InsertSkillCommand`).
  Before a chat has a workspace, it lists user-level skills without creating a
  scratch session or borrowing another project's roots/preferences. Search,
  reload and Use in chat work there; changing availability and Add require an
  explicit workspace, with the corresponding controls disabled until it exists.
- **Plugins** holds the **Keep browser sign-ins** switch ([ADR 0055](../adr/0055-built-in-browser-tool-through-the-broker.md)),
  web search keys, and user plugins ([ADR 0044](../adr/0044-user-plugins.md)) in Installed and
  Marketplace views. The switch saves the Host setting and reverts when the save fails; it
  applies to new runs. Computer use has no switch: it is always available to new runs
  ([ADR 0031](../adr/0031-computer-use-through-the-broker.md)).
- **Instructions** edits the user's own instruction files directly, not through the
  Host: `%USERPROFILE%\.ru\AGENTS.md` (all projects) and `<workspace>\.ru\AGENTS.md`
  (the open chat's workspace; disabled without one). The project's shared root
  `AGENTS.md`, `CONTEXT.md` and `.ru/CONTEXT.md` are listed read-only with their
  presence. `InstructionFileStore` normalizes the text box's line breaks to `\n`,
  writes UTF-8 without a BOM through a temporary file and a replace, and refuses
  text over the Host's 64 KiB per-file limit (`RuInstructionLoader`), a file or
  folder that is a link, and a file whose stamp changed since it was read unless the
  user confirms the overwrite. The Host reads these files when it composes each
  prompt, so a save applies from the next message.

The page reloads its tabs each time it is shown. `CustomizeSkillsLoader` owns the
visible skill snapshot, loading/error feedback and cancellation. It also reloads
when an open page is rebound to a reconnected Host, or the chat's workspace becomes
available or changes. The native Loaded handler reapplies the current snapshot after
the navigation transition attaches the page. A refresh keeps the current workspace's
rows visible; a workspace change clears them. Hidden or superseded responses cannot
replace the current snapshot, and a failed refresh preserves its rows for retry.
An initial read without rows shows four static skeleton rows inside the Skills
region; a refresh with existing rows keeps those rows visible instead. The heading,
tabs and toolbar remain outside the skeleton. Completion or failure removes the
placeholders, including when reading the user library without a workspace.
Loading/error status is a polite live region;
the placeholders are noninteractive, excluded from accessibility content, and add
no animation or minimum loading delay.
Plugin settings reads likewise check the current activation and backend before
applying; a failed read preserves the last toggle state rather than treating it as off.

## Notifications

`MainWindow.Notifications` tells the user about runs while Ru is in the background
(minimized, or another window in front): a taskbar flash (`FlashWindowEx`), the
Windows notification sound, and optionally a Windows App SDK app notification whose
click opens the session after checking it is listed. `AgentNotificationPolicy` is the
pure rule set: a finish is a live non-terminal-to-terminal transition of one run
(`completed`, or `failed`/`interrupted` as "stopped"; a user `cancelled` is silent);
approvals and questions notify once per id, and waits replayed within three seconds of
a run appearing are marked seen instead. The open session is observed through its
`AgentRunController`; other sessions report what the polled session list sees. A new
`AgentWait` (approval or folder trust as "needs your approval", a question as "has a
question", any other wait as "waiting for you") asks for attention, and a change from working or waiting to idle is
reported by the list's `last_run_status`: finished, stopped (`failed`/`interrupted`), or silent when cancelled. A run paused on the user is unfinished, so it never reads as a finish. The
first report of a session is a baseline, and a second wait of the same kind is
noticed only if a poll sees the run working in between. Text is the session title only, never
the prompt or `ask_user` question, since banners can reach the lock screen.
`NotificationPreferenceStore` keeps the choices in `%LOCALAPPDATA%\Ru\notifications.json`
(defaults: both events, flash and sound on; Windows notifications off). Turning Windows
notifications on calls `AppNotificationManager.Register()`, which registers the
unpackaged app for the current user; turning them off calls `Unregister()`. The
installer does not unregister on uninstall.

A newer release found while Ru is in the background is announced once per version (a
flash, or the app notification when enabled, which opens About), unless both events are off.

## Appearance customization

Settings > Appearance holds the user's look-and-feel choices. They are local GUI
preferences in `%LOCALAPPDATA%\Ru\appearance.json` (`AppearancePreferenceStore`), kept
apart from `ui-preferences.json` because that store rewrites its file with the theme
alone. Nothing here reaches the Host or the Broker. `AppearanceState` is the single live
copy: Settings writes through it, every change is saved at once, and `MainWindow`
repaints on its `Changed` event. `AppearancePreferences.Sanitized` is the one gate for
loaded and imported values: unknown enum values, malformed colors, font names that look
like paths or URIs, and background names Ru did not generate fall back to defaults.

- **Background.** A picked image or video is copied by `AppearanceMediaFiles` into
  `%LOCALAPPDATA%\Ru\backgrounds` under a generated name (32 hex digits plus the
  extension); the preferences store only that name, never the source path. Images are
  capped at 40 MB and videos at 300 MB. `AppearanceBackdrop` sits under the whole shell
  with a scrim of the theme canvas at the chosen panel opacity (30-100 %). Only the two
  root canvas (`RuBackdropCanvasBrush` on the chat root and the docked side panel)
  becomes transparent. The sidebar has no fill of its own, so it matches the title bar;
  the content card keeps a faint `RuBackdropCardBrush` so it still reads as the raised
  surface. The same panel opacity lowers the fills that sit on them: `RuBackdropSurfaceBrush` (composer, task shelf, side
  summary card and tabs, message bubbles, terminal and changes cards, approval, question
  and trust prompts, markdown code blocks and table headers), `RuBackdropInsetBrush` (the
  canvas-toned insets inside those) and `RuBackdropCodeBrush` (file edit previews). The side panel keeps the opaque
  canvas when it is fullscreen or overlays the chat in a narrow window, since it covers
  the transcript there. Popups, menus and other cards keep their opaque brushes, and
  without a background everything is opaque.
  A video plays muted and looped, pauses while the window is hidden, and holds still
  when Windows animations are off. A file that fails to decode clears the background.
- **Colors.** Overrides are stored per base theme (`lightColors`, `darkColors`; Dark and
  Nebula share the dark set) as `#RRGGBB`. `AppearancePalette.Build` lays them over
  the theme pack, derives the colors the user did not pick, and applies a contrast floor:
  text at 4.5:1 against canvas, cards and sidebar, secondary text and accent at 3:1 against
  the canvas. The result is written through `RuThemePalettes.Apply(theme, palette)`, so the
  theme toggle, title bar and Nebula sky still key off the `UiTheme` enum.
  The stock Dark pack is Graphite: cool neutral gray surfaces with a periwinkle accent.
  Its stock control resources reference the `Ru*` color tokens, so they move with an
  appearance override; dropdown, menu and flyout rows that sit on Surface step to Raised
  for hover and Line for press. Light and Nebula keep their own palettes
  and interaction steps.
- **Nebula sky.** `NebulaSky` sits under the whole window and draws with Direct3D 11
  (`NebulaRenderer`, `NebulaShader`; the meteor motion is `NebulaMeteors`). The shell shows
  it only for an empty conversation under the Nebula theme with no user background, and
  it fades out on the first message. While it shows, the canvas and card brushes
  are clear; `ApplySurfaceOpacity` is the one writer of those opacities. The
  clouds are drawn at up to half resolution about 15 times a second, the stars once per
  size, and frames at about 30. It stops while the window is hidden, frees its GPU objects
  when not wanted, shows one still frame without meteors when Windows animations are off,
  and after a GPU failure traces `[Nebula]` and leaves the plain theme.
- **Fonts and corners.** `AppearanceResources.ApplyAtStartup` replaces `RuUiFontFamily`,
  `RuDisplayFontFamily`, `RuMonoFontFamily` and the corner tokens before the first window
  is built, because XAML reads them with `StaticResource`. App.xaml styles that already
  resolved a stock value are swapped for derived styles (`BasedOn`) rather than edited,
  since a sealed setter throws inside the XAML runtime. These two apply on the next
  launch; Settings says so while a restart is pending. A failure here is logged and Ru
  starts with the stock look.
- **Icons.** `Icons.xaml` holds the Lucide font and named glyphs. So far only New Chat,
  Customize and Workspaces use them.
- **Localization.** `Services/Localization.cs` loads the embedded
  `Localization/en-US.json`, `vi-VN.json` and `zh-CN.json` catalogs. `AppearancePreferences.Language`
  is the live preference in Settings › Appearance; `App.xaml` exposes the singleton as
  the `Loc` resource (replaced with the live instance in `OnLaunched` before the window
  loads) so every view binds its static copy with
  `{Binding Source={StaticResource Loc}, Path=S_…}` and switches live. The Settings
  language row shows only the active language. Dynamic Settings headings/background
  statuses and the workspace chip read semantic keys through `Localization.Get/T`;
  generated engine activity and dialog copy in C# is the remaining migration.
- **Layout.** The sidebar is flat on the window (`RuSidebarBrush`, no border or corners)
  and `ContentSurface`, a rounded hairline card, holds every screen. The sidebar can sit
  on either edge: `MainWindow.ApplySidebarSide` reorders the shell columns, and
  `ApplySidebarLayout` sets the card's margins. The sidebar edge then
  follows the input on either side: pointer drags, the splitter's arrow keys and
  Ctrl+Left/Right all flip with it. It applies live.
- **Theme files and reset.** Export writes colors, fonts and layout to JSON without the
  background. Import treats the file as untrusted: size-capped, sanitized, and it never
  changes the background or panel opacity. Reset (Settings, or "Reset appearance" in the
  command palette) returns to the stock look and prunes stored background files.

Elements that paint with brushes looked up in code-behind keep the colors they resolved
to until they repaint; the Settings rail re-highlights on every appearance change.

## Custom model API editor

Settings › Models & Providers › "Add custom model API" opens `CustomProviderEditorView`
(view model `CustomProviderEditorViewModel`) for a named custom provider
([ADR 0034](../adr/0034-named-custom-providers.md)): Provider ID (fixed once
saved), display name, base URL, API protocol (OpenAI Chat Completions or
Anthropic Messages), API key and the model list with optional context windows.
`CustomProviderPolicy` mirrors the Host's rules so the editor can name the
first wrong field and warn before a key would go over plain `http://` to another
computer; the Host still validates every save. A save replaces the whole
`custom_providers` list and may store one provider's key in the same request.
"Fetch available models" saves first, then lists what the server serves; adding
from that list fills the model's context window. Delete removes the key before
the definition, so no orphaned secret remains. Saved providers appear in "Your
providers" and as their own groups in the composer's model picker; the legacy
Custom OpenAI slot stays listed as "(saved key)" while configured.

## Presentation ownership

WinUI-independent presenters own settings load generations and save ordering,
provider-list decisions, attachment admission, model selection, history actions,
activity identity/order, and sidebar projection/drop decisions. The views bind
their results and retain native controls, timers, dispatcher effects and scrolling.
`SessionHistoryPresenter` serializes approval, input and rewind workflows and
suppresses feedback after session ownership changes. `AgentRunController` keeps
HTTP/SSE ownership; its approval/input coordinators capture request identities,
and its delta deduplicator owns delivered-frame/reset tracking.

### View models

Views are moving to CommunityToolkit.Mvvm view models under `gui-winui3/ViewModels`,
one surface at a time. Settings, the sidebar, the `MainWindow` shell, and the chat's
model picker, run panel, composer and permission preset have moved; the transcript
load, run adoption and activity feed in `ChatView` have not. A view model owns a surface's state and decisions, reaches
the Host through a narrow interface (for example `ISettingsBackend` and
`IProviderCatalogSession`), and receives a dispatch delegate for cross-thread
updates instead of touching `DispatcherQueue`. It exposes strings, booleans and
collections only; the view maps tones to brushes and glyphs through `x:Bind`
functions and keeps flyouts, measurement and composition effects.
`SettingsViewModel` owns the provider picker, credentials, autosave, key probe,
sign-out and connection test. A credential stays in a key property only until it
is saved, validated or removed. Every provider-dependent value (label, key rows,
sign-out) is derived in one place from the current choice, so resolving an unset
or legacy stored choice cannot leave a stale label or a hidden key row.
The Models overview lists configured providers rather than exposing the active
provider form on entry. Add Provider uses the searchable, virtualized catalog
without its custom row; Add custom Provider opens the existing OpenAI-compatible
endpoint directly. Edit opens the same inline editor. Its Back action flushes
pending settings/key validation before returning; failed saves or rejected keys
stay in the editor. Stored-key status does not imply a successful connection
test. The custom endpoint remains the single existing custom configuration;
model selection stays in the chat composer. Provider management state lives in
`SettingsViewModel.Providers.cs`, without adding a backend route or credential store.
Existing legacy credentials remain listed under their original identity; editing
them does not replace them with a Models.dev provider. New credentials use the
catalog flow. Back navigation restores keyboard focus to Add Provider.
`SessionSidebarViewModel` owns the sidebar's session list (server rows merged in
place with local drafts), workspace grouping, pins, manual organization,
refresh and the create, select and delete workflows. `MainWindow` keeps native
list selection, drag visuals, running-title opacity pulses and dialogs; it re-syncs selection on
`Rendered` and supplies the delete confirmations through `ISessionDeletionPrompts`.
A delete removes the row as soon as the Host confirms it, then refreshes with
`RefreshLatestAsync`, which supersedes a poll that may hold the pre-delete list.
Deleting the chat that is open returns the shell to the new-chat screen (one
fresh draft session) instead of opening another chat in its place, so the
conversation on screen changes only when the user chooses one; deleting a chat
that is not open leaves the open chat and its screen unchanged.
The workspace sidebar uses the paged Host listing without a dedicated search box,
Load more sessions button or pagination notice. Host title/message search and
cursor-based pagination remain available through the backend. Group expansion,
pins, drag ordering and active-session visibility stay in its projection. There
is no separate current-workspace filter. Chat history opens at a bounded newest
page; Load earlier messages prepends older rows with absolute indices and preserves the
visible scroll anchor. Generation/session checks reject late responses after
switching chats, and rewind invalidates obsolete history cursors.
Workspaces, Recents and CLI Sessions headings pair their labels with decorative
grid, history and minimal terminal-prompt icons; the labels and existing controls
remain the accessible interaction targets. The Workspaces heading keeps its Add
workspace `+` visible at all times. On workspace-group, Recents and CLI rows the
leading icon crossfades to the disclosure chevron in the same 14px cell while the
row is hovered or receives keyboard focus; the trailing `+` on workspace-group and
Recents rows fades in only then, stays out of hit testing while hidden, and remains
a tab stop so a focused row reveals it. The toggle fills the row edge to edge: the
10px/6px inset is padding, not margin, and the button stretches to the full 34px row
height. The trailing `+` overlays the right edge, so a click anywhere on the row
except that button expands or collapses it.
`MainWindow.SidebarRowActions.cs` owns the pointer/focus state and faded swap; the
row roots wire `SidebarRow_*` handlers. `MainWindow.SidebarRowMotion.cs` glides
realized rows from their previous position to the new layout slot with a 160 ms
cancelable composition translation after a chevron toggle; reducing motion snaps them
and clears active glides. Workspace-group toggles expose a localized name and
Expanded/Collapsed state; hidden row actions stay at AccessibilityView Raw until
hover or keyboard focus reveals them.
Session titles keep `CharacterEllipsis` at rest. Hovering a title wider than its
slot slides the full text left, holds at the end, returns and repeats while the
pointer stays over the title; a short hover delay avoids motion on pointer fly-by,
fitting titles never move, and the row tooltip is cleared while an overflowing
title is armed or scrolling so it cannot cover the text (it returns when the hover
ends or the title fits). A periodic sidebar render leaves an unchanged marquee
running instead of restarting it.
`SessionTitleMarqueePlan` owns the timing and `MainWindow.SessionTitleMarquee.cs`
owns the clipped viewport and lifecycle. The title sits in a `Canvas` inside that
viewport: a `Grid` would layout-clip the overflow before the slide transform, so
the tail would never show; `MaxWidth` supplies the ellipsis at rest. Lifecycle: leaving the title, recycling/unloading the
row, turning off Windows animations or closing the window stops the storyboard and
timer, resets the ellipsis, restores the tooltip and releases the session
subscription. Reduced motion keeps the static ellipsis and tooltip.
The sidebar clock is a compact relative age, never an absolute date or clock time:
`just now` under a minute, then `30m`, `1h`, `1d`, and total days past a year
(`365d`, `1305d`). It measures from `updated_at`, the session's last update from
user or agent activity (AI title writes deliberately do not bump it), rather than
`last_agent_activity_at`; rows without an updated timestamp fall back to last agent
activity. The three-second sessions poll calls `Sidebar.RefreshDisplayTimes()`,
which asks each row to raise `DisplayTimeText` only when its label moves to another
unit, so ages tick in place without rebuilding the list. The `@session` context line
formats its age through the same `SessionTimeFormatter.Format`.
List rows are named for UI Automation by their data object's `ToString()`: a session
reads as its title, sidebar headings as their label, and a transcript message as the
speaker plus at most 120 characters of its text. These strings are accessibility
names only and are never written to logs. Clicking the already-selected session
(`ItemClick`, since `SelectionChanged` does not fire for it) returns to Chat from
Customize or another page without reopening the session. A chat in a Host-confirmed
scratch workspace (`workspace_kind == "scratch"`, carried from the session row or the
created run, never inferred from the path) shows no folder name in the header
breadcrumb, the welcome workspace row or the Customize subtitle. The Settings modal
scales from 880×560 up to 1040×720 with the window and always fits its margins.
`SidebarLayoutState` owns one expanded width in the 220–360 px range for every
window tier. The workspace-sidebar toggle at the far left of the title bar hides
it completely and restores its last width. Back and Forward buttons beside it replay a
`NavigationHistory<NavLocation>` (screen plus chat session, 50 entries): `ApplyNavigation` and the chat
`SessionOpened` event record each visit, a history move sets `_applyingHistory` so it does not record
itself, and `MainWindow.History.cs` skips and forgets sessions that no longer exist. `MainWindow.SidebarLayout.cs` handles pointer identity,
capture cancellation and width presentation; the focusable splitter exposes
RangeValue, arrows and Home/End. Ctrl+Left/Right uses the same bounds; double-click
resets to 250 px. The splitter has a real 10 px layout column and transparent hit
surface, with no visible divider in idle, hover or drag states. The native resize
cursor and keyboard focus indicator remain available. A 1 px column with negative
margins clips a UserControl's pointer target.
Removed Starry Night and Meteor Shower preferences resolve to plain Dark;
only Light, Dark and Nebula remain selectable.
Settings navigation scrolls horizontally in narrow mode and vertically in the
wide sidebar; category buttons can grow with text scaling. The command palette
uses a 620 px maximum width, safe viewport margins and a height bounded by the
overlay. Composer remove controls have 28 px pointer targets. Send/Stop updates
its visible glyph and accessible name synchronously with the run state, without
a deferred content-swap animation. Light warning text uses the same readable
semantic color in the startup resources and runtime palette.
`ChatModelPickerViewModel` owns the chat's model and reasoning selection: the
grouped catalog subscription, debounced picker search, model save (a failed save
is reported on the composer, not swallowed) and the effort options for the
selected model. `AgentRunPanelViewModel` owns the composer's run surface: the
status line, Stop, the send/stop face and placeholder, the approval and question
cards, and the one-prompt-per-run workspace-trust guard. Its rules stay in
`AgentInlinePanelPolicy`; it raises `ApprovalArrived` and `QuestionArrived` once
per prompt id, so the view moves keyboard focus only on a new prompt, and a
composer-local message (a rejected file, a queue notice) outlives run refreshes
until it is cleared. `ChatView` still projects the controller into the panel's
input and keeps animation, scrolling and the trust dialog itself. The trust dialog
names the folder from the Host's session record (or the exact path sent when the run
was created), never the composer's current default, and `WorkspaceTrustPromptPolicy`
adds a plain note when that folder is a drive root or the user profile. Waiting feed
rows take their headline from `AgentWaitPresentation`; an explained code moves to the
row's tooltip and an unknown one stays on the row.
Enter while a run is working steers it by default (ADR 0056); the presentation follows
DeepSeek Harness. `ChatView.Steering` sends the effective prompt (the typed text with any
text or code files inlined, as a turn sends them) and the images' data URLs through
`AgentRunController.SteerAsync`, clears the box and its chips, and shows the message at once at the tail of
the chat, drawn exactly like the message it becomes, with Ru's work continuing above it. No
status line is shown. When the run's delivered `steer` activity arrives, the waiting copy is
replaced at that point: Ru's reply so far ends, the user's message follows, and the run
continues in a new reply bubble below it (`ContinueTurnAfterSteer`; the live reply text is
cumulative for the run, so the new bubble shows only the text after `_replyTextBase`). A steer
sent from another client appears the same way when it is read. On history reload
`TranscriptSteerSplitter` splits a replayed run at the same points, so live and reloaded
transcripts match. Both draw a steer's files as chips (`AttachedPromptDisplay`), not as
inlined text; this window's own steer keeps its image thumbnails. A reopened chat, and a
steer sent from another window, first shows each user message's image count, then reads the
images back (`ChatView.ReplayImages`): `GET /agent/v1/runs/{runId}` lists the run's images with
the steer that brought each (`image_payloads`), `ReplayImageAssignment` gives the prompt the
images without a steer and each steer its own, and each payload is decoded straight to a
thumbnail, one at a time, while the session stays open. Opening a thumbnail reads the full
image again. Any failure leaves the "N images attached" label. The run keeps one "Edited files" card: replies above a steer show none
(`ContinuesInLaterReply`), and the last reply's card covers every change of the run
(`EarlierReplyActivities`). A message the run ends without reading (it finished, or the user
pressed Stop) is sent as the next turn ahead of queued turns, so Stop doubles as "send it
now"; the files of every returned steer lead that turn (`AttachedPromptText.Join`) and its
images, taken from the waiting copies, go with it up to one turn's bound
(`ChatAttachmentPolicy.TakeImagesWithinTurnBound`). Any outcome but a sent steer puts the text
and its chips back; a run that can no longer take it turns them into a queued turn. The
answer belongs to the chat that sent it: if the reader switched chats while the POST was in
flight, a steer the Host holds is not redrawn or re-drafted there (it is recovered when that
chat reopens, ADR 0056), and an unsent message returns only to the sending chat's stored
draft. Waiting copies are scoped to their chat for display, counting and placement. Commands, an
image still being prepared, and a message over the 1,000,000-character or 1 MiB-UTF-8 prompt bound queue. Settings → General → "Sending while Ru is working"
(`ComposerSendPreferenceStore`, `composer.json`) can make Enter queue instead. After a turn, steers the run ended without
reading go back to the composer.
`ChatComposerViewModel` owns the composer's unsent content: attachments, the
per-session draft (`ComposerDraftStore`), the turn queue and its strip state, and
the effective prompt that inlines text attachments. The queue holds up to 16 waiting
turns and refuses a further turn while keeping the typed message in the composer.
The draft store retains up to 32 sessions (4 MiB text each, 256 MiB total, plus the
unchanged attachment caps) and evicts the least-recently-used other drafts on save,
never the current or destination chat; only a single draft over its own per-chat
limits refuses a switch. The text box stays the live
source of the typed text, because WinUI raises `TextChanged` after an edit: methods
that compare or save text take the box's current value, so text typed while a send
awaits the Host is never cleared by that send. The view model writes text back only
through `TextReplaced` (restore and clear), never through a two-way binding.
The text box wraps long lines to the composer's width and scrolls only vertically.
It grows with its content up to `ComposerInputHeightPolicy`: 35% of the chat view's
height, between 180 and 480 px, re-applied on resize, so a long prompt is read in a
window that follows the app's size rather than a fixed eight-line slot.
WinUI spell checking is off on every GUI text box, so Vietnamese and other multilingual
or code-heavy text is not underlined as misspelled. The implicit `TextBox` style in
`App.xaml` sets it off for any new text box; the prompt box, inline question answer box,
subagent composer, searches, filters, settings and custom-provider fields, instruction
editors and the text boxes created in code dialogs also carry it explicitly. The two
editable font-family ComboBoxes use `RuComboBoxTextBoxStyle` so their inner text box
does not fall back to spell checking.
The composed prompt (typed text plus every inlined document) is checked against
`AgentRunLimits.MaxPromptChars` (1,000,000 characters) and `AgentRunLimits.MaxPromptBytes`
(1 MiB of UTF-8 text), shared with the Host and the
terminal, before the send and before a turn is queued; an
oversized prompt stays in the composer with a named status instead of failing the
Host's create call. Picker, drop and clipboard images share the same bounded
preparation path.
Session references add no composer button, no separate references row and no id in the visible
text. Typing `@` at a word boundary opens the session picker
(`SessionReferenceComposer.cs`, `ChatView.SessionReferences.cs`): a non-light-dismiss popup,
like the slash menu, anchored above the composer and sized to the rows that fit above it (at
most seven of up to seven matches, scrollable). It is a compact one-line list showing only each
chat's title, with no header, quota pill, icon, workspace/time line or dimmed rows; a short
key/limit hint sits in the footer. The text box keeps focus; arrows move, Enter or
Tab places the highlighted chat's title, and Escape closes the picker without touching the
query. The picker offers other root chats only, skips drafts without a stored exchange,
searches titles and real workspace names rather than display placeholders, and puts recent
chats from the current workspace first.

Choosing a chat replaces the typed `@query` with its **title inline in the sentence at the
caret**, tinted and underlined in place. For example the draft reads `So sánh Kế hoạch ra mắt giúp anh`
with only the session name styled as a link: there is no `Referencing` label, capsule, hover
detach button or raw id. `SessionReferenceSpan` records the UTF-16 range of each visible title
and its chat id; `ChatComposerViewModel` adjusts spans with ordinary edits, detaches a
reference when its title itself is edited, and removes a whole link plus one adjacent space on
Backspace just after it or Delete just before it. `ComposerDraftStore` bounds, moves, restores
and clears the spans with the per-session draft, and they travel in `ComposerSnapshot` for
queue and declined-send restoration. A title link opens its source through the normal
session-open path. A self, unavailable or fourth distinct chat keeps its visible words but is
painted as a danger-underlined warning with an explanatory tooltip instead of an active link.

The TextBox remains the real editor and paints the title characters. A separate stretched
`ComposerReferenceLayer` canvas draws a soft accent tint and a two-pixel accent rule (danger
tone for warnings) plus transparent `HyperlinkButton` pointer targets over the title's measured
character rectangles. `SessionReferenceLayout` groups those per-character rectangles into one
stable segment per wrapped line and shifts them by the TextBox's border and padding; the layer
is refreshed on edits, resize, appearance changes and the TextBox's own scroll. The targets
expose accessible names and tooltips without ids. At send or queue time `ComposeHostPrompt` replaces
each valid title span **in place** with its canonical `@session:<id>` for the Host; it never
appends or reorders mentions, so a leading explicit `/skill ...` command still begins the
prompt. The text box and drafts hold only the readable titles. A canonical mention pasted from
**Copy reference** or typed by hand becomes an inline title link and its id is removed from the
visible text. A known title is used at once; an id whose title is still being looked up shows a
neutral placeholder and then resolves in place to the title or `Chat unavailable`, never the
raw id. Because a steer is never resolved for references, a message with inline links takes the
queue path while a run is in hand. The session menu's **Reference in new chat** places the
title link inline at the caret in a fresh draft. Stored user prompts keep the canonical mentions,
but `SessionReferenceDisplay` renders a known id as an `@`-prefixed, link-coloured, semibold
and underlined chat-title link (`@Hello em`) that opens the source chat, and drops an unknown
one with one adjacent space when rebuilding the transcript, so both the live turn and a reloaded
run show the same styled reference and never a raw id. Only `UserTextBlock` enables those links;
assistant Markdown never can. `Content` stays the plain readable sentence for Copy and the rail
preview, while `StyledContent` supplies the bubble's Markdown link. The client never resolves or copies a
session: the Host still reads the final prompt text and owns every refusal. The terminal UI and
SDK keep passing the mention as ordinary text.

Any file can be attached ([ADR 0053](../adr/0053-attachments-reach-the-model-as-paths.md)).
Small UTF-8 text/code files (at most 8 KiB) are inlined, and an image goes to a model
that reads images as an image. Every other file, of any type or size, is attached as a
workspace reference: the prompt names its relative path and the agent reads it with
`read`, which extracts PDF, Office and OpenDocument text and tells the model how to open
anything else. A file outside the workspace is first copied into
`<workspace>\.ru\attachments` (`AttachmentStaging`, shared with the terminal; ignored by
git through the folder's own `.gitignore`, at most 64 MiB, equal bytes reuse a copy), and
removing its chip before Send deletes the copy. The staging folder must be a plain
directory inside the workspace: `AttachmentStaging` holds canonical handle-backed leases
and rejects a junction or symlink component, or a reparse-point entry, before writing,
pruning or deleting, so a redirected `.ru/attachments` cannot act outside the workspace.
An image attached for a model that reads
no images is sent by path too. Text that is not UTF-8 (nor UTF-16 with a byte-order mark)
or holds a NUL byte is sent by path instead of being inlined as replacement characters
(`TextAttachmentDecoder`). A new chat with no folder asks the Host for its
scratch workspace before staging a non-image file
(`POST /sessions/{sessionId}/workspace/scratch`), then behaves like a chat with a
folder: the file is inlined or attached by workspace path, and the first run sends
that same Host-created path ([ADR 0054](../adr/0054-folderless-attachments-use-scratch-workspace.md)).
Until the Host answers, the earlier local path remains the fallback: PDF/Office
documents are extracted to bounded plain text (`AttachmentDocumentExtractor`, at
most half the prompt bound), small text is inlined, and a failed scratch allocation
keeps the status that says which types are accepted; a document whose extraction
cannot fit the prompt is refused at intake, and switching session cancels a running
extraction.
An image that needs no resize still loses its EXIF/XMP/text metadata
(`ImageMetadata`); a JPEG whose EXIF rotates it is re-encoded upright instead.
Chips decode a 280 px thumbnail; the preview dialog decodes the stored image at
full size only while it is open. Image thumbnails in the composer and sent messages
open that preview on click. The attachment preview is a frameless full-window
overlay: the image fits the window with no title or footer buttons, and one X in the
top-right corner (or Escape) closes it. When the Host's catalog says the selected model
reads no images (`accepts_images: false`), attaching an image says so at once. The workspace
reference envelope is parsed back into a file chip when history is reopened.
Folders themselves are not attached; dropping one says to drop its files.
Signature detection reads the supplied stream directly and leaves it open for
the decoder; adapters over managed byte streams do not support cloned substreams.
Intake failures appear as transcript notices only while the originating session
and generation still own the operation.
Sent user messages keep image/file attachments in a separate right-aligned row
above the text bubble. Only the typed text receives the bubble background;
attachment-only messages show no empty bubble. Overflow attachments can scroll
horizontally within the reading column, and message copy/rewind remains on the group.
`SessionPresetViewModel` owns the chat's permission preset and the cached version of
the Host's stored selection. Only two rules narrow it: Full Access does not follow the
user into a session it was not stored for, and a declined Full Access confirmation
falls back to Standard. Opening a session adopts the stored selection (read only, best
effort, dropped if the session changed meanwhile) and seeds the version cache, so the
next send does not rewrite it; the cached version is reused only while the stored
preset still matches the user's choice, so choosing a different preset after adoption
writes it instead of sending a stale pin. A write that completes after a switch fails as
`session_changed`. An unknown stored value reads as Standard. Transcript loading, run
adoption and the activity feed remain in `ChatView` partials and their presenters.
`ChatView.AgentSession.cs` records a Full Access confirmation by `(session id, open
generation)`: the first Full Access send in an open session shows the dialog, later
sends in the same open session reuse it, and switching or reopening the session,
starting a new chat or declining clears it so the next send asks again.
`ShellViewModel` owns the window shell's state and decisions. Startup resolves the
project root and publishes it before it starts the Host, so the sidebar's section
chrome never waits for the Host. It owns the status line, which has one writer: startup,
health, a Host exit and failed session actions all report through it, and the view maps
its tone to a brush. A Host exit stops the window's polls; a Host exit or an unreachable
health poll starts one reconnect loop (every three seconds, each attempt bounded to six),
never before the first start succeeded, for a harness run or for a closed window. A Host that comes back is rebound through
`IShellBackend.RebindAsync` even if a later step fails, so the retries stop. Navigation
resolves through `ShellRoutePolicy`; every Chat navigation keeps catalog polling on and
reloads models, including one to the chat already showing. Settings shows the chat's
preset, read again on every open because the chat can narrow Full Access without an
event; an adopted preset repaints Settings only while its session is still active, and a
preset chosen in Settings is applied to the chat. A settings save invalidates the catalogs
and only the newest provider-selection reload applies. The view model also owns the
theme choice and its persistence, the title bar's update entry and the command
palette's side-panel state.
`MainWindow` keeps windowing, the title-bar region, the composition of the Host-bound
services and views, dialogs, layout and every animation. `HostShellBackend` resolves the
API service, health service and catalog controllers per call, because a reconnect
replaces them.
`NavigationContentSwap` owns pending view replacements, including cancellation when
the user returns to the already mounted page before an outgoing fade finishes.
Every navigation supersedes the previous one; window close rejects pending mounts.
`UiMotion` reacquires the host's composition visual after mounting content and
restores its visible state if mounting or starting the fade-in throws. The existing
completion handler still reports that error; it cannot leave the whole page at
zero opacity. Reduced motion continues to apply the same content swap immediately.
`CommandPaletteViewModel` ranks the shell's commands and sessions for the palette
(Ctrl+K): characters must match in order, word starts outrank inner matches, and a
command that cannot run now is left out. The shell builds the list on each open, and
every entry calls an existing handler (a permission change goes through
`ShellViewModel.ChoosePresetInSettings`, the Settings path). Shortcuts live in
`KeyboardShortcutCatalog`, which the shell's key handler, the palette hints and the
shortcuts sheet share; the composer still carries no permission control.
`ApprovalRulesViewModel` backs Settings → Permissions (remembered approvals) through `IApprovalRulesClient`
(implemented by the run client adapter over `GET/DELETE /agent/v1/policies`): it reads
global rules once and project rules per workspace the user has sessions in, keeps its
rows when a read fails, and only removes rules. `ChatComposerViewModel` keeps an
accepted send until its run starts, so a declined workspace-trust prompt returns the
message to the composer instead of losing it; the returned send comes ahead of any
text, files or inline links added while the card was open, merging text with a newline,
keeping sent attachments first and shifting live reference spans, and the declined-send
notice is shown. An empty chat centers the greeting and
the composer as one group, the workspace chip above the composer; the first message docks
the composer at the bottom with a transform-only slide, skipped when animations are off
(`ChatView.ComposerPlacement.cs`). The empty chat links to Models &
Providers while `ChatModelPickerViewModel.NeedsProviderSetup` is true. The composer
shows no permission notice; the conversation header reports the preset.
`ViewModelBindingContractTests` checks that each `{x:Bind ViewModel.X}`,
`{x:Bind ModelSelection.X}`, `{x:Bind Composer.X}` and `{x:Bind Shell.X}` names a public
member of the bound view model.

Shared activity and permission-preset enums belong to `RuAgent.Protocol`.
Client-side display policy belongs to `RuAgent.Client`; the GUI has no project
reference to the server's `RuAgent.Harness.Core` domain assembly. Behavioral
presenter tests cover ordering, stale completions, failure cleanup and admission;
source guards remain appropriate for explicit ownership and native markup.

## Transcript and session behavior

Live SSE activity and delta queues retain separate bounded capacities, then
merge by publication sequence before delivery. Queue priority must not reorder
an activity ahead of preceding prose. The desktop replay builder joins adjacent
text entries into one Markdown segment; only intervening activities divide it.
A reopened run replays its newest activity page first. When the Host has older
pages, the run's first reply part carries a `RunActivityPaging` cursor and shows
a "Loading N earlier steps…" line at the top of its activity. When that line
scrolls into view, `ChatView.OlderActivity` reads the next older page,
`RunActivityPageMerger` joins it in durable order (the checklist the newest page
led with keeps one copy, at its own place), and the run's bubbles are rebuilt
around the persisted answer and re-split at its steers. The view moves down by
the height added, so the reader's place holds, and a fresh sentinel cannot start
the next page until that correction has run.
For a run still `Running`, the replay includes the in-progress model step as a
Started Thinking row with the same activity id its completion will use; a run
that is parked, waiting or terminal replays only settled rows. A reopened mid-step
session therefore shows Thinking and its preview line before the step ends, and
the completion updates that same row in place.
Activity labels share transcript typography across plain and detail-toggle
headers, including transitions that reveal reasoning or terminal output. Expanded
reasoning stretches across the available reading column instead of a fixed
left-aligned width.
`ConversationWidthState` owns the centered reading-column width: two transparent
grab strips sit 32 px outside its edges, showing only a short grip on hover or
drag. The width is session-local: 840 px by default, a 640 px floor and a
1120 px hard cap. Shrinking the window clamps the rendered width; growing it
restores the reader's preferred width up to the cap. Restarting the app returns
to 840 px. The user bubble, attachments and assistant column all bind to the
same width; the composer, the prompt cards above it and the welcome hero follow it with a
16 px gutter on each side.
A drag of these handles or of the side panel's grip does one pass per frame over the
rows in the viewport; the other realized rows follow when the drag ends, and rows
realized later take the width then, so resize work follows the screen, not the
session's length.
Opening a process of more than 28 segments from its header shows the first 20
with the closing answer, then adds 8 per timer tick (`ChatMessageItem.Reveal`,
`ChatView.ProcessReveal`) into the same collection, so built rows are kept; rows a
live run appends are not lost, and closing stops it. Expansions the code makes
show everything at once. Each activity row creates its edit preview, terminal and
image card on demand (`x:Load`) and keeps the first two once created.
`TurnProcessDisclosure` replaces the plain activity summary for segmented turns:
its header reads the step in progress (see the summary projection above),
`Worked for 1m 5s`, `Took 1m 5s · failed` or `Worked`, and its body animates between the
compact answer and the full process. The header uses the compact activity row's visual
language — kind glyph (the terminal kind is the literal mono `>_` prompt, not the
boxed CommandPrompt symbol), activity type size and a `· recap` meta tail that trims in
a narrow column — with the glyph turning into the chevron
on hover, focus or while open. A closed turn auto-collapses, a click reopens it,
and lost content height is re-measured after the binding changes so the fold
never flashes an empty frame.
The task shelf is a tab tucked under the composer: the composer surface with a
hairline on its open sides, rounded on top, its bottom edge hidden beneath the
composer. Its header is the disclosure: collapsed it is one quiet line with the
current task, then a per-task segmented progress strip (a continuous bar past
twelve tasks), done/total count and chevron. Opening the list adds the remaining
count and the next task as a second line. The list opens above it with an
ordinal, a state mark and the task text per row; the active row carries a quiet
tint and semibold text, with no "NOW"/"NEXT" labels. Expanded tasks use a
scroll viewport capped at 224 pixels and one quarter of the chat height
(64-pixel minimum). The shelf clears as soon as its last task completes; it
never keeps a completion summary. Opening the drawer grows and fades it in over
160 milliseconds (120 to close); segments cross-fade, the active segment breathes
while a run is live, and an advancing row's tint and marks cross-fade. Every
transition applies instantly when Windows animations are off. Incoming activity
data and session replay own its current plan;
realizing or recycling a transcript row cannot update it. Routine run/model-step
status stays in the transcript; the composer feedback row is for actionable
failures, waiting states and local input feedback.
Shell policy contexts retain the selected runtime and exact invocation for
approval matching; nonempty shell argv allow rules use literal, case-sensitive
whole invocations, so script wildcards cannot widen a remembered permission.
Deny and ask rules retain pattern matching.

Reply prose uses a line height of 1.57 times the body size, 10px after a
paragraph or list and 4px between list items. A list item hangs its marker: every
line of text starts at one column set by the list's widest marker. A task item's
checkbox is its marker (after the number in an ordered list), drawn in Segoe UI
Symbol so the ticked box is not an emoji. A quote indents its rows 16px and
`MarkdownBlock.QuoteBars.cs` draws one bar per quote on a canvas behind the text,
placed from character positions after each layout; the bar is not part of the
selectable text. Inline code is 1.5px under the surrounding text.
A collapsed Markdown block records render requests without parsing or rebuilding
its text tree; when it becomes visible it catches up once from the current text
without replaying the streaming arrival lift. The legacy full-text reply block is
collapsed while chronological segments own the reply, so a streamed turn parses and
renders only the visible segment; its template binding and visibility rule are
unchanged.
While a reply streams, the view renders it every 50ms and `ReplyTextPacer`
reveals a fifth of the backlog per render, ending on a word, so provider bursts
read as typing. The first text renders at full opacity with an 80ms lift; it
never fades from invisible, so the first token is readable on its first frame.
Tool activity, steering, settle, reload and adoption flush the
full text first; with Windows animations off each render shows all of it.
`ReplyTextPacing` owns what is owed and when to render it; `ChatView` keeps only
the timer and the render itself. A 33 ms StreamTextRefresh trial was measured
and rejected, keeping 50 ms: at 500 characters per second it lowered the
displayed lag from about 168 ms to 103 ms and gave 30 renders per second
instead of 20, but render calls and measured render work rose by half (50k
reply: 2.1% to 3.2% of the stream wall time in the headless GUI test host before
XAML layout; a dense 50k-character paragraph cost 7.7 ms of pure render work
per frame, 6.7 ms of it parsing).

Markdown headings scale from the selected body size: H1 adds 6px, H2 4px,
H3 2px and H4 1px; H5/H6 retain body size. Semibold weight and heading-specific
line height distinguish sections while keeping wrapped titles readable.

Markdown embedded code/table frames track the available reading-column width
without reparsing on resize. Code preserves line boundaries with horizontal
scrolling; wide tables scroll within the column. A code card
(`MarkdownBlock.CodeCard.cs`, decisions in the WinUI-free `CodeCardLayout`) folds
a finished block longer than 30 lines to its first 20 under a "Show all N lines"
footer; a fence that has not closed yet never folds, so a streaming block grows in
place. Its header carries per-card Wrap and Line-number toggles beside Copy, drawn
on hover and kept drawn while on. Numbers live in a gutter outside the selectable
text and the horizontal scroller, so they never scroll away or enter a selection;
because one gutter row cannot follow a wrapped line, numbers show only while wrap
is off. Copy always takes the whole source, folded or not. Lines are highlighted
once over the whole block (`CodeHighlighter.HighlightLines`), so a comment opened
above the fold keeps its color below it.

While streaming, a code card at the same block position and language is reused:
`CodeCardState` re-highlights the source and updates only the changed tail of the
body's inline tokens (`CodeCardContent`), keeping wrap, line numbers, horizontal
scroll and selection in place. An unclosed fence keys its growing tail because
Markdig's span for an unclosed fenced block covers only the opening fence, so
the card keeps updating on every delta before the closing fence arrives. The
changed block switches to a fresh paragraph when it becomes a picture, choices,
math or another language, so the settled render matches a one-shot render.
Parsing was measured on 5k/20k/50k-character replies in the GUI test host and
left unchanged because the pure render work stayed below the 50 ms streaming
cadence at the largest sample.

Mermaid fences and TeX are drawn as pictures by `SandboxRenderer` (ADR 0057): one
hidden, locked-down WebView2 loads the vendored Mermaid and MathJax page from
`Assets/render` and returns PNGs that native `Image` controls show. Model text goes
to it only as a JSON string; the reply is untrusted data read by
`SandboxRenderPolicy` (request id, PNG signature, size bounds); a page failure is
traced only as its plain error code. The renderer has its own WebView2 profile with
background throttling off, and reports ready only once both libraries are warm. A
diagram fits the whole picture to its column (never enlarged), and its Expand button
opens it at full size in a dialog that scrolls and zooms. A closed
```` ```mermaid ```` fence and a closed `$$` block become a picture card with a
Source toggle and Copy (which copies the source); inline `$…$` becomes a picture on
the text baseline; inside a table cell (a TextBlock, which cannot host a picture)
math stays text. The block a reply is still streaming into keeps its source
(`MarkdownPictures.IsSettled`); a block built that way is rebuilt once a later block
arrives or the reply ends (`MarkdownPictures.Retained`), and settled blocks are kept.
A theme change redraws the pictures. In the assistant's reply text only
(`AllowReplyWidgets`, ADR 0065), a closed `svg` fence is drawn the same way on a white
backing and a closed `choices` fence becomes buttons whose label `ChatView.Choices.cs`
sends through the composer. The web view may load only its own host and the
in-memory `data:` images the page draws through (`SandboxRenderPolicy.MayLoad`). A render that fails, times out or has no
WebView2 runtime leaves the source showing: a picture card turns into the ordinary
code card, and inline math keeps its `$…$` text. Plain table-cell extraction
walks nested inline containers so emphasis and link labels survive display and
TSV copy. Rich-block layout lives in `MarkdownBlock.RichBlocks.cs`, separate
from prose and inline rendering.
`MarkdownRenderPlan` identifies unchanged blocks, including resolved reference
links; `MarkdownBlock.Rendering.cs` retains their native paragraphs and embedded
controls and replaces only the changed suffix. Code/list indentation and hard
breaks survive normalization. Nested list blocks keep their own Paragraph and
InlineUIContainer ownership rather than reparenting attached inlines.
Large tables render at most 50 rows (including the header) and eight columns;
the preview states its visible and total counts. Copy and the full-table dialog
use the complete TSV content. Edit activity previews use Protocol's bounded
`AgentEditPreviewCodec` (`@@json` plus a two-string JSON array), preserving
literal backslashes and delimiters. The adapter's single `old_string`/`new_string`
pair and the `edit_file` `edits` array are both encoded; multiple replacements
join in order inside the codec bound. The live publisher redacts decoded values
before re-encoding; the GUI also reads legacy `@@ old ==> new` session details.

Tool images ride the activity feed itself. A completed tool row that returned an
image (a `read` of a workspace image, a `browser` or `computer` screenshot) carries
`AgentActivityItem.ImagePayloadId`; `ToolImageCardControl` sits in the same
`Grid.Row=2` slot as the edit preview and terminal card. The expanded card draws the
picture in its own aspect ratio, up to 480×300, inside a 280×140 minimum frame that holds
the row's place while the thumbnail loads. The thumbnail loads lazily when the row is
realized (`AttachActivityItem`), decodes at 720 px into a 32-entry LRU with at most two
concurrent reads, and its read is cancelled when the view closes. A read that fails is
retried up to three times because the live activity frame is published before the tool
payload commits; after that the card stays, says "Couldn't load …" in a polite live
region and offers Retry (`OnToolImageRetryClick` resets the failure and starts a read with
a fresh budget). The open button's accessibility name follows the image's real kind
(browser screenshot, computer screenshot, or image).

`AgentActivityGrouper` never collapses a row that names an image. Once a feed holds three
or more screenshot rows (computer use takes one per step), it marks all but the newest
compact: a 72×45 thumbnail and the caption on one line, opening the same viewer. Images
the agent read from the workspace never compact.

Clicking a card opens `ToolImageViewerDialog` through `ContentDialogGate`. It sizes to the
window (the `ContentDialog` content cap is lifted), offers Fit, 100%, zoom (buttons or
Ctrl+wheel), Copy and Save as…, and steps through the other images of the same message with
buttons or Left/Right while the image is fitted. It reads the stored bytes itself, holds
only the image on screen, and cancels its read when the reader steps on or closes it. An
image whose payload no longer exists (a run from before 2026-11-29) never draws a card.

GUI conversation ownership lives in the WinUI-independent `ChatSessionPresentation`. It detaches the outgoing event feed, retains its
composer draft, then activates only the latest requested session. Activation
cancels the previous history load; monitor callbacks and turn completion are
scoped to the active session/turn. `AgentRunController` retains HTTP/SSE run
ownership, while `ChatView` renders history, activities and scroll effects.
Switching sessions never posts cancellation for an acknowledged run. The Host
keeps executing and reopening adopts the newest non-terminal run. A switch waits
for an in-flight create acknowledgement before detaching; unknown create outcomes
retain the pinned request identity and block the switch until reconciliation.
Explicit Stop still reconciles and cancels through the existing command path.
For existing sessions, while incoming history and durable activities load, the view suspends pending
feed timers without clearing or settling the outgoing message graph. Once the
latest load is ready, it clears the old activity registry and replaces history
in the same dispatcher turn. The transcript explicitly has no item-container
transitions, so a bulk reset cannot animate every removed/added row. Sends and
rewind are ignored during loading, and load errors replace rather than append
to the outgoing history. Superseded loads cannot reset the new load's state.
Opening positions the last row synchronously after flushing replacement layout,
before yielding for further I/O or first paint. `TranscriptScrollController`
(`Services/TranscriptScrollController.cs`) owns follow, the `KeepLastItemInView`
tail pin and the reading anchor. Its only automatic follow path runs from
`CompositionTarget.Rendering`: an exponential approach with a 60 ms time constant,
frame-rate independent, and the rendering subscription is released on reaching the
bottom, changing session or disposal. With Windows animations off, or on session
open and pill clicks, the view jumps directly instead. Upward wheel, scrollbar drag,
touch pan and Up/PageUp/Home detach follow; clicks and wheel-down at the bottom do
not. Reaching the actual bottom, the new-messages pill, a new turn or a session
open re-enables it. While transcript text is selected, content updates leave the
viewport alone. Load earlier messages and the message rail restore the reading
anchor, and message rail, older-activity paging and history paging keep their
explicit stops. Follow decisions live in the controller and are tested without a
window.
A message a send just added live carries `ChatMessageItem.ArrivesLive`; its container plays one
`UiMotion.Enter` when first realized and clears the flag, so history loads, reconciles and recycled
rows never animate. The approval and question cards enter the same way when they appear. Sidebar
session rows fade hover/press/selection layers over 140 ms instead of swapping brushes. The composer
carries a 1 px hairline that fades to the muted ink while its text box has focus (`ChatView.ComposerFocus.cs`).
Activity row attachment only binds typography, status and live announcements;
it does not fade or translate the row. Visual realization/recycling is not a new
agent event. Activity-row labels prototype a Composition shimmer (CompositionTextShimmer):
a translating CompositionLinearGradientBrush is masked by the label's rendered glyphs
through a CompositionVisualSurface, keeping the existing aurora palette, 0.65 s
period and beam geometry with no UI-thread timer. The legacy 40 ms timer/gradient-brush
path remains the fallback and still drives the thinking preview and session titles;
reduced motion keeps a static ink tint.
The shell renders sidebar sections and persisted workspace pins before Host
startup, independently of session polling. An unchanged poll retains rendered
rows, but rebuilds them if the sidebar has not been populated.
`/sessions` adds `is_agent_running` and `agent_wait`, resolved for the bounded requested
session set through the existing active-session SQLite index, and `last_run_status`
(how the newest run ended: `completed`, `failed`, `cancelled`, `interrupted`, else null). `SessionInfo.SetAgentState`
stores both before notifying, so observers never see a half-updated pair. Working-state
and wait changes notify existing session rows without changing their layout fingerprint. The
sidebar's color wave shares one timer across realized running titles and
releases row subscriptions on recycling/window close; reduced motion uses a
static tint and the Running accessibility label remains available.
Windows animation preference changes are dispatched to the window and refresh
that static/animated state without restarting Ru. Windows builds before 19041
use a one-second preference poll because they lack the change event. Window close
releases both the OS subscription and the fallback timer. Right-side panel
transitions snapshot the presented opacity/translation before stopping a
storyboard, so a visibility reversal retargets from its current frame. Session
reset still cancels transitions and restores the neutral visual state.
`AgentReplyAccumulator` is the view's sole reply-delta deduplication owner;
rebinding the same run preserves delivered-frame and reset identities.
Retries truncate only the failed model step's text, preserving earlier steps;
snapshots carry the reset offset so frozen slices and activity split offsets
discard superseded prose even when reset and replacement deltas coalesce.
Live transcript activity insertion drains both pending deltas and the deferred
paced text render in full before
`AgentLiveSegmentBuilder` freezes text at its received end. Queued earlier
activities are drained before later text is accepted. Frozen slices settle
Markdown once; only the next tail remains live. No line/word heuristic moves
sentence suffixes across activity rows.
Activity grouping computes visibility, folded durations and repeated details
before publishing final values, keeping unchanged rows stable across refreshes.
Activity headers keep short tool context on the same line, with bounded labels
and metadata and ellipsis for overflow. Tooltips retain the full text; expanded
thinking, diffs and terminal output remain separate blocks.
Session reopen and end-of-turn reload share `SessionTranscriptBuilder`, joining
messages and activity replay by the persisted `source_run_id`. A run without a
saved assistant message gets its own bubble after its user turn, never an older
turn's bubble. Replay preserves the saved final answer when payload reads omit
it. Legacy messages without run identities permit ordinal replay only when the
message/run counts match; unbalanced histories retain prose without guessing.
A same-session reload (end of turn, rewind, paging refresh) merges the rebuilt rows
into the bound transcript with `TranscriptReconciler` instead of a reset: a row that
renders the same keeps its instance and container, a locally sent row adopts its
durable identity, the streamed reply keeps its segments when the history holds the
same text, and only changed rows are replaced. At the end of a turn the streamed
text must end with the reply the run persisted (earlier commentary may precede it);
when it does not, because a live frame was lost, the turn is rebuilt from durable
history as reopening the chat would. A reset re-created every container and
painted the transcript's top before its scroll returned. Opening another session still
replaces the list in one reset. The transcript ListView sets
`ShowsScrollingPlaceholders="False"`: with placeholders, a reset prepared empty rows at
the item minimum height and expanded their templates on later frames, so the opened
session grew and jumped under the reader. Lists inside a row use a plain `StackPanel`
rather than a nested virtualizing panel. The side panel and task shelf of the incoming
session are laid out in the dispatcher turn that replaces the rows, so the outgoing rows
never reflow first. The side panel's edit projection waits while that open's outgoing
transcript is still on screen, bound to its open generation: the open clears the
deferral and refreshes the Changes rows once as soon as the incoming transcript is
committed, before the post-history reads (a session switch or deleting the open chat
pays the same deferral). Error and new-session paths settle in the open's finally,
after the incoming panel layout ends. Each side-panel state pass lays the panel out
once; the reserve reflow inside it does not repeat the panel's own state pass. Hiding
fades out first and runs a final state pass when the fade completes.
Persisted transcript rows retain their raw server message index independently
of hidden or synthetic display rows. Rewind uses that index, then reloads only
while the requesting session still owns the view, without restoring live text
removed by the rewind. Before rewinding, the view asks the Host for a file preview.
When the rewound turns changed files, a dialog lists each one (capped at eight lines)
and offers "Rewind chat and files", "Rewind chat only" or Cancel. After a file rewind,
the inline status counts the restored files and names the first one left unchanged
(`RewindFileReport`; [ADR 0059](../adr/0059-session-rewind-restores-files.md)). Synthetic rows cannot be rewind targets. Queued turns
remain queued until the Host's acceptance callback, including pre-accept errors.
The GUI right-side surface keeps its floating session summary and adjacent details
panel; narrow windows temporarily hide it without replacing session mode, active
tab or fullscreen selection. A tab menu opens or reopens every view. Changes joins
replayed message activities with the live run by activity identity; unchanged diff
rows retain expansion state. Visibility storyboards are owned and cancelled when
superseded. Background tasks offer an explicit refresh action and refresh every two
seconds while the surface is visible and the run or a background task is active.
Rebuilt task rows and the card preview replace their bound collections in one reset.
Their optional `command` metadata is bounded
and credential-redacted by the existing terminal redactor before retention; it does
not change execution authority. Each row also offers Log: one bounded page of that
task's retained output through the same `/tasks` command (`read <execution_id>
[offset] [limit]`), the tail page first, with Earlier/Later walking the neighbouring
windows the reply names. That reader is presentation over the command channel, so it
adds no Host route, no Broker path and no output the session did not already receive.
GUI task refreshes bind completion to session
generation, the selected run and newest request. Interactive-terminal output/exit
callbacks carry shell lifetime versions;
workspace replacement and shutdown invalidate queued callbacks. Model selection
settings saves are serialized, skipping superseded queued choices and publishing
only the newest result. These UI ownership guards do not change execution policy.
Reasoning saves likewise serialize writes; the latest edit alone settles the
label, with the last successful write as its failure fallback. Settings preserves
hidden provider fields on load, stacks labels and controls below 840 pixels of
modal width, and confines keyboard navigation to the open modal.
`ProviderKeyProbe` owns each Settings editor's candidate-key generation,
single-flight request and cancellation, independently of WinUI. Key edits,
provider changes and backend replacement invalidate the request; disposal
suppresses both its verdict and retries. The view owns debounce timing and
renders only the current completion. The authenticated Host still validates
and stores the candidate atomically; this coordinator never writes credentials.
The box is trimmed before it is sent. A verified key clears the box. An
unchecked save (`provider_key_unchecked`: the provider cannot tell keys apart
before use) keeps the text in the box and records it as saved, so finishing a
hand-typed key re-saves all of it, Back does not treat the saved text as a
pending edit, and changing provider clears it. `provider_key_malformed` and
`provider_key_too_long` are phrased in the key status. The Custom OpenAI key box
follows the same pattern: the settings autosave never carries the key; a quiet
box saves the URL, then sends the key alone to the checked key route, and Back
flushes a pending key the same way. The custom provider editor saves the
definition, then the key through that route, so a refused key leaves the
definition saved and the editor open. The provider overview words each stored
key from `provider_key_status` (`ProviderKeyStatusText`).
Provider inputs are disabled during Back's save/reload operation, so a late load
cannot overwrite a newly edited value.
The TUI keeps raw Markdown lines until completion and projects semantic
`TranscriptLine`/`TranscriptRun` records directly to Terminal.Gui through
`ITranscriptPresentationWriter`. Row roles are explicit. Markdown previews,
completed lines, reply replacement, activity updates, notices and turn outcomes
do not serialize through ANSI or infer roles from glyphs. Shared Markdown
recognizers and code tokens feed both the direct presentation path and the
sequential text serializer. Preview parsing runs at frame cadence; completed code
lines remain intact for viewport reflow. Plain output commits at newline or Flush.
`TgTranscriptWriter` retains TextWriter/ANSI import adapters for command reports,
diagnostics and existing callers. The native transcript path uses its typed API;
Terminal.Gui owns layout, focus, input, scrolling and drawing. Native tool-row
appearance and the current controls are retained rather than replacing the
whole history with a Markdown view that reparses on every update.
Windows initializes Terminal.Gui's .NET console driver: the 2.5 ANSI reader
decodes each input packet separately and can corrupt split Unicode scalars.
Bracketed paste follows the window's active palette, secret prompt or composer;
other modals cannot mutate the hidden draft. Final prose rows share the same
span decoration path as appended rows. Reply recovery uses the payload's
`assistanttext` kind and `utf8text` encoding rather than inspecting JSON keys.
Headless `run`/`attach` detach at the current durable park boundary with exit 2,
without cancelling the run. Chat `/release` checks session ownership and parked
status before cancelling, and retains its run identity if cancellation fails.
Repeated park guidance remembers at most 64 run reasons and clears on release
or a terminal run event. Explicit OpenAI HTTP 429 quota codes end the run immediately;
ordinary throttles retain bounded retries. Neither path changes pinned selection.
Host single-instance claims bind the physical identity of both data and log
directories, including aliases. Directory handles retain those roots for the
claim lifetime. Each mutex has a dedicated owner thread until disposal, so
async continuations and an exiting caller thread do not abandon ownership.
The shared starter probes an owned descriptor again inside its start gate
before classifying an occupied port as a foreign Host.
Startup is cancellation-scoped, with checks after asynchronous stages before
creating subsequent UI services or timers. Host shutdown remains Host-owned.

### Conversation header

`ChatHeader` is the first row of the chat view's root grid, above the reading column,
side surface and composer. Its left side is a breadcrumb: the workspace folder's name
(full path in the tooltip), then the open session's title, trimmed against the width
the other parts leave. After the title a label names the permission preset with the
Settings names (Plan, Standard, Full Access) and a dot coloured by risk: info, success
and warning. The label is a notice, not a control: the preset changes only in Settings
or the command palette. At the far right, a panel toggle hides or restores the
session's side surface, with the same enabled state as its command-palette action.
Immediately before it, "Working" with a breathing dot shows while a run is live
(the dot holds still when animations are off). Title trimming reserves both action
columns so neither control is displaced by a long session name. The header follows the
transcript's visibility, so the welcome screen has none. The title updates when a
session opens, when the open session is titled by its first prompt, and later when its
one-time AI title replaces the prompt title on the Host (picked up by sidebar polling
and `UpdateSessionTitle`, ADR 0076); the workspace
follows the side surface's workspace and each run's resolved folder; the label follows
`SessionPresetViewModel.Preset`.

### Message rail

`MessageRailControl` sits in `ChatContentGrid` beside, not inside, `ChatListView`, so it
stays put while the transcript scrolls. Its WinUI-independent `MessageRailPresenter`
owns the rolling window, scroll offset, viewport-follow latch, pointer hit testing, tick
placements and preview-card placement; the control only draws those placements and hosts
the card, and `MessageRailPolicy` keeps the pure geometry and preview text. The rail
draws ticks for a rolling window of at most ten messages at the reader's position, at
`MaxPitch` (10 px), spaced by index rather than by row geometry, because the list
virtualizes and unrealized rows have no trustworthy position. A long transcript is never
compressed or grouped: the window
ends at the last visible message, so at the bottom it holds the ten newest messages
and near the top it keeps a full window of the first ten; scrolling up slides it to
older messages. Messages outside the window have no tick until they scroll into view,
and the window shrinks to the host on very short rails. Ticks are shapes on one
hit-test surface inside a clipped viewport as tall as the tick count at the current
pitch (normally 100 px, centred in the rail); the pointer's Y picks the tick under it.
Ticks for the visible message range are brighter, with its last message emphasized
most; hovering lifts the tick under the pointer and tapers its neighbours, through a
composition scale rather than a relayout. The hover card reads the message's current
`Content` when shown, strips Markdown, and never takes hit tests, so it cannot steal
the pointer from the rail. A mouse wheel over the tick window scrolls the rail's own
tick content through history in `WheelStep` (45 px) per 120-unit notch, clamped to
the content range, without moving the transcript; ticks clip at the viewport edges and
an open preview card follows the tick that passes under the pointer. A transcript
viewport change takes the window back: `ViewChanged` calls `FollowViewport` before
refreshing the selection, and `SetViewport` snaps a manually scrolled window to the
new viewport, so the rail still follows ordinary transcript scrolling. A click stops
following output before jumping (the click lands outside the list, so the list's own
input hooks never see it) and settles the jump again after layout.
`MessageRailPolicy.SelectViewport` uses both `FirstVisibleIndex` and
`LastVisibleIndex`. At the actual bottom, including a transcript that fits without
scrolling, it emphasizes the final message; the looser follow-output threshold never
highlights a still-offscreen tail. `LayoutUpdated` refreshes the selection after
opening, resizing or streaming layout changes even without `ViewChanged`; it is
attached only while the rail is visible and both handlers are released when the
rail is hidden or disposed. Unchanged selections do not restyle ticks, and the
existing reduced-motion scale policy is preserved. The rail hides below two messages
or when the host is narrower than the reading column plus both gutters. Messages not
yet paged in from history have no tick until loaded. Scrolling, viewport re-sync, edge
clipping, hover tapering and card clamping are covered directly by
`MessageRailPresenterTests`; the control-layer checks stay on hit-test visibility, wheel
wiring and the outside-the-list placement. The rail is also a tab stop: Up/Down select
a message (Home/End jump to the ends), Enter or Space invokes it, Escape clears the
preview, a focus ring marks focus, and a polite live region announces
"<n> of <count>: <caption>".

## Conversation Session

The conversation and history record owned by the Public Host in the shared
`agent_harness.db` SQLite database (ADR-0013). The
`DELETE /sessions/{sessionId}` route removes the session and its owned Harness
artifacts only when the application envelope returns `status: "ok"`; an HTTP
success status alone is not deletion proof. Deleting the open chat lands on the
new-chat screen; no other chat is opened as its replacement.
The WinUI workspace `+` creates and opens this record immediately. Its empty
row is a UI draft named `New Session`, visible only while open. Leaving without
sending hides the row; the first accepted chat keeps the same session ID and
shows a prompt-derived title until durable history supplies the server title.
Hiding an empty draft asks the Host to delete its record after a short delay, only if it is
still empty (`?if_empty=true`). Because the app is single-instance, the first session listing
also tidies empty GUI sessions created before this app run started (a draft open when the app
closed or crashed); CLI sessions, running or waiting sessions, forks and anything with activity
are left alone. A question row reads "question → answer" once the user has answered.
Replacing an unstarted draft publishes one sidebar render, without an intermediate
empty section. Workspace expansion state survives that render, and unchanged
workspace headers keep their container identity. Sidebar rows have no container
transitions, because recycled rows would fly in from off-screen; changing Windows'
animation preference reconfigures the running indicators. Reconciliation drops
hidden rows before placing visible ones, so a chevron toggle is one bounded
insert/remove pass and never moves unrelated rows.
The create response identifies a known-new session: after the existing detach,
draft-retention and preset-narrowing steps, it paints an empty transcript and
commits the side-panel layout in one dispatcher turn. It skips activation/history,
activity replay, usage and run-adoption reads that only apply to existing sessions.
Creating a chat while already on the chat screen does not replay navigation's
model/catalog refreshes. No previous workspace path is carried into a new
no-project draft. Existing-session replay and latest-open cancellation stay intact.
The GUI's `ChatSessionPresentation` owns the active session identity, asynchronous
open/load cancellation, run-monitor lifetime and once-per-turn completion.
It keeps the latest session click authoritative; WinUI renders the transcript
and retains/restores composer drafts through that owner.
An existing-session open starts its history, run listing and activation together.
The one run listing feeds activity replay, latest-usage restore and run adoption;
adoption reads it again only for a terminal or missing snapshot so a run another
client started while the chat was opening is still adopted. Latest usage is restored
from the trailing 128 durable events of the newest runs, falling back to the complete
event log when the tail has no report. The session-reference title listing loads only
when a persisted user prompt carries an `@session:` mention: on open, on history reload,
and when an older page carrying one is fetched (the composer resolves its own inline
references separately). After the transcript paints, retained steers,
latest usage, stored preset and session advisor are read together, then adoption runs
last because a stale terminal replay can rebuild the transcript.
A refused switch (for example because the draft cannot be retained) leaves the
outgoing workspace request, sidebar selection and sidebar state untouched:
`OpenSessionAsync` reports acceptance, the requested workspace is committed only after
acceptance, and the sidebar adopts the row when `SessionOpened` fires. The command
palette and new-draft paths use the same gate. An image attachment preview re-checks
its session id and open generation after the full-size read and does not open over a
session opened while that read was pending.
New GUI sessions without an explicitly selected workspace request a Host-owned
scratch workspace; backend startup still uses the application root.
Explicit selections, restored sessions and harness workspaces retain their paths.
Different sessions can always run in the same workspace in GUI and CLI; one
session still owns at most one non-terminal run. Workspace coordination uses
shared membership leases with no cap by default; the existing API can set a cap of two
or more, and runnable work beyond a cap waits for a lease.
The v18-to-v29 upgrade converts legacy exclusive/single-slot coordinators in place while
preserving active runs, approvals and workspace trust. Parallel mode cannot be
disabled through workspace policy updates. Sessions share real files: this is
not a worktree sandbox or automatic conflict merge. Existing file hash checks,
external-change detection and per-session execution permissions still apply.
The session listing adds `is_agent_running` from a bounded active-run query.
Created, history-waiting, running and waiting-for-subagents states animate their
sidebar title; terminal and user/approval/trust/reconciliation waits do not. The same read names a wait on the
user as `agent_wait`, null otherwise: `approval`, `workspace_trust`, `question` (a
`WaitingUser` run whose newest event is `input.requested`, read through the
`(run_id, sequence DESC)` index) or `user` (the budget and transient-provider waits that
share that state). The row shows a static warning dot with the status "Needs approval",
"Needs folder trust", "Has a question" or "Waiting for you" in its accessible item status
and tooltip. The existing three-second
poll updates this flag independently of row layout. Visible title waves share
one timer and private cached brushes; unload/close stops them, and Windows
reduced motion uses a static tint with the same accessible Running label.
When a group's default five-row cap would hide the active session or a session
that is running or waiting for the user/subagents, the group shows all its rows
so a background run keeps its wave or warning mark while another chat is used.
The Files tree hides installer-owned payload using `ru-install.json` and
`ru-files.lst`, including payload-only subfolders. Unknown files and mixed folders
remain visible; unreadable or missing inventories leave files visible. This is
presentation filtering, not execution permission or filesystem confinement.
Files also separates sensitive names (`.ssh`, `secrets`, `credentials`, `.env*`,
`.npmrc`, `.netrc`, `id_rsa`, `id_ed25519`), which stay hidden from the tree and
un-previewable, from generated/build directories (`.git`, `.ru`, `.venv`, `venv`,
`node_modules`, `bin`, `obj`, `artifacts`, `target`, `dist`, `build`, `coverage`,
`.cache`), which stay hidden from the tree but remain previewable; `packages/` is
normal source.
During history I/O the outgoing transcript stays intact; replacement happens as
one collection reset without row entrance/exit transitions. Sends and rewind
wait until the current session load finishes.
Opening history completes its initial layout and positions the last row in the
replacement dispatcher turn. The last row stays anchored as virtualized heights
settle; reader scroll input releases that anchor and preserves manual navigation.
Follow uses the final row's measured geometry on layout updates, including nested
activity replay. Automatic scrolls are unanimated; manual reading near the end
does not resume follow until the viewport reaches the actual bottom.
Leaving a session detaches the GUI feed without cancelling its Host-owned run;
reopening adopts the newest non-terminal run. Only explicit Stop cancels work.
An in-flight create must acknowledge before detachment; an unknown outcome keeps
its request identity and requires reconciliation before switching.
Persisted GUI rows retain the Host's raw message index for rewind independently
of hidden history or synthetic activity rows. A rewind result may update only
the session that requested it; queued prompts remain local until Host acceptance.
Sidebar placement is separate UI state: app-root sessions default to Recents;
manual grouping/reordering survives refresh and restart but never changes the
Conversation Session's actual working directory or execution permissions.
_Avoid_: treating an HTTP 200 response as a successful delete

## Turn change summary

`TurnChangesProjection` builds a snapshot from one settled assistant message's
edit activities. The latest activity identity wins before filtering; only
completed edits with a file path count. A file whose latest recorded edit in the
turn is a deletion is not a changed file and is omitted. Paths group
case-insensitively with slash
normalization, without filesystem access or authority resolution. Counts sum
recorded edit operations using 64-bit totals, not a net Git diff; missing or
invalid counts display `—` rather than a false zero. Each file keeps its own
totals and edit identities; opening it shows one comparison between that file's
oldest and newest recorded version instead of a per-edit log.

`TurnChangesSummaryControl` sits after the reply text in the assistant template.
It hides while streaming or without edits, shows four files initially and expands
into a height-bounded, virtualized list. Its compact header places line totals
beside the wrapping title, with a 28px icon, a subdued outline and 32px file rows.
It observes message/collection changes
while loaded and item updates only once settled; unloading releases subscriptions.
The existing run-owned transcript replay restores old turns without adopting the
next run's edits. The session-wide Changes tab keeps its independent projection:
`ChangesTabProjection` lists completed edits only (failed, denied, waiting and
running edits changed nothing and are not listed or counted), one row per file,
most recently edited file first. A file whose latest recorded edit is a deletion
is omitted from the rows and the totals; a later write or restore brings it back.
The projection reports the true changed-file count and keeps a default 100-row view:
when more files changed, the header reads "Showing X of N files" and a Show all
action lifts the cap for that session view, while the card uses the true total.
Rows group by the edit's `relative_path`; an edit
made through an absolute path carries only its basename and joins the one relative
path with that name when exactly one exists, otherwise it groups by name alone. A row carries the newest recorded edit's
line counts (`—` when none reported one), shows "N edits" when there are several, and expands
to that edit's hunk, which draws its own unified-diff header — so the number beside a file
describes the block under it. Opening a row lets the view read the file
(`FilePreviewSource`, so the workspace, reparse-point and hidden-name checks apply) and the
hunk is drawn over it: the edit in place, the surrounding lines as context, and a file longer
than 400 lines keeps a 40-line window with "… N lines" markers. A file that is gone, binary,
oversized, or that no longer contains the recorded fragment keeps the fragment alone
(`DiffEngine.Locate` decides). The session totals are the sum of those hunks. A file with no
recorded text before/after has nothing to expand and keeps the counts its tool reported. Up to
25 edit identities per row are retained for reveal and navigation. A row shows its folder under the name, and its menu opens a preview,
reveals the file in File Explorer or copies its path; preview and reveal resolve the
relative path against the session workspace and refuse anything outside it, so a
bare basename never opens a file. Agent scratch files (`.tmp*`, `tmp_*`, `_tmp*`,
`~$*`, `.bak`, `.orig`, `.rej`, `.swp`, `.tmp`) are hidden behind a header toggle
and dimmed when shown; totals still count them. The header carries the file count
instead of repeating the tab's name. Edit and write line counts
count lines, not line breaks, so a one-line edit reads `+1 −1` instead of `+0 −0`.

The session-wide Changes list is a virtualizing ListView: the tab's default 100-row
view is realized as the panel scrolls rather than all at once when the panel first
opens, a row creates its edit preview only while expanded (collapsed rows build no
diff, syntax runs or line visuals), and recycled containers reset their hover and
actions state. Revealing a row off screen measures the list first, then scrolls it
into place.

Every tab chip shares one shape. The active chip shows its label and close button,
and a hovered chip shows its close button too. The mouse wheel over the strip
scrolls it sideways, since the strip hides its scrollbar to stay one line tall.

File clicks and View changes raise a navigation request to the owning chat view.
The view validates the current session/message and opens the existing right-panel
Changes tab. There is no separate turn reader, file picker or back navigation.
Clicking a file scrolls to the row holding its latest recorded edit in
the normal session list and expands it when it has a text comparison. An older selected edit's file can replace the oldest
visible row within the 100-row cap, and the edit itself stays within its row's
25-edit cap; session totals are the sum of the hunks the rows draw. Live refreshes retain expanded
diffs. Explicit turn navigation opens an overlay on narrow windows instead of
suppressing the panel. Session reset or tab closure clears the navigation target.
It uses recorded data only, with no file writes, new endpoint or permission changes.

## Session Side Surface

The WinUI floating summary card and adjacent details panel share session Changes
and background-task data. Changes includes replayed and live edits once per
activity identity; it is an edit history, not a Git working-tree diff. The Tasks
tab lists the session's background terminal tasks, distinct from the todo plan.
Panel mode, active tab and
fullscreen selection survive temporary hiding on narrow windows. The interactive
terminal is one user-owned shell that follows the selected workspace, restarting
on a workspace change; background refreshes do not take input focus.
The summary card previews at most three background tasks, prioritizing running
ones, with an explicit action for the complete list. Files and Terminal open from
the panel's views menu rather than separate summary-card shortcuts.
Its change count names recorded edits, not unique files: activities carry safe
basenames, which cannot distinguish identically named files in different folders.
The selected panel tab retains its label and close action; inactive tabs keep their
icons, tooltips and accessible names. The views menu opens every tab. Ctrl+Tab and
Ctrl+Shift+Tab cycle, and Ctrl+W closes, while focus is within the tab strip only;
terminal and document keyboard commands keep their own scope. Visibility and body
transitions have separate cancellation owners, restore opacity on completion or
unload, and respect Windows animation settings.
Tab drags observe handled pointer events and release the label button's capture
before the chip captures the gesture; an ordinary click keeps its normal action.
Files refresh keeps the current rows visible but disables tree interaction while
reading. `FileTreeSnapshotLoader` revisits only expanded branches within the 4,096-row
bound and existing directory filters, and lists at most 1,024 entries per directory;
truncation is reported instead of silently dropping rows. A failed same-workspace refresh retains the
last listing with retry guidance; switching workspace clears it immediately.
Individual branch reads check both refresh generation and expansion version, so a
collapse/reopen cannot insert an older result. Status messages occupy a separate row
from the tree. An unreadable branch retains one collapsible error note rather than
appending another on every retry. Background-task refresh has a busy indicator; Stop disables that
task's action until the command settles, and duplicate in-flight stops are ignored.
`BackgroundTaskObservation` retains last known task identities through read
failures, labels them stale and retries at 4/8/16/30-second intervals while the
surface remains visible. An authoritative successful response resets the delay
and can establish an empty list; a root/session change drops the old observation.
An explicit `broker_gateway_unavailable` response retains uncertainty without
promising endless retries for a completed run; with no live run and no known task the
card says "Tasks appear here while a run is active." instead of an unavailable notice,
and the Subagents row is only its label until there is a subagent or something to report. Running turns or last-known running
tasks still trigger polling; unavailable data is never presented as an empty list.
The subagent observer publishes freshness changes even when snapshot identity is
unchanged. The summary card and narrow-window peek name how many children need attention
(`1 needs attention`, `2 need attention`) but never a total or running count. The card
lists every subagent by task with its state mark (needing attention, then working, then
finished), and each row opens that subagent's detail in the panel; no snapshot-size cap
drops older rows. The card and the narrow-window peek share one notice for attention, a
failed refresh, preparations and unavailable attempts. A child waiting on the main agent
for a tool approval shows the read-only approval cause (tool id and a bounded arguments
preview) on its row and detail; no approval control is added. Each row of the reader's list marks its state with a glyph
(a stopped task never takes the done check), puts the duration at the top right and
starts its second line with any status the section heading does not already say; a
finished child reads as done, with no "result ready" mark or notification (ADR 0045, amended). Empty sections are hidden. The resize grip exposes a RangeValue
automation peer and arrow/Home/End keys; capture loss, cancellation, hiding and
unload end the pointer sequence and commit its last clamped width.
A subagent's detail view reads like the main chat. `SubagentTranscript` projects the
viewed attempt into two observed `ChatMessageItem`s: the delegated brief (`task`) as the
user's message, omitted when the attempt has none, and the child run's replay as the reply,
built with `AgentActivityItem`, `AgentActivityGrouper` and `AgentReplaySegmentBuilder` like a
reopened turn. `ChatView` hands its `ChatTemplateSelector` to the panel, so Thinking rows,
tool headlines, the Working/Worked header and the answer use the transcript's own templates.
The replay is re-read on the panel's 2-second tick while the attempt runs through the
creating root's read-only attempt activity route (the context meter reads the matching
attempt context route), never the generic run routes that refuse internal child runs; each
activity id keeps one item updated in place and segments are merged, so expanded rows
survive a read. A pending next-attempt model choice shows a visible `Next run` caption
beside the model and reasoning pickers.
Observed rows offer Copy but not Rewind, claim no turn changes and take the panel's width.
The integration status sits in a bar under the conversation, hidden until a result exists
(there is no change-review control: integrating is the main agent's); a single published
result shows a quiet `Result N` label and the version picker appears only with several results.
A completed result's text is the reply's last words and is drawn only when the replay has
none; a failed or cancelled result's Host-written text is always drawn below the reply.

The subagent composer is always interactive: it carries an editable follow-up TextBox and
**Send follow-up** button (queues a durable user follow-up; clears only on acceptance; note
"Follow-up queued. The subagent reads it at its next step."). The follow-up box stays enabled
for every child state — a follow-up revives a stopped or canceled child and attempts are not
capped — and a refused follow-up keeps its named reason visible in fixed copy. There are no
Interrupt turn or Stop buttons; the HTTP cancel and interrupt routes remain API/main-agent
actions only. No child approval or apply control is added. A child working directly in the
parent workspace shows `shared workspace` next to its role label and **Shared workspace** in
its run details.

The side-panel list view also hosts the read-only **Shared work** board
(`SubagentTreeView.Tasks.cs`, `SubagentTaskPresentation`): task subject, status, owner,
Ready, Blocked by, write scopes, overlap warnings and local Created/Updated/Completed
timestamps, with no claim, edit, complete or delete control. It pages
`GET /agent/v1/runs/{runId}/subagents/tasks` at 100 per page for at most three pages (the
256-task cap); a failed read shows an inline panel failure without failing the subagent
refresh. The board is advisory to the subagent snapshot and never mutates a task.

_Avoid_: treating the background-task list as the agent's todo plan

## File preview

Clicking a file in Files opens the Preview tab. Folders retain their lazy tree
behavior. Preview is user-initiated presentation, not a model tool or a second
Broker execution path. It adds no Host route, grant or upload service. The
preview closes on file/session/workspace changes and app shutdown; switching
tabs or collapsing hides the surface. Narrow windows use the reader overlay.

`FilePreviewSource` opens only a bounded file beneath the selected workspace,
rejects hidden credential-name paths and reparse points, checks the opened
handle's final path, and holds a read-only handle without write/delete sharing.
Documents, PDFs and images have a 64 MiB input cap; text/Markdown have a 1 MiB
cap. HTML is source text, never active browser content. An SVG is read as text
under the same cap and checks, then shown as a picture drawn by the sandboxed
renderer (ADR 0057): its scripts, embedded HTML, event handlers and outside
references are removed, it reaches the renderer's canvas as an `<img>`, where it can
run no script and load nothing, and a Source/Picture header toggle shows its text;
when the renderer cannot draw it, the source shows. Which files
count as source text is not a second list: `IsTextual` asks
`CodeHighlighter.KnownExtensions` through `LanguageForFile`, so a language the
highlighter colors can never be refused by the preview, and adds prose
extensions (`.txt`, `.csv`, `.log`) and well-known bare names (`Dockerfile`,
`Makefile`, `.gitignore`, `go.mod`, …). Unsupported formats are refused rather
than opened as executable content.

`DocumentPreviewControl` cancels superseded reads and owns the current result.
Windows.Data.Pdf rasterizes one selected page at a time, at most 1600×2400
pixels; page controls and scroll/zoom remain in the panel. A paged document
also takes a typed page number: the page box commits on Enter or focus loss and
snaps a rejected value back to the page being shown, so it never disagrees with
the rendered page. Images and PDF pages carry −/%/+ zoom on a toolbar row; the
header's Fit returns zoom to 100% and the start of the file for every
non-Office preview. Image decoding refuses inputs above 40 megapixels and limits
decode width. Markdown uses the existing native presentation stack. Other text
shows in a flat code view: no card, border or rounding, so the pane reads as an
editor rather than a floating document. A fixed line-number gutter, muted and
right-aligned, sits beside unwrapped lines that scroll sideways, colored by
`CodeHighlighter` from the file's extension (`CodePreviewModel`; above 400,000
characters the text stays plain). A hairline under the header is the only
division the pane draws. The code pane scrolls in its own scrollers: the gutter
follows the code's vertical offset in a second, bar-less scroller whose viewport
is trimmed by the height of the code's horizontal bar. That keeps the horizontal
bar at the bottom edge of the pane, where it used to shorten the code column and
hide the last line behind it. A wheel over the gutter moves the code.

The header names the file, then describes it: for code the language and line
count, images their dimensions, PDFs their page count, and always the size and
how long ago the file changed. Those facts come from `FilePreviewSource.Describe`
reading the same handle the bytes came from, so the header cannot describe a
different file than the one shown, and `PreviewDetail` formats them without a
window. Copy path and Reveal in File Explorer sit beside reload; reveal goes
through `ExplorerReveal`, the helper the Changes tab also uses, so a workspace
path is resolved in one place.

`CodeTheme` is the one code palette for chat code blocks, edit diffs and the file
preview: keywords, strings, comments (italic), numbers, calls and capitalized type
names each take a theme color. `CodeHighlighter` covers C#, Python, PowerShell,
JSON, XML/XAML/HTML, SQL, shell, YAML, diff, JavaScript/TypeScript, the C family,
Java/Kotlin, Go, Rust, TOML/INI and CSS; other files stay plain. Edit diffs
(`FileEditPreviewControl`) color each line from its own side of the edit, show a
+/− marker, and tint every changed line — a new file included; only unchanged
lines stay plain. Inside a changed line the words that changed take a deeper tint
of the same hue (`IntraLineDiff`, drawn with a `TextHighlighter` over the syntax
runs): a removed run and the added run after it pair line by line, and each pair is
compared word by word. A pair stays whole-line only when a line exceeds 1,000
characters, when less than 40% of its visible text is shared, or when a line has no
partner. The chat's edit rows and the Changes tab share this control; the subagent
panel's patch view keeps its own line diff. Each block prints its own unified-diff header
(`DiffEngine.Header`, e.g. `@@ -42,3 +42,4 @@`) instead of a caption beside it,
so it reads the way `git diff` and the other coding agents print a change. The
diff is a flat code surface, not a card — no border and no rounding — and it
reads like the Preview tab: one source line per row, scrolled sideways when it is
wider than the panel, with the horizontal bar under the block instead of inside a
card.

Office-like documents use the extension's registered Windows preview handler
through `CLSCTX_LOCAL_SERVER`, never an in-process handler DLL or Office editing
automation. COM calls run on a dedicated pumping STA and opening has a 15-second
UI wait bound. The Windows/Office renderer remains an optional installed
component; Ru does not install it or kill a user's Office processes. A stalled
renderer can delay its STA cleanup, but it does not block the WinUI dispatcher.
The worker bounds queued work; a timeout disables further Office opens with
explicit restart feedback, while other preview types remain usable. Non-ZIP
OOXML files, packages with missing required parts or over 8192 entries are
rejected before invoking Office. Cleanup retains queue
admission. A Focus preview action enters the installed document control; native
images/PDFs have a Fit action in addition to page navigation and scroll/zoom.
An owned borderless native host tracks the preview rectangle and hides for
inactive tabs, closed surfaces, other foreground apps, XAML menus/dialogs and
the prompt slot above the composer. It has its own DWM surface because
PowerPoint's DirectComposition rendering does not paint correctly in a child
of WinUI's no-redirection HWND. A cached 100 ms visibility observer runs only
while an Office surface is selected; it restores the preview after popup closure
even when XAML layout does not change. Showing and positioning never activate
the host or raise the main window. Tab/Escape from the handler returns focus
to the preview header.
Ordinary tooltips do not blank the document surface.
Renderer availability and fidelity depend on the installed handler. These
presentation bounds do not claim OS-level confinement of third-party renderers.
See [ADR 0024](../adr/0024-local-document-preview.md).


### Run and update lifecycle owners

`AgentRunController` exposes the existing run API, with lifecycle, feed and
approval/input responsibilities in focused files. `AgentRunFeedState` owns
stream deduplication, terminal status and lifetime drop counters; changing run
ownership resets feed identity without losing controller-lifetime counters.
`UpdateAvailabilityMonitor` owns immediate/periodic update checks, a bounded
request deadline, single-flight execution and cancellation. A callback that
ignores cancellation retains its flight slot until it exits; stopping the view
never waits indefinitely for it. Expected and unexpected errors reach the view's
reporter. Behavioral tests cover timing, stop, ignored cancellation and retries;
source checks retain UI wiring rather than implementation statement spelling.
