import { useKeyboard } from "@opentui/react"
import { useEffect, useMemo, useRef, useState } from "react"
import { S } from "./strings"
import { T } from "./theme"

export interface PickItem {
  key: string
  label: string
  detail?: string
  /** Consecutive items with the same section sit under one heading. */
  section?: string
  disabled?: boolean
  current?: boolean
  /** Extra text the filter matches but the row does not show. */
  search?: string
  value?: unknown
}

export interface PickData {
  items: PickItem[]
  title?: string
  note?: string
}

type Row = { kind: "header"; text: string } | { kind: "item"; item: PickItem; index: number }

/**
 * A filterable list card above the composer. It loads once when opened and
 * drops a result that arrives after it closed.
 */
export function PickerPanel({
  title,
  load,
  onPick,
  onClose,
  maxRows,
  remove,
}: {
  title: string
  load: () => Promise<PickData>
  onPick: (item: PickItem) => void
  onClose: () => void
  maxRows: number
  remove?: {
    refuse: (item: PickItem) => string | undefined
    /** Resolves to the row's new form when it stays, nothing when it goes, or "close" to close the panel. */
    run: (item: PickItem) => Promise<PickItem | void | "close">
    /** What ctrl+d does here; a session is deleted by default. */
    words?: { key: [string, string]; confirm: (label: string) => string; busy: string }
  }
}) {
  const [data, setData] = useState<PickData | null>(null)
  const [error, setError] = useState<string | null>(null)
  const [filter, setFilter] = useState("")
  const [selected, setSelectedState] = useState(-1)
  // Deleting takes two presses: the first names the row, the second deletes it.
  const [notice, setNotice] = useState<{ text: string; tone: "warn" | "err" | "muted" } | null>(null)
  const armedRef = useRef<string | null>(null)
  const arm = (key: string | null) => {
    armedRef.current = key
  }
  // Keys can arrive faster than renders: enter right after an arrow must see the move.
  const selectedRef = useRef(-1)
  const itemsRef = useRef<PickItem[]>([])
  const setSelected = (i: number) => {
    selectedRef.current = i
    setSelectedState(i)
  }

  useEffect(() => {
    let open = true
    load().then(
      (d) => open && setData(d),
      (e) => open && setError(e instanceof Error ? e.message : String(e)),
    )
    return () => {
      open = false
    }
  }, [])

  const items = useMemo(() => {
    const all = data?.items ?? []
    const needle = filter.trim().toLowerCase()
    if (!needle) return all
    return all.filter((i) => `${i.label} ${i.detail ?? ""} ${i.section ?? ""} ${i.search ?? ""}`.toLowerCase().includes(needle))
  }, [data, filter])

  itemsRef.current = items
  const pickable = (i: number) => !!itemsRef.current[i] && !itemsRef.current[i].disabled

  // A new list or filter starts on the current item, else the first choosable one.
  useEffect(() => {
    const current = items.findIndex((i) => i.current && !i.disabled)
    setSelected(current >= 0 ? current : items.findIndex((i) => !i.disabled))
  }, [items])

  const move = (step: number) => {
    const count = itemsRef.current.length
    let i = selectedRef.current
    for (let n = 0; n < count; n++) {
      i = Math.min(count - 1, Math.max(0, i + step))
      if (pickable(i)) return setSelected(i)
      if (i === 0 || i === count - 1) break
    }
  }

  const deleteSelected = (key: { preventDefault: () => void }) => {
    key.preventDefault()
    const item = itemsRef.current[selectedRef.current]
    if (!remove || !item) return
    const refusal = remove.refuse(item)
    if (refusal) return setNotice({ text: refusal, tone: "err" })
    if (armedRef.current !== item.key) {
      arm(item.key)
      return setNotice({ text: (remove.words?.confirm ?? S.panel.confirmDelete)(item.label), tone: "warn" })
    }
    arm(null)
    setNotice({ text: remove.words?.busy ?? S.panel.deleting, tone: "muted" })
    remove.run(item).then(
      (kept) => {
        setNotice(null)
        if (kept === "close") return onClose()
        // A row that stays (a provider without its key) comes back changed, at the top
        // of its new section if it moved; others go.
        setData((d) => {
          if (!d) return d
          const rest = d.items.filter((i) => i.key !== item.key)
          if (!kept) return { ...d, items: rest }
          if (kept.section === item.section) return { ...d, items: d.items.map((i) => (i.key === item.key ? kept : i)) }
          const at = rest.findIndex((i) => i.section === kept.section)
          return { ...d, items: at < 0 ? [...rest, kept] : [...rest.slice(0, at), kept, ...rest.slice(at)] }
        })
      },
      (e) => setNotice({ text: e instanceof Error ? e.message : String(e), tone: "err" }),
    )
  }

  useKeyboard((key) => {
    if (remove && key.ctrl && key.name === "d") return deleteSelected(key)
    // Any other key steps back from a pending delete.
    if (armedRef.current) {
      arm(null)
      setNotice(null)
    }
    if (key.name === "escape") onClose()
    else if (key.name === "up") move(-1)
    else if (key.name === "down") move(1)
    else if (key.name === "pageup") move(-maxRows)
    else if (key.name === "pagedown") move(maxRows)
  })

  const rows: Row[] = []
  let section: string | undefined
  items.forEach((item, index) => {
    if (item.section && item.section !== section) rows.push({ kind: "header", text: item.section })
    section = item.section
    rows.push({ kind: "item", item, index })
  })

  // Keep the selected row, and its heading when it fits, inside the window.
  const at = rows.findIndex((r) => r.kind === "item" && r.index === selected)
  const start = Math.max(0, Math.min(at - Math.floor(maxRows / 2), rows.length - maxRows))
  const shown = rows.slice(start, start + maxRows)

  return (
    <box
      border
      borderStyle="rounded"
      borderColor={T.line}
      backgroundColor={T.panel}
      title={data?.title ?? title}
      titleColor={T.text}
      flexDirection="column"
      flexShrink={0}
      paddingLeft={2}
      paddingRight={2}
      marginBottom={1}
    >
      <box flexDirection="row" height={1}>
        <text fg={T.muted} width={2}>
          ⌕
        </text>
        <box flexGrow={1} flexShrink={1} minWidth={0} overflow="hidden" height={1}>
          <input
            width="100%"
            focused
            backgroundColor={T.panel}
            focusedBackgroundColor={T.panel}
            textColor={T.text}
            focusedTextColor={T.text}
            placeholderColor={T.faint}
            cursorColor={T.violet}
            placeholder={S.panel.filter}
            onInput={setFilter}
            onSubmit={() => pickable(selectedRef.current) && onPick(itemsRef.current[selectedRef.current])}
          />
        </box>
      </box>
      {data?.note ? <text fg={T.muted}>{data.note}</text> : null}
      {notice ? <text fg={notice.tone === "err" ? T.err : notice.tone === "warn" ? T.warn : T.muted}>{notice.text}</text> : null}
      <box flexDirection="column" marginTop={1}>
        {error ? (
          <text fg={T.err}>{error}</text>
        ) : !data ? (
          <text fg={T.faint}>{S.panel.loading}</text>
        ) : rows.length === 0 ? (
          <text fg={T.faint}>{S.panel.empty}</text>
        ) : (
          shown.map((row, i) =>
            row.kind === "header" ? (
              <text key={`h${start + i}`} fg={T.accent}>
                {row.text}
              </text>
            ) : (
              <ItemRow key={row.item.key} item={row.item} active={row.index === selected} />
            ),
          )
        )}
      </box>
      <text marginTop={1}>
        {(remove ? [...S.panel.keys, remove.words?.key ?? S.panel.deleteKey] : S.panel.keys).map(([k, label], i, keys) => (
          <span key={k}>
            <span fg={T.muted}>{k}</span>
            <span fg={T.faint}>{` ${label}${i < keys.length - 1 ? "   " : ""}`}</span>
          </span>
        ))}
        {rows.length > maxRows ? <span fg={T.faint}>{`   ${selected + 1}/${items.length}`}</span> : null}
      </text>
    </box>
  )
}

function ItemRow({ item, active }: { item: PickItem; active: boolean }) {
  // Names read in the text colour; only a section, the caret and the in-use dot take the accent.
  const fg = item.disabled ? T.faint : active ? T.bright : T.text
  return (
    <box flexDirection="row" height={1} backgroundColor={active ? T.raised : undefined} justifyContent="space-between">
      {/* A caret marks the highlighted row; a dot marks the one in use. */}
      <text fg={fg} wrapMode="none" truncate flexShrink={1} minWidth={0}>
        <span fg={active ? T.accent : T.panel}>{active ? "› " : "  "}</span>
        {item.current ? <span fg={T.ok}>{"● "}</span> : <span>{"  "}</span>}
        {active ? <strong>{item.label}</strong> : item.label}
      </text>
      <text fg={item.disabled ? T.faint : T.muted} flexShrink={0} paddingLeft={2}>
        {item.detail ?? ""}
      </text>
    </box>
  )
}
