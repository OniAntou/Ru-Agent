using System.ComponentModel;
using System.Runtime.CompilerServices;
using RuAgent.Client;
using RuAgent.Protocol.Harness;

namespace RuApp.Models;

/// <summary>What a collapsed run of consecutive completed rows reads as.</summary>
internal enum AgentActivityFeedGroupKind
{
    None,
    Read,
    List,
}

public sealed partial class AgentActivityItem : INotifyPropertyChanged
{
    private AgentActivityKind _kind;
    private IReadOnlyList<TodoItemModel>? _todos;
    private AgentActivityState _state;
    private string? _fileName;
    private string? _relativePath;
    private int? _lineStart;
    private int? _lineEnd;
    private string? _symbol;
    private int? _count;
    private int? _added;
    private int? _removed;
    private int? _durationMs;
    private string _safeCode = "succeeded";
    private string? _toolDisplay;
    private string? _detail;

    public AgentActivityItem(AgentActivityModel activity)
    {
        ArgumentNullException.ThrowIfNull(activity);
        ActivityId = activity.ActivityId;
        Apply(activity);
    }

    public string ActivityId { get; }

    public AgentActivityKind Kind
    {
        get => _kind;
        private set => SetProperty(ref _kind, value);
    }

    /// <summary>
    /// The agent's task list, or null for an activity that carries none.
    /// </summary>
    /// <remarks>
    /// Rows rather than the wire record, so the template binds to display-ready state
    /// and does not have to know about status strings.
    /// </remarks>
    public IReadOnlyList<TodoItemModel>? Todos
    {
        get => _todos;
        private set
        {
            if (SetProperty(ref _todos, value))
            {
                OnPropertyChanged(nameof(HasTodos));
            }
        }
    }

    public bool HasTodos => _todos is { Count: > 0 };

    public AgentActivityState State
    {
        get => _state;
        private set => SetProperty(ref _state, value);
    }

    public string? FileName
    {
        get => _fileName;
        private set
        {
            if (SetProperty(ref _fileName, value))
            {
                OnPropertyChanged(nameof(HasFileName));
                OnPropertyChanged(nameof(DeliverableOpenAutomationName));
            }
        }
    }

    /// <summary>The edit's workspace-relative path when the activity carried a safe one.</summary>
    public string? RelativePath
    {
        get => _relativePath;
        private set
        {
            if (SetProperty(ref _relativePath, value))
            {
                OnPropertyChanged(nameof(ShowDeliverableOpen));
                OnPropertyChanged(nameof(DeliverableOpenAutomationName));
            }
        }
    }

    /// <summary>
    /// Whether this row is a presented file that the transcript can open in preview. Only
    /// deliverables carry a workspace-relative path; the open action is offered for those
    /// rows alone, as a focusable button beside the existing pointer shortcut.
    /// </summary>
    public bool ShowDeliverableOpen => Kind == AgentActivityKind.Deliverable && RelativePath is { Length: > 0 };

    /// <summary>The accessible name for the presented-file open action, naming the file it opens.</summary>
    public string DeliverableOpenAutomationName => RowSubject is { Length: > 0 } subject
        ? $"Open {subject} in preview"
        : "Open presented file in preview";

    public int? LineStart
    {
        get => _lineStart;
        private set => SetProperty(ref _lineStart, value);
    }

    public int? LineEnd
    {
        get => _lineEnd;
        private set => SetProperty(ref _lineEnd, value);
    }

    public string? Symbol
    {
        get => _symbol;
        private set => SetProperty(ref _symbol, value);
    }

    public int? Count
    {
        get => _count;
        private set => SetProperty(ref _count, value);
    }

    public int? Added
    {
        get => _added;
        private set => SetProperty(ref _added, value);
    }

    public int? Removed
    {
        get => _removed;
        private set => SetProperty(ref _removed, value);
    }

    public int? DurationMs
    {
        get => _durationMs;
        private set => SetProperty(ref _durationMs, value);
    }

    public string SafeCode
    {
        get => _safeCode;
        private set => SetProperty(ref _safeCode, value);
    }

    public string? ToolDisplay
    {
        get => _toolDisplay;
        private set => SetProperty(ref _toolDisplay, value);
    }

    public string? Detail
    {
        get => _detail;
        private set => SetProperty(ref _detail, value);
    }

    private bool _detailRepeats;
    private AgentActivityFeedGroupKind _feedGroupKind;
    private int _feedGroupCount;
    private IReadOnlyList<AgentActivityFeedGroupDetail> _feedGroupDetails = Array.Empty<AgentActivityFeedGroupDetail>();
    private bool _isFeedGroupExpanded;

    /// <summary>True when this row stands in for a run of read or list rows.</summary>
    internal bool IsFeedGrouped => _feedGroupKind != AgentActivityFeedGroupKind.None && _feedGroupCount > 0;

    /// <summary>Whether the group header replaces this row's plain header with a fold toggle.</summary>
    public bool ShowFeedGroupToggle => IsFeedGrouped;

    /// <summary>The original row lines an expanded group lists under its summary.</summary>
    public IReadOnlyList<AgentActivityFeedGroupDetail> FeedGroupDetails => _feedGroupDetails;

    /// <summary>Whether an expanded group is showing its original rows.</summary>
    public bool ShowFeedGroupDetails => IsFeedGrouped && _isFeedGroupExpanded;

