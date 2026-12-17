using System.Drawing;
using System.Text;
using RuAgent.Cli.Images;
using RuAgent.Cli.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace RuAgent.Cli.TerminalGui;

/// <summary>
/// Responsive landing/session window with a scrolling transcript, composer and session header.
/// State changes go through this facade so the run loop never touches views.
/// Slash suggestions and approval/trust/picker/secret panels float over the transcript.
/// </summary>
public sealed partial class TgChatWindow : Window
{
    private sealed record ModalInputState(string Text, int InsertionPoint);

    /// <summary>Masked secret input is bounded like the sequential reader's secret prompt.</summary>
    private const int MaxSecretChars = 4096;

    private TgSlashDropdown? _slashDropdown;
    private readonly TgCommandPalette _commandPalette = new();
    private TgCommandPaletteView? _commandPaletteView;
    private string? _commandPaletteDraft;
    private int _commandPaletteDraftCursor;
    private TgPanelHost? _panel;
    private Func<int, int, IReadOnlyList<CardLine>>? _panelCard;
    private TgDocumentPanel? _document;
    private ApprovalPrompt? _approval;
    private ChoiceList? _choices;
    private bool _choicesAllowDelete;
    private bool _approvalWaiting;
    private bool _secretPanel;
    private readonly StringBuilder _secret = new();
    private string _secretProvider = string.Empty;
    private IApplication? _resizeApp;
    private ModalInputState? _modalInputState;
    private bool _relayoutInProgress;
    private bool _resizeSettlePending;
    internal void RefreshSessionLayout() => Relayout();

    private TgChatWindow()
    {
        BorderStyle = LineStyle.None;
        SetScheme(TgPalette.Scheme(TuiToken.Ink));

        Header = new TgHeaderView { X = 0, Y = 0, Width = Dim.Fill() };
        HeaderDivider = new TgRuleView();
        Transcript = new TgTranscriptView { X = 0, Y = 1, Width = Dim.Fill(), Height = Dim.Fill(TgComposerView.RowCount + 2) };
        Composer = new TgComposerView { X = 0, Y = Pos.AnchorEnd(TgComposerView.RowCount + 1), Width = Dim.Fill(), Height = TgComposerView.RowCount };
        Composer.PresetChanged += preset => { Header.SetPreset(preset); Relayout(); };
        Hints = new TgHintsView { X = 0, Y = Pos.AnchorEnd(1), Width = Dim.Fill() };
        // An open panel lists its own keys in its footer; the composer hints would repeat them.
        Hints.KeysHidden = () => HasBlockingOverlay || _slashDropdown?.SuperView is not null;
        // Only pickers darken the conversation: behind an approval or a question it is what
        // the user is deciding on.
        Transcript.Dimmed = () => IsCommandPaletteOpen || _choices is not null && _panel?.SuperView is not null;
        Todos = new TgTodosView();
        Todos.DetailsRequested += () => ToggleTodos();
        Landing = new TgLandingView
        {
            IsWordmarkOccluded = frame => HasBlockingOverlay
                || (IsSlashDropdownOpen && _slashDropdown!.Frame.IntersectsWith(frame)),
        };

        Add(Transcript, Landing, Header, HeaderDivider, Composer, Hints, Todos);
        CanFocus = true;

        // The pre-chat wordmark owns the transcript region only while it is empty; the
        // first row (or /clear) toggles it exactly like the classic landing screen.
        Transcript.FirstContentAppended += HideLanding;
        Transcript.ContentCleared += ShowLanding;
        Transcript.LiveActivityChanged += hasLive =>
        {
            // A turn's live row (thinking/tool/writing) is content the operator asked for:
            // the wordmark must not sit on top of it while the first rows are still landing.
            if (hasLive)
            {
                HideLanding();
            }
            else if (!Transcript.HasContent)
            {
                // A turn that produced no rows (e.g. Continue on an empty transcript)
                // returns to the wordmark when its live row clears.
                ShowLanding();
            }
        };
        Transcript.UnseenOutputChanged += hasUnseenOutput => Hints.SetTranscriptUnread(hasUnseenOutput);
        Transcript.FollowingTailChanged += followingTail => Hints.SetTranscriptFollowing(followingTail);

        // The dropdown is driven from the composer text itself: every edit (typed, history,
        // programmatic) refreshes it, and accepting writes the command back through the same
        // channel so the two can never disagree.
        Composer.Input.ContentsChanged += (_, _) =>
        {
            Transcript.ClearTextSelection();
            Hints.ClearCommandFeedback();
            RefreshSlashDropdown();
        };
        Composer.LayoutChanged += (_, _) => Relayout();
    }

