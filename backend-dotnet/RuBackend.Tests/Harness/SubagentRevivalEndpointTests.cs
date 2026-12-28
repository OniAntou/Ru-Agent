using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using RuAgent.Harness.Core;
using RuAgent.Harness.Core.Prompting;
using RuAgent.Harness.Persistence;
using RuAgent.Harness.Persistence.Subagents;
using RuAgent.Protocol.Subagents;
using RuBackend.Harness;
using Xunit;

namespace RuBackend.Tests.Harness;

/// <summary>
/// A stopped detached child is always continuable: a follow-up accepted through its ended
/// creating root revives the child and the runtime drives a fresh attempt to completion.
/// </summary>
[Collection(nameof(TerminalProcessHeavyCollection))]
public sealed class SubagentRevivalEndpointTests
{
    private sealed class Pin { public string? Value { get; set; } }

    private sealed class ContinuableRunner(Pin rootSession, RuBackend.Business.DataPaths dataPaths, bool blockRoot) : IModelStepRunner
    {
        private int _rootSteps;
        private int _childSteps;
        public TaskCompletionSource FirstChildStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource SecondChildStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<ModelStepResult> RunStepAsync(ModelStepRequest request, Func<AssistantDelta, ValueTask> publishDelta, CancellationToken cancellationToken)
        {
            AssistantStep step;
            if (rootSession.Value is not null && request.SessionId?.Value == rootSession.Value)
            {
                if (Interlocked.Increment(ref _rootSteps) == 1)
                {
                    await new SqliteAgentRunProviderSelectionStore(new HarnessSqliteOptions(dataPaths.AgentHarnessDatabase)).PinAsync(request.RunId,
                        new AgentRunProviderSelection("Custom OpenAI", "custom", "chat_completions", "https://example.invalid/v1/", "fixture-model", null, "{}", null), cancellationToken);
                    var args = JsonDocument.Parse(JsonSerializer.Serialize(new { task = "Run long work" })).RootElement.Clone();
                    step = new AssistantStep(null, new[] { new ModelToolCall("probe-spawn-1", "agent_spawn", "1.0.0", args) }, AssistantFinishReason.ToolCalls, 0);
                }
                else
                {
                    if (blockRoot)
                    {
                        await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
                        throw new InvalidOperationException("unreachable");
                    }
                    step = new AssistantStep("root done", Array.Empty<ModelToolCall>(), AssistantFinishReason.Stop, 0);
                }
            }
            else
            {
                var childStep = Interlocked.Increment(ref _childSteps);
                if (childStep == 1)
                {
                    FirstChildStarted.TrySetResult();
                    await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
                    throw new InvalidOperationException("unreachable");
                }
                SecondChildStarted.TrySetResult();
                step = new AssistantStep("resumed after stop", Array.Empty<ModelToolCall>(), AssistantFinishReason.Stop, 0);
            }
            return new ModelStepResult(step, SystemPromptComposer.Compose(request.PromptContext).Receipt);
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Followup_revives_a_stopped_child_through_its_ended_root(bool cancelFamily, bool blockRoot)
    {
        var root = Path.Combine(Path.GetTempPath(), "ru-subagent-revival-" + Guid.NewGuid().ToString("N"));
        var workspace = Path.Combine(root, "ws");
        Directory.CreateDirectory(workspace);
        var dataRoot = Path.Combine(root, "data");
        Directory.CreateDirectory(dataRoot);
        var dataPaths = RuBackend.Business.DataPaths.Resolve(root, root, root, dataRoot, Path.Combine(root, "logs"));
        var rootSession = new Pin();
        var runner = new ContinuableRunner(rootSession, dataPaths, blockRoot);
        using var factory = new BackendWebApplicationFactory(dataPaths: dataPaths, modelStepRunner: runner);
        using var client = factory.CreateAuthenticatedClient();
        string? rootRunId = null;
        try
        {
            using var sessionResponse = await client.PostAsync("/sessions/new", null);
            var sessionId = (await sessionResponse.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("session_id").GetString()!;
            rootSession.Value = sessionId;
            using var runResponse = await client.PostAsJsonAsync("/agent/v1/runs", new
            {
                session_id = sessionId,
                workspace_path = workspace,
                prompt = "spawn then continue",
                preset = "standard",
                idempotency_key = Guid.NewGuid().ToString("N"),
            });
            Assert.True(runResponse.IsSuccessStatusCode, await runResponse.Content.ReadAsStringAsync());
            var created = await runResponse.Content.ReadFromJsonAsync<JsonElement>();
            rootRunId = created.GetProperty("run_id").GetString()!;
            if (created.TryGetProperty("trust_request_id", out var trustId) && trustId.ValueKind == JsonValueKind.String
                && !string.IsNullOrWhiteSpace(trustId.GetString()))
            {
                using var trustResponse = await client.PostAsJsonAsync($"/agent/v1/runs/{rootRunId}/trust", new
                {
                    trust_request_id = trustId.GetString(),
                    display_identity_hash = created.GetProperty("display_identity_hash").GetString(),
                    decision = "approve",
                });
                trustResponse.EnsureSuccessStatusCode();
            }
            await runner.FirstChildStarted.Task.WaitAsync(TimeSpan.FromSeconds(45));
            if (!blockRoot)
            {
                // Wait for the creating root to finish normally; the detached child keeps running.
                await WaitUntilAsync(async () =>
                {
                    using var status = await client.GetAsync($"/agent/v1/runs/{rootRunId}");
                    if (!status.IsSuccessStatusCode) return false;
                    var body = await status.Content.ReadFromJsonAsync<JsonElement>();
                    return body.GetProperty("status").GetString() == "completed";
                }, TimeSpan.FromSeconds(30), "root did not complete");
            }
            else
            {
                await WaitUntilAsync(async () =>
                {
                    using var status = await client.GetAsync($"/agent/v1/runs/{rootRunId}");
                    if (!status.IsSuccessStatusCode) return false;
                    var body = await status.Content.ReadFromJsonAsync<JsonElement>();
                    return body.GetProperty("status").GetString() == "running";
                }, TimeSpan.FromSeconds(30), "root did not stay running");
            }
            string childAgentId;
            string childRunId;
            using (var list = await client.GetAsync($"/agent/v1/runs/{rootRunId}/subagents"))
            {
                list.EnsureSuccessStatusCode();
                var page = (await list.Content.ReadFromJsonAsync<SubagentListResponse>())!;
                var child = Assert.Single(page.Agents);
                childAgentId = child.AgentId;
                childRunId = Assert.Single(child.Attempts).RunId;
            }
            var stopResponse = cancelFamily
                ? await client.PostAsync($"/agent/v1/runs/{rootRunId}/cancel", null)
                : await client.PostAsync($"/agent/v1/runs/{rootRunId}/subagents/{childAgentId}/cancel", null);
            using (stopResponse)
            {
                Assert.Equal(HttpStatusCode.OK, stopResponse.StatusCode);
            }
            using (var stoppedDetail = await client.GetAsync($"/agent/v1/runs/{rootRunId}/subagents/{childAgentId}"))
            {
                Assert.Equal(HttpStatusCode.OK, stoppedDetail.StatusCode);
                var detail = (await stoppedDetail.Content.ReadFromJsonAsync<SubagentDetailResponse>())!;
                Assert.True(detail.Agent.Canceled);
                Assert.Equal("cancelled", Assert.Single(detail.Agent.Attempts).Status);
            }
            if (blockRoot)
            {
                using var rootStatus = await client.GetAsync($"/agent/v1/runs/{rootRunId}");
                var rootBody = await rootStatus.Content.ReadFromJsonAsync<JsonElement>();
                Assert.Equal("cancelled", rootBody.GetProperty("status").GetString());
            }
            using (var sent = await client.PostAsJsonAsync($"/agent/v1/runs/{rootRunId}/subagents/{childAgentId}/message",
                new { message = "Continue after the stop" }))
            {
                Assert.Equal(HttpStatusCode.Accepted, sent.StatusCode);
                var body = await sent.Content.ReadFromJsonAsync<JsonElement>();
                Assert.True(body.GetProperty("accepted").GetBoolean());
                Assert.Equal(1, body.GetProperty("detail").GetProperty("agent").GetProperty("messages").GetProperty("pending").GetInt32());
            }
            try { await runner.SecondChildStarted.Task.WaitAsync(TimeSpan.FromSeconds(12)); }
            catch (TimeoutException)
            {
                using var debug = await client.GetAsync($"/agent/v1/runs/{rootRunId}/subagents/{childAgentId}");
                var agents = factory.Services.GetRequiredService<SqliteSubagentStore>();
                var scopes = factory.Services.GetRequiredService<SqliteSubagentScopeStore>();
                var roots = factory.Services.GetRequiredService<IAgentRuntimeRootRegistry>();
                var latest = (await agents.GetLatestAttemptAsync(new(rootRunId!), childAgentId, default))!;
                var scope = await scopes.GetAsync(latest.Run.RunId, default);
                var hasRoot = roots.TryGetRoot(latest.Run.RunId, out _);
                var familyCanceled = await agents.IsFamilyCanceledAsync(new(rootRunId!), default);
                await using var conn = await new HarnessSqliteOptions(dataPaths.AgentHarnessDatabase).OpenConnectionAsync(default);
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = "SELECT terminal_at_utc,base_context_captured_at_utc,state FROM agent_runs WHERE run_id=$run";
                cmd.Parameters.AddWithValue("$run", latest.Run.RunId.Value);
                await using var reader = await cmd.ExecuteReaderAsync();
                var runInfo = await reader.ReadAsync() ? $"terminal={(reader.IsDBNull(0) ? "null" : "set")},base={(reader.IsDBNull(1) ? "null" : "set")},state={reader.GetInt64(2)}" : "missing";
                var admit = await agents.TryAdmitAsync(childAgentId, DateTimeOffset.UtcNow, default);
                Assert.Fail($"revived attempt did not start: state={latest.Run.State} scope={(scope is null ? "null" : "ok")} root={hasRoot} familyCanceled={familyCanceled} {runInfo} admit={admit}\n" + await debug.Content.ReadAsStringAsync());
            }
            SubagentDetailResponse? revived = null;
            await WaitUntilAsync(async () =>
            {
                using var detailResponse = await client.GetAsync($"/agent/v1/runs/{rootRunId}/subagents/{childAgentId}");
                if (!detailResponse.IsSuccessStatusCode) return false;
                revived = await detailResponse.Content.ReadFromJsonAsync<SubagentDetailResponse>();
                return revived!.Agent.Attempts.Count >= 2 && revived.Agent.Attempts[^1].Status == "completed";
            }, TimeSpan.FromSeconds(45), "revived child attempt did not complete");
            Assert.NotNull(revived);
            Assert.False(revived!.Agent.Canceled);
            Assert.Equal(2, revived.Agent.Attempts.Count);
            Assert.Equal(2, revived.Agent.Attempts[^1].AttemptNumber);
            Assert.Equal("completed", revived.Agent.Attempts[^1].Status);
            Assert.NotEqual(childRunId, revived.Agent.Attempts[^1].RunId);
            Assert.True(revived.Agent.Messages is null || revived.Agent.Messages.Pending == 0 && revived.Agent.Messages.Failed == 0);
            // The third and fourth attempts work too: there is no three-attempt ceiling.
            for (var expected = 3; expected <= 4; expected++)
            {
                using var more = await client.PostAsJsonAsync($"/agent/v1/runs/{rootRunId}/subagents/{childAgentId}/message",
                    new { message = $"Continue {expected}" });
                Assert.Equal(HttpStatusCode.Accepted, more.StatusCode);
                await WaitUntilAsync(async () =>
                {
                    using var detailResponse = await client.GetAsync($"/agent/v1/runs/{rootRunId}/subagents/{childAgentId}");
                    if (!detailResponse.IsSuccessStatusCode) return false;
                    revived = await detailResponse.Content.ReadFromJsonAsync<SubagentDetailResponse>();
                    return revived!.Agent.Attempts.Count >= expected && revived.Agent.Attempts[^1].Status == "completed";
                }, TimeSpan.FromSeconds(45), $"attempt {expected} did not complete");
            }
            Assert.Equal(4, revived!.Agent.Attempts.Count);
            Assert.Equal(new[] { 1, 2, 3, 4 }, revived.Agent.Attempts.Select(attempt => attempt.AttemptNumber));
            Assert.False(revived.Agent.Canceled);
        }
        finally
        {
            try { using var cancel = new CancellationTokenSource(3000); if (rootRunId is not null) await client.PostAsync($"/agent/v1/runs/{rootRunId}/cancel", null, cancel.Token); } catch { }
            try { Directory.Delete(root, true); } catch { }
            try { SqliteTestPools.ClearHarnessDatabase(dataPaths.AgentHarnessDatabase); } catch { }
        }
    }

    private static async Task WaitUntilAsync(Func<Task<bool>> condition, TimeSpan timeout, string message)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (await condition()) return;
            await Task.Delay(150);
        }
        Assert.Fail(message);
    }
}
