using RuAgent.Client;
using RuAgent.Protocol.Harness;

namespace RuAgent.Cli.Tui;

public sealed partial class TuiTranscript
{
    public void ApplyActivity(AgentActivityModel activity)
    {
        ArgumentNullException.ThrowIfNull(activity);

        switch (activity.Kind)
        {
            case AgentActivityKind.Thinking:
                if (activity.State == AgentActivityState.Started)
                {
                    _status.SetState(TuiRunState.Thinking);
                    OpenThinkingRow(activity);
                }
                else
                {
                    SettleThinkingRow(activity);
                }

                return;

            // The model's own sentence between tool calls. The Desktop feed gives it a row
            // of its own; without one the terminal showed nothing while the run narrated,
            // and a reopened session then replayed that same text as assistant prose.
            case AgentActivityKind.Narration:
                WriteNarration(activity.Detail);
                return;

            // The user's steer, where the model received it (ADR 0056).
            // The user's message, where the run read it (ADR 0056).
            case AgentActivityKind.Steer:
                WriteSteer(activity.Detail);
                return;

            case AgentActivityKind.Compaction:
                if (activity.State is AgentActivityState.Started or AgentActivityState.Waiting)
                {
                    _status.SetState(_fullScreenCards ? TuiRunState.Compacting : TuiRunState.Thinking);
                    return;
                }
                if (activity.State == AgentActivityState.Failed)
                {
                    TuiDebug.Log("compaction", $"failed code={activity.SafeCode}");
                    Notice("context compaction failed · retry the turn; if it repeats, start a fresh session",
                        TuiToken.Err);
                }
                else
                {
                    var parts = new List<string> { "context compacted" };
                    if (activity.Count is { } count)
                    {
                        parts.Add(count == 1 ? "1 item" : $"{count} items");
                    }

                    if (activity.DurationMs is { } duration)
                    {
                        parts.Add(FormatDuration(duration));
                    }

                    Notice(string.Join(" · ", parts), TuiToken.Brand2);
                }

                if (_fullScreenCards) _status.SetState(TuiRunState.WaitingModel);
                return;

            case AgentActivityKind.Retry:
                if (_fullScreenCards)
                {
                    var action = AgentRetryCopy.Started(activity.SafeCode, null);
                    var target = HasToolContext(activity) ? BuildTarget(activity) : null;
                    var parts = new List<string> { action.ToLowerInvariant() };
                    if (target is not null) parts.Add(target);
                    if (activity.Count is > 0) parts.Add($"attempt {activity.Count}");
                    Notice(string.Join(" · ", parts), TuiToken.Warn);
                    _status.SetActivity(action, target);
                    _status.SetState(TuiRunState.Retrying);
                }
                else
                {
                    var target = RetryTarget(activity);
                    var reason = AgentRetryCopy.Notice(activity.SafeCode);
                    Notice(string.IsNullOrWhiteSpace(target) ? reason : $"{reason} · {target}",
                        TuiToken.Warn);
                }
                return;

            case AgentActivityKind.Status:
                if (!string.IsNullOrWhiteSpace(activity.ToolDisplay))
                {
                    ApplyToolActivity(activity);
                    return;
                }
                // Subagent waits are announced by the subagent strip and its transition
                // lines; a notice per wait (and per check-in) only repeated that.
                if (activity.SafeCode is "frames_dropped" or "waiting_subagents"
                    or "subagent_wait_timeout" or "subagent_wait_completed") return;
                // A status row exists to explain something. "ok" explains nothing, and a
                // raw code ("subagent_spawned") is not a sentence; the Desktop feed hides
                // the first and words the second. A failure is never hidden.
                if (TuiActivityLabels.IsSilentStatus(activity.State, activity.SafeCode)) return;
                var status = TuiActivityLabels.StatusText(activity.SafeCode);
                if (status is null)
                {
                    // A failure is never hidden, even when its code has no sentence yet. The
                    // code itself is a machine token; the transcript says what happened and
                    // leaves the token to the debug log (the Host log carries it too).
                    if (activity.State != AgentActivityState.Failed) return;
                    TuiDebug.Log("activity", $"failed status code={activity.SafeCode}");
                    status = "stopped unexpectedly · check the logs";
                }

                Notice(status, activity.State == AgentActivityState.Failed ? TuiToken.Err : TuiToken.Line);
                return;

            case AgentActivityKind.Todo:
                if (activity.State == AgentActivityState.Completed && activity.Todos is { } todos) ApplyTodos(todos);
                if (!string.IsNullOrWhiteSpace(activity.ToolDisplay)) ApplyToolActivity(activity);
                return;

            case AgentActivityKind.Explore:
            case AgentActivityKind.Search:
            case AgentActivityKind.Analyze:
            case AgentActivityKind.Edit:
            case AgentActivityKind.Terminal:
            case AgentActivityKind.Web:
            case AgentActivityKind.Mcp:
            case AgentActivityKind.Computer:
            case AgentActivityKind.Skill:
            case AgentActivityKind.Program:
            case AgentActivityKind.Advisor:
            case AgentActivityKind.Deliverable:
                ApplyToolActivity(activity);
                return;

            default:
                return;
        }
    }

