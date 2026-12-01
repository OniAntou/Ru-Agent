using RuAgent.Client;
using RuAgent.Protocol.Harness;
using RuApp.Models;
using RuApp.Services;
using Xunit;

namespace RuApp.Tests;

/// <summary>
/// The preview loader's retry budget and in-flight bookkeeping. Decoding a thumbnail needs
/// the WinUI runtime, which the test host cannot activate (constructing a BitmapImage throws),
/// so these tests cover the pure part: the read is retried inside the bounded budget, a
/// permanent miss hides the card, and a row that left the view before its read started drops
/// the read. The decode itself is exercised by the manual acceptance step.
/// </summary>
public sealed class ToolImagePreviewLoaderTests
{
    private const string Payload = "payload_0123456789abcdef0123456789abcdef";
    private const string PayloadA = "payload_aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private const string PayloadB = "payload_bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";
    private const string PayloadC = "payload_cccccccccccccccccccccccccccccccc";

    [Fact]
    public async Task A_missing_payload_is_retried_and_the_later_success_is_used()
    {
        var reads = 0;
        var delays = new List<int>();
        var loader = new ToolImagePreviewLoader(
            (_, _, _) => Task.FromResult<byte[]?>(++reads < 3 ? null : new byte[] { 0x89, 0x50 }),
            _ => { },
            (milliseconds, _) =>
            {
                delays.Add(milliseconds);
                return Task.CompletedTask;
            });

        var bytes = await loader.ReadWithRetryAsync("run_1", Payload, CancellationToken.None);

        Assert.Equal(new byte[] { 0x89, 0x50 }, bytes);
        Assert.Equal(3, reads);
        // The live activity frame is published before the payload commit: the first two
        // misses wait 150 ms and 400 ms, and the third attempt succeeds.
        Assert.Equal(new[] { 150, 400 }, delays);
    }

    [Fact]
    public void The_retry_budget_is_three_retries_after_the_first_attempt()
    {
        Assert.Equal(new[] { 150, 400, 900 }, ToolImagePreviewLoader.RetryDelaysMs);
        Assert.Equal(32, ToolImagePreviewLoader.MaximumThumbnails);
        Assert.Equal(2, ToolImagePreviewLoader.MaximumConcurrentReads);
        Assert.Equal(720, ToolImagePreviewLoader.ThumbnailDecodeWidth);
    }

    [Fact]
    public async Task A_permanent_failure_marks_the_card_failed_after_the_retries()
    {
        var reads = 0;
        var loader = new ToolImagePreviewLoader(
            (_, _, _) =>
            {
                reads++;
                return Task.FromResult<byte[]?>(null);
            },
            _ => { },
            (_, _) => Task.CompletedTask);
        var item = ImageItem(Payload);

        Assert.True(item.ShowToolImageCard);

        await loader.EnsureAsync(item, "run_1", CancellationToken.None);

        // One attempt plus a retry for each delay.
        Assert.Equal(4, reads);
        // The card stays and says it failed, so the picture never vanishes without a word.
        Assert.True(item.ShowToolImageCard);
        Assert.True(item.IsToolImageFailed);
        Assert.False(item.IsToolImageLoading);
        Assert.Null(item.ToolImagePreview);
        // The row keeps its own words and the known payload id.
        Assert.True(item.HasToolImage);
        Assert.Equal(Payload, item.ImagePayloadId);
    }

    [Fact]
    public async Task A_failed_card_is_not_read_again_until_the_reader_retries()
    {
        var reads = 0;
        var loader = new ToolImagePreviewLoader(
            (_, _, _) =>
            {
                reads++;
                return Task.FromResult<byte[]?>(null);
            },
            _ => { },
            (_, _) => Task.CompletedTask);
        var item = ImageItem(Payload);

        await loader.EnsureAsync(item, "run_1", CancellationToken.None);
        Assert.Equal(4, reads);

        // Scrolling the row back into view realizes it again: a failed card stays failed.
        await loader.EnsureAsync(item, "run_1", CancellationToken.None);
        Assert.Equal(4, reads);

        item.ResetToolImageFailure();
        await loader.EnsureAsync(item, "run_1", CancellationToken.None);

        // Retry earns a fresh budget of one attempt plus three retries.
        Assert.Equal(8, reads);
        Assert.True(item.IsToolImageFailed);
    }

    [Fact]
    public async Task A_permanently_missing_read_traces_only_a_status_not_the_payload()
    {
        var traces = new List<string>();
        var loader = new ToolImagePreviewLoader(
            (_, _, _) => Task.FromResult<byte[]?>(null),
            traces.Add,
            (_, _) => Task.CompletedTask);

        await loader.EnsureAsync(ImageItem(Payload), "run_1", CancellationToken.None);

        Assert.Contains(traces, trace => trace.Contains("payload unavailable", StringComparison.Ordinal));
        Assert.DoesNotContain(traces, trace => trace.Contains(Payload, StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_row_that_left_the_view_drops_a_read_that_has_not_started()
    {
        // Two reads hold both slots, so the third row only waits for one.
        var gateA = new TaskCompletionSource<byte[]?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var gateB = new TaskCompletionSource<byte[]?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var reads = 0;
        var loader = new ToolImagePreviewLoader(
            (_, payloadId, _) =>
            {
                Interlocked.Increment(ref reads);
                return payloadId switch
                {
                    PayloadA => gateA.Task,
                    PayloadB => gateB.Task,
                    _ => Task.FromResult<byte[]?>(null),
                };
            },
            _ => { },
            (_, _) => Task.CompletedTask);

        var first = ImageItem(PayloadA);
        var second = ImageItem(PayloadB);
        var third = ImageItem(PayloadC);
        var running = new List<Task>
        {
            loader.EnsureAsync(first, "run_1", CancellationToken.None),
            loader.EnsureAsync(second, "run_1", CancellationToken.None),
        };

        // EnsureAsync runs synchronously to its first incomplete await, so the third call
        // has already queued for a slot by the time it returns.
        var queued = loader.EnsureAsync(third, "run_1", CancellationToken.None);
        loader.CancelPending(third);
        await queued.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Equal(2, reads);
        Assert.True(third.ShowToolImageCard);
        Assert.False(third.IsToolImageLoading);
        Assert.Null(third.ToolImagePreview);

        // Let the two started reads finish (as a permanent miss, the simplest outcome).
        gateA.SetResult(null);
        gateB.SetResult(null);
        await Task.WhenAll(running).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(first.IsToolImageFailed);
        Assert.True(second.IsToolImageFailed);
    }

    private static AgentActivityItem ImageItem(string payloadId) => new(new AgentActivityModel(
        "act_11111111111111111111111111111111",
        AgentActivityKind.Web,
        AgentActivityState.Completed,
        FileName: null,
        LineStart: null,
        LineEnd: null,
        Symbol: null,
        Count: null,
        Added: null,
        Removed: null,
        DurationMs: 500,
        SafeCode: "succeeded",
        ToolDisplay: "Browser",
        DurableSequence: null,
        TransientSequence: null,
        Detail: "screenshot",
        ImagePayloadId: payloadId));
}
