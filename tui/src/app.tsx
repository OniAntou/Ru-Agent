import { SyntaxStyle } from "@opentui/core"
import { useKeyboard, useRenderer } from "@opentui/react"
import { useEffect, useMemo, useState } from "react"
import type { ChatController, ChatState, Entry } from "./chat"

const C = {
  accent: "#8aadf4",
  user: "#c6a0f6",
  text: "#cad3f5",
  dim: "#6e738d",
  border: "#363a4f",
  ok: "#a6da95",
  warn: "#eed49f",
  error: "#ed8796",
}
const SPINNER = ["⠋", "⠙", "⠹", "⠸", "⠼", "⠴", "⠦", "⠧", "⠇", "⠏"]

function useChat(chat: ChatController): ChatState {
  const [state, setState] = useState(chat.state)
  useEffect(() => {
    const off = chat.subscribe(setState)
    return () => void off()
  }, [chat])
  return state
}

function useSpinner(active: boolean) {
  const [i, setI] = useState(0)
  useEffect(() => {
    if (!active) return
    const t = setInterval(() => setI((n) => (n + 1) % SPINNER.length), 80)
    return () => clearInterval(t)
  }, [active])
  return SPINNER[i]
}

export function App({ chat, onExit }: { chat: ChatController; onExit: () => void }) {
  const state = useChat(chat)
  const renderer = useRenderer()
  // Remounting the input is the reliable way to empty it after a submit.
  const [inputKey, setInputKey] = useState(0)
  const busy = state.phase === "running" || state.phase === "connecting"
  const spin = useSpinner(busy)

  const syntax = useMemo(
    () =>
      SyntaxStyle.fromStyles(
        {
          default: { fg: C.text },
          "markup.heading": { fg: C.accent, bold: true },
          "markup.strong": { bold: true },
          "markup.italic": { italic: true },
          "markup.raw": { fg: C.warn },
          "markup.link.url": { fg: C.accent, underline: true },
          "markup.list": { fg: C.dim },
          "markup.quote": { fg: C.dim, italic: true },
          keyword: { fg: "#c6a0f6" },
          string: { fg: C.ok },
          comment: { fg: C.dim, italic: true },
          function: { fg: C.accent },
          number: { fg: "#f5a97f" },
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

  return (
    <box flexDirection="column" width="100%" height="100%" paddingLeft={1} paddingRight={1}>
      <Header state={state} spin={spin} />

      <scrollbox flexGrow={1} stickyScroll stickyStart="bottom" paddingTop={1}>
        {state.entries.length === 0 ? <Welcome /> : state.entries.map((e) => <Row key={e.id} entry={e} syntax={syntax} />)}
      </scrollbox>

      {state.phase === "approval" && state.approval && <ApprovalPanel summary={state.approval.summary} />}
      {state.phase === "trust" && <TrustPanel />}

      <box
        border
        borderStyle="rounded"
        borderColor={inputFocused ? C.accent : C.border}
        height={3}
        paddingLeft={1}
        paddingRight={1}
      >
        <input
          key={inputKey}
          focused={inputFocused}
          placeholder={state.phase === "running" ? "Gửi thêm hướng dẫn cho run đang chạy…" : "Hỏi Ru điều gì đó…"}
          onSubmit={(v: string) => {
            setInputKey((k) => k + 1)
            void chat.submit(v)
          }}
        />
      </box>
      <Footer phase={state.phase} />
    </box>
  )
}

function Header({ state, spin }: { state: ChatState; spin: string }) {
  const presetColor = state.preset === "plan" ? C.warn : C.ok
  const phaseText: Record<ChatState["phase"], string> = {
    connecting: `${spin} đang kết nối`,
    idle: "sẵn sàng",
    running: `${spin} đang chạy`,
    approval: "chờ duyệt",
    trust: "chờ tin cậy workspace",
    closed: "mất kết nối",
  }
  return (
    <box flexDirection="row" height={1} justifyContent="space-between">
      <text>
        <span fg={C.accent}>
          <strong>◆ ru</strong>
        </span>
        <span fg={C.dim}>{"  "}{state.model ?? "—"}</span>
      </text>
      <text>
        <span fg={presetColor}>{state.preset}</span>
        <span fg={C.dim}>
          {"  ·  "}
          {state.tokens.input > 0 ? `${fmt(state.tokens.input)}↑ ${fmt(state.tokens.output)}↓  ·  ` : ""}
        </span>
        <span fg={state.phase === "closed" ? C.error : state.phase === "idle" ? C.dim : C.accent}>
          {phaseText[state.phase]}
        </span>
      </text>
    </box>
  )
}

function Welcome() {
  return (
    <box flexDirection="column" paddingLeft={1}>
      <text fg={C.accent}>
        <strong>Ru</strong>
      </text>
      <text fg={C.dim}>Workspace: {process.cwd()}</text>
    </box>
  )
}

function Row({ entry, syntax }: { entry: Entry; syntax: SyntaxStyle }) {
  switch (entry.role) {
    case "user":
      return (
        <box border={["left"]} borderColor={C.user} paddingLeft={1} marginBottom={1}>
          <text fg={C.text}>{entry.text}</text>
        </box>
      )
    case "assistant":
      return (
        <box paddingLeft={2} marginBottom={1}>
          <markdown content={entry.text || " "} syntaxStyle={syntax} streaming={entry.streaming} conceal />
        </box>
      )
    case "tool":
      return (
        <box paddingLeft={2}>
          <text>
            <span fg={C.accent}>⏺ </span>
            <span fg={C.dim}>{entry.text}</span>
          </text>
        </box>
      )
    case "note":
      return (
        <box paddingLeft={2} marginBottom={1}>
          <text fg={C.dim}>
            <em>{entry.text}</em>
          </text>
        </box>
      )
    case "error":
      return (
        <box paddingLeft={2} marginBottom={1}>
          <text fg={C.error}>✗ {entry.text}</text>
        </box>
      )
  }
}

function ApprovalPanel({ summary }: { summary: string }) {
  return (
    <box border borderStyle="rounded" borderColor={C.warn} title=" Cần duyệt " titleColor={C.warn} paddingLeft={1} paddingRight={1} flexDirection="column">
      <text fg={C.text}>{summary || "Tool đang chờ quyền chạy."}</text>
      <text>
        <span fg={C.ok}>1</span>
        <span fg={C.dim}> cho phép một lần   </span>
        <span fg={C.ok}>2</span>
        <span fg={C.dim}> cho phép thư mục trong phiên   </span>
        <span fg={C.error}>3</span>
        <span fg={C.dim}> từ chối</span>
      </text>
    </box>
  )
}

function TrustPanel() {
  return (
    <box border borderStyle="rounded" borderColor={C.warn} title=" Tin cậy workspace? " titleColor={C.warn} paddingLeft={1} paddingRight={1} flexDirection="column">
      <text fg={C.text}>{process.cwd()}</text>
      <text>
        <span fg={C.ok}>y</span>
        <span fg={C.dim}> tin cậy   </span>
        <span fg={C.error}>n</span>
        <span fg={C.dim}> từ chối</span>
      </text>
    </box>
  )
}

function Footer({ phase }: { phase: ChatState["phase"] }) {
  const hints =
    phase === "running"
      ? "enter gửi thêm · esc hủy run · ctrl+c thoát"
      : "enter gửi · tab đổi preset · ctrl+n phiên mới · ctrl+c thoát"
  return (
    <box height={1} paddingLeft={1}>
      <text fg={C.dim}>{hints}</text>
    </box>
  )
}

function fmt(n: number) {
  return n >= 1000 ? `${(n / 1000).toFixed(1)}k` : String(n)
}
