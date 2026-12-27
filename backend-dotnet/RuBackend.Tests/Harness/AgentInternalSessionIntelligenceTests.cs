using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using RuBackend.Tests;
using Xunit;

namespace RuBackend.Tests.Harness;

public sealed class AgentInternalSessionIntelligenceTests
{
    [Fact]
    public async Task Internal_session_preset_and_advisor_are_hidden_and_not_writable_through_session_routes()
    {
        using var tmp = TempWorkspace.Create();
        using var factory = new BackendWebApplicationFactory(dataPaths: tmp.DataPaths);
        using var client = factory.CreateAuthenticatedClient();
        var (rootSession, childSession) = await CreateMarkedInternalChildAsync(client, tmp);
        client.DefaultRequestHeaders.Add("X-Interactive-Confirmed", "true");

        using var preset = await client.GetAsync($"/agent/v1/sessions/{childSession}/preset");
        Assert.Equal(HttpStatusCode.NotFound, preset.StatusCode);
        Assert.Equal("session_not_found", await ErrorCodeAsync(preset));

        using var advisorRead = await client.GetAsync($"/agent/v1/sessions/{childSession}/advisor");
        Assert.Equal(HttpStatusCode.NotFound, advisorRead.StatusCode);
        Assert.Equal("session_not_found", await ErrorCodeAsync(advisorRead));

        using var advisorWrite = await client.PutAsJsonAsync($"/agent/v1/sessions/{childSession}/advisor",
            new { advisor_backend = "anthropic", advisor_model = "claude-opus-5-5" });
        Assert.Equal(HttpStatusCode.NotFound, advisorWrite.StatusCode);
        Assert.Equal("session_not_found", await ErrorCodeAsync(advisorWrite));
        Assert.Equal(0L, await ScalarLongAsync(tmp, $"SELECT COUNT(*) FROM agent_session_advisors WHERE session_id = '{childSession}'"));

        // Root session behavior stays public: the default preset row from run creation is readable, and an advisor can be set and read.
        using var rootPreset = await client.GetAsync($"/agent/v1/sessions/{rootSession}/preset");
        Assert.Equal(HttpStatusCode.OK, rootPreset.StatusCode);
        var rootPresetJson = await rootPreset.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("standard", rootPresetJson.GetProperty("preset").GetString());
        using var rootAdvisorWrite = await client.PutAsJsonAsync($"/agent/v1/sessions/{rootSession}/advisor",
            new { advisor_backend = "anthropic", advisor_model = "claude-opus-5-5" });
        Assert.Equal(HttpStatusCode.OK, rootAdvisorWrite.StatusCode);
        using var rootAdvisorRead = await client.GetAsync($"/agent/v1/sessions/{rootSession}/advisor");
        Assert.Equal(HttpStatusCode.OK, rootAdvisorRead.StatusCode);
        var rootAdvisor = await rootAdvisorRead.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Anthropic", rootAdvisor.GetProperty("advisor_backend").GetString());
        Assert.Equal("claude-opus-5-5", rootAdvisor.GetProperty("advisor_model").GetString());
    }

    [Fact]
    public async Task Internal_session_preset_cannot_be_changed_or_restored_through_policy_route()
    {
        using var tmp = TempWorkspace.Create();
        using var factory = new BackendWebApplicationFactory(dataPaths: tmp.DataPaths);
        using var client = factory.CreateAuthenticatedClient();
        var (rootSession, childSession) = await CreateMarkedInternalChildAsync(client, tmp);
        client.DefaultRequestHeaders.Add("X-Interactive-Confirmed", "true");

        // A snapshot token the root session owns is valid state; it must not be usable to probe/restore the internal session.
        using var rootUpdate = await client.PostAsJsonAsync("/agent/v1/policies",
            new { kind = "session_preset", session_id = rootSession, preset = "standard", expected_version = 1 });
        Assert.Equal(HttpStatusCode.OK, rootUpdate.StatusCode);
        var rootToken = (await rootUpdate.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("snapshot_token").GetString()!;

        using var childUpdate = await client.PostAsJsonAsync("/agent/v1/policies",
            new { kind = "session_preset", session_id = childSession, preset = "plan", expected_version = 1 });
        Assert.Equal(HttpStatusCode.NotFound, childUpdate.StatusCode);
        Assert.Equal("session_not_found", await ErrorCodeAsync(childUpdate));

        // The legacy wrapped-rule form must not bypass the guard.
        using var wrapped = await client.PostAsJsonAsync("/agent/v1/policies",
            new { rule = new { kind = "session_preset", session_id = childSession, preset = "plan", expected_version = 1 } });
        Assert.Equal(HttpStatusCode.NotFound, wrapped.StatusCode);
        Assert.Equal("session_not_found", await ErrorCodeAsync(wrapped));

        using var restore = await client.PostAsJsonAsync("/agent/v1/policies",
            new { kind = "session_preset_restore", session_id = childSession, snapshot_token = rootToken });
        Assert.Equal(HttpStatusCode.NotFound, restore.StatusCode);
        Assert.Equal("session_not_found", await ErrorCodeAsync(restore));

        // The internal session's stored preset was never changed by any of those calls.
        Assert.Equal("standard", await ScalarStringAsync(tmp, $"SELECT preset FROM agent_session_settings WHERE session_id = '{childSession}'"));
        Assert.Equal(1L, await ScalarLongAsync(tmp, $"SELECT version FROM agent_session_settings WHERE session_id = '{childSession}'"));
    }

    private static async Task<(string RootSession, string ChildSession)> CreateMarkedInternalChildAsync(HttpClient client, TempWorkspace tmp)
    {
        var rootSession = await CreateSessionAsync(client);
        var rootRun = await CreateRunAsync(client, rootSession, tmp.Path, "root prompt", "root-" + Guid.NewGuid().ToString("N"));
        await CancelAsync(client, rootRun);
        var childSession = await CreateSessionAsync(client);
        var childRun = await CreateRunAsync(client, childSession, tmp.Path, "child prompt", "child-" + Guid.NewGuid().ToString("N"));
        await CancelAsync(client, childRun);

        await using var connection = new SqliteConnection($"Data Source={tmp.DataPaths.AgentHarnessDatabase};Pooling=False");
        await connection.OpenAsync();
        await using var mark = connection.CreateCommand();
        mark.CommandText = "INSERT INTO agent_internal_runs(run_id, root_run_id) VALUES($child, $root)";
        mark.Parameters.AddWithValue("$child", childRun);
        mark.Parameters.AddWithValue("$root", rootRun);
        await mark.ExecuteNonQueryAsync();
        return (rootSession, childSession);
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

    private static async Task<long> ScalarLongAsync(TempWorkspace tmp, string sql)
    {
        await using var connection = new SqliteConnection($"Data Source={tmp.DataPaths.AgentHarnessDatabase};Pooling=False");
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt64(await command.ExecuteScalarAsync() ?? 0L);
    }

    private static async Task<string?> ScalarStringAsync(TempWorkspace tmp, string sql)
    {
        await using var connection = new SqliteConnection($"Data Source={tmp.DataPaths.AgentHarnessDatabase};Pooling=False");
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return await command.ExecuteScalarAsync() as string;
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
            var root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ru-internal-session-test-" + Guid.NewGuid().ToString("N"));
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
