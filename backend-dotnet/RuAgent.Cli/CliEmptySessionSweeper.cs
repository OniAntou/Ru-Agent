using System.Globalization;
using System.Text.Json;

namespace RuAgent.Cli;

/// <summary>
/// Selects empty CLI-created sessions left behind by earlier chat processes so startup can
/// tidy them the same way the desktop app tidies its own abandoned New Chat drafts.
/// Only <c>client_source = "cli"</c> rows older than this process and with no messages,
/// run activity or parent are eligible; the Host still deletes a row only if it stayed empty.
/// </summary>
internal static class CliEmptySessionSweeper
{
    private const int MaxScannedSessions = 500;
    internal const int MaxCleanupsPerStartup = 32;

    internal static IReadOnlyList<string> Select(JsonElement root, DateTimeOffset startedAt, string? keepSessionId)
    {
        if (root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty("sessions", out var sessions)
            || sessions.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var ids = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var scanned = 0;
        foreach (var item in sessions.EnumerateArray())
        {
            if (scanned++ >= MaxScannedSessions) break;
            if (item.ValueKind != JsonValueKind.Object
                || !item.TryGetProperty("id", out var idElement)
                || idElement.ValueKind != JsonValueKind.String)
            {
                continue;
            }

            var id = idElement.GetString()?.Trim();
            if (id is null || !ChatSessionWorkflow.IsValidSessionId(id) || !seen.Add(id)) continue;
            if (string.Equals(id, keepSessionId, StringComparison.Ordinal)) continue;

            // GUI drafts belong to the desktop app's own sweep; only tidy sessions this client
            // created, and never a session that could have started work or come from a fork.
            if (!item.TryGetProperty("client_source", out var source)
                || source.ValueKind != JsonValueKind.String
                || !string.Equals(source.GetString(), "cli", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (item.TryGetProperty("message_count", out var count)
                && count.ValueKind == JsonValueKind.Number
                && count.TryGetInt32(out var messages)
                && messages != 0)
            {
                continue;
            }

            if (item.TryGetProperty("is_agent_running", out var running)
                && running.ValueKind == JsonValueKind.True)
            {
                continue;
            }

            if (HasText(item, "agent_wait") || HasText(item, "last_agent_activity_at") || HasText(item, "parent_session_id"))
            {
                continue;
            }

            if (!item.TryGetProperty("created_at", out var createdElement)
                || createdElement.ValueKind != JsonValueKind.String
                || !DateTimeOffset.TryParse(createdElement.GetString(), CultureInfo.InvariantCulture,
                    DateTimeStyles.RoundtripKind, out var createdAt)
                || createdAt >= startedAt)
            {
                continue;
            }

            ids.Add(id);
        }

        return ids;

        static bool HasText(JsonElement row, string field) =>
            row.TryGetProperty(field, out var value)
            && value.ValueKind == JsonValueKind.String
            && !string.IsNullOrWhiteSpace(value.GetString());
    }
}
