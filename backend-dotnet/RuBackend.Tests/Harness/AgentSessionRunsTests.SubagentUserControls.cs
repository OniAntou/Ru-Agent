using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using RuAgent.Harness.Core;
using RuAgent.Harness.Core.Persistence;
using RuAgent.Harness.Persistence.Subagents;
using RuAgent.Protocol.Subagents;
using RuBackend.Harness.Subagents;
using Xunit;

namespace RuBackend.Tests.Harness;

public sealed partial class AgentSessionRunsTests
{
    [Fact]
    public async Task Named_child_is_addressed_by_name_across_http_reads_and_controls()
    {
        using var tmp = TempWorkspace.Create();
        using var host = ObserveOnlyHost(tmp);
        using var client = host.CreateAuthenticatedClient();
        var session = await CreateSessionAsync(client);
        var seeded = await SeedObservedChildAsync(host, client, tmp, session, childName: "researcher");
        var rootId = seeded.Root.Value;
        var basePath = $"/agent/v1/runs/{rootId}/subagents/researcher";

        // Read routes resolve the short name to the canonical child row.
        using (var detail = await client.GetAsync(basePath))
        {
            Assert.Equal(HttpStatusCode.OK, detail.StatusCode);
            var body = await detail.Content.ReadFromJsonAsync<SubagentDetailResponse>();
            Assert.Equal("agent_one", body!.Agent.AgentId);
            Assert.Equal("researcher", body.Agent.Name);
        }
        using (var activity = await client.GetAsync(basePath + "/attempts/1/activity"))
            Assert.Equal(HttpStatusCode.OK, activity.StatusCode);
        using (var context = await client.GetAsync(basePath + "/attempts/1/context"))
        {
            Assert.Equal(HttpStatusCode.OK, context.StatusCode);
            var body = await context.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal("agent_one", body.GetProperty("agent_id").GetString());
        }
        using (var cleared = await client.DeleteAsync(basePath + "/model"))
        {
            Assert.Equal(HttpStatusCode.OK, cleared.StatusCode);
            Assert.Equal("agent_one", (await cleared.Content.ReadFromJsonAsync<SubagentDetailResponse>())!.Agent.AgentId);
        }
        // Changes resolves the name too: this review child has no change set (not a 404 for an
        // unknown agent), proving the lookup reached the canonical child row.
        using (var changes = await client.GetAsync(basePath + "/changes?result_version=1"))
        {
            Assert.Equal(HttpStatusCode.NotFound, changes.StatusCode);
            Assert.Equal("subagent_changes_not_found", await ErrorCodeAsync(changes));
        }
        // PUT model resolves the name before the signed-in provider check.
        using (var unavailable = await client.PutAsJsonAsync(basePath + "/model", new { backend = "anthropic", model = "claude-unlisted" }))
        {
            Assert.Equal(HttpStatusCode.Conflict, unavailable.StatusCode);
            Assert.Equal("subagent_model_unavailable_signed_in", await ErrorCodeAsync(unavailable));
        }

        // Control routes resolve the same name before acting, and answer under the canonical id.
        using (var interrupted = await client.PostAsync(basePath + "/interrupt", null))
        {
            Assert.Equal(HttpStatusCode.OK, interrupted.StatusCode);
            var body = await interrupted.Content.ReadFromJsonAsync<JsonElement>();
            Assert.True(body.GetProperty("interrupted").GetBoolean());
            Assert.Equal("agent_one", body.GetProperty("detail").GetProperty("agent").GetProperty("agent_id").GetString());
        }
        using (var sent = await client.PostAsJsonAsync(basePath + "/message", new { message = "Continue by name" }))
        {
            Assert.Equal(HttpStatusCode.Accepted, sent.StatusCode);
            var body = await sent.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(1, body.GetProperty("detail").GetProperty("agent").GetProperty("messages").GetProperty("pending").GetInt32());
        }
        using (var canceled = await client.PostAsync(basePath + "/cancel", null))
        {
            Assert.Equal(HttpStatusCode.OK, canceled.StatusCode);
            var stopped = (await canceled.Content.ReadFromJsonAsync<SubagentDetailResponse>())!;
            Assert.True(stopped.Agent.Canceled);
            // Stopping settles a queued follow-up; a later follow-up revives the child.
            Assert.NotNull(stopped.Agent.Messages);
            Assert.Equal(0, stopped.Agent.Messages!.Pending);
            Assert.True(stopped.Agent.Messages.Failed >= 1);
        }
        using (var missing = await client.GetAsync($"/agent/v1/runs/{rootId}/subagents/nobody"))
            Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task Followup_to_a_detached_child_through_its_ended_creating_root_is_accepted()
    {
        using var tmp = TempWorkspace.Create();
        using var host = ObserveOnlyHost(tmp);
        using var client = host.CreateAuthenticatedClient();
        var session = await CreateSessionAsync(client);
        var seeded = await SeedObservedChildAsync(host, client, tmp, session, detached: true, childName: "researcher");
        // End the creating root normally, the state in which the chat's subagent panel remains usable.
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
        using (var sent = await client.PostAsJsonAsync($"/agent/v1/runs/{seeded.Root.Value}/subagents/researcher/message",
            new { message = "Continue after the main run ended" }))
        {
            Assert.Equal(HttpStatusCode.Accepted, sent.StatusCode);
            var body = await sent.Content.ReadFromJsonAsync<JsonElement>();
            Assert.True(body.GetProperty("accepted").GetBoolean());
            Assert.Equal(1, body.GetProperty("detail").GetProperty("agent").GetProperty("messages").GetProperty("pending").GetInt32());
        }
        var agents = host.Services.GetRequiredService<SqliteSubagentStore>();
        var pending = Assert.Single(await agents.ReadPendingMessagesAsync(seeded.Root, "agent_one", default));
        Assert.Equal("Continue after the main run ended", pending.Content);
        // The message waits for a running child; once that detached attempt ends it becomes a
        // continuation candidate instead of being stranded.
        Assert.Empty(await agents.ListContinuationCandidatesAsync(null, default));
        await using (var connection = new SqliteConnection($"Data Source={tmp.DataPaths.AgentHarnessDatabase};Pooling=False"))
        {
            await connection.OpenAsync();
            await using var done = connection.CreateCommand();
            done.CommandText = "UPDATE agent_runs SET state=$state, terminal_at_utc=$now, updated_at_utc=$now WHERE run_id=$run";
            done.Parameters.AddWithValue("$state", (int)HarnessRunState.Completed);
            done.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToString("O"));
            done.Parameters.AddWithValue("$run", seeded.Child.Value);
            Assert.Equal(1, await done.ExecuteNonQueryAsync());
        }
        var candidate = Assert.Single(await agents.ListContinuationCandidatesAsync(null, default));
        Assert.Equal("agent_one", candidate.AgentId);
        Assert.Equal(seeded.Root.Value, candidate.RootRunId.Value);
    }

