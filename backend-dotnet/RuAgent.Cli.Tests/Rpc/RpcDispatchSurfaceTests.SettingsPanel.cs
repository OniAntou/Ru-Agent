using System.Text.Json;
using RuAgent.Cli.Rpc;
using Xunit;

namespace RuAgent.Cli.Tests.Rpc;

public sealed partial class RpcDispatchSurfaceTests
{
    private const string SearchKey = "tvly-SECRET-0123456789";

    [Fact]
    public async Task Settings_get_answers_only_the_panel_fields_and_no_key()
    {
        var dispatcher = await CreateInitializedAsync(request => Task.FromResult(request.RequestUri!.AbsolutePath switch
        {
            "/settings" => RpcTestHost.Json(JsonSerializer.Serialize(new
            {
                status = "ok",
                backend = "openai",
                openai_api_key = "sk-should-not-travel",
                model_fallback_chain = new object[]
                {
                    new { backend = "openrouter", model = "a/b", reasoning_effort = "high" },
                    new { backend = "openai", model = "gpt-b" },
                },
                compaction_trigger_tokens = 400_000,
                web_search_provider = "tavily",
                web_search_keys = new[] { "tavily", "not-a-provider" },
            })),
            "/agent/v1/sessions/sess_1/advisor" => RpcTestHost.Json(
                "{\"session_id\":\"sess_1\",\"advisor_backend\":\"anthropic\",\"advisor_model\":\"claude-x\"}"),
            _ => RpcTestHost.Json("{\"status\":\"ok\"}"),
        }));

        var result = (await dispatcher.DispatchAsync(Req("settings.get", "{\"sessionId\":\"sess_1\"}"), CancellationToken.None))!;

        Assert.Equal(["fallback", "compaction", "web_search", "advisor"], result.AsObject().Select(p => p.Key));
        Assert.DoesNotContain("sk-should-not-travel", result.ToJsonString());
        var chain = result["fallback"]!.AsArray();
        Assert.Equal("high", chain[0]!["reasoning_effort"]!.GetValue<string>());
        Assert.Null(chain[1]!["reasoning_effort"]);
        Assert.Equal(400_000, result["compaction"]!["run"]!.GetValue<long>());
        Assert.Null(result["compaction"]!["subagent"]);
        Assert.Equal("tavily", result["web_search"]!["provider"]!.GetValue<string>());
        Assert.Equal(["tavily"], result["web_search"]!["keys"]!.AsArray().Select(n => n!.GetValue<string>()));
        Assert.Equal("claude-x", result["advisor"]!["model"]!.GetValue<string>());
    }

    [Fact]
    public async Task Settings_get_without_a_session_reads_no_advisor()
    {
        List<string> seen = [];
        var dispatcher = await CreateInitializedAsync(_ => Task.FromResult(RpcTestHost.Json("{\"status\":\"ok\"}")), seen);

        var result = (await dispatcher.DispatchAsync(Req("settings.get"), CancellationToken.None))!;

        Assert.False(result.AsObject().ContainsKey("advisor"));
        Assert.DoesNotContain(seen, call => call.Contains("/advisor", StringComparison.Ordinal));
        Assert.Empty(result["fallback"]!.AsArray());
    }

    [Fact]
    public async Task Each_setter_posts_exactly_its_own_fields()
    {
        List<string> posted = [];
        var dispatcher = await CreateInitializedAsync(async request =>
        {
            if (request.Method == HttpMethod.Post) posted.Add(await request.Content!.ReadAsStringAsync());
            return RpcTestHost.Json("{\"status\":\"ok\"}");
        });

        await dispatcher.DispatchAsync(Req("settings.fallback.set",
            "{\"chain\":[{\"backend\":\"openrouter\",\"model\":\"a/b\",\"reasoning_effort\":\"high\"}]}"), CancellationToken.None);
        await dispatcher.DispatchAsync(Req("settings.compaction.set", "{\"agent\":\"subagent\",\"tokens\":200000}"), CancellationToken.None);
        await dispatcher.DispatchAsync(Req("settings.compaction.set", "{\"agent\":\"run\",\"tokens\":null}"), CancellationToken.None);
        await dispatcher.DispatchAsync(Req("settings.webSearch.set", "{\"provider\":null}"), CancellationToken.None);

        Assert.Equal(
            [
                "{\"model_fallback_chain\":[{\"backend\":\"openrouter\",\"model\":\"a/b\",\"reasoning_effort\":\"high\"}]}",
                "{\"subagent_compaction_trigger_tokens\":200000}",
                "{\"compaction_trigger_tokens\":null}",
                "{\"web_search_provider\":null}",
            ],
            posted);
    }

    [Fact]
    public async Task A_fallback_chain_longer_than_four_is_refused_before_the_host()
    {
        List<string> seen = [];
        var dispatcher = await CreateInitializedAsync(_ => Task.FromResult(RpcTestHost.Json("{\"status\":\"ok\"}")), seen);

        var error = await Assert.ThrowsAsync<RpcDispatchException>(() => dispatcher.DispatchAsync(Req("settings.fallback.set",
            "{\"chain\":[{\"backend\":\"a\",\"model\":\"1\"},{\"backend\":\"a\",\"model\":\"2\"},{\"backend\":\"a\",\"model\":\"3\"},{\"backend\":\"a\",\"model\":\"4\"},{\"backend\":\"a\",\"model\":\"5\"}]}"),
            CancellationToken.None));

        Assert.Equal(RpcProtocol.InvalidParams, error.RpcErrorCode);
        Assert.DoesNotContain("POST /settings", seen);
    }

