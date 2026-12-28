using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;
using RuAgent.Client;
using RuAgent.Harness.Core;
using RuAgent.Harness.Core.Persistence;
using RuAgent.Harness.Core.Workspace;
using RuAgent.Harness.Persistence;
using RuAgent.Harness.Persistence.Workspace;
using RuAgent.Protocol.Harness;
using RuBackend.Business;
using RuBackend.Business.Sessions;
using RuBackend.Conversation;
using RuBackend.Harness;
using RuBackend.Harness.Insights;
using RuBackend.Providers;
using RuBackend.Tests.Harness;
using Xunit;

namespace RuBackend.Tests.Insights;

public sealed class AiSessionInsightServiceTests
{
    [Fact]
    public async Task Completed_pinned_run_gets_turn_summary_and_ai_title_once_and_bills_non_context_usage()
    {
        await using var fixture = await BackendHarnessTestFixture.CreateAsync();
        var sessions = SessionStoreFor(fixture);
        var sessionId = (await sessions.CreateAsync(default))!;
        await AppendTurnMessagesAsync(sessions, sessionId, "Fix session cache", "Đã sửa cache");
        var run = await SeedCompletedRunAsync(fixture, sessionId, pinned: true);

        var generator = new FakeGenerator();
        using var service = CreateService(fixture, sessions, generator);
        try
        {
            await service.StartAsync(default);
            await service.ScheduleRunCompletedAsync(run, default);
            await service.ScheduleRunCompletedAsync(run, default); // Duplicate notification never double-pays.

            await WaitUntilAsync(async () =>
                (await sessions.GetAsync(sessionId, default))?.TitleSource == "ai"
                && (await new AgentAiSummaryStore(fixture.Options).GetTurnSummaryAsync(run.RunId.Value, default))?.Text is not null);

            var session = (await sessions.GetAsync(sessionId, default))!;
            Assert.Equal("Tên tiếng Việt", session.Title);
            Assert.Equal("ai", session.TitleSource);
            var summary = await new AgentAiSummaryStore(fixture.Options).GetTurnSummaryAsync(run.RunId.Value, default);
            Assert.Equal(new TurnSummarySnapshot("Đã sửa cache của phiên", "succeeded"), summary);
            Assert.Equal(1, generator.TurnCalls);
            Assert.Equal(1, generator.TitleCalls);
            Assert.Contains("Fix session cache", generator.LastUserRequest, StringComparison.Ordinal);

            var events = await AllEventsAsync(fixture.EventStore, run.RunId);
            Assert.Equal(2, events.Count(evt => evt.Event.Kind == "model.usage_recorded"
                && evt.Event.SafeCode == AiTitlesAndSummariesPolicy.UsageSafeCode));
            Assert.Equal(0, events.Count(evt => evt.Event.Kind is "model.step_started" or "model.step_completed"));
            Assert.False(SessionUsageReplayPolicy.IsContextReading(AiTitlesAndSummariesPolicy.UsageSafeCode));
        }
        finally
        {
            await service.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task Later_turns_get_summaries_but_session_title_is_named_at_most_once()
    {
        await using var fixture = await BackendHarnessTestFixture.CreateAsync();
        var sessions = SessionStoreFor(fixture);
        var sessionId = (await sessions.CreateAsync(default))!;
        await AppendTurnMessagesAsync(sessions, sessionId, "Prompt one", "Reply one");
        var run1 = await SeedCompletedRunAsync(fixture, sessionId, pinned: true);
        var store = new AgentAiSummaryStore(fixture.Options);
        var generator = new FakeGenerator();
        using var service = CreateService(fixture, sessions, generator);
        try
        {
            await service.StartAsync(default);
            await service.ScheduleRunCompletedAsync(run1, default);
            await WaitUntilAsync(async () => (await sessions.GetAsync(sessionId, default))?.TitleSource == "ai");

            await AppendTurnMessagesAsync(sessions, sessionId, "Prompt two", "Reply two");
            var run2 = await SeedCompletedRunAsync(fixture, sessionId, pinned: true);
            await service.ScheduleRunCompletedAsync(run2, default);

            await WaitUntilAsync(async () =>
                (await store.GetTurnSummaryAsync(run2.RunId.Value, default))?.Status == "succeeded");
            Assert.Equal(2, generator.TurnCalls);
            Assert.Equal(1, generator.TitleCalls);
            Assert.Equal("Tên tiếng Việt", (await sessions.GetAsync(sessionId, default))!.Title);
        }
        finally
        {
            await service.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task Failed_unpinned_runs_and_disabled_generator_schedule_no_jobs()
    {
        await using var fixture = await BackendHarnessTestFixture.CreateAsync();
        var sessions = SessionStoreFor(fixture);
        var sessionId = (await sessions.CreateAsync(default))!;
        await AppendTurnMessagesAsync(sessions, sessionId, "Prompt", "Reply");

        var unpinned = await SeedCompletedRunAsync(fixture, sessionId, pinned: false);
        var store = new AgentAiSummaryStore(fixture.Options);
        var generator = new FakeGenerator();
        using var service = CreateService(fixture, sessions, generator);
        await service.ScheduleRunCompletedAsync(unpinned, default);
        Assert.Null(await store.GetTurnSummaryAsync(unpinned.RunId.Value, default));
        Assert.Equal(0, generator.TurnCalls);

        using var disabledService = CreateService(fixture, sessions, generator: null);
        await disabledService.ScheduleRunCompletedAsync(unpinned, default);
        Assert.Null(await store.GetTurnSummaryAsync(unpinned.RunId.Value, default));
    }

    [Fact]
    public async Task Model_failure_keeps_deterministic_title_records_usage_and_never_retries()
    {
        await using var fixture = await BackendHarnessTestFixture.CreateAsync();
        var sessions = SessionStoreFor(fixture);
        var sessionId = (await sessions.CreateAsync(default))!;
        await AppendTurnMessagesAsync(sessions, sessionId, "Prompt tiếng Việt", "Reply");
        var run = await SeedCompletedRunAsync(fixture, sessionId, pinned: true);
        var promptTitle = (await sessions.GetAsync(sessionId, default))!.Title;
        var store = new AgentAiSummaryStore(fixture.Options);
        var generator = new FakeGenerator { FailureCode = "ai_summary_provider_failed", FailText = true };
        using var service = CreateService(fixture, sessions, generator);
        try
        {
            await service.StartAsync(default);
            await service.ScheduleRunCompletedAsync(run, default);

            await WaitUntilAsync(async () =>
                (await store.GetTurnSummaryAsync(run.RunId.Value, default))?.Status == "failed");
            // Give the title job a moment in case it were still queued (it completes in the same drain).
            await WaitUntilAsync(async () => generator.TitleCalls >= 1);

            Assert.Equal(promptTitle, (await sessions.GetAsync(sessionId, default))!.Title);
            Assert.Equal("prompt", (await sessions.GetAsync(sessionId, default))!.TitleSource);
            var turn = await store.GetTurnSummaryAsync(run.RunId.Value, default);
            Assert.Null(turn!.Text);
            Assert.Equal("failed", turn.Status);
            Assert.Equal(1, generator.TurnCalls);
            Assert.Equal(1, generator.TitleCalls);
            Assert.Equal(2, (await AllEventsAsync(fixture.EventStore, run.RunId))
                .Count(evt => evt.Event.Kind == "model.usage_recorded" && evt.Event.SafeCode == "ai_summary_usage"));
        }
        finally
        {
            await service.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task Startup_recovery_never_resends_running_calls_and_keeps_recent_pending_once()
    {
        await using var fixture = await BackendHarnessTestFixture.CreateAsync();
        var sessions = SessionStoreFor(fixture);
        var sessionId = (await sessions.CreateAsync(default))!;
        var run = await SeedCompletedRunAsync(fixture, sessionId, pinned: true);
        var store = new AgentAiSummaryStore(fixture.Options);

        var inserted = await store.EnsureJobsForCompletedRunAsync(run.RunId.Value, sessionId, default);
        Assert.Equal(2, inserted.Count);
        var runningKey = inserted.Single(key => key.Kind == InsightJobKey.TurnKind);

        var options = fixture.Options;
        await using (var connection = await options.OpenConnectionAsync(default))
        {
            await using var command = connection.CreateCommand();
            command.CommandText = "UPDATE agent_ai_summaries SET status = 'running' WHERE subject_kind = 'turn';";
            await command.ExecuteNonQueryAsync();
        }

        var remaining = await store.RecoverOnStartupAsync(TimeSpan.FromMinutes(5), default);
        Assert.DoesNotContain(remaining, key => key.Kind == InsightJobKey.TurnKind);
        Assert.False(await store.TryClaimAsync(runningKey, default));
        var snapshot = await store.GetTurnSummaryAsync(run.RunId.Value, default);
        Assert.Equal("failed", snapshot!.Status);
        Assert.Null(snapshot.Text);
    }

    private static SessionStore SessionStoreFor(BackendHarnessTestFixture fixture) =>
        new(new DataPaths(
            Path.Combine(fixture.RootPath, "settings.json"),
            Path.Combine(fixture.RootPath, "sessions"),
            Path.Combine(fixture.RootPath, "activity.json")));

    private static async Task AppendTurnMessagesAsync(SessionStore store, string sessionId, string user, string reply)
    {
        Assert.True(await store.AppendAsync(sessionId,
            [new SessionMessage("user", user), new SessionMessage("ai", reply)], default));
    }

    private static async Task<AgentRun> SeedCompletedRunAsync(
        BackendHarnessTestFixture fixture, string sessionId, bool pinned)
    {
        var runId = new RunId("run_" + Guid.NewGuid().ToString("N"));
        var workspace = new WorkspaceIdentity(
            new WorkspaceId("ws_11111111111111111111111111111111"),
            "volume-1", "root-file-1", new string('a', 64));
        await new SqliteWorkspaceStore(fixture.Options).RegisterAsync(
            new WorkspaceRegistration(workspace, new WorkspaceRootCiphertext(new byte[12], new byte[] { 1 }, new byte[16])),
            new WorkspaceTrustRequest(
                new TrustRequestId("trust_" + Guid.NewGuid().ToString("N")), workspace,
                BackendHarnessTestFixture.Timestamp, BackendHarnessTestFixture.Timestamp.AddMinutes(10)),
            default);

        var run = new AgentRun(
            runId, new SessionId(sessionId), workspace.WorkspaceId,
            new HarnessRunStatus(HarnessRunState.Created), 0, 1, 1, 0, 0,
            AgentPermissionPreset.Standard, 1, new string('b', 64),
            BackendHarnessTestFixture.Timestamp, BackendHarnessTestFixture.Timestamp);
        var created = await fixture.EventStore.TryCreateRunAsync(new NewAgentRun(
            run, [new HarnessEventIntent(NewEventId(), HarnessEventKind.RunStateChanged)], [], [],
            new RunCreationIdentity(Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"),
                Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"), 1)), default);
        Assert.Equal(CreateRunOutcome.Created, created.Outcome);

        var optionsJson = new JsonObject { [AiTitlesAndSummariesPolicy.PinField] = pinned }.ToJsonString();
        await new SqliteAgentRunProviderSelectionStore(fixture.Options).PinAsync(runId,
            new AgentRunProviderSelection("Custom", "custom", "chat_completions", "https://provider.invalid/v1",
                "model-a", null, optionsJson, 8192), default);

        var current = (await fixture.EventStore.GetRunAsync(runId, default))!;
        var ended = current.CreatedAt.AddSeconds(30);
        var completed = new AgentRun(
            run.RunId, run.SessionId, run.WorkspaceId, new HarnessRunStatus(HarnessRunState.Completed),
            current.Version + 1, current.LastSequence + 1, current.BudgetWindow, current.ModelStepsInWindow,
            current.ToolCallsInWindow, current.Preset, current.PolicySnapshotVersion, current.PolicySnapshotSha256,
            current.CreatedAt, ended, terminalAt: ended, permissionProfileVersion: current.PermissionProfileVersion);
        var committed = await fixture.EventStore.CommitAsync(new HarnessCommit(
            runId, current.Version, completed,
            [new HarnessEventIntent(NewEventId(), HarnessEventKind.RunStateChanged)], [], []), default);
        Assert.Equal(HarnessCommitOutcome.Committed, committed.Outcome);
        return completed;
    }

    private static AiSessionInsightService CreateService(
        BackendHarnessTestFixture fixture, SessionStore sessions, ISessionInsightGenerator? generator) =>
        new(new AgentAiSummaryStore(fixture.Options), sessions,
            new AgentActivitiesService(fixture.EventStore, fixture.PayloadStore, new MetadataPolicy()),
            generator, new SqliteAgentRunProviderSelectionStore(fixture.Options),
            new AgentV1SubagentGuard(fixture.Options, fixture.PayloadStore),
            fixture.EventStore, new CryptographicIdGenerator());

    private static async Task<List<HarnessEventEnvelope>> AllEventsAsync(IHarnessEventStore store, RunId runId)
    {
        var list = new List<HarnessEventEnvelope>();
        await foreach (var evt in store.ReadEventsAsync(runId, 0, default)) list.Add(evt);
        return list;
    }

    private static async Task WaitUntilAsync(Func<Task<bool>> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (DateTime.UtcNow < deadline)
        {
            if (await condition()) return;
            await Task.Delay(30);
        }
        Assert.Fail("Condition was not met within 10 seconds.");
    }

    private static EventId NewEventId() => new("evt_" + Guid.NewGuid().ToString("N"));

    private sealed class FakeGenerator : ISessionInsightGenerator
    {
        private int _turnCalls;
        private int _titleCalls;
        public int TurnCalls => Volatile.Read(ref _turnCalls);
        public int TitleCalls => Volatile.Read(ref _titleCalls);
        public string? FailureCode { get; init; }
        public bool FailText { get; init; }
        public string LastUserRequest { get; private set; } = string.Empty;

        public Task<SessionInsightCallResult> GenerateTitleAsync(AgentRun run, string userRequest, string outcome, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _titleCalls);
            LastUserRequest = userRequest;
            return Task.FromResult(FailText
                ? new SessionInsightCallResult(null, new ModelUsage(30, 5, 35, null, null, "model-a", true), FailureCode ?? "ai_summary_invalid", "model-a")
                : new SessionInsightCallResult("Tên tiếng Việt", new ModelUsage(30, 5, 35, null, null, "model-a", true), null, "model-a"));
        }

        public Task<SessionInsightCallResult> GenerateTurnSummaryAsync(AgentRun run, string userRequest, string activityDigest, string replyExcerpt, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _turnCalls);
            LastUserRequest = userRequest;
            return Task.FromResult(FailText
                ? new SessionInsightCallResult(null, new ModelUsage(40, 6, 46, null, null, "model-a", true), FailureCode ?? "ai_summary_invalid", "model-a")
                : new SessionInsightCallResult("Đã sửa cache của phiên", new ModelUsage(40, 6, 46, null, null, "model-a", true), null, "model-a"));
        }
    }
}
