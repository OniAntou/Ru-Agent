import { expect, test } from "bun:test"
import { dayGroup } from "./panels"

test("sessions group by local calendar day", () => {
  const now = new Date(2026, 11, 13, 9, 0)
  const at = (d: number, h = 12) => new Date(2026, 11, d, h).toISOString()
  expect(dayGroup(at(13, 1), now)).toBe("Today")
  expect(dayGroup(at(12, 23), now)).toBe("Yesterday")
  expect(dayGroup(at(8), now)).toBe("Previous 7 days")
  expect(dayGroup(at(1), now)).toBe("Previous 30 days")
  expect(dayGroup(new Date(2026, 9, 1).toISOString(), now)).toBe("Older")
  expect(dayGroup(undefined, now)).toBe("Older")
})
