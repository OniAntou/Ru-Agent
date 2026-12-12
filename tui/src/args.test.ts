import { expect, test } from "bun:test"
import { parseArgs } from "./args"
import { ChatController } from "./chat"
import { fakeRpc } from "./testing/fake-rpc"

const cwd = process.cwd()

test("no arguments start in the current folder in standard mode", () => {
  const r = parseArgs([], cwd)
  expect(r.ok && r.options).toEqual({ workspace: cwd, preset: "standard", resume: undefined })
})

test("flags select the folder, plan mode and what to resume", () => {
  const r = parseArgs(["src", "--plan", "-c"], cwd)
  expect(r.ok && r.options.workspace.endsWith("src")).toBe(true)
  expect(r.ok && r.options.preset).toBe("plan")
  expect(r.ok && r.options.resume).toEqual({ latest: true })
  const s = parseArgs(["--session", "sess_1"], cwd)
  expect(s.ok && s.options.resume).toEqual({ sessionId: "sess_1" })
})

test("help exits cleanly and mistakes exit with usage", () => {
  const help = parseArgs(["--help"], cwd)
  expect(!help.ok && help.exitCode).toBe(0)
  for (const bad of [["--nope"], ["--session"], ["a", "b"], ["no-such-folder-xyz"]]) {
    const r = parseArgs(bad, cwd)
    expect(!r.ok && r.exitCode).toBe(2)
    expect(!r.ok && r.message).toContain("Usage:")
  }
})

test("--continue resumes the newest session of this folder only", async () => {
  const rpc = fakeRpc()
  const base = rpc.request.bind(rpc)
  ;(rpc as any).request = async (method: string, params: any = {}) =>
    method === "session.list"
      ? (rpc.calls.push({ method, params }),
        {
          sessions: [
            { id: "other", workspace_path: "D:/elsewhere", updated_at: "2026-12-13T10:00:00Z", message_count: 3 },
            { id: "older", workspace_path: "d:\\proj\\", updated_at: "2026-12-01T10:00:00Z", message_count: 3 },
            { id: "newer", workspace_path: "D:/proj", updated_at: "2026-12-12T10:00:00Z", message_count: 3 },
          ],
        })
      : base(method, params)
  const chat = new ChatController("D:\\proj", rpc as any)
  await chat.connect()
  await chat.resumeAtStart({ latest: true })
  expect(chat.state.sessionId).toBe("newer")
  expect(chat.state.sessionTitle).toBe("Fix the parser")
})

test("the header model and effort come from the saved settings at connect", async () => {
  const chat = new ChatController("D:/work", fakeRpc() as any)
  await chat.connect()
  await Bun.sleep(10)
  expect(chat.state.model).toBe("gpt-b")
  expect(chat.state.effort).toBe("default")
})

test("an older bridge without the settings methods disables the panels", async () => {
  const rpc = fakeRpc()
  rpc.initialize = async () => ({ protocolVersion: 1, methods: ["host.status", "run.start"] }) as any
  const chat = new ChatController("D:/work", rpc as any)
  await chat.connect()
  expect(chat.supports("model.list")).toBe(false)
})
