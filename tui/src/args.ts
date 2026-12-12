// Startup arguments, parsed before the renderer takes the screen.
import { existsSync, statSync } from "node:fs"
import { resolve } from "node:path"
import { S } from "./strings"

export interface StartOptions {
  workspace: string
  preset: "plan" | "standard"
  resume?: { latest: true } | { sessionId: string }
}

export type ParseResult = { ok: true; options: StartOptions } | { ok: false; exitCode: number; message: string }

export function parseArgs(argv: string[], cwd: string): ParseResult {
  let workspace: string | undefined
  let preset: StartOptions["preset"] = "standard"
  let resume: StartOptions["resume"]
  for (let i = 0; i < argv.length; i++) {
    const a = argv[i]
    if (a === "-h" || a === "--help") return { ok: false, exitCode: 0, message: S.cli.usage }
    else if (a === "-c" || a === "--continue") resume = { latest: true }
    else if (a === "--plan") preset = "plan"
    else if (a === "--session" || a === "-s") {
      const id = argv[++i]
      if (!id || id.startsWith("-") || id.length > 64) return fail(S.cli.needsSessionId)
      resume = { sessionId: id }
    } else if (a.startsWith("-")) return fail(S.cli.unknownFlag(a))
    else if (workspace === undefined) workspace = a
    else return fail(S.cli.extraArgument(a))
  }
  const path = resolve(cwd, workspace ?? ".")
  if (!existsSync(path) || !statSync(path).isDirectory()) return fail(S.cli.notAFolder(path))
  return { ok: true, options: { workspace: path, preset, resume } }
}

function fail(message: string): ParseResult {
  return { ok: false, exitCode: 2, message: `${message}\n\n${S.cli.usage}` }
}
