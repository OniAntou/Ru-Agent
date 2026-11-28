using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using RuAgent.Protocol;
using RuAgent.Runtime.Adapters.Models;
using Xunit;

namespace RuAgent.Runtime.Adapters.Tests;

/// <summary>
/// The schema promises the model only what the provider argument transport can deliver.
/// A text field at <see cref="AgentToolArgumentLimits.MaximumContentChars"/> must assemble
/// even when JSON escaping turns every character into six bytes, and a call over the
/// whole-call byte bound must fail by name instead of being accepted and failing later.
/// </summary>
public sealed class ToolArgumentBoundTests
{
    [Fact]
    public void The_largest_schema_valid_escaped_text_field_assembles()
    {
        // Default JSON escaping writes each CJK character as \uXXXX: six bytes per character.
        var arguments = WriteFileArguments(
            new string('\u4e2d', AgentToolArgumentLimits.MaximumContentChars), JavaScriptEncoder.Default);
        Assert.True(
            Encoding.UTF8.GetByteCount(arguments) <= AgentToolArgumentLimits.MaximumArgumentBytes,
            "a maximal escaped text field must fit the tool-call argument bound");
        var assembly = new ChatToolCallAssembly();
        assembly.Append(0, "call_escaped", "write_file", arguments);
        Assert.Equal("write_file", Assert.Single(assembly.Complete()).ToolName);
    }

    [Fact]
    public void The_largest_schema_valid_raw_utf8_text_field_assembles()
    {
        // A provider that streams raw UTF-8 emits three bytes per CJK character.
        var arguments = WriteFileArguments(
            new string('\u4e2d', AgentToolArgumentLimits.MaximumContentChars), JavaScriptEncoder.UnsafeRelaxedJsonEscaping);
        Assert.True(Encoding.UTF8.GetByteCount(arguments) <= AgentToolArgumentLimits.MaximumArgumentBytes);
        var assembly = new ChatToolCallAssembly();
        assembly.Append(0, "call_raw", "write_file", arguments);
        Assert.Single(assembly.Complete());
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
        Assert.Equal("malformed_payload", error.Code);
        Assert.False(error.Retryable);
    }

    private static string WriteFileArguments(string content, JavaScriptEncoder encoder) =>
        JsonSerializer.Serialize(new { path = "file.txt", content }, new JsonSerializerOptions { Encoder = encoder });
}
