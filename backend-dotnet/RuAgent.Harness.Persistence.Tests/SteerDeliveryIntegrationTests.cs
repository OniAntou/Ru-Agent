using System.Text;
using RuAgent.Harness.Core;
using RuAgent.Harness.Core.Context;
using RuAgent.Harness.Core.Persistence;
using RuAgent.Harness.Core.Prompting;
using RuAgent.Harness.Core.Steering;
using RuAgent.Harness.Persistence.Context;
using Xunit;

namespace RuAgent.Harness.Persistence.Tests;

/// <summary>
/// End-to-end through the real SQLite event store and the real steer inbox: a steer the
/// user sends while the model is writing its final reply keeps the run alive as narration
/// and is delivered at the next step boundary. The decision must not treat the current
/// (still open) model step as a reason the pending steer is undeliverable.
/// </summary>
public sealed class SteerDeliveryIntegrationTests
{
    private const string SteerId = "steer_" + "55555555555555555555555555555555";
    private const string SteerText = "Also update the changelog";

    [Fact]
    public async Task A_steer_sent_during_the_final_reply_is_delivered_at_the_next_step()
    {
        await using var fixture = await HarnessStoreTestFixture.CreateAsync();
        await fixture.RegisterWorkspaceAsync(1);
        var events = fixture.CreateEventStore();
        var steers = new SqliteRunSteerStore(fixture.Options, fixture.PayloadStore);
        var seed = fixture.NewRun(1, 1, 1, status: new HarnessRunStatus(HarnessRunState.Running),
            payloads: [Prompt(HarnessStoreTestFixture.Payload(1), "Fix the parser.")]);
        var created = await events.TryCreateRunAsync(seed, CancellationToken.None);
        Assert.Equal(CreateRunOutcome.Created, created.Outcome);
        var runId = seed.Run.RunId;
        await fixture.PayloadStore.CaptureBaseContextAsync(runId, [], HarnessStoreTestFixture.Timestamp,
            CancellationToken.None);
        var model = new SteerDuringReplyModel(steers, runId);
        var coordinator = new AgentRunCoordinator(
            model,
            new NoToolsGateway(),
            events,
            new AgentContextAssembler(new SqliteModelContextSource(fixture.Options, fixture.PayloadStore)),
            new CryptographicIdGenerator(),
            new SystemTimeProvider(),
            new ToolCallScheduler(),
            new TransientFrameBuffer(32),
            promptContextProvider: new EmptyPromptProvider(),
            steerInbox: steers);

        var first = await coordinator.RunOneStepAsync(runId, CancellationToken.None);

        // The steer arrived while the reply was being written. The reply must become
        // narration and the run must stay Running so the next step can read the steer.
        Assert.Single(model.Requests);
        Assert.True(await steers.HasPendingAsync(runId, CancellationToken.None));
        Assert.Equal(HarnessRunState.Running, first.Run.State);
        Assert.Null(first.Run.TerminalErrorCode);
        Assert.True(model.SteerWasPendingDuringGeneration);

        var second = await coordinator.RunOneStepAsync(runId, CancellationToken.None);

        Assert.Equal(2, model.Requests.Count);
        Assert.Equal(HarnessRunState.WaitingHistory, second.Run.State);
        Assert.Contains(model.Requests[1].Context.Entries, entry => entry.Content == SteerText);
        Assert.Equal(RunSteerContract.StateDelivered,
            Assert.Single(await steers.ListAsync(runId, CancellationToken.None)).State);
    }

    [Fact]
    public async Task Completing_step_check_ignores_only_the_named_in_flight_step()
    {
        await using var fixture = await HarnessStoreTestFixture.CreateAsync();
        await fixture.RegisterWorkspaceAsync(1);
        var events = fixture.CreateEventStore();
        var steers = new SqliteRunSteerStore(fixture.Options, fixture.PayloadStore);
        var seed = fixture.NewRun(1, 1, 1, status: new HarnessRunStatus(HarnessRunState.Running),
            payloads: [Prompt(HarnessStoreTestFixture.Payload(1), "Fix the parser.")]);
        await events.TryCreateRunAsync(seed, CancellationToken.None);
        var runId = seed.Run.RunId;
        Assert.Equal(RunSteerAppendOutcome.Accepted,
            await steers.AppendAsync(runId, SteerId, SteerText, HarnessStoreTestFixture.Timestamp, CancellationToken.None));
        const string inFlight = "step_" + "eeeeeeeeeeeeeeeeeeeeeeeeeeeeeeee";
        await InsertRawEventAsync(fixture, runId, "model.step_started", inFlight);

        // Strict callers still require a real boundary.
        Assert.False(await steers.HasDeliverablePendingAsync(runId, CancellationToken.None));
        // The named step is the one whose completion this pass is deciding; it closes with the
        // commit, so the pending steer can be read at the boundary right after this step.
        Assert.True(await steers.HasDeliverablePendingAsync(runId, new ModelStepId(inFlight), CancellationToken.None));
        // A different open start is an older step that never closed: narration would loop.
        Assert.False(await steers.HasDeliverablePendingAsync(runId,
            new ModelStepId("step_" + new string('f', 32)), CancellationToken.None));
    }

