import { expect, test } from "bun:test"
import { expandPastes, foldRows, isLargePaste, pasteLabel } from "./paste"

test("a paste becomes a label from 20 lines or 4000 characters", () => {
  expect(isLargePaste("a\n".repeat(18))).toBe(false)
  expect(isLargePaste("a\n".repeat(19))).toBe(true)
  expect(isLargePaste("x".repeat(4000))).toBe(true)
  expect(pasteLabel(2, "a\nb\nc")).toBe("[pasted #2 · 3 lines]")
  expect(pasteLabel(1, "x".repeat(5000))).toBe("[pasted #1 · 5,000 chars]")
})

test("labels expand back to their text; one edited by hand stays as typed", () => {
  const pastes = new Map([[1, "line 1\nline 2"]])
  expect(expandPastes("look at [pasted #1 · 2 lines] please", pastes)).toBe("look at line 1\nline 2 please")
  expect(expandPastes("[pasted #9 · 2 lines]", pastes)).toBe("[pasted #9 · 2 lines]")
  expect(expandPastes("[pasted #1 · 2 lin", pastes)).toBe("[pasted #1 · 2 lin")
})

test("a long prompt folds to its first rows; a short one is left whole", () => {
  expect(foldRows("one\ntwo", 40, 6)).toEqual({ shown: "one\ntwo", hidden: 0 })
  // Eight rows: folding away two would save nothing worth a click.
  expect(foldRows(Array(8).fill("r").join("\n"), 40, 6).hidden).toBe(0)
  const long = foldRows(Array(30).fill("row").join("\n"), 40, 6)
  expect(long.shown.split("\n")).toHaveLength(6)
  expect(long.hidden).toBe(24)
  // One long line wraps: rows are counted by width.
  const wrapped = foldRows("x".repeat(400), 40, 6)
  expect(wrapped.shown).toHaveLength(240)
  expect(wrapped.hidden).toBe(4)
})
