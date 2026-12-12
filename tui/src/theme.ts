// Nebula: the navy palette of the desktop app's Nebula theme, tuned for cells.
export const T = {
  bg: "#0b1021",
  panel: "#11182e",
  raised: "#18213d",
  line: "#26304f",
  text: "#dce2f3",
  muted: "#9099b8",
  faint: "#5b6585",
  accent: "#7aa2ff",
  violet: "#b490ff",
  cyan: "#6fd6e8",
  ok: "#7fdc9f",
  warn: "#f3c97a",
  err: "#ff7d93",
  ink: "#0b1021",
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

const CODES: Record<string, string> = {
  external_directory_required: "Thao tác ngoài thư mục workspace",
  approval_denied: "Đã bị từ chối",
  workspace_trust_required: "Workspace chưa được tin cậy",
}

/** Turns a Host safe code into words; an unknown code stays readable as-is. */
export function humanize(code: string | undefined) {
  if (!code) return ""
  return CODES[code] ?? code.replace(/_/g, " ")
}
