import { expect, test } from "bun:test"
import { parseTokens } from "./settings"

test("a typed trigger reads as whole tokens, with k and m shorthands", () => {
  expect(parseTokens("250000")).toBe(250_000)
  expect(parseTokens("250k")).toBe(250_000)
  expect(parseTokens(" 1.5M ")).toBe(1_500_000)
  expect(parseTokens("400,000")).toBe(400_000)
  expect(parseTokens("lots")).toBeNull()
  expect(parseTokens("-5")).toBeNull()
  expect(parseTokens("")).toBeNull()
})
