using System.Text;
using System.Text.Json;
using RuAgent.Harness.Core;
using RuAgent.Harness.Core.Persistence;
using RuAgent.Harness.Persistence;
using RuAgent.Harness.Persistence.Privacy;
using RuAgent.Protocol.Harness;
using RuBackend.Conversation;
using RuBackend.Harness;
using Xunit;

namespace RuBackend.Tests.Harness;

/// <summary>
/// Replaying a run that is still generating must show the Thinking row the live feed
/// opened, even though the durable stream has only its <c>model.step_started</c> yet.
/// That row is a projection of a Running run only: terminal and parked/waiting runs keep
/// their settled replay, and a step that completed replays once, as completed.
/// </summary>
public sealed class AgentActivityReplayInProgressThinkingTests
{
    private static readonly RunId Run = new("run_11111111111111111111111111111111");
    private static readonly ModelStepId FirstStep = new("step_00000000000000000000000000000001");
    private static readonly ModelStepId SecondStep = new("step_00000000000000000000000000000002");
    private static readonly ToolCallId PendingCall = new("call_00000000000000000000000000000003");

    [Fact]
    public async Task A_running_step_replays_as_started_thinking_and_completion_settles_the_same_row()
    {
        await using var fixture = await BackendHarnessTestFixture.CreateAsync();
        await fixture.SeedRunAsync(new HarnessRunStatus(HarnessRunState.Running));
        var history = new ReplayHistory();
        history.StartStep(FirstStep);
        await history.CommitAsync(fixture);
        var startedSequence = (await fixture.EventStore.GetRunAsync(Run, default))!.LastSequence;

        var open = await ReplayAsync(fixture);
        var started = Assert.Single(open.GetProperty("activities").EnumerateArray());
        Assert.Equal("thinking", started.GetProperty("kind").GetString());
        Assert.Equal("started", started.GetProperty("state").GetString());
        Assert.Equal("in_progress", started.GetProperty("safe_code").GetString());
        Assert.Equal(AgentActivityProjector.ModelStepActivityId(FirstStep),
            started.GetProperty("activity_id").GetString());
        Assert.Equal(startedSequence, started.GetProperty("durable_sequence").GetInt64());
        AssertHasNoValue(started, "duration_ms");
        AssertHasNoValue(started, "detail");
        AssertHasNoValue(started, "reasoning_payload_id");
        Assert.False(open.GetProperty("has_more").GetBoolean());
        Assert.Empty(open.GetProperty("transcript").EnumerateArray());

        // The step completes: the same activity id now replays as Completed, carrying the
        // duration and the reasoning recorded with the completion, and never as a second row.
        history.CompleteStep(FirstStep, reasoning: "weighing the options");
        await history.CommitAsync(fixture);
        var settled = await ReplayAsync(fixture);
        var completed = Assert.Single(settled.GetProperty("activities").EnumerateArray());
        Assert.Equal("thinking", completed.GetProperty("kind").GetString());
        Assert.Equal("completed", completed.GetProperty("state").GetString());
        Assert.Equal("succeeded", completed.GetProperty("safe_code").GetString());
        Assert.Equal(started.GetProperty("activity_id").GetString(),
            completed.GetProperty("activity_id").GetString());
        // The row carries the completion event's sequence, not the later reasoning record.
        Assert.Equal(startedSequence + 1, completed.GetProperty("durable_sequence").GetInt64());
        Assert.Equal(60_000, completed.GetProperty("duration_ms").GetInt32());
        Assert.Equal("weighing the options", completed.GetProperty("detail").GetString());

        // The run ends: a terminal run still replays the completed row alone.
        history.TransitionTo(HarnessRunState.Completed);
        await history.CommitAsync(fixture);
        var terminal = await ReplayAsync(fixture);
        var replayed = Assert.Single(terminal.GetProperty("activities").EnumerateArray());
        Assert.Equal(completed.GetProperty("activity_id").GetString(),
            replayed.GetProperty("activity_id").GetString());
        Assert.Equal("completed", replayed.GetProperty("state").GetString());
        Assert.Equal("succeeded", replayed.GetProperty("safe_code").GetString());
    }

