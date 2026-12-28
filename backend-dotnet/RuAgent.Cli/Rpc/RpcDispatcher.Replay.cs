using System.Collections.Immutable;
using System.Text;
using System.Text.Json.Nodes;
using RuAgent.Client;
using RuAgent.Protocol.Harness;

namespace RuAgent.Cli.Rpc;

/// <summary>
/// The turns a reopened session redraws: each prompt, the run's own tool and thinking rows
/// with its narration in record order, and how the run ended. The order follows the CLI's
/// own replay (<see cref="Tui.TuiTranscript"/>.ReplayTurn), so a client draws items as given.
/// </summary>
public sealed partial class RpcDispatcher
{
    /// <summary>Newest turns kept per session.get.</summary>
    private const int ReplayTurnLimit = 12;

    /// <summary>Characters kept per narration or prompt item.</summary>
    private const int ReplayTextChars = 6000;

    /// <summary>Characters kept per activity detail (a command line, a query).</summary>
    private const int ReplayDetailChars = 400;

    /// <summary>
    /// Serialized characters the whole session.get answer may use, under the 1 MiB frame
    /// with room for the envelope. Oldest turns are dropped first to stay inside it.
    /// </summary>
    private const int ReplayFrameBudget = RpcProtocol.MaxFrameBytes - 64 * 1024;

