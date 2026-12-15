import { type MarkdownRenderable, SyntaxStyle, getTreeSitterClient } from "@opentui/core"
import { useKeyboard, useRenderer, useTerminalDimensions } from "@opentui/react"
import { basename } from "node:path"
import type { KeyBinding, ScrollBoxRenderable, TextareaRenderable } from "@opentui/core"
import { createContext, useContext, useEffect, useMemo, useRef, useState, useSyncExternalStore } from "react"
import type { Activity, ChatController, ChatState, Entry, Subagent } from "./chat"
import { groupLooks, hideBarePlans } from "./activity"
import { decodeEditPreview, lineDiff } from "./diff"
import { highlightLines, type Kind, simpleLines, treeSitterType } from "./highlight"
import { type PickItem, PickerPanel } from "./panel"
import { type PanelKind, panelFor } from "./panels"
import { type ProviderStep, ProviderStepPanel, stepFor } from "./provider"
import { expandPastes, foldRows, imageLabel, imagePathOf, imagesIn, isLargePaste, MAX_IMAGES, pasteLabel } from "./paste"
import { type SettingsKind, type SettingsNext, type SettingsStep, SettingsInput } from "./settings"
import type { ProviderItem } from "./chat"
import { S } from "./strings"
import { BAR, SPINNER, T, fmtDuration, fmtTokens, humanize, subscribeTheme, themeName } from "./theme"

const treeSitter = getTreeSitterClient()

// enter sends; ctrl+j, alt+enter and (where the terminal reports it) shift+enter
// start a new line. ConPTY drops shift from enter, hence ctrl+j.
const COMPOSER_KEYS: KeyBinding[] = [
  { name: "return", action: "submit" },
  { name: "kpenter", action: "submit" },
  { name: "linefeed", action: "newline" },
  { name: "return", shift: true, action: "newline" },
  { name: "return", meta: true, action: "newline" },
]
const COMPOSER_MAX_LINES = 6

// --- hooks -------------------------------------------------------------------

function useChat(chat: ChatController): ChatState {
  const [state, setState] = useState(chat.state)
  useEffect(() => {
    const off = chat.subscribe(setState)
    return () => void off()
  }, [chat])
  return state
}

/** A ticking clock while something is live; frozen otherwise. */
function useTick(active: boolean, ms = 80) {
  const [tick, setTick] = useState(0)
  useEffect(() => {
    if (!active) return
    const t = setInterval(() => setTick((n) => n + 1), ms)
    return () => clearInterval(t)
  }, [active, ms])
  return tick
}

// --- app ---------------------------------------------------------------------

/**
 * The terminal's width, read once by App: every row reading it itself adds a resize
 * listener, and a long transcript passes the renderer's listener limit.
 */
const WidthContext = createContext(80)

