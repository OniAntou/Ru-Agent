// Syntax colour for an opened diff. JavaScript, TypeScript and Markdown use the tree-sitter
// parsers OpenTUI ships; every other language gets a small per-family scanner (keywords,
// strings, comments, numbers, types, calls, markup tags) that never needs a parser file.

export type Kind = "plain" | "keyword" | "string" | "comment" | "number" | "type" | "function" | "tag" | "attr"
export interface Span {
  text: string
  kind: Kind
}

const ext = (fileName: string) => /\.([a-z0-9]+)$/i.exec(fileName)?.[1]?.toLowerCase() ?? ""

/** The tree-sitter filetype OpenTUI ships for this file, if any. */
export function treeSitterType(fileName: string) {
  const e = ext(fileName)
  if (["ts", "mts", "cts"].includes(e)) return "typescript"
  if (e === "tsx") return "typescriptreact"
  if (["js", "mjs", "cjs", "jsx"].includes(e)) return "javascript"
  if (["md", "markdown"].includes(e)) return "markdown"
  if (e === "zig") return "zig"
  return undefined
}

interface Family {
  line: string[]
  block?: [string, string]
  keywords: Set<string>
  caseless?: boolean
  markup?: boolean
  css?: boolean
}

const words = (s: string) => new Set(s.split(" "))

const C_LIKE = words(
  "abstract as async await base bool break byte case catch char class const continue default delegate do double else enum " +
    "event explicit extern false final finally fixed float for foreach fn func go goto if impl implements import in int " +
    "interface internal is let lock long loop match mod module mut namespace new null nil object operator out override " +
    "package params private protected pub public readonly record ref return sealed self short sizeof static string struct " +
    "super switch this throw trait true try type typeof uint ulong unsafe use using var virtual void volatile when where " +
    "while yield get set init required function fun val defer chan select range map interface extends instanceof echo",
)
const PYTHON = words(
  "and as assert async await break class continue def del elif else except False finally for from global if import in " +
    "is lambda None nonlocal not or pass raise return True try while with yield self match case",
)
const SHELL = words(
  "if then else elif fi for while do done case esac function in return local export echo exit " +
    "param begin process end foreach switch try catch finally throw elseif filter",
)
const SQL = words(
  "select from where and or not insert into values update set delete create table alter drop index join left right inner " +
    "outer on group by order having limit offset as distinct null is in like between union all primary key foreign references",
)
const DATA = words("true false null yes no on off")

function familyOf(fileName: string): Family | undefined {
  const e = ext(fileName)
  if (["cs", "java", "c", "h", "cpp", "hpp", "cc", "go", "rs", "swift", "kt", "kts", "php", "dart", "scala", "ts", "tsx", "js", "jsx", "mjs", "cjs", "mts", "cts", "zig"].includes(e))
    return { line: ["//"], block: ["/*", "*/"], keywords: C_LIKE }
  if (["py", "pyw"].includes(e)) return { line: ["#"], keywords: PYTHON }
  if (["sh", "bash", "zsh", "ps1", "psm1", "psd1"].includes(e))
    return { line: ["#"], block: e.startsWith("ps") ? ["<#", "#>"] : undefined, keywords: SHELL, caseless: e.startsWith("ps") }
  if (["yaml", "yml", "toml", "ini", "conf", "cfg", "env", "gitignore"].includes(e)) return { line: ["#", ";"], keywords: DATA }
  if (["json", "jsonc"].includes(e)) return { line: ["//"], block: ["/*", "*/"], keywords: DATA }
  if (["sql"].includes(e)) return { line: ["--"], block: ["/*", "*/"], keywords: SQL, caseless: true }
  if (["css", "scss", "less"].includes(e)) return { line: e === "css" ? [] : ["//"], block: ["/*", "*/"], keywords: new Set(), css: true }
  if (["html", "htm", "xml", "xaml", "svg", "csproj", "props", "targets", "vue", "svelte", "razor", "cshtml"].includes(e))
    return { line: [], block: ["<!--", "-->"], keywords: new Set(), markup: true }
  return undefined
}

