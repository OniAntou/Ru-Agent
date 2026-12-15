// The /settings panel: the Host settings the GUI's Settings page also edits (the model
// fallback chain, the auto-compaction triggers, the web search provider) and the open
// session's advisor. The list shows each value; a pick opens that setting's own list, and a
// value to type opens a one-line card. Every save goes straight to the Host.
import { useRef, useState } from "react"
import type { ChatController, FallbackEntry, ModelGroup, PanelSettings } from "./chat"
import type { PickData, PickItem } from "./panel"
import type { PanelSpec } from "./panels"
import { Card, useLineInput } from "./provider"
import { S } from "./strings"
import { T, THEMES, type ThemeName, setTheme, themeName } from "./theme"

export type SettingsKind =
  | "settings"
  | "settings:fallback1"
  | "settings:fallback2"
  | "settings:advisor"
  | "settings:compactRun"
  | "settings:compactSub"
  | "settings:search"
  | "settings:theme"

/** A value the settings panel asks for as typed text. */
export type SettingsStep = { mode: "tokens"; agent: "run" | "subagent" } | { mode: "searchKey"; provider: string }

/** What a settings pick leads to: another list, a card to type into, or back to the list. */
export type SettingsNext = SettingsKind | SettingsStep | void

const S2 = S.settings

/** Trigger choices offered before "Custom…"; the Host accepts 32k to 100M. */
const TOKEN_CHOICES = [64_000, 128_000, 200_000, 400_000, 1_000_000]

export function settingsPanel(kind: SettingsKind, chat: ChatController): PanelSpec<SettingsNext> {
  switch (kind) {
    case "settings":
      return {
        title: S2.title,
        load: async () => rows(await chat.getSettings(), chat),
        pick: (item) => `settings:${item.key}` as SettingsKind,
      }
    case "settings:fallback1":
    case "settings:fallback2": {
      const slot = kind === "settings:fallback1" ? 0 : 1
      let chain: FallbackEntry[] = []
      return {
        title: slot === 0 ? S2.fallbackFirstTitle : S2.fallbackSecondTitle,
        load: async () => {
          const [settings, catalog] = await Promise.all([chat.getSettings(), chat.listModels()])
          chain = settings.fallback
          return modelChoices(catalog.groups, chain[slot], S2.none)
        },
        pick: async (item) => {
          const picked = item.value as { group: ModelGroup; model: string } | undefined
          // The other model keeps its own effort; a newly chosen one starts at the default.
          const next = chain.filter((_, i) => i !== slot)
          if (picked) next.splice(Math.min(slot, next.length), 0, { backend: picked.group.backend, model: picked.model })
          await chat.setFallback(next)
        },
      }
    }
    case "settings:advisor":
      return {
        title: S2.advisorTitle,
        load: async () => {
          const [settings, catalog] = await Promise.all([chat.getSettings(), chat.listModels()])
          return modelChoices(catalog.groups, settings.advisor ?? undefined, S2.off)
        },
        pick: async (item) => {
          const picked = item.value as { group: ModelGroup; model: string } | undefined
          await chat.setAdvisor(picked ? { backend: picked.group.backend, model: picked.model } : null)
        },
      }
    case "settings:compactRun":
    case "settings:compactSub": {
      const agent = kind === "settings:compactRun" ? "run" : "subagent"
      return {
        title: agent === "run" ? S2.compactRunTitle : S2.compactSubTitle,
        load: async () => {
          const current = (await chat.getSettings()).compaction[agent]
          const items: PickItem[] = [
            { key: "auto", label: S2.automatic, detail: S2.automaticDetail, current: current === null },
            ...TOKEN_CHOICES.map((n) => ({ key: String(n), label: S2.tokens(n), current: current === n, value: n })),
            {
              key: "custom",
              label: S2.custom,
              detail: current !== null && !TOKEN_CHOICES.includes(current) ? S2.tokens(current) : S2.customDetail,
              current: current !== null && !TOKEN_CHOICES.includes(current),
            },
          ]
          return { items }
        },
        pick: async (item) => {
          if (item.key === "custom") return { mode: "tokens", agent }
          await chat.setCompaction(agent, item.key === "auto" ? null : (item.value as number))
        },
      }
    }
    case "settings:theme":
      return {
        title: S2.themeTitle,
        load: async () => ({
          items: (Object.keys(THEMES) as ThemeName[]).map((name) => ({
            key: name,
            label: S2.themeNames[name],
            detail: S2.themeDetails[name],
            current: name === themeName(),
          })),
        }),
        pick: (item) => {
          // Kept for the next start; a file that cannot be written still changes this run.
          if (!setTheme(item.key as ThemeName, true)) chat.note(S2.themeNotSaved)
        },
      }
    case "settings:search": {
      let settings: PanelSettings | undefined
      return {
        title: S2.searchTitle,
        load: async () => {
          settings = await chat.getSettings()
          const { provider, keys, providers } = settings.web_search
          return {
            items: [
              { key: "", label: S2.freeEngines, detail: S2.freeEnginesDetail, current: provider === null },
              ...providers.map((id) => ({
                key: id,
                label: S2.searchName(id),
                current: id === provider,
                detail: keys.includes(id) ? (id === provider ? S2.keyReplace : S2.keySaved) : S2.keyNeeded,
              })),
            ],
          }
        },
        pick: async (item) => {
          if (!item.key) return void (await chat.setWebSearch(null))
          const search = settings?.web_search
          // A provider with no stored key asks for one; picking the current one replaces its key.
          if (!search?.keys.includes(item.key) || search.provider === item.key) return { mode: "searchKey", provider: item.key }
          await chat.setWebSearch(item.key)
        },
      }
    }
  }
}

