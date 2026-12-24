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
    public sealed class SessionOpenedEventArgs : EventArgs
    {
        public SessionOpenedEventArgs(string sessionId, string title)
        {
            SessionId = sessionId;
            Title = title;
        }

        public string SessionId { get; }
        public string Title { get; }
    }

    public sealed class SessionStartedEventArgs(string sessionId, string prompt) : EventArgs
    {
        public string SessionId { get; } = sessionId;
        public string Prompt { get; } = prompt;
    }

    /// <summary>
    /// Raised when opening a session adopts its stored permission preset, so
    /// the host can reflect the durable choice in its own preset surfaces.
    /// </summary>
    public sealed class SessionPresetAdoptedEventArgs : EventArgs
    {
        public SessionPresetAdoptedEventArgs(string sessionId, AgentPermissionPreset preset)
        {
            SessionId = sessionId;
            Preset = preset;
        }

        public string SessionId { get; }
        public AgentPermissionPreset Preset { get; }
    }

    public sealed class ChatMessageTemplateSelector : DataTemplateSelector
    {
        public DataTemplate? UserTemplate { get; set; }
        public DataTemplate? AssistantTemplate { get; set; }

        /// <summary>The model fallback notice (ADR 0066).</summary>
        public DataTemplate? NoticeTemplate { get; set; }

        /// <summary>An app or composer message (<see cref="ChatNotices"/>).</summary>
        public DataTemplate? StatusNoticeTemplate { get; set; }

        protected override DataTemplate? SelectTemplateCore(object item, DependencyObject container)
        {
            if (item is ChatMessageItem msg)
            {
                if (msg.Role == "user") return UserTemplate;
                if (msg.Role == ModelFallbackPresentation.Role && NoticeTemplate is not null) return NoticeTemplate;
                if (msg.Role == ChatNotices.Role && StatusNoticeTemplate is not null) return StatusNoticeTemplate;
                return AssistantTemplate;
            }
            return base.SelectTemplateCore(item, container);
        }
    }

    public sealed class AssistantSegmentTemplateSelector : DataTemplateSelector
    {
        public DataTemplate? TextTemplate { get; set; }
        public DataTemplate? ActivityTemplate { get; set; }

        protected override DataTemplate? SelectTemplateCore(object item, DependencyObject container)
        {
            if (item is TextSegment) return TextTemplate;
            if (item is ActivitySegment) return ActivityTemplate;
            return base.SelectTemplateCore(item, container);
        }
    }

    public sealed partial class ChatView : UserControl, IDisposable, IMarkdownLinkHost
    {
        // The composer and welcome column. It is the message column plus the composer's
        // own text inset on each side, so typed text and transcript text share an edge.
        private const double ComposerTextInset = 16;
        // About 100 characters of body text: wide enough for tables and code, short
        // enough that the eye finds the next line.
        private const double NarrowWidthThreshold = 900;
        private const double MediumWidthThreshold = 1280;
        // Cover both 16px composer margins even at the narrow breakpoint.
        private const double NarrowHorizontalInset = 32;
        private const double MediumHorizontalInset = 48;
        private const double WideHorizontalInset = 96;
        private const double MinAvailableInputWidth = 160;
        private const int MaxImageAttachmentBytes = Services.ChatAttachmentPolicy.MaxImageAttachmentBytes;
        private const int MaxTextAttachmentBytes = Services.ChatAttachmentPolicy.MaxTextAttachmentBytes;

        private ApiService? _apiService;
        private HarnessEventSink? _harnessEvents;
        private string? _harnessScenario;
        private readonly ChatSessionPresentation _sessionPresentation = new();
        private string _activeSessionId => _sessionPresentation.SessionId;
        public string CurrentSessionId => _activeSessionId;

        private long _sessionOpenGeneration => _sessionPresentation.Generation;

        private IReadOnlyList<TodoItemModel>? _latestTodos;
        private bool _todoPanelExpanded;
        private string _activeSessionTitle = "New Chat";
        private AgentRunController? _agentController;
        private readonly AgentSessionRecovery _agentSessionRecovery = new();
        private bool _agentBusySeen;
        private string _agentWorkspace = string.Empty;
        private string? _defaultAgentWorkspace;
        private string? _requestedWorkspace;
        // Host-confirmed (workspace_kind == "scratch") only; a path's shape never decides it.
        private bool _requestedWorkspaceIsScratch;
        private bool _agentWorkspaceIsScratch;

        /// <summary>True while the chat works in a Ru-owned scratch folder, not a chosen project.</summary>
        public bool CurrentWorkspaceIsScratch => _agentWorkspaceIsScratch;
        /// <summary>Last approved identity hash per workspace path; drives the re-trust copy only.</summary>
        private readonly WorkspaceTrustMemoryStore _workspaceTrustMemory = new();
        private readonly SessionHistoryPresenter _sessionHistoryPresenter = new();
        private bool _agentActionPending => _sessionHistoryPresenter.IsActionPending;
        private bool _isSendingUserTurn;
        /// <summary>
        /// The transcript, bound to the chat list. A batch collection so the two
        /// bulk loads (session open, end-of-turn reload) replace hundreds of rows
        /// with one reset notification instead of one notification per row.
        /// </summary>
        public BatchObservableCollection<ChatMessageItem> Messages { get; } = new();
        /// <summary>The composer's unsent content: attachments, per-session drafts and the turn queue.</summary>
        public ChatComposerViewModel Composer { get; }

        /// <summary>The session's permission preset and the Host's stored version of it.</summary>
        public SessionPresetViewModel Presets { get; }
        public ObservableCollection<AgentActivityItem> AgentActivities { get; } = new();
        private readonly AgentActivityFeedPresenter _agentActivityFeed = new();
        private readonly Dictionary<string, int> _activitySplitOffsetById = new(StringComparer.Ordinal);
        private int _segmentFrozenLength;

        /// <summary>
        /// Length of the run's cumulative reply text already shown in bubbles above the
        /// latest steer (ADR 0056); the live bubble shows only what comes after it.
        /// </summary>
        private int _replyTextBase;

        /// <summary>Steer activities already shown as the user's message in this turn.</summary>
        private readonly HashSet<string> _liveSteerActivityIds = new(StringComparer.Ordinal);

        private ChatMessageItem? _activeAgentAssistantMessage;
        private string? _activeAgentRunId;
        private string? _activeWorkspaceId;
        private bool _activeAgentReplyReceived;
        private AgentModelUsage? _activeAgentUsage;
        private readonly RetainedContextMeterPresenter _retainedContextMeter = new();
        private readonly AgentReplyAccumulator _replyAccumulator = new();
        private readonly AgentReplyRenderScheduler _replyRenderScheduler;
        private readonly object _accumulatorLock = new();

        public ChatView()
        {
            ModelSelection = new ChatModelPickerViewModel(action =>
            {
                if (!DispatcherQueue.TryEnqueue(() => action()))
                {
                    GuiDiagnosticWriter.AppendTraceLine("[ChatView] dispatcher rejected a model selection update.");
                }
            });
            ModelSelection.PickerProjectionReady += OnModelSelectionPickerReady;
            _subagentModels = new SubagentModelCatalog(ModelSelection);
            ModelSelection.SelectionChanged += OnModelSelectionChanged;
            Composer = new ChatComposerViewModel(RunPanel);
            Presets = new SessionPresetViewModel(new HostSessionPresetBackend(() => _apiService, () => _agentController));
            Composer.TextReplaced += OnComposerTextReplaced;
            this.InitializeComponent();
            // From the shared allowance constant: the popup must not claim a number the
            // estimate does not charge.
            ToolTipService.SetToolTip(ContextMessagesLabel, ContextPanelPresenter.ImagesTooltip);
            InitializeConversationWidth();
            RunPanel.PropertyChanged += OnRunPanelPropertyChanged;
            RunPanel.ApprovalArrived += OnRunPanelApprovalArrived;
            RunPanel.QuestionArrived += OnRunPanelQuestionArrived;
            RunPanel.TrustPromptRequested += OnRunPanelTrustPromptRequested;
            RunPanel.LocalStatusShown += OnRunPanelLocalStatusShown;
            RunPanel.LocalStatusCleared += OnRunPanelLocalStatusCleared;
            // A size chosen while the transcript is open repaints the rows already on
            // screen; without this only rows created afterwards would pick it up.
            TranscriptTypography.Instance.PropertyChanged += OnTranscriptTypographyChanged;
            AgentActivityDisplayPreferences.Instance.PropertyChanged += OnActivityDisplayPreferenceChanged;
            RefreshTranscriptTypography();
            _replyRenderScheduler = new AgentReplyRenderScheduler(
                _replyAccumulator,
                callback =>
                {
                    if (!DispatcherQueue.TryEnqueue(() => callback()))
                    {
                        throw new OperationCanceledException("The chat dispatcher rejected a render callback.");
                    }
                },
                ApplyReplySnapshot);
            ChatListView.ItemsSource = Messages;
            InitializeChatScrolling();
            AttachmentPreviewList.ItemsSource = Composer.Attachments;
            QueuedTurnsList.ItemsSource = Composer.Queue.Items;
            Composer.Queue.Items.CollectionChanged += OnQueuedTurnsChanged;
            Messages.CollectionChanged += OnMessagesChanged;
            RootGrid.SizeChanged += OnRootGridSizeChanged;
            ChatListView.ContainerContentChanging += OnChatContainerContentChanging;
            this.Loaded += OnChatViewLoaded;
            InitializeChatHoverEffects();
            InitializeSidePanel();
            InitializeMessageRail();
            InitializeChatHeader();
            UpdateViewMode();
        }

        private void OnQueuedTurnsChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
            => UpdateQueuedTurnsPanel();

        private void OnMessagesChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
        {
            // A history load replaces the whole list in one Reset, which carries no
            // NewItems: every message then needs the preference, not none of them.
            if (e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Reset) RefreshActivityDisplay();
            else ApplyActivityDisplayPreference(e.NewItems);
            Services.ReplyChoices.CloseAnswered(Messages);
            ApplyConversationWidth(e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Reset
                ? Messages
                : e.NewItems?.Cast<Models.ChatMessageItem>());
            _transcriptRevision++;
            UpdateViewMode();
        }

        private void OnRootGridSizeChanged(object sender, SizeChangedEventArgs e)
        {
            ApplyInputWidth();
            ApplyComposerPlacement();
        }

        private void OnChatViewLoaded(object sender, RoutedEventArgs e)
        {
            ApplyInputWidth();
            EnsureNewMessagesPillWired();
        }

        private void InitializeChatHoverEffects()
        {
            if (AttachImageButton != null)
            {
                AttachImageButton.PointerEntered += OnAttachImagePointerEntered;
                AttachImageButton.PointerExited += OnAttachImagePointerExited;
            }

            if (ContextMeterButton != null)
            {
                ContextMeterButton.PointerEntered += OnContextMeterPointerEntered;
                ContextMeterButton.PointerExited += OnContextMeterPointerExited;
            }
        }

        private void OnAttachImagePointerEntered(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
        {
            if (AttachImageButton is null) return;
            Services.UiMotion.FadeBrush(AttachImageButton, Control.BackgroundProperty, (Brush)Application.Current.Resources["RuCanvasBrush"]);
            if (AttachImageIcon != null) Services.UiMotion.FadeBrush(AttachImageIcon, IconElement.ForegroundProperty, (Brush)Application.Current.Resources["RuInkBrush"]);
        }

        private void OnAttachImagePointerExited(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
        {
            if (AttachImageButton is null) return;
            Services.UiMotion.FadeBrush(AttachImageButton, Control.BackgroundProperty, null);
            if (AttachImageIcon != null) Services.UiMotion.FadeBrush(AttachImageIcon, IconElement.ForegroundProperty, (Brush)Application.Current.Resources["RuMutedBrush"]);
        }

        private DispatcherTimer? _contextHoverTimer;
        private readonly ContextHoverState _contextHoverState = new();

        private void OnContextMeterPointerEntered(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
        {
            if (ContextMeterButton is null) return;
            _contextHoverState.ObservePointer(inside: true);
            var canvas = (Brush)Application.Current.Resources["RuCanvasBrush"];
            Services.UiMotion.FadeBrush(ContextMeterButton, Control.BackgroundProperty, canvas);
            if (!_contextHoverState.CanOpen) return;

            // One timer for the control's lifetime: a fresh DispatcherTimer per
            // hover churned allocations and left the previous Tick handler behind
            // until the next hover.
            if (_contextHoverTimer is null)
            {
                _contextHoverTimer = new DispatcherTimer
                {
                    Interval = Services.UiTiming.ChatFlash
                };
                _contextHoverTimer.Tick += OnContextHoverTimerTick;
            }

            _contextHoverTimer.Stop();
            _contextHoverTimer.Start();
        }

        private void OnContextHoverTimerTick(object? sender, object e)
        {
            _contextHoverTimer?.Stop();
            if (_contextHoverState.CanOpen
                && ContextWindowFlyout != null
                && !ContextWindowFlyout.IsOpen
                && ContextMeterButton != null)
            {
                try
                {
                    ContextWindowFlyout.ShowAt(ContextMeterButton, new Microsoft.UI.Xaml.Controls.Primitives.FlyoutShowOptions
                    {
                        ShowMode = Microsoft.UI.Xaml.Controls.Primitives.FlyoutShowMode.TransientWithDismissOnPointerMoveAway
                    });
                }
                catch
                {
                    ContextWindowFlyout.ShowAt(ContextMeterButton);
                }
            }
        }

        private void OnContextMeterPointerExited(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
        {
            if (ContextMeterButton is null) return;
            var position = e.GetCurrentPoint(ContextMeterButton).Position;
            bool pointerStillInside = ContextMeterButton.ActualWidth > 0
                && ContextMeterButton.ActualHeight > 0
                && position.X >= 0
                && position.Y >= 0
                && position.X < ContextMeterButton.ActualWidth
                && position.Y < ContextMeterButton.ActualHeight;
            _contextHoverState.ObservePointer(pointerStillInside);
            if (pointerStillInside) return;

            Services.UiMotion.FadeBrush(ContextMeterButton, Control.BackgroundProperty, null);
            _contextHoverTimer?.Stop();
        }

        private void UpdateViewMode()
        {
            bool started = HasConversationRows;
            if (started) HideWelcomeNotice();
            UpdateWelcomeHero(started);
            ApplySidePanelState();
            RefreshBackdropEffect();
            ViewModeChanged?.Invoke();
        }

        /// <summary>The conversation went from empty to started or back.</summary>
        public event Action? ViewModeChanged;

        public bool IsEmptyConversation => !HasConversationRows;

        /// <summary>Where the greeting is drawn, or null before it has a layout.</summary>
        public Windows.Foundation.Rect? GreetingBounds(UIElement relativeTo)
        {
            if (WelcomeHeroPanel is not { ActualWidth: > 0, ActualHeight: > 0 } hero) return null;
            return hero.TransformToVisual(relativeTo)
                .TransformBounds(new Windows.Foundation.Rect(0, 0, hero.ActualWidth, hero.ActualHeight));
        }

        /// <summary>
        /// Re-evaluates the welcome decoration after a theme switch. The Meteor
        /// Shower theme animates the meteor field; plain Light/Dark stay still.
        /// </summary>
        public void RefreshBackdropEffect()
        {
            bool show = !HasConversationRows;
            var theme = MainWindow.CurrentTheme;
            if (MeteorShowerField != null)
            {
                MeteorShowerField.IsActive = show && theme == UiTheme.DarkMeteorShower;
            }

        }

        public event EventHandler<SessionOpenedEventArgs>? SessionOpened;

        public event EventHandler<SessionStartedEventArgs>? SessionStarted;

        public event EventHandler<SessionPresetAdoptedEventArgs>? SessionPresetAdopted;

        private ProviderCatalogController? _providerCatalogController;
        private bool _ownsProviderCatalogController;
        private GroupedProviderCatalogController? _groupedCatalogs;
        private bool _ownsGroupedCatalogs;

        public void Initialize(
            ApiService apiService,
            HarnessEventSink? harnessEvents = null,
            string? harnessScenario = null,
            AgentRunController? agentController = null,
            string? defaultAgentWorkspace = null,
            ProviderCatalogController? providerCatalogController = null,
            GroupedProviderCatalogController? groupedProviderCatalogs = null)
        {
            _apiService = apiService;
            _harnessEvents = harnessEvents;
            _harnessScenario = harnessScenario;
            _agentController = agentController;
            // A chat without a chosen folder has no workspace yet: the Host allocates a scratch
            // workspace when the first run is created. Never fall back to the install directory.
            string? defaultWorkspace = string.IsNullOrWhiteSpace(defaultAgentWorkspace)
                ? null
                : defaultAgentWorkspace.Trim();
            _defaultAgentWorkspace = defaultWorkspace;
            SetAgentWorkspace(defaultWorkspace ?? string.Empty);
            UpdateChatHeaderWorkspace();
            _providerCatalogController = providerCatalogController ?? new ProviderCatalogController(new ProviderCatalogService(apiService));
            _ownsProviderCatalogController = providerCatalogController == null;
            _groupedCatalogs = groupedProviderCatalogs ?? new GroupedProviderCatalogController(new ProviderCatalogService(apiService));
            _ownsGroupedCatalogs = groupedProviderCatalogs == null;
            AttachModelSelection();
            _agentController?.PropertyChanged += OnAgentControllerChanged;
            _agentController?.ActivityReceived += OnAgentActivityReceived;
            _agentController?.SummaryReceived += OnAgentSummaryReceived;
            _agentController?.AssistantDeltaReceived += OnAgentAssistantDeltaReceived;
            _agentController?.ToolOutputReceived += OnAgentToolOutputReceived;
            _agentController?.ReasoningPreviewReceived += OnAgentReasoningPreviewReceived;
            _agentController?.UsageReceived += OnAgentUsageReceived;
            _agentController?.ContextStepStarted += OnAgentContextStepStarted;
            _agentController?.ModelStepCompleted += OnAgentModelStepCompleted;
            _agentController?.ContextCompacted += OnAgentContextCompacted;
            if (_agentController is not null) _agentController.ContextEstimateReceived += OnContextEstimateReceived;
            if (_agentController is not null) _agentController.SubagentsChanged += OnAgentSubagentsChanged;
            _agentController?.RunAdopted += OnAgentRunAdopted;
            ApprovalPanel.DecisionRequested += OnApprovalDecisionRequested;
            QuestionPanel.AnswerRequested += OnQuestionAnswerRequested;
            TrustPanel.DecisionRequested += OnTrustPanelDecisionRequested;
            UpdateAgentInlineState();

            ChatInputTextBox.TextChanged += OnChatInputTyping;
            ChatInputTextBox.TextChanged += OnSlashDraftChanged;
            ChatInputTextBox.TextChanged += OnSessionReferenceDraftChanged;
            ChatInputTextBox.SelectionChanged += OnChatInputCaretMoved;
            ChatInputTextBox.Loaded += OnComposerReferenceInputLoaded;
            ChatInputTextBox.SizeChanged += OnComposerReferenceInputSizeChanged;
            AppearanceState.Instance.Changed += OnComposerReferenceAppearanceChanged;
            ChatInputTextBox.LostFocus += OnSlashComposerLostFocus;
            ChatInputTextBox.LostFocus += OnSessionReferenceComposerLostFocus;

            Messages.CollectionChanged += (_, __) => UpdateContextUsage();
            Composer.Attachments.CollectionChanged += (_, __) => UpdateContextUsage();
            Composer.ReferencesChanged += OnComposerReferencesChanged;

            _ = LoadChatModelsAsync();
        }

        public void ReinitializeBackend(
            ApiService apiService,
            AgentRunController? agentController,
            ProviderCatalogController? providerCatalogController,
            GroupedProviderCatalogController? groupedProviderCatalogs)
        {
            _apiService = apiService;
            if (_ownsProviderCatalogController && _providerCatalogController is not null)
            {
                // Replacing a controller this view owns means the old one has no
                // other owner: dispose it (never blocking the UI thread) instead
                // of leaving its requests to the GC. A fault is only logged.
                var ownedCatalog = _providerCatalogController;
                GuiDiagnosticWriter.DisposeInBackground(ownedCatalog, "[ChatView] Catalog");
            }
            if (_ownsGroupedCatalogs && _groupedCatalogs is not null)
            {
                var ownedGrouped = _groupedCatalogs;
                GuiDiagnosticWriter.DisposeInBackground(ownedGrouped, "[ChatView] Grouped catalog");
            }
            if (_agentController != null)
            {
                _agentController.PropertyChanged -= OnAgentControllerChanged;
                _agentController.ActivityReceived -= OnAgentActivityReceived;
                _agentController.SummaryReceived -= OnAgentSummaryReceived;
                _agentController.AssistantDeltaReceived -= OnAgentAssistantDeltaReceived;
                _agentController.ToolOutputReceived -= OnAgentToolOutputReceived;
                _agentController.ReasoningPreviewReceived -= OnAgentReasoningPreviewReceived;
                _agentController.UsageReceived -= OnAgentUsageReceived;
                _agentController.ContextStepStarted -= OnAgentContextStepStarted;
                _agentController.ModelStepCompleted -= OnAgentModelStepCompleted;
                _agentController.ContextCompacted -= OnAgentContextCompacted;
                _agentController.ContextEstimateReceived -= OnContextEstimateReceived;
                _agentController.SubagentsChanged -= OnAgentSubagentsChanged;
                _agentController.RunAdopted -= OnAgentRunAdopted;
            }

            _agentController = agentController;
            _providerCatalogController = providerCatalogController ?? new ProviderCatalogController(new ProviderCatalogService(apiService));
            _ownsProviderCatalogController = providerCatalogController == null;
            _groupedCatalogs = groupedProviderCatalogs ?? new GroupedProviderCatalogController(new ProviderCatalogService(apiService));
            _ownsGroupedCatalogs = groupedProviderCatalogs == null;
            AttachModelSelection();

            if (_agentController != null)
            {
                _agentController.PropertyChanged += OnAgentControllerChanged;
                _agentController.ActivityReceived += OnAgentActivityReceived;
                _agentController.SummaryReceived += OnAgentSummaryReceived;
                _agentController.AssistantDeltaReceived += OnAgentAssistantDeltaReceived;
                _agentController.ToolOutputReceived += OnAgentToolOutputReceived;
                _agentController.ReasoningPreviewReceived += OnAgentReasoningPreviewReceived;
                _agentController.UsageReceived += OnAgentUsageReceived;
                _agentController.ContextStepStarted += OnAgentContextStepStarted;
                _agentController.ModelStepCompleted += OnAgentModelStepCompleted;
                _agentController.ContextCompacted += OnAgentContextCompacted;
                _agentController.ContextEstimateReceived += OnContextEstimateReceived;
                _agentController.SubagentsChanged += OnAgentSubagentsChanged;
                _agentController.RunAdopted += OnAgentRunAdopted;
            }

            UpdateAgentInlineState();
            _ = LoadChatModelsAsync();
        }
    }
}