    [Fact]
    public async Task Interrupt_soft_stops_the_attempt_while_cancel_stays_terminal_and_followups_queue()
    {
        using var tmp = TempWorkspace.Create();
        using var host = ObserveOnlyHost(tmp);
        using var client = host.CreateAuthenticatedClient();
        var session = await CreateSessionAsync(client);
        var seeded = await SeedObservedChildAsync(host, client, tmp, session);
        var rootId = seeded.Root.Value;
        var childRunId = seeded.Child.Value;
        var events = host.Services.GetRequiredService<IHarnessEventStore>();
        var agents = host.Services.GetRequiredService<SqliteSubagentStore>();
        var basePath = $"/agent/v1/runs/{rootId}/subagents/agent_one";

        using (var interrupted = await client.PostAsync(basePath + "/interrupt", null))
        {
            Assert.Equal(HttpStatusCode.OK, interrupted.StatusCode);
            var body = await interrupted.Content.ReadFromJsonAsync<JsonElement>();
            Assert.True(body.GetProperty("interrupted").GetBoolean());
            var detail = body.GetProperty("detail");
            Assert.Equal(rootId, detail.GetProperty("root_run_id").GetString());
            Assert.Equal("agent_one", detail.GetProperty("agent").GetProperty("agent_id").GetString());
            Assert.False(detail.GetProperty("agent").GetProperty("canceled").GetBoolean());
            var attempt = detail.GetProperty("agent").GetProperty("attempts").EnumerateArray().Last();
            Assert.Equal("interrupted", attempt.GetProperty("status").GetString());
        }
        var child = (await events.GetRunAsync(new(childRunId), default))!;
        Assert.Equal(HarnessRunState.Interrupted, child.State);
        Assert.Equal("subagent_interrupted", child.TerminalErrorCode);
        var record = (await agents.FindVisibleAsync(new(rootId), "agent_one", default))!;
        Assert.False(record.Canceled);
        Assert.False(await agents.IsFamilyCanceledAsync(new(rootId), default));

        // An already terminal attempt is an accepted no-op; the detail is still returned.
        using (var second = await client.PostAsync(basePath + "/interrupt", null))
        {
            Assert.Equal(HttpStatusCode.OK, second.StatusCode);
            var body = await second.Content.ReadFromJsonAsync<JsonElement>();
            Assert.False(body.GetProperty("interrupted").GetBoolean());
            var detail = body.GetProperty("detail");
            Assert.Equal(rootId, detail.GetProperty("root_run_id").GetString());
            Assert.Equal("interrupted", detail.GetProperty("agent").GetProperty("attempts").EnumerateArray()
                .Last().GetProperty("status").GetString());
        }

        // A follow-up is stored durably as the user's message; it says queued, never delivered.
        using (var sent = await client.PostAsJsonAsync(basePath + "/message", new { message = "Please continue with the edge cases." }))
        {
            Assert.Equal(HttpStatusCode.Accepted, sent.StatusCode);
            var body = await sent.Content.ReadFromJsonAsync<JsonElement>();
            Assert.True(body.GetProperty("accepted").GetBoolean());
            var messageId = body.GetProperty("message_id").GetString()!;
            Assert.StartsWith("user_", messageId, StringComparison.Ordinal);
            Assert.Equal("user", body.GetProperty("author").GetString());
            Assert.Equal("queued", body.GetProperty("delivery").GetString());
            var detail = body.GetProperty("detail");
            Assert.Equal(rootId, detail.GetProperty("root_run_id").GetString());
            var messages = detail.GetProperty("agent").GetProperty("messages");
            Assert.Equal(1, messages.GetProperty("pending").GetInt32());
            var pending = Assert.Single(await agents.ReadPendingMessagesAsync(new(rootId), "agent_one", default));
            Assert.Equal(messageId, pending.MessageId);
            Assert.Equal("Please continue with the edge cases.", pending.Content);
        }

        // Invalid follow-ups are bounded and named; they never reach the inbox.
        foreach (var payload in new[] { "{}", "{\"message\":\"   \"}" })
        {
            using var invalid = await client.PostAsync(basePath + "/message",
                new StringContent(payload, Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
            Assert.Equal("subagent_message_invalid", await ErrorCodeAsync(invalid));
        }
        using (var tooLong = await client.PostAsJsonAsync(basePath + "/message",
            new { message = new string('x', SubagentLimits.MaxTaskCharacters + 1) }))
        {
            Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);
            Assert.Equal("subagent_message_invalid", await ErrorCodeAsync(tooLong));
        }
        using (var malformed = await client.PostAsync(basePath + "/message",
            new StringContent("{", Encoding.UTF8, "application/json")))
        {
            Assert.Equal(HttpStatusCode.BadRequest, malformed.StatusCode);
            Assert.Equal("invalid_request", await ErrorCodeAsync(malformed));
        }
        using (var missing = await client.PostAsJsonAsync($"/agent/v1/runs/{rootId}/subagents/agent_other/message",
            new { message = "hello" }))
        {
            Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
            Assert.Equal("subagent_not_found", await ErrorCodeAsync(missing));
        }
        Assert.Single(await agents.ReadPendingMessagesAsync(new(rootId), "agent_one", default));

        // Cancel settles the queued follow-up; the child is stopped until a new follow-up revives it.
        using (var canceled = await client.PostAsync(basePath + "/cancel", null))
        {
            Assert.Equal(HttpStatusCode.OK, canceled.StatusCode);
            var stopped = (await canceled.Content.ReadFromJsonAsync<SubagentDetailResponse>())!;
            Assert.True(stopped.Agent.Canceled);
            // Stopping settles a queued follow-up: it is no longer pending and can never continue.
            // The exact failure code may be an earlier continuation failure in this live host.
            Assert.NotNull(stopped.Agent.Messages);
            Assert.Equal(0, stopped.Agent.Messages!.Pending);
            Assert.True(stopped.Agent.Messages.Failed >= 1);
        }
        using (var afterCancel = await client.PostAsync(basePath + "/interrupt", null))
        {
            Assert.Equal(HttpStatusCode.Conflict, afterCancel.StatusCode);
            Assert.Equal("subagent_canceled", await ErrorCodeAsync(afterCancel));
        }
        using (var afterCancelMessage = await client.PostAsJsonAsync(basePath + "/message", new { message = "Revive?" }))
        {
            Assert.Equal(HttpStatusCode.Accepted, afterCancelMessage.StatusCode);
            var body = await afterCancelMessage.Content.ReadFromJsonAsync<JsonElement>();
            Assert.True(body.GetProperty("accepted").GetBoolean());
            Assert.Equal(1, body.GetProperty("detail").GetProperty("agent").GetProperty("messages").GetProperty("pending").GetInt32());
        }
        var pendingAfterRevival = await agents.ReadPendingMessagesAsync(new(rootId), "agent_one", default);
        var revive = Assert.Single(pendingAfterRevival, message => message.Content == "Revive?");
        Assert.Null(revive.ContinuationErrorCode);
    }

    [Fact]
    public async Task Followup_after_attempt_three_is_accepted_and_scheduled()
    {
        using var tmp = TempWorkspace.Create();
        using var host = ObserveOnlyHost(tmp);
        using var client = host.CreateAuthenticatedClient();
        var session = await CreateSessionAsync(client);
        // Detached children are always continuable, so the follow-up is accepted even if the
        // creating root has already reached a terminal state while the test runs.
        var seeded = await SeedObservedChildAsync(host, client, tmp, session, detached: true);
        var rootId = seeded.Root.Value;
        var agents = host.Services.GetRequiredService<SqliteSubagentStore>();
        var secondRun = "run_" + new string('2', 32);
        var thirdRun = "run_" + new string('3', 32);
        await using (var connection = new SqliteConnection($"Data Source={tmp.DataPaths.AgentHarnessDatabase};Pooling=False"))
        {
            await connection.OpenAsync();
            await using var exhaust = connection.CreateCommand();
            exhaust.CommandText = """
                UPDATE agent_runs SET state=$failed, terminal_error_code='fixture_failure',
                    terminal_at_utc=$now, updated_at_utc=$now WHERE run_id=$run;
                """;
            exhaust.Parameters.AddWithValue("$failed", (int)HarnessRunState.Failed);
            exhaust.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToString("O"));
            exhaust.Parameters.AddWithValue("$run", seeded.Child.Value);
            Assert.Equal(1, await exhaust.ExecuteNonQueryAsync());
            // The snapshot requires contiguous attempt numbers: give the child valid second and
            // third attempts (the second/third internal runs reuse its internal session) so the
            // follow-up below exercises the post-attempt-three continuation path.
            await using var attempts = connection.CreateCommand();
            attempts.CommandText = """
                INSERT INTO agent_runs(run_id,session_id,workspace_id,state,version,last_sequence,budget_window,
                    model_steps_in_window,tool_calls_in_window,preset,permission_profile_version,session_preset_version,
                    policy_snapshot_version,policy_snapshot_sha256,idempotency_key_sha256,normalized_request_sha256,
                    created_at_utc,updated_at_utc,terminal_at_utc,terminal_error_code)
                SELECT $second,session_id,workspace_id,$failed,version,last_sequence,budget_window,0,0,preset,
                    permission_profile_version,session_preset_version,policy_snapshot_version,policy_snapshot_sha256,
                    lower(hex(randomblob(32))),lower(hex(randomblob(32))),created_at_utc,$now,$now,'fixture_failure'
                FROM agent_runs WHERE run_id=$run;
                INSERT INTO agent_runs(run_id,session_id,workspace_id,state,version,last_sequence,budget_window,
                    model_steps_in_window,tool_calls_in_window,preset,permission_profile_version,session_preset_version,
                    policy_snapshot_version,policy_snapshot_sha256,idempotency_key_sha256,normalized_request_sha256,
                    created_at_utc,updated_at_utc,terminal_at_utc,terminal_error_code)
                SELECT $third,session_id,workspace_id,$failed,version,last_sequence,budget_window,0,0,preset,
                    permission_profile_version,session_preset_version,policy_snapshot_version,policy_snapshot_sha256,
                    lower(hex(randomblob(32))),lower(hex(randomblob(32))),created_at_utc,$now,$now,'fixture_failure'
                FROM agent_runs WHERE run_id=$run;
                INSERT INTO agent_subagent_attempts(agent_id,attempt_number,run_id,created_at_utc)
                    VALUES('agent_one',2,$second,$now),('agent_one',3,$third,$now);
                """;
            attempts.Parameters.AddWithValue("$failed", (int)HarnessRunState.Failed);
            attempts.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToString("O"));
            attempts.Parameters.AddWithValue("$run", seeded.Child.Value);
            attempts.Parameters.AddWithValue("$second", secondRun);
            attempts.Parameters.AddWithValue("$third", thirdRun);
            Assert.Equal(4, await attempts.ExecuteNonQueryAsync());
        }
        var basePath = $"/agent/v1/runs/{rootId}/subagents/agent_one";
        // Attempts are not capped: the fourth follow-up is queued and ready for a fourth attempt.
        using (var accepted = await client.PostAsJsonAsync(basePath + "/message", new { message = "One more thing" }))
        {
            var bodyText = await accepted.Content.ReadAsStringAsync();
            Assert.True(accepted.StatusCode == HttpStatusCode.Accepted,
                $"follow-up returned {(int)accepted.StatusCode}: {bodyText}");
            var body = JsonDocument.Parse(bodyText).RootElement;
            Assert.True(body.GetProperty("accepted").GetBoolean());
            Assert.Equal(1, body.GetProperty("detail").GetProperty("agent").GetProperty("messages").GetProperty("pending").GetInt32());
        }
        Assert.Equal("One more thing", Assert.Single(await agents.ReadPendingMessagesAsync(new(rootId), "agent_one", default)).Content);
        Assert.Equal("agent_one", Assert.Single(await agents.ListContinuationCandidatesAsync(null, default)).AgentId);
    }

    [Fact]
    public async Task Task_board_read_is_chat_scoped_filtered_paged_and_never_mutating()
    {
        using var tmp = TempWorkspace.Create();
        using var host = ObserveOnlyHost(tmp);
        using var client = host.CreateAuthenticatedClient();
        var session = await CreateSessionAsync(client);
        var seen = await SeedObservedChildAsync(host, client, tmp, session, detached: true, childName: "researcher");
        var rootId = seen.Root.Value;
        var board = host.Services.GetRequiredService<SubagentTaskBoardService>();
        var first = await board.CreateAsync(new(rootId), "Inspect parser", "Read the parser and report.",
            null, ["src/parser"], SubagentTaskAccess.WorkspaceWrite, "key_one", default);
        var second = await board.CreateAsync(new(rootId), "Fix parser", "Apply the fix.",
            [first.TaskId], null, null, "key_two", default);
        var third = await board.CreateAsync(new(rootId), "Write notes", "Summarize the change.",
            null, null, null, "key_three", default);
        // Move the board off its initial state through its own service: task 1 is done and
        // task 3 is claimed by the lead, which leaves task 2 as the one ready unowned task.
        await board.UpdateAsync(new(rootId), first.TaskId, first.Revision, SubagentTaskAction.Claim,
            null, null, null, null, null, default);
        await board.UpdateAsync(new(rootId), first.TaskId, first.Revision + 1, SubagentTaskAction.Complete,
            null, null, null, null, null, default);
        await board.UpdateAsync(new(rootId), third.TaskId, third.Revision, SubagentTaskAction.Claim,
            null, null, null, null, null, default);
        var fourth = await board.CreateAsync(new(rootId), "Discard me", "Superseded task.",
            null, null, null, "key_four", default);
        await board.UpdateAsync(new(rootId), fourth.TaskId, fourth.Revision, SubagentTaskAction.Delete,
            null, null, null, null, null, default);

        var tasksPath = $"/agent/v1/runs/{rootId}/subagents/tasks";
        using (var all = await client.GetAsync(tasksPath))
        {
            Assert.Equal(HttpStatusCode.OK, all.StatusCode);
            var body = await all.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(3, body.GetProperty("total").GetInt32());
            Assert.False(body.TryGetProperty("next_cursor", out var cursor) && cursor.ValueKind == JsonValueKind.String);
            var rows = body.GetProperty("tasks").EnumerateArray().ToArray();
            Assert.Equal([first.TaskId, second.TaskId, third.TaskId], rows.Select(row => row.GetProperty("task_id").GetString()));
            var completed = rows[0];
            Assert.Equal("completed", completed.GetProperty("status").GetString());
            Assert.Equal("workspace_write", completed.GetProperty("required_access").GetString());
            Assert.Equal(["src/parser"], completed.GetProperty("write_scopes").EnumerateArray().Select(item => item.GetString()));
            Assert.Equal("lead", completed.GetProperty("owner_agent_id").GetString());
            Assert.False(completed.GetProperty("ready").GetBoolean());
            Assert.True(completed.TryGetProperty("completed_at", out var completedAt) && completedAt.ValueKind == JsonValueKind.String);
            Assert.True(completed.TryGetProperty("created_at", out _));
            Assert.True(completed.TryGetProperty("updated_at", out _));
            var ready = rows[1];
            Assert.Equal("pending", ready.GetProperty("status").GetString());
            Assert.Equal([first.TaskId], ready.GetProperty("blocked_by").EnumerateArray().Select(item => item.GetString()));
            Assert.True(ready.GetProperty("ready").GetBoolean());
            Assert.Equal(JsonValueKind.Null, ready.GetProperty("owner").ValueKind);
            Assert.Equal("any", ready.GetProperty("required_access").GetString());
            var claimed = rows[2];
            Assert.Equal("in_progress", claimed.GetProperty("status").GetString());
            Assert.Equal("lead", claimed.GetProperty("owner").GetString());
            Assert.Equal("lead", claimed.GetProperty("owner_agent_id").GetString());
        }

        async Task<string[]> IdsAsync(string query)
        {
            using var response = await client.GetAsync(tasksPath + query);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var body = await response.Content.ReadFromJsonAsync<JsonElement>();
            return body.GetProperty("tasks").EnumerateArray().Select(row => row.GetProperty("task_id").GetString()!).ToArray();
        }
        Assert.Equal([second.TaskId], await IdsAsync("?status=pending"));
        Assert.Equal([third.TaskId], await IdsAsync("?status=in_progress"));
        Assert.Equal([first.TaskId], await IdsAsync("?status=completed"));
        using (var deleted = await client.GetAsync(tasksPath + "?status=deleted"))
        {
            Assert.Equal(HttpStatusCode.OK, deleted.StatusCode);
            var body = await deleted.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(1, body.GetProperty("total").GetInt32());
            Assert.Equal([fourth.TaskId], body.GetProperty("tasks").EnumerateArray()
                .Select(row => row.GetProperty("task_id").GetString()));
            Assert.Equal("deleted", body.GetProperty("tasks")[0].GetProperty("status").GetString());
        }
        Assert.Equal([first.TaskId, third.TaskId], await IdsAsync("?owner=lead"));
        Assert.Equal([second.TaskId], await IdsAsync("?unowned=true"));
        Assert.Equal([second.TaskId], await IdsAsync("?ready=true"));
        Assert.Equal([first.TaskId, third.TaskId], await IdsAsync("?ready=false"));

        // Cursor paging is opaque, bounded and reports the total before paging.
        using (var page = await client.GetAsync(tasksPath + "?limit=1"))
        {
            var body = await page.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(3, body.GetProperty("total").GetInt32());
            Assert.Equal([first.TaskId], body.GetProperty("tasks").EnumerateArray().Select(row => row.GetProperty("task_id").GetString()));
            Assert.Equal("1", body.GetProperty("next_cursor").GetString());
        }
        using (var page = await client.GetAsync(tasksPath + "?limit=1&cursor=1"))
        {
            var body = await page.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(3, body.GetProperty("total").GetInt32());
            Assert.Equal([second.TaskId], body.GetProperty("tasks").EnumerateArray().Select(row => row.GetProperty("task_id").GetString()));
            Assert.Equal("2", body.GetProperty("next_cursor").GetString());
        }
        using (var page = await client.GetAsync(tasksPath + "?limit=1&cursor=2"))
        {
            var body = await page.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal([third.TaskId], body.GetProperty("tasks").EnumerateArray().Select(row => row.GetProperty("task_id").GetString()));
            Assert.Equal(JsonValueKind.Null, body.GetProperty("next_cursor").ValueKind);
        }
        using (var filtered = await client.GetAsync(tasksPath + "?status=pending&limit=1"))
        {
            var body = await filtered.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(1, body.GetProperty("total").GetInt32());
            Assert.Equal([second.TaskId], body.GetProperty("tasks").EnumerateArray().Select(row => row.GetProperty("task_id").GetString()));
        }

        foreach (var (query, code) in new[]
        {
            ("?status=bogus", "subagent_task_arguments_invalid"),
            ("?owner=lead&unowned=true", "subagent_task_arguments_invalid"),
            ("?unowned=maybe", "subagent_task_arguments_invalid"),
            ("?ready=maybe", "subagent_task_arguments_invalid"),
            ("?limit=0", "invalid_limit"),
            ("?limit=101", "invalid_limit"),
            ("?limit=x", "invalid_limit"),
            ("?cursor=abc", "invalid_cursor"),
            ("?cursor=-1", "invalid_cursor"),
        })
        {
            using var invalid = await client.GetAsync(tasksPath + query);
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
            Assert.Equal(code, await ErrorCodeAsync(invalid));
        }
        using (var unknown = await client.GetAsync($"/agent/v1/runs/run_{new string('f', 32)}/subagents/tasks"))
        {
            Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
            Assert.Equal("subagent_task_root_inactive", await ErrorCodeAsync(unknown));
        }
        // Read-only surface: no mutation verb reaches the board, so nothing changed.
        foreach (var method in new[] { HttpMethod.Post, HttpMethod.Put, HttpMethod.Delete })
        {
            using var request = new HttpRequestMessage(method, tasksPath);
            Assert.Equal(HttpStatusCode.MethodNotAllowed, (await client.SendAsync(request)).StatusCode);
        }
        var unchanged = await client.GetFromJsonAsync<SubagentTaskListResponse>(tasksPath);
        Assert.Equal(3, unchanged!.Tasks.Count);

        // The board is chat-scoped: a later root of the same chat reads the same durable board.
        await EndRootAsync(tmp, rootId);
        var laterRoot = await CreateRunAsync(client, session, tmp.Path, "later turn", Guid.NewGuid().ToString("N"));
        var later = await client.GetFromJsonAsync<SubagentTaskListResponse>($"/agent/v1/runs/{laterRoot}/subagents/tasks");
        Assert.Equal(3, later!.Total);
        Assert.Equal([first.TaskId, second.TaskId, third.TaskId], later.Tasks.Select(task => task.TaskId));

        // The HTTP owner filter accepts the child's short name; the child claims it itself.
        var childTask = await board.CreateAsync(new(laterRoot), "Child-owned task", "", null, null, null, "key_child", default);
        var claimedByChild = await board.UpdateAsync(seen.Child, childTask.TaskId, childTask.Revision,
            SubagentTaskAction.Claim, null, null, null, null, null, default);
        Assert.Equal("researcher", claimedByChild.Owner);
        using var byChildName = await client.GetAsync($"/agent/v1/runs/{laterRoot}/subagents/tasks?owner=researcher");
        Assert.Equal(HttpStatusCode.OK, byChildName.StatusCode);
        var byChildBody = await byChildName.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1, byChildBody.GetProperty("total").GetInt32());
        var childRow = Assert.Single(byChildBody.GetProperty("tasks").EnumerateArray());
        Assert.Equal(childTask.TaskId, childRow.GetProperty("task_id").GetString());
        Assert.Equal("researcher", childRow.GetProperty("owner").GetString());
    }

    [Fact]
    public async Task Later_root_interrupt_and_message_return_detail_under_creating_root_without_widening_visibility()
    {
        using var tmp = TempWorkspace.Create();
        using var host = ObserveOnlyHost(tmp);
        using var client = host.CreateAuthenticatedClient();
        var session = await CreateSessionAsync(client);
        var seen = await SeedObservedChildAsync(host, client, tmp, session, detached: true, childName: "researcher");
        var creatingRoot = seen.Root.Value;
        var agents = host.Services.GetRequiredService<SqliteSubagentStore>();
        await EndRootAsync(tmp, creatingRoot);
        var laterRoot = await CreateRunAsync(client, session, tmp.Path, "later turn", Guid.NewGuid().ToString("N"));
        var laterPath = $"/agent/v1/runs/{laterRoot}/subagents/researcher";

        using (var interrupted = await client.PostAsync(laterPath + "/interrupt", null))
        {
            Assert.Equal(HttpStatusCode.OK, interrupted.StatusCode);
            var body = await interrupted.Content.ReadFromJsonAsync<JsonElement>();
            Assert.True(body.GetProperty("interrupted").GetBoolean());
            var detail = body.GetProperty("detail");
            Assert.Equal(creatingRoot, detail.GetProperty("root_run_id").GetString());
            Assert.Equal("agent_one", detail.GetProperty("agent").GetProperty("agent_id").GetString());
            Assert.Equal("interrupted", detail.GetProperty("agent").GetProperty("attempts").EnumerateArray()
                .Last().GetProperty("status").GetString());
        }
        using (var sent = await client.PostAsJsonAsync(laterPath + "/message", new { message = "Carry on from the later turn" }))
        {
            Assert.Equal(HttpStatusCode.Accepted, sent.StatusCode);
            var body = await sent.Content.ReadFromJsonAsync<JsonElement>();
            Assert.True(body.GetProperty("accepted").GetBoolean());
            Assert.Equal("queued", body.GetProperty("delivery").GetString());
            Assert.Equal(creatingRoot, body.GetProperty("detail").GetProperty("root_run_id").GetString());
            var pending = Assert.Single(await agents.ReadPendingMessagesAsync(new(creatingRoot), "agent_one", default));
            Assert.Equal("Carry on from the later turn", pending.Content);
            Assert.StartsWith("user_", pending.MessageId, StringComparison.Ordinal);
        }
        // The later root's own list stays empty: the child is reachable only through the control
        // routes that resolve visibility, never by widening what the later root can read.
        using var laterList = await client.GetAsync($"/agent/v1/runs/{laterRoot}/subagents");
        Assert.Equal(HttpStatusCode.OK, laterList.StatusCode);
        Assert.Empty((await laterList.Content.ReadFromJsonAsync<SubagentListResponse>())!.Agents);
        // Detail, changes and attempt reads stay rooted at the creating root: through a later
        // root they answer subagent_not_found even when addressed by the child's short name.
        foreach (var read in new[] { "", "/changes?result_version=1", "/attempts/1/activity", "/attempts/1/context" })
        {
            using var refusedRead = await client.GetAsync(laterPath + read);
            Assert.Equal(HttpStatusCode.NotFound, refusedRead.StatusCode);
            Assert.Equal("subagent_not_found", await ErrorCodeAsync(refusedRead));
        }
        // The model DELETE resolves visibility through the later root like interrupt/message.
        using (var model = await client.DeleteAsync(laterPath + "/model"))
        {
            Assert.Equal(HttpStatusCode.OK, model.StatusCode);
            var detail = (await model.Content.ReadFromJsonAsync<SubagentDetailResponse>())!;
            Assert.Equal(creatingRoot, detail.RootRunId);
            Assert.Equal("agent_one", detail.Agent.AgentId);
        }
    }

    [Theory]
    [InlineData(HarnessRunState.Failed)]
    [InlineData(HarnessRunState.Interrupted)]
    public async Task Followup_through_creating_root_is_accepted_for_failed_or_interrupted_root(HarnessRunState state)
    {
        using var tmp = TempWorkspace.Create();
        using var host = ObserveOnlyHost(tmp);
        using var client = host.CreateAuthenticatedClient();
        var session = await CreateSessionAsync(client);
        var seeded = await SeedObservedChildAsync(host, client, tmp, session, detached: true, childName: "researcher");
        await EndRootAsync(tmp, seeded.Root.Value, state);
        using var sent = await client.PostAsJsonAsync($"/agent/v1/runs/{seeded.Root.Value}/subagents/researcher/message",
            new { message = "Continue after the main run ended" });
        Assert.Equal(HttpStatusCode.Accepted, sent.StatusCode);
        var agents = host.Services.GetRequiredService<SqliteSubagentStore>();
        var pending = Assert.Single(await agents.ReadPendingMessagesAsync(seeded.Root, "agent_one", default));
        Assert.Null(pending.ContinuationErrorCode);
    }

    [Fact]
    public async Task Followup_through_cancelled_creating_root_is_accepted_and_terminal_later_root_is_refused()
    {
        // A detached child is always continuable: a follow-up is accepted after its cancelled
        // creating root, just as after a stopped or completed one.
        using (var tmp = TempWorkspace.Create())
        using (var host = ObserveOnlyHost(tmp))
        using (var client = host.CreateAuthenticatedClient())
        {
            var session = await CreateSessionAsync(client);
            var seeded = await SeedObservedChildAsync(host, client, tmp, session, detached: true, childName: "researcher");
            await EndRootAsync(tmp, seeded.Root.Value, HarnessRunState.Cancelled);
            using var revived = await client.PostAsJsonAsync($"/agent/v1/runs/{seeded.Root.Value}/subagents/researcher/message",
                new { message = "Revive after cancel" });
            Assert.Equal(HttpStatusCode.Accepted, revived.StatusCode);
            var agents = host.Services.GetRequiredService<SqliteSubagentStore>();
            var pending = Assert.Single(await agents.ReadPendingMessagesAsync(seeded.Root, "agent_one", default));
            Assert.Equal("Revive after cancel", pending.Content);
        }
        // A later root can address the detached child by name through controls, but a terminal
        // later root is not a valid follow-up caller; the ended creating root still is.
        using (var tmp = TempWorkspace.Create())
        using (var host = ObserveOnlyHost(tmp))
        using (var client = host.CreateAuthenticatedClient())
        {
            var session = await CreateSessionAsync(client);
            var seeded = await SeedObservedChildAsync(host, client, tmp, session, detached: true, childName: "researcher");
            await EndRootAsync(tmp, seeded.Root.Value, HarnessRunState.Completed);
            var later = await CreateRunAsync(client, session, tmp.Path, "later turn", Guid.NewGuid().ToString("N"));
            await EndRootAsync(tmp, later, HarnessRunState.Completed);
            using var laterRefused = await client.PostAsJsonAsync($"/agent/v1/runs/{later}/subagents/researcher/message",
                new { message = "Through a finished later root" });
            Assert.Equal(HttpStatusCode.Conflict, laterRefused.StatusCode);
            Assert.Equal("subagent_root_inactive", await ErrorCodeAsync(laterRefused));
            using var accepted = await client.PostAsJsonAsync($"/agent/v1/runs/{seeded.Root.Value}/subagents/researcher/message",
                new { message = "Through the ended creating root" });
            Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
        }
    }

    /// <summary>
    /// A live Host with the HTTP surface only: the background runtime loop would otherwise consume
    /// queued continuations between the request under test and the store read that inspects them.
    /// </summary>
    private static BackendWebApplicationFactory ObserveOnlyHost(TempWorkspace tmp) =>
        new(dataPaths: tmp.DataPaths,
            configureServices: services => { services.RemoveAll<IHostedService>(); });

    private static async Task EndRootAsync(TempWorkspace tmp, string rootRunId, HarnessRunState state = HarnessRunState.Completed)
    {
        await using var connection = new SqliteConnection($"Data Source={tmp.DataPaths.AgentHarnessDatabase};Pooling=False");
        await connection.OpenAsync();
        await using var end = connection.CreateCommand();
        end.CommandText = "UPDATE agent_runs SET state=$state, terminal_error_code=$code, terminal_at_utc=$now, updated_at_utc=$now WHERE run_id=$run";
        end.Parameters.AddWithValue("$state", (int)state);
        end.Parameters.AddWithValue("$code", state is HarnessRunState.Failed or HarnessRunState.Interrupted ? "root_ended" : DBNull.Value);
        end.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToString("O"));
        end.Parameters.AddWithValue("$run", rootRunId);
        Assert.Equal(1, await end.ExecuteNonQueryAsync());
    }
}
