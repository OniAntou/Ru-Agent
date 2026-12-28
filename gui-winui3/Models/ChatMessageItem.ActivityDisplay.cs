using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Linq;
using RuAgent.Protocol.Harness;

namespace RuApp.Models;

public partial class ChatMessageItem
{
    private bool _compactAgentActivity;
    private bool _autoCollapseCompleted;
    private string? _aiActivitySummary;
    private bool _isActivityDetailsExpanded;
    private double _contentWidth = RuApp.Services.ConversationWidthState.DefaultWidth;
    private ObservableCollection<AssistantSegment> _compactTextSegments = new();

    /// <summary>Reading-column width applied to this row; cheap to update on every drag.</summary>
    public double ContentWidth
    {
        get => _contentWidth;
        set
        {
            if (SetProperty(ref _contentWidth, value)) OnPropertyChanged(nameof(UserBubbleMaxWidth));
        }
    }

    /// <summary>Share of the column a user's text bubble may take.</summary>
    public const double UserBubbleWidthRatio = 0.8;

    /// <summary>
    /// A long message still reads as the user's, on the right: its bubble leaves part of the
    /// column empty on the left instead of spanning it edge to edge.
    /// </summary>
    public double UserBubbleMaxWidth => ContentWidth * UserBubbleWidthRatio;

    /// <summary>Local presentation preference; never changes stored activity or text.</summary>
    public bool CompactAgentActivity
    {
        get => _compactAgentActivity;
        set
        {
            if (SetProperty(ref _compactAgentActivity, value)) NotifyActivityDisplayChanged();
        }
    }

    /// <summary>Per-message disclosure state, retained while new activities arrive.</summary>
    public bool IsActivityDetailsExpanded
    {
        get => _isActivityDetailsExpanded;
        set
        {
            if (!value) _revealed = null;
            if (SetProperty(ref _isActivityDetailsExpanded, value)) NotifyActivityDisplayChanged();
        }
    }

    public bool ActivityDetailsCollapsed => ShowActivitySummary && !IsActivityDetailsExpanded;

    /// <summary>Whether the turn has process rows to fold behind the header.</summary>
    public bool HasProcess =>
        HasAgentActivities || Segments?.Any(segment => segment is ActivitySegment) == true;

    public bool ShowProcessHeader => ShowActivitySummary && HasProcess;

    private IEnumerable<AgentActivityItem> ProcessSteps
    {
        get
        {
            var segmented = Segments?.OfType<ActivitySegment>()
                .Select(segment => segment.Item).ToList();
            if (segmented is { Count: > 0 }) return segmented;
            return AgentActivities ?? Enumerable.Empty<AgentActivityItem>();
        }
    }

    public string ProcessGlyph => KindGlyph(ProcessSteps.LastOrDefault()?.Kind);

    /// <summary>
    /// Any folded step failed. A failed row keeps its own danger tone; the shared
    /// summary line takes the danger tone only when the turn itself failed (IsError),
    /// so one tool error does not repaint the whole recap red.
    /// </summary>
    public bool ProcessIsFailed => ProcessSteps.Any(item => item.IsFailed);

    public bool ProcessIsWaiting => ProcessSteps.Any(item => item.IsWaiting);

    /// <summary>The process header's projection over the rows it folds; live while the turn streams.</summary>
    private RuApp.Services.AgentActivitySummary ProcessSummary =>
        RuApp.Services.AgentActivitySummaryProjection.ForSteps(ProcessSteps, IsStreaming);

    /// <summary>
    /// The live phase detail (or thinking line) while the turn works. Once finished,
    /// the header shows only "Worked for X" — and mentions a count only if steps failed.
    /// </summary>
    public string ProcessMeta
    {
        get
        {
            if (!ShowProcessHeader) return string.Empty;
            if (ShowAiProcessHeader)
            {
                var parts = new List<string>(2);
                if (Duration is { } elapsed) parts.Add(FormatDuration(elapsed));
                if (ProcessSummary.Failed > 0) parts.Add($"{ProcessSummary.Failed} failed");
                return string.Join(" · ", parts);
            }

            if (IsStreaming) return RuApp.Services.AgentActivitySummaryProjection.LivePhase(ProcessSteps).Detail;
            var summary = ProcessSummary;
            return summary.Failed == 0 ? string.Empty : $"{summary.Failed} failed";
        }
    }

