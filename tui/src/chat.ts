// Chat controller: turns RPC calls and notifications into a small view model.
// It keeps no execution semantics of its own; every action is a bridge method.
import { RpcClient, RpcError } from "./rpc"
import { S } from "./strings"
import { humanize } from "./theme"

export type Role = "user" | "assistant" | "activity" | "thinking" | "summary" | "note" | "error"
/** One agent.activity row: a tool call, as the Host describes it safely. */
export interface Activity {
  activityId: string
  kind: string
  state: "started" | "completed" | "failed" | "waiting"
  label: string
  target?: string
  durationMs?: number
  count?: number
  added?: number
  removed?: number
  exitCode?: number
  safeCode?: string
  /** Tail of a terminal tool's live output. */
  output?: string
  /** The Host's detail: a whole command or query, or an edit's encoded before and after. */
  detail?: string
  /** A drawn row standing for this many looking steps in a row (see groupLooks). */
  steps?: number
  /** The agent's plan after a todo_write; model-authored text. */
  todos?: { content: string; status: string }[]
  startedAt: number
}
export interface Entry {
  id: number
  role: Role
  text: string
  streaming?: boolean
  act?: Activity
  /** thinking/summary: when it began and how long it took. */
  startedAt?: number
  durationMs?: number
  status?: string
  /** thinking: the line the Host publishes while the model thinks (agent.reasoning_preview). */
  preview?: string
  /**
   * thinking: the stored reasoning when the row's text is a cut excerpt of it, and how
   * reading it went. The text itself is in `text`.
   */
  reasoning?: { runId: string; payloadId: string; load?: "loading" | "failed" | "full" }
  /** A spawn row: the root run that spawned it, and the child it became once the list names it. */
  spawnRun?: string
  agentId?: string
}

/** The tool display of an agent_spawn row; its row stands for the child it spawned. */
export const SPAWN_LABEL = "Spawn subagent"

export type SubPhase = "running" | "waiting" | "done" | "failed" | "stopped"
/** One delegated child as subagent.list reports it. Read-only: the main agent alone controls it. */
export interface Subagent {
  agentId: string
  rootRunId: string
  role: string
  task: string
  phase: SubPhase
  detached: boolean
  /** The latest attempt's pinned model, its total tokens, and when it was admitted and ended (ms). */
  model?: string
  tokens?: number
  startedAt?: number
  endedAt?: number
  /** When its first attempt was made: the order children were spawned in. */
  createdAt?: number
  resultVersion?: number
  /** The result text, read on demand. */
  result?: { load: "loading" | "failed" | "full"; text?: string }
}
export type Phase = "connecting" | "idle" | "running" | "approval" | "trust" | "closed"
export interface Approval {
  approvalId?: string
  summary: string
}
export interface ChatState {
  phase: Phase
  /** Where runs start; resuming a session adopts the folder it last used. */
  workspace: string
  entries: Entry[]
  preset: "plan" | "standard"
  sessionId?: string
  runId?: string
  /** Title of a resumed session, shown in the header. */
  sessionTitle?: string
  model?: string
  /** Reasoning effort saved for the selected model. */
  effort?: string
  tokens: { input: number; output: number }
  /** Output tokens per second of the last timed model request. */
  speed?: number
  /**
   * Dollars this session's requests cost since it was opened here, priced by the bridge at
   * the catalog's rates. Undefined until one is priced, and for good once one cannot be:
   * a total that leaves a request out is not the session's cost.
   */
  cost?: number
  costUnknown?: boolean
  approval?: Approval
  hostUrl?: string
  /** Estimated prompt size against the model's window, from agent.usage_estimate. */
  context?: { used: number; max: number }
  runStartedAt?: number
  /** Every child seen in this session, by agent id. */
  subagents?: Record<string, Subagent>
  /** The root run whose children the status strip follows. */
  subagentRoot?: string
}

const KIND_LABEL: Record<string, string> = {
  explore: "Explore",
  search: "Search",
  analyze: "Analyze",
  edit: "Edit",
  terminal: "Terminal",
  web: "Web",
  mcp: "MCP",
  computer: "Computer",
  skill: "Skill",
  program: "Program",
  advisor: "Advisor",
  todo: "Plan",
  compaction: "Compact",
  retry: "Retry",
  status: "Status",
}
const OUTPUT_TAIL = 4096

const TERMINAL = new Set(["completed", "failed", "cancelled", "interrupted"])

/** provider.list: each provider with how it signs in and whether it is set up. */
export interface ProviderItem {
  choice: string
  label: string
  section: "signed_in" | "oauth" | "providers"
  current: boolean
  has_key: boolean
  sign_in_only: boolean
  key_optional: boolean
  can_sign_in: boolean
}
export interface ProviderList {
  current: string
  items: ProviderItem[]
  catalog_unavailable: boolean
}

/** model.list: providers in /model order; a failed catalog keeps its group. */
export interface ModelGroup {
  backend: string
  wire_choice: string
  display: string
  current: boolean
  error: string | null
  models: { id: string; supported: boolean }[]
}
export interface ModelCatalog {
  backend: string | null
  model: string | null
  groups: ModelGroup[]
}
/** One model of the fallback chain; its effort is kept as read so a save never drops it. */
export interface FallbackEntry {
  backend: string
  model: string
  reasoning_effort?: string
}
/** settings.get: what the settings panel shows. `advisor` is there only for an open session. */
export interface PanelSettings {
  fallback: FallbackEntry[]
  compaction: { run: number | null; subagent: number | null }
  web_search: { provider: string | null; keys: string[]; providers: string[] }
  advisor?: { backend: string; model: string } | null
}
/** reasoning.get: identity is echoed back so the Host can reject a stale pick. */
export interface ReasoningSnapshot {
  identity: string
  model: string | null
  effort: string
  state: string
  options: string[]
}
export interface SessionSummary {
  id: string
  title?: string
  updated_at?: string
  message_count?: number
  workspace_label?: string
  workspace_path?: string
  is_agent_running?: boolean
}

