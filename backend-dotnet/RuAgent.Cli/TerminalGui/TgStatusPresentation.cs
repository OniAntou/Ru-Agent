using RuAgent.Cli.Tui;

namespace RuAgent.Cli.TerminalGui;

/// <summary>The actual run state owned by the hints row, independent of transient feedback.</summary>
public enum TgHintsState
{
    Idle,
    Running,
    WaitingForApproval,
    Paused,
}

/// <summary>Small, deterministic presentation rules for the Terminal.Gui status footer.</summary>
public static class TgStatusPresentation
{

    public static string StatusText(
        TgHintsState state,
        int queuedCount,
        string? feedback = null,
        bool isError = false,
        string? action = null,
        string idleLabel = "")
    {
        var queueSuffix = queuedCount > 0 ? $" · {queuedCount} queued" : string.Empty;
        if (!string.IsNullOrWhiteSpace(feedback))
        {
            var stateText = StateLabel(state, queuedCount);
            var prefix = stateText + queueSuffix;
            return (prefix.Length > 0 ? prefix + " · " : string.Empty) + (isError ? "✗ " : string.Empty) + feedback;
        }

        if (state == TgHintsState.Running && queuedCount > 0)
        {
            return "Working" + queueSuffix;
        }

        var text = state switch
        {
            TgHintsState.Running => string.IsNullOrWhiteSpace(action) ? "Working" : action,
            // The approval card already says so; repeating it under the card only adds noise.
            TgHintsState.WaitingForApproval => string.Empty,
            TgHintsState.Paused => "Ⅱ Paused",
            _ when queuedCount > 0 => "Queue waiting",
            _ => idleLabel,
        };
        return text.Length == 0 && queueSuffix.StartsWith(" · ", StringComparison.Ordinal)
            ? queueSuffix[3..]
            : text + queueSuffix;
    }

    public static string IdleLabel(string workspace)
    {
        var safeWorkspace = ChatDisplayText.Sanitize(workspace, 200);
        var bracket = safeWorkspace.IndexOf("] ", StringComparison.Ordinal);
        return bracket > 1
            && safeWorkspace[1..bracket].Contains("attachment", StringComparison.OrdinalIgnoreCase)
                ? safeWorkspace
                : string.Empty;
    }

    private static string StateLabel(TgHintsState state, int queuedCount) => state switch
    {
        TgHintsState.Running => "Working",
        TgHintsState.WaitingForApproval => string.Empty,
        TgHintsState.Paused => "Paused",
        _ when queuedCount > 0 => "Queue waiting",
        _ => string.Empty,
    };

    /// <summary>
    /// The keys the right of the footer names. A conversation shows the palette key alone; the
    /// compact welcome row also names newline, the key a new user cannot guess, when it fits.
    /// </summary>
    public static IReadOnlyList<string> KeyHints(int width, bool compact) =>
        compact && width >= 80 ? ["shift+enter newline", "ctrl+p commands"] : ["ctrl+p commands"];
}
