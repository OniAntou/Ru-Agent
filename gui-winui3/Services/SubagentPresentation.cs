using System.ComponentModel;
using System.Globalization;
using RuAgent.Protocol.Subagents;

namespace RuApp.Services;

public enum SubagentGroup { Working, Attention, Finished }
public sealed record SubagentRow(string AgentId, string Role, string Title, string RoleLabel,
    string Status, SubagentGroup Group, string Tone) : INotifyPropertyChanged
{
    private string _meta = "";
    private string _elapsed = "";
    private string _counts = "";
    public string AgentId { get; } = AgentId;
    public string Role { get; } = Role;
    public string Title { get; } = Title;
    public string RoleLabel { get; } = RoleLabel;
    public string Status { get; } = Status;
    public SubagentGroup Group { get; } = Group;
    public string Tone { get; } = Tone;
    /// <summary>
    /// Elapsed time, steps and tokens. Mutable so a ticking duration updates the bound
    /// row in place instead of replacing the list item (which would drop keyboard focus).
    /// </summary>
    public string Meta
    {
        get => _meta;
        set
        {
            if (_meta == value) return;
            _meta = value;
            PropertyChanged?.Invoke(this, new(nameof(Meta)));
            PropertyChanged?.Invoke(this, new(nameof(AutomationLabel)));
        }
    }
    /// <summary>The row's top-right duration.</summary>
    public string Elapsed
    {
        get => _elapsed;
        set { if (_elapsed != value) { _elapsed = value; PropertyChanged?.Invoke(this, new(nameof(Elapsed))); } }
    }
    /// <summary>Steps and tokens, without the duration.</summary>
    public string Counts
    {
        get => _counts;
        set
        {
            if (_counts == value) return;
            _counts = value;
            PropertyChanged?.Invoke(this, new(nameof(Counts)));
            PropertyChanged?.Invoke(this, new(nameof(Detail)));
        }
    }
    /// <summary>The word that leads the second line; empty when the section already says it.</summary>
    public string Highlight => Status is "Done" or "Working" ? "" : Status;
    public string HighlightTone => Group == SubagentGroup.Attention ? "attention" : "muted";
    /// <summary>The rest of the second line, after <see cref="Highlight"/>.</summary>
    public string Detail => (Highlight.Length > 0 ? " · " : "") + RoleLabel + (Counts.Length > 0 ? " · " + Counts : "");
    /// <summary>
    /// The pending approval's tool id and a bounded arguments preview; empty when none is
    /// pending. Read-only: the row offers no approve, send or apply control.
    /// </summary>
    public string Approval { get; set; } = "";
    public bool HasApproval => Approval.Length > 0;
    /// <summary>Segoe Fluent state mark. A stopped child must not read as done.</summary>
    public string StateGlyph => Group switch
    {
        SubagentGroup.Working => "\uF16A",
        SubagentGroup.Attention => "\uE783",
        _ => Status == "Done" ? "\uE73E" : "\uE738",
    };
    public string StateTone => Tone == "done" ? "muted" : Tone;
    /// <summary>The summary card draws a spinner for working rows and <see cref="StateGlyph"/> for the rest.</summary>
    public bool IsWorking => Group == SubagentGroup.Working;
    public bool ShowStateGlyph => !IsWorking;
    /// <summary>Takes the other row's ticking values without replacing this one.</summary>
    public void Refresh(SubagentRow other) { Elapsed = other.Elapsed; Counts = other.Counts; Meta = other.Meta; }
    public string AutomationLabel => string.Join(", ", new[] { Title, RoleLabel, Status,
        Approval.Length > 0 ? Approval : null, Meta.Length > 0 ? Meta : null }.Where(part => part is not null));
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Everything but <see cref="Meta"/>; record equality would also compare subscribers.</summary>
    public bool SameState(SubagentRow other) => AgentId == other.AgentId && Role == other.Role && Title == other.Title
        && RoleLabel == other.RoleLabel && Status == other.Status && Group == other.Group && Tone == other.Tone
        && Approval == other.Approval;
}

/// <summary>Presentation truth, independent of controls and API transport.</summary>
public static class SubagentPresentation
{
    public const int MaxPreviewBytes = 256 * 1024;
    /// <summary>How much of a pending approval's arguments the read-only row and detail show.</summary>
    public const int MaxApprovalPreviewCharacters = 200;

    /// <summary>Refresh cadence while children are admitted, collecting or preparing.</summary>
    public static readonly TimeSpan ActiveRefresh = TimeSpan.FromSeconds(2);
    /// <summary>Fallback cadence while the root can still delegate; change hints refresh sooner.</summary>
    public static readonly TimeSpan IdleRefresh = TimeSpan.FromSeconds(10);

