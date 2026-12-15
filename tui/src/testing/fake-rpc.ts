// A bridge stand-in for tests and the preview: records requests and lets the
// caller push notifications in the shapes `agent rpc` sends.
export function fakeRpc() {
  // What settings.get answers; the setters change it, as the Host would.
  const settings = {
    fallback: [{ backend: "openai", model: "gpt-c", reasoning_effort: "high" }] as { backend: string; model: string; reasoning_effort?: string }[],
    compaction: { run: null as number | null, subagent: 200_000 as number | null },
    search: null as string | null,
    searchKeys: ["brave"],
    advisor: null as { backend: string; model: string } | null,
  }
  const calls: { method: string; params: any }[] = []
  const outputs: Record<string, string> = {}
  const usages: Record<string, object> = {}
  let notify: (m: string, p: any) => void = () => {}
  // Settings the fake Host keeps, so a read after a save sees the save.
  let model = "gpt-b"
  const rpc = {
    /** What subagent.list answers for any root, and subagent.get's result text by agent id. */
    subagents: [] as any[],
    subagentResults: {} as Record<string, string>,
    /** Replayed turns that replace the default one. */
    turns: undefined as any[] | undefined,
    /** What image.paste finds on the clipboard; null when it holds no image. */
    clipboardImage: null as string | null,
    /** Answer session.get without turns, as a bridge before them did. */
    withoutTurns: false,
    calls,
    outputs,
    usages,
    emit: (m: string, p: any) => notify(m, p),
    onNotification(h: typeof notify) {
      notify = h
      return () => {}
    },
    initialize: async () => ({
      protocolVersion: 1,
      methods: ["host.status", "session.list", "session.get", "session.delete", "model.list", "model.select", "reasoning.get", "reasoning.set", "provider.list", "provider.select", "provider.remove", "provider.signIn.start", "provider.signIn.status", "provider.signIn.cancel", "run.start", "run.output", "run.usage", "settings.get", "settings.fallback.set", "settings.compaction.set", "settings.webSearch.set", "advisor.set", "image.paste", "image.check", "subagent.list", "subagent.get"],
    }),
    close: async () => {},
    async request(method: string, params: any = {}) {
      calls.push({ method, params })
      switch (method) {
        case "host.status":
          return { ready: true, base_url: "http://127.0.0.1:1/" }
        case "run.start":
          return { run_id: "run_" + "a".repeat(32), session_id: "s1", status: "running" }
        case "subagent.list":
          return { root_run_id: params.runId, root_status: "running", snapshot_id: "s", agents: rpc.subagents, preparations: [], unavailable_attempts: 0 }
        case "subagent.get":
          return { root_run_id: params.runId, agent: {}, result: { result_version: 1, text: rpc.subagentResults[params.agentId] ?? "", offset: 0, total_bytes: 1, next_offset: null } }
        case "image.paste":
          if (!rpc.clipboardImage) throw new Error("clipboard_has_no_image: copy a screenshot or an image file first.")
          return { path: rpc.clipboardImage, name: rpc.clipboardImage.split(/[\\/]/).pop() }
        case "image.check": {
          const name = String(params.path).split(/[\\/]/).pop()!
          if (name.startsWith("missing")) throw new Error("image_not_found: no such file.")
          return { path: "C:/work/" + name, name }
        }
        case "run.attach":
          return { subscription_id: "sub_1" }
        case "run.usage":
          if (!(params.payloadId in usages)) throw new Error("payload_not_found")
          return usages[params.payloadId]
        case "run.output":
          if (!(params.payloadId in outputs)) throw new Error("payload_not_found")
          return { encoding: "base64", data: Buffer.from(outputs[params.payloadId] ?? "").toString("base64") }
        case "run.status":
          return { status: "running", provider_model: "test-model" }
        case "model.list":
          return {
            backend: "OpenAI",
            model: "gpt-b",
            groups: [
              { backend: "OpenAI", wire_choice: "openai", display: "OpenAI", current: true, error: null,
                models: [{ id: "gpt-b", supported: true }, { id: "gpt-old", supported: false }, { id: "gpt-c", supported: true }] },
              { backend: "Anthropic", wire_choice: "anthropic", display: "Anthropic", current: false, error: "HTTP 401", models: [] },
              { backend: "models.dev:mistral", wire_choice: "models.dev:mistral", display: "Mistral", current: false, error: null,
                models: [{ id: "mistral-large", supported: true }] },
            ],
          }
        case "settings.get":
          return {
            fallback: settings.fallback,
            compaction: { ...settings.compaction },
            web_search: { provider: settings.search, keys: [...settings.searchKeys], providers: ["brave", "tavily", "exa"] },
            ...(params.sessionId ? { advisor: settings.advisor } : {}),
          }
        case "settings.fallback.set":
          settings.fallback = params.chain
          return { fallback: params.chain }
        case "settings.compaction.set":
          settings.compaction[params.agent as "run" | "subagent"] = params.tokens
          return { agent: params.agent, tokens: params.tokens }
        case "settings.webSearch.set":
          if (params.provider && !params.key && !settings.searchKeys.includes(params.provider))
            throw Object.assign(new Error("web_search_key_required: enter this provider's API key."), { code: -32000 })
          settings.search = params.provider
          if (params.key) settings.searchKeys.push(params.provider)
          return { provider: params.provider }
        case "advisor.set":
          settings.advisor = params.backend ? { backend: params.backend, model: params.model } : null
          return { advisor: settings.advisor }
        case "reasoning.get":
          return { identity: "id-1", model, effort: "default", state: "supported", options: ["low", "high"] }
        case "model.select":
          model = params.model
          return { wire_choice: params.wireChoice, model }
        case "provider.list":
          return {
            current: "models.dev:deepseek",
            catalog_unavailable: false,
            items: [
              { choice: "models.dev:deepseek", label: "DeepSeek", section: "signed_in", current: true, has_key: true, sign_in_only: false, key_optional: false, can_sign_in: false },
              { choice: "chatgpt", label: "ChatGPT plan", section: "oauth", current: false, has_key: false, sign_in_only: true, key_optional: false, can_sign_in: true },
              { choice: "models.dev:mistral", label: "Mistral", section: "providers", current: false, has_key: false, sign_in_only: false, key_optional: false, can_sign_in: false },
            ],
          }
        case "provider.select":
          return { choice: params.choice, display_name: params.choice === "chatgpt" ? "ChatGPT plan" : "Mistral", key_unchecked: false }
        case "provider.remove":
          return { choice: params.choice, display_name: "DeepSeek", has_key: false, can_sign_in: false, section: "providers" }
        case "provider.signIn.start":
          return { choice: params.choice, url: "https://auth.openai.com/authorize?x=1" }
        case "provider.signIn.status":
          return calls.filter((c) => c.method === "provider.signIn.status").length > 1 ? { state: "signed_in" } : { state: "pending" }
        case "provider.signIn.cancel":
          return { state: "canceled" }
        case "session.delete":
          return { status: "ok" }
        case "session.list":
          return {
            status: "ok",
            sessions: [
              { id: "sess_old", title: "Fix the parser", message_count: 4, workspace_label: "proj", workspace_path: "D:/proj" },
            ],
          }
        case "session.get":
          return {
            session_id: params.sessionId,
            title: "Fix the parser",
            messages: [{ role: "user", text: "why does it fail" }, { role: "assistant", text: "A missing comma." }],
            hidden: 1,
            shortened: 0,
            context: { used: 16_669, max: 1_048_576 },
            speed: 128.9,
            turns: rpc.withoutTurns
              ? undefined
              : rpc.turns ?? [
                  {
                    run_id: "run_old",
                    items: [
                      { type: "user", text: "why does it fail" },
                      { type: "activity", activity: { activity_id: "act_t", kind: "thinking", state: "completed", duration_ms: 1200 } },
                      { type: "activity", activity: { activity_id: "act_v", kind: "explore", state: "completed", tool_display: "View", file_name: "src/parse.ts", duration_ms: 40 } },
                      { type: "text", text: "A missing comma." },
                      { type: "end", status: "completed", error_code: null, started_at: "2026-12-12T10:00:00Z", ended_at: "2026-12-12T10:00:12Z" },
                    ],
                  },
                ],
          }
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
    preview: (activity_id: string, text: string, reset = false) =>
      transient("agent.reasoning_preview", { activity_id, text, reset, model_step_id: "step_" + "b".repeat(32) }),
    subagentChanged: () => transient("subagent.changed", { root_run_id: "run_" + "a".repeat(32), agents: [] }),
    usage: (used: number, max: number) => transient("agent.usage_estimate", { estimated_input_tokens: used, max_prompt_tokens: max }),
    event: (e: object) => rpc.emit("run.event", { subscription_id: "sub_1", sequence: seq++, ...e }),
  }
}
