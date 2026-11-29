namespace RuAgent.Protocol;

/// <summary>
/// The message-type names still carried by in-process <see cref="AgentEnvelope"/> requests. The v1
/// handshake/health/session names and every response-side v2 name were retired with the wire
/// transport; <see cref="RunPolicyRebind"/> and <see cref="ToolOutputDelta"/> remain because the
/// retained rebind tests and the Host-side output-delta test still name them.
/// </summary>
public static class AgentMessageTypes
{
    public const string RunOpen = "run.open";
    public const string RunPolicyRebind = "run.policy.rebind";
    public const string RunClose = "run.close";
    public const string ToolEvaluate = "tool.evaluate";
    public const string ToolExecute = "tool.execute";
    public const string ToolOutputDelta = "tool.output.delta";
    public const string ApprovalRespond = "approval.respond";
}
