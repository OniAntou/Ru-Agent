import { afterEach, expect, test } from "bun:test"
import { rmSync, writeFileSync } from "node:fs"
import { tmpdir } from "node:os"
import { join } from "node:path"
import { T, THEMES, loadTheme, setTheme, themeName } from "./theme"

const PREFS = join(tmpdir(), `ru-tui-theme-${process.pid}.json`)
process.env.RU_TUI_PREFS = PREFS
afterEach(() => {
  setTheme("ru")
  rmSync(PREFS, { force: true })
})

test("every theme names every color", () => {
  const keys = Object.keys(THEMES.ru).sort()
  for (const palette of Object.values(THEMES)) expect(Object.keys(palette).sort()).toEqual(keys)
})

test("a saved theme is applied at start; an unknown or unreadable one is ignored", () => {
  writeFileSync(PREFS, JSON.stringify({ theme: "paper" }))
  loadTheme()
  expect(themeName()).toBe("paper")
  expect(T.bg).toBe(THEMES.paper.bg)

  setTheme("ru")
  writeFileSync(PREFS, JSON.stringify({ theme: "neon" }))
  loadTheme()
  expect(themeName()).toBe("ru")

  writeFileSync(PREFS, "{not json")
  loadTheme()
  expect(themeName()).toBe("ru")
})
