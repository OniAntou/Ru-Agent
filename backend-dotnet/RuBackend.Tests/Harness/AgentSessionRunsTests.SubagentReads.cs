using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using RuAgent.Harness.Core;
using RuAgent.Harness.Core.Persistence;
using RuAgent.Harness.Persistence;
using RuAgent.Harness.Persistence.Subagents;
using RuAgent.Protocol;
using RuAgent.Protocol.Subagents;
using RuBackend.Harness.Subagents;
using Xunit;

namespace RuBackend.Tests.Harness;

public sealed partial class AgentSessionRunsTests
{
    [Fact]
    public async Task Subagent_attempt_activity_and_context_reads_are_root_scoped_paged_and_keep_child_runs_private()
    {
        using var tmp = TempWorkspace.Create();
        using var host = new BackendWebApplicationFactory(dataPaths: tmp.DataPaths);
        using var client = host.CreateAuthenticatedClient();
        var session = await CreateSessionAsync(client);
        var seeded = await SeedObservedChildAsync(host, client, tmp, session);
        var rootId = seeded.Root.Value;
        var childRunId = seeded.Child.Value;

        // The generic run routes still refuse an internal child run: the dedicated routes are
        // the only read path, addressed through the creating root and attempt.
        foreach (var path in new[]
        {
            $"/agent/v1/runs/{childRunId}",
            $"/agent/v1/runs/{childRunId}/activities",
            $"/agent/v1/runs/{childRunId}/events?live=0",
        })
        {
            using var blocked = await client.GetAsync(path);
            Assert.Equal(HttpStatusCode.Conflict, blocked.StatusCode);
            Assert.Equal("subagent_read_only", await ErrorCodeAsync(blocked));
        }

        var activityPath = $"/agent/v1/runs/{rootId}/subagents/agent_one/attempts/1/activity";
        using (var activities = await client.GetAsync(activityPath))
        {
            Assert.Equal(HttpStatusCode.OK, activities.StatusCode);
            var body = await activities.Content.ReadFromJsonAsync<JsonElement>();
            var row = Assert.Single(body.GetProperty("activities").EnumerateArray());
            Assert.Equal("thinking", row.GetProperty("kind").GetString());
            var transcript = body.GetProperty("transcript").EnumerateArray().ToArray();
            var narrated = Assert.Single(transcript, entry => entry.GetProperty("kind").GetString() == "text");
            Assert.Equal("child narration", narrated.GetProperty("text").GetString());
            // The page interleaves the thinking row with the model's narration.
            Assert.Contains(transcript, entry => entry.GetProperty("kind").GetString() == "activity");
            Assert.False(body.GetProperty("has_more").GetBoolean());
        }
        using (var limited = await client.GetAsync(activityPath + "?limit=1"))
            Assert.Equal(HttpStatusCode.OK, limited.StatusCode);
        using (var older = await client.GetAsync(activityPath + "?before_sequence=4"))
        {
            Assert.Equal(HttpStatusCode.OK, older.StatusCode);
            var body = await older.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(0, body.GetProperty("activities").GetArrayLength());
        }
        using (var badLimit = await client.GetAsync(activityPath + "?limit=0"))
            Assert.Equal(HttpStatusCode.BadRequest, badLimit.StatusCode);
        using (var badCursor = await client.GetAsync(activityPath + "?before_sequence=0"))
            Assert.Equal(HttpStatusCode.BadRequest, badCursor.StatusCode);
        using (var badAttempt = await client.GetAsync($"/agent/v1/runs/{rootId}/subagents/agent_one/attempts/0/activity"))
        {
            Assert.Equal(HttpStatusCode.BadRequest, badAttempt.StatusCode);
            Assert.Equal("invalid_subagent_arguments", await ErrorCodeAsync(badAttempt));
        }
        using (var unknownAttempt = await client.GetAsync($"/agent/v1/runs/{rootId}/subagents/agent_one/attempts/2/context"))
        {
            Assert.Equal(HttpStatusCode.NotFound, unknownAttempt.StatusCode);
            Assert.Equal("subagent_attempt_not_found", await ErrorCodeAsync(unknownAttempt));
        }
        using (var unknownAgent = await client.GetAsync($"/agent/v1/runs/{rootId}/subagents/agent_other/attempts/1/context"))
        {
            Assert.Equal(HttpStatusCode.NotFound, unknownAgent.StatusCode);
            Assert.Equal("subagent_not_found", await ErrorCodeAsync(unknownAgent));
        }
        using (var internalRoot = await client.GetAsync($"/agent/v1/runs/{childRunId}/subagents/agent_one/attempts/1/context"))
        {
            Assert.Equal(HttpStatusCode.NotFound, internalRoot.StatusCode);
            Assert.Equal("subagent_root_not_found", await ErrorCodeAsync(internalRoot));
        }

        var contextPath = $"/agent/v1/runs/{rootId}/subagents/agent_one/attempts/1/context";
        using (var context = await client.GetAsync(contextPath))
        {
            Assert.Equal(HttpStatusCode.OK, context.StatusCode);
            var body = await context.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(rootId, body.GetProperty("root_run_id").GetString());
            Assert.Equal("agent_one", body.GetProperty("agent_id").GetString());
            Assert.Equal(1, body.GetProperty("attempt").GetInt32());
            var run = body.GetProperty("run");
            Assert.Equal(childRunId, run.GetProperty("run_id").GetString());
            Assert.Equal("anthropic_messages", run.GetProperty("provider_protocol").GetString());
            Assert.Equal(100_000L, run.GetProperty("context_window_tokens").GetInt64());
            // The newest own report wins; the later advisor report is never the context reading.
            Assert.Equal(1234, body.GetProperty("usage").GetProperty("input_tokens").GetInt32());
            // Provider credentials and request configuration never travel with the child read.
            Assert.DoesNotContain("private-options-", body.GetRawText(), StringComparison.Ordinal);
            Assert.DoesNotContain("anthropic_api_key", body.GetRawText(), StringComparison.Ordinal);
            Assert.DoesNotContain("metadata-private", body.GetRawText(), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Later_root_cancel_returns_the_stopped_child_row_from_its_creating_root()
    {
        using var tmp = TempWorkspace.Create();
        using var host = new BackendWebApplicationFactory(dataPaths: tmp.DataPaths);
        using var client = host.CreateAuthenticatedClient();
        var session = await CreateSessionAsync(client);
        var seeded = await SeedObservedChildAsync(host, client, tmp, session, detached: true);
        // Emulate the scheduler's normal root end leaving a detached child running.
        await using (var connection = new SqliteConnection($"Data Source={tmp.DataPaths.AgentHarnessDatabase};Pooling=False"))
        {
            await connection.OpenAsync();
            await using var end = connection.CreateCommand();
            end.CommandText = "UPDATE agent_runs SET state=$state, terminal_at_utc=$now, updated_at_utc=$now WHERE run_id=$run";
            end.Parameters.AddWithValue("$state", (int)HarnessRunState.Completed);
            end.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToString("O"));
            end.Parameters.AddWithValue("$run", seeded.Root.Value);
            Assert.Equal(1, await end.ExecuteNonQueryAsync());
        }
        var laterRoot = await CreateRunAsync(client, session, tmp.Path, "later turn", Guid.NewGuid().ToString("N"));

        using var stopped = await client.PostAsync($"/agent/v1/runs/{laterRoot}/subagents/agent_one/cancel", null);

        Assert.Equal(HttpStatusCode.OK, stopped.StatusCode);
        var detail = await stopped.Content.ReadFromJsonAsync<SubagentDetailResponse>();
        Assert.Equal(seeded.Root.Value, detail!.RootRunId);
        Assert.Equal("agent_one", detail.Agent.AgentId);
        Assert.True(detail.Agent.Canceled);
        // The later root's own list/detail visibility stays out of scope: nothing was widened.
        using var laterList = await client.GetAsync($"/agent/v1/runs/{laterRoot}/subagents");
        Assert.Equal(HttpStatusCode.OK, laterList.StatusCode);
        Assert.Empty((await laterList.Content.ReadFromJsonAsync<SubagentListResponse>())!.Agents);
    }

    [Fact]
    public async Task Agent_list_of_a_later_root_marks_inherited_detached_children_not_owned()
    {
        using var tmp = TempWorkspace.Create();
        using var host = new BackendWebApplicationFactory(dataPaths: tmp.DataPaths);
        using var client = host.CreateAuthenticatedClient();
        var session = await CreateSessionAsync(client);
        var seeded = await SeedObservedChildAsync(host, client, tmp, session, detached: true, childName: "researcher");
        await using (var connection = new SqliteConnection($"Data Source={tmp.DataPaths.AgentHarnessDatabase};Pooling=False"))
        {
            await connection.OpenAsync();
            await using var end = connection.CreateCommand();
            end.CommandText = "UPDATE agent_runs SET state=$state, terminal_at_utc=$now, updated_at_utc=$now WHERE run_id=$run";
            end.Parameters.AddWithValue("$state", (int)HarnessRunState.Completed);
            end.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToString("O"));
            end.Parameters.AddWithValue("$run", seeded.Root.Value);
            Assert.Equal(1, await end.ExecuteNonQueryAsync());
        }
        var laterRoot = await CreateRunAsync(client, session, tmp.Path, "later turn", Guid.NewGuid().ToString("N"));
        // The later root also owns one child of its own, so the list mixes owned and inherited rows.
        var events = host.Services.GetRequiredService<IHarnessEventStore>();
        var laterRun = (await events.GetRunAsync(new(laterRoot), default))!;
        var own = new AgentRun(new("run_" + Guid.NewGuid().ToString("N")), new(Guid.NewGuid().ToString("N")), laterRun.WorkspaceId,
            new(HarnessRunState.Created), 0, 1, 1, 0, 0, laterRun.Preset, laterRun.PolicySnapshotVersion, laterRun.PolicySnapshotSha256,
            laterRun.CreatedAt, laterRun.CreatedAt);
        await host.Services.GetRequiredService<SqliteSubagentStore>().CreateAsync(new("agent_own", new(laterRoot), "fixture_own",
            SubagentRole.Review, new(own, [new(new("evt_" + Guid.NewGuid().ToString("N")), HarnessEventKind.RunStateChanged, safeCode: "subagent_queued")],
                [], [], new(new string('c', 64), new string('d', 64), 1)), Detached: true, Name: "local"), default);
        var service = host.Services.GetRequiredService<SubagentPublicService>();
        var page = await service.AgentListAsync(new(laterRoot), 0, 50, default);
        Assert.Equal(2, page.Total);
        Assert.Null(page.NextCursor);
        Assert.Equal(2, page.Agents.Count);
        var owned = page.Agents[0];
        Assert.Equal("agent_own", owned.AgentId);
        Assert.Equal("local", owned.Name);
        Assert.True(owned.Owned ?? false);
        var inheritedRow = page.Agents[1];
        Assert.Equal("agent_one", inheritedRow.AgentId);
        Assert.Equal("researcher", inheritedRow.Name);
        Assert.False(inheritedRow.Owned ?? true);
        // Paging crosses the owned -> inherited boundary with one row per page.
        var firstPage = await service.AgentListAsync(new(laterRoot), 0, 1, default);
        Assert.Equal(2, firstPage.Total);
        Assert.Equal(1, firstPage.NextCursor);
        var firstRow = Assert.Single(firstPage.Agents);
        Assert.Equal("agent_own", firstRow.AgentId);
        Assert.True(firstRow.Owned ?? false);
        var secondPage = await service.AgentListAsync(new(laterRoot), 1, 1, default);
        Assert.Equal(2, secondPage.Total);
        Assert.Null(secondPage.NextCursor);
        var secondRow = Assert.Single(secondPage.Agents);
        Assert.Equal("agent_one", secondRow.AgentId);
        Assert.False(secondRow.Owned ?? true);
        // The creating root still owns its child; the later root's child appears there as an
        // inherited (other-root) row, so the chat-wide "other roots" scope is symmetric.
        var earlier = await service.AgentListAsync(seeded.Root, 0, 50, default);
        Assert.True(Assert.Single(earlier.Agents, agent => agent.AgentId == "agent_one").Owned ?? false);
        Assert.False(Assert.Single(earlier.Agents, agent => agent.AgentId == "agent_own").Owned ?? true);
    }

    private static async Task<string?> ErrorCodeAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error_code").GetString();

    private sealed record SeededChild(RunId Root, RunId Child);

    private static async Task<SeededChild> SeedObservedChildAsync(BackendWebApplicationFactory host, HttpClient client,
        TempWorkspace tmp, string sessionId, bool detached = false, string? childName = null)
    {
        var rootId = await CreateRunAsync(client, sessionId, tmp.Path, "root", Guid.NewGuid().ToString("N"));
        var events = host.Services.GetRequiredService<IHarnessEventStore>();
        var root = (await events.GetRunAsync(new(rootId), default))!;
        var child = new AgentRun(new("run_" + Guid.NewGuid().ToString("N")), new(Guid.NewGuid().ToString("N")), root.WorkspaceId,
            new(HarnessRunState.Created), 0, 1, 1, 0, 0, root.Preset, root.PolicySnapshotVersion, root.PolicySnapshotSha256,
            root.CreatedAt, root.CreatedAt);
        var agents = host.Services.GetRequiredService<SqliteSubagentStore>();
        await agents.CreateAsync(new("agent_one", root.RunId, "fixture_spawn", SubagentRole.Review,
            new(child, [new(new("evt_" + Guid.NewGuid().ToString("N")), HarnessEventKind.RunStateChanged, safeCode: "subagent_queued")], [], [],
                new(new string('c', 64), new string('d', 64), 1)), Detached: detached, Name: childName), default);
        await host.Services.GetRequiredService<SqliteAgentRunProviderSelectionStore>().PinAsync(child.RunId,
            MetadataPin("Anthropic", "anthropic", "anthropic_messages", "stored-claude", "Stored Claude", 100_000, 4096, AgentToolProfiles.Current),
            default);
        var step = new ModelStepId("step_" + new string('a', 32));
        var reasoningId = new PayloadId("payload_" + Guid.NewGuid().ToString("N"));
        var textId = new PayloadId("payload_" + Guid.NewGuid().ToString("N"));
        var usageId = new PayloadId("payload_" + Guid.NewGuid().ToString("N"));
        var advisorId = new PayloadId("payload_" + Guid.NewGuid().ToString("N"));
        var newEvents = new List<HarnessEventIntent>
        {
            new(new("evt_" + Guid.NewGuid().ToString("N")), HarnessEventKind.ModelStepStarted, modelStepId: step),
            new(new("evt_" + Guid.NewGuid().ToString("N")), HarnessEventKind.ModelReasoningRecorded, modelStepId: step, payloadId: reasoningId),
            new(new("evt_" + Guid.NewGuid().ToString("N")), HarnessEventKind.ModelStepCompleted, modelStepId: step, payloadId: textId),
            new(new("evt_" + Guid.NewGuid().ToString("N")), HarnessEventKind.ModelUsageRecorded, modelStepId: step, payloadId: usageId, safeCode: "reported"),
            new(new("evt_" + Guid.NewGuid().ToString("N")), HarnessEventKind.ModelUsageRecorded, modelStepId: step, payloadId: advisorId, safeCode: "advisor_usage"),
        };
        var newPayloads = new List<HarnessPayloadIntent>
        {
            Payload(reasoningId, HarnessPayloadKind.ModelReasoning, "reasoning text", HarnessPayloadEncoding.Utf8Text, HarnessPayloadAudience.AuthenticatedClient),
            Payload(textId, HarnessPayloadKind.AssistantText, "child narration", HarnessPayloadEncoding.Utf8Text,
                HarnessPayloadAudience.AuthenticatedClient | HarnessPayloadAudience.ModelContext),
            Payload(usageId, HarnessPayloadKind.ModelUsage, "{\"input_tokens\":1234,\"output_tokens\":5,\"total_tokens\":1239}",
                HarnessPayloadEncoding.Json, HarnessPayloadAudience.AuthenticatedClient | HarnessPayloadAudience.ModelContext),
            Payload(advisorId, HarnessPayloadKind.ModelUsage, "{\"input_tokens\":9999,\"output_tokens\":1}",
                HarnessPayloadEncoding.Json, HarnessPayloadAudience.AuthenticatedClient | HarnessPayloadAudience.ModelContext),
        };
        var now = DateTimeOffset.UtcNow;
        var next = new AgentRun(child.RunId, child.SessionId, child.WorkspaceId, new(HarnessRunState.Running),
            child.Version + 1, child.LastSequence + newEvents.Count, child.BudgetWindow, child.ModelStepsInWindow, child.ToolCallsInWindow,
            child.Preset, child.PolicySnapshotVersion, child.PolicySnapshotSha256, child.CreatedAt, now,
            permissionProfileVersion: child.PermissionProfileVersion);
        var commit = await events.CommitAsync(new HarnessCommit(child.RunId, child.Version, next, newEvents, newPayloads, []), default);
        Assert.Equal(HarnessCommitOutcome.Committed, commit.Outcome);
        return new SeededChild(root.RunId, child.RunId);
    }

    private static HarnessPayloadIntent Payload(PayloadId id, HarnessPayloadKind kind, string content,
        HarnessPayloadEncoding encoding, HarnessPayloadAudience audience)
    {
        var bytes = Encoding.UTF8.GetBytes(content);
        return new(id, kind, audience, encoding, bytes.Length, bytes);
    }
}
