using RuAgent.Cli.Tui;

namespace RuAgent.Cli.TerminalGui;

public sealed partial class TgTranscriptView
{
    private sealed class CollapsedBlock(int afterLine, bool hasSummary)
    {
        public int AfterLine { get; set; } = afterLine;
        public bool HasSummary { get; } = hasSummary;
        public List<(string Text, TranscriptStyle Style)> Hidden { get; } = [];
        public bool Expanded { get; set; }
        public int WrappedTop { get; set; }
        /// <summary>A model thought, opened and closed by clicking the row it hangs from.</summary>
        public bool Clickable { get; set; }
    }

    private readonly List<CollapsedBlock> _collapsedBlocks = [];
    private CollapsedBlock? _selectedBlock;

    /// <summary>True while the selected or latest collapsed block is revealed.</summary>
    public bool IsExpanded => SelectedOrLatestBlock?.Expanded == true;

    /// <summary>Test seam: the hidden rows of the selected or latest block.</summary>
    internal IReadOnlyList<(string Text, TranscriptStyle Style)> CollapsedRows =>
        SelectedOrLatestBlock?.Hidden ?? [];

    private CollapsedBlock? ThoughtBlockAt(int line) =>
        _collapsedBlocks.FirstOrDefault(block => block.Clickable && block.AfterLine == line + 1);

    /// <summary>Opens or closes the thought whose row is at this wrapped row; false when there is none.</summary>
    internal bool ToggleThoughtAt(int wrappedRow)
    {
        EnsureWrapped();
        var block = _collapsedBlocks.FirstOrDefault(item => item.Clickable && item.WrappedTop == wrappedRow);
        if (block is null) return false;
        // Hold the viewport where it is: opening at the tail must not push the clicked row away.
        var top = ScrollPosition;
        block.Expanded = !block.Expanded;
        _selectedBlock = null;
        _wrapWidth = -1;
        SetFollowingTail(false);
        _scrollTop = top;
        EnsureWrapped();
        var maxTop = Math.Max(0, _wrapped.Count + LiveRows - Math.Max(1, Viewport.Height));
        _scrollTop = Math.Min(top, maxTop);
        SetFollowingTail(_scrollTop >= maxTop);
        SetNeedsDraw();
        return true;
    }

    // The pointer's viewport cell while it is over this view. The row under it is resolved
    // at draw time, so scrolling or new output cannot leave a stale row lit.
    private System.Drawing.Point? _pointer;

    private void TrackPointer(System.Drawing.Point? position)
    {
        var before = HoveredThoughtRow();
        _pointer = position;
        if (HoveredThoughtRow() != before) SetNeedsDraw();
    }

    /// <summary>The wrapped row of the thought whose label is under the pointer, if any.</summary>
    private int? HoveredThoughtRow()
    {
        if (_pointer is not { } pointer || _collapsedBlocks.Count == 0) return null;
        EnsureWrapped();
        var row = ScrollPosition + pointer.Y;
        if (row < 0 || row >= _wrapped.Count) return null;
        var text = _wrapped[row].Text;
        if (pointer.X < text.Length - text.TrimStart().Length || pointer.X >= TuiText.VisibleWidth(text)) return null;
        return _collapsedBlocks.Any(block => block.Clickable && block.WrappedTop == row) ? row : null;
    }

    protected override void OnMouseLeave()
    {
        TrackPointer(null);
        base.OnMouseLeave();
    }

    private void SetThoughtDetails(int row, IReadOnlyList<string> hidden)
    {
        var expanded = false;
        if (ThoughtBlockAt(row) is { } previous)
        {
            expanded = previous.Expanded;
            RemoveCollapsedBlock(previous);
        }
        if (hidden.Count == 0) return;
        // Motion without a button is only delivered to views that ask for it.
        MousePositionTracking = true;
        var bounded = new List<string>();
        var room = MaxThoughtCharacters;
        foreach (var line in hidden)
        {
            if (room <= 0) break;
            var kept = TuiText.SafeCut(line, room);
            bounded.Add(kept);
            room -= kept.Length + 1;
        }
        // Reasoning has its own share of the history budget: the oldest thoughts give up
        // their text before closed reasoning can push visible rows out of the transcript.
        var incoming = bounded.Sum(line => line.Length);
        var thoughts = _collapsedBlocks.Where(block => block.Clickable).ToList();
        var total = thoughts.Sum(block => block.Hidden.Sum(line => CharacterCount(line.Text)));
        foreach (var oldest in thoughts)
        {
            if (total + incoming <= MaxThoughtBudget) break;
            total -= oldest.Hidden.Sum(line => CharacterCount(line.Text));
            RemoveCollapsedBlock(oldest);
        }
        AddCollapsedBlock(bounded, TranscriptStyle.Meta, hasSummary: false, expanded, afterLine: row + 1).Clickable = true;
    }

