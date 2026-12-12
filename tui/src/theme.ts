import { S } from "./strings"

// Ru's brand palette (docs-site/DESIGN.md): graphite tinted toward green,
// bone inks, and Ru green as the one brand ink for primary and engaged marks.
export const T = {
  bg: "#070b09",
  panel: "#0b100e",
  raised: "#17211d",
  line: "#26332d",
  text: "#e6ece7",
  muted: "#a9b6af",
  faint: "#6b7a72",
  accent: "#00e676",
  violet: "#4ff0a1",
  cyan: "#7cc4ff",
  ok: "#00e676",
  warn: "#ffb224",
  err: "#ff6b5e",
  ink: "#04140b",
} as const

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
  if (n >= 1_000_000) return `${(n / 1_000_000).toFixed(1)}M`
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
