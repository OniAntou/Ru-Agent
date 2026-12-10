using System.Text.Json;
using System.Text.Json.Nodes;

namespace RuBackend.Business.Activity;

public sealed partial class ActivityLogStore
{
    private static ActivityEvent? ParseEvent(string line)
    {
        if (string.IsNullOrWhiteSpace(line))
        {
            return null;
        }

        try
        {
            if (JsonNode.Parse(line) is not JsonObject root ||
                !TryReadNumber(root["ts"], out var timestamp) ||
                !TryReadString(root["iso"], out var iso) ||
                !TryReadString(root["type"], out var type))
            {
                return null;
            }

            string? eventId = null;
            if (root["event_id"] is JsonValue eventIdValue &&
                eventIdValue.TryGetValue<string>(out var parsedEventId))
            {
                eventId = parsedEventId;
            }

            string? sessionId = null;
            if (root["session_id"] is JsonValue sessionValue &&
                sessionValue.TryGetValue<string>(out var parsedSession))
            {
                sessionId = parsedSession;
            }

            var data = root["data"] is JsonObject dataObject
                ? dataObject
                : [];

            return new ActivityEvent(eventId, timestamp, iso, type, sessionId, data);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static bool TryReadString(JsonNode? node, out string value)
    {
        if (node is JsonValue jsonValue && jsonValue.TryGetValue<string>(out var parsed))
        {
            value = parsed;
            return true;
        }

        value = string.Empty;
        return false;
    }

    private static bool TryReadNumber(JsonNode? node, out double value)
    {
        if (node is JsonValue jsonValue)
        {
            if (jsonValue.TryGetValue<int>(out var integer))
            {
                value = integer;
                return true;
            }

            if (jsonValue.TryGetValue<long>(out var longInteger))
            {
                value = longInteger;
                return true;
            }

            if (jsonValue.TryGetValue<double>(out value) && double.IsFinite(value))
            {
                return true;
            }
        }

        value = 0;
        return false;
    }
}
