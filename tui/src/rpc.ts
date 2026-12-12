// Stdio JSON-RPC 2.0 client for `RuAgent.Cli agent rpc` (protocol version 1).
// The bridge owns Host attach, auth and the Broker boundary; this side only
// speaks NDJSON frames over the child's stdin/stdout.
import { existsSync } from "node:fs"
import { dirname, join, resolve } from "node:path"
import type { Subprocess } from "bun"

export const PROTOCOL_VERSION = 1
const MAX_FRAME_BYTES = 1024 * 1024

export class RpcError extends Error {
  constructor(
    readonly code: number,
    message: string,
    readonly ruCode?: string,
  ) {
    super(message)
  }
}

type Pending = { resolve: (v: any) => void; reject: (e: Error) => void }
type NotificationHandler = (method: string, params: any) => void

/** Finds the published CLI: RU_CLI wins, then the main checkout's publish output. */
export function locateCli(): string {
  const fromEnv = process.env.RU_CLI
  if (fromEnv) return fromEnv
  const rel = "backend-dotnet/RuAgent.Cli/bin/Release/net10.0-windows/win-x64/publish/RuAgent.Cli.exe"
  let dir = resolve(import.meta.dir, "..", "..")
  for (let i = 0; i < 4; i++) {
    const candidate = join(dir, rel)
    if (existsSync(candidate)) return candidate
    dir = dirname(dir)
  }
  // In a linked worktree the build output lives in the main checkout.
  const common = Bun.spawnSync(["git", "rev-parse", "--path-format=absolute", "--git-common-dir"], {
    cwd: import.meta.dir,
  })
  if (common.success) {
    const candidate = join(dirname(common.stdout.toString().trim()), rel)
    if (existsSync(candidate)) return candidate
  }
  throw new Error("RuAgent.Cli.exe not found: set RU_CLI or run build.bat")
}

export class RpcClient {
  private proc: Subprocess<"pipe", "pipe", "pipe">
  private nextId = 1
  private pending = new Map<number, Pending>()
  private handlers = new Set<NotificationHandler>()
  private closed = false
  readonly stderrLines: string[] = []

  constructor(cliPath = locateCli()) {
    this.proc = Bun.spawn([cliPath, "agent", "rpc"], {
      stdin: "pipe",
      stdout: "pipe",
      stderr: "pipe",
    })
    void this.readFrames()
    void this.readStderr()
    void this.proc.exited.then((code) => this.fail(new Error(`rpc bridge exited (${code})`)))
  }

  onNotification(handler: NotificationHandler): () => void {
    this.handlers.add(handler)
    return () => this.handlers.delete(handler)
  }

  async initialize() {
    return this.request("initialize", { protocolVersion: PROTOCOL_VERSION })
  }

  request<T = any>(method: string, params: Record<string, unknown> = {}): Promise<T> {
    if (this.closed) return Promise.reject(new Error("rpc bridge is closed"))
    const id = this.nextId++
    const line = JSON.stringify({ jsonrpc: "2.0", id, method, params }) + "\n"
    if (Buffer.byteLength(line) > MAX_FRAME_BYTES) {
      return Promise.reject(new Error(`request ${method} exceeds the 1 MiB frame cap`))
    }
    return new Promise<T>((resolve, reject) => {
      this.pending.set(id, { resolve, reject })
      this.proc.stdin.write(line)
      this.proc.stdin.flush()
    })
  }

  async close() {
    if (this.closed) return
    this.closed = true
    try {
      this.proc.stdin.end()
    } catch {}
    const timer = setTimeout(() => this.proc.kill(), 2000)
    await this.proc.exited
    clearTimeout(timer)
  }

  private async readFrames() {
    const decoder = new TextDecoder()
    let buffer = ""
    try {
      for await (const chunk of this.proc.stdout) {
        buffer += decoder.decode(chunk, { stream: true })
        let nl: number
        while ((nl = buffer.indexOf("\n")) >= 0) {
          const line = buffer.slice(0, nl).replace(/\r$/, "")
          buffer = buffer.slice(nl + 1)
          if (line.length > 0) this.dispatch(line)
        }
      }
    } catch (e) {
      this.fail(e instanceof Error ? e : new Error(String(e)))
    }
  }

  private async readStderr() {
    const decoder = new TextDecoder()
    let buffer = ""
    for await (const chunk of this.proc.stderr) {
      buffer += decoder.decode(chunk, { stream: true })
      const lines = buffer.split(/\r?\n/)
      buffer = lines.pop() ?? ""
      for (const l of lines) if (l) this.stderrLines.push(l)
      if (this.stderrLines.length > 200) this.stderrLines.splice(0, this.stderrLines.length - 200)
    }
  }

  private dispatch(line: string) {
    let msg: any
    try {
      msg = JSON.parse(line)
    } catch {
      this.stderrLines.push(`unparseable frame: ${line.slice(0, 120)}`)
      return
    }
    if (typeof msg.id === "number" && this.pending.has(msg.id)) {
      const p = this.pending.get(msg.id)!
      this.pending.delete(msg.id)
      if (msg.error) {
        const data = msg.error.data ?? {}
        p.reject(new RpcError(msg.error.code, msg.error.message, data.ruCode))
      } else {
        p.resolve(msg.result)
      }
      return
    }
    if (typeof msg.method === "string") {
      for (const h of this.handlers) h(msg.method, msg.params ?? {})
    }
  }

  private fail(error: Error) {
    this.closed = true
    for (const p of this.pending.values()) p.reject(error)
    this.pending.clear()
    for (const h of this.handlers) h("bridge.closed", { message: error.message })
  }
}