export class ChatController {
  private rpc: RpcClient
  private listeners = new Set<(s: ChatState) => void>()
  private nextEntry = 1
  private subscriptionId?: string
  private lastSequence = 0
  private streamByStep = new Map<string, number>() // model_step_id -> entry id
  /** Preview lines that arrived before their thinking row, by activity id. */
  private pendingPreviews = new Map<string, string>()
  /** When the current model step started, and when its first text or thinking arrived. */
  private stepClock?: { startedAt: number; firstAt?: number }
  /** The session's token totals when the current run started; a run's events count from zero. */
  private runBase = { input: 0, output: 0 }
  /** The current run's output tokens as of its last usage event. */
  private runOutput = 0
  /** Milliseconds; tests replace it. */
  now = () => performance.now()
  private pendingTrustPrompt?: { prompt: string; images: string[] }
  /** Methods the bridge advertised; an older Ru lacks the settings ones. */
  private methods = new Set<string>()
  private queued?: { prompt: string; images: string[] }
  private subagentTimer?: ReturnType<typeof setTimeout>
  private subagentPoll?: ReturnType<typeof setInterval>
  /** Bumped when the transcript is replaced, so a list answer for the old one is dropped. */
  private sessionGen = 0
  private listFailures = 0
  state: ChatState

  constructor(workspace: string, rpc = new RpcClient(), preset: "plan" | "standard" = "standard") {
    this.state = { phase: "connecting", workspace, entries: [], preset, tokens: { input: 0, output: 0 } }
    this.rpc = rpc
    rpc.onNotification((m, p) => this.onNotification(m, p))
  }

  get workspace() {
    return this.state.workspace
  }

  subscribe(fn: (s: ChatState) => void) {
    this.listeners.add(fn)
    return () => this.listeners.delete(fn)
  }

  async connect() {
    try {
      const hello = await this.rpc.initialize()
      this.methods = new Set(Array.isArray(hello?.methods) ? hello.methods : [])
      const status = await this.rpc.request("host.status")
      this.set({ phase: "idle", hostUrl: status.base_url })
      void this.refreshSettings()
      const queued = this.queued
      this.queued = undefined
      if (queued) void this.start(queued.prompt, false, queued.images)
    } catch (e) {
      this.push("error", S.errors.hostUnreachable(msg(e)))
      this.set({ phase: "closed" })
    }
  }

  cyclePreset() {
    if (this.state.phase === "running") return
    // full_access needs its own confirmation flow; this skeleton offers only
    // the presets that the bridge accepts without one.
    this.set({ preset: this.state.preset === "standard" ? "plan" : "standard" })
  }

  /** Back to the start screen; the next prompt starts a new session. False while a turn or question is open. */
  newSession() {
    if (this.state.phase !== "idle") return false
    this.streamByStep.clear()
    this.activityEntries.clear()
    this.pendingPreviews.clear()
    this.stepEntries.clear()
    this.stopSubagents()
    this.set({ sessionId: undefined, sessionTitle: undefined, runId: undefined, entries: [], tokens: { input: 0, output: 0 }, speed: undefined, cost: undefined, costUnknown: undefined, context: undefined, subagents: undefined, subagentRoot: undefined })
    return true
  }

  supports(method: string) {
    return this.methods.has(method)
  }

  /** The saved model and effort for the header; a running turn keeps its pinned label. */
  async refreshSettings() {
    if (!this.supports("reasoning.get")) return
    const snap = await this.rpc.request("reasoning.get").catch(() => undefined)
    if (!snap) return
    const patch: Partial<ChatState> = { effort: snap.effort }
    if (this.state.phase === "idle" && snap.model) patch.model = snap.model
    this.set(patch)
  }

  /** Resumes what the startup flags asked for, once connected. */
  async resumeAtStart(resume: { latest: true } | { sessionId: string }) {
    if (this.state.phase !== "idle") return
    if ("sessionId" in resume) return this.resumeSession({ id: resume.sessionId })
    const sessions = await this.call(() => this.listSessions())
    const here = sameFolder(this.state.workspace)
    const latest = sessions
      ?.filter((s) => s.workspace_path && sameFolder(s.workspace_path) === here && (s.message_count ?? 1) > 0)
      .sort((a, b) => Date.parse(b.updated_at ?? "") - Date.parse(a.updated_at ?? ""))[0]
    if (!latest) return this.note(S.notes.nothingToContinue)
    await this.resumeSession(latest)
  }

  /** A local notice in the transcript. */
  /** A clipboard image saved by the bridge, or a file it checked; a refusal is shown and gives nothing. */
  async image(path?: string): Promise<{ path: string; name: string } | undefined> {
    try {
      const found = path === undefined
        ? await this.rpc.request("image.paste")
        : await this.rpc.request("image.check", { path, workspace: this.state.workspace })
      return { path: String(found.path), name: String(found.name) }
    } catch (e) {
      if (path === undefined) this.push("error", msg(e))
      return undefined
    }
  }

  note(text: string) {
    this.push("note", text)
  }

  // --- settings panels: each is one bridge method; changes apply to the next run.

  listModels(): Promise<ModelCatalog> {
    return this.rpc.request("model.list")
  }

  async selectModel(group: ModelGroup, model: string) {
    const ok = await this.call(() => this.rpc.request("model.select", { wireChoice: group.wire_choice, model }))
    if (ok === undefined) return
    const running = this.state.phase !== "idle"
    // A running turn stays pinned to its model, so its label stays too.
    if (!running) this.set({ model })
    this.push("note", S.notes.modelSet(model, group.display, running))
    void this.refreshSettings()
  }

  listProviders(): Promise<ProviderList> {
    return this.rpc.request("provider.list")
  }

  /**
   * Stores a key when given (the Host checks it first) and selects the provider. The key
   * goes only into this request: it is never kept, logged or shown, and the bridge answers
   * a failure with fixed text that does not quote it.
   */
  async selectProvider(choice: string, key?: string): Promise<boolean> {
    const result = await this.call(() => this.rpc.request("provider.select", key ? { choice, key } : { choice }))
    if (!result) return false
    this.push("note", S.notes.providerSet(result.display_name ?? choice, !!result.key_unchecked, this.state.phase !== "idle"))
    void this.refreshSettings()
    return true
  }

