using System.Text.Json;
using RuAgent.Cli.Rpc;
using Xunit;

namespace RuAgent.Cli.Tests.Rpc;

public sealed partial class RpcDispatchSurfaceTests
{
    private const string SecretKey = "sk-test-SECRET-0123456789";

    private static Task<HttpResponseMessage> ProviderHost(HttpRequestMessage request, Func<HttpRequestMessage, HttpResponseMessage?>? route = null)
    {
        if (route?.Invoke(request) is { } routed) return Task.FromResult(routed);
        var path = request.RequestUri!.AbsolutePath;
        return Task.FromResult(path switch
        {
            "/settings" when request.Method == HttpMethod.Get =>
                RpcTestHost.Json("{\"status\":\"ok\",\"backend\":\"models.dev:deepseek\",\"has_openai_api_key\":false}"),
            "/settings" => RpcTestHost.Json("{\"status\":\"ok\"}"),
            _ => RpcTestHost.Json("{\"status\":\"ok\",\"keys\":[],\"providers\":[]}"),
        });
    }

    [Fact]
    public async Task Provider_list_marks_each_row_with_its_key_and_sign_in_state()
    {
        var dispatcher = await CreateInitializedAsync(r => ProviderHost(r), []);

        var result = await dispatcher.DispatchAsync(Req("provider.list"), CancellationToken.None);

        var items = result!["items"]!.AsArray();
        Assert.NotEmpty(items);
        Assert.All(items, item => Assert.False(string.IsNullOrEmpty(item!["choice"]!.GetValue<string>())));
        var chatgpt = items.Single(i => i!["choice"]!.GetValue<string>() == "chatgpt");
        Assert.True(chatgpt!["sign_in_only"]!.GetValue<bool>());
        Assert.Equal("oauth", chatgpt["section"]!.GetValue<string>());
    }

    [Fact]
    public async Task Provider_list_puts_set_up_providers_first_then_browser_sign_ins()
    {
        var dispatcher = await CreateInitializedAsync(request => ProviderHost(request, r =>
            r.RequestUri!.AbsolutePath == "/settings/models-dev-keys"
                ? RpcTestHost.Json("{\"status\":\"ok\",\"provider_ids\":[\"kilo\"]}")
                : null), []);

        var result = await dispatcher.DispatchAsync(Req("provider.list"), CancellationToken.None);

        var items = result!["items"]!.AsArray().Select(i => i!).ToList();
        var sections = items.Select(i => i["section"]!.GetValue<string>()).ToList();
        Assert.Equal(sections.OrderBy(s => Array.IndexOf(new[] { "signed_in", "oauth", "providers" }, s)), sections);
        Assert.Equal("models.dev:kilo", items[0]["choice"]!.GetValue<string>());
        Assert.Equal("oauth", items.Single(i => i["choice"]!.GetValue<string>() == "models.dev:openrouter")["section"]!.GetValue<string>());
        Assert.Equal("providers", items.Single(i => i["choice"]!.GetValue<string>() == "openai")["section"]!.GetValue<string>());
    }

    [Fact]
    public async Task Provider_select_without_a_key_for_a_keyless_provider_is_refused()
    {
        var dispatcher = await CreateInitializedAsync(r => ProviderHost(r), []);

        var error = await Assert.ThrowsAsync<RpcDispatchException>(() =>
            dispatcher.DispatchAsync(Req("provider.select", "{\"choice\":\"models.dev:mistral\"}"), CancellationToken.None));

        Assert.Equal("provider_key_required", error.RuCode);
    }

    [Fact]
    public async Task Provider_select_stores_the_key_then_selects_the_provider()
    {
        List<string> seen = [];
        string? keyBody = null;
        var dispatcher = await CreateInitializedAsync(async request =>
        {
            if (request.RequestUri!.AbsolutePath == "/settings/provider/key")
            {
                keyBody = await request.Content!.ReadAsStringAsync();
                return RpcTestHost.Json("{\"status\":\"success\"}");
            }
            return await ProviderHost(request);
        }, seen);

        var result = await dispatcher.DispatchAsync(
            Req("provider.select", $"{{\"choice\":\"models.dev:mistral\",\"key\":\"{SecretKey}\"}}"), CancellationToken.None);

        Assert.Contains(SecretKey, keyBody);
        var keyAt = seen.IndexOf("POST /settings/provider/key");
        Assert.True(keyAt >= 0 && seen.LastIndexOf("POST /settings") > keyAt);
        Assert.Equal("models.dev:mistral", result!["choice"]!.GetValue<string>());
    }

