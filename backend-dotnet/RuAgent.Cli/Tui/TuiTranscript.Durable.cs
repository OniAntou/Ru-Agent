using RuAgent.Client;
using RuAgent.Protocol.Harness;

namespace RuAgent.Cli.Tui;

public sealed partial class TuiTranscript
{
    public void ApplyDurable(HarnessSafeEventEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        if (envelope.EventType.StartsWith("run.", StringComparison.Ordinal)
            && envelope.Status is "completed" or "failed" or "cancelled" or "interrupted")
            ForgetParkHistory(envelope.RunId);
        var type = envelope.EventType;
        var summary = Escape(envelope.SafeSummary);

        if (type == "run.state_changed")
        {
            if (string.Equals(envelope.Status, "completed", StringComparison.OrdinalIgnoreCase))
            {
                _sawCompletion = true;
                ClearPaused();
            }
            else if (IsParkedStatus(envelope.Status))
            {
                ParkRun(envelope);
            }
            else if (string.Equals(envelope.Status, "running", StringComparison.OrdinalIgnoreCase))
            {
                // The run resumed (approval resolved, reconciliation applied): a pause
                // recorded earlier in this turn no longer holds.
                ClearPaused();
            }

            return;
        }

        if (type == "continue.requested")
        {
            if (IsParkedStatus(envelope.Status))
            {
                ParkRun(envelope);
            }
            else if (string.Equals(envelope.Status, "running", StringComparison.OrdinalIgnoreCase))
            {
                // The "continued" commit flips the run back to Running: the parked row
                // must clear, and the frame stays silent like every other internal event.
                ClearPaused();
            }

            return;
        }

        if (type == "model.step_completed"
            && envelope.SafeSummary?.EndsWith("_advised", StringComparison.Ordinal) == true)
        {
            // The host suppressed this step's reply: a recovery note replaced it in the
            // model context and the run takes another step. The deltas already painted
            // it, but suppressed prose is audit-only by design — the rows this step
            // streamed leave the screen so the model's re-answer cannot read as the same
            // answer printed twice.
            _surface.RewindAssistantStep();
            DiscardAssistantTail();
            return;
        }

        if (type == "model.step_started")
        {
            if (_fullScreenCards && !_paused) _status.SetState(TuiRunState.WaitingModel);
            return;
        }

        if (type is "model.step_completed"
            or "prompt_receipt" or "model.usage_recorded" or "model.reasoning_recorded"
            or "tool.proposed" or "input.requested" or "context.compacted")
        {
            // Host bookkeeping, not feed rows. input.requested is answered by the approval
            // path (which prints its own notice) and context.compacted is already surfaced
            // by the compaction activity; printing the durable envelope too duplicated both.
            return;
        }

        if (type == "run.note_added")
        {
            // Internal bookkeeping: runtime-context snapshots, compaction checkpoints,
            // recovery notes and subagent inbox/apply bookkeeping all arrive as run notes.
            // They are audit records, not messages for the operator, and rendering them
            // both added noise and broke the feed block (every notice closes it).
            Tui.TuiDebug.Log("event", $"run.note_added: {summary}");
            return;
        }

        // Metadata can arrive between any two deltas. Only a visible boundary
        // may commit the unfinished Markdown line; flushing above the silent
        // event checks split sentences (and code fences) at network timing.
        Flush();

        if (_hasStreamedDelta)
        {
            if (!_atLineStart)
            {
                _surface.Line();
            }
            _surface.Line();
            // The blank row just written already separates the next block.
            _lastBlock = TranscriptBlock.None;
            _hasStreamedDelta = false;
            _atLineStart = true;
        }

        switch (type)
        {
            case "tool.execution_requested":
                _status.SetState(TuiRunState.Tool);
                return;

            case "tool.execution_completed":
                SettleTool(envelope);
                return;

            case "approval.requested":
                _status.SetState(TuiRunState.WaitingApproval);
                TuiDebug.Log("approval", $"code={summary}");
                Notice("approval needed · " + TuiText.Truncate(AgentApprovalCopy.Render(summary), 80), TuiToken.Warn);
                return;

            case "reconciliation.required":
                ParkRun(envelope);
                return;

            case "reconciliation.resolved":
                ClearPaused();
                TuiDebug.Log("reconciliation", $"settled code={summary}");
                Notice("the last change was checked · continuing", TuiToken.Brand2);
                return;

            case "transient.frames_dropped":
                TuiDebug.Log("frames", $"dropped code={summary}");
                Notice("some steps were skipped · the view may be incomplete", TuiToken.Warn);
                return;

            case "run.failed":
                _terminalCode = string.IsNullOrWhiteSpace(summary) ? "run_failed" : summary;
                return;

            default:
                TuiDebug.Log("durable", $"event={type} code={summary}");
                Notice("unrecognized update from the host · update Ru if this repeats", TuiToken.Line);
                return;
        }
    }

