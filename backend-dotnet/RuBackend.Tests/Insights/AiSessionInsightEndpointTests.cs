using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using RuAgent.Harness.Core;
using RuAgent.Harness.Core.Persistence;
using RuAgent.Harness.Core.Workspace;
using RuAgent.Harness.Persistence;
using RuAgent.Harness.Persistence.Workspace;
using RuAgent.Protocol.Harness;
using RuBackend.Business.Sessions;
using RuBackend.Harness.Insights;
using RuBackend.Providers;
using Xunit;

namespace RuBackend.Tests.Insights;

public sealed class AiSessionInsightEndpointTests
{
    [Fact]
    public async Task Opted_in_host_publishes_summary_to_activities_and_title_to_activate_over_http()
    {
        var generator = new FakeGenerator();
        using var factory = new BackendWebApplicationFactory(
            configureServices: services =>
            {
                services.RemoveAll<AiSessionInsightService>();
                services.AddSingleton<AiSessionInsightService>(provider =>
                    new AiSessionInsightService(
                        provider.GetRequiredService<AgentAiSummaryStore>(),
                        provider.GetRequiredService<ISessionStore>(),
                        provider.GetRequiredService<RuBackend.Harness.AgentActivitiesService>(),
                        generator,
                        provider.GetRequiredService<SqliteAgentRunProviderSelectionStore>(),
                        provider.GetRequiredService<RuBackend.Harness.AgentV1SubagentGuard>(),
                        provider.GetRequiredService<IHarnessEventStore>(),
                        provider.GetRequiredService<IIdGenerator>(),
                        logger: null));
            });
        using var client = factory.CreateAuthenticatedClient();

        // Global setting is on by default and saves/reads partial booleans; non-bool refused.
        var settings = await client.GetFromJsonAsync<JsonObject>("/settings");
        Assert.True(settings!["ai_titles_and_summaries_enabled"]!.GetValue<bool>());
        var saved = await client.PostAsJsonAsync("/settings", new { ai_titles_and_summaries_enabled = false });
        var savedBody = await saved.Content.ReadFromJsonAsync<JsonObject>();
        Assert.Equal("success", savedBody!["status"]!.GetValue<string>());
        Assert.False((await client.GetFromJsonAsync<JsonObject>("/settings"))!["ai_titles_and_summaries_enabled"]!.GetValue<bool>());
        await client.PostAsJsonAsync("/settings", new { ai_titles_and_summaries_enabled = true });

        var sessions = factory.Services.GetRequiredService<ISessionStore>();
        var sessionId = (await sessions.CreateForClientAsync("gui", default))!;
        Assert.True(await sessions.AppendAsync(sessionId, [new SessionMessage("user", "Hãy sửa lỗi cache phiên")], default));

        var options = factory.Services.GetRequiredService<HarnessSqliteOptions>();
        var store = factory.Services.GetRequiredService<IHarnessEventStore>();
        var workspace = new WorkspaceIdentity(
            new WorkspaceId("ws_" + new string('a', 32)), "volume-1", "root-1", new string('c', 64));
        await new SqliteWorkspaceStore(options).RegisterAsync(
            new WorkspaceRegistration(workspace, new WorkspaceRootCiphertext(new byte[12], new byte[] { 1 }, new byte[16])),
            new WorkspaceTrustRequest(new TrustRequestId("trust_" + new string('b', 32)), workspace,
                DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddMinutes(5)), default);

        var now = DateTimeOffset.UtcNow.AddMinutes(-2);
        var runId = new RunId("run_" + Guid.NewGuid().ToString("N"));
        var created = await store.TryCreateRunAsync(new NewAgentRun(
            new AgentRun(runId, new SessionId(sessionId), workspace.WorkspaceId,
                new HarnessRunStatus(HarnessRunState.Created), 0, 1, 1, 0, 0,
                AgentPermissionPreset.Standard, 1, new string('d', 64), now, now),
            [new HarnessEventIntent(new EventId("evt_" + Guid.NewGuid().ToString("N")), HarnessEventKind.RunStateChanged)],
            [], [], new RunCreationIdentity(new string('e', 64), new string('f', 64), 1)), default);
        Assert.Equal(CreateRunOutcome.Created, created.Outcome);

        var selections = factory.Services.GetRequiredService<SqliteAgentRunProviderSelectionStore>();
        await selections.PinAsync(runId, new AgentRunProviderSelection(
            "Custom", "custom", "chat_completions", "https://provider.invalid/v1", "model-a", null,
            "{\"_ru_ai_titles_v1\":true}", 8192), default);

        var current = (await store.GetRunAsync(runId, default))!;
        var ended = DateTimeOffset.UtcNow.AddMinutes(-1);
        var completed = new AgentRun(current.RunId, current.SessionId, current.WorkspaceId,
            new HarnessRunStatus(HarnessRunState.Completed), current.Version + 1, current.LastSequence + 1,
            current.BudgetWindow, current.ModelStepsInWindow, current.ToolCallsInWindow, current.Preset,
            current.PolicySnapshotVersion, current.PolicySnapshotSha256, current.CreatedAt, ended,
            terminalAt: ended, permissionProfileVersion: current.PermissionProfileVersion);
        var committed = await store.CommitAsync(new HarnessCommit(runId, current.Version, completed,
            [new HarnessEventIntent(new EventId("evt_" + Guid.NewGuid().ToString("N")), HarnessEventKind.RunStateChanged)], [], []), default);
        Assert.Equal(HarnessCommitOutcome.Committed, committed.Outcome);

        // Enqueue through the DI-resolved singleton; its hosted loop (started by Host) drains it.
        await factory.Services.GetRequiredService<AiSessionInsightService>()
            .ScheduleRunCompletedAsync(completed, default);

        using var summaryDoc = await WaitForJsonAsync(
            async () => await client.GetAsync($"/agent/v1/runs/{runId.Value}/activities?summary_only=1"),
            root => root.GetProperty("activity_summary_status").ValueKind == JsonValueKind.String
                && root.GetProperty("activity_summary_status").GetString() == "succeeded");
        Assert.Equal("Tóm tắt lượt tự nhiên", summaryDoc.RootElement.GetProperty("activity_summary").GetString());

        using var replay = await client.GetAsync($"/agent/v1/runs/{runId.Value}/activities");
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        using var replayDoc = JsonDocument.Parse(await replay.Content.ReadAsStringAsync());
        Assert.Equal("Tóm tắt lượt tự nhiên", replayDoc.RootElement.GetProperty("activity_summary").GetString());
        Assert.Equal("succeeded", replayDoc.RootElement.GetProperty("activity_summary_status").GetString());
        Assert.True(replayDoc.RootElement.TryGetProperty("activities", out var rows) && rows.ValueKind == JsonValueKind.Array);

        using var activate = await client.PostAsync($"/sessions/{sessionId}/activate", content: null);
        using var activateDoc = JsonDocument.Parse(await activate.Content.ReadAsStringAsync());
        Assert.Equal("Tên chat từ AI", activateDoc.RootElement.GetProperty("session").GetProperty("title").GetString());
        Assert.Equal("ai", activateDoc.RootElement.GetProperty("session").GetProperty("title_source").GetString());
    }

