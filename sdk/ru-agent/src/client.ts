import { Policies } from "./policies.js";
import { Subagents } from "./subagents.js";
import { existsSync } from "node:fs";
import path from "node:path";
import { BridgeTransport } from "./transport.js";
import { RuRpcError } from "./errors.js";
import { Run } from "./run.js";
import type { HostStatus, ModelCatalog, ReasoningSnapshot, RunHandleInfo, RuAgentStartOptions, SessionHistory } from "./types.js";

/** Keep in sync with package.json. */
const SDK_VERSION = "0.1.4";

const REQUIRED_BRIDGE_METHODS = [
  "initialize",
  "host.status",
  "session.create",
  "session.list",
  "session.rewind",
  "run.start",
  "run.attach",
  "run.detach",
  "run.trust",
  "run.approve",
  "run.cancel",
  "run.status",
  "run.command",
  "run.output",
  "run.steer",
  "subagent.list",
  "subagent.get",
  "policy.list",
  "policy.import",
  "policy.remove",
] as const;

/**
 * Methods the SDK calls but does not require, so it still connects to a bridge from
 * before they existed; on such a bridge only that call fails, with method not found.
 * Not checked at runtime: the contract test reads this list.
 */
const OPTIONAL_BRIDGE_METHODS = ["session.get", "model.list", "model.select", "reasoning.get", "reasoning.set"] as const;

const HANDSHAKE_ERROR_MAX_CHARS = 256;

function assertBridgeHandshake(handshake: Record<string, unknown>): void {
  const advertised = new Set(
    Array.isArray(handshake.methods) ? handshake.methods.filter((method): method is string => typeof method === "string") : [],
  );
  const missing = REQUIRED_BRIDGE_METHODS.filter((method) => !advertised.has(method));
  if (missing.length === 0) return;
  const message = `bridge is missing required method(s): ${missing.join(", ")}`.slice(0, HANDSHAKE_ERROR_MAX_CHARS);
  throw new RuRpcError(message, -32601, "bridge_method_missing");
}

/**
 * Resolves the command used to spawn the bridge: an explicit `command` wins,
 * then `RU_CLI_PATH`, then the checkout's `bin/ru.cmd` when the SDK runs inside
 * the repo, and finally plain `ru` from PATH. Never throws.
 */
export function resolveCliCommand(options: Pick<RuAgentStartOptions, "command"> = {}): string {
  if (options.command !== undefined) return options.command;
  const fromEnv = process.env.RU_CLI_PATH;
  if (fromEnv !== undefined) return fromEnv;
  try {
    const candidates = [
      path.resolve(import.meta.dirname, "..", "..", "bin", "ru.cmd"),
      path.resolve(import.meta.dirname, "..", "..", "..", "bin", "ru.cmd"),
    ];
    for (const candidate of candidates) {
      if (existsSync(candidate)) return candidate;
    }
  } catch {
    // Resolution must never throw: a missing repo bin falls back to PATH.
  }
  return "ru";
}

export class RuAgent {
  #transport: BridgeTransport;

  private constructor(transport: BridgeTransport) {
    this.#transport = transport;
  }

  static async start(options: RuAgentStartOptions = {}): Promise<RuAgent> {
    const transport = BridgeTransport.spawn({
      command: resolveCliCommand(options),
      ...(options.args !== undefined ? { args: options.args } : {}),
      agentArgs: options.agentArgs ?? ["agent", "rpc"],
      ...(options.cwd !== undefined ? { cwd: options.cwd } : {}),
      ...(options.env !== undefined ? { env: options.env } : {}),
    });
    const agent = new RuAgent(transport);
    try {
      const handshake = await transport.request<Record<string, unknown>>("initialize", {
        protocolVersion: 1,
        clientInfo: { name: "@ru/agent-sdk", version: SDK_VERSION },
      });
      assertBridgeHandshake(handshake);
    } catch (error) {
      await transport.close().catch(() => undefined);
      throw error;
    }
    return agent;
  }

  get host() {
    return {
      status: (): Promise<HostStatus> => this.#transport.request<HostStatus>("host.status", {}),
    };
  }

  get policies(): Policies {
    return new Policies(this.#transport);
  }

  get sessions() {
    return {
      create: async (): Promise<string> => {
        const result = await this.#transport.request<{ session_id: string }>("session.create", {});
        return result.session_id;
      },
      list: (): Promise<Record<string, unknown>> => this.#transport.request<Record<string, unknown>>("session.list", {}),
      rewind: (sessionId: string, index: number): Promise<Record<string, unknown>> =>
        this.#transport.request<Record<string, unknown>>("session.rewind", { sessionId, index }),
      /** The last messages of a session, bounded for one frame. */
      get: (sessionId: string): Promise<SessionHistory> =>
        this.#transport.request<SessionHistory>("session.get", { sessionId }),
    };
  }

  /** Model selection; a change applies to the next run. */
  get models() {
    return {
      list: (): Promise<ModelCatalog> => this.#transport.request<ModelCatalog>("model.list", {}),
      select: (wireChoice: string, model: string): Promise<{ wire_choice: string; model: string }> =>
        this.#transport.request("model.select", { wireChoice, model }),
    };
  }

  /** Reasoning effort of the selected model; set echoes the identity get returned. */
  get reasoning() {
    return {
      get: (): Promise<ReasoningSnapshot> => this.#transport.request<ReasoningSnapshot>("reasoning.get", {}),
      set: (snapshot: Pick<ReasoningSnapshot, "identity" | "model">, effort: string): Promise<{ effort: string; model: string }> =>
        this.#transport.request("reasoning.set", { effort, model: snapshot.model, identity: snapshot.identity }),
    };
  }

  subagents(rootRunId: string): Subagents {
    return new Subagents(this.#transport, rootRunId);
  }

  get runs() {
    return {
      start: async (request: {
        workspace: string;
        prompt: string;
        preset?: string;
        sessionId?: string;
        trustWorkspace?: boolean;
        confirmFullAccess?: boolean;
      }): Promise<Run> => {
        const info = await this.#transport.request<RunHandleInfo>("run.start", request);
        return new Run(this.#transport, info.run_id, info.session_id, info.status, info.workspace_id);
      },
      attach: (runId: string, sessionId = ""): Run => new Run(this.#transport, runId, sessionId, "unknown", ""),
    };
  }

  async close(): Promise<void> {
    await this.#transport.close();
  }
}
