using System.Text.Json;
using RuAgent.Protocol.Harness;
using RuApp.Models;
using RuApp.Services;
using Xunit;

namespace RuApp.Tests;

/// <summary>The GUI side of the user's model fallback chain (ADR 0066).</summary>
public sealed class ModelFallbackPresentationTests
{
    private static SessionRunReplay Run(string id, string? notice = null) =>
        new(id, [], [], ModelFallbackNotice: notice);

    [Fact]
    public void Fallback_run_draws_its_first_prompt_as_one_notice_and_keeps_later_user_rows()
    {
        var rows = SessionTranscriptBuilder.Build(
            [new("user", "fix the bug", "a"),
             new("user", "fix the bug", "b"), new("user", "also add a test", "b"),
             new("assistant", "done", "b")],
            [Run("a"), Run("b", ModelFallbackPresentation.Notice("model-b", "ChatGPT", "provider_quota_exhausted"))]);

        Assert.Equal(new[] { "user", ModelFallbackPresentation.Role, "user", "assistant" }, rows.Select(row => row.Role));
        Assert.Equal("fix the bug", rows[0].Content);
        Assert.Equal("Switched to model-b · ChatGPT plan: quota ran out.", rows[1].Content);
        Assert.Equal("Model fallback", rows[1].RoleLabel);
        Assert.Equal("also add a test", rows[2].Content);
    }

    [Fact]
    public void A_run_that_is_not_a_fallback_keeps_its_prompt()
    {
        var rows = SessionTranscriptBuilder.Build(
            [new("user", "hello", "a"), new("assistant", "hi", "a")],
            [Run("a")]);

        Assert.Equal(new[] { "user", "assistant" }, rows.Select(row => row.Role));
    }

    [Theory]
    [InlineData("provider_payment_required", "Switched to m · opencode: the account needs credit.")]
    [InlineData("provider_rate_limited", "Switched to m · opencode: still rate limited after retries.")]
    [InlineData("other", "Switched to m · opencode: a usage limit was reached.")]
    public void Notice_names_the_model_its_provider_and_why(string code, string expected) =>
        Assert.Equal(expected, ModelFallbackPresentation.Notice("m", "models.dev:opencode", code));

    [Theory]
    // The same model on another provider must not read as a switch to itself.
    [InlineData("models.dev:openrouter", "Switched to gpt-5 · openrouter: quota ran out.")]
    [InlineData("custom:work", "Switched to gpt-5 · work: quota ran out.")]
    [InlineData("OpenAI", "Switched to gpt-5 · OpenAI: quota ran out.")]
    [InlineData(null, "Switched to gpt-5: quota ran out.")]
    public void Notice_tells_providers_apart(string? backend, string expected) =>
        Assert.Equal(expected, ModelFallbackPresentation.Notice("gpt-5", backend, "provider_quota_exhausted"));

    [Fact]
    public void Repoint_moves_only_turns_queued_under_the_exhausted_model()
    {
        var a = new CreateRunProviderSelection("models.dev:openai", "model-a");
        var b = new CreateRunProviderSelection("ChatGPT", "model-b");
        var other = new CreateRunProviderSelection("models.dev:anthropic", "model-c");
        var queue = new AgentTurnQueue();
        queue.TryEnqueue("one", "one", null, a);
        queue.TryEnqueue("two", "two", null, other);
        queue.TryEnqueue("three", "three", null, a);

        queue.Repoint(a, b);

        Assert.Equal(new[] { b, other, b }, queue.Items.Select(item => item.ProviderSelection));
        Assert.Equal(new[] { "one", "two", "three" }, queue.Items.Select(item => item.Text));
    }

    [Fact]
    public void Chain_setting_reads_saves_and_clears_the_wire_shape()
    {
        using var saved = JsonDocument.Parse(
            """{"model_fallback_chain":[{"backend":"models.dev:openai","model":"b"},{"backend":"ChatGPT","model":"c"}]}""");
        Assert.Equal(
            new[] { new ModelFallbackEntry("models.dev:openai", "b"), new ModelFallbackEntry("ChatGPT", "c") },
            ModelFallbackChainSetting.Read(saved.RootElement));

        using var missing = JsonDocument.Parse("""{"backend":"OpenAI"}""");
        Assert.Empty(ModelFallbackChainSetting.Read(missing.RootElement));
        using var malformed = JsonDocument.Parse("""{"model_fallback_chain":[{"backend":"x"}]}""");
        Assert.Empty(ModelFallbackChainSetting.Read(malformed.RootElement));

        Assert.Equal(
            """{"model_fallback_chain":[{"backend":"ChatGPT","model":"c"}]}""",
            ModelFallbackChainSetting.Payload([new("ChatGPT", "c")]).ToJsonString());
        Assert.Equal("""{"model_fallback_chain":null}""", ModelFallbackChainSetting.Payload([]).ToJsonString());
    }

