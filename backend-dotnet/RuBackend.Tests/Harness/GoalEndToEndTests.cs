using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using RuAgent.Harness.Core;
using RuAgent.Harness.Core.Prompting;
using RuAgent.Harness.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using RuBackend.Providers;
using Xunit;

namespace RuBackend.Tests.Harness;

/// <summary>
/// The session goal (ADR 0069) through the real stack: a scripted model sets it in one run,
/// the next run of the session still has it and completes it, and <c>/goal</c> reads it back
/// even after the run has finished.
/// </summary>
[Collection(nameof(TerminalProcessHeavyCollection))]
public sealed class GoalEndToEndTests
{
    [Fact]
    public void The_run_marker_is_removed_before_provider_options_and_read_back_from_the_pin()
    {
        var options = new JsonObject();
        GoalPolicy.PinNew(options);
        Assert.True(GoalPolicy.TakePinnedCapability(options));
        Assert.False(options.ContainsKey(GoalPolicy.PinField));
        Assert.False(GoalPolicy.TakePinnedCapability(options));
        Assert.ThrowsAny<Exception>(() => GoalPolicy.TakePinnedCapability(new JsonObject { [GoalPolicy.PinField] = false }));

        Assert.True(GoalPolicy.IsPinned(Selection("{\"_ru_goal_v1\":true}")));
        Assert.False(GoalPolicy.IsPinned(Selection("{\"_ru_browser_v1\":true}")));
        Assert.False(GoalPolicy.IsPinned(Selection("not json")));
        Assert.False(GoalPolicy.IsPinned(null));
    }

    [Fact]
    public async Task A_goal_set_in_one_run_is_kept_for_the_next_and_read_by_the_goal_command()
    {
        var steps = new Queue<AssistantStep>();
        steps.Enqueue(Call("goal", """{"action":"set","objective":"Every service uses the new HTTP client"}"""));
        steps.Enqueue(Reply("goal kept"));
        steps.Enqueue(Call("goal", """{"action":"complete"}"""));
        steps.Enqueue(Reply("goal done"));

        using var tmp = TempWorkspace.Create();
        // A scripted model has no provider selection, so the run's pin is stated here the way
        // the resolver reads it from a real selection.
        using var factory = new BackendWebApplicationFactory(
            dataPaths: tmp.DataPaths,
            modelStepRunner: new ScriptedStepRunner(steps),
            configureServices: services =>
            {
                services.RemoveAll<IAgentRunModelMetadataResolver>();
                services.AddSingleton<IAgentRunModelMetadataResolver>(new GoalPinnedMetadata());
            });
        using var client = factory.CreateAuthenticatedClient();
        var sessionId = await CreateSessionAsync(client);

        var first = await RunToCompletionAsync(client, sessionId, tmp.Path, "keep the goal: every service uses the new HTTP client");
        var goal = await ReadGoalAsync(client, first);
        Assert.Equal("Every service uses the new HTTP client", goal.GetProperty("goal").GetString());
        Assert.Equal("open", goal.GetProperty("status").GetString());
        Assert.Equal(first, goal.GetProperty("set_in_run").GetString());

        var second = await RunToCompletionAsync(client, sessionId, tmp.Path, "it is done, mark the goal complete");
        goal = await ReadGoalAsync(client, second);
        Assert.Equal("Every service uses the new HTTP client", goal.GetProperty("goal").GetString());
        Assert.Equal("completed", goal.GetProperty("status").GetString());
        Assert.Equal(second, goal.GetProperty("set_in_run").GetString());
    }

