using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using RuAgent.Harness.Core;
using RuAgent.Harness.Core.Persistence;
using RuAgent.Harness.Core.Subagents;
using RuAgent.Harness.Persistence.Subagents;
using RuAgent.Protocol.Subagents;
using Xunit;

namespace RuBackend.Tests.Harness;

public sealed partial class AgentSessionRunsTests
{
    [Fact]
    public async Task Subagent_HTTP_is_authenticated_owned_bounded_and_never_messages_or_applies_for_every_root_state()
    {
        using var tmp = TempWorkspace.Create();
        using var host = new BackendWebApplicationFactory(dataPaths: tmp.DataPaths);
        using var client = host.CreateAuthenticatedClient();
        var session = await CreateSessionAsync(client);
        var rootId = await CreateRunAsync(client, session, tmp.Path, "root", Guid.NewGuid().ToString("N"));
        var events = host.Services.GetRequiredService<IHarnessEventStore>();
        var root = (await events.GetRunAsync(new(rootId), default))!;
        var child = new AgentRun(new("run_" + Guid.NewGuid().ToString("N")), new(Guid.NewGuid().ToString("N")), root.WorkspaceId,
            new(HarnessRunState.Created), 0, 1, 1, 0, 0, root.Preset, root.PolicySnapshotVersion, root.PolicySnapshotSha256,
            root.CreatedAt, root.CreatedAt);
        var agents = host.Services.GetRequiredService<SqliteSubagentStore>();
        await agents.CreateAsync(new("agent_one", root.RunId, "fixture_spawn", SubagentRole.Review,
            new(child, [new(new("evt_" + Guid.NewGuid().ToString("N")), HarnessEventKind.RunStateChanged, safeCode: "subagent_queued")], [], [],
                new(new string('c', 64), new string('d', 64), 1))), default);
        var path = $"/agent/v1/runs/{rootId}/subagents";
        using (var anonymous = host.CreateClient())
        {
            foreach (var (method, suffix) in new[] { (HttpMethod.Get, ""), (HttpMethod.Get, "/agent_one"),
                (HttpMethod.Post, "/agent_one/messages"), (HttpMethod.Post, "/agent_one/cancel"), (HttpMethod.Post, "/agent_one/apply"),
                (HttpMethod.Put, "/agent_one/model"), (HttpMethod.Delete, "/agent_one/model"),
                (HttpMethod.Post, "/agent_one/interrupt"), (HttpMethod.Post, "/agent_one/message"), (HttpMethod.Get, "/tasks") })
            {
                using var request = new HttpRequestMessage(method, path + suffix);
                Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.SendAsync(request)).StatusCode);
            }
        }
        var list = await client.GetFromJsonAsync<SubagentListResponse>(path);
        Assert.Equal("agent_one", Assert.Single(list!.Agents).AgentId);
        var listed = Assert.Single(list.Agents[0].Attempts);
        Assert.Null(listed.Model);
        // A queued attempt has a creation instant and nothing else; no value here ticks.
        Assert.NotNull(listed.CreatedAt);
        Assert.Null(listed.AdmittedAt);
        Assert.Null(listed.EndedAt);
        Assert.Null(list.Agents[0].Profile);
        Assert.False(list.Usage.IsComplete);
        Assert.Equal(list.SnapshotId, (await client.GetFromJsonAsync<SubagentListResponse>(path))!.SnapshotId);
        // The main agent's message route and apply stay unmapped for users: their follow-ups
        // go through the dedicated /message route, and they can interrupt or stop (cancel).
        foreach (var action in new[] { "messages", "apply" })
        {
            using var response = await client.PostAsJsonAsync(path + "/agent_one/" + action,
                new { message_id = "user_fixture", message = "Check cancellation", result_version = 1 });
            Assert.Equal(HttpStatusCode.MethodNotAllowed, response.StatusCode);
        }
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync(path + "/agent_one?result_version=1&offset=-1")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(path + "/agent_other")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/agent/v1/runs/{child.RunId.Value}/subagents")).StatusCode);
        await client.PostAsync($"/agent/v1/runs/{rootId}/cancel", null);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(path)).StatusCode);
        foreach (var action in new[] { "messages", "apply" })
            Assert.Equal(HttpStatusCode.MethodNotAllowed, (await client.PostAsJsonAsync(path + "/agent_one/" + action, new { })).StatusCode);
        // A canceled family refuses both softer controls; neither revives a canceled child.
        using (var interrupted = await client.PostAsync(path + "/agent_one/interrupt", null))
            Assert.Equal(HttpStatusCode.Conflict, interrupted.StatusCode);
        using (var messaged = await client.PostAsJsonAsync(path + "/agent_one/message", new { message = "Revive" }))
            Assert.Equal(HttpStatusCode.Conflict, messaged.StatusCode);
    }

    [Fact]
    public async Task Subagent_model_choice_is_validated_owned_and_never_messages_the_child()
    {
        using var tmp = TempWorkspace.Create();
        using var host = new BackendWebApplicationFactory(dataPaths: tmp.DataPaths);
        using var client = host.CreateAuthenticatedClient();
        var session = await CreateSessionAsync(client);
        var rootId = await CreateRunAsync(client, session, tmp.Path, "root", Guid.NewGuid().ToString("N"));
        var events = host.Services.GetRequiredService<IHarnessEventStore>();
        var root = (await events.GetRunAsync(new(rootId), default))!;
        var child = new AgentRun(new("run_" + Guid.NewGuid().ToString("N")), new(Guid.NewGuid().ToString("N")), root.WorkspaceId,
            new(HarnessRunState.Created), 0, 1, 1, 0, 0, root.Preset, root.PolicySnapshotVersion, root.PolicySnapshotSha256,
            root.CreatedAt, root.CreatedAt);
        var agents = host.Services.GetRequiredService<SqliteSubagentStore>();
        await agents.CreateAsync(new("agent_one", root.RunId, "fixture_spawn", SubagentRole.Review,
            new(child, [new(new("evt_" + Guid.NewGuid().ToString("N")), HarnessEventKind.RunStateChanged, safeCode: "subagent_queued")], [], [],
                new(new string('c', 64), new string('d', 64), 1))), default);
        var path = $"/agent/v1/runs/{rootId}/subagents/agent_one/model";

        foreach (var body in new object[] { new { backend = "not-a-provider", model = "m" }, new { backend = "anthropic", model = "" },
            new { backend = "anthropic", model = "m", reasoning_effort = new string('x', 33) } })
        {
            using var invalid = await client.PutAsJsonAsync(path, body);
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        }
        using (var malformed = await client.PutAsync(path, new StringContent("{", System.Text.Encoding.UTF8, "application/json")))
            Assert.Equal(HttpStatusCode.BadRequest, malformed.StatusCode);
        // No provider has a stored sign-in here, so the model cannot be pinned: the same named
        // refusal as a spawn-time override, nothing stored.
        using (var unavailable = await client.PutAsJsonAsync(path, new { backend = "anthropic", model = "claude-unlisted" }))
        {
            Assert.Equal(HttpStatusCode.Conflict, unavailable.StatusCode);
            Assert.Equal("subagent_model_unavailable_signed_in",
                (await unavailable.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error_code").GetString());
        }
        using (var cleared = await client.DeleteAsync(path))
        {
            Assert.Equal(HttpStatusCode.OK, cleared.StatusCode);
            Assert.Null((await cleared.Content.ReadFromJsonAsync<SubagentDetailResponse>())!.Agent.PendingModel);
        }
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync($"/agent/v1/runs/{rootId}/subagents/agent_other/model")).StatusCode);
        Assert.Empty(await agents.ReadPendingMessagesAsync(root.RunId, "agent_one", default));
    }

    [Fact]
    public async Task Stopping_a_subagent_cancels_only_that_child_and_cannot_reach_another_root()
    {
        using var tmp = TempWorkspace.Create();
        using var host = new BackendWebApplicationFactory(dataPaths: tmp.DataPaths);
        using var client = host.CreateAuthenticatedClient();
        var session = await CreateSessionAsync(client);
        var rootId = await CreateRunAsync(client, session, tmp.Path, "root", Guid.NewGuid().ToString("N"));
        var events = host.Services.GetRequiredService<IHarnessEventStore>();
        var root = (await events.GetRunAsync(new(rootId), default))!;
        var agents = host.Services.GetRequiredService<SqliteSubagentStore>();
        var children = new Dictionary<string, RunId>();
        foreach (var agentId in new[] { "agent_one", "agent_two" })
        {
            var child = new AgentRun(new("run_" + Guid.NewGuid().ToString("N")), new(Guid.NewGuid().ToString("N")), root.WorkspaceId,
                new(HarnessRunState.Created), 0, 1, 1, 0, 0, root.Preset, root.PolicySnapshotVersion, root.PolicySnapshotSha256,
                root.CreatedAt, root.CreatedAt);
            await agents.CreateAsync(new(agentId, root.RunId, "fixture_" + agentId, SubagentRole.Review,
                new(child, [new(new("evt_" + Guid.NewGuid().ToString("N")), HarnessEventKind.RunStateChanged, safeCode: "subagent_queued")], [], [],
                    new(new string('c', 64), new string('d', 64), 1)), Detached: true), default);
            children[agentId] = child.RunId;
        }
        var path = $"/agent/v1/runs/{rootId}/subagents";

        using (var stopped = await client.PostAsync(path + "/agent_one/cancel", null))
        {
            Assert.Equal(HttpStatusCode.OK, stopped.StatusCode);
            Assert.True((await stopped.Content.ReadFromJsonAsync<SubagentDetailResponse>())!.Agent.Canceled);
        }

        var one = (await events.GetRunAsync(children["agent_one"], default))!;
        Assert.Equal(HarnessRunState.Cancelled, one.State);
        Assert.Equal("subagent_canceled", one.TerminalErrorCode);
        Assert.False((await events.GetRunAsync(children["agent_two"], default))!.State.IsTerminal());
        Assert.False((await events.GetRunAsync(root.RunId, default))!.State.IsTerminal());
        Assert.False(await agents.IsFamilyCanceledAsync(root.RunId, default));
        // Stopping twice is harmless; an unknown child or another session's root is not found.
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync(path + "/agent_one/cancel", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync(path + "/agent_other/cancel", null)).StatusCode);
        var otherSession = await CreateSessionAsync(client);
        var otherRoot = await CreateRunAsync(client, otherSession, tmp.Path, "other", Guid.NewGuid().ToString("N"));
        Assert.Equal(HttpStatusCode.NotFound,
            (await client.PostAsync($"/agent/v1/runs/{otherRoot}/subagents/agent_two/cancel", null)).StatusCode);
        Assert.False((await events.GetRunAsync(children["agent_two"], default))!.State.IsTerminal());
    }

    [Fact]
    public async Task Subagent_list_and_detail_expose_followup_status_additively()
    {
        using var tmp = TempWorkspace.Create();
        using var host = new BackendWebApplicationFactory(dataPaths: tmp.DataPaths);
        using var client = host.CreateAuthenticatedClient();
        var session = await CreateSessionAsync(client);
        var rootId = await CreateRunAsync(client, session, tmp.Path, "root", Guid.NewGuid().ToString("N"));
        var events = host.Services.GetRequiredService<IHarnessEventStore>();
        var root = (await events.GetRunAsync(new(rootId), default))!;
        var child = new AgentRun(new("run_" + Guid.NewGuid().ToString("N")), new(Guid.NewGuid().ToString("N")), root.WorkspaceId,
            new(HarnessRunState.Created), 0, 1, 1, 0, 0, root.Preset, root.PolicySnapshotVersion, root.PolicySnapshotSha256,
            root.CreatedAt, root.CreatedAt);
        var agents = host.Services.GetRequiredService<SqliteSubagentStore>();
        await agents.CreateAsync(new("agent_one", root.RunId, "fixture_spawn", SubagentRole.Review,
            new(child, [new(new("evt_" + Guid.NewGuid().ToString("N")), HarnessEventKind.RunStateChanged, safeCode: "subagent_queued")], [], [],
                new(new string('c', 64), new string('d', 64), 1))), default);
        var path = $"/agent/v1/runs/{rootId}/subagents";
        var empty = await client.GetFromJsonAsync<SubagentListResponse>(path);
        Assert.Null(Assert.Single(empty!.Agents).Messages);

        await agents.AppendMessageAsync(root.RunId, "agent_one", "message_one", "Follow up", default);
        var queuedJson = await client.GetStringAsync(path);
        using (var document = JsonDocument.Parse(queuedJson))
            Assert.True(document.RootElement.GetProperty("agents")[0].TryGetProperty("messages", out _));
        var queued = await client.GetFromJsonAsync<SubagentListResponse>(path);
        var pending = Assert.Single(queued!.Agents).Messages!;
        Assert.Equal((1, 0, 0), (pending.Pending, pending.Unread, pending.Failed));
        Assert.Null(pending.LastFailureCode);
        Assert.NotEqual(empty.SnapshotId, queued.SnapshotId);

        var active = (await events.GetRunAsync(child.RunId, default))!;
        await events.CommitAsync(SubagentAdmission.CreateTerminalCommit(active,
            new("evt_" + new string('f', 32)), false, "fixture_failure", BackendHarnessTestFixture.Timestamp), default);
        var candidate = Assert.Single(await agents.ListContinuationCandidatesAsync(null, default));
        await agents.RecordContinuationFailureAsync(candidate, "subagent_attempt_limit", default);
        var failed = await client.GetFromJsonAsync<SubagentListResponse>(path);
        var messages = Assert.Single(failed!.Agents).Messages!;
        Assert.Equal((0, 0, 1), (messages.Pending, messages.Unread, messages.Failed));
        Assert.Equal("subagent_attempt_limit", messages.LastFailureCode);
        Assert.NotEqual(queued.SnapshotId, failed.SnapshotId);
        var detail = await client.GetFromJsonAsync<SubagentDetailResponse>(path + "/agent_one");
        Assert.Equal(messages, detail!.Agent.Messages);
    }
}