export function App({ chat, onExit }: { chat: ChatController; onExit: () => void }) {
  const state = useChat(chat)
  const renderer = useRenderer()
  const { width, height } = useTerminalDimensions()
  const [inputKey, setInputKey] = useState(0) // remounting resets the composer to `draft`
  const [draft, setDraft] = useState("")
  const composer = useRef<TextareaRenderable>(null)
  const draftRef = useRef("") // the draft as of the last change, ahead of renders
  const transcript = useRef<ScrollBoxRenderable>(null)
  // ctrl+c clears a draft; on an empty one it arms, and a second press quits.
  const [quitArmed, setQuitArmed] = useState(false)
  useEffect(() => {
    if (!quitArmed) return
    const t = setTimeout(() => setQuitArmed(false), 2000)
    return () => clearTimeout(t)
  }, [quitArmed])
  const [slashIndex, setSlashIndex] = useState(0)
  const [panel, setPanel] = useState<PanelKind | null>(null)
  // Thinking and tool rows opened with a click; the rest stay one line.
  const [openRows, setOpenRows] = useState<ReadonlySet<number>>(new Set())
  const loadSubagent = (agentId: string) => void chat.loadSubagentResult(agentId)
  const toggleRow = (id: number) => {
    const opening = !openRows.has(id)
    setOpenRows((s) => {
      const next = new Set(s)
      if (opening) next.add(id)
      else next.delete(id)
      return next
    })
    if (opening) void chat.loadThinking(id)
  }
  // After a provider row: its key prompt or browser sign-in, shown in the panel's place.
  const [providerStep, setProviderStep] = useState<ProviderStep | null>(null)
  const [settingsStep, setSettingsStep] = useState<SettingsStep | null>(null)
  // Large pastes the composer shows as labels, by label number, until the prompt is sent.
  const pastes = useRef(new Map<number, string>())
  /**
   * Image label number to the file it stands for. Numbers never repeat in a run of the app,
   * so a prompt recalled from history cannot point its old label at a newer image.
   */
  const images = useRef(new Map<number, string>())
  const imageSeq = useRef(0)
  // A remount reloads the provider list after a step is cancelled.
  const [panelLoad, setPanelLoad] = useState(0)
  // The backend /provider just chose: the model panel then lists its models alone.
  const [modelScope, setModelScope] = useState<string | undefined>(undefined)
  // Read by late callbacks: a provider chosen while an approval came up opens nothing.
  const phaseRef = useRef(state.phase)
  phaseRef.current = state.phase
  const openModelsFor = (choice: string) => {
    if (phaseRef.current !== "idle" && phaseRef.current !== "running") return
    setModelScope(choice)
    setPanel("model")
  }
  // The highlighted button of the approval or trust card.
  const [choice, setChoice] = useState(0)
  // Earlier prompts of this transcript, newest last; -1 means the live draft.
  const [historyAt, setHistoryAt] = useState(-1)
  const history = state.entries.filter((e) => e.role === "user").map((e) => e.text)
  const panelSpec = useMemo(() => (panel ? panelFor(panel, chat, panel === "model" ? modelScope : undefined) : null), [panel, chat, modelScope])
  // Suggestions show while the draft is a bare command word.
  const slash = /^\/[^\s]*$/.test(draft) ? S.commands.filter(([name]) => name.startsWith(draft.toLowerCase())) : []
  const slashOpen = slash.length > 0 && !panel
  const slashPick = slash[Math.min(slashIndex, slash.length - 1)]
  // Keys can land before the next render: the highlighted row is kept here too.
  const slashIndexRef = useRef(0)
  slashIndexRef.current = slashIndex

  /** The command the list highlights for this text, read from the text itself, not the last render. */
  const slashChoice = (text: string) => {
    if (!/^\/[^\s]*$/.test(text)) return undefined
    const matches = S.commands.filter(([name]) => name.startsWith(text.toLowerCase()))
    return matches[Math.min(slashIndexRef.current, matches.length - 1)]?.[0]
  }

  const resetDraft = (text = "", fromHistory = -1) => {
    if (!text) {
      pastes.current.clear()
      images.current.clear()
    }
    draftRef.current = text
    setDraft(text)
    setSlashIndex(0)
    slashIndexRef.current = 0
    setHistoryAt(fromHistory)
    setInputKey((k) => k + 1)
  }

  const attachImage = (path: string, name: string) => {
    // Refused here, not at send, where the prompt would already have left the composer.
    if (imagesIn(draftRef.current, images.current).length >= MAX_IMAGES) return chat.note(S.notes.tooManyImages(MAX_IMAGES))
    const id = ++imageSeq.current
    images.current.set(id, path)
    composer.current?.insertText(imageLabel(id, name))
  }

  const runCommand = (line: string) => {
    const name = line.trim().split(/\s+/)[0].toLowerCase()
    const known = S.commands.find(([n]) => n === name)?.[0] ?? slashChoice(line)
    // An unknown command keeps its text, so a typo can be fixed.
    if (!known) return chat.note(S.notes.unknownCommand(name))
    resetDraft()
    const needs = { "/model": "model.list", "/provider": "provider.list", "/reasoning": "reasoning.get", "/sessions": "session.get", "/settings": "settings.get" }[known]
    if (needs && !chat.supports(needs)) return chat.note(S.notes.unsupported(known))
    if (known === "/sessions" && state.phase !== "idle") return chat.note(S.notes.sessionsWhileRunning)
    if (known === "/new") return void (chat.newSession() || chat.note(S.notes.newWhileRunning))
    setModelScope(undefined)
    setPanel(known.slice(1) as PanelKind)
  }

  /** Reopens the settings list, read afresh, so it shows what was just saved. */
  const backToSettings = () => {
    setSettingsStep(null)
    setPanel("settings")
    setPanelLoad((n) => n + 1)
  }
  /** A settings pick opens the setting's list, a card to type into, or saves and goes back. */
  const pickSetting = (item: PickItem) => {
    if (!panelSpec) return
    const next = Promise.resolve(panelSpec.pick(item) as SettingsNext | Promise<SettingsNext>)
    // The list closes while a save is on its way, so a second enter cannot send it twice.
    setPanel(null)
    void next.then(
      (to) => {
        if (phaseRef.current !== "idle" && phaseRef.current !== "running") return
        if (typeof to === "string") {
          setPanel(to as SettingsKind)
          setPanelLoad((n) => n + 1)
        } else if (to) setSettingsStep(to)
        else backToSettings()
      },
      () => backToSettings(),
    )
  }

  // A remounted composer starts with its cursor after the text it was given.
  useEffect(() => {
    composer.current?.gotoBufferEnd()
  }, [inputKey])

  // An approval or trust question takes the bottom area over from a panel.
  useEffect(() => {
    if (state.phase === "approval" || state.phase === "trust" || state.phase === "closed") {
      setPanel(null)
      setProviderStep(null)
      setSettingsStep(null)
    }
    // A stray enter must not grant anything: the cards start on deny / don't trust.
    setChoice(state.phase === "approval" ? 2 : 1)
  }, [state.phase])
  // The followed root's children that still work: the strip over the composer names them.
  const working = Object.values(state.subagents ?? {}).filter(
    (s) => s.rootRunId === state.subagentRoot && (s.phase === "running" || s.phase === "waiting"),
  )
  const live = state.phase === "running" || state.phase === "connecting" || hasLiveRow(state) || working.length > 0
  const tick = useTick(live)

  // A theme change rewrites T; this re-renders everything that reads it.
  const theme = useSyncExternalStore(subscribeTheme, themeName)
  const syntax = useMemo(
    () =>
      SyntaxStyle.fromStyles(
        {
          default: { fg: T.text },
          "markup.heading": { fg: T.accent, bold: true },
          "markup.heading.1": { fg: T.accent, bold: true, underline: true },
          "markup.heading.2": { fg: T.accent, bold: true },
          "markup.heading.3": { fg: T.bright, bold: true },
          "markup.heading.4": { fg: T.bright, bold: true },
          "markup.raw.block": { fg: T.text },
          "markup.strong": { fg: T.bright, bold: true },
          "markup.italic": { italic: true },
          "markup.raw": { fg: T.cyan, bg: T.raised },
          "markup.link.label": { fg: T.cyan },
          "markup.link.url": { fg: T.cyan, underline: true },
          "markup.list": { fg: T.violet },
          "markup.quote": { fg: T.muted, italic: true },
          keyword: { fg: T.violet },
          string: { fg: T.string },
          comment: { fg: T.faint, italic: true },
          function: { fg: T.cyan },
          type: { fg: T.cyan },
          number: { fg: T.warn },
          operator: { fg: T.muted },
          "keyword.operator": { fg: T.violet },
          "keyword.import": { fg: T.violet },
          "keyword.type": { fg: T.violet },
          "function.call": { fg: T.cyan },
          "function.method": { fg: T.cyan },
          "function.method.call": { fg: T.cyan },
          "function.builtin": { fg: T.cyan },
          "type.builtin": { fg: T.cyan },
          constant: { fg: T.warn },
          "variable.parameter": { fg: T.param },
          "variable.member": { fg: T.text },
          "punctuation.bracket": { fg: T.muted },
          "punctuation.delimiter": { fg: T.muted },
          "punctuation.special": { fg: T.faint },
          "string.escape": { fg: T.cyan },
        },
        renderer.nativeScene,
      ),
    [renderer, theme],
  )

  useKeyboard((key) => {
    if (key.ctrl && key.name === "c") {
      key.preventDefault()
      if (quitArmed) return onExit()
      if (!panel && draftRef.current !== "") return resetDraft()
      return setQuitArmed(true)
    }
    if (quitArmed) setQuitArmed(false)
    // The transcript scrolls by page from anywhere, panels included.
    const box = transcript.current
    if (box && (key.name === "pageup" || key.name === "pagedown") && !panel) {
      key.preventDefault()
      const page = Math.max(3, height - 12)
      box.scrollTop = box.scrollTop + (key.name === "pageup" ? -page : page)
      return
    }
    if (box && key.ctrl && (key.name === "home" || key.name === "end")) {
      key.preventDefault()
      box.scrollTop = key.name === "home" ? 0 : box.scrollHeight
      return
    }
    // An open panel owns every other key.
    if (panel) return
    if (state.phase === "approval") {
      const decisions = ["allow_once", "allow_session_directory", "deny"] as const
      if (key.name === "left" || key.name === "up") setChoice((c) => (c + 2) % 3)
      else if (key.name === "right" || key.name === "down") setChoice((c) => (c + 1) % 3)
      else if (key.name === "return") void chat.decideApproval(decisions[choice])
      else if (key.name === "1") void chat.decideApproval("allow_once")
      else if (key.name === "2") void chat.decideApproval("allow_session_directory")
      else if (key.name === "3") void chat.decideApproval("deny")
      // Without an approval id the decision cannot be sent; esc still ends the run.
      else if (key.name === "escape")
        void (state.approval?.approvalId ? chat.decideApproval("deny") : chat.cancel())
      return
    }
    if (state.phase === "trust") {
      if (["left", "right", "up", "down"].includes(key.name)) setChoice((c) => 1 - c)
      else if (key.name === "return") void chat.decideTrust(choice === 0)
      else if (key.name === "y") void chat.decideTrust(true)
      else if (key.name === "n" || key.name === "escape") void chat.decideTrust(false)
      return
    }
    // ctrl+v reaches here only when the terminal sends it as a key; Windows Terminal pastes
    // text itself and sends nothing for an image, so alt+v reads the clipboard image.
    if (key.name === "v" && (key.meta || key.ctrl) && (state.phase === "idle" || state.phase === "running")) {
      key.preventDefault()
      void chat.image().then((found) => found && attachImage(found.path, found.name))
      return
    }
    const consume = () => key.preventDefault()
    if (slashOpen && ["up", "down", "tab", "escape"].includes(key.name)) consume()
    if (slashOpen) {
      const step = (d: number) => {
        const next = (Math.min(slashIndexRef.current, slash.length - 1) + d + slash.length) % slash.length
        slashIndexRef.current = next
        setSlashIndex(next)
      }
      if (key.name === "up") step(-1)
      else if (key.name === "down") step(1)
      else if (key.name === "tab") resetDraft(slashPick[0])
      else if (key.name === "escape") resetDraft()
      return
    }
    if ((key.name === "up" || key.name === "down") && history.length > 0 && !draft.includes("\n")) {
      // Only an empty draft or one already taken from history is replaced.
      if (historyAt < 0 && draft !== "") return
      consume()
      const from = historyAt < 0 ? history.length : historyAt
      const next = key.name === "up" ? Math.max(0, from - 1) : from + 1
      if (next >= history.length) resetDraft()
      else resetDraft(history[next], next)
      return
    }
    if (key.name === "escape") void chat.cancel()
    else if (key.name === "tab") {
      consume()
      chat.cyclePreset()
    }
    else if (key.ctrl && key.name === "n") chat.newSession()
  })

  // Only the newest plan shows its items; earlier ones keep their one-line count.
  const latestPlan = [...state.entries].reverse().find((e) => e.act?.todos)?.id
  const shown = useMemo(() => groupLooks(hideBarePlans(state.entries)), [state.entries])
  const inputFocused = !panel && (state.phase === "idle" || state.phase === "running")
  const narrow = width < 80
  // Before the first message the composer sits in the middle, under the title.
  const home = state.entries.length === 0

  return (
    <WidthContext.Provider value={width}>
      <box flexDirection="column" width="100%" height="100%" backgroundColor={T.bg}>
        {/* The welcome screen carries its own title; the header appears with the first message. */}
        {state.entries.length > 0 && <Header state={state} workspace={chat.workspace} narrow={narrow} />}

        {home ? (
          <Welcome workspace={chat.workspace} />
        ) : (
          <scrollbox ref={transcript} flexGrow={1} stickyScroll stickyStart="bottom" paddingLeft={2} paddingRight={2} paddingTop={1}>
            {shown.map((e, i) => (
              <Row
                key={e.id}
                entry={e}
                prev={shown[i - 1]}
                syntax={syntax}
                tick={tick}
                latestPlan={e.id === latestPlan}
                open={openRows.has(e.id)}
                onToggle={toggleRow}
                subagent={e.agentId ? state.subagents?.[e.agentId] : undefined}
                loadSubagent={loadSubagent}
              />
            ))}
          </scrollbox>
        )}

        {/* One composer in one place in the tree, so moving it off the home screen keeps it. */}
        <box
          flexDirection="column"
          flexShrink={0}
          paddingLeft={2}
          paddingRight={2}
          paddingBottom={1}
          width={home ? Math.min(width, HOME_WIDTH) : "100%"}
          alignSelf="center"
        >
          {state.phase === "running" && <LiveLine state={state} tick={tick} />}
          {working.length > 0 && <SubagentStrip working={working} tick={tick} width={home ? Math.min(width, HOME_WIDTH) : width} />}
          {state.phase === "approval" && state.approval && <ApprovalCard state={state} choice={choice} />}
          {state.phase === "trust" && <TrustCard workspace={chat.workspace} choice={choice} />}
          {providerStep ? (
            <ProviderStepPanel
              step={providerStep}
              chat={chat}
              onDone={() => {
                // A provider's own models: choose one now, as the CLI does.
                const choice = providerStep.provider.choice
                setProviderStep(null)
                openModelsFor(choice)
              }}
              onCancel={() => {
                setProviderStep(null)
                setPanelLoad((n) => n + 1)
              }}
            />
          ) : settingsStep ? (
            <SettingsInput step={settingsStep} chat={chat} onDone={backToSettings} onCancel={backToSettings} />
          ) : panelSpec && (
            <PickerPanel
              key={`${panel}:${panelLoad}`}
              title={panelSpec.title}
              load={panelSpec.load}
              remove={panelSpec.remove}
              maxRows={Math.max(4, Math.min(12, height - 16))}
              // A setting's own list goes back to the settings list.
              onClose={() => (panel?.startsWith("settings:") ? backToSettings() : setPanel(null))}
              onPick={(item) => {
                if (panel === "settings" || panel?.startsWith("settings:")) return pickSetting(item)
                if (panel === "provider") {
                  const p = item.value as ProviderItem
                  const mode = stepFor(p)
                  if (mode) return setProviderStep({ provider: p, mode })
                  setPanel(null)
                  void chat.selectProvider(p.choice).then((ok) => ok && openModelsFor(p.choice))
                  return
                }
                setPanel(null)
                panelSpec.pick(item)
              }}
            />
          )}
          {slashOpen && <SlashBar items={slash} selected={slashPick[0]} />}

          <box
            border
            borderStyle="rounded"
            borderColor={inputFocused ? T.faint : T.line}
            flexDirection="row"
            height={composerLines(draft, home ? Math.min(width, HOME_WIDTH) : width) + 2}
            // The model and reasoning effort the next prompt goes to, on the composer's rim.
            bottomTitle={modelLabel(state, width)}
            bottomTitleAlignment="right"
            flexShrink={0}
            paddingLeft={1}
            paddingRight={1}
          >
            <text fg={inputFocused ? T.violet : T.faint} width={2}>
              ›
            </text>
            {/* The composer does not clip its placeholder; this box does. */}
            <box flexGrow={1} flexShrink={1} minWidth={0} overflow="hidden">
              <textarea
                key={inputKey}
                ref={composer}
                initialValue={draft}
                keyBindings={COMPOSER_KEYS}
                onPaste={(event) => {
                  const text = new TextDecoder().decode(event.bytes).replace(/\r\n?/g, "\n")
                  // A dropped or pasted image file becomes a label once the bridge has read it as
                  // an image; any other path, or one it refuses, goes in as written.
                  const imagePath = imagePathOf(text)
                  if (imagePath) {
                    event.preventDefault()
                    void chat.image(imagePath).then((found) =>
                      found ? attachImage(found.path, found.name) : composer.current?.insertText(text),
                    )
                    return
                  }
                  if (!isLargePaste(text)) return
                  event.preventDefault()
                  const id = pastes.current.size + 1
                  pastes.current.set(id, text)
                  composer.current?.insertText(pasteLabel(id, text))
                }}
                onContentChange={() => {
                  const v = composer.current?.plainText ?? ""
                  // A remount reports its initial text too; only a real edit leaves history.
                  if (v === draftRef.current) return
                  draftRef.current = v
                  setDraft(v)
                  setSlashIndex(0)
                  setHistoryAt(-1)
                }}
                width="100%"
                height="100%"
                wrapMode="word"
                focused={inputFocused}
                backgroundColor={T.bg}
                focusedBackgroundColor={T.bg}
                textColor={T.text}
                focusedTextColor={T.text}
                placeholderColor={T.faint}
                cursorColor={T.violet}
                placeholder={state.phase === "running" ? S.placeholderRunning : S.placeholderIdle}
                onSubmit={() => {
                  const v = composer.current?.plainText ?? ""
                  // With the command list open, enter opens the highlighted command, even for a bare "/".
                  const picked = !panel && slashChoice(v)
                  if (picked) return runCommand(picked)
                  // A one-line command never reaches the run, not even as steering.
                  // A path such as /etc/hosts is not a command word, so it is sent as written.
                  if (!v.includes("\n") && /^\/[a-z][a-z-]*(\s|$)/i.test(v.trimStart())) return runCommand(v.trimStart())
                  // A prompt that cannot be taken yet stays in the composer.
                  if (!v.trim() || !chat.canSubmit()) return
                  const attached = imagesIn(v, images.current)
                  const prompt = expandPastes(v, pastes.current)
                  resetDraft()
                  void chat.submit(prompt, attached)
                }}
              />
            </box>
          </box>
          <Footer state={state} narrow={narrow} slash={slashOpen} quitArmed={quitArmed} />
        </box>
        {home && <box flexGrow={1} />}
      </box>
    </WidthContext.Provider>
  )
}

