import { testRender } from "@opentui/react/test-utils"
import { afterEach, expect, test } from "bun:test"
import { App } from "./app"
import { ChatController } from "./chat"
import { fakeRpc, frames } from "./testing/fake-rpc"
import { tmpdir } from "node:os"
import { join } from "node:path"
import { existsSync, readFileSync, rmSync } from "node:fs"
import { T, THEMES, setTheme } from "./theme"

// A theme saved by a test goes to a scratch file, never the user's own.
const PREFS = join(tmpdir(), `ru-tui-prefs-${process.pid}.json`)
process.env.RU_TUI_PREFS = PREFS

let teardown: (() => Promise<void>) | undefined
afterEach(async () => {
  await teardown?.()
  teardown = undefined
  setTheme("ru")
  rmSync(PREFS, { force: true })
})

type Setup = Awaited<ReturnType<typeof testRender>>

// The test renderer does not run a frame loop: render, then read the frame.
async function frameWith(t: Setup, needle: string): Promise<string> {
  let frame = ""
  for (let i = 0; i < 50; i++) {
    await t.renderOnce()
    frame = t.captureCharFrame()
    if (frame.includes(needle)) return frame
    await Bun.sleep(10)
  }
  throw new Error(`frame never showed ${JSON.stringify(needle)}:\n${frame}`)
}

async function setup(width = 90, height = 24) {
  const rpc = fakeRpc()
  const chat = new ChatController("D:/work", rpc as any)
  await chat.connect()
  const t = await testRender(<App chat={chat} onExit={() => {}} />, { width, height })
  teardown = () => t.renderer.destroy() as any
  await t.renderOnce()
  return { rpc, chat, t }
}

test("enter submits the draft, clears the input and starts a run", async () => {
  const { rpc, t } = await setup()
  await t.mockInput.typeText("hello ru")
  t.mockInput.pressEnter()
  await t.waitFor(() => rpc.calls.some((c) => c.method === "run.start"))
  const start = rpc.calls.find((c) => c.method === "run.start")!
  expect(start.params.prompt).toBe("hello ru")
  expect(start.params.preset).toBe("standard")
  const frame = await frameWith(t, "Working")
  // The header names the session after it; below it the prompt shows once,
  // as the user row, and the input is empty again.
  const [header, ...body] = frame.split("\n")
  expect(header).toContain("hello ru")
  expect(body.join("\n").split("hello ru").length - 1).toBe(1)
})

test("tab switches the preset shown in the header", async () => {
  const { chat, t } = await setup()
  t.mockInput.pressTab()
  await t.waitFor(() => chat.state.preset === "plan")
  // The badge, not any text that happens to contain the word.
  const frame = await frameWith(t, " PLAN ")
  expect(frame).not.toContain(" STANDARD ")
})

test("the home screen puts the composer under the title, with no key table", async () => {
  const { t } = await setup(100, 40)
  const frame = await frameWith(t, "Coding agent for Windows")
  const lines = frame.split("\n")
  const tagline = lines.findIndex((l) => l.includes("Coding agent for Windows"))
  const composer = lines.findIndex((l) => l.includes("Ask Ru"))
  expect(composer).toBeGreaterThan(tagline)
  expect(composer - tagline).toBeLessThan(6)
  // The composer sits near the middle, not on the last rows.
  expect(composer).toBeLessThan(lines.length - 10)
  expect(frame).not.toContain("earlier prompts")
  // Under the composer, only the keys a first look would not guess.
  expect(frame).toContain("/ commands")
  expect(frame).not.toContain("ctrl+c quit")
  expect(frame).not.toContain("history")
})

test("the first prompt moves the composer to the bottom", async () => {
  const { t, rpc } = await setup(100, 40)
  await t.mockInput.typeText("hi")
  t.mockInput.pressEnter()
  await t.waitFor(() => rpc.calls.some((c) => c.method === "run.attach"))
  for (let n = 0; n < 5; n++) await t.renderOnce()
  const lines = t.captureCharFrame().split("\n")
  const composer = lines.findIndex((l) => l.includes("Ask Ru") || l.includes("Steer the running"))
  expect(composer).toBeGreaterThan(lines.length - 8)
  expect(lines.join("\n")).toContain("esc stop")
})

test("streamed deltas render as assistant text", async () => {
  const { rpc, t } = await setup()
  await t.mockInput.typeText("hi")
  t.mockInput.pressEnter()
  await t.waitFor(() => rpc.calls.some((c) => c.method === "run.attach"))
  const delta = (text: string) =>
    rpc.emit("run.transient", {
      subscription_id: "sub_1",
      data: JSON.stringify({
        kind: "assistant.delta",
        data: JSON.stringify({ text, model_step_id: "step_" + "b".repeat(32) }),
      }),
    })
  delta("Hello ")
  delta("there")
  await frameWith(t, "Hello there")
})

test("esc cancels the run when an approval arrives without an id", async () => {
  const { rpc, chat, t } = await setup()
  await t.mockInput.typeText("go")
  t.mockInput.pressEnter()
  await t.waitFor(() => rpc.calls.some((c) => c.method === "run.attach"))
  rpc.emit("run.event", { subscription_id: "sub_1", sequence: 3, event_type: "approval.requested", safe_summary: "write file" })
  await frameWith(t, "Permission needed")
  t.mockInput.pressEscape()
  // A lone ESC byte is held briefly in case an escape sequence follows.
  await Bun.sleep(150)
  await t.waitFor(() => rpc.calls.some((c) => c.method === "run.cancel"))
  expect(chat.state.phase).toBe("approval")
})

test("1 approves once with the approval id from the event", async () => {
  const { rpc, t } = await setup()
  await t.mockInput.typeText("go")
  t.mockInput.pressEnter()
  await t.waitFor(() => rpc.calls.some((c) => c.method === "run.attach"))
  const approvalId = "apr_" + "c".repeat(32)
  rpc.emit("run.event", {
    subscription_id: "sub_1",
    sequence: 3,
    event_type: "approval.requested",
    safe_summary: "write file",
    approval_id: approvalId,
  })
  await frameWith(t, "Permission needed")
  t.mockInput.pressKey("1")
  await t.waitFor(() => rpc.calls.some((c) => c.method === "run.approve"))
  const approve = rpc.calls.find((c) => c.method === "run.approve")!
  expect(approve.params).toMatchObject({ approvalId, decision: "allow_once" })
})

test("a completed step restores a reply head the stream missed", async () => {
  const { rpc, t } = await setup()
  await t.mockInput.typeText("hi")
  t.mockInput.pressEnter()
  await t.waitFor(() => rpc.calls.some((c) => c.method === "run.attach"))
  const step = "step_" + "e".repeat(32)
  rpc.emit("run.transient", {
    subscription_id: "sub_1",
    data: JSON.stringify({ kind: "assistant.delta", data: JSON.stringify({ text: "world", model_step_id: step }) }),
  })
  rpc.outputs["pay_1"] = "Hello world"
  rpc.emit("run.event", {
    subscription_id: "sub_1",
    sequence: 4,
    event_type: "model.step_completed",
    safe_summary: "model.step_completed",
    payload_ref: "pay_1",
    model_step_id: step,
  })
  await frameWith(t, "Hello world")
})

test("tool activity shows its label, target, live output and result", async () => {
  const { rpc, t } = await setup()
  await t.mockInput.typeText("run tests")
  t.mockInput.pressEnter()
  await t.waitFor(() => rpc.calls.some((c) => c.method === "run.attach"))
  const f = frames(rpc)
  f.activity({ activity_id: "a1", kind: "analyze", state: "completed", tool_display: "View", file_name: "src/x.ts", duration_ms: 40, safe_code: "ok" })
  f.activity({ activity_id: "a2", kind: "terminal", state: "started", tool_display: "Terminal", detail: "bun test" })
  f.output("3 pass\n0 fail\n")
  await frameWith(t, "3 pass")
  f.activity({ activity_id: "a2", kind: "terminal", state: "completed", tool_display: "Terminal", detail: "bun test", exit_code: 1, duration_ms: 1200, safe_code: "ok" })
  const frame = await frameWith(t, "exit 1")
  expect(frame).toContain("View  src/x.ts")
  expect(frame).toContain("$ bun test")
  expect(frame).toContain("1.2s")
})

