using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;

namespace RuApp.Models
{
    public class SessionInfo : INotifyPropertyChanged
    {
        [JsonPropertyName("id")]
        public string Id { get; set; } = string.Empty;

        private string _title = string.Empty;
        [JsonPropertyName("title")]
        public string Title { get => _title; set => SetField(ref _title, value); }

        [JsonPropertyName("created_at")]
        public string CreatedAt { get; set; } = string.Empty;

        private string _updatedAt = string.Empty;
        [JsonPropertyName("updated_at")]
        public string UpdatedAt { get => _updatedAt; set => SetField(ref _updatedAt, value); }

        private string? _lastAgentActivityAt;
        [JsonPropertyName("last_agent_activity_at")]
        public string? LastAgentActivityAt { get => _lastAgentActivityAt; set => SetField(ref _lastAgentActivityAt, value); }

        private bool _isAgentRunning;
        [JsonPropertyName("is_agent_running")]
        public bool IsAgentRunning { get => _isAgentRunning; set => SetField(ref _isAgentRunning, value); }

        private string? _agentWait;
        /// <summary>
        /// What the session's run waits on the user for: "approval", "question",
        /// "workspace_trust" or "user" (any other park on the client); null while it works
        /// or has no run.
        /// </summary>
        [JsonPropertyName("agent_wait")]
        public string? AgentWait { get => _agentWait; set => SetField(ref _agentWait, value); }

        /// <summary>How the newest run ended; null while it is open or when there is none.</summary>
        [JsonPropertyName("last_run_status")]
        public string? LastRunStatus { get; set; }

        /// <summary>The run is paused until the user acts on it.</summary>
        [JsonIgnore]
        public bool NeedsUserAction => AgentWait is not null;

        [JsonIgnore]
        public Microsoft.UI.Xaml.Visibility NeedsUserActionVisibility =>
            NeedsUserAction ? Microsoft.UI.Xaml.Visibility.Visible : Microsoft.UI.Xaml.Visibility.Collapsed;

        [JsonIgnore]
        public string AgentStatusText => AgentWait switch
        {
            "approval" => "Needs approval",
            "question" => "Has a question",
            "workspace_trust" => "Needs folder trust",
            not null => "Waiting for you",
            null => IsAgentRunning ? "Running" : string.Empty,
        };

        [JsonPropertyName("client_source")]
        public string? ClientSource { get; set; }

        [JsonPropertyName("message_count")]
        public int MessageCount { get; set; }

        [JsonPropertyName("parent_session_id")]
        public string? ParentSessionId { get; set; }

        [JsonPropertyName("forked_from_message_id")]
        public string? ForkedFromMessageId { get; set; }

        [JsonPropertyName("workspace_id")]
        public string? WorkspaceId { get; set; }

        [JsonPropertyName("workspace_label")]
        public string? WorkspaceLabel { get; set; }

        private string? _workspacePath;
        [JsonPropertyName("workspace_path")]
        public string? WorkspacePath { get => _workspacePath; set => SetField(ref _workspacePath, value); }

        /// <summary>"scratch" for a Ru-owned, session-scoped workspace; "project" otherwise.</summary>
        [JsonPropertyName("workspace_kind")]
        public string? WorkspaceKind { get; set; }

        [JsonIgnore]
        public bool IsForked => !string.IsNullOrEmpty(ParentSessionId);

        [JsonIgnore]
        public string IconGlyph => IsForked ? "\uE8D8" : "\uE8BD";

        [JsonIgnore]
        public Microsoft.UI.Xaml.Thickness ItemMargin => IsForked ? new Microsoft.UI.Xaml.Thickness(12, 0, 0, 0) : new Microsoft.UI.Xaml.Thickness(0, 0, 0, 0);

        [JsonIgnore]
        public string TooltipText
        {
            get
            {
                var title = IsForked ? $"{Title} (Branch)" : Title;
                if (AgentStatusText.Length > 0) title += " · " + AgentStatusText;
                return string.IsNullOrEmpty(WorkspacePath) ? title : $"{title}\nWorking directory: {WorkspacePath}";
            }
        }

        /// <summary>
        /// Timestamp behind the sidebar's relative age: when the session was last
        /// updated (a user prompt, reply or rewind). AI title writes do not bump it;
        /// older rows without an updated timestamp fall back to last agent activity.
        /// </summary>
        [JsonIgnore]
        public string DisplayTime => !string.IsNullOrEmpty(UpdatedAt) ? UpdatedAt : LastAgentActivityAt ?? string.Empty;

        /// <summary>
        /// The sidebar's compact relative age label.
        /// </summary>
        /// <remarks>
        /// The formatting lives here rather than in a value converter because the
        /// session row is an <c>x:Bind</c> template inside <c>MainWindow</c>, and a
        /// converter would make the generated bindings call
        /// <c>SetConverterLookupRoot</c>, which requires a <c>FrameworkElement</c> —
        /// <c>Window</c> is not one. The <c>{Binding}</c> form it replaced resolved
        /// at runtime and silently produced nothing, so the clock never rendered.
        /// </remarks>
        [JsonIgnore]
        public string DisplayTimeText => Services.SessionTimeFormatter.Format(DisplayTime, DateTimeOffset.UtcNow);

        private string? _lastObservedDisplayTimeText;

