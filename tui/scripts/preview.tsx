// Renders the TUI in scripted states and serves them as colored HTML, so the
// design can be reviewed in a browser without a model or a Host.
//   bun scripts/preview.tsx [port]
import type { CapturedFrame } from "@opentui/core"
import { testRender } from "@opentui/react/test-utils"
import { App } from "../src/app"
import { ChatController } from "../src/chat"
import { fakeRpc, frames } from "../src/testing/fake-rpc"

type Input = Awaited<ReturnType<typeof testRender>>["mockInput"]
type Scene = {
  name: string
  width: number
  height: number
  play: (f: ReturnType<typeof frames>, chat: ChatController, input: Input) => Promise<void>
}

const md = [
  "Added `parseConfig` and tests for it.",
  "",
  "## Changes",
  "- **src/config.ts**: reads the file and checks required keys",
  "- **src/config.test.ts**: 3 new tests",
  "",
  "```ts",
  "export function parseConfig(text: string): Config {",
  "  const raw = JSON.parse(text) // throws on bad JSON",
  "  return { port: raw.port ?? 8080 }",
  "}",
  "```",
].join("\n")

const scenes: Scene[] = [
  { name: "Welcome", width: 110, height: 30, play: async () => {} },
  {
    name: "Conversation with tools",
    width: 110,
    height: 44,
    play: async (f, chat) => {
      await chat.submit("Add a parseConfig function that reads config.json, with tests")
      f.usage(18_800, 200_000)
      f.activity({ activity_id: "a1", kind: "thinking", state: "started" })
      f.activity({ activity_id: "a1", kind: "thinking", state: "completed", duration_ms: 2800 })
      f.delta("Let me look at the project layout first.", "step_" + "1".repeat(32))
      f.activity({ activity_id: "t1", kind: "todo", state: "completed", count: 3, todos: [
        { content: "Read the config loader", status: "completed" },
        { content: "Add parseConfig with defaults", status: "in_progress" },
        { content: "Cover it with tests", status: "pending" },
      ] })
      f.activity({ activity_id: "a2", kind: "explore", state: "completed", tool_display: "List", count: 14, duration_ms: 31, safe_code: "ok" })
      f.activity({ activity_id: "a3", kind: "analyze", state: "completed", tool_display: "View", file_name: "src/config.ts", duration_ms: 44, safe_code: "ok" })
      f.activity({ activity_id: "a4", kind: "edit", state: "completed", tool_display: "Edit", file_name: "src/config.ts", added: 18, removed: 2, duration_ms: 120, safe_code: "ok" })
      f.activity({ activity_id: "a5", kind: "terminal", state: "started", tool_display: "Terminal", detail: "bun test src/config.test.ts" })
      f.output("bun test v1.4.0\n\nsrc/config.test.ts:\n✓ parses port [0.4ms]\n✓ defaults port [0.1ms]\n✓ rejects bad JSON [0.2ms]\n\n 3 pass\n 0 fail\n")
      f.activity({ activity_id: "a5", kind: "terminal", state: "completed", tool_display: "Terminal", detail: "bun test src/config.test.ts", exit_code: 0, duration_ms: 1840, safe_code: "ok" })
      f.activity({ activity_id: "a6", kind: "thinking", state: "started" })
      f.activity({ activity_id: "a6", kind: "thinking", state: "completed", duration_ms: 1500 })
      f.delta(md, "step_" + "2".repeat(32))
      f.event({ event_type: "model.usage_recorded", input_tokens: 21_400, output_tokens: 612 })
      ;(chat as any).state.runStartedAt = Date.now() - 12_400
      f.event({ event_type: "run.state_changed", status: "completed" })
    },
  },
  {
    name: "Running",
    width: 110,
    height: 26,
    play: async (f, chat) => {
      await chat.submit("Run the whole test suite")
      f.usage(42_000, 200_000)
      f.activity({ activity_id: "b1", kind: "thinking", state: "started" })
      f.activity({ activity_id: "b1", kind: "thinking", state: "completed", duration_ms: 900 })
      f.activity({ activity_id: "b2", kind: "terminal", state: "started", tool_display: "Terminal", detail: "bun test" })
      f.output("src/a.test.ts: 12 pass\nsrc/b.test.ts: 8 pass\nsrc/c.test.ts: running…\n")
    },
  },
  {
    name: "Approval",
    width: 110,
    height: 26,
    play: async (f, chat) => {
      await chat.submit("Write a note to C:\\notes\\todo.md")
      f.activity({ activity_id: "c1", kind: "edit", state: "started", tool_display: "Write", file_name: "C:\\notes\\todo.md" })
      f.event({ event_type: "approval.requested", safe_summary: "external_directory_required", approval_id: "apr_" + "c".repeat(32) })
    },
  },
  {
    name: "Slash commands",
    width: 110,
    height: 26,
    play: async (_f, _chat, input) => {
      await input.typeText("/")
    },
  },
  {
    name: "Model panel",
    width: 110,
    height: 30,
    play: async (_f, _chat, input) => {
      await input.typeText("/model")
      input.pressEnter()
      await Bun.sleep(50)
      input.pressArrow("down")
    },
  },
  {
    name: "Sessions panel",
    width: 110,
    height: 26,
    play: async (_f, _chat, input) => {
      await input.typeText("/sessions")
      input.pressEnter()
    },
  },
]