test("a long terminal command keeps its start and is cut at the end", async () => {
  const { rpc, t } = await setup()
  await t.mockInput.typeText("check")
  t.mockInput.pressEnter()
  await t.waitFor(() => rpc.calls.some((c) => c.method === "run.attach"))
  const command = "$dir = Join-Path (Get-Location) 'trader'; " + "Get-Process | Where-Object { $_.Name -eq 'python' } | ".repeat(4) + "END_MARKER"
  frames(rpc).activity({ activity_id: "t1", kind: "terminal", state: "completed", tool_display: "Terminal", detail: command, duration_ms: 900, safe_code: "ok" })
  const frame = await frameWith(t, "$ $dir = Join-Path (Get-Location) 'trader';")
  expect(frame).not.toContain("END_MARKER")
  expect(frame).toContain("…")
})

test("reads in a row draw as one row", async () => {
  const { rpc, t } = await setup()
  await t.mockInput.typeText("look around")
  t.mockInput.pressEnter()
  await t.waitFor(() => rpc.calls.some((c) => c.method === "run.attach"))
  const f = frames(rpc)
  for (const [n, file] of ["src/a.ts", "src/b.ts", "src/c.ts", "src/d.ts"].entries())
    f.activity({ activity_id: `r${n}`, kind: "analyze", state: "completed", tool_display: "View", file_name: file, duration_ms: 20, safe_code: "ok" })
  const frame = await frameWith(t, "View  src/a.ts, src/b.ts, src/c.ts +1")
  expect(frame).not.toContain("steps")
  expect(frame).toContain("80ms")
  expect(frame.split("\n").filter((l) => l.includes("View")).length).toBe(1)
})

test("a reply keeps a blank line between its paragraphs, lists and code", async () => {
  const { rpc, t } = await setup()
  await t.mockInput.typeText("explain")
  t.mockInput.pressEnter()
  await t.waitFor(() => rpc.calls.some((c) => c.method === "run.attach"))
  frames(rpc).delta("Intro line.\nStill the intro:\n\n- first\n- second\n\nAfter the list.")
  const lines = (await frameWith(t, "After the list.")).split("\n").map((l) => l.trim())
  const at = (text: string) => lines.findIndex((l) => l.startsWith(text))
  expect(at("Still the intro:")).toBe(at("Intro line.") + 1)
  expect(at("- first")).toBe(at("Still the intro:") + 2)
  expect(at("- second")).toBe(at("- first") + 1)
  expect(at("After the list.")).toBe(at("- second") + 2)
})

test("the header shows the last step's output speed, timed from its first output", async () => {
  const { rpc, chat, t } = await setup()
  let now = 0
  chat.now = () => now
  await t.mockInput.typeText("hi")
  t.mockInput.pressEnter()
  await t.waitFor(() => rpc.calls.some((c) => c.method === "run.attach"))
  const f = frames(rpc)
  f.event({ event_type: "model.step_started", model_step_id: "st1" })
  // Waiting for the first token does not count against the speed.
  now = 3000
  f.delta("Hello")
  now = 5000
  f.event({ event_type: "model.usage_recorded", model_step_id: "st1", input_tokens: 100, output_tokens: 84 })
  await frameWith(t, "42 tok/s")
  // A step too short to time keeps the last speed.
  f.event({ event_type: "model.step_started", model_step_id: "st2" })
  now = 5100
  // The counts are the run's totals: 89 means 5 more.
  f.event({ event_type: "model.usage_recorded", model_step_id: "st2", input_tokens: 220, output_tokens: 89 })
  await frameWith(t, "42 tok/s")
  // A new session starts without one.
  f.event({ event_type: "run.state_changed", status: "completed" })
  await frameWith(t, "Done")
  chat.newSession()
  expect(await frameWith(t, "Coding agent for Windows")).not.toContain("tok/s")
})

test("a long transcript does not add a resize listener per row", async () => {
  const { rpc, t } = await setup()
  await t.mockInput.typeText("many")
  t.mockInput.pressEnter()
  await t.waitFor(() => rpc.calls.some((c) => c.method === "run.attach"))
  const before = t.renderer.listenerCount("resize")
  const f = frames(rpc)
  for (let n = 0; n < 20; n++) {
    f.activity({ activity_id: `w${n}`, kind: "terminal", state: "completed", tool_display: "Terminal", detail: `echo ${n}`, duration_ms: 5, safe_code: "ok" })
    f.event({ event_type: "model.step_started", model_step_id: `s${n}` })
    f.delta("thinking out loud")
  }
  await frameWith(t, "echo 19")
  expect(t.renderer.listenerCount("resize")).toBe(before)
})

// --- thinking ---------------------------------------------------------------------

test("a thinking row shows the Host's live line while it thinks, and not once settled", async () => {
  const { rpc, t } = await setup(100)
  await t.mockInput.typeText("think")
  t.mockInput.pressEnter()
  await t.waitFor(() => rpc.calls.some((c) => c.method === "run.attach"))
  const f = frames(rpc)
  // A line can arrive before its row.
  f.preview("th1", "Reading the parser first")
  f.activity({ activity_id: "th1", kind: "thinking", state: "started" })
  await frameWith(t, "· Reading the parser first")
  f.preview("th1", "Then the  tokenizer\nedge cases")
  await frameWith(t, "· Then the tokenizer edge cases")
  f.preview("th1", "", true)
  expect(await frameWith(t, "Thinking")).not.toContain("tokenizer")
  f.preview("th1", "Settling on a fix")
  await frameWith(t, "Settling on a fix")
  f.activity({ activity_id: "th1", kind: "thinking", state: "completed", duration_ms: 2100, detail: "Full excerpt here." })
  const frame = await frameWith(t, "Thought")
  expect(frame).not.toContain("Settling on a fix")
})

test("clicking a Thought row opens its thinking and clicking again closes it", async () => {
  const { rpc, t } = await setup(100)
  await t.mockInput.typeText("think")
  t.mockInput.pressEnter()
  await t.waitFor(() => rpc.calls.some((c) => c.method === "run.attach"))
  const f = frames(rpc)
  f.activity({ activity_id: "th2", kind: "thinking", state: "started" })
  f.activity({ activity_id: "th2", kind: "thinking", state: "completed", duration_ms: 900, detail: "Compare the two branches before editing." })
  const frame = await frameWith(t, "Thought")
  expect(frame).not.toContain("Compare the two branches")
  const row = frame.split("\n").findIndex((l) => l.includes("Thought"))
  await t.mockMouse.click(6, row)
  await frameWith(t, "Compare the two branches before editing.")
  await t.mockMouse.click(6, row)
  for (let n = 0; n < 5; n++) await t.renderOnce()
  expect(t.captureCharFrame()).not.toContain("Compare the two branches")
})

test("an opened thinking that was cut reads the whole reasoning", async () => {
  const { rpc, t } = await setup(100)
  rpc.outputs["payload_" + "c".repeat(32)] = "Step one. Step two. The whole reasoning, end to end."
  await t.mockInput.typeText("think")
  t.mockInput.pressEnter()
  await t.waitFor(() => rpc.calls.some((c) => c.method === "run.attach"))
  const f = frames(rpc)
  f.activity({ activity_id: "th3", kind: "thinking", state: "started" })
  f.activity({ activity_id: "th3", kind: "thinking", state: "completed", duration_ms: 900, detail: "Step one.", reasoning_payload_id: "payload_" + "c".repeat(32) })
  const frame = await frameWith(t, "Thought")
  await t.mockMouse.click(6, frame.split("\n").findIndex((l) => l.includes("Thought")))
  await frameWith(t, "The whole reasoning, end to end.")
  const call = rpc.calls.find((c) => c.method === "run.output")!
  expect(call.params).toEqual({ runId: "run_" + "a".repeat(32), payloadId: "payload_" + "c".repeat(32) })
  expect(t.captureCharFrame()).not.toContain("Only the start")
})

test("a thinking with no text says so when opened", async () => {
  const { rpc, t } = await setup(100)
  await t.mockInput.typeText("think")
  t.mockInput.pressEnter()
  await t.waitFor(() => rpc.calls.some((c) => c.method === "run.attach"))
  const f = frames(rpc)
  f.activity({ activity_id: "th4", kind: "thinking", state: "started" })
  f.activity({ activity_id: "th4", kind: "thinking", state: "completed", duration_ms: 900 })
  const frame = await frameWith(t, "Thought")
  await t.mockMouse.click(6, frame.split("\n").findIndex((l) => l.includes("Thought")))
  await frameWith(t, "No thinking text was recorded")
})

