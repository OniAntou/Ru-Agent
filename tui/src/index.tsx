import { createCliRenderer } from "@opentui/core"
import { createRoot } from "@opentui/react"
import { App } from "./app"
import { parseArgs } from "./args"
import { ChatController } from "./chat"
import { RpcClient } from "./rpc"
import { loadTheme } from "./theme"

// Flags are read before the renderer takes the screen, so help and errors print plainly.
const parsed = parseArgs(process.argv.slice(2), process.cwd())
if (!parsed.ok) {
  ;(parsed.exitCode === 0 ? console.log : console.error)(parsed.message)
  process.exit(parsed.exitCode)
}
const { options } = parsed
loadTheme()
const chat = new ChatController(options.workspace, new RpcClient(), options.preset)
const renderer = await createCliRenderer({ exitOnCtrlC: false })

let exiting = false
async function exit() {
  if (exiting) return
  exiting = true
  renderer.destroy()
  await chat.dispose().catch(() => {})
  // A Host the bridge started may inherit our pipes and keep readers alive.
  process.exit(0)
}

// When a terminal narrows, it reflows the old frame onto the rows below, but in
// alternate-screen mode OpenTUI only diffs against its own last frame, so the
// reflowed cells stay on screen. Once resizing settles, force one full repaint:
// a debounced resize that saw another size and lands on the current one
// repaints every cell, and only the last queued size is ever applied.
let repaintTimer: ReturnType<typeof setTimeout> | undefined
// A same-size repaint emits no resize event, so this cannot loop.
renderer.on("resize", () => {
  clearTimeout(repaintTimer)
  repaintTimer = setTimeout(() => {
    const { columns, rows } = process.stdout
    if (exiting || !columns || !rows || rows < 2) return
    renderer.requestResize(columns, rows - 1)
    renderer.requestResize(columns, rows)
  }, 150)
})

createRoot(renderer).render(<App chat={chat} onExit={exit} />)
void chat.connect().then(() => options.resume && chat.resumeAtStart(options.resume))
