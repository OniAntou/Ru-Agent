using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using RuBackend.Hosting;
using Xunit;

namespace RuBackend.Tests.Harness;

/// <summary>
/// External-directory approvals and the single-use contract: "Allow once" authorizes the
/// exact call it was asked for and nothing else; a session folder grant is only created by
/// an explicit allow_session_directory or allow_always (which also saves the project rule).
/// </summary>
public sealed partial class AgentApprovalEndpointTests
{
    [Fact]
    public async Task External_directory_allow_once_stays_single_use_and_creates_no_folder_grant()
    {
        var wsPath = CreateTempWorkspace(out var dataPaths);
        var dataRoot = Path.GetDirectoryName(wsPath)!;
        var externalPath = Path.Combine(dataRoot, "external-once");
        Directory.CreateDirectory(externalPath);
        var firstFile = Path.Combine(externalPath, "note.txt");
        var secondFile = Path.Combine(externalPath, "sibling.txt");
        File.WriteAllText(firstFile, "external content");
        File.WriteAllText(secondFile, "sibling content");
        BackendWebApplicationFactory? factory = null;
        try
        {
            var runner = new ScriptedRunner(
                ToolCall("edit_file", EditFile(firstFile, "external", "edited")),
                ToolCall("edit_file", EditFile(secondFile, "sibling", "edited")),
                FinalStep("done"));
            factory = new BackendWebApplicationFactory(dataPaths: dataPaths, modelStepRunner: runner);
            var client = factory.CreateAuthenticatedClient();
            var sessionId = await CreateSessionAsync(client);
            var created = await CreateRunAndTrustAsync(client, sessionId, wsPath, "external allow once is single use");
            var runId = created.GetProperty("run_id").GetString()!;
            var firstApprovalId = await WaitForApprovalIdAsync(client, runId, StateDeadline);
            Assert.NotNull(firstApprovalId);
            var authority = factory.Services.GetRequiredService<InProcessExecutionAuthority>();

            using var approvalResponse = await client.PostAsJsonAsync(
                $"/agent/v1/runs/{runId}/approvals/{firstApprovalId}",
                new { command = "allow_once" });
            Assert.Equal(HttpStatusCode.OK, approvalResponse.StatusCode);
            var approvalJson = await approvalResponse.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal("authorized", approvalJson.GetProperty("status").GetString());
            if (approvalJson.TryGetProperty("rule_saved", out var ruleSaved))
                Assert.Equal(JsonValueKind.False, ruleSaved.ValueKind);

            // The sibling file in the same folder must ask again; the single-use approval
            // authorized only the first canonical target. Wait until the run either asks
            // for the second call or finishes, then prove which one happened.
            var secondApprovalId = await WaitForSecondApprovalOrCompletionAsync(client, runId, StateDeadline);
            var events = await ReadEventsAsync(client, runId);
            Assert.Equal(2, events.Count(e => e.TryGetProperty("event_type", out var type) && type.GetString() == "approval.requested"));
            Assert.NotNull(secondApprovalId);
            Assert.NotEqual(firstApprovalId, secondApprovalId);

            // allow_once authorizes this call only: no session folder grant may exist for the parent.
            Assert.Empty(authority.Runtime.Value.Session.DirectoryGrants.GetGrantedDirectories(sessionId));

            using var secondResponse = await client.PostAsJsonAsync(
                $"/agent/v1/runs/{runId}/approvals/{secondApprovalId}",
                new { command = "allow_once" });
            Assert.Equal(HttpStatusCode.OK, secondResponse.StatusCode);
            Assert.True(
                await WaitForStatusAsync(client, runId, new HashSet<string>(StringComparer.Ordinal) { "completed", "failed" }, StateDeadline),
                "run did not finish after both single-use approvals");
            events = await ReadEventsAsync(client, runId);
            var finalStatus = await GetStatusAsync(client, runId);
            Assert.True(finalStatus == "completed",
                $"run ended as {finalStatus}; events: {string.Join(" | ", events.Select(e => e.GetRawText()))}");
            Assert.Empty(authority.Runtime.Value.Session.DirectoryGrants.GetGrantedDirectories(sessionId));
            Assert.Equal(2, events.Count(e => e.TryGetProperty("event_type", out var type) && type.GetString() == "approval.requested"));
            AssertToolCompletionsSucceeded(events, expected: 2);
        }
        finally
        {
            factory?.Dispose();
            try { Directory.Delete(Path.GetDirectoryName(wsPath)!, true); } catch { }
            SqliteConnectionClear(dataPaths);
        }
    }

