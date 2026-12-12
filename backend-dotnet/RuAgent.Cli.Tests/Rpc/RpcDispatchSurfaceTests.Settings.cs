using System.Text.Json;
using RuAgent.Cli.Rpc;
using Xunit;

namespace RuAgent.Cli.Tests.Rpc;

public sealed partial class RpcDispatchSurfaceTests
{
    [Fact]
    public async Task Session_get_returns_a_bounded_replay_of_the_history()
    {
        List<string> seen = [];
        var longText = new string('x', 7000);
        var body = JsonSerializer.Serialize(new
        {
            status = "ok",
            session = new
            {
                id = "sess_1",
                title = "Fix the build",
                messages = new object[]
                {
                    new { role = "user", content = "hello" },
                    new { role = "tool", content = "hidden" },
                    new { role = "ai", content = longText },
                },
            },
        });
        var dispatcher = await CreateInitializedAsync(_ => Task.FromResult(RpcTestHost.Json(body)), seen);

        var result = await dispatcher.DispatchAsync(Req("session.get", "{\"sessionId\":\"sess_1\"}"), CancellationToken.None);

        Assert.Contains("POST /sessions/sess_1/activate", seen);
        Assert.Equal("Fix the build", result!["title"]!.GetValue<string>());
        var messages = result["messages"]!.AsArray();
        Assert.Equal(2, messages.Count);
        Assert.Equal("user", messages[0]!["role"]!.GetValue<string>());
        Assert.Equal("assistant", messages[1]!["role"]!.GetValue<string>());
        Assert.True(messages[1]!["text"]!.GetValue<string>().Length < longText.Length);
        Assert.Equal(1, result["hidden"]!.GetValue<int>());
        Assert.Equal(1, result["shortened"]!.GetValue<int>());
    }

    [Fact]
    public async Task Session_delete_sends_the_hosts_delete_route()
    {
        List<string> seen = [];
        var dispatcher = await CreateInitializedAsync(_ => Task.FromResult(RpcTestHost.Json("{\"status\":\"ok\"}")), seen);

        var result = await dispatcher.DispatchAsync(Req("session.delete", "{\"sessionId\":\"sess_1\"}"), CancellationToken.None);

        Assert.Contains("DELETE /sessions/sess_1", seen);
        Assert.Equal("ok", result!["status"]!.GetValue<string>());
    }

    [Fact]
    public async Task Model_list_groups_the_active_provider_with_its_ordered_catalog()
    {
        List<string> seen = [];
        var dispatcher = await CreateInitializedAsync(request =>
        {
            var path = request.RequestUri!.AbsolutePath;
            return Task.FromResult(path switch
            {
                "/settings" => RpcTestHost.Json("{\"status\":\"ok\",\"backend\":\"OpenAI\",\"openai_model\":\"gpt-b\",\"has_openai_api_key\":true}"),
                "/models" => RpcTestHost.Json("{\"catalog\":[{\"id\":\"gpt-a\",\"supported\":true},{\"id\":\"gpt-b\",\"supported\":true},{\"id\":\"old\",\"supported\":false}]}"),
                _ => RpcTestHost.Json("{\"status\":\"ok\",\"keys\":[],\"providers\":[]}"),
            });
        }, seen);

        var result = await dispatcher.DispatchAsync(Req("model.list"), CancellationToken.None);

        Assert.Equal("OpenAI", result!["backend"]!.GetValue<string>());
        Assert.Equal("gpt-b", result["model"]!.GetValue<string>());
        var group = Assert.Single(result["groups"]!.AsArray())!;
        Assert.Equal("openai", group["wire_choice"]!.GetValue<string>());
        Assert.True(group["current"]!.GetValue<bool>());
        var models = group["models"]!.AsArray();
        // The current model leads; unsupported models stay listed, last.
        Assert.Equal("gpt-b", models[0]!["id"]!.GetValue<string>());
        Assert.Equal("old", models[^1]!["id"]!.GetValue<string>());
        Assert.False(models[^1]!["supported"]!.GetValue<bool>());
    }

    [Fact]
    public async Task Model_select_saves_provider_and_model_in_one_update()
    {
        string? posted = null;
        var dispatcher = await CreateInitializedAsync(async request =>
        {
            posted = await request.Content!.ReadAsStringAsync();
            return RpcTestHost.Json("{\"status\":\"ok\"}");
        });

        await dispatcher.DispatchAsync(
            Req("model.select", "{\"wireChoice\":\"anthropic\",\"model\":\"claude-x\"}"),
            CancellationToken.None);

        using var doc = JsonDocument.Parse(posted!);
        Assert.Equal("anthropic", doc.RootElement.GetProperty("backend_choice").GetString());
        Assert.Equal("claude-x", doc.RootElement.GetProperty("selected_model").GetString());
        Assert.Equal(2, doc.RootElement.EnumerateObject().Count());
    }

    [Fact]
    public async Task Reasoning_get_reports_the_levels_of_the_selected_model()
    {
        var dispatcher = await CreateInitializedAsync(request => Task.FromResult(
            request.RequestUri!.AbsolutePath == "/settings"
                ? RpcTestHost.Json("{\"status\":\"ok\",\"backend\":\"OpenAI\"}")
                : RpcTestHost.Json("{\"identity\":\"id-1\",\"selected_model\":\"gpt-a\",\"selected_effort\":\"high\",\"catalog\":[{\"id\":\"gpt-a\",\"reasoning\":{\"state\":\"supported\",\"options\":[\"low\",\"high\"]}}]}")));

        var result = await dispatcher.DispatchAsync(Req("reasoning.get"), CancellationToken.None);

        Assert.Equal("id-1", result!["identity"]!.GetValue<string>());
        Assert.Equal("gpt-a", result["model"]!.GetValue<string>());
        Assert.Equal("high", result["effort"]!.GetValue<string>());
        Assert.Equal(["low", "high"], result["options"]!.AsArray().Select(node => node!.GetValue<string>()));
    }

    [Fact]
    public async Task Reasoning_set_sends_exactly_the_three_bound_fields()
    {
        string? posted = null;
        var dispatcher = await CreateInitializedAsync(async request =>
        {
            posted = await request.Content!.ReadAsStringAsync();
            return RpcTestHost.Json("{\"status\":\"ok\"}");
        });

        await dispatcher.DispatchAsync(
            Req("reasoning.set", "{\"effort\":\"low\",\"model\":\"gpt-a\",\"identity\":\"id-1\"}"),
            CancellationToken.None);

        using var doc = JsonDocument.Parse(posted!);
        Assert.Equal(
            ["reasoning_effort", "reasoning_model", "reasoning_identity"],
            doc.RootElement.EnumerateObject().Select(property => property.Name));
        Assert.Equal("id-1", doc.RootElement.GetProperty("reasoning_identity").GetString());
    }

    [Fact]
    public async Task Reasoning_set_requires_the_displayed_identity()
    {
        var dispatcher = await CreateInitializedAsync(_ => Task.FromResult(RpcTestHost.Json("{\"status\":\"ok\"}")));

        var ex = await Assert.ThrowsAsync<RpcDispatchException>(() => dispatcher.DispatchAsync(
            Req("reasoning.set", "{\"effort\":\"low\",\"model\":\"gpt-a\"}"),
            CancellationToken.None));

        Assert.Equal(RpcProtocol.InvalidParams, ex.RpcErrorCode);
    }
}
