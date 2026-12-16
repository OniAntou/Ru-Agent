using RuAgent.Cli;
using Xunit;

namespace RuAgent.Cli.Tests.Acp;

/// <summary>The spawn flags are the only source of an ACP server's preset and trust (ADR 0072).</summary>
public sealed class AcpParserTests
{
    [Fact]
    public void The_bare_command_runs_standard_without_trust()
    {
        var result = AgentCliParser.Parse(["agent", "acp"]);
        Assert.True(result.Success, result.ErrorCode);
        Assert.Equal(new AcpCommand("standard", TrustWorkspace: false, ConfirmFullAccess: false), result.Command);
    }

    [Fact]
    public void Flags_set_the_preset_and_trust()
    {
        var result = AgentCliParser.Parse(["agent", "acp", "--preset", "full_access", "--confirm-full-access", "--trust-workspace"]);
        Assert.True(result.Success, result.ErrorCode);
        Assert.Equal(new AcpCommand("full_access", TrustWorkspace: true, ConfirmFullAccess: true), result.Command);
    }

    [Theory]
    [InlineData("full_access_confirmation_required", "agent", "acp", "--preset", "full_access")]
    [InlineData("invalid_preset", "agent", "acp", "--preset", "yolo")]
    [InlineData("unknown_switch", "agent", "acp", "--json")]
    [InlineData("unknown_switch", "agent", "acp", "--preset")]
    public void Anything_else_is_refused(string code, params string[] args)
    {
        var result = AgentCliParser.Parse(args);
        Assert.False(result.Success);
        Assert.Equal(code, result.ErrorCode);
    }
}
