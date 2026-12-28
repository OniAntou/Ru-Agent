using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace RuAgent.Protocol.Subagents;

/// <summary>Level-2 shared task board: coordination metadata, never execution authority or verification evidence.</summary>
public enum SubagentTaskStatus { Pending = 0, InProgress = 1, Completed = 2, Deleted = 3 }

public enum SubagentTaskAccess { Any = 0, WorkspaceWrite = 1 }

public enum SubagentTaskAction { Claim, Release, Edit, SetDependencies, Complete, Reopen, Reassign, Delete }

public sealed record SubagentTaskRecord(
    string SessionId, string TaskId, long TaskNumber, long Revision, string Subject, string Description,
    SubagentTaskStatus Status, string? OwnerAgentId, string? OwnerRootRunId, string? OwnerName,
    IReadOnlyList<string> BlockedBy, IReadOnlyList<string> WriteScopes, SubagentTaskAccess RequiredAccess,
    string? CreatedByAgentId, string? CreatedByRootRunId, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt,
    DateTimeOffset? CompletedAt);

/// <summary>Trusted Host-resolved caller identity. The store enforces owner/Lead rules from these facts.</summary>
public sealed record SubagentTaskActor(string AgentId, string RunId, string RootRunId, string SessionId,
    string Name, bool IsRoot, bool CanWriteWorkspace);

/// <summary>Trusted Host-resolved assignee for a root-only reassignment.</summary>
public sealed record SubagentTaskOwner(string AgentId, string RootRunId, string Name, bool CanWriteWorkspace);

/// <summary>Bounded model/host view of one task, including derived readiness and advisory overlap warnings.</summary>
public sealed record SubagentTaskView(string TaskId, long Revision, string Subject, string Description, string Status,
    string? Owner, string? OwnerAgentId, IReadOnlyList<string> BlockedBy, IReadOnlyList<string> WriteScopes,
    string RequiredAccess, bool Ready, IReadOnlyList<string> WriteScopeWarnings, string CreatedAt, string UpdatedAt,
    string? CompletedAt);

public sealed class SubagentTaskException(string code) : Exception(code)
{
    public string Code { get; } = code;
}

public static class SubagentTaskLimits
{
    public const int MaxTasksPerSession = 256;
    public const int MaxSubjectChars = 200;
    public const int MaxDescriptionChars = 16_384;
    public const int MaxDependencies = 64;
    public const int MaxWriteScopes = 64;
    public const int MaxScopeChars = 256;
    public const int MaxIdempotencyKeyChars = 128;
    public const string Prefix = "team_task_";
    public const string CreateTool = "team_task_create";
    public const string ListTool = "team_task_list";
    public const string GetTool = "team_task_get";
    public const string UpdateTool = "team_task_update";
}

public static class SubagentTaskRules
{
    private static readonly char[] PathSeparators = ['/', '\\'];

    public static bool IsValidTaskId(string? id) =>
        id is { Length: >= 6 and <= 24 } && id.StartsWith("task-", StringComparison.Ordinal)
        && long.TryParse(id.AsSpan(5), System.Globalization.NumberStyles.None,
            System.Globalization.CultureInfo.InvariantCulture, out var number) && number > 0 && number <= int.MaxValue;

    /// <summary>Workspace-relative advisory path prefix, normalized to forward slashes without ./ or trailing /.</summary>
    public static string? NormalizeWriteScope(string? scope)
    {
        if (string.IsNullOrWhiteSpace(scope)) return null;
        var value = scope.Trim().Replace('\\', '/');
        if (value.Length > SubagentTaskLimits.MaxScopeChars) return null;
        while (value.StartsWith("./", StringComparison.Ordinal)) value = value[2..];
        value = value.TrimEnd('/');
        if (value.Length == 0 || value.Contains(':')) return null;
        if (value.StartsWith('/') || value.StartsWith('~')) return null;
        var segments = value.Split('/');
        if (segments.Any(segment => segment.Length == 0 || segment is "." or ".."
            || segment.Any(char.IsControl) || segment.EndsWith(' ') || segment.EndsWith('.'))) return null;
        return value;
    }