    /// <summary>
    /// Host-written post-turn summary of this run's work (ADR 0076). Only a settled,
    /// non-failed turn not waiting on the reader may show it; deterministic text remains
    /// the immediate fallback while no summary exists.
    /// </summary>
    public string? AiActivitySummary
    {
        get => _aiActivitySummary;
        set
        {
            var normalized = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
            if (SetProperty(ref _aiActivitySummary, normalized)) NotifyActivityDisplayChanged();
        }
    }

    private bool ShowAiProcessHeader =>
        !IsStreaming && !IsError && !ProcessIsWaiting && _aiActivitySummary is { Length: > 0 };

    private static string KindGlyph(AgentActivityKind? kind) => kind switch
    {
        AgentActivityKind.Explore => "\uE8A5",
        AgentActivityKind.Search => "\uE721",
        AgentActivityKind.Edit => "\uE70F",
        // The literal prompt, in the app's mono font: the boxed CommandPrompt glyph
        // is the heaviest mark the compact summary could carry.
        AgentActivityKind.Terminal => RuApp.Controls.ActivityRowGlyphs.TerminalPrompt,
        AgentActivityKind.Todo => "\uE9D5",
        AgentActivityKind.Compaction => "\uE73F",
        AgentActivityKind.Retry => "\uE72C",
        AgentActivityKind.Thinking => "\uE82F",
        _ => "\uE945",
    };

    public TimeSpan? Duration =>
        _completedAt is { } end && end >= Timestamp ? end - Timestamp : null;

    /// <summary>
    /// True while the header's tail carries the live thinking line. That line changes every
    /// reasoning paragraph, so the disclosure keeps it out of its accessible name and tooltip:
    /// visual only, like the activity row's preview.
    /// </summary>
    public bool IsLiveThinkingDetail =>
        ShowProcessHeader && IsStreaming && ProcessSummary.LiveDetail.Length > 0;

    /// <summary>DSH-style disclosure title: Worked for / Took, with a named failure state.</summary>
    public string ProcessHeader
    {
        get
        {
            if (!ShowProcessHeader) return string.Empty;
            if (ShowAiProcessHeader) return _aiActivitySummary!;
            // Live: natural phase derived from the turn's step history.
            if (IsStreaming) return RuApp.Services.AgentActivitySummaryProjection.LivePhase(ProcessSteps).Title;
            var duration = Duration;
            if (IsError)
            {
                return duration is { } failed ? $"Took {FormatDuration(failed)} · failed" : "Failed";
            }

            return duration is { } completed ? $"Worked for {FormatDuration(completed)}" : "Worked";
        }
    }

    internal static string FormatDuration(TimeSpan duration)
    {
        duration = duration < TimeSpan.Zero ? TimeSpan.Zero : duration;
        if (duration.TotalHours >= 1)
            return $"{(int)duration.TotalHours}h {duration.Minutes}m";
        if (duration.TotalMinutes >= 1)
            return $"{(int)duration.TotalMinutes}m {duration.Seconds}s";
        return $"{Math.Max(1, (int)Math.Round(duration.TotalSeconds))}s";
    }

    /// <summary>
    /// Whether this turn has a compact activity summary. Compact mode shows one from
    /// the start; verbose mode gets one only after a finished turn is auto-collapsed,
    /// so a running turn keeps every row.
    /// </summary>
    public bool ShowActivitySummary => CompactAgentActivity || AutoCollapseCompleted;

    /// <summary>True once a finished verbose turn collapsed its own process rows.</summary>
    public bool AutoCollapseCompleted => _autoCollapseCompleted;

    /// <summary>
    /// Collapses a finished assistant turn that has an answer and no row still
    /// running or waiting. Failed turns without an answer stay verbose so the
    /// failure is visible without an extra click.
    /// </summary>
    internal void AutoCollapseCompletedTurn()
    {
        if (_autoCollapseCompleted
            || IsStreaming
            || Role != "assistant"
            || !HasText
            || AgentActivities is not { Count: > 0 } activities
            || activities.Any(item => item.IsRunning || item.IsWaiting))
        {
            return;
        }

        _autoCollapseCompleted = true;
        // The folded turn shows prose only; opening it starts its own reveal.
        _revealed = null;
        RevealPending = false;
        OnPropertyChanged(nameof(AutoCollapseCompleted));
        NotifyActivityDisplayChanged();
    }

