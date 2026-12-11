using System.Reflection;
using System.Text;
using RuAgent.Harness.Core;
using RuAgent.Runtime.Adapters.Bootstrap;
using RuAgent.Harness.Core.Persistence;
using RuAgent.Harness.Persistence;
using RuBackend.Tests.Harness;
using RuBackend.Providers;
using Xunit;

namespace RuBackend.Tests.Providers;

public sealed class SqliteProviderContinuationReaderTests
{
    [Fact]
    public void Exact_association_rejects_balanced_duplicate_and_missing_retained_steps()
    {
        var first = Event(1);
        var second = Event(2);
        var references = new[]
        {
            Reference(first, 1),
            Reference(first, 2),
        };

        Assert.False(SqliteProviderContinuationReader.HasExactAssociations(references, [first, second]));
    }

    [Fact]
    public void Exact_association_rejects_a_materialized_row_beyond_the_query_cap()
    {
        var retained = Enumerable.Range(1, SqliteProviderContinuationReader.MaximumRows + 1).Select(Event).ToArray();
        var references = retained.Select((eventId, index) => Reference(eventId, index + 1)).ToArray();

        Assert.False(SqliteProviderContinuationReader.HasExactAssociations(references, retained));
    }

    [Fact]
    public void Parse_maps_malformed_persisted_output_member_to_named_continuation_error()
    {
        var bootstrap = new ProviderBootstrapData(
            "OpenAI", "openai_responses", new Uri("https://provider.invalid/v1/responses"),
            "gpt-5.6-luna", "synthetic");
        var parse = typeof(SqliteProviderContinuationReader).GetMethod("Parse", BindingFlags.NonPublic | BindingFlags.Static)!;

        var thrown = Assert.Throws<TargetInvocationException>(() => parse.Invoke(null,
            [new ReadOnlyMemory<byte>(Encoding.UTF8.GetBytes("{\"output_items\":[null]}")), bootstrap, "openai"]));

        var failure = Assert.IsType<ProviderCatalogException>(thrown.InnerException);
        Assert.Equal("provider_continuation_invalid", failure.Code);
    }

    [Fact]
    public async Task Reader_does_not_decrypt_continuations_for_compacted_assistant_steps()
    {
        await using var fixture = await BackendHarnessTestFixture.CreateAsync();
        var created = await fixture.SeedRunAsync(new HarnessRunStatus(HarnessRunState.Running));
        var run = created.Run;
        var oldStep = new ModelStepId("step_aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa");
        var keptStep = new ModelStepId("step_bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb");
        var oldAssistantEvent = new EventId(Event(10));
        var keptAssistantEvent = new EventId(Event(11));
        var oldContinuationPayload = Payload(10);
        var keptContinuationPayload = Payload(11);
        var oldAssistantPayload = Payload(12);
        var keptAssistantPayload = Payload(13);
        var payloads = new[]
        {
            AssistantPayload(oldAssistantPayload), AssistantPayload(keptAssistantPayload),
            ContinuationPayload(oldContinuationPayload, oldStep), ContinuationPayload(keptContinuationPayload, keptStep),
        };
        var events = new[]
        {
            new HarnessEventIntent(oldAssistantEvent, HarnessEventKind.ModelStepCompleted,
                modelStepId: oldStep, payloadId: oldAssistantPayload),
            new HarnessEventIntent(new EventId(Event(12)), HarnessEventKind.ProviderContinuationRecorded,
                modelStepId: oldStep, payloadId: oldContinuationPayload, safeCode: "openai_responses_v1"),
            new HarnessEventIntent(keptAssistantEvent, HarnessEventKind.ModelStepCompleted,
                modelStepId: keptStep, payloadId: keptAssistantPayload),
            new HarnessEventIntent(new EventId(Event(13)), HarnessEventKind.ProviderContinuationRecorded,
                modelStepId: keptStep, payloadId: keptContinuationPayload, safeCode: "openai_responses_v1"),
        };
        var next = new AgentRun(run.RunId, run.SessionId, run.WorkspaceId,
            new HarnessRunStatus(HarnessRunState.Running), 1, run.LastSequence + events.Length,
            run.BudgetWindow, run.ModelStepsInWindow, run.ToolCallsInWindow,
            run.Preset, run.PolicySnapshotVersion, run.PolicySnapshotSha256, run.CreatedAt, run.UpdatedAt.AddSeconds(1));
        var committed = await fixture.EventStore.CommitAsync(new HarnessCommit(run.RunId, 0, next,
            events, payloads, []), CancellationToken.None);
        Assert.Equal(HarnessCommitOutcome.Committed, committed.Outcome);

        await using (var connection = new Microsoft.Data.Sqlite.SqliteConnection(
                         $"Data Source={fixture.Options.DatabasePath};Mode=ReadWrite;Pooling=False"))
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = "UPDATE agent_payloads SET protected_content = zeroblob(length(protected_content)), nonce = zeroblob(12), authentication_tag = zeroblob(16) WHERE payload_id = $payload_id";
            command.Parameters.AddWithValue("$payload_id", oldContinuationPayload.Value);
            await command.ExecuteNonQueryAsync();
        }

