import { expect, test } from "bun:test"
import { decodeEditPreview, lineDiff } from "./diff"

test("an edit preview decodes from both of the Host's forms", () => {
  expect(decodeEditPreview('@@json ["a\\nb","a\\nc"]')).toEqual({ before: "a\nb", after: "a\nc" })
  expect(decodeEditPreview("@@ old\\nline ==> new")).toEqual({ before: "old\nline", after: "new" })
  expect(decodeEditPreview('@@json ["cut off')).toBeUndefined()
  expect(decodeEditPreview("npm test")).toBeUndefined()
  expect(decodeEditPreview(undefined)).toBeUndefined()
})

test("a line diff keeps common lines once and puts removals before additions", () => {
  expect(lineDiff("a\nb\nc", "a\nx\nc")).toEqual([
    { sign: " ", text: "a" },
    { sign: "-", text: "b" },
    { sign: "+", text: "x" },
    { sign: " ", text: "c" },
  ])
  expect(lineDiff("", "new file")).toEqual([{ sign: "+", text: "new file" }])
  expect(lineDiff("gone", "")).toEqual([{ sign: "-", text: "gone" }])
})
