// The TUI's own preferences, kept apart from the Host's settings: they describe this
// terminal client only. One small JSON file; RU_TUI_PREFS moves it (tests use that).
import { mkdirSync, readFileSync, writeFileSync } from "node:fs"
import { homedir } from "node:os"
import { dirname, join } from "node:path"

export interface Prefs {
  theme?: string
}

export function prefsPath() {
  return process.env.RU_TUI_PREFS || join(process.env.LOCALAPPDATA || homedir(), "Ru", "tui.json")
}

/** What was saved; a missing or unreadable file reads as nothing saved. */
export function readPrefs(): Prefs {
  try {
    const parsed = JSON.parse(readFileSync(prefsPath(), "utf8"))
    return parsed && typeof parsed === "object" ? parsed : {}
  } catch {
    return {}
  }
}

/** False when the file could not be written; the change still applies to this run. */
export function writePrefs(prefs: Prefs): boolean {
  try {
    mkdirSync(dirname(prefsPath()), { recursive: true })
    writeFileSync(prefsPath(), JSON.stringify(prefs, null, 2))
    return true
  } catch {
    return false
  }
}
