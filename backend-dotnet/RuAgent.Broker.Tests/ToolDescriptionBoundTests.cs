using System.Globalization;
using RuAgent.Broker.Programs;
using RuAgent.Broker.Tools.Files;
using RuAgent.Protocol;
using Xunit;

namespace RuAgent.Broker.Tests;

/// <summary>
/// The model-facing tool descriptions state the live adapter bounds. Protocol owns the prose and
/// cannot reference the Broker constants, so these assertions are the cross-layer drift guard: a
/// bound change that misses its description fails CI instead of leaving the model with a stale
/// limit it cannot reconcile with the tool's behavior.
/// </summary>
public sealed class ToolDescriptionBoundTests
{
    [Fact]
    public void Read_description_states_the_live_pdf_page_bound()
    {
        Assert.Contains(
            $"{FilePdfTextExtractor.MaxPagesPerRead} pages",
            Description("read"),
            StringComparison.Ordinal);
    }

    [Fact]
    public void Grep_description_states_the_live_scan_size_bound()
    {
        Assert.Contains(
            $"{FileToolLimits.MaxSearchFileSize / (1024 * 1024)} MiB",
            Description("grep"),
            StringComparison.Ordinal);
    }

    [Fact]
    public void Grep_schema_and_description_state_the_live_context_bound_and_output_modes()
    {
        var definition = AgentToolDefinitionCatalog.Find("grep", AgentToolDefinitionCatalog.CurrentVersion)!;
        var properties = definition.InputSchema["properties"]!.AsObject();

        Assert.Equal(0, properties["context_lines"]!["minimum"]!.GetValue<int>());
        Assert.Equal(FileToolLimits.MaxContextLines, properties["context_lines"]!["maximum"]!.GetValue<int>());
        Assert.Equal(["content", "files", "count"],
            properties["output_mode"]!["enum"]!.AsArray().Select(value => value!.GetValue<string>()));
        Assert.Contains("context_lines", definition.Description, StringComparison.Ordinal);
        Assert.Contains("output_mode=files", definition.Description, StringComparison.Ordinal);
        Assert.Contains("output_mode=count", definition.Description, StringComparison.Ordinal);
        Assert.Contains("partial=true", definition.Description, StringComparison.Ordinal);
    }

    [Fact]
    public void Run_code_description_states_the_live_program_bounds()
    {
        var description = Description("run_code");

        // The trailing words keep the assertion specific: the description also mentions
        // "64 KiB code", so a bare number for the call bound could match by accident.
        Assert.Contains($"{ProgramEvaluator.MaximumCalls} total nested calls", description, StringComparison.Ordinal);
        Assert.Contains($"{ProgramEvaluator.MaximumCodeBytes / 1024} KiB code", description, StringComparison.Ordinal);
        Assert.Contains(
            $"{ProgramEvaluator.MaximumValueBytes / (1024 * 1024)} MiB selected result",
            description,
            StringComparison.Ordinal);
    }

    [Fact]
    public void Read_file_description_states_the_live_snapshot_bound()
    {
        Assert.Contains(
            $"{FileToolLimits.MaxLineSnapshotBytes / (1024 * 1024)} MiB",
            Description("read_file"),
            StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("powershell")]
    [InlineData("run_process")]
    public void Terminal_descriptions_state_the_live_command_line_bound(string toolId)
    {
        Assert.Contains(
            TerminalLimits.MaxCommandLineChars.ToString("N0", CultureInfo.InvariantCulture),
            Description(toolId),
            StringComparison.Ordinal);
    }

    private static string Description(string toolId) =>
        AgentToolDefinitionCatalog.Get()
            .Single(definition => string.Equals(definition.ToolId, toolId, StringComparison.Ordinal))
            .Description;
}
