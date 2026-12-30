using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using RuApp.Models;
using RuApp.Services;

namespace RuApp.Views;

/// <summary>
/// Inline @session references in the composer (ADR 0071). Typing '@' opens a picker of other
/// root chats; choosing one puts that chat's title into the sentence at the caret, painted as
/// an underlined link in place. There is no separate reference row, capsule, button or session
/// id in the composer: the text box holds exactly the visible words. Structured spans map each
/// title run to its chat id, which is substituted only in the prompt sent to the Host.
/// </summary>
public sealed partial class ChatView
{
    // The same compact card geometry as the slash menu: one line per chat, no header or badges.
    private const double SessionReferenceRowHeight = 32;
    private const double SessionReferenceFooterHeight = 30;
    private const double SessionReferenceListChrome = 12; // border plus the list's top and bottom padding
    private const double SessionReferenceGapAboveComposer = 8;
    private const double SessionReferenceMinWidth = 360;
    private const int SessionReferenceVisibleRows = 7;

    private IReadOnlyList<SessionInfo> _sessionReferenceSessions = [];
    private IReadOnlyDictionary<string, string> _sessionReferenceTitles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    private Task? _sessionReferenceLoadTask;
    private bool _sessionReferenceLoaded;
    private bool _sessionReferenceLoading;
    private bool _sessionReferenceLoadFailed;
    private SessionReferenceTrigger? _sessionReferenceTrigger;
    private int? _suppressedReferenceAt;
    private string _observedReferenceText = string.Empty;
    private bool _applyingReferenceEdit;
    private bool _replacingComposerText;
    private ScrollViewer? _composerReferenceScrollViewer;
    private bool _composerReferenceLayerQueued;

    /// <summary>Id-to-title map used to render canonical mentions in reloaded history.</summary>
    private IReadOnlyDictionary<string, string> ReferenceTitles => _sessionReferenceTitles;

    /// <summary>A referenced chat's inline title link was clicked; the shell opens that session.</summary>
    public event Action<string>? SessionReferenceOpenRequested;

    private void OnComposerReferencesChanged() => ScheduleComposerMentionLayerUpdate();

    /// <summary>
    /// One TextChanged entry point for the typed text. Ordinary edits first carry the inline
    /// title spans along; a pasted raw mention is then adopted as a title link; finally an
    /// unfinished @query may open the picker.
    /// </summary>
    private void OnSessionReferenceDraftChanged(object sender, TextChangedEventArgs e)
    {
        if (_applyingReferenceEdit) return;
        if (_replacingComposerText)
        {
            _observedReferenceText = ChatInputTextBox?.Text ?? string.Empty;
            ScheduleComposerMentionLayerUpdate();
            return;
        }
        try
        {
            var newText = ChatInputTextBox?.Text ?? string.Empty;
            var oldText = _observedReferenceText;
            _observedReferenceText = newText;
            if (!string.Equals(oldText, newText, StringComparison.Ordinal)
                && Composer.AdjustReferences(oldText, newText))
            {
                // The draft store was saved by OnChatInputTyping before the spans were carried
                // along; save once more with the spans matching the new text.
                Composer.EditDraft(_activeSessionId, newText);
            }

            AdoptCanonicalMentions();
            newText = ChatInputTextBox?.Text ?? string.Empty;
            _observedReferenceText = newText;
            EnsureSessionReferenceLookup();
            ScheduleComposerMentionLayerUpdate();
            var caret = ChatInputTextBox?.SelectionStart ?? 0;
            if (SessionReferenceText.FindTrigger(newText, caret) is not { } trigger)
            {
                _suppressedReferenceAt = null;
                CloseSessionReferenceMenu();
                return;
            }

            if (_suppressedReferenceAt == trigger.Start)
            {
                CloseSessionReferenceMenu();
                return;
            }

            ShowSessionReferenceMenu(trigger);
        }
        catch (Exception error)
        {
            CloseSessionReferenceMenu();
            GuiDiagnosticWriter.AppendTraceLine($"[Composer] Session picker failed: {error.GetType().Name}");
        }
    }

