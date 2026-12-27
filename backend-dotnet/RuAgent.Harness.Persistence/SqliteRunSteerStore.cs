using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;
using RuAgent.Harness.Core;
using RuAgent.Harness.Core.Persistence;
using RuAgent.Harness.Core.Steering;

namespace RuAgent.Harness.Persistence;

public enum RunSteerAppendOutcome
{
    Accepted,
    Duplicate,
    RunNotFound,
    RunNotSteerable,
    QueueFull,
    IdempotencyConflict,
}

/// <summary>
/// One steer as the authenticated client sees it; text is the user's own message, empty once
/// the run has read it (the transcript holds it).
/// </summary>
public sealed record RunSteerRecord(string SteerId, string State, string Text, DateTimeOffset CreatedAt, int ImageCount = 0);

/// <summary>
/// One steer a session's runs never read, as a client reopening that session reads it: the run
/// that held it, the text, and how many images wait with it (ADR 0056).
/// </summary>
public sealed record SessionReturnedSteer(string RunId, string SteerId, string Text, DateTimeOffset CreatedAt, int ImageCount = 0);

/// <summary>
/// Durable steers of root runs (ADR 0056). A steer waits in an encrypted payload that no
/// event binds, and its images in <c>SteerImage</c> payloads no run-image listing reads; then
/// <see cref="DeliverAsync"/> moves them into the run at a step boundary in the same
/// transaction that records the steer delivered, so a steer is delivered at most once.
/// </summary>
public sealed class SqliteRunSteerStore(HarnessSqliteOptions options, HarnessPayloadStore payloads) : IRunSteerInbox
{
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    public Task<RunSteerAppendOutcome> AppendAsync(
        RunId runId, string steerId, string text, DateTimeOffset now, CancellationToken ct) =>
        AppendAsync(runId, steerId, text, [], now, ct);

    /// <summary>
    /// Stores one steer with its image data URLs (already validated by the caller). A retry
    /// with the same id, text and images answers <see cref="RunSteerAppendOutcome.Duplicate"/>.
    /// </summary>
    public async Task<RunSteerAppendOutcome> AppendAsync(
        RunId runId, string steerId, string text, IReadOnlyList<string> images, DateTimeOffset now, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(images);
        if (!RunSteerContract.IsValidId(steerId) || text is null
            || string.IsNullOrWhiteSpace(text) && images.Count == 0
            || text.Length > RunSteerContract.MaxCharacters
            || images.Count > RunSteerContract.MaxImages
            || images.Any(image => string.IsNullOrEmpty(image) || !image.StartsWith("data:image/", StringComparison.Ordinal)))
            throw new HarnessStoreException("steer_invalid");
        byte[] bytes;
        byte[][] imageBytes;
        try
        {
            bytes = StrictUtf8.GetBytes(text);
            imageBytes = images.Select(image => StrictUtf8.GetBytes(image)).ToArray();
        }
        catch (EncoderFallbackException) { throw new HarnessStoreException("steer_invalid"); }
        var imageHashes = imageBytes.Select(image => Convert.ToHexStringLower(SHA256.HashData(image))).ToArray();

        await using var connection = await options.OpenConnectionAsync(ct).ConfigureAwait(false);
        using var transaction = connection.BeginTransaction(deferred: false);
        var run = await HarnessSqliteQueries.GetRunAsync(connection, transaction, runId, ct).ConfigureAwait(false);
        if (run is null) return RunSteerAppendOutcome.RunNotFound;

        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.Parameters.AddWithValue("$steer", steerId);
        command.Parameters.AddWithValue("$run", runId.Value);
        command.CommandText = "SELECT run_id,payload_id FROM agent_run_steers WHERE steer_id=$steer";
        string? existingRun = null, existingPayload = null;
        using (var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false))
        {
            if (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                existingRun = reader.GetString(0);
                existingPayload = reader.GetString(1);
            }
        }

        if (existingRun is not null)
        {
            // A retried send answers as the first one did; the same id with other text or
            // other images is a conflict.
            if (!string.Equals(existingRun, runId.Value, StringComparison.Ordinal))
                return RunSteerAppendOutcome.IdempotencyConflict;
            var existing = await payloads.ReadForModelAsync(connection, transaction, runId,
                new PayloadId(existingPayload!), ct).ConfigureAwait(false);
            var existingHashes = (await ReadImageRowsAsync(connection, transaction, steerId, ct).ConfigureAwait(false))
                .Select(row => row.Sha256).ToArray();
            return existing.Plaintext.Span.SequenceEqual(bytes) && existingHashes.SequenceEqual(imageHashes)
                ? RunSteerAppendOutcome.Duplicate
                : RunSteerAppendOutcome.IdempotencyConflict;
        }

