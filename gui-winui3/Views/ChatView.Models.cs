using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Dispatching;
using Windows.Foundation;
using RuAgent.Client;
using RuAgent.Protocol.Harness;
using RuApp.Controls;
using RuApp.Models;
using RuApp.Services;
using RuApp.ViewModels;
using Windows.Storage.Streams;
using System.IO;

namespace RuApp.Views
{
    public sealed partial class ChatView
    {
        private ReasoningEffortPanel? _reasoningPanel;
        /// <summary>The composer's provider/model and reasoning-effort state.</summary>
        public ChatModelPickerViewModel ModelSelection { get; }
        /// <summary>The same catalogs, lent to the subagent composer's pickers.</summary>
        private readonly SubagentModelCatalog _subagentModels;

        public async Task LoadChatModelsAsync()
        {
            await ModelSelection.LoadAsync();
            // Settings may have changed the key behind the same provider: forget what it said.
            _quotaCardKey = null;
            _quotaCardBackend = string.Empty;
            RefreshQuotaCard();
        }

        /// <summary>
        /// The catalog for the selected backend, or null when none has arrived; the
        /// session usage panel prices runs from it.
        /// </summary>
        public ProviderCatalogState? ProviderCatalogState => ModelSelection.SelectedCatalog;

        private void AttachModelSelection()
        {
            if (_apiService is null || _providerCatalogController is null || _groupedCatalogs is null) return;
            ModelSelection.Attach(
                new ApiChatModelBackend(_apiService),
                new ProviderCatalogSession(_providerCatalogController),
                new GroupedCatalogSession(_groupedCatalogs));
        }

        private void OnModelSelectionPickerReady(ProviderModelPickerProjection projection)
        {
            // One picker is open at a time: the composer's, or a subagent composer's.
            if (_subagentModels.IsPickerOpen) _subagentModels.Publish(projection);
            else ModelPicker.Apply(projection);
        }

        private void OnModelSelectionChanged() => UpdateContextUsage();

        private void OnChatModelFlyoutOpened(object sender, object e)
        {
            AttachChatFlyoutEscape(ChatModelFlyout);
            ModelPicker.FocusSearch();
            // A subagent's picker shares the catalog filter; start from this picker's own text.
            ModelSelection.SetSearchText(ModelPicker.SearchText);
            _subagentModels.YieldToChat();
            ModelSelection.OnPickerOpened();
        }

        private void OnChatModelFlyoutClosed(object sender, object e)
        {
            OnChatOwnedFlyoutClosed(ChatModelFlyout);
            ModelSelection.OnPickerClosed();
        }

        private void OnModelPickerSearchTextChanged(object? sender, string searchText) =>
            ModelSelection.SetSearchText(searchText);

        private void OnModelPickerModelSelected(object? sender, ProviderModelSelectionEventArgs e)
        {
            // Read before Hide: closing the picker ends the advisor pick.
            bool advisor = ModelSelection.IsPickingAdvisor;
            ChatModelFlyout.Hide();
            if (advisor) _ = ApplyAdvisorAsync(ModelSelection.SelectAdvisorAsync(e.Model, e.Backend, AdvisorSessionId()));
            else _ = ModelSelection.SelectModelAsync(e.Model, e.Backend);
        }

        /// <summary>
        /// Escape, or any other way the list asked to be left without a choice. The
        /// flyout belongs to this view (it sits on the toolbar button), so it hides here;
        /// light dismiss alone is unreliable while a text field holds the focus.
        /// </summary>
        private void OnModelPickerDismissRequested(object? sender, EventArgs e) =>
            ChatModelFlyout.Hide();

        /// <summary>Builds the reasoning panel (<see cref="ReasoningEffortPanel"/>) for the chat's model.</summary>
        private void OnChatReasoningFlyoutOpened(object sender, object e)
        {
            AttachChatFlyoutEscape(ChatReasoningFlyout);
            _reasoningPanel ??= new ReasoningEffortPanel(ReasoningOptionsContainer);
            _reasoningPanel.Build(ModelSelection.ReasoningOptions(), ModelSelection.SelectedEffort, ModelSelection.ModelLabel,
                effort => _ = CommitReasoningEffortAsync(effort), () => ChatReasoningFlyout.Hide());
        }

        private void OnChatReasoningFlyoutClosed(object sender, object e)
        {
            _reasoningPanel?.Detach();
            OnChatOwnedFlyoutClosed(ChatReasoningFlyout);
        }

        private void OnContextWindowFlyoutOpened(object sender, object e) =>
            AttachChatFlyoutEscape(ContextWindowFlyout);

        private void OnContextWindowFlyoutClosed(object sender, object e) =>
            OnChatOwnedFlyoutClosed(ContextWindowFlyout);

        private void OnReasoningContainerKeyDown(object sender, KeyRoutedEventArgs e) => _reasoningPanel?.HandleKeyDown(e);

        private async Task CommitReasoningEffortAsync(string effort)
        {
            try
            {
                await ModelSelection.ApplyEffortAsync(effort);
            }
            catch (Exception ex)
            {
                GuiDiagnosticWriter.AppendTraceLine($"[ChatView] Reasoning effort selection failed: {ex.Message}");
            }
        }

    }
}
