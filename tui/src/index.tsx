import { createCliRenderer } from "@opentui/core"
import { createRoot } from "@opentui/react"
import { App } from "./app"
import { ChatController } from "./chat"

const chat = new ChatController(process.cwd())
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
void chat.connect()
