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

public sealed class AiSessionTitleEndpointTests
{
    [Fact]
    public async Task Opted_in_host_saves_title_setting_and_publishes_ai_title_to_activate_over_http()
    {
        var generator = new FakeGenerator();
        using var factory = new BackendWebApplicationFactory(
            configureServices: services =>
            {
                services.RemoveAll<AiSessionTitleService>();
                services.AddSingleton<AiSessionTitleService>(provider =>
                    new AiSessionTitleService(
                        provider.GetRequiredService<AgentAiTitleStore>(),
                        provider.GetRequiredService<ISessionStore>(),
                        generator,
                        provider.GetRequiredService<SqliteAgentRunProviderSelectionStore>(),
                        provider.GetRequiredService<RuBackend.Harness.AgentV1SubagentGuard>(),
                        provider.GetRequiredService<IHarnessEventStore>(),
                        provider.GetRequiredService<IIdGenerator>(),
                        logger: null));
            });
        using var client = factory.CreateAuthenticatedClient();

        // Global setting is on by default and saves/reads partial booleans; legacy field is dropped.
        var settings = await client.GetFromJsonAsync<JsonObject>("/settings");
        Assert.True(settings!["ai_session_titles_enabled"]!.GetValue<bool>());
        Assert.False(settings.ContainsKey("ai_titles_and_summaries_enabled"));
        var saved = await client.PostAsJsonAsync("/settings", new { ai_session_titles_enabled = false });
        var savedBody = await saved.Content.ReadFromJsonAsync<JsonObject>();
        Assert.Equal("success", savedBody!["status"]!.GetValue<string>());
        var afterSave = await client.GetFromJsonAsync<JsonObject>("/settings");
        Assert.False(afterSave!["ai_session_titles_enabled"]!.GetValue<bool>());
        Assert.False(afterSave.ContainsKey("ai_titles_and_summaries_enabled"));
        await client.PostAsJsonAsync("/settings", new { ai_session_titles_enabled = true });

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
        await factory.Services.GetRequiredService<AiSessionTitleService>()
            .ScheduleRunCompletedAsync(completed, default);

        using var activateDoc = await WaitForJsonAsync(
            async () => await client.PostAsync($"/sessions/{sessionId}/activate", content: null),
            root => root.GetProperty("session").GetProperty("title_source").GetString() == "ai");
        Assert.Equal("Tên chat từ AI", activateDoc.RootElement.GetProperty("session").GetProperty("title").GetString());

        // Run activity responses stay activity-only after removing AI turn summaries.
        using var activities = await client.GetAsync($"/agent/v1/runs/{runId.Value}/activities");
        Assert.Equal(HttpStatusCode.OK, activities.StatusCode);
        using var activitiesDoc = JsonDocument.Parse(await activities.Content.ReadAsStringAsync());
        Assert.False(activitiesDoc.RootElement.TryGetProperty("activity_summary", out _));
        Assert.False(activitiesDoc.RootElement.TryGetProperty("activity_summary_status", out _));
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

    private sealed class FakeGenerator : ISessionTitleGenerator
    {
        public Task<SessionTitleCallResult> GenerateTitleAsync(AgentRun run, string userRequest, string outcome, CancellationToken cancellationToken) =>
            Task.FromResult(new SessionTitleCallResult("Tên chat từ AI", new ModelUsage(20, 5, 25, null, null, "model-a", true), null, "model-a"));
    }
}