    internal const int MaxThoughtCharacters = 16_000;
    internal const int MaxThoughtBudget = MaxRetainedCharacters / 4;

    private bool HasExpandedBlocks => _collapsedBlocks.Any(block => block.Expanded);

    /// <summary>
    /// The thinking block the expansion keys act on. Tool rows no longer retain a
    /// hidden inspector, so a summary block is never a toggle target.
    /// </summary>
    private CollapsedBlock? SelectedOrLatestBlock =>
        _selectedBlock is { HasSummary: false } selected
            ? selected
            : _collapsedBlocks.LastOrDefault(block => !block.HasSummary);

    /// <summary>
    /// Appends a summary and retains its hidden detail rows as an independent block.
    /// All rows count toward the transcript's existing retention budget.
    /// </summary>
    public void AppendCollapsed(string summary, IReadOnlyList<string> hidden, TranscriptStyle style,
        IReadOnlyList<TgSpan>? spans = null) =>
        AppendCollapsed(new TgTranscriptRow(summary, style, spans), hidden);

    internal void AppendCollapsed(TgTranscriptRow row, IReadOnlyList<string> hidden)
    {
        ArgumentNullException.ThrowIfNull(row.Text);
        ArgumentNullException.ThrowIfNull(hidden);
        var wasEmpty = _lines.Count == 0;
        var boundedSummary = BoundLine(row.Text);
        _lines.Add(row with { Text = boundedSummary });
        _retainedCharacters += CharacterCount(boundedSummary);
        if (wasEmpty)
        {
            FirstContentAppended?.Invoke();
        }

        AddCollapsedBlock(hidden, row.Style, hasSummary: true);
    }

    private void UpdateToolDetails(int row, IReadOnlyList<string> hidden)
    {
        var block = _collapsedBlocks.FirstOrDefault(item => item.HasSummary && item.AfterLine == row + 1);
        if (block is null) return;
        foreach (var previous in block.Hidden) _retainedCharacters -= CharacterCount(previous.Text);
        block.Hidden.Clear();
        foreach (var line in hidden.Take(MaxRetainedRows))
        {
            var bounded = BoundLine(line);
            block.Hidden.Add((bounded, TranscriptStyle.Tool));
            _retainedCharacters += CharacterCount(bounded);
        }
        // Keep this block's selection/expansion and its place in the transcript.
        // Retention below still accounts for every replaced hidden row.
    }

    /// <summary>
    /// Replaces the current summaryless retained detail block, or creates one at the
    /// current transcript tail. Tool summaries use <see cref="AppendCollapsed"/> and
    /// remain independent of these live thinking details.
    /// </summary>
    internal void SetCollapsedDetails(IReadOnlyList<string> hidden, TranscriptStyle style)
    {
        ArgumentNullException.ThrowIfNull(hidden);
        var previous = _collapsedBlocks.LastOrDefault(block =>
            !block.HasSummary && block.AfterLine == _lines.Count);
        var wasSelected = ReferenceEquals(previous, _selectedBlock);
        var wasExpanded = previous?.Expanded == true;
        if (previous is not null)
        {
            RemoveCollapsedBlock(previous);
        }

        if (hidden.Count == 0)
        {
            EnforceRetention();
            _wrapWidth = -1;
            SetNeedsDraw();
            return;
        }

        var added = AddCollapsedBlock(hidden, style, hasSummary: false, wasExpanded);
        if (wasSelected && _collapsedBlocks.Contains(added))
        {
            _selectedBlock = added;
        }
    }

    /// <summary>Selects and reveals a retained thinking block while parking the viewport on it.</summary>
    public void MoveBlockSelection(int delta)
    {
        ClearTextSelection();
        var blocks = _collapsedBlocks.Where(block => !block.HasSummary).ToArray();
        if (blocks.Length == 0)
        {
            _selectedBlock = null;
            return;
        }

        var currentIndex = _selectedBlock is { HasSummary: false } selected
            ? Array.IndexOf(blocks, selected)
            : delta < 0 ? blocks.Length : delta > 0 ? -1 : blocks.Length - 1;
        var nextIndex = (int)Math.Clamp((long)currentIndex + delta, 0, blocks.Length - 1);
        _selectedBlock = blocks[nextIndex];
        _selectedBlock.Expanded = true;
        SetFollowingTail(false);
        _wrapWidth = -1;
        EnsureWrapped();
        SetNeedsDraw();
    }

    /// <summary>Clears explicit block selection so copy falls back to assistant text.</summary>
    public void ClearBlockSelection()
    {
        if (_selectedBlock is null)
        {
            return;
        }

        _selectedBlock = null;
        SetNeedsDraw();
    }

