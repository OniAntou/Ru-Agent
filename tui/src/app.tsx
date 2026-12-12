import { SyntaxStyle, getTreeSitterClient } from "@opentui/core"
import { useKeyboard, useRenderer, useTerminalDimensions } from "@opentui/react"
import { basename } from "node:path"
import { useEffect, useMemo, useState } from "react"
import type { Activity, ChatController, ChatState, Entry } from "./chat"
import { BAR, SPINNER, T, fmtDuration, fmtTokens, humanize } from "./theme"

const treeSitter = getTreeSitterClient()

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

export function App({ chat, onExit }: { chat: ChatController; onExit: () => void }) {
  const state = useChat(chat)
  const renderer = useRenderer()
  const { width } = useTerminalDimensions()
  const [inputKey, setInputKey] = useState(0) // remounting empties the input
  const live = state.phase === "running" || state.phase === "connecting" || hasLiveRow(state)
  const tick = useTick(live)

  const syntax = useMemo(
    () =>
      SyntaxStyle.fromStyles(
        {
          default: { fg: T.text },
          "markup.heading": { fg: T.violet, bold: true },
          "markup.heading.1": { fg: T.violet, bold: true },
          "markup.heading.2": { fg: T.violet, bold: true },
          "markup.heading.3": { fg: T.accent, bold: true },
          "markup.heading.4": { fg: T.accent, bold: true },
          "markup.raw.block": { fg: T.text },
          "markup.strong": { fg: T.text, bold: true },
          "markup.italic": { italic: true },
          "markup.raw": { fg: T.cyan },
          "markup.link.label": { fg: T.accent },
          "markup.link.url": { fg: T.accent, underline: true },
          "markup.list": { fg: T.violet },
          "markup.quote": { fg: T.muted, italic: true },
          keyword: { fg: T.violet },
          string: { fg: T.ok },
          comment: { fg: T.faint, italic: true },
          function: { fg: T.accent },
          type: { fg: T.cyan },
          number: { fg: T.warn },
          operator: { fg: T.muted },
          "keyword.operator": { fg: T.violet },
          "keyword.import": { fg: T.violet },
          "keyword.type": { fg: T.violet },
          "function.call": { fg: T.accent },
          "function.method": { fg: T.accent },
          "function.method.call": { fg: T.accent },
          "function.builtin": { fg: T.cyan },
          "type.builtin": { fg: T.cyan },
          constant: { fg: T.warn },
          "variable.parameter": { fg: "#e8b4d8" },
          "variable.member": { fg: T.text },
          "punctuation.bracket": { fg: T.muted },
          "punctuation.delimiter": { fg: T.muted },
          "punctuation.special": { fg: T.faint },
          "string.escape": { fg: T.cyan },
        },
        renderer.nativeScene,
      ),
    [renderer],
  )

  useKeyboard((key) => {
    if (key.ctrl && key.name === "c") return onExit()
    if (state.phase === "approval") {
      if (key.name === "1") void chat.decideApproval("allow_once")
      else if (key.name === "2") void chat.decideApproval("allow_session_directory")
      else if (key.name === "3") void chat.decideApproval("deny")
      // Without an approval id the decision cannot be sent; esc still ends the run.
      else if (key.name === "escape")
        void (state.approval?.approvalId ? chat.decideApproval("deny") : chat.cancel())
      return
    }
    if (state.phase === "trust") {
      if (key.name === "y") void chat.decideTrust(true)
      else if (key.name === "n" || key.name === "escape") void chat.decideTrust(false)
      return
    }
    if (key.name === "escape") void chat.cancel()
    else if (key.name === "tab") chat.cyclePreset()
    else if (key.ctrl && key.name === "n") chat.newSession()
  })

  const inputFocused = state.phase === "idle" || state.phase === "running"
  const narrow = width < 80

  return (
    <box flexDirection="column" width="100%" height="100%" backgroundColor={T.bg}>
      <Header state={state} workspace={chat.workspace} narrow={narrow} />

      <scrollbox flexGrow={1} stickyScroll stickyStart="bottom" paddingLeft={2} paddingRight={2} paddingTop={1}>
        {state.entries.length === 0 ? (
          <Welcome workspace={chat.workspace} />
        ) : (
          state.entries.map((e, i) => (
            <Row key={e.id} entry={e} prev={state.entries[i - 1]} syntax={syntax} tick={tick} />
          ))
        )}
      </scrollbox>

      <box flexDirection="column" flexShrink={0} paddingLeft={2} paddingRight={2} paddingBottom={1}>
        {state.phase === "running" && <LiveLine state={state} tick={tick} />}
        {state.phase === "approval" && state.approval && <ApprovalCard state={state} />}
        {state.phase === "trust" && <TrustCard workspace={chat.workspace} />}

        <box
          border
          borderStyle="rounded"
          borderColor={inputFocused ? T.accent : T.line}
          backgroundColor={T.panel}
          flexDirection="row"
          height={3}
          flexShrink={0}
          paddingLeft={1}
          paddingRight={1}
        >
          <text fg={inputFocused ? T.violet : T.faint} width={2}>
            ›
          </text>
          {/* The input does not clip its placeholder; this box does. */}
          <box flexGrow={1} flexShrink={1} minWidth={0} overflow="hidden" height={1}>
            <input
              key={inputKey}
              width="100%"
              focused={inputFocused}
              backgroundColor={T.panel}
              focusedBackgroundColor={T.panel}
              textColor={T.text}
              focusedTextColor={T.text}
              placeholderColor={T.faint}
              cursorColor={T.violet}
              placeholder={state.phase === "running" ? "Gửi thêm hướng dẫn cho lượt đang chạy…" : "Hỏi Ru, hoặc mô tả việc cần làm…"}
              onSubmit={(v: string) => {
                setInputKey((k) => k + 1)
                void chat.submit(v)
              }}
            />
          </box>
        </box>
        <Footer state={state} narrow={narrow} />
      </box>
    </box>
  )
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
      <text>
        <span fg={T.violet}>
          <strong>◆ ru</strong>
        </span>
        <span fg={T.line}>{"  │  "}</span>
        <span fg={T.muted}>{basename(workspace) || workspace}</span>
        {!narrow && state.model ? (
          <>
            <span fg={T.line}>{"  │  "}</span>
            <span fg={T.faint}>{state.model}</span>
          </>
        ) : null}
      </text>
      <text>
        {state.context && !narrow ? <ContextMeter used={state.context.used} max={state.context.max} /> : null}
        <span fg={T.ink} bg={plan ? T.warn : T.accent}>
          <strong>{plan ? " PLAN " : " STANDARD "}</strong>
        </span>
      </text>
    </box>
  )
}