    /// <summary>
    /// How soon to read the snapshot again, or null once nothing can change: the root has
    /// completed, failed or been cancelled and every child's last attempt has too, with its
    /// result published. An interrupted run can be recovered under the same id, and a
    /// failed or cancelled attempt's result is published on a later Host tick, so neither
    /// counts as settled.
    /// </summary>
    public static TimeSpan? RefreshInterval(SubagentListResponse? snapshot)
    {
        if (snapshot is null) return ActiveRefresh;
        if (snapshot.Preparations.Count > 0 || snapshot.Agents.Any(agent => Row(agent).Group == SubagentGroup.Working))
            return ActiveRefresh;
        // A queued follow-up starts a continuation on a later runtime tick even when the root
        // and every attempt look settled (for example a detached child after the main run
        // ended), so keep polling until the message is consumed or fails.
        if (snapshot.Agents.Any(agent => agent.Messages is { Pending: > 0 }))
            return ActiveRefresh;
        var settled = snapshot.UnavailableAttempts == 0 && IsFinal(snapshot.RootStatus) && snapshot.Agents.All(agent =>
            agent.Attempts.LastOrDefault() is { } attempt && IsFinal(attempt.Status)
            && agent.Results.Any(result => result.RunId == attempt.RunId));
        return settled ? null : IdleRefresh;
    }

    private static bool IsFinal(string status) => status is "completed" or "failed" or "cancelled";

    /// <param name="now">The observer's clock for a still-running attempt; omit for a stable row.</param>
    public static SubagentRow Row(SubagentSummary agent, DateTimeOffset? now = null)
    {
        var attempt = agent.Attempts.LastOrDefault();
        var result = agent.Results.LastOrDefault(r => r.RunId == attempt?.RunId);
        var (group, status, tone) = attempt?.Status switch
        {
            null => (SubagentGroup.Attention, "Status unavailable", "attention"),
            _ when agent.Canceled && !SubagentTreeModel.IsTerminal(attempt.Status) => (SubagentGroup.Working, "Stopping", "muted"),
            "created" => (SubagentGroup.Working, "Queued", "working"),
            "running" => (SubagentGroup.Working, "Working", "working"),
            "completed" when result is null => (SubagentGroup.Working, "Collecting result", "working"),
            "completed" when result!.Code is not null || result.Status != "completed" => (SubagentGroup.Attention, "Result unavailable", "attention"),
            "completed" => (SubagentGroup.Finished, "Done", "done"),
            "cancelled" => (SubagentGroup.Finished, "Stopped", "muted"),
            "failed" => (SubagentGroup.Attention, "Failed", "attention"),
            "interrupted" => (SubagentGroup.Attention, "Interrupted", "attention"),
            "waiting_approval" or "waiting_user" or "waiting_input" or "waiting_workspace_trust" => (SubagentGroup.Attention, "Waiting on main agent", "attention"),
            "waiting_history" or "waiting_history_user" or "waiting_history_final" => (SubagentGroup.Working, "Saving history", "working"),
            "waiting_subagents" => (SubagentGroup.Attention, "Waiting on delegated work", "attention"),
            _ => (SubagentGroup.Attention, "Status unavailable", "attention"),
        };
        // One general subagent; only a Plan-preset (read-only) child says so.
        var role = agent.Role == "coding" ? "Subagent" : "Subagent · read-only";
        var label = string.IsNullOrWhiteSpace(agent.Profile) ? role : $"{role} ({agent.Profile})";
        if (WorkspaceLabel(agent) is { Length: > 0 } workspace) label += " · " + workspace.ToLowerInvariant();
        // Every new child is detached (ADR 0045), so that is not worth a label.
        var observed = group == SubagentGroup.Working ? now : null;
        return new(agent.AgentId, agent.Role, Title(agent.Task, role), label, status, group, tone)
        {
            Elapsed = attempt is not null && Elapsed(attempt, observed) is { } elapsed ? Duration(elapsed) : "",
            Counts = Counts(attempt),
            Meta = Meta(attempt, observed),
            Approval = ApprovalDetail(attempt?.Approval) ?? "",
        };
    }

    /// <summary>"4m 12s · 12 steps · 34.5k tokens"; each part only when the contract supplies it.</summary>
    public static string Meta(SubagentAttemptSummary? attempt, DateTimeOffset? now)
    {
        if (attempt is null) return "";
        var duration = Elapsed(attempt, now) is { } elapsed ? Duration(elapsed) : "";
        return string.Join(" · ", new[] { duration, Counts(attempt) }.Where(part => part.Length > 0));
    }