  /** Removes a saved key; resolves to the row's flags without it. */
  async removeProvider(choice: string): Promise<Pick<ProviderItem, "has_key" | "can_sign_in" | "section">> {
    const result = await this.rpc.request("provider.remove", { choice })
    this.push("note", S.notes.providerRemoved(result?.display_name ?? choice))
    return { has_key: false, can_sign_in: !!result?.can_sign_in, section: result?.section ?? "providers" }
  }

  signInStart(choice: string): Promise<{ url: string }> {
    return this.rpc.request("provider.signIn.start", { choice })
  }

  signInStatus(): Promise<{ state: string; message?: string }> {
    return this.rpc.request("provider.signIn.status")
  }

  signInCancel() {
    return this.rpc.request("provider.signIn.cancel").catch(() => undefined)
  }

  getReasoning(): Promise<ReasoningSnapshot> {
    return this.rpc.request("reasoning.get")
  }

  async setReasoning(snapshot: ReasoningSnapshot, effort: string) {
    const ok = await this.call(() =>
      this.rpc.request("reasoning.set", { effort, model: snapshot.model, identity: snapshot.identity }),
    )
    if (ok === undefined) return
    this.push("note", S.notes.reasoningSet(effort, this.state.phase !== "idle"))
    this.set({ effort })
  }

  async getSettings(): Promise<PanelSettings> {
    const res = await this.rpc.request("settings.get", this.state.sessionId ? { sessionId: this.state.sessionId } : {})
    return {
      fallback: Array.isArray(res?.fallback) ? res.fallback : [],
      compaction: { run: res?.compaction?.run ?? null, subagent: res?.compaction?.subagent ?? null },
      web_search: {
        provider: res?.web_search?.provider ?? null,
        keys: Array.isArray(res?.web_search?.keys) ? res.web_search.keys : [],
        providers: Array.isArray(res?.web_search?.providers) ? res.web_search.providers : [],
      },
      ...(res && "advisor" in res ? { advisor: res.advisor ?? null } : {}),
    }
  }

  /** Each settings save says what it changed, or why the Host refused it; true when saved. */
  async setFallback(chain: FallbackEntry[]) {
    const ok = await this.call(() => this.rpc.request("settings.fallback.set", { chain }))
    if (ok !== undefined) this.push("note", S.notes.fallbackSet(chain.map((e) => e.model)))
    return ok !== undefined
  }

  async setCompaction(agent: "run" | "subagent", tokens: number | null) {
    const ok = await this.call(() => this.rpc.request("settings.compaction.set", { agent, tokens }))
    if (ok !== undefined) this.push("note", S.notes.compactionSet(agent, tokens))
    return ok !== undefined
  }

  /** A key goes to the bridge in this call only; it is never kept here. */
  async setWebSearch(provider: string | null, key?: string) {
    const ok = await this.call(() => this.rpc.request("settings.webSearch.set", key ? { provider, key } : { provider }))
    if (ok !== undefined) this.push("note", S.notes.webSearchSet(provider))
    return ok !== undefined
  }

  async setAdvisor(advisor: { backend: string; model: string } | null) {
    const sessionId = this.state.sessionId
    if (!sessionId) return false
    const ok = await this.call(() =>
      this.rpc.request("advisor.set", { sessionId, backend: advisor?.backend ?? null, model: advisor?.model ?? null }),
    )
    if (ok !== undefined) this.push("note", S.notes.advisorSet(advisor?.model ?? null))
    return ok !== undefined
  }

  async listSessions(): Promise<SessionSummary[]> {
    const res = await this.rpc.request("session.list")
    return Array.isArray(res?.sessions) ? res.sessions : []
  }

  /** Deletes a session on the Host; the Host decides what else goes with it. */
  async deleteSession(sessionId: string) {
    if (!this.supports("session.delete")) throw new Error(S.notes.unsupported("session.delete"))
    await this.rpc.request("session.delete", { sessionId })
  }

  async resumeSession(session: SessionSummary) {
    if (this.state.phase !== "idle") return
    const history = await this.call(() => this.rpc.request("session.get", { sessionId: session.id }))
    if (!history) return
    this.streamByStep.clear()
    this.activityEntries.clear()
    this.pendingPreviews.clear()
    this.stepEntries.clear()
    this.stopSubagents()
    // Turns carry the tool rows; a bridge or record without them leaves the plain messages.
    const rows: Omit<Entry, "id">[] = Array.isArray(history.turns)
      ? replayRows(history.turns)
      : (history.messages ?? []).map((m: { role: string; text: string }) => ({ role: m.role === "user" ? "user" : "assistant", text: m.text }))
    const entries: Entry[] = rows.map((r) => ({ ...r, id: this.nextEntry++ }))
    this.set({
      sessionId: session.id,
      sessionTitle: history.title || session.title || undefined,
      runId: undefined,
      workspace: session.workspace_path || this.state.workspace,
      entries,
      subagents: undefined,
      subagentRoot: undefined,
      tokens: { input: 0, output: 0 },
      // The speed the session last ran at; the next timed request replaces it.
      speed: typeof history.speed === "number" && history.speed > 0 ? Math.round(history.speed) : undefined,
      cost: undefined,
      costUnknown: undefined,
      // How full the context was after the session's last step; the next run updates it.
      context:
        typeof history.context?.used === "number" && typeof history.context?.max === "number"
          ? { used: history.context.used, max: history.context.max }
          : undefined,
    })
    this.push("note", S.notes.resumed(history.title || session.title || session.id, history.hidden ?? 0))
    if (session.is_agent_running) this.push("note", S.notes.runningElsewhere)
    // The children each replayed run spawned, for its spawn rows; the newest runs first.
    if (this.supports("subagent.list")) {
      const roots = [...new Set(entries.flatMap((e) => (e.spawnRun ? [e.spawnRun] : [])))].slice(-8)
      for (const root of roots) await this.refreshSubagents(root, false)
    }
  }

