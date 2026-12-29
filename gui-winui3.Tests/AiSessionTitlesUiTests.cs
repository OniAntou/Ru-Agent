using System;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using RuAgent.Client;
using RuApp.Services;
using Xunit;

namespace RuApp.Tests;

public sealed class AiSessionTitlesUiTests
{
    [Fact]
    public async Task ApiService_reads_and_partial_saves_only_the_ai_session_titles_field()
    {
        var handler = new RoutingHandler(request =>
        {
            var path = request.RequestUri!.PathAndQuery;
            if (path.EndsWith("/settings", StringComparison.Ordinal) && request.Method == HttpMethod.Get)
                return Json("""{"ai_session_titles_enabled":false}""");
            if (path.EndsWith("/settings", StringComparison.Ordinal) && request.Method == HttpMethod.Post)
            {
                var body = request.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                using var doc = System.Text.Json.JsonDocument.Parse(body);
                var names = System.Text.Json.JsonSerializer.Serialize(
                    System.Linq.Enumerable.ToArray(System.Linq.Enumerable.Select(doc.RootElement.EnumerateObject(), p => p.Name)));
                Assert.Equal("""["ai_session_titles_enabled"]""", names);
                return Json("""{"status":"success"}""");
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        using var api = new ApiService(new BackendSession(new Uri("http://127.0.0.1:59999/"), "synthetic"),
            handler, System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ru-ai-title-api-tests"));

        Assert.False(await api.GetAiSessionTitlesEnabledAsync());
        Assert.True(await api.SaveAiSessionTitlesEnabledAsync(true));
    }

    [Fact]
    public async Task ApiService_tolerates_an_older_host_combined_setting_field()
    {
        var handler = new RoutingHandler(_ => Json("""{"ai_titles_and_summaries_enabled":false}"""));
        using var api = new ApiService(new BackendSession(new Uri("http://127.0.0.1:59999/"), "synthetic"),
            handler, System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ru-ai-title-api-tests-legacy"));
        Assert.False(await api.GetAiSessionTitlesEnabledAsync());
    }

    [Fact]
    public void Settings_card_exposes_only_ai_session_titles_and_activity_summary_ui_is_gone()
    {
        var settingsXaml = GuiSource.Xml("Views", "SettingsView.xaml");
        var toggle = GuiSource.Require(settingsXaml, "AiSessionTitlesToggle");
        Assert.Equal("OnAiSessionTitlesToggled", GuiSource.AttributeValue(toggle, "Toggled"));
        Assert.Equal("{Binding ElementName=AiSessionTitlesLabel}", GuiSource.AttributeValue(toggle, "LabeledBy"));
        var named = GuiSource.NamedElements(settingsXaml);
        Assert.False(named.ContainsKey("AiTitlesAndSummariesToggle"));
        Assert.DoesNotContain(
            GuiSource.AttributeValues(settingsXaml, "Text"),
            value => value.Contains("AI session titles & activity", StringComparison.OrdinalIgnoreCase)
                || value.Contains("summarizes each finished turn", StringComparison.OrdinalIgnoreCase));

        Assert.False(GuiSource.Exists("Services", "TurnActivitySummaryPoller.cs"));
        Assert.False(GuiSource.Exists("Views", "ChatView.TurnSummaries.cs"));
        Assert.DoesNotContain("AiActivitySummary",
            GuiSource.Text("Models", "ChatMessageItem.ActivityDisplay.cs"), StringComparison.Ordinal);
        Assert.DoesNotContain("activity_summary",
            GuiSource.Text("Services", "ApiService.AgentHistory.cs"), StringComparison.Ordinal);
    }

    private static HttpResponseMessage Json(string body) =>
        new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private sealed class RoutingHandler(Func<HttpRequestMessage, HttpResponseMessage> route) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(route(request));
    }
}