test("a thinking whose rest cannot be read keeps its start and says so", async () => {
  const { rpc, t } = await setup(100)
  await t.mockInput.typeText("think")
  t.mockInput.pressEnter()
  await t.waitFor(() => rpc.calls.some((c) => c.method === "run.attach"))
  const f = frames(rpc)
  f.activity({ activity_id: "th5", kind: "thinking", state: "started" })
  f.activity({ activity_id: "th5", kind: "thinking", state: "completed", duration_ms: 900, detail: "Begin here.", reasoning_payload_id: "payload_missing" })
  const frame = await frameWith(t, "Thought")
  await t.mockMouse.click(6, frame.split("\n").findIndex((l) => l.includes("Thought")))
  const opened = await frameWith(t, "the rest could not be read")
  expect(opened).toContain("Begin here.")
})

test("a usage event's counts are the run's totals, not added again", async () => {
  const { rpc, t } = await setup(100)
  await t.mockInput.typeText("hi")
  t.mockInput.pressEnter()
  await t.waitFor(() => rpc.calls.some((c) => c.method === "run.attach"))
  const f = frames(rpc)
  f.event({ event_type: "model.usage_recorded", model_step_id: "a", input_tokens: 1000, output_tokens: 100 })
  f.event({ event_type: "model.usage_recorded", model_step_id: "b", input_tokens: 2500, output_tokens: 300 })
  await frameWith(t, "2.5k in · 300 out")
})

test("the header adds up what each request cost and takes speed from the Host's timing", async () => {
  const { rpc, t } = await setup(100)
  rpc.usages["pu_1"] = { model: "m", output_tokens: 120, generation_ms: 2000, cost_usd: 0.004 }
  rpc.usages["pu_2"] = { model: "m", output_tokens: 300, generation_ms: 3000, cost_usd: 0.0123 }
  await t.mockInput.typeText("hi")
  t.mockInput.pressEnter()
  await t.waitFor(() => rpc.calls.some((c) => c.method === "run.attach"))
  const f = frames(rpc)
  f.event({ event_type: "model.usage_recorded", model_step_id: "a", input_tokens: 10, output_tokens: 120, payload_ref: "pu_1" })
  await frameWith(t, "$0.0040")
  await frameWith(t, "60 tok/s")
  f.event({ event_type: "model.usage_recorded", model_step_id: "b", input_tokens: 20, output_tokens: 420, payload_ref: "pu_2" })
  await frameWith(t, "$0.02")
  await frameWith(t, "100 tok/s")
  expect(rpc.calls.find((c) => c.method === "run.usage")!.params).toEqual({ runId: "run_" + "a".repeat(32), payloadId: "pu_1" })
})

test("once a request cannot be priced the header shows no cost rather than a partial one", async () => {
  const { rpc, t } = await setup(100)
  rpc.usages["pu_1"] = { model: "m", output_tokens: 120, generation_ms: 2000, cost_usd: 0.5 }
  rpc.usages["pu_2"] = { model: "local", output_tokens: 10, generation_ms: 100, cost_usd: null }
  rpc.usages["pu_3"] = { model: "m", output_tokens: 10, generation_ms: 100, cost_usd: 0.5 }
  await t.mockInput.typeText("hi")
  t.mockInput.pressEnter()
  await t.waitFor(() => rpc.calls.some((c) => c.method === "run.attach"))
  const f = frames(rpc)
  f.event({ event_type: "model.usage_recorded", model_step_id: "a", output_tokens: 120, payload_ref: "pu_1" })
  await frameWith(t, "$0.50")
  f.event({ event_type: "model.usage_recorded", model_step_id: "b", output_tokens: 130, payload_ref: "pu_2" })
  f.event({ event_type: "model.usage_recorded", model_step_id: "c", output_tokens: 140, payload_ref: "pu_3" })
  await t.waitFor(() => rpc.calls.filter((c) => c.method === "run.usage").length === 3)
  for (let n = 0; n < 5; n++) await t.renderOnce()
  expect(t.captureCharFrame()).not.toContain("$")
})

// --- opened tool rows ------------------------------------------------------------

async function running(width = 100) {
  const ctx = await setup(width)
  await ctx.t.mockInput.typeText("go")
  ctx.t.mockInput.pressEnter()
  await ctx.t.waitFor(() => ctx.rpc.calls.some((c) => c.method === "run.attach"))
  return { ...ctx, f: frames(ctx.rpc) }
}

const rowOf = (frame: string, text: string) => frame.split("\n").findIndex((l) => l.includes(text))

test("a plan update draws one row, not the tool's bare row beside it", async () => {
  const { t, f } = await running()
  f.activity({ activity_id: "p1", kind: "todo", state: "completed", tool_display: "Plan", duration_ms: 3 })
  f.activity({ activity_id: "p1_list", kind: "todo", state: "completed", count: 2,
    todos: [{ content: "Read the parser", status: "completed" }, { content: "Fix it", status: "pending" }] })
  const frame = await frameWith(t, "Plan  1/2")
  expect(frame.split("\n").filter((l) => l.includes("Plan")).length).toBe(1)
})

test("a failed plan update keeps its row", async () => {
  const { t, f } = await running()
  f.activity({ activity_id: "p2", kind: "todo", state: "failed", tool_display: "Plan", safe_code: "invalid_arguments" })
  await frameWith(t, "Plan")
})

test("clicking an edit row shows what it replaced and what it wrote", async () => {
  const { t, f } = await running()
  f.activity({ activity_id: "e1", kind: "edit", state: "completed", tool_display: "Edit", file_name: "parse.ts", added: 1, removed: 1,
    detail: '@@json ["const a = 1\\nreturn a","const a = 2\\nreturn a"]', duration_ms: 12 })
  const frame = await frameWith(t, "parse.ts")
  expect(frame).not.toContain("const a = 1")
  await t.mockMouse.click(6, rowOf(frame, "parse.ts"))
  const opened = await frameWith(t, "- const a = 1")
  expect(opened).toContain("+ const a = 2")
  expect(opened).toContain("  return a")
  await t.mockMouse.click(6, rowOf(opened, "parse.ts"))
  for (let n = 0; n < 5; n++) await t.renderOnce()
  expect(t.captureCharFrame()).not.toContain("const a = 1")
})

test("an opened diff fills added and removed rows, past their text, and keeps the text colour", async () => {
  const { t, f } = await running()
  f.activity({ activity_id: "e2", kind: "edit", state: "completed", tool_display: "Edit", file_name: "notes.txt", added: 1, removed: 1,
    detail: '@@json ["const a = 1","const a = 2"]', duration_ms: 12 })
  const frame = await frameWith(t, "notes.txt")
  await t.mockMouse.click(6, rowOf(frame, "notes.txt"))
  const opened = await frameWith(t, "+ const a = 2")
  const hex = (c: { toInts(): number[] }) => "#" + c.toInts().slice(0, 3).map((n) => n.toString(16).padStart(2, "0")).join("")
  const lines = t.captureSpans().lines
  const rowSpans = (needle: string) => lines[opened.split("\n").findIndex((l) => l.includes(needle))]!.spans
  for (const [needle, fill] of [["+ const a = 2", T.addBg], ["- const a = 1", T.delBg]] as const) {
    const spans = rowSpans(needle)
    const text = spans.find((s) => s.text.includes("const a"))!
    expect(hex(text.bg)).toBe(fill)
    expect(hex(text.fg)).toBe(T.text)
    // The fill runs on after the text, to the row's end.
    const after = spans[spans.indexOf(text) + 1]
    expect(after && hex(after.bg)).toBe(fill)
  }
})

const hexOf = (c: { toInts(): number[] }) => "#" + c.toInts().slice(0, 3).map((n) => n.toString(16).padStart(2, "0")).join("")

/** The colour of the first span reading `word` on the frame row containing `needle`. */
async function wordColour(t: Awaited<ReturnType<typeof setup>>["t"], needle: string, word: string) {
  const frame = await frameWith(t, needle)
  const spans = t.captureSpans().lines[frame.split("\n").findIndex((l) => l.includes(needle))]!.spans
  const span = spans.find((s) => s.text.includes(word))
  return span && { fg: hexOf(span.fg), whole: span.text.trim() === word }
}