function ContextMeter({ used, max }: { used: number; max: number }) {
  const cells = 8
  const ratio = Math.min(1, used / Math.max(1, max))
  const filled = Math.max(used > 0 ? 1 : 0, Math.round(ratio * cells))
  const color = ratio > 0.8 ? T.err : ratio > 0.5 ? T.warn : T.accent
  return (
    <>
      <span fg={T.faint}>ngữ cảnh </span>
      <span fg={color}>{"▰".repeat(filled)}</span>
      <span fg={T.line}>{"▱".repeat(cells - filled)}</span>
      <span fg={T.faint}>{` ${fmtTokens(used)}  `}</span>
    </>
  )
}

function Footer({ state, narrow }: { state: ChatState; narrow: boolean }) {
  const keys: [string, string][] =
    state.phase === "approval"
      ? [["1", "một lần"], ["2", "thư mục"], ["3", "từ chối"], ["esc", "từ chối"]]
      : state.phase === "trust"
        ? [["y", "tin cậy"], ["n", "không"]]
        : state.phase === "running"
      ? [["enter", "gửi thêm"], ["esc", "dừng"], ["ctrl+c", "thoát"]]
      : [["enter", "gửi"], ["tab", "chế độ"], ["ctrl+n", "phiên mới"], ["ctrl+c", "thoát"]]
  const tokens = state.tokens.input > 0 ? `${fmtTokens(state.tokens.input)} vào · ${fmtTokens(state.tokens.output)} ra` : ""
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
      <text fg={T.faint}>{narrow ? "" : tokens || (state.phase === "closed" ? "mất kết nối" : "")}</text>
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
        <Shimmer text="Đang làm việc" tick={tick} base={T.muted} hi={T.text} />
        <span fg={T.faint}>{`  ${elapsed < 1000 ? "0s" : fmtDuration(Math.floor(elapsed / 1000) * 1000)}  ·  esc để dừng`}</span>
      </text>
    </box>
  )
}

