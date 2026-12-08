using Xunit;

namespace RuAgent.Cli.Tests;

public sealed class TerminalBellTests
{
    [Theory]
    [InlineData(false, true, null, true)]
    [InlineData(false, true, "0", false)]
    [InlineData(true, true, null, false)]
    [InlineData(false, false, null, false)]
    public void The_bell_rings_only_for_a_person_at_a_terminal(bool json, bool interactive, string? setting, bool expected) =>
        Assert.Equal(expected, TerminalBell.Enabled(json, interactive, setting));
}
