using System.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using RuAgent.Client;
using RuApp.Services;

namespace RuApp.Views;

public sealed partial class SubagentTreeView
{
    private sealed record ResultChoice(long Version) { public string Label => $"Result {Version}"; }
    private bool _changingVersions;
    private bool _reading;
    private bool _exporting;
    private long _readOperation;
    private int? _nextOffset;
    private string _rendered = "";
    private int _previewBytes;

    public void ShowList()
    {
        if (_disposed) return;
        _pendingAgentId = null;
        _model.ShowList();
        ResetDetailRead();
        ClearResult();
        ClearChildActivity();
        ShowFeedback("");
        RenderSnapshot();
        SelectionChanged?.Invoke(this, EventArgs.Empty);
        if (!DetailOnly)
            (Working.Count > 0 ? WorkingList : Attention.Count > 0 ? AttentionList : FinishedList).Focus(FocusState.Programmatic);
    }

    private void OnBack(object sender, RoutedEventArgs e) => ShowList();
    private void OnBrowserKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != Windows.System.VirtualKey.Escape) return;
        if (_model.SelectedAgentId is not null && !DetailOnly) ShowList();
        else CloseRequested?.Invoke(this, EventArgs.Empty);
        e.Handled = true;
    }
    private async void OnTaskClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is SubagentRow row) await OpenAgentAsync(row.AgentId);
    }

    /// <summary>
    /// Shows one child's detail. Before the first snapshot names the child, the choice
    /// waits for it (<see cref="OpenPendingAgentAsync"/>), so a fresh observer can open
    /// a child the moment it is bound.
    /// </summary>
    public async Task OpenAgentAsync(string agentId)
    {
        if (_disposed) return;
        _pendingAgentId = null;
        if (!_model.SelectAgent(agentId))
        {
            if (_model.Snapshot is null) _pendingAgentId = agentId;
            else if (DetailOnly) CloseRequested?.Invoke(this, EventArgs.Empty);
            return;
        }
        ResetDetailRead();
        ClearResult();
        ClearChildActivity();
        ShowFeedback("");
        RenderSnapshot();
        RenderDetailHeader();
        DetailScroll.ChangeView(null, 0, null, disableAnimation: true);
        if (!DetailOnly) BackButton.Focus(FocusState.Programmatic);
        SelectionChanged?.Invoke(this, EventArgs.Empty);
        await RefreshChildActivityAsync();
        await ReadPageAsync(0);
    }

    private async Task OpenPendingAgentAsync()
    {
        if (_pendingAgentId is not { } pending || _model.Snapshot is null) return;
        _pendingAgentId = null;
        if (_model.Snapshot.Agents.Any(agent => agent.AgentId == pending)) await OpenAgentAsync(pending);
        else CloseRequested?.Invoke(this, EventArgs.Empty);
    }

    private void OnRowOpenInMainView(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string agentId }) OpenInMainViewRequested?.Invoke(this, agentId);
    }

    /// <summary>The child moves to the main view; the panel goes back to its list rather than repeat it.</summary>
    private void OnDetailOpenInMainView(object sender, RoutedEventArgs e)
    {
        if (_model.SelectedAgentId is not { } agentId) return;
        OpenInMainViewRequested?.Invoke(this, agentId);
        ShowList();
    }

    private void ResetDetailRead()
    {
        _detailRead?.Cancel();
        _detailRead?.Dispose();
        _detailRead = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _readOperation++;
        _reading = false;
    }
    private void ClearResult()
    {
        _rendered = "";
        _previewBytes = 0;
        _nextOffset = null;
        ResultBody.MarkdownText = "";
        ResultLoading.Visibility = Visibility.Collapsed;
        MoreButton.Visibility = PreviewNotice.Visibility = Visibility.Collapsed;
    }

    /// <summary>The attempt on screen: the one that produced the selected result, else the newest.</summary>
    private static RuAgent.Protocol.Subagents.SubagentAttemptSummary? ViewedAttempt(
        RuAgent.Protocol.Subagents.SubagentSummary agent, RuAgent.Protocol.Subagents.SubagentResultSummary? result) =>
        agent.Attempts.SingleOrDefault(a => a.RunId == result?.RunId) ?? agent.Attempts.LastOrDefault();

    /// <summary>Role, state and live elapsed time; cheap enough to repeat on every tick.</summary>
    private void RenderDetailStatus()
    {
        if (_model.Selected is not { } agent) return;
        var row = SubagentPresentation.Row(agent, DateTimeOffset.UtcNow);
        SelectedStatus.Text = row.Elapsed.Length > 0
            ? $"{row.RoleLabel} · {row.Status} · {row.Elapsed}" : $"{row.RoleLabel} · {row.Status}";
        SelectedStatus.Foreground = (Brush)new SubagentStateBrushConverter().Convert(row.StateTone, typeof(Brush), null!, "");
    }

    private void RenderDetailHeader()
    {
        if (_model.Selected is not { } agent) return;
        var row = SubagentPresentation.Row(agent);
        var result = _model.Result;
        var attempt = ViewedAttempt(agent, result);
        SelectedTitle.Text = row.Title;
        ToolTipService.SetToolTip(SelectedTitle, agent.Task ?? row.Title);
        RenderDetailStatus();
        SelectedModel.Text = attempt is null ? "Model unavailable" : $"{attempt.ProviderId ?? "Provider unavailable"} · {attempt.Model ?? "Model unavailable"}";
        ToolTipService.SetToolTip(SelectedModel, SelectedModel.Text);
        RenderComposer();
        var choices = agent.Results.Select(r => new ResultChoice(r.ResultVersion)).ToArray();
        _changingVersions = true;
        try
        {
            if (!ResultVersions.Items.Cast<ResultChoice>().Select(c => c.Version).SequenceEqual(choices.Select(c => c.Version)))
                ResultVersions.ItemsSource = choices;
            ResultVersions.SelectedItem = ResultVersions.Items.Cast<ResultChoice>().SingleOrDefault(c => c.Version == _model.SelectedVersion);
            ResultVersions.IsEnabled = choices.Length > 1;
            ResultVersions.Visibility = choices.Length > 1 ? Visibility.Visible : Visibility.Collapsed;
        }
        finally { _changingVersions = false; }
        ExportButton.IsEnabled = result is not null && !_exporting;
        RenderPendingResult();
        UpdateResultTextVisibility();
        ResultStatus.Text = result is null ? "" : result.ApplyStatus switch
        {
            "applied" => "Integrated into the workspace",
            "partial" => "Partly integrated · main agent follow-up needed",
            "unknown" or "pending" => "Integration needs main agent review",
            "conflict" => "Workspace changed · integration conflict",
            _ => agent.Role == "coding" && result.Status == "completed" && result.Code is null ? "Result ready · not integrated" : $"Result {result.ResultVersion} · {result.Status}",
        };
        ResultBar.Visibility = result is null ? Visibility.Collapsed : Visibility.Visible;
        var viewed = attempt;
        RunDetails.Text = $"{SubagentPresentation.Usage(viewed?.Usage)}\n"
            + $"{viewed?.Protocol ?? "Protocol unavailable"} · attempt {viewed?.AttemptNumber.ToString() ?? "unavailable"}"
            + (viewed is null ? "" : Timing(viewed))
            + (SubagentPresentation.Row(agent).Meta is { Length: > 0 } meta ? $"\n{meta}" : "")
            + (string.IsNullOrWhiteSpace(agent.Profile) ? "" : $"\nProfile: {agent.Profile}")
            + (result?.Code is { } code ? $"\nOutcome: {code}" : "")
            + $"\n{agent.AgentId}";
    }

    /// <summary>
    /// Said only where the conversation cannot: before the child's replay is first read, or
    /// when an ended attempt published nothing. A live reply shows its own working state.
    /// </summary>
    private void RenderPendingResult()
    {
        if (_model.Selected is not { } agent) return;
        var working = SubagentPresentation.Row(agent).Group == SubagentGroup.Working;
        var show = _model.Result is null && (!working || _transcript.Messages.Count == 0);
        PendingResult.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        PendingResult.Text = working ? "Working on this task." : "No result was published for this attempt.";
    }

    private static string Timing(RuAgent.Protocol.Subagents.SubagentAttemptSummary attempt)
    {
        static string Local(DateTimeOffset value) => value.ToLocalTime().ToString("g", System.Globalization.CultureInfo.CurrentCulture);
        var lines = "";
        if ((attempt.AdmittedAt ?? attempt.CreatedAt) is { } start)
            lines += $"\n{(attempt.AdmittedAt is null ? "Queued" : "Started")} {Local(start)}";
        if (attempt.EndedAt is { } end)
            lines += $"\nEnded {Local(end)}" + (SubagentPresentation.Elapsed(attempt, null) is { } elapsed
                ? $" · ran {SubagentPresentation.Duration(elapsed)}" : "");
        return lines;
    }

    private async void OnResultVersionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_changingVersions || ResultVersions.SelectedItem is not ResultChoice choice || !_model.SelectVersion(choice.Version)) return;
        ResetDetailRead();
        ClearResult();
        RenderDetailHeader();
        // Another result version can belong to another attempt, with its own timeline.
        await RefreshChildActivityAsync();
        await ReadPageAsync(0);
    }
    private async void OnNextPage(object sender, RoutedEventArgs e) { if (_nextOffset is { } next) await ReadPageAsync(next); }

    private async Task ReadPageAsync(int offset)
    {
        if (_disposed || _reading || _client is null || _model.Result is null || _detailRead is null) return;
        var ticket = _model.BeginResultRead();
        var ct = _detailRead.Token;
        var client = _client;
        var operation = ++_readOperation;
        _reading = true;
        MoreButton.IsEnabled = false;
        ResultLoading.Visibility = offset == 0 ? Visibility.Visible : Visibility.Collapsed;
        try
        {
            var detail = await client.GetSubagentAsync(ticket.Root, ticket.AgentId, ticket.Version, offset, ct);
            ct.ThrowIfCancellationRequested();
            if (!_model.IsCurrent(ticket)) return;
            var page = detail.Result;
            if (detail.RootRunId != ticket.Root || detail.Agent.AgentId != ticket.AgentId || page is null
                || page.ResultVersion != ticket.Version || page.Offset != offset || page.NextOffset <= offset)
                throw new AgentApiException("invalid_response", "Invalid result page");
            var bytes = Encoding.UTF8.GetByteCount(page.Text);
            if (_previewBytes + bytes > SubagentPresentation.MaxPreviewBytes)
            {
                PreviewNotice.Text = "Preview limit reached. Export to read the full result.";
                PreviewNotice.Visibility = Visibility.Visible;
                MoreButton.Visibility = Visibility.Collapsed;
                return;
            }
            _rendered = offset == 0 ? page.Text : _rendered + page.Text;
            _previewBytes = offset == 0 ? bytes : _previewBytes + bytes;
            ResultBody.MarkdownText = _rendered;
            _nextOffset = page.NextOffset;
            MoreButton.Content = "Read more";
            MoreButton.Visibility = _nextOffset is null ? Visibility.Collapsed : Visibility.Visible;
            ShowFeedback("");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception e)
        {
            if (!ct.IsCancellationRequested && _model.IsCurrent(ticket))
            {
                ShowFeedback("Couldn't load the result. Try again.");
                _nextOffset = offset;
                MoreButton.Content = "Try again";
                MoreButton.Visibility = Visibility.Visible;
            }
            GuiDiagnosticWriter.AppendTraceLine($"[Subagents] Result read failed: {e.GetType().Name}");
        }
        finally
        {
            if (operation == _readOperation)
            {
                _reading = false;
                MoreButton.IsEnabled = true;
                ResultLoading.Visibility = Visibility.Collapsed;
            }
        }
    }
}