    private static async Task<JsonDocument> WaitForJsonAsync(Func<Task<HttpResponseMessage>> send, Func<JsonElement, bool> ready)
    {
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (DateTime.UtcNow < deadline)
        {
            using var response = await send();
            var text = await response.Content.ReadAsStringAsync();
            if (response.IsSuccessStatusCode)
            {
                var doc = JsonDocument.Parse(text);
                if (ready(doc.RootElement)) return doc;
                doc.Dispose();
            }

            await Task.Delay(50);
        }

        throw new Xunit.Sdk.XunitException("Expected JSON condition not met in time.");
    }

    private sealed class FakeGenerator : ISessionInsightGenerator
    {
        public Task<SessionInsightCallResult> GenerateTitleAsync(AgentRun run, string userRequest, string outcome, CancellationToken cancellationToken) =>
            Task.FromResult(new SessionInsightCallResult("Tên chat từ AI", new ModelUsage(20, 5, 25, null, null, "model-a", true), null, "model-a"));

        public Task<SessionInsightCallResult> GenerateTurnSummaryAsync(AgentRun run, string userRequest, string activityDigest, string replyExcerpt, CancellationToken cancellationToken) =>
            Task.FromResult(new SessionInsightCallResult("Tóm tắt lượt tự nhiên", new ModelUsage(40, 8, 48, null, null, "model-a", true), null, "model-a"));
    }
}
