using System.Text;
using System.Text.Json;
using RuAgent.Protocol.Harness;

namespace RuAgent.Runtime.Model;

/// <summary>Partitions the already-serialized input, never infers categories from provider totals.</summary>
internal static class RequestContextEstimator
{
    internal const int ImageInputTokenAllowance = ContextTokenBreakdown.ImageTokenAllowance;

    internal static ContextTokenBreakdown? Measure(string body, long imageBase64Bytes = 0, int imageCount = 0) =>
        Measure(Encoding.UTF8.GetBytes(body), imageBase64Bytes, imageCount);

    /// <summary>
    /// Measures the prepared UTF-8 body without copying the JSON into strings per
    /// message. Token accounting is bytes/4, so the validator only needs raw token
    /// ranges; every section is partitioned directly from the original UTF-8 bytes.
    /// </summary>
    internal static ContextTokenBreakdown? Measure(ReadOnlyMemory<byte> utf8Body, long imageBase64Bytes = 0, int imageCount = 0)
    {
        if (imageBase64Bytes < 0 || imageCount < 0) return null;
        try { return MeasureCore(utf8Body, imageBase64Bytes, imageCount); }
        catch (JsonException) { return null; } // Observational metadata never invalidates an otherwise prepared request.
    }

    private static ContextTokenBreakdown? MeasureCore(ReadOnlyMemory<byte> body, long imageBase64Bytes, int imageCount)
    {
        var reader = new Utf8JsonReader(body.Span, new JsonReaderOptions
        {
            CommentHandling = JsonCommentHandling.Disallow,
            AllowTrailingCommas = false,
            MaxDepth = 64,
        });
        if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject) return null;

        long instructionsBytes = 0, systemBytes = 0, toolBytes = 0;
        ConversationParts messageParts = default, inputParts = default;
        var sawEnd = false;
        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndObject)
            {
                sawEnd = true;
                break;
            }

            if (reader.TokenType != JsonTokenType.PropertyName) return null;
            var name = reader.GetString();
            if (!reader.Read()) return null;
            switch (name)
            {
                case "instructions":
                    instructionsBytes = RawLength(ref reader);
                    break;
                case "system":
                    systemBytes = RawLength(ref reader);
                    break;
                case "tools":
                    if (reader.TokenType == JsonTokenType.StartArray)
                    {
                        var probe = reader;
                        var hasElements = probe.Read() && probe.TokenType != JsonTokenType.EndArray;
                        var length = RawLength(ref reader);
                        toolBytes = hasElements ? length : 0;
                    }
                    else
                    {
                        reader.Skip();
                        toolBytes = 0;
                    }

                    break;
                case "messages":
                    messageParts = MeasureConversation(ref reader, body.Span);
                    break;
                case "input":
                    inputParts = MeasureConversation(ref reader, body.Span);
                    break;
                default:
                    reader.Skip();
                    break;
            }
        }

        if (!sawEnd || reader.Read()) return null;
        var chosen = messageParts.Seen ? messageParts : inputParts;
        if (!chosen.Seen || !chosen.Valid) return null;
        systemBytes += instructionsBytes + chosen.SystemBytes;
        long messages = (Math.Max(0, chosen.MessageBytes - imageBase64Bytes) + 3) / 4
            + (long)imageCount * ImageInputTokenAllowance;
        long systemTokens = (systemBytes + 3) / 4, toolTokens = (toolBytes + 3) / 4;
        if (systemTokens + toolTokens + messages > int.MaxValue) return null;
        return new((int)systemTokens, (int)toolTokens, (int)messages);
    }

    private readonly record struct ConversationParts(bool Seen, bool Valid, long MessageBytes, long SystemBytes);

    private static ConversationParts MeasureConversation(ref Utf8JsonReader reader, ReadOnlySpan<byte> body)
    {
        if (reader.TokenType == JsonTokenType.String)
        {
            return new(true, true, RawLength(ref reader), 0);
        }

        if (reader.TokenType != JsonTokenType.StartArray)
        {
            reader.Skip();
            return new(true, false, 0, 0);
        }

        long messageBytes = 0, systemBytes = 0;
        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndArray) return new(true, true, messageBytes, systemBytes);
            var start = reader.TokenStartIndex;
            var isObject = reader.TokenType == JsonTokenType.StartObject;
            var length = RawLength(ref reader);
            if (isObject && IsSystemOrDeveloperRole(body.Slice(checked((int)start), checked((int)length))))
            {
                systemBytes += length;
            }
            else
            {
                messageBytes += length;
            }
        }

        return new(true, false, 0, 0);
    }

    private static long RawLength(ref Utf8JsonReader reader)
    {
        var start = reader.TokenStartIndex;
        if (reader.TokenType is JsonTokenType.StartObject or JsonTokenType.StartArray) reader.Skip();
        return reader.BytesConsumed - start;
    }

    private static bool IsSystemOrDeveloperRole(ReadOnlySpan<byte> objectBytes)
    {
        try
        {
            var reader = new Utf8JsonReader(objectBytes, new JsonReaderOptions
            {
                CommentHandling = JsonCommentHandling.Disallow,
                AllowTrailingCommas = false,
                MaxDepth = 64,
            });
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject) return false;
            var isSystem = false;
            var isDeveloper = false;
            while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
            {
                if (reader.TokenType != JsonTokenType.PropertyName) return false;
                var isRole = !reader.ValueIsEscaped && reader.ValueSpan.SequenceEqual("role"u8);
                if (!reader.Read()) return false;
                if (isRole)
                {
                    var isString = reader.TokenType == JsonTokenType.String && !reader.ValueIsEscaped;
                    isSystem = isString && reader.ValueSpan.SequenceEqual("system"u8);
                    isDeveloper = isString && reader.ValueSpan.SequenceEqual("developer"u8);
                }

                reader.Skip();
            }

            return isSystem || isDeveloper;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
