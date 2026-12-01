using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Media.Imaging;
using RuApp.Models;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace RuApp.Services;

/// <summary>A decoded card thumbnail and the size of the image it came from.</summary>
internal sealed record DecodedToolImage(BitmapImage Image, int Width, int Height, int ByteCount);

/// <summary>
/// Reads a tool row's stored image on demand and decodes it to a card thumbnail.
/// </summary>
/// <remarks>
/// The live activity frame that names the image is published before the payload commit, so a
/// read issued the moment the row appears can miss it. A bounded retry (150/400/900 ms) covers
/// that ordering instead of treating the first 404 as "there is no image". Reads are deduped
/// per payload and capped at two at a time, thumbnails live in a bounded LRU, and the full
/// bytes are dropped once the thumbnail is decoded: opening the image reads them again.
/// Trace lines carry an exception type or a status, never bytes, ids or image paths.
/// </remarks>
internal sealed class ToolImagePreviewLoader
{
    /// <summary>
    /// Card width up to 480 px at 1.5x display scale: about 1.2 MB decoded per 16:9 thumbnail,
    /// so the 32-entry cache stays near 40 MB.
    /// </summary>
    internal const int ThumbnailDecodeWidth = 720;
    internal const int MaximumThumbnails = 32;
    internal const int MaximumConcurrentReads = 2;

    /// <summary>Wait before retry 1, 2 and 3; the payload may still be committing.</summary>
    internal static readonly IReadOnlyList<int> RetryDelaysMs = new[] { 150, 400, 900 };

    private readonly Func<string, string, CancellationToken, Task<byte[]?>> _read;
    private readonly Action<string> _trace;
    private readonly Func<int, CancellationToken, Task> _delay;
    private readonly ToolImagePreviewCache<DecodedToolImage> _cache =
        new(MaximumThumbnails, MaximumConcurrentReads);
    private readonly SemaphoreSlim _readSlots = new(MaximumConcurrentReads, MaximumConcurrentReads);
    private readonly Dictionary<AgentActivityItem, CancellationTokenSource> _queued =
        new(ReferenceEqualityComparer.Instance);

    internal ToolImagePreviewLoader(
        Func<string, string, CancellationToken, Task<byte[]?>> read,
        Action<string> trace,
        Func<int, CancellationToken, Task>? delay = null)
    {
        _read = read ?? throw new ArgumentNullException(nameof(read));
        _trace = trace ?? throw new ArgumentNullException(nameof(trace));
        // The delays are injectable so tests assert the retry budget without sleeping it.
        _delay = delay ?? ((milliseconds, cancellationToken) => Task.Delay(milliseconds, cancellationToken));
    }

    /// <summary>
    /// Loads one row's thumbnail when it has a named payload and no image yet. Every call is
    /// safe to repeat: a held or in-flight payload is not read again. Call from the UI thread;
    /// awaits resume on the caller's context so the row is mutated there.
    /// </summary>
    internal async Task EnsureAsync(AgentActivityItem item, string runId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (cancellationToken.IsCancellationRequested
            || string.IsNullOrEmpty(runId)
            || item.ImagePayloadId is not { Length: > 0 } payloadId
            || !item.ShowToolImageCard
            || item.IsToolImageFailed
            || item.ToolImagePreview is not null)
        {
            return;
        }

        if (_cache.TryGet(payloadId, out var cached))
        {
            Apply(item, cached);
            return;
        }

        using var pending = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (!Queue(item, pending))
        {
            // The same row is already waiting for a slot.
            return;
        }

        try
        {
            try
            {
                await _readSlots.WaitAsync(pending.Token);
            }
            catch (OperationCanceledException)
            {
                // The row left the view before its read started: nothing to show, nothing to say.
                return;
            }

            try
            {
                Unqueue(item);
                DecodedToolImage? thumbnail = null;
                if (!_cache.TryBegin(payloadId))
                {
                    // Another call claimed the read, or the thumbnail landed while this one waited.
                    if (_cache.TryGet(payloadId, out cached))
                    {
                        Apply(item, cached);
                    }

                    return;
                }

                item.MarkToolImageLoading();
                try
                {
                    // The bytes stay in this scope: only the decoded thumbnail is kept.
                    var bytes = await ReadWithRetryAsync(runId, payloadId, pending.Token);
                    if (bytes is not null)
                    {
                        thumbnail = await DecodeThumbnailAsync(bytes, pending.Token);
                    }
                }
                catch (OperationCanceledException) when (pending.IsCancellationRequested)
                {
                    // The view is closing; leave the row as it is rather than claiming failure.
                    return;
                }
                catch (Exception error) when (error is not OutOfMemoryException)
                {
                    _trace($"[ToolImageLoader] load failed: {error.GetType().Name}");
                }
                finally
                {
                    _cache.End(payloadId);
                }

                if (thumbnail is not null)
                {
                    _cache.Put(payloadId, thumbnail);
                    Apply(item, thumbnail);
                }
                else if (!pending.IsCancellationRequested)
                {
                    // Bounded retries ran out, or the bytes are not a decodable image: the card
                    // says so and offers Retry; the row keeps its words.
                    _trace("[ToolImageLoader] load failed: payload unavailable");
                    item.MarkToolImageUnavailable();
                }
            }
            finally
            {
                // Only a slot this call actually holds is released.
                _readSlots.Release();
            }
        }
        finally
        {
            Unqueue(item);
        }
    }