test("an opened diff colours the syntax of a language OpenTUI has no parser for", async () => {
  const { t, f } = await running(100)
  f.activity({ activity_id: "e3", kind: "edit", state: "completed", tool_display: "Edit", file_name: "Program.cs", added: 1, removed: 0,
    detail: '@@json ["","public int Count = 42;"]', duration_ms: 12 })
  const frame = await frameWith(t, "Program.cs")
  await t.mockMouse.click(6, rowOf(frame, "Program.cs"))
  expect(await wordColour(t, "+ public int", "public")).toEqual({ fg: T.violet, whole: true })
  expect((await wordColour(t, "+ public int", "42"))?.fg).toBe(T.warn)
})

test("an opened TypeScript diff takes tree-sitter's colours", async () => {
  const { t, f } = await running(100)
  f.activity({ activity_id: "e4", kind: "edit", state: "completed", tool_display: "Edit", file_name: "parse.ts", added: 1, removed: 0,
    detail: '@@json ["","// note\\nexport const n: number = 1"]', duration_ms: 12 })
  const frame = await frameWith(t, "parse.ts")
  await t.mockMouse.click(6, rowOf(frame, "parse.ts"))
  expect((await wordColour(t, "+ // note", "// note"))?.fg).toBe(T.faint)
  // The scanner leaves a built-in type name plain; tree-sitter's answer, which comes later, colours it.
  await t.waitFor(async () => (await wordColour(t, "+ export const", "number"))?.fg === T.cyan)
})

test("clicking a terminal row shows the whole command", async () => {
  const { t, f } = await running(70)
  const command = "python app.py --backtest-real --symbol AUDUSD --timeframe M5 --bars 1500 --report END_OF_COMMAND"
  f.activity({ activity_id: "c1", kind: "terminal", state: "completed", tool_display: "Terminal", detail: command, exit_code: 0, duration_ms: 900 })
  const frame = await frameWith(t, "$ python app.py")
  expect(frame).not.toContain("END_OF_COMMAND")
  await t.mockMouse.click(6, rowOf(frame, "$ python app.py"))
  await frameWith(t, "END_OF_COMMAND")
})

test("a row with nothing more to show does not open", async () => {
  const { t, f } = await running()
  f.activity({ activity_id: "s1", kind: "search", state: "completed", tool_display: "Search", detail: "parseArgs", duration_ms: 9 })
  const frame = await frameWith(t, "Search  parseArgs")
  await t.mockMouse.click(6, rowOf(frame, "Search"))
  for (let n = 0; n < 5; n++) await t.renderOnce()
  expect(t.captureCharFrame()).not.toContain("▾")
})

test("a resumed session shows the speed it last ran at", async () => {
  const { t } = await setup()
  await openPanel(t, "/sessions", "Fix the parser")
  t.mockInput.pressEnter()
  await frameWith(t, "A missing comma.")
  await frameWith(t, "129 tok/s")
})

// --- long prompts ------------------------------------------------------------------

test("a large paste shows as a label and is sent as written", async () => {
  const { t, rpc } = await setup(100, 30)
  const pasted = Array.from({ length: 30 }, (_, i) => `log line ${i + 1}`).join("\n")
  await t.mockInput.typeText("explain ")
  await t.mockInput.pasteBracketedText(pasted)
  const frame = await frameWith(t, "[pasted #1 · 30 lines]")
  expect(frame).not.toContain("log line 30")
  t.mockInput.pressEnter()
  await t.waitFor(() => rpc.calls.some((c) => c.method === "run.start"))
  expect(rpc.calls.find((c) => c.method === "run.start")?.params.prompt).toBe(`explain ${pasted}`)
})

test("a dropped image file shows as a label and is sent beside the prompt", async () => {
  const { t, rpc } = await setup(100, 30)
  await t.mockInput.typeText("what is this ")
  await t.mockInput.pasteBracketedText('"D:\\shots\\my shot.png"')
  await frameWith(t, "[image #1 · my shot.png]")
  t.mockInput.pressEnter()
  await t.waitFor(() => rpc.calls.some((c) => c.method === "run.start"))
  const start = rpc.calls.find((c) => c.method === "run.start")!.params
  expect(start.prompt).toBe("what is this [image #1 · my shot.png]")
  expect(start.images).toEqual(["C:/work/my shot.png"])
})

test("an image path the bridge refuses goes in as written", async () => {
  const { t, rpc } = await setup(100, 30)
  await t.mockInput.pasteBracketedText("missing.png")
  await frameWith(t, "missing.png")
  t.mockInput.pressEnter()
  await t.waitFor(() => rpc.calls.some((c) => c.method === "run.start"))
  expect(rpc.calls.find((c) => c.method === "run.start")!.params.images).toBeUndefined()
})

test("alt+v attaches the clipboard image, and a removed label sends none", async () => {
  const { t, rpc } = await setup(100, 30)
  rpc.clipboardImage = "C:/Temp/ru-img-1.png"
  t.mockInput.pressKey("v", { meta: true })
  await frameWith(t, "[image #1]")
  t.mockInput.pressBackspace()
  await t.mockInput.typeText("plain")
  t.mockInput.pressEnter()
  await t.waitFor(() => rpc.calls.some((c) => c.method === "run.start"))
  expect(rpc.calls.find((c) => c.method === "run.start")!.params.images).toBeUndefined()
})

test("a prompt recalled from history does not send a newer image", async () => {
  const { t, rpc } = await setup(100, 30)
  await t.mockInput.pasteBracketedText("a.png")
  await frameWith(t, "[image #1 · a.png]")
  t.mockInput.pressEnter()
  await t.waitFor(() => rpc.calls.some((c) => c.method === "run.start"))
  rpc.emit("run.event", { run_id: "run_" + "a".repeat(32), sequence: 1, type: "run.completed", payload: {} })
  await t.waitFor(() => rpc.calls.filter((c) => c.method === "run.status").length > 0)
  await t.mockInput.pasteBracketedText("b.png")
  await frameWith(t, "[image #2 · b.png]")
  expect(t.captureCharFrame()).not.toContain("[image #1 · b.png]")
})

test("alt+v with no clipboard image says so", async () => {
  const { t } = await setup(100, 30)
  t.mockInput.pressKey("v", { meta: true })
  await frameWith(t, "clipboard_has_no_image")
})

test("a small paste goes into the composer as text", async () => {
  const { t } = await setup(100, 30)
  await t.mockInput.pasteBracketedText("just a line")
  await frameWith(t, "just a line")
})

test("a long prompt folds in the transcript and a click shows it all", async () => {
  const { t, rpc } = await setup(100, 40)
  const prompt = Array.from({ length: 60 }, (_, i) => `Step ${i + 1}: do the thing.`).join(" ")
  await t.mockInput.typeText(prompt)
  t.mockInput.pressEnter()
  await t.waitFor(() => rpc.calls.some((c) => c.method === "run.attach"))
  const frame = await frameWith(t, "more lines · click to show all")
  expect(frame).not.toContain("Step 60:")
  const row = frame.split("\n").findIndex((l) => l.includes("▌ Step 1:"))
  await t.mockMouse.click(6, row)
  const open = await frameWith(t, "Step 60:")
  expect(open).toContain("click to fold")
})

test("the home composer grows by its own width, not the terminal's", async () => {
  const { t } = await setup(200, 40)
  // About 150 characters: one row at 200 columns, two in the 88-column home composer.
  await t.mockInput.typeText("word ".repeat(30).trim())
  const frame = await frameWith(t, "word word")
  const rows = frame.split("\n").filter((l) => l.includes("│") && l.includes("word")).length
  expect(rows).toBe(2)
})

test("a finished run leaves a summary row", async () => {
  const { rpc, t } = await setup()
  await t.mockInput.typeText("hi")
  t.mockInput.pressEnter()
  await t.waitFor(() => rpc.calls.some((c) => c.method === "run.attach"))
  frames(rpc).event({ event_type: "run.state_changed", status: "completed" })
  await frameWith(t, "✓ Done")
})

test("a narrow composer clips its placeholder inside the border", async () => {
  const { t } = await setup(40)
  const frame = await frameWith(t, "› Ask Ru")
  const line = frame.split("\n").find((l) => l.includes("› Ask Ru"))!
  expect(line.trimEnd().endsWith("│")).toBe(true)
})

// --- slash commands and panels ------------------------------------------------

async function openPanel(t: Setup, command: string, needle: string) {
  await t.mockInput.typeText(command)
  t.mockInput.pressEnter()
  return frameWith(t, needle)
}

const escape = async (t: Setup) => {
  t.mockInput.pressEscape()
  await Bun.sleep(200) // a lone ESC is recognized after a short wait
}

// --- /settings ------------------------------------------------------------------------