    private static bool IsParkedStatus(string? status) =>
        string.Equals(status, "waiting_user", StringComparison.OrdinalIgnoreCase)
        || string.Equals(status, "reconciliation_required", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// A park now only appears when replaying a run an older build parked: Continue was
    /// removed, so the next step is a new message, which starts a fresh run.
    /// </summary>
    private const string NewMessageAdvice = "send a new message to keep going";

    /// <summary>
    /// The one parked-run line: the human reason with its safe code plus the next step. Static so the session-open adoption prints the exact same copy a live
    /// park does instead of a near-duplicate that only looks right.
    /// </summary>
    public static string FormatParkedNotice(string runId, string? summary = null, bool repeated = false)
    {
        var reason = ParkReasonCode(summary);
        if (repeated)
            return $"run parked again · {ParkLabel(reason) ?? "reason pending"} · {NewMessageAdvice}";
        return reason is null
            ? $"run parked · {NewMessageAdvice}"
            : $"run parked · {ParkLabel(reason)} · {ParkAction(runId, reason)}";
    }

    private static string? ParkReasonCode(string? code) =>
        string.IsNullOrWhiteSpace(code) || code is "waiting_user" or "reconciliation_required"
            ? null : code.Trim();

    /// <summary>
    /// The human reason for a paused run. The wire code stays in the debug log and the
    /// Host log, where a bug report can find it; the transcript says what happened
    /// instead of printing the token.
    /// </summary>
    private static string? ParkLabel(string? reason)
    {
        if (reason is null)
        {
            return null;
        }

        TuiDebug.Log("park", $"code={reason}");
        return AgentParkReasonCopy.TryGet(reason, out var copy) && copy is not null
            ? copy.Headline
            : "paused by the host";
    }

    private static string ParkAction(string runId, string reason, bool repeated = false)
    {
        if (repeated)
        {
            return NewMessageAdvice;
        }

        var advice = AgentParkReasonCopy.TryGet(reason, out var copy) && copy is not null
            ? copy.Advice + " · "
            : string.Empty;
        return advice + NewMessageAdvice;
    }

    /// <summary>
    /// The one line for a run this session already has in flight: the operator can
    /// watch it, but the CLI never attaches on its own.
    /// </summary>
    public static string FormatAttachNotice(string runId) =>
        $"run running · follow it with 'ru agent attach {runId}'";

    /// <summary>
    /// Records a run parked on the operator: the live row stops spinning, carries the
    /// bounded safe code plus the resume path, and the transcript prints exactly one
    /// notice per park. Redundant frames for the same park (the backend commits both
    /// <c>reconciliation.required</c> and <c>run.state_changed</c>) must not repeat it.
    /// </summary>
    private void ParkRun(HarnessSafeEventEnvelope envelope)
    {
        var reason = ParkReasonCode(Escape(envelope.SafeSummary));
        var newPark = !_paused || _pausedRunId != envelope.RunId;
        _parkReasons.TryGetValue(envelope.RunId, out var previousReason);
        if (newPark) { _lastParkReason = null; _repeatedPark = false; }
        if (reason is not null && (newPark || reason != _lastParkReason))
            _repeatedPark = reason == previousReason;
        _paused = true;
        _pausedRunId = envelope.RunId;
        if (newPark)
        {
            _lastParkReason = reason;
            Notice(reason is null && previousReason is not null
                ? $"run parked again · reason pending · {NewMessageAdvice}"
                : FormatParkedNotice(envelope.RunId, reason, _repeatedPark), TuiToken.Warn);
        }
        else if (reason is not null && reason != _lastParkReason)
        {
            _lastParkReason = reason;
            Notice($"reason: {ParkLabel(reason)} · {ParkAction(envelope.RunId, reason, _repeatedPark)}", TuiToken.Warn);
        }
        if (reason is not null)
        {
            _parkReasons[envelope.RunId] = reason;
        }
        _status.SetState(TuiRunState.Paused);
        _status.SetDetail(_lastParkReason is null ? "parked"
            : ParkLabel(_lastParkReason) + " · " + ParkAction(envelope.RunId, _lastParkReason, _repeatedPark));
    }

    public void ForgetParkHistory(string runId)
    {
        _parkReasons.Remove(runId);
        if (_pausedRunId == runId) ClearPaused();
    }

    private void ClearPaused()
    {
        if (!_paused)
        {
            return;
        }

        _paused = false;
        _pausedRunId = null;
        _lastParkReason = null;
        _status.SetDetail(null);
        _status.SetState(_fullScreenCards ? TuiRunState.WaitingModel : TuiRunState.Thinking);
    }
}