    [Fact]
    public async Task A_refused_key_changes_nothing_and_never_comes_back_out()
    {
        List<string> seen = [];
        var dispatcher = await CreateInitializedAsync(request => ProviderHost(request, r =>
            r.RequestUri!.AbsolutePath == "/settings/provider/key"
                ? RpcTestHost.Json(JsonSerializer.Serialize(new { status = "error", code = "provider_key_rejected", message = "bad key " + SecretKey }))
                : null), seen);

        var error = await Assert.ThrowsAsync<RpcDispatchException>(() => dispatcher.DispatchAsync(
            Req("provider.select", $"{{\"choice\":\"models.dev:mistral\",\"key\":\"{SecretKey}\"}}"), CancellationToken.None));

        Assert.Equal("provider_key_rejected", error.RuCode);
        Assert.DoesNotContain(SecretKey, error.Message);
        Assert.DoesNotContain("POST /settings", seen);
    }

    [Fact]
    public async Task A_host_failure_after_a_key_answers_a_fixed_code()
    {
        var dispatcher = await CreateInitializedAsync(request => ProviderHost(request, r =>
            r.RequestUri!.AbsolutePath == "/settings/provider/key"
                ? new HttpResponseMessage(System.Net.HttpStatusCode.InternalServerError)
                {
                    Content = new StringContent("{\"error_code\":\"boom\",\"echo\":\"" + SecretKey + "\"}"),
                }
                : null), []);

        var error = await Assert.ThrowsAsync<RpcDispatchException>(() => dispatcher.DispatchAsync(
            Req("provider.select", $"{{\"choice\":\"models.dev:mistral\",\"key\":\"{SecretKey}\"}}"), CancellationToken.None));

        Assert.Equal("provider_setup_failed", error.RuCode);
        Assert.DoesNotContain(SecretKey, error.Message);
    }

    [Fact]
    public async Task A_browser_sign_in_answers_at_once_and_reports_through_status()
    {
        var dispatcher = await CreateInitializedAsync(request => ProviderHost(request, r => r.RequestUri!.AbsolutePath switch
        {
            "/settings/provider/sign-in" => RpcTestHost.Json(
                "{\"status\":\"ok\",\"flow_id\":\"flow_1\",\"authorize_url\":\"https://openrouter.ai/auth?x=1\"}"),
            "/settings/provider/sign-in/flow_1" => RpcTestHost.Json("{\"status\":\"ok\",\"state\":\"signed_in\"}"),
            _ => null,
        }), []);
        Uri? opened = null;
        dispatcher.BrowserOpener = uri => opened = uri;

        var started = await dispatcher.DispatchAsync(
            Req("provider.signIn.start", "{\"choice\":\"models.dev:openrouter\"}"), CancellationToken.None);

        Assert.Equal("https://openrouter.ai/auth?x=1", started!["url"]!.GetValue<string>());
        Assert.Equal(new Uri("https://openrouter.ai/auth?x=1"), opened);
        string state;
        var until = DateTime.UtcNow.AddSeconds(10);
        do
        {
            await Task.Delay(100);
            var status = await dispatcher.DispatchAsync(Req("provider.signIn.status"), CancellationToken.None);
            state = status!["state"]!.GetValue<string>();
        }
        while (state == "pending" && DateTime.UtcNow < until);
        Assert.Equal("signed_in", state);
    }

    [Fact]
    public async Task A_sign_in_for_a_key_provider_is_refused()
    {
        var dispatcher = await CreateInitializedAsync(r => ProviderHost(r), []);

        var error = await Assert.ThrowsAsync<RpcDispatchException>(() => dispatcher.DispatchAsync(
            Req("provider.signIn.start", "{\"choice\":\"models.dev:mistral\"}"), CancellationToken.None));

        Assert.Equal("sign_in_unsupported", error.RuCode);
    }
}

public sealed partial class RpcDispatchSurfaceTests
{
    private static Func<HttpRequestMessage, HttpResponseMessage?> SignInRoutes(string flowState) => r => r.RequestUri!.AbsolutePath switch
    {
        "/settings/provider/sign-in" => RpcTestHost.Json(
            "{\"status\":\"ok\",\"flow_id\":\"flow_1\",\"authorize_url\":\"https://auth.openai.com/authorize?x=1\"}"),
        "/settings/provider/sign-in/flow_1" => RpcTestHost.Json($"{{\"status\":\"ok\",\"state\":\"{flowState}\"}}"),
        "/settings/provider/sign-in/flow_1/cancel" => RpcTestHost.Json("{\"status\":\"ok\"}"),
        _ => null,
    };