/** Filters the open list to one row and picks it, then waits for what follows. */
async function pickRow(t: Setup, filter: string, next: string) {
  await t.mockInput.typeText(filter)
  await frameWith(t, filter)
  t.mockInput.pressEnter()
  return frameWith(t, next)
}

test("/settings lists each setting with its current value", async () => {
  const { t } = await setup(110, 40)
  const frame = await openPanel(t, "/settings", "First fallback")
  expect(frame).toContain("gpt-c · openai")
  expect(frame).toContain("Second fallback")
  expect(frame).toContain("200k tokens")
  expect(frame).toContain("Free engines")
  // On the start screen there is no session for an advisor yet.
  expect(frame).toContain("open or start a session first")
})

test("an auto-compact choice saves only that trigger and returns to the list", async () => {
  const { t, rpc } = await setup(110, 40)
  await openPanel(t, "/settings", "Main agent")
  await pickRow(t, "Main agent", "1M tokens")
  const back = await pickRow(t, "400k", "First fallback")
  expect(rpc.calls.find((c) => c.method === "settings.compaction.set")?.params).toEqual({ agent: "run", tokens: 400_000 })
  expect(back).toContain("400k tokens")
})

test("a custom trigger is typed, checked, and saved", async () => {
  const { t, rpc } = await setup(110, 40)
  await openPanel(t, "/settings", "Subagents")
  await pickRow(t, "Subagents", "Custom")
  await pickRow(t, "Custom", "a token count")
  await t.mockInput.typeText("lots")
  t.mockInput.pressEnter()
  await frameWith(t, "Type a whole number")
  for (let i = 0; i < 4; i++) t.mockInput.pressBackspace()
  await t.mockInput.typeText("250k")
  t.mockInput.pressEnter()
  await frameWith(t, "250k tokens")
  expect(rpc.calls.find((c) => c.method === "settings.compaction.set")?.params).toEqual({ agent: "subagent", tokens: 250_000 })
})

test("changing one fallback keeps the other's reasoning effort", async () => {
  const { t, rpc } = await setup(110, 40)
  await openPanel(t, "/settings", "Second fallback")
  await pickRow(t, "Second", "gpt-b")
  await pickRow(t, "gpt-b", "First fallback")
  expect(rpc.calls.find((c) => c.method === "settings.fallback.set")?.params).toEqual({
    chain: [
      { backend: "openai", model: "gpt-c", reasoning_effort: "high" },
      { backend: "OpenAI", model: "gpt-b" },
    ],
  })
})

test("a search provider without a key asks for one, masked, and never shows it", async () => {
  const { t, rpc, chat } = await setup(110, 40)
  await openPanel(t, "/settings", "Search provider")
  await pickRow(t, "Search", "Tavily")
  const card = await pickRow(t, "Tavily", "paste the API key")
  expect(card).toContain("API key · Tavily")
  await t.mockInput.typeText("tvly-SECRET-123")
  const typed = await frameWith(t, "•••")
  expect(typed).not.toContain("tvly-SECRET-123")
  t.mockInput.pressEnter()
  await frameWith(t, "First fallback")
  expect(rpc.calls.find((c) => c.method === "settings.webSearch.set")?.params).toEqual({ provider: "tavily", key: "tvly-SECRET-123" })
  expect(JSON.stringify(chat.state.entries)).not.toContain("tvly-SECRET-123")
  expect(t.captureCharFrame()).not.toContain("tvly-SECRET-123")
})

test("a theme applies at once and is kept for the next start", async () => {
  const { t } = await setup(110, 40)
  const frame = await openPanel(t, "/settings", "Theme")
  expect(frame).toContain("Ru")
  await pickRow(t, "Theme", "violet night sky")
  await pickRow(t, "Nebula", "First fallback")
  expect(T.bg).toBe(THEMES.nebula.bg)
  expect(JSON.parse(readFileSync(PREFS, "utf8"))).toEqual({ theme: "nebula" })
  // The settings list now names it.
  expect(t.captureCharFrame()).toContain("Nebula")
})

test("the settings list reads without saving anything", async () => {
  const { t } = await setup(110, 40)
  await openPanel(t, "/settings", "Theme")
  expect(existsSync(PREFS)).toBe(false)
})

test("esc in a setting's own list goes back to the settings list", async () => {
  const { t } = await setup(110, 40)
  await openPanel(t, "/settings", "Search provider")
  await pickRow(t, "Search", "Free engines")
  await escape(t)
  await frameWith(t, "First fallback")
})

test("a slash draft lists the commands and enter opens the panel, never a run", async () => {
  const { rpc, t } = await setup()
  await t.mockInput.typeText("/")
  const bar = await frameWith(t, "/sessions")
  expect(bar).toContain("/model")
  await t.mockInput.typeText("mo")
  t.mockInput.pressEnter()
  await frameWith(t, "gpt-c")
  expect(rpc.calls.some((c) => c.method === "model.list")).toBe(true)
  expect(rpc.calls.some((c) => c.method === "run.start")).toBe(false)
})

test("tab completes a command instead of switching the preset", async () => {
  const { chat, t } = await setup()
  await t.mockInput.typeText("/re")
  await frameWith(t, "/reasoning")
  t.mockInput.pressTab()
  await t.renderOnce()
  expect(chat.state.preset).toBe("standard")
  t.mockInput.pressEnter()
  await frameWith(t, "Reasoning · gpt-b")
})

test("esc closes a panel without cancelling the run", async () => {
  const { rpc, t } = await setup()
  await t.mockInput.typeText("hi")
  t.mockInput.pressEnter()
  await frameWith(t, "Working")
  await openPanel(t, "/model", "gpt-c")
  await escape(t)
  const frame = await frameWith(t, "Steer the running turn")
  expect(frame).not.toContain("gpt-c")
  expect(rpc.calls.some((c) => c.method === "run.cancel")).toBe(false)
})

test("the model panel skips unsupported models and saves provider with model", async () => {
  const { rpc, chat, t } = await setup()
  const frame = await openPanel(t, "/model", "gpt-c")
  expect(frame).toContain("not supported")
  expect(frame).toContain("HTTP 401") // a failed provider keeps its heading
  t.mockInput.pressArrow("down") // from the current gpt-b, past gpt-old
  t.mockInput.pressEnter()
  await t.waitFor(() => rpc.calls.some((c) => c.method === "model.select"))
  expect(rpc.calls.find((c) => c.method === "model.select")!.params).toEqual({ wireChoice: "openai", model: "gpt-c" })
  await frameWith(t, "Model set to gpt-c")
  expect(chat.state.model).toBe("gpt-c")
})

test("typing in a panel filters it", async () => {
  const { t } = await setup()
  await openPanel(t, "/model", "gpt-c")
  await t.mockInput.typeText("old")
  let frame = ""
  for (let i = 0; i < 20 && (frame.includes("gpt-c") || !frame); i++) {
    await t.renderOnce()
    frame = t.captureCharFrame()
  }
  expect(frame).toContain("gpt-old")
  expect(frame).not.toContain("gpt-c")
})

test("the reasoning panel echoes the identity it read", async () => {
  const { rpc, t } = await setup()
  await openPanel(t, "/reasoning", "high")
  t.mockInput.pressArrow("down")
  t.mockInput.pressEnter()
  await t.waitFor(() => rpc.calls.some((c) => c.method === "reasoning.set"))
  expect(rpc.calls.find((c) => c.method === "reasoning.set")!.params).toEqual({ effort: "low", model: "gpt-b", identity: "id-1" })
})

test("resuming a session shows its history and continues it", async () => {
  const { rpc, chat, t } = await setup()
  await openPanel(t, "/sessions", "Fix the parser")
  t.mockInput.pressEnter()
  const frame = await frameWith(t, "A missing comma.")
  expect(frame).toContain("why does it fail")
  // The run's own rows come back with it, in order, ending in its summary.
  expect(frame).toContain("View")
  expect(frame).toContain("src/parse.ts")
  expect(frame).toContain("Thought")
  expect(frame).toContain("Done")
  expect(frame.indexOf("src/parse.ts")).toBeLessThan(frame.indexOf("A missing comma."))
  // The context meter comes back with the session.
  expect(frame.split("\n")[0]).toContain("17k / 1M")
  expect(chat.state.sessionId).toBe("sess_old")
  expect(chat.workspace).toBe("D:/proj")
  await t.mockInput.typeText("and now?")
  t.mockInput.pressEnter()
  await t.waitFor(() => rpc.calls.some((c) => c.method === "run.start"))
  const start = rpc.calls.find((c) => c.method === "run.start")!.params
  expect(start.sessionId).toBe("sess_old")
  expect(start.workspace).toBe("D:/proj")
})

