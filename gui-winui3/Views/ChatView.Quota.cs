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
    /// changes (session, provider, a run starting or ending), and once a minute while a run
    /// is working. An idle card asks nothing.
    /// </summary>
    public sealed partial class ChatView
    {
        private string? _quotaCardKey;
        private string _quotaCardBackend = string.Empty;
        private ProviderQuotaDto? _quotaCard;
        private int _quotaCardRead;
        private DispatcherQueueTimer? _quotaTimer;

        private bool IsQuotaCardShown() =>
            SidePanel is not null && SidePanel.Visibility == Visibility.Visible && IsSidePanelDesiredVisible()
            && _sidePanelPolicy.GetMode(_activeSessionId) == AgentSidePanelMode.Card;

        private QuotaCardTarget QuotaTarget() =>
            QuotaCardTarget.For(_activeSessionId, _agentController?.CurrentRun, ModelSelection.Backend);

        private void RefreshQuotaCard()
        {
            if (SidePanel is null || _apiService is not { } api) return;
            if (!IsQuotaCardShown())
            {
                // Read again when the card comes back.
                _quotaCardKey = null;
                _quotaTimer?.Stop();
                return;
            }

            var target = QuotaTarget();
            if (target.Key != _quotaCardKey)
            {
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

            UpdateQuotaTimer(target);
        }

        private async Task ReadQuotaCardAsync(ApiService api, string backend, int read)
        {
            try
            {
                var quotas = await api.GetProviderQuotasAsync(backend);
                if (read != _quotaCardRead) return;
                // Nothing back keeps what this provider last said: one failed read must not blink the card away.
                _quotaCard = quotas.FirstOrDefault(quota =>
                    string.Equals(quota.Backend, backend, StringComparison.OrdinalIgnoreCase)) ?? _quotaCard;
                ShowQuotaCard();
                UpdateQuotaTimer(QuotaTarget());
            }
            catch (Exception ex)
            {
                // Started without being awaited: trace instead of faulting unobserved.
                GuiDiagnosticWriter.AppendTraceLine($"[ChatView] Quota read failed: {ex.Message}");
            }
        }

        private void ShowQuotaCard() => SidePanel.ShowQuota(
            ModelSelection.ProviderDisplayName(_quotaCardBackend),
            ProviderQuotaText.Rows(_quotaCard, DateTimeOffset.Now));

        // Runs only while a run is working or a "resets in …" is on screen.
        private void UpdateQuotaTimer(QuotaCardTarget target)
        {
            if (!IsQuotaCardShown()
                || (!target.Polls && !(_quotaCard?.Meters.Any(meter => meter.ResetsAt > DateTimeOffset.Now) ?? false)))
            {
                _quotaTimer?.Stop();
                return;
            }

            if (_quotaTimer is null)
            {
                _quotaTimer = DispatcherQueue.CreateTimer();
                _quotaTimer.Interval = TimeSpan.FromMinutes(1);
                _quotaTimer.Tick += (_, _) => OnQuotaTimerTick();
            }

            // Left running if already so: this is called often during a run and must not restart the minute.
            if (!_quotaTimer.IsRunning) _quotaTimer.Start();
        }

        private void OnQuotaTimerTick()
        {
            if (_scrollingDisposed || _apiService is not { } api)
            {
                _quotaTimer?.Stop();
                return;
            }

            var before = _quotaCardKey;
            RefreshQuotaCard();
            if (!IsQuotaCardShown()) return;
            var target = QuotaTarget();
            // A changed target has just been read by the refresh above.
            if (target.Polls && before == _quotaCardKey) _ = ReadQuotaCardAsync(api, target.Backend, ++_quotaCardRead);
            ShowQuotaCard();
        }
    }
}
