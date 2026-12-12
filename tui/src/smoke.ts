// Headless check of the RPC bridge: no model call, no UI.
import { RpcClient } from "./rpc"

const rpc = new RpcClient()
try {
  const init = await rpc.initialize()
  console.log("initialize:", init.protocolVersion, init.methods.length, "methods")
  console.log("host.status:", await rpc.request("host.status"))
  const sessions = await rpc.request("session.list")
  console.log("session.list:", JSON.stringify(sessions).slice(0, 200))
} catch (e) {
  console.error("smoke failed:", e)
  console.error(rpc.stderrLines.slice(-10).join("\n"))
  process.exitCode = 1
} finally {
  await rpc.close()
  // A Host the bridge started may inherit our pipes and keep readers alive.
  process.exit()
}