test("an unknown command is a note, not a prompt", async () => {
  const { rpc, t } = await setup()
  await t.mockInput.typeText("/nope now")
  t.mockInput.pressEnter()
  await frameWith(t, "Unknown command /nope")
  expect(rpc.calls.some((c) => c.method === "run.start")).toBe(false)
})

// --- arrows and the header ------------------------------------------------------

test("the header appears only once the session has a message", async () => {
  const { t } = await setup()
  const welcome = await frameWith(t, "Coding agent for Windows")
  expect(welcome.split("\n")[0]).not.toContain("hi")
  expect(welcome).toContain("STANDARD")
  await t.mockInput.typeText("hi")
  t.mockInput.pressEnter()
  const header = (await frameWith(t, "hi  ")).split("\n")[0]
  expect(header).toContain("hi")
  expect(header).not.toContain("work")
  expect(header).not.toContain("context")
  expect(header).not.toContain("│")
})

test("approval starts on deny; arrows choose and enter confirms", async () => {
  const { rpc, chat, t } = await setup()
  await t.mockInput.typeText("write it")
  t.mockInput.pressEnter()
  await t.waitFor(() => chat.state.phase === "running")
  frames(rpc).event({ event_type: "approval.requested", safe_summary: "x", approval_id: "apr_" + "d".repeat(32) })
  await frameWith(t, "Permission needed")
  // The card starts on deny; right wraps to "once", right again to "folder".
  t.mockInput.pressArrow("right")
  await t.renderOnce()
  t.mockInput.pressArrow("right")
  await t.renderOnce()
  t.mockInput.pressEnter()
  await t.waitFor(() => rpc.calls.some((c) => c.method === "run.approve"))
  expect(rpc.calls.find((c) => c.method === "run.approve")!.params.decision).toBe("allow_session_directory")
})

test("up brings back the last prompt and down returns to an empty draft", async () => {
  const { rpc, chat, t } = await setup()
  await t.mockInput.typeText("first prompt")
  t.mockInput.pressEnter()
  await t.waitFor(() => chat.state.phase === "running")
  frames(rpc).event({ event_type: "run.state_changed", status: "completed" })
  await t.waitFor(() => chat.state.phase === "idle")
  await frameWith(t, "Done") // the key handler sees state once it has rendered
  t.mockInput.pressArrow("up")
  const recalled = await frameWith(t, "│ › first prompt")
  expect(recalled).toContain("first prompt")
  await t.renderOnce()
  t.mockInput.pressArrow("down")
  await frameWith(t, "› Ask Ru")
  // Recalled again, the cursor lands after the text, so typing extends it.
  await t.renderOnce()
  t.mockInput.pressArrow("up")
  await frameWith(t, "│ › first prompt")
  await t.mockInput.typeText("!")
  await frameWith(t, "│ › first prompt!")
})

// --- multi-line composer -----------------------------------------------------------

test("ctrl+j starts a new line, the composer grows, and enter sends both lines", async () => {
  const { rpc, t } = await setup()
  await t.mockInput.typeText("line one")
  t.mockInput.pressKey("j", { ctrl: true })
  await t.mockInput.typeText("line two")
  const frame = await frameWith(t, "line two")
  expect(frame).toContain("› line one")
  t.mockInput.pressEnter()
  await t.waitFor(() => rpc.calls.some((c) => c.method === "run.start"))
  expect(rpc.calls.find((c) => c.method === "run.start")!.params.prompt).toBe("line one\nline two")
})

test("a pasted block stays in the composer until enter", async () => {
  const { rpc, t } = await setup()
  await t.mockInput.pasteBracketedText("first\nsecond\nthird")
  await frameWith(t, "third")
  expect(rpc.calls.some((c) => c.method === "run.start" || c.method === "run.steer")).toBe(false)
  t.mockInput.pressEnter()
  await t.waitFor(() => rpc.calls.some((c) => c.method === "run.start"))
  expect(rpc.calls.find((c) => c.method === "run.start")!.params.prompt).toBe("first\nsecond\nthird")
})

test("an unknown command keeps its text; a path is sent as a prompt", async () => {
  const { rpc, t } = await setup()
  await t.mockInput.typeText("/modle")
  t.mockInput.pressEnter()
  const frame = await frameWith(t, "Unknown command")
  expect(frame).toContain("› /modle")
  for (let i = 0; i < 6; i++) t.mockInput.pressBackspace()
  await t.mockInput.typeText("/etc/hosts is wrong")
  t.mockInput.pressEnter()
  await t.waitFor(() => rpc.calls.some((c) => c.method === "run.start"))
  expect(rpc.calls.find((c) => c.method === "run.start")!.params.prompt).toBe("/etc/hosts is wrong")
})

// --- ctrl+c and scrolling -------------------------------------------------------------

test("ctrl+c clears a draft first, then needs a second press to quit", async () => {
  const rpc = fakeRpc()
  const chat = new ChatController("D:/work", rpc as any)
  await chat.connect()
  let exits = 0
  const t = await testRender(<App chat={chat} onExit={() => exits++} />, { width: 90, height: 24, exitOnCtrlC: false } as any)
  teardown = () => t.renderer.destroy() as any
  await t.mockInput.typeText("draft")
  await frameWith(t, "› draft")
  t.mockInput.pressCtrlC()
  await frameWith(t, "› Ask Ru")
  expect(exits).toBe(0)
  t.mockInput.pressCtrlC()
  await frameWith(t, "Press ctrl+c again")
  t.mockInput.pressCtrlC()
  expect(exits).toBe(1)
})

test("page up scrolls the conversation back", async () => {
  const { rpc, t } = await setup()
  await t.mockInput.typeText("go")
  t.mockInput.pressEnter()
  await frameWith(t, "Working")
  frames(rpc).delta(Array.from({ length: 60 }, (_, i) => `row ${i}`).join("\n\n"))
  await frameWith(t, "row 59")
  t.mockInput.pressKey("\x1b[5~")
  let frame = ""
  for (let i = 0; i < 20 && !frame.includes("row 3"); i++) {
    await t.renderOnce()
    frame = t.captureCharFrame()
  }
  expect(frame).not.toContain("row 59")
})

test("the newest plan lists its items; an older one keeps its count", async () => {
  const { rpc, t } = await setup()
  await t.mockInput.typeText("plan it")
  t.mockInput.pressEnter()
  await frameWith(t, "Working")
  const f = frames(rpc)
  f.activity({ activity_id: "p1", kind: "todo", state: "completed", todos: [{ content: "old step", status: "pending" }] })
  f.activity({ activity_id: "p2", kind: "todo", state: "completed", todos: [
    { content: "first step", status: "completed" },
    { content: "second step", status: "in_progress" },
  ] })
  const frame = await frameWith(t, "second step")
  expect(frame).toContain("✓ first step")
  expect(frame).toContain("◐ second step")
  expect(frame).not.toContain("old step")
  expect(frame).toContain("Plan  0/1")
})

test("a prompt typed while connecting starts once the bridge answers", async () => {
  const rpc = fakeRpc()
  let release!: () => void
  const gate = new Promise<void>((r) => (release = r))
  const init = rpc.initialize
  rpc.initialize = async () => (await gate, init())
  const chat = new ChatController("D:/work", rpc as any)
  const connecting = chat.connect()
  await chat.submit("early bird")
  expect(rpc.calls.some((c) => c.method === "run.start")).toBe(false)
  release()
  await connecting
  await Bun.sleep(10)
  expect(rpc.calls.find((c) => c.method === "run.start")?.params.prompt).toBe("early bird")
})

test("a run that ends on run.failed alone returns to idle", async () => {
  const { rpc, chat, t } = await setup()
  await t.mockInput.typeText("loop")
  t.mockInput.pressEnter()
  await t.waitFor(() => chat.state.phase === "running")
  frames(rpc).event({ event_type: "run.failed", safe_summary: "repeated_tool_call" })
  const frame = await frameWith(t, "kept repeating the same tool call")
  expect(chat.state.phase).toBe("idle")
  expect(frame).not.toContain("Working")
  expect(frame).toContain("Failed")
})

