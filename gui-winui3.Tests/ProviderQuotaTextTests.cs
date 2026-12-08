using RuApp.Models;
using RuApp.Services;
using Xunit;

namespace RuApp.Tests;

public sealed class ProviderQuotaTextTests
{
    private static ProviderQuotaDto Quota(int? percent = null, DateTimeOffset? resetsAt = null) => new()
    {
        Backend = "models.dev:opencode-go",
        Meters = [new ProviderQuotaMeterDto { Label = "5-hour", Detail = "42% used", Percent = percent, ResetsAt = resetsAt }],
    };

    [Theory]
    [InlineData(null, QuotaLevel.Normal)]
    [InlineData(79, QuotaLevel.Normal)]
    [InlineData(80, QuotaLevel.Warning)]
    [InlineData(100, QuotaLevel.Reached)]
    public void A_meter_warns_near_its_limit_and_has_a_bar_only_when_it_has_a_size(int? percent, QuotaLevel level)
    {
        var row = Assert.Single(ProviderQuotaText.Rows(Quota(percent), DateTimeOffset.UnixEpoch));

        Assert.Equal((level, percent is not null, (double)(percent ?? 0)), (row.Level, row.HasPercent, row.Percent));
    }

    [Fact]
    public void A_later_read_of_the_same_figures_keeps_the_row()
    {
        var resetsAt = DateTimeOffset.UnixEpoch.AddHours(3);
        var first = Assert.Single(ProviderQuotaText.Rows(Quota(42, resetsAt), DateTimeOffset.UnixEpoch));
        var later = Assert.Single(ProviderQuotaText.Rows(Quota(42, resetsAt), DateTimeOffset.UnixEpoch.AddMinutes(1)));

        Assert.NotEqual(first.Reset, later.Reset);
        Assert.True(first.SameFigures(later));
        Assert.False(first.SameFigures(Assert.Single(ProviderQuotaText.Rows(Quota(43, resetsAt), DateTimeOffset.UnixEpoch))));
    }

    [Theory]
    [InlineData(30, "resets in 30 min")]
    [InlineData(192, "resets in 3 h 12 min")]
    [InlineData(60 * 72, "resets 12 Dec 09:00")]
    [InlineData(-5, "")]
    public void A_reset_time_reads_relative_within_a_day(int minutes, string expected)
    {
        var now = new DateTimeOffset(2026, 12, 9, 9, 0, 0, TimeSpan.FromHours(7));
        var row = Assert.Single(ProviderQuotaText.Rows(Quota(resetsAt: now.AddMinutes(minutes).ToUniversalTime()), now));

        Assert.Equal(expected, row.Reset);
    }
}
