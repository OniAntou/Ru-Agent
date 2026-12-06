using RuAgent.Client;

namespace RuAgent.Cli.Tui;

public sealed partial class TuiTranscript
{
    private void WritePresentationOutcome(TuiTurnOutcome outcome, string? errorCode, double seconds, bool streamedText)
    {
        // After prose the turn already ended on a blank row; after thoughts or tools it has not.
        if (!streamedText && _lastBlock != TranscriptBlock.None)
            _surface.AppendPresentation(TranscriptLine.Plain(string.Empty, TranscriptRole.Meta));
        _lastBlock = TranscriptBlock.None;
        if (outcome == TuiTurnOutcome.Completed)
        {
            var parts = new List<string> { TuiStatusLine.FormatElapsed(seconds), _toolsSettled == 1 ? "1 tool" : $"{_toolsSettled} tools" };
            if (Speed.TokensPerSecond is { } rate) parts.Insert(1, GenerationSpeed.Format(rate));
            if (TurnWork() is { } work) parts.Add(work);
            if (!string.IsNullOrWhiteSpace(_summaryDetail)) parts.Add(_summaryDetail);
            if (_fullScreenCards && _retainedIsThinking && _retained.Count > 0) parts.Add("ctrl+o thinking");
            _surface.AppendPresentation(new TranscriptRunBuilder().Append("  ✓ ", TuiToken.Ok)
                .Append(string.Join(" · ", parts), TuiToken.Meta).Line(TranscriptRole.Meta));
            if (!streamedText && _toolsSettled == 0)
                _surface.AppendPresentation(new TranscriptRunBuilder().Append("  ▲ no text arrived from the model", TuiToken.Warn)
                    .Append(" · the run completed but its reply never reached this terminal · retry, or switch model with /model", TuiToken.Line)
                    .Line(TranscriptRole.Meta));
            return;
        }
        if (outcome == TuiTurnOutcome.Cancelled)
        {
            _surface.AppendPresentation(new TranscriptRunBuilder().Append("  ✗ ", TuiToken.Err)
                .Append($"{TuiStatusLine.FormatElapsed(seconds)} · cancelled", TuiToken.Meta).Line(TranscriptRole.Meta));
            return;
        }
        var info = TuiFailureCatalog.For(errorCode ?? _terminalCode ?? "run_failed");
        TuiDebug.Log("failure", $"code={info.Code}");
        _surface.AppendPresentation(new TranscriptRunBuilder().Append("  ✗ ", TuiToken.Err)
            .Append($"{TuiStatusLine.FormatElapsed(seconds)} · ", TuiToken.Meta).Append(info.Title, TuiToken.Err)
            .Line(TranscriptRole.Meta));
        _surface.AppendPresentation(TranscriptLine.Plain("    " + info.Cause, TranscriptRole.Meta, TuiToken.Line));
        _surface.AppendPresentation(TranscriptLine.Plain("    " + info.Fix, TranscriptRole.Meta, TuiToken.Line));
    }

    private string RetainedPaint(string text, TuiToken token) =>
        _surface.Presentation is not null ? text : TuiPalette.Paint(text, token);

}
