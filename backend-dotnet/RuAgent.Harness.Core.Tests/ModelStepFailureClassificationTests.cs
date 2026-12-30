using RuAgent.Harness.Core.Context;
using RuAgent.Harness.Core.Persistence;
using RuAgent.Harness.Core.Prompting;
using RuAgent.Harness.Core.Tests.Fakes;
using RuAgent.Protocol;
using Xunit;
using RuAgent.Protocol.Harness;

namespace RuAgent.Harness.Core.Tests;

public sealed class ModelStepFailureClassificationTests
{
    private static readonly DateTimeOffset Epoch =
        new(2026, 8, 29, 8, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Stable_carrier_code_reaches_the_run_unchanged()
    {
        var store = new InMemoryHarnessEventStore();
        store.Seed(Run());
        var coordinator = CreateCoordinator(new ThrowingRunner(new StableError("catalog_unauthorized")), store);

        var error = await Assert.ThrowsAsync<StableError>(() =>
            coordinator.RunOneStepAsync(RunId(), CancellationToken.None));

        Assert.Equal("catalog_unauthorized", error.StepErrorCode);
        AssertFailedWith(store, "catalog_unauthorized");
    }

    [Fact]
    public async Task Unstable_carrier_code_falls_back_to_model_failed()
    {
        var store = new InMemoryHarnessEventStore();
        store.Seed(Run());
        var coordinator = CreateCoordinator(new ThrowingRunner(new StableError("Bogus Code!")), store);

        await Assert.ThrowsAsync<StableError>(() =>
            coordinator.RunOneStepAsync(RunId(), CancellationToken.None));

        AssertFailedWith(store, "model_failed");
    }

    [Fact]
    public async Task Plain_exception_stays_model_failed()
    {
        var store = new InMemoryHarnessEventStore();
        store.Seed(Run());
        var coordinator = CreateCoordinator(new ThrowingRunner(new InvalidOperationException("boom")), store);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            coordinator.RunOneStepAsync(RunId(), CancellationToken.None));

        AssertFailedWith(store, "model_failed");
    }

    [Theory]
    [InlineData("model_tool_call_invalid")]
    [InlineData("model_tool_call_unavailable")]
    [InlineData("invalid_selection")]
    public async Task Model_repairable_code_routes_to_the_recovery_exception_when_notes_are_spent(
        string code)
    {
        var store = new InMemoryHarnessEventStore();
        store.Seed(Run());
        var notes = Enumerable.Range(0, AgentRecoveryNotes.MaximumModelRepairableNotes)
            .Select(index => ModelContextEntry.Text(
                $"note-{index}",
                index + 1,
                ModelContextRole.System,
                AgentRecoveryNotes.BuildModelRepairableNote("invalid_selection")))
            .ToArray();
        var coordinator = CreateCoordinator(
            new ThrowingRunner(new StableError(code)),
            store,
            new FixedContextSource(notes));

        var error = await Assert.ThrowsAsync<ModelRepairableStepException>(() =>
            coordinator.RunOneStepAsync(RunId(), CancellationToken.None));

        Assert.Equal(code, error.Code);
        Assert.IsType<StableError>(error.InnerException);
        AssertFailedWith(store, code);
    }