/** Each line of `text` as coloured spans, by the scanner for the file's language family. */
export function simpleLines(text: string, fileName: string): Span[][] {
  const lines = text ? text.split(/\r?\n/) : []
  const family = familyOf(fileName)
  if (!family) return lines.map((l) => (l ? [{ text: l, kind: "plain" as const }] : []))
  let inBlock = false
  let inTag = false
  return lines.map((line) => {
    const out: Span[] = []
    const push = (t: string, kind: Kind) => {
      if (!t) return
      const last = out[out.length - 1]
      if (last && last.kind === kind) last.text += t
      else out.push({ text: t, kind })
    }
    let i = 0
    while (i < line.length) {
      const rest = line.slice(i)
      if (inBlock) {
        const end = line.indexOf(family.block![1], i)
        const stop = end < 0 ? line.length : end + family.block![1].length
        push(line.slice(i, stop), "comment")
        i = stop
        if (end >= 0) inBlock = false
        continue
      }
      if (family.block && rest.startsWith(family.block[0])) {
        inBlock = true
        push(family.block[0], "comment")
        i += family.block[0].length
        continue
      }
      // "//" right after a colon is a URL's, not a comment.
      if (family.line.some((p) => rest.startsWith(p)) && !(rest.startsWith("//") && line[i - 1] === ":")) {
        push(rest, "comment")
        break
      }
      const ch = line[i]!
      if (family.markup && !inTag && ch === "<") {
        const name = /^<\/?[\w:.-]*/.exec(rest)![0]
        push(name, "tag")
        i += name.length
        inTag = true
        continue
      }
      if (family.markup && inTag && (ch === ">" || rest.startsWith("/>"))) {
        const close = ch === ">" ? ">" : "/>"
        push(close, "tag")
        i += close.length
        inTag = false
        continue
      }
      if (family.markup && !inTag) {
        const textRun = /^[^<]+/.exec(rest)![0]
        push(textRun, "plain")
        i += textRun.length
        continue
      }
      if (ch === '"' || ch === "'" || ch === "`") {
        let j = i + 1
        while (j < line.length && line[j] !== ch) j += line[j] === "\\" ? 2 : 1
        push(line.slice(i, Math.min(j + 1, line.length)), "string")
        i = Math.min(j + 1, line.length)
        continue
      }
      if (family.css && ch === "#" && /^#[0-9a-f]{3,8}\b/i.test(rest)) {
        const hex = /^#[0-9a-f]{3,8}/i.exec(rest)![0]
        push(hex, "number")
        i += hex.length
        continue
      }
      if (/[0-9]/.test(ch) && !/[\w$]/.test(line[i - 1] ?? "")) {
        const num = /^[0-9][\w.%]*/.exec(rest)![0]
        push(num, "number")
        i += num.length
        continue
      }
      if (/[A-Za-z_$@-]/.test(ch) && !(ch === "-" && !family.css)) {
        const word = (family.css || family.markup ? /^[@A-Za-z_$-][\w$-]*/ : /^[@A-Za-z_$][\w$]*/).exec(rest)?.[0]
        if (word) {
          const after = line.slice(i + word.length)
          let kind: Kind = "plain"
          if (family.markup) kind = inTag ? "attr" : "plain"
          else if (family.css)
            // A property opens its declaration: a word after a colon inside a value, such as a URL's scheme, is not one.
            kind = word.startsWith("@") ? "keyword" : /^\s*:(?!:)/.test(after) && /(^|[;{])\s*$/.test(line.slice(0, i)) ? "attr" : "plain"
          else if (family.keywords.has(family.caseless ? word.toLowerCase() : word)) kind = "keyword"
          else if (/^\s*\(/.test(after)) kind = "function"
          else if (/^[A-Z][a-z0-9]/.test(word) && family.keywords === C_LIKE) kind = "type"
          else if (family.keywords === DATA && /^\s*[:=]/.test(after)) kind = "attr"
          push(word, kind)
          i += word.length
          continue
        }
      }
      push(ch, "plain")
      i++
    }
    return out
  })
}

/** Tree-sitter highlights ([start, end, capture]) over `text`, as coloured spans per line. */
export function highlightLines(text: string, highlights: readonly (readonly [number, number, string, ...unknown[]])[]): Span[][] {
  const kinds = new Array<Kind>(text.length).fill("plain")
  // Wider captures come first and narrower ones, which are more specific, paint over them.
  const sorted = [...highlights].sort((a, b) => b[1] - b[0] - (a[1] - a[0]))
  for (const [start, end, capture] of sorted) {
    const kind = kindOf(capture)
    if (!kind) continue
    for (let i = Math.max(0, start); i < Math.min(end, text.length); i++) kinds[i] = kind
  }
  const out: Span[][] = []
  let line: Span[] = []
  for (let i = 0; i < text.length; i++) {
    const ch = text[i]!
    if (ch === "\n") {
      out.push(line)
      line = []
      continue
    }
    if (ch === "\r") continue
    const last = line[line.length - 1]
    if (last && last.kind === kinds[i]) last.text += ch
    else line.push({ text: ch, kind: kinds[i]! })
  }
  if (text) out.push(line)
  return out
}

function kindOf(capture: string): Kind | undefined {
  const head = capture.split(".")[0]
  if (capture.startsWith("markup.heading")) return "keyword"
  if (capture.startsWith("markup.raw") || capture.startsWith("markup.link")) return "string"
  switch (head) {
    case "keyword":
    case "conditional":
    case "repeat":
    case "include":
    case "exception":
      return "keyword"
    case "string":
    case "character":
      return "string"
    case "comment":
      return "comment"
    case "number":
    case "float":
    case "boolean":
    case "constant":
      return "number"
    case "type":
    case "constructor":
      return "type"
    case "function":
    case "method":
      return "function"
    case "tag":
      return "tag"
    case "attribute":
    case "property":
      return capture === "property" ? undefined : "attr"
    case "variable":
      return capture === "variable.parameter" ? "attr" : undefined
    default:
      return undefined
  }
}