    /// <summary>Chevron for the group fold: down when open, right when closed.</summary>
    public string FeedGroupChevronGlyph => _isFeedGroupExpanded ? "\uE70D" : "\uE76C";

    /// <summary>The group toggle's accessible name, naming the count it unfolds.</summary>
    public string FeedGroupToggleLabel => IsFeedGrouped
        ? $"{(IsFeedGroupExpanded ? "Collapse" : "Show")} details for {FeedGroupText}"
        : string.Empty;

    internal string FeedGroupVerb => _feedGroupKind switch
    {
        AgentActivityFeedGroupKind.Read => "Read",
        AgentActivityFeedGroupKind.List => "Listed",
        _ => string.Empty,
    };

    internal string FeedGroupSubject => _feedGroupKind switch
    {
        AgentActivityFeedGroupKind.Read => _feedGroupCount == 1 ? "1 file" : $"{_feedGroupCount} files",
        AgentActivityFeedGroupKind.List => _feedGroupCount == 1 ? "1 folder" : $"{_feedGroupCount} folders",
        _ => string.Empty,
    };

    internal string FeedGroupText => IsFeedGrouped
        ? $"{FeedGroupVerb} {FeedGroupSubject}"
        : string.Empty;

    /// <summary>
    /// Whether the group's original rows are open under its summary. Folded by
    /// default; the setting survives more rows joining the same group and clears
    /// once the group dissolves.
    /// </summary>
    public bool IsFeedGroupExpanded
    {
        get => _isFeedGroupExpanded;
        set
        {
            if (!IsFeedGrouped || !SetProperty(ref _isFeedGroupExpanded, value))
            {
                return;
            }

            OnPropertyChanged(nameof(ShowFeedGroupDetails));
            OnPropertyChanged(nameof(FeedGroupChevronGlyph));
            OnPropertyChanged(nameof(FeedGroupToggleLabel));
        }
    }

    /// <summary>
    /// Applies the derived summary a feed reconciliation assigns to the first row of a
    /// run of consecutive completed reads or lists. Hidden members and non-leaders
    /// clear it; details carry every original row, including the surviving one.
    /// </summary>
    internal void SetFeedGroup(AgentActivityFeedGroupKind kind, int count,
        IReadOnlyList<AgentActivityFeedGroupDetail>? details = null)
    {
        if (kind == AgentActivityFeedGroupKind.None || count <= 0)
        {
            kind = AgentActivityFeedGroupKind.None;
            count = 0;
            details = null;
        }

        details ??= Array.Empty<AgentActivityFeedGroupDetail>();
        if (_feedGroupKind == kind && _feedGroupCount == count
            && SameFeedGroupDetails(_feedGroupDetails, details))
        {
            return;
        }

        bool wasGrouped = IsFeedGrouped;
        _feedGroupKind = kind;
        _feedGroupCount = count;
        _feedGroupDetails = details;
        bool expansionChanged = false;
        if ((!IsFeedGrouped || !wasGrouped) && _isFeedGroupExpanded)
        {
            _isFeedGroupExpanded = false;
            expansionChanged = true;
        }

        OnPropertyChanged(nameof(IsFeedGrouped));
        OnPropertyChanged(nameof(ShowFeedGroupToggle));
        OnPropertyChanged(nameof(ShowFeedGroupDetails));
        OnPropertyChanged(nameof(ShowPlainHeader));
        OnPropertyChanged(nameof(FeedGroupDetails));
        OnPropertyChanged(nameof(FeedGroupVerb));
        OnPropertyChanged(nameof(FeedGroupSubject));
        OnPropertyChanged(nameof(FeedGroupText));
        OnPropertyChanged(nameof(FeedGroupToggleLabel));
        OnPropertyChanged(nameof(RowVerb));
        OnPropertyChanged(nameof(RowSubject));
        OnPropertyChanged(nameof(HasRowSubject));
        OnPropertyChanged(nameof(RowMeta));
        OnPropertyChanged(nameof(HasRowMeta));
        OnPropertyChanged(nameof(CompletedText));
        OnPropertyChanged(nameof(DisplayText));
        OnPropertyChanged(nameof(DisplayTooltip));
        OnPropertyChanged(nameof(HasDetail));
        OnPropertyChanged(nameof(ShowPlainDetail));
        if (expansionChanged)
        {
            OnPropertyChanged(nameof(IsFeedGroupExpanded));
            OnPropertyChanged(nameof(FeedGroupChevronGlyph));
        }
    }

