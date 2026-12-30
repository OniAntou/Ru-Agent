using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using RuAgent.Protocol;
using RuAgent.Runtime.Adapters.Models;
using Xunit;

namespace RuAgent.Runtime.Adapters.Tests;

/// <summary>
/// The schema promises a single text field up to <see cref="AgentToolArgumentLimits.MaximumContentChars"/>,
/// which is the whole-call argument byte bound less its envelope, so ordinary ASCII text at the
/// schema limit fits the provider argument transport. The whole-call encoded byte bound stays
/// authoritative: a call whose JSON escaping pushes it over 1 MiB, or an edit batch whose fields
/// individually fit the schema but together exceed the transport, fails by name.
/// </summary>
public sealed class ToolArgumentBoundTests
{
    [Fact]
    public void A_large_ascii_write_well_above_the_old_sixth_budget_assembles()
    {
        var content = new string('a', 900_000);
        Assert.True(content.Length <= AgentToolArgumentLimits.MaximumContentChars);
        var arguments = WriteFileArguments(content, JavaScriptEncoder.Default);
        Assert.True(
            Encoding.UTF8.GetByteCount(arguments) <= AgentToolArgumentLimits.MaximumArgumentBytes,
            "a large ASCII write must fit the tool-call argument bound");
        var assembly = new ChatToolCallAssembly();
        assembly.Append(0, "call_ascii", "write_file", arguments);
        Assert.Equal("write_file", Assert.Single(assembly.Complete()).ToolName);
    }

    [Fact]
    public void The_largest_schema_valid_ascii_text_field_assembles()
    {
        var arguments = WriteFileArguments(
            new string('a', AgentToolArgumentLimits.MaximumContentChars), JavaScriptEncoder.Default);
        Assert.True(Encoding.UTF8.GetByteCount(arguments) <= AgentToolArgumentLimits.MaximumArgumentBytes);
        var assembly = new ChatToolCallAssembly();
        assembly.Append(0, "call_max_ascii", "write_file", arguments);
        Assert.Single(assembly.Complete());
    }

    [Fact]
    public void Escaped_text_at_the_schema_cap_fails_the_whole_call_byte_bound_by_name()
    {
        // Default JSON escaping writes each CJK character as \uXXXX: six bytes per character.
        // The schema cap no longer promises the worst case fits; the encoded 1 MiB bound
        // rejects it in the assembler as the model-repairable overrun code, so the model
        // receives the split/shorten guidance instead of a stream failure.
        var arguments = WriteFileArguments(
            new string('\u4e2d', AgentToolArgumentLimits.MaximumContentChars), JavaScriptEncoder.Default);
        Assert.True(Encoding.UTF8.GetByteCount(arguments) > AgentToolArgumentLimits.MaximumArgumentBytes);
        var error = Assert.Throws<ModelProviderException>(() =>
        {
            var assembly = new ChatToolCallAssembly();
            assembly.Append(0, "call_escaped", "write_file", arguments);
        });
        Assert.Equal(ModelProviderException.ToolArgumentsTooLargeCode, error.Code);
        Assert.False(error.Retryable);
    }

    [Fact]
    public void Raw_utf8_text_that_stays_under_the_bound_assembles()
    {
        // A provider that streams raw UTF-8 emits three bytes per CJK character, so this
        // schema-valid field is under the encoded byte bound even though heavier escaping
        // of the same text is not.
        var arguments = WriteFileArguments(
            new string('\u4e2d', 200_000), JavaScriptEncoder.UnsafeRelaxedJsonEscaping);
        Assert.True(Encoding.UTF8.GetByteCount(arguments) <= AgentToolArgumentLimits.MaximumArgumentBytes);
        var assembly = new ChatToolCallAssembly();
        assembly.Append(0, "call_raw", "write_file", arguments);
        Assert.Single(assembly.Complete());
    }

    [Fact]
    public void An_edit_batch_whose_fields_fit_but_together_exceed_the_byte_bound_fails_by_name()
    {
        var text = new string('a', 600_000);
        Assert.True(text.Length <= AgentToolArgumentLimits.MaximumContentChars);
        var arguments = JsonSerializer.Serialize(
            new { path = "file.txt", edits = new[] { new { old_string = text, new_string = text } } },
            new JsonSerializerOptions { Encoder = JavaScriptEncoder.Default });
        Assert.True(Encoding.UTF8.GetByteCount(arguments) > AgentToolArgumentLimits.MaximumArgumentBytes);
        var error = Assert.Throws<ModelProviderException>(() =>
        {
            var assembly = new ChatToolCallAssembly();
            assembly.Append(0, "call_batch", "edit_file", arguments);
        });
        Assert.Equal(ModelProviderException.ToolArgumentsTooLargeCode, error.Code);
        Assert.False(error.Retryable);
    }

    [Fact]
    public void A_call_over_the_argument_byte_bound_fails_by_name()
    {
        var arguments = WriteFileArguments(
            new string('a', AgentToolArgumentLimits.MaximumArgumentBytes), JavaScriptEncoder.Default);
        var error = Assert.Throws<ModelProviderException>(() =>
        {
            var assembly = new ChatToolCallAssembly();
            assembly.Append(0, "call_too_large", "write_file", arguments);
        });
        Assert.Equal(ModelProviderException.ToolArgumentsTooLargeCode, error.Code);
        Assert.False(error.Retryable);
    }

    [Fact]
    public void A_single_fragment_over_the_argument_bound_is_a_model_repairable_overrun()
    {
        // The unindexed chat path (and any direct caller) bounds one fragment at the same
        // 1 MiB; going over is the named model-repairable provider code, not an ArgumentException
        // the adapter would have to relabel as malformed_payload.
        var error = Assert.Throws<ModelProviderException>(() =>
            new ModelToolFragment("call-big", "write_file",
                new string('a', AgentToolArgumentLimits.MaximumArgumentBytes + 1)));
        Assert.Equal(ModelProviderException.ToolArgumentsTooLargeCode, error.Code);
        Assert.False(error.Retryable);
    }

    private static string WriteFileArguments(string content, JavaScriptEncoder encoder) =>
        JsonSerializer.Serialize(new { path = "file.txt", content }, new JsonSerializerOptions { Encoder = encoder });
}