    /// <summary>
    /// The user's steer, at the point the model received it, written as the user's own
    /// message: the same <c>❯</c> rows and user style as a prompt the user sent, because it
    /// is one, not a row of the model's work. Files it carried show as <c>[file n: name]</c>.
    /// </summary>
    private void WriteSteer(string? detail)
    {
        if (string.IsNullOrWhiteSpace(detail)) return;
        if (!_atLineStart)
        {
            _surface.Line();
            _atLineStart = true;
        }

        // The steer carries its own blank rows above and below.
        _lastBlock = TranscriptBlock.None;

        // Line by line like a sent prompt's echo, each file and image as one label instead of
        // its inlined text or the Host's image note; each line is sanitized as untrusted text.
        var (written, imageCount) = AgentSteerText.Split(detail);
        var (typed, labels) = ChatPromptEcho.SplitStored(written);
        var typedLines = typed.Length == 0
            ? Array.Empty<string>()
            : typed.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');
        var imageLabels = Enumerable.Range(1, imageCount).Select(index => $"[image {index}]");
        var lines = typedLines.Concat(labels).Concat(imageLabels).Select(TuiText.SanitizeUntrusted).ToArray();
        if (_surface.Presentation is not null)
        {
            var rows = new List<TranscriptLine> { TranscriptLine.Plain(string.Empty, TranscriptRole.User) };
            for (var index = 0; index < lines.Length; index++)
            {
                var bounded = TuiText.SafeCut(lines[index], 16_000).TrimEnd();
                rows.Add(TranscriptLine.Plain((index == 0 ? "  ❯ " : "    ") + bounded, TranscriptRole.User, TuiToken.Bright));
            }

            rows.Add(TranscriptLine.Plain(string.Empty, TranscriptRole.User));
            foreach (var row in rows) _surface.AppendPresentation(row);
            return;
        }

        var plain = new List<string> { string.Empty };
        for (var index = 0; index < lines.Length; index++)
            plain.Add(TuiPalette.Paint(index == 0 ? "  ❯ " : "    ", TuiToken.Line)
                + TuiPalette.Paint(TuiText.SafeCut(lines[index], 16_000).TrimEnd(), TuiToken.Bright));
        plain.Add(string.Empty);
        WriteLines(string.Join("\n", plain));
    }

    /// <summary>
    /// One dim row per narration line, guttered like feed content so the model's aside
    /// reads apart from the answer it precedes.
    /// </summary>
    private void WriteNarration(string? detail)
    {
        if (string.IsNullOrWhiteSpace(detail)) return;
        var flat = Escape(detail);
        if (flat.Length == 0) return;
        foreach (var line in flat.Split('\n'))
        {
            var bounded = TuiText.SafeCut(line, 16_000).TrimEnd();
            if (bounded.Length == 0) continue;
            if (_surface.Presentation is not null) MetaRow(string.Empty, bounded, TuiToken.Soft);
            else MetaRow("│ ", bounded, TuiToken.Meta);
        }
    }

