using RuApp.Controls;
using Xunit;

namespace RuApp.Tests;

public sealed class MarkdownListMarkerTests
{
    [Theory]
    [InlineData(false, 1, null, "\u2022  ")]
    [InlineData(false, 1, true, "\u2611  ")]
    [InlineData(false, 1, false, "\u2610  ")]
    [InlineData(true, 3, null, "3.  ")]
    [InlineData(true, 3, false, "3.  \u2610  ")]
    public void A_task_box_replaces_the_bullet_and_follows_a_number(
        bool ordered, int number, bool? taskChecked, string marker) =>
        Assert.Equal(marker, MarkdownBlock.ListMarker(ordered, number, taskChecked));
}
