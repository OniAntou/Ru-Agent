using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace RuApp.Models
{
    public partial class ChatMessageItem : INotifyPropertyChanged
    {
        // Durable run ownership for history/replay reconciliation, not display.
        public string? SourceRunId { get; set; }

        /// <summary>The steer a replayed user message came from; null for a run's own prompt.</summary>
        public string? SourceSteerId { get; set; }
        public int? SourceMessageIndex { get; set; }

        /// <summary>
        /// A reply that a steer split off (ADR 0056): the run goes on in a later reply, which
        /// carries the one summary of the run's changes, so this part shows none.
        /// </summary>
        public bool ContinuesInLaterReply { get; set; }

        /// <summary>
        /// The run's activities shown in replies above the steers that split it, so the run's
        /// last reply can summarize every change the run made in one card.
        /// </summary>
        public IReadOnlyList<AgentActivityItem>? EarlierReplyActivities { get; set; }

        /// <summary>
        /// Set only on a row added live by a send. The transcript plays one short entrance
        /// when the row first realizes and clears it, so history loads, reconciles and
        /// recycled rows never animate.
        /// </summary>
        public bool ArrivesLive { get; set; }

        private string _id = Guid.NewGuid().ToString();
        private string _role = "user";
        private string _content = string.Empty;
        private DateTime _timestamp = DateTime.Now;
        private DateTime? _completedAt;
        private bool _isStreaming = false;
        private bool _isError = false;
        private string? _actionLabel;
        private string? _actionKind;
        private string? _turnId;
        private string? _sessionId;
        private AgentModelUsage? _usage;
        private ObservableCollection<AgentActivityItem>? _agentActivities;

        public string Id
        {
            get => _id;
            set => SetProperty(ref _id, value);
        }

        public string Role
        {
            get => _role;
            set
            {
                if (SetProperty(ref _role, value))
                {
                    OnPropertyChanged(nameof(RoleLabel));
                    AutoCollapseCompletedTurn();
                }
            }
        }

        public string Content
        {
            get => _content;
            set
            {
                if (SetProperty(ref _content, value))
                {
                    OnPropertyChanged(nameof(HasText));
                    OnPropertyChanged(nameof(ShowReplyMeta));
                    OnPropertyChanged(nameof(StyledContent));
                    // The hidden legacy markdown block must not re-render the full reply
                    // while the chronological segments own the visible text.
                    if (!HasSegments) OnPropertyChanged(nameof(LegacyMarkdownText));
                    AutoCollapseCompletedTurn();
                }
            }
        }

        public DateTime Timestamp
        {
            get => _timestamp;
            set
            {
                if (SetProperty(ref _timestamp, value))
                {
                    OnPropertyChanged(nameof(SentTimeLabel));
                    OnPropertyChanged(nameof(Duration));
                    OnPropertyChanged(nameof(DurationLabel));
                    OnPropertyChanged(nameof(ProcessHeader));
                }
            }
        }

        public bool IsStreaming
        {
            get => _isStreaming;
            set
            {
                if (SetProperty(ref _isStreaming, value))
                {
                    if (value)
                    {
                        _completedAt = null;
                    }
                    else
                    {
                        _completedAt ??= DateTime.Now;
                    }

                    OnPropertyChanged(nameof(Duration));
                    OnPropertyChanged(nameof(DurationLabel));
                    OnPropertyChanged(nameof(ShowReplyMeta));
                    OnPropertyChanged(nameof(ProcessHeader));
                    OnPropertyChanged(nameof(ProcessMeta));
                    if (!value)
                    {
                        // A settled turn may fall back to its last prose (see UpdateCompactSegments).
                        UpdateCompactSegments();
                        AutoCollapseCompletedTurn();
                    }
                }
            }
        }

        public bool IsError
        {
            get => _isError;
            set
            {
                if (SetProperty(ref _isError, value)) OnPropertyChanged(nameof(ShowReplyMeta));
            }
        }

        /// <summary>
        /// Label for the button shown under an error that has a place to go next,
        /// for example fixing a provider that has no API key.
        /// </summary>
        /// <remarks>
        /// A plain string rather than a command: the transcript is a data template,
        /// so the view dispatches on which action this label names. Null means the
        /// message is informational and no button is shown.
        /// </remarks>
        public string? ActionLabel
        {
            get => _actionLabel;
            set
            {
                if (SetProperty(ref _actionLabel, value))
                {
                    OnPropertyChanged(nameof(HasAction));
                }
            }
        }

        /// <summary>
        /// Identifies what the action button should do. Currently only
        /// <c>open_provider_settings</c>, kept as data so a future action does not
        /// need a new field on every message.
        /// </summary>
        public string? ActionKind
        {
            get => _actionKind;
            set => SetProperty(ref _actionKind, value);
        }

        public bool HasAction => !string.IsNullOrWhiteSpace(ActionLabel);

        public string? TurnId
        {
            get => _turnId;
            set => SetProperty(ref _turnId, value);
        }

        public string? SessionId
        {
            get => _sessionId;
            set => SetProperty(ref _sessionId, value);
        }

        public AgentModelUsage? Usage
        {
            get => _usage;
            set
            {
                if (SetProperty(ref _usage, value))
                {
                    OnPropertyChanged(nameof(HasUsage));
                    OnPropertyChanged(nameof(UsageLabel));
                    OnPropertyChanged(nameof(HasSpeed));
                    OnPropertyChanged(nameof(SpeedLabel));
                }
            }
        }

        public bool HasUsage => Usage?.HasAny == true;

        public string UsageLabel => Usage?.DisplayText ?? string.Empty;

        /// <summary>Whether the backend timed this reply well enough to state a speed.</summary>
        public bool HasSpeed => Usage?.TokensPerSecond is not null;

        /// <summary>How long the turn took, e.g. "1m 12s"; empty until it has settled.</summary>
        public string DurationLabel => Duration is { } elapsed ? FormatDuration(elapsed) : string.Empty;

        /// <summary>Whether the reply's duration, speed and Copy row applies: a settled reply with text.</summary>
        public bool ShowReplyMeta => !IsStreaming && !IsError && HasText;

        public string SpeedLabel => Usage?.TokensPerSecond is { } rate ? AgentModelUsage.FormatSpeed(rate) : string.Empty;

        public ObservableCollection<AgentActivityItem>? AgentActivities
        {
            get => _agentActivities;
            set
            {
                if (ReferenceEquals(_agentActivities, value))
                {
                    return;
                }

                if (_agentActivities is not null)
                {
                    _agentActivities.CollectionChanged -= OnAgentActivitiesChanged;
                }

                _agentActivities = value;
                if (_agentActivities is not null)
                {
                    _agentActivities.CollectionChanged += OnAgentActivitiesChanged;
                }

                ObserveProcessRows();
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasAgentActivities));
                OnPropertyChanged(nameof(ShowLegacyActivityFeed));
                OnPropertyChanged(nameof(HasProcess));
                OnPropertyChanged(nameof(ShowProcessHeader));
                OnPropertyChanged(nameof(ProcessHeader));
                OnPropertyChanged(nameof(ProcessMeta));
                AutoCollapseCompletedTurn();
            }
        }

        public bool HasAgentActivities => AgentActivities?.Count > 0;

        private ObservableCollection<AssistantSegment>? _segments;

        /// <summary>
        /// Chronological render order: frozen prose slices interleaved with the
        /// activity rows that followed them, plus one live tail TextSegment that
        /// keeps growing while streaming. Null means legacy layout (feed above
        /// the whole text). Rebuilt from Content + AgentActivities + offsets.
        /// </summary>
        public ObservableCollection<AssistantSegment>? Segments
        {
            get => _segments;
            set
            {
                if (ReferenceEquals(_segments, value))
                {
                    return;
                }

                if (_segments is not null)
                {
                    _segments.CollectionChanged -= OnSegmentsChanged;
                }

                _segments = value;
                if (_segments is not null)
                {
                    _segments.CollectionChanged += OnSegmentsChanged;
                }

                // A replaced timeline of an open process is revealed again, not built at once.
                bool reveal = _revealed is not null;
                _revealed = null;
                reveal = reveal && BeginReveal();
                ObserveProcessRows();
                ApplyChoices(_segments);
                UpdateCompactSegments();
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasSegments));
                NotifyProcessSummaryChanged();
                OnPropertyChanged(nameof(ShowLegacyActivityFeed));
                OnPropertyChanged(nameof(ShowLegacyText));
                OnPropertyChanged(nameof(LegacyMarkdownText));
                if (reveal) RevealRestarted?.Invoke();
            }
        }

        /// <summary>
        /// <see cref="HasSegments"/> is derived from the collection's count, so it has to
        /// follow the collection and not only the reference. The live turn creates the
        /// collection empty and then adds to it, so a notification raised only by the
        /// setter left <see cref="HasSegments"/> stuck false for the whole turn: the
        /// segments control stayed collapsed and the legacy feed stayed on screen, which
        /// is what made the transcript appear to empty itself mid-turn and fill in again
        /// when the reload rebuilt the collection in one assignment.
        /// </summary>
        private void OnSegmentsChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            ApplyChoices(e.NewItems);
            ObserveProcessRows();
            SyncRevealed();
            UpdateCompactSegments(e);
            OnPropertyChanged(nameof(HasSegments));
            OnPropertyChanged(nameof(HasProcess));
            OnPropertyChanged(nameof(ShowProcessHeader));
            OnPropertyChanged(nameof(ProcessHeader));
            OnPropertyChanged(nameof(ProcessGlyph));
            OnPropertyChanged(nameof(ProcessMeta));
            OnPropertyChanged(nameof(ProcessIsFailed));
            OnPropertyChanged(nameof(ProcessIsWaiting));
            OnPropertyChanged(nameof(ShowLegacyActivityFeed));
            OnPropertyChanged(nameof(ShowLegacyText));
            OnPropertyChanged(nameof(LegacyMarkdownText));
        }

        public bool HasSegments => Segments?.Count > 0;

        /// <summary>
        /// Ends live rendering for every text slice: the turn settled, so each
        /// slice parses Markdown once instead of streaming literal text.
        /// Pure model logic, so settling is unit-testable without XAML.
        /// </summary>
        public void SettleSegments()
        {
            if (Segments is null)
            {
                return;
            }

            foreach (var segment in Segments)
            {
                if (segment is TextSegment text)
                {
                    text.IsLive = false;
                }
            }
        }

        /// <summary>Legacy feed: visible only when no chronological segments exist.</summary>
        public bool ShowLegacyActivityFeed => HasAgentActivities && !HasSegments && !ActivityDetailsCollapsed;

        /// <summary>Legacy full-text block: hidden once segments take over rendering.</summary>
        public bool ShowLegacyText => !HasSegments;

        /// <summary>
        /// What the legacy full-text block binds to. It follows <see cref="Content"/> only
        /// while no chronological segments render the reply; otherwise it stays empty so a
        /// hidden MarkdownBlock does not parse the whole growing reply beside the live
        /// segments on every streaming tick.
        /// </summary>
        public string LegacyMarkdownText => HasSegments ? string.Empty : Content;

        private List<ActivitySplitOffset>? _activitySplitOffsets;

        /// <summary>
        /// Text length at each activity arrival, parallel to the activity
        /// snapshot. Copied wherever AgentActivities is snapshotted so reload
        /// rebuilds the same chronological order.
        /// </summary>
        public List<ActivitySplitOffset>? ActivitySplitOffsets
        {
            get => _activitySplitOffsets;
            set
            {
                if (ReferenceEquals(_activitySplitOffsets, value))
                {
                    return;
                }

                _activitySplitOffsets = value;
                OnPropertyChanged();
            }
        }

        private System.Collections.ObjectModel.ObservableCollection<ImageAttachmentItem> _attachments = new();

        public ChatMessageItem()
        {
            _attachments.CollectionChanged += OnAttachmentsChanged;
        }

        public System.Collections.ObjectModel.ObservableCollection<ImageAttachmentItem> Attachments
        {
            get => _attachments;
            set
            {
                var next = value ?? new System.Collections.ObjectModel.ObservableCollection<ImageAttachmentItem>();
                if (ReferenceEquals(_attachments, next)) return;
                _attachments.CollectionChanged -= OnAttachmentsChanged;
                _attachments = next;
                _attachments.CollectionChanged += OnAttachmentsChanged;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasAttachments));
            }
        }

        // Hydration adds replayed thumbnails to the existing collection after the bubble is
        // bound, so the count-derived flag has to follow the collection and not only the
        // reference: otherwise the attachment row stays collapsed and the count label goes too.
        private void OnAttachmentsChanged(object? sender, NotifyCollectionChangedEventArgs e) =>
            OnPropertyChanged(nameof(HasAttachments));

        public bool HasAttachments => Attachments != null && Attachments.Count > 0;

        private int _missingImageCount;

        /// <summary>
        /// Image attachments the persisted turn carried that this view has not loaded yet.
        /// History keeps only the count; a reopened chat reads the images back from the
        /// run and lowers this as each thumbnail arrives, so the label shows only what
        /// could not be loaded.
        /// </summary>
        public int MissingImageCount
        {
            get => _missingImageCount;
            set
            {
                if (SetProperty(ref _missingImageCount, value))
                {
                    OnPropertyChanged(nameof(HasMissingImages));
                    OnPropertyChanged(nameof(MissingImagesLabel));
                }
            }
        }

        public bool HasMissingImages => MissingImageCount > 0;

        public string MissingImagesLabel => MissingImageCount == 1
            ? "1 image attached"
            : $"{MissingImageCount} images attached";

        public bool HasText => !string.IsNullOrWhiteSpace(Content);

        public string RoleLabel => Role switch
        {
            "assistant" => "Ru",
            Services.ModelFallbackPresentation.Role => "Model fallback",
            Services.ChatNotices.Role => "Notice",
            _ => "You",
        };

        private const int AutomationExcerptChars = 120;

        /// <summary>
        /// UI Automation names a transcript row by its data object's string form: the speaker
        /// and a bounded excerpt, never the whole (possibly huge) reply. Not for logging.
        /// </summary>
        public override string ToString()
        {
            var text = Content;
            if (string.IsNullOrWhiteSpace(text)) return RoleLabel;
            var start = 0;
            while (start < text.Length && char.IsWhiteSpace(text[start])) start++;
            var length = Math.Min(AutomationExcerptChars, text.Length - start);
            var excerpt = text.AsSpan(start, length).ToString().ReplaceLineEndings(" ");
            return start + length < text.Length ? $"{RoleLabel}: {excerpt}…" : $"{RoleLabel}: {excerpt}";
        }

        /// <summary>
        /// False for a row restored without a recorded time, whose <see cref="Timestamp"/>
        /// is only when it was loaded. Such a row shows no time rather than a guessed one.
        /// </summary>
        public bool HasSentTime { get; set; } = true;

        /// <summary>"14:32" today, with the date otherwise; empty when the time is unknown.</summary>
        public string SentTimeLabel => HasSentTime ? FormatSentTime(Timestamp, DateTime.Now) : string.Empty;

        internal static string FormatSentTime(DateTime sent, DateTime now) => sent.ToString(
            sent.Date == now.Date ? "HH:mm" : sent.Year == now.Year ? "dd/MM HH:mm" : "dd/MM/yyyy HH:mm",
            System.Globalization.CultureInfo.InvariantCulture);

        public event PropertyChangedEventHandler? PropertyChanged;

        private void OnAgentActivitiesChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            ObserveProcessRows();
            OnPropertyChanged(nameof(HasAgentActivities));
            OnPropertyChanged(nameof(ShowLegacyActivityFeed));
            OnPropertyChanged(nameof(HasProcess));
            OnPropertyChanged(nameof(ShowProcessHeader));
            OnPropertyChanged(nameof(ProcessHeader));
            OnPropertyChanged(nameof(ProcessGlyph));
            OnPropertyChanged(nameof(ProcessMeta));
            OnPropertyChanged(nameof(ProcessIsFailed));
            OnPropertyChanged(nameof(ProcessIsWaiting));
            AutoCollapseCompletedTurn();
        }

        protected bool SetProperty<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
        {
            if (EqualityComparer<T>.Default.Equals(field, value))
            {
                return false;
            }
            field = value;
            OnPropertyChanged(propertyName);
            return true;
        }

        protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
            // Where the earlier-activity sentinel sits follows the layout the reply uses.
            if (propertyName is nameof(HasSegments) or nameof(ShowLegacyActivityFeed)) OnOlderActivityLayoutChanged();
        }
    }

    public class ImageAttachmentItem : INotifyPropertyChanged
    {
        private string _id = Guid.NewGuid().ToString("N");
        private string _fileName = string.Empty;
        private string? _filePath;
        private string? _base64Data;
        private string? _textContent;
        private bool _isImage = true;
        private string _mimeType = "image/png";
        private long _byteSize;
        private Microsoft.UI.Xaml.Media.Imaging.BitmapImage? _previewImage;

        public string Id
        {
            get => _id;
            set => SetProperty(ref _id, value);
        }

        public string FileName
        {
            get => _fileName;
            set => SetProperty(ref _fileName, value);
        }

        public string? FilePath
        {
            get => _filePath;
            set => SetProperty(ref _filePath, value);
        }

        /// <summary>The run and payload a reopened image is read from; it keeps only a thumbnail.</summary>
        public string? RemoteRunId { get; set; }

        public string? RemotePayloadId { get; set; }

        public string? Base64Data
        {
            get => _base64Data;
            set
            {
                if (SetProperty(ref _base64Data, value))
                {
                    EnsurePreviewFromBase64();
                }
            }
        }

        public void EnsurePreviewFromBase64()
        {
            if (_previewImage != null || string.IsNullOrWhiteSpace(_base64Data) || !_isImage)
            {
                return;
            }

            byte[] bytes;
            try
            {
                var raw = _base64Data;
                var commaIdx = raw.IndexOf(";base64,", StringComparison.OrdinalIgnoreCase);
                if (commaIdx >= 0)
                {
                    raw = raw.Substring(commaIdx + 8);
                }

                bytes = Convert.FromBase64String(raw);
                if (_byteSize == 0)
                {
                    ByteSize = bytes.Length;
                }
            }
            catch
            {
                // Fallback gracefully if decoding fails
                return;
            }

            // Bitmap decode + SetSource must not block the UI thread; the
            // continuation returns to the captured context before touching
            // the BitmapImage.
            _ = LoadPreviewImageAsync(bytes);
        }

        /// <summary>Decode width for chip thumbnails: twice the widest chip, for high-DPI screens.</summary>
        public const int ThumbnailDecodeWidth = 280;

        public async Task LoadPreviewImageAsync(byte[] bytes)
        {
            try
            {
                var stream = new Windows.Storage.Streams.InMemoryRandomAccessStream();
                using (var writer = new Windows.Storage.Streams.DataWriter(stream.GetOutputStreamAt(0)))
                {
                    writer.WriteBytes(bytes);
                    await writer.StoreAsync();
                }
                stream.Seek(0);
                // Chips draw at most 140 px wide; decoding the full 2,576 px image kept about
                // 25 MB per attachment alive. The preview dialog decodes full size on demand.
                var bmp = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage { DecodePixelWidth = ThumbnailDecodeWidth };
                bmp.SetSource(stream);
                _previewImage = bmp;
                _thumbnailImage = bmp;
                OnPropertyChanged(nameof(PreviewImage));
                OnPropertyChanged(nameof(ThumbnailImage));
            }
            catch
            {
                // Fallback gracefully if decoding fails
            }
        }

        public string? TextContent
        {
            get => _textContent;
            set => SetProperty(ref _textContent, value);
        }

        private string? _referencePath;

        /// <summary>
        /// Workspace-relative path when this attachment is a reference the agent
        /// reads with its file tool, instead of inlined content.
        /// </summary>
        public string? ReferencePath
        {
            get => _referencePath;
            set
            {
                if (SetProperty(ref _referencePath, value))
                {
                    OnPropertyChanged(nameof(IsReference));
                    OnPropertyChanged(nameof(IsDocument));
                }
            }
        }

        public bool IsReference => !IsImage && !string.IsNullOrEmpty(_referencePath);

        /// <summary>
        /// Whether <see cref="ReferencePath"/> is a copy this composer made in the workspace's
        /// <c>.ru\attachments</c> folder; removing the chip before sending removes the copy.
        /// </summary>
        public bool IsStagedCopy { get; set; }

        public bool IsImage
        {
            get => _isImage;
            set
            {
                if (SetProperty(ref _isImage, value))
                {
                    OnPropertyChanged(nameof(IsDocument));
                    OnPropertyChanged(nameof(FileIconGlyph));
                }
            }
        }

        public bool IsDocument => !IsImage;

        public string FileExtension => System.IO.Path.GetExtension(FileName).ToLowerInvariant();

        public bool IsCodeFile => FileExtension switch
        {
            ".cs" or ".py" or ".js" or ".ts" or ".jsx" or ".tsx" or ".json" or ".xml" or ".yaml" or ".yml"
            or ".html" or ".css" or ".scss" or ".sql" or ".sh" or ".bat" or ".ps1" or ".rs" or ".go"
            or ".cpp" or ".c" or ".h" or ".hpp" or ".java" or ".kt" or ".swift" or ".dart" => true,
            _ => false
        };

        public string FileIconGlyph => IsImage ? "\uEB9F" : (IsCodeFile ? "\uE943" : "\uE8A5");

        public string MimeType
        {
            get => _mimeType;
            set => SetProperty(ref _mimeType, value);
        }

        public long ByteSize
        {
            get => _byteSize;
            set
            {
                if (SetProperty(ref _byteSize, value))
                {
                    OnPropertyChanged(nameof(FormattedSize));
                }
            }
        }

        public Microsoft.UI.Xaml.Media.Imaging.BitmapImage? PreviewImage
        {
            get => _previewImage;
            set => SetProperty(ref _previewImage, value);
        }

        private Microsoft.UI.Xaml.Media.Imaging.BitmapImage? _thumbnailImage;

        public Microsoft.UI.Xaml.Media.Imaging.BitmapImage? ThumbnailImage
        {
            get => _thumbnailImage ?? _previewImage;
            set => SetProperty(ref _thumbnailImage, value);
        }

        public string FormattedSize
        {
            get
            {
                if (ByteSize < 1024) return $"{ByteSize} B";
                if (ByteSize < 1024 * 1024)
                {
                    return (ByteSize / 1024.0).ToString("F1", System.Globalization.CultureInfo.InvariantCulture) + " KB";
                }

                return (ByteSize / (1024.0 * 1024.0)).ToString("F1", System.Globalization.CultureInfo.InvariantCulture) + " MB";
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        protected bool SetProperty<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
        {
            if (EqualityComparer<T>.Default.Equals(field, value)) return false;
            field = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
            return true;
        }

        protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}
