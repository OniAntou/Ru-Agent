using System.Net;
using System.Text;
using RuAgent.Protocol.Subagents;
using Xunit;

namespace RuAgent.Client.Tests;

public sealed partial class AgentApiClientTests
{
    [Fact]
    public async Task Subagent_reads_bind_root_and_agent_and_keep_bearer_on_request()
    {
        var calls = new List<string>();
        using var http = new HttpClient(new FakeHandler(r =>
        {
            calls.Add(r.Method + " " + r.RequestUri!.PathAndQuery);
            Assert.NotNull(r.Headers.Authorization);
            var body = r.Method == HttpMethod.Get
                ? "{\"root_run_id\":\"run_aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa\",\"root_status\":\"waiting_subagents\",\"snapshot_id\":\"snapshot\",\"agents\":[],\"preparations\":[],\"unavailable_attempts\":0,\"usage\":{\"model_steps\":0,\"reported_steps\":0,\"is_complete\":false}}"
                : "{\"agent_id\":\"agent_one\",\"accepted\":true}";
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }));
        using var client = new AgentApiClient(Session(), http);
        const string root = "run_aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
        Assert.Equal("waiting_subagents", (await client.ListSubagentsAsync(root)).RootStatus);
        Assert.Equal(new[] { $"GET /agent/v1/runs/{root}/subagents" }, calls);
        await Assert.ThrowsAsync<AgentApiException>(() => client.GetSubagentAsync(root, "../another"));
        var methods = typeof(AgentApiClient).GetMethods().Select(m => m.Name).ToArray();
        // Users can stop, interrupt, follow up and read the shared task board; applying or
        // approving a child's work remains the main agent's action.
        foreach (var control in new[] { "CancelSubagentAsync", "InterruptSubagentAsync", "SendSubagentMessageAsync", "ListSubagentTasksAsync" })
            Assert.Contains(control, methods);
        Assert.DoesNotContain("ApplySubagentAsync", methods);
        Assert.DoesNotContain("ApproveSubagentAsync", methods);
    }

    private const string SubagentDetailBody =
        "{\"root_run_id\":\"run_aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa\",\"agent\":{\"agent_id\":\"agent_one\",\"role\":\"coding\",\"task\":\"Fix it.\",\"canceled\":false,\"attempts\":[],\"results\":[]},\"result\":null}";

    [Fact]
    public async Task Interrupt_subagent_posts_to_the_interrupt_route_and_reports_whether_the_attempt_ended()
    {
        var calls = new List<string>();
        var responses = new Queue<string>(
        [
            "{\"interrupted\":true,\"detail\":" + SubagentDetailBody + "}",
            "{\"interrupted\":false,\"detail\":" + SubagentDetailBody + "}",
        ]);
        using var http = new HttpClient(new FakeHandler(r =>
        {
            calls.Add(r.Method + " " + r.RequestUri!.PathAndQuery);
            Assert.NotNull(r.Headers.Authorization);
            Assert.Null(r.Content);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(responses.Dequeue(), Encoding.UTF8, "application/json"),
            };
        }));
        using var client = new AgentApiClient(Session(), http);
        const string root = "run_aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";

        var interrupted = await client.InterruptSubagentAsync(root, "agent_one");
        var noop = await client.InterruptSubagentAsync(root, "agent_one");