  /** Whether a prompt typed now would be taken: sent, steered or queued. */
  canSubmit() {
    const { phase, runId } = this.state
    return phase === "idle" || phase === "connecting" || (phase === "running" && !!runId)
  }

  /** Sends a prompt, with the image files its labels stand for (whatever the model can view). */
  async submit(text: string, images: string[] = []) {
    const prompt = text.trim()
    if (!prompt || !this.canSubmit()) return
    if (this.state.phase === "running") {
      this.push("user", prompt)
      await this.call(() =>
        this.rpc.request("run.steer", { runId: this.state.runId, text: prompt, images: images.length ? images : undefined }),
      )
      return
    }
    this.push("user", prompt)
    // A new session is named after its first prompt, as the Host names it.
    if (!this.state.sessionTitle) this.set({ sessionTitle: titleFrom(prompt) })
    // Typed before the bridge answered: it starts once connected.
    if (this.state.phase === "connecting") {
      this.queued = { prompt, images }
      return
    }
    await this.start(prompt, false, images)
  }

  private async start(prompt: string, trustWorkspace: boolean, images: string[]) {
    this.set({ phase: "running", runStartedAt: Date.now() })
    let started: any
    try {
      started = await this.rpc.request("run.start", {
        workspace: this.state.workspace,
        prompt,
        preset: this.state.preset,
        sessionId: this.state.sessionId ?? null,
        trustWorkspace,
        images: images.length ? images : undefined,
      })
    } catch (e) {
      if (e instanceof RpcError && e.ruCode === "workspace_trust_required" && !trustWorkspace) {
        // First-seen workspace: ask once, then resend the same prompt with the
        // explicit trust flag the bridge requires.
        this.pendingTrustPrompt = { prompt, images }
        return this.set({ phase: "trust" })
      }
      this.push("error", msg(e))
      return this.set({ phase: "idle" })
    }
    this.set({ runId: started.run_id, sessionId: started.session_id })
    this.lastSequence = 0
    this.runBase = { ...this.state.tokens }
    this.runOutput = 0
    await this.attach(started.run_id)
    await this.refreshRun()
  }

  async cancel() {
    if (this.state.phase !== "running" && this.state.phase !== "approval") return
    if (this.state.runId) await this.call(() => this.rpc.request("run.cancel", { runId: this.state.runId }))
  }

  async decideApproval(decision: "allow_once" | "allow_session_directory" | "deny") {
    const approval = this.state.approval
    if (!approval || !this.state.runId) return
    if (!approval.approvalId) {
      this.push("error", S.errors.noApprovalId)
      return
    }
    const ok = await this.call(() =>
      this.rpc.request("run.approve", { runId: this.state.runId, approvalId: approval.approvalId, decision }),
    )
    if (ok) this.set({ approval: undefined, phase: "running" })
  }

  async decideTrust(approve: boolean) {
    const pending = this.pendingTrustPrompt
    this.pendingTrustPrompt = undefined
    if (pending !== undefined) {
      if (approve) return this.start(pending.prompt, true, pending.images)
      this.push("note", S.notes.trustDeclined)
      return this.set({ phase: "idle" })
    }
    if (!this.state.runId) return
    const ok = await this.call(() => this.rpc.request("run.trust", { runId: this.state.runId, approve }))
    if (ok) this.set({ phase: approve ? "running" : "idle" })
  }

  async dispose() {
    this.stopSubagents()
    await this.rpc.close()
  }

  /** Stops following children, and drops any list answer still on its way. */
  private stopSubagents() {
    this.sessionGen++
    clearTimeout(this.subagentTimer)
    clearInterval(this.subagentPoll)
    this.subagentPoll = undefined
  }

  // --- internals -----------------------------------------------------------

  private async attach(runId: string) {
    const res = await this.call(() =>
      this.rpc.request("run.attach", { runId, afterSequence: this.lastSequence, includeTransient: true }),
    )
    if (res) this.subscriptionId = res.subscription_id
  }

  private async refreshRun() {
    if (!this.state.runId) return
    const run = await this.call(() => this.rpc.request("run.status", { runId: this.state.runId }))
    if (!run) return
    const model = run.provider_model_label ?? run.provider_model
    if (model) this.set({ model })
    if (run.trust_request_id && !run.terminal_at) this.set({ phase: "trust" })
    if (TERMINAL.has(run.status)) this.finishRun(run.status, run.terminal_error_code)
  }

  private async refreshModel() {
    if (!this.state.runId) return
    const run = await this.rpc.request("run.status", { runId: this.state.runId }).catch(() => undefined)
    const model = run?.provider_model_label ?? run?.provider_model
    if (model) this.set({ model })
  }

  private onNotification(method: string, p: any) {
    switch (method) {
      case "run.transient":
        if (p.subscription_id === this.subscriptionId) this.onTransient(p)
        break
      case "run.event":
        if (p.subscription_id === this.subscriptionId) void this.onEvent(p)
        break
      case "run.detached":
        if (p.subscription_id === this.subscriptionId && this.state.runId && this.state.phase !== "idle") {
          // The subscription ended: catch up, and settle a run that ended meanwhile.
          void this.attach(this.state.runId).then(() => this.refreshRun())
        }
        break
      case "bridge.shutdown":
      case "bridge.closed":
        this.push("error", S.errors.bridgeClosed(p.message ?? p.reason ?? method))
        this.set({ phase: "closed" })
        break
    }
  }

  private onTransient(p: any) {
    let outer: any, inner: any
    try {
      outer = JSON.parse(p.data)
      if (typeof outer?.data !== "string") return
      inner = JSON.parse(outer.data)
    } catch {
      return
    }
    switch (outer.kind) {
      case "assistant.delta":
        return this.onDelta(inner)
      case "agent.activity":
        return this.onActivity(inner)
      case "tool.output.delta":
        return this.onToolOutput(inner)
      case "agent.reasoning_preview":
        return this.onReasoningPreview(inner)
      case "subagent.changed":
        // A hint only: the list is what counts, and it is read once the hints settle.
        return this.scheduleSubagents()
      case "agent.usage_estimate":
        if (typeof inner.estimated_input_tokens === "number" && typeof inner.max_prompt_tokens === "number") {
          this.set({ context: { used: inner.estimated_input_tokens, max: inner.max_prompt_tokens } })
        }
        return
    }
  }