    [Fact]
    public async Task The_goal_command_reports_none_for_a_session_without_a_goal()
    {
        var steps = new Queue<AssistantStep>();
        steps.Enqueue(Reply("hello"));
        using var tmp = TempWorkspace.Create();
        using var factory = new BackendWebApplicationFactory(
            dataPaths: tmp.DataPaths,
            modelStepRunner: new ScriptedStepRunner(steps));
        using var client = factory.CreateAuthenticatedClient();
        var runId = await RunToCompletionAsync(client, await CreateSessionAsync(client), tmp.Path, "hi");

        var goal = await ReadGoalAsync(client, runId);
        Assert.Equal(JsonValueKind.Null, goal.GetProperty("goal").ValueKind);
        Assert.Equal("none", goal.GetProperty("status").GetString());

        using var refused = await client.PostAsJsonAsync($"/agent/v1/runs/{runId}/commands", new { text = "/goal set something" });
        Assert.False(refused.IsSuccessStatusCode);
    }

    [Fact]
    public void The_present_marker_is_removed_before_provider_options_and_read_back_from_the_pin()
    {
        var options = new JsonObject();
        PresentPolicy.PinNew(options);
        Assert.True(PresentPolicy.TakePinnedCapability(options));
        Assert.False(options.ContainsKey(PresentPolicy.PinField));
        Assert.True(PresentPolicy.IsPinned(Selection("{\"_ru_present_v1\":true}")));
        Assert.False(PresentPolicy.IsPinned(Selection("{\"_ru_goal_v1\":true}")));
    }

    [Fact]
    public async Task A_presented_workspace_file_becomes_a_deliverable_row_without_its_content()
    {
        var steps = new Queue<AssistantStep>();
        steps.Enqueue(Call("present", """{"path":"out/summary.md","description":"The summary you asked for"}"""));
        steps.Enqueue(Reply("presented"));

        using var tmp = TempWorkspace.Create();
        Directory.CreateDirectory(System.IO.Path.Combine(tmp.Path, "out"));
        File.WriteAllText(System.IO.Path.Combine(tmp.Path, "out", "summary.md"), "secret-body-text");
        using var factory = new BackendWebApplicationFactory(
            dataPaths: tmp.DataPaths,
            modelStepRunner: new ScriptedStepRunner(steps),
            configureServices: services =>
            {
                services.RemoveAll<IAgentRunModelMetadataResolver>();
                services.AddSingleton<IAgentRunModelMetadataResolver>(new GoalPinnedMetadata());
            });
        using var client = factory.CreateAuthenticatedClient();
        var runId = await RunToCompletionAsync(client, await CreateSessionAsync(client), tmp.Path, "show me the summary");

        var body = await client.GetStringAsync($"/agent/v1/runs/{runId}/activities");
        using var document = JsonDocument.Parse(body);
        var row = document.RootElement.GetProperty("activities").EnumerateArray()
            .Single(activity => activity.GetProperty("kind").GetString() == "deliverable");
        Assert.Equal("completed", row.GetProperty("state").GetString());
        Assert.Equal("summary.md", row.GetProperty("file_name").GetString());
        Assert.Equal("out/summary.md", row.GetProperty("relative_path").GetString());
        Assert.Equal("The summary you asked for", row.GetProperty("detail").GetString());
        Assert.DoesNotContain("secret-body-text", await client.GetStringAsync($"/agent/v1/runs/{runId}/events"), StringComparison.Ordinal);
    }

    private static AssistantStep Call(string tool, string arguments) => new(
        null,
        [new ModelToolCall("provider_call_" + Guid.NewGuid().ToString("N")[..8], tool, "1.0.0", JsonDocument.Parse(arguments).RootElement)],
        AssistantFinishReason.ToolCalls,
        0);

    private static AssistantStep Reply(string text) => new(text, Array.Empty<ModelToolCall>(), AssistantFinishReason.Stop, 0);

