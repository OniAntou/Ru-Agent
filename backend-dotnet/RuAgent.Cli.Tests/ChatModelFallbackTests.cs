using System.Collections.Immutable;
using System.Text.Json;
using RuAgent.Cli.Chat;
using RuAgent.Protocol.Harness;
using Xunit;

namespace RuAgent.Cli.Tests;

/// <summary>The terminal side of the user's model fallback chain (ADR 0066).</summary>
public sealed class ChatModelFallbackTests
{
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(5);

    private static GetAgentRunResponse Run(string fallbackJson) => JsonSerializer.Deserialize<GetAgentRunResponse>($$"""
        {"run_id":"run_b","session_id":"s","workspace_id":"w","status":"completed","history_wait_kind":null,
         "preset":"standard","policy_snapshot_version":1,"policy_snapshot_sha256":"x","version":1,"last_sequence":1,
         "created_at":"2026-01-01T00:00:00Z","updated_at":"2026-01-01T00:00:00Z","terminal_at":"2026-01-01T00:00:01Z",
         "terminal_error_code":null,"provider_backend":"ChatGPT","provider_model":"model-b"{{fallbackJson}}}
        """)!;

    [Fact]
    public void Reopened_fallback_turn_draws_its_first_prompt_as_the_model_change_and_keeps_later_steers()
    {
        var turn = new ChatReplayTurn("run_b", ["fix the bug", "also add a test"], ["done"],
            Run(""","model_fallback":{"of_run_id":"run_a","hop":1,"source_code":"provider_quota_exhausted"}"""));

        var (notice, prompts) = ChatSessionTurnReplay.PromptRows(turn);

        Assert.Equal("model fallback · switched to model-b · ChatGPT plan · quota ran out", notice);
        Assert.Equal(["also add a test"], prompts.ToArray());
    }

    [Fact]
    public void An_ordinary_turn_keeps_every_prompt()
    {
        var turn = new ChatReplayTurn("run_b", ["hello"], ["hi"], Run(""));

        var (notice, prompts) = ChatSessionTurnReplay.PromptRows(turn);

        Assert.Null(notice);
        Assert.Equal(["hello"], prompts.ToArray());
    }

    [Theory]
    [InlineData("model-b", "low", "high", true)]
    [InlineData("model-b", "default", "high", true)]
    [InlineData("model-b", "max", "high", false)]
    [InlineData("model-b", "high", "high", false)]
    [InlineData("model-a", "low", "high", false)]
    public void The_chat_takes_the_chain_effort_only_when_the_fallback_model_offers_it(
        string snapshotModel, string effort, string saved, bool expected)
    {
        var snapshot = new RuAgent.Client.ModelReasoningSnapshot("identity-1", snapshotModel, saved, "levels", ["low", "high"]);

        Assert.Equal(expected, ChatSessionFallbackEffort.ShouldSave(snapshot, "model-b", effort));
    }

    [Fact]
    public async Task Queued_prompts_follow_the_chat_to_the_fallback_model()
    {
        var errors = new StringWriter();
        var view = new PlainChatView(errors, "workspace");
        var engine = new ChatSessionEngine(view);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = new List<(string Prompt, string Backend, string Model)>();
        var backend = "models.dev:openai";
        engine.SetSubmissionSnapshotFactory(line => ChatSubmissionSnapshot.Create(
            line, string.Empty, string.Empty, string.Empty, backend,
            line == "other" ? "model-c" : "model-a", [], []));
        engine.SetSubmissionHandler(async (submission, ct) =>
        {
            lock (started) started.Add((submission.Prompt, submission.Backend, submission.Model));
            if (submission.Prompt == "working") { entered.TrySetResult(); await release.Task.WaitAsync(ct); }
        });

        view.InputText = "working";
        engine.Submit();
        await entered.Task.WaitAsync(Deadline);
        view.InputText = "next";
        engine.QueueSubmit();
        view.InputText = "other";
        engine.QueueSubmit();

        engine.RepointQueued("models.dev:openai", "model-a", "ChatGPT", "model-b");
        release.TrySetResult();
        await engine.WaitForIdleAsync(default).WaitAsync(Deadline);
        engine.Stop();
        await engine.Completion.WaitAsync(Deadline);

        Assert.Equal(
            [("working", "models.dev:openai", "model-a"), ("next", "ChatGPT", "model-b"), ("other", "models.dev:openai", "model-c")],
            started.ToArray());
    }
}
