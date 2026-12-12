export interface RunEvent {
  subscription_id: string;
  sequence: number;
  event_id?: string;
  run_id?: string;
  session_id?: string;
  event_type: string;
  occurred_at?: string;
  status?: string;
  safe_summary?: string | null;
  payload_ref?: string | null;
  /** Set on `approval.requested`: the id `run.approve` takes. */
  approval_id?: string | null;
  /** The model step this event belongs to, as its `assistant.delta` frames name it. */
  model_step_id?: string | null;
}

export interface RunTransient {
  subscription_id: string;
  transient_sequence?: number | null;
  event_type: string;
  data: string;
}

export interface RunDetached {
  subscription_id: string;
  reason: string;
}

export interface RunHandleInfo {
  run_id: string;
  session_id: string;
  status: string;
  workspace_id: string;
}

export type ApprovalDecision = "allow_once" | "allow_session_directory" | "allow_always" | "deny";

export interface HostStatus {
  ready: boolean;
  base_url: string;
}

export interface RunTrustResult {
  run_id: string;
  status: string;
}

/**
 * Host state of a steer: a new steer waits `pending` for the run's next step boundary, while a
 * retried steer is answered with the stored row's state (ADR 0056).
 */
export type RunSteerState = "pending" | "delivered" | "returned";

/** What `run.steer` answers: a new steer is held until the run's next step boundary; a retried
 * steer is answered from its stored row. */
export interface RunSteerResult {
  runId: string;
  steerId: string;
  state: RunSteerState;
  /** Payload id of the `run.note_added` event (safe code `user_steer`) that will deliver it. */
  deliveredPayloadId: string;
}

export type PolicyDecision = "allow" | "ask" | "deny";

export interface PolicyMatcher {
  tool_id?: string | null;
  tool_version?: string | null;
  canonical_path_pattern?: string | null;
  resolved_executable?: string | null;
  argv_pattern?: string[] | null;
  cwd_pattern?: string | null;
  operation_class?: string | null;
  network_intent?: string | null;
  [key: string]: unknown;
}

export interface PolicyRule {
  rule_id: string;
  scope: string;
  decision: PolicyDecision;
  matcher: PolicyMatcher;
  creation_order?: number;
  expires_at?: string | null;
  version?: number;
  [key: string]: unknown;
}

export interface PolicyImportResult {
  imported: PolicyRule[];
}

export interface PolicyRemoveResult {
  removed: string;
}

export interface RuAgentStartOptions {
  command?: string;
  args?: string[];
  agentArgs?: string[];
  cwd?: string;
  env?: Record<string, string>;
}

export type { SubagentList, SubagentSummary, SubagentAttempt, SubagentResult, SubagentDetail, SubagentUserAction } from "./subagents.js";

/** `session.get`: the last messages of a session, each bounded. */
export interface SessionHistory {
  session_id: string;
  title: string | null;
  messages: { role: "user" | "assistant"; text: string }[];
  hidden: number;
  shortened: number;
  /** The newest turns with their tool rows, in draw order; absent when the record cannot be read. */
  turns?: SessionTurn[];
  /** Prompt tokens after the last model step and that run's context window; absent when none was recorded. */
  context?: { used: number; max: number };
}

/** One replayed turn: prompts, narration, `agent.activity` rows in their final state, and how the run ended. */
export interface SessionTurn {
  run_id: string | null;
  items: (
    | { type: "user" | "text" | "note"; text: string }
    | { type: "activity"; activity: Record<string, unknown> }
    | { type: "end"; status: string; error_code: string | null; started_at: string; ended_at: string }
  )[];
}

/** One provider in `model.list`; a failed catalog keeps its row with `error`. */
export interface ModelGroup {
  backend: string;
  wire_choice: string;
  display: string;
  current: boolean;
  error: string | null;
  models: { id: string; supported: boolean }[];
}

export interface ModelCatalog {
  backend: string | null;
  model: string | null;
  groups: ModelGroup[];
}

/** `reasoning.get`: `identity` must be echoed back to `reasoning.set`. */
export interface ReasoningSnapshot {
  identity: string;
  model: string | null;
  effort: string;
  state: string;
  options: string[];
}
