using System.Net;
using System.Text;
using System.Text.Json;
using RuAgent.Cli;
using RuAgent.Client;
using Xunit;

namespace RuAgent.Cli.Tests;

public sealed class ChatSessionWorkflowTests
{
    private const string CurrentSession = "sess_current";
    private const string NewSession = "sess_created";
    private static readonly string ActiveRun = "run_" + new string('b', 32);
    private static readonly string StaleApproval = "ap_" + new string('c', 32);
    private static readonly string PendingApproval = "ap_" + new string('d', 32);

    [Fact]
    public void SubmissionSnapshot_RejectsBackendOrModelChangedAfterAdmission()
    {
        var snapshot = ChatSubmissionSnapshot.Create(
            "accepted prompt", CurrentSession, "C:\\workspace", "standard", "OpenAI", "model-a", [], []);
        using var changed = JsonDocument.Parse("{\"backend\":\"OpenAI\",\"openai_model\":\"model-b\"}");
        using var unchanged = JsonDocument.Parse("{\"backend\":\"OpenAI\",\"openai_model\":\"model-a\"}");

        Assert.False(snapshot.MatchesSelection(changed.RootElement));
        Assert.True(snapshot.MatchesSelection(unchanged.RootElement));
    }

    [Fact]
    public void ResolveOpenWorkspace_AdoptsTheRecordedWorkspaceWhenItDiffers()
    {
        var foreign = Directory.CreateTempSubdirectory("ru-open-workspace").FullName;
        try
        {
            var (path, label) = ChatSessionWorkflow.ResolveOpenWorkspace(
                "C:\\current", "current", (foreign, "gallery"));

            Assert.Equal(Path.TrimEndingDirectorySeparator(foreign), path);
            Assert.Equal("gallery", label);
        }
        finally
        {
            Directory.Delete(foreign, recursive: true);
        }
    }

    [Fact]
    public void ResolveOpenWorkspace_KeepsTheTerminalWorkspaceWhenTheyMatch()
    {
        var current = Path.TrimEndingDirectorySeparator(Path.GetTempPath());
        var (path, label) = ChatSessionWorkflow.ResolveOpenWorkspace(
            current, "current-label", (current + Path.DirectorySeparatorChar, "recorded"));

        Assert.Equal(current, path);
        Assert.Equal("current-label", label);
    }

    [Fact]
    public void ResolveOpenWorkspace_FailsClosedWhenTheRecordedWorkspaceIsGone()
    {
        var missing = Path.Combine(Path.GetTempPath(), "ru-missing-" + Guid.NewGuid().ToString("N"));
        var error = Assert.Throws<InvalidOperationException>(() =>
            ChatSessionWorkflow.ResolveOpenWorkspace("C:\\current", "current", (missing, "gone")));

        Assert.StartsWith("session_workspace_missing", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ResolveOpenWorkspace_WithoutARecordedWorkspaceKeepsTheCurrentOne()
    {
        var (path, label) = ChatSessionWorkflow.ResolveOpenWorkspace("C:\\current", "current", null);

        Assert.Equal("C:\\current", path);
        Assert.Equal("current", label);
    }

    private static PublicHostSession Session()
    {
        var proc = System.Diagnostics.Process.GetCurrentProcess();
        var descriptor = new RuAgent.Protocol.Harness.RuntimeDescriptor(
            1,
            "http://127.0.0.1:8000/",
            "bearer-aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
            proc.Id,
            proc.StartTime.ToUniversalTime().ToString("O"),
            new string('a', 32),
            DateTimeOffset.UtcNow.ToString("O"));
        return PublicHostSession.FromDescriptor(descriptor);
    }

    private static HttpResponseMessage Json(string body, HttpStatusCode status = HttpStatusCode.OK) => new(status)
    {
        Content = new StringContent(body, Encoding.UTF8, "application/json"),
    };

    private sealed class FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) => Task.FromResult(respond(request));
    }

