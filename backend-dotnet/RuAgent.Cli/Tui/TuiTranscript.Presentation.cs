namespace RuAgent.Cli.Tui;

public sealed partial class TuiTranscript
{
    /// <summary>A turn shorter than this prints no duration row.</summary>
    private const double MinShownSeconds = 5;

    private void WritePresentationOutcome(TuiTurnOutcome outcome, string? errorCode, double seconds, bool streamedText)
    {
        // After prose the turn already ended on a blank row; after thoughts or tools it has not.
        if (!streamedText && _lastBlock != TranscriptBlock.None)
            _surface.AppendPresentation(TranscriptLine.Plain(string.Empty, TranscriptRole.Meta));
        _lastBlock = TranscriptBlock.None;
        if (outcome == TuiTurnOutcome.Completed)
        {
            // The screen's footer is the turn's duration alone, and only a turn long enough to
            // wait for: the rows above already show what ran and what failed.
            if (seconds >= MinShownSeconds)
                _surface.AppendPresentation(new TranscriptRunBuilder().Append("  ")
                    .Append(TuiStatusLine.FormatElapsed(seconds), TuiToken.Meta).Line(TranscriptRole.Meta));
            if (!streamedText && _toolsSettled == 0)
                _surface.AppendPresentation(new TranscriptRunBuilder().Append("  ▲ no text arrived from the model", TuiToken.Warn)
                    .Append(" · the run completed but its reply never reached this terminal · retry, or switch model with /model", TuiToken.Line)
                    .Line(TranscriptRole.Meta));
            return;
        }
        if (outcome == TuiTurnOutcome.Cancelled)
        {
            // The operator chose this, so it reads as a note rather than a failure.
            _surface.AppendPresentation(new TranscriptRunBuilder().Append("  ")
                .Append($"cancelled · {TuiStatusLine.FormatElapsed(seconds)}", TuiToken.Meta).Line(TranscriptRole.Meta));
            return;
        }
        var info = TuiFailureCatalog.For(errorCode ?? _terminalCode ?? "run_failed");
        TuiDebug.Log("failure", $"code={info.Code}");
        _surface.AppendPresentation(new TranscriptRunBuilder().Append("  ✗ ", TuiToken.Err)
            .Append($"{TuiStatusLine.FormatElapsed(seconds)} · ", TuiToken.Meta).Append(info.Title, TuiToken.Err)
            .Line(TranscriptRole.Meta));
        if (info.Cause.Length > 0)
            _surface.AppendPresentation(TranscriptLine.Plain("    " + info.Cause, TranscriptRole.Meta, TuiToken.Line));
        _surface.AppendPresentation(TranscriptLine.Plain("    " + info.Fix, TranscriptRole.Meta, TuiToken.Line));
    }

    private string RetainedPaint(string text, TuiToken token) =>
        _surface.Presentation is not null ? text : TuiPalette.Paint(text, token);

}