  /** The running thinking row's line: absolute, so each frame replaces the last; a reset clears it. */
  private onReasoningPreview(inner: any) {
    if (typeof inner?.activity_id !== "string") return
    const text = inner.reset === true || typeof inner.text !== "string" ? "" : inner.text.replace(/\s+/g, " ").trim()
    const id = this.activityEntries.get(inner.activity_id)
    if (id === undefined) {
      this.pendingPreviews.set(inner.activity_id, text)
      return
    }
    this.updateEntry(id, (e) => (e.status === "started" ? { ...e, preview: text } : e))
  }

  /** Reads a thinking row's whole reasoning when its text is a cut excerpt. */
  async loadThinking(entryId: number) {
    const entry = this.state.entries.find((e) => e.id === entryId)
    const ref = entry?.reasoning
    if (!ref || ref.load === "loading" || ref.load === "full" || !this.supports("run.output")) return
    const mark = (load: "loading" | "failed" | "full", text?: string) =>
      this.updateEntry(entryId, (e) => ({ ...e, text: text ?? e.text, reasoning: e.reasoning && { ...e.reasoning, load } }))
    mark("loading")
    try {
      const res = await this.rpc.request("run.output", { runId: ref.runId, payloadId: ref.payloadId })
      const text = typeof res?.data === "string" ? Buffer.from(res.data, "base64").toString("utf8").trim() : ""
      if (text) mark("full", text)
      else mark("failed")
    } catch {
      mark("failed")
    }
  }

  /** Marks the step's first output, where its speed is measured from. */
  private firstOutput() {
    if (this.stepClock && this.stepClock.firstAt === undefined) this.stepClock.firstAt = this.now()
  }

  private onDelta(inner: any) {
    const step = inner.model_step_id as string
    if (typeof step !== "string" || typeof inner.text !== "string") return
    this.firstOutput()
    let id = this.streamByStep.get(step)
    if (id === undefined) {
      if (inner.reset) return
      id = this.push("assistant", "", true)
      this.streamByStep.set(step, id)
      this.stepEntries.set(step, id)
    }
    this.updateEntry(id, (e) => ({ ...e, text: inner.reset ? "" : e.text + inner.text }))
  }

  private activityEntries = new Map<string, number>() // activity_id -> entry id

  private onActivity(a: any) {
    if (typeof a.activity_id !== "string" || typeof a.kind !== "string") return
    if (a.kind === "thinking") this.firstOutput()
    // Narration repeats the streamed reply and steer repeats the user's own
    // message; both already have rows.
    if (a.kind === "narration" || a.kind === "steer") return
    const state = (["started", "completed", "failed", "waiting"].includes(a.state) ? a.state : "started") as Activity["state"]
    const existing = this.activityEntries.get(a.activity_id)
    if (a.kind === "thinking") {
      if (existing === undefined) {
        if (state !== "started") return
        const id = this.push("thinking", "")
        this.activityEntries.set(a.activity_id, id)
        const preview = this.pendingPreviews.get(a.activity_id)
        this.pendingPreviews.delete(a.activity_id)
        this.updateEntry(id, (e) => ({ ...e, startedAt: Date.now(), status: state, preview, ...thinkingText(a, this.state.runId) }))
      } else {
        this.updateEntry(existing, (e) => ({
          ...e,
          status: state,
          durationMs: a.duration_ms ?? e.durationMs,
          // The settled row shows its time, not the line it was thinking.
          preview: state === "started" ? e.preview : undefined,
          ...(e.reasoning?.load === "full" ? {} : thinkingText(a, this.state.runId)),
        }))
      }
      return
    }
    const patch = activityPatch(a, state)
    const spawn = patch.label === SPAWN_LABEL ? { spawnRun: this.state.runId } : {}
    if (existing === undefined) {
      const id = this.push("activity", "")
      this.activityEntries.set(a.activity_id, id)
      this.updateEntry(id, (e) => ({
        ...e,
        ...spawn,
        act: { activityId: a.activity_id, startedAt: Date.now(), label: a.kind, ...patch } as Activity,
      }))
    } else {
      this.updateEntry(existing, (e) => ({ ...e, act: { ...e.act!, ...patch } }))
    }
    // A child that was just spawned is in the list now, hint or not.
    if (patch.label === SPAWN_LABEL && state === "completed") this.scheduleSubagents()
  }

  private onToolOutput(inner: any) {
    if (typeof inner.text !== "string") return
    // Output frames name an execution, not an activity: they belong to the
    // terminal row that is still running.
    const entries = this.state.entries
    for (let i = entries.length - 1; i >= 0; i--) {
      const e = entries[i]!
      if (e.role === "activity" && e.act?.kind === "terminal" && e.act.state === "started") {
        const text = inner.reset ? "" : (e.act.output ?? "") + inner.text
        this.updateEntry(e.id, (x) => ({ ...x, act: { ...x.act!, output: text.slice(-OUTPUT_TAIL) } }))
        return
      }
    }
  }

  /**
   * Prices one request through the bridge, and takes its speed from the Host's own
   * generation time, which beats the client's clock when the request reports it.
   */
  private async readUsage(payloadId: string) {
    const runId = this.state.runId
    if (!runId || !this.supports("run.usage")) return
    const usage = await this.rpc.request("run.usage", { runId, payloadId }).catch(() => undefined)
    if (!usage || runId !== this.state.runId) return
    const tokens = usage.output_tokens
    const ms = usage.generation_ms
    const timed =
      typeof tokens === "number" && typeof ms === "number" && tokens >= MIN_SPEED_TOKENS && ms >= MIN_SPEED_SECONDS * 1000
    if (timed) this.set({ speed: Math.round((tokens * 1000) / ms) })
    if (this.state.costUnknown) return
    if (typeof usage.cost_usd === "number") this.set({ cost: (this.state.cost ?? 0) + usage.cost_usd })
    else this.set({ cost: undefined, costUnknown: true })
  }