    public TgHeaderView Header { get; }
    public TgRuleView HeaderDivider { get; }
    public TgTranscriptView Transcript { get; }
    public TgComposerView Composer { get; }
    public TgHintsView Hints { get; }
    internal TgTodosView Todos { get; }

    /// <summary>The aurora/gray wordmark shown until the transcript has content.</summary>
    public TgLandingView Landing { get; }

    internal void TickWelcome()
    {
        Landing.Tick();
    }

    private void HideLanding()
    {
        Landing.ClearRasterWordmark();
        Landing.Visible = false;
        Relayout();
        Landing.SetNeedsDraw();
    }

    private void ShowLanding()
    {
        Landing.Visible = true;
        Relayout();
        Landing.SetNeedsDraw();
    }

    public bool IsSlashDropdownOpen => _slashDropdown?.SuperView is not null;
    public bool IsCommandPaletteOpen => _commandPaletteView?.SuperView is not null;
    public bool IsModalPanelOpen => _panel?.SuperView is not null || _questionPanel?.SuperView is not null;

    /// <summary>The floating card host's laid-out size, for panel parity tests.</summary>
    internal (int Width, int Height)? ModalPanelSize =>
        _panel?.SuperView is null ? null : (_panel.Viewport.Width, _panel.Viewport.Height);
    internal bool HasBlockingOverlay => IsModalPanelOpen || IsDocumentPanelOpen || IsCommandPaletteOpen;
    internal SemaphoreSlim ModalRequestGate { get; } = new(1, 1);
    public string CommandPaletteQuery => _commandPalette.Query;

    internal event Action? ClipboardPasteRequested;

    internal void RequestClipboardPaste()
    {
        if (HasBlockingOverlay || MostFocused != Composer.Input)
        {
            return;
        }

        ClipboardPasteRequested?.Invoke();
    }

    /// <summary>Routes terminal text to the active input without changing a hidden draft.</summary>
    internal bool TryPasteText(string text)
    {
        if (_questionPanel?.SuperView is not null)
        {
            _questionPanel.Paste(text);
            return true;
        }
        if (IsCommandPaletteOpen)
        {
            var firstLine = text.Split(['\r', '\n'], 2)[0];
            SetCommandPaletteQuery(CommandPaletteQuery + firstLine);
            return true;
        }

        if (_secretPanel && IsModalPanelOpen)
        {
            AppendSecret(text);
            return true;
        }

        if (IsModalPanelOpen || IsDocumentPanelOpen || MostFocused != Composer.Input)
        {
            return false;
        }

        Composer.Input.TryInsertDraft(text);
        return true; // Refused oversized input is handled too; never bubble into another view.
    }

    /// <summary>True while the read-only output window is over the transcript.</summary>
    public bool IsDocumentPanelOpen => _document?.SuperView is not null;

    /// <summary>Test seam: the open output window.</summary>
    public TgDocumentPanel Document => _document ?? throw new InvalidOperationException("no document window");

    /// <summary>
    /// Opens the read-only output window over the transcript for the commands that only
    /// report. The rows stay in the transcript too: closing the window is a look, not a
    /// discard, so the operator can still scroll back to the report afterwards.
    /// </summary>
    public void ShowDocument(string title, IReadOnlyList<string> body)
    {
        ArgumentNullException.ThrowIfNull(body);
        _todosDocumentOpen = false;
        Transcript.ClearTextSelection();
        // The window takes the keyboard, so the suggestion list must not linger behind it.
        HideSlashDropdown();
        HidePanel();
        if (_document is null)
        {
            _document = new TgDocumentPanel();
            _document.Closed += HideDocument;
            TgModalLayout.Apply(_document, this, measureHeight: _document.MeasureHeight);
        }

        _document.SetContent(title, body);
        if (_document.SuperView is null)
        {
            Add(_document);
        }

        SetNeedsDraw();
        _document.SetFocus();
    }

