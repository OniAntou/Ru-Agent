namespace RuApp.Services;

/// <summary>
/// Decides when a Markdown control may rebuild its text tree. A collapsed control
/// records the render request instead of parsing text nobody sees, then renders
/// once when it becomes visible again. The control owns the text and visibility;
/// this gate owns only the hidden/shown transition so it is testable without
/// building WinUI elements.
/// </summary>
internal sealed class MarkdownRenderGate
{
    private bool _pendingWhileHidden;

    internal bool PendingWhileHidden => _pendingWhileHidden;

    /// <summary>True when a render requested now should run; hidden requests are remembered.</summary>
    internal bool Request(bool visible)
    {
        if (visible)
        {
            _pendingWhileHidden = false;
            return true;
        }

        _pendingWhileHidden = true;
        return false;
    }

    /// <summary>True once when a hidden control with deferred work becomes visible.</summary>
    internal bool Resume(bool visible)
    {
        if (!visible || !_pendingWhileHidden) return false;
        _pendingWhileHidden = false;
        return true;
    }
}
