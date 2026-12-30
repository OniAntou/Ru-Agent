using System;
using System.Globalization;
using System.Threading.Tasks;
using System.Threading;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using RuApp.Models;
using RuApp.Services;
using RuAgent.Client;

namespace RuApp.Views;

/// <summary>
/// The right side surface's background-task and edit data. Rows come from the
/// Host's typed <c>/tasks</c> command and a stop is the same command with a kill
/// argument, so the Broker stays the only execution authority and the view
/// never talks to it directly. The summary card and the details panel render
/// the same observation, with a bounded card preview; only the panel offers Stop.
/// </summary>
public sealed partial class ChatView
{
    private bool? _sidePanelRunRunning;
    private bool _sidePanelEditsDirty = true;
    // The open whose outgoing transcript is still on screen, when its Changes
    // projection must wait. Bound to the generation so any newer activation ends
    // a stale deferral instead of leaving it behind.
    private long? _sidePanelEditsDeferredFor;

    private bool IsSidePanelEditsDeferred => _sidePanelEditsDeferredFor == _sessionOpenGeneration;

    private void DeferSidePanelEdits() => _sidePanelEditsDeferredFor = _sessionOpenGeneration;

    private void EndSidePanelEditsDeferral() => _sidePanelEditsDeferredFor = null;
    private string? _sidePanelTasksRunId;
    private bool _taskRefreshInProgress;
    private readonly UiRequestLifetime _taskRefreshRequests = new();
    private CancellationTokenSource? _taskRefreshCancellation;
    private readonly BackgroundTaskObservation _taskObservation = new();
    private string? _taskObservationRunId;

    /// <summary>
    /// Keeps the surface fresh from run-state updates: the title and edit
    /// projections retain unchanged rows. Visible task summaries also refresh
    /// periodically so processes can settle independently of the model's run.
    /// </summary>
    /// <summary>
    /// A newer title for the open session (one titled by its first prompt after it was
    /// opened). Titles for other sessions are ignored.
    /// </summary>
    public void UpdateSessionTitle(string sessionId, string? title)
    {
        if (string.IsNullOrWhiteSpace(title)
            || !string.Equals(sessionId, _activeSessionId, StringComparison.Ordinal)
            || string.Equals(title, _activeSessionTitle, StringComparison.Ordinal))
        {
            return;
        }

        _activeSessionTitle = title;
        SidePanel?.SetSessionTitle(title);
        UpdateChatHeaderTitle();
    }

    private void UpdateSidePanel(bool isRunRunning)
    {
        if (SidePanel is null)
        {
            return;
        }

        SidePanel.SetSessionTitle(_activeSessionTitle);
        SidePanel.SetWorkspace(_agentWorkspace);
        UpdateChatHeaderWorkspace();
        SidePanel.SetTerminalWorkingDirectory(string.IsNullOrWhiteSpace(_agentWorkspace) ? null : _agentWorkspace);
        ApplySidePanelState();
        RefreshSidePanelEdits();

        if (_sidePanelRunRunning != isRunRunning)
        {
            _sidePanelRunRunning = isRunRunning;
            _ = RefreshAgentTasksAsync();
        }
        UpdateTaskRefreshTimer(IsSidePanelDesiredVisible());
    }

    /// <summary>Rebuilds the Changes tab rows and the shared +added −removed totals.</summary>
    private void RefreshSidePanelEdits()
    {
        // Opening a session keeps the outgoing transcript on screen until the incoming
        // history is ready. Projecting it here would walk every old message and its
        // activities on the UI thread only to throw those rows away; the open clears
        // the deferral and refreshes once over the transcript that stays on screen.
        if (SidePanel is null || !_sidePanelEditsDirty || IsSidePanelEditsDeferred)
        {
            return;
        }

        var projection = ChangesTabProjection.ProjectSession(
            Messages,
            AgentActivities,
            _focusedChangeActivityId,
            _showAllChanges ? int.MaxValue : ChangesTabProjection.MaxRows);
        SidePanel.RenderChanges(projection.Rows, projection.Added, projection.Removed, projection.TotalFiles);
        _sidePanelEditsDirty = false;
    }

