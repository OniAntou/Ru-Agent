import { readPrefs, writePrefs } from "./prefs"
import { S } from "./strings"

export interface Palette {
  bg: string
  panel: string
  raised: string
  line: string
  text: string
  /** Emphasis inside text: bold words and minor headings. */
  bright: string
  muted: string
  faint: string
  accent: string
  violet: string
  cyan: string
  ok: string
  warn: string
  err: string
  /** Text on an accent fill, such as the preset badge. */
  ink: string
  /** Code: string literals and parameters. */
  string: string
  param: string
  /** Diff rows: the fill behind an added and a removed line. */
  addBg: string
  delBg: string
}

export type ThemeName = "ru" | "nebula" | "meteor" | "paper" | "mono"

export const THEMES: Record<ThemeName, Palette> = {
  // A neutral black base. Ru green (docs-site/DESIGN.md) is kept for the few
  // marks that mean "engaged" or "primary": logo, focused composer, mode, done.
  ru: {
    bg: "#000000", panel: "#0c0c0c", raised: "#1c1c1c", line: "#2e2e2e", text: "#e8e8e8", bright: "#ffffff",
    muted: "#a6a6a6", faint: "#6a6a6a", accent: "#00e676", violet: "#d0d0d0", cyan: "#7cc4ff", ok: "#00e676",
    warn: "#ffb224", err: "#ff6b5e", ink: "#04140b", string: "#c9b98a", param: "#e8b4d8",
    addBg: "#0d3320", delBg: "#3d1512",
  },
  // A violet night sky, after the GUI's Nebula.
  nebula: {
    bg: "#0b0a14", panel: "#12101f", raised: "#1d1a30", line: "#2c2846", text: "#e6e3f5", bright: "#ffffff",
    muted: "#a9a3c9", faint: "#6b6590", accent: "#b18cff", violet: "#cfc6ff", cyan: "#7fd4ff", ok: "#6ee7b7",
    warn: "#ffc766", err: "#ff7a8a", ink: "#140b26", string: "#e3c98f", param: "#f0b3e0",
    addBg: "#10332c", delBg: "#3a1426",
  },
  // Deep navy with amber marks, after the GUI's Meteor Shower.
  meteor: {
    bg: "#070b14", panel: "#0d1320", raised: "#18202f", line: "#263042", text: "#e4e9f2", bright: "#ffffff",
    muted: "#9aa6ba", faint: "#5f6b80", accent: "#ffb347", violet: "#d5dbe6", cyan: "#79c0ff", ok: "#5ee0a0",
    warn: "#ffcc5c", err: "#ff6f61", ink: "#1a1004", string: "#d8c48f", param: "#e8b4d8",
    addBg: "#0e3226", delBg: "#3a1518",
  },
  // Dark text on warm paper, for a light terminal.
  paper: {
    bg: "#fafaf7", panel: "#f0efe9", raised: "#e6e4dc", line: "#d4d1c6", text: "#1f1f1c", bright: "#000000",
    muted: "#57554e", faint: "#8a877d", accent: "#0a8f4e", violet: "#3d3b36", cyan: "#0b62a8", ok: "#0a8f4e",
    warn: "#a35f00", err: "#c4321f", ink: "#ffffff", string: "#7a5a12", param: "#8a2f6e",
    addBg: "#d6f2dc", delBg: "#f9d9d4",
  },
  // Grays only; errors keep their red.
  mono: {
    bg: "#000000", panel: "#0a0a0a", raised: "#1a1a1a", line: "#333333", text: "#f0f0f0", bright: "#ffffff",
    muted: "#b0b0b0", faint: "#707070", accent: "#ffffff", violet: "#d0d0d0", cyan: "#d0d0d0", ok: "#ffffff",
    warn: "#e0e0e0", err: "#ff5f5f", ink: "#000000", string: "#c8c8c8", param: "#e0e0e0",
    addBg: "#2e2e2e", delBg: "#3a1212",
  },
}

export const isTheme = (name: unknown): name is ThemeName => typeof name === "string" && name in THEMES

/** The colors every component reads at render; a theme change rewrites them in place. */
export const T: Palette = { ...THEMES.ru }

let current: ThemeName = "ru"
const listeners = new Set<() => void>()

export const themeName = () => current
export function subscribeTheme(listener: () => void) {
  listeners.add(listener)
  return () => void listeners.delete(listener)
}

/** Applies a theme; `save` also keeps it for the next start. False when it could not be saved. */
export function setTheme(name: ThemeName, save = false): boolean {
  current = name
  Object.assign(T, THEMES[name])
  for (const listener of listeners) listener()
  return save ? writePrefs({ ...readPrefs(), theme: name }) : true
}

/** The theme saved last time, applied before the first frame. */
export function loadTheme() {
  const saved = readPrefs().theme
  if (isTheme(saved)) setTheme(saved)
}

export const SPINNER = ["⠋", "⠙", "⠹", "⠸", "⠼", "⠴", "⠦", "⠧", "⠇", "⠏"]

/** A left bar drawn with the half block, so it reads as a rule, not a box. */
export const BAR = {
  topLeft: "▌",
  bottomLeft: "▌",
  vertical: "▌",
  topRight: " ",
  bottomRight: " ",
  horizontal: " ",
  topT: " ",
  bottomT: " ",
  leftT: "▌",
  rightT: " ",
  cross: " ",
}

export function fmtTokens(n: number) {
  if (n >= 1_000_000) return `${(n / 1_000_000).toFixed(1).replace(/\.0$/, "")}M`
  if (n >= 1000) return `${(n / 1000).toFixed(n >= 10_000 ? 0 : 1)}k`
  return String(n)
}

export function fmtDuration(ms: number) {
  if (ms < 1000) return `${ms}ms`
  const s = ms / 1000
  if (s < 60) return `${s.toFixed(s < 10 ? 1 : 0)}s`
  return `${Math.floor(s / 60)}m ${Math.round(s % 60)}s`
}

/** Turns a Host safe code into words; an unknown code stays readable as-is. */
export function humanize(code: string | undefined) {
  if (!code) return ""
  return S.codes[code] ?? code.replace(/_/g, " ")
}
