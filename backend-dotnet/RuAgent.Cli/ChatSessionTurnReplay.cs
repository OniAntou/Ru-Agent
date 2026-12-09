using System.Collections.Immutable;
using System.Text.Json;
using RuAgent.Client;
using RuAgent.Protocol.Harness;
using RuAgent.Protocol.Providers;

namespace RuAgent.Cli;

/// <summary>One finished or running turn of a reopened session, with its durable record.</summary>
internal sealed record ChatReplayTurn(
    string? RunId,
    ImmutableArray<string> Prompts,
    ImmutableArray<string> Replies,
    GetAgentRunResponse? Run = null,
    AgentRunActivityReplay? Activity = null);

/// <summary>
/// Loads the newest turns of a session with each run's activity record, so a reopened
/// session can redraw them through the live renderer instead of as bare text.
/// </summary>
internal static class ChatSessionTurnReplay
{
    // The same newest page the Desktop opens with. The transcript's own retention
    // budget (TgTranscriptView.MaxRetainedRows) decides how much of it stays on screen.
    private const int PageMessages = 200;
    private const int MaximumConcurrentReads = 4;
    private const int MaxMessageChars = 100_000;

    /// <returns>The turns, or null when the message page cannot be read (callers fall back to text).</returns>
    public static async Task<ImmutableArray<ChatReplayTurn>?> LoadAsync(
        SessionApiClient sessions, AgentApiClient agents, string sessionId, CancellationToken cancellationToken,
        IReadOnlyList<GetAgentRunResponse>? knownRuns = null)
    {
        JsonElement page;
        try
        {
            page = await sessions.GetMessagePageAsync(sessionId, limit: PageMessages, cancellationToken: cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception) { return null; }

        var turns = Group(page);
        // A live summary can finish while messages are loading. Only terminal
        // snapshots are immutable enough to reuse for the detailed transcript.
        var summaries = knownRuns?.Where(run => run.SessionId == sessionId && run.TerminalAt is not null)
            .ToDictionary(run => run.RunId, StringComparer.Ordinal);
        var loaded = new ChatReplayTurn[turns.Count];
        using var gate = new SemaphoreSlim(MaximumConcurrentReads);
        await Task.WhenAll(turns.Select((turn, index) => LoadTurnAsync(index, turn))).ConfigureAwait(false);
        return [.. loaded];

        async Task LoadTurnAsync(int index, ChatReplayTurn turn)
        {
            loaded[index] = turn;
            if (turn.RunId is null) return;
            await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                var run = summaries?.GetValueOrDefault(turn.RunId)
                    ?? await agents.GetRunAsync(turn.RunId, cancellationToken).ConfigureAwait(false);
                if (run.SessionId != sessionId) return;
                AgentRunActivityReplay? activity = null;
                if (run.TerminalAt is not null)
                    activity = await agents.ListRunActivityReplayAsync(turn.RunId, cancellationToken).ConfigureAwait(false);
                loaded[index] = turn with { Run = run, Activity = activity };
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch (Exception)
            {
                // A damaged record keeps the turn's text; the other turns still draw.
            }
            finally
            {
                gate.Release();
            }
        }
    }

    /// <summary>Groups ordered messages into turns by the run that produced them.</summary>
    internal static List<ChatReplayTurn> Group(JsonElement page)
    {
        var turns = new List<(string? RunId, List<string> Prompts, List<string> Replies)>();
        if (page.ValueKind != JsonValueKind.Object
            || !page.TryGetProperty("messages", out var messages) || messages.ValueKind != JsonValueKind.Array)
            return [];

        foreach (var message in messages.EnumerateArray())
        {
            if (message.ValueKind != JsonValueKind.Object) continue;
            var role = Text(message, "role")?.Trim().ToLowerInvariant();
            var content = Text(message, "content")?.Trim();
            if (role is not ("user" or "ai" or "assistant") || string.IsNullOrWhiteSpace(content)) continue;
            var runId = Text(message, "source_run_id");
            if (string.IsNullOrWhiteSpace(runId)) runId = null;
            if (content.Length > MaxMessageChars) content = Tui.TuiText.SafeCut(content, MaxMessageChars).TrimEnd() + " …";

            var startsTurn = turns.Count == 0
                || !string.Equals(turns[^1].RunId, runId, StringComparison.Ordinal)
                || runId is null && role == "user";
            if (startsTurn) turns.Add((runId, [], []));
            (role == "user" ? turns[^1].Prompts : turns[^1].Replies).Add(content);
        }

        return turns.Select(turn => new ChatReplayTurn(turn.RunId, [.. turn.Prompts], [.. turn.Replies])).ToList();
    }

    /// <summary>
    /// The rows a reopened turn draws above its reply. A fallback run repeats the failed run's
    /// request (ADR 0066), so its first prompt is drawn as the model change, not as the
    /// operator's words a second time; a steer the run took later is the operator's own.
    /// </summary>
    internal static (string? FallbackNotice, IEnumerable<string> Prompts) PromptRows(ChatReplayTurn turn) =>
        turn.Run is { ModelFallback: { } fallback } run && turn.Prompts.Length > 0
            ? (ModelFallbackNotice(run.ProviderModel, run.ProviderBackend, fallback.SourceCode), turn.Prompts.Skip(1))
            : (null, turn.Prompts);

    /// <summary>
    /// The line that says a run moved to the next model of the fallback chain. It names the
    /// provider too: a fallback may keep the model and change only the provider.
    /// </summary>
    internal static string ModelFallbackNotice(string? model, string? backend, string? sourceCode)
    {
        var reason = sourceCode switch
        {
            "provider_quota_exhausted" => "quota ran out",
            "provider_payment_required" => "the account needs credit",
            "provider_rate_limited" => "still rate limited after retries",
            _ => "a usage limit was reached",
        };
        var provider = string.IsNullOrWhiteSpace(backend) ? null : ProviderAliases.ShortName(backend);
        var target = string.Join(" · ", new[] { model, provider }
            .Where(part => !string.IsNullOrWhiteSpace(part))
            .Select(part => ChatDisplayText.Sanitize(part!, 96)));
        return target.Length == 0
            ? $"model fallback · {reason}"
            : $"model fallback · switched to {target} · {reason}";
    }

    /// <summary>The turns that drew an older-steps line, in the order they were drawn.</summary>
    internal static int[] TurnsWithOlderSteps(ImmutableArray<ChatReplayTurn> turns)
    {
        var indices = new List<int>();
        for (var index = 0; index < turns.Length; index++)
        {
            if (turns[index] is { RunId: not null, Run.TerminalAt: not null, Activity: { HasMore: true } })
                indices.Add(index);
        }

        return [.. indices];
    }

    /// <summary>Every older-steps line starts with this, so the transcript can find it on screen.</summary>
    internal const string OlderStepsMarker = "↑ ";

    /// <summary>
    /// The line a reopened long turn shows above its newest steps. The native terminal loads
    /// them when this line scrolls into view; line mode can only say they exist.
    /// </summary>
    internal static string OlderStepsNotice(int olderCount, bool loadsOnScroll)
    {
        var count = olderCount switch
        {
            <= 0 => "earlier steps",
            1 => "1 earlier step",
            _ => olderCount.ToString("N0", System.Globalization.CultureInfo.InvariantCulture) + " earlier steps",
        };
        return OlderStepsMarker + count + (loadsOnScroll ? " · loading as you scroll up" : " not shown");
    }

    /// <summary>True for the drawn row of an older-steps line (the transcript prefixes notes with "· ").</summary>
    internal static bool IsOlderStepsNotice(string text) =>
        text.Contains(OlderStepsMarker, StringComparison.Ordinal)
        && text.Contains("earlier step", StringComparison.Ordinal);

    /// <summary>
    /// Joins an older replay page onto a turn's record: rows in durable order, the checklist
    /// the newest page led with kept once at its own place, and the cursor of the page read.
    /// </summary>
    internal static AgentRunActivityReplay MergeOlder(AgentRunActivityReplay shown, AgentRunActivityReplay older)
    {
        ArgumentNullException.ThrowIfNull(shown);
        ArgumentNullException.ThrowIfNull(older);
        var olderIds = older.Activities.Select(row => row.ActivityId).ToHashSet(StringComparer.Ordinal);
        var rows = older.Activities
            .Concat(shown.Activities.Where(row => !olderIds.Contains(row.ActivityId)))
            .OrderBy(row => row.DurableSequence ?? long.MaxValue)
            .ToArray();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var joined = older.Transcript.Concat(shown.Transcript)
            .Where(entry => entry.ActivityId is not { } id || seen.Add(id))
            .ToList();
        // A page without narration has no entries; once another page brings some, its rows
        // would vanish from the transcript-ordered replay. Each row keeps an entry of its own.
        if (joined.Count > 0)
        {
            joined.AddRange(rows.Where(row => row.DurableSequence is not null && seen.Add(row.ActivityId))
                .Select(row => new AgentRunTranscriptEntry(row.DurableSequence!.Value, "activity", null, row.ActivityId)));
        }

        var transcript = joined.OrderBy(entry => entry.Sequence).ToArray();
        return new AgentRunActivityReplay(rows, transcript, older.HasMore, older.NextBeforeSequence, older.OlderCount);
    }

    internal static Tui.TuiTurnOutcome Outcome(string? status) => status?.ToLowerInvariant() switch
    {
        "completed" => Tui.TuiTurnOutcome.Completed,
        "cancelled" => Tui.TuiTurnOutcome.Cancelled,
        _ => Tui.TuiTurnOutcome.Failed,
    };

    internal static DateTimeOffset? Time(string? value) =>
        DateTimeOffset.TryParse(value, System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.AssumeUniversal, out var parsed) ? parsed : null;

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