    /// <summary>
    /// Opens the step's thinking row before the answer it precedes streams.
    /// </summary>
    /// <remarks>
    /// The Host closes a model step only after the assistant text has already reached the
    /// transcript, so announcing the thought on completion put "Thought 6.1s" under the
    /// reply it introduced. The row opens live and settles in place, the way the Desktop
    /// feed does it. A plain output surface cannot rewrite a row, so it keeps the
    /// completion-only path below.
    /// </remarks>
    private void OpenThinkingRow(AgentActivityModel activity)
    {
        if (_surface.Presentation is null || !_thinkingRows.Add(activity.ActivityId)) return;
        SeparateBlock(TranscriptBlock.Thought);
        // The live row already names this phase "Thinking" with its spinner and elapsed
        // clock. Keep the opening placeholder hidden so the transcript does not stack a
        // second plain "Thinking" line above it; on settlement this row is replaced in
        // place with the timed "Thought ..." above the answer it introduced.
        var row = new TranscriptRunBuilder()
            .Append("  ")
            .Append("Thinking", TuiToken.Meta)
            .Line(TranscriptRole.Meta) with { Hidden = true };
        _surface.AppendActivityPresentation(activity.ActivityId, row, null);
    }

    /// <summary>
    /// Settles the thinking row opened for this step, or announces it here when the
    /// surface never opened one (a plain writer, or a replayed turn that keeps only the
    /// final state).
    /// </summary>
    private void SettleThinkingRow(AgentActivityModel activity)
    {
        var failed = activity.State == AgentActivityState.Failed;
        var text = failed
            ? "Thought stopped"
            : activity.DurationMs switch
            {
                null => "Thought",
                < 1000 => "Thought briefly",
                var duration => "Thought " + TuiStatusLine.FormatElapsed(duration.Value / 1000d),
            };

        var opened = _thinkingRows.Remove(activity.ActivityId);
        if (_surface.Presentation is { } presentation)
        {
            // On the screen the row is the way into the reasoning: it keeps its text and
            // opens on a click. A thought with nothing to read leaves no row at all.
            var details = ReasoningLines(activity.Detail);
            var row = new TranscriptRunBuilder()
                .Append("  ")
                .Append(text, failed ? TuiToken.Err : TuiToken.Meta)
                .Line(TranscriptRole.Meta) with { Hidden = details.Length == 0 && !failed };
            if (opened) presentation.UpdateActivityPresentation(activity.ActivityId, row, details);
            else if (details.Length > 0)
            {
                Flush();
                SeparateBlock(TranscriptBlock.Thought);
                presentation.AppendActivityPresentation(activity.ActivityId, row, null);
                presentation.UpdateActivityPresentation(activity.ActivityId, row, details);
            }

            return;
        }

        var announced = !failed && activity.DurationMs is >= 1000;
        if (announced)
        {
            Flush();
            MetaRow("◦ ", text, TuiToken.Meta);
        }

        if (!string.IsNullOrWhiteSpace(activity.Detail)) RetainThinking(activity.Detail, announced);
    }

    private static string[] ReasoningLines(string? detail)
    {
        if (string.IsNullOrWhiteSpace(detail)) return [];
        var flat = Escape(detail);
        return flat.Length == 0 ? [] : flat.Split('\n').Select(line => "    " + TuiText.SafeCut(line, 16_000)).ToArray();
    }

    private void ApplyToolActivity(AgentActivityModel activity)
    {
        if (_settledActivityIds.Contains(activity.ActivityId))
        {
            UpdateSettledTool(activity);
            return;
        }
        var index = _pendingTools.FindIndex(tool => tool.ActivityId == activity.ActivityId);

        switch (activity.State)
        {
            case AgentActivityState.Started:
                if (index < 0) _pendingTools.Add(DescribeTool(activity));
                TrimPending();
                _status.SetState(TuiRunState.Tool);
                _status.SetActivity(TuiToolVerbs.Present(activity.Kind, activity.ToolDisplay), BuildTarget(activity));
                return;

            case AgentActivityState.Completed:
            case AgentActivityState.Failed:
                if (index >= 0)
                {
                    _pendingTools[index] = MergeTool(_pendingTools[index], activity);
                }
                else
                {
                    _pendingTools.Add(DescribeTool(activity));
                    TrimPending();
                }

                return;

            default:
                return;
        }
    }

