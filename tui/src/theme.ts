import { S } from "./strings"

// Black: a neutral black base with the same accent hues, tuned for cells.
export const T = {
  bg: "#000000",
  panel: "#0e0e0e",
  raised: "#1a1a1a",
  line: "#2c2c2c",
  text: "#e6e6e6",
  muted: "#a3a3a3",
  faint: "#666666",
  accent: "#7aa2ff",
  violet: "#b490ff",
  cyan: "#6fd6e8",
  ok: "#7fdc9f",
  warn: "#f3c97a",
  err: "#ff7d93",
  ink: "#000000",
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