    /// <summary>
    /// Text the view model replaced itself (a restored draft, a clear, a declined send) is not
    /// an ordinary edit: spans come from that snapshot, not from shifting the old ones.
    /// </summary>
    private void OnComposerTextReplaced(string text)
    {
        if (ChatInputTextBox is null) return;
        _replacingComposerText = true;
        try
        {
            if (!string.Equals(ChatInputTextBox.Text, text, StringComparison.Ordinal)) ChatInputTextBox.Text = text;
            _observedReferenceText = ChatInputTextBox.Text ?? text;
        }
        finally
        {
            _replacingComposerText = false;
        }
        ScheduleComposerMentionLayerUpdate();
    }

    /// <summary>
    /// A canonical @session mention arriving as text (Copy reference pasted or typed by hand)
    /// becomes an inline title link. Known chats use their name at once; an unknown id shows a
    /// neutral placeholder until the session listing answers, never the raw id.
    /// </summary>
    private void AdoptCanonicalMentions()
    {
        var text = ChatInputTextBox?.Text ?? string.Empty;
        if (SessionReferenceText.Occurrences(text).Count == 0) return;
        var caret = Math.Clamp(ChatInputTextBox?.SelectionStart ?? 0, 0, text.Length);
        var spans = Composer.References.ToList();
        var processedThrough = 0;
        var changed = false;
        while (true)
        {
            var occurrence = SessionReferenceText.Occurrences(text)
                .FirstOrDefault(item => item.Index >= processedThrough
                    && !spans.Any(span => item.Index < span.End && item.Index + item.Length > span.Start));
            if (occurrence.SessionId is null) break;
            var (title, resolved) = DisplayedReferenceTitle(occurrence.SessionId);
            var oldText = text;
            text = oldText[..occurrence.Index] + title + oldText[(occurrence.Index + occurrence.Length)..];
            if (caret >= occurrence.Index + occurrence.Length) caret += title.Length - occurrence.Length;
            else if (caret > occurrence.Index) caret = occurrence.Index + title.Length;
            spans = SessionReferenceSpans.Adjust(spans, oldText, text).ToList();
            spans.Add(new SessionReferenceSpan(occurrence.SessionId, title, occurrence.Index, title.Length, resolved));
            processedThrough = occurrence.Index + title.Length;
            changed = true;
        }
        if (changed) SetComposerTextWithReferences(text, caret, spans);
    }

    /// <summary>The title an inline reference can show now, and whether the listing has answered for it.</summary>
    private (string Title, bool Resolved) DisplayedReferenceTitle(string sessionId)
    {
        var known = _sessionReferenceSessions.FirstOrDefault(session => string.Equals(session.Id, sessionId, StringComparison.OrdinalIgnoreCase));
        if (known is not null) return (SessionReferenceSpans.NormalizeTitle(SessionReferenceComposer.TitleOf(known)), true);
        if (_sessionReferenceLoaded || _sessionReferenceLoadFailed) return ("Chat unavailable", true);
        return (SessionReferenceSpans.FallbackTitle, false);
    }

    /// <summary>
    /// Fills placeholders once the session listing answers. The title text in the draft is
    /// replaced in place, later spans and the caret move by the length difference, and the
    /// resolved text is saved with its references. Unavailable chats read "Chat unavailable".
    /// </summary>
    private void ResolveInlineReferenceTitles()
    {
        if (Composer.References.Count == 0) return;
        if (!_sessionReferenceLoaded && !_sessionReferenceLoadFailed) return;
        if (!Composer.References.Any(span => !span.IsResolved)) return;
        var text = ChatInputTextBox?.Text ?? string.Empty;
        var caret = Math.Clamp(ChatInputTextBox?.SelectionStart ?? 0, 0, text.Length);
        var spans = Composer.References.ToList();
        var changed = false;
        for (var index = 0; index < spans.Count; index++)
        {
            var span = spans[index];
            if (span.IsResolved || span.Start < 0 || span.Length <= 0 || span.End > text.Length) continue;
            if (string.CompareOrdinal(text, span.Start, span.Title, 0, span.Length) != 0) continue;
            var (target, resolved) = DisplayedReferenceTitle(span.SessionId);
            if (!resolved) continue;
            var delta = target.Length - span.Length;
            text = text[..span.Start] + target + text[span.End..];
            spans[index] = span with { Title = target, Length = target.Length, IsResolved = true };
            for (var later = index + 1; later < spans.Count; later++)
                spans[later] = spans[later] with { Start = spans[later].Start + delta };
            if (caret > span.End) caret += delta;
            else if (caret > span.Start) caret = span.Start + target.Length;
            changed = true;
        }
        if (changed) SetComposerTextWithReferences(text, Math.Clamp(caret, 0, text.Length), spans);
    }