    public void HideDocument()
    {
        _todosDocumentOpen = false;
        if (_document?.SuperView is not null)
        {
            Remove(_document);
            DocumentClosed?.Invoke();
        }

        SetNeedsDraw();
        if (App is not null)
        {
            FocusComposer();
        }
    }

    /// <summary>Decision token of a confirmed approval/trust/picker panel.</summary>
    public event Action<string>? PanelConfirmed;

    /// <summary>Escape on a panel: an approval denies, a picker aborts.</summary>
    public event Action? PanelCancelled;

    /// <summary>
    /// Delete on a picker that allows it: the value of the row under the cursor, so the owner
    /// can confirm and run the destructive action. The panel closes like a confirm.
    /// </summary>
    public event Action<string>? PanelDeleteRequested;

    /// <summary>The read-only output window closed, by Enter or by Escape.</summary>
    public event Action? DocumentClosed;

    /// <summary>
    /// Focus must be granted after the app's first loop iterations; a SetFocus before
    /// Run (or on the first tick) is ignored, which the spike reproduced. Callers use
    /// this from a one-shot timeout once the window is live.
    /// </summary>
    public void FocusComposer()
    {
        SetFocus();
        Composer.Input.SetFocus();
    }

    /// <summary>
    /// Opens or refreshes the slash dropdown for the composer's current text. The composer
    /// keeps focus — typing must keep filtering the list — so the run loop routes Up/Down,
    /// Enter/Tab and Escape here instead of the composer.
    /// </summary>
    public void ShowSlashDropdown()
    {
        var matches = ChatCommandCatalog.FindMatches(Composer.Input.Text?.ToString() ?? string.Empty);
        if (matches.Count == 0)
        {
            HideSlashDropdown();
            return;
        }

        if (_slashDropdown is null)
        {
            var dropdown = new TgSlashDropdown
            {
                X = Pos.Left(Composer),
                Width = Dim.Width(Composer)
            };
            int DropdownHeight() => Math.Min(dropdown.PanelHeight, Math.Max(3, Composer.Frame.Y));
            dropdown.Height = Dim.Func(_ => DropdownHeight());
            // Frame.Height still describes the previous match set while Y is measured.
            // Use the current measurement for both so filtering cannot leave a gap.
            dropdown.Y = Pos.Func(_ => Math.Max(0, Composer.Frame.Y - DropdownHeight()));
            dropdown.CommandAccepted += command =>
            {
                Composer.Input.Text = command + " ";
                Composer.Input.InsertionPoint = Composer.Input.Text.Length;
                HideSlashDropdown();
                Composer.Input.SetFocus();
            };
            dropdown.Closed += HideSlashDropdown;
            _slashDropdown = dropdown;
        }

        var wasOpen = _slashDropdown.SuperView is not null;
        var previousHeight = _slashDropdown.PanelHeight;
        _slashDropdown.SetMatches(matches);
        var heightChanged = _slashDropdown.PanelHeight != previousHeight;
        if (!wasOpen)
        {
            Add(_slashDropdown);
        }

        // Opening and height changes expose cells from the old menu bounds; redraw
        // the parent to erase those cells. Stable-height updates only draw the list.
        if (!wasOpen || heightChanged)
        {
            SetNeedsDraw();
        }
    }

    public void HideSlashDropdown()
    {
        if (_slashDropdown?.SuperView is null)
        {
            return;
        }

        Remove(_slashDropdown);
        SetNeedsDraw();
    }

    public void MoveSlashDropdown(int delta) => _slashDropdown?.Move(delta);

    public string? AcceptSlashDropdown() => _slashDropdown?.Accept();

    public void OpenCommandPalette()
    {
        if (IsModalPanelOpen || IsCommandPaletteOpen)
        {
            return;
        }

        Transcript.SetNeedsDraw();
        Transcript.ClearTextSelection();
        HideSlashDropdown();
        _commandPaletteDraft = Composer.Input.Text?.ToString() ?? string.Empty;
        _commandPaletteDraftCursor = Composer.Input.InsertionPoint;
        _commandPalette.Reset();
        _commandPaletteView ??= new TgCommandPaletteView(_commandPalette);
        TgModalLayout.Apply(_commandPaletteView, this,
            measureHeight: _commandPaletteView.MeasureHeight);
        Add(_commandPaletteView);
        Composer.Input.SetFocus();
        SetNeedsDraw();
    }