    private void UpdateSettledTool(AgentActivityModel activity)
    {
        if ((!_fullScreenCards && _surface.Presentation is null) || activity.State is not (AgentActivityState.Completed or AgentActivityState.Failed)
            || !_settledToolRows.TryGetValue(activity.ActivityId, out var previous)) return;
        var detail = MergeTool(previous, activity);
        // A later generic success must not erase an already reported failure for
        // this activity. A retry is a distinct activity, with its own outcome.
        if (_surface.Writer is ITranscriptToolResultFilter
            && ToolStatus(previous) == ToolLineStatus.Failed && ToolStatus(detail) == ToolLineStatus.Ok) return;
        _settledToolRows[activity.ActivityId] = detail;
        var status = ToolStatus(detail);
        if (_surface.Presentation is { } presentation)
        {
            UpdateGroupWork(previous, detail);
            presentation.UpdateActivityPresentation(activity.ActivityId, TuiToolRow.ComposePresentation(status,
                ActionLabel(detail, status), detail.Target, InspectorMetrics(detail), Width), null);
            // A late failure on a row that first settled as a compact success names its reason.
            if (_surface.Writer is ITranscriptToolResultFilter && status == ToolLineStatus.Failed
                && ToolStatus(previous) == ToolLineStatus.Ok && ResultLine(status, detail.SafeCode) is { } reason)
                WriteResultLine(reason);
        }
        else if (_surface.Writer is ITranscriptActivityWriter screen) screen.UpdateToolRow(activity.ActivityId, TuiToolRow.Compose(status,
            detail.Display ?? TitleCase(detail.Verb), detail.Target, ToolRowMetrics(detail), Width));
    }

    private void TrimPending()
    {
        while (_pendingTools.Count > 32)
        {
            _pendingTools.RemoveAt(0);
        }
    }

    private static string? BuildTarget(AgentActivityModel activity)
    {
        // A search the free engines answered because the user's search key failed says so.
        if (activity.Kind == AgentActivityKind.Web && activity.ToolDisplay == "Web search"
            && !string.IsNullOrWhiteSpace(activity.Detail))
            return ChatDisplayText.Sanitize(WebSearchFallbackActivity.OneLine(activity.Detail), 240);
        if ((activity.ToolDisplay is "Search" or "Search files" or "Fetch" or "Goal"
                || activity.Kind is AgentActivityKind.Web or AgentActivityKind.Mcp
                    or AgentActivityKind.Computer or AgentActivityKind.Skill or AgentActivityKind.Advisor)
            && !string.IsNullOrWhiteSpace(activity.Detail))
            return ChatDisplayText.Sanitize(activity.Detail, 160);
        // A finished question shows what was asked and what the user answered.
        if (activity.ToolDisplay == AgentQuestionActivity.ToolDisplay && !string.IsNullOrWhiteSpace(activity.Detail))
            return ChatDisplayText.Sanitize(AgentQuestionActivity.OneLine(activity.Detail), 160);
        // A presented file (ADR 0070) shows its workspace path, then what the model said it is.
        if (activity.Kind == AgentActivityKind.Deliverable && (activity.RelativePath ?? activity.FileName) is { Length: > 0 } presented)
        {
            var path = TuiText.Truncate(Escape(presented), 120);
            return string.IsNullOrWhiteSpace(activity.Detail)
                ? path
                : $"{path} — {TuiText.Truncate(Escape(ChatDisplayText.Sanitize(activity.Detail, 200)), 120)}";
        }
        if (activity.Kind == AgentActivityKind.Terminal && !string.IsNullOrWhiteSpace(activity.Detail))
        {
            // The row keeps the start and end of a long target, so the remaining
            // statement count survives truncation next to the command it follows.
            var (head, more) = TuiActivityLabels.CommandHead(activity.Detail);
            var shown = TuiText.Truncate(Escape(head), 160);
            return more > 0 ? $"{shown}  (+{more} more)" : shown;
        }
        if (!string.IsNullOrWhiteSpace(activity.FileName))
        {
            return activity.LineStart is { } start && activity.LineEnd is { } end && end >= start
                ? $"{activity.FileName}:{start}-{end}"
                : activity.FileName;
        }

        if (!string.IsNullOrWhiteSpace(activity.Symbol))
        {
            return activity.Symbol;
        }

        // A bare count is not a target: the metrics column already carries "5 files" or
        // "12 matches", so repeating it here printed the same number twice on one row.
        return null;
    }