    /// <summary>Replaces text, references and caret together without treating it as a user edit.</summary>
    private void SetComposerTextWithReferences(string text, int caret, IReadOnlyList<SessionReferenceSpan> spans)
    {
        _applyingReferenceEdit = true;
        try
        {
            Composer.ReplaceReferences(spans);
            if (!string.Equals(ChatInputTextBox.Text, text, StringComparison.Ordinal)) ChatInputTextBox.Text = text;
            ChatInputTextBox.SelectionStart = Math.Clamp(caret, 0, text.Length);
            _observedReferenceText = ChatInputTextBox.Text ?? text;
            Composer.EditDraft(_activeSessionId, _observedReferenceText);
        }
        finally
        {
            _applyingReferenceEdit = false;
        }
        ScheduleComposerMentionLayerUpdate();
    }

    /// <summary>Applies an inline title placement (picker choice or sidebar action) atomically.</summary>
    private void ApplyInlineReferenceEdit(string oldText, InlineReferenceEdit edit)
    {
        _applyingReferenceEdit = true;
        try
        {
            Composer.ApplyInlineEdit(oldText, edit);
            ChatInputTextBox.Text = edit.Text;
            ChatInputTextBox.SelectionStart = Math.Clamp(edit.CaretIndex, 0, edit.Text.Length);
            _observedReferenceText = ChatInputTextBox.Text ?? edit.Text;
            Composer.EditDraft(_activeSessionId, _observedReferenceText);
        }
        finally
        {
            _applyingReferenceEdit = false;
        }
        ScheduleComposerMentionLayerUpdate();
    }

    /// <summary>
    /// Backspace just after a title link or Delete just before it detaches that whole inline
    /// reference, including its adjacent space, instead of erasing the session name letter by
    /// letter. Anywhere else the key remains an ordinary text edit.
    /// </summary>
    private bool TryHandleInlineReferenceRemoval(KeyRoutedEventArgs e)
    {
        if (e.Key is not (Windows.System.VirtualKey.Back or Windows.System.VirtualKey.Delete)) return false;
        if (ChatInputTextBox is null || !string.IsNullOrEmpty(ChatInputTextBox.SelectedText)) return false;
        var draft = ChatInputTextBox.Text ?? string.Empty;
        var caret = Math.Clamp(ChatInputTextBox.SelectionStart, 0, draft.Length);
        var removal = SessionReferenceSpans.RemoveAtCaret(draft, caret, e.Key == Windows.System.VirtualKey.Back, Composer.References.ToList());
        if (removal is not { } edit) return false;
        _applyingReferenceEdit = true;
        try
        {
            Composer.ApplyInlineRemoval(draft, edit);
            ChatInputTextBox.Text = edit.Text;
            ChatInputTextBox.SelectionStart = Math.Clamp(edit.CaretIndex, 0, edit.Text.Length);
            _observedReferenceText = ChatInputTextBox.Text ?? edit.Text;
            Composer.EditDraft(_activeSessionId, _observedReferenceText);
        }
        finally
        {
            _applyingReferenceEdit = false;
        }
        CloseSessionReferenceMenu();
        ScheduleComposerMentionLayerUpdate();
        return true;
    }

    private void OnComposerReferenceInputLoaded(object sender, RoutedEventArgs e)
    {
        if (ChatInputTextBox is null) return;
        _observedReferenceText = ChatInputTextBox.Text ?? string.Empty;
        AttachComposerReferenceScroll();
        ScheduleComposerMentionLayerUpdate();
    }

    private void AttachComposerReferenceScroll()
    {
        var viewer = ChatInputTextBox is null ? null : FindDescendantScrollViewer(ChatInputTextBox);
        if (ReferenceEquals(viewer, _composerReferenceScrollViewer)) return;
        if (_composerReferenceScrollViewer is not null) _composerReferenceScrollViewer.ViewChanged -= OnComposerReferenceScrollChanged;
        _composerReferenceScrollViewer = viewer;
        if (viewer is not null) viewer.ViewChanged += OnComposerReferenceScrollChanged;
    }

    private void OnComposerReferenceScrollChanged(object? sender, ScrollViewerViewChangedEventArgs e) => ScheduleComposerMentionLayerUpdate();

    private void OnComposerReferenceInputSizeChanged(object sender, SizeChangedEventArgs e) => ScheduleComposerMentionLayerUpdate();