/** Rows the composer needs for its draft, wrapped to the terminal, up to a cap. */
/** Rows the draft needs in a composer `width` columns wide, outer padding included. */
function composerLines(draft: string, width: number) {
  const inner = Math.max(10, width - 10) // margins, border, padding and the prompt
  const rows = draft.split("\n").reduce((n, line) => n + Math.max(1, Math.ceil(line.length / inner)), 0)
  return Math.min(COMPOSER_MAX_LINES, Math.max(1, rows))
}

function clip(text: string, max: number) {
  return text.length > max ? text.slice(0, max - 1) + "…" : text
}

function hasLiveRow(state: ChatState) {
  const last = state.entries[state.entries.length - 1]
  return !!last && (last.streaming || last.act?.state === "started" || (last.role === "thinking" && last.status === "started"))
}

// --- chrome ------------------------------------------------------------------

function Header({ state, workspace, narrow }: { state: ChatState; workspace: string; narrow: boolean }) {
  const plan = state.preset === "plan"
  return (
    <box flexDirection="row" height={1} flexShrink={0} backgroundColor={T.panel} paddingLeft={2} paddingRight={2} justifyContent="space-between">
      {/* Only the session's name; the model sits on the composer. */}
      <text wrapMode="none" truncate flexShrink={1} minWidth={0}>
        <span fg={T.text}>
          <strong>{clip(state.sessionTitle || S.newSession, narrow ? 24 : 60)}</strong>
        </span>
      </text>
      <text flexShrink={0}>
        {state.speed !== undefined && !narrow ? <span fg={T.muted}>{`${S.speed(state.speed)}  `}</span> : null}
        {state.cost !== undefined && !narrow ? <span fg={T.muted}>{`${S.cost(state.cost)}  `}</span> : null}
        {state.context && !narrow ? <ContextMeter used={state.context.used} max={state.context.max} /> : null}
        <span fg={T.ink} bg={plan ? T.warn : T.accent}>
          <strong>{plan ? S.presetPlan : S.presetStandard}</strong>
        </span>
      </text>
    </box>
  )
}