    /// <returns>The turns, oldest first, or null when the record cannot be read.</returns>
    private async Task<JsonArray?> SessionTurnsAsync(string sessionId, int budget, CancellationToken ct)
    {
        ImmutableArray<ChatReplayTurn>? loaded;
        try
        {
            loaded = await ChatSessionTurnReplay.LoadAsync(_sessionClient, _agentClient, sessionId, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            // The plain messages still answer; the client falls back to them.
            return null;
        }

        if (loaded is not { } turns) return null;
        var kept = new List<JsonNode>();
        for (var i = turns.Length - 1; i >= 0 && kept.Count < ReplayTurnLimit; i--)
        {
            var node = ReplayTurnNode(turns[i]);
            // Escaped JSON is ASCII, so its length is its byte count on the wire.
            var size = node.ToJsonString().Length;
            if (size > budget) break;
            budget -= size;
            kept.Add(node);
        }

        kept.Reverse();
        return new JsonArray([.. kept]);
    }

    /// <summary>Newest runs searched for a usage report, as the CLI's own restore does.</summary>
    private const int ContextRunScan = 3;

    /// <summary>
    /// How full the context was after the session's last model step: the prompt tokens of
    /// the newest usage report and its run's context window. Null when no run recorded one.
    /// </summary>
    private async Task<JsonObject?> SessionContextAsync(string sessionId, CancellationToken ct)
    {
        try
        {
            var runs = await _agentClient.ListSessionRunsAsync(sessionId, ct).ConfigureAwait(false);
            for (int index = runs.Count - 1, scanned = 0; index >= 0 && scanned < ContextRunScan; index--, scanned++)
            {
                var run = runs[index];
                if (run.SessionId != sessionId || run.ContextWindowTokens is not > 0) continue;
                var lines = await _agentClient.ListRunEventLinesAsync(run.RunId, ct).ConfigureAwait(false);
                if (SessionUsageReplayPolicy.FindLatestUsageReport(lines) is not { } report) continue;
                var payload = await _agentClient.GetPayloadContentAsync(run.RunId, report.PayloadRef, ct).ConfigureAwait(false);
                if (payload.Kind != "modelusage" || payload.Encoding != "json") continue;
                if (!ProviderPromptTokens.TryRead(payload.Content, run.ProviderProtocol, out var prompt, out _) || prompt is not > 0)
                    continue;
                return new JsonObject { ["used"] = prompt, ["max"] = run.ContextWindowTokens };
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            // The meter is optional; the history still answers.
        }

        return null;
    }

    /// <summary>Usage reports read back, newest first, when looking for a timed one.</summary>
    private const int SpeedReportScan = 8;

    /// <summary>
    /// Output tokens per second of the session's newest timed model request, with the
    /// thresholds <see cref="GenerationSpeed"/> uses, so a reopened session shows the speed
    /// it last ran at. Null when no recent request was timed.
    /// </summary>
    private async Task<double?> SessionSpeedAsync(string sessionId, CancellationToken ct)
    {
        try
        {
            var runs = await _agentClient.ListSessionRunsAsync(sessionId, ct).ConfigureAwait(false);
            var read = 0;
            for (int index = runs.Count - 1, scanned = 0; index >= 0 && scanned < ContextRunScan; index--, scanned++)
            {
                var run = runs[index];
                if (run.SessionId != sessionId) continue;
                var lines = await _agentClient.ListRunEventLinesAsync(run.RunId, ct).ConfigureAwait(false);
                var reports = SessionUsageReplayPolicy.FindUsageReports(lines);
                for (var r = reports.Count - 1; r >= 0 && read < SpeedReportScan; r--, read++)
                {
                    if (!reports[r].IsContextReading) continue;
                    var payload = await _agentClient.GetPayloadContentAsync(run.RunId, reports[r].PayloadRef, ct).ConfigureAwait(false);
                    if (payload.Kind != "modelusage" || payload.Encoding != "json") continue;
                    if (!GenerationSpeed.TryRead(payload.Content, out var tokens, out var ms)) continue;
                    if (tokens < GenerationSpeed.MinTokens || ms < GenerationSpeed.MinMilliseconds) continue;
                    return tokens * 1000d / ms;
                }
                if (read >= SpeedReportScan) break;
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            // The speed is optional; the history still answers.
        }

        return null;
    }

    internal static JsonObject ReplayTurnNode(ChatReplayTurn turn)
    {
        var items = new JsonArray();
        var (fallbackNotice, prompts) = ChatSessionTurnReplay.PromptRows(turn);
        if (fallbackNotice is not null) items.Add(Item("note", fallbackNotice));
        foreach (var prompt in prompts) items.Add(Item("user", Cut(prompt, ReplayTextChars)));

        if (turn.Run is { TerminalAt: not null } run)
        {
            if (turn.Activity is { HasMore: true } older)
                items.Add(Item("note", ChatSessionTurnReplay.OlderStepsNotice(older.OlderCount, loadsOnScroll: false)));
            AddRecord(items, turn.Activity, turn.Replies);
            items.Add(new JsonObject
            {
                ["type"] = "end",
                ["status"] = run.Status,
                ["error_code"] = run.TerminalErrorCode,
                ["started_at"] = run.CreatedAt,
                ["ended_at"] = run.TerminalAt,
            });
        }
        else if (turn.Run is null)
        {
            // No record, or an unreadable one: the reply text is all there is.
            foreach (var reply in turn.Replies) items.Add(Item("text", Cut(reply, ReplayTextChars)));
        }
        // A run still working is drawn by the client that attaches to it.

        return new JsonObject { ["run_id"] = turn.RunId, ["items"] = items };
    }

    /// <summary>
    /// Narration and rows in record order. Consecutive narration is one paragraph, as live
    /// deltas are; the stored reply follows only when the narration did not already carry it.
    /// </summary>
    private static void AddRecord(JsonArray items, AgentRunActivityReplay? replay, IReadOnlyList<string> replies)
    {
        var activities = new Dictionary<string, AgentActivityModel>(StringComparer.Ordinal);
        foreach (var activity in replay?.Activities ?? []) activities.TryAdd(activity.ActivityId, activity);

        var content = new StringBuilder();
        var paragraph = new StringBuilder();
        var lastParagraph = string.Empty;
        void EndParagraph()
        {
            if (paragraph.Length == 0) return;
            lastParagraph = paragraph.ToString().Trim();
            items.Add(Item("text", Cut(lastParagraph, ReplayTextChars)));
            paragraph.Clear();
        }

        if (replay is { Transcript.Count: > 0 })
        {
            foreach (var entry in replay.Transcript.OrderBy(item => item.Sequence))
            {
                if (entry.Kind == "text" && !string.IsNullOrEmpty(entry.Text))
                {
                    paragraph.Append(entry.Text);
                    content.Append(entry.Text);
                }
                else if (entry.ActivityId is { } id && activities.TryGetValue(id, out var activity))
                {
                    EndParagraph();
                    items.Add(ActivityItem(activity));
                }
            }
        }
        else
        {
            // A Host older than the narration transcript returns rows only; the reply follows.
            foreach (var activity in activities.Values) items.Add(ActivityItem(activity));
        }

        EndParagraph();
        var final = replies.LastOrDefault(text => !string.IsNullOrWhiteSpace(text))?.Trim();
        if (final is not null && final != lastParagraph && final != content.ToString().Trim())
            items.Add(Item("text", Cut(final, ReplayTextChars)));
    }

    /// <summary>The row in the live agent.activity wire shape, so a client maps both alike.</summary>
    private static JsonObject ActivityItem(AgentActivityModel a)
    {
        var wire = new AgentActivityWire(
            a.ActivityId, a.Kind, a.State, a.FileName, a.LineStart, a.LineEnd, a.Symbol, a.Count, a.Added, a.Removed,
            a.DurationMs, a.SafeCode, a.ToolDisplay,
            Detail: ReplayDetail(a),
            Todos: a.Todos, DurableSequence: a.DurableSequence, ExitCode: a.ExitCode, RelativePath: a.RelativePath,
            ReasoningPayloadId: a.ReasoningPayloadId, ImagePayloadId: a.ImagePayloadId, DeliveredAt: a.DeliveredAt);
        return new JsonObject { ["type"] = "activity", ["activity"] = JsonNode.Parse(AgentActivityWireCodec.Serialize(wire)) };
    }

    private static JsonObject Item(string type, string text) => new() { ["type"] = type, ["text"] = text };

    /// <summary>
    /// A row's detail as replayed: a command or query cut to <see cref="ReplayDetailChars"/>,
    /// but an edit's before/after preview and a thinking excerpt kept whole. That preview is
    /// encoded and already bounded by <see cref="AgentEditPreviewCodec.MaximumLength"/>; a cut
    /// would leave something no client can decode. The excerpt is bounded by the Host, which
    /// names the stored reasoning only when it cut the excerpt itself; a cut here would leave
    /// a client neither the whole text nor a way to read it.
    /// </summary>
    private static string? ReplayDetail(AgentActivityModel a) =>
        a.Detail is not { } detail ? null
        : a.Kind == AgentActivityKind.Thinking ? detail
        : a.Kind == AgentActivityKind.Edit && AgentEditPreviewCodec.TryDecode(detail, out _, out _) ? detail
        : Cut(detail, ReplayDetailChars);

    private static string Cut(string text, int chars) =>
        text.Length <= chars ? text : Tui.TuiText.SafeCut(text, chars).TrimEnd() + " …";
}
