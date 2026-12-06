using RuApp.Models;

namespace RuApp.Services;

/// <summary>The next paced render: <see cref="Text"/> now, with <see cref="Target"/> still owed.</summary>
internal readonly record struct ReplyTextSlice(ChatMessageItem Message, string Text, string Target);

/// <summary>
/// The streaming reply text the chat still owes its active assistant message, and when to
/// show it. Text renders on a cadence instead of per delta, and <see cref="ReplyTextPacer"/>
/// spreads a burst over a few renders. The newest text is deferred, never dropped: every
/// settle path takes it in full through <see cref="TakeFlush"/>. The view owns the timer
/// and the render; this owns the decisions, so they are testable without a window.
/// </summary>
internal sealed class ReplyTextPacing
{
    private ChatMessageItem? _message;
    private string? _target;
    private long _lastApplyTick;

    /// <summary>
    /// Defers <paramref name="target"/> for <paramref name="message"/>. Returns 0 when the
    /// next render is due now, otherwise the milliseconds until it is.
    /// </summary>
    public long Defer(ChatMessageItem message, string target, long now, long cadenceMilliseconds)
    {
        _message = message;
        _target = target;
        long elapsed = now - _lastApplyTick;
        return elapsed >= cadenceMilliseconds ? 0 : cadenceMilliseconds - elapsed;
    }

    /// <summary>A render happened: nothing is owed until the next delta or slice.</summary>
    public void MarkApplied(long now)
    {
        Clear();
        _lastApplyTick = now;
    }

    /// <summary>Keeps owing <paramref name="target"/> after a partial render.</summary>
    public void Keep(ChatMessageItem message, string target)
    {
        _message = message;
        _target = target;
    }

    public void Clear()
    {
        _message = null;
        _target = null;
    }

    /// <summary>
    /// The next paced slice, or null when pacing cannot continue (nothing owed, another or
    /// settled message, animations off, rewritten text, or the last slice) and the caller
    /// must flush instead. <paramref name="textBase"/> is the part of the run's reply that
    /// bubbles above the active one already show after a steer.
    /// </summary>
    public ReplyTextSlice? NextSlice(ChatMessageItem? active, int textBase, bool animationsEnabled)
    {
        var message = _message;
        var target = _target;
        var content = message?.Content ?? string.Empty;
        if (message is null || target is null
            || !ReferenceEquals(message, active)
            || !message.IsStreaming
            || !animationsEnabled
            || target.Length <= textBase
            || !target.AsSpan(textBase).StartsWith(content, StringComparison.Ordinal))
        {
            return null;
        }

        int next = ReplyTextPacer.Next(target, textBase + content.Length);
        return next >= target.Length ? null : new ReplyTextSlice(message, target[..next], target);
    }

    /// <summary>
    /// Takes the owed text whole, or null when there is nothing to render: nothing owed,
    /// another message is active, the turn already settled (its settle path wrote the final
    /// text, which may be longer than this snapshot), or the text is already shown.
    /// </summary>
    public (ChatMessageItem Message, string Target)? TakeFlush(ChatMessageItem? active)
    {
        var message = _message;
        var target = _target;
        Clear();
        if (message is null || target is null
            || !ReferenceEquals(message, active)
            || !message.IsStreaming
            || string.Equals(message.Content, target, StringComparison.Ordinal))
        {
            return null;
        }

        return (message, target);
    }
}