    private static string RetryTarget(AgentActivityModel activity) =>
        activity.FileName is { Length: > 0 } fileName
            ? fileName
            : activity.Symbol is { Length: > 0 } symbol
                ? symbol
                : "tool";

    // ------------------------------------------------------------------
    // Durable events: the authoritative record.
    // ------------------------------------------------------------------

    private void SettleTool(HarnessSafeEventEnvelope envelope)
    {
        ToolDetail? detail = null;
        // Durable results keep proposal order; completion metadata updates that
        // proposal by activity ID, even when transient completions arrive out of order.
        if (_pendingTools.Count > 0)
        {
            detail = _pendingTools[0];
            _pendingTools.RemoveAt(0);
            _settledActivityIds.Enqueue(detail.ActivityId);
            while (_settledActivityIds.Count > 64) _settledActivityIds.Dequeue();
        }

        // The public envelope's status describes the RUN, not this tool's
        // outcome. A running/completed run must not paint every tool as failed
        // (or every failed tool as successful). Typed activity carries the result.
        var filterSuccesses = _surface.Writer is ITranscriptToolResultFilter;
        var status = envelope.Status.ToLowerInvariant() switch
        {
            "succeeded" => ToolLineStatus.Ok,
            _ when detail?.State == AgentActivityState.Completed => ToolLineStatus.Ok,
            _ when detail?.State == AgentActivityState.Failed => ToolLineStatus.Failed,
            _ => ToolLineStatus.Unknown,
        };
        // Native filtering must never conceal contradictory failure evidence.
        // Append-only adapters retain their existing legacy envelope interpretation.
        if (filterSuccesses && detail is not null && ToolStatus(detail) == ToolLineStatus.Failed)
            status = ToolLineStatus.Failed;
        if (status == ToolLineStatus.Ok && detail is not null && ToolStatus(detail) == ToolLineStatus.Unknown)
            detail = detail with { State = AgentActivityState.Completed };
        var failed = status == ToolLineStatus.Failed;

        var target = detail?.Target;
        var resultLine = ResultLine(status, failed && detail is not null
            && detail.SafeCode is not ("started" or "succeeded" or "ok" or "failed" or "error")
            ? detail.SafeCode : envelope.SafeSummary);
        // "process exit nonzero" under a row that already says "failed · exit 1" repeats it.
        // A real reason (timeout, denial, invalid plan) still gets its line.
        if (detail?.ExitCode is not null && detail.SafeCode is "process_exit_nonzero" or "process_failed" or "exit_nonzero")
            resultLine = null;

        // A dropped transient frame leaves no target: the bounded safe code is the only
        // auditable detail the durable stream carries, so it takes the target column.
        // A known tool with no target (terminal_read, terminal_stop) keeps an empty column:
        // its summary is a policy class ("read_only"), not something it acted on.
        // The native screen keeps a successful tool to its one compact row: no result line
        // and no diff, so the turn reads as what was done rather than every output.
        var compactSuccess = status == ToolLineStatus.Ok && filterSuccesses;
        if (!compactSuccess && !failed && detail is null && string.IsNullOrWhiteSpace(target) && !string.IsNullOrWhiteSpace(envelope.SafeSummary))
        {
            var safe = Escape(envelope.SafeSummary);
            if (_fullScreenCards)
            {
                target = TuiText.Truncate(safe, 60);
            }
            else
            {
                target = safe;
                _retained.Add("    " + target);
            }
        }

        if (_fullScreenCards || _surface.Presentation is not null)
        {
            WriteToolRow(status, detail, target);
            if (resultLine is not null && !compactSuccess)
            {
                WriteResultLine(resultLine);
            }
        }
        else
        {
            var display = string.IsNullOrWhiteSpace(detail?.Display)
                ? TitleCase(detail?.Verb ?? "tool")
                : detail!.Display!;
            WriteLines(TuiToolRow.Compose(status, display, target,
                detail is null ? null : ToolRowMetrics(detail), Width));
            if (resultLine is not null)
            {
                WriteResultLine(resultLine);
            }
        }

        // Diagnostic receipts retain bounded diffs; a compact success shows none.
        // Plain logs keep their existing result output.
        if (!compactSuccess) ApplyDiffText(envelope.SafeSummary, Width);

        _toolsSettled++;
        RecordGroupWork(detail, status);
        _status.AddTool();
        var pending = _pendingTools.FirstOrDefault(tool => tool.State is AgentActivityState.Started or AgentActivityState.Waiting);
        if (pending is null) _status.SetActivity(null);
        else _status.SetActivity(pending.LiveVerb, pending.Target);
        _status.SetState(pending is null
            ? _fullScreenCards ? TuiRunState.WaitingModel : TuiRunState.Thinking
            : TuiRunState.Tool);
    }

