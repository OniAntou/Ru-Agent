using RuAgent.Harness.Core;
using Xunit;

namespace RuBackend.Tests.Harness;

public sealed class RunUsageTrackerTests
{
    [Fact]
    public void Tracker_Accumulates_PerField_And_Snapshots()
    {
        var tracker = new RuBackend.Harness.RunUsageTracker();
        Assert.Equal((null, null, null), SnapshotOf(tracker));

        tracker.Track(new ModelUsage(inputTokens: 1000, outputTokens: 200, totalTokens: 1200, cacheReadInputTokens: null, cacheWriteInputTokens: null));
        tracker.Track(new ModelUsage(inputTokens: 500, outputTokens: null, totalTokens: null, cacheReadInputTokens: null, cacheWriteInputTokens: null));

        var (input, output, total) = SnapshotOf(tracker);
        Assert.Equal(1500, input);
        Assert.Equal(200, output);
        Assert.Equal(1200, total);
    }

    [Fact]
    public void Tracker_Accumulates_Cache_Counts_And_Stamps_Envelopes()
    {
        var tracker = new RuBackend.Harness.RunUsageTracker();
        var envelope = new RuAgent.Protocol.Harness.HarnessSafeEventEnvelope(1, "evt", "run", "session", 1,
            "model.usage_recorded", "2026-12-02T00:00:00Z", "running", "reported");
        Assert.Same(envelope, tracker.Enrich(envelope));

        tracker.Track(new ModelUsage(inputTokens: 1000, outputTokens: 10, totalTokens: null, cacheReadInputTokens: 800, cacheWriteInputTokens: null));
        tracker.Track(new ModelUsage(inputTokens: 1200, outputTokens: 20, totalTokens: null, cacheReadInputTokens: 900, cacheWriteInputTokens: null));

        Assert.Equal((1700L, (long?)null), tracker.CacheSnapshot());
        var stamped = tracker.Enrich(envelope);
        Assert.Equal(2200, stamped.InputTokens);
        Assert.Equal(30, stamped.OutputTokens);
        Assert.Null(stamped.TotalTokens);
        Assert.Equal(1700, stamped.CacheReadInputTokens);
        Assert.Null(stamped.CacheWriteInputTokens);
    }

    [Fact]
    public void Tracker_Ignores_Null_Usage()
    {
        var tracker = new RuBackend.Harness.RunUsageTracker();
        tracker.Track(null);
        Assert.Equal((null, null, null), SnapshotOf(tracker));
    }

    private static (long?, long?, long?) SnapshotOf(RuBackend.Harness.RunUsageTracker tracker)
    {
        var s = tracker.Snapshot();
        return (s.InputTokens, s.OutputTokens, s.TotalTokens);
    }
}