    public ObservableCollection<AssistantSegment>? DisplayedSegments =>
        ActivityDetailsCollapsed && Segments is not null ? _compactTextSegments : _revealed ?? VerboseReveal() ?? Segments;

    private void NotifyActivityDisplayChanged()
    {
        OnPropertyChanged(nameof(ActivityDetailsCollapsed));
        OnPropertyChanged(nameof(ShowActivitySummary));
        OnPropertyChanged(nameof(HasProcess));
        OnPropertyChanged(nameof(ShowProcessHeader));
        OnPropertyChanged(nameof(ProcessHeader));
        OnPropertyChanged(nameof(ProcessGlyph));
        OnPropertyChanged(nameof(ProcessMeta));
        OnPropertyChanged(nameof(IsLiveThinkingDetail));
        OnPropertyChanged(nameof(ProcessIsFailed));
        OnPropertyChanged(nameof(ProcessIsWaiting));
        OnPropertyChanged(nameof(DisplayedSegments));
        OnPropertyChanged(nameof(ShowLegacyActivityFeed));
        UpdateActivityGaps();
    }

    /// <summary>Space between a reply's prose and the activity rows beside it.</summary>
    internal const double ActivityGapSize = 12;

    /// <summary>
    /// Gives each prose slice room on the side where an activity row sits, so the rows
    /// read as their own block instead of running into the reply. Computed over what
    /// is displayed: a collapsed compact turn shows prose only and needs no gaps.
    /// </summary>
    private void UpdateActivityGaps()
    {
        // Read without the first-display side effect: that starts a reveal, and this runs
        // on every notification, before the turn's streaming state is settled.
        var shown = ActivityDetailsCollapsed && Segments is not null ? _compactTextSegments : _revealed ?? Segments;
        if (shown is null) return;
        for (var i = 0; i < shown.Count; i++)
        {
            if (shown[i] is not TextSegment text) continue;
            var before = i > 0 && shown[i - 1] is ActivitySegment ? ActivityGapSize : 0;
            var after = i + 1 < shown.Count && shown[i + 1] is ActivitySegment ? ActivityGapSize : 0;
            text.ActivityGap = new Microsoft.UI.Xaml.Thickness(0, before, 0, after);
        }
    }

    /// <summary>True while the collapsed view shows the settled fallback rather than the tail.</summary>
    private bool _compactShowsFallback;

    /// <summary>
    /// The prose a collapsed turn shows: only the text after its last activity row.
    /// Narration written between rows belongs to the process the summary line folds,
    /// so it reappears in place when the turn is expanded instead of piling up under
    /// the summary. A settled turn whose tail is empty (it ended on an activity) shows
    /// its last prose instead, so a collapsed turn never hides its final answer.
    /// </summary>
    private void UpdateCompactSegments(NotifyCollectionChangedEventArgs? change = null)
    {
        // A live text-only append extends the shown tail. Keep those text objects,
        // including their streaming/error state, without rescanning history. An
        // appended activity starts a new tail and rebuilds below.
        if (!_compactShowsFallback
            && change?.Action == NotifyCollectionChangedAction.Add && change.NewItems is { } added
            && change.NewStartingIndex == Segments!.Count - added.Count
            && !added.OfType<ActivitySegment>().Any())
        {
            foreach (var item in added)
                if (item is TextSegment text) _compactTextSegments.Add(text);
            UpdateActivityGaps();
            return;
        }

        _compactTextSegments = new ObservableCollection<AssistantSegment>(CompactProse(out _compactShowsFallback));
        OnPropertyChanged(nameof(DisplayedSegments));
        UpdateActivityGaps();
    }

    private IEnumerable<TextSegment> CompactProse(out bool isFallback)
    {
        isFallback = false;
        if (Segments is not { } segments) return Enumerable.Empty<TextSegment>();

        var tailStart = 0;
        for (var i = segments.Count - 1; i >= 0; i--)
        {
            if (segments[i] is ActivitySegment)
            {
                tailStart = i + 1;
                break;
            }
        }

        var tail = segments.Skip(tailStart).OfType<TextSegment>().ToList();
        if (IsStreaming || tail.Any(text => text.HasText)) return tail;

        var lastProse = segments.Take(tailStart).OfType<TextSegment>().LastOrDefault(text => text.HasText);
        if (lastProse is null) return tail;
        isFallback = true;
        return new[] { lastProse };
    }
}
