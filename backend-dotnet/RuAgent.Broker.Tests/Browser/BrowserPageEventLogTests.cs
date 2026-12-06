using RuAgent.Broker.Tools.Browser;
using Xunit;

namespace RuAgent.Broker.Tests.Browser;

/// <summary>Both engines keep a page's console and network history through one bounded log.</summary>
public sealed class BrowserPageEventLogTests
{
    [Fact]
    public void Console_entries_are_bounded_truncated_and_default_to_log()
    {
        var log = new BrowserPageEventLog();
        log.AddConsole(string.Empty, new string('x', 2100));
        for (var index = 0; index < 205; index++) log.AddConsole("info", $"line {index}");

        var recent = log.RecentConsole(1000);
        Assert.Equal(200, recent.Count);
        Assert.Equal("line 5", recent[0].Text);
        Assert.Equal("line 204", recent[^1].Text);

        var single = new BrowserPageEventLog();
        single.AddConsole(string.Empty, new string('x', 2100));
        var entry = Assert.Single(single.RecentConsole(10));
        Assert.Equal("log", entry.Level);
        Assert.Equal(2000, entry.Text.Length);
    }

    [Fact]
    public void A_request_id_is_kept_once_and_its_status_set_after_eviction()
    {
        var log = new BrowserPageEventLog();
        for (var index = 0; index < 201; index++)
            log.RecordRequest($"r{index}", new BrowserNetworkEntry("GET", $"https://example.test/{index}", null, "document"));
        log.RecordRequest("r200", new BrowserNetworkEntry("POST", "https://example.test/replaced", null, "fetch"));
        log.RecordRequest(string.Empty, new BrowserNetworkEntry("GET", "ignored", null, "other"));

        Assert.False(log.TrySetStatus("r0", 200));
        Assert.True(log.TrySetStatus("r200", 204));

        var network = log.RecentNetwork(1000);
        Assert.Equal(200, network.Count);
        Assert.Equal("https://example.test/1", network[0].Url);
        Assert.Equal(new BrowserNetworkEntry("POST", "https://example.test/replaced", 204, "fetch"), network[^1]);
    }

    [Fact]
    public void Urls_are_bounded_and_opened_pages_are_taken_once()
    {
        Assert.Equal(2048, BrowserPageEventLog.BoundUrl(new string('u', 3000)).Length);

        var log = new BrowserPageEventLog();
        log.AddOpened(new BrowserPageHandle("t1", "s1"));
        Assert.Single(log.TakeOpened());
        Assert.Empty(log.TakeOpened());
    }
}