    /// <summary>
    /// Reads the stored payload, retrying a missing or unreadable one inside the bounded
    /// budget. Returns null when every attempt failed.
    /// </summary>
    internal async Task<byte[]?> ReadWithRetryAsync(string runId, string payloadId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(runId);
        ArgumentException.ThrowIfNullOrEmpty(payloadId);

        for (var attempt = 0; ; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            byte[]? bytes = null;
            try
            {
                bytes = await _read(runId, payloadId, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                _trace($"[ToolImageLoader] read failed: {error.GetType().Name}");
            }

            if (bytes is { Length: > 0 })
            {
                return bytes;
            }

            if (attempt >= RetryDelaysMs.Count)
            {
                return null;
            }

            await _delay(RetryDelaysMs[attempt], cancellationToken);
        }
    }

    /// <summary>
    /// Reads the full stored payload, without the retry budget: the card already proved the
    /// payload exists, and a click should not wait out retries before saying it failed.
    /// </summary>
    internal async Task<byte[]?> ReadFullAsync(string runId, string payloadId, CancellationToken cancellationToken)
    {
        try
        {
            return await _read(runId, payloadId, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            _trace($"[ToolImageLoader] full read failed: {error.GetType().Name}");
            return null;
        }
    }

    /// <summary>
    /// Drops a load that is still waiting for a read slot, for a row that left the view.
    /// A read already sent is left to finish: the rows around it are being realized at the
    /// same speed, and cancelling started I/O would only thrash the Host.
    /// </summary>
    internal void CancelPending(AgentActivityItem item)
    {
        CancellationTokenSource? pending = null;
        lock (_queued)
        {
            _queued.TryGetValue(item, out pending);
        }

        try
        {
            pending?.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // The load ended between the lookup and the cancel.
        }
    }

    private static void Apply(AgentActivityItem item, DecodedToolImage thumbnail) =>
        item.SetToolImagePreview(thumbnail.Image, thumbnail.Width, thumbnail.Height, thumbnail.ByteCount);

    private bool Queue(AgentActivityItem item, CancellationTokenSource pending)
    {
        lock (_queued)
        {
            return _queued.TryAdd(item, pending);
        }
    }

    private void Unqueue(AgentActivityItem item)
    {
        lock (_queued)
        {
            _queued.Remove(item);
        }
    }

    /// <summary>
    /// Decodes the thumbnail at card resolution and reads the image's own pixel size from its
    /// header, so the caption can say 1280×720 even though the card draws it at most 720 px wide.
    /// </summary>
    private static async Task<DecodedToolImage?> DecodeThumbnailAsync(byte[] bytes, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (bytes.Length == 0)
        {
            return null;
        }

        // The size comes from the header; the bitmap is decoded separately so the decoder's
        // stream is not shared with the image control's source stream.
        int width;
        int height;
        using (var metadata = new InMemoryRandomAccessStream())
        {
            await WriteBytesAsync(metadata, bytes);
            var decoder = await BitmapDecoder.CreateAsync(metadata);
            width = (int)decoder.PixelWidth;
            height = (int)decoder.PixelHeight;
        }

        if (width <= 0 || height <= 0)
        {
            return null;
        }

        var image = new BitmapImage { DecodePixelWidth = ThumbnailDecodeWidth };
        using (var source = new InMemoryRandomAccessStream())
        {
            await WriteBytesAsync(source, bytes);
            await image.SetSourceAsync(source);
        }

        return new DecodedToolImage(image, width, height, bytes.Length);
    }

    private static async Task WriteBytesAsync(InMemoryRandomAccessStream stream, byte[] bytes)
    {
        using (var writer = new DataWriter(stream.GetOutputStreamAt(0)))
        {
            writer.WriteBytes(bytes);
            await writer.StoreAsync();
        }

        stream.Seek(0);
    }
}