    [Fact]
    public async Task A_four_model_fallback_chain_is_passed_through_to_the_host()
    {
        string? posted = null;
        var dispatcher = await CreateInitializedAsync(async request =>
        {
            if (request.Method == HttpMethod.Post) posted = await request.Content!.ReadAsStringAsync();
            return RpcTestHost.Json("{\"status\":\"ok\"}");
        });

        await dispatcher.DispatchAsync(Req("settings.fallback.set",
            "{\"chain\":[{\"backend\":\"a\",\"model\":\"1\"},{\"backend\":\"a\",\"model\":\"2\"},{\"backend\":\"a\",\"model\":\"3\"},{\"backend\":\"a\",\"model\":\"4\"}]}"),
            CancellationToken.None);

        using var document = JsonDocument.Parse(posted!);
        Assert.Equal(4, document.RootElement.GetProperty("model_fallback_chain").GetArrayLength());
    }

    [Fact]
    public async Task A_search_key_travels_with_its_provider_and_a_refusal_never_echoes_it()
    {
        string? posted = null;
        var dispatcher = await CreateInitializedAsync(async request =>
        {
            if (request.Method != HttpMethod.Post) return RpcTestHost.Json("{\"status\":\"ok\"}");
            posted = await request.Content!.ReadAsStringAsync();
            return new HttpResponseMessage(System.Net.HttpStatusCode.BadRequest)
            {
                Content = new StringContent("{\"status\":\"error\",\"error_code\":\"boom\",\"message\":\"saw " + SearchKey + "\"}"),
            };
        });

        var error = await Assert.ThrowsAsync<RpcDispatchException>(() => dispatcher.DispatchAsync(
            Req("settings.webSearch.set", $"{{\"provider\":\"tavily\",\"key\":\"{SearchKey}\"}}"), CancellationToken.None));

        using var doc = JsonDocument.Parse(posted!);
        Assert.Equal("tavily", doc.RootElement.GetProperty("web_search_provider").GetString());
        Assert.Equal(SearchKey, doc.RootElement.GetProperty("web_search_api_key").GetString());
        Assert.Equal("web_search_save_failed", error.RuCode);
        Assert.DoesNotContain(SearchKey, error.Message);
    }

    [Fact]
    public async Task A_search_key_without_a_provider_or_an_unknown_provider_is_refused()
    {
        List<string> seen = [];
        var dispatcher = await CreateInitializedAsync(_ => Task.FromResult(RpcTestHost.Json("{\"status\":\"ok\"}")), seen);

        var orphan = await Assert.ThrowsAsync<RpcDispatchException>(() => dispatcher.DispatchAsync(
            Req("settings.webSearch.set", $"{{\"provider\":null,\"key\":\"{SearchKey}\"}}"), CancellationToken.None));
        var unknown = await Assert.ThrowsAsync<RpcDispatchException>(() => dispatcher.DispatchAsync(
            Req("settings.webSearch.set", "{\"provider\":\"google\"}"), CancellationToken.None));

        Assert.Equal("web_search_key_needs_provider", orphan.RuCode);
        Assert.DoesNotContain(SearchKey, orphan.Message);
        Assert.Equal("invalid_search_provider", unknown.RuCode);
        Assert.DoesNotContain("POST /settings", seen);
    }

    [Fact]
    public async Task Advisor_set_puts_both_fields_or_clears_them()
    {
        List<string> bodies = [];
        var dispatcher = await CreateInitializedAsync(async request =>
        {
            if (request.Method == HttpMethod.Put) bodies.Add(await request.Content!.ReadAsStringAsync());
            return RpcTestHost.Json("{\"session_id\":\"sess_1\",\"advisor_backend\":null,\"advisor_model\":null}");
        });

        await dispatcher.DispatchAsync(Req("advisor.set", "{\"sessionId\":\"sess_1\",\"backend\":\"anthropic\",\"model\":\"claude-x\"}"), CancellationToken.None);
        var cleared = await dispatcher.DispatchAsync(Req("advisor.set", "{\"sessionId\":\"sess_1\",\"backend\":null,\"model\":null}"), CancellationToken.None);
        var half = await Assert.ThrowsAsync<RpcDispatchException>(() => dispatcher.DispatchAsync(
            Req("advisor.set", "{\"sessionId\":\"sess_1\",\"backend\":\"anthropic\"}"), CancellationToken.None));

        Assert.Equal(
            ["{\"advisor_backend\":\"anthropic\",\"advisor_model\":\"claude-x\"}", "{\"advisor_backend\":null,\"advisor_model\":null}"],
            bodies);
        Assert.Null(cleared!["advisor"]);
        Assert.Equal(RpcProtocol.InvalidParams, half.RpcErrorCode);
    }
}
