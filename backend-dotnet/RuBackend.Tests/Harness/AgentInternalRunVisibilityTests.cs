using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using RuBackend.Tests;
using Xunit;

namespace RuBackend.Tests.Harness;

public sealed class AgentInternalRunVisibilityTests
{
    [Fact]
    public async Task Internal_subagent_run_is_not_readable_through_run_events_activities_or_payload_endpoints()
    {
        using var tmp = TempWorkspace.Create();
        using var factory = new BackendWebApplicationFactory(dataPaths: tmp.DataPaths);
        using var client = factory.CreateAuthenticatedClient();

        var rootSession = await CreateSessionAsync(client);
        var rootRun = await CreateRunAsync(client, rootSession, tmp.Path, "root prompt", "root-" + Guid.NewGuid().ToString("N"));
        await CancelAsync(client, rootRun);
        var childSession = await CreateSessionAsync(client);
        var childRun = await CreateRunAsync(client, childSession, tmp.Path, "child prompt", "child-" + Guid.NewGuid().ToString("N"));
        await CancelAsync(client, childRun);

        // The durable marker the subagent runtime records for a child run.
        string payloadId;
        await using (var connection = new SqliteConnection($"Data Source={tmp.DataPaths.AgentHarnessDatabase};Pooling=False"))
        {
            await connection.OpenAsync();
            await using (var mark = connection.CreateCommand())
            {
                mark.CommandText = "INSERT INTO agent_internal_runs(run_id, root_run_id) VALUES($child, $root)";
                mark.Parameters.AddWithValue("$child", childRun);
                mark.Parameters.AddWithValue("$root", rootRun);
                await mark.ExecuteNonQueryAsync();
            }

            await using var payload = connection.CreateCommand();
            payload.CommandText = "SELECT payload_id FROM agent_payloads WHERE run_id=$child ORDER BY rowid LIMIT 1";
            payload.Parameters.AddWithValue("$child", childRun);
            payloadId = (string)(await payload.ExecuteScalarAsync())!;
        }

        // The root run stays readable; the child's internal session is already hidden from the runs list.
        using (var rootResp = await client.GetAsync($"/agent/v1/runs/{rootRun}"))
            Assert.Equal(HttpStatusCode.OK, rootResp.StatusCode);
        using (var hiddenSession = await client.GetAsync($"/agent/v1/sessions/{childSession}/runs"))
            Assert.Equal(HttpStatusCode.NotFound, hiddenSession.StatusCode);

        using var runResp = await client.GetAsync($"/agent/v1/runs/{childRun}");
        Assert.Equal(HttpStatusCode.Conflict, runResp.StatusCode);
        Assert.Equal("subagent_read_only", await ErrorCodeAsync(runResp));

        using var activitiesResp = await client.GetAsync($"/agent/v1/runs/{childRun}/activities");
        Assert.Equal(HttpStatusCode.Conflict, activitiesResp.StatusCode);
        Assert.Equal("subagent_read_only", await ErrorCodeAsync(activitiesResp));

        using var eventsResp = await client.GetAsync($"/agent/v1/runs/{childRun}/events?live=0");
        Assert.Equal(HttpStatusCode.Conflict, eventsResp.StatusCode);
        Assert.Equal("subagent_read_only", await ErrorCodeAsync(eventsResp));

        using var payloadResp = await client.GetAsync($"/agent/v1/runs/{childRun}/payloads/{payloadId}");
        Assert.Equal(HttpStatusCode.Conflict, payloadResp.StatusCode);
        Assert.Equal("subagent_read_only", await ErrorCodeAsync(payloadResp));
    }

    private static async Task<string?> ErrorCodeAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error_code").GetString();

    private static async Task CancelAsync(HttpClient client, string runId)
    {
        using var response = await client.PostAsync($"/agent/v1/runs/{runId}/cancel", null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private static async Task<string> CreateSessionAsync(HttpClient client)
    {
        using var resp = await client.PostAsync("/sessions/new", null);
        var json = await resp.Content.ReadFromJsonAsync<JsonElement>();
        return json.GetProperty("session_id").GetString()!;
    }

    private static async Task<string> CreateRunAsync(HttpClient client, string sessionId, string workspacePath, string prompt, string key)
    {
        Directory.CreateDirectory(workspacePath);
        using var resp = await client.PostAsJsonAsync("/agent/v1/runs", new
        {
            session_id = sessionId,
            workspace_path = workspacePath,
            prompt,
            preset = "standard",
            idempotency_key = key,
        });
        if (resp.StatusCode != HttpStatusCode.Created)
        {
            var txt = await resp.Content.ReadAsStringAsync();
            throw new InvalidOperationException($"Create run failed {resp.StatusCode} {txt}");
        }

        var json = await resp.Content.ReadFromJsonAsync<JsonElement>();
        return json.GetProperty("run_id").GetString()!;
    }

    private sealed class TempWorkspace : IDisposable
    {
        public string Path { get; }
        public RuBackend.Business.DataPaths DataPaths { get; }
        private readonly string _root;

        private TempWorkspace(string root, string wsPath, RuBackend.Business.DataPaths dataPaths)
        {
            _root = root;
            Path = wsPath;
            DataPaths = dataPaths;
        }

        public static TempWorkspace Create()
        {
            var root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ru-internal-run-test-" + Guid.NewGuid().ToString("N"));
            var ws = System.IO.Path.Combine(root, "ws");
            Directory.CreateDirectory(ws);
            var dataRoot = System.IO.Path.Combine(root, "data");
            Directory.CreateDirectory(dataRoot);
            var resolved = RuBackend.Business.DataPaths.Resolve(root, root, root, dataRoot, System.IO.Path.Combine(root, "logs"));
            return new TempWorkspace(root, ws, resolved);
        }

        public void Dispose()
        {
            try { SqliteTestPools.ClearHarnessDatabase(DataPaths.AgentHarnessDatabase); } catch { }
            try { Directory.Delete(_root, recursive: true); } catch { }
        }
    }
}
