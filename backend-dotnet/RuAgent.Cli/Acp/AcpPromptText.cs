using System.Text;
using System.Text.Json;

namespace RuAgent.Cli.Acp;

/// <summary>
/// A <c>session/prompt</c> as the run's prompt text: text blocks in order, a resource link as a
/// bracketed reference the model may open with its own tools. Images, audio and embedded
/// resources are not advertised and are refused, never dropped.
/// </summary>
internal static class AcpPromptText
{
    public static string Build(JsonElement parameters)
    {
        if (!parameters.TryGetProperty("prompt", out var blocks) || blocks.ValueKind != JsonValueKind.Array)
            throw new AcpException(AcpProtocol.InvalidParams, "invalid_prompt", "prompt must be an array of content blocks.");
        var text = new StringBuilder();
        foreach (var block in blocks.EnumerateArray())
        {
            switch (AcpServer.Text(block, "type"))
            {
                case "text":
                    text.Append(AcpServer.Text(block, "text") ?? string.Empty);
                    break;
                case "resource_link" when AcpServer.Text(block, "uri") is { Length: > 0 } uri:
                    var name = AcpServer.Text(block, "name");
                    text.Append($"[resource_link name={Flat(name ?? uri)} uri={Flat(uri)}]");
                    break;
                default:
                    throw new AcpException(AcpProtocol.InvalidParams, "prompt_content_unsupported",
                        "Only text and resource_link prompt blocks are supported.");
            }
        }
        var prompt = text.ToString();
        if (string.IsNullOrWhiteSpace(prompt))
            throw new AcpException(AcpProtocol.InvalidParams, "prompt_empty", "The prompt has no text.");
        if (prompt.Length > AgentCliParser.MaxPromptLength)
            throw new AcpException(AcpProtocol.InvalidParams, "prompt_too_long", "The prompt exceeds the run prompt limit.");
        return prompt;
    }

    private static string Flat(string value) =>
        new(value.Select(c => char.IsControl(c) || c is '[' or ']' ? ' ' : c).ToArray());
}
