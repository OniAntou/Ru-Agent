using RuAgent.Protocol;
using RuAgent.Protocol.Harness;
using Xunit;

namespace RuAgent.Protocol.Tests;

/// <summary>
/// Cross-bound invariants for the model-visible tool contract. The tool argument
/// transport bound, the prompt/steer byte bounds and the command-line bound are shared
/// by several layers, so these tests pin the relationships that make each advertised
/// capability actually deliverable instead of only documented.
/// </summary>
public sealed class ContractBoundsTests
{
    [Theory]
    [InlineData("write_file", "content")]
    [InlineData("apply_patch", "patch")]
    [InlineData("edit_file", "old_string")]
    [InlineData("edit_file", "new_string")]
    public void Text_argument_schemas_state_the_transport_bound(string toolId, string field)
    {
        var definition = Assert.Single(AgentToolDefinitionCatalog.Get(), item => item.ToolId == toolId);
        // edit_file nests the text fields under edits[].items.properties.
        var properties = definition.InputSchema["properties"]!;
        var property = toolId == "edit_file"
            ? properties["edits"]!["items"]!["properties"]![field]!
            : properties[field]!;
        Assert.Equal(AgentToolArgumentLimits.MaximumContentChars, property["maxLength"]!.GetValue<int>());
    }

    [Fact]
    public void Schema_bound_and_json_escaping_fit_the_whole_call_transport_bound()
    {
        // One character can reach six bytes in the provider's argument JSON (a control
        // character or non-ASCII emitted as \uXXXX), and the envelope still needs room.
        Assert.True(
            (6L * AgentToolArgumentLimits.MaximumContentChars) + AgentToolArgumentLimits.MaximumEnvelopeBytes
                <= AgentToolArgumentLimits.MaximumArgumentBytes,
            "a schema-valid text field could overflow the tool-call argument transport");
    }

    [Fact]
    public void Prompt_and_steer_byte_bounds_agree_on_the_stored_text()
    {
        Assert.Equal(AgentRunLimits.MaxPromptBytes, AgentSteerLimits.MaxBytes);
        Assert.Equal(AgentRunLimits.MaxPromptChars, AgentSteerLimits.MaxCharacters);
    }

    [Fact]
    public void Waiting_steer_bytes_stay_under_the_client_response_bound()
    {
        // The waiting list returns every pending steer's text whole; JSON escaping can turn
        // one character into at most six bytes. The client reader is 8 MiB.
        Assert.True(
            (6L * AgentSteerLimits.MaxPendingBytes) + (64 * 1024) < 8L * 1024 * 1024,
            "the waiting steer list can outgrow the client response bound");
        Assert.True(AgentSteerLimits.MaxPendingBytes >= AgentSteerLimits.MaxBytes,
            "one steer at the per-steer bound must fit the queue budget");
    }

    [Fact]
    public void Command_line_bound_stays_below_the_windows_create_process_limit()
    {
        // CreateProcessW documents 32,767 UTF-16 characters including the terminator.
        Assert.True(TerminalLimits.MaxCommandLineChars < 32_767);
        Assert.True(TerminalLimits.MaxCommandLineChars < TerminalLimits.MaxScriptChars + TerminalLimits.MaxExecutableChars,
            "the whole-line bound must bind before the per-field script/executable bounds");
        // A .cmd/.bat launch is re-parsed by cmd.exe, whose own command line ends at 8,191.
        Assert.True(TerminalLimits.MaxCmdCommandLineChars < 8_191);
        Assert.True(TerminalLimits.MaxCmdCommandLineChars < TerminalLimits.MaxCommandLineChars);
    }

    [Fact]
    public void Command_line_measurement_matches_the_quoting_create_process_uses()
    {
        const string executable = "tool.exe"; // quoted: "tool.exe" -> 10 chars
        Assert.Equal(10 + 1 + "plain".Length, SuspendedProcess.MeasureCommandLine(executable, ["plain"]));
        // A quoted argument embeds the escaped quote.
        Assert.Equal(10 + 1 + 6, SuspendedProcess.MeasureCommandLine(executable, ["a\"b"]));
        // A trailing backslash alone needs no quoting.
        Assert.Equal(10 + 1 + "dir\\".Length, SuspendedProcess.MeasureCommandLine(executable, ["dir\\"]));
        // Arguments are separated by one space each.
        Assert.Equal(
            10 + 1 + "plain".Length + 1 + 6,
            SuspendedProcess.MeasureCommandLine(executable, ["plain", "a\"b"]));
    }
}