        var bootstrap = new ProviderBootstrapData("OpenAI", "openai_responses",
            new Uri("https://provider.invalid/v1/responses"), "gpt-5.6-luna", "synthetic");
        var reader = new SqliteProviderContinuationReader(fixture.Options, fixture.PayloadStore);
        var continuations = await reader.ReadAsync(run.RunId, bootstrap, [keptAssistantEvent.Value], CancellationToken.None);

        Assert.Single(continuations);
        Assert.Equal("read", continuations[0].OutputItems[0]["name"]!.GetValue<string>());
    }

    [Fact]
    public async Task A_natively_continued_run_replays_its_source_run_steps_and_no_other_run()
    {
        await using var fixture = await BackendHarnessTestFixture.CreateAsync();
        var created = await fixture.SeedRunAsync(new HarnessRunStatus(HarnessRunState.Running));
        var source = created.Run;
        var step = new ModelStepId("step_cccccccccccccccccccccccccccccccc");
        var assistantEvent = new EventId(Event(20));
        var ended = source.UpdatedAt.AddSeconds(1);
        var stopped = new AgentRun(source.RunId, source.SessionId, source.WorkspaceId,
            new HarnessRunStatus(HarnessRunState.Failed), 1, source.LastSequence + 3, source.BudgetWindow,
            source.ModelStepsInWindow, source.ToolCallsInWindow, source.Preset, source.PolicySnapshotVersion,
            source.PolicySnapshotSha256, source.CreatedAt, ended, terminalAt: ended,
            terminalErrorCode: "tool_call_budget_exhausted");
        Assert.Equal(HarnessCommitOutcome.Committed, (await fixture.EventStore.CommitAsync(new HarnessCommit(source.RunId, 0,
            stopped,
            [
                new HarnessEventIntent(assistantEvent, HarnessEventKind.ModelStepCompleted, modelStepId: step,
                    payloadId: Payload(20)),
                new HarnessEventIntent(new EventId(Event(21)), HarnessEventKind.ProviderContinuationRecorded,
                    modelStepId: step, payloadId: Payload(21), safeCode: "openai_responses_v1"),
                new HarnessEventIntent(new EventId(Event(22)), HarnessEventKind.RunStateChanged),
            ],
            [AssistantPayload(Payload(20)), ContinuationPayload(Payload(21), step)], []), CancellationToken.None)).Outcome);
        var target = new AgentRun(new RunId("run_22222222222222222222222222222222"), source.SessionId, source.WorkspaceId,
            new HarnessRunStatus(HarnessRunState.Created), 0, 1, 1, 0, 0, source.Preset, 1, source.PolicySnapshotSha256,
            ended.AddSeconds(1), ended.AddSeconds(1));
        await fixture.EventStore.TryCreateRunAsync(new NewAgentRun(target,
            [new HarnessEventIntent(new EventId(Event(23)), HarnessEventKind.RunStateChanged)], [], [],
            new RunCreationIdentity(new string('e', 64), new string('f', 64), 1)), CancellationToken.None);
        var bootstrap = new ProviderBootstrapData("OpenAI", "openai_responses",
            new Uri("https://provider.invalid/v1/responses"), "gpt-5.6-luna", "synthetic");
        var reader = new SqliteProviderContinuationReader(fixture.Options, fixture.PayloadStore);

        // Without a marker the target owns none of the source's steps.
        var refused = await Assert.ThrowsAsync<ProviderCatalogException>(() =>
            reader.ReadAsync(target.RunId, bootstrap, [assistantEvent.Value], CancellationToken.None));
        Assert.Equal("provider_continuation_invalid", refused.Code);

        await fixture.PayloadStore.CaptureBaseContextAsync(target.RunId,
            [new(Payload(24), RuAgent.Harness.Core.Context.NativeRunContinuation.MarkerSourceId, 1,
                RuAgent.Harness.Core.Context.ModelContextRole.User,
                RuAgent.Harness.Core.Context.NativeRunContinuation.EncodeMarker(source.RunId))],
            BackendHarnessTestFixture.Timestamp, CancellationToken.None);
        var continuations = await reader.ReadAsync(target.RunId, bootstrap, [assistantEvent.Value], CancellationToken.None);

        Assert.Equal("call-c", Assert.Single(continuations).OutputItems[0]["call_id"]!.GetValue<string>());

        // A chained continuation of the target holds the source's steps too, and replays them.
        var targetEnded = ended.AddSeconds(2);
        Assert.Equal(HarnessCommitOutcome.Committed, (await fixture.EventStore.CommitAsync(new HarnessCommit(target.RunId, 0,
            new AgentRun(target.RunId, target.SessionId, target.WorkspaceId, new HarnessRunStatus(HarnessRunState.Failed),
                1, target.LastSequence + 1, target.BudgetWindow, 0, 0, target.Preset, 1, target.PolicySnapshotSha256,
                target.CreatedAt, targetEnded, terminalAt: targetEnded, terminalErrorCode: "tool_call_budget_exhausted"),
            [new HarnessEventIntent(new EventId(Event(25)), HarnessEventKind.RunStateChanged)], [], []),
            CancellationToken.None)).Outcome);
        var chained = new AgentRun(new RunId("run_33333333333333333333333333333333"), source.SessionId, source.WorkspaceId,
            new HarnessRunStatus(HarnessRunState.Created), 0, 1, 1, 0, 0, source.Preset, 1, source.PolicySnapshotSha256,
            targetEnded.AddSeconds(1), targetEnded.AddSeconds(1));
        await fixture.EventStore.TryCreateRunAsync(new NewAgentRun(chained,
            [new HarnessEventIntent(new EventId(Event(26)), HarnessEventKind.RunStateChanged)], [], [],
            new RunCreationIdentity(new string('a', 64), new string('b', 64), 1)), CancellationToken.None);
        await fixture.PayloadStore.CaptureBaseContextAsync(chained.RunId,
            [new(Payload(27), RuAgent.Harness.Core.Context.NativeRunContinuation.MarkerSourceId, 1,
                RuAgent.Harness.Core.Context.ModelContextRole.User,
                RuAgent.Harness.Core.Context.NativeRunContinuation.EncodeMarker(target.RunId, chained: true))],
            BackendHarnessTestFixture.Timestamp, CancellationToken.None);
        var replayed = await reader.ReadAsync(chained.RunId, bootstrap, [assistantEvent.Value], CancellationToken.None);

        Assert.Equal("call-c", Assert.Single(replayed).OutputItems[0]["call_id"]!.GetValue<string>());
    }

    private static HarnessPayloadIntent AssistantPayload(PayloadId payloadId) => new(
        payloadId, HarnessPayloadKind.AssistantStep,
        HarnessPayloadAudience.AuthenticatedClient | HarnessPayloadAudience.ModelContext,
        HarnessPayloadEncoding.Json, 1024,
        AssistantStepJsonCodec.Serialize(new RuAgent.Harness.Core.AssistantStep(null, [],
            RuAgent.Harness.Core.AssistantFinishReason.Stop, 1)));

    private static HarnessPayloadIntent ContinuationPayload(PayloadId payloadId, ModelStepId stepId)
    {
        var text = System.Text.Json.JsonSerializer.Serialize(new
        {
            model_step_id = stepId.Value,
            Provider = "openai",
            Protocol = "openai_responses",
            Model = "gpt-5.6-luna",
            Version = 1,
            output_items = new[]
            {
                new { type = "function_call", id = "item-" + stepId.Value[^1], call_id = "call-" + stepId.Value[^1], name = "read", arguments = "{}" },
            },
        });
        return new HarnessPayloadIntent(payloadId, HarnessPayloadKind.ProviderContinuation,
            HarnessPayloadAudience.InternalOnly, HarnessPayloadEncoding.Opaque,
            RuAgent.Harness.Core.Prompting.ProviderContinuation.MaximumEnvelopeBytes, Encoding.UTF8.GetBytes(text));
    }

    private static PayloadId Payload(int number) => new("payload_" + number.ToString("x32"));

    private static string Event(int number) => "evt_" + number.ToString("x32");

    private static SqliteProviderContinuationReader.ContinuationReference Reference(string eventId, int number) =>
        new(eventId, new ModelStepId("step_" + number.ToString("x32")), new PayloadId("payload_" + number.ToString("x32")),
            new RunId("run_" + new string('a', 32)));
}
