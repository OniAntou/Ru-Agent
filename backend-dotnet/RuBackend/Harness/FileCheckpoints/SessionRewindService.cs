using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using RuAgent.Broker.Tools.Files;
using RuAgent.Harness.Core;
using RuAgent.Harness.Persistence;
using RuAgent.Harness.Persistence.FileCheckpoints;
using RuBackend.Business.Sessions;

namespace RuBackend.Harness.FileCheckpoints;

/// <summary>One file a rewind would restore, restored, or left alone.</summary>
public sealed record SessionRewindFile(
    [property: JsonPropertyName("path")] string? Path,
    [property: JsonPropertyName("action")] string Action,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("code")] string? Code = null)
{
    /// <summary>The file is put back to its earlier content.</summary>
    public const string RestoreAction = "restore";

    /// <summary>The agent created the file; restoring deletes it.</summary>
    public const string DeleteAction = "delete";

    /// <summary>The agent deleted the file; restoring creates it again.</summary>
    public const string RecreateAction = "recreate";

    /// <summary>Preview: the file would be restored.</summary>
    public const string Ready = "ready";

    public const string Restored = "restored";
    public const string AlreadyRestored = "already_restored";
    public const string Skipped = "skipped";
}

/// <summary>The file side of a rewind: its preview, or what a rewind did.</summary>
public sealed record SessionRewindFiles(
    [property: JsonPropertyName("files")] IReadOnlyList<SessionRewindFile> Files,
    [property: JsonPropertyName("outside_workspace_count")] int OutsideWorkspaceCount,
    [property: JsonPropertyName("incomplete")] bool Incomplete,
    [property: JsonPropertyName("run_active")] bool RunActive);

public enum SessionRewindStatus
{
    Ok,
    SessionNotFound,
    RunActive,
    Failed,
}

public sealed record SessionRewindOutcome(
    SessionRewindStatus Status,
    SessionDocument? Session = null,
    SessionRewindFiles? Files = null,
    string? Code = null);

/// <summary>
/// Rewinds a session's chat and, on request, the files its rewound root runs changed (ADR 0059).
/// The chat is rewound first, so a failure leaves both untouched; the files then go back through
/// the Broker's hash-checked restore, and a file anything else changed since is left alone and
/// reported. The checkpoints of the rewound runs are dropped afterwards, so a later rewind never
/// replays them against files they no longer describe.
/// </summary>
public sealed class SessionRewindService
{
    private readonly ISessionStore _sessions;
    private readonly SqliteFileCheckpointStore _checkpoints;
    private readonly IWorkspaceJournalProtector _protector;
    private readonly Func<string, CancellationToken, Task<string?>> _workspaceRoot;
    private readonly ILogger _logger;

