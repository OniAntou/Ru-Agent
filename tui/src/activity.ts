// Reading the workspace is often many small steps in a row. Drawn one per row they push the
// reply off screen, so a run of them is drawn as one row: what was looked at, and how many.
// Only the drawing changes; each step stays its own entry.
import type { Activity, Entry } from "./chat"
import { S } from "./strings"

/** Steps that only look: listing, searching, reading. Edits, commands and the rest stand alone. */
const LOOKING = new Set(["explore", "search", "analyze"])
/** Names shown on a grouped row before the rest are counted. */
const SHOWN_TARGETS = 3

const groupable = (e: Entry) =>
  e.role === "activity" &&
  !!e.act &&
  LOOKING.has(e.act.kind) &&
  (e.act.state === "started" || e.act.state === "completed") &&
  !e.act.todos

/**
 * A plan update arrives as two rows: the tool's own ("Plan", no list) and the plan it wrote.
 * The bare one says nothing the other does not, so it is not drawn, unless it failed: then
 * no plan follows it.
 */
export function hideBarePlans(entries: Entry[]): Entry[] {
  return entries.filter((e) => !(e.act?.kind === "todo" && !e.act.todos && e.act.state !== "failed"))
}

/**
 * The transcript as drawn: two or more looking steps in a row become one entry, keyed by the
 * first so the row keeps its place while the run grows. A failed or waiting step is not
 * grouped, so it stays visible on its own row.
 */
export function groupLooks(entries: Entry[]): Entry[] {
  const out: Entry[] = []
  for (let i = 0; i < entries.length; ) {
    let j = i
    while (j < entries.length && groupable(entries[j]!)) j++
    if (j - i >= 2) {
      out.push({ ...entries[i]!, act: merge(entries.slice(i, j).map((e) => e.act!)) })
      i = j
    } else {
      out.push(entries[i]!)
      i++
    }
  }
  return out
}

function merge(steps: Activity[]): Activity {
  const labels = new Set(steps.map((s) => s.label))
  const kinds = new Set(steps.map((s) => s.kind))
  const targets = [...new Set(steps.map((s) => s.target).filter((t): t is string => !!t))]
  const running = steps.some((s) => s.state === "started")
  const shown = targets.slice(0, SHOWN_TARGETS).join(", ")
  const more = targets.length - SHOWN_TARGETS
  return {
    activityId: steps[0]!.activityId,
    kind: kinds.size === 1 ? steps[0]!.kind : "explore",
    state: running ? "started" : "completed",
    label: labels.size === 1 ? steps[0]!.label : S.explored,
    target: more > 0 ? `${shown} ${S.more(more)}` : shown || undefined,
    durationMs: running ? undefined : steps.reduce((sum, s) => sum + (s.durationMs ?? 0), 0),
    steps: steps.length,
    startedAt: steps[0]!.startedAt,
  }
}