  /** Tokens per second for the step just recorded; none when it was too short to tell. */
  private stepSpeed(output: unknown) {
    const clock = this.stepClock
    if (!clock || typeof output !== "number" || output <= 0) return undefined
    const seconds = (this.now() - (clock.firstAt ?? clock.startedAt)) / 1000
    return seconds >= MIN_SPEED_SECONDS && output >= MIN_SPEED_TOKENS ? Math.round(output / seconds) : undefined
  }

  private async onEvent(p: any) {
    if (typeof p.sequence === "number") this.lastSequence = Math.max(this.lastSequence, p.sequence)
    // Usage arrives once per model step on model.usage_recorded; the terminal
    // state change repeats the same numbers, so it is not counted again.
    if (p.event_type === "model.step_started") this.stepClock = { startedAt: this.now() }
    if (p.event_type === "model.usage_recorded") {
      // An event's counts are the run's totals so far, not this request's.
      const output = typeof p.output_tokens === "number" ? p.output_tokens : this.runOutput
      const step = Math.max(0, output - this.runOutput)
      this.runOutput = output
      this.set({
        tokens: {
          input: this.runBase.input + (typeof p.input_tokens === "number" ? p.input_tokens : 0),
          output: this.runBase.output + output,
        },
        speed: this.stepSpeed(step) ?? this.state.speed,
      })
      this.stepClock = undefined
      if (typeof p.payload_ref === "string") void this.readUsage(p.payload_ref)
    }
    switch (p.event_type) {
      case "approval.requested":
        this.set({ phase: "approval", approval: { approvalId: p.approval_id, summary: p.safe_summary ?? "" } })
        break
      case "model.step_completed":
        for (const id of this.streamByStep.values()) this.updateEntry(id, (e) => ({ ...e, streaming: false }))
        void this.reconcileStep(p)
        break
      // A run can end on run.failed alone, with no terminal run.state_changed after it.
      case "run.failed":
        this.push("error", humanize(p.safe_summary ?? p.safe_code) || S.errors.runFailed)
        this.finishRun("failed", p.safe_summary ?? p.safe_code)
        void this.refreshModel()
        break
      // run.note_added carries host bookkeeping (e.g. runtime snapshots), not prose.
      case "context.compacted":
        if (p.safe_summary) this.push("note", p.safe_summary)
        break
      case "run.state_changed":
        if (TERMINAL.has(p.status)) {
          this.finishRun(p.status)
          void this.refreshModel()
        } else if (p.status === "waiting_workspace_trust") {
          this.set({ phase: "trust" })
        } else if (p.status === "running" && (this.state.phase === "approval" || this.state.phase === "trust")) {
          this.set({ phase: "running", approval: undefined })
        }
        break
    }
  }

  /**
   * Deltas published before run.attach landed are never replayed, so a fast
   * reply can miss its head. The step's durable payload is complete: show it
   * when it extends what streamed. A suppressed (`*_advised`) reply stays hidden.
   */
  private async reconcileStep(p: any) {
    const step = p.model_step_id
    if (typeof step !== "string" || !p.payload_ref || String(p.safe_summary ?? "").endsWith("_advised")) return
    const runId = this.state.runId
    const out = await this.rpc.request("run.output", { runId, payloadId: p.payload_ref }).catch(() => undefined)
    if (!out || out.encoding !== "base64" || runId !== this.state.runId) return
    const text = new TextDecoder().decode(Buffer.from(out.data, "base64"))
    if (!text.trim() || looksLikeJson(text)) return
    const id = this.streamByStep.get(step) ?? this.findEntryForStep(step)
    if (id === undefined) {
      this.streamByStep.set(step, this.push("assistant", text))
      return
    }
    this.updateEntry(id, (e) => (text.startsWith(e.text) || text.endsWith(e.text) ? { ...e, text } : e))
  }

  private stepEntries = new Map<string, number>()
  private findEntryForStep(step: string) {
    return this.stepEntries.get(step)
  }

  private finishRun(status: string, errorCode?: string) {
    if (this.state.phase === "idle") return
    for (const id of this.streamByStep.values()) this.updateEntry(id, (e) => ({ ...e, streaming: false }))
    this.streamByStep.clear()
    // An activity still "started" when the run ends will not hear back.
    for (const id of this.activityEntries.values()) {
      this.updateEntry(id, (e) =>
        e.act?.state === "started" ? { ...e, act: { ...e.act, state: "failed" } } : e.role === "thinking" && e.status === "started" ? { ...e, status: "completed" } : e,
      )
    }
    this.activityEntries.clear()
    this.pendingPreviews.clear()
    const id = this.push("summary", errorCode ?? "")
    const started = this.state.runStartedAt
    this.updateEntry(id, (e) => ({ ...e, status, durationMs: started ? Date.now() - started : undefined }))
    if (this.subscriptionId) void this.rpc.request("run.detach", { subscriptionId: this.subscriptionId }).catch(() => {})
    this.subscriptionId = undefined
    this.set({ phase: "idle", approval: undefined, runStartedAt: undefined })
    // The children's final states; a background child goes on after its root, and is followed.
    if (this.state.subagentRoot) void this.refreshSubagents(this.state.subagentRoot).then(() => this.followDetached())
  }

  private scheduleSubagents() {
    const root = this.state.runId
    if (!root || !this.supports("subagent.list")) return
    clearTimeout(this.subagentTimer)
    this.subagentTimer = setTimeout(() => void this.refreshSubagents(root), 250)
  }

