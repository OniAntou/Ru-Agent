// The three settings panels as picker data. Each loader reads the bridge once;
// each pick is one controller call.
import type { ChatController, ModelGroup, ProviderItem, ReasoningSnapshot, SessionSummary } from "./chat"
import type { PickData, PickItem } from "./panel"
import { type SettingsKind, settingsPanel } from "./settings"
import { S } from "./strings"

export type PanelKind = "model" | "provider" | "reasoning" | "sessions" | SettingsKind

export interface PanelSpec<Next = void> {
  title: string
  load: () => Promise<PickData>
  /** Settings picks resolve to what comes next; the other panels close on a pick. */
  pick: (item: PickItem) => Next | Promise<Next>
  /** Rows this panel can delete: why one cannot go, and how to delete it. */
  remove?: {
    refuse: (item: PickItem) => string | undefined
    /** Resolves to the row's new form when it stays, nothing when it goes, or "close" to close the panel. */
    run: (item: PickItem) => Promise<PickItem | void | "close">
    /** What ctrl+d does here; a session is deleted by default. */
    words?: { key: [string, string]; confirm: (label: string) => string; busy: string }
  }
}

/** `scope`: a backend whose models alone the model panel lists, after /provider chose it. */
export function panelFor(kind: PanelKind, chat: ChatController, scope?: string): PanelSpec<unknown> {
  if (kind === "settings" || kind.startsWith("settings:")) return settingsPanel(kind as SettingsKind, chat)
  switch (kind) {
    case "model":
      return {
        title: S.panel.modelTitle,
        load: async () => {
          const catalog = await chat.listModels()
          if (catalog.groups.length === 0) return { items: [], note: S.panel.modelNone }
          const scoped = scope ? catalog.groups.filter((g) => g.wire_choice === scope || g.backend === scope) : []
          const groups = scoped.length > 0 ? scoped : catalog.groups
          const items: PickItem[] = []
          groups.forEach((group, g) => {
            const section = group.error ? `${group.display} · ${group.error}` : group.display
            for (const m of group.models) {
              items.push({
                key: `${g}:${m.id}`,
                label: m.id,
                section,
                current: group.current && m.id === catalog.model,
                disabled: !m.supported,
                detail: m.supported ? undefined : S.panel.unsupported,
                value: { group, model: m.id },
              })
            }
            // A provider whose catalog failed stays visible under its own heading.
            if (group.models.length === 0)
              items.push({ key: `${g}:`, label: group.error ?? S.panel.empty, section: group.display, disabled: true })
          })
          return { items }
        },
        pick: (item) => {
          const { group, model } = item.value as { group: ModelGroup; model: string }
          void chat.selectModel(group, model)
        },
      }
    case "provider":
      return {
        title: S.panel.providerTitle,
        load: async () => {
          const list = await chat.listProviders()
          return {
            note: list.catalog_unavailable ? S.panel.providerCatalogUnavailable : undefined,
            items: list.items.map((p) => ({
              key: p.choice,
              label: p.label,
              section: S.panel.providerSections[p.section] ?? p.section,
              current: p.current,
              detail: p.has_key ? S.panel.providerReady : p.can_sign_in ? S.panel.providerBrowser : undefined,
              value: p,
            })),
          }
        },
        // The app takes the next step: a key prompt or a browser sign-in.
        pick: () => {},
        remove: {
          refuse: (item) => ((item.value as ProviderItem).has_key ? undefined : S.panel.noSavedKey),
          run: async (item) => {
            const flags = await chat.removeProvider(item.key)
            const p = { ...(item.value as ProviderItem), ...flags }
            return {
              ...item,
              value: p,
              section: S.panel.providerSections[p.section] ?? p.section,
              detail: p.can_sign_in ? S.panel.providerBrowser : undefined,
            }
          },
          words: { key: S.panel.removeKey, confirm: S.panel.confirmRemoveKey, busy: S.panel.removingKey },
        },
      }
    case "reasoning": {
      let snapshot: ReasoningSnapshot | undefined
      return {
        title: S.panel.reasoningTitle(""),
        load: async () => {
          snapshot = await chat.getReasoning()
          // default is always accepted, even when the catalog lists no level.
          const levels = ["default", ...snapshot.options.filter((o) => o !== "default")]
          return {
            title: S.panel.reasoningTitle(snapshot.model ?? "?"),
            note: snapshot.options.length === 0 ? S.panel.reasoningNone : undefined,
            items: levels.map((level) => ({
              key: level,
              label: level,
              current: level === snapshot!.effort,
              detail: level === "default" ? S.panel.reasoningDefault : undefined,
            })),
          }
        },
        pick: (item) => snapshot && void chat.setReasoning(snapshot, item.key),
      }
    }
    case "sessions":
      return {
        title: S.panel.sessionsTitle,
        load: async () => {
          // Newest first, so each day's heading appears once.
          const sessions = [...(await chat.listSessions())].sort((a, b) => stamp(b) - stamp(a))
          const now = new Date()
          return {
            items: sessions.map((s) => ({
              section: dayGroup(s.updated_at, now),
              key: s.id,
              label: s.title?.trim() || S.panel.untitled,
              detail: sessionDetail(s),
              // Still found by its folder when filtering.
              search: s.workspace_label ?? undefined,
              current: s.id === chat.state.sessionId,
              value: s,
            })),
          }
        },
        pick: (item) => void chat.resumeSession(item.value as SessionSummary),
        remove: {
          refuse: (item) => ((item.value as SessionSummary).is_agent_running ? S.panel.cantDeleteRunning : undefined),
          run: async (item) => {
            const open = item.key === chat.state.sessionId
            await chat.deleteSession(item.key)
            // The open session is gone: back to the start screen, as /new.
            if (!open) return
            chat.newSession()
            return "close"
          },
        },
      }
  }
  throw new Error(`unknown panel: ${kind}`)
}

/** Only when it was last used; the folder and size stay out of the list. */
function sessionDetail(s: SessionSummary) {
  return s.updated_at ? ago(s.updated_at) : ""
}

function stamp(s: SessionSummary) {
  const t = Date.parse(s.updated_at ?? "")
  return Number.isFinite(t) ? t : 0
}

/** Today, Yesterday, the previous 7 and 30 days, then Older, by local calendar day. */
export function dayGroup(iso: string | undefined, now: Date) {
  const t = Date.parse(iso ?? "")
  if (!Number.isFinite(t)) return S.panel.days.older
  const day = (d: Date) => new Date(d.getFullYear(), d.getMonth(), d.getDate()).getTime()
  const days = Math.round((day(now) - day(new Date(t))) / 86_400_000)
  if (days <= 0) return S.panel.days.today
  if (days === 1) return S.panel.days.yesterday
  if (days < 7) return S.panel.days.week
  if (days < 30) return S.panel.days.month
  return S.panel.days.older
}

function ago(iso: string) {
  const ms = Date.now() - Date.parse(iso)
  if (!Number.isFinite(ms) || ms < 0) return ""
  const m = Math.floor(ms / 60000)
  if (m < 1) return S.panel.justNow
  if (m < 60) return S.panel.ago(m, "m")
  const h = Math.floor(m / 60)
  if (h < 24) return S.panel.ago(h, "h")
  return S.panel.ago(Math.floor(h / 24), "d")
}
