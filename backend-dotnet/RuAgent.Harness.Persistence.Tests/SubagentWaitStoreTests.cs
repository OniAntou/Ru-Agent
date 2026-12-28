using System.Text.Json;
using System.Text;
using RuAgent.Harness.Core;
using RuAgent.Harness.Core.Persistence;
using RuAgent.Harness.Core.Subagents;
using RuAgent.Harness.Persistence.Subagents;
using RuAgent.Protocol.Subagents;
using Xunit;

namespace RuAgent.Harness.Persistence.Tests;

public sealed class SubagentWaitStoreTests
{
    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, 0)]
    [InlineData(true, 1)]
    [InlineData(true, 2)]
    [InlineData(true, 3)]
    public async Task Park_and_wait_binding_are_atomic_and_require_owned_authorized_call(bool owned, int summaryVariant)
    {
        await using var fixture = await HarnessStoreTestFixture.CreateAsync();
        await fixture.RegisterWorkspaceAsync(1);
        var root = fixture.NewRun(1, 1, 1, status: new(HarnessRunState.Running));
        var events = fixture.CreateEventStore();
        await events.TryCreateRunAsync(root, default);
        await new SqliteSubagentStore(fixture.Options, fixture.PayloadStore).CreateAsync(
            new("agent_one", root.Run.RunId, "spawn_one", summaryVariant == 3 ? SubagentRole.Coding : SubagentRole.Review, fixture.NewRun(2, 2, 1)), default);
        using var arguments = JsonDocument.Parse(owned ? "{\"agent_ids\":[\"agent_one\"],\"timeout_ms\":30000}"
            : "{\"agent_ids\":[\"agent_other\"],\"timeout_ms\":30000}");
        var step = new ModelStepId("step_" + new string('1', 32));
        var call = new ToolCallId("call_" + new string('1', 32));
        var execution = new ExecutionId("exec_" + new string('1', 32));
        var payload = HarnessStoreTestFixture.Payload(10);
        var bytes = ToolArgumentsCodec.Serialize("provider_wait", "agent_wait", "1.0.0", arguments.RootElement);
        var now = HarnessStoreTestFixture.Timestamp.AddSeconds(1);
        var proposed = Projection(root.Run, HarnessRunState.Running, 2, now);
        await events.CommitAsync(new(root.Run.RunId, root.Run.Version, proposed,
            [new(HarnessStoreTestFixture.Event(10), HarnessEventKind.ToolProposed, modelStepId: step, toolCallId: call,
                providerCallId: "provider_wait", payloadId: payload),
             new(HarnessStoreTestFixture.Event(11), HarnessEventKind.ToolExecutionRequested, modelStepId: step,
                toolCallId: call, executionId: execution, providerCallId: "provider_wait")],
            [new(payload, HarnessPayloadKind.ToolArguments, HarnessPayloadAudience.AuthenticatedClient | HarnessPayloadAudience.ModelContext,
                HarnessPayloadEncoding.Json, bytes.Length, bytes)], []), default);
        var parked = Projection(proposed, HarnessRunState.WaitingSubagents, 1, now.AddSeconds(1));
        var commit = new HarnessCommit(root.Run.RunId, proposed.Version, parked,
            [new(HarnessStoreTestFixture.Event(12), HarnessEventKind.RunStateChanged, modelStepId: step, safeCode: "waiting_subagents")], [], [],
            subagentWait: new(step, call, execution, "provider_wait", arguments.RootElement));
        if (owned) Assert.Equal(HarnessCommitOutcome.Committed, (await events.CommitAsync(commit, default)).Outcome);
        else await Assert.ThrowsAsync<HarnessStoreException>(() => events.CommitAsync(commit, default));
        Assert.Equal(owned ? HarnessRunState.WaitingSubagents : HarnessRunState.Running,
            (await fixture.CreateEventStore().GetRunAsync(root.Run.RunId, default))!.State);
        await using var connection = fixture.CreateRawConnection();
        await connection.OpenAsync();
        using var query = connection.CreateCommand();
        query.CommandText = "SELECT deadline_at_utc FROM agent_subagent_waits WHERE root_run_id=$root";
        query.Parameters.AddWithValue("$root", root.Run.RunId.Value);
        var deadline = await query.ExecuteScalarAsync();
        if (owned) Assert.Equal(parked.UpdatedAt.AddSeconds(30).ToString("O"), deadline);
        else Assert.Null(deadline);
        if (owned)
        {
            var summaryText = summaryVariant == 2 ? string.Concat(Enumerable.Repeat("Kết quả kiểm tra 😀\n", 8000))
                : "Kết quả kiểm tra tiếng Việt 😀";
            if (summaryVariant != 0)
            {
                var child = fixture.NewRun(2, 2, 1).Run;
                var terminal = SubagentAdmission.CreateTerminalCommit(child, HarnessStoreTestFixture.Event(20), false,
                    "subagent_blocked", parked.UpdatedAt.AddSeconds(1));
                var summaryId = HarnessStoreTestFixture.Payload(20);
                var summaryBytes = Encoding.UTF8.GetBytes(summaryText);
                var endRun = summaryVariant == 3 ? Projection(child, HarnessRunState.Completed, 1, parked.UpdatedAt.AddSeconds(1)) : terminal.NextRun;
                await events.CommitAsync(new(child.RunId, child.Version, endRun,
                    [new(HarnessStoreTestFixture.Event(20), HarnessEventKind.ModelStepCompleted,
                        modelStepId: new("step_" + new string('2', 32)), payloadId: summaryId)],
                    [new(summaryId, HarnessPayloadKind.AssistantText, HarnessPayloadAudience.AuthenticatedClient | HarnessPayloadAudience.ModelContext,
                        HarnessPayloadEncoding.Utf8Text, summaryBytes.Length, summaryBytes)], []), default);
                var results = new SqliteSubagentResultStore(fixture.Options, fixture.PayloadStore);
                if (summaryVariant == 3)
                    await results.PublishFailureAsync(root.Run.RunId, "agent_one", child.RunId, "subagent_snapshot_changed", default);
                else await results.PublishTerminalAsync(root.Run.RunId, "agent_one", child.RunId, default);
                var woken = await fixture.CreateEventStore().TryWakeSubagentWaitAsync(root.Run.RunId, parked.UpdatedAt.AddSeconds(2), default);
                Assert.NotNull(woken);
                Assert.False(woken!.TimedOut);
            }
            else
            {
                Assert.Null(await events.TryWakeSubagentWaitAsync(root.Run.RunId, parked.UpdatedAt.AddSeconds(29), default));
                Assert.False((await events.PeekSubagentWaitAsync(root.Run.RunId, parked.UpdatedAt.AddSeconds(29), default))!.TimesOutNow);
                var probe = await events.PeekSubagentWaitAsync(root.Run.RunId, parked.UpdatedAt.AddSeconds(30), default);
                Assert.True(probe!.TimesOutNow);
                var (probedAgent, probedRun) = Assert.Single(probe.Attempts);
                Assert.Equal("agent_one", probedAgent);
                var progress = new[]
                {
                    new SubagentWaitProgress(probedAgent, probedRun, "running", 7, 12,
                        ["terminal completed · dotnet test · exit 0"], "Tests pass; writing the importer next.", 95),
                };
                var woken = await fixture.CreateEventStore().TryWakeSubagentWaitAsync(root.Run.RunId, parked.UpdatedAt.AddSeconds(30), default, progress);
                Assert.NotNull(woken);
                Assert.True(woken!.TimedOut);
            }
            Assert.Null(await events.TryWakeSubagentWaitAsync(root.Run.RunId, parked.UpdatedAt.AddSeconds(31), default));
            var resumed = await events.GetRunAsync(root.Run.RunId, default);
            Assert.Equal(HarnessRunState.Running, resumed!.State);
            Assert.Equal(parked.BudgetWindow, resumed.BudgetWindow);
            var completions = new List<HarnessEvent>();
            await foreach (var item in events.ReadEventsAsync(root.Run.RunId, 0, default))
                if (item.Event.Kind == "tool.execution_completed") completions.Add(item.Event);
            var completion = Assert.Single(completions);
            Assert.Equal(call, completion.ToolCallId);
            Assert.Equal(execution, completion.ExecutionId);
            Assert.Equal("provider_wait", completion.ProviderCallId);
            Assert.Equal(summaryVariant == 0 ? "subagent_wait_timeout" : "subagent_wait_completed", completion.SafeCode);
            var content = await fixture.PayloadStore.ReadForModelAsync(root.Run.RunId, completion.PayloadId!.Value, default);
            Assert.True(content.Plaintext.Length <= SubagentLimits.MaxInlineResultBytes);
            if (summaryVariant == 0 && owned)
            {
                // A timed-out wait tells the parent what each child is doing.
                using var output = JsonDocument.Parse(content.Plaintext);
                var item = Assert.Single(output.RootElement.GetProperty("progress").EnumerateArray());
                Assert.Equal("agent_one", item.GetProperty("agent_id").GetString());
                Assert.Equal(7, item.GetProperty("model_steps").GetInt32());
                Assert.Equal("terminal completed · dotnet test · exit 0", item.GetProperty("recent_activity")[0].GetString());
                Assert.Equal("Tests pass; writing the importer next.", item.GetProperty("latest_narration").GetString());
                Assert.Equal(95, item.GetProperty("elapsed_seconds").GetInt64());
            }
            if (summaryVariant != 0)
            {
                using var output = JsonDocument.Parse(content.Plaintext);
                var item = output.RootElement.GetProperty("results")[0];
                Assert.Equal(summaryVariant == 2, item.GetProperty("summary_truncated").GetBoolean());
                if (summaryVariant == 3)
                {
                    Assert.Equal("failed", item.GetProperty("state").GetString());
                    Assert.Equal("subagent_snapshot_changed", item.GetProperty("code").GetString());
                    Assert.Contains("subagent_snapshot_changed", item.GetProperty("summary").GetString());
                }
                if (summaryVariant == 1) Assert.Equal(summaryText, item.GetProperty("summary").GetString());
                Assert.True(Assert.Single(await new SqliteSubagentResultStore(fixture.Options, fixture.PayloadStore)
                    .ListAsync(root.Run.RunId, "agent_one", default)).Delivered);
            }
        }
    }

    [Fact]
    public async Task Wait_accepts_a_child_name_and_wakes_early_for_pending_lead_mail_without_consuming_it()
    {
        await using var fixture = await HarnessStoreTestFixture.CreateAsync();
        await fixture.RegisterWorkspaceAsync(1);
        var root = fixture.NewRun(1, 1, 1, status: new(HarnessRunState.Running));
        var events = fixture.CreateEventStore();
        await events.TryCreateRunAsync(root, default);
        var agents = new SqliteSubagentStore(fixture.Options, fixture.PayloadStore);
        var child = fixture.NewRun(2, 2, 1);
        await agents.CreateAsync(new("agent_one", root.Run.RunId, "spawn_one", SubagentRole.Review, child, Name: "researcher"), default);
        var admitted = await events.CommitAsync(SubagentAdmission.CreateCommit(child.Run,
            HarnessStoreTestFixture.Event(20), HarnessStoreTestFixture.Timestamp.AddSeconds(1)), default);
        Assert.Equal(HarnessCommitOutcome.Committed, admitted.Outcome);
        using var arguments = JsonDocument.Parse("{\"agent_ids\":[\"researcher\"],\"timeout_ms\":30000}");
        var step = new ModelStepId("step_" + new string('1', 32));
        var call = new ToolCallId("call_" + new string('1', 32));
        var execution = new ExecutionId("exec_" + new string('1', 32));
        var payload = HarnessStoreTestFixture.Payload(10);
        var bytes = ToolArgumentsCodec.Serialize("provider_wait", "agent_wait", "1.0.0", arguments.RootElement);
        var now = HarnessStoreTestFixture.Timestamp.AddSeconds(2);
        var proposed = Projection(root.Run, HarnessRunState.Running, 2, now);
        await events.CommitAsync(new(root.Run.RunId, root.Run.Version, proposed,
            [new(HarnessStoreTestFixture.Event(10), HarnessEventKind.ToolProposed, modelStepId: step, toolCallId: call,
                providerCallId: "provider_wait", payloadId: payload),
             new(HarnessStoreTestFixture.Event(11), HarnessEventKind.ToolExecutionRequested, modelStepId: step,
                toolCallId: call, executionId: execution, providerCallId: "provider_wait")],
            [new(payload, HarnessPayloadKind.ToolArguments, HarnessPayloadAudience.AuthenticatedClient | HarnessPayloadAudience.ModelContext,
                HarnessPayloadEncoding.Json, bytes.Length, bytes)], []), default);
        var parked = Projection(proposed, HarnessRunState.WaitingSubagents, 1, now.AddSeconds(1));
        var commit = new HarnessCommit(root.Run.RunId, proposed.Version, parked,
            [new(HarnessStoreTestFixture.Event(12), HarnessEventKind.RunStateChanged, modelStepId: step, safeCode: "waiting_subagents")], [], [],
            subagentWait: new(step, call, execution, "provider_wait", arguments.RootElement));
        Assert.Equal(HarnessCommitOutcome.Committed, (await events.CommitAsync(commit, default)).Outcome);
        // The wait stored the name token but resolves it to the canonical agent id for every lookup.
        var probe = await events.PeekSubagentWaitAsync(root.Run.RunId, parked.UpdatedAt.AddSeconds(10), default);
        Assert.NotNull(probe);
        Assert.False(probe!.TimesOutNow);
        Assert.Equal(("agent_one", child.Run.RunId), Assert.Single(probe.Attempts));
        Assert.Null(await events.TryWakeSubagentWaitAsync(root.Run.RunId, parked.UpdatedAt.AddSeconds(10), default));
        // A child message to the lead wakes the wait early, but is not consumed by the wait.
        await agents.AppendRootMessageAsync(root.Run.RunId, "agent_one", "researcher", "lead_msg_wait", "Need your decision", default);
        var woken = await events.TryWakeSubagentWaitAsync(root.Run.RunId, parked.UpdatedAt.AddSeconds(11), default);
        Assert.NotNull(woken);
        Assert.False(woken!.TimedOut);
        var completion = Assert.Single(await ReadEventsAsync(events, root.Run.RunId), item => item.Kind == "tool.execution_completed");
        Assert.Equal("subagent_wait_completed", completion.SafeCode);
        var output = await fixture.PayloadStore.ReadForModelAsync(root.Run.RunId, completion.PayloadId!.Value, default);
        using (var document = JsonDocument.Parse(output.Plaintext))
        {
            Assert.False(document.RootElement.GetProperty("timed_out").GetBoolean());
            Assert.Equal(1, document.RootElement.GetProperty("pending_lead_messages").GetInt32());
            Assert.Empty(document.RootElement.GetProperty("results").EnumerateArray());
        }
        // The root is running again; the waiting message is delivered at the next boundary exactly once.
        Assert.Equal(1, await agents.DeliverMessagesAsync(root.Run.RunId, parked.UpdatedAt.AddSeconds(12), default));
        Assert.Equal(0, await agents.DeliverMessagesAsync(root.Run.RunId, parked.UpdatedAt.AddSeconds(13), default));
        Assert.Contains(await ReadEventsAsync(events, root.Run.RunId), item => item.SafeCode == "subagent_lead_messages_received");
    }

    private static async Task<List<HarnessEvent>> ReadEventsAsync(SqliteHarnessEventStore events, RunId runId)
    {
        var result = new List<HarnessEvent>();
        await foreach (var envelope in events.ReadEventsAsync(runId, 0, default)) result.Add(envelope.Event);
        return result;
    }

    private static AgentRun Projection(AgentRun run, HarnessRunState state, int count, DateTimeOffset now) =>
        new(run.RunId, run.SessionId, run.WorkspaceId, new(state), run.Version + 1, run.LastSequence + count,
            run.BudgetWindow, run.ModelStepsInWindow, run.ToolCallsInWindow, run.Preset,
            run.PolicySnapshotVersion, run.PolicySnapshotSha256, run.CreatedAt, now, terminalAt: state.IsTerminal() ? now : null);
}