    private static string Counts(SubagentAttemptSummary? attempt)
    {
        if (attempt is null) return "";
        var parts = new List<string>();
        if (attempt.Usage is { ModelSteps: > 0 } usage) parts.Add(usage.ModelSteps == 1 ? "1 step" : $"{usage.ModelSteps:N0} steps");
        if (attempt.Usage?.TotalTokens is > 0 and var tokens) parts.Add(CompactTokens(tokens) + " tokens");
        return string.Join(" · ", parts);
    }

    /// <summary>Admission to end; for a live attempt, admission (or creation while queued) to now.</summary>
    public static TimeSpan? Elapsed(SubagentAttemptSummary attempt, DateTimeOffset? now)
    {
        if ((attempt.AdmittedAt ?? attempt.CreatedAt) is not { } start) return null;
        if ((attempt.EndedAt ?? now) is not { } end || end < start) return null;
        return end - start;
    }

    public static string Duration(TimeSpan elapsed)
    {
        var seconds = (long)elapsed.TotalSeconds;
        if (seconds < 60) return $"{seconds}s";
        if (seconds < 3600) return $"{seconds / 60}m {seconds % 60:00}s";
        return $"{seconds / 3600}h {seconds % 3600 / 60:00}m";
    }

    private static string CompactTokens(long tokens) => tokens < 1000
        ? tokens.ToString(CultureInfo.InvariantCulture)
        : tokens < 1_000_000
            ? (tokens / 1000d).ToString("0.#", CultureInfo.InvariantCulture) + "k"
            : (tokens / 1_000_000d).ToString("0.##", CultureInfo.InvariantCulture) + "M";