  /**
   * While a background child of the last root still works, its row and the strip are kept
   * current, through the next run too, until another root's children take the strip. A list
   * that keeps failing (the Host gone) stops it.
   */
  private followDetached() {
    clearInterval(this.subagentPoll)
    this.subagentPoll = undefined
    const root = this.state.subagentRoot
    if (!root || !this.activeSubagents().length) return
    this.listFailures = 0
    this.subagentPoll = setInterval(() => {
      if (this.state.subagentRoot !== root || !this.activeSubagents().length || this.listFailures >= 5) {
        clearInterval(this.subagentPoll)
        this.subagentPoll = undefined
        return
      }
      void this.refreshSubagents(root)
    }, 3000)
  }

  /** The children of the followed root that still work or wait. */
  activeSubagents(): Subagent[] {
    const all = this.state.subagents ?? {}
    return Object.values(all).filter((s) => s.rootRunId === this.state.subagentRoot && (s.phase === "running" || s.phase === "waiting"))
  }

  /**
   * Reads a root's children and gives each spawn row of that root its child, in spawn order.
   * A child of the followed root whose row was missed gets a row of its own, so none goes unseen.
   */
  async refreshSubagents(root: string, follow = true) {
    const gen = this.sessionGen
    let res: any
    try {
      res = await this.rpc.request("subagent.list", { runId: root })
      this.listFailures = 0
    } catch {
      this.listFailures++
      return
    }
    // The transcript was replaced meanwhile: this answer belongs to the old one.
    if (gen !== this.sessionGen) return
    const listed = (Array.isArray(res?.agents) ? res.agents : []).map((a: any) => toSubagent(a, root)).filter(Boolean) as Subagent[]
    // Spawn order: a child's first attempt, which a later attempt or a queue does not move.
    listed.sort((a, b) => (a.createdAt ?? Infinity) - (b.createdAt ?? Infinity))
    const prior = this.state.subagents ?? {}
    const subagents = { ...prior }
    // A result already read stays while it is the same result version.
    for (const s of listed) {
      const was = prior[s.agentId]
      subagents[s.agentId] = { ...s, result: was && was.resultVersion === s.resultVersion ? was.result : undefined }
    }
    let entries = this.state.entries
    const placed = new Set(entries.flatMap((e) => (e.agentId ? [e.agentId] : [])))
    const open = entries.filter((e) => e.spawnRun === root && !e.agentId && e.act?.state === "completed")
    const unplaced = listed.filter((s) => !placed.has(s.agentId))
    const matches = new Map(open.slice(0, unplaced.length).map((e, i) => [e.id, unplaced[i]!.agentId]))
    entries = entries.map((e) => (matches.has(e.id) ? { ...e, agentId: matches.get(e.id) } : e))
    // A spawn row still settling will take the next child; a row of its own would show it twice.
    const settling = entries.some((e) => e.spawnRun === root && !e.agentId && (e.act?.state === "started" || e.act?.state === "waiting"))
    if (follow && !settling) {
      for (const s of unplaced.slice(open.length)) {
        entries = [...entries, {
          id: this.nextEntry++, role: "activity", text: "", spawnRun: root, agentId: s.agentId,
          act: { activityId: `spawn:${s.agentId}`, kind: "status", state: "completed", label: SPAWN_LABEL, startedAt: 0 },
        }]
      }
    }
    this.set({ subagents, entries, ...(follow ? { subagentRoot: root } : {}) })
  }

  /** Reads a finished child's result text for its opened row. */
  async loadSubagentResult(agentId: string) {
    const s = this.state.subagents?.[agentId]
    if (!s || s.resultVersion === undefined || s.result?.load === "loading" || s.result?.load === "full") return
    const mark = (result: Subagent["result"]) =>
      this.set({ subagents: { ...this.state.subagents, [agentId]: { ...this.state.subagents![agentId]!, result } } })
    mark({ load: "loading" })
    try {
      const res = await this.rpc.request("subagent.get", { runId: s.rootRunId, agentId, resultVersion: s.resultVersion, limit: 32768 })
      const text = typeof res?.result?.text === "string" ? res.result.text.trim() : ""
      mark(text ? { load: "full", text } : { load: "failed" })
    } catch {
      mark({ load: "failed" })
    }
  }

  private async call<T>(fn: () => Promise<T>): Promise<T | undefined> {
    try {
      return await fn()
    } catch (e) {
      this.push("error", msg(e))
      return undefined
    }
  }

  private push(role: Role, text: string, streaming = false): number {
    const id = this.nextEntry++
    this.set({ entries: [...this.state.entries, { id, role, text, streaming }] })
    return id
  }

  private updateEntry(id: number, fn: (e: Entry) => Entry) {
    this.set({ entries: this.state.entries.map((e) => (e.id === id ? fn(e) : e)) })
  }

  private set(patch: Partial<ChatState>) {
    this.state = { ...this.state, ...patch }
    for (const l of this.listeners) l(this.state)
  }
}

