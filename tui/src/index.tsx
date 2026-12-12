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

createRoot(renderer).render(<App chat={chat} onExit={exit} />)
void chat.connect()