    /// <summary>Conversation text size changes the font metrics the inline segments were measured with.</summary>
    private void OnComposerReferenceAppearanceChanged(object? sender, EventArgs e) => ScheduleComposerMentionLayerUpdate();

    private void ScheduleComposerMentionLayerUpdate()
    {
        if (_scrollingDisposed || _composerReferenceLayerQueued) return;
        _composerReferenceLayerQueued = true;
        DispatcherQueue.TryEnqueue(() =>
        {
            _composerReferenceLayerQueued = false;
            UpdateComposerReferenceLayer();
        });
    }

    /// <summary>
    /// Paints only the link affordance over the already-visible titles in the text box: a soft
    /// tint and a two-pixel accent rule per wrapped title line, plus a transparent pointer target
    /// per line. The TextBox keeps caret, selection, IME and scrolling; this layer is cleared and
    /// re-measured from the real character rectangles after an edit, resize, appearance change or
    /// scroll.
    /// </summary>
    private void UpdateComposerReferenceLayer()
    {
        if (_scrollingDisposed || ComposerReferenceLayer is null || ChatInputTextBox is null) return;
        var layer = ComposerReferenceLayer;
        layer.Children.Clear();
        var text = ChatInputTextBox.Text ?? string.Empty;
        bool loading = _sessionReferenceLoading || (!_sessionReferenceLoaded && !_sessionReferenceLoadFailed && Composer.References.Any(span => !span.IsResolved));
        var views = SessionReferenceComposer.InlineViews(Composer.References, _activeSessionId, _sessionReferenceSessions, loading);
        if (views.Count == 0) return;
        var width = ChatInputTextBox.ActualWidth;
        var height = ChatInputTextBox.ActualHeight;
        if (width <= 0 || height <= 0) return;
        layer.Clip = new RectangleGeometry { Rect = new Windows.Foundation.Rect(0, 0, width, height) };
        var accent = BrushOf("RuAccentBrush");
        var hover = BrushOf("RuAccentHoverBrush");
        var danger = BrushOf("RuDangerBrush");
        var fill = BrushOf("RuMentionFillBrush");
        var hoverFill = BrushOf("RuMentionHoverFillBrush");
        var warningFill = BrushOf("RuMentionWarningFillBrush");
        var hitStyle = (Style)Resources["ComposerInlineReferenceHitStyle"];

        var painted = new List<(SessionReferenceInlineView View, double Left, double Right, double Top, double Bottom)>();
        foreach (var view in views)
        {
            if (view.Start < 0 || view.Length <= 0 || view.Start + view.Length > text.Length) continue;
            foreach (var segment in MeasureReferenceSegments(view.Start, view.Length))
            {
                var left = Math.Max(0, segment.Left - 2);
                var right = Math.Min(width, segment.Right + 2);
                var top = Math.Max(0, segment.Top - 1);
                var bottom = Math.Min(height, segment.Bottom + 1);
                if (right > left && bottom > top) painted.Add((view, left, right, top, bottom));
            }
        }

        // Highlights first, then rules, then pointer targets: one wrapped line's highlight
        // can never cover a neighbouring line's underline.
        var highlights = new Border[painted.Count];
        var underlines = new Border[painted.Count];
        for (var index = 0; index < painted.Count; index++)
        {
            var (view, left, right, top, bottom) = painted[index];
            var highlight = new Border
            {
                Width = right - left,
                Height = bottom - top,
                CornerRadius = UiCornerRadius.MicroPill,
                Background = view.HasWarning ? warningFill : fill,
                IsHitTestVisible = false,
            };
            Canvas.SetLeft(highlight, left);
            Canvas.SetTop(highlight, top);
            highlights[index] = highlight;
            layer.Children.Add(highlight);

            var underline = new Border
            {
                Width = right - left,
                Height = 2,
                Background = view.HasWarning ? danger : accent,
                IsHitTestVisible = false,
            };
            Canvas.SetLeft(underline, left);
            Canvas.SetTop(underline, Math.Min(height - 2, Math.Max(top, bottom - 3)));
            underlines[index] = underline;
        }
        foreach (var underline in underlines) layer.Children.Add(underline);

        for (var index = 0; index < painted.Count; index++)
        {
            var (view, left, right, top, bottom) = painted[index];
            var highlight = highlights[index];
            var underline = underlines[index];
            var hit = new HyperlinkButton
            {
                Style = hitStyle,
                Width = right - left,
                Height = bottom - top,
                Tag = view,
                IsTabStop = false,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
            };
            ToolTipService.SetToolTip(hit, view.Tooltip);
            AutomationProperties.SetName(hit, view.CanOpen ? view.OpenAutomationName : $"Reference warning: {view.Tooltip}");
            hit.Click += OnInlineSessionReferenceClick;
            hit.PointerEntered += (_, _) =>
            {
                if (view.HasWarning) return;
                highlight.Background = hoverFill;
                underline.Background = hover;
            };
            hit.PointerExited += (_, _) =>
            {
                highlight.Background = view.HasWarning ? warningFill : fill;
                underline.Background = view.HasWarning ? danger : accent;
            };
            Canvas.SetLeft(hit, left);
            Canvas.SetTop(hit, top);
            layer.Children.Add(hit);
        }
    }