// --- transcript --------------------------------------------------------------

function Welcome({ workspace }: { workspace: string }) {
  return (
    <box flexDirection="column" alignItems="center" paddingTop={2}>
      <ascii-font text="ru" font="block" color={[T.violet, T.accent]} />
      <text fg={T.muted} marginTop={1}>
        Trợ lý lập trình cho Windows
      </text>
      <text fg={T.faint}>{workspace}</text>
      <box flexDirection="column" marginTop={2} border borderStyle="rounded" borderColor={T.line} paddingLeft={2} paddingRight={2}>
        <Tip k="enter" text="gửi yêu cầu; khi Ru đang làm, gửi thêm để chỉnh hướng" />
        <Tip k="tab" text="đổi giữa standard và plan (chỉ đọc, lên kế hoạch)" />
        <Tip k="esc" text="dừng lượt đang chạy" />
      </box>
    </box>
  )
}

function Tip({ k, text }: { k: string; text: string }) {
  return (
    <text>
      <span fg={T.violet}>{k.padEnd(7)}</span>
      <span fg={T.muted}>{text}</span>
    </text>
  )
}

function Row({ entry, prev, syntax, tick }: { entry: Entry; prev?: Entry; syntax: SyntaxStyle; tick: number }) {
  // Tool rows sit together; everything else gets air above it.
  const tight = entry.role === "activity" && (prev?.role === "activity" || prev?.role === "thinking")
  const gap = prev && !tight ? 1 : 0
  switch (entry.role) {
    case "user":
      return (
        <box marginTop={gap} border={["left"]} customBorderChars={BAR} borderColor={T.violet} backgroundColor={T.raised} paddingLeft={1} paddingRight={1}>
          <text fg={T.text}>{entry.text}</text>
        </box>
      )
    case "assistant":
      return (
        <box marginTop={gap} paddingLeft={2}>
          <markdown
            content={entry.text || " "}
            syntaxStyle={syntax}
            treeSitterClient={treeSitter}
            streaming={entry.streaming}
            conceal
          />
        </box>
      )
    case "thinking":
      return <ThinkingRow entry={entry} gap={prev ? 1 : 0} tick={tick} />
    case "activity":
      return <ActivityRow act={entry.act!} gap={gap} tick={tick} />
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

function ThinkingRow({ entry, gap, tick }: { entry: Entry; gap: number; tick: number }) {
  const live = entry.status === "started"
  const ms = live && entry.startedAt ? Date.now() - entry.startedAt : entry.durationMs
  return (
    <box marginTop={gap} paddingLeft={2} height={1}>
      <text>
        <span fg={live ? T.violet : T.faint}>✻ </span>
        {live ? <Shimmer text="Đang suy nghĩ" tick={tick} base={T.faint} hi={T.muted} /> : <span fg={T.faint}>Suy nghĩ</span>}
        {ms !== undefined ? <span fg={T.faint}>{`  ${fmtDuration(Math.floor(ms / 100) * 100)}`}</span> : null}
      </text>
    </box>
  )
}

function ActivityRow({ act, gap, tick }: { act: Activity; gap: number; tick: number }) {
  const bad = act.state === "failed" || act.safeCode === "approval_denied" || (act.exitCode ?? 0) !== 0
  const icon =
    act.state === "started"
      ? { ch: SPINNER[tick % SPINNER.length]!, fg: T.accent }
      : act.state === "waiting"
        ? { ch: "◐", fg: T.warn }
        : bad
          ? { ch: "●", fg: T.err }
          : { ch: "●", fg: T.ok }
  const terminal = act.kind === "terminal"
  const meta: string[] = []
  if (act.count !== undefined && act.kind !== "edit") meta.push(`${act.count} mục`)
  if (act.durationMs !== undefined && act.state !== "started") meta.push(fmtDuration(act.durationMs))
  const failedCode = act.safeCode && !["ok", "succeeded", "in_progress"].includes(act.safeCode)
  const output = act.output?.replace(/\s+$/, "")
  const lines = output ? output.split(/\r?\n/).slice(-6) : []
  return (
    <box marginTop={gap} flexDirection="column" paddingLeft={2}>
      <box flexDirection="row" justifyContent="space-between" height={1}>
        <text>
          <span fg={icon.fg}>{icon.ch} </span>
          <span fg={T.text}>
            <strong>{act.label}</strong>
          </span>
          {act.target ? (
            <span fg={terminal ? T.cyan : T.muted}>{`  ${terminal ? "$ " : ""}${act.target}`}</span>
          ) : null}
          {act.added !== undefined ? <span fg={T.ok}>{`  +${act.added}`}</span> : null}
          {act.removed !== undefined ? <span fg={T.err}>{` −${act.removed}`}</span> : null}
          {act.exitCode !== undefined && act.exitCode !== 0 ? <span fg={T.err}>{`  exit ${act.exitCode}`}</span> : null}
          {failedCode ? <span fg={T.err}>{`  ${humanize(act.safeCode)}`}</span> : null}
        </text>
        <text fg={T.faint}>{meta.join("  ·  ")}</text>
      </box>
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

function SummaryRow({ entry }: { entry: Entry }) {
  const ok = entry.status === "completed"
  const label: Record<string, string> = {
    completed: "Xong",
    failed: "Thất bại",
    cancelled: "Đã dừng",
    interrupted: "Bị ngắt",
  }
  const parts = [label[entry.status ?? ""] ?? entry.status ?? ""]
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

function ApprovalCard({ state }: { state: ChatState }) {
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
      backgroundColor={T.panel}
      title=" Cần cho phép "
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
      <text fg={T.muted}>{humanize(approval.summary) || "Ru cần quyền để chạy thao tác này."}</text>
      <text marginTop={1}>
        <Key k="1" color={T.ok} />
        <span fg={T.text}>{" Cho phép một lần    "}</span>
        <Key k="2" color={T.accent} />
        <span fg={T.text}>{" Cho phép thư mục này    "}</span>
        <Key k="3" color={T.err} />
        <span fg={T.text}> Từ chối</span>
      </text>
    </box>
  )
}

function TrustCard({ workspace }: { workspace: string }) {
  return (
    <box
      border
      borderStyle="rounded"
      borderColor={T.warn}
      backgroundColor={T.panel}
      title=" Tin cậy workspace? "
      flexShrink={0}
      titleColor={T.warn}
      flexDirection="column"
      paddingLeft={2}
      paddingRight={2}
      marginBottom={1}
    >
      <text fg={T.text}>{workspace}</text>
      <text fg={T.muted}>Lần đầu Ru làm việc ở thư mục này. Chỉ tin cậy thư mục của anh.</text>
      <text marginTop={1}>
        <Key k="y" color={T.ok} />
        <span fg={T.text}>{" Tin cậy    "}</span>
        <Key k="n" color={T.err} />
        <span fg={T.text}> Không</span>
      </text>
    </box>
  )
}
