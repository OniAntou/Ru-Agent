// A bridge stand-in for tests and the preview: records requests and lets the
// caller push notifications in the shapes `agent rpc` sends.
export function fakeRpc() {
  const calls: { method: string; params: any }[] = []
  const outputs: Record<string, string> = {}
  let notify: (m: string, p: any) => void = () => {}
  const rpc = {
    calls,
    outputs,
    emit: (m: string, p: any) => notify(m, p),
    onNotification(h: typeof notify) {
      notify = h
      return () => {}
    },
    initialize: async () => ({ protocolVersion: 1 }),
    close: async () => {},
    async request(method: string, params: any = {}) {
      calls.push({ method, params })
      switch (method) {
        case "host.status":
          return { ready: true, base_url: "http://127.0.0.1:1/" }
        case "run.start":
          return { run_id: "run_" + "a".repeat(32), session_id: "s1", status: "running" }
        case "run.attach":
          return { subscription_id: "sub_1" }
        case "run.output":
          return { encoding: "base64", data: Buffer.from(outputs[params.payloadId] ?? "").toString("base64") }
        case "run.status":
          return { status: "running", provider_model: "test-model" }
        default:
          return {}
      }
    },
  }
  return rpc
}

export type FakeRpc = ReturnType<typeof fakeRpc>

/** Helpers that speak the bridge's notification shapes for subscription sub_1. */
export function frames(rpc: FakeRpc) {
  const transient = (kind: string, data: object) =>
    rpc.emit("run.transient", { subscription_id: "sub_1", data: JSON.stringify({ kind, data: JSON.stringify(data) }) })
  let seq = 10
  return {
    delta: (text: string, step = "step_" + "b".repeat(32)) => transient("assistant.delta", { text, model_step_id: step }),
    activity: (a: object) => transient("agent.activity", a),
    output: (text: string) => transient("tool.output.delta", { text, model_step_id: null, execution_id: "exec_" + "f".repeat(32) }),
    usage: (used: number, max: number) => transient("agent.usage_estimate", { estimated_input_tokens: used, max_prompt_tokens: max }),
    event: (e: object) => rpc.emit("run.event", { subscription_id: "sub_1", sequence: seq++, ...e }),
  }
}