/** Windows paths compare case-insensitively and with either slash. */
function sameFolder(path: string) {
  return path.replace(/[\\/]+$/, "").replace(/\//g, "\\").toLowerCase()
}

function looksLikeJson(text: string) {
  const t = text.trim()
  if (!t.startsWith("{") && !t.startsWith("[")) return false
  try {
    JSON.parse(t)
    return true
  } catch {
    return false
  }
}

function msg(e: unknown): string {
  if (e instanceof RpcError) return e.ruCode ? `${e.ruCode}: ${e.message}` : e.message
  return e instanceof Error ? e.message : String(e)
}

/** The first prompt's words on one line, like the Host's own session title. */
export function titleFrom(prompt: string) {
  return prompt.replace(/\s+/g, " ").trim().slice(0, 80)
}

/** A step shorter than this gives a speed that is mostly noise, so none is shown. */
const MIN_SPEED_SECONDS = 0.3
/** Fewer tokens than this say nothing about speed (as GenerationSpeed in the CLI). */
const MIN_SPEED_TOKENS = 5

/** Longest command shown on a terminal row; the rest is cut at the end, never the middle. */
const COMMAND_CHARS = 72

/**
 * A terminal command as one short line: its first line with runs of spaces folded, cut at
 * the end, and how many lines were left out. The full command stays with the Host.
 */
export function shortCommand(command: string): string {
  const lines = command.split(/\r?\n/).map((l) => l.trim()).filter(Boolean)
  const first = (lines[0] ?? "").replace(/\s+/g, " ")
  const head = first.length > COMMAND_CHARS ? `${first.slice(0, COMMAND_CHARS - 1).trimEnd()}…` : first
  return lines.length > 1 ? `${head}  ${S.moreLines(lines.length - 1)}` : head
}

/** The row fields one agent.activity frame carries, live or replayed. */
function activityPatch(a: any, state: Activity["state"]): Partial<Activity> {
  const todos = Array.isArray(a.todos) ? a.todos : undefined
  const patch: Partial<Activity> = {
    kind: a.kind,
    state,
    label: a.tool_display ?? KIND_LABEL[a.kind] ?? a.kind,
    target:
      a.file_name ??
      a.relative_path ??
      (todos ? `${todos.filter((t: any) => t.status === "completed").length}/${todos.length}` : undefined) ??
      (typeof a.detail === "string" && !a.detail.startsWith("@@")
        ? a.kind === "terminal"
          ? shortCommand(a.detail)
          : a.detail.split("\n")[0]
        : undefined),
    detail: typeof a.detail === "string" && a.detail.trim() ? a.detail : undefined,
    durationMs: a.duration_ms,
    count: a.count,
    added: a.added,
    removed: a.removed,
    exitCode: a.exit_code,
    safeCode: a.safe_code,
    todos: todos
      ?.filter((t: any) => typeof t?.content === "string")
      .slice(0, 20)
      .map((t: any) => ({ content: t.content, status: String(t.status ?? "pending") })),
  }
  for (const k of Object.keys(patch) as (keyof Activity)[]) if (patch[k] === undefined) delete patch[k]
  return patch
}

const ACTIVITY_STATES = ["started", "completed", "failed", "waiting"]

/**
 * The rows of a reopened session's turns, in the order the bridge gives them: prompts,
 * narration, tool and thinking rows in their final state, then how each run ended.
 */
/**
 * A thinking activity's text: its excerpt, and where the whole reasoning is stored when the
 * excerpt was cut. Fields a frame does not carry are left out, so they do not clear a row.
 */
function thinkingText(a: any, runId: unknown): Partial<Entry> {
  const out: Partial<Entry> = {}
  if (typeof a.detail === "string" && a.detail.trim()) out.text = a.detail.trim()
  if (typeof a.reasoning_payload_id === "string" && typeof runId === "string")
    out.reasoning = { runId, payloadId: a.reasoning_payload_id }
  return out
}

export function replayRows(turns: any[]): Omit<Entry, "id">[] {
  const rows: Omit<Entry, "id">[] = []
  for (const turn of turns) {
    for (const item of Array.isArray(turn?.items) ? turn.items : []) {
      switch (item?.type) {
        case "user":
        case "note":
          rows.push({ role: item.type, text: String(item.text ?? "") })
          break
        case "text":
          rows.push({ role: "assistant", text: String(item.text ?? "") })
          break
        case "activity": {
          const a = item.activity
          if (typeof a?.activity_id !== "string" || typeof a.kind !== "string" || a.kind === "narration" || a.kind === "steer") break
          const state = (ACTIVITY_STATES.includes(a.state) ? a.state : "completed") as Activity["state"]
          if (a.kind === "thinking")
            rows.push({ role: "thinking", text: "", status: state, durationMs: a.duration_ms, ...thinkingText(a, turn?.run_id) })
          else {
            const patch = activityPatch(a, state)
            rows.push({
              role: "activity", text: "",
              ...(patch.label === SPAWN_LABEL && typeof turn?.run_id === "string" ? { spawnRun: turn.run_id } : {}),
              act: { activityId: a.activity_id, startedAt: 0, label: a.kind, ...patch } as Activity,
            })
          }
          break
        }
        case "end": {
          const took = Date.parse(item.ended_at) - Date.parse(item.started_at)
          rows.push({ role: "summary", text: item.error_code ?? "", status: item.status, durationMs: Number.isFinite(took) && took >= 0 ? took : undefined })
          break
        }
      }
    }
  }
  return rows
}

const PHASES: Record<string, SubPhase> = {
  completed: "done", failed: "failed", interrupted: "failed", cancelled: "stopped", canceled: "stopped",
  waiting_approval: "waiting", waiting_user: "waiting", waiting_input: "waiting",
}

/** One subagent.list child as a row and the strip show it; a child without an id is skipped. */
export function toSubagent(a: any, root: string): Subagent | undefined {
  if (typeof a?.agent_id !== "string") return undefined
  const attempts = Array.isArray(a.attempts) ? a.attempts : []
  const last = attempts[attempts.length - 1]
  const results = Array.isArray(a.results) ? a.results : []
  const result = results[results.length - 1]
  const at = (v: unknown) => (typeof v === "string" && Number.isFinite(Date.parse(v)) ? Date.parse(v) : undefined)
  const usage = last?.usage
  const tokens = typeof usage?.total_tokens === "number"
    ? usage.total_tokens
    : typeof usage?.input_tokens === "number" || typeof usage?.output_tokens === "number"
      ? (usage.input_tokens ?? 0) + (usage.output_tokens ?? 0)
      : undefined
  return {
    agentId: a.agent_id,
    rootRunId: root,
    role: typeof a.role === "string" ? a.role : "subagent",
    task: typeof a.task === "string" && a.task.trim() ? a.task.trim().split("\n")[0]! : a.agent_id,
    phase: a.canceled ? "stopped" : (PHASES[String(last?.status ?? "").toLowerCase()] ?? "running"),
    detached: a.detached === true,
    model: typeof last?.model === "string" ? last.model : undefined,
    tokens,
    startedAt: at(last?.admitted_at) ?? at(last?.created_at),
    createdAt: at(attempts[0]?.created_at),
    endedAt: at(last?.ended_at),
    resultVersion: typeof result?.result_version === "number" ? result.result_version : undefined,
  }
}
