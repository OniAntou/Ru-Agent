using RuAgent.Client;
using RuApp.Models;

namespace RuApp.Services;

/// <summary>A child attempt's run and its newest own usage report: what its context meter reads.</summary>
public sealed record SubagentContextSource(AgentRunModel Run, AgentModelUsage? Usage);

/// <summary>What the subagent composer's context meter draws for one attempt.</summary>
internal sealed record SubagentContextReadout(
    double Percentage,
    AgentContextMeterSeverity Severity,
    string Headline,
    string Used,
    int UsedTokens,
    int MaximumTokens,
    ContextPanelReading Breakdown);

/// <summary>
/// The chat's context arithmetic for a child's attempt. A child has no draft and is not
/// followed live, so the reading is the prompt of its last completed model request.
/// </summary>
internal static class SubagentContextMeter
{
    internal static SubagentContextReadout Project(SubagentContextSource? source)
    {
        // No route: a child's prompt and tools differ from the chat's, so its reading must not
        // become the baseline or ratio the main meter remembers for this model.
        var reading = new RequestContextReading();
        if (source is { Usage: { } usage, Run: var run })
            reading.Restore(RetainedContextMeterPresenter.ResolvePromptTokens(run.ProviderProtocol, usage), usage.ContextTokens);

        long? tokens = reading.ContextTokens ?? reading.Breakdown?.Total;
        int used = (int)Math.Clamp(tokens ?? 0, 0, int.MaxValue);
        int maximum = source?.Run.ContextWindowTokens is > 0 and <= int.MaxValue and var window ? (int)window : 0;
        var meter = AgentContextMeterPolicy.Evaluate(maximum,
            ModelContextSpecs.FormatPublishedContext(maximum > 0 ? maximum : null) ?? string.Empty, used, 0);
        var breakdown = ContextPanelPresenter.Project(reading.DisplayBreakdown, 0, used, knownHistory: true) with
        {
            Note = tokens is null ? "Available after this subagent's first model request"
                : reading.DisplayBreakdown is null ? "No breakdown was reported for the last request"
                : "Estimated · as of this subagent's last model request",
        };
        if (reading.DisplayBreakdown is null) breakdown = breakdown with { Messages = "—" };

        if (tokens is null)
            return new(0, AgentContextMeterSeverity.Normal, "No context reading yet", "", 0, maximum, breakdown);
        var count = "~" + ModelContextSpecs.FormatTokens(used);
        if (!meter.HasBudget)
            return new(0, AgentContextMeterSeverity.Normal, "Context size unknown", count + " tokens", used, 0, breakdown);
        return new(meter.Percentage, meter.Severity,
            meter.Percentage.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + "% of context used",
            $"{count} / {meter.DisplayLimit}", used, maximum, breakdown);
    }
}
