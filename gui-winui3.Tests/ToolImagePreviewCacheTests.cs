using RuApp.Services;
using Xunit;

namespace RuApp.Tests;

/// <summary>
/// The thumbnail cache is pure: production holds decoded bitmaps, these tests hold marker
/// strings, so eviction and in-flight bookkeeping are exercised without the WinUI runtime.
/// </summary>
public sealed class ToolImagePreviewCacheTests
{
    private const string PayloadA = "payload_0123456789abcdef0123456789abcdef";
    private const string PayloadB = "payload_fedcba9876543210fedcba9876543210";
    private const string PayloadC = "payload_11111111111111111111111111111111";

    [Fact]
    public void Lru_evicts_the_oldest_thumbnail_beyond_the_cap()
    {
        var cache = new ToolImagePreviewCache<string>(maximumThumbnails: 2, maximumConcurrentReads: 2);
        cache.Put(PayloadA, "a");
        cache.Put(PayloadB, "b");

        // Reading A makes it the most recently used, so B is the one evicted.
        Assert.True(cache.TryGet(PayloadA, out var a));
        Assert.Equal("a", a);

        cache.Put(PayloadC, "c");

        Assert.False(cache.TryGet(PayloadB, out _));
        Assert.True(cache.TryGet(PayloadA, out _));
        Assert.True(cache.TryGet(PayloadC, out _));
        Assert.Equal(2, cache.Count);
    }

    [Fact]
    public void Putting_the_same_payload_twice_replaces_rather_than_duplicates()
    {
        var cache = new ToolImagePreviewCache<string>(maximumThumbnails: 2, maximumConcurrentReads: 2);
        cache.Put(PayloadA, "first");
        cache.Put(PayloadA, "second");

        Assert.Equal(1, cache.Count);
        Assert.True(cache.TryGet(PayloadA, out var image));
        Assert.Equal("second", image);
    }

    [Fact]
    public void One_payload_is_loaded_once_while_in_flight()
    {
        var cache = new ToolImagePreviewCache<string>(maximumThumbnails: 4, maximumConcurrentReads: 2);

        Assert.True(cache.TryBegin(PayloadA));
        Assert.False(cache.TryBegin(PayloadA));
        Assert.Equal(1, cache.InFlightCount);

        cache.End(PayloadA);

        Assert.Equal(0, cache.InFlightCount);
        Assert.True(cache.TryBegin(PayloadA));
    }

    [Fact]
    public void A_held_thumbnail_is_not_read_again()
    {
        var cache = new ToolImagePreviewCache<string>(maximumThumbnails: 2, maximumConcurrentReads: 2);
        cache.Put(PayloadA, "a");

        Assert.False(cache.TryBegin(PayloadA));
    }

    [Fact]
    public void Concurrency_never_exceeds_the_cap()
    {
        var cache = new ToolImagePreviewCache<string>(maximumThumbnails: 4, maximumConcurrentReads: 2);

        Assert.True(cache.TryBegin(PayloadA));
        Assert.True(cache.TryBegin(PayloadB));
        Assert.False(cache.TryBegin(PayloadC));

        cache.End(PayloadA);
        Assert.True(cache.TryBegin(PayloadC));
    }
}