    /// <summary>
    /// Only an actively Running run projects an unfinished step as the live Started row.
    /// Every other state keeps the settled replay it had before: a terminal run shows no
    /// thinking row for the abandoned step, and a parked or waiting run is not pretending
    /// the model is still generating.
    /// </summary>
    [Theory]
    [InlineData(HarnessRunState.Created)]
    [InlineData(HarnessRunState.WaitingWorkspaceTrust)]
    [InlineData(HarnessRunState.WaitingApproval)]
    [InlineData(HarnessRunState.WaitingUser)]
    [InlineData(HarnessRunState.WaitingSubagents)]
    [InlineData(HarnessRunState.Completed)]
    [InlineData(HarnessRunState.Failed)]
    [InlineData(HarnessRunState.Cancelled)]
    [InlineData(HarnessRunState.Interrupted)]
    public async Task An_unfinished_step_does_not_replay_as_thinking_outside_a_running_run(HarnessRunState state)
    {
        await using var fixture = await BackendHarnessTestFixture.CreateAsync();
        await fixture.SeedRunAsync();
        var history = new ReplayHistory();
        history.StartStep(FirstStep);
        history.TransitionTo(state);
        await history.CommitAsync(fixture);

        var body = await ReplayAsync(fixture);
        Assert.Empty(body.GetProperty("activities").EnumerateArray());
        Assert.False(body.GetProperty("has_more").GetBoolean());
    }

    /// <summary>
    /// The in-progress row is a candidate like any other: it sorts by the sequence of its
    /// start event, so it follows the rows that happened before it, and the page budget and
    /// cursor include it exactly once without repeating it on the older page.
    /// </summary>
    [Fact]
    public async Task The_in_progress_row_keeps_chronological_order_and_page_budgets()
    {
        await using var fixture = await BackendHarnessTestFixture.CreateAsync();
        await fixture.SeedRunAsync(new HarnessRunStatus(HarnessRunState.Running));
        var history = new ReplayHistory();
        history.StartStep(FirstStep);
        history.CompleteStep(FirstStep, reasoning: "first pass");
        history.ProposeTool(FirstStep, PendingCall, "read_file", "{\"path\":\"notes.txt\"}");
        history.StartStep(SecondStep);
        await history.CommitAsync(fixture);
        var stepOneId = AgentActivityProjector.ModelStepActivityId(FirstStep);
        var pendingToolId = AgentActivityIdentity.FromSource(PendingCall.Value);
        var stepTwoId = AgentActivityProjector.ModelStepActivityId(SecondStep);

        var whole = await ReplayAsync(fixture, before: null, limit: 500);
        var rows = whole.GetProperty("activities").EnumerateArray().ToArray();
        Assert.Equal(3, rows.Length);
        // First step started (2), completed (3), reasoning recorded (4), tool proposed (5),
        // second step started (6).
        Assert.Equal(new long[] { 3, 5, 6 },
            rows.Select(row => row.GetProperty("durable_sequence").GetInt64()).ToArray());
        Assert.Equal(new[] { stepOneId, pendingToolId, stepTwoId },
            rows.Select(row => row.GetProperty("activity_id").GetString()).ToArray());

        // Oldest first: the settled thinking row, the pending tool, then the open thinking row.
        Assert.Equal("thinking", rows[0].GetProperty("kind").GetString());
        Assert.Equal("completed", rows[0].GetProperty("state").GetString());
        Assert.Equal("first pass", rows[0].GetProperty("detail").GetString());
        Assert.NotEqual("thinking", rows[1].GetProperty("kind").GetString());
        Assert.Equal("started", rows[1].GetProperty("state").GetString());
        Assert.Equal("in_progress", rows[1].GetProperty("safe_code").GetString());
        Assert.Equal("thinking", rows[2].GetProperty("kind").GetString());
        Assert.Equal("started", rows[2].GetProperty("state").GetString());
        Assert.Equal("in_progress", rows[2].GetProperty("safe_code").GetString());
        AssertHasNoValue(rows[2], "duration_ms");
        AssertHasNoValue(rows[2], "detail");
        AssertHasNoValue(rows[2], "reasoning_payload_id");
        Assert.False(whole.GetProperty("has_more").GetBoolean());

        // One row a page: the newest page is the open thinking row alone, and its cursor
        // moves past it so the next page starts at the pending tool.
        var newest = await ReplayAsync(fixture, before: null, limit: 1);
        var newestRow = Assert.Single(newest.GetProperty("activities").EnumerateArray());
        Assert.Equal(stepTwoId, newestRow.GetProperty("activity_id").GetString());
        Assert.Equal("started", newestRow.GetProperty("state").GetString());
        Assert.Equal(6, newestRow.GetProperty("durable_sequence").GetInt64());
        Assert.True(newest.GetProperty("has_more").GetBoolean());
        Assert.Equal(6, newest.GetProperty("next_before_sequence").GetInt64());
        Assert.Equal(2, newest.GetProperty("older_count").GetInt32());

        var middle = await ReplayAsync(fixture, before: 6, limit: 1);
        var middleRow = Assert.Single(middle.GetProperty("activities").EnumerateArray());
        Assert.Equal(pendingToolId, middleRow.GetProperty("activity_id").GetString());
        Assert.Equal("started", middleRow.GetProperty("state").GetString());
        Assert.Equal(5, middleRow.GetProperty("durable_sequence").GetInt64());
        Assert.True(middle.GetProperty("has_more").GetBoolean());
        Assert.Equal(5, middle.GetProperty("next_before_sequence").GetInt64());
        Assert.Equal(1, middle.GetProperty("older_count").GetInt32());

        var oldest = await ReplayAsync(fixture, before: 5, limit: 1);
        var oldestRow = Assert.Single(oldest.GetProperty("activities").EnumerateArray());
        Assert.Equal(stepOneId, oldestRow.GetProperty("activity_id").GetString());
        Assert.Equal("completed", oldestRow.GetProperty("state").GetString());
        Assert.Equal(3, oldestRow.GetProperty("durable_sequence").GetInt64());
        Assert.False(oldest.GetProperty("has_more").GetBoolean());
        Assert.Equal(JsonValueKind.Null, oldest.GetProperty("next_before_sequence").ValueKind);
    }

