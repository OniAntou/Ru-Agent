using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using RuApp.Models;
using RuApp.Services;

namespace RuApp.Views
{
    public sealed partial class LogView : UserControl, IDisposable
    {
        private ApiService? _apiService;
        private DispatcherTimer? _refreshTimer;
        private List<ActivityLogEventDto> _allEvents = new();

        public BatchObservableCollection<LogRow> Rows { get; } = new();

        private static readonly TimeZoneInfo VietnamZone =
            TimeZoneInfo.FindSystemTimeZoneById("SE Asia Standard Time");

        /// <summary>How many recent events one refresh pulls for the grid.</summary>
        private const int LogFetchLimit = 200;

        public LogView()
        {
            this.InitializeComponent();
            FilterChat.IsChecked = true;
        }

        private bool _isActive;

        public void Initialize(ApiService apiService)
        {
            // A reconnect hands this view a new ApiService and the old one has already been
            // disposed. Returning early kept the old instance in the field, so every 3s poll
            // threw ObjectDisposedException into the swallowed catch below and the view sat
            // there stale for the rest of the session. Replace the service and the timer.
            if (_refreshTimer != null)
            {
                _refreshTimer.Stop();
                _refreshTimer.Tick -= OnRefreshTimerTick;
                _refreshTimer = null;
            }

            _apiService = apiService;
            Rows.Clear();
            Rows.Add(new LogRow("--:--:--", "…", LogRowKind.Info, "Loading logs...", ""));
            _refreshTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            _refreshTimer.Tick += OnRefreshTimerTick;
            if (_isActive)
            {
                _ = RefreshAsync();
                _refreshTimer.Start();
            }
        }

        public void SetActive(bool active)
        {
            _isActive = active;
            if (active)
            {
                _ = RefreshAsync();
                _refreshTimer?.Start();
            }
            else
            {
                _refreshTimer?.Stop();
            }
        }

        private async void OnRefreshTimerTick(object? sender, object e)
        {
            await RefreshAsync();
        }

        private string? _lastRefreshErrorType;
        private bool _isRefreshing;

        private async Task RefreshAsync()
        {
            if (_apiService == null || _isRefreshing) return;
            _isRefreshing = true;
            try
            {
                var events = await _apiService.GetActivityLogAsync(LogFetchLimit);
                if (events == null) return;
                _allEvents = events;
                ApplyFilter();
                _lastRefreshErrorType = null;
            }
            catch (Exception ex)
            {
                // The poll runs every few seconds: record a failure only when
                // its shape changes instead of spamming the diagnostic log
                // with the same outage.
                string errorType = ex.GetType().Name;
                if (!string.Equals(errorType, _lastRefreshErrorType, StringComparison.Ordinal))
                {
                    _lastRefreshErrorType = errorType;
                    GuiDiagnosticWriter.WriteGuiError("log_view", errorType);
                }
            }
            finally
            {
                _isRefreshing = false;
            }
        }

        private string? _lastFilterSignature;
        private bool _isFirstLoad = true;

        private void ApplyFilter(bool isUserAction = false)
        {
            bool showChat = FilterChat.IsChecked == true;

            var filtered = showChat
                ? _allEvents
                : _allEvents.Where(e => !IsChatType(e.Type)).ToList();

            string signature;
            if (filtered.Count > 0)
            {
                var last = filtered[^1];
                signature = $"{showChat}_{filtered.Count}_{last.Ts}_{last.Type}_{last.Iso}";
            }
            else
            {
                signature = $"{showChat}_0";
            }

            if (!isUserAction && !_isFirstLoad && string.Equals(signature, _lastFilterSignature, StringComparison.Ordinal))
            {
                return;
            }
            _lastFilterSignature = signature;

            if (filtered.Count == 0)
            {
                Rows.ReplaceAll(new[]
                {
                    new LogRow(
                        TimeVietnam(DateTimeOffset.UtcNow),
                        "…",
                        LogRowKind.Info,
                        "No activity yet.",
                        "")
                });
            }
            else
            {
                var rows = new List<LogRow>(filtered.Count);
                foreach (var item in filtered)
                {
                    rows.Add(ToRow(item));
                }
                Rows.ReplaceAll(rows);
                if (isUserAction || _isFirstLoad)
                {
                    TimelineList.ScrollIntoView(rows[^1]);
                }
            }

            _isFirstLoad = false;
        }