    /// <summary>Character rectangles of one title run, grouped per wrapped line and aligned to the TextBox.</summary>
    private List<ReferenceLineSegment> MeasureReferenceSegments(int start, int length)
    {
        var text = ChatInputTextBox.Text ?? string.Empty;
        var characters = new List<ReferenceCharRect>(length);
        for (var index = start; index < start + length; index++)
        {
            if (index < 0 || index >= text.Length) break;
            Windows.Foundation.Rect leading;
            Windows.Foundation.Rect trailing;
            try
            {
                leading = ChatInputTextBox.GetRectFromCharacterIndex(index, trailingEdge: false);
                trailing = ChatInputTextBox.GetRectFromCharacterIndex(index, trailingEdge: true);
            }
            catch (Exception error) when (error is ArgumentException or InvalidOperationException)
            {
                continue;
            }
            var left = Math.Min(leading.X, trailing.X);
            var right = Math.Max(trailing.X > leading.X ? trailing.X : 0, leading.X + leading.Width);
            var top = Math.Min(leading.Y, trailing.Y);
            var bottom = Math.Max(leading.Y + leading.Height, trailing.Y + trailing.Height);
            characters.Add(new ReferenceCharRect(left, right, top, bottom));
        }

        // TextBox character rects start at the text content origin, not the control's edge.
        var originX = ChatInputTextBox.BorderThickness.Left + ChatInputTextBox.Padding.Left;
        var originY = ChatInputTextBox.BorderThickness.Top + ChatInputTextBox.Padding.Top;
        return SessionReferenceLayout.Group(characters)
            .Select(segment => SessionReferenceLayout.Shift(segment, originX, originY))
            .ToList();
    }

    private static Brush BrushOf(string key) => (Brush)Application.Current.Resources[key];

    /// <summary>Activates an inline title link by opening its source session.</summary>
    private void OnInlineSessionReferenceClick(object sender, RoutedEventArgs e)
    {
        if (sender is HyperlinkButton { Tag: SessionReferenceInlineView view } && view.CanOpen)
            SessionReferenceOpenRequested?.Invoke(view.SessionId);
    }

    /// <summary>
    /// Moves the caret into or out of an unfinished @query: moving into one offers chats,
    /// moving away drops the card so it never floats over another edit. Escape's suppression
    /// lasts only while the caret or the text stays on that same @.
    /// </summary>
    private void OnChatInputCaretMoved(object sender, RoutedEventArgs e)
    {
        if (_applyingReferenceEdit || _replacingComposerText) return;
        var draft = ChatInputTextBox.Text ?? string.Empty;
        if (SessionReferenceText.FindTrigger(draft, ChatInputTextBox.SelectionStart) is not { } trigger)
        {
            _suppressedReferenceAt = null;
            if (SessionReferencePopup?.IsOpen == true) CloseSessionReferenceMenu();
            return;
        }
        if (_suppressedReferenceAt == trigger.Start)
        {
            if (SessionReferencePopup?.IsOpen == true) CloseSessionReferenceMenu();
            return;
        }
        if (SessionReferencePopup?.IsOpen == true && _sessionReferenceTrigger == trigger) return;
        ShowSessionReferenceMenu(trigger);
    }

