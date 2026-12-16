using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using RuAgent.Client;
using RuApp.Controls;
using RuApp.Models;
using RuApp.Services;

namespace RuApp.Views;

/// <summary>
/// The child's composer, drawn as the chat's: a read-only message box and the pickers
/// for the model and reasoning effort its next attempt is pinned with (ADR 0022
/// amendment). Picking the latest attempt's own model again drops a pending choice.
/// </summary>
public sealed partial class SubagentTreeView
{
    private ISubagentModelCatalog? _modelCatalog;
    private bool _modelPickerOpen;
    private bool _modelSaving;
    private ReasoningEffortPanel? _reasoningPanel;

    /// <summary>The chat's provider catalogs; without them the pickers stay disabled.</summary>
    public ISubagentModelCatalog? ModelCatalog
    {
        get => _modelCatalog;
        set
        {
            if (ReferenceEquals(_modelCatalog, value)) return;
            if (_modelCatalog is not null) _modelCatalog.ProjectionReady -= OnModelProjectionReady;
            _modelCatalog = value;
            if (value is not null) value.ProjectionReady += OnModelProjectionReady;
            RenderComposer();
        }
    }

    private void RenderComposer()
    {
        if (_model.Selected is not { } agent) return;
        var next = SubagentModelChoice.For(agent);
        var blocked = SubagentModelChoice.Blocked(agent, _model.Snapshot?.RootStatus);
        bool known = next.Backend is { Length: > 0 } && next.Model is { Length: > 0 };
        bool enabled = blocked is null && _modelCatalog is not null && _client is not null && !_modelSaving;
        SubagentModelButton.IsEnabled = enabled;
        SubagentReasoningButton.IsEnabled = enabled && known;
        SubagentModelLabel.Text = next.Model ?? "Model";
        var provider = next.Backend is { Length: > 0 } backend && _modelCatalog is not null
            ? _modelCatalog.ProviderDisplayName(backend) : null;
        var status = SubagentModelChoice.Status(next, blocked);
        ToolTipService.SetToolTip(SubagentModelButton, provider is null ? status : $"{next.Model} on {provider}\n{status}");
        SubagentReasoningLabel.Text = next.Effort is { Length: > 0 } effort ? ReasoningEffortPanel.Capitalize(effort) : "Reasoning";
        SubagentComposerInput.PlaceholderText = SubagentModelChoice.Placeholder(blocked);
    }

    private void OnModelProjectionReady(ProviderModelPickerProjection projection)
    {
        if (_modelPickerOpen) SubagentModelPicker.Apply(projection);
    }

    private void OnSubagentModelFlyoutOpened(object sender, object e)
    {
        if (_modelCatalog is null || _model.Selected is not { } agent) { SubagentModelFlyout.Hide(); return; }
        var next = SubagentModelChoice.For(agent);
        _modelPickerOpen = true;
        // The chat's picker shares the catalog filter; start from this picker's own text.
        _modelCatalog.SetSearchText(SubagentModelPicker.SearchText);
        _modelCatalog.OpenPicker(next.Backend, next.Model);
        SubagentModelPicker.FocusSearch();
    }

    private void OnSubagentModelFlyoutClosed(object sender, object e)
    {
        if (!_modelPickerOpen) return;
        _modelPickerOpen = false;
        _modelCatalog?.ClosePicker();
    }

    private void OnSubagentModelSearchTextChanged(object? sender, string searchText) => _modelCatalog?.SetSearchText(searchText);

    private void OnSubagentModelPickerDismissRequested(object? sender, EventArgs e) => SubagentModelFlyout.Hide();

    private async void OnSubagentModelSelected(object? sender, ProviderModelSelectionEventArgs e)
    {
        SubagentModelFlyout.Hide();
        if (_modelCatalog is null || _model.Selected is not { } agent) return;
        if (SubagentModelChoice.ReturnsToPin(agent, e.Backend, e.Model))
        {
            // The latest attempt's own model: the next attempt keeps that pin, so a pending choice goes.
            if (agent.PendingModel is not null)
                await ChangeModelAsync(client => client.ClearSubagentModelAsync(_root, agent.AgentId, _lifetime.Token));
            return;
        }
        var effort = SubagentModelChoice.EffortForNewModel(SubagentModelChoice.For(agent).Effort,
            _modelCatalog.ReasoningOptions(e.Backend, e.Model));
        await SaveModelAsync(agent.AgentId, e.Backend, e.Model, effort);
    }

    /// <summary>The chat's segmented reasoning panel, for the next attempt's model.</summary>
    private void OnSubagentReasoningFlyoutOpened(object sender, object e)
    {
        if (_modelCatalog is null || _model.Selected is not { } agent) { SubagentReasoningFlyout.Hide(); return; }
        var next = SubagentModelChoice.For(agent);
        if (next.Backend is not { Length: > 0 } backend || next.Model is not { Length: > 0 } model)
        {
            SubagentReasoningFlyout.Hide();
            return;
        }
        var agentId = agent.AgentId;
        _reasoningPanel ??= new ReasoningEffortPanel(SubagentReasoningContainer);
        _reasoningPanel.Build(_modelCatalog.ReasoningOptions(backend, model), next.Effort ?? "default", model,
            effort => _ = SaveModelAsync(agentId, backend, model, effort), () => SubagentReasoningFlyout.Hide());
    }

    private void OnSubagentReasoningFlyoutClosed(object sender, object e) => _reasoningPanel?.Detach();

    private void OnSubagentReasoningKeyDown(object sender, KeyRoutedEventArgs e) => _reasoningPanel?.HandleKeyDown(e);

    private Task SaveModelAsync(string agentId, string backend, string model, string effort) =>
        ChangeModelAsync(client => client.SetSubagentModelAsync(_root, agentId, backend, model, effort, _lifetime.Token));

    private async Task ChangeModelAsync(Func<ISubagentClient, Task> change)
    {
        if (_client is not { } client || _modelSaving || _lifetime.IsCancellationRequested) return;
        var binding = _binding;
        _modelSaving = true;
        RenderComposer();
        try
        {
            await change(client);
            if (binding != _binding) return;
            ShowFeedback("");
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { return; }
        catch (AgentApiException error)
        {
            if (binding == _binding) ShowFeedback(SubagentModelChoice.Failure(error.ErrorCode));
        }
        catch (Exception error)
        {
            GuiDiagnosticWriter.AppendTraceLine($"[Subagents] Model change failed: {error.GetType().Name}");
            if (binding == _binding) ShowFeedback(SubagentModelChoice.Failure(null));
        }
        finally
        {
            _modelSaving = false;
            if (binding == _binding)
            {
                RenderComposer();
                // The pending choice is part of the snapshot; read it rather than trust the reply.
                if (_refreshing) _refreshRequested = true;
                else _ = RefreshAsync();
            }
        }
    }
}