function toHtml(frame: CapturedFrame) {
  const esc = (s: string) => s.replace(/&/g, "&amp;").replace(/</g, "&lt;")
  const hex = (c: any) => {
    const [r, g, b, a] = c.toInts()
    return a === 0 ? "transparent" : `rgb(${r},${g},${b})`
  }
  return frame.lines
    .map((line) =>
      line.spans
        .map((s) => {
          const st = [`color:${hex(s.fg)}`, `background:${hex(s.bg)}`]
          if (s.attributes & 1) st.push("font-weight:700")
          if (s.attributes & 4) st.push("font-style:italic")
          if (s.attributes & 8) st.push("text-decoration:underline")
          if (s.attributes & 2) st.push("opacity:.6")
          return `<span style="${st.join(";")}">${esc(s.text)}</span>`
        })
        .join(""),
    )
    .map((l) => `<div class="l">${l}</div>`)
    .join("")
}

async function renderScene(scene: Scene) {
  const rpc = fakeRpc()
  const chat = new ChatController("D:\\work\\ru-demo", rpc as any)
  await chat.connect()
  const t = await testRender(<App chat={chat} onExit={() => {}} />, { width: scene.width, height: scene.height })
  await t.renderOnce()
  await scene.play(frames(rpc), chat, t.mockInput)
  for (let i = 0; i < 12; i++) {
    await Bun.sleep(50)
    await t.renderOnce()
  }
  const html = toHtml(t.captureSpans())
  t.renderer.destroy()
  return html
}

const port = Number(process.argv[2] ?? 4790)
const page = async () => {
  const parts: string[] = []
  for (const s of scenes) parts.push(`<h2>${s.name}</h2><pre>${await renderScene(s)}</pre>`)
  return `<!doctype html><meta charset="utf-8"><title>Ru TUI preview</title>
<style>body{background:#111;color:#ccc;font:14px system-ui;padding:16px}
pre{font:14px "Cascadia Mono","Cascadia Code",Consolas,monospace;display:inline-block;margin:0 0 24px;border:1px solid #222}
.l{height:19px;line-height:19px;white-space:pre}.l span{display:inline-block;height:19px}
h2{font-weight:500;font-size:13px;color:#889;margin:8px 0}</style>${parts.join("")}`
}

// Scenes render one page at a time: two test renderers at once trip each other.
let rendering: Promise<string> | undefined
Bun.serve({
  port,
  async fetch(req) {
    if (new URL(req.url).pathname !== "/") return new Response("", { status: 404 })
    rendering ??= page().finally(() => (rendering = undefined))
    return new Response(await rendering, { headers: { "content-type": "text/html; charset=utf-8" } })
  },
})
console.log(`preview on http://localhost:${port}`)