    [Fact]
    public void Chain_rows_skip_blank_and_repeated_models()
    {
        var chain = ModelFallbackChainSetting.FromRows(
            [("models.dev:openai", " b "), (null, "c"), ("models.dev:openai", "b"), ("ChatGPT", "")]);

        Assert.Equal(new[] { new ModelFallbackEntry("models.dev:openai", "b") }, chain);
    }

    [Fact]
    public void Chain_setting_allows_four_fallbacks_and_rejects_five()
    {
        Assert.Equal(4, ModelFallbackChainSetting.MaximumEntries);
        using var four = JsonDocument.Parse(
            """{"model_fallback_chain":[{"backend":"OpenAI","model":"m1"},{"backend":"OpenAI","model":"m2"},{"backend":"OpenAI","model":"m3"},{"backend":"OpenAI","model":"m4"}]}""");
        Assert.Equal(["m1", "m2", "m3", "m4"],
            ModelFallbackChainSetting.Read(four.RootElement).Select(entry => entry.Model));

        using var five = JsonDocument.Parse(
            """{"model_fallback_chain":[{"backend":"OpenAI","model":"m1"},{"backend":"OpenAI","model":"m2"},{"backend":"OpenAI","model":"m3"},{"backend":"OpenAI","model":"m4"},{"backend":"OpenAI","model":"m5"}]}""");
        Assert.Empty(ModelFallbackChainSetting.Read(five.RootElement));

        var rows = Enumerable.Range(1, 5).Select(index => ((string?)"OpenAI", (string?)$"m{index}")).ToArray();
        var chain = ModelFallbackChainSetting.FromRows(rows);
        Assert.Equal(["m1", "m2", "m3", "m4"], chain.Select(entry => entry.Model));
        Assert.Equal(["m1", "m2", "m3", "m4"],
            ModelFallbackChainSetting.FromRows(chain.Select(entry => ((string?)entry.Backend, (string?)entry.Model, entry.ReasoningEffort)))
                .Select(entry => entry.Model));
    }

    [Theory]
    [InlineData(1, "OpenAI", "gpt-5", true)]
    [InlineData(0, "OpenAI", "gpt-5", false)]
    [InlineData(1, "models.dev:openrouter", "gpt-5", false)]
    [InlineData(1, " OpenAI ", " gpt-5 ", true)]
    public void A_pick_that_repeats_another_row_is_caught_by_the_pair(int index, string backend, string model, bool repeats) =>
        Assert.Equal(repeats, ModelFallbackChainSetting.RepeatsAnotherRow(
            [new("OpenAI", "gpt-5"), new("Anthropic", "claude")], index, backend, model));

    [Fact]
    public void Each_fallback_keeps_its_own_effort_and_default_is_no_choice()
    {
        using var saved = System.Text.Json.JsonDocument.Parse(
            """{"model_fallback_chain":[{"backend":"OpenAI","model":"a","reasoning_effort":"high"},{"backend":"Anthropic","model":"b"}]}""");

        var chain = ModelFallbackChainSetting.Read(saved.RootElement);

        Assert.Equal([new ModelFallbackEntry("OpenAI", "a", "high"), new ModelFallbackEntry("Anthropic", "b")], chain);
        Assert.Equal(
            """{"model_fallback_chain":[{"backend":"OpenAI","model":"a","reasoning_effort":"high"},{"backend":"Anthropic","model":"b"}]}""",
            ModelFallbackChainSetting.Payload([chain[0], chain[1] with { ReasoningEffort = "default" }]).ToJsonString());
    }

    [Fact]
    public void The_same_model_with_another_effort_is_still_a_repeat()
    {
        IReadOnlyList<ModelFallbackEntry> chain = [new("OpenAI", "a", "high"), new("Anthropic", "b")];

        Assert.True(ModelFallbackChainSetting.RepeatsAnotherRow(chain, 1, "OpenAI", "a"));
        Assert.Equal([new ModelFallbackEntry("OpenAI", "a", "low")],
            ModelFallbackChainSetting.FromRows([("OpenAI", "a", "low"), ("OpenAI", "a", "high")]));
    }
}
