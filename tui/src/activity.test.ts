import { expect, test } from "bun:test"
import { groupLooks } from "./activity"
import type { Activity, Entry } from "./chat"

let id = 0
const step = (kind: string, target: string, state: Activity["state"] = "completed", label = "View", durationMs = 10): Entry => ({
  id: ++id,
  role: "activity",
  text: "",
  act: { activityId: `a${id}`, kind, state, label, target, durationMs, startedAt: 0 },
})
const note = (): Entry => ({ id: ++id, role: "thinking", text: "" })

test("looking steps in a row draw as one row with their targets and total time", () => {
  const rows = groupLooks([step("analyze", "a.ts"), step("analyze", "b.ts"), step("analyze", "a.ts", "completed", "View", 30)])
  expect(rows).toHaveLength(1)
  expect(rows[0]!.act).toMatchObject({ label: "View", target: "a.ts, b.ts", steps: 3, durationMs: 50, state: "completed" })
})

test("mixed looks read as Explore and count what is not named", () => {
  const rows = groupLooks([
    step("search", "foo", "completed", "Search"),
    step("analyze", "a.ts"),
    step("explore", "src", "completed", "List"),
    step("analyze", "b.ts"),
  ])
  expect(rows[0]!.act).toMatchObject({ label: "Explore", kind: "explore", target: "foo, a.ts, src +1", steps: 4 })
})

test("a running step keeps the group running, and the group keeps its first row's key", () => {
  const first = step("analyze", "a.ts")
  const rows = groupLooks([first, step("analyze", "b.ts", "started")])
  expect(rows[0]!.id).toBe(first.id)
  expect(rows[0]!.act).toMatchObject({ state: "started", durationMs: undefined })
})

test("a single look, edits, commands, failures and other rows break the run", () => {
  const failed = step("analyze", "c.ts", "failed")
  const rows = groupLooks([step("analyze", "a.ts"), note(), step("analyze", "b.ts"), step("edit", "b.ts", "completed", "Edit"), failed, step("terminal", "ls", "completed", "Terminal")])
  expect(rows.map((r) => r.act?.steps)).toEqual([undefined, undefined, undefined, undefined, undefined, undefined])
  expect(rows).toContain(failed)
})

import { shortCommand } from "./chat"

test("a long command is cut at its end, never in the middle", () => {
  const long = "$dir = Join-Path (Get-Location) 'ExXM-AI-Trader'; $t = Get-ScheduledTask -TaskName RuGoal -ErrorAction SilentlyContinue; if ($t) { 'EXISTS' }"
  const short = shortCommand(long)
  expect(short.length).toBe(72)
  expect(short.endsWith("…")).toBe(true)
  expect(short.startsWith("$dir = Join-Path (Get-Location)")).toBe(true)
})

test("a script shows its first line and how many lines are left out", () => {
  expect(shortCommand("\n  cd src\n  bun   test --watch\n\n  echo done\n")).toBe("cd src  +2 lines")
  expect(shortCommand("git status")).toBe("git status")
})