    [Fact]
    public async Task An_unfinished_tool_call_still_withholds_a_pending_steer_for_a_named_step()
    {
        await using var fixture = await HarnessStoreTestFixture.CreateAsync();
        await fixture.RegisterWorkspaceAsync(1);
        var events = fixture.CreateEventStore();
        var steers = new SqliteRunSteerStore(fixture.Options, fixture.PayloadStore);
        var seed = fixture.NewRun(1, 1, 1, status: new HarnessRunStatus(HarnessRunState.Running),
            payloads: [Prompt(HarnessStoreTestFixture.Payload(1), "Fix the parser.")]);
        await events.TryCreateRunAsync(seed, CancellationToken.None);
        var runId = seed.Run.RunId;
        Assert.Equal(RunSteerAppendOutcome.Accepted,
            await steers.AppendAsync(runId, SteerId, SteerText, HarnessStoreTestFixture.Timestamp, CancellationToken.None));
        const string current = "step_" + "dddddddddddddddddddddddddddddddd";
        await InsertRawEventAsync(fixture, runId, "tool.proposed", "step_" + new string('c', 32));
        await InsertRawEventAsync(fixture, runId, "model.step_started", current);

        Assert.False(await steers.HasDeliverablePendingAsync(runId, new ModelStepId(current), CancellationToken.None));
    }

    private static async Task InsertRawEventAsync(HarnessStoreTestFixture fixture, RunId runId, string kind, string modelStepId)
    {
        await using var connection = fixture.CreateRawConnection();
        await connection.OpenAsync();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO agent_events(run_id,sequence,event_id,kind,model_step_id,tool_call_id,occurred_at_utc)
            VALUES($run,(SELECT last_sequence+1 FROM agent_runs WHERE run_id=$run),$event,$kind,$step,$call,$now);
            UPDATE agent_runs SET last_sequence=last_sequence+1,version=version+1 WHERE run_id=$run;
            """;
        command.Parameters.AddWithValue("$run", runId.Value);
        command.Parameters.AddWithValue("$event", "evt_" + Guid.NewGuid().ToString("N"));
        command.Parameters.AddWithValue("$step", modelStepId);
        command.Parameters.AddWithValue("$kind", kind);
        command.Parameters.AddWithValue("$call", "call_" + Guid.NewGuid().ToString("N"));
        command.Parameters.AddWithValue("$now", HarnessStoreTestFixture.Timestamp.ToString("O"));
        await command.ExecuteNonQueryAsync();
    }

    private static HarnessPayloadIntent Prompt(PayloadId id, string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        return new HarnessPayloadIntent(id, HarnessPayloadKind.UserPrompt,
            HarnessPayloadAudience.ModelContext | HarnessPayloadAudience.AuthenticatedClient,
            HarnessPayloadEncoding.Utf8Text, bytes.Length, bytes);
    }

    private sealed class SteerDuringReplyModel(SqliteRunSteerStore steers, RunId runId) : IModelStepRunner
    {
        public List<ModelStepRequest> Requests { get; } = [];
        public bool SteerWasPendingDuringGeneration { get; private set; }

        public async Task<ModelStepResult> RunStepAsync(
            ModelStepRequest request,
            Func<AssistantDelta, ValueTask> publishDelta,
            CancellationToken cancellationToken)
        {
            Requests.Add(request);
            if (Requests.Count == 1)
            {
                var outcome = await steers.AppendAsync(runId, SteerId, SteerText,
                    HarnessStoreTestFixture.Timestamp.AddSeconds(1), cancellationToken);
                Assert.Equal(RunSteerAppendOutcome.Accepted, outcome);
                SteerWasPendingDuringGeneration = await steers.HasPendingAsync(runId, cancellationToken);
            }

            var step = Requests.Count == 1
                ? new AssistantStep("Parser fixed.", Array.Empty<ModelToolCall>(), AssistantFinishReason.Stop, 16)
                : new AssistantStep("Changelog updated too.", Array.Empty<ModelToolCall>(), AssistantFinishReason.Stop, 16);
            return new ModelStepResult(step, SystemPromptComposer.Compose(request.PromptContext).Receipt);
        }
    }

    private sealed class EmptyPromptProvider : ISystemPromptContextProvider
    {
        public Task<SystemPromptContext> BuildAsync(AgentRun run, ModelContextSnapshot context, CancellationToken ct) =>
            Task.FromResult(SystemPromptContext.Empty);
    }

    private sealed class NoToolsGateway : IToolGateway
    {
        public Task<ToolProposalDecision> EvaluateAsync(ToolProposal proposal, CancellationToken ct) => throw new NotSupportedException();
        public Task<PreparedToolExecution> PrepareAsync(ApprovedToolExecution execution, CancellationToken ct) => throw new NotSupportedException();
        public Task<ToolExecutionReceipt> ExecuteAsync(PreparedToolExecution execution, Func<ToolOutputChunk, ValueTask> publish, CancellationToken ct) => throw new NotSupportedException();
        public Task CancelAsync(ExecutionId id, CancellationToken ct) => throw new NotSupportedException();
    }
}
