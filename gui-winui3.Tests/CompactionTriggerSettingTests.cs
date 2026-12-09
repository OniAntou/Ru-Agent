using RuApp.Services;
using Xunit;

namespace RuApp.Tests;

public sealed class CompactionTriggerSettingTests
{
    [Theory]
    [InlineData(400_000d, 400_000L)]
    [InlineData(32_000d, 32_000L)]
    [InlineData(100_000_000d, 100_000_000L)]
    [InlineData(399_999.6d, 400_000L)]
    public void A_number_in_range_is_a_trigger(double input, long expected) =>
        Assert.Equal(expected, CompactionTriggerSetting.FromInput(input));

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(31_999d)]
    [InlineData(0d)]
    [InlineData(-400_000d)]
    [InlineData(100_000_001d)]
    public void Empty_or_out_of_range_input_is_not_saved(double input) =>
        Assert.Null(CompactionTriggerSetting.FromInput(input));
}
