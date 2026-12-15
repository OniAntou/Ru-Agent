import { expect, test } from "bun:test"
import { highlightLines, simpleLines, treeSitterType } from "./highlight"

const kinds = (line: { text: string; kind: string }[]) => line.filter((s) => s.kind !== "plain").map((s) => `${s.kind}:${s.text}`)

test("C# lines colour keywords, types, calls, strings, numbers and comments", () => {
  const [line] = simpleLines('public static Task Run(int n) => Log("x", 42); // done', "Program.cs")
  expect(kinds(line!)).toEqual([
    "keyword:public", "keyword:static", "type:Task", "function:Run", "keyword:int", "function:Log",
    'string:"x"', "number:42", "comment:// done",
  ])
})

test("a block comment carries over to the next lines", () => {
  const lines = simpleLines("int a; /* one\nstill\nend */ int b;", "a.c")
  expect(kinds(lines[1]!)).toEqual(["comment:still"])
  expect(kinds(lines[2]!)).toEqual(["comment:end */", "keyword:int"])
})

test("HTML colours tags and attributes, and leaves text plain", () => {
  const [line] = simpleLines('<a class="logo" href="#top">Dịch vụ</a>', "index.html")
  expect(kinds(line!)).toEqual(["tag:<a", "attr:class", 'string:"logo"', "attr:href", 'string:"#top"', "tag:>", "tag:</a>"])
})

test("CSS colours properties, hex colours and at-rules; a URL is not a comment", () => {
  const [rule, media] = simpleLines("  color: #ff00aa; background: url(https://x.io/a.png);\n@media (max-width: 600px) {", "style.css")
  expect(kinds(rule!)).toEqual(["attr:color", "number:#ff00aa", "attr:background"])
  expect(kinds(media!)).toContain("keyword:@media")
})

test("Python and an unknown file", () => {
  expect(kinds(simpleLines("def f(x): return None  # why", "a.py")[0]!)).toEqual([
    "keyword:def", "function:f", "keyword:return", "keyword:None", "comment:# why",
  ])
  expect(simpleLines("anything at all", "notes.txt")).toEqual([[{ text: "anything at all", kind: "plain" }]])
})

test("only the languages OpenTUI ships go to tree-sitter", () => {
  expect(treeSitterType("a.tsx")).toBe("typescriptreact")
  expect(treeSitterType("b.mjs")).toBe("javascript")
  expect(treeSitterType("c.cs")).toBeUndefined()
})

test("tree-sitter highlights become spans per line, the narrower capture winning", () => {
  const text = "const a = 1\nfoo()"
  const lines = highlightLines(text, [[0, 11, "variable"], [0, 5, "keyword"], [10, 11, "number"], [12, 15, "function.call"]])
  expect(kinds(lines[0]!)).toEqual(["keyword:const", "number:1"])
  expect(kinds(lines[1]!)).toEqual(["function:foo"])
})