    public void SetCommandPaletteQuery(string query)
    {
        if (!IsCommandPaletteOpen)
        {
            return;
        }

        _commandPalette.SetQuery(query);
        // Filtering changes the card's height; the rows it gives back belong to the window.
        _commandPaletteView?.SetNeedsLayout();
        Transcript.SetNeedsDraw();
        SetNeedsDraw();
    }

    public void MoveCommandPaletteSelection(int delta)
    {
        if (!IsCommandPaletteOpen)
        {
            return;
        }

        _commandPalette.Move(delta);
        _commandPaletteView?.SetNeedsDraw();
    }

    public string? SelectedCommandPaletteCommand => IsCommandPaletteOpen ? _commandPalette.SelectedCommand : null;

    public void AcceptCommandPaletteSelection()
    {
        if (SelectedCommandPaletteCommand is not { } command)
        {
            return;
        }

        Composer.Input.Text = command + " ";
        Composer.Input.InsertionPoint = Composer.Input.Text.Length;
        CloseCommandPalette(restoreDraft: false);
    }

    public void DismissCommandPalette() => CloseCommandPalette(restoreDraft: true);

    public void ShowCommandPaletteBusyHint()
    {
        _commandPalette.SetStatusMessage("active turn in progress · apply command after it finishes");
        _commandPaletteView?.SetNeedsLayout();
        SetNeedsDraw();
        Hints.ShowFeedback("finish turn before applying command", true);
    }

    private void CloseCommandPalette(bool restoreDraft)
    {
        if (_commandPaletteView?.SuperView is not null)
        {
            Transcript.SetNeedsDraw();
            Remove(_commandPaletteView);
        }

        if (restoreDraft && _commandPaletteDraft is not null)
        {
            Composer.Input.Text = _commandPaletteDraft;
            Composer.Input.InsertionPoint = _commandPaletteDraftCursor;
        }

        _commandPaletteDraft = null;
        Composer.Input.SetFocus();
        SetNeedsDraw();
    }

    /// <summary>
    /// The approval panel for an already-built prompt: the caller's choices (including a
    /// folder or always grant) and full summary are rendered as-is, never rebuilt from a
    /// truncated copy.
    /// </summary>
    public void ShowApproval(ApprovalPrompt prompt)
    {
        ArgumentNullException.ThrowIfNull(prompt);
        ShowApprovalPanel(prompt);
    }

    /// <summary>The approval panel for a safe wire summary (choices via <see cref="ApprovalPrompt.For"/>).</summary>
    public void ShowApproval(string safeSummary, bool offerDirectory = false) =>
        ShowApproval(ApprovalPrompt.For(safeSummary, offerDirectory));

    /// <summary>The workspace-trust panel for an already-built prompt; Enter defaults to cancel.</summary>
    public void ShowWorkspaceTrust(ApprovalPrompt prompt)
    {
        ArgumentNullException.ThrowIfNull(prompt);
        ShowApprovalPanel(prompt);
    }

    /// <summary>The workspace-trust panel; Enter defaults to cancel like the classic prompt.</summary>
    public void ShowWorkspaceTrust(string workspacePath) =>
        ShowWorkspaceTrust(ApprovalPrompt.ForWorkspaceTrust(workspacePath));

    private void ShowApprovalPanel(ApprovalPrompt prompt)
    {
        SetApprovalWaiting(true);
        _approval = prompt;
        _choices = null;
        _secretPanel = false;
        ShowPanel((width, height) => TuiCard.ComposeFitting(
            width,
            height,
            prompt.Title,
            prompt.CardBody(width, height),
            footer: null,
            prompt.EscapeHint));
    }