    /// <summary>
    /// The settled tool result: one inline row with the display name, target and bounded
    /// metrics. The row carries no hidden inspector; Ctrl+O belongs to reasoning only.
    /// </summary>
    private void WriteToolRow(ToolLineStatus status, ToolDetail? detail, string? target)
    {
        if (_surface.Presentation is not null)
        {
            WriteNativeTool(detail, status, target);
            return;
        }
        var display = string.IsNullOrWhiteSpace(detail?.Display)
            ? TitleCase(detail?.Verb ?? "tool")
            : detail!.Display!;
        var meta = ComposeToolRowMeta(detail?.Count, detail?.Added, detail?.Removed, detail?.Display ?? detail?.Verb);
        if (detail?.DurationMs is > 0)
            meta = string.IsNullOrWhiteSpace(meta) ? FormatDuration(detail.DurationMs.Value)
                : meta + " · " + FormatDuration(detail.DurationMs.Value);
        meta = WithSearchFallbackLabel(detail, meta);

        // The count-derived target ("3 results") would duplicate the "(3 matches)" meta.
        if (detail?.Count is not null
            && target is not null
            && (target.EndsWith(" result", StringComparison.Ordinal)
                || target.EndsWith(" results", StringComparison.Ordinal)))
        {
            target = null;
        }

        TrimRetained();
        var row = TuiToolRow.Compose(status, display, target, meta, Width);
        if (detail is not null && _surface.Writer is ITranscriptActivityWriter)
        {
            _surface.WriteActivityLine(detail.ActivityId, row);
            _settledToolRows[detail.ActivityId] = detail;
        }
        else WriteLines(row);
    }

    private static string? ToolRowMetrics(ToolDetail detail, bool includeExitCode = false)
    {
        var meta = ComposeToolRowMeta(detail.Count, detail.Added, detail.Removed, detail.Display ?? detail.Verb);
        if (detail.DurationMs is > 0)
            meta = string.IsNullOrWhiteSpace(meta) ? FormatDuration(detail.DurationMs.Value)
                : meta + " · " + FormatDuration(detail.DurationMs.Value);
        if (includeExitCode && detail.ExitCode is { } code)
            meta = string.IsNullOrWhiteSpace(meta) ? $"exit {code}" : $"exit {code} · " + meta;
        return WithSearchFallbackLabel(detail, meta);
    }

