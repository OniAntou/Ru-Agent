using System;
using System.Collections.Generic;

namespace RuApp.Services;

/// <summary>One tick the rail should draw this pass: where it sits and how it reads.</summary>
internal readonly record struct MessageRailTickPlacement(
    int Message,
    double Top,
    double Scale,
    bool Emphasized,
    bool Visible);

/// <summary>
/// Owns the message rail's view state: the clipped tick window, its scroll
/// offset, viewport-follow latch, pointer hit testing, and hover/card geometry.
/// Kept free of WinUI types so scrolling, snapping and hover behaviour can be
/// driven directly by tests; <see cref="RuApp.Controls.MessageRailControl"/>
/// only draws the placements and hosts the card.
/// </summary>
internal sealed class MessageRailPresenter
{
    internal const double TickThickness = 2;
    internal const double VerticalInset = 24;
    internal const double EdgeInset = 8;

    private int _messageCount;
    private MessageRailSelection _selection = MessageRailSelection.Empty;
    private double _scrollOffset;
    private double _pointerY;
    private bool _pointerInside;
    private bool _browsing;

    internal int MessageCount => _messageCount;
    internal int TickCount { get; private set; }
    internal double Pitch { get; private set; } = MessageRailPolicy.MaxPitch;
    internal double ViewportHeight => TickCount * Pitch;
    internal double ScrollOffset => _scrollOffset;
    internal double ScrollMaximum => MessageRailPolicy.ScrollMaximum(_messageCount, TickCount, Pitch);
    internal MessageRailSelection Selection => _selection;
    internal int CurrentMessage => _selection.IsEmpty ? -1 : _selection.LastMessage;
    internal int HoverMessage { get; private set; } = -1;
    internal bool IsBrowsing => _browsing;
    internal bool PointerInside => _pointerInside;

    /// <summary>Replaces the transcript contents: clear follow state and start from the newest window.</summary>
    internal void Reset(int messageCount, double railHeight)
    {
        _selection = MessageRailSelection.Empty;
        _browsing = false;
        _pointerInside = false;
        _pointerY = 0;
        HoverMessage = -1;
        Layout(messageCount, railHeight);
    }

    /// <summary>Fits the window to the rail height, preserving a manual scroll where there is room.</summary>
    internal void Layout(int messageCount, double railHeight)
    {
        _messageCount = Math.Max(0, messageCount);
        var available = Math.Max(0, railHeight - 2 * VerticalInset);
        TickCount = MessageRailPolicy.TickCount(_messageCount, available);
        Pitch = MessageRailPolicy.Pitch(TickCount, available);
        var synced = SyncedScrollOffset();
        if (_browsing)
        {
            _scrollOffset = Math.Clamp(_scrollOffset, 0, ScrollMaximum);
            if (Math.Abs(_scrollOffset - synced) < 0.01) _browsing = false;
        }
        else
        {
            _scrollOffset = synced;
        }
        _pointerInside = false;
        _pointerY = 0;
        HoverMessage = -1;
    }

    /// <summary>Highlights the messages in view and slides the tick window to follow them.</summary>
    internal bool SetViewport(MessageRailSelection selection)
    {
        if (_selection == selection) return false;
        _selection = selection;
        _browsing = false;
        _scrollOffset = SyncedScrollOffset();
        HoverMessage = _pointerInside ? MessageAt(_pointerY) : -1;
        return true;
    }

    /// <summary>Drops a manual rail scroll and brings the window back to the viewport.</summary>
    internal bool FollowViewport()
    {
        if (!_browsing) return false;
        _browsing = false;
        _scrollOffset = SyncedScrollOffset();
        HoverMessage = _pointerInside ? MessageAt(_pointerY) : -1;
        return true;
    }

    /// <summary>Records the pointer over the tick surface. Returns true when the hovered message changed.</summary>
    internal bool PointerMoved(double y)
    {
        _pointerInside = true;
        _pointerY = y;
        var message = MessageAt(y);
        if (message == HoverMessage) return false;
        HoverMessage = message;
        return true;
    }

    internal void PointerExited()
    {
        _pointerInside = false;
        HoverMessage = -1;
    }

    /// <summary>Scrolls the rail's own tick content by one wheel delta; the transcript does not move.</summary>
    internal bool Wheel(double pointerY, int wheelDelta)
    {
        if (wheelDelta == 0) return false;
        var next = MessageRailPolicy.ScrollOffset(_scrollOffset, _messageCount, TickCount, Pitch, wheelDelta);
        if (Math.Abs(next - _scrollOffset) < 0.0001) return false;
        _scrollOffset = next;
        _browsing = Math.Abs(_scrollOffset - SyncedScrollOffset()) > 0.01;
        _pointerInside = true;
        _pointerY = pointerY;
        HoverMessage = MessageAt(pointerY);
        return true;
    }

    /// <summary>The message whose tick slot contains <paramref name="y"/> in viewport coordinates.</summary>
    internal int MessageAt(double y)
    {
        if (_messageCount <= 0 || Pitch <= 0 || !double.IsFinite(y)) return -1;
        var message = (int)Math.Floor((y + _scrollOffset) / Pitch);
        return message >= 0 && message < _messageCount ? message : -1;
    }

    /// <summary>The ticks visible in the clipped viewport, ordered from top to bottom.</summary>
    internal IReadOnlyList<MessageRailTickPlacement> Ticks()
    {
        var ticks = new List<MessageRailTickPlacement>();
        if (_messageCount <= 0 || TickCount <= 0 || Pitch <= 0) return ticks;
        var viewport = ViewportHeight;
        var first = Math.Max(0, (int)Math.Floor(_scrollOffset / Pitch));
        var last = Math.Min(_messageCount - 1, (int)Math.Ceiling((_scrollOffset + viewport) / Pitch) - 1);
        for (var message = first; message <= last; message++)
        {
            var top = message * Pitch - _scrollOffset + (Pitch - TickThickness) / 2;
            if (top + TickThickness <= 0 || top >= viewport) continue;
            var emphasized = message == CurrentMessage || message == HoverMessage;
            var visible = MessageRailPolicy.IsVisibleMessage(message, _selection);
            ticks.Add(new MessageRailTickPlacement(
                message,
                top,
                MessageRailPolicy.TickScale(message, HoverMessage, CurrentMessage),
                emphasized,
                visible));
        }
        return ticks;
    }

    /// <summary>Top for a preview card centred on <paramref name="message"/>, kept inside the transcript.</summary>
    internal double CardTop(int message, double cardHeight, double railHeight)
    {
        var maxTop = Math.Max(EdgeInset, railHeight - cardHeight - EdgeInset);
        if (message < 0 || message >= _messageCount) return EdgeInset;
        var ticksTop = (railHeight - ViewportHeight) / 2;
        var tickY = ticksTop + message * Pitch - _scrollOffset + Pitch / 2;
        return Math.Clamp(tickY - cardHeight / 2, EdgeInset, maxTop);
    }

    private double SyncedScrollOffset()
        => MessageRailPolicy.WindowStart(_messageCount, TickCount, _selection) * Pitch;
}