    [Fact]
    public async Task An_abandoned_earlier_step_start_never_replays_beside_the_latest_open_step()
    {
        await using var fixture = await BackendHarnessTestFixture.CreateAsync();
        await fixture.SeedRunAsync(new HarnessRunStatus(HarnessRunState.Running));
        var history = new ReplayHistory();
        history.StartStep(FirstStep);
        history.StartStep(SecondStep);
        await history.CommitAsync(fixture);

        var body = await ReplayAsync(fixture);
        var row = Assert.Single(body.GetProperty("activities").EnumerateArray());
        Assert.Equal("thinking", row.GetProperty("kind").GetString());
        Assert.Equal("started", row.GetProperty("state").GetString());
        Assert.Equal(AgentActivityProjector.ModelStepActivityId(SecondStep),
            row.GetProperty("activity_id").GetString());
    }

    private static void AssertHasNoValue(JsonElement row, string property)
    {
        Assert.True(!row.TryGetProperty(property, out var value) || value.ValueKind == JsonValueKind.Null,
            $"{property} must be absent on an in-progress thinking row");
    }

    private static async Task<JsonElement> ReplayAsync(
        BackendHarnessTestFixture fixture, long? before = null, int? limit = null)
    {
        var payloads = new HarnessPayloadStore(
            fixture.Options, new HarnessPayloadCryptography(fixture.KeyStore), KnownSecretRedactor.Empty);
        var service = new AgentActivitiesService(fixture.EventStore, payloads, new MetadataPolicy());
        var result = await service.ListRunActivitiesAsync(Run.Value, before, limit, default);
        Assert.Equal(200, result.StatusCode);
        return JsonSerializer.SerializeToElement(result.Body);
    }

