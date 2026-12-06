using System.Collections.ObjectModel;

namespace RuApp.Models;

/// <summary>
/// Opening a long process builds its rows a batch at a time: building hundreds in one
/// layout pass froze the window for seconds. The answer after the last activity stays on
/// screen throughout; rows arrive above it.
/// </summary>
public partial class ChatMessageItem
{
    internal const int RevealFirstBatch = 20;
    internal const int RevealBatch = 8;

    private ObservableCollection<AssistantSegment>? _revealed;
    private int _revealCount;

    /// <summary>Set by the view that drives the batches, to drive them again.</summary>
    internal Action? RevealRestarted { get; set; }

    /// <summary>
    /// Call before expanding. False when the process is short enough to show at once,
    /// which is also what every expansion that does not call this gets.
    /// </summary>
    internal bool BeginReveal()
    {
        if (Segments is null || Segments.Count <= RevealFirstBatch + RevealBatch) return false;
        _revealCount = RevealFirstBatch;
        _revealed = new ObservableCollection<AssistantSegment>(RevealWindow());
        return true;
    }

    private bool _verboseRevealTried;

    /// <summary>True from the first display of a long verbose turn until its view drives the batches.</summary>
    internal bool RevealPending { get; set; }

    /// <summary>
    /// A settled verbose turn shows every row without an expand click, so its first display
    /// is the one that must be cut into batches. Tried once; a live run shows rows as they come.
    /// </summary>
    private ObservableCollection<AssistantSegment>? VerboseReveal()
    {
        if (_verboseRevealTried || ShowActivitySummary || IsStreaming || Segments is null) return null;
        _verboseRevealTried = true;
        if (!BeginReveal()) return null;
        RevealPending = true;
        UpdateActivityGaps();
        return _revealed;
    }

    /// <summary>Adds the next batch; false once nothing is left or the process was closed.</summary>
    internal bool RevealMore()
    {
        if (_revealed is null || Segments is null || _revealCount >= Segments.Count) return false;
        _revealCount += RevealBatch;
        bool more = _revealCount < Segments.Count;
        // Caught up: rows a live run appends from now on show as they arrive.
        if (!more) _revealCount = int.MaxValue;
        SyncRevealed();
        UpdateActivityGaps();
        return more;
    }

    private IReadOnlyList<AssistantSegment> RevealWindow()
    {
        var segments = Segments!;
        if (_revealCount >= segments.Count) return segments;
        int tail = segments.Count;
        while (tail > _revealCount && segments[tail - 1] is TextSegment) tail--;
        return segments.Take(_revealCount).Concat(segments.Skip(tail)).ToList();
    }

    /// <summary>Edits the shown rows in place: replacing the collection would rebuild every row.</summary>
    private void SyncRevealed()
    {
        if (_revealed is null || Segments is null) return;
        var wanted = RevealWindow();
        var keep = new HashSet<AssistantSegment>(wanted, ReferenceEqualityComparer.Instance);
        for (int index = _revealed.Count - 1; index >= 0; index--)
            if (!keep.Contains(_revealed[index])) _revealed.RemoveAt(index);
        for (int index = 0; index < wanted.Count; index++)
        {
            if (index < _revealed.Count && ReferenceEquals(_revealed[index], wanted[index])) continue;
            int at = _revealed.IndexOf(wanted[index]);
            if (at >= 0) _revealed.Move(at, index);
            else _revealed.Insert(index, wanted[index]);
        }
    }
}