    /// <summary>A picker over the transcript, navigated by the shared <see cref="ChoiceList"/> grammar.</summary>
    public void ShowPicker(
        string title,
        IReadOnlyList<ChoiceItem> items,
        int selected = 0,
        string? footer = null,
        bool allowDelete = false,
        bool showCounter = true,
        bool hideFooter = false,
        Func<int, string>? navigateTabs = null)
    {
        SetApprovalWaiting(false);
        var safeTitle = ChatDisplayText.Sanitize(title, 120);
        if (safeTitle.Length > 0) safeTitle = char.ToUpperInvariant(safeTitle[0]) + safeTitle[1..];
        var list = new ChoiceList(safeTitle, items, selected, footer,
            showCounter: showCounter, hideFooter: hideFooter);
        _approval = null;
        _choices = list;
        _choicesAllowDelete = allowDelete;
        _choicesNavigateTabs = navigateTabs;
        _secretPanel = false;
        (int Width, int Height, int Selected, string Filter) lastLayout = default;
        IReadOnlyList<CardLine>? lastCard = null;
        ShowPanel((width, height) =>
        {
            var layout = (width, height, list.Selected, list.Filter);
            // Background frames can repaint the picker without changing its contents.
            if (lastCard is not null && lastLayout == layout) return lastCard;

            lastLayout = layout;
            // A short list is read at a glance, so its search field appears only once the
            // operator types. The deletable session list always shows it.
            var search = list.Filter.Length > 0
                ? $"{SearchHint} {list.Filter}"
                : allowDelete || list.TotalCount > ShortListMax ? SearchHint : null;
            lastCard = TuiCard.ComposeListFitting(width, height, safeTitle,
                CardItems(list), list.Selected, hideFooter ? null : PickerFooter(list),
                search, showCounter: showCounter);
            return lastCard;
        });
    }

    private Func<int, string>? _choicesNavigateTabs;

    private const string SearchHint = "Search";
    private const int ShortListMax = 5;

    private static IReadOnlyList<CardItem> CardItems(ChoiceList list) =>
        list.Items
            .Select(item => new CardItem(
                ChatDisplayText.Sanitize(item.Label, 160),
                string.IsNullOrEmpty(item.Detail)
                    ? null
                    : MarkCurrent(ChatDisplayText.Sanitize(item.Detail, 240)),
                item.Enabled,
                Group: item.Group,
                RightTone: item.DetailTone,
                Heading: item.Heading,
                GapBefore: item.GapBefore))
            .ToList();

    /// <summary>A card marks the value in use with a checkmark instead of the word.</summary>
    private static string MarkCurrent(string detail)
    {
        var parts = detail.Split(" · ");
        if (!parts.Contains("current")) return detail;
        var rest = string.Join(" · ", parts.Where(part => part != "current"));
        return rest.Length == 0 ? "✓" : rest + "  ✓";
    }

    /// <summary>A footer only for what the caller has to say; key hints are not repeated.</summary>
    private static string? PickerFooter(ChoiceList list) =>
        string.IsNullOrWhiteSpace(list.Footer) ? null : ChatDisplayText.Sanitize(list.Footer, 160);

    /// <summary>
    /// The masked secret panel: typed characters append to the buffer, Backspace trims it,
    /// Enter confirms the secret and Escape cancels. Only the bullet count ever reaches the
    /// screen; the buffer is cleared when the panel closes.
    /// </summary>
    public void ShowSecret(string providerDisplay)
    {
        SetApprovalWaiting(false);
        _approval = null;
        _choices = null;
        _secretPanel = true;
        _secret.Clear();
        _secretProvider = string.IsNullOrWhiteSpace(providerDisplay) ? "api key" : providerDisplay.Trim();
        ShowPanel((width, height) => TuiCard.ComposeFitting(
            width,
            height,
            KeyInputPanel.CardTitle(_secretProvider),
            KeyInputPanel.CardBody(_secret.Length),
            "ctrl+v paste",
            "esc cancel"));
    }

    /// <summary>
    /// <c>/clear</c> in TG mode: drop every transcript row and reset the header's usage
    /// cluster, in place, without touching the pinned regions or the composer.
    /// </summary>
    public void ResetTranscript()
    {
        SetTodos([]);
        Transcript.Clear();
        Header.UpdateUsage(0, null, null);
        // A switch/new chat starts a fresh surface: a command hint left from the previous
        // session (an old refusal or error) must not sit under the landing composer.
        Hints.ClearFeedback();
    }