    /// <summary>
    /// Builds a durable run history the way the coordinator commits it: a step starts,
    /// optionally records reasoning and completes, tools are proposed, and a run state may
    /// change on the same commit. Every commit moves the run clock a minute so durations
    /// are deterministic.
    /// </summary>
    private sealed class ReplayHistory
    {
        private readonly List<HarnessEventIntent> _events = [];
        private readonly List<HarnessPayloadIntent> _payloads = [];
        private HarnessRunState? _nextState;
        private int _commits;

        internal void StartStep(ModelStepId step) =>
            _events.Add(new(NewEvent(), HarnessEventKind.ModelStepStarted, modelStepId: step));

        internal void CompleteStep(ModelStepId step, string? reasoning = null)
        {
            _events.Add(new(NewEvent(), HarnessEventKind.ModelStepCompleted, modelStepId: step));
            if (reasoning is not null)
            {
                // The coordinator records reasoning right after the completion event.
                var payload = AddPayload(HarnessPayloadKind.ModelReasoning, reasoning, json: false,
                    HarnessPayloadAudience.AuthenticatedClient);
                _events.Add(new(NewEvent(), HarnessEventKind.ModelReasoningRecorded,
                    modelStepId: step, payloadId: payload));
            }
        }

        internal void ProposeTool(ModelStepId step, ToolCallId call, string tool, string arguments)
        {
            var args = AddPayload(HarnessPayloadKind.ToolArguments,
                $"{{\"tool_id\":\"{tool}\",\"tool_version\":\"1.0.0\",\"arguments\":{arguments}}}",
                json: true, HarnessPayloadAudience.AuthenticatedClient | HarnessPayloadAudience.ModelContext);
            _events.Add(new(NewEvent(), HarnessEventKind.ToolProposed, modelStepId: step,
                toolCallId: call, providerCallId: "provider_pending", payloadId: args, safeCount: 1));
        }

        internal void TransitionTo(HarnessRunState state) => _nextState = state;

        internal async Task CommitAsync(BackendHarnessTestFixture fixture)
        {
            var run = (await fixture.EventStore.GetRunAsync(Run, default))!;
            var state = _nextState ?? run.State;
            if (_nextState is not null)
            {
                _events.Add(new(NewEvent(), HarnessEventKind.RunStateChanged));
            }

            var terminal = state.IsTerminal();
            var now = BackendHarnessTestFixture.Timestamp.AddMinutes(++_commits);
            var next = new AgentRun(run.RunId, run.SessionId, run.WorkspaceId, new HarnessRunStatus(state),
                run.Version + 1, run.LastSequence + _events.Count, run.BudgetWindow,
                run.ModelStepsInWindow, run.ToolCallsInWindow, run.Preset, run.PolicySnapshotVersion,
                run.PolicySnapshotSha256, run.CreatedAt, now,
                terminalAt: terminal ? now : null,
                terminalErrorCode: state is HarnessRunState.Failed or HarnessRunState.Interrupted
                    ? "test_failure" : null,
                permissionProfileVersion: run.PermissionProfileVersion);
            var commit = new HarnessCommit(Run, run.Version, next, _events.ToArray(), _payloads.ToArray(), []);
            Assert.Equal(HarnessCommitOutcome.Committed,
                (await fixture.EventStore.CommitAsync(commit, default)).Outcome);
            _events.Clear();
            _payloads.Clear();
            _nextState = null;
        }

        private PayloadId AddPayload(HarnessPayloadKind kind, string content, bool json,
            HarnessPayloadAudience audience)
        {
            var id = new PayloadId("payload_" + Guid.NewGuid().ToString("N"));
            var bytes = Encoding.UTF8.GetBytes(content);
            _payloads.Add(new(id, kind, audience,
                json ? HarnessPayloadEncoding.Json : HarnessPayloadEncoding.Utf8Text, bytes.Length, bytes));
            return id;
        }

        private static EventId NewEvent() => new("evt_" + Guid.NewGuid().ToString("N"));
    }
}