    public SessionRewindService(
        ISessionStore sessions,
        SqliteFileCheckpointStore checkpoints,
        IWorkspaceJournalProtector protector,
        Func<string, CancellationToken, Task<string?>> workspaceRoot,
        ILogger<SessionRewindService> logger)
    {
        _sessions = sessions ?? throw new ArgumentNullException(nameof(sessions));
        _checkpoints = checkpoints ?? throw new ArgumentNullException(nameof(checkpoints));
        _protector = protector ?? throw new ArgumentNullException(nameof(protector));
        _workspaceRoot = workspaceRoot ?? throw new ArgumentNullException(nameof(workspaceRoot));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <summary>What a rewind to <paramref name="toMessageIndex"/> would do to the files.</summary>
    public async Task<SessionRewindOutcome> PreviewAsync(string sessionId, int toMessageIndex, CancellationToken cancellationToken)
    {
        var plan = await PlanAsync(sessionId, toMessageIndex, cancellationToken).ConfigureAwait(false);
        if (plan is null) return new(SessionRewindStatus.SessionNotFound);
        var files = new List<SessionRewindFile>(plan.Items.Count);
        foreach (var item in plan.Items)
        {
            if (item.SkipCode is { } code)
            {
                files.Add(new(item.Path, item.Action, SessionRewindFile.Skipped, code));
                continue;
            }

            var state = FileCheckpointRestorer.Inspect(item.Root!, item.Path!, item.ExpectedCurrent, item.Target);
            files.Add(Describe(item, state, preview: true));
        }

        return new(SessionRewindStatus.Ok, Files: new(files, plan.OutsideWorkspaceCount, plan.Incomplete, plan.RunActive));
    }

    /// <summary>Rewinds the chat and, when <paramref name="restoreFiles"/> is set, the files.</summary>
    public async Task<SessionRewindOutcome> RewindAsync(
        string sessionId,
        int toMessageIndex,
        bool restoreFiles,
        CancellationToken cancellationToken)
    {
        if (!restoreFiles)
        {
            var rewound = await _sessions.RewindAsync(sessionId, toMessageIndex, cancellationToken).ConfigureAwait(false);
            return rewound is null ? new(SessionRewindStatus.SessionNotFound) : new(SessionRewindStatus.Ok, rewound);
        }

        var plan = await PlanAsync(sessionId, toMessageIndex, cancellationToken).ConfigureAwait(false);
        if (plan is null) return new(SessionRewindStatus.SessionNotFound);
        // A working run would race the restore for the same files; it must end first.
        if (plan.RunActive) return new(SessionRewindStatus.RunActive, Code: "session_run_active");

        var session = await _sessions.RewindAsync(sessionId, toMessageIndex, cancellationToken).ConfigureAwait(false);
        if (session is null) return new(SessionRewindStatus.SessionNotFound);

        // The chat is already rewound: every file is attempted and reported, whatever the token says.
        var files = new List<SessionRewindFile>(plan.Items.Count);
        foreach (var item in plan.Items)
        {
            files.Add(await RestoreAsync(item, CancellationToken.None).ConfigureAwait(false));
        }

        try
        {
            await _checkpoints.DeleteForRunsAsync(plan.UndoneRunIds, CancellationToken.None).ConfigureAwait(false);
        }
        catch (HarnessStoreException error)
        {
            _logger.LogWarning(error, "Rewound runs kept their file checkpoints for session {SessionId}", sessionId);
        }

        return new(SessionRewindStatus.Ok, session, new(files, plan.OutsideWorkspaceCount, plan.Incomplete, RunActive: false));
    }

    private async Task<SessionRewindFile> RestoreAsync(PlannedFile item, CancellationToken cancellationToken)
    {
        if (item.SkipCode is { } code) return new(item.Path, item.Action, SessionRewindFile.Skipped, code);
        byte[]? content = null;
        try
        {
            if (item.Content is { } encrypted)
            {
                content = (await _protector.DecryptAsync(new WorkspaceId(item.WorkspaceId), item.ContentRunId,
                    item.Path!, encrypted, cancellationToken).ConfigureAwait(false)).ToArray();
            }

            var state = FileCheckpointRestorer.Restore(item.Root!, item.Path!, item.ExpectedCurrent, item.Target, content);
            return Describe(item, state, preview: false);
        }
        catch (HarnessStoreException error)
        {
            _logger.LogWarning(error, "A file checkpoint could not be read for a rewind");
            return new(item.Path, item.Action, SessionRewindFile.Skipped, "checkpoint_unreadable");
        }
        finally
        {
            if (content is not null) Array.Clear(content);
        }
    }

    private static SessionRewindFile Describe(PlannedFile item, FileCheckpointRestoreResult state, bool preview) =>
        state.Status switch
        {
            FileCheckpointRestoreResult.Restored => new(item.Path, item.Action,
                preview ? SessionRewindFile.Ready : SessionRewindFile.Restored),
            FileCheckpointRestoreResult.AlreadyRestored => new(item.Path, item.Action, SessionRewindFile.AlreadyRestored),
            _ => new(item.Path, item.Action, SessionRewindFile.Skipped, state.Code),
        };

    private async Task<RewindPlan?> PlanAsync(string sessionId, int toMessageIndex, CancellationToken cancellationToken)
    {
        var affected = await _sessions.ListRewoundRunIdsAsync(sessionId, toMessageIndex, cancellationToken)
            .ConfigureAwait(false);
        if (affected is null) return null;
        var source = await _checkpoints.ReadRewindSourceAsync(sessionId, affected, cancellationToken).ConfigureAwait(false);
        var runOrder = source.UndoneRuns
            .Select((run, index) => (run.RunId, index))
            .ToDictionary(pair => pair.RunId, pair => pair.index, StringComparer.Ordinal);
        var runWorkspace = source.UndoneRuns.ToDictionary(run => run.RunId, run => run.WorkspaceId, StringComparer.Ordinal);
        var roots = new Dictionary<string, string?>(StringComparer.Ordinal);
        var items = new List<PlannedFile>();
        var outside = 0;
        foreach (var group in source.Rows
                     .GroupBy(row => (Workspace: runWorkspace[row.RunId], row.PathKey))
                     .OrderBy(group => group.Min(row => runOrder[row.RunId]))
                     .ThenBy(group => group.First().NormalizedPath, StringComparer.OrdinalIgnoreCase))
        {
            var chain = group.OrderBy(row => runOrder[row.RunId]).ToArray();
            var first = chain[0];
            var last = chain[^1];
            if (chain.Any(row => row.ContentState == FileCheckpointContentStates.OutsideWorkspace) || first.NormalizedPath is null)
            {
                outside++;
                continue;
            }

            var target = FileCheckpointRecorder.ToBrokerHash(first.BeforeSha256);
            var expected = FileCheckpointRecorder.ToBrokerHash(last.AfterSha256);
            var action = FileHashService.IsMissing(target) ? SessionRewindFile.DeleteAction
                : FileHashService.IsMissing(expected) ? SessionRewindFile.RecreateAction
                : SessionRewindFile.RestoreAction;
            if (!roots.TryGetValue(group.Key.Workspace, out var root))
            {
                root = await ResolveRootAsync(group.Key.Workspace, cancellationToken).ConfigureAwait(false);
                roots[group.Key.Workspace] = root;
            }

            items.Add(new PlannedFile(
                first.NormalizedPath,
                action,
                group.Key.Workspace,
                root,
                expected,
                target,
                first.RunId,
                first.ContentState == FileCheckpointContentStates.Stored ? first.Content : null,
                SkipCode(chain, root)));
        }

        return new RewindPlan(
            items,
            outside,
            source.UndoneRuns.Any(run => source.RunsWithGaps.Contains(run.RunId)),
            source.SessionHasActiveRun,
            source.UndoneRuns.Select(run => run.RunId).ToArray());
    }

    private static string? SkipCode(FileCheckpointRow[] chain, string? root)
    {
        if (root is null) return "workspace_unavailable";
        // Something else changed the file between the agent's own writes: restoring would lose it.
        if (chain.Any(row => row.ChainBroken)) return "changed_outside_agent";
        for (var index = 1; index < chain.Length; index++)
        {
            if (chain[index - 1].AfterSha256 != chain[index].BeforeSha256) return "changed_outside_agent";
        }

        return chain[0].ContentState switch
        {
            FileCheckpointContentStates.Stored or FileCheckpointContentStates.Absent => null,
            FileCheckpointContentStates.Expired => "checkpoint_expired",
            _ => "checkpoint_unavailable",
        };
    }

    private async Task<string?> ResolveRootAsync(string workspaceId, CancellationToken cancellationToken)
    {
        try
        {
            return await _workspaceRoot(workspaceId, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception error) when (error is HarnessStoreException or IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(error, "A rewound run's workspace is unavailable");
            return null;
        }
    }

    private sealed record PlannedFile(
        string? Path,
        string Action,
        string WorkspaceId,
        string? Root,
        string ExpectedCurrent,
        string Target,
        string ContentRunId,
        EncryptedWorkspaceJournal? Content,
        string? SkipCode);

    private sealed record RewindPlan(
        IReadOnlyList<PlannedFile> Items,
        int OutsideWorkspaceCount,
        bool Incomplete,
        bool RunActive,
        IReadOnlyList<string> UndoneRunIds);
}
