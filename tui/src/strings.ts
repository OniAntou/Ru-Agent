// Every user-visible string of the TUI, in English. A language setting can
// later swap this table for another one with the same shape.
export const S = {
  tagline: "Coding agent for Windows",
  placeholderIdle: "Ask Ru, or describe a task…",
  placeholderRunning: "Steer the running turn…",
  context: "context",
  presetPlan: " PLAN ",
  presetStandard: " STANDARD ",
  working: "Working",
  escToStop: "esc to stop",
  thinkingLive: "Thinking",
  thinkingDone: "Thought",
  items: (n: number) => `${n} ${n === 1 ? "item" : "items"}`,
  tokensInOut: (input: string, output: string) => `${input} in · ${output} out`,
  disconnected: "disconnected",
  tips: [
    ["enter", "send a request; while Ru works, send more to steer it"],
    ["tab", "switch between standard and plan (read-only planning)"],
    ["esc", "stop the running turn"],
  ] as [string, string][],
  keys: {
    approval: [["1", "once"], ["2", "folder"], ["3", "deny"], ["esc", "deny"]] as [string, string][],
    trust: [["y", "trust"], ["n", "no"]] as [string, string][],
    running: [["enter", "steer"], ["esc", "stop"], ["ctrl+c", "quit"]] as [string, string][],
    idle: [["enter", "send"], ["tab", "mode"], ["ctrl+n", "new session"], ["ctrl+c", "quit"]] as [string, string][],
  },
  summary: {
    completed: "Done",
    failed: "Failed",
    cancelled: "Stopped",
    interrupted: "Interrupted",
  } as Record<string, string>,
  approval: {
    title: " Permission needed ",
    fallback: "Ru needs permission to run this action.",
    once: " Allow once    ",
    folder: " Allow this folder    ",
    deny: " Deny",
  },
  trust: {
    title: " Trust this workspace? ",
    body: "Ru has not worked in this folder before. Only trust folders you own.",
    yes: " Trust    ",
    no: " Don't trust",
  },
  errors: {
    hostUnreachable: (detail: string) => `Could not reach the Host: ${detail}`,
    noApprovalId: "The bridge sent no approval id, so this approval cannot be answered here.",
    bridgeClosed: (detail: string) => `The bridge closed: ${detail}`,
    runFailed: "The run failed.",
  },
  notes: {
    trustDeclined: "Workspace trust declined.",
  },
  codes: {
    external_directory_required: "Action outside the workspace folder",
    approval_denied: "Denied",
    workspace_trust_required: "Workspace is not trusted yet",
  } as Record<string, string>,
}