function modelLabel(state: ChatState, width: number) {
  if (!state.model) return undefined
  const effort = state.effort && state.effort !== "default" ? ` · ${state.effort}` : ""
  return ` ${clip(state.model + effort, Math.max(8, Math.floor(width / 2)))} `
}

function ContextMeter({ used, max }: { used: number; max: number }) {
  const cells = 8
  const ratio = Math.min(1, used / Math.max(1, max))
  const filled = Math.max(used > 0 ? 1 : 0, Math.round(ratio * cells))
  const color = ratio > 0.8 ? T.err : ratio > 0.5 ? T.warn : T.muted
  return (
    <>
      <span fg={color}>{"▰".repeat(filled)}</span>
      <span fg={T.line}>{"▱".repeat(cells - filled)}</span>
      <span fg={T.muted}>{` ${fmtTokens(used)}`}</span>
      <span fg={T.faint}>{` / ${fmtTokens(max)}  `}</span>
    </>
  )
}

function Footer({ state, narrow, slash, quitArmed }: { state: ChatState; narrow: boolean; slash: boolean; quitArmed: boolean }) {
  if (quitArmed)
    return (
      <box height={1} paddingLeft={1}>
        <text fg={T.warn}>{S.quitAgain}</text>
      </box>
    )
  const keys: [string, string][] = slash
    ? S.slashKeys
    : state.phase === "approval"
      ? S.keys.approval
      : state.phase === "trust"
        ? S.keys.trust
        : state.phase === "running"
          ? S.keys.running
          : state.entries.length === 0
            ? S.keys.home
            : S.keys.idle
  const tokens = state.tokens.input > 0 ? S.tokensInOut(fmtTokens(state.tokens.input), fmtTokens(state.tokens.output)) : ""
  return (
    <box flexDirection="row" height={1} paddingLeft={1} paddingRight={1} justifyContent="space-between">
      <text>
        {(narrow ? keys.slice(0, 2) : keys).map(([k, label], i, shown) => (
          <span key={k}>
            <span fg={T.muted}>{k}</span>
            <span fg={T.faint}>{` ${label}${i < shown.length - 1 ? "   " : ""}`}</span>
          </span>
        ))}
      </text>
      {state.entries.length === 0 ? (
        // Without the header, the welcome screen shows the preset here.
        <text>
          <span fg={T.ink} bg={state.preset === "plan" ? T.warn : T.accent}>
            <strong>{state.preset === "plan" ? S.presetPlan : S.presetStandard}</strong>
          </span>
        </text>
      ) : (
        <text fg={T.faint}>{narrow ? "" : tokens || (state.phase === "closed" ? S.disconnected : "")}</text>
      )}
    </box>
  )
}

