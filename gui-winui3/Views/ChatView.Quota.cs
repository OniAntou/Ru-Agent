using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using RuApp.Models;
using RuApp.Services;

namespace RuApp.Views
{
    /// <summary>
    /// The quota card under the session card (ADR 0064). It reads when what it describes
    /// changes (session, provider, a run starting or ending), never on a timer.
    /// </summary>
    public sealed partial class ChatView
    {
        private string? _quotaCardKey;
        private string _quotaCardBackend = string.Empty;
        private ProviderQuotaDto? _quotaCard;
        private int _quotaCardRead;
        private DispatcherQueueTimer? _quotaCountdown;

        private void RefreshQuotaCard()
        {
            if (SidePanel is null || _apiService is not { } api) return;
            if (SidePanel.Visibility != Visibility.Visible || !IsSidePanelDesiredVisible()
                || _sidePanelPolicy.GetMode(_activeSessionId) != AgentSidePanelMode.Card)
            {
                // Read again when the card comes back.
                _quotaCardKey = null;
                _quotaCountdown?.Stop();
                return;
            }

            var target = QuotaCardTarget.For(_activeSessionId, _agentController?.CurrentRun, ModelSelection.Backend);
            if (target.Key == _quotaCardKey) return;
            _quotaCardKey = target.Key;

            if (!string.Equals(target.Backend, _quotaCardBackend, StringComparison.OrdinalIgnoreCase))
            {
                _quotaCardBackend = target.Backend;
                _quotaCard = null;
                ShowQuotaCard();
            }

            var read = ++_quotaCardRead;
            if (target.Reads) _ = ReadQuotaCardAsync(api, target.Backend, read);
        }

        private async Task ReadQuotaCardAsync(ApiService api, string backend, int read)
        {
            try
            {
                var quotas = await api.GetProviderQuotasAsync(backend);
                if (read != _quotaCardRead) return;
                _quotaCard = quotas.FirstOrDefault(quota =>
                    string.Equals(quota.Backend, backend, StringComparison.OrdinalIgnoreCase));
                ShowQuotaCard();
            }
            catch (Exception ex)
            {
                // Started without being awaited: trace instead of faulting unobserved.
                GuiDiagnosticWriter.AppendTraceLine($"[ChatView] Quota read failed: {ex.Message}");
            }
        }

        private void ShowQuotaCard()
        {
            var rows = ProviderQuotaText.Rows(_quotaCard, DateTimeOffset.Now);
            SidePanel.ShowQuota(ModelSelection.ProviderDisplayName(_quotaCardBackend), rows);

            // Redraws "resets in …" from what was already read; it asks the Host nothing.
            if (!rows.Any(row => row.HasReset))
            {
                _quotaCountdown?.Stop();
                return;
            }

            if (_quotaCountdown is null)
            {
                _quotaCountdown = DispatcherQueue.CreateTimer();
                _quotaCountdown.Interval = TimeSpan.FromMinutes(1);
                _quotaCountdown.Tick += (timer, _) =>
                {
                    if (_scrollingDisposed) timer.Stop();
                    else ShowQuotaCard();
                };
            }

            if (!_quotaCountdown.IsRunning) _quotaCountdown.Start();
        }
    }
}