test("a long command stays on its row, cut short", async () => {
  const { rpc, t } = await setup(60)
  await t.mockInput.typeText("go")
  t.mockInput.pressEnter()
  await frameWith(t, "Working")
  frames(rpc).activity({ activity_id: "x1", kind: "terminal", state: "completed", tool_display: "Terminal",
    detail: "Invoke-WebRequest -Uri http://127.0.0.1:8000/ -UseBasicParsing; Write-Output TAIL_MARKER", duration_ms: 250, exit_code: 0 })
  const frame = await frameWith(t, "Terminal")
  // Cut at its end on its own row: the start says what it does; nothing spills below.
  const rows = frame.split("\n").filter((l) => l.includes("Invoke") || l.includes("TAIL_MARKER"))
  expect(rows.length).toBe(1)
  expect(rows[0]).toContain("$ Invoke-WebRequest")
  expect(rows[0]).toContain("…")
  expect(rows[0]).not.toContain("TAIL_MARKER")
  expect(rows[0]).toContain("250ms")
})

test("the model and effort sit on the composer, not in the header", async () => {
  const { chat, t } = await setup()
  await t.mockInput.typeText("hi")
  t.mockInput.pressEnter()
  const frame = await frameWith(t, "Working")
  const model = chat.state.model!
  const lines = frame.split("\n")
  expect(lines[0]).not.toContain(model)
  expect(lines.find((l) => l.includes(model))).toContain("╰")
})

test("ctrl+d twice deletes a session; another key keeps it", async () => {
  const { rpc, t } = await setup()
  await openPanel(t, "/sessions", "Fix the parser")
  t.mockInput.pressKey("d", { ctrl: true })
  await frameWith(t, "ctrl+d again to delete")
  // Any other key steps back.
  t.mockInput.pressArrow("down")
  await t.renderOnce()
  t.mockInput.pressKey("d", { ctrl: true })
  await frameWith(t, "ctrl+d again to delete")
  t.mockInput.pressKey("d", { ctrl: true })
  await t.waitFor(() => rpc.calls.some((c) => c.method === "session.delete"))
  expect(rpc.calls.filter((c) => c.method === "session.delete").length).toBe(1)
  expect(rpc.calls.find((c) => c.method === "session.delete")!.params).toEqual({ sessionId: "sess_old" })
  const frame = await frameWith(t, "Nothing matches.")
  expect(frame).not.toContain("Fix the parser")
})

test("the context meter shows used and window", async () => {
  const { rpc, t } = await setup()
  await t.mockInput.typeText("hi")
  t.mockInput.pressEnter()
  await frameWith(t, "Working")
  frames(rpc).usage(39_000, 1_000_000)
  await frameWith(t, "39k / 1M")
})

test("a bridge without turns resumes with the plain messages", async () => {
  const { rpc, t } = await setup()
  rpc.withoutTurns = true
  await openPanel(t, "/sessions", "Fix the parser")
  t.mockInput.pressEnter()
  const frame = await frameWith(t, "A missing comma.")
  expect(frame).toContain("why does it fail")
  expect(frame).not.toContain("src/parse.ts")
})

test("a bare slash, an arrow and enter open the highlighted panel", async () => {
  const { rpc, t } = await setup()
  await frameWith(t, "Coding agent for Windows")
  await t.mockInput.typeText("/")
  await frameWith(t, "/sessions")
  t.mockInput.pressArrow("down")
  t.mockInput.pressEnter()
  await frameWith(t, "Provider")
  expect(rpc.calls.some((c) => c.method === "run.start")).toBe(false)
})

// --- /provider ------------------------------------------------------------------

const FAKE_KEY = "sk-test-NEVER-ON-SCREEN-42"

test("/provider takes a pasted key masked, saves it, then offers the models", async () => {
  const { rpc, t } = await setup()
  await openPanel(t, "/provider", "Mistral")
  t.mockInput.pressArrow("down")
  await t.renderOnce()
  t.mockInput.pressArrow("down")
  await t.renderOnce()
  t.mockInput.pressEnter()
  await frameWith(t, "API key · Mistral")
  await t.mockInput.pasteBracketedText(FAKE_KEY + "\n")
  const masked = await frameWith(t, "•".repeat(FAKE_KEY.length))
  expect(masked).not.toContain(FAKE_KEY)
  t.mockInput.pressEnter()
  await t.waitFor(() => rpc.calls.some((c) => c.method === "provider.select"))
  expect(rpc.calls.find((c) => c.method === "provider.select")!.params).toEqual({ choice: "models.dev:mistral", key: FAKE_KEY })
  const after = await frameWith(t, "Provider set to Mistral")
  expect(after).not.toContain(FAKE_KEY)
  // The model panel lists the new provider's models alone.
  const models = await frameWith(t, "mistral-large")
  expect(models).not.toContain("gpt-c")
})

test("esc in the key prompt goes back to the list and saves nothing", async () => {
  const { rpc, t } = await setup()
  await openPanel(t, "/provider", "Mistral")
  t.mockInput.pressArrow("down")
  await t.renderOnce()
  t.mockInput.pressArrow("down")
  await t.renderOnce()
  t.mockInput.pressEnter()
  await frameWith(t, "API key · Mistral")
  await t.mockInput.typeText("abc")
  t.mockInput.pressEscape()
  await frameWith(t, "OAuth")
  expect(rpc.calls.some((c) => c.method === "provider.select")).toBe(false)
})

test("a sign-in provider opens the browser flow and selects once signed in", async () => {
  const { rpc, t } = await setup()
  await openPanel(t, "/provider", "ChatGPT plan")
  t.mockInput.pressArrow("down")
  await t.renderOnce()
  t.mockInput.pressEnter()
  await frameWith(t, "https://auth.openai.com/authorize?x=1")
  const until = Date.now() + 5000
  while (!rpc.calls.some((c) => c.method === "provider.select") && Date.now() < until) await Bun.sleep(50)
  expect(rpc.calls.find((c) => c.method === "provider.select")!.params).toEqual({ choice: "chatgpt" })
})

test("ctrl+d twice removes a provider's key and keeps its row", async () => {
  const { rpc, t } = await setup()
  await openPanel(t, "/provider", "DeepSeek")
  t.mockInput.pressKey("d", { ctrl: true })
  await frameWith(t, "ctrl+d again to remove")
  t.mockInput.pressKey("d", { ctrl: true })
  await t.waitFor(() => rpc.calls.some((c) => c.method === "provider.remove"))
  const frame = await frameWith(t, "Removed the saved key for DeepSeek")
  // Without its key it leaves Signed in for the top of Providers.
  const rows = frame.split("\n")
  // The transcript note names DeepSeek too; look inside the panel only.
  const top = rows.findIndex((r) => r.includes("Provider ") && r.includes("╭"))
  const at = (needle: string) => rows.findIndex((r, i) => i > top && r.includes(needle))
  expect(at("Signed in")).toBe(-1)
  expect(at("Providers")).toBeLessThan(at("DeepSeek"))
  expect(at("DeepSeek")).toBeLessThan(at("Mistral"))
})

test("/provider groups rows as Signed in, OAuth and Providers", async () => {
  const { t } = await setup()
  const frame = await openPanel(t, "/provider", "Mistral")
  const rows = frame.split("\n")
  const at = (needle: string) => rows.findIndex((r) => r.includes(needle))
  expect(at("Signed in")).toBeLessThan(at("DeepSeek"))
  expect(at("DeepSeek")).toBeLessThan(at("OAuth"))
  expect(at("OAuth")).toBeLessThan(at("ChatGPT plan"))
  expect(at("ChatGPT plan")).toBeLessThan(at("Providers"))
  expect(at("Providers")).toBeLessThan(at("Mistral"))
})

// --- /new and deleting the open session -----------------------------------------

test("/new goes back to the start screen and the next prompt starts a new session", async () => {
  const { rpc, chat, t } = await setup()
  await openPanel(t, "/sessions", "Fix the parser")
  t.mockInput.pressEnter()
  await frameWith(t, "A missing comma.")
  await t.mockInput.typeText("/new")
  t.mockInput.pressEnter()
  const frame = await frameWith(t, "Coding agent for Windows")
  expect(frame).not.toContain("A missing comma.")
  expect(chat.state.sessionId).toBeUndefined()
  await t.mockInput.typeText("fresh start")
  t.mockInput.pressEnter()
  await t.waitFor(() => rpc.calls.some((c) => c.method === "run.start"))
  expect(rpc.calls.find((c) => c.method === "run.start")!.params.sessionId ?? null).toBeNull()
})

