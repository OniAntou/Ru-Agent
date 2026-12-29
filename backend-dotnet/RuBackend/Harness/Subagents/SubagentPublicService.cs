using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using RuAgent.Broker.Tools.Paths;
using RuAgent.Harness.Core;
using RuAgent.Harness.Core.Persistence;
using RuAgent.Harness.Core.Subagents;
using RuAgent.Harness.Persistence;
using RuAgent.Harness.Persistence.Subagents;
using RuAgent.Protocol.Subagents;

namespace RuBackend.Harness.Subagents;

public sealed class SubagentPublicService(SqliteSubagentSnapshotReader snapshots,
    SubagentFamilyUsageReader usage, SqliteSubagentUserApplyStore actions,
    SqliteSubagentChangeSetStore changeSets, SubagentConcurrencyOptions concurrency,
    AgentActivitiesService activities, AgentRunQueryService runQueries,
    IHarnessEventStore events, HarnessPayloadStore payloads,
    IAgentRuntimeRootRegistry? roots = null)
{
    public async Task<SubagentListResponse> ListAsync(RunId root, CancellationToken ct)
    {
        var snapshot = await snapshots.ReadAsync(root, ct).ConfigureAwait(false);
        var queued = await actions.ListAsync(root, ct).ConfigureAwait(false);
        var reported = await usage.ReadDetailedAsync(root, ct).ConfigureAwait(false);
        var totals = reported.Family;
        var rows = snapshot.Agents.Select(a => Map(a, queued, reported.Runs)).ToArray();
        var preparations = snapshot.Preparations.Select(a => new SubagentPreparationSummary(a.AgentId, a.Stage.ToString())).ToArray();
        var summary = new SubagentUsageSummary(totals.ModelSteps, totals.ReportedSteps, totals.InputTokens,
            totals.OutputTokens, totals.TotalTokens, totals.IsComplete);
        var running = rows.Count(row => OccupiesRunnableSlot(row.Attempts.LastOrDefault()?.Status));
        var status = AgentV1Shared.MapRunState(snapshot.Root.Status);
        var diagnostics = ProfileDiagnostics(root);
        // 0 on the wire means no admitted-child limit.
        var maxRunnable = concurrency.MaxRunnable ?? 0;
        var fingerprint = Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(
            new { status, rows, preparations, snapshot.UnavailableAttempts, summary, MaxRunnable = maxRunnable, running, diagnostics })));
        return new(root.Value, status, fingerprint, rows, preparations, snapshot.UnavailableAttempts, summary,
            maxRunnable, running, diagnostics);
    }

    /// <summary>
    /// Paged read model for the <c>agent_list</c> tool: owned children of <paramref name="root"/>'s
    /// family plus detached children inherited from earlier roots of the same chat, each tagged
    /// with <c>owned</c> and its additive name/workspace. Read-only; names and states are
    /// untrusted data and never authority.
    /// </summary>
    public async Task<SubagentAgentListResponse> AgentListAsync(RunId root, int offset, int limit, CancellationToken ct)
    {
        if (offset < 0 || limit is < 1 or > 50) throw new HarnessStoreException("invalid_subagent_arguments");
        var snapshot = await snapshots.ReadAsync(root, ct).ConfigureAwait(false);
        var queued = await actions.ListAsync(root, ct).ConfigureAwait(false);
        var reported = await usage.ReadDetailedAsync(root, ct).ConfigureAwait(false);
        var ownedCount = snapshot.Agents.Count;
        var inheritedCount = await snapshots.CountInheritedDetachedAsync(root, ct).ConfigureAwait(false);
        var total = ownedCount + inheritedCount;
        var pageEnd = Math.Min(total, offset + limit);
        var rows = new List<SubagentSummary>(Math.Max(0, pageEnd - offset));
        // Owned family first, then inherited detached children; each side is sliced at the
        // requested window so inherited children page past the old fixed 64-row cap.
        var ownedStart = Math.Min(offset, ownedCount);
        var ownedEnd = Math.Min(pageEnd, ownedCount);
        for (var index = ownedStart; index < ownedEnd; index++)
            rows.Add(Map(snapshot.Agents[index], queued, reported.Runs, owned: true));
        var inheritedStart = Math.Max(0, offset - ownedCount);
        var inheritedEnd = Math.Max(0, pageEnd - ownedCount);
        if (inheritedEnd > inheritedStart)
        {
            var inherited = await snapshots.ReadInheritedDetachedAsync(root, inheritedStart, inheritedEnd - inheritedStart, ct).ConfigureAwait(false);
            var actionsByRoot = new Dictionary<RunId, IReadOnlyList<SubagentUserApply>>();
            var usageByRoot = new Dictionary<RunId, IReadOnlyDictionary<string, SubagentFamilyUsage>>();
            foreach (var entry in inherited)
            {
                if (!actionsByRoot.TryGetValue(entry.Agent.RootRunId, out var ownerActions))
                {
                    ownerActions = await actions.ListAsync(entry.Agent.RootRunId, ct).ConfigureAwait(false);
                    actionsByRoot[entry.Agent.RootRunId] = ownerActions;
                }
                if (!usageByRoot.TryGetValue(entry.Agent.RootRunId, out var ownerUsage))
                {
                    ownerUsage = (await usage.ReadDetailedAsync(entry.Agent.RootRunId, ct).ConfigureAwait(false)).Runs;
                    usageByRoot[entry.Agent.RootRunId] = ownerUsage;
                }
                rows.Add(Map(entry, ownerActions, ownerUsage, owned: false));
            }
        }
        var next = pageEnd < total ? pageEnd : (int?)null;
        return new(root.Value, AgentV1Shared.MapRunState(snapshot.Root.Status), total, next, rows.ToArray());
    }

    /// <summary>
    /// Why a profile was ignored, so a typo does not look like a missing feature. Only a
    /// live root has a registered workspace; otherwise the field is absent, not empty.
    /// </summary>
    private IReadOnlyList<string>? ProfileDiagnostics(RunId root)
    {
        if (roots is null || !roots.TryGetRoot(root, out var workspace) || string.IsNullOrWhiteSpace(workspace))
            return null;
        try { return SubagentProfileCatalog.Load(workspace).Diagnostics; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException
            or NotSupportedException or PathTooLongException)
        { return ["profiles: unreadable"]; }
    }

    public async Task<SubagentDetailResponse> DetailAsync(RunId root, string agent, long? version, int offset, int limit, CancellationToken ct)
    {
        var list = await ListAsync(root, ct).ConfigureAwait(false);
        // A path/query agent token may be the canonical id or the short name; reads still key
        // on the canonical id stored in durable rows.
        var row = list.Agents.SingleOrDefault(a => a.AgentId == agent)
            ?? list.Agents.SingleOrDefault(a => a.Name == agent)
            ?? throw new HarnessStoreException("subagent_not_found");
        SubagentResultPageResponse? page = null;
        if (version is { } value)
        {
            var result = await snapshots.ReadResultAsync(root, row.AgentId, value, offset, limit, ct).ConfigureAwait(false);
            page = new(value, result.Text, result.Offset, result.TotalBytes, result.NextOffset);
        }
        return new(root.Value, row, page);
    }

    /// <summary>
    /// One read-only page of a child attempt's own run replay, addressed through its creating
    /// root. The root/agent/attempt mapping is the authorization: a child run is never readable
    /// through the generic run routes, which keep refusing internal runs with
    /// <c>subagent_read_only</c>. Paging and redaction are the same replay service the root's
    /// run activities route uses.
    /// </summary>
    public async Task<AgentServiceResult> AttemptActivityAsync(RunId root, string agent, int attempt,
        long? beforeSequence, int? limit, CancellationToken ct)
    {
        var child = await ResolveAttemptAsync(root, agent, attempt, ct).ConfigureAwait(false);
        return await activities.ListRunActivitiesAsync(child.Attempt.Attempt.Run.RunId.Value, beforeSequence, limit, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// A child attempt's own run row and its newest context-usage report, read-only through its
    /// creating root. This mirrors what the GUI used to assemble from generic run reads (which
    /// internal runs refuse): the pinned context window from the provider selection and the
    /// newest own <c>model.usage_recorded</c> payload. Advisor consultations and compaction
    /// checkpoints are separate requests and never the context reading; anything unreadable
    /// leaves usage null so the meter reports its own fallback instead of failing.
    /// </summary>
    public async Task<SubagentAttemptContextResponse> AttemptContextAsync(RunId root, string agent, int attempt, CancellationToken ct)
    {
        var child = await ResolveAttemptAsync(root, agent, attempt, ct).ConfigureAwait(false);
        var run = child.Attempt.Attempt.Run;
        var response = await runQueries.ReadChildRunAsync(run, ct).ConfigureAwait(false);
        var payloadId = await FindLatestUsagePayloadAsync(run.RunId, ct).ConfigureAwait(false);
        var usage = payloadId is { } id ? await ReadUsageJsonAsync(run.RunId, id, ct).ConfigureAwait(false) : null;
        return new(root.Value, child.AgentId, attempt, response, usage);
    }

    /// <summary>
    /// Maps a root-owned child attempt under its creating root. Reading the snapshot is the same
    /// authorization the list and detail routes use: the root must be a real, non-internal run,
    /// and the attempt must belong to that root's own child.
    /// </summary>
    private async Task<(string AgentId, SubagentAttemptSnapshot Attempt)> ResolveAttemptAsync(RunId root, string agent, int attempt, CancellationToken ct)
    {
        if (!SubagentContractValidator.IsValidId(root.Value) || !SubagentContractValidator.IsValidId(agent)
            || attempt is < 1 or > SubagentLimits.MaxAttempts)
            throw new HarnessStoreException("invalid_subagent_arguments");
        var snapshot = await snapshots.ReadAsync(root, ct).ConfigureAwait(false);
        // The path token may be a canonical id or a short name; the attempt lookup is by id.
        var entry = snapshot.Agents.SingleOrDefault(a => a.Agent.AgentId == agent)
            ?? snapshot.Agents.SingleOrDefault(a => a.Agent.Name == agent)
            ?? throw new HarnessStoreException("subagent_not_found");
        var found = entry.Attempts.SingleOrDefault(a => a.Attempt.AttemptNumber == attempt)
            ?? throw new HarnessStoreException("subagent_attempt_not_found");
        return (entry.Agent.AgentId, found);
    }

    // The same exclusions as the client's SessionUsageReplayPolicy: an advisor consultation,
    // a compaction checkpoint or an AI session-title call measures its own separate request,
    // never the run's next-request context. The old ai_summary_usage code stays excluded too.
    private const string AdvisorUsageSafeCode = "advisor_usage";
    private const string CheckpointUsageSafeCode = "checkpoint_usage";
    private const string AiTitleUsageSafeCode = "ai_title_usage";
    private const string LegacyAiSummaryUsageSafeCode = "ai_summary_usage";
    private const int MaxUsageReportBytes = 64 * 1024;

    /// <summary>The newest own context usage report's payload, in durable event order.</summary>
    private async Task<PayloadId?> FindLatestUsagePayloadAsync(RunId runId, CancellationToken ct)
    {
        PayloadId? latest = null;
        await foreach (var envelope in events.ReadEventsAsync(runId, 0, ct).ConfigureAwait(false))
        {
            var evt = envelope.Event;
            if (evt.Kind != "model.usage_recorded" || evt.PayloadId is not { } payloadId) continue;
            if (evt.SafeCode is AdvisorUsageSafeCode or CheckpointUsageSafeCode or AiTitleUsageSafeCode or LegacyAiSummaryUsageSafeCode) continue;
            latest = payloadId;
        }
        return latest;
    }

    private async Task<JsonElement?> ReadUsageJsonAsync(RunId runId, PayloadId payloadId, CancellationToken ct)
    {
        HarnessPayloadContent content;
        try { content = await payloads.ReadForClientAsync(runId, payloadId, ct).ConfigureAwait(false); }
        catch (HarnessStoreException) { return null; }
        if (content.Kind != HarnessPayloadKind.ModelUsage
            || content.Encoding != HarnessPayloadEncoding.Json
            || content.Plaintext.Length > MaxUsageReportBytes) return null;
        try
        {
            using var document = JsonDocument.Parse(content.Plaintext);
            return document.RootElement.ValueKind == JsonValueKind.Object ? document.RootElement.Clone() : null;
        }
        catch (JsonException) { return null; }
    }

    /// <summary>
    /// Read-only change review for the coding result a parent may apply. It never
    /// writes, applies or approves anything; the base side is read from the
    /// parent workspace only when its current hash still matches the recorded
    /// base, so a diverged file is never presented as a clean diff.
    /// </summary>
    public async Task<SubagentChangesResponse> ChangesAsync(
        RunId root, string agentId, long version, CancellationToken ct)
    {
        var snapshot = await snapshots.ReadAsync(root, ct).ConfigureAwait(false);
        var agent = snapshot.Agents.SingleOrDefault(a => a.Agent.AgentId == agentId)
            ?? snapshot.Agents.SingleOrDefault(a => a.Agent.Name == agentId)
            ?? throw new HarnessStoreException("subagent_not_found");
        if (!string.Equals(agent.Agent.Role.ToString(), nameof(SubagentRole.Coding), StringComparison.OrdinalIgnoreCase))
            throw new HarnessStoreException("subagent_changes_not_found");
        var result = agent.Results.SingleOrDefault(r => r.Result.Version == version)
            ?? throw new HarnessStoreException("subagent_result_not_found");
        var canonicalAgentId = agent.Agent.AgentId;
        var changes = await changeSets.GetAsync(root, canonicalAgentId, result.Result.RunId, ct).ConfigureAwait(false)
            ?? throw new HarnessStoreException("subagent_changes_not_found");
        if (changes.ResultVersion != version || changes.Files.Count > SubagentLimits.MaxSnapshotFiles)
            throw new HarnessStoreException("subagent_changes_invalid");

        var files = new List<SubagentChangedFileResponse>(changes.Files.Count);
        long totalChars = 0;
        foreach (var file in changes.Files)
        {
            ct.ThrowIfCancellationRequested();
            var current = await ReadCurrentFileAsync(changes.ParentRoot, file.RelativePath, ct).ConfigureAwait(false);
            string? currentHash = current.Bytes is null ? null : Hash(current.Bytes);
            bool exists = current.Exists;
            string status;
            if (file.ProposedHash == "missing")
            {
                status = !exists ? "applied" : currentHash == file.BaseHash ? "deleted" : "diverged";
            }
            else if (!exists)
            {
                status = file.BaseHash == "missing" ? "created" : "missing";
            }
            else if (currentHash == file.ProposedHash)
            {
                status = "applied";
            }
            else if (currentHash == file.BaseHash)
            {
                status = "base";
            }
            else
            {
                status = "diverged";
            }

            bool includeBase = status is "base" or "deleted";
            // A deletion proposes no content: null, not "", so a client cannot
            // mistake it for "replace with an empty file".
            bool deletion = file.ProposedHash == "missing";
            var proposed = deletion ? new ReviewText(null, false, false) : Text(file.Content.Span, ref totalChars);
            ReviewText? baseReview = includeBase && current.Bytes is { } baseBytes
                ? Text(baseBytes, ref totalChars)
                : null;
            bool binary = proposed.Binary || baseReview?.Binary == true;
            bool truncated = proposed.Truncated || baseReview?.Truncated == true
                || (includeBase && current.Bytes is null && !binary);
            files.Add(new SubagentChangedFileResponse(
                file.RelativePath, file.BaseHash, file.ProposedHash, file.Mode, status,
                binary, truncated, baseReview?.Text, proposed.Binary ? null : proposed.Text));
        }

        return new(root.Value, canonicalAgentId, version, files);
    }

    private static bool OccupiesRunnableSlot(string? status) => status is not
        (null or "created" or "completed" or "failed" or "cancelled" or "interrupted");

    /// <summary>A bounded, Unicode-safe preview of the brief carried by a polled list snapshot.</summary>
    internal static string? TaskPreview(string? task)
    {
        if (task is null || task.Length <= SubagentLimits.MaxTaskPreviewCharacters) return task;
        var elements = StringInfo.ParseCombiningCharacters(task);
        if (elements.Length <= SubagentLimits.MaxTaskPreviewCharacters) return task;
        return task[..elements[SubagentLimits.MaxTaskPreviewCharacters]].TrimEnd() + "…";
    }

    private const int MaxReviewTextChars = 64 * 1024;
    private const int MaxReviewTotalChars = 512 * 1024;
    private const long MaxReviewFileBytes = 8 * 1024 * 1024;

    private readonly record struct CurrentFile(bool Exists, byte[]? Bytes);
    private readonly record struct ReviewText(string? Text, bool Binary, bool Truncated);

    private static async Task<CurrentFile> ReadCurrentFileAsync(string parentRoot, string relativePath, CancellationToken ct)
    {
        if (!TryResolve(parentRoot, relativePath, out var full) || !File.Exists(full))
        {
            return new(false, null);
        }

        try
        {
            var info = new FileInfo(full);
            if ((info.Attributes & FileAttributes.ReparsePoint) != 0 || info.Length > MaxReviewFileBytes)
            {
                return new(true, null);
            }

            return new(true, await File.ReadAllBytesAsync(full, ct).ConfigureAwait(false));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return new(true, null);
        }
    }

    private static bool TryResolve(string root, string relativePath, out string full)
    {
        full = string.Empty;
        if (string.IsNullOrWhiteSpace(relativePath) || relativePath.Length > 4096)
        {
            return false;
        }

        try
        {
            // Use the same canonical resolver as the apply path so a junction,
            // protected harness file or workspace escape cannot be read back as
            // a "diff".
            var resolved = new CanonicalPathResolver(root).Resolve(relativePath);
            if (!resolved.IsInsideWorkspace)
            {
                return false;
            }

            full = resolved.CanonicalPath;
            return true;
        }
        catch (Exception error) when (error is ArgumentException or UnauthorizedAccessException
            or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    private static string Hash(byte[] bytes) =>
        Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    private static ReviewText Text(ReadOnlySpan<byte> bytes, ref long totalChars)
    {
        string text;
        try
        {
            text = new UTF8Encoding(false, true).GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return new(null, true, false);
        }

        if (totalChars >= MaxReviewTotalChars)
        {
            return new(null, false, true);
        }

        int allowed = (int)Math.Min(MaxReviewTextChars, MaxReviewTotalChars - totalChars);
        bool truncated = text.Length > allowed;
        if (truncated)
        {
            text = text[..allowed];
        }

        totalChars += text.Length;
        return new(text, false, truncated);
    }

    private static SubagentUserActionSummary MapAction(SubagentUserApply a) => new(a.Status, a.Revision, a.ApprovalId, a.Code);
    private static SubagentSummary Map(SubagentSnapshotEntry entry, IReadOnlyList<SubagentUserApply> actions, IReadOnlyDictionary<string, SubagentFamilyUsage> usage, bool? owned = null) => new(
        entry.Agent.AgentId, entry.Agent.Role.ToString().ToLowerInvariant(), TaskPreview(entry.Task), entry.Agent.Canceled,
        Profile: entry.Profile, Attempts: entry.Attempts.Select(a => new SubagentAttemptSummary(a.Attempt.Run.RunId.Value, a.Attempt.AttemptNumber,
            AgentV1Shared.MapRunState(a.Attempt.Run.Status), a.Attempt.Run.Version,
            a.Model?.ProviderId, a.Model?.Model, a.Model?.Protocol, a.Attempt.DeadlineAt,
            a.Approval is { } approval ? new(approval.ApprovalId.Value, approval.ToolId, approval.Arguments, approval.ArgumentsTruncated) : null,
            usage.TryGetValue(a.Attempt.Run.RunId.Value, out var reported)
                ? new(reported.ModelSteps, reported.ReportedSteps, reported.InputTokens, reported.OutputTokens, reported.TotalTokens, reported.IsComplete)
                : new(0, 0, null, null, null, false),
            a.Attempt.CreatedAt, a.Attempt.AdmittedAt,
            a.Attempt.Run.State.IsTerminal() ? a.Attempt.Run.TerminalAt ?? a.Attempt.Run.UpdatedAt : null,
            a.Model?.Backend, a.Model?.ReasoningEffort)).ToArray(),
        Results: entry.Results.Select(r => new SubagentResultSummary(r.Result.Version, r.Result.RunId.Value,
            AgentV1Shared.MapRunState(new(r.Result.State)), r.Result.Code, r.Apply?.Status.ToString().ToLowerInvariant(),
            r.Apply?.AppliedFiles, r.Acknowledged,
            actions.SingleOrDefault(a => a.AgentId == entry.Agent.AgentId && a.Version == r.Result.Version) is { } action ? MapAction(action) : null)).ToArray(),
        Detached: entry.Agent.Detached,
        PendingModel: entry.PendingModel is { } pending
            ? new(pending.Backend, pending.ProviderId, pending.Model, pending.Protocol, pending.ReasoningEffort, pending.RequestedAt)
            : null,
        Messages: entry.Messages is { IsEmpty: false } messages
            ? new(messages.Pending, messages.Unread, messages.Failed, messages.LastFailureCode)
            : null,
        Name: entry.Agent.Name,
        Workspace: entry.Agent.SharedWorkspace ? "shared" : "private",
        Owned: owned);
}
