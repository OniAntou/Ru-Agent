// The step after choosing a provider: a masked key prompt, or a browser sign-in that the
// bridge runs in the background while this polls it. The key lives in a ref only: it never
// reaches React state, the transcript, prompt history or a log.
import { useKeyboard, usePaste } from "@opentui/react"
import { useEffect, useRef, useState } from "react"
import type { ChatController, ProviderItem } from "./chat"
import { S } from "./strings"
import { T } from "./theme"

export type ProviderStep = { provider: ProviderItem; mode: "key" | "signIn" }

/** What choosing a provider row leads to. Null: it can be selected straight away. */
export function stepFor(p: ProviderItem): ProviderStep["mode"] | null {
  if (p.sign_in_only) return p.has_key ? null : "signIn"
  return "key"
}

export function ProviderStepPanel({
  step,
  chat,
  onDone,
  onCancel,
}: {
  step: ProviderStep
  chat: ChatController
  /** The provider is selected: the caller opens the model list. */
  onDone: () => void
  onCancel: () => void
}) {
  return step.mode === "key" ? (
    <KeyPrompt provider={step.provider} chat={chat} onDone={onDone} onCancel={onCancel} />
  ) : (
    <SignIn provider={step.provider} chat={chat} onDone={onDone} onCancel={onCancel} />
  )
}

/**
 * One line typed into a card. A masked line lives in a ref only: it never reaches React
 * state, the transcript, prompt history or a log; only its length is state, for the bullets.
 * `onSubmit` gets the line and a way to clear it.
 */
export function useLineInput({
  active,
  masked,
  onSubmit,
  onCancel,
}: {
  active: () => boolean
  masked: boolean
  onSubmit: (value: string, clear: () => void) => void
  onCancel: () => void
}) {
  const value = useRef("")
  const [length, setLength] = useState(0)
  const [shown, setShown] = useState("")
  const set = (v: string) => {
    value.current = v
    setLength(v.length)
    if (!masked) setShown(v)
  }
  // Leaving the card any way drops what was typed.
  useEffect(() => () => void (value.current = ""), [])

  useKeyboard((key) => {
    if (!active()) return
    key.preventDefault()
    if (key.name === "escape") return void (set(""), onCancel())
    if (key.name === "return" || key.name === "kpenter") return onSubmit(value.current, () => set(""))
    if (key.name === "backspace") return set(value.current.slice(0, -1))
    if (key.ctrl && key.name === "u") return set("")
    const ch = key.sequence
    if (!key.ctrl && !key.meta && ch && ch.length === 1 && ch >= " " && ch !== "\x7f") set(value.current + ch)
  })
  usePaste((event) => {
    if (!active()) return
    event.preventDefault()
    // One line: a trailing newline from the clipboard is not part of it.
    set(value.current + new TextDecoder().decode(event.bytes).replace(/[\r\n]+/g, ""))
  })
  return { length, shown }
}

function KeyPrompt({ provider, chat, onDone, onCancel }: { provider: ProviderItem; chat: ChatController; onDone: () => void; onCancel: () => void }) {
  const [busy, setBusy] = useState(false)
  const [signIn, setSignIn] = useState(false)
  const gate = useRef({ busy, signIn })
  gate.current = { busy, signIn }

  const submit = async (typed: string, clear: () => void) => {
    const key = typed.trim()
    if (!key && provider.can_sign_in && !provider.has_key) return setSignIn(true)
    if (!key && !provider.has_key && !provider.key_optional) return
    setBusy(true)
    clear()
    const ok = await chat.selectProvider(provider.choice, key || undefined)
    setBusy(false)
    if (ok) onDone()
  }
  const { length } = useLineInput({
    active: () => !gate.current.signIn && !gate.current.busy,
    masked: true,
    onSubmit: (typed, clear) => void submit(typed, clear),
    onCancel,
  })

  if (signIn) return <SignIn provider={provider} chat={chat} onDone={onDone} onCancel={onCancel} />
  const hint = provider.has_key ? S.panel.keyKeeps : provider.can_sign_in ? S.panel.keySignIn : provider.key_optional ? S.panel.keyOptional : S.panel.keyRequired
  return (
    <Card title={S.panel.keyTitle(provider.label)} keys={S.panel.keyKeys}>
      <text>
        <span fg={T.muted}>{"› "}</span>
        <span fg={T.text}>{"•".repeat(Math.min(length, 48))}</span>
        <span fg={T.faint}>{length === 0 ? hint : ""}</span>
      </text>
      <text fg={T.faint}>{busy ? S.panel.saving : S.panel.keyStays}</text>
    </Card>
  )
}

function SignIn({ provider, chat, onDone, onCancel }: { provider: ProviderItem; chat: ChatController; onDone: () => void; onCancel: () => void }) {
  const [url, setUrl] = useState<string | null>(null)
  const [error, setError] = useState<string | null>(null)
  const live = useRef(true)

  useEffect(() => {
    live.current = true
    let timer: ReturnType<typeof setTimeout> | undefined
    const poll = async () => {
      if (!live.current) return
      const status = await chat.signInStatus().catch((e) => ({ state: "failed", message: e instanceof Error ? e.message : String(e) }))
      if (!live.current) return
      if (status.state === "pending") return void (timer = setTimeout(poll, 1000))
      if (status.state !== "signed_in") return setError(status.message ?? status.state)
      live.current = false
      if (await chat.selectProvider(provider.choice)) onDone()
      else onCancel()
    }
    chat.signInStart(provider.choice).then(
      (started) => {
        if (!live.current) return
        setUrl(started.url)
        timer = setTimeout(poll, 1000)
      },
      (e) => live.current && setError(e instanceof Error ? e.message : String(e)),
    )
    return () => {
      // Closing the card ends the sign-in on the Host too.
      if (live.current) void chat.signInCancel()
      live.current = false
      clearTimeout(timer)
    }
  }, [])

  useKeyboard((key) => {
    key.preventDefault()
    if (key.name === "escape") onCancel()
  })

  return (
    <Card title={S.panel.signInTitle(provider.label)} keys={S.panel.signInKeys}>
      {error ? (
        <text fg={T.err}>{error}</text>
      ) : url ? (
        <>
          <text fg={T.muted}>{S.panel.signInWaiting}</text>
          <text fg={T.cyan}>{url}</text>
        </>
      ) : (
        <text fg={T.faint}>{S.panel.signInStarting}</text>
      )}
    </Card>
  )
}

export function Card({ title, keys, children }: { title: string; keys: [string, string][]; children: React.ReactNode }) {
  return (
    <box
      border
      borderStyle="rounded"
      borderColor={T.faint}
      backgroundColor={T.panel}
      title={title}
      titleColor={T.text}
      flexDirection="column"
      flexShrink={0}
      paddingLeft={2}
      paddingRight={2}
      marginBottom={1}
    >
      {children}
      <text marginTop={1}>
        {keys.map(([k, label], i) => (
          <span key={k}>
            <span fg={T.muted}>{k}</span>
            <span fg={T.faint}>{` ${label}${i < keys.length - 1 ? "   " : ""}`}</span>
          </span>
        ))}
      </text>
    </box>
  )
}
