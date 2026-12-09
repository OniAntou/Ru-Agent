using System;

namespace RuApp.Services;

/// <summary>
/// The user-set auto-compaction triggers, in tokens: one for top-level runs and an
/// independent one for subagents. Mirrors the Host's range
/// (ContextBudgetPolicyOptions.MinimumTriggerTokens/MaximumTriggerTokens); the Host
/// still validates every save and refuses a value outside it.
/// </summary>
public static class CompactionTriggerSetting
{
    public const string Field = "compaction_trigger_tokens";
    public const string SubagentField = "subagent_compaction_trigger_tokens";
    public const long MinimumTokens = 32_000;
    public const long MaximumTokens = 100_000_000;

    /// <summary>
    /// Reads a number box value as a trigger. Empty or out-of-range input gives null
    /// so the caller can keep the stored value instead of saving it.
    /// </summary>
    public static long? FromInput(double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value)) return null;
        var rounded = Math.Round(value, MidpointRounding.AwayFromZero);
        return rounded is >= MinimumTokens and <= MaximumTokens ? (long)rounded : null;
    }
}
