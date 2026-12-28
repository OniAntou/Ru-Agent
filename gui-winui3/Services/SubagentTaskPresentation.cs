using System.Globalization;
using RuAgent.Protocol.Subagents;

namespace RuApp.Services;

/// <summary>
/// One read-only row of the chat's Shared work task board. Ownership, blockers, write scopes
/// and timestamps are the Host's durable values; nothing here edits, claims or completes a task.
/// </summary>
public sealed record SubagentTaskRow(
    string TaskId,
    long Revision,
    string Subject,
    string Description,
    string Status,
    string StatusLabel,
    string StatusTone,
    string StateText,
    string ScopeText,
    string WarningText,
    string TimingText,
    string AutomationLabel)
{
    // Get-only re-declarations: WinUI's XAML type info only handles rows it can leave immutable
    // (the same shape as SubagentRow), and x:Bind reads these in the TaskRowTemplate.
    public string TaskId { get; } = TaskId;
    public long Revision { get; } = Revision;
    public string Subject { get; } = Subject;
    public string Description { get; } = Description;
    public string Status { get; } = Status;
    public string StatusLabel { get; } = StatusLabel;
    public string StatusTone { get; } = StatusTone;
    public string StateText { get; } = StateText;
    public string ScopeText { get; } = ScopeText;
    public string WarningText { get; } = WarningText;
    public string TimingText { get; } = TimingText;
    public string AutomationLabel { get; } = AutomationLabel;
    public bool HasState => StateText.Length > 0;
    public bool HasScopes => ScopeText.Length > 0;
    public bool HasWarnings => WarningText.Length > 0;
    public bool HasTiming => TimingText.Length > 0;
}

/// <summary>Presentation truth for the read-only Shared work panel.</summary>
public static class SubagentTaskPresentation
{
    public static string StatusLabel(string status) => status switch
    {
        "pending" => "Pending",
        "in_progress" => "In progress",
        "completed" => "Done",
        "deleted" => "Deleted",
        _ => "Status unavailable",
    };

    /// <summary>One of the shared state-brush tones: working, attention, done or muted.</summary>
    public static string StatusTone(string status) => status switch
    {
        "in_progress" => "working",
        "completed" => "done",
        "pending" => "muted",
        _ => "attention",
    };

    public static SubagentTaskRow Row(SubagentTaskItem task)
    {
        var statusLabel = StatusLabel(task.Status);
        var owner = task.Owner is { Length: > 0 } name ? name : task.OwnerAgentId;
        var state = new List<string> { owner is { Length: > 0 } ? "Owner: " + owner : "Unowned" };
        if (task.Ready) state.Add("Ready");
        if (task.BlockedBy.Count > 0) state.Add("Blocked by " + string.Join(", ", task.BlockedBy));
        var scope = task.WriteScopes.Count > 0 ? "Write scopes: " + string.Join(", ", task.WriteScopes) : "";
        var warnings = string.Join("; ", task.WriteScopeWarnings);
        var timing = new List<string>();
        if (FormatTimestamp(task.CreatedAt) is { Length: > 0 } created) timing.Add("Created " + created);
        if (FormatTimestamp(task.UpdatedAt) is { Length: > 0 } updated) timing.Add("Updated " + updated);
        if (FormatTimestamp(task.CompletedAt) is { Length: > 0 } completed) timing.Add("Completed " + completed);
        var stateText = string.Join(" · ", state);
        var scopeText = scope;
        var timingText = string.Join(" · ", timing);
        var automation = string.Join(", ", new[]
        {
            task.Subject, statusLabel, stateText, scopeText, warnings, timingText,
        }.Where(part => part.Length > 0));
        return new(task.TaskId, task.Revision, task.Subject, task.Description, task.Status, statusLabel,
            StatusTone(task.Status), stateText, scopeText, warnings, timingText, automation);
    }

    public static SubagentTaskRow[] Rows(SubagentTaskListResponse? page) =>
        page?.Tasks.Select(Row).ToArray() ?? [];

    /// <summary>A stable local display instant; an unreadable value stays as the Host sent it.</summary>
    public static string FormatTimestamp(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        return DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsed)
            ? parsed.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)
            : raw.Trim();
    }
}