    public void HidePanel()
    {
        Transcript.SetNeedsDraw();
        if (_questionPanel?.SuperView is not null)
        {
            Remove(_questionPanel);
            _questionPanel.Dispose();
            _questionPanel = null;
        }
        SetApprovalWaiting(false);
        var inputState = _modalInputState;
        _modalInputState = null;
        if (_panel?.SuperView is not null)
        {
            Remove(_panel);
        }

        _approval = null;
        _choices = null;
        _choicesAllowDelete = false;
        _choicesNavigateTabs = null;
        _secretPanel = false;
        _secret.Clear();
        if (App is not null)
        {
            if (inputState is not null)
            {
                Composer.Input.Text = inputState.Text;
                Composer.Input.InsertionPoint = Math.Clamp(
                    inputState.InsertionPoint,
                    0,
                    Composer.Input.Text?.Length ?? 0);
            }

            FocusComposer();
        }

        // Back on the landing composer, the panel that just closed owns no feedback row.
        if (Landing.Visible)
        {
            Hints.ClearFeedback();
        }

        SetNeedsDraw();
    }

    private void SetApprovalWaiting(bool waiting)
    {
        if (_approvalWaiting == waiting)
        {
            return;
        }

        _approvalWaiting = waiting;
        Hints.SetWaitingForApproval(waiting);
    }

    public static TgChatWindow Build() => new();

    /// <summary>
    /// Watches the app's resize feed while the window is running. Resize relayouts
    /// pinned regions without replacing the session controller or its native view.
    /// </summary>
    protected override void OnIsRunningChanged(bool args)
    {
        if (!args) Transcript.ClearTextSelection();
        base.OnIsRunningChanged(args);
        SetHostedApplication(args ? App : null);
    }

    internal void SetHostedApplication(IApplication? app)
    {
        if (ReferenceEquals(_resizeApp, app)) return;
        if (_resizeApp is not null)
        {
            _resizeApp.ScreenChanged -= OnScreenChanged;
            _resizeApp.Mouse.MouseEvent -= OnApplicationMouse;
        }
        _resizeApp = app;
        if (app is not null)
        {
            app.ScreenChanged += OnScreenChanged;
            app.Mouse.MouseEvent += OnApplicationMouse;
            Relayout();
        }
    }

    private void OnApplicationMouse(object? sender, Mouse mouse)
    {
        if (mouse.Flags.HasFlag(MouseFlags.LeftButtonPressed)
            && !mouse.Flags.HasFlag(MouseFlags.PositionReport)
            && !Transcript.ViewportToScreen().Contains(mouse.ScreenPosition))
        {
            Transcript.ClearTextSelection();
        }
    }

    internal void FocusSessionInput()
    {
        SetFocus();
        if (_questionPanel?.SuperView is not null) _questionPanel.SetFocus();
        else if (_panel?.SuperView is not null) _panel.SetFocus();
        else if (_document?.SuperView is not null) _document.SetFocus();
        else if (_commandPaletteView?.SuperView is not null) _commandPaletteView.SetFocus();
        else FocusComposer();
    }

