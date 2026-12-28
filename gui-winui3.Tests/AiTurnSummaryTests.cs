using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using RuAgent.Client;
using RuAgent.Protocol.Harness;
using RuApp.Models;
using RuApp.Services;
using Xunit;

namespace RuApp.Tests;

public sealed class AiTurnSummaryTests
{
    private static AgentActivityItem Row(string id, AgentActivityState state = AgentActivityState.Completed, string safeCode = "succeeded") =>
        new(new AgentActivityModel(
            id, AgentActivityKind.Edit, state, "SessionStore.cs", null, null, null, null, null, null, null,
            safeCode, "Edit", null, null));

    private static ChatMessageItem SettledTurn(params AgentActivityItem[] rows)
    {
        var message = new ChatMessageItem
        {
            Role = "assistant",
            Content = "Đã xong.",
            CompactAgentActivity = true,
            SourceRunId = "run_a",
            AgentActivities = new ObservableCollection<AgentActivityItem>(rows),
            Timestamp = new DateTime(2026, 12, 29, 10, 0, 0),
        };
        message.SettleAt(message.Timestamp.AddSeconds(42));
        return message;
    }

    [Fact]
    public void Settled_turn_shows_ai_summary_with_duration_meta_and_deterministic_fallback()
    {
        var message = SettledTurn(Row("r1"));
        Assert.True(message.ShowProcessHeader);
        Assert.StartsWith("Worked for", message.ProcessHeader, StringComparison.Ordinal);
        Assert.Equal(string.Empty, message.ProcessMeta);

        var changed = new List<string?>();
        message.PropertyChanged += (_, args) => changed.Add(args.PropertyName);
        message.AiActivitySummary = "Đã gỡ bộ đếm run khỏi panel";

        Assert.Equal("Đã gỡ bộ đếm run khỏi panel", message.ProcessHeader);
        Assert.Equal("42s", message.ProcessMeta);
        Assert.Contains(nameof(ChatMessageItem.ProcessHeader), changed);
        Assert.Contains(nameof(ChatMessageItem.ProcessMeta), changed);

        message.IsStreaming = true;
        Assert.NotEqual("Đã gỡ bộ đếm run khỏi panel", message.ProcessHeader);
        message.IsStreaming = false;
        Assert.Equal("Đã gỡ bộ đếm run khỏi panel", message.ProcessHeader);
    }

    [Fact]
    public void Ai_summary_never_masks_failure_or_waiting_for_user_and_keeps_failed_count()
    {
        var withFailure = SettledTurn(Row("ok"), Row("bad", AgentActivityState.Failed, "tool_failed"));
        withFailure.AiActivitySummary = "Đã sửa phần lớn, còn một lệnh lỗi";
        Assert.Equal("Đã sửa phần lớn, còn một lệnh lỗi", withFailure.ProcessHeader);
        Assert.Contains("1 failed", withFailure.ProcessMeta, StringComparison.Ordinal);

        withFailure.IsError = true;
        Assert.NotEqual("Đã sửa phần lớn, còn một lệnh lỗi", withFailure.ProcessHeader);
        Assert.Contains("failed", withFailure.ProcessHeader, StringComparison.OrdinalIgnoreCase);
        withFailure.IsError = false;
        Assert.Equal("Đã sửa phần lớn, còn một lệnh lỗi", withFailure.ProcessHeader);

        var waiting = SettledTurn(Row("waiting", AgentActivityState.Waiting, "input_required"));
        waiting.AiActivitySummary = "Tóm tắt AI";
        Assert.True(waiting.ProcessIsWaiting);
        Assert.NotEqual("Tóm tắt AI", waiting.ProcessHeader);
    }

    [Fact]
    public void Replay_and_reconciler_attach_summary_by_run_identity()
    {
        var history = new[]
        {
            new SessionHistoryEntry("user", "Sửa cache", "run_a"),
            new SessionHistoryEntry("assistant", "Đã sửa cache.", "run_a"),
        };
        var replay = new SessionRunReplay("run_a", [Row("r1")], [], ActivitySummary: "Đã sửa luồng cache", ActivitySummaryStatus: "succeeded");
        var built = SessionTranscriptBuilder.Build(history, [replay], "session-a");
        var assistant = Assert.Single(built, item => item.Role == "assistant");
        Assert.Equal("Đã sửa luồng cache", assistant.AiActivitySummary);

        var list = new List<ChatMessageItem> { SettledTurn(Row("r1")) };
        TranscriptReconciler.Apply(list, [assistant]);
        Assert.Equal("Đã sửa luồng cache", Assert.Single(list).AiActivitySummary);
    }