function SlashBar({ items, selected }: { items: [string, string][]; selected: string }) {
  return (
    <box flexDirection="column" flexShrink={0} paddingLeft={1} paddingRight={1} marginBottom={1}>
      {items.map(([name, label]) => {
        const active = name === selected
        return (
          <box key={name} flexDirection="row" height={1} backgroundColor={active ? T.raised : undefined}>
            <text>
              <span fg={active ? T.violet : T.bg}>{active ? "› " : "  "}</span>
              <span fg={active ? T.text : T.muted}>{active ? <strong>{name.padEnd(12)}</strong> : name.padEnd(12)}</span>
              <span fg={T.faint}>{label}</span>
            </text>
          </box>
        )
      })}
    </box>
  )
}

function Shimmer({ text, tick, base, hi }: { text: string; tick: number; base: string; hi: string }) {
  const chars = [...text]
  const pos = tick % (chars.length + 8)
  return (
    <>
      {chars.map((c, i) => (
        <span key={i} fg={Math.abs(i - pos + 2) <= 2 ? hi : base}>
          {c}
        </span>
      ))}
    </>
  )
}

function LiveLine({ state, tick }: { state: ChatState; tick: number }) {
  const elapsed = state.runStartedAt ? Date.now() - state.runStartedAt : 0
  return (
    <box height={1} paddingLeft={1}>
      <text>
        <span fg={T.violet}>{SPINNER[tick % SPINNER.length]} </span>
        <Shimmer text={S.working} tick={tick} base={T.muted} hi={T.text} />
        <span fg={T.faint}>{`  ${elapsed < 1000 ? "0s" : fmtDuration(Math.floor(elapsed / 1000) * 1000)}  ·  ${S.escToStop}`}</span>
      </text>
    </box>
  )
}

/** A child's time so far, or its whole time once it ended. */
const subElapsed = (s: Subagent) =>
  s.startedAt === undefined ? undefined : Math.max(0, (s.endedAt ?? Date.now()) - s.startedAt)

const SUB_MARK: Record<Subagent["phase"], () => string> = {
  running: () => T.cyan,
  waiting: () => T.warn,
  done: () => T.ok,
  failed: () => T.err,
  stopped: () => T.faint,
}

/** Over the composer while children work: how many, and each one's role, task and time or wait. */
function SubagentStrip({ working, tick, width }: { working: Subagent[]; tick: number; width: number }) {
  const head = `⑂ ${S.subagent.count(working.length)}`
  // Children past the row's width are counted, not cut mid-name.
  let room = width - 6 - head.length
  const parts: { s: Subagent; task: string; tail: string }[] = []
  for (const s of working) {
    const ms = subElapsed(s)
    const tail = s.phase === "waiting" ? S.subagent.waiting : ms !== undefined ? fmtDuration(Math.floor(ms / 1000) * 1000) : ""
    const fixed = 5 + s.role.length + 1 + tail.length + 2
    const task = fitEnd(s.task, Math.min(28, room - fixed))
    if (room - fixed - task.length < 0 || task.length < 4) break
    room -= fixed + task.length
    parts.push({ s, task, tail })
  }
  const more = working.length - parts.length
  return (
    <box height={1} paddingLeft={1}>
      <text wrapMode="none" truncate>
        <span fg={T.muted}>{head}</span>
        {parts.map(({ s, task, tail }) => (
          <span key={s.agentId}>
            <span fg={SUB_MARK[s.phase]()}>{`   ${s.phase === "running" ? SPINNER[tick % SPINNER.length] : "●"} `}</span>
            <span fg={T.muted}>{s.role}</span>
            <span fg={T.faint}>{` ${task}  `}</span>
            <span fg={s.phase === "waiting" ? T.warn : T.faint}>{tail}</span>
          </span>
        ))}
        {more > 0 ? <span fg={T.faint}>{`   +${more}`}</span> : null}
      </text>
    </box>
  )
}

/**
 * A delegated child in the transcript, where its spawn row was: role and task, how it stands, and
 * opened, its model and its result. Read-only, as the Host allows a user.
 */