test("/new waits while a turn is working", async () => {
  const { t } = await setup()
  await t.mockInput.typeText("hi")
  t.mockInput.pressEnter()
  await frameWith(t, "Working")
  await t.mockInput.typeText("/new")
  t.mockInput.pressEnter()
  await frameWith(t, "before starting a new session")
})

test("deleting the open session closes the panel and goes back to the start screen", async () => {
  const { rpc, chat, t } = await setup()
  await openPanel(t, "/sessions", "Fix the parser")
  t.mockInput.pressEnter()
  await frameWith(t, "A missing comma.")
  expect(chat.state.sessionId).toBe("sess_old")
  // The header names the open session too, so wait for the panel's own day heading.
  await openPanel(t, "/sessions", "Older")
  t.mockInput.pressKey("d", { ctrl: true })
  await frameWith(t, "ctrl+d again to delete")
  t.mockInput.pressKey("d", { ctrl: true })
  await t.waitFor(() => rpc.calls.some((c) => c.method === "session.delete"))
  const frame = await frameWith(t, "Coding agent for Windows")
  expect(frame).not.toContain("A missing comma.")
  expect(frame).not.toContain("ctrl+d")
  expect(chat.state.sessionId).toBeUndefined()
})

test("a panel names its sections and caret in the accent and its items in the text colour", async () => {
  const { t } = await setup(100, 30)
  await openPanel(t, "/model", "gpt-c")
  expect(await wordColour(t, "Mistral", "Mistral")).toEqual({ fg: T.accent, whole: true })
  expect((await wordColour(t, "gpt-c", "gpt-c"))?.fg).toBe(T.text)
  expect((await wordColour(t, "› ", "›"))?.fg).toBe(T.accent)
})

test("the composer and a panel paint no fill of their own, not even behind their corners", async () => {
  const { t } = await setup(100, 30)
  await openPanel(t, "/model", "gpt-c")
  const frame = t.captureCharFrame().split("\n")
  const lines = t.captureSpans().lines
  const corners = frame.flatMap((l, row) => (l.includes("╭") ? [row] : []))
  expect(corners.length).toBeGreaterThanOrEqual(2)
  for (const row of corners) {
    const corner = lines[row]!.spans.find((s) => s.text.includes("╭"))!
    expect(hexOf(corner.bg)).toBe(T.bg)
  }
  // The filter field paints its own cells; they match the screen too.
  const spans = lines[frame.findIndex((l) => l.includes("⌕"))]!.spans
  const field = spans[spans.findIndex((s) => s.text.includes("⌕")) + 1]!
  expect(hexOf(field.bg)).toBe(T.bg)
})

// --- subagents ---------------------------------------------------------------------

/** A subagent.list child: one attempt that started `ago` ms back, ended when it has a result. */
function child(id: string, role: string, task: string, status: string, ago: number, opts: { detached?: boolean; result?: boolean } = {}) {
  const at = (ms: number) => new Date(Date.now() - ms).toISOString()
  return {
    agent_id: id, role, task, canceled: false, detached: opts.detached ?? false, profile: null,
    attempts: [{ run_id: `run_${id}`, attempt_number: 1, status, version: 1, provider_id: "openai", model: "gpt-c", protocol: "responses",
      deadline_at: null, created_at: at(ago), admitted_at: at(ago), ended_at: opts.result ? at(0) : null,
      usage: { model_steps: 3, reported_steps: 3, input_tokens: 15_000, output_tokens: 3_400, total_tokens: 18_400, is_complete: true } }],
    results: opts.result ? [{ result_version: 1, run_id: `run_${id}`, status: "completed", code: null, apply_status: null, applied_files: null, acknowledged: false, user_action: null }] : [],
  }
}

test("a spawned subagent takes its spawn row's place, and the strip counts it while it works", async () => {
  const { t, f, rpc } = await running(110)
  rpc.subagents.push(child("agent_a1", "coding", "Fix the failing parser tests", "running", 5_000))
  f.activity({ activity_id: "sp1", kind: "status", state: "started", tool_display: "Spawn subagent" })
  f.activity({ activity_id: "sp1", kind: "status", state: "completed", tool_display: "Spawn subagent", duration_ms: 20 })
  const frame = await frameWith(t, "coding · Fix the failing parser tests")
  expect(frame).not.toContain("Spawn subagent")
  expect(frame).toContain("1 subagent")
  expect(frame).toContain("working")

  rpc.subagents[0] = child("agent_a1", "coding", "Fix the failing parser tests", "completed", 9_000, { result: true })
  rpc.subagentResults.agent_a1 = "Fixed the off-by-one in parseArgs; the three tests pass."
  f.subagentChanged()
  // The hint is read after a short settle.
  let done = ""
  for (let n = 0; n < 100 && (!done || done.includes("1 subagent")); n++) {
    await Bun.sleep(20)
    await t.renderOnce()
    done = t.captureCharFrame()
  }
  expect(done).not.toContain("1 subagent")
  expect(done).toContain("18k tok")
  await t.mockMouse.click(6, rowOf(done, "Fix the failing parser tests"))
  const opened = await frameWith(t, "Fixed the off-by-one in parseArgs")
  expect(opened).toContain("gpt-c")
})

test("a child that waits for approval shows so in its row and the strip", async () => {
  const { t, f, rpc } = await running(110)
  rpc.subagents.push(child("agent_b1", "review", "Check the RPC docs", "waiting_approval", 2_000, { detached: true }))
  f.activity({ activity_id: "sp2", kind: "status", state: "completed", tool_display: "Spawn subagent", duration_ms: 20 })
  const frame = await frameWith(t, "review · Check the RPC docs")
  expect(frame).toContain("background")
  expect(frame.split("\n").filter((l) => l.includes("waiting")).length).toBeGreaterThanOrEqual(2)
})

test("a reopened session's spawn rows show the children they spawned", async () => {
  const { t, rpc } = await setup(110, 30)
  rpc.subagents.push(child("agent_c1", "coding", "Survey the theme code", "completed", 60_000, { result: true }))
  rpc.turns = [{
    run_id: "run_old",
    items: [
      { type: "user", text: "survey it" },
      { type: "activity", activity: { activity_id: "act_s", kind: "status", state: "completed", tool_display: "Spawn subagent", duration_ms: 30 } },
      { type: "end", status: "completed", error_code: null, started_at: "2026-12-12T10:00:00Z", ended_at: "2026-12-12T10:01:00Z" },
    ],
  }]
  await openPanel(t, "/sessions", "Fix the parser")
  t.mockInput.pressEnter()
  const frame = await frameWith(t, "coding · Survey the theme code")
  expect(frame).not.toContain("Spawn subagent")
  expect(rpc.calls.find((c) => c.method === "subagent.list")?.params.runId).toBe("run_old")
  // A reopened session follows no live root: no strip.
  expect(frame).not.toContain("⑂")
})

test("a hint before the spawn row settles does not draw the child twice", async () => {
  const { t, f, rpc } = await running(110)
  rpc.subagents.push(child("agent_d1", "coding", "Rename the helpers", "running", 1_000))
  f.activity({ activity_id: "sp3", kind: "status", state: "started", tool_display: "Spawn subagent" })
  f.subagentChanged()
  await Bun.sleep(400)
  f.activity({ activity_id: "sp3", kind: "status", state: "completed", tool_display: "Spawn subagent", duration_ms: 20 })
  const frame = await frameWith(t, "coding · Rename the helpers")
  await Bun.sleep(400)
  await t.renderOnce()
  const after = t.captureCharFrame()
  expect(after.split("\n").filter((l) => l.includes("Rename the helpers") && l.includes("Subagent")).length).toBe(1)
  expect(after).not.toContain("Spawn subagent")
  void frame
})

test("an open row shows the result once its child finishes", async () => {
  const { t, f, rpc } = await running(110)
  rpc.subagents.push(child("agent_e1", "review", "Read the docs", "running", 1_000))
  f.activity({ activity_id: "sp4", kind: "status", state: "completed", tool_display: "Spawn subagent", duration_ms: 20 })
  const frame = await frameWith(t, "review · Read the docs")
  await t.mockMouse.click(6, rowOf(frame, "review · Read the docs"))
  await frameWith(t, "Still working")
  rpc.subagents[0] = child("agent_e1", "review", "Read the docs", "completed", 3_000, { result: true })
  rpc.subagentResults.agent_e1 = "The docs match the code."
  f.subagentChanged()
  await frameWith(t, "The docs match the code.")
})