    private static async Task<string> SettleSignInAsync(RpcDispatcher dispatcher)
    {
        var until = DateTime.UtcNow.AddSeconds(10);
        while (true)
        {
            var status = await dispatcher.DispatchAsync(Req("provider.signIn.status"), CancellationToken.None);
            var state = status!["state"]!.GetValue<string>();
            if (state != "pending" || DateTime.UtcNow > until) return state;
            await Task.Delay(100);
        }
    }

    [Fact]
    public async Task ChatGpt_is_selected_only_after_it_signed_in()
    {
        List<string> seen = [];
        var dispatcher = await CreateInitializedAsync(r => ProviderHost(r, SignInRoutes("signed_in")), seen);
        dispatcher.BrowserOpener = _ => { };

        var refused = await Assert.ThrowsAsync<RpcDispatchException>(() =>
            dispatcher.DispatchAsync(Req("provider.select", "{\"choice\":\"chatgpt\"}"), CancellationToken.None));
        Assert.Equal("sign_in_required", refused.RuCode);

        await dispatcher.DispatchAsync(Req("provider.signIn.start", "{\"choice\":\"chatgpt\"}"), CancellationToken.None);
        Assert.Equal("signed_in", await SettleSignInAsync(dispatcher));
        var selected = await dispatcher.DispatchAsync(Req("provider.select", "{\"choice\":\"chatgpt\"}"), CancellationToken.None);

        Assert.Equal("chatgpt", selected!["choice"]!.GetValue<string>());
        Assert.Contains("POST /settings", seen);
    }

    [Fact]
    public async Task A_browser_that_cannot_open_still_hands_back_the_address()
    {
        var dispatcher = await CreateInitializedAsync(r => ProviderHost(r, SignInRoutes("signed_in")), []);
        dispatcher.BrowserOpener = _ => throw new InvalidOperationException("no browser");

        var started = await dispatcher.DispatchAsync(Req("provider.signIn.start", "{\"choice\":\"chatgpt\"}"), CancellationToken.None);

        Assert.Equal("https://auth.openai.com/authorize?x=1", started!["url"]!.GetValue<string>());
        Assert.Equal("signed_in", await SettleSignInAsync(dispatcher));
    }

    [Fact]
    public async Task Cancel_ends_the_hosts_sign_in_flow()
    {
        List<string> seen = [];
        var dispatcher = await CreateInitializedAsync(r => ProviderHost(r, SignInRoutes("pending")), seen);
        dispatcher.BrowserOpener = _ => { };

        await dispatcher.DispatchAsync(Req("provider.signIn.start", "{\"choice\":\"chatgpt\"}"), CancellationToken.None);
        var canceled = await dispatcher.DispatchAsync(Req("provider.signIn.cancel"), CancellationToken.None);

        Assert.Equal("canceled", canceled!["state"]!.GetValue<string>());
        Assert.Contains("POST /settings/provider/sign-in/flow_1/cancel", seen);
        var none = await Assert.ThrowsAsync<RpcDispatchException>(() =>
            dispatcher.DispatchAsync(Req("provider.signIn.status"), CancellationToken.None));
        Assert.Equal("no_sign_in", none.RuCode);
    }

    [Fact]
    public async Task Starting_again_cancels_the_flow_in_progress()
    {
        List<string> seen = [];
        var dispatcher = await CreateInitializedAsync(r => ProviderHost(r, SignInRoutes("pending")), seen);
        dispatcher.BrowserOpener = _ => { };

        await dispatcher.DispatchAsync(Req("provider.signIn.start", "{\"choice\":\"chatgpt\"}"), CancellationToken.None);
        await dispatcher.DispatchAsync(Req("provider.signIn.start", "{\"choice\":\"chatgpt\"}"), CancellationToken.None);

        Assert.Contains("POST /settings/provider/sign-in/flow_1/cancel", seen);
        await dispatcher.DispatchAsync(Req("provider.signIn.cancel"), CancellationToken.None);
    }

    [Fact]
    public async Task Remove_drops_the_key_and_reports_the_rows_new_flags()
    {
        List<string> seen = [];
        var dispatcher = await CreateInitializedAsync(r => ProviderHost(r, req =>
            req.RequestUri!.AbsolutePath == "/settings/provider/remove"
                ? RpcTestHost.Json("{\"status\":\"success\",\"message\":\"removed\"}")
                : null), seen);

        var result = await dispatcher.DispatchAsync(
            Req("provider.remove", "{\"choice\":\"models.dev:openrouter\"}"), CancellationToken.None);

        Assert.Contains("POST /settings/provider/remove", seen);
        Assert.False(result!["has_key"]!.GetValue<bool>());
        Assert.True(result["can_sign_in"]!.GetValue<bool>());
        Assert.Equal("oauth", result["section"]!.GetValue<string>());
    }
}
