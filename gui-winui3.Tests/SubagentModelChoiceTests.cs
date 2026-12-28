using RuAgent.Protocol.Subagents;
using RuApp.Models;
using RuApp.Services;
using Xunit;

namespace RuApp.Tests;

/// <summary>The subagent composer's model choice for a child's next attempt (ADR 0022 amendment).</summary>
public sealed class SubagentModelChoiceTests
{
    private static SubagentAttemptSummary Attempt(int number, string status = "completed", string? effort = null) =>
        new($"run_{number}", number, status, 1, "anthropic", $"model-{number}", "messages", null, Backend: "Anthropic",
            ReasoningEffort: effort);

    private static SubagentSummary Agent(int attempts = 1, bool canceled = false, bool detached = false,
        SubagentPendingModelSummary? pending = null) =>
        new("agent_one", "coding", "Fix it", canceled, Enumerable.Range(1, attempts).Select(n => Attempt(n)).ToArray(), [],
            Detached: detached, PendingModel: pending);

    private static readonly SubagentPendingModelSummary Pending =
        new("OpenAI", "openai", "chosen", "responses", "high", DateTimeOffset.UnixEpoch);

    [Fact]
    public void Next_attempt_uses_the_pending_choice_else_the_latest_pin()
    {
        Assert.Equal(new SubagentModelChoice.Next("Anthropic", "model-2", null, false), SubagentModelChoice.For(Agent(attempts: 2)));
        Assert.Equal(new SubagentModelChoice.Next("OpenAI", "chosen", "high", true), SubagentModelChoice.For(Agent(pending: Pending)));
        // The latest attempt's recorded effort; a pin from before it was recorded has none.
        var recorded = Agent() with { Attempts = [Attempt(1, effort: "medium")] };
        Assert.Equal(new SubagentModelChoice.Next("Anthropic", "model-1", "medium", false), SubagentModelChoice.For(recorded));
    }

    [Theory]
    [InlineData(1, false, false, "running", null)]
    [InlineData(1, true, false, "running", "Cancelled subagents don't run again")]
    [InlineData(3, false, false, "running", "This subagent has no runs left")]
    [InlineData(1, false, false, "completed", "The main run has ended")]
    // The Host marks an ended root's children canceled, finished ones included: the root is the reason.
    [InlineData(1, true, false, "completed", "The main run has ended")]
    [InlineData(1, true, false, "failed", "The main run has ended")]
    [InlineData(1, true, false, "interrupted", "The main run has ended")]
    [InlineData(1, false, true, "failed", null)]
    [InlineData(1, false, true, "interrupted", null)]
    [InlineData(1, false, true, "completed", null)]
    [InlineData(1, false, true, "cancelled", "The main run has ended")]
    public void Choice_is_offered_only_while_the_child_can_run_again(int attempts, bool canceled, bool detached,
        string rootStatus, string? blocked) =>
        Assert.Equal(blocked, SubagentModelChoice.Blocked(Agent(attempts, canceled, detached), rootStatus));

    [Fact]
    public void Status_says_when_the_choice_applies()
    {
        Assert.Equal("Next run: chosen · high", SubagentModelChoice.Status(SubagentModelChoice.For(Agent(pending: Pending)), null));
        Assert.Equal("Used if the main agent follows up", SubagentModelChoice.Status(SubagentModelChoice.For(Agent()), null));
        Assert.Equal("The main run has ended", SubagentModelChoice.Status(SubagentModelChoice.For(Agent()), "The main run has ended"));
    }

    [Fact]
    public void A_pending_choice_is_visibly_captioned_as_the_next_run()
    {
        Assert.Equal("Next run", SubagentModelChoice.Caption(SubagentModelChoice.For(Agent(pending: Pending))));
        Assert.Equal("", SubagentModelChoice.Caption(SubagentModelChoice.For(Agent())));
    }

    [Fact]
    public void New_model_keeps_an_offered_effort_and_otherwise_uses_the_default()
    {
        ProviderReasoningOption[] offered = [new("default", "default"), new("high", "High"), new("max", "Max", IsEnabled: false)];
        Assert.Equal("high", SubagentModelChoice.EffortForNewModel("high", offered));
        Assert.Equal("HIGH", SubagentModelChoice.EffortForNewModel("HIGH", offered));
        Assert.Equal("default", SubagentModelChoice.EffortForNewModel("max", offered));
        Assert.Equal("default", SubagentModelChoice.EffortForNewModel("low", offered));
        Assert.Equal("default", SubagentModelChoice.EffortForNewModel(null, offered));
    }

    [Theory]
    // The picker names a choice key ("anthropic") where the Host names the normalized backend.
    [InlineData("anthropic", "model-2", true)]
    [InlineData("Anthropic", "model-2", true)]
    [InlineData("anthropic", "model-1", false)]
    [InlineData("openai", "model-2", false)]
    public void Picking_the_latest_attempts_model_returns_to_its_pin(string backend, string model, bool returns) =>
        Assert.Equal(returns, SubagentModelChoice.ReturnsToPin(Agent(attempts: 2), backend, model));

    [Theory]
    [InlineData("subagent_attempt_limit", "This subagent has no runs left.")]
    [InlineData("reasoning_unsupported", "That model doesn't offer this reasoning effort.")]
    [InlineData("subagent_model_unavailable_signed_in", "That model isn't available from a signed-in provider.")]
    [InlineData("something_new", "Couldn't change the subagent's model. Try again.")]
    public void Refusals_read_as_sentences(string code, string sentence) =>
        Assert.Equal(sentence, SubagentModelChoice.Failure(code));
}
