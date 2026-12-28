using RuAgent.Harness.Core;
using RuAgent.Harness.Core.Persistence;
using RuAgent.Harness.Core.Policy;
using RuAgent.Harness.Persistence;
using RuAgent.Harness.Persistence.Subagents;
using RuAgent.Protocol.Harness;
using RuAgent.Protocol.Subagents;

namespace RuBackend.Harness.Subagents;

/// <summary>
/// Host orchestration for the shared task board. Resolves the exact live caller (root or
/// continuable child) into trusted store facts; the store enforces ownership, DAG and CAS.
/// Task state is coordination metadata only: no execution authority or apply receipt is derived
/// from it here.
/// </summary>
public sealed class SubagentTaskBoardService(IHarnessEventStore events, SqliteSubagentStore agents,
    SqliteSubagentTaskStore tasks, ITimeProvider time)
{
    public async Task<SubagentTaskView> CreateAsync(RunId callerRun, string subject, string description,
        IReadOnlyList<string>? blockedBy, IReadOnlyList<string>? writeScopes, SubagentTaskAccess? requiredAccess,
        string? idempotencyKey, CancellationToken ct)
    {
        var actor = await ResolveLiveActorAsync(callerRun, ct).ConfigureAwait(false);
        var task = await tasks.CreateAsync(actor.SessionId, actor, subject, description, blockedBy, writeScopes,
            requiredAccess, idempotencyKey, time.UtcNow, ct).ConfigureAwait(false);
        return await ViewAsync(task, ct).ConfigureAwait(false);
    }

    public async Task<SubagentTaskView?> GetAsync(RunId callerRun, string taskId, CancellationToken ct)
    {
        var actor = await ResolveLiveActorAsync(callerRun, ct).ConfigureAwait(false);
        var task = await tasks.GetAsync(actor.SessionId, taskId, ct).ConfigureAwait(false);
        return task is null ? null : await ViewAsync(task, ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<SubagentTaskView>> ListAsync(RunId callerRun, string? status, string? owner,
        bool? unowned, bool? ready, int offset, int limit, CancellationToken ct) =>
        (await ListPageAsync(callerRun, status, owner, unowned, ready, offset, limit, ct).ConfigureAwait(false)).Items;

    /// <summary>
    /// Model-facing list: returns the filtered page and the total before paging so the caller can
    /// tell when a cursor is exhausted. Arguments are validated before any list traversal, so an
    /// empty or fully filtered board still fails bad filters with the named code.
    /// </summary>
    public async Task<(IReadOnlyList<SubagentTaskView> Items, int Total)> ListPageAsync(RunId callerRun, string? status,
        string? owner, bool? unowned, bool? ready, int offset, int limit, CancellationToken ct)
    {
        if (offset < 0 || limit is < 1 or > 100) throw new HarnessStoreException("subagent_task_arguments_invalid");
        if (owner is not null && unowned is not null)
            throw new HarnessStoreException("subagent_task_arguments_invalid");
        var actor = await ResolveLiveActorAsync(callerRun, ct).ConfigureAwait(false);
        var all = await tasks.ListAsync(actor.SessionId, ct).ConfigureAwait(false);
        var views = new List<SubagentTaskView>();
        foreach (var task in all)
        {
            var view = View(task, all);
            if (status is not null && !string.Equals(view.Status, status, StringComparison.OrdinalIgnoreCase)) continue;
            if (unowned is true && view.OwnerAgentId is not null) continue;
            if (unowned is false && view.OwnerAgentId is null) continue;
            if (owner is not null)
            {
                if (view.OwnerAgentId is null) continue;
                if (!string.Equals(view.OwnerAgentId, owner, StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(view.Owner, owner, StringComparison.OrdinalIgnoreCase)) continue;
            }
            if (ready is true && !view.Ready) continue;
            if (ready is false && view.Ready) continue;
            views.Add(view);
        }
        return (views.Skip(offset).Take(limit).ToArray(), views.Count);
    }

    public async Task<SubagentTaskView> UpdateAsync(RunId callerRun, string taskId, long expectedRevision,
        SubagentTaskAction action, string? subject, string? description, IReadOnlyList<string>? blockedBy,
        IReadOnlyList<string>? writeScopes, string? owner, CancellationToken ct)
    {
        var actor = await ResolveLiveActorAsync(callerRun, ct).ConfigureAwait(false);
        SubagentTaskOwner? target = null;
        if (action == SubagentTaskAction.Reassign && owner is not null)
        {
            if (!actor.IsRoot) throw new HarnessStoreException("subagent_task_lead_required");
            target = await ResolveOwnerAsync(actor, owner, ct).ConfigureAwait(false);
        }
        var task = await tasks.UpdateAsync(actor.SessionId, actor, taskId, expectedRevision, action, subject, description,
            blockedBy, writeScopes, target, time.UtcNow, ct).ConfigureAwait(false);
        return await ViewAsync(task, ct).ConfigureAwait(false);
    }

    /// <summary>Read-only session view for the user, keyed by any root or child run in the chat.</summary>
    public Task<IReadOnlyList<SubagentTaskView>> ListForChatAsync(RunId runId, CancellationToken ct) =>
        ListForChatAsync(runId, includeDeleted: false, ct);

    /// <summary>
    /// Read-only chat view. <paramref name="includeDeleted"/> exposes tombstones for the
    /// user's explicit <c>status=deleted</c> filter; the default view lists active tasks only.
    /// </summary>
    public async Task<IReadOnlyList<SubagentTaskView>> ListForChatAsync(RunId runId, bool includeDeleted, CancellationToken ct)
    {
        var sessionId = await ResolveChatSessionAsync(runId, ct).ConfigureAwait(false);
        var all = includeDeleted
            ? await tasks.ListIncludingDeletedAsync(sessionId, ct).ConfigureAwait(false)
            : await tasks.ListAsync(sessionId, ct).ConfigureAwait(false);
        return all.Select(task => View(task, all)).ToArray();
    }

    private async Task<SubagentTaskOwner> ResolveOwnerAsync(SubagentTaskActor actor, string owner, CancellationToken ct)
    {
        if (string.Equals(owner, "lead", StringComparison.OrdinalIgnoreCase))
            return new SubagentTaskOwner("lead", "lead", "lead", actor.IsRoot ? actor.CanWriteWorkspace : true);
        var target = await agents.FindVisibleAsync(new RunId(actor.RunId), owner, ct).ConfigureAwait(false)
            ?? throw new HarnessStoreException("subagent_task_member_not_found");
        if (target.Canceled) throw new HarnessStoreException("subagent_task_member_not_found");
        return new SubagentTaskOwner(target.AgentId, target.RootRunId.Value, target.Name ?? target.AgentId, target.Role == SubagentRole.Coding);
    }

    private async Task<SubagentTaskActor> ResolveLiveActorAsync(RunId runId, CancellationToken ct)
    {
        var run = await events.GetRunAsync(runId, ct).ConfigureAwait(false)
            ?? throw new HarnessStoreException("subagent_task_root_inactive");
        if (run.State.IsTerminal()) throw new HarnessStoreException("subagent_task_root_inactive");
        var owner = await agents.FindOwnerAsync(run.SessionId, ct).ConfigureAwait(false);
        if (owner is not null)
        {
            var latest = await agents.GetLatestAttemptAsync(owner.RootRunId, owner.AgentId, ct).ConfigureAwait(false);
            if (owner.Canceled || latest?.Run.RunId != runId) throw new HarnessStoreException("subagent_task_unauthorized");
            var root = await events.GetRunAsync(owner.RootRunId, ct).ConfigureAwait(false)
                ?? throw new HarnessStoreException("subagent_task_root_inactive");
            return new(owner.AgentId, runId.Value, owner.RootRunId.Value, root.SessionId.Value, owner.Name ?? owner.AgentId,
                IsRoot: false, CanWriteWorkspace: owner.Role == SubagentRole.Coding);
        }
        if (await agents.IsInternalSessionAsync(run.SessionId, ct).ConfigureAwait(false))
            throw new HarnessStoreException("subagent_task_unauthorized");
        return new("lead", runId.Value, "lead", run.SessionId.Value, "lead", IsRoot: true,
            CanWriteWorkspace: run.Preset != AgentPermissionPreset.Plan);
    }

    private async Task<string> ResolveChatSessionAsync(RunId runId, CancellationToken ct)
    {
        var run = await events.GetRunAsync(runId, ct).ConfigureAwait(false)
            ?? throw new HarnessStoreException("subagent_task_root_inactive");
        var owner = await agents.FindOwnerAsync(run.SessionId, ct).ConfigureAwait(false);
        if (owner is null) return run.SessionId.Value;
        var root = await events.GetRunAsync(owner.RootRunId, ct).ConfigureAwait(false)
            ?? throw new HarnessStoreException("subagent_task_root_inactive");
        return root.SessionId.Value;
    }

    private async Task<SubagentTaskView> ViewAsync(SubagentTaskRecord task, CancellationToken ct)
    {
        var all = await tasks.ListAsync(task.SessionId, ct).ConfigureAwait(false);
        return View(task, all);
    }

    private static SubagentTaskView View(SubagentTaskRecord task, IReadOnlyList<SubagentTaskRecord> all)
    {
        var warnings = SubagentTaskRules.OverlapWarnings(task, all);
        return new(task.TaskId, task.Revision, task.Subject, task.Description, StatusName(task.Status),
            task.OwnerName ?? task.OwnerAgentId, task.OwnerAgentId, task.BlockedBy, task.WriteScopes,
            task.RequiredAccess == SubagentTaskAccess.WorkspaceWrite ? "workspace_write" : "any",
            SubagentTaskRules.IsReady(task, all), warnings,
            task.CreatedAt.ToUniversalTime().ToString("O"), task.UpdatedAt.ToUniversalTime().ToString("O"),
            task.CompletedAt?.ToUniversalTime().ToString("O"));
    }

    internal static string StatusName(SubagentTaskStatus status) => status switch
    {
        SubagentTaskStatus.Pending => "pending",
        SubagentTaskStatus.InProgress => "in_progress",
        SubagentTaskStatus.Completed => "completed",
        SubagentTaskStatus.Deleted => "deleted",
        _ => "unknown",
    };
}