    [Fact]
    public async Task Poller_retries_pending_until_summary_then_stops_and_never_applies_failed()
    {
        var attempts = 0;
        var applied = new List<string>();
        using var poller = new TurnActivitySummaryPoller(
            (runId, token) =>
            {
                var current = ++attempts;
                return Task.FromResult<ApiService.RunActivitySummarySnapshot?>(
                    current < 3 ? new(null, "pending") : new("Tóm tắt từ AI", "succeeded"));
            },
            (runId, text) => { lock (applied) applied.Add(text); },
            retryDelays: [TimeSpan.FromMilliseconds(15), TimeSpan.FromMilliseconds(15), TimeSpan.FromMilliseconds(15)]);

        poller.Track("run_1", () => true);
        poller.Track("run_1", () => true); // Second Track while active is a no-op.
        await WaitUntilAsync(() => { lock (applied) return applied.Count == 1; });
        Assert.Equal(3, attempts);
        Assert.Equal("Tóm tắt từ AI", Assert.Single(applied));

        var failedReads = 0;
        var failedApplied = 0;
        using var failedPoller = new TurnActivitySummaryPoller(
            (runId, token) => { failedReads++; return Task.FromResult<ApiService.RunActivitySummarySnapshot?>(new(null, "failed")); },
            (_, _) => failedApplied++,
            retryDelays: [TimeSpan.FromMilliseconds(5)]);
        failedPoller.Track("run_failed", () => true);
        await Task.Delay(60);
        Assert.Equal(1, failedReads);
        Assert.Equal(0, failedApplied);
    }

    [Fact]
    public async Task Poller_reset_or_stale_session_guard_drops_late_results()
    {
        var applied = 0;
        var calls = 0;
        using var poller = new TurnActivitySummaryPoller(
            (runId, token) => { calls++; return Task.FromResult<ApiService.RunActivitySummarySnapshot?>(new(null, "pending")); },
            (_, _) => Interlocked.Increment(ref applied),
            retryDelays: [TimeSpan.FromSeconds(30)]);
        var allow = true;
        poller.Track("run_stale", () => allow);
        await WaitUntilAsync(() => Volatile.Read(ref calls) >= 1);
        allow = false; // Simulates switching to another chat.
        poller.Reset();
        await Task.Delay(50);
        Assert.Equal(0, Volatile.Read(ref applied));
    }

    [Fact]
    public async Task ApiService_reads_replay_and_summary_only_fields_and_saves_partial_setting()
    {
        var handler = new RoutingHandler(request =>
        {
            var path = request.RequestUri!.PathAndQuery;
            if (path.Contains("summary_only=1", StringComparison.Ordinal))
                return Json("""{"activity_summary":"Tóm tắt AI","activity_summary_status":"succeeded"}""");
            if (path.Contains("/activities", StringComparison.Ordinal))
                return Json("""{"activities":[],"transcript":[],"has_more":false,"activity_summary":"Tóm tắt AI","activity_summary_status":"succeeded"}""");
            if (path.EndsWith("/settings", StringComparison.Ordinal) && request.Method == HttpMethod.Get)
                return Json("""{"ai_titles_and_summaries_enabled":false}""");
            if (path.EndsWith("/settings", StringComparison.Ordinal) && request.Method == HttpMethod.Post)
            {
                var body = request.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                using var doc = System.Text.Json.JsonDocument.Parse(body);
                var names = doc.RootElement.EnumerateObject().Select(p => p.Name).ToArray();
                Assert.Equal(["ai_titles_and_summaries_enabled"], names);
                return Json("""{"status":"success"}""");
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        using var api = new ApiService(new BackendSession(new Uri("http://127.0.0.1:59999/"), "synthetic"),
            handler, Path.Combine(Path.GetTempPath(), "ru-ai-summary-api-tests"));

        var replay = await api.ListRunActivitiesAsync("run_1", CancellationToken.None);
        Assert.NotNull(replay);
        Assert.Equal("Tóm tắt AI", replay!.ActivitySummary);
        Assert.Equal("succeeded", replay.ActivitySummaryStatus);

        var snapshot = await api.GetRunActivitySummaryAsync("run_1", CancellationToken.None);
        Assert.Equal(new ApiService.RunActivitySummarySnapshot("Tóm tắt AI", "succeeded"), snapshot);
        Assert.False(await api.GetAiTitlesAndSummariesEnabledAsync());
        Assert.True(await api.SaveAiTitlesAndSummariesEnabledAsync(true));
    }

    [Fact]
    public void Settings_card_and_chat_view_are_wired_to_header_and_poller()
    {
        var settingsXaml = GuiSource.Xml("Views", "SettingsView.xaml");
        var toggle = GuiSource.Require(settingsXaml, "AiTitlesAndSummariesToggle");
        Assert.Equal("OnAiTitlesAndSummariesToggled", GuiSource.AttributeValue(toggle, "Toggled"));
        Assert.Equal("{Binding ElementName=AiTitlesAndSummariesLabel}", GuiSource.AttributeValue(toggle, "LabeledBy"));

        string chatCode = GuiSource.ViewText("ChatView");
        Assert.Contains("TrackCompletedTurnActivitySummary",
            GuiSource.MethodBody(chatCode, "CompleteActiveAgentTurnAsync"), StringComparison.Ordinal);
        Assert.Contains("TrackTurnActivitySummariesFromReplay",
            GuiSource.MethodBody(chatCode, "OpenSessionAsync"), StringComparison.Ordinal);
    }

    private static HttpResponseMessage Json(string body) =>
        new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (DateTime.UtcNow < deadline)
        {
            if (condition()) return;
            await Task.Delay(20);
        }
        Assert.Fail("Condition not met.");
    }

    private sealed class RoutingHandler(Func<HttpRequestMessage, HttpResponseMessage> route) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(route(request));
    }
}
