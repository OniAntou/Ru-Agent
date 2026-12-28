using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Globalization;

namespace RuApp.Services;

/// <summary>Content-free stage timings for one submitted chat turn, in milliseconds.</summary>
internal readonly record struct AgentTurnTimingSample(
    double? SubmitToAcceptedMs,
    double? AcceptedToFirstDeltaMs,
    double? FirstDeltaToFirstTextMs,
    double SubmitToFirstTextMs);

/// <summary>
/// Follows one submitted turn from the send action to its first visible assistant
/// text. The headline value is the client-side time to first visible token; the
/// phases split out run admission and the provider wait between run acceptance and
/// the first accepted text delta. No prompt, output or identifiers are recorded.
/// </summary>
internal sealed class AgentTurnTiming
{
    private readonly Func<double> _clockMs;
    private readonly Action<AgentTurnTimingSample> _observe;
    private readonly double _startedAt;
    private double? _acceptedAt;
    private double? _firstDeltaAt;
    private bool _emitted;

    private AgentTurnTiming(Func<double> clockMs, Action<AgentTurnTimingSample> observe)
    {
        _clockMs = clockMs;
        _observe = observe;
        _startedAt = clockMs();
    }

    internal static AgentTurnTiming Start(
        Func<double>? clockMs = null,
        Action<AgentTurnTimingSample>? observe = null) =>
        new(clockMs ?? NowMilliseconds, observe ?? AgentTurnTimingMetrics.Record);

    private static double NowMilliseconds() =>
        Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency;

    /// <summary>The Host accepted the run and the accepted-turn callback reached the view.</summary>
    internal void MarkRunAccepted() => _acceptedAt ??= _clockMs();

    /// <summary>The first non-whitespace assistant text delta for this turn was accepted by the view.</summary>
    internal void MarkFirstDelta() => _firstDeltaAt ??= _clockMs();

    /// <summary>First non-whitespace streaming assistant text was handed to the reply renderer.</summary>
    internal void MarkFirstText()
    {
        if (_emitted) return;
        _emitted = true;
        var firstTextAt = _clockMs();
        var sample = new AgentTurnTimingSample(
            SubmitToAcceptedMs: _acceptedAt is { } accepted ? Math.Max(0, accepted - _startedAt) : null,
            AcceptedToFirstDeltaMs: _acceptedAt is { } acceptedAt && _firstDeltaAt is { } delta
                ? Math.Max(0, delta - acceptedAt)
                : null,
            FirstDeltaToFirstTextMs: _firstDeltaAt is { } firstDelta
                ? Math.Max(0, firstTextAt - firstDelta)
                : null,
            SubmitToFirstTextMs: Math.Max(0, firstTextAt - _startedAt));
        try
        {
            _observe(sample);
        }
        catch
        {
            // Timing is observational and must never fail the chat turn.
        }
    }
}

/// <summary>Local histogram and bounded trace-line sink for client-side first-token timing.</summary>
internal static class AgentTurnTimingMetrics
{
    internal const string MeterName = "RuAgent.Gui.Performance";

    /// <summary>The one GUI meter shared by turn, render and resize timings.</summary>
    internal static Meter PerformanceMeter { get; } = new(MeterName);

    private static readonly Histogram<double> SubmitToAccepted = PerformanceMeter.CreateHistogram<double>(
        "ru.gui.turn.submit_to_accepted", "ms", "Submit action to accepted run response handled by the view.");
    private static readonly Histogram<double> AcceptedToFirstDelta = PerformanceMeter.CreateHistogram<double>(
        "ru.gui.turn.accepted_to_first_delta", "ms", "Accepted run to first non-whitespace assistant text delta accepted by the view.");
    private static readonly Histogram<double> FirstDeltaToText = PerformanceMeter.CreateHistogram<double>(
        "ru.gui.turn.first_delta_to_text", "ms", "First accepted assistant delta to non-whitespace streaming text handed to the renderer.");
    private static readonly Histogram<double> SubmitToFirstText = PerformanceMeter.CreateHistogram<double>(
        "ru.gui.turn.submit_to_first_text", "ms", "Submit action to non-whitespace streaming assistant text handed to the renderer.");

    internal static void Record(AgentTurnTimingSample sample)
    {
        try
        {
            if (sample.SubmitToAcceptedMs is { } accepted) SubmitToAccepted.Record(accepted);
            if (sample.AcceptedToFirstDeltaMs is { } toDelta) AcceptedToFirstDelta.Record(toDelta);
            if (sample.FirstDeltaToFirstTextMs is { } toText) FirstDeltaToText.Record(toText);
            SubmitToFirstText.Record(sample.SubmitToFirstTextMs);
            GuiDiagnosticWriter.AppendTraceLine(FormatTraceLine(sample));
        }
        catch
        {
            // Listeners or the diagnostic trace must never alter chat behavior.
        }
    }

    internal static string FormatTraceLine(AgentTurnTimingSample sample)
    {
        static string Format(double? value) => value is { } number
            ? number.ToString("0.0", CultureInfo.InvariantCulture)
            : "na";

        return string.Create(CultureInfo.InvariantCulture,
            $"[ttft] submit_to_first_text_ms={Format(sample.SubmitToFirstTextMs)} accepted_ms={Format(sample.SubmitToAcceptedMs)} accepted_to_delta_ms={Format(sample.AcceptedToFirstDeltaMs)} delta_to_text_ms={Format(sample.FirstDeltaToFirstTextMs)}");
    }
}