        if (!RunSteerContract.AcceptsSteer(run.State)) return RunSteerAppendOutcome.RunNotSteerable;
        var waiting = new List<PayloadId>();
        command.CommandText = "SELECT payload_id FROM agent_run_steers WHERE run_id=$run AND delivered_event_id IS NULL";
        using (var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false))
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
                waiting.Add(new PayloadId(reader.GetString(0)));
        if (waiting.Count >= RunSteerContract.MaxPending) return RunSteerAppendOutcome.QueueFull;
        // The waiting list is returned whole, so its budget is UTF-8 bytes, not characters:
        // a character sum let eight one-million-character steers hold tens of megabytes and
        // overflow the client response. Refuse before the new payload is written, so a full
        // queue leaves nothing behind.
        long waitingBytes = 0;
        foreach (var payloadId in waiting)
        {
            var content = await payloads.ReadForModelAsync(connection, transaction, runId, payloadId, ct).ConfigureAwait(false);
            waitingBytes += content.Plaintext.Length;
        }

        if (waitingBytes + bytes.Length > RunSteerContract.MaxPendingBytes) return RunSteerAppendOutcome.QueueFull;

        // Unbound: no event names this payload, so the model context never reads it before delivery.
        var textPayloadId = NewPayloadId();
        var intents = new List<HarnessPayloadIntent>
        {
            new(textPayloadId, HarnessPayloadKind.UserPrompt,
                HarnessPayloadAudience.AuthenticatedClient | HarnessPayloadAudience.ModelContext,
                HarnessPayloadEncoding.Utf8Text, Math.Max(bytes.Length, 1), bytes),
        };
        var imagePayloadIds = new PayloadId[imageBytes.Length];
        for (var index = 0; index < imageBytes.Length; index++)
        {
            imagePayloadIds[index] = NewPayloadId();
            intents.Add(new HarnessPayloadIntent(imagePayloadIds[index], HarnessPayloadKind.SteerImage,
                HarnessPayloadAudience.AuthenticatedClient | HarnessPayloadAudience.ModelContext,
                HarnessPayloadEncoding.Utf8Text, Math.Max(imageBytes[index].Length, 1), imageBytes[index]));
        }

        await payloads.InsertAsync(connection, transaction, runId, intents, [], 1, now, ct).ConfigureAwait(false);
        command.CommandText = """
            INSERT INTO agent_run_steers(steer_id,run_id,payload_id,created_at_utc)
            VALUES($steer,$run,$payload,$created)
            """;
        command.Parameters.AddWithValue("$payload", textPayloadId.Value);
        command.Parameters.AddWithValue("$created", HarnessSqliteMapper.Utc(now));
        await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);

        if (imagePayloadIds.Length > 0)
        {
            using var insertImage = connection.CreateCommand();
            insertImage.Transaction = transaction;
            insertImage.CommandText = """
                INSERT INTO agent_run_steer_images(steer_id,ordinal,payload_id,sha256)
                VALUES($steer,$ordinal,$payload,$sha)
                """;
            insertImage.Parameters.AddWithValue("$steer", steerId);
            var ordinal = insertImage.Parameters.Add("$ordinal", SqliteType.Integer);
            var payload = insertImage.Parameters.Add("$payload", SqliteType.Text);
            var sha = insertImage.Parameters.Add("$sha", SqliteType.Text);
            for (var index = 0; index < imagePayloadIds.Length; index++)
            {
                ordinal.Value = index;
                payload.Value = imagePayloadIds[index].Value;
                sha.Value = imageHashes[index];
                await insertImage.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }
        }

        await transaction.CommitAsync(ct).ConfigureAwait(false);
        return RunSteerAppendOutcome.Accepted;
    }

    public async Task<IReadOnlyList<RunSteerRecord>> ListAsync(RunId runId, CancellationToken ct)
    {
        await using var connection = await options.OpenConnectionAsync(ct).ConfigureAwait(false);
        using var transaction = connection.BeginTransaction(deferred: true);
        var run = await HarnessSqliteQueries.GetRunAsync(connection, transaction, runId, ct).ConfigureAwait(false);
        if (run is null) return [];
        var rows = new List<(string Id, string Payload, string Created, bool Delivered, int Images)>();
        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.Parameters.AddWithValue("$run", runId.Value);
            command.CommandText = """
                SELECT s.steer_id,s.payload_id,s.created_at_utc,s.delivered_event_id IS NOT NULL,
                    (SELECT count(*) FROM agent_run_steer_images i WHERE i.steer_id=s.steer_id)
                FROM agent_run_steers s
                WHERE s.run_id=$run ORDER BY s.created_at_utc,s.steer_id
                """;
            using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
                rows.Add((reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetBoolean(3), reader.GetInt32(4)));
        }

        var result = new List<RunSteerRecord>(rows.Count);
        foreach (var row in rows)
        {
            var state = row.Delivered ? RunSteerContract.StateDelivered
                : NeverReadsSteers(run.Status) ? RunSteerContract.StateReturned
                : RunSteerContract.StatePending;
            // A read steer lives in the transcript; only steers the sender may still need to
            // resend carry their text, which keeps the list bounded.
            var text = string.Empty;
            if (!row.Delivered)
            {
                var content = await payloads.ReadForModelAsync(connection, transaction, runId, new PayloadId(row.Payload), ct)
                    .ConfigureAwait(false);
                text = Encoding.UTF8.GetString(content.Plaintext.Span);
            }

            result.Add(new RunSteerRecord(row.Id, state, text, HarnessSqliteMapper.ParseUtc(row.Created), row.Images));
        }

        return result;
    }

    /// <summary>
    /// The steers this session's runs never read, oldest first, within the list's bounds. A
    /// client reopening the chat shows them; they stay here until the session's next run reads
    /// them, which marks them delivered.
    /// </summary>
    public async Task<IReadOnlyList<SessionReturnedSteer>> ListReturnedForSessionAsync(
        SessionId sessionId, CancellationToken ct)
    {
        await using var connection = await options.OpenConnectionAsync(ct).ConfigureAwait(false);
        using var transaction = connection.BeginTransaction(deferred: true);
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.Parameters.AddWithValue("$session", sessionId.Value);
        command.CommandText = """
            SELECT s.run_id,s.steer_id,s.payload_id,s.created_at_utc,r.state,r.history_wait_kind,
                (SELECT count(*) FROM agent_run_steer_images i WHERE i.steer_id=s.steer_id)
            FROM agent_run_steers s JOIN agent_runs r ON r.run_id=s.run_id
            WHERE r.session_id=$session AND s.delivered_event_id IS NULL
            ORDER BY s.created_at_utc,s.steer_id
            """;
        var candidates = new List<(string Run, string Steer, PayloadId Payload, string Created, int Images)>();
        using (var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                var kind = reader.IsDBNull(5) ? (HistoryWaitKind?)null : (HistoryWaitKind)reader.GetInt32(5);
                var status = new HarnessRunStatus((HarnessRunState)reader.GetInt32(4), kind);
                if (!NeverReadsSteers(status)) continue;
                candidates.Add((reader.GetString(0), reader.GetString(1), new PayloadId(reader.GetString(2)),
                    reader.GetString(3), reader.GetInt32(6)));
            }
        }

        var returned = new List<SessionReturnedSteer>();
        long bytes = 0;
        foreach (var candidate in candidates)
        {
            if (returned.Count == RunSteerContract.MaxReturnedPerSession) break;
            var content = await payloads.ReadForModelAsync(connection, transaction, new RunId(candidate.Run),
                candidate.Payload, ct).ConfigureAwait(false);
            if (bytes + content.Plaintext.Length > RunSteerContract.MaxReturnedBytes) break;
            bytes += content.Plaintext.Length;
            var text = Encoding.UTF8.GetString(content.Plaintext.Span);
            returned.Add(new SessionReturnedSteer(candidate.Run, candidate.Steer, text,
                HarnessSqliteMapper.ParseUtc(candidate.Created), candidate.Images));
        }

        return returned;
    }

    public async Task<bool> HasPendingAsync(RunId runId, CancellationToken ct)
    {
        await using var connection = await options.OpenConnectionAsync(ct).ConfigureAwait(false);
        using var command = connection.CreateCommand();
        command.Parameters.AddWithValue("$run", runId.Value);
        command.CommandText = "SELECT EXISTS(SELECT 1 FROM agent_run_steers WHERE run_id=$run AND delivered_event_id IS NULL)";
        return (long)(await command.ExecuteScalarAsync(ct).ConfigureAwait(false) ?? 0L) != 0;
    }

    public Task<bool> HasDeliverablePendingAsync(RunId runId, CancellationToken ct) =>
        PendingDeliverableAsync(runId, currentModelStepId: null, ct);

    public Task<bool> HasDeliverablePendingAsync(RunId runId, ModelStepId currentModelStepId, CancellationToken ct) =>
        PendingDeliverableAsync(runId, currentModelStepId, ct);

    private async Task<bool> PendingDeliverableAsync(RunId runId, ModelStepId? currentModelStepId, CancellationToken ct)
    {
        await using var connection = await options.OpenConnectionAsync(ct).ConfigureAwait(false);
        using var transaction = connection.BeginTransaction(deferred: true);
        var run = await HarnessSqliteQueries.GetRunAsync(connection, transaction, runId, ct).ConfigureAwait(false);
        if (run?.State != HarnessRunState.Running) return false;
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.Parameters.AddWithValue("$run", runId.Value);
        command.CommandText = "SELECT EXISTS(SELECT 1 FROM agent_run_steers WHERE run_id=$run AND delivered_event_id IS NULL)";
        if ((long)(await command.ExecuteScalarAsync(ct).ConfigureAwait(false) ?? 0L) == 0) return false;
        return await HarnessStepBoundary.IsAtStepBoundaryAsync(connection, transaction, payloads, runId, ct,
                completingStepId: currentModelStepId)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Whether this steer id is already stored, for this run or another. A retried send is
    /// answered from the stored row without running the prompt hooks again or asking whether
    /// a run in hand still accepts new steers (ADR 0056).
    /// </summary>
    public async Task<bool> ExistsAsync(string steerId, CancellationToken ct)
    {
        await using var connection = await options.OpenConnectionAsync(ct).ConfigureAwait(false);
        using var command = connection.CreateCommand();
        command.Parameters.AddWithValue("$steer", steerId);
        command.CommandText = "SELECT EXISTS(SELECT 1 FROM agent_run_steers WHERE steer_id=$steer)";
        return (long)(await command.ExecuteScalarAsync(ct).ConfigureAwait(false) ?? 0L) != 0;
    }

    /// <summary>
    /// The state <see cref="ListAsync"/> reports for one stored steer, or null when this run
    /// holds no such steer. A retry answers with it instead of repeating the first reply's
    /// <c>pending</c>, which would outlive the run's reading of the steer.
    /// </summary>
    public async Task<string?> FindStateAsync(RunId runId, string steerId, CancellationToken ct)
    {
        await using var connection = await options.OpenConnectionAsync(ct).ConfigureAwait(false);
        using var transaction = connection.BeginTransaction(deferred: true);
        var run = await HarnessSqliteQueries.GetRunAsync(connection, transaction, runId, ct).ConfigureAwait(false);
        if (run is null) return null;
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.Parameters.AddWithValue("$steer", steerId);
        command.Parameters.AddWithValue("$run", runId.Value);
        command.CommandText = "SELECT delivered_event_id IS NOT NULL FROM agent_run_steers WHERE steer_id=$steer AND run_id=$run";
        if (await command.ExecuteScalarAsync(ct).ConfigureAwait(false) is not long delivered) return null;
        return delivered != 0 ? RunSteerContract.StateDelivered
            : NeverReadsSteers(run.Status) ? RunSteerContract.StateReturned
            : RunSteerContract.StatePending;
    }

    /// <summary>
    /// A run that will not reach another model step: it ended, or its final reply is committed
    /// and only the history acknowledgement is missing. A steer still pending there is never
    /// delivered, so it reads as returned and the sender offers it again as the next turn.
    /// </summary>
    private static bool NeverReadsSteers(HarnessRunStatus status) =>
        status.State.IsTerminal()
        || status.State == HarnessRunState.WaitingHistory
            && status.HistoryWaitKind == HistoryWaitKind.FinalBeforeCompletion;

    public async Task<IReadOnlyList<DeliveredSteer>> DeliverAsync(RunId runId, DateTimeOffset now, CancellationToken ct)
    {
        await using var connection = await options.OpenConnectionAsync(ct).ConfigureAwait(false);
        using var transaction = connection.BeginTransaction(deferred: false);
        var run = await HarnessSqliteQueries.GetRunAsync(connection, transaction, runId, ct).ConfigureAwait(false);
        if (run?.State != HarnessRunState.Running) return [];

        var own = await ReadPendingAsync(connection, transaction, runId, RunSteerContract.MaxPending, ct).ConfigureAwait(false);
        // A steer the session's earlier run never read belongs here now: it joins this run's
        // first step boundary, before anything sent to this run, so it is delivered at most
        // once instead of waiting for a client to send it again (ADR 0056 amendment).
        var carried = own.Count >= RunSteerContract.MaxPending
            ? []
            : await ReadCarriedAsync(connection, transaction, run, RunSteerContract.MaxPending - own.Count, ct)
                .ConfigureAwait(false);
        if (own.Count == 0 && carried.Count == 0) return [];
        if (!await HarnessStepBoundary.IsAtStepBoundaryAsync(connection, transaction, payloads, runId, ct).ConfigureAwait(false))
            return [];

        var steers = new List<DeliveredSteer>(own.Count + carried.Count);
        foreach (var entry in carried.Concat(own))
            steers.Add(await ReadDeliveredAsync(connection, transaction, entry, ct).ConfigureAwait(false));

        var commit = RunSteerDelivery.CreateCommit(run, steers, now);
        HarnessSqliteWriteSet.ValidateCommit(run, commit);
        if (!await HarnessSqliteWriteSet.UpdateRunAsync(connection, transaction, commit, ct).ConfigureAwait(false))
            throw new HarnessStoreException("run_steer_stale");
        await payloads.InsertAsync(connection, transaction, runId, commit.Payloads, commit.Events,
            run.LastSequence + 1, commit.NextRun.UpdatedAt, ct).ConfigureAwait(false);
        await HarnessSqliteWriteSet.InsertEventsAsync(connection, transaction, runId, run.LastSequence + 1,
            commit.Events, commit.NextRun.UpdatedAt, ct).ConfigureAwait(false);

        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            UPDATE agent_run_steers SET delivered_event_id=$event,delivered_at_utc=$at
            WHERE steer_id=$steer AND delivered_event_id IS NULL
            """;
        var steerParameter = command.Parameters.Add("$steer", SqliteType.Text);
        var eventParameter = command.Parameters.Add("$event", SqliteType.Text);
        command.Parameters.AddWithValue("$at", HarnessSqliteMapper.Utc(commit.NextRun.UpdatedAt));
        for (var index = 0; index < steers.Count; index++)
        {
            steerParameter.Value = steers[index].SteerId;
            eventParameter.Value = commit.Events[index].EventId.Value;
            if (await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false) != 1)
                throw new HarnessStoreException("run_steer_stale");
        }

        // A retained steer names the run that read it, so a reopened chat attributes its images
        // to it. Its own run keeps the row, and the text payload, for a retried send to answer.
        if (carried.Count > 0)
        {
            using var carry = connection.CreateCommand();
            carry.Transaction = transaction;
            carry.CommandText = "INSERT INTO agent_run_steer_carries(steer_id,run_id) VALUES($steer,$run)";
            carry.Parameters.AddWithValue("$run", runId.Value);
            var carriedParameter = carry.Parameters.Add("$steer", SqliteType.Text);
            foreach (var entry in carried)
            {
                carriedParameter.Value = entry.SteerId;
                await carry.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }
        }

        // Each image now lives in the run as the UserImage whose id derives from its waiting
        // copy, so the waiting copy goes: an image is stored once, and the steer's image rows
        // still name it through RunSteerContract.DeliveredImagePayloadId.
        await DeleteWaitingImagesAsync(connection, transaction,
            steers.SelectMany(steer => steer.ImageSources ?? []).ToArray(), ct).ConfigureAwait(false);

        await transaction.CommitAsync(ct).ConfigureAwait(false);
        return steers;
    }

    /// <summary>One steer waiting for a run, with the run that currently holds its text.</summary>
    private sealed record WaitingSteer(string SteerId, PayloadId Payload, RunId Owner);

    private static async Task<List<WaitingSteer>> ReadPendingAsync(
        SqliteConnection connection, SqliteTransaction transaction, RunId runId, int limit, CancellationToken ct)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.Parameters.AddWithValue("$run", runId.Value);
        command.Parameters.AddWithValue("$limit", limit);
        command.CommandText = """
            SELECT steer_id,payload_id FROM agent_run_steers
            WHERE run_id=$run AND delivered_event_id IS NULL ORDER BY created_at_utc,steer_id LIMIT $limit
            """;
        var pending = new List<WaitingSteer>();
        using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
            pending.Add(new WaitingSteer(reader.GetString(0), new PayloadId(reader.GetString(1)), runId));
        return pending;
    }

    /// <summary>
    /// Steers this session's earlier runs will never read, newest last. A run that ended, or
    /// whose final reply is committed, cannot reach another model step, so its waiting steer is
    /// handed to the run in hand instead of being returned to the client.
    /// </summary>
    private static async Task<List<WaitingSteer>> ReadCarriedAsync(
        SqliteConnection connection, SqliteTransaction transaction, AgentRun run, int limit, CancellationToken ct)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.Parameters.AddWithValue("$session", run.SessionId.Value);
        command.Parameters.AddWithValue("$run", run.RunId.Value);
        command.CommandText = """
            SELECT s.steer_id,s.payload_id,s.run_id,r.state,r.history_wait_kind
            FROM agent_run_steers s JOIN agent_runs r ON r.run_id=s.run_id
            WHERE r.session_id=$session AND s.run_id<>$run AND s.delivered_event_id IS NULL
            ORDER BY s.created_at_utc,s.steer_id
            """;
        var carried = new List<WaitingSteer>();
        using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            if (carried.Count == limit) break;
            var kind = reader.IsDBNull(4) ? (HistoryWaitKind?)null : (HistoryWaitKind)reader.GetInt32(4);
            var status = new HarnessRunStatus((HarnessRunState)reader.GetInt32(3), kind);
            if (!NeverReadsSteers(status)) continue;
            carried.Add(new WaitingSteer(reader.GetString(0), new PayloadId(reader.GetString(1)),
                new RunId(reader.GetString(2))));
        }

        return carried;
    }

    private async Task<DeliveredSteer> ReadDeliveredAsync(
        SqliteConnection connection, SqliteTransaction transaction, WaitingSteer entry, CancellationToken ct)
    {
        var content = await payloads.ReadForModelAsync(connection, transaction, entry.Owner, entry.Payload, ct)
            .ConfigureAwait(false);
        var images = new List<string>();
        var sources = new List<PayloadId>();
        foreach (var image in await ReadImageRowsAsync(connection, transaction, entry.SteerId, ct).ConfigureAwait(false))
        {
            var imageContent = await payloads.ReadForModelAsync(connection, transaction, entry.Owner, image.PayloadId, ct)
                .ConfigureAwait(false);
            images.Add(Encoding.UTF8.GetString(imageContent.Plaintext.Span));
            sources.Add(image.PayloadId);
        }

        return new DeliveredSteer(entry.SteerId, Encoding.UTF8.GetString(content.Plaintext.Span), images, sources);
    }

    private static PayloadId NewPayloadId() => new("payload_" + Guid.NewGuid().ToString("N"));

    private static async Task DeleteWaitingImagesAsync(
        SqliteConnection connection, SqliteTransaction transaction, IReadOnlyList<PayloadId> waiting, CancellationToken ct)
    {
        foreach (var chunk in waiting.Chunk(128))
        {
            using var delete = connection.CreateCommand();
            delete.Transaction = transaction;
            var names = chunk.Select((_, index) => "$image" + index).ToArray();
            // By payload id alone: a retained steer's waiting image belongs to the earlier run
            // that stored it, while its delivered copy now lives in the run that read the steer.
            delete.CommandText =
                $"DELETE FROM agent_payloads WHERE kind=$kind AND payload_id IN ({string.Join(',', names)})";
            delete.Parameters.AddWithValue("$kind", (int)HarnessPayloadKind.SteerImage);
            for (var index = 0; index < chunk.Length; index++) delete.Parameters.AddWithValue(names[index], chunk[index].Value);
            await delete.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }
    }

    private static async Task<IReadOnlyList<(PayloadId PayloadId, string Sha256)>> ReadImageRowsAsync(
        SqliteConnection connection, SqliteTransaction transaction, string steerId, CancellationToken ct)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.Parameters.AddWithValue("$steer", steerId);
        command.CommandText = "SELECT payload_id,sha256 FROM agent_run_steer_images WHERE steer_id=$steer ORDER BY ordinal";
        var rows = new List<(PayloadId, string)>();
        using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
            rows.Add((new PayloadId(reader.GetString(0)), reader.GetString(1)));
        return rows;
    }
}
