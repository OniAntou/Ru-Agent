using System.Text.Json;
using Xunit;

namespace RuAgent.Cli.Tests;

public sealed class CliEmptySessionSweeperTests
{
    private static readonly DateTimeOffset StartedAt = DateTimeOffset.Parse("2026-12-24T18:00:00+00:00");
    private static readonly string Older = "2026-12-24T17:40:00+00:00";
    private static readonly string Newer = "2026-12-24T18:01:00+00:00";

    [Fact]
    public void SelectsOnlyOldEmptyCliSessionsWithoutActivityOrParent()
    {
        using var doc = JsonDocument.Parse($$"""
        {
          "status": "ok",
          "sessions": [
            {{Row("cli_empty", "cli", 0, Older)}},
            {{Row("gui_empty", "gui", 0, Older)}},
            {{Row("cli_started", "cli", 1, Older)}},
            {{Row("cli_running", "cli", 0, Older, running: true)}},
            {{Row("cli_waiting", "cli", 0, Older, wait: "approval")}},
            {{Row("cli_activity", "cli", 0, Older, activity: Older)}},
            {{Row("cli_fork", "cli", 0, Older, parent: "cli_started")}},
            {{Row("cli_just_created", "cli", 0, Newer)}},
            {{Row("cli_explicitly_opened", "cli", 0, Older)}},
            {{Row("cli_empty_dup", "cli", 0, Older)}}
          ]
        }
        """);

        Assert.Equal(["cli_empty", "cli_empty_dup"],
            CliEmptySessionSweeper.Select(doc.RootElement, StartedAt, "cli_explicitly_opened"));
    }

    [Fact]
    public void ToleratesMissingOrMalformedSessionList()
    {
        using var empty = JsonDocument.Parse("""{"status":"ok"}""");
        Assert.Empty(CliEmptySessionSweeper.Select(empty.RootElement, StartedAt, null));

        using var malformed = JsonDocument.Parse("""{"status":"ok","sessions":[1,null,{"id":"bad id"}]}""");
        Assert.Empty(CliEmptySessionSweeper.Select(malformed.RootElement, StartedAt, null));
    }

    private static string Row(
        string id,
        string source,
        int messages,
        string createdAt,
        bool running = false,
        string? wait = null,
        string? activity = null,
        string? parent = null) =>
        $"{{\"id\":\"{id}\",\"client_source\":\"{source}\",\"message_count\":{messages}," +
        $"\"created_at\":\"{createdAt}\",\"is_agent_running\":{(running ? "true" : "false")}" +
        $"{(wait is null ? "" : $",\"agent_wait\":\"{wait}\"")}" +
        $"{(activity is null ? "" : $",\"last_agent_activity_at\":\"{activity}\"")}" +
        $"{(parent is null ? "" : $",\"parent_session_id\":\"{parent}\"")}}}";
}
