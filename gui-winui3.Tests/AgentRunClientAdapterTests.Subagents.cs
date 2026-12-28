using System.Net;
using System.Net.Http;
using System.Text;
using RuApp.Services;
using Xunit;
namespace RuApp.Tests;
public sealed partial class AgentRunClientAdapterTests
{
    [Fact]
    public void Subagent_client_observes_chooses_the_next_attempt_model_and_controls_a_child()
    {
        // The user may choose a child's next model and effort, stop it permanently, interrupt
        // its current turn, queue a follow-up and read the Shared work board; applying a
        // child's result and answering its approvals stay the main agent's.
        Assert.Equal(new[] { "CancelSubagentAsync", "ClearSubagentModelAsync", "GetChildContextAsync", "GetSubagentAsync",
                "InterruptSubagentAsync", "ListChildActivityAsync", "ListSubagentsAsync", "ListSubagentTasksAsync",
                "SendSubagentMessageAsync", "SetSubagentModelAsync" },
            typeof(ISubagentClient).GetMethods().Select(m => m.Name).OrderBy(x => x).ToArray());
    }

    [Fact]
    public async Task Child_activity_reads_the_dedicated_attempt_activity_route()
    {
        var handler = new FakeHttpHandler
        {
            Responder = _ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    "{\"activities\":[],\"transcript\":[{\"sequence\":2,\"kind\":\"text\",\"text\":\"child narration\"}],\"has_more\":false}",
                    Encoding.UTF8, "application/json"),
            },
        };
        using var http = new HttpClient(handler);
        using var adapter = new AgentRunClientAdapter(MakeSession(), http);

        var replay = await adapter.ListChildActivityAsync(RunId, "agent_one", 2, CancellationToken.None);

        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Get, request.Method);
        Assert.Equal($"/agent/v1/runs/{RunId}/subagents/agent_one/attempts/2/activity", request.RequestUri!.AbsolutePath);
        Assert.Equal("child narration", Assert.Single(replay.Transcript).Text);
        Assert.Empty(replay.Activities);
    }

    [Fact]
    public async Task Subagent_controls_use_their_dedicated_interrupt_message_and_task_board_routes()
    {
        const string detail = "{\"root_run_id\":\"" + RunId + "\",\"agent\":{\"agent_id\":\"agent_one\","
            + "\"role\":\"coding\",\"task\":\"Fix it.\",\"canceled\":false,\"attempts\":[],\"results\":[]},\"result\":null}";
        var handler = new FakeHttpHandler
        {
            AsyncResponder = async (request, _) =>
            {
                var path = request.RequestUri!.AbsolutePath;
                if (path.EndsWith("/interrupt", StringComparison.Ordinal))
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent("{\"interrupted\":true,\"detail\":" + detail + "}", Encoding.UTF8, "application/json"),
                    };
                if (path.EndsWith("/message", StringComparison.Ordinal))
                {
                    var body = await request.Content!.ReadAsStringAsync();
                    Assert.Contains("Check the edge cases.", body, StringComparison.Ordinal);
                    return new HttpResponseMessage(HttpStatusCode.Accepted)
                    {
                        Content = new StringContent(
                            "{\"accepted\":true,\"message_id\":\"user_0123456789abcdef0123456789abcdef\",\"author\":\"user\","
                            + "\"delivery\":\"queued\",\"detail\":" + detail + "}",
                            Encoding.UTF8, "application/json"),
                    };
                }
                if (path.EndsWith("/tasks", StringComparison.Ordinal))
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent(
                            "{\"tasks\":[{\"task_id\":\"task-1\",\"revision\":1,\"subject\":\"Inspect parser\","
                            + "\"description\":\"Read it.\",\"status\":\"pending\",\"owner\":null,\"owner_agent_id\":null,"
                            + "\"blocked_by\":[],\"write_scopes\":[\"src/parser\"],\"required_access\":\"any\",\"ready\":true,"
                            + "\"write_scope_warnings\":[],\"created_at\":\"2026-12-27T00:00:00.0000000Z\","
                            + "\"updated_at\":\"2026-12-27T00:00:00.0000000Z\",\"completed_at\":null}],"
                            + "\"total\":1,\"next_cursor\":null}",
                            Encoding.UTF8, "application/json"),
                    };
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            },
        };
        using var http = new HttpClient(handler);
        using var adapter = new AgentRunClientAdapter(MakeSession(), http);

        var interrupted = await adapter.InterruptSubagentAsync(RunId, "agent_one", CancellationToken.None);
        var sent = await adapter.SendSubagentMessageAsync(RunId, "agent_one", "Check the edge cases.", CancellationToken.None);
        var tasks = await adapter.ListSubagentTasksAsync(RunId, null, null, null, null, 100, null, CancellationToken.None);

        Assert.True(interrupted.Interrupted);
        Assert.True(sent.Accepted);
        Assert.Equal("queued", sent.Delivery);
        Assert.Equal("task-1", Assert.Single(tasks.Tasks).TaskId);
        Assert.Equal(1, tasks.Total);
        Assert.Equal(
            new[]
            {
                (HttpMethod.Post, $"/agent/v1/runs/{RunId}/subagents/agent_one/interrupt"),
                (HttpMethod.Post, $"/agent/v1/runs/{RunId}/subagents/agent_one/message"),
                (HttpMethod.Get, $"/agent/v1/runs/{RunId}/subagents/tasks?limit=100"),
            },
            handler.Requests.Select(request => (request.Method, request.RequestUri!.PathAndQuery)));
    }
}
