// The three settings panels as picker data. Each loader reads the bridge once;
// each pick is one controller call.
import type { ChatController, ModelGroup, ReasoningSnapshot, SessionSummary } from "./chat"
import type { PickData, PickItem } from "./panel"
import { S } from "./strings"

export type PanelKind = "model" | "reasoning" | "sessions"

export interface PanelSpec {
  title: string
  load: () => Promise<PickData>
  pick: (item: PickItem) => void
  /** Rows this panel can delete: why one cannot go, and how to delete it. */
  remove?: { refuse: (item: PickItem) => string | undefined; run: (item: PickItem) => Promise<void> }
}

export function panelFor(kind: PanelKind, chat: ChatController): PanelSpec {
  switch (kind) {
    case "model":
      return {
        title: S.panel.modelTitle,
        load: async () => {
          const catalog = await chat.listModels()
          if (catalog.groups.length === 0) return { items: [], note: S.panel.modelNone }
          const items: PickItem[] = []
          catalog.groups.forEach((group, g) => {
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
          const sessions = await chat.listSessions()
          return {
            items: sessions.map((s) => ({
              key: s.id,
              label: s.title?.trim() || S.panel.untitled,
              detail: sessionDetail(s),
              current: s.id === chat.state.sessionId,
              value: s,
            })),
          }
        },
        pick: (item) => void chat.resumeSession(item.value as SessionSummary),
        remove: {
          refuse: (item) =>
            item.key === chat.state.sessionId
              ? S.panel.cantDeleteOpen
              : (item.value as SessionSummary).is_agent_running
                ? S.panel.cantDeleteRunning
                : undefined,
          run: (item) => chat.deleteSession(item.key),
        },
      }
  }
}

function sessionDetail(s: SessionSummary) {
  const parts: string[] = []
  if (s.workspace_label) parts.push(s.workspace_label)
  if (s.message_count !== undefined) parts.push(S.panel.messages(s.message_count))
  if (s.updated_at) parts.push(ago(s.updated_at))
  return parts.join(" · ")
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
