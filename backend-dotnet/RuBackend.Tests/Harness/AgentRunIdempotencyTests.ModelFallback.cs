using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using RuAgent.Harness.Core;
using RuAgent.Harness.Core.Persistence;
using RuAgent.Harness.Persistence;
using RuBackend.Business.Settings;
using RuBackend.Harness;
using RuBackend.Providers;
using Xunit;

namespace RuBackend.Tests.Harness;

/// <summary>Model fallback runs (ADR 0066): the Host decides, the client only names the failed run.</summary>
public sealed partial class AgentRunIdempotencyTests
{
    [Fact]
    public async Task Fallback_repeats_the_failed_request_on_the_next_model_once()
    {
        using var tmp = TempWorkspace.Create();
        using var factory = FallbackFactory(tmp, new Candidates());
        using var client = factory.CreateAuthenticatedClient();
        var session = await CreateSessionAsync(client);
        var failed = await CreateFailedRunAsync(factory, client, session, tmp.Path, "provider_quota_exhausted",
            ("Anthropic", "model-b"), ("OpenAI", "model-c"));
        Assert.True((await GetRunAsync(client, failed)).GetProperty("model_fallback_available").GetBoolean());

        using var created = await PostFallbackAsync(client, session, tmp.Path, failed, "client-key-1");
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var body = await created.Content.ReadFromJsonAsync<JsonElement>();
        var fallbackRun = new RunId(body.GetProperty("run_id").GetString()!);
        Assert.Equal("Anthropic", body.GetProperty("provider_backend").GetString());
        Assert.Equal("model-b", body.GetProperty("provider_model").GetString());
        Assert.Equal(failed.Value, body.GetProperty("model_fallback").GetProperty("of_run_id").GetString());
        Assert.Equal(1, body.GetProperty("model_fallback").GetProperty("hop").GetInt32());
        Assert.Equal("provider_quota_exhausted", body.GetProperty("model_fallback").GetProperty("source_code").GetString());
        // The chain names no effort for model-b, so the fallback runs on the provider's own.
        Assert.Equal("default", body.GetProperty("model_fallback").GetProperty("reasoning_effort").GetString());

        var selections = factory.Services.GetRequiredService<SqliteAgentRunProviderSelectionStore>();
        Assert.Equal(new RunProviderIntent("Anthropic", "model-b"), await selections.GetIntentAsync(fallbackRun, default));
        var record = await selections.GetModelFallbackAsync(fallbackRun, default);
        Assert.Equal([new ModelFallbackCandidate(new RunProviderIntent("OpenAI", "model-c"))], record!.Remaining);
        Assert.Equal("repeat this request", await ReadPromptAsync(factory, fallbackRun));
        var note = await ReadModelNoteAsync(factory, fallbackRun);
        Assert.Contains("provider_quota_exhausted", note, StringComparison.Ordinal);
        Assert.Contains("model-b", note, StringComparison.Ordinal);

        // A second client asking for the same fallback replays the run instead of starting another.
        using var replay = await PostFallbackAsync(client, session, tmp.Path, failed, "client-key-2");
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        Assert.Equal(fallbackRun.Value, (await replay.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("run_id").GetString());
        Assert.False((await GetRunAsync(client, failed)).TryGetProperty("model_fallback_available", out _));
        Assert.Equal(failed.Value, (await GetRunAsync(client, fallbackRun)).GetProperty("model_fallback").GetProperty("of_run_id").GetString());

        using var listed = await client.GetAsync($"/agent/v1/sessions/{session}/runs");
        var runs = (await listed.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("items").EnumerateArray().ToArray();
        Assert.Contains(runs, run => run.GetProperty("run_id").GetString() == fallbackRun.Value
            && run.GetProperty("model_fallback").GetProperty("hop").GetInt32() == 1);
    }

    [Fact]
    public async Task Fallback_names_the_effort_its_chain_gave_the_model()
    {
        using var tmp = TempWorkspace.Create();
        using var factory = FallbackFactory(tmp, new Candidates());
        using var client = factory.CreateAuthenticatedClient();
        var session = await CreateSessionAsync(client);
        var failed = await CreateFailedRunAsync(factory, client, session, tmp.Path, "provider_payment_required",
            [new ModelFallbackCandidate(new RunProviderIntent("Anthropic", "model-b"), "low")],
            withImage: false, sourceSeesImages: false);

        using var created = await PostFallbackAsync(client, session, tmp.Path, failed, "effort-key");
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var body = await created.Content.ReadFromJsonAsync<JsonElement>();
        var fallbackRun = body.GetProperty("run_id").GetString()!;
        using var replay = await PostFallbackAsync(client, session, tmp.Path, failed, "effort-key-2");
        using var listed = await client.GetAsync($"/agent/v1/sessions/{session}/runs");
        var listedRun = (await listed.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("items").EnumerateArray()
            .Single(run => run.GetProperty("run_id").GetString() == fallbackRun);

        // Create, replay, read and list all name the same effort, before the run's first step pins it.
        Assert.Equal("low", body.GetProperty("model_fallback").GetProperty("reasoning_effort").GetString());
        Assert.Equal("low", (await replay.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("model_fallback").GetProperty("reasoning_effort").GetString());
        Assert.Equal("low", (await GetRunAsync(client, new RunId(fallbackRun)))
            .GetProperty("model_fallback").GetProperty("reasoning_effort").GetString());
        Assert.Equal("low", listedRun.GetProperty("model_fallback").GetProperty("reasoning_effort").GetString());
        Assert.False((await GetRunAsync(client, failed)).TryGetProperty("model_fallback", out _));
    }

    [Fact]
    public async Task Fallback_skips_a_model_it_cannot_pin_without_spending_a_hop()
    {
        using var tmp = TempWorkspace.Create();
        using var factory = FallbackFactory(tmp, new Candidates("model-b"));
        using var client = factory.CreateAuthenticatedClient();
        var session = await CreateSessionAsync(client);
        var failed = await CreateFailedRunAsync(factory, client, session, tmp.Path, "provider_rate_limited",
            ("Anthropic", "model-b"), ("OpenAI", "model-c"));

        using var created = await PostFallbackAsync(client, session, tmp.Path, failed, "skip-key");
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var body = await created.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("model-c", body.GetProperty("provider_model").GetString());
        // The skipped model never ran, so the model that answered is the first fallback (hop 1).
        Assert.Equal(1, body.GetProperty("model_fallback").GetProperty("hop").GetInt32());
        var selections = factory.Services.GetRequiredService<SqliteAgentRunProviderSelectionStore>();
        var record = await selections.GetModelFallbackAsync(new RunId(body.GetProperty("run_id").GetString()!), default);
        Assert.Empty(record!.Remaining);
    }

    [Fact]
    public async Task A_chain_of_four_fallbacks_skips_an_unusable_first_candidate_and_still_reaches_the_rest()
    {
        using var tmp = TempWorkspace.Create();
        using var factory = FallbackFactory(tmp, new Candidates("model-b"));
        using var client = factory.CreateAuthenticatedClient();
        var session = await CreateSessionAsync(client);
        var failed = await CreateFailedRunAsync(factory, client, session, tmp.Path, "provider_quota_exhausted",
            ("OpenAI", "model-b"), ("OpenAI", "model-c"), ("OpenAI", "model-d"), ("OpenAI", "model-e"));
        var selections = factory.Services.GetRequiredService<SqliteAgentRunProviderSelectionStore>();
        var events = factory.Services.GetRequiredService<IHarnessEventStore>();

        using var first = await PostFallbackAsync(client, session, tmp.Path, failed, "skip-four-1");
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        var firstBody = await first.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("model-c", firstBody.GetProperty("provider_model").GetString());
        Assert.Equal(1, firstBody.GetProperty("model_fallback").GetProperty("hop").GetInt32());
        var firstRun = new RunId(firstBody.GetProperty("run_id").GetString()!);
        var firstRecord = (await selections.GetModelFallbackAsync(firstRun, default))!;
        Assert.Equal([new ModelFallbackCandidate(new RunProviderIntent("OpenAI", "model-d")),
            new ModelFallbackCandidate(new RunProviderIntent("OpenAI", "model-e"))], firstRecord.Remaining);

        await PinFallbackRunAsync(factory, firstRun, "model-c", 1, firstRecord.Remaining.ToArray());
        await new AgentRunFailureTransition(events).FailAsync(firstRun, "provider_rate_limited", default);

        using var second = await PostFallbackAsync(client, session, tmp.Path, firstRun, "skip-four-2");
        Assert.Equal(HttpStatusCode.Created, second.StatusCode);
        var secondBody = await second.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("model-d", secondBody.GetProperty("provider_model").GetString());
        Assert.Equal(2, secondBody.GetProperty("model_fallback").GetProperty("hop").GetInt32());
        var secondRun = new RunId(secondBody.GetProperty("run_id").GetString()!);
        var secondRecord = (await selections.GetModelFallbackAsync(secondRun, default))!;
        Assert.Equal([new ModelFallbackCandidate(new RunProviderIntent("OpenAI", "model-e"))], secondRecord.Remaining);

        await PinFallbackRunAsync(factory, secondRun, "model-d", 2, secondRecord.Remaining.ToArray());
        await new AgentRunFailureTransition(events).FailAsync(secondRun, "provider_payment_required", default);

        using var third = await PostFallbackAsync(client, session, tmp.Path, secondRun, "skip-four-3");
        Assert.Equal(HttpStatusCode.Created, third.StatusCode);
        var thirdBody = await third.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("model-e", thirdBody.GetProperty("provider_model").GetString());
        Assert.Equal(3, thirdBody.GetProperty("model_fallback").GetProperty("hop").GetInt32());
        var thirdRun = new RunId(thirdBody.GetProperty("run_id").GetString()!);
        Assert.Empty((await selections.GetModelFallbackAsync(thirdRun, default))!.Remaining);

        await PinFallbackRunAsync(factory, thirdRun, "model-e", 3, []);
        await new AgentRunFailureTransition(events).FailAsync(thirdRun, "provider_quota_exhausted", default);
        Assert.Equal("model_fallback_exhausted", await RefusalAsync(client, session, tmp.Path, thirdRun));
    }

    [Fact]
    public async Task Four_usable_fallbacks_run_in_order_through_hop_four_and_then_exhaust()
    {
        using var tmp = TempWorkspace.Create();
        using var factory = FallbackFactory(tmp, new Candidates());
        using var client = factory.CreateAuthenticatedClient();
        var session = await CreateSessionAsync(client);
        var failed = await CreateFailedRunAsync(factory, client, session, tmp.Path, "provider_quota_exhausted",
            ("OpenAI", "model-b"), ("OpenAI", "model-c"), ("OpenAI", "model-d"), ("OpenAI", "model-e"));
        var selections = factory.Services.GetRequiredService<SqliteAgentRunProviderSelectionStore>();
        var events = factory.Services.GetRequiredService<IHarnessEventStore>();
        var models = new[] { "model-b", "model-c", "model-d", "model-e" };
        var current = failed;

        for (var hop = 1; hop <= 4; hop++)
        {
            using var response = await PostFallbackAsync(client, session, tmp.Path, current, $"four-hops-{hop}");
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            var body = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(models[hop - 1], body.GetProperty("provider_model").GetString());
            Assert.Equal(hop, body.GetProperty("model_fallback").GetProperty("hop").GetInt32());
            current = new RunId(body.GetProperty("run_id").GetString()!);
            var record = (await selections.GetModelFallbackAsync(current, default))!;
            Assert.Equal(4 - hop, record.Remaining.Count);
            await PinFallbackRunAsync(factory, current, models[hop - 1], hop, record.Remaining.ToArray());
            await new AgentRunFailureTransition(events).FailAsync(current, "provider_quota_exhausted", default);
        }

        Assert.False((await GetRunAsync(client, current)).TryGetProperty("model_fallback_available", out _));
        Assert.Equal("model_fallback_exhausted", await RefusalAsync(client, session, tmp.Path, current));
    }

    [Theory]
    [InlineData("provider_timeout", "model_fallback_ineligible")]
    [InlineData("provider_auth", "model_fallback_ineligible")]
    [InlineData("provider_payment_required", null)]
    public async Task Fallback_answers_only_limit_failures(string terminalCode, string? refusal)
    {
        using var tmp = TempWorkspace.Create();
        using var factory = FallbackFactory(tmp, new Candidates());
        using var client = factory.CreateAuthenticatedClient();
        var session = await CreateSessionAsync(client);
        var failed = await CreateFailedRunAsync(factory, client, session, tmp.Path, terminalCode, ("Anthropic", "model-b"));

        using var response = await PostFallbackAsync(client, session, tmp.Path, failed, "eligibility-key");
        if (refusal is null)
        {
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            return;
        }

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(refusal, (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error_code").GetString());
    }

    [Fact]
    public async Task Fallback_refuses_without_a_chain_when_every_model_is_unusable_or_superseded()
    {
        using var tmp = TempWorkspace.Create();
        using var factory = FallbackFactory(tmp, new Candidates("model-b"));
        using var client = factory.CreateAuthenticatedClient();
        var session = await CreateSessionAsync(client);

        var noChain = await CreateFailedRunAsync(factory, client, session, tmp.Path, "provider_quota_exhausted");
        Assert.Equal("model_fallback_unavailable", await RefusalAsync(client, session, tmp.Path, noChain));

        var unusable = await CreateFailedRunAsync(factory, client, session, tmp.Path, "provider_quota_exhausted",
            ("Anthropic", "model-b"));
        Assert.Equal("model_fallback_exhausted", await RefusalAsync(client, session, tmp.Path, unusable));

        var superseded = await CreateFailedRunAsync(factory, client, session, tmp.Path, "provider_quota_exhausted",
            ("OpenAI", "model-c"));
        _ = await CreateFailedRunAsync(factory, client, session, tmp.Path, "provider_timeout");
        Assert.Equal("model_fallback_superseded", await RefusalAsync(client, session, tmp.Path, superseded));

        using var named = await client.PostAsJsonAsync("/agent/v1/runs", new
        {
            session_id = session, workspace_path = tmp.Path, prompt = "x", preset = "standard",
            idempotency_key = "named-key", fallback_of_run_id = superseded.Value,
            provider_selection = new { backend = "OpenAI", model = "model-c" },
        });
        Assert.Equal(HttpStatusCode.BadRequest, named.StatusCode);
    }

    [Theory]
    [InlineData(true, "model-c", 1)]
    [InlineData(false, "model-b", 1)]
    public async Task Fallback_with_images_the_failed_model_saw_skips_a_text_only_model(
        bool sourceSawImages, string expectedModel, int expectedHop)
    {
        using var tmp = TempWorkspace.Create();
        var candidates = new Candidates { TextOnly = ["model-b"] };
        using var factory = FallbackFactory(tmp, candidates);
        using var client = factory.CreateAuthenticatedClient();
        var session = await CreateSessionAsync(client);
        var failed = await CreateFailedRunAsync(factory, client, session, tmp.Path, "provider_quota_exhausted",
            [("Anthropic", "model-b"), ("OpenAI", "model-c")], withImage: true, sourceSeesImages: sourceSawImages);

        using var created = await PostFallbackAsync(client, session, tmp.Path, failed, "image-key");
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var body = await created.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(expectedModel, body.GetProperty("provider_model").GetString());
        Assert.Equal(expectedHop, body.GetProperty("model_fallback").GetProperty("hop").GetInt32());
        // The repeated request carries the failed run's image either way.
        var images = await factory.Services.GetRequiredService<AgentRunQueryService>()
            .ReadImagePayloadsAsync(new RunId(body.GetProperty("run_id").GetString()!), default);
        Assert.Single(images!);
    }

    [Fact]
    public async Task Fallback_reads_the_session_snapshot_its_failed_run_took()
    {
        using var tmp = TempWorkspace.Create();
        using var factory = FallbackFactory(tmp, new Candidates());
        using var client = factory.CreateAuthenticatedClient();
        var session = await CreateSessionAsync(client);
        var referenced = await CreateSessionAsync(client);
        var failed = await CreateFailedRunAsync(factory, client, session, tmp.Path, "provider_quota_exhausted",
            [new ModelFallbackCandidate(new RunProviderIntent("Anthropic", "model-b"))],
            withImage: false, sourceSeesImages: false, prompt: $"continue @session:{referenced}");
        var snapshot = await ReadPayloadTextAsync(factory, failed, HarnessPayloadKind.SessionReference);

        // Deleted since: re-reading would refuse the fallback or hand it different background (ADR 0071).
        using (var deleted = await client.DeleteAsync($"/sessions/{referenced}")) deleted.EnsureSuccessStatusCode();
        using var created = await PostFallbackAsync(client, session, tmp.Path, failed, "reference-key");
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var fallbackRun = new RunId((await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("run_id").GetString()!);
        Assert.Equal(snapshot, await ReadPayloadTextAsync(factory, fallbackRun, HarnessPayloadKind.SessionReference));
    }

    private static BackendWebApplicationFactory FallbackFactory(TempWorkspace tmp, IModelFallbackCandidates candidates) =>
        new(dataPaths: tmp.DataPaths, configureServices: services =>
        {
            services.RemoveAll<IModelFallbackCandidates>();
            services.AddSingleton(candidates);
        });

    private static Task<RunId> CreateFailedRunAsync(BackendWebApplicationFactory factory, HttpClient client,
        string session, string workspace, string terminalCode, params (string Backend, string Model)[] chain) =>
        CreateFailedRunAsync(factory, client, session, workspace, terminalCode, chain, withImage: false, sourceSeesImages: false);

    private const string Png =
        "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=";

    private static Task<RunId> CreateFailedRunAsync(BackendWebApplicationFactory factory, HttpClient client,
        string session, string workspace, string terminalCode, (string Backend, string Model)[] chain,
        bool withImage, bool sourceSeesImages) =>
        CreateFailedRunAsync(factory, client, session, workspace, terminalCode,
            chain.Select(item => new ModelFallbackCandidate(new RunProviderIntent(item.Backend, item.Model))).ToArray(),
            withImage, sourceSeesImages);

    private static async Task<RunId> CreateFailedRunAsync(BackendWebApplicationFactory factory, HttpClient client,
        string session, string workspace, string terminalCode, ModelFallbackCandidate[] chain,
        bool withImage, bool sourceSeesImages, string prompt = "repeat this request")
    {
        using var created = await client.PostAsJsonAsync("/agent/v1/runs/selected", new
        {
            session_id = session, workspace_path = workspace, prompt, preset = "standard",
            idempotency_key = "origin-" + Guid.NewGuid().ToString("N"),
            image_attachments = withImage ? new[] { Png } : null,
            provider_selection = new { backend = "OpenAI", model = "model-a" },
        });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var runId = new RunId((await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("run_id").GetString()!);
        var options = new JsonObject();
        if (chain.Length > 0)
            options[ModelFallbackPolicy.PinField] = ModelFallbackPolicy.Marker(0, chain);
        if (sourceSeesImages) options[ImageInputPolicy.PinField] = true;
        await factory.Services.GetRequiredService<SqliteAgentRunProviderSelectionStore>().PinAsync(runId,
            new AgentRunProviderSelection("OpenAI", "openai", "openai_responses", "https://api.openai.com/v1",
                "model-a", null, options.ToJsonString(), null, "model-a", "native", 32_000,
                "provider_catalog", "catalog-test-v1", 4096), default);
        await new AgentRunFailureTransition(factory.Services.GetRequiredService<IHarnessEventStore>())
            .FailAsync(runId, terminalCode, default);
        return runId;
    }

    private static Task<HttpResponseMessage> PostFallbackAsync(HttpClient client, string session, string workspace,
        RunId failed, string idempotencyKey) =>
        client.PostAsJsonAsync("/agent/v1/runs", new
        {
            session_id = session, workspace_path = workspace, prompt = "", preset = "standard",
            idempotency_key = idempotencyKey, fallback_of_run_id = failed.Value,
        });

    private static async Task<string?> RefusalAsync(HttpClient client, string session, string workspace, RunId failed)
    {
        using var response = await PostFallbackAsync(client, session, workspace, failed, "refusal-" + Guid.NewGuid().ToString("N"));
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error_code").GetString();
    }

    private static async Task<JsonElement> GetRunAsync(HttpClient client, RunId runId)
    {
        using var response = await client.GetAsync($"/agent/v1/runs/{runId.Value}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    /// <summary>Pins a fallback run's own marker so it can fail and be followed by another fallback.</summary>
    private static async Task PinFallbackRunAsync(BackendWebApplicationFactory factory, RunId runId, string model,
        int hop, ModelFallbackCandidate[] remaining)
    {
        var options = new JsonObject { [ModelFallbackPolicy.PinField] = ModelFallbackPolicy.Marker(hop, remaining) };
        await factory.Services.GetRequiredService<SqliteAgentRunProviderSelectionStore>().PinAsync(runId,
            new AgentRunProviderSelection("OpenAI", "openai", "openai_responses", "https://api.openai.com/v1",
                model, null, options.ToJsonString(), null, model, "native", 32_000,
                "provider_catalog", "catalog-test-v1", 4096), default);
    }

    private static async Task<string> ReadPromptAsync(BackendWebApplicationFactory factory, RunId runId) =>
        await ReadPayloadTextAsync(factory, runId, HarnessPayloadKind.UserPrompt);

    private static async Task<string> ReadModelNoteAsync(BackendWebApplicationFactory factory, RunId runId) =>
        await ReadPayloadTextAsync(factory, runId, HarnessPayloadKind.ModelContextNote);

    private static async Task<string> ReadPayloadTextAsync(BackendWebApplicationFactory factory, RunId runId, HarnessPayloadKind kind)
    {
        var payloads = factory.Services.GetRequiredService<HarnessPayloadStore>();
        var ids = await payloads.ListPayloadIdsAsync(runId, kind, default);
        var content = await payloads.ReadForModelAsync(runId, Assert.Single(ids), default);
        return Encoding.UTF8.GetString(content.Plaintext.Span);
    }

    /// <summary>Every model is pinnable except the ones named; <see cref="TextOnly"/> models read no images.</summary>
    private sealed class Candidates(params string[] unusable) : IModelFallbackCandidates
    {
        public string[] TextOnly { get; init; } = [];

        public Task<bool> IsPinnableAsync(SettingsSnapshot current, ModelFallbackCandidate candidate, bool needsImageInput,
            CancellationToken ct) =>
            Task.FromResult(!unusable.Contains(candidate.Intent.Model)
                && !(needsImageInput && TextOnly.Contains(candidate.Intent.Model)));
    }
}
