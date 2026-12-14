import { S } from "./strings"

// A neutral black base. Ru green (docs-site/DESIGN.md) is kept for the few
// marks that mean "engaged" or "primary": logo, focused composer, mode, done.
export const T = {
  bg: "#000000",
  panel: "#0c0c0c",
  raised: "#1c1c1c",
  line: "#2e2e2e",
  text: "#e8e8e8",
  /** Emphasis inside text: bold words and minor headings. */
  bright: "#ffffff",
  muted: "#a6a6a6",
  faint: "#6a6a6a",
  accent: "#00e676",
  violet: "#d0d0d0",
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