    [Fact]
    public async Task ChatAsync_SearchSessionsAndCreateNewSession_KeepSessionStateTransactional()
    {
        var requests = new List<(string Method, string Path)>();
        var output = new StringWriter();
        var errors = new StringWriter();
        var commands = new AgentCommands(
            Session(),
            new HttpClient(new FakeHandler(request =>
            {
                var path = request.RequestUri!.AbsolutePath;
                requests.Add((request.Method.Method, path));
                if (path.EndsWith("/settings", StringComparison.Ordinal))
                {
                    return Json("{\"status\":\"ok\"}");
                }

                if (request.Method == HttpMethod.Get && path == "/sessions")
                {
                    return Json(
                        "{\"status\":\"ok\",\"sessions\":[" +
                        "{\"id\":\"sess_match\",\"title\":\"Compiler cleanup\",\"message_count\":4}," +
                        "{\"id\":\"sess_other\",\"title\":\"Recipe notes\",\"message_count\":2}]}");
                }

                if (request.Method == HttpMethod.Post && path == "/sessions/new")
                {
                    return Json("{\"status\":\"ok\",\"session_id\":\"" + NewSession + "\"}");
                }

                if (request.Method == HttpMethod.Post && path == $"/sessions/{NewSession}/activate")
                {
                    return Json("{\"status\":\"ok\",\"session\":{\"id\":\"" + NewSession + "\",\"messages\":[]}}");
                }

                return Json("{}");
            })),
            output,
            errors,
            new StringReader("/sessions compiler\n/new\n/help\n/exit\n"));

        var exit = await commands.ChatAsync(
            new ChatCommand("C:\\workspace", CurrentSession, "standard", Json: true),
            CancellationToken.None);

        Assert.Equal(0, exit);
        Assert.Contains("Compiler cleanup", errors.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("Recipe notes", errors.ToString(), StringComparison.Ordinal);
        Assert.Contains(("POST", "/sessions/new"), requests);
    }

    [Fact]
    public async Task ChatAsync_ResumeMissingSession_LeavesCurrentSessionActive()
    {
        var output = new StringWriter();
        var errors = new StringWriter();
        var requests = new List<string>();
        var commands = new AgentCommands(
            Session(),
            new HttpClient(new FakeHandler(request =>
            {
                var path = request.RequestUri!.AbsolutePath;
                requests.Add(path);
                if (path.EndsWith("/settings", StringComparison.Ordinal))
                {
                    return Json("{\"status\":\"ok\"}");
                }

                if (path == "/sessions/sess_missing/activate")
                {
                    return Json("{\"status\":\"error\",\"message\":\"session not found\"}", HttpStatusCode.NotFound);
                }

                return Json("{}");
            })),
            output,
            errors,
            new StringReader("/sessions id:sess_missing\n/help\n/exit\n"));

        var exit = await commands.ChatAsync(
            new ChatCommand("C:\\workspace", CurrentSession, "standard", Json: true),
            CancellationToken.None);

        Assert.Equal(0, exit);
        Assert.Contains("could not load this session's history", errors.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("session_get_failed", errors.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("/sessions/sess_missing/rewind", requests, StringComparer.Ordinal);
    }

    [Fact]
    public async Task ChatAsync_SwitchSession_DoesNotCarryPriorSessionFollowableRun()
    {
        const string targetSession = "sess_target";
        var errors = new StringWriter();
        var requests = new List<string>();
        var commands = new AgentCommands(
            Session(),
            new HttpClient(new FakeHandler(request =>
            {
                var path = request.RequestUri!.PathAndQuery;
                requests.Add(path);
                if (path.EndsWith("/settings", StringComparison.Ordinal))
                {
                    return Json("{\"status\":\"ok\"}");
                }

                if (path == $"/agent/v1/sessions/{CurrentSession}/runs?limit=100")
                {
                    return Json("{\"items\":[{\"run_id\":\"" + ActiveRun + "\"}]}");
                }

                if (path == $"/agent/v1/sessions/{targetSession}/runs?limit=100")
                {
                    return Json("{\"items\":[]}");
                }

                if (path == $"/agent/v1/runs/{ActiveRun}")
                {
                    return Json(RunSummary("running", lastSequence: 0));
                }

                if (path == $"/sessions/{targetSession}/activate")
                {
                    return Json("{\"status\":\"ok\",\"session\":{\"id\":\"" + targetSession + "\",\"messages\":[]}}");
                }

                return Json("{}");
            })),
            new StringWriter(),
            errors,
            new StringReader($"/sessions id:{targetSession}\n/follow\n/exit\n"));

        var exit = await commands.ChatAsync(
            new ChatCommand("C:\\workspace", CurrentSession, "standard", Json: true),
            CancellationToken.None);

        Assert.Equal(0, exit);
        Assert.Contains($"/agent/v1/sessions/{targetSession}/runs?limit=100", requests);
        Assert.Equal(1, requests.Count(path => path == $"/agent/v1/runs/{ActiveRun}"));
        Assert.Contains("unknown command /follow", errors.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ChatAsync_ContinueWaitingApproval_ExposesOnlyLatestPendingApproval()
    {
        var output = new StringWriter();
        var errors = new StringWriter();
        var requests = new List<string>();
        var commands = new AgentCommands(
            Session(),
            new HttpClient(new FakeHandler(request =>
            {
                var path = request.RequestUri!.AbsolutePath;
                requests.Add(path);
                if (path.EndsWith("/settings", StringComparison.Ordinal))
                {
                    return Json("{\"status\":\"ok\"}");
                }

                if (path.StartsWith($"/agent/v1/sessions/{CurrentSession}/runs", StringComparison.Ordinal))
                    return Json("{\"items\":[{\"run_id\":\"" + ActiveRun + "\"}]}");

                if (path == $"/agent/v1/runs/{ActiveRun}")
                {
                    return Json(RunSummary("waiting_approval", lastSequence: 2050));
                }

                if (path == $"/agent/v1/runs/{ActiveRun}/events")
                {
                    var oldApproval = ApprovalEvent(2047, StaleApproval, "running", "old approval");
                    var resolved = "{\"protocol_version\":1,\"event_id\":\"evt_2048\",\"run_id\":\"" + ActiveRun +
                        "\",\"session_id\":\"" + CurrentSession + "\",\"sequence\":2048," +
                        "\"event_type\":\"run.state_changed\",\"occurred_at\":\"2026-10-04T00:00:01Z\"," +
                        "\"status\":\"running\",\"safe_summary\":\"approval_resolved\"}";
                    var pendingApproval = ApprovalEvent(2049, PendingApproval, "waiting_approval", "current approval");
                    var latestState = "{\"protocol_version\":1,\"event_id\":\"evt_2050\",\"run_id\":\"" + ActiveRun +
                        "\",\"session_id\":\"" + CurrentSession + "\",\"sequence\":2050," +
                        "\"event_type\":\"run.state_changed\",\"occurred_at\":\"2026-10-04T00:00:03Z\"," +
                        "\"status\":\"waiting_approval\",\"safe_summary\":\"approval remains pending\"}";
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent(
                            $"id: 2047\nevent: event\ndata: {oldApproval}\n\nid: 2048\nevent: event\ndata: {resolved}\n\nid: 2049\nevent: event\ndata: {pendingApproval}\n\nid: 2050\nevent: event\ndata: {latestState}\n\n",
                            Encoding.UTF8,
                            "text/event-stream"),
                    };
                }

                return Json("{}");
            })),
            output,
            errors,
            new StringReader("Continue\n/exit\n"));

        var exit = await commands.ChatAsync(
            new ChatCommand("C:\\workspace", CurrentSession, "standard", Json: true),
            CancellationToken.None);

        Assert.Equal(0, exit);
        Assert.Contains($"/agent/v1/runs/{ActiveRun}", requests);
        Assert.Contains($"/agent/v1/runs/{ActiveRun}/events", requests);
        Assert.DoesNotContain($"/agent/v1/runs/{ActiveRun}/approvals/{StaleApproval}", requests);
        Assert.Contains(PendingApproval, errors.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(StaleApproval, errors.ToString(), StringComparison.Ordinal);
    }

    private static string RunSummary(string status, long lastSequence, bool terminal = false) =>
        "{\"run_id\":\"" + ActiveRun + "\",\"session_id\":\"" + CurrentSession +
        "\",\"workspace_id\":\"workspace_1\",\"status\":\"" + status + "\"," +
        "\"history_wait_kind\":null,\"preset\":\"standard\",\"policy_snapshot_version\":1," +
        "\"policy_snapshot_sha256\":\"" + new string('a', 64) + "\",\"version\":1," +
        "\"last_sequence\":" + lastSequence + ",\"created_at\":\"2026-10-04T00:00:00Z\"," +
        "\"updated_at\":\"2026-10-04T00:00:00Z\",\"terminal_at\":" +
        (terminal ? "\"2026-10-04T00:00:01Z\"" : "null") + ",\"terminal_error_code\":null}";

    private static string ApprovalEvent(long sequence, string approvalId, string status, string summary) =>
        "{\"protocol_version\":1,\"event_id\":\"evt_" + sequence + "\",\"run_id\":\"" + ActiveRun +
        "\",\"session_id\":\"" + CurrentSession + "\",\"sequence\":" + sequence + "," +
        "\"event_type\":\"approval.requested\",\"occurred_at\":\"2026-10-04T00:00:00Z\"," +
        "\"status\":\"" + status + "\",\"safe_summary\":\"" + summary + "\",\"approval_id\":\"" + approvalId + "\"}";

    [Theory]
    [InlineData(30, "just now")]
    [InlineData(120, "2m ago")]
    [InlineData(7_200, "2h ago")]
    [InlineData(172_800, "2d ago")]
    public void Session_age_is_relative_and_compact(int secondsAgo, string expected)
    {
        var now = new DateTimeOffset(2026, 11, 18, 9, 0, 0, TimeSpan.Zero);
        Assert.Equal(expected, SessionRelativeTime.Format(now.AddSeconds(-secondsAgo), now));
    }

    [Fact]
    public void Session_card_searches_workspace_and_shows_a_relative_age()
    {
        var updated = DateTimeOffset.UtcNow.AddHours(-2).AddMinutes(-5);
        var updatedAt = updated.ToString("O");
        using var document = System.Text.Json.JsonDocument.Parse(
            $"{{\"sessions\":[{{\"id\":\"sess_one\",\"title\":\"Fix lock\",\"message_count\":4,\"workspace_label\":\"Repo Alpha\",\"updated_at\":\"{updatedAt}\"}}]}}");
        var choice = Assert.Single(ChatSessionWorkflow.Filter(document.RootElement, "repo alpha"));
        Assert.Equal("Repo Alpha", choice.WorkspaceLabel);
        Assert.NotNull(choice.UpdatedAt);
        Assert.Equal(updated, choice.UpdatedAt!.Value);
        var list = ChatSessionWorkflow.ToChoiceList([choice], null);
        Assert.Equal("Repo Alpha  2h", list.Items[0].Detail);
    }

    [Theory]
    [InlineData("2026-12-18T00:00:00+07:00", "Today")]
    [InlineData("2026-12-19T08:00:00+07:00", "Today")]
    [InlineData("2026-12-17T23:59:00+07:00", "Yesterday")]
    [InlineData("2026-12-16T17:30:00+00:00", "Yesterday")]
    [InlineData("2026-12-16T12:00:00+07:00", "Last 7 days")]
    [InlineData("2026-12-11T00:00:00+07:00", "Last 7 days")]
    [InlineData("2026-12-10T23:59:00+07:00", "Last 30 days")]
    [InlineData("2026-11-18T00:00:00+07:00", "Last 30 days")]
    [InlineData("2026-11-17T23:59:00+07:00", "Older")]
    [InlineData(null, "Older")]
    public void Session_date_group_follows_the_local_calendar_day(string? updated, string expected)
    {
        var zone = TimeZoneInfo.CreateCustomTimeZone("test+7", TimeSpan.FromHours(7), "test+7", "test+7");
        var now = DateTimeOffset.Parse("2026-12-18T00:10:00+07:00", System.Globalization.CultureInfo.InvariantCulture);
        DateTimeOffset? value = updated is null
            ? null
            : DateTimeOffset.Parse(updated, System.Globalization.CultureInfo.InvariantCulture);

        Assert.Equal(expected, SessionDateGroup.For(value, now, zone));
    }

    [Fact]
    public void Session_card_groups_newest_first_and_headings_are_not_entries()
    {
        var now = new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);
        ChatSessionChoice Session(string id, DateTimeOffset? updated) => new(id, id, 1, "repo", null, updated);

        var list = ChatSessionWorkflow.ToChoiceList(
            [Session("undated", null), Session("yesterday", now.AddDays(-1)), Session("older-today", now.AddHours(-3)), Session("new", now)],
            "yesterday", now, TimeZoneInfo.Utc);

        Assert.Equal(["new", "older-today", "yesterday", "undated"], list.Items.Select(item => item.Value));
        Assert.Equal(["Today", "Today", "Yesterday", "Older"], list.Items.Select(item => item.Group));
        Assert.Equal(2, list.Selected);
        Assert.True(list.TrySelectDigit('1'));
        Assert.Equal("new", list.Current.Value);

        foreach (var letter in "und") Assert.True(list.TryAppendFilter(letter));
        var match = Assert.Single(list.Items);
        Assert.Equal("Older", match.Group);
    }

    [Fact]
    public void Session_card_hides_the_scratch_folder_of_a_chat_without_a_project()
    {
        using var document = System.Text.Json.JsonDocument.Parse(
            "{\"sessions\":[{\"id\":\"sess_one\",\"title\":\"hello\",\"workspace_label\":\"sess_one\",\"workspace_kind\":\"scratch\"}]}");

        var list = ChatSessionWorkflow.ToChoiceList(ChatSessionWorkflow.Filter(document.RootElement, null), null);

        var item = Assert.Single(list.Items);
        Assert.Equal(string.Empty, item.Detail);
        Assert.Null(item.Keywords);
    }

    [Fact]
    public void SessionChoices_StripTerminalControlsAndIgnoreMalformedMessageCounts()
    {
        using var document = System.Text.Json.JsonDocument.Parse(
            "{\"sessions\":[{\"id\":\"sess_safe\",\"title\":\"\\u001b]0;title\\u0007 clean \\u001b[31mname\\u001b[0m\",\"message_count\":\"many\"}]}");

        var choices = ChatSessionWorkflow.Filter(document.RootElement, null);

        var choice = Assert.Single(choices);
        Assert.Equal("clean name", choice.Title);
        Assert.Equal(0, choice.MessageCount);
        Assert.DoesNotContain('\u001b', choice.Display);
        Assert.DoesNotContain('\u0007', choice.Display);
    }

    [Fact]
    public void SessionChoices_HideExplicitlyEmptySessionsAndUseEnglishDefaultTitle()
    {
        using var document = System.Text.Json.JsonDocument.Parse("""
        {"sessions":[
          {"id":"sess_empty_cli","title":"Cuộc trò chuyện mới","message_count":0},
          {"id":"sess_empty_gui","title":"New Session","message_count":0},
          {"id":"sess_legacy_populated","title":"Cuộc trò chuyện mới","message_count":2},
          {"id":"sess_started","title":"Hello em","message_count":4},
          {"id":"sess_unspecified_count","title":"Old format"}
        ]}
        """);

        var choices = ChatSessionWorkflow.Filter(document.RootElement, null, hideEmpty: true);

        Assert.Equal(["sess_legacy_populated", "sess_started", "sess_unspecified_count"],
            choices.Select(choice => choice.Id));
        Assert.Equal("New Session", choices[0].Title);
        Assert.DoesNotContain("Cuộc trò chuyện mới", string.Join('\n', choices.Select(choice => choice.Display)));

        var all = ChatSessionWorkflow.Filter(document.RootElement, null);
        Assert.Equal(5, all.Count);
        Assert.Equal("New Session", all[0].Title);
    }
}