    private static bool SameFeedGroupDetails(
        IReadOnlyList<AgentActivityFeedGroupDetail> left,
        IReadOnlyList<AgentActivityFeedGroupDetail> right)
    {
        if (left.Count != right.Count)
        {
            return false;
        }

        for (int i = 0; i < left.Count; i++)
        {
            if (!Equals(left[i], right[i]))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Marks this row's detail as a repeat of the row above.
    /// </summary>
    /// <remarks>
    /// A model that reuses the same deliberation across consecutive steps produces
    /// one Thinking row per step, and every one of them renders the same
    /// paragraph. The steps themselves stay -- their durations are what tells the
    /// reader where the time went -- but the paragraph is read once. The value
    /// itself is left alone: it is still what the row carries.
    /// </remarks>
    internal void SetDetailRepeated(bool repeated)
    {
        if (_detailRepeats == repeated)
        {
            return;
        }

        _detailRepeats = repeated;
        OnPropertyChanged(nameof(HasDetail));
        OnPropertyChanged(nameof(ShowThinkingDetail));
        OnPropertyChanged(nameof(ShowPlainDetail));
    }

    /// <summary>
    /// Whether the row shows the plain detail line.
    ///
    /// The producer decides when a detail is worth sending: a terminal command while it
    /// waits for approval, an edit preview while the edit runs. The view renders
    /// whatever arrives. It used to hide the detail of a running edit, which is the one
    /// frame that carries the preview at all — so the diff for the edit in front of the
    /// user was the single thing never shown.
    ///
    /// A preview is not a detail line: it renders as two panes, and both at once would
    /// print the change twice.
    ///
    /// Thinking rows never use the plain line: their detail lives in the collapsible
    /// quote block below, so a long deliberation does not push the answer off screen.
    /// </summary>
    public bool HasDetail => !IsFeedGrouped && !_detailRepeats && !string.IsNullOrWhiteSpace(Detail) && !IsEditPreview;

    public bool IsThinking => Kind == AgentActivityKind.Thinking;

    public bool HasThinkingDetail => IsThinking && HasDetail;

    /// <summary>
    /// The header is a toggle only for rows that have something to fold away. Every
    /// other row keeps the plain label, and a second clickable header would leave the
    /// row looking interactive without being so.
    /// </summary>
    public bool ShowPlainHeader => !HasThinkingDetail && !ShowRowDetailToggle && !IsFeedGrouped;

    public bool ShowPlainDetail => HasDetail
        && !IsThinking
        && Kind is not (AgentActivityKind.Terminal or AgentActivityKind.Narration or AgentActivityKind.Steer);

    public bool ShowThinkingDetail => HasThinkingDetail && IsThinkingExpanded;

    private bool _isThinkingExpanded;

    /// <summary>
    /// Whether the thinking quote block is open. Closed by default: thinking is
    /// metadata about the turn, and an always-open deliberation buries the reply
    /// it produced. Toggled from the row header; never persisted.
    /// </summary>
    public bool IsThinkingExpanded
    {
        get => _isThinkingExpanded;
        set
        {
            if (SetProperty(ref _isThinkingExpanded, value))
            {
                OnPropertyChanged(nameof(ShowThinkingDetail));
                OnPropertyChanged(nameof(ThinkingChevronGlyph));
            }
        }
    }

    /// <summary>Chevron for the thinking toggle: down when open, right when closed.</summary>
    public string ThinkingChevronGlyph => IsThinkingExpanded ? "\uE70D" : "\uE76C";

    /// <summary>Versioned edit preview, with legacy session compatibility.</summary>
    public bool IsEditPreview => Kind == AgentActivityKind.Edit
        && AgentEditPreviewCodec.TryDecode(Detail, out _, out _);

    public bool HasEditPreview => IsEditPreview;

    private bool _isEditPreviewExpanded;

    /// <summary>
    /// Whether the diff is open. A row starts folded: a diff nobody asked to see is the
    /// bulkiest thing the feed can carry, and the header already names the file it belongs
    /// to, so the panel is one click away rather than always in the way. The row owns this
    /// because the row header is the toggle: while the header lived inside the preview, the
    /// only way back to a folded diff was a chevron stranded on the panel it had just closed.
    /// </summary>
    public bool IsEditPreviewExpanded
    {
        get => _isEditPreviewExpanded;
        set
        {
            if (SetProperty(ref _isEditPreviewExpanded, value))
            {
                OnPropertyChanged(nameof(ShowEditPreview));
                OnPropertyChanged(nameof(LoadEditPreview));
                OnPropertyChanged(nameof(ShowTerminalOutput));
                OnPropertyChanged(nameof(LoadTerminalCard));
                OnPropertyChanged(nameof(EditPreviewChevronGlyph));
            }
        }
    }

    /// <summary>The diff itself, drawn only while it is open.</summary>
    public bool ShowEditPreview => HasEditPreview && IsEditPreviewExpanded;

    // The row builds a card only once it has something to show, and keeps it afterwards so
    // closing and reopening does not lose the card's scroll position or rebuild it.
    private bool _loadEditPreview;
    public bool LoadEditPreview => _loadEditPreview |= ShowEditPreview;

    /// <summary>Chevron for the edit toggle: down when open, right when closed.</summary>
    public string EditPreviewChevronGlyph => IsEditPreviewExpanded ? "\uE70D" : "\uE76C";

    public string EditBeforeText => IsEditPreview ? SplitEditPreview().Before : string.Empty;

    public string EditAfterText => IsEditPreview ? SplitEditPreview().After : string.Empty;

    private bool _isVisibleInFeed = true;

    /// <summary>Feed grouping collapses redundant rows; collapsed rows keep
    /// their data for history but leave the visible feed.</summary>
    /// <remarks>
    /// A status row that says only "ok" is not shown at all. It is the one kind of row
    /// whose entire job is to explain something, and "ok" explains nothing: the step
    /// around it either produced a row of its own or is visible in its absence. The row
    /// still exists and keeps its data; it just never earns a line in the feed.
    /// </remarks>
    public bool IsVisibleInFeed
    {
        get => _isVisibleInFeed && !IsSilentStatus;
        set => SetProperty(ref _isVisibleInFeed, value);
    }

    /// <summary>
    /// The command as one line, for the header that has to carry it.
    /// </summary>
    /// <remarks>
    /// A command can be a whole pipeline. The row names what ran, so the first line is
    /// enough; the output and the rest of the command live in the terminal panel.
    /// </remarks>
    private static string? CommandHeadline(string? detail)
    {
        if (string.IsNullOrWhiteSpace(detail))
        {
            return null;
        }

        string line = detail.Trim().Split('\n')[0].Trim();
        return line.Length <= 120 ? line : line[..120] + "…";
    }

    /// <summary>Whether this row's only content is the word for success.</summary>
    /// <remarks>A named tool on a status row (a subagent call, a question) says what it did.</remarks>
    private bool IsSilentStatus =>
        Kind == AgentActivityKind.Status && SafeCode is "ok" or "succeeded" && NamedStatusVerb(live: false) is null;

    /// <summary>
    /// Whether the row is a step of the run's work for the process header's count: a tool
    /// action, not thinking, narration, a steer or a status that says only "ok".
    /// </summary>
    internal bool CountsAsStep =>
        Kind is not (AgentActivityKind.Thinking or AgentActivityKind.Narration or AgentActivityKind.Steer
            or AgentActivityKind.Retry or AgentActivityKind.Compaction)
        // A status row is a step only when it names the tool that ran (a subagent call, a question).
        && (Kind != AgentActivityKind.Status || ToolDisplay is { Length: > 0 } && !IsSilentStatus);

    /// <summary>
    /// The verb for a status row the Host named after its tool. These tools have no kind of
    /// their own, and without a name the row read "Status: succeeded".
    /// </summary>
    internal string? NamedStatusVerb(bool live) => Kind != AgentActivityKind.Status ? null : ToolDisplay switch
    {
        "Spawn subagent" => live ? "Starting a subagent" : "Started a subagent",
        "Message subagent" => live ? "Messaging a subagent" : "Messaged a subagent",
        "Wait for subagent" => live
            ? Count is > 1 and var waiting ? $"Waiting for {waiting} subagents" : "Waiting for subagents"
            : null,
        "Cancel subagent" => live ? "Cancelling a subagent" : "Cancelled a subagent",
        "Apply subagent" => live ? "Applying subagent changes" : "Applied subagent changes",
        "List subagents" => live ? "Listing subagents" : "Listed subagents",
        "Create task" => live ? "Creating a task" : "Created a task",
        "List tasks" => live ? "Listing tasks" : "Listed tasks",
        "Read task" => live ? "Reading a task" : "Read a task",
        "Update task" => live ? "Updating a task" : "Updated a task",
        "Question" => live ? "Asking a question" : "Asked a question",
        // The session goal (ADR 0069); the row's detail says what changed.
        "Goal" => live ? "Updating the goal" : "Updated the goal",
        _ => null,
    };

    private int _collapsedDurationMs;

    /// <summary>Milliseconds folded in from collapsed same-group rows.</summary>
    public int CollapsedDurationMs
    {
        get => _collapsedDurationMs;
        set
        {
            if (SetProperty(ref _collapsedDurationMs, value))
            {
                OnPropertyChanged(nameof(EffectiveDurationMs));
                OnPropertyChanged(nameof(DisplayText));
        OnPropertyChanged(nameof(DisplayTooltip));
                OnPropertyChanged(nameof(CompletedText));
                OnPropertyChanged(nameof(MetadataText));
                OnPropertyChanged(nameof(HasDuration));
                OnPropertyChanged(nameof(DurationShortText));
            }
        }
    }

    public int? EffectiveDurationMs
    {
        get
        {
            if (DurationMs is { } own)
            {
                return own + CollapsedDurationMs;
            }

            return CollapsedDurationMs > 0 ? CollapsedDurationMs : null;
        }
    }

    public bool IsRunning => State == AgentActivityState.Started;
    public bool IsCompleted => State == AgentActivityState.Completed;
    public bool IsFailed => State == AgentActivityState.Failed;
    public bool IsWaiting => State == AgentActivityState.Waiting;

    /// <summary>
    /// A newer live row arrived while this Thinking row was still Started. Only one
    /// model step can be thinking at a time, so a later row means this step's transient
    /// completion frame was missed during a detached or reconnecting feed. Settle it as
    /// a plain completion (no invented duration or detail), still open to a real
    /// Completed frame that follows a retry row. Tool rows are deliberately never
    /// settled this way: parallel tool executions may legitimately keep several running.
    /// </summary>
    internal bool SettleSupersededThinking()
    {
        if (Kind != AgentActivityKind.Thinking || !IsRunning)
        {
            return false;
        }

        return UpdateFrom(new AgentActivityModel(
            ActivityId,
            AgentActivityKind.Thinking,
            AgentActivityState.Completed,
            FileName: null,
            LineStart: null,
            LineEnd: null,
            Symbol: null,
            Count: null,
            Added: null,
            Removed: null,
            DurationMs: null,
            SafeCode: "succeeded",
            ToolDisplay: null,
            DurableSequence: null,
            TransientSequence: null));
    }

    /// <summary>
    /// The run ended before this row's completion frame was applied: the frame can
    /// lose the race with the run's terminal transition, and frames are ignored
    /// once the controller is idle. Settle the row so it never keeps a running
    /// (or forever-waiting) affordance, and report the interruption instead of a
    /// false completion.
    /// </summary>
    public void SettleInterruptedRun()
    {
        if (State != AgentActivityState.Started && State != AgentActivityState.Waiting)
        {
            return;
        }

        State = AgentActivityState.Failed;
        SafeCode = "interrupted";
        ClearThinkingPreview();
        OnPropertyChanged(nameof(ThinkingPreview));
        OnPropertyChanged(nameof(HasThinkingPreview));
    }

    public string StatusGlyph => State switch
    {
        AgentActivityState.Started => "\uE895",
        AgentActivityState.Completed => "\uE73E",
        AgentActivityState.Failed => "\uEA39",
        AgentActivityState.Waiting => "\uE823",
        _ => "\uE895",
    };

    public string StartedText => Kind switch
    {
        AgentActivityKind.Thinking => "Thinking",
        AgentActivityKind.Todo => "Updating the plan",
        AgentActivityKind.Explore => FileName is { Length: > 0 } file
            ? $"Exploring {file}"
            : Count is { } count ? $"Exploring {Items(count)}" : "Exploring",
        AgentActivityKind.Search => Symbol is { Length: > 0 } symbol ? $"Searching for {symbol}" : "Searching",
        AgentActivityKind.Analyze => WithSubject(RowVerb),
        AgentActivityKind.Web or AgentActivityKind.Mcp or AgentActivityKind.Computer
            or AgentActivityKind.Skill or AgentActivityKind.Program => WithSubject(RowVerb),
        AgentActivityKind.Edit => ToolDisplay switch
        {
            "Delete" => "Deleting",
            "Restore" => "Restoring",
            "Write" => "Writing",
            _ => "Editing",
        },
        AgentActivityKind.Terminal => CommandHeadline(Detail) is { } running ? $"Running {running}" : "Running terminal task",
        AgentActivityKind.Compaction => Count is { } compacting
            ? (compacting == 1 ? "Compacting 1 context item" : $"Compacting {compacting} context items")
            : "Compacting context",
        AgentActivityKind.Retry => AgentRetryCopy.Started(SafeCode, Count),
        AgentActivityKind.Status when SafeCode == "frames_dropped" => "Some steps were temporarily skipped",
        AgentActivityKind.Status when NamedStatusVerb(live: true) is { } named => named,
        AgentActivityKind.Status => StatusWaitingText(SafeCode),
        AgentActivityKind.Advisor => "Consulting the advisor",
        AgentActivityKind.Deliverable => "Presenting a file",
        _ => "Working…",
    };

    /// <summary>
    /// What a waiting Status row says, by reason.
    /// </summary>
    /// <remarks>
    /// These rows carry the only explanation of why a run is paused, so they state the
    /// reason rather than repeating that something is waiting.
    /// </remarks>
    private static string StatusWaitingText(string safeCode) => safeCode switch
    {
        "waiting_subagents" => "Waiting for subagents",
        "inspection_required" => "Waiting: a read-only check is needed first",
        { Length: > 0 } code => "Waiting: " + code.Replace('_', ' '),
        _ => "Waiting",
    };

    public string CompletedText => IsFeedGrouped ? FeedGroupText : CompletedKindText;

    private string CompletedKindText => Kind switch
    {
        AgentActivityKind.Thinking => DurationText(),
        AgentActivityKind.Todo => Count is { } planned
            ? (planned == 1 ? "Planned 1 task" : $"Planned {planned} tasks")
            : "Plan updated",
        AgentActivityKind.Explore => FileName is { Length: > 0 } file
            ? $"Explored {file}"
            : Count is { } count ? $"Explored {Items(count)}" : "Explored",
        AgentActivityKind.Search => FormatSearch("Searched"),
        AgentActivityKind.Analyze => WithSubject(RowVerb),
        AgentActivityKind.Web or AgentActivityKind.Mcp or AgentActivityKind.Computer
            or AgentActivityKind.Skill or AgentActivityKind.Program => WithSubject(RowVerb),
        AgentActivityKind.Edit => ToolDisplay switch
        {
            "Delete" => "Deleted",
            "Restore" => "Restored",
            "Write" => "Wrote",
            _ => "Edited",
        },
        AgentActivityKind.Terminal => CommandHeadline(Detail) is { } ran ? $"Ran {ran}" : "Ran terminal task",
        AgentActivityKind.Compaction => Count is { } compacted
            ? (compacted == 1 ? "Compacted 1 context item" : $"Compacted {compacted} context items")
            : "Compacted context",
        AgentActivityKind.Retry => AgentRetryCopy.Completed(SafeCode),
        // Real receipts carry named codes (`subagent_listed`, `team_task_created`, …), not
        // just ok/succeeded; a named Status tool still says what it did after it settles.
        AgentActivityKind.Status when NamedStatusVerb(live: false) is { } named => named,
        AgentActivityKind.Status => StatusText(SafeCode),
        AgentActivityKind.Advisor => "Consulted the advisor",
        AgentActivityKind.Deliverable => "Presented a file",
        _ => "Completed",
    };

    public string WaitingText => RuApp.Services.AgentWaitPresentation.Headline(Kind == AgentActivityKind.Status, SafeCode);

    /// <summary>
    /// The row label's tooltip. A waiting row whose headline explains its code keeps the
    /// code here, where a bug report can still find it.
    /// </summary>
    public string DisplayTooltip => State == AgentActivityState.Waiting && RuApp.Services.AgentWaitPresentation.IsExplained(SafeCode)
        ? $"{DisplayText} ({SafeCode})"
        : DisplayText;

    /// <summary>
    /// What a Status row says when its safe code names nothing more specific.
    /// </summary>
    /// <remarks>
    /// The old default was the word "Completed", which described the state and not the
    /// activity: several unrelated rows all read the same, and a reader could not tell what
    /// had completed. A status row exists to explain something, so when it has no
    /// explanation it falls back to naming itself rather than to a synonym for "done".
    /// </remarks>
    private static string StatusText(string safeCode) => safeCode switch
    {
        "frames_dropped" => "Some steps were temporarily skipped",
        // An agent_wait that ran out of time is a check-in, not a failure: the children
        // are still working and the main agent chose how long to wait.
        "subagent_wait_timeout" => "Checked subagents · still working",
        "subagent_wait_completed" => "Received subagent results",
        "subagent_spawned" => "Started a subagent",
        "inspection_required" => "Waiting: an action needs a read-only check first",
        { Length: > 0 } code => "Status: " + code.Replace('_', ' '),
        _ => "Status update",
    };

    /// <summary>
    /// What a failed row says.
    /// </summary>
    /// <remarks>
    /// A tool row keeps the wording it had while it ran. The row was already the
    /// subject — its label names the action and its pill names the file — and failure
    /// changes the state, which is what the colour is for. Putting a failure sentence
    /// in the label's place renamed the row at the exact moment the reader was
    /// tracking it: "Writing" beside script.js became "Failed: policy denied", and the
    /// file that failed went unmentioned.
    ///
    /// Status and Thinking rows are the exception. Neither names an action, and both
    /// exist to report what happened: for them the reason *is* the report, and losing
    /// it would leave a cancelled or unbuildable model call saying nothing at all.
    /// </remarks>
    public string FailedText => Kind switch
    {
        AgentActivityKind.Status or AgentActivityKind.Thinking => FailureSentence(SafeCode),
        // Terminal is the one tool row whose running wording cannot survive the process:
        // "Running <command>" stops being true the moment the command exits, so a settled
        // one says "Ran <command>" and lets the colour carry how it went. It also means a
        // row the run settled without a terminal frame stops claiming to still be running,
        // which is how two rows for one command used to appear.
        AgentActivityKind.Terminal => CompletedText,
        _ => StartedText,
    };

    /// <summary>
    /// The sentence for a row that exists to explain itself, by reason.
    ///
    /// A bare "Failed" leaves the reader with nothing to act on. The code is a stable
    /// machine token, so it is translated here rather than shown: `prompt_contract_invalid`
    /// is not a sentence. An unrecognised code falls back to the token with its
    /// underscores opened out, which is still more than the word "Failed" says.
    /// </summary>
    private static string FailureSentence(string? safeCode) => safeCode switch
    {
        // The run stopped part way; the call itself was never answered.
        "interrupted" => "Stopped before finishing",
        "model_failed" => "Model call failed",
        "prompt_contract_invalid" => "Prompt rejected by the runtime",
        "cancelled" => "Cancelled",
        "transport_failure" => "Lost connection to the tool",
        { Length: > 0 } code => "Failed: " + code.Replace('_', ' '),
        _ => "Failed",
    };

    public bool HasLineDelta => Kind == AgentActivityKind.Edit && (Added is not null || Removed is not null);
    public bool HasNoLineDelta => !HasLineDelta;
    public bool HasLineDeltaAndBaseMetadata => HasLineDelta && !string.IsNullOrWhiteSpace(BaseMetadataText);
    public string AddedDeltaText => $"+{Added ?? 0}";
    public string RemovedDeltaText => $"−{Removed ?? 0}";

    public string BaseMetadataText
    {
        get
        {
            var parts = new List<string>();
            // ToolDisplay is intentionally omitted: every DisplayText already
            // names the verb (Exploring/Editing/Running …), so repeating it
            // here produced "Explored Explore" style duplication.
            // Explore target is likewise in DisplayText ("Explored {file}").
            if (!string.IsNullOrWhiteSpace(FileName) && Kind != AgentActivityKind.Explore)
            {
                parts.Add(FileName!);
            }

            if (LineStart is { } start && LineEnd is { } end)
            {
                parts.Add($"L{start}–{end}");
            }

            if (!string.IsNullOrWhiteSpace(Symbol) && Kind != AgentActivityKind.Search)
            {
                parts.Add(Symbol!);
            }

            if (Count is { } count && Kind == AgentActivityKind.Search)
            {
                parts.Add(SearchListsFiles
                    ? (count == 1 ? "1 file" : $"{count} files")
                    : (count == 1 ? "1 result" : $"{count} results"));
            }

            return string.Join(" · ", parts);
        }
    }
    public string MetadataText
    {
        get
        {
            var parts = new List<string>();
            var baseMeta = BaseMetadataText;
            if (!string.IsNullOrWhiteSpace(baseMeta))
            {
                parts.Add(baseMeta);
            }

            if (HasLineDelta)
            {
                parts.Add($"{AddedDeltaText} {RemovedDeltaText}");
            }

            // A waiting headline that cannot name its reason keeps the machine code on
            // the muted line; an explained one moves it to the tooltip. A failed headline
            // already translated it, so the code would only repeat noise; the copy action
            // carries it instead.
            if (State == AgentActivityState.Waiting
                && !string.IsNullOrWhiteSpace(SafeCode)
                && !RuApp.Services.AgentWaitPresentation.IsExplained(SafeCode))
            {
                parts.Add(SafeCode);
            }

            return string.Join(" · ", parts);
        }
    }

    public bool HasFileName => !string.IsNullOrWhiteSpace(FileName);

    /// <summary>
    /// Whether the metadata pill has anything to show. The pill wraps the whole
    /// cluster so an empty one never renders as a bare rounded box.
    /// </summary>
    public bool HasMetadata => !string.IsNullOrWhiteSpace(MetadataText);

    public bool HasDuration => DurationShortText != null;

    /// <summary>Glanceable duration chip for settled non-thinking rows.
    /// Thinking rows already spell the duration out in words.</summary>
    public string? DurationShortText
    {
        get
        {
            if (Kind == AgentActivityKind.Thinking || EffectiveDurationMs is not { } ms)
            {
                return null;
            }

            return ms < 1000
                ? $"{ms}ms"
                : (ms / 1000d).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + "s";
        }
    }

    public string DisplayText => IsFeedGrouped
        ? FeedGroupText
        : Kind == AgentActivityKind.Narration
        ? NarrationText
        : Kind == AgentActivityKind.Steer
        ? SteerRowText
        : State switch
    {
        AgentActivityState.Started => StartedText,
        AgentActivityState.Completed => CompletedText,
        AgentActivityState.Waiting => WaitingText,
        AgentActivityState.Failed => FailedText,
        _ => "Working…",
    };

    /// <summary>
    /// What the model said while it worked, as the row's own text.
    /// </summary>
    /// <remarks>
    /// The sentence <em>is</em> the row: narration is not a label describing an action, so it
    /// carries no verb prefix and no metadata — a reader scanning the feed reads what the
    /// model said, the same way they read a reply.
    /// </remarks>
    private string NarrationText => string.IsNullOrWhiteSpace(Detail) ? "Speaking" : Detail!;

    /// <summary>
    /// A message the user sent into the working run (ADR 0056), shown where the model read it.
    /// </summary>
    private string SteerRowText => string.IsNullOrWhiteSpace(Detail) ? "You steered the run" : "You: " + Detail;

    /// <summary>The user's steer as typed, for the user message the transcript shows for it.</summary>
    public string SteerText => Detail ?? string.Empty;

    /// <summary>When the run read this steer, or null when the Host did not say.</summary>
    public DateTimeOffset? DeliveredAt { get; private set; }

    /// <summary>
    /// Applies a newer frame for the same activity id. A stale <c>Started</c>
    /// frame arriving after the row already settled (reorder or retry) is
    /// ignored so a finished row can never resurrect. Returns false when skipped.
    /// </summary>
    public bool UpdateFrom(AgentActivityModel activity)
    {
        ArgumentNullException.ThrowIfNull(activity);
        if (!string.Equals(ActivityId, activity.ActivityId, StringComparison.Ordinal))
        {
            throw new ArgumentException("Activity id cannot change.", nameof(activity));
        }

        if (activity.State == AgentActivityState.Started
            && State is AgentActivityState.Completed or AgentActivityState.Failed)
        {
            return false;
        }

        // A row settled by SettleInterruptedRun keeps that outcome: a deferred
        // frame arriving after the run ended must not turn the interruption into
        // a completion, and must not replace its wording.
        if (IsSettledInterruption)
        {
            return false;
        }

        Apply(activity);
        return true;
    }

    /// <summary>
    /// True when the row was settled by <see cref="SettleInterruptedRun"/> instead
    /// of a real completion frame. Deferred terminal frames must not overwrite it.
    /// </summary>
    public bool IsSettledInterruption =>
        State == AgentActivityState.Failed
        && string.Equals(SafeCode, "interrupted", StringComparison.Ordinal);

    public event PropertyChangedEventHandler? PropertyChanged;

    private void Apply(AgentActivityModel activity)
    {
        CaptureTerminalPreview(activity);
        Kind = activity.Kind;
        State = activity.State;
        FileName = activity.FileName;
        RelativePath = activity.RelativePath;
        LineStart = activity.LineStart;
        LineEnd = activity.LineEnd;
        Symbol = activity.Symbol;
        Count = activity.Count;
        Added = activity.Added;
        Removed = activity.Removed;
        DurationMs = activity.DurationMs;
        SafeCode = activity.SafeCode;
        ToolDisplay = activity.ToolDisplay;
        // A settled frame may omit the code a running one never had; keep the last known.
        if (activity.ExitCode is { } exitCode) ExitCode = exitCode;
        // Only the settled thinking frame names its stored reasoning; keep it once known.
        if (activity.ReasoningPayloadId is { } reasoning) ReasoningPayloadId = reasoning;
        if (activity.DeliveredAt is { } delivered) DeliveredAt = delivered;
        // Only a completed tool frame names a stored image; keep it once known too.
        ApplyToolImageFrame(activity);
        // Producer only sends the edit preview on Started; Completed carries
        // Detail=null. Keep the preview so a fast edit stays visible after settle.
        if (!string.IsNullOrWhiteSpace(activity.Detail) || !IsEditPreview)
        {
            Detail = activity.Detail;
        }

        // The producer replaces the list wholesale, so the newest activity carrying one
        // is the whole truth and there is nothing to merge here.
        Todos = activity.Todos is { Count: > 0 } rows
            ? rows.Select(row => new TodoItemModel(row.Content, row.Status)).ToArray()
            : null;

        // A settled row has no live line; keeping the text would let a stale frame
        // reappear if the same activity frame ever arrived again.
        if (!IsRunning)
        {
            ClearThinkingPreview();
        }

        OnPropertyChanged(nameof(IsVisibleInFeed));
        OnPropertyChanged(nameof(IsRunning));
        OnPropertyChanged(nameof(IsCompleted));
        OnPropertyChanged(nameof(IsFailed));
        OnPropertyChanged(nameof(IsWaiting));
        OnPropertyChanged(nameof(StatusGlyph));
        OnPropertyChanged(nameof(StartedText));
        OnPropertyChanged(nameof(CompletedText));
        OnPropertyChanged(nameof(WaitingText));
        OnPropertyChanged(nameof(FailedText));
        OnPropertyChanged(nameof(MetadataText));
        OnPropertyChanged(nameof(BaseMetadataText));
        OnPropertyChanged(nameof(HasFileName));
        OnPropertyChanged(nameof(HasMetadata));
        OnPropertyChanged(nameof(HasDuration));
        OnPropertyChanged(nameof(DurationShortText));
        OnPropertyChanged(nameof(HasLineDelta));
        OnPropertyChanged(nameof(HasNoLineDelta));
        OnPropertyChanged(nameof(HasLineDeltaAndBaseMetadata));
        OnPropertyChanged(nameof(AddedDeltaText));
        OnPropertyChanged(nameof(RemovedDeltaText));
        OnPropertyChanged(nameof(DisplayText));
        OnPropertyChanged(nameof(DisplayTooltip));
        OnPropertyChanged(nameof(EffectiveDurationMs));
        OnPropertyChanged(nameof(Detail));
        OnPropertyChanged(nameof(HasDetail));
        OnPropertyChanged(nameof(IsThinking));
        OnPropertyChanged(nameof(HasThinkingDetail));
        OnPropertyChanged(nameof(ShowPlainHeader));
        OnPropertyChanged(nameof(ShowPlainDetail));
        OnPropertyChanged(nameof(ShowThinkingDetail));
        OnPropertyChanged(nameof(ThinkingChevronGlyph));
        OnPropertyChanged(nameof(IsEditPreview));
        OnPropertyChanged(nameof(HasEditPreview));
        OnPropertyChanged(nameof(IsEditPreviewExpanded));
        OnPropertyChanged(nameof(ShowEditPreview));
        OnPropertyChanged(nameof(LoadEditPreview));
        OnPropertyChanged(nameof(EditPreviewChevronGlyph));
        OnPropertyChanged(nameof(EditBeforeText));
        OnPropertyChanged(nameof(EditAfterText));
        OnPropertyChanged(nameof(RowVerb));
        OnPropertyChanged(nameof(ThinkingPreview));
        OnPropertyChanged(nameof(HasThinkingPreview));
        NotifyTerminalPresentation();
    }

    /// <summary>"no items" rather than "0 items": an empty listing is a finding, not a count.</summary>
    private static string Items(int count) => count switch
    {
        0 => "no items",
        1 => "1 item",
        _ => $"{count} items",
    };

    private string WithSubject(string verb) => RowSubject is { Length: > 0 } subject ? $"{verb} {subject}" : verb;

    private string FormatSearch(string prefix)
    {
        if (Symbol is { Length: > 0 } symbol && Count is { } count)
        {
            var resultSuffix = SearchListsFiles
                ? count switch { 0 => "no files", 1 => "1 file", _ => $"{count} files" }
                : count switch { 0 => "no matches", 1 => "1 result", _ => $"{count} results" };
            return $"{prefix} for {symbol} · {resultSuffix}";
        }

        return Symbol is { Length: > 0 } ? $"{prefix} for {Symbol}" : prefix;
    }

    private string DurationText()
    {
        if (EffectiveDurationMs is not { } duration)
        {
            return "Thought";
        }

        if (duration < 1000)
        {
            return "Thought briefly";
        }

        var seconds = Math.Round(duration / 1000d);
        return seconds == 1
            ? "Thought for 1 second"
            : $"Thought for {seconds:0} seconds";
    }

    private bool SetProperty<T>(ref T storage, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(storage, value))
        {
            return false;
        }

        storage = value;
        OnPropertyChanged(propertyName);
        // The headline verb reads state, kind and tool display; any of them moving
        // can change its tense or wording.
        if (propertyName is nameof(State) or nameof(Kind) or nameof(ToolDisplay) or nameof(SafeCode))
            OnPropertyChanged(nameof(RowVerb));
        // The open thinking block shows the excerpt until the whole reasoning is read.
        if (propertyName is nameof(Detail)) OnPropertyChanged(nameof(ThinkingText));

        return true;
    }

    private (string Before, string After) SplitEditPreview()
    {
        AgentEditPreviewCodec.TryDecode(Detail, out var before, out var after);
        return (before, after);
    }

    private void OnPropertyChanged(string? propertyName) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