    /// <summary>
    /// A real focus move out of the composer dismisses the card; a press that stays in the
    /// composer or its popup does not. Checked after focus settles so a transient focus change
    /// while the pointer picks a row cannot close the list before the click is delivered.
    /// </summary>
    private void OnSessionReferenceComposerLostFocus(object sender, RoutedEventArgs e)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (XamlRoot is null) return;
            var focused = FocusManager.GetFocusedElement(XamlRoot) as DependencyObject;
            if (IsWithin(focused, InputBorder) || IsWithin(focused, SessionReferenceCard)) return;
            CloseSessionReferenceMenu();
        });
    }

    private void ShowSessionReferenceMenu(SessionReferenceTrigger trigger)
    {
        if (SessionReferencePopup is null) return;
        bool opening = !SessionReferencePopup.IsOpen;
        _sessionReferenceTrigger = trigger;
        if (opening)
        {
            // The two menus never stack; a valid '@query' cannot be a slash token.
            CloseSlashMenu();
            SessionReferencePopup.IsOpen = true;
            UiMotion.Enter(SessionReferenceList);
            StartSessionReferenceRefresh();
        }
        RenderSessionReferenceMenu();
    }

    private void RenderSessionReferenceMenu()
    {
        if (SessionReferencePopup?.IsOpen != true || _sessionReferenceTrigger is not { } trigger) return;
        var existing = Composer.References.Select(reference => reference.SessionId).Distinct(StringComparer.Ordinal).ToList();
        var matches = SessionReferenceComposer.Suggest(
            _sessionReferenceSessions, _activeSessionId, _agentWorkspace, trigger.Query, existing, DateTimeOffset.UtcNow);
        bool atLimit = existing.Count >= SessionReferenceText.MaximumReferences;
        SessionReferenceHintText.Text = atLimit
            ? $"{SessionReferenceText.MaximumReferences}-chat limit reached  ·  remove a link to add another"
            : "↑↓ select  ·  Enter or Tab add  ·  Esc close";
        SessionReferenceHintText.Foreground = BrushOf(atLimit ? "RuWarningBrush" : "RuMutedBrush");
        SessionReferenceList.ItemsSource = matches;
        SessionReferenceList.Visibility = matches.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        SessionReferenceEmptyText.Visibility = matches.Count > 0 ? Visibility.Collapsed : Visibility.Visible;

        // The composer is centred on an empty chat and can sit near the top of a short window:
        // never grow the card past the space above it. Extra matches stay reachable by scrolling.
        var visibleRows = Math.Min(matches.Count, SessionReferencePickerRows());
        if (matches.Count > 0)
        {
            SessionReferenceList.MaxHeight = visibleRows * SessionReferenceRowHeight + SessionReferenceListChrome;
            SessionReferenceList.SelectedIndex = 0;
        }
        else
        {
            SessionReferenceEmptyText.Text = _sessionReferenceLoading ? "Loading chats…"
                : _sessionReferenceLoadFailed && !_sessionReferenceLoaded ? "Couldn't load your chats. Try again, or type @session:<id>."
                : !string.IsNullOrWhiteSpace(trigger.Query) ? $"No other chats match \"{SessionReferenceComposer.DisplayQuery(trigger.Query)}\"."
                : "No other chats to reference yet. Finish a chat first, then @-mention it here.";
        }

        // Share the composer card's edges so the two read as one control, the same as the slash menu.
        SessionReferenceCard.Width = Math.Max(InputBorder.ActualWidth, SessionReferenceMinWidth);
        var bodyHeight = matches.Count > 0
            ? visibleRows * SessionReferenceRowHeight + SessionReferenceListChrome
            : 46;
        PlaceSessionReferenceCard(bodyHeight + SessionReferenceFooterHeight + 2);
    }

    /// <summary>How many 32px rows fit above the composer without pushing the card off-screen.</summary>
    private int SessionReferencePickerRows()
    {
        if (!VisualTransforms.TryTransformPoint(ChatInputTextBox, this, new Windows.Foundation.Point(0, 0), out var input)
            || !VisualTransforms.TryTransformPoint(ChatInputTextBox, InputBorder, new Windows.Foundation.Point(0, 0), out var inset))
            return 4;
        var composerTop = input.Y - inset.Y;
        var availableCardHeight = composerTop - SessionReferenceGapAboveComposer - 10;
        var fixedHeight = SessionReferenceFooterHeight + SessionReferenceListChrome + 2;
        var rows = (int)Math.Floor((availableCardHeight - fixedHeight) / SessionReferenceRowHeight);
        return Math.Clamp(rows, 1, SessionReferenceVisibleRows);
    }

    private void PlaceSessionReferenceCard(double cardHeight)
    {
        // Also runs from the card's SizeChanged, where a throw fails the process fast.
        if (SessionReferencePopup is null
            || !VisualTransforms.TryTransformPoint(ChatInputTextBox, InputBorder, new Windows.Foundation.Point(0, 0), out var inset)) return;
        SessionReferencePopup.HorizontalOffset = -inset.X;
        SessionReferencePopup.VerticalOffset = -(inset.Y + cardHeight + SessionReferenceGapAboveComposer);
    }

    /// <summary>The measured card wins over the estimate (text scaling, a theme's padding).</summary>
    private void OnSessionReferenceCardSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.NewSize.Height > 0) PlaceSessionReferenceCard(e.NewSize.Height);
    }

    private void CloseSessionReferenceMenu()
    {
        _sessionReferenceTrigger = null;
        if (SessionReferencePopup is not null) SessionReferencePopup.IsOpen = false;
    }

    /// <summary>Arrow keys move the highlight, Tab or Enter places the chat title inline, Escape puts the picker away.</summary>
    private bool TryHandleSessionReferenceMenuKey(KeyRoutedEventArgs e)
    {
        if (SessionReferencePopup?.IsOpen != true) return false;
        var count = SessionReferenceList.Items.Count;
        if (count == 0)
        {
            if (e.Key != Windows.System.VirtualKey.Escape) return false;
            DismissSessionReferenceMenu();
            return true;
        }

        switch (e.Key)
        {
            case Windows.System.VirtualKey.Down:
                SelectSessionReferenceRow((SessionReferenceList.SelectedIndex + 1) % count);
                return true;
            case Windows.System.VirtualKey.Up:
                SelectSessionReferenceRow((SessionReferenceList.SelectedIndex + count - 1) % count);
                return true;
            case Windows.System.VirtualKey.Escape:
                DismissSessionReferenceMenu();
                return true;
            case Windows.System.VirtualKey.Tab:
            case Windows.System.VirtualKey.Enter:
                if (SessionReferenceList.SelectedItem is not SessionReferenceCandidate chosen) return false;
                if (!chosen.CanAdd && !chosen.AlreadyReferenced) return true;
                AcceptSessionReference(chosen);
                return true;
            default:
                return false;
        }
    }

    private void SelectSessionReferenceRow(int index)
    {
        SessionReferenceList.SelectedIndex = index;
        if (SessionReferenceList.SelectedItem is { } item) SessionReferenceList.ScrollIntoView(item);
    }

    /// <summary>Escape hides the card without touching '@query'; the same '@' stays quiet until the text changes away.</summary>
    private void DismissSessionReferenceMenu()
    {
        _suppressedReferenceAt = _sessionReferenceTrigger?.Start;
        CloseSessionReferenceMenu();
        ChatInputTextBox.Focus(FocusState.Programmatic);
    }

    private void OnSessionReferenceClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is SessionReferenceCandidate chosen && (chosen.CanAdd || chosen.AlreadyReferenced))
            AcceptSessionReference(chosen);
    }

    /// <summary>Replaces the typed @query with the session title itself, inline and painted as a link.</summary>
    private void AcceptSessionReference(SessionReferenceCandidate chosen)
    {
        var draft = ChatInputTextBox.Text ?? string.Empty;
        var caret = Math.Clamp(ChatInputTextBox.SelectionStart, 0, draft.Length);
        if (SessionReferenceText.FindTrigger(draft, caret) is not { } trigger) return;
        var edit = SessionReferenceSpans.CompleteInline(draft, trigger, chosen.SessionId, chosen.Title);
        _suppressedReferenceAt = null;
        CloseSessionReferenceMenu();
        ApplyInlineReferenceEdit(draft, edit);
        ChatInputTextBox.Focus(FocusState.Programmatic);
    }

    /// <summary>
    /// Places a chat title inline at the caret from the sidebar's Reference in new chat action.
    /// Only the title enters the sentence as a link; no id is shown and nothing is sent yet.
    /// </summary>
    public void AddSessionReference(string sessionId, string? title = null)
    {
        if (ChatInputTextBox is null || !SessionReferenceText.IsCanonicalId(sessionId?.Trim())) return;
        var id = sessionId!.Trim();
        var known = _sessionReferenceSessions.FirstOrDefault(session => string.Equals(session.Id, id, StringComparison.OrdinalIgnoreCase));
        string displayTitle;
        bool resolved;
        if (!string.IsNullOrWhiteSpace(title))
        {
            displayTitle = SessionReferenceSpans.NormalizeTitle(title);
            resolved = true;
        }
        else
        {
            (displayTitle, resolved) = DisplayedReferenceTitle(id);
        }
        var draft = ChatInputTextBox.Text ?? string.Empty;
        var caret = Math.Clamp(ChatInputTextBox.SelectionStart, 0, draft.Length);
        var edit = SessionReferenceSpans.InsertInline(draft, caret, id, displayTitle);
        if (!resolved) edit = edit with { Span = edit.Span with { IsResolved = false } };
        _suppressedReferenceAt = null;
        CloseSessionReferenceMenu();
        ApplyInlineReferenceEdit(draft, edit);
        EnsureSessionReferenceLookup();
        ChatInputTextBox.Focus(FocusState.Programmatic);
    }

    private void EnsureSessionReferenceLookup()
    {
        if (_sessionReferenceLoading) return;
        if (_sessionReferenceLoaded && !Composer.References.Any(span => !span.IsResolved)) return;
        if (Composer.References.Count == 0) return;
        StartSessionReferenceRefresh();
    }

    /// <summary>
    /// Reads the root-session listing for titles, workspaces and eligibility. The picker opens
    /// immediately from the last list (when there is one); this refresh then updates rows,
    /// resolves inline title placeholders in place and updates the transcript's title map. The
    /// Host's own resolution stays authoritative even if the list is stale.
    /// </summary>
    private Task StartSessionReferenceRefresh()
    {
        if (_sessionReferenceLoadTask is not null) return _sessionReferenceLoadTask;
        if (_apiService is null)
        {
            _sessionReferenceLoadFailed = true;
            ResolveInlineReferenceTitles();
            return Task.CompletedTask;
        }
        _sessionReferenceLoading = true;
        _sessionReferenceLoadFailed = false;
        _sessionReferenceLoadTask = LoadSessionReferenceSessionsAsync();
        return _sessionReferenceLoadTask;
    }

    /// <summary>
    /// Ensures the id-to-title listing is ready before rebuilding transcript history, so a
    /// persisted <c>@session:&lt;id&gt;</c> renders as its chat title rather than a raw id.
    /// </summary>
    private async Task EnsureSessionReferenceTitlesAsync(CancellationToken cancellationToken)
    {
        if (_sessionReferenceLoaded || _sessionReferenceLoadFailed || _apiService is null) return;
        try
        {
            await StartSessionReferenceRefresh().WaitAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception error)
        {
            GuiDiagnosticWriter.AppendTraceLine($"[Composer] Session titles for transcript failed: {error.GetType().Name}");
        }
    }

    /// <summary>Whether any persisted user prompt carries a canonical @session mention.</summary>
    private static bool HasSessionReferences(IReadOnlyList<SessionHistoryEntry> history) =>
        history.Any(message => message.Role == "user"
            && SessionReferenceText.Occurrences(message.Content).Count > 0);

    private async Task LoadSessionReferenceSessionsAsync()
    {
        try
        {
            var loaded = await _apiService!.GetSessionsAsync();
            if (_scrollingDisposed) return;
            if (loaded is not null)
            {
                _sessionReferenceSessions = loaded.Sessions
                    .Where(session => !string.IsNullOrWhiteSpace(session.Id))
                    .ToArray();
                _sessionReferenceTitles = _sessionReferenceSessions
                    .GroupBy(session => session.Id, StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(
                        group => group.Key,
                        group => SessionReferenceSpans.NormalizeTitle(SessionReferenceComposer.TitleOf(group.First())),
                        StringComparer.OrdinalIgnoreCase);
                _sessionReferenceLoaded = true;
                _sessionReferenceLoadFailed = false;
            }
            else
            {
                _sessionReferenceLoadFailed = true;
            }
        }
        catch (Exception error)
        {
            _sessionReferenceLoadFailed = true;
            GuiDiagnosticWriter.AppendTraceLine($"[Composer] Session list for references failed: {error.GetType().Name}");
        }
        finally
        {
            _sessionReferenceLoading = false;
            _sessionReferenceLoadTask = null;
        }

        if (_scrollingDisposed || SessionReferencePopup is null) return;
        ResolveInlineReferenceTitles();
        ScheduleComposerMentionLayerUpdate();
        if (SessionReferencePopup.IsOpen && _sessionReferenceTrigger is not null) RenderSessionReferenceMenu();
    }
}
