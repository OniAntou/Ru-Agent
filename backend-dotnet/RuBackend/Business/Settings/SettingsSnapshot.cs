using System.Text.Json.Nodes;

namespace RuBackend.Business.Settings;

public sealed record SettingsSnapshot(
    JsonObject Raw,
    string Backend,
    string Model,
    string CustomModel,
    string CustomUrl,
    string OpenAiModel,
    string AnthropicModel,
    double CompactionTriggerRatio = SettingsSnapshot.DefaultCompactionTriggerRatio,
    double CompactionTargetRatio = SettingsSnapshot.DefaultCompactionTargetRatio,
    string ProviderId = "",
    string CloudflareAccountId = "",
    long? CompactionTriggerTokens = null,
    long? SubagentCompactionTriggerTokens = null)
{
    /// <summary>Settings field for the user-set auto-compaction trigger of top-level runs, in tokens.</summary>
    public const string CompactionTriggerTokensField = "compaction_trigger_tokens";

    /// <summary>
    /// Settings field for the subagents' own trigger, in tokens. It is independent of
    /// <see cref="CompactionTriggerTokensField"/>: absent means automatic for subagents.
    /// </summary>
    public const string SubagentCompactionTriggerTokensField = "subagent_compaction_trigger_tokens";

    // Mirror of ContextBudgetPolicyOptions.DefaultNormalTriggerRatio /
    // DefaultNormalTargetRatio in Harness.Core, which is the single source for
    // policy defaults. Kept as local consts so record default args stay
    // self-contained; update both sides together.
    public const double DefaultCompactionTriggerRatio = 0.80;
    public const double DefaultCompactionTargetRatio = 0.62;
}