    private void OnScreenChanged(object? sender, EventArgs<Rectangle> args)
    {
        var app = _resizeApp;
        if (app is null)
        {
            Relayout();
            return;
        }

        // The event carries the terminal's new rectangle. Use it rather than Driver.Cols/Rows:
        // the driver can still report the previous size while the event is raised, which laid
        // the session out one resize behind and left it stale until another resize happened.
        Relayout(args.Value.Width, args.Value.Height);

        // Terminal.Gui repaints only cells the views mark dirty. A wider terminal leaves the
        // old right-aligned header usage cluster (and other right-anchored text) in cells that
        // no current view owns, so the stale glyphs survived repeated resizes during a run.
        // Clear the physical screen once per resize, then settle the layout after the driver
        // publishes the new size.
        app.ClearScreenNextIteration = true;
        if (_resizeSettlePending)
        {
            return;
        }

        _resizeSettlePending = true;
        app.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
        {
            _resizeSettlePending = false;
            Relayout();
            app.ClearScreenNextIteration = true;
            return false;
        });
    }

    /// <summary>
    /// Lays out synchronously rather than only asking for a layout pass. Scheduling one leaves
    /// a window in which the driver paints before the relayout runs, and every view that centres
    /// itself from its viewport paints that frame with the old width: the landing wordmark lands
    /// off to the right and runs off the edge. Laying out here costs a pass on a resize and
    /// removes the stale frame entirely.
    /// </summary>
    private void Relayout()
    {
        var driver = _resizeApp?.Driver ?? App?.Driver;
        Relayout(driver?.Cols ?? Viewport.Width, driver?.Rows ?? Viewport.Height);
    }

    private void Relayout(int columns, int rows)
    {
        if (_relayoutInProgress)
        {
            return;
        }

        _relayoutInProgress = true;
        try
        {
            columns = Math.Max(1, columns);
            rows = Math.Max(1, rows);
            TgChatLayout.Apply(this, columns, rows);
            Layout();
            if (_panel?.SuperView is not null)
            {
                // The card is measured for the current viewport; keep the host exactly card-sized
                // after a resize so no opaque band grows around a floating panel.
                FitPanelToCard();
            }

            SetNeedsDraw();
        }
        finally
        {
            _relayoutInProgress = false;
        }
    }

    private void ShowPanel(Func<int, int, IReadOnlyList<CardLine>> card)
    {
        if (_todosDocumentOpen) HideDocument();
        Transcript.ClearTextSelection();
        Transcript.SetNeedsDraw();
        // A modal panel takes the keyboard; the suggestion list must not linger behind it.
        HideSlashDropdown();
        _modalInputState ??= new ModalInputState(
            Composer.Input.Text?.ToString() ?? string.Empty,
            Composer.Input.InsertionPoint);
        if (_panel is null)
        {
            _panel = new TgPanelHost();
            _panel.PanelKey += OnPanelKey;
        }

        _panelCard = card;
        _panel.SetCard(card);
        FitPanelToCard();
        if (_panel.SuperView is null)
        {
            Add(_panel);
        }

        SetNeedsDraw();
        _panel.SetFocus();
    }

    private const int PanelMaxRows = 20;

    /// <summary>Filtering adds the search row and changes the entry count, so the host follows.</summary>
    private void RefitFilteredPanel()
    {
        FitPanelToCard();
        Transcript.SetNeedsDraw();
        SetNeedsDraw();
    }

    /// <summary>
    /// Sizes the floating host to the composed card instead of the full modal envelope the
    /// panel used to reserve. Terminal.Gui paints the host's background, so a host wider or
    /// taller than the card left an opaque black band around it — most visible over the
    /// welcome sky. The callers now compose at the viewport width they are given, so the
    /// measured line width is the exact host width.
    /// </summary>
    private void FitPanelToCard()
    {
        if (_panel is null || _panelCard is null)
        {
            return;
        }

        var availableWidth = Math.Max(1, Viewport.Width - 4);
        var maxRows = Math.Max(1, Math.Min(PanelMaxRows, Viewport.Height - 2));
        var candidateWidth = Math.Max(1, TuiCard.ComputeWidth(availableWidth));
        var lines = _panelCard(candidateWidth, maxRows);
        if (lines.Count == 0)
        {
            return;
        }

        // Over the landing sky a margin would read as a black band; over text it is what keeps
        // the card from running into the transcript.
        _panel.Halo = !Landing.Visible;
        var width = Math.Max(1, lines[0].Width);
        var height = Math.Max(1, lines.Count);
        if (_panel.Halo)
        {
            width = Math.Min(Viewport.Width, width + TgCard.HaloX * 2);
            height = Math.Min(Viewport.Height, height + TgCard.HaloY * 2);
        }

        _panel.Width = Dim.Func(_ => width);
        _panel.Height = Dim.Func(_ => height);
        _panel.X = Pos.Center();
        _panel.Y = Pos.Center();
    }

    private void RefreshSlashDropdown()
    {
        var text = Composer.Input.Text?.ToString() ?? string.Empty;
        // Mirrors the classic isSlash gate: a space means the command is being parameterised,
        // which also closes the list right after an accepted command gains its trailing space.
        if (text.StartsWith('/') && !text.Contains(' '))
        {
            ShowSlashDropdown();
        }
        else
        {
            HideSlashDropdown();
        }
    }

    private void OnPanelKey(TgPanelKey key)
    {
        if (_approval is { } approval)
        {
            switch (key.Kind)
            {
                case TgPanelKeyKind.Up:
                    approval.Move(-1);
                    break;
                case TgPanelKeyKind.Down:
                    approval.Move(1);
                    break;
                case TgPanelKeyKind.Enter:
                    ResolveConfirmed(approval.Current.Decision);
                    return;
                case TgPanelKeyKind.Escape:
                    ResolveCancelled();
                    return;
                case TgPanelKeyKind.Digit:
                    if (approval.TrySelectDigit(key.Digit))
                    {
                        ResolveConfirmed(approval.Current.Decision);
                    }

                    return;
            }

            _panel?.SetNeedsDraw();
            return;
        }

        if (_choices is { } choices)
        {
            switch (key.Kind)
            {
                case TgPanelKeyKind.Up:
                    choices.Move(-1);
                    break;
                case TgPanelKeyKind.Down:
                    choices.Move(1);
                    break;
                case TgPanelKeyKind.Left when _choicesNavigateTabs is { } previous:
                    ResolveConfirmed(previous(-1));
                    return;
                case TgPanelKeyKind.Right when _choicesNavigateTabs is { } next:
                    ResolveConfirmed(next(1));
                    return;
                case TgPanelKeyKind.Enter:
                    if (choices.Current.Enabled)
                    {
                        ResolveConfirmed(choices.Current.Value);
                    }

                    return;
                case TgPanelKeyKind.Escape:
                    ResolveCancelled();
                    return;
                case TgPanelKeyKind.Digit:
                    if (choices.TrySelectDigit(key.Digit))
                    {
                        ResolveConfirmed(choices.Current.Value);
                    }

                    return;
                case TgPanelKeyKind.Backspace:
                    choices.TryTrimFilter();
                    RefitFilteredPanel();
                    return;
                case TgPanelKeyKind.Delete when _choicesAllowDelete:
                    // The owner confirms and runs the destructive action; the panel closes
                    // like a confirm so the owner can show its own confirm card next.
                    PanelDeleteRequested?.Invoke(choices.Current.Value);
                    return;
                case TgPanelKeyKind.Character:
                    // The card's search field: typing narrows the list, Backspace widens it.
                    // Without this the field would be a label over a list nothing filters.
                    choices.TryAppendFilter(key.Character);
                    RefitFilteredPanel();
                    return;
            }

            _panel?.SetNeedsDraw();
            return;
        }

        if (_secretPanel)
        {
            switch (key.Kind)
            {
                case TgPanelKeyKind.Escape:
                    ResolveCancelled();
                    return;
                case TgPanelKeyKind.Enter:
                    ResolveConfirmed(_secret.ToString());
                    return;
                case TgPanelKeyKind.Backspace:
                    if (_secret.Length > 0)
                    {
                        _secret.Length--;
                    }

                    _panel?.SetNeedsDraw();
                    return;
                case TgPanelKeyKind.Paste:
                    AppendSecret(CliClipboard.TryReadText());
                    return;
                case TgPanelKeyKind.Character:
                    AppendSecret(key.Character.ToString());
                    return;
                case TgPanelKeyKind.Digit:
                    // The panel host keeps digits as the numbered-pick shortcut; inside a
                    // secret they are ordinary key characters.
                    AppendSecret(key.Digit.ToString());
                    return;
            }
        }
    }

    /// <summary>
    /// Appends sanitized input to the masked buffer, bounded like the classic reader.
    /// Clipboard text keeps its first line only, so a copied key never carries a newline.
    /// </summary>
    private void AppendSecret(string? text)
    {
        var sanitized = ChatCommandCatalog.SanitizePastedText(
            text,
            MaxSecretChars - _secret.Length);
        if (sanitized.Length > 0)
        {
            _secret.Append(sanitized);
        }

        _panel?.SetNeedsDraw();
    }

    private void ResolveConfirmed(string value)
    {
        HidePanel();
        PanelConfirmed?.Invoke(value);
    }

    private void ResolveCancelled()
    {
        HidePanel();
        PanelCancelled?.Invoke();
    }
}
