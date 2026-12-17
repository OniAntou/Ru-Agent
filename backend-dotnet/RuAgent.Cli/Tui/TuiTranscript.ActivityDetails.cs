using RuAgent.Client;
using RuAgent.Protocol.Harness;

namespace RuAgent.Cli.Tui;

public sealed partial class TuiTranscript
{
    private const int ActivityActionColumnWidth = TuiActivityPresentation.ActionColumnWidth;
    private sealed record ToolDetail(
        string ActivityId, AgentActivityState State, string Verb, string LiveVerb,
        string? Display, string? Target, int? Count, int? Added, int? Removed, int? DurationMs,
        AgentActivityKind Kind, int? ExitCode, string SafeCode, string? Context, bool SearchFellBack = false);

    private static ToolDetail DescribeTool(AgentActivityModel activity) =>
        new(activity.ActivityId, activity.State, TuiToolVerbs.Past(activity.Kind, activity.ToolDisplay),
            TuiToolVerbs.Present(activity.Kind, activity.ToolDisplay), activity.ToolDisplay,
            BuildTarget(activity), activity.Count, activity.Added, activity.Removed, activity.DurationMs,
            activity.Kind, activity.ExitCode, ChatDisplayText.Sanitize(activity.SafeCode, 120),
            ToolContext(activity), SearchFellBack(activity));

    private static ToolDetail MergeTool(ToolDetail previous, AgentActivityModel activity) => previous with
    {
        State = activity.State,
        Target = HasToolContext(activity) ? BuildTarget(activity) ?? previous.Target : previous.Target ?? BuildTarget(activity),
        Count = activity.Count ?? previous.Count,
        Added = activity.Added ?? previous.Added,
        Removed = activity.Removed ?? previous.Removed,
        DurationMs = activity.DurationMs ?? previous.DurationMs,
        ExitCode = activity.ExitCode ?? previous.ExitCode,
        SafeCode = ChatDisplayText.Sanitize(activity.SafeCode, 120),
        Context = HasToolContext(activity) ? ToolContext(activity) ?? previous.Context : previous.Context ?? ToolContext(activity),
        SearchFellBack = previous.SearchFellBack || SearchFellBack(activity),
    };

    /// <summary>A search the free engines answered because the user's own search key failed.</summary>
    private static bool SearchFellBack(AgentActivityModel activity) =>
        activity.Kind == AgentActivityKind.Web && activity.ToolDisplay == "Web search"
        && WebSearchFallbackActivity.Split(activity.Detail).Notice is { Length: > 0 };

    private static bool HasToolContext(AgentActivityModel activity) =>
        !string.IsNullOrWhiteSpace(activity.Detail) || !string.IsNullOrWhiteSpace(activity.FileName)
        || !string.IsNullOrWhiteSpace(activity.Symbol);

    private static string? ToolContext(AgentActivityModel activity)
    {
        var context = string.IsNullOrWhiteSpace(activity.Detail) ? BuildTarget(activity) : activity.Detail;
        return string.IsNullOrWhiteSpace(context) ? null : ChatDisplayText.Sanitize(context, 1024);
    }

    private static string ActionLabel(ToolDetail? detail, ToolLineStatus status) =>
        status == ToolLineStatus.Ok && detail is not null ? TitleCase(detail.Verb)
            : string.IsNullOrWhiteSpace(detail?.Display) ? "Tool" : detail.Display;

    private static ToolLineStatus ToolStatus(ToolDetail detail) => detail switch
    {
        { State: AgentActivityState.Failed } or { ExitCode: not null and not 0 } => ToolLineStatus.Failed,
        { State: AgentActivityState.Completed } => ToolLineStatus.Ok,
        _ => ToolLineStatus.Unknown,
    };

    private static string InspectorMetrics(ToolDetail? detail)
    {
        if (detail is null) return string.Empty;
        // A success needs neither "exit 0" nor a sub-second duration to be read.
        if (ToolStatus(detail) == ToolLineStatus.Ok)
            detail = detail with { ExitCode = null, DurationMs = detail.DurationMs is >= 1000 ? detail.DurationMs : null };
        return ToolRowMetrics(detail, includeExitCode: true) ?? string.Empty;
    }

    private void WriteNativeTool(ToolDetail? detail, ToolLineStatus status, string? target)
    {
        // Ctrl+O belongs to the model's reasoning only. A tool row carries everything
        // it will show inline; it no longer opens an inspector block, and it must not
        // suppress the footer hint for reasoning retained earlier in the turn.
        SeparateBlock(TranscriptBlock.Tool);
        var row = TuiToolRow.ComposePresentation(status, ActionLabel(detail, status), target, InspectorMetrics(detail), Width,
            actionColumnWidth: ActivityActionColumnWidth);
        if (detail is null) _surface.AppendPresentation(row);
        else
        {
            _surface.AppendActivityPresentation(detail.ActivityId, row, null);
            _settledToolRows[detail.ActivityId] = detail;
        }
    }
}