    /// <summary>
    /// Leads the metrics with "free engines used" for a search the user's own key could not
    /// answer: first, so a narrow row that drops later metrics and cuts the notice still says so.
    /// </summary>
    private static string? WithSearchFallbackLabel(ToolDetail? detail, string? meta)
    {
        if (detail?.SearchFellBack != true) return meta;
        return string.IsNullOrWhiteSpace(meta) ? WebSearchFallbackActivity.Label : WebSearchFallbackActivity.Label + " · " + meta;
    }

    /// <summary>
    /// Metrics suffix for an inline tool row: counts and diff stats, no duration. The unit
    /// follows the tool (a read reports lines, a search matches); without a display name the
    /// historical "matches" wording is kept so the API stays compatible with older callers.
    /// </summary>
    public static string? ComposeToolRowMeta(int? count, int? added, int? removed, string? display = null)
    {
        var parts = new List<string>();
        if (count is { } value)
        {
            parts.Add($"{value} {UnitFor(display, value)}");
        }

        if (added is > 0 || removed is > 0)
        {
            parts.Add($"+{added ?? 0} −{removed ?? 0}");
        }

        return parts.Count == 0 ? null : string.Join("  ", parts);
    }

    private static string UnitFor(string? display, int count)
    {
        var name = display?.Trim().ToLowerInvariant();
        var (singular, plural) = name switch
        {
            null => ("match", "matches"),
            "read" or "view" or "read_file" or "cat" or "open" => ("line", "lines"),
            "edit" or "edit_file" or "apply_patch" or "write" or "write_file" => ("line", "lines"),
            "grep" or "search" or "web_search" or "find" or "searching" or "searched" => ("match", "matches"),
            "glob" or "list" or "ls" or "explore" or "search files" or "searching files" or "searched files" => ("file", "files"),
            "terminal" or "bash" or "run" or "shell" => ("line", "lines"),
            _ => ("item", "items"),
        };
        return count == 1 ? singular : plural;
    }

    private static string TitleCase(string value) =>
        string.IsNullOrEmpty(value) ? "Tool" : char.ToUpperInvariant(value[0]) + value[1..];

    /// <summary>
    /// The one-line reason under a failed tool. It comes from the durable event's safe
    /// summary (for example <c>exit_1</c>), which is bounded and never contains output;
    /// successful tools have no such line because their summary is a policy class, not a
    /// result.
    /// </summary>
    private static string? ResultLine(ToolLineStatus status, string? safeSummary)
    {
        if (status != ToolLineStatus.Failed || string.IsNullOrWhiteSpace(safeSummary))
        {
            return null;
        }

        var text = ChatDisplayText.Sanitize(safeSummary.Replace('_', ' '), 80).Trim();
        if (text.Length == 0)
        {
            return null;
        }

        var lower = text.ToLowerInvariant();
        if (lower is "failed" or "error" or "tool failed" or "succeeded" or "ok"
            or "process exit nonzero" or "process failed" or "exit nonzero")
        {
            return null;
        }

        // A bare exit code repeats the failed row's red paint and proposes no next move.
        if (lower.StartsWith("exit ", StringComparison.Ordinal)
            && int.TryParse(lower[5..].Trim(), out _))
        {
            return null;
        }

        return text;
    }

    private void WriteResultLine(string text)
    {
        if (_surface.Presentation is not null)
        {
            _surface.AppendPresentation(new TranscriptRunBuilder()
                .Append("    └ ", TuiToken.Line)
                .Append(text, TuiToken.Meta)
                .Line(TranscriptRole.Meta));
        }
        else
        {
            WriteLines(TuiPalette.Paint("    └ ", TuiToken.Line) + TuiPalette.Paint(text, TuiToken.Meta));
        }
    }

    private void WriteMetaLine(string text, TuiToken token)
    {
        if (_surface.Presentation is not null)
        {
            _surface.AppendPresentation(TranscriptLine.Plain(text, TranscriptRole.Meta, token));
        }
        else
        {
            WriteLines(TuiPalette.Paint(text, token));
        }
    }

    // ------------------------------------------------------------------
    // Diffs (bounded) and expansion.
    // ------------------------------------------------------------------
}
