using RuAgent.Cli.Tui;
using RuAgent.Client;
using RuAgent.Protocol.Harness;
using Xunit;

namespace RuAgent.Cli.Tests;

/// <summary>
/// Metadata on the chat and activity stream uses distinct palette roles instead of one
/// grey tone: violet for action labels and thoughts, blue for metrics and durations,
/// while success, failure and diff counts keep their own tones.
/// </summary>
public sealed class TuiMetadataColorTests
{
    [Fact]
    public void ToolRowPresentation_PaintsLabelVioletAndMetricsBlue()
    {
        var row = TuiToolRow.ComposePresentation(ToolLineStatus.Ok, "Terminal", "git status", "(+5 more)", 100);
        Assert.Contains(row.Runs, run => run.Text == "Run" && run.Token == TuiToken.Brand2);
        Assert.Contains(row.Runs, run => run.Text == "git status" && run.Token == TuiToken.Soft);
        Assert.Contains(row.Runs, run => run.Text == "(+5 more)" && run.Token == TuiToken.Brand);
    }

    [Fact]
    public void ToolRowPresentation_KeepsDiffAndFailureTones()
    {
        var edit = TuiToolRow.ComposePresentation(ToolLineStatus.Ok, "Edit", "app.cs", "+12 \u22124", 100);
        Assert.Contains(edit.Runs, run => run.Text == "+12" && run.Token == TuiToken.Ok);
        Assert.Contains(edit.Runs, run => run.Text == "\u22124" && run.Token == TuiToken.Err);

        var failed = TuiToolRow.ComposePresentation(ToolLineStatus.Failed, "Edit", "app.cs", "exit 1", 100);
        Assert.Contains(failed.Runs, run => run.Text == "Edit" && run.Token == TuiToken.Err);
        Assert.Contains(failed.Runs, run => run.Text.Contains("failed", StringComparison.Ordinal) && run.Token == TuiToken.Err);
    }

    [Fact]
    public void LiveActivity_ActionIsVioletAndMetricsAreBlue()
    {
        var spans = new TuiActivityPresentation("\u280B", "Thinking", "app.cs", "32m16s \u00b7 54 tools", TuiToken.Brand).Fit(100);
        Assert.Contains(spans, span => span.Text == "\u280B" && span.Tone == TuiToken.Brand);
        Assert.Contains(spans, span => span.Text.Contains("Thinking", StringComparison.Ordinal) && span.Tone == TuiToken.Brand2);
        Assert.Contains(spans, span => span.Text.Contains("app.cs", StringComparison.Ordinal) && span.Tone == TuiToken.Ink);
        Assert.Contains(spans, span => span.Text == "32m16s \u00b7 54 tools" && span.Tone == TuiToken.Brand);
    }

    [Fact]
    public void Footer_PaintsElapsedAndToolCountBlue()
    {
        using var _ = TuiPalette.PinLevel(TuiColorLevel.TrueColor);
        var footer = TuiTranscript.BuildFooter(23.4, 2, null);
        Assert.Contains(TuiPalette.Code(TuiToken.Ok), footer, StringComparison.Ordinal);
        Assert.Contains(TuiPalette.Code(TuiToken.Brand) + "23.4s \u00b7 2 tools", footer, StringComparison.Ordinal);
    }

    [Fact]
    public void SettledThought_PaintsDurationViolet()
    {
        var view = new CaptureWriter();
        var surface = new TuiSurface(view);
        var transcript = new TuiTranscript(surface, new TuiStatusLine(surface)) { FullScreenCards = true };
        var started = new AgentActivityModel(
            "act_think", AgentActivityKind.Thinking, AgentActivityState.Started,
            null, null, null, null, null, null, null, null, "started", null, null, null);
        transcript.ApplyActivity(started);
        transcript.ApplyActivity(started with
        {
            State = AgentActivityState.Completed,
            DurationMs = 2_000,
            Detail = "reasoning note",
        });

        Assert.Contains(view.Activities["act_think"].Runs,
            run => run.Text.Contains("Thought 2.0s", StringComparison.Ordinal) && run.Token == TuiToken.Brand2);
    }

    private sealed class CaptureWriter : StringWriter, ITranscriptPresentationWriter
    {
        internal Dictionary<string, TranscriptLine> Activities { get; } = [];
        public void PreviewPresentation(IReadOnlyList<TranscriptLine> rows) { }
        public void CommitPresentation(IReadOnlyList<TranscriptLine> rows) { }
        public void AppendPresentation(TranscriptLine row) { }
        public void AppendPresentationChunk(TranscriptLine row) { }
        public void AppendActivityPresentation(string id, TranscriptLine row, IReadOnlyList<string>? details = null)
            => Activities[id] = row;
        public void UpdateActivityPresentation(string id, TranscriptLine row, IReadOnlyList<string>? details = null)
            => Activities[id] = row;
        public Task<bool> ReplaceAssistantPresentationAsync(IReadOnlyList<TranscriptLine> rows) => Task.FromResult(false);
    }
}
