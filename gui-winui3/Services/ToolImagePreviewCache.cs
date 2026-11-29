using System;
using System.Collections.Generic;

namespace RuApp.Services;

/// <summary>
/// Bounded LRU of decoded thumbnails, plus the in-flight bookkeeping that keeps one payload
/// from being read twice. Generic and free of WinUI types on purpose: production stores the
/// decoded bitmap, tests store a marker string, so the eviction and concurrency policy can
/// be exercised without activating the WinUI runtime.
/// </summary>
internal sealed class ToolImagePreviewCache<T> where T : class
{
    private readonly int _maximumThumbnails;
    private readonly int _maximumConcurrentReads;

    // Most recently used first; the tail is what eviction drops.
    private readonly LinkedList<Entry> _order = new();
    private readonly Dictionary<string, LinkedListNode<Entry>> _thumbnails = new(StringComparer.Ordinal);
    private readonly HashSet<string> _inFlight = new(StringComparer.Ordinal);

    internal ToolImagePreviewCache(int maximumThumbnails, int maximumConcurrentReads)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maximumThumbnails, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(maximumConcurrentReads, 1);
        _maximumThumbnails = maximumThumbnails;
        _maximumConcurrentReads = maximumConcurrentReads;
    }

    /// <summary>How many thumbnails are held.</summary>
    internal int Count => _thumbnails.Count;

    /// <summary>How many reads are claimed and not yet ended.</summary>
    internal int InFlightCount => _inFlight.Count;

    /// <summary>Reads a held thumbnail and marks it as the most recently used.</summary>
    internal bool TryGet(string payloadId, out T image)
    {
        if (payloadId is not null && _thumbnails.TryGetValue(payloadId, out var node))
        {
            _order.Remove(node);
            _order.AddFirst(node);
            image = node.Value.Image;
            return true;
        }

        image = null!;
        return false;
    }

    /// <summary>Holds a decoded thumbnail, evicting the least recently used one beyond the cap.</summary>
    internal void Put(string payloadId, T image)
    {
        ArgumentException.ThrowIfNullOrEmpty(payloadId);
        ArgumentNullException.ThrowIfNull(image);

        if (_thumbnails.TryGetValue(payloadId, out var existing))
        {
            _order.Remove(existing);
            existing.Value = new Entry(payloadId, image);
            _order.AddFirst(existing);
            return;
        }

        _order.AddFirst(new LinkedListNode<Entry>(new Entry(payloadId, image)));
        _thumbnails.Add(payloadId, _order.First!);
        while (_thumbnails.Count > _maximumThumbnails)
        {
            var oldest = _order.Last!;
            _order.RemoveLast();
            _thumbnails.Remove(oldest.Value.PayloadId);
        }
    }

    /// <summary>
    /// Claims the one read for <paramref name="payloadId"/>. False when it is already held, a
    /// read for it is in flight, or the concurrent-read cap is reached (the caller waits for a
    /// slot before asking, so the cap is a hard guard rather than the wait queue itself).
    /// </summary>
    internal bool TryBegin(string payloadId)
    {
        if (string.IsNullOrEmpty(payloadId)
            || _thumbnails.ContainsKey(payloadId)
            || _inFlight.Contains(payloadId)
            || _inFlight.Count >= _maximumConcurrentReads)
        {
            return false;
        }

        return _inFlight.Add(payloadId);
    }

    /// <summary>Releases a read claimed by <see cref="TryBegin"/>.</summary>
    internal void End(string payloadId)
    {
        if (!string.IsNullOrEmpty(payloadId))
        {
            _inFlight.Remove(payloadId);
        }
    }

    private readonly record struct Entry(string PayloadId, T Image);
}