function SubagentRow({
  sub,
  gap,
  tick,
  open,
  onToggle,
  load,
}: {
  sub: Subagent
  gap: number
  tick: number
  open: boolean
  onToggle: () => void
  load?: (agentId: string) => void
}) {
  const width = useContext(WidthContext)
  // An open row reads its result when there is one to read, also when the child finishes while it is open.
  useEffect(() => {
    if (open && sub.resultVersion !== undefined && !sub.result) load?.(sub.agentId)
  }, [open, sub.resultVersion, sub.result, sub.agentId])
  const ms = subElapsed(sub)
  const meta = [
    sub.phase === "done" ? "" : S.subagent.phase[sub.phase],
    ms !== undefined ? fmtDuration(Math.floor(ms / 1000) * 1000) : "",
    sub.tokens ? `${fmtTokens(sub.tokens)} tok` : "",
  ].filter(Boolean).join("  ·  ")
  const label = S.subagent.label
  const tag = sub.detached ? `  ${S.subagent.background}` : ""
  const room = width - 4 - 2 - label.length - 2 - sub.role.length - 3 - tag.length - (meta ? meta.length + 2 : 0) - 3
  const mark = sub.phase === "running" ? SPINNER[tick % SPINNER.length]! : "●"
  const result = sub.result
  const body =
    sub.phase === "running" || sub.phase === "waiting" ? S.subagent.working
    : result?.load === "loading" ? S.subagent.loading
    : result?.load === "failed" ? S.subagent.unread
    : result?.text ?? (sub.resultVersion === undefined ? S.subagent.none : S.subagent.loading)
  return (
    <box marginTop={gap} flexDirection="column" paddingLeft={2} onMouseDown={onToggle}>
      <box flexDirection="row" justifyContent="space-between" height={1}>
        <text wrapMode="none" truncate flexShrink={1} minWidth={0}>
          <span fg={SUB_MARK[sub.phase]()}>{open ? "▾ " : `${mark} `}</span>
          <span fg={T.text}>
            <strong>{label}</strong>
          </span>
          <span fg={T.muted}>{`  ${sub.role} · `}</span>
          <span fg={T.muted}>{fitEnd(sub.task, Math.max(8, room))}</span>
          {tag ? <span fg={T.faint}>{tag}</span> : null}
        </text>
        <text fg={sub.phase === "failed" ? T.err : sub.phase === "waiting" ? T.warn : T.faint} flexShrink={0} paddingLeft={2}>
          {meta}
        </text>
      </box>
      {open ? (
        <box marginLeft={1} paddingLeft={2} border={["left"]} borderStyle="single" borderColor={T.line} flexDirection="column">
          <text fg={T.faint}>{[sub.model, sub.tokens ? `${fmtTokens(sub.tokens)} tokens` : ""].filter(Boolean).join("  ·  ") || " "}</text>
          <text fg={result?.text ? T.text : T.faint} wrapMode="word">
            {body}
          </text>
        </box>
      ) : null}
    </box>
  )
}

// --- transcript --------------------------------------------------------------

/** The home screen's composer width at most, so it reads as one line on a wide terminal. */
const HOME_WIDTH = 88

/** The title over the home screen's composer; with the space under the composer it centres it. */
function Welcome({ workspace }: { workspace: string }) {
  return (
    <box flexDirection="column" alignItems="center" justifyContent="flex-end" flexGrow={1} paddingBottom={1}>
      <ascii-font text="ru" font="block" color={[T.accent, T.accent]} />
      <text fg={T.muted} marginTop={1}>
        {S.tagline}
      </text>
      <text fg={T.faint}>{workspace}</text>
    </box>
  )
}

/** Prompt rows shown before a long prompt folds; a click shows the rest. */
const USER_ROWS = 6

function UserRow({ entry, gap, open, onToggle }: { entry: Entry; gap: number; open: boolean; onToggle: (id: number) => void }) {
  const width = useContext(WidthContext)
  // Scroll padding, the bar and the row's own padding.
  const { shown, hidden } = foldRows(entry.text, width - 8, USER_ROWS)
  return (
    <box
      marginTop={gap}
      border={["left"]}
      customBorderChars={BAR}
      borderColor={T.violet}
      backgroundColor={T.raised}
      paddingLeft={1}
      paddingRight={1}
      flexDirection="column"
      onMouseDown={hidden > 0 ? () => onToggle(entry.id) : undefined}
    >
      <text fg={T.text}>{open || hidden === 0 ? entry.text : shown}</text>
      {hidden > 0 && <text fg={T.faint}>{open ? S.foldPrompt : S.unfoldPrompt(hidden)}</text>}
    </box>
  )
}

function Row({
  entry,
  prev,
  syntax,
  tick,
  latestPlan,
  open,
  onToggle,
  subagent,
  loadSubagent,
}: {
  subagent?: Subagent
  loadSubagent?: (agentId: string) => void
  entry: Entry
  prev?: Entry
  syntax: SyntaxStyle
  tick: number
  latestPlan: boolean
  open: boolean
  onToggle: (id: number) => void
}) {
  // Tool rows sit together; everything else gets air above it.
  const tight = entry.role === "activity" && (prev?.role === "activity" || prev?.role === "thinking")
  const gap = prev && !tight ? 1 : 0
  switch (entry.role) {
    case "user":
      return <UserRow entry={entry} gap={gap} open={open} onToggle={onToggle} />
    case "assistant":
      return (
        <box marginTop={gap} paddingLeft={2}>
          <markdown
            content={entry.text || " "}
            syntaxStyle={syntax}
            treeSitterClient={treeSitter}
            streaming={entry.streaming}
            conceal
            // A blank line between paragraphs, lists, code and tables, as the source has; the
            // element's props do not carry the gap, so it is set on the renderable.
            ref={blockGap}
            tableOptions={MD_TABLE}
          />
        </box>
      )
    case "thinking":
      return <ThinkingRow entry={entry} gap={prev ? 1 : 0} tick={tick} open={open} onToggle={onToggle} />
    case "activity":
      // A spawn row the list has named stands for its child.
      if (subagent)
        return <SubagentRow sub={subagent} gap={gap} tick={tick} open={open} onToggle={() => onToggle(entry.id)} load={loadSubagent} />
      return (
        <ActivityRow act={entry.act!} gap={gap} tick={tick} showPlan={latestPlan} open={open} onToggle={() => onToggle(entry.id)} />
      )
    case "summary":
      return <SummaryRow entry={entry} />
    case "note":
      return (
        <box marginTop={gap} paddingLeft={2}>
          <text fg={T.faint}>
            <em>{entry.text}</em>
          </text>
        </box>
      )
    case "error":
      return (
        <box marginTop={gap} paddingLeft={2}>
          <text>
            <span fg={T.err}>✗ </span>
            <span fg={T.err}>{entry.text}</span>
          </text>
        </box>
      )
  }
}

function ThinkingRow({
  entry,
  gap,
  tick,
  open,
  onToggle,
}: {
  entry: Entry
  gap: number
  tick: number
  open: boolean
  onToggle: (id: number) => void
}) {
  const width = useContext(WidthContext)
  const live = entry.status === "started"
  const ms = live && entry.startedAt ? Date.now() - entry.startedAt : entry.durationMs
  const time = ms !== undefined ? `  ${fmtDuration(Math.floor(ms / 100) * 100)}` : ""
  const label = live ? S.thinkingLive : S.thinkingDone
  // While it thinks, the Host's line for what it is thinking about, cut to the row.
  const room = width - 4 - 2 - label.length - time.length - 3 - 3
  const preview = live && entry.preview ? fitEnd(entry.preview, room) : ""
  const cut = entry.reasoning && entry.reasoning.load !== "full"
  return (
    <box marginTop={gap} paddingLeft={2} flexDirection="column" onMouseDown={() => onToggle(entry.id)}>
      <text wrapMode="none">
        <span fg={live ? T.violet : T.faint}>{open ? "▾ " : "✻ "}</span>
        {live ? <Shimmer text={label} tick={tick} base={T.faint} hi={T.muted} /> : <span fg={T.faint}>{label}</span>}
        <span fg={T.faint}>{time}</span>
        {preview ? <span fg={T.muted}>{` · ${preview}`}</span> : null}
      </text>
      {open ? (
        <box marginTop={1} marginLeft={1} paddingLeft={2} border={["left"]} borderStyle="single" borderColor={T.line} flexDirection="column">
          <text fg={T.muted} wrapMode="word">
            <em>{entry.text || (live ? S.thinkingSoFar : S.thinkingNone)}</em>
          </text>
          {entry.reasoning?.load === "loading" ? <text fg={T.faint}>{S.thinkingLoading}</text> : null}
          {cut && entry.reasoning?.load !== "loading" ? (
            <text fg={T.faint}>{entry.reasoning?.load === "failed" ? S.thinkingUnread : S.thinkingCut}</text>
          ) : null}
        </box>
      ) : null}
    </box>
  )
}