    [Fact]
    public async Task External_directory_allow_session_directory_grants_the_folder_without_asking_for_a_sibling()
    {
        var wsPath = CreateTempWorkspace(out var dataPaths);
        var dataRoot = Path.GetDirectoryName(wsPath)!;
        var externalPath = Path.Combine(dataRoot, "external-session");
        Directory.CreateDirectory(externalPath);
        var firstFile = Path.Combine(externalPath, "note.txt");
        var secondFile = Path.Combine(externalPath, "sibling.txt");
        File.WriteAllText(firstFile, "external content");
        File.WriteAllText(secondFile, "sibling content");
        BackendWebApplicationFactory? factory = null;
        try
        {
            var runner = new ScriptedRunner(
                ToolCall("edit_file", EditFile(firstFile, "external", "edited")),
                ToolCall("edit_file", EditFile(secondFile, "sibling", "edited")),
                FinalStep("done"));
            factory = new BackendWebApplicationFactory(dataPaths: dataPaths, modelStepRunner: runner);
            var client = factory.CreateAuthenticatedClient();
            var sessionId = await CreateSessionAsync(client);
            var created = await CreateRunAndTrustAsync(client, sessionId, wsPath, "external folder for session");
            var runId = created.GetProperty("run_id").GetString()!;
            var approvalId = await WaitForApprovalIdAsync(client, runId, StateDeadline);
            Assert.NotNull(approvalId);
            var authority = factory.Services.GetRequiredService<InProcessExecutionAuthority>();

            using var approvalResponse = await client.PostAsJsonAsync(
                $"/agent/v1/runs/{runId}/approvals/{approvalId}",
                new { command = "allow_session_directory" });
            Assert.Equal(HttpStatusCode.OK, approvalResponse.StatusCode);
            var approvalJson = await approvalResponse.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal("authorized", approvalJson.GetProperty("status").GetString());
            Assert.Contains(
                externalPath,
                authority.Runtime.Value.Session.DirectoryGrants.GetGrantedDirectories(sessionId),
                StringComparer.OrdinalIgnoreCase);

            Assert.True(
                await WaitForStatusAsync(client, runId, new HashSet<string>(StringComparer.Ordinal) { "completed", "failed" }, StateDeadline),
                "run did not finish after the folder grant");
            Assert.Equal("completed", await GetStatusAsync(client, runId));
            var events = await ReadEventsAsync(client, runId);
            Assert.Equal(1, events.Count(e => e.TryGetProperty("event_type", out var type) && type.GetString() == "approval.requested"));
            AssertToolCompletionsSucceeded(events, expected: 2);
        }
        finally
        {
            factory?.Dispose();
            try { Directory.Delete(Path.GetDirectoryName(wsPath)!, true); } catch { }
            SqliteConnectionClear(dataPaths);
        }
    }

    private static string EditFile(string path, string oldValue, string newValue) =>
        JsonSerializer.Serialize(new
        {
            path,
            edits = new[] { new { old_string = oldValue, new_string = newValue } },
        });

    private static void AssertToolCompletionsSucceeded(IReadOnlyList<JsonElement> events, int expected)
    {
        var completed = events
            .Where(e => e.TryGetProperty("event_type", out var type) && type.GetString() == "tool.execution_completed")
            .ToArray();
        Assert.Equal(expected, completed.Length);
        foreach (var evt in completed)
        {
            // A successful tool receipt has the stable code "ok"; a failed execution
            // carries its error code (for example outside_workspace) as the safe summary.
            Assert.True(
                evt.TryGetProperty("safe_summary", out var summary) && summary.GetString() == "ok",
                $"tool execution did not succeed: {evt.GetRawText()}");
        }
    }

    private static async Task<string?> WaitForSecondApprovalOrCompletionAsync(HttpClient client, string runId, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow.Add(timeout);
        while (DateTime.UtcNow < deadline)
        {
            var events = await ReadEventsAsync(client, runId).ConfigureAwait(false);
            var approvals = events.Count(e => e.TryGetProperty("event_type", out var type) && type.GetString() == "approval.requested");
            if (approvals >= 2)
            {
                return LatestApprovalId(events);
            }

            var status = await GetStatusAsync(client, runId).ConfigureAwait(false);
            if (status is "completed" or "failed" or "cancelled")
            {
                return null;
            }

            await Task.Delay(200).ConfigureAwait(false);
        }

        return null;
    }
}