    [Fact]
    public void Unknown_tool_guidance_names_the_advertised_tool_list()
    {
        var unavailable = AgentRecoveryNotes.BuildModelRepairableNote("model_tool_call_unavailable");

        Assert.Contains("advertised tool list", unavailable, StringComparison.Ordinal);
        Assert.Contains("model_tool_call_unavailable", unavailable, StringComparison.Ordinal);
        // The model step no longer raises capability_unavailable; an unadvertised call,
        // native or written out, is model_tool_call_unavailable.
        Assert.False(AgentRecoveryNotes.IsModelRepairableCode("capability_unavailable"));
        Assert.DoesNotContain("provider", unavailable, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Rejected_size_guidance_names_both_limits_and_says_to_split_or_shorten()
    {
        var invalid = AgentRecoveryNotes.BuildModelRepairableNote("model_tool_call_invalid");
        Assert.Contains("complete JSON arguments", invalid, StringComparison.Ordinal);
        Assert.Contains("shorten", invalid, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("split", invalid, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("1 MiB", invalid, StringComparison.Ordinal);
        Assert.Contains(AgentToolArgumentLimits.MaximumContentChars.ToString(System.Globalization.CultureInfo.InvariantCulture), invalid, StringComparison.Ordinal);

        // A written-out call that was too large to parse gets the same repair advice.
        var selection = AgentRecoveryNotes.BuildModelRepairableNote("invalid_selection");
        Assert.Contains("native tool-calling interface", selection, StringComparison.Ordinal);
        Assert.Contains("split", selection, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("1 MiB", selection, StringComparison.Ordinal);

        // The unavailable-tool note stays about the advertised list and tool identity.
        var unavailable = AgentRecoveryNotes.BuildModelRepairableNote("model_tool_call_unavailable");
        Assert.DoesNotContain("1 MiB", unavailable, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("provider_rate_limited")]
    [InlineData("provider_quota_exhausted")]
    [InlineData("provider_timeout")]
    [InlineData("provider_server_error")]
    [InlineData("provider_transport_error")]
    public async Task Recoverable_provider_code_fails_the_run_without_a_continue_gate(string code)
    {
        var store = new InMemoryHarnessEventStore();
        store.Seed(Run());
        var coordinator = CreateCoordinator(new ThrowingRunner(new StableError(code)), store);

        var result = await coordinator.RunOneStepAsync(RunId(), CancellationToken.None);

        Assert.Equal(HarnessRunState.Failed, result.Run.State);
        Assert.Equal(code, result.ErrorCode);
        Assert.Equal(code, result.Run.TerminalErrorCode);
        var events = store.Commits.SelectMany(commit => commit.Events).ToArray();
        Assert.DoesNotContain(events, item =>
            item.Kind == HarnessEventKind.RunStateChanged && item.SafeCode == "waiting_user");
        Assert.DoesNotContain(events, item =>
            item.Kind == HarnessEventKind.ContinueRequested);
        Assert.Contains(events, item => item.Kind == HarnessEventKind.RunFailed);
    }

    [Fact]
    public void Exhausted_quota_requires_operator_action_instead_of_transient_retries()
    {
        Assert.False(ProviderTransientPauseException.IsProviderTransientCode("provider_quota_exhausted"));
        Assert.True(ProviderTransientPauseException.EndsRunWithProviderCode("provider_quota_exhausted"));
    }

    [Theory]
    [InlineData("provider_auth")]
    [InlineData("provider_bootstrap_failed")]
    [InlineData("prompt_contract_invalid")]
    [InlineData("model_history_invalid")]
    [InlineData("invalid_request")]
    [InlineData("capability_denied")]
    [InlineData("image_payload_unavailable")]
    [InlineData("protocol_failure")]
    [InlineData("tool_contract_mismatch")]
    public async Task Non_repairable_stable_codes_still_fail_through_the_base_path(string code)
    {
        var store = new InMemoryHarnessEventStore();
        store.Seed(Run());
        var coordinator = CreateCoordinator(new ThrowingRunner(new StableError(code)), store);

        var error = await Assert.ThrowsAsync<StableError>(() =>
            coordinator.RunOneStepAsync(RunId(), CancellationToken.None));

        Assert.Equal(code, error.StepErrorCode);
        AssertFailedWith(store, code);
    }

    private static void AssertFailedWith(InMemoryHarnessEventStore store, string code)
    {
        var run = store.GetRunAsync(RunId(), CancellationToken.None).GetAwaiter().GetResult();
        Assert.Equal(HarnessRunState.Failed, run!.State);
        Assert.Contains(
            store.Commits.SelectMany(commit => commit.Events),
            item => item.Kind == HarnessEventKind.RunFailed && item.SafeCode == code);
    }

    private static AgentRunCoordinator CreateCoordinator(
        IModelStepRunner model,
        InMemoryHarnessEventStore store,
        IModelContextSource? contextSource = null) =>
        new(
            model,
            new FakeToolGateway(),
            store,
            new AgentContextAssembler(contextSource ?? new EmptyContextSource()),
            new CryptographicIdGenerator(),
            new SystemTimeProvider(),
            new ToolCallScheduler(),
            new TransientFrameBuffer(32),
            promptContextProvider: new FakeSystemPromptContextProvider());

    private static AgentRun Run() =>
        new(
            RunId(),
            new SessionId(new string('1', 32)),
            new WorkspaceId("ws_" + new string('2', 32)),
            new HarnessRunStatus(HarnessRunState.Running),
            version: 0,
            lastSequence: 0,
            budgetWindow: 1,
            modelStepsInWindow: 0,
            toolCallsInWindow: 0,
            AgentPermissionPreset.Standard,
            policySnapshotVersion: 1,
            policySnapshotSha256: new string('a', 64),
            createdAt: Epoch,
            updatedAt: Epoch);

    private static RunId RunId() => new("run_" + new string('3', 32));

    private sealed class ThrowingRunner(Exception failure) : IModelStepRunner
    {
        public Task<ModelStepResult> RunStepAsync(
            ModelStepRequest request,
            Func<AssistantDelta, ValueTask> publishDelta,
            CancellationToken cancellationToken) =>
            Task.FromException<ModelStepResult>(failure);
    }

    private sealed class StableError(string code) : Exception(code), IStableStepError
    {
        public string StepErrorCode { get; } = code;
    }

    private sealed class EmptyContextSource : IModelContextSource
    {
        public Task<ModelContextSourceSnapshot> LoadAsync(
            RunId runId,
            CancellationToken cancellationToken) =>
            Task.FromResult(new ModelContextSourceSnapshot(
                Array.Empty<ModelContextEntry>(),
                Array.Empty<ModelContextEntry>()));
    }

    private sealed class FixedContextSource(params ModelContextEntry[] entries) : IModelContextSource
    {
        public Task<ModelContextSourceSnapshot> LoadAsync(
            RunId runId,
            CancellationToken cancellationToken) =>
            Task.FromResult(new ModelContextSourceSnapshot(
                Array.Empty<ModelContextEntry>(),
                entries));
    }
}