    /// <summary>
    /// Returns the selected visible text, selected reasoning block, or latest contiguous
    /// assistant prose/code rows, in that order.
    /// </summary>
    public string CopyText()
    {
        if (CopyTextSelection() is { } textSelection) return textSelection;
        if (_selectedBlock is { } selected)
        {
            return string.Join(Environment.NewLine, selected.Hidden.Select(row => row.Text));
        }

        var end = _lines.FindLastIndex(row => row.Style == TranscriptStyle.Prose);
        if (end < 0)
        {
            return string.Empty;
        }

        var start = end;
        while (start > 0 && _lines[start - 1].Style == TranscriptStyle.Prose)
        {
            start--;
        }

        var text = new System.Text.StringBuilder();
        for (var index = start; index <= end; index++)
        {
            if (index > start && !_lines[index].ContinuesPrevious) text.AppendLine();
            text.Append(_lines[index].Text);
        }
        return text.ToString();
    }

    /// <summary>Toggles the selected block, defaulting to the newest retained block.</summary>
    public void ToggleExpanded()
    {
        var block = SelectedOrLatestBlock;
        if (block is null)
        {
            return;
        }

        block.Expanded = !block.Expanded;
        _wrapWidth = -1;
        SetNeedsDraw();
    }

    private CollapsedBlock AddCollapsedBlock(
        IReadOnlyList<string> hidden,
        TranscriptStyle style,
        bool hasSummary,
        bool expanded = false,
        int? afterLine = null)
    {
        var block = new CollapsedBlock(afterLine ?? _lines.Count, hasSummary) { Expanded = expanded };
        // Bound the incoming block itself, then let retention evict older history.
        // Accounting against the old transcript here would discard the newest tool details.
        var usedCharacters = hasSummary ? CharacterCount(_lines[^1].Text) : 0;
        var usedRows = hasSummary ? 1 : 0;
        var didDropRows = false;
        foreach (var line in hidden)
        {
            var remainingRows = MaxRetainedRows - usedRows - block.Hidden.Count;
            var remainingCharacters = MaxRetainedCharacters - usedCharacters;
            if (remainingRows <= 0 || remainingCharacters <= 0)
            {
                didDropRows = true;
                break;
            }

            var bounded = BoundLineParts(line);
            var characterCount = CharacterCount(bounded);
            if (characterCount > remainingCharacters)
            {
                bounded = BoundText(bounded, remainingCharacters);
                characterCount = CharacterCount(bounded);
                didDropRows = true;
            }

            block.Hidden.Add((bounded, style));
            usedCharacters += characterCount;
            _retainedCharacters += characterCount;
            if (didDropRows)
            {
                break;
            }
        }

        if (block.Hidden.Count > 0 || hasSummary)
        {
            _collapsedBlocks.Add(block);
        }

        _wrapWidth = -1;
        MarkOutputUnseen();
        if (didDropRows)
        {
            MarkHistoryTruncated();
        }

        EnforceRetention();
        SetNeedsDraw();
        return block;
    }

    private void AppendCollapsedBlocksAfter(int afterLine, int? summaryTop, int width)
    {
        foreach (var block in _collapsedBlocks)
        {
            if (block.AfterLine != afterLine) continue;
            block.WrappedTop = block.HasSummary || block.Clickable ? summaryTop ?? _wrapped.Count : _wrapped.Count;
            if (!block.Expanded)
            {
                continue;
            }

            ResetWrapGroup();
            foreach (var (hiddenText, hiddenStyle) in block.Hidden)
            {
                _tailRows = AppendWrapped(hiddenText, hiddenStyle, null, width);
            }
        }
    }

    private void RemoveBlocksAfter(int mark)
    {
        foreach (var block in _collapsedBlocks.Where(block => block.AfterLine > mark).ToArray())
        {
            RemoveCollapsedBlock(block);
        }
    }

    private void AdjustCollapsedBlocksForRemovedLine(int index)
    {
        foreach (var block in _collapsedBlocks.ToArray())
        {
            if (block.AfterLine == index + 1)
            {
                RemoveCollapsedBlock(block);
            }
            else if (block.AfterLine > index + 1)
            {
                block.AfterLine--;
            }
        }
    }

    private void RemoveCollapsedBlock(CollapsedBlock block)
    {
        if (!_collapsedBlocks.Remove(block))
        {
            return;
        }

        _retainedCharacters -= block.Hidden.Sum(row => CharacterCount(row.Text));
        if (ReferenceEquals(_selectedBlock, block))
        {
            _selectedBlock = null;
        }
    }

    private void ClearCollapsedBlocks()
    {
        _collapsedBlocks.Clear();
        _selectedBlock = null;
    }
}