        /// <summary>
        /// Re-evaluates the relative age and raises <see cref="DisplayTimeText"/> only
        /// when the label moved to another unit. The sidebar poll calls this so idle
        /// rows tick from 30m to 31m or 23h to 1d without being rebuilt.
        /// </summary>
        internal void RefreshDisplayTimeText(DateTimeOffset now)
        {
            var text = Services.SessionTimeFormatter.Format(DisplayTime, now);
            if (string.Equals(text, _lastObservedDisplayTimeText, StringComparison.Ordinal)) return;
            _lastObservedDisplayTimeText = text;
            PropertyChanged?.Invoke(this, new(nameof(DisplayTimeText)));
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        /// <summary>
        /// UI Automation names a list row by its data object's string form; the title is
        /// what a screen reader should read (not the type name). Never used for logging.
        /// </summary>
        public override string ToString() => string.IsNullOrWhiteSpace(Title) ? "New Session" : Title;

        /// <summary>
        /// Applies a listing's run state as one change. Both fields are stored before any
        /// notification, so an observer never sees a half-updated pair (a run that just
        /// paused for approval momentarily reading as idle).
        /// </summary>
        public void SetAgentState(bool isAgentRunning, string? agentWait, string? lastRunStatus = null)
        {
            // Stored first, so whoever hears the run stop can already read how it ended.
            LastRunStatus = lastRunStatus;
            bool runningChanged = _isAgentRunning != isAgentRunning;
            bool waitChanged = !string.Equals(_agentWait, agentWait, StringComparison.Ordinal);
            _isAgentRunning = isAgentRunning;
            _agentWait = agentWait;
            if (runningChanged) Notify(nameof(IsAgentRunning));
            if (waitChanged) Notify(nameof(AgentWait));
        }

        private void SetField<T>(ref T storage, T value, [CallerMemberName] string? property = null)
        {
            if (EqualityComparer<T>.Default.Equals(storage, value)) return;
            storage = value;
            Notify(property);
        }

        private void Notify(string? property)
        {
            PropertyChanged?.Invoke(this, new(property));
            if (property is nameof(Title) or nameof(WorkspacePath) or nameof(IsAgentRunning) or nameof(AgentWait))
                PropertyChanged?.Invoke(this, new(nameof(TooltipText)));
            if (property is nameof(IsAgentRunning) or nameof(AgentWait)) PropertyChanged?.Invoke(this, new(nameof(AgentStatusText)));
            if (property == nameof(AgentWait))
            {
                PropertyChanged?.Invoke(this, new(nameof(NeedsUserAction)));
                PropertyChanged?.Invoke(this, new(nameof(NeedsUserActionVisibility)));
            }
            if (property is nameof(UpdatedAt) or nameof(LastAgentActivityAt))
            {
                _lastObservedDisplayTimeText = DisplayTimeText;
                PropertyChanged?.Invoke(this, new(nameof(DisplayTime)));
                PropertyChanged?.Invoke(this, new(nameof(DisplayTimeText)));
            }
        }

    }

    public class SessionListResponse
    {
        [JsonPropertyName("sessions_truncated")]
        public bool SessionsTruncated { get; set; }

        [JsonPropertyName("active_session_id")]
        public string ActiveSessionId { get; set; } = string.Empty;

        private List<SessionInfo> _sessions = new();

        /// <summary>
        /// The session rows. A wire <c>"sessions": null</c> is an empty list: the
        /// sidebar rebuild iterates this directly, and a null here crashed it.
        /// </summary>
        [JsonPropertyName("sessions")]
        public List<SessionInfo> Sessions
        {
            get => _sessions;
            set => _sessions = value ?? new();
        }
    }

    public sealed class SessionListPageResponse
    {
        [JsonPropertyName("status")]
        public string Status { get; set; } = string.Empty;

        private List<SessionInfo> _sessions = new();

        [JsonPropertyName("sessions")]
        public List<SessionInfo> Sessions
        {
            get => _sessions;
            set => _sessions = value ?? new();
        }

        [JsonPropertyName("next_cursor")]
        public string? NextCursor { get; set; }
    }

    public sealed class SessionMessagesPageResponse
    {
        [JsonPropertyName("status")]
        public string Status { get; set; } = string.Empty;

        [JsonPropertyName("session_id")]
        public string SessionId { get; set; } = string.Empty;

        [JsonPropertyName("messages")]
        public List<SessionMessageDto> Messages { get; set; } = new();

        [JsonPropertyName("start_index")]
        public int StartIndex { get; set; }

        [JsonPropertyName("total_messages")]
        public int TotalMessages { get; set; }

        [JsonPropertyName("next_cursor")]
        public string? NextCursor { get; set; }

        [JsonPropertyName("history_epoch")]
        public long HistoryEpoch { get; set; }
    }

    public sealed class SessionMessageDto
    {
        [JsonPropertyName("role")]
        public string Role { get; set; } = string.Empty;

        [JsonPropertyName("content")]
        public string Content { get; set; } = string.Empty;

        [JsonPropertyName("source_run_id")]
        public string? SourceRunId { get; set; }

        [JsonPropertyName("source_message_id")]
        public string? SourceMessageId { get; set; }

        /// <summary>
        /// Images the persisted user turn carried. The Host has always returned this;
        /// the client records it so a reopened turn can say what it cannot display.
        /// </summary>
        [JsonPropertyName("image_attachment_count")]
        public int ImageAttachmentCount { get; set; }
    }
}