    public static IReadOnlyList<string> NormalizeWriteScopes(IEnumerable<string>? scopes)
    {
        if (scopes is null) return [];
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in scopes)
        {
            var normalized = NormalizeWriteScope(raw) ?? throw new SubagentTaskException("subagent_task_invalid_write_scope");
            if (seen.Add(normalized)) result.Add(normalized);
            if (result.Count > SubagentTaskLimits.MaxWriteScopes) throw new SubagentTaskException("subagent_task_invalid_write_scope");
        }
        return result.AsReadOnly();
    }

    public static bool ScopesOverlap(string left, string right) =>
        string.Equals(left, right, StringComparison.OrdinalIgnoreCase)
        || left.StartsWith(right + "/", StringComparison.OrdinalIgnoreCase)
        || right.StartsWith(left + "/", StringComparison.OrdinalIgnoreCase);

    public static IReadOnlyList<string> OverlapWarnings(SubagentTaskRecord task, IReadOnlyList<SubagentTaskRecord> all)
    {
        if (task.Status is not (SubagentTaskStatus.Pending or SubagentTaskStatus.InProgress) || task.WriteScopes.Count == 0) return [];
        var warnings = new List<string>();
        foreach (var other in all)
        {
            if (other.SessionId != task.SessionId || other.TaskId == task.TaskId || other.Status != SubagentTaskStatus.InProgress) continue;
            if (task.WriteScopes.Any(scope => other.WriteScopes.Any(otherScope => ScopesOverlap(scope, otherScope))))
                warnings.Add("write scopes overlap with " + other.TaskId);
        }
        return warnings.AsReadOnly();
    }

    public static IReadOnlyList<string> NormalizeDependencies(IEnumerable<string>? ids)
    {
        if (ids is null) return [];
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in ids)
        {
            if (!IsValidTaskId(id) || !seen.Add(id)) throw new SubagentTaskException("subagent_task_invalid_dependency");
            result.Add(id);
            if (result.Count > SubagentTaskLimits.MaxDependencies) throw new SubagentTaskException("subagent_task_invalid_dependency");
        }
        return result.AsReadOnly();
    }

    /// <summary>Validates blockers and the complete active task graph, including a proposed replacement.</summary>
    public static void ValidateGraph(IReadOnlyList<SubagentTaskRecord> tasks, string taskId, IReadOnlyList<string> proposedBlockers,
        bool requireBlockersCompletedForClaim = false)
    {
        var active = tasks.Where(t => t.Status != SubagentTaskStatus.Deleted).ToDictionary(t => t.TaskId, StringComparer.Ordinal);
        if (requireBlockersCompletedForClaim)
        {
            foreach (var blocker in proposedBlockers)
                if (!active.TryGetValue(blocker, out var target) || target.Status != SubagentTaskStatus.Completed)
                    throw new SubagentTaskException("subagent_task_blocked");
        }
        var edges = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        foreach (var task in active.Values)
            edges[task.TaskId] = task.TaskId == taskId ? proposedBlockers : task.BlockedBy;
        if (active.ContainsKey(taskId)) edges[taskId] = proposedBlockers;
        else if (proposedBlockers.Count > 0)
        {
            foreach (var blocker in proposedBlockers)
                if (!active.ContainsKey(blocker)) throw new SubagentTaskException("subagent_task_invalid_dependency");
            edges[taskId] = proposedBlockers;
        }
        foreach (var blockers in edges.Values)
            foreach (var blocker in blockers)
                if (!edges.ContainsKey(blocker))
                    throw new SubagentTaskException("subagent_task_invalid_dependency");
        var visiting = new HashSet<string>(StringComparer.Ordinal);
        var visited = new HashSet<string>(StringComparer.Ordinal);
        bool Visit(string id)
        {
            if (visited.Contains(id)) return true;
            if (!visiting.Add(id)) return false;
            if (edges.TryGetValue(id, out var blockers))
                foreach (var blocker in blockers)
                    if (!Visit(blocker)) return false;
            visiting.Remove(id);
            visited.Add(id);
            return true;
        }
        foreach (var id in edges.Keys)
            if (!Visit(id)) throw new SubagentTaskException("subagent_task_dependency_cycle");
    }

    public static bool IsReady(SubagentTaskRecord task, IReadOnlyList<SubagentTaskRecord> all)
    {
        if (task.Status != SubagentTaskStatus.Pending) return false;
        var completed = all.Where(t => t.Status == SubagentTaskStatus.Completed).Select(t => t.TaskId).ToHashSet(StringComparer.Ordinal);
        return task.BlockedBy.All(completed.Contains);
    }

    public static string RequestHash(string subject, string description, IReadOnlyList<string> blockedBy,
        IReadOnlyList<string> writeScopes, SubagentTaskAccess requiredAccess)
    {
        var json = JsonSerializer.SerializeToUtf8Bytes(new { subject, description, blocked_by = blockedBy,
            write_scopes = writeScopes, required_access = (int)requiredAccess });
        return Convert.ToHexString(SHA256.HashData(json)).ToLowerInvariant();
    }
}
