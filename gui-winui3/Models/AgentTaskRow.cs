using System;
using System.ComponentModel;
using Microsoft.UI.Xaml;

namespace RuApp.Models;

/// <summary>
/// One row of the side panel's background processes: a bounded projection of the
/// Host's <c>/tasks</c> command result, with local pending state for Stop.
/// </summary>
public sealed record AgentTaskRow : INotifyPropertyChanged
{
    private const int ShortIdLength = 18;

    public AgentTaskRow(string executionId, string state, int? exitCode, string command = "")
    {
        ExecutionId = executionId;
        State = state;
        ExitCode = exitCode;
        Command = command;
    }

    public string ExecutionId { get; }

    public string State { get; }

    public int? ExitCode { get; }
    public string Command { get; }

    public bool HasSameObservation(AgentTaskRow other) =>
        ExecutionId == other.ExecutionId && State == other.State && ExitCode == other.ExitCode && Command == other.Command;

    private bool _isStopping;
    public bool IsStopping
    {
        get => _isStopping;
        set
        {
            if (_isStopping == value) return;
            _isStopping = value;
            PropertyChanged?.Invoke(this, new(nameof(CanStop)));
            PropertyChanged?.Invoke(this, new(nameof(StopText)));
        }
    }
    public bool CanStop => State == "running" && !IsStopping;
    public string StopText => IsStopping ? "Stopping…" : "Stop";

    // State-icon flags for the card row: a spinner while running, then a
    // settled glyph. "exited" with no reported code reads as success; a
    // non-zero exit is a failure the user should notice.
    public bool IsRunning => State == "running";
    public bool ShowSucceeded => State == "exited" && (ExitCode is null or 0);
    public bool ShowFailed => State == "failed" || (State == "exited" && ExitCode is < 0 or > 0);
    public bool ShowStopped => State is "killed" or "expired";

    private bool _isExpanded;
    /// <summary>Whether the retained output is shown inline under this row.</summary>
    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            if (_isExpanded == value) return;
            _isExpanded = value;
            PropertyChanged?.Invoke(this, new(nameof(IsExpanded)));
        }
    }

    private string? _outputText;
    /// <summary>The fetched tail page of retained output; null until loaded.</summary>
    public string? OutputText
    {
        get => _outputText;
        set
        {
            if (_outputText == value) return;
            _outputText = value;
            PropertyChanged?.Invoke(this, new(nameof(OutputText)));
            PropertyChanged?.Invoke(this, new(nameof(OutputDisplayText)));
        }
    }

    public string OutputDisplayText => _outputText ?? "Loading output…";
    public event PropertyChangedEventHandler? PropertyChanged;

    public string Label => string.IsNullOrWhiteSpace(Command) ? ShortId(ExecutionId) + " · " + State : Command;

    public string DetailText => string.IsNullOrWhiteSpace(Command)
        ? ExitCode is { } exit ? $"exit {exit}" : string.Empty
        : State + " · " + ShortId(ExecutionId) + (ExitCode is { } code ? $" · exit {code}" : "");

    public Visibility StopVisibility => string.Equals(State, "running", StringComparison.Ordinal)
        ? Visibility.Visible
        : Visibility.Collapsed;

    private static string ShortId(string executionId) =>
        executionId.Length <= ShortIdLength ? executionId : executionId[..ShortIdLength] + "…";
}
