using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using RuApp.Services;

namespace RuApp.Views;

/// <summary>The context-window meter of the attempt on screen, read from that attempt's own run.</summary>
public sealed partial class SubagentTreeView
{
    // The attempt state the meter shows, and the one being read. A snapshot that moves neither
    // the status nor the reported steps has no new reading, so ticks do not re-read the run.
    private string _contextKey = "";
    private string _contextReadingKey = "";
    // A read that failed for this state waits for the state to move or the meter to be opened.
    private string _contextFailedKey = "";

    /// <summary>Re-reads what the open child shows from its run: its conversation and its context.</summary>
    private Task RefreshChildRunAsync()
    {
        // Not awaited: the conversation never waits for the meter, which reports its own failures.
        _ = RefreshChildContextAsync();
        return RefreshChildActivityAsync();
    }

    private void ClearChildContext()
    {
        _contextKey = "";
        _contextReadingKey = "";
        _contextFailedKey = "";
        PaintChildContext(SubagentContextMeter.Project(null));
    }

    private async Task RefreshChildContextAsync()
    {
        if (_disposed || _client is null || _detailRead is null
            || _model.Selected is not { } agent
            || ViewedAttempt(agent, _model.Result) is not { RunId: { Length: > 0 } runId } attempt) return;
        var key = $"{runId}|{attempt.Status}|{attempt.Version}|{attempt.Usage?.ReportedSteps}";
        if (key == _contextKey || key == _contextReadingKey || key == _contextFailedKey) return;
        var client = _client;
        var root = _root;
        var ct = _detailRead.Token;
        var agentId = agent.AgentId;
        var attemptNumber = attempt.AttemptNumber;
        _contextReadingKey = key;
        try
        {
            var source = await client.GetChildContextAsync(root, agentId, attemptNumber, ct);
            if (ct.IsCancellationRequested || _contextReadingKey != key) return;
            if (source.Run.RunId != runId)
            {
                // A response for another attempt must never paint this attempt's meter.
                _contextFailedKey = key;
                GuiDiagnosticWriter.AppendTraceLine("[Subagents] Context read returned another attempt.");
                return;
            }
            _contextKey = key;
            PaintChildContext(SubagentContextMeter.Project(source));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception error)
        {
            // Advisory: the meter keeps its last reading.
            if (_contextReadingKey == key) _contextFailedKey = key;
            GuiDiagnosticWriter.AppendTraceLine($"[Subagents] Context read failed: {error.GetType().Name}");
        }
        finally
        {
            if (_contextReadingKey == key) _contextReadingKey = "";
        }
    }

    private async void OnSubagentContextFlyoutOpened(object sender, object e)
    {
        _contextFailedKey = "";
        await RefreshChildContextAsync();
    }

    private void PaintChildContext(SubagentContextReadout readout)
    {
        var brush = Brush(readout.Severity switch
        {
            AgentContextMeterSeverity.Danger => "RuDangerBrush",
            AgentContextMeterSeverity.Warning => "RuWarningBrush",
            _ => "RuAccentBrush",
        });
        SubagentContextRing.Value = readout.Percentage;
        if (brush is not null) SubagentContextRing.Foreground = brush;
        SubagentContextHeadline.Text = readout.Headline switch
        {
            "No context reading yet" => "No reading yet",
            "Context size unknown" => "Context unknown",
            var h when h.EndsWith("% of context used", StringComparison.Ordinal)
                => h[..^" of context used".Length] + " used",
            var h => h,
        };
        SubagentContextHeadline.Foreground = (readout.Severity == AgentContextMeterSeverity.Normal
            ? Brush(readout.UsedTokens > 0 ? "RuInkBrush" : "RuMutedBrush")
            : brush) ?? SubagentContextHeadline.Foreground;
        SubagentContextUsed.Text = readout.Used;
        SubagentContextSystem.Text = readout.Breakdown.System;
        SubagentContextTools.Text = readout.Breakdown.Tools;
        SubagentContextMessages.Text = readout.Breakdown.Messages;
        SubagentContextBreakdownRow.Visibility = readout.Breakdown.HasBreakdown ? Visibility.Visible : Visibility.Collapsed;
        SubagentContextSegments.Visibility = readout.Breakdown.HasBreakdown ? Visibility.Visible : Visibility.Collapsed;
        SubagentContextFill.Background = Brush("RuMutedBrush");
        SubagentContextFill.Visibility = readout.MaximumTokens > 0 && readout.UsedTokens > 0 ? Visibility.Visible : Visibility.Collapsed;
        SubagentContextBar.ColumnDefinitions[0].Width = new GridLength(Math.Clamp((double)readout.UsedTokens, 0, readout.MaximumTokens), GridUnitType.Star);
        SubagentContextBar.ColumnDefinitions[1].Width = new GridLength(Math.Max(0L, (long)readout.MaximumTokens - readout.UsedTokens), GridUnitType.Star);
        SubagentContextSegments.ColumnDefinitions[0].Width = new GridLength(readout.Breakdown.SystemWeight, GridUnitType.Star);
        SubagentContextSegments.ColumnDefinitions[1].Width = new GridLength(readout.Breakdown.ToolWeight, GridUnitType.Star);
        SubagentContextSegments.ColumnDefinitions[2].Width = new GridLength(readout.Breakdown.MessageWeight, GridUnitType.Star);
        AutomationProperties.SetHelpText(SubagentContextButton,
            string.Join(". ", new[] { readout.Headline, readout.Used, readout.Breakdown.Note }.Where(part => part.Length > 0)));
    }
}