const PLAN_MARK: Record<string, { ch: string; fg: string }> = {
  completed: { ch: "✓", fg: T.ok },
  in_progress: { ch: "◐", fg: T.text },
  pending: { ch: "○", fg: T.faint },
}

function Plan({ todos }: { todos: { content: string; status: string }[] }) {
  return (
    <box marginLeft={1} paddingLeft={2} border={["left"]} borderStyle="single" borderColor={T.line} flexDirection="column">
      {todos.map((t, i) => {
        const mark = PLAN_MARK[t.status] ?? PLAN_MARK.pending!
        const done = t.status === "completed"
        // One capped line each: the text is the model's own.
        const text = clip(t.content.replace(/\s+/g, " ").trim(), 100)
        return (
          <text key={i}>
            <span fg={mark.fg}>{`${mark.ch} `}</span>
            <span fg={done ? T.faint : t.status === "in_progress" ? T.text : T.muted}>{text}</span>
          </text>
        )
      })}
    </box>
  )
}

/** Lines an opened row shows before it says how many more there are. */
const OPEN_LINES = 30

function ActivityRow({
  act,
  gap,
  tick,
  showPlan,
  open,
  onToggle,
}: {
  act: Activity
  gap: number
  tick: number
  showPlan: boolean
  open: boolean
  onToggle: () => void
}) {
  const bad = act.state === "failed" || act.safeCode === "approval_denied" || (act.exitCode ?? 0) !== 0
  const icon =
    act.state === "started"
      ? { ch: SPINNER[tick % SPINNER.length]!, fg: T.muted }
      : act.state === "waiting"
        ? { ch: "◐", fg: T.warn }
        : bad
          ? { ch: "●", fg: T.err }
          : { ch: "●", fg: T.faint }
  const terminal = act.kind === "terminal"
  const meta: string[] = []
  // An edit's +/− and a plan's done/total already say how much.
  if (act.steps === undefined && act.count !== undefined && act.kind !== "edit" && !act.todos) meta.push(S.items(act.count))
  if (act.durationMs !== undefined && act.state !== "started") meta.push(fmtDuration(act.durationMs))
  const failedCode = act.safeCode && !["ok", "succeeded", "in_progress"].includes(act.safeCode)
  const output = act.output?.replace(/\s+$/, "")
  const lines = output ? output.split(/\r?\n/).slice(open ? -OPEN_LINES : -6) : []
  const preview = act.kind === "edit" ? decodeEditPreview(act.detail) : undefined
  // A row opens when it has more than its line shows: a diff, a whole command, its output.
  const openable = !!preview || !!output || (!!act.detail && act.detail !== act.target)
  // Cut the target at its end to what the row has room for: the renderer's own cut takes
  // the middle, which drops the part of a command that says what it does.
  const width = useContext(WidthContext)
  const extras = [
    act.added !== undefined ? `  +${act.added}` : "",
    act.removed !== undefined ? ` −${act.removed}` : "",
    act.exitCode !== undefined && act.exitCode !== 0 ? `  exit ${act.exitCode}` : "",
    failedCode ? `  ${humanize(act.safeCode)}` : "",
  ].join("")
  const metaText = meta.join("  ·  ")
  // Row chrome: 4 left (transcript and row padding), 2 for the icon, 2 after the label,
  // the meta's own left padding, 2 right and the scrollbar.
  const room = width - 4 - 2 - act.label.length - 2 - (terminal ? 2 : 0) - extras.length - (metaText ? metaText.length + 2 : 0) - 3
  const target = act.target ? fitEnd(act.target, room) : undefined
  return (
    <box marginTop={gap} flexDirection="column" paddingLeft={2} onMouseDown={openable ? onToggle : undefined}>
      <box flexDirection="row" justifyContent="space-between" height={1}>
        {/* One row: a long command is cut with an ellipsis instead of spilling below. */}
        <text wrapMode="none" truncate flexShrink={1} minWidth={0}>
          <span fg={icon.fg}>{open && act.state !== "started" ? "▾" : icon.ch} </span>
          <span fg={T.text}>
            <strong>{act.label}</strong>
          </span>
          {target ? <span fg={terminal ? T.cyan : T.muted}>{`  ${terminal ? "$ " : ""}${target}`}</span> : null}
          {act.added !== undefined ? <span fg={T.ok}>{`  +${act.added}`}</span> : null}
          {act.removed !== undefined ? <span fg={T.err}>{` −${act.removed}`}</span> : null}
          {act.exitCode !== undefined && act.exitCode !== 0 ? <span fg={T.err}>{`  exit ${act.exitCode}`}</span> : null}
          {failedCode ? <span fg={T.err}>{`  ${humanize(act.safeCode)}`}</span> : null}
        </text>
        <text fg={T.faint} flexShrink={0} paddingLeft={2}>
          {meta.join("  ·  ")}
        </text>
      </box>
      {showPlan && act.todos && act.todos.length > 0 && <Plan todos={act.todos} />}
      {open && preview ? <Diff before={preview.before} after={preview.after} fileName={act.target ?? ""} /> : null}
      {open && !preview && act.detail ? (
        <box border={["left"]} borderStyle="single" borderColor={T.line} marginLeft={1} paddingLeft={2}>
          <text fg={terminal ? T.cyan : T.muted} wrapMode="word">
            {terminal ? `$ ${act.detail}` : act.detail}
          </text>
        </box>
      ) : null}
      {lines.length > 0 && (
        <box border={["left"]} borderStyle="single" borderColor={T.line} marginLeft={1} paddingLeft={2} flexDirection="column">
          {lines.map((l, i) => (
            <text key={i} fg={T.muted}>
              {l || " "}
            </text>
          ))}
        </box>
      )}
    </box>
  )
}

