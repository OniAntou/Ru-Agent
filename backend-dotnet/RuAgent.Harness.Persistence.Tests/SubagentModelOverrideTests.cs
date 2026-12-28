using RuAgent.Harness.Core;
using RuAgent.Harness.Core.Persistence;
using RuAgent.Harness.Core.Subagents;
using RuAgent.Harness.Persistence.Subagents;
using RuAgent.Protocol.Subagents;
using Xunit;

namespace RuAgent.Harness.Persistence.Tests;

/// <summary>The user's model choice for a child's next attempt (ADR 0022 amendment, 2026-12-16).</summary>
public sealed class SubagentModelOverrideTests
{
    private static readonly AgentRunProviderSelection Original = new("Custom OpenAI", "custom", "chat_completions",
        "https://example.invalid/v1/", "original-model", null, "{}", null, ReasoningEffort: "medium");
    private static readonly AgentRunProviderSelection Chosen = new("Anthropic", "anthropic", "messages",
        "https://example.invalid/anthropic/", "chosen-model", null, "{\"thinking\":{\"type\":\"enabled\"}}", null);

    [Fact]
    public async Task Next_attempt_is_pinned_with_the_choice_and_consumes_it_while_the_running_pin_stays()
    {
        await using var fixture = await HarnessStoreTestFixture.CreateAsync();
        var (root, first, agents, pins, events) = await SpawnAsync(fixture);
        await agents.SetModelOverrideAsync(root.Run.RunId, "agent_one", Chosen, "high", HarnessStoreTestFixture.Timestamp, default);
        // The attempt that already exists keeps its own pin.
        Assert.Equal("original-model", (await pins.GetAsync(first.Run.RunId, default))!.Selection!.Model);
        var entry = Assert.Single((await new SqliteSubagentSnapshotReader(fixture.Options, fixture.PayloadStore)
            .ReadAsync(root.Run.RunId, default)).Agents);
        // The attempt row names its pinned backend, the value a later choice names.
        Assert.Equal("Custom OpenAI", Assert.Single(entry.Attempts).Model!.Backend);
        // ...and the effort's name it was pinned with (schema v47).
        Assert.Equal("medium", Assert.Single(entry.Attempts).Model!.ReasoningEffort);
        var pending = entry.PendingModel;
        Assert.Equal(("Anthropic", "anthropic", "chosen-model", "high"),
            (pending!.Backend, pending.ProviderId, pending.Model, pending.ReasoningEffort));

        await events.CommitAsync(SubagentAdmission.CreateTerminalCommit(first.Run,
            new("evt_" + new string('f', 32)), false, "fixture_failure", HarnessStoreTestFixture.Timestamp), default);
        await agents.AppendMessageAsync(root.Run.RunId, "agent_one", "message_one", "Try again", default);
        var next = fixture.NewRun(3, 2, 1, idempotencyHashCharacter: 'c', requestHashCharacter: 'd');
        Assert.NotNull(await agents.CreateContinuationAsync(root.Run.RunId, "agent_one", first.Run.RunId, next, default));

        var pinned = (await pins.GetAsync(next.Run.RunId, default))!.Selection!;
        Assert.Equal(("Anthropic", "chosen-model", Chosen.RequestOptionsJson, "high"),
            (pinned.Backend, pinned.Model, pinned.RequestOptionsJson, pinned.ReasoningEffort));
        Assert.Equal("original-model", (await pins.GetAsync(first.Run.RunId, default))!.Selection!.Model);
        Assert.Null(Assert.Single((await new SqliteSubagentSnapshotReader(fixture.Options, fixture.PayloadStore)
            .ReadAsync(root.Run.RunId, default)).Agents).PendingModel);
    }

