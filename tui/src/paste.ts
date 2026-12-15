// Long prompt text: a large paste stands in the composer as one label, and a long prompt
// shows folded in the transcript. Either way the run receives the text as written.

/** A paste this big becomes a label in the composer. */
export const PASTE_LINES = 20
export const PASTE_CHARS = 4000

const LABEL = /\[pasted #(\d+) · [^\]\n]*\]/g

export const isLargePaste = (text: string) => lineCount(text) >= PASTE_LINES || text.length >= PASTE_CHARS

export function pasteLabel(id: number, text: string) {
  const lines = lineCount(text)
  return `[pasted #${id} · ${lines > 1 ? `${lines} lines` : `${text.length.toLocaleString("en-US")} chars`}]`
}

/** The prompt with each label put back as the text it stands for; a label edited by hand stays as typed. */
export function expandPastes(draft: string, pastes: ReadonlyMap<number, string>) {
  return draft.replace(LABEL, (label, id) => pastes.get(Number(id)) ?? label)
}

const lineCount = (text: string) => text.split("\n").length

/**
 * The first `max` rows of `text` as a terminal `cols` wide would show them, and how many
 * rows are left; nothing is cut when the rest would be a row or two.
 */
export function foldRows(text: string, cols: number, max: number): { shown: string; hidden: number } {
  const width = Math.max(10, cols)
  const rows = text.split("\n").map((line) => Math.max(1, Math.ceil(line.length / width)))
  const total = rows.reduce((a, b) => a + b, 0)
  if (total <= max + 2) return { shown: text, hidden: 0 }
  const out: string[] = []
  let used = 0
  for (const [i, line] of text.split("\n").entries()) {
    if (used >= max) break
    const room = max - used
    out.push(rows[i]! <= room ? line : line.slice(0, room * width))
    used += Math.min(rows[i]!, room)
  }
  return { shown: out.join("\n"), hidden: total - used }
}