    private async Task RefreshAgentTasksAsync()
    {
        var version = _taskRefreshRequests.Replace();
        _taskRefreshInProgress = false;
        _taskRefreshCancellation?.Cancel();
        _taskRefreshCancellation?.Dispose();
        _taskRefreshCancellation = null;
        if (SidePanel is null)
        {
            return;
        }

        SidePanel.SetTasksRefreshing(false);

        var runId = ResolveSidePanelTaskRunId();
        if (!string.Equals(runId, _taskObservationRunId, StringComparison.Ordinal))
        {
            _taskObservationRunId = runId;
            _taskObservation.Reset();
            RenderTaskObservation();
        }
        var controller = _agentController;
        var sessionGeneration = _sessionOpenGeneration;
        bool OwnsRefresh() => !_scrollingDisposed
            && _taskRefreshRequests.Owns(version)
            && sessionGeneration == _sessionOpenGeneration
            && ReferenceEquals(controller, _agentController)
            && string.Equals(runId, ResolveSidePanelTaskRunId(), StringComparison.Ordinal);
        if (string.IsNullOrWhiteSpace(runId) || _agentController is null)
        {
            _taskObservation.Reset();
            RenderTaskObservation();
            return;
        }

        try
        {
            _taskRefreshInProgress = true;
            SidePanel.SetTasksRefreshing(true);
            _taskRefreshCancellation = new CancellationTokenSource();
            var response = await controller!
                .DispatchCommandAsync(runId, "/tasks", _taskRefreshCancellation.Token)
                .ConfigureAwait(true);
            if (!OwnsRefresh()) return;
            if (!string.Equals(response.Status, "succeeded", StringComparison.Ordinal))
            {
                _taskObservation.Fail();
                RenderTaskObservation();
                return;
            }

            RenderAgentTasks(response.Data);
        }
        catch (AgentApiException error) when (error.ErrorCode == "broker_gateway_unavailable")
        {
            if (!OwnsRefresh()) return;
            // A retained run may have no live gateway after restart or before its
            // first tool. Preserve uncertainty; active runs/tasks still drive polling.
            _taskObservation.Fail(retryable: false);
            RenderTaskObservation();
        }
        catch (Exception)
        {
            if (!OwnsRefresh()) return;
            _taskObservation.Fail();
            RenderTaskObservation();
        }
        finally
        {
            if (_taskRefreshRequests.Owns(version))
            {
                _taskRefreshInProgress = false;
                SidePanel.SetTasksRefreshing(false);
                UpdateTaskRefreshTimer(IsSidePanelDesiredVisible());
            }
        }
    }

    private void RenderAgentTasks(object? data)
    {
        _taskObservation.Apply(AgentTaskProjection.Project(data));
        RenderTaskObservation();
    }

    /// <summary>
    /// Loads one task's retained output into its inline expansion. The Host
    /// pages it through the same typed command that lists tasks, so the view
    /// still never talks to the Broker and the model and the reader see the
    /// same redacted text. No offset asks for the tail page: the end of a log
    /// is what a reader needs first when a task failed.
    /// </summary>
    private async void OnSidePanelTaskOutputRequested(object? sender, string executionId)
    {
        var controller = _agentController;
        var runId = ResolveSidePanelTaskRunId();
        if (controller is null || string.IsNullOrWhiteSpace(runId))
        {
            SidePanel.SetTaskOutput(executionId, "Could not read this task's output.");
            return;
        }

        long generation = _sessionOpenGeneration;
        try
        {
            var page = await LoadTaskOutputAsync(controller, runId, executionId, offset: null).ConfigureAwait(true);
            if (generation != _sessionOpenGeneration)
            {
                return;
            }

            if (page is null)
            {
                SidePanel.SetTaskOutput(executionId, "Could not read this task's output.");
                SidePanel.SetTasksStatus("Could not read this task's output. Refresh to check its state.");
                return;
            }

            SidePanel.SetTaskOutput(executionId, FormatTaskOutput(page));
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            GuiDiagnosticWriter.AppendTraceLine($"[ChatView] Task output failed: {error.GetType().Name}");
            SidePanel.SetTaskOutput(executionId, "Could not read this task's output.");
            SidePanel.SetTasksStatus("Could not read this task's output.");
        }
    }

    private async Task<AgentTaskOutput?> LoadTaskOutputAsync(
        AgentRunController controller,
        string runId,
        string executionId,
        int? offset)
    {
        var command = "/tasks read " + executionId
            + (offset is { } start ? " " + start.ToString(CultureInfo.InvariantCulture) : string.Empty);
        var response = await controller.DispatchCommandAsync(runId, command).ConfigureAwait(true);
        return string.Equals(response.Status, "succeeded", StringComparison.Ordinal)
            ? AgentTaskOutputProjection.Project(response.Data)
            : null;
    }

    private static string FormatTaskOutput(AgentTaskOutput page) =>
        page.Page.Length > 0 ? page.Page : "(no retained output)";

    // Task data stays "unavailable", never "empty". With no live run and nothing known, the
    // alarming wording gives way to a plain note on when the list can fill in.
    private void RenderTaskObservation()
    {
        var quiet = _taskObservation.GatewayUnavailable
            && _taskObservation.Rows.Count == 0
            && _sidePanelRunRunning != true;
        SidePanel.RenderTasks(
            _taskObservation.Rows,
            quiet ? "Tasks appear here while a run is active." : _taskObservation.Status);
    }

}