        Assert.True(interrupted.Interrupted);
        Assert.False(noop.Interrupted);
        Assert.Equal(root, interrupted.Detail.RootRunId);
        Assert.Equal("agent_one", interrupted.Detail.Agent.AgentId);
        Assert.Equal(new[]
        {
            $"POST /agent/v1/runs/{root}/subagents/agent_one/interrupt",
            $"POST /agent/v1/runs/{root}/subagents/agent_one/interrupt",
        }, calls);
        await Assert.ThrowsAsync<AgentApiException>(() => client.InterruptSubagentAsync(root, "../another"));
        await Assert.ThrowsAsync<AgentApiException>(() => client.InterruptSubagentAsync("not-a-run", "agent_one"));
        Assert.Equal(2, calls.Count);
    }

    [Fact]
    public async Task Send_subagent_message_posts_bounded_text_and_reports_queued_delivery()
    {
        var calls = new List<string>();
        var bodies = new List<string>();
        using var http = new HttpClient(new FakeHandler(async r =>
        {
            calls.Add(r.Method + " " + r.RequestUri!.PathAndQuery);
            bodies.Add(await r.Content!.ReadAsStringAsync());
            Assert.NotNull(r.Headers.Authorization);
            return new HttpResponseMessage(HttpStatusCode.Accepted)
            {
                Content = new StringContent(
                    "{\"accepted\":true,\"message_id\":\"user_0123456789abcdef0123456789abcdef\",\"author\":\"user\","
                    + "\"delivery\":\"queued\",\"detail\":" + SubagentDetailBody + "}",
                    Encoding.UTF8, "application/json"),
            };
        }));
        using var client = new AgentApiClient(Session(), http);
        const string root = "run_aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";

        var sent = await client.SendSubagentMessageAsync(root, "agent_one", "Check the empty input boundary.");

        Assert.True(sent.Accepted);
        Assert.Equal("user_0123456789abcdef0123456789abcdef", sent.MessageId);
        Assert.Equal("user", sent.Author);
        Assert.Equal("queued", sent.Delivery);
        Assert.Equal(root, sent.Detail.RootRunId);
        Assert.Equal(new[] { $"POST /agent/v1/runs/{root}/subagents/agent_one/message" }, calls);
        using var body = System.Text.Json.JsonDocument.Parse(Assert.Single(bodies));
        Assert.Equal("Check the empty input boundary.", body.RootElement.GetProperty("message").GetString());

        // Bounds are checked before any request is made.
        await Assert.ThrowsAsync<AgentApiException>(() => client.SendSubagentMessageAsync(root, "agent_one", "   "));
        await Assert.ThrowsAsync<AgentApiException>(() => client.SendSubagentMessageAsync(root, "agent_one", new string('x', SubagentLimits.MaxTaskCharacters + 1)));
        await Assert.ThrowsAsync<AgentApiException>(() => client.SendSubagentMessageAsync(root, "../another", "hello"));
        Assert.Single(calls);
    }

    [Fact]
    public async Task Send_subagent_message_surfaces_named_attempt_limit_and_canceled_refusals()
    {
        foreach (var (status, code) in new[]
        {
            (HttpStatusCode.Conflict, "subagent_attempt_limit"),
            (HttpStatusCode.Conflict, "subagent_canceled"),
            (HttpStatusCode.BadRequest, "subagent_message_invalid"),
        })
        {
            using var http = new HttpClient(new FakeHandler(_ => new HttpResponseMessage(status)
            {
                Content = new StringContent("{\"error_code\":\"" + code + "\"}", Encoding.UTF8, "application/json"),
            }));
            using var client = new AgentApiClient(Session(), http);
            var error = await Assert.ThrowsAsync<AgentApiException>(() =>
                client.SendSubagentMessageAsync("run_aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", "agent_one", "hello"));
            Assert.Equal(code, error.ErrorCode);
            Assert.Equal((int)status, error.StatusCode);
        }
    }

    [Fact]
    public async Task List_subagent_tasks_reads_the_chat_board_with_filters_and_cursor()
    {
        var calls = new List<string>();
        using var http = new HttpClient(new FakeHandler(r =>
        {
            calls.Add(r.Method + " " + r.RequestUri!.PathAndQuery);
            Assert.NotNull(r.Headers.Authorization);
            Assert.Null(r.Content);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    "{\"tasks\":[{\"task_id\":\"task-1\",\"revision\":2,\"subject\":\"Inspect parser\","
                    + "\"description\":\"Read it.\",\"status\":\"pending\",\"owner\":null,\"owner_agent_id\":null,"
                    + "\"blocked_by\":[\"task-0\"],\"write_scopes\":[\"src/parser\"],\"required_access\":\"workspace_write\","
                    + "\"ready\":false,\"write_scope_warnings\":[\"write scopes overlap with task-9\"],"
                    + "\"created_at\":\"2026-12-27T00:00:00.0000000Z\",\"updated_at\":\"2026-12-27T00:01:00.0000000Z\","
                    + "\"completed_at\":null}],\"total\":3,\"next_cursor\":\"20\"}",
                    Encoding.UTF8, "application/json"),
            };
        }));
        using var client = new AgentApiClient(Session(), http);
        const string root = "run_aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";

        var page = await client.ListSubagentTasksAsync(root, status: "pending", owner: null, unowned: true,
            ready: false, limit: 20, cursor: "20");

        Assert.Equal(3, page.Total);
        Assert.Equal("20", page.NextCursor);
        var task = Assert.Single(page.Tasks);
        Assert.Equal("task-1", task.TaskId);
        Assert.Equal(2, task.Revision);
        Assert.Equal("Inspect parser", task.Subject);
        Assert.Equal("Read it.", task.Description);
        Assert.Equal("pending", task.Status);
        Assert.Null(task.Owner);
        Assert.Null(task.OwnerAgentId);
        Assert.Equal(new[] { "task-0" }, task.BlockedBy);
        Assert.Equal(new[] { "src/parser" }, task.WriteScopes);
        Assert.Equal("workspace_write", task.RequiredAccess);
        Assert.False(task.Ready);
        Assert.Equal(new[] { "write scopes overlap with task-9" }, task.WriteScopeWarnings);
        Assert.Equal("2026-12-27T00:00:00.0000000Z", task.CreatedAt);
        Assert.Equal("2026-12-27T00:01:00.0000000Z", task.UpdatedAt);
        Assert.Null(task.CompletedAt);
        Assert.Equal(
            $"GET /agent/v1/runs/{root}/subagents/tasks?status=pending&unowned=true&ready=false&limit=20&cursor=20",
            Assert.Single(calls));

        // Defaults and validation: no query string for the default page, and bad coordinates
        // never reach the Host.
        await client.ListSubagentTasksAsync(root);
        Assert.Equal($"GET /agent/v1/runs/{root}/subagents/tasks", calls[^1]);
        await Assert.ThrowsAsync<AgentApiException>(() => client.ListSubagentTasksAsync(root, status: "bogus"));
        await Assert.ThrowsAsync<AgentApiException>(() => client.ListSubagentTasksAsync(root, owner: "lead", unowned: true));
        await Assert.ThrowsAsync<AgentApiException>(() => client.ListSubagentTasksAsync(root, owner: " "));
        await Assert.ThrowsAsync<AgentApiException>(() => client.ListSubagentTasksAsync(root, limit: 0));
        await Assert.ThrowsAsync<AgentApiException>(() => client.ListSubagentTasksAsync(root, limit: 101));
        await Assert.ThrowsAsync<AgentApiException>(() => client.ListSubagentTasksAsync(root, cursor: "abc"));
        await Assert.ThrowsAsync<AgentApiException>(() => client.ListSubagentTasksAsync(root, cursor: ""));
        await Assert.ThrowsAsync<AgentApiException>(() => client.ListSubagentTasksAsync("not-a-run"));
        Assert.Equal(2, calls.Count);
    }

    [Fact]
    public async Task Cancel_subagent_posts_to_that_child_only_and_keeps_bearer()
    {
        var calls = new List<string>();
        using var http = new HttpClient(new FakeHandler(r =>
        {
            calls.Add(r.Method + " " + r.RequestUri!.PathAndQuery);
            Assert.NotNull(r.Headers.Authorization);
            const string body = "{\"root_run_id\":\"run_aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa\",\"agent\":{\"agent_id\":\"agent_one\",\"role\":\"coder\",\"task\":null,\"canceled\":true,\"attempts\":[],\"results\":[]},\"result\":null}";
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }));
        using var client = new AgentApiClient(Session(), http);
        const string root = "run_aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";

        var detail = await client.CancelSubagentAsync(root, "agent_one");

        Assert.True(detail.Agent.Canceled);
        Assert.Equal(new[] { $"POST /agent/v1/runs/{root}/subagents/agent_one/cancel" }, calls);
        await Assert.ThrowsAsync<AgentApiException>(() => client.CancelSubagentAsync(root, "../another"));
        Assert.Single(calls);
    }

    [Fact]
    public async Task Subagent_attempt_reads_use_root_scoped_attempt_routes_and_validate_coordinates()
    {
        var calls = new List<string>();
        const string root = "run_aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
        const string child = "run_bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";
        using var http = new HttpClient(new FakeHandler(r =>
        {
            calls.Add(r.Method + " " + r.RequestUri!.PathAndQuery);
            Assert.NotNull(r.Headers.Authorization);
            return r.RequestUri!.AbsolutePath.EndsWith("/context", StringComparison.Ordinal)
                ? Response(new
                {
                    root_run_id = root,
                    agent_id = "agent_one",
                    attempt = 2,
                    run = new
                    {
                        run_id = child,
                        session_id = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb",
                        workspace_id = "ws_1",
                        status = "running",
                        preset = "standard",
                        policy_snapshot_version = 1L,
                        policy_snapshot_sha256 = new string('a', 64),
                        version = 1L,
                        last_sequence = 1L,
                        created_at = "2026-12-17T00:00:00Z",
                        updated_at = "2026-12-17T00:00:00Z",
                        provider_protocol = "chat_completions",
                        context_window_tokens = 200_000L,
                    },
                    usage = new { input_tokens = 1234, output_tokens = 5 },
                })
                : Response(new { activities = Array.Empty<object>(), transcript = Array.Empty<object>(), has_more = true, next_before_sequence = 42L, older_count = 3 });
        }));
        using var client = new AgentApiClient(Session(), http);

        var page = await client.GetSubagentAttemptActivityAsync(root, "agent_one", 2, beforeSequence: 99, limit: 20);
        var context = await client.GetSubagentAttemptContextAsync(root, "agent_one", 2);
        var byName = await client.GetSubagentAttemptContextAsync(root, "researcher", 2);
        Assert.Equal("agent_one", byName.AgentId);

        Assert.True(page.HasMore);
        Assert.Equal(42L, page.NextBeforeSequence);
        Assert.Equal(3, page.OlderCount);
        Assert.Equal(child, context.Run.RunId);
        Assert.Equal(200_000L, context.Run.ContextWindowTokens);
        Assert.Equal(1234, context.Usage!.Value.GetProperty("input_tokens").GetInt32());
        Assert.Equal(new[]
        {
            $"GET /agent/v1/runs/{root}/subagents/agent_one/attempts/2/activity?before_sequence=99&limit=20",
            $"GET /agent/v1/runs/{root}/subagents/agent_one/attempts/2/context",
            $"GET /agent/v1/runs/{root}/subagents/researcher/attempts/2/context",
        }, calls);
        // Invalid child coordinates and cursors never reach the Host.
        await Assert.ThrowsAsync<AgentApiException>(() => client.GetSubagentAttemptActivityAsync(root, "../another", 1));
        await Assert.ThrowsAsync<AgentApiException>(() => client.GetSubagentAttemptActivityAsync(root, "agent_one", 1, beforeSequence: 0));
        await Assert.ThrowsAsync<AgentApiException>(() => client.GetSubagentAttemptActivityAsync(root, "agent_one", 1, limit: 0));
        await Assert.ThrowsAsync<AgentApiException>(() => client.GetSubagentAttemptContextAsync(root, "agent_one", 0));
        await Assert.ThrowsAsync<AgentApiException>(() => client.GetSubagentAttemptContextAsync(root, "agent_one", 4));
        await Assert.ThrowsAsync<AgentApiException>(() => client.GetSubagentAttemptContextAsync("not-a-run", "agent_one", 1));
        Assert.Equal(3, calls.Count);
    }
}