    [Fact]
    public async Task Cleared_choice_leaves_the_next_attempt_on_the_previous_pin()
    {
        await using var fixture = await HarnessStoreTestFixture.CreateAsync();
        var (root, first, agents, pins, events) = await SpawnAsync(fixture);
        await agents.SetModelOverrideAsync(root.Run.RunId, "agent_one", Chosen, "default", HarnessStoreTestFixture.Timestamp, default);
        await agents.ClearModelOverrideAsync(root.Run.RunId, "agent_one", default);
        await events.CommitAsync(SubagentAdmission.CreateTerminalCommit(first.Run,
            new("evt_" + new string('f', 32)), false, "fixture_failure", HarnessStoreTestFixture.Timestamp), default);
        await agents.AppendMessageAsync(root.Run.RunId, "agent_one", "message_one", "Try again", default);
        var next = fixture.NewRun(3, 2, 1, idempotencyHashCharacter: 'c', requestHashCharacter: 'd');
        Assert.NotNull(await agents.CreateContinuationAsync(root.Run.RunId, "agent_one", first.Run.RunId, next, default));
        var kept = (await pins.GetAsync(next.Run.RunId, default))!.Selection!;
        // The copied pin keeps the previous attempt's effort name too.
        Assert.Equal(("original-model", "medium"), (kept.Model, kept.ReasoningEffort));
        Assert.Equal(kept, (await pins.GetManyAsync([next.Run.RunId], default))[next.Run.RunId].Selection);
    }

    [Theory]
    [InlineData("foreign_root", "subagent_not_found")]
    [InlineData("invalid_pin", "provider_selection_invalid")]
    public async Task Choice_a_child_cannot_use_is_refused_and_not_stored(string failure, string code)
    {
        await using var fixture = await HarnessStoreTestFixture.CreateAsync();
        var (root, _, agents, _, events) = await SpawnAsync(fixture);
        var target = root.Run.RunId;
        if (failure == "foreign_root") target = new("run_" + new string('9', 32));
        var selection = failure == "invalid_pin" ? Chosen with { BaseUri = "ftp://example.invalid/" } : Chosen;
        var error = await Assert.ThrowsAsync<HarnessStoreException>(() => agents.SetModelOverrideAsync(
            target, "agent_one", selection, "high", HarnessStoreTestFixture.Timestamp, default));
        Assert.Equal(code, error.Code);
        Assert.Null(Assert.Single((await new SqliteSubagentSnapshotReader(fixture.Options, fixture.PayloadStore)
            .ReadAsync(root.Run.RunId, default)).Agents).PendingModel);
    }

    [Fact]
    public async Task A_stopped_or_root_ended_child_can_still_choose_its_next_attempt_model()
    {
        await using var fixture = await HarnessStoreTestFixture.CreateAsync();
        var (root, _, agents, _, events) = await SpawnAsync(fixture);
        await agents.CancelFamilyAsync(root.Run.RunId, default);
        await agents.SetModelOverrideAsync(root.Run.RunId, "agent_one", Chosen, "high", HarnessStoreTestFixture.Timestamp, default);
        var pending = Assert.Single((await new SqliteSubagentSnapshotReader(fixture.Options, fixture.PayloadStore)
            .ReadAsync(root.Run.RunId, default)).Agents).PendingModel;
        Assert.Equal(("Anthropic", "chosen-model", "high"), (pending!.Backend, pending.Model, pending.ReasoningEffort));
        await agents.ClearModelOverrideAsync(root.Run.RunId, "agent_one", default);
        await events.CommitAsync(SubagentAdmission.CreateTerminalCommit(root.Run,
            new("evt_" + new string('a', 32)), false, "fixture_failure", HarnessStoreTestFixture.Timestamp), default);
        await agents.SetModelOverrideAsync(root.Run.RunId, "agent_one", Chosen, "high", HarnessStoreTestFixture.Timestamp, default);
        Assert.NotNull(Assert.Single((await new SqliteSubagentSnapshotReader(fixture.Options, fixture.PayloadStore)
            .ReadAsync(root.Run.RunId, default)).Agents).PendingModel);
    }

    private static async Task<(NewAgentRun Root, NewAgentRun First, SqliteSubagentStore Agents,
        SqliteAgentRunProviderSelectionStore Pins, SqliteHarnessEventStore Events)> SpawnAsync(HarnessStoreTestFixture fixture)
    {
        await fixture.RegisterWorkspaceAsync(1);
        var events = fixture.CreateEventStore();
        var root = fixture.NewRun(1, 1, 1);
        await events.TryCreateRunAsync(root, default);
        var agents = new SqliteSubagentStore(fixture.Options, fixture.PayloadStore);
        var first = fixture.NewRun(2, 2, 1);
        await agents.CreateAsync(new("agent_one", root.Run.RunId, "spawn_one", SubagentRole.Review, first), default);
        var pins = new SqliteAgentRunProviderSelectionStore(fixture.Options);
        await pins.PinAsync(first.Run.RunId, Original, default);
        return (root, first, agents, pins, events);
    }
}