function rows(settings: PanelSettings, chat: ChatController): PickData {
  const [first, second] = settings.fallback
  const { provider, keys } = settings.web_search
  const advisorOpen = "advisor" in settings
  return {
    items: [
      // Local to this terminal, so it reads without the Host.
      { section: S2.appearanceSection, key: "theme", label: S2.theme, detail: S2.themeNames[themeName()] },
      { section: S2.fallbackSection, key: "fallback1", label: S2.fallbackFirst, detail: first ? modelName(first) : S2.none },
      { section: S2.fallbackSection, key: "fallback2", label: S2.fallbackSecond, detail: second ? modelName(second) : S2.none },
      { section: S2.compactSection, key: "compactRun", label: S2.compactRun, detail: tokensDetail(settings.compaction.run) },
      { section: S2.compactSection, key: "compactSub", label: S2.compactSub, detail: tokensDetail(settings.compaction.subagent) },
      {
        section: S2.searchSection,
        key: "search",
        label: S2.searchProvider,
        detail: provider ? `${S2.searchName(provider)}${keys.includes(provider) ? "" : ` · ${S2.keyNeeded}`}` : S2.freeEngines,
      },
      {
        section: S2.advisorSection,
        key: "advisor",
        label: S2.advisor,
        // A session's own: on the start screen there is none to set yet.
        disabled: !advisorOpen || !chat.state.sessionId,
        detail: !advisorOpen || !chat.state.sessionId ? S2.advisorNeedsSession : settings.advisor ? modelName(settings.advisor) : S2.off,
      },
    ],
  }
}

/** Every connected model, with a first row that clears the choice. */
function modelChoices(groups: ModelGroup[], current: { backend: string; model: string } | undefined, clear: string): PickData {
  const items: PickItem[] = [{ key: "", label: clear, current: !current }]
  groups.forEach((group, g) => {
    for (const m of group.models) {
      if (!m.supported) continue
      items.push({
        key: `${g}:${m.id}`,
        label: m.id,
        section: group.display,
        current: !!current && current.backend === group.backend && current.model === m.id,
        value: { group, model: m.id },
      })
    }
  })
  return { items, note: groups.length === 0 ? S.panel.modelNone : undefined }
}

const modelName = (m: { backend: string; model: string }) => `${m.model} · ${m.backend}`
const tokensDetail = (n: number | null) => (n === null ? S2.automatic : S2.tokens(n))

/** "250000", "250k", "1.5m": whole tokens, or null when it does not read as a count. */
export function parseTokens(text: string): number | null {
  const m = text.trim().toLowerCase().replace(/[,_\s]/g, "").match(/^(\d+(?:\.\d+)?)([km]?)$/)
  if (!m) return null
  const n = Math.round(Number(m[1]) * (m[2] === "k" ? 1_000 : m[2] === "m" ? 1_000_000 : 1))
  return Number.isSafeInteger(n) && n > 0 ? n : null
}

/** The one-line card for a value to type: a token count, or a search key (masked). */
export function SettingsInput({
  step,
  chat,
  onDone,
  onCancel,
}: {
  step: SettingsStep
  chat: ChatController
  onDone: () => void
  onCancel: () => void
}) {
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const busyRef = useRef(false)
  const masked = step.mode === "searchKey"

  const submit = async (typed: string, clear: () => void) => {
    if (step.mode === "tokens") {
      const tokens = parseTokens(typed)
      if (tokens === null) return setError(S2.tokensInvalid)
      busyRef.current = true
      setBusy(true)
      const ok = await chat.setCompaction(step.agent, tokens)
      busyRef.current = false
      setBusy(false)
      return ok ? onDone() : setError(S2.notSaved)
    }
    const key = typed.trim()
    if (!key) return setError(S2.keyEmpty)
    busyRef.current = true
    setBusy(true)
    clear()
    const ok = await chat.setWebSearch(step.provider, key)
    busyRef.current = false
    setBusy(false)
    if (ok) onDone()
    else setError(S2.notSaved)
  }
  const { length, shown } = useLineInput({
    active: () => !busyRef.current,
    masked,
    onSubmit: (typed, clear) => {
      setError(null)
      void submit(typed, clear)
    },
    onCancel,
  })

  const title = step.mode === "tokens" ? S2.tokensTitle(step.agent) : S.panel.keyTitle(S2.searchName(step.provider))
  const hint = step.mode === "tokens" ? S2.tokensHint : S2.keyHint
  return (
    <Card title={title} keys={S.panel.keyKeys}>
      <text>
        <span fg={T.muted}>{"› "}</span>
        <span fg={T.text}>{masked ? "•".repeat(Math.min(length, 48)) : shown}</span>
        <span fg={T.faint}>{length === 0 ? hint : ""}</span>
      </text>
      {error ? <text fg={T.err}>{error}</text> : <text fg={T.faint}>{busy ? S2.saving : masked ? S.panel.keyStays : S2.tokensNote}</text>}
    </Card>
  )
}