        private static LogRow ToRow(ActivityLogEventDto e)
        {
            string time;
            try
            {
                time = TimeVietnam(DateTimeOffset.FromUnixTimeSeconds((long)e.Ts));
            }
            catch
            {
                time = "--:--:--";
            }

            string summary = Summarize(e.Type, e.Data);

            string detail =
                $"Type: {e.Type ?? "-"}\n" +
                $"Time (UTC): {e.Iso ?? "-"}\n" +
                $"Session: {e.SessionId ?? "-"}\n" +
                $"Content: {summary}";

            var kind = IsChatType(e.Type) ? LogRowKind.Chat : LogRowKind.Info;
            return new LogRow(time, GetActivityBadge(e.Type), kind, summary, detail);
        }

        /// <summary>
        /// The Host records each turn as <c>agent</c>; <c>chat</c> is the same shape from
        /// logs written before the agent harness, so both read as conversation rows.
        /// </summary>
        internal static bool IsChatType(string? type) => type is "chat" or "agent";

        internal static string Summarize(string? type, JsonElement data) =>
            IsChatType(type) ? FormatChat(data) : type ?? "";

        internal static string GetActivityBadge(string? type) =>
            IsChatType(type) ? "CHAT" : type ?? "?";

        private static string TimeVietnam(DateTimeOffset utc)
        {
            var local = TimeZoneInfo.ConvertTimeFromUtc(utc.UtcDateTime, VietnamZone);
            return local.ToString("HH:mm:ss");
        }

        internal static string FormatChat(JsonElement data)
        {
            try
            {
                string role = data.TryGetProperty("role", out var roleElement) ? (roleElement.GetString() ?? "") : "";
                string preview = data.TryGetProperty("preview", out var previewElement) ? (previewElement.GetString() ?? "") : "";
                if (string.IsNullOrEmpty(preview) && data.TryGetProperty("content", out var contentElement))
                {
                    preview = contentElement.GetString() ?? "";
                }
                return role == "user" ? $"You: {preview}" : $"Ru: {preview}";
            }
            catch
            {
                return "";
            }
        }

        private void OnFilterToggled(object sender, RoutedEventArgs e)
        {
            ApplyFilter(isUserAction: true);
        }

        private void OnRowClicked(object sender, ItemClickEventArgs e)
        {
            if (e.ClickedItem is not LogRow row) return;
            row.IsExpanded = !row.IsExpanded;
        }

        private async void OnClearClicked(object sender, RoutedEventArgs e)
        {
            try
            {
                await ClearLogsAsync();
            }
            catch (Exception ex)
            {
                // async void: a dialog opened while another is up throws, and the
                // exception would otherwise take the process down.
                GuiDiagnosticWriter.AppendTraceLine($"[LogView] Clear logs failed: {ex.Message}");
            }
        }

        private async Task ClearLogsAsync()
        {
            if (_apiService == null) return;

            var dialog = new ContentDialog
            {
                Title = "Clear Logs",
                Content = "Clear all current activity logs?",
                PrimaryButtonText = "Clear",
                PrimaryButtonStyle = (Microsoft.UI.Xaml.Style)Microsoft.UI.Xaml.Application.Current.Resources["RuDangerButtonStyle"],
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Close,
                XamlRoot = this.XamlRoot,
            };
            if (await ContentDialogGate.ShowAsync(dialog) != ContentDialogResult.Primary)
            {
                return;
            }

            bool cleared = await _apiService.ClearActivityLogAsync();
            if (cleared)
            {
                _allEvents = new List<ActivityLogEventDto>();
                ApplyFilter(isUserAction: true);
            }
        }

        public void Dispose()
        {
            _isActive = false;
            if (_refreshTimer != null)
            {
                _refreshTimer.Tick -= OnRefreshTimerTick;
                _refreshTimer.Stop();
                _refreshTimer = null;
            }
            _apiService = null;
            _allEvents.Clear();
            Rows.Clear();
        }
    }

    public enum LogRowKind
    {
        Chat,
        Info,
    }

    public sealed class LogRow : INotifyPropertyChanged
    {
        // Rows paint from the theme palette; any other recorded type is an Info row.
        private static SolidColorBrush Brush(string key) =>
            (SolidColorBrush)Application.Current.Resources[key];

        public string Time { get; }
        public string Badge { get; }
        public string Content { get; }
        public string Detail { get; }
        public SolidColorBrush DotBrush { get; }
        public SolidColorBrush LabelBrush { get; }

        private bool _isExpanded;
        public bool IsExpanded
        {
            get => _isExpanded;
            set
            {
                if (_isExpanded != value)
                {
                    _isExpanded = value;
                    OnPropertyChanged();
                }
            }
        }

        public LogRow(string time, string badge, LogRowKind kind, string content, string detail)
        {
            Time = time;
            Badge = badge;
            Content = content;
            Detail = detail;
            DotBrush = kind switch
            {
                LogRowKind.Chat => Brush("RuInfoBrush"),
                _ => Brush("RuMutedBrush"),
            };
            LabelBrush = DotBrush;
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}
