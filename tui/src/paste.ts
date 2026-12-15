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

// Images: a pasted or dropped image path, or a clipboard screenshot, stands in the composer as
// a label. The label stays in the prompt so the turn reads the same live and reopened; the
// image itself travels beside it, by path, for each label still in the text.

/** The most images one prompt carries, as the Host allows. */
export const MAX_IMAGES = 10

const IMAGE_FILE = /\.(png|jpe?g|webp|bmp)$/i
const IMAGE_LABEL = /\[image #(\d+)(?: · [^\]\n]*)?\]/g

/** The image file a paste names: one line, optionally quoted, with an image extension. */
export function imagePathOf(text: string) {
  let path = text.trim()
  if (!path || path.includes("\n") || path.length > 1024) return undefined
  const quoted = /^(["'])(.*)\1$/.exec(path)
  if (quoted) path = quoted[2]!
  return IMAGE_FILE.test(path) ? path : undefined
}

/** A clipboard screenshot has no name worth showing; a file keeps its own. */
export const imageLabel = (id: number, name: string) =>
  name.startsWith("ru-img-") ? `[image #${id}]` : `[image #${id} · ${name}]`

/** The paths of the labels still in the prompt, in the order they appear, each once. */
export function imagesIn(draft: string, images: ReadonlyMap<number, string>) {
  const paths: string[] = []
  for (const [, id] of draft.matchAll(IMAGE_LABEL)) {
    const path = images.get(Number(id))
    if (path && !paths.includes(path)) paths.push(path)
  }
  return paths
}
