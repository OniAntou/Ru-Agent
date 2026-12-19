namespace RuAgent.Harness.Core.Context;

public enum ContextCompactionStrategy
{
    Normal,
    Aggressive,
}

public sealed record ContextBudgetPolicyOptions(
    long OutputReserveTokens = 256,
    long SafetyMarginTokens = 64,
    double NormalTriggerRatio = ContextBudgetPolicyOptions.DefaultNormalTriggerRatio,
    double NormalTargetRatio = ContextBudgetPolicyOptions.DefaultNormalTargetRatio,
    double AggressiveTargetRatio = 0.48,
    long? TriggerTokens = null)
{
    /// <summary>
    /// Smallest user-set trigger (in estimate tokens) the policy accepts. Below this
    /// a compaction checkpoint would leave too little room to be useful.
    /// </summary>
    public const long MinimumTriggerTokens = 32_000;

    /// <summary>Largest user-set trigger the policy accepts.</summary>
    public const long MaximumTriggerTokens = 100_000_000;

    /// <summary>
    /// A user-set trigger is optional. When present it must lie within
    /// [<see cref="MinimumTriggerTokens"/>, <see cref="MaximumTriggerTokens"/>].
    /// </summary>
    public static bool IsValidTriggerTokens(long? value) =>
        value is null or (>= MinimumTriggerTokens and <= MaximumTriggerTokens);

    /// <summary>
    /// Single source for the compaction trigger default. Backend settings
    /// consts mirror this value (see SettingsSnapshot).
    /// </summary>
    public const double DefaultNormalTriggerRatio = 0.80;

    /// <summary>
    /// Single source for the compaction target default (see above).
    /// </summary>
    public const double DefaultNormalTargetRatio = 0.62;

    /// <summary>
    /// Finite, positive ratios within the policy range. Note this allows
    /// exactly 1.0: the compaction settings layer additionally requires
    /// trigger &lt; 1 (0 &lt; target &lt; trigger &lt; 1) and fails closed to
    /// defaults, so 1.0 never reaches a policy from settings.
    /// </summary>
    public static bool IsValidRatio(double value) =>
        !double.IsNaN(value) && !double.IsInfinity(value) && value > 0 && value <= 1;

    public ContextBudgetPolicyOptions Validate()
    {
        if (OutputReserveTokens < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(OutputReserveTokens));
        }

        if (SafetyMarginTokens < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(SafetyMarginTokens));
        }

        ValidateRatio(NormalTriggerRatio, nameof(NormalTriggerRatio));
        ValidateRatio(NormalTargetRatio, nameof(NormalTargetRatio));
        ValidateRatio(AggressiveTargetRatio, nameof(AggressiveTargetRatio));
        if (!IsValidTriggerTokens(TriggerTokens))
        {
            throw new ArgumentOutOfRangeException(nameof(TriggerTokens));
        }

        return this;
    }

    private static void ValidateRatio(double value, string parameterName)
    {
        if (!IsValidRatio(value))
        {
            throw new ArgumentOutOfRangeException(parameterName);
        }
    }
}

public sealed record ContextBudgetDecision(
    long EstimatedTokens,
    long MaxPromptTokens,
    long UsablePromptTokens,
    long SoftTriggerTokens,
    long TargetTokens,
    bool NeedsCompaction,
    ContextCompactionStrategy Strategy,
    long? ScaledBudgetTokens = null)
{
    /// <summary>
    /// The budget compaction sizes its retained recent history against: the usable prompt
    /// budget, or the smaller budget a user trigger implies (the trigger divided by the
    /// trigger ratio). On a large window the usable budget would keep more recent history
    /// than the user's trigger allows, so the request could never get back below it.
    /// </summary>
    public long CompactionBudgetTokens => ScaledBudgetTokens ?? UsablePromptTokens;
}

public sealed class ContextBudgetPolicy
{
    private readonly ContextBudgetPolicyOptions _options;

    public ContextBudgetPolicy(ContextBudgetPolicyOptions? options = null)
    {
        _options = (options ?? new ContextBudgetPolicyOptions()).Validate();
    }

    public ContextBudgetDecision Evaluate(
        long estimatedTokens,
        long maxPromptTokens,
        ContextCompactionStrategy strategy) =>
        EvaluateCore(estimatedTokens, maxPromptTokens, strategy, _options.OutputReserveTokens);

    public ContextBudgetDecision EvaluateAvailablePromptTokens(
        long estimatedTokens,
        long availablePromptTokens,
        ContextCompactionStrategy strategy) =>
        EvaluateCore(estimatedTokens, availablePromptTokens, strategy, outputReserveTokens: 0);

    private ContextBudgetDecision EvaluateCore(
        long estimatedTokens,
        long maxPromptTokens,
        ContextCompactionStrategy strategy,
        long outputReserveTokens)
    {
        if (estimatedTokens < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(estimatedTokens));
        }

        if (maxPromptTokens <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxPromptTokens));
        }

        if (!Enum.IsDefined(strategy))
        {
            throw new ArgumentOutOfRangeException(nameof(strategy));
        }

        var usable = Math.Max(
            1,
            maxPromptTokens - outputReserveTokens - _options.SafetyMarginTokens);
        var triggerRatio = _options.NormalTriggerRatio;
        var targetRatio = strategy == ContextCompactionStrategy.Normal
            ? _options.NormalTargetRatio
            : _options.AggressiveTargetRatio;
        var trigger = ClampToBudget((long)Math.Floor(usable * triggerRatio), usable);
        var target = ClampToBudget((long)Math.Floor(usable * targetRatio), usable);
        long? scaledBudget = null;
        if (_options.TriggerTokens is { } cap && cap < trigger)
        {
            // A user-set trigger only ever moves compaction earlier: the ratio trigger keeps
            // headroom for output and fixed prompt overhead. Targets, and the budget the
            // retained recent history is priced against, shrink by the same factor so they
            // stay below the trigger and Aggressive stays below Normal.
            var scale = (double)cap / trigger;
            trigger = cap;
            target = ClampToBudget((long)Math.Floor(target * scale), usable);
            scaledBudget = ClampToBudget((long)Math.Floor(usable * scale), usable);
        }

        return new ContextBudgetDecision(
            estimatedTokens,
            maxPromptTokens,
            usable,
            trigger,
            target,
            estimatedTokens > trigger,
            strategy,
            scaledBudget);
    }

    private static long ClampToBudget(long value, long usable) =>
        Math.Clamp(value, 1, usable);
}
