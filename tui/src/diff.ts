// An edit row carries what the edit replaced and what it wrote, encoded by the Host's
// AgentEditPreviewCodec. Opened, the row shows them as a line diff.

/** The before and after an edit row's detail encodes, or nothing when it encodes none. */
export function decodeEditPreview(detail: string | undefined): { before: string; after: string } | undefined {
  if (!detail) return undefined
  if (detail.startsWith("@@json ")) {
    try {
      const parsed = JSON.parse(detail.slice(7))
      if (Array.isArray(parsed) && parsed.length === 2 && typeof parsed[0] === "string" && typeof parsed[1] === "string")
        return { before: parsed[0], after: parsed[1] }
    } catch {}
    return undefined
  }
  // The older form: "@@ before ==> after", newlines escaped.
  if (!detail.startsWith("@@ ")) return undefined
  const at = detail.indexOf(" ==> ", 3)
  if (at < 0) return undefined
  return { before: detail.slice(3, at).replaceAll("\\n", "\n"), after: detail.slice(at + 5).replaceAll("\\n", "\n") }
}

export interface DiffLine {
  sign: " " | "-" | "+"
  text: string
}

/** Lines the diff compares; past this a preview shows plain removed-then-added lines. */
const MAX_LINES = 400

/** A line diff by longest common subsequence: unchanged lines once, removals before additions. */
export function lineDiff(before: string, after: string): DiffLine[] {
  const a = before ? before.split(/\r?\n/) : []
  const b = after ? after.split(/\r?\n/) : []
  if (a.length > MAX_LINES || b.length > MAX_LINES)
    return [...a.map((text) => ({ sign: "-" as const, text })), ...b.map((text) => ({ sign: "+" as const, text }))]
  // common[i][j]: the longest common run of a[i..] and b[j..].
  const common = Array.from({ length: a.length + 1 }, () => new Array<number>(b.length + 1).fill(0))
  for (let i = a.length - 1; i >= 0; i--)
    for (let j = b.length - 1; j >= 0; j--)
      common[i]![j] = a[i] === b[j] ? common[i + 1]![j + 1]! + 1 : Math.max(common[i + 1]![j]!, common[i]![j + 1]!)
  const out: DiffLine[] = []
  let i = 0
  let j = 0
  while (i < a.length && j < b.length) {
    if (a[i] === b[j]) {
      out.push({ sign: " ", text: a[i]! })
      i++
      j++
    } else if (common[i + 1]![j]! >= common[i]![j + 1]!) out.push({ sign: "-", text: a[i++]! })
    else out.push({ sign: "+", text: b[j++]! })
  }
  while (i < a.length) out.push({ sign: "-", text: a[i++]! })
  while (j < b.length) out.push({ sign: "+", text: b[j++]! })
  return out
}
