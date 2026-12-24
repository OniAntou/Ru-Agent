using System.Net;
using System.Text;
using Xunit;

namespace RuAgent.Cli.Tests;

public sealed class ChatEmptySessionCleanupTests
{
    private sealed class Host : HttpMessageHandler
    {
        internal List<string> Requests { get; } = [];
        internal bool FailRunCreate { get; set; } = true;
        internal bool IncludeOrphans { get; set; }
        private int _created;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var uri = request.RequestUri!;
            var path = uri.AbsolutePath;
            Requests.Add(request.Method + " " + path + uri.Query);

            if (request.Method == HttpMethod.Delete && uri.Query == "?if_empty=true")
                return Json("""{"status":"ok"}""");

            if (path == "/sessions" && request.Method == HttpMethod.Get)
            {
                var sessions = IncludeOrphans
                    ? """
                      {"id":"sess_orphan","client_source":"cli","message_count":0,"created_at":"2026-12-24T17:40:00+00:00"},
                      {"id":"sess_real","title":"Hello em","client_source":"cli","message_count":3,"created_at":"2026-12-24T17:41:00+00:00"},
                      {"id":"sess_legacy","title":"Cuộc trò chuyện mới","client_source":"gui","message_count":1,"created_at":"2026-12-24T17:38:00+00:00"},
                      {"id":"sess_gui_draft","client_source":"gui","message_count":0,"created_at":"2026-12-24T17:39:00+00:00"}
                      """
                    : "";
                return Json($"{{\"status\":\"ok\",\"sessions\":[{sessions}]}}");
            }

            if (path == "/sessions/new")
                return Json($"{{\"status\":\"ok\",\"session_id\":\"sess_fresh_{++_created}\"}}");

            if (path == "/settings")
                return Json("""{"status":"ok","backend":"OpenAI","openai_model":"model-a","has_openai_api_key":true}""");
            if (path == "/models-dev") return Json("""{"status":"ok","providers":[]}""");
            if (path.Contains("/policies")) return Json("{}", HttpStatusCode.ServiceUnavailable);
            if (path.EndsWith("/preset")) return Json("{}", HttpStatusCode.ServiceUnavailable);
            if (path == "/agent/v1/runs" && request.Method == HttpMethod.Post)
                return FailRunCreate
                    ? Json("""{"status":"error","code":"model_unavailable","message":"synthetic"}""", HttpStatusCode.BadRequest)
                    : Json("""{"status":"ok"}""");

            return Json("""{"status":"ok","items":[],"models":[],"provider_ids":[]}""");
        }

        private static Task<HttpResponseMessage> Json(string json, HttpStatusCode code = HttpStatusCode.OK) =>
            Task.FromResult(new HttpResponseMessage(code)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            });
    }

    [Fact]
    public async Task Startup_sweeps_only_old_empty_cli_sessions()
    {
        using var host = new Host { IncludeOrphans = true };
        using var http = new HttpClient(host);
        using var commands = new AgentCommands(ChatTestSession.Value, http, new StringWriter(), new StringWriter(),
            new StringReader("/exit\n"));

        Assert.Equal(0, await commands.ChatAsync(new ChatCommand(Path.GetTempPath(), null, "standard", false), default));

        Assert.Contains("DELETE /sessions/sess_orphan?if_empty=true", host.Requests);
        Assert.DoesNotContain(host.Requests, r => r.Contains("sess_real") || r.Contains("sess_legacy") || r.Contains("sess_gui_draft"));
        Assert.DoesNotContain(host.Requests, r => r.StartsWith("POST /sessions/new", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Failed_first_prompt_cleans_its_empty_session_and_clears_the_binding()
    {
        using var host = new Host();
        using var http = new HttpClient(host);
        using var commands = new AgentCommands(ChatTestSession.Value, http, new StringWriter(), new StringWriter(),
            new StringReader("first prompt\nsecond prompt\n/exit\n"));

        Assert.Equal(0, await commands.ChatAsync(new ChatCommand(Path.GetTempPath(), null, "standard", false), default));

        Assert.Equal(2, host.Requests.Count(r => r == "POST /sessions/new"));
        Assert.Contains("DELETE /sessions/sess_fresh_1?if_empty=true", host.Requests);
        Assert.Contains("DELETE /sessions/sess_fresh_2?if_empty=true", host.Requests);
        Assert.DoesNotContain(host.Requests, r => r.StartsWith("POST /sessions/sess_fresh_1/activate", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Sessions_list_hides_empty_rows_and_renders_legacy_default_title_in_english()
    {
        using var host = new Host { IncludeOrphans = true };
        using var http = new HttpClient(host);
        var output = new StringWriter();
        using var commands = new AgentCommands(ChatTestSession.Value, http, output, new StringWriter(),
            new StringReader("/sessions\n/exit\n"));

        Assert.Equal(0, await commands.ChatAsync(new ChatCommand(Path.GetTempPath(), null, "standard", false), default));

        var text = output.ToString();
        Assert.Contains("Hello em", text, StringComparison.Ordinal);
        Assert.Contains("New Session", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Cuộc trò chuyện mới", text, StringComparison.Ordinal);
        Assert.DoesNotContain("sess_orphan", text, StringComparison.Ordinal);
        Assert.DoesNotContain("sess_gui_draft", text, StringComparison.Ordinal);
    }
}