/** Each side's lines as coloured spans: the simple scanner at once, tree-sitter's when it answers. */
function useHighlighted(text: string, fileName: string) {
  const [lines, setLines] = useState(() => simpleLines(text, fileName))
  useEffect(() => {
    setLines(simpleLines(text, fileName))
    const filetype = treeSitterType(fileName)
    if (!filetype || !text) return
    let live = true
    treeSitter
      .highlightOnce(text, filetype)
      .then((r) => {
        if (live && r.highlights?.length) setLines(highlightLines(text, r.highlights))
      })
      .catch(() => {}) // the scanner's colours stay
    return () => {
      live = false
    }
  }, [text, fileName])
  return lines
}

/**
 * An opened edit: removed and added lines on a red and a green fill across the row, unchanged
 * ones plain, every line in its language's syntax colours. At most OPEN_LINES.
 */
function Diff({ before, after, fileName }: { before: string; after: string; fileName: string }) {
  const diff = useMemo(() => lineDiff(before, after), [before, after])
  const old = useHighlighted(before, fileName)
  const now = useHighlighted(after, fileName)
  // Each diff line's spans, from the side it came from.
  const spans = useMemo(() => {
    let a = 0
    let b = 0
    return diff.map((l) => {
      if (l.sign === "-") return old[a++]
      if (l.sign === "+") return now[b++]
      a++
      return now[b++]
    })
  }, [diff, old, now])
  const shown = diff.slice(0, OPEN_LINES)
  const fill = { " ": undefined, "-": T.delBg, "+": T.addBg } as const
  const sign = { " ": T.faint, "-": T.err, "+": T.ok } as const
  const colour: Record<Kind, string> = {
    plain: T.text, keyword: T.violet, string: T.string, comment: T.faint, number: T.warn,
    type: T.cyan, function: T.cyan, tag: T.cyan, attr: T.param,
  }
  return (
    <box border={["left"]} borderStyle="single" borderColor={T.line} marginLeft={1} paddingLeft={1} flexDirection="column">
      {shown.map((l, i) => (
        <box key={i} backgroundColor={fill[l.sign]} paddingLeft={1} flexShrink={0}>
          <text fg={T.text} wrapMode="none" truncate>
            <span fg={sign[l.sign]}>{l.sign}</span>{" "}
            {(spans[i] ?? [{ text: l.text, kind: "plain" as const }]).map((s, k) => (
              <span key={k} fg={colour[s.kind]}>
                {s.text}
              </span>
            ))}
          </text>
        </box>
      ))}
      {diff.length > shown.length ? <text fg={T.faint}>{S.moreLines(diff.length - shown.length)}</text> : null}
    </box>
  )
}

// The renderable takes the gap as a layout property; its type does not list it.
const blockGap = (r: MarkdownRenderable | null) => {
  if (r) (r as unknown as { rowGap: number }).rowGap = 1
}

const MD_TABLE = { borderColor: T.line, cellPaddingX: 1 } as const

/** Text cut at its end to `room` columns, with an ellipsis when anything was cut. */
function fitEnd(text: string, room: number) {
  if (text.length <= room) return text
  return room <= 1 ? "…" : `${text.slice(0, room - 1).trimEnd()}…`
}

function SummaryRow({ entry }: { entry: Entry }) {
  const ok = entry.status === "completed"
  const parts = [S.summary[entry.status ?? ""] ?? entry.status ?? ""]
  if (entry.durationMs !== undefined) parts.push(fmtDuration(entry.durationMs))
  if (entry.text) parts.push(humanize(entry.text))
  return (
    <box marginTop={1} paddingLeft={2} height={1}>
      <text>
        <span fg={ok ? T.ok : entry.status === "failed" ? T.err : T.warn}>{ok ? "✓ " : "■ "}</span>
        <span fg={T.faint}>{parts.join("  ·  ")}</span>
      </text>
    </box>
  )
}

// --- prompts -----------------------------------------------------------------

function Key({ k, color }: { k: string; color: string }) {
  return (
    <span fg={T.ink} bg={color}>
      <strong>{` ${k} `}</strong>
    </span>
  )
}

/** A card button: its key chip, and its label highlighted while chosen. */
function Choice({ k, color, label, active }: { k: string; color: string; label: string; active: boolean }) {
  return (
    <>
      <Key k={k} color={color} />
      <span fg={active ? T.text : T.muted} bg={active ? T.raised : undefined}>
        {active ? <strong>{` ${label.trim()} `}</strong> : ` ${label.trim()} `}
      </span>
      <span>{"   "}</span>
    </>
  )
}

function ApprovalCard({ state, choice }: { state: ChatState; choice: number }) {
  const approval = state.approval!
  // The row that is waiting is the newest activity that has not finished.
  const waiting = [...state.entries]
    .reverse()
    .find((e) => e.act && (e.act.state === "waiting" || e.act.state === "started"))?.act
  return (
    <box
      border
      borderStyle="rounded"
      borderColor={T.warn}
      title={S.approval.title}
      flexShrink={0}
      titleColor={T.warn}
      flexDirection="column"
      paddingLeft={2}
      paddingRight={2}
      marginBottom={1}
    >
      {waiting ? (
        <text>
          <span fg={T.text}>
            <strong>{waiting.label}</strong>
          </span>
          {waiting.target ? (
            <span fg={waiting.kind === "terminal" ? T.cyan : T.muted}>
              {`  ${waiting.kind === "terminal" ? "$ " : ""}${waiting.target}`}
            </span>
          ) : null}
        </text>
      ) : null}
      <text fg={T.muted}>{humanize(approval.summary) || S.approval.fallback}</text>
      <text marginTop={1}>
        <Choice k="1" color={T.ok} label={S.approval.once} active={choice === 0} />
        <Choice k="2" color={T.ok} label={S.approval.folder} active={choice === 1} />
        <Choice k="3" color={T.err} label={S.approval.deny} active={choice === 2} />
      </text>
    </box>
  )
}

function TrustCard({ workspace, choice }: { workspace: string; choice: number }) {
  return (
    <box
      border
      borderStyle="rounded"
      borderColor={T.warn}
      title={S.trust.title}
      flexShrink={0}
      titleColor={T.warn}
      flexDirection="column"
      paddingLeft={2}
      paddingRight={2}
      marginBottom={1}
    >
      <text fg={T.text}>{workspace}</text>
      <text fg={T.muted}>{S.trust.body}</text>
      <text marginTop={1}>
        <Choice k="y" color={T.ok} label={S.trust.yes} active={choice === 0} />
        <Choice k="n" color={T.err} label={S.trust.no} active={choice === 1} />
      </text>
    </box>
  )
}