    private static async Task<JsonElement> ReadGoalAsync(HttpClient client, string runId)
    {
        using var response = await client.PostAsJsonAsync($"/agent/v1/runs/{runId}/commands", new { text = "/goal" });
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, body);
        using var document = JsonDocument.Parse(body);
        Assert.Equal("goal", document.RootElement.GetProperty("code").GetString());
        return document.RootElement.GetProperty("data").Clone();
    }

    private static async Task<string> RunToCompletionAsync(HttpClient client, string sessionId, string workspacePath, string prompt)
    {
        using var response = await client.PostAsJsonAsync("/agent/v1/runs", new
        {
            session_id = sessionId,
            workspace_path = workspacePath,
            prompt,
            preset = "standard",
            idempotency_key = "goal-" + Guid.NewGuid().ToString("N"),
        });
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"create run returned {(int)response.StatusCode}: {body}");
        using var created = JsonDocument.Parse(body);
        var runId = created.RootElement.GetProperty("run_id").GetString()!;
        if (created.RootElement.TryGetProperty("trust_request_id", out var trust) && trust.ValueKind == JsonValueKind.String)
        {
            using var trustResp = await client.PostAsJsonAsync($"/agent/v1/runs/{runId}/trust", new
            {
                trust_request_id = trust.GetString(),
                display_identity_hash = created.RootElement.GetProperty("display_identity_hash").GetString(),
                decision = "approve",
            });
            trustResp.EnsureSuccessStatusCode();
        }

        string? status = null;
        var last = "";
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (DateTime.UtcNow < deadline)
        {
            await Task.Delay(200);
            using var poll = await client.GetAsync($"/agent/v1/runs/{runId}");
            last = await poll.Content.ReadAsStringAsync();
            using var document = JsonDocument.Parse(last);
            status = document.RootElement.GetProperty("status").GetString();
            if (status is "completed" or "failed") break;
        }

        if (status != "completed")
        {
            var events = await client.GetStringAsync($"/agent/v1/runs/{runId}/events");
            Assert.Fail($"run {runId} ended {status}: {last}\n{events}");
        }
        return runId;
    }

    private static async Task<string> CreateSessionAsync(HttpClient client)
    {
        using var response = await client.PostAsync("/sessions/new", null);
        response.EnsureSuccessStatusCode();
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.GetProperty("session_id").GetString()!;
    }

    private static AgentRunProviderSelection Selection(string options) =>
        new("OpenAI", "openai", "responses", "https://api.example.com/", "model", null, options, null);

    private sealed class GoalPinnedMetadata : IAgentRunModelMetadataResolver
    {
        public Task<AgentRunModelMetadata> ResolveAsync(RunId runId, CancellationToken cancellationToken) =>
            Task.FromResult(new AgentRunModelMetadata("scripted", "openai_responses", 128_000, "test", "1", 8_192, Goal: true, Present: true));
    }

    private sealed class ScriptedStepRunner(Queue<AssistantStep> steps) : IModelStepRunner
    {
        public Task<ModelStepResult> RunStepAsync(
            ModelStepRequest request,
            Func<AssistantDelta, ValueTask> publishDelta,
            CancellationToken cancellationToken)
        {
            if (steps.Count == 0) throw new InvalidOperationException("no scripted step left");
            var receipt = SystemPromptComposer.Compose(request.PromptContext).Receipt;
            return Task.FromResult(new ModelStepResult(steps.Dequeue(), receipt));
        }
    }

    private sealed class TempWorkspace : IDisposable
    {
        private readonly string _root;

        private TempWorkspace(string root, string workspacePath, RuBackend.Business.DataPaths dataPaths)
        {
            _root = root;
            Path = workspacePath;
            DataPaths = dataPaths;
        }

        public string Path { get; }

        public RuBackend.Business.DataPaths DataPaths { get; }

        public static TempWorkspace Create()
        {
            var root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ru-goal-e2e-" + Guid.NewGuid().ToString("N"));
            var workspace = System.IO.Path.Combine(root, "ws");
            Directory.CreateDirectory(workspace);
            var dataRoot = System.IO.Path.Combine(root, "data");
            Directory.CreateDirectory(dataRoot);
            return new TempWorkspace(root, workspace, new RuBackend.Business.DataPaths(
                System.IO.Path.Combine(dataRoot, "settings.json"),
                System.IO.Path.Combine(dataRoot, "sessions"),
                System.IO.Path.Combine(dataRoot, "activity.jsonl")));
        }

        public void Dispose()
        {
            try { Directory.Delete(_root, recursive: true); }
            catch (IOException) { }
        }
    }
}