    public static string Title(string? task, string role)
    {
        if (string.IsNullOrWhiteSpace(task)) return role + " task";
        var line = task.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)[0].Trim();
        var sentence = line.IndexOf(". ", StringComparison.Ordinal);
        if (sentence > 0) line = line[..(sentence + 1)];
        var elements = StringInfo.ParseCombiningCharacters(line);
        return elements.Length <= 76 ? line : line[..elements[76]].TrimEnd() + "…";
    }

    /// <summary>
    /// The tool id and a bounded arguments preview for an approval a child is waiting on; null
    /// when the attempt has none pending. Display only: never an approval action or authority.
    /// </summary>
    public static string? ApprovalDetail(SubagentApprovalSummary? approval)
    {
        if (approval is null) return null;
        var preview = approval.ArgumentsTruncated ? "details too large to preview" : PreviewArguments(approval.Arguments);
        return preview.Length == 0 ? approval.ToolId : $"{approval.ToolId}: {preview}";
    }

    /// <summary>
    /// The read-only sentence shown when a child is Waiting on main agent because a tool call
    /// needs the main agent's approval. Null when no approval cause is carried.
    /// </summary>
    public static string? ApprovalCause(SubagentSummary agent) =>
        ApprovalDetail(agent.Attempts.LastOrDefault()?.Approval) is { } detail
            ? $"Waiting for the main agent to approve {detail}"
            : null;

    /// <summary>
    /// "Shared workspace" when the child works directly in the parent checkout; empty for a
    /// private copy or an older Host that sends no workspace. Display only, never authority.
    /// </summary>
    public static string WorkspaceLabel(SubagentSummary agent) =>
        string.Equals(agent.Workspace, "shared", StringComparison.OrdinalIgnoreCase) ? "Shared workspace" : "";

    private static string PreviewArguments(System.Text.Json.JsonElement arguments)
    {
        var raw = arguments.ValueKind switch
        {
            System.Text.Json.JsonValueKind.Undefined or System.Text.Json.JsonValueKind.Null => "",
            System.Text.Json.JsonValueKind.String => arguments.GetString() ?? "",
            _ => arguments.GetRawText(),
        };
        var text = string.Join(" ", raw.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        var elements = StringInfo.ParseCombiningCharacters(text);
        return elements.Length <= MaxApprovalPreviewCharacters
            ? text
            : text[..elements[MaxApprovalPreviewCharacters]].TrimEnd() + "…";
    }

    /// <summary>The summary card's rows: what needs attention first, then working, then finished.</summary>
    public static SubagentRow[] CardRows(SubagentListResponse? snapshot) => snapshot?.Agents
        .Select(agent => Row(agent))
        .OrderBy(row => row.Group switch { SubagentGroup.Attention => 0, SubagentGroup.Working => 1, _ => 2 })
        .ToArray() ?? [];

    /// <summary>
    /// Whether the user's Stop applies: the child is queued or working and not already
    /// cancelled. A finished, failed or stopped child has nothing to stop, and one whose run
    /// already completed is only collecting its result.
    /// </summary>
    public static bool CanStop(SubagentSummary agent) =>
        !agent.Canceled && Row(agent) is { Group: SubagentGroup.Working, Status: not "Collecting result" };

    /// <summary>
    /// Whether the user's soft Interrupt turn applies: the same live window as the terminal
    /// Stop, but it only ends the current attempt so a follow-up can continue the child.
    /// </summary>
    public static bool CanInterrupt(SubagentSummary agent) => CanStop(agent);

    /// <summary>
    /// A terminal latest attempt that already used the last allowed attempt: no follow-up could
    /// be scheduled, so the Host refuses one with <c>subagent_attempt_limit</c>.
    /// </summary>
    public static bool FollowUpExhausted(SubagentSummary agent) =>
        agent.Attempts.LastOrDefault() is { } latest
        && SubagentTreeModel.IsTerminal(latest.Status)
        && latest.AttemptNumber >= SubagentLimits.MaxAttempts;

    /// <summary>
    /// Whether a user follow-up could still be accepted for this child. Mirrors the Host's
    /// fail-fast rules so the composer explains a refusal before sending: a stopped child or a
    /// cancelled main run never revives, an ended non-detached child's family is closed, and a
    /// child whose final attempt already ended has nothing left to continue.
    /// </summary>
    public static bool CanFollowUp(SubagentSummary agent, string? rootStatus)
    {
        if (rootStatus == "cancelled") return false;
        if (rootStatus is ("completed" or "failed" or "interrupted") && !agent.Detached) return false;
        return !agent.Canceled && !FollowUpExhausted(agent);
    }

    /// <summary>The follow-up box's placeholder: why the child takes no message, or its prompt.</summary>
    public static string FollowUpPlaceholder(SubagentSummary agent, string? rootStatus)
    {
        if (rootStatus == "cancelled") return "The main run was cancelled; this subagent can't continue.";
        if (rootStatus is ("completed" or "failed" or "interrupted") && !agent.Detached)
            return "The main run has ended; this subagent can't continue.";
        if (agent.Canceled) return "This subagent was stopped and can't be continued.";
        if (FollowUpExhausted(agent)) return "This subagent has used all of its runs.";
        return "Send a follow-up to this subagent";
    }

    /// <summary>A sentence for a follow-up the Host refused, keeping the named refusal visible.</summary>
    public static string FollowUpFailure(string? code) => code switch
    {
        "subagent_attempt_limit" => "This subagent has no runs left.",
        "subagent_canceled" => "This subagent was stopped and can't be continued.",
        "subagent_root_inactive" => "The main run has ended; this subagent can't continue.",
        "subagent_message_queue_full" => "This subagent already has as many queued follow-ups as it can hold.",
        "subagent_message_invalid" => "That follow-up couldn't be sent. Write a shorter message.",
        "subagent_not_found" => "This subagent is no longer listed.",
        "request_too_large" => "That follow-up is too large to send.",
        _ => "Couldn't send the follow-up. Try again.",
    };

    /// <summary>A sentence for an interrupt the Host refused; terminal cancel stays a separate action.</summary>
    public static string InterruptFailure(string? code) => code switch
    {
        "subagent_canceled" => "This subagent was stopped and can't be interrupted.",
        "subagent_root_inactive" => "The main run has ended; this subagent can't be interrupted.",
        "subagent_not_found" => "This subagent is no longer listed.",
        "subagent_interrupt_conflict" or "subagent_interrupt_incomplete" => "Couldn't interrupt the turn. Try again.",
        _ => "Couldn't interrupt the turn. Try again.",
    };

    public static string Usage(SubagentUsageSummary? usage) => usage?.TotalTokens is { } tokens
        ? $"{tokens:N0} tokens reported" + (usage.IsComplete ? "" : " · incomplete")
        : "Token usage unavailable";

    /// <summary>
    /// What the rows cannot say for themselves; empty when there is nothing to add. Names how
    /// many children need attention, then any refresh, preparation or load trouble. Carries no
    /// total or running count; the summary card and narrow-window peek share this notice.
    /// </summary>
    public static string ObserverNotice(SubagentListResponse? snapshot, bool refreshFailed)
    {
        var parts = new List<string>();
        if (snapshot is not null)
        {
            var attention = snapshot.Agents.Count(agent => Row(agent).Group == SubagentGroup.Attention);
            if (attention == 1) parts.Add("1 needs attention");
            else if (attention > 1) parts.Add($"{attention} need attention");
        }
        if (refreshFailed) parts.Add("Couldn't refresh");
        if (snapshot?.Preparations.Count is > 0) parts.Add("Preparing…");
        if (snapshot?.UnavailableAttempts is > 0) parts.Add("Some subagents couldn't be loaded");
        return string.Join(" · ", parts);
    }
}
