using RuAgent.Protocol.Subagents;
using RuApp.Models;

namespace RuApp.Services;

/// <summary>
/// What the subagent composer shows and sends for a child's next attempt (ADR 0022
/// amendment). The running attempt keeps its own pin; a choice is used only when the
/// main agent sends the child a follow-up.
/// </summary>
public static class SubagentModelChoice
{
    /// <summary>The model the next attempt starts with: the pending choice, else the latest attempt's pin.</summary>
    public readonly record struct Next(string? Backend, string? Model, string? Effort, bool Pending);

    public static Next For(SubagentSummary agent)
    {
        if (agent.PendingModel is { } pending) return new(pending.Backend, pending.Model, pending.ReasoningEffort, true);
        var latest = agent.Attempts.LastOrDefault();
        // A pin made before the Host recorded effort names (schema v47) has none to show.
        return new(latest?.Backend, latest?.Model, latest?.ReasoningEffort, false);
    }

    /// <summary>The model button's tooltip: when the choice applies.</summary>
    public static string Status(Next next) =>
        next.Pending
            ? $"Next run: {next.Model} · {next.Effort}"
            : "Used if the main agent follows up";

    /// <summary>
    /// The composer's visible caption for a pending choice: "Next run" so a stored choice
    /// reads as what the child's next attempt will use, not as the running attempt's pin.
    /// Empty when nothing is pending.
    /// </summary>
    public static string Caption(Next next) => next.Pending ? "Next run" : "";

    /// <summary>
    /// True when <paramref name="backend"/> and <paramref name="model"/> are what the latest
    /// attempt is pinned with, so picking them drops a pending choice instead of storing one.
    /// The Host names a normalized backend ("Anthropic") where the picker names a choice ("anthropic").
    /// </summary>
    public static bool ReturnsToPin(SubagentSummary agent, string backend, string model) =>
        agent.Attempts.LastOrDefault() is { Backend: { Length: > 0 } pinned, Model: { Length: > 0 } pinnedModel }
        && string.Equals(pinnedModel, model, StringComparison.Ordinal)
        && string.Equals(RuAgent.Protocol.Providers.ProviderAliases.Normalize(pinned) ?? pinned,
            RuAgent.Protocol.Providers.ProviderAliases.Normalize(backend) ?? backend, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The effort a newly picked model keeps: the current one when that model offers it,
    /// otherwise the provider's own default.
    /// </summary>
    public static string EffortForNewModel(string? current, IReadOnlyList<ProviderReasoningOption> offered) =>
        current is { Length: > 0 } effort
        && offered.Any(option => option.IsEnabled && string.Equals(option.Value, effort, StringComparison.OrdinalIgnoreCase))
            ? effort
            : "default";

    /// <summary>A short sentence for a refusal the Host named.</summary>
    public static string Failure(string? code) => code switch
    {
        "subagent_not_found" => "This subagent is no longer listed.",
        "reasoning_unsupported" => "That model doesn't offer this reasoning effort.",
        "model_unavailable" or "subagent_model_unavailable" or "subagent_model_unavailable_signed_in"
            => "That model isn't available from a signed-in provider.",
        _ => "Couldn't change the subagent's model. Try again.",
    };
}
