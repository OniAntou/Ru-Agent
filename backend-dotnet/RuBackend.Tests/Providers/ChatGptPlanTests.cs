using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text;
using System.Text.Json.Nodes;
using RuAgent.Harness.Persistence;
using RuBackend.Business;
using RuBackend.Business.Settings;
using RuBackend.Providers;
using RuBackend.Providers.ChatGptPlan;
using RuBackend.Tests.Fakes;
using RuBackend.Tests.Harness;
using Xunit;

namespace RuBackend.Tests.Providers;

/// <summary>The ChatGPT plan provider (ADR 0060): sign-in, token refresh and its model list.</summary>
public sealed class ChatGptPlanTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void First_registration_names_the_app_and_reauthorization_reuses_the_issued_client()
    {
        var redirect = new Uri("http://127.0.0.1:1455/auth/callback");
        var first = Query(ChatGptOAuth.BuildAuthorizeUri(null, "urn:uuid:host", redirect, "s", "n", "c"));
        Assert.Equal(ChatGptPlan.DynamicClientId, first["client_id"]);
        Assert.Equal("Ru", first["agent_name_hint"]);
        Assert.Equal("urn:uuid:host", first["ext_agent_host_id"]);
        Assert.Equal(redirect.AbsoluteUri, first["redirect_uri"]);
        Assert.Equal(ChatGptPlan.Scope, first["scope"]);
        Assert.Equal(ChatGptPlan.Resource, first["resource"]);
        Assert.Equal("S256", first["code_challenge_method"]);

        var again = Query(ChatGptOAuth.BuildAuthorizeUri("oaiapp_123", "urn:uuid:host", redirect, "s", "n", "c"));
        Assert.Equal("oaiapp_123", again["client_id"]);
        Assert.False(again.ContainsKey("agent_name_hint"));
    }

    [Fact]
    public void Id_token_must_match_issuer_audience_nonce_and_still_be_valid()
    {
        var good = IdToken("oaiapp_1", "nonce-1", Now.AddMinutes(10));
        var (subject, email) = ChatGptOAuth.ValidateIdToken(good, "oaiapp_1", "nonce-1", Now);
        Assert.Equal("user-1", subject);
        Assert.Equal("user@example.com", email);

        Assert.Throws<ChatGptTokenException>(() => ChatGptOAuth.ValidateIdToken(good, "oaiapp_1", "other", Now));
        Assert.Throws<ChatGptTokenException>(() => ChatGptOAuth.ValidateIdToken(good, "oaiapp_2", "nonce-1", Now));
        Assert.Throws<ChatGptTokenException>(() =>
            ChatGptOAuth.ValidateIdToken(IdToken("oaiapp_1", "nonce-1", Now.AddMinutes(-1)), "oaiapp_1", "nonce-1", Now));
    }

    [Fact]
    public void Model_list_offers_only_listed_slugs_with_their_published_levels()
    {
        var models = ProviderCatalogParser.Parse(ChatGptPlan.Backend, """
            {"models":[
              {"slug":"gpt-6.2-sol","display_name":"GPT","visibility":"list","context_window":400000,
               "supported_reasoning_levels":[{"effort":"low"},{"effort":"high"},{"effort":"bogus"}]},
              {"slug":"hidden-model","visibility":"hide"},
              {"slug":"gpt-6.1-sol","visibility":"list"}
            ]}
            """);

        Assert.Equal(["gpt-6.2-sol", "gpt-6.1-sol"], models.Select(model => model.Id));
        var first = models[0];
        Assert.Equal("openai_responses", first.Protocol);
        Assert.Equal(400000, first.ContextLength);
        Assert.Equal(["low", "high"], first.WireOptions.Keys);
        Assert.Equal("high", first.WireOptions["high"]["reasoning"]!["effort"]!.GetValue<string>());
        Assert.Throws<ProviderCatalogException>(() => ProviderCatalogParser.Parse(ChatGptPlan.Backend, """{"data":[]}"""));
    }

    [Fact]
    public void Plan_selection_calls_the_public_responses_api_with_its_own_account()
    {
        var settings = new SettingsSnapshot(new JsonObject(), ChatGptPlan.Backend, "gpt-6.2-sol", "", "", "", "");
        var selection = ProviderSelection.From(settings);

        Assert.Equal(ChatGptPlan.Alias, selection.Alias);
        Assert.Equal("openai_responses", selection.Protocol);
        Assert.Equal(new Uri("https://api.openai.com/v1/responses"), selection.CompletionUri);
        Assert.Equal(new Uri("https://api.openai.com/v1/models"), selection.ModelsUri);
        Assert.Equal(ChatGptPlan.RefreshAccount, selection.Account);
        Assert.True(selection.RequiresCredential);
        Assert.Equal(ChatGptPlan.RefreshAccount, ProviderSelection.CredentialAccountForAlias("chatgpt"));
    }

    [Fact]
    public async Task Concurrent_callers_share_one_refresh_and_the_rotated_token_is_stored()
    {
        var credentials = await SignedInAsync();
        var handler = new TokenHandler(_ => Json(HttpStatusCode.OK, Tokens("access-2", "refresh-2")), delay: TimeSpan.FromMilliseconds(100));
        using var session = new ChatGptPlanSession(credentials, new HttpClient(handler), new FixedClock(Now));

        var tokens = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => session.GetAccessTokenAsync(default)));

        Assert.All(tokens, token => Assert.Equal("access-2", token));
        Assert.Equal(1, handler.Calls);
        Assert.Equal("refresh-2", await credentials.GetAsync("Ru", ChatGptPlan.RefreshAccount, default));
        var form = handler.LastForm!;
        Assert.Equal("refresh_token", form["grant_type"]);
        Assert.Equal("oaiapp_1", form["client_id"]);
        Assert.Equal("refresh-1", form["refresh_token"]);
        Assert.Equal(ChatGptPlan.Resource, form["resource"]);
        Assert.False(form.ContainsKey("scope"));
    }

    [Fact]
    public async Task A_cached_token_is_reused_until_five_minutes_before_it_expires()
    {
        var credentials = await SignedInAsync();
        var clock = new FixedClock(Now);
        var handler = new TokenHandler(_ => Json(HttpStatusCode.OK, Tokens("access-" + clock.Ticks++, null)));
        using var session = new ChatGptPlanSession(credentials, new HttpClient(handler), clock);

        var first = await session.GetAccessTokenAsync(default);
        clock.Now = Now.AddMinutes(54);
        Assert.Equal(first, await session.GetAccessTokenAsync(default));
        clock.Now = Now.AddMinutes(56);
        Assert.NotEqual(first, await session.GetAccessTokenAsync(default));
        Assert.Equal(2, handler.Calls);
        // No rotation in the answer: the stored refresh token is kept.
        Assert.Equal("refresh-1", await credentials.GetAsync("Ru", ChatGptPlan.RefreshAccount, default));
    }

    [Fact]
    public async Task A_lost_sign_in_is_forgotten_and_named_but_the_registration_stays()
    {
        var credentials = await SignedInAsync();
        var handler = new TokenHandler(_ => Json(HttpStatusCode.BadRequest, new JsonObject { ["error"] = "refresh_token_reused" }));
        using var session = new ChatGptPlanSession(credentials, new HttpClient(handler), new FixedClock(Now));

        var error = await Assert.ThrowsAsync<ProviderCatalogException>(() => session.GetAccessTokenAsync(default));

        Assert.Equal(ChatGptPlan.SignInRequiredCode, error.Code);
        Assert.Null(await credentials.GetAsync("Ru", ChatGptPlan.RefreshAccount, default));
        Assert.False((await session.ReadAccountAsync(default)).SignedIn);
        var registration = JsonNode.Parse((await credentials.GetAsync("Ru", ChatGptPlan.RegistrationAccount, default))!)!;
        Assert.Equal("oaiapp_1", registration["client_id"]!.GetValue<string>());
        Assert.Equal("urn:uuid:host-1", registration["host_id"]!.GetValue<string>());
    }

    [Fact]
    public async Task An_unreachable_token_endpoint_is_a_bounded_code_and_keeps_the_sign_in()
    {
        var credentials = await SignedInAsync();
        var handler = new TokenHandler(_ => throw new HttpRequestException("offline"));
        using var session = new ChatGptPlanSession(credentials, new HttpClient(handler), new FixedClock(Now));

        var error = await Assert.ThrowsAsync<ProviderCatalogException>(() => session.GetAccessTokenAsync(default));

        Assert.Equal(ChatGptPlan.TokenUnavailableCode, error.Code);
        Assert.True((await session.ReadAccountAsync(default)).SignedIn);
    }

    [Fact]
    public async Task Signed_out_access_fails_closed_without_calling_the_provider()
    {
        var handler = new TokenHandler(_ => Json(HttpStatusCode.OK, Tokens("never", null)));
        using var session = new ChatGptPlanSession(new EphemeralTestCredentialStore(), new HttpClient(handler), new FixedClock(Now));

        var error = await Assert.ThrowsAsync<ProviderCatalogException>(() => session.GetAccessTokenAsync(default));

        Assert.Equal(ChatGptPlan.SignInRequiredCode, error.Code);
        Assert.Equal(0, handler.Calls);
        Assert.Equal(string.Empty, await session.ReadRevisionAsync(default));
    }

    [Fact]
    public async Task Browser_sign_in_registers_the_issued_client_and_stores_the_refresh_token()
    {
        var credentials = new EphemeralTestCredentialStore();
        string? nonce = null;
        var handler = new TokenHandler(form => Json(HttpStatusCode.OK, Tokens("access-1", "refresh-1",
            IdToken(form["client_id"], nonce!, Now.AddMinutes(10)))));
        using var session = new ChatGptPlanSession(credentials, new HttpClient(handler), new FixedClock(Now));

        var start = await session.StartSignInAsync(default);
        var query = Query(start.AuthorizeUri);
        nonce = query["nonce"];
        var redirect = new Uri(query["redirect_uri"]);
        Assert.Equal("127.0.0.1", redirect.Host);
        Assert.StartsWith("urn:uuid:", query["ext_agent_host_id"]);

        using var browser = new HttpClient();
        var wrongState = await browser.GetAsync(redirect + "?code=abc&state=forged&client_id=oaiapp_9");
        Assert.Equal(HttpStatusCode.BadRequest, wrongState.StatusCode);
        var answer = await browser.GetAsync(redirect + "?code=abc&client_id=oaiapp_9&state=" + Uri.EscapeDataString(query["state"]));
        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        Assert.Contains("Signed in to Ru", await answer.Content.ReadAsStringAsync());

        var status = await WaitForEndAsync(session, start.FlowId);
        Assert.Equal("signed_in", status.State);
        Assert.Equal("user@example.com", status.Email);
        Assert.Equal("authorization_code", handler.LastForm!["grant_type"]);
        Assert.Equal("oaiapp_9", handler.LastForm["client_id"]);
        Assert.Equal("abc", handler.LastForm["code"]);
        Assert.Equal(redirect.AbsoluteUri, handler.LastForm["redirect_uri"]);
        Assert.Equal("refresh-1", await credentials.GetAsync("Ru", ChatGptPlan.RefreshAccount, default));
        Assert.Equal("access-1", await session.GetAccessTokenAsync(default));
        Assert.Equal(1, handler.Calls);
        Assert.StartsWith("chatgpt:", await session.ReadRevisionAsync(default));
    }

    [Theory]
    [InlineData("exchange_refused", "chatgpt_sign_in_rejected", "invalid_grant")]
    [InlineData("exchange_unnamed", "chatgpt_token_unavailable", "http_403")]
    [InlineData("no_refresh", "chatgpt_tokens_incomplete", "no_refresh_token")]
    [InlineData("scope_in_callback", "chatgpt_plan_not_granted", null)]
    [InlineData("scope_in_tokens", "chatgpt_plan_not_granted", null)]
    public async Task A_failed_sign_in_names_its_cause_to_ru_and_to_the_browser(string scenario, string code, string? detail)
    {
        var credentials = new EphemeralTestCredentialStore();
        var handler = new TokenHandler(_ => scenario switch
        {
            "exchange_refused" => Json(HttpStatusCode.BadRequest, new JsonObject { ["error"] = "invalid_grant" }),
            "exchange_unnamed" => new HttpResponseMessage(HttpStatusCode.Forbidden) { Content = new StringContent("<html>blocked</html>") },
            "no_refresh" => Json(HttpStatusCode.OK, Tokens("access-1", null, "id")),
            _ => Json(HttpStatusCode.OK, WithScope(Tokens("access-1", "refresh-1", "id"), "openid email offline_access")),
        });
        using var session = new ChatGptPlanSession(credentials, new HttpClient(handler), new FixedClock(Now));
        var start = await session.StartSignInAsync(default);
        var query = Query(start.AuthorizeUri);
        var scope = scenario == "scope_in_callback" ? "&scope=openid+email+offline_access" : "&scope=" + Uri.EscapeDataString(ChatGptPlan.Scope);

        using var browser = new HttpClient();
        using var page = await browser.GetAsync(query["redirect_uri"] + "?code=abc&client_id=oaiapp_9" + scope
            + "&state=" + Uri.EscapeDataString(query["state"]));

        // The browser only hears back once the outcome is known, and never hears "signed in".
        var status = session.GetSignInStatus(start.FlowId)!;
        Assert.Equal("failed", status.State);
        Assert.Equal(code, status.Code);
        Assert.Equal(detail, status.Detail);
        Assert.Equal(HttpStatusCode.BadRequest, page.StatusCode);
        var body = await page.Content.ReadAsStringAsync();
        Assert.DoesNotContain("Signed in to Ru", body);
        // A refused code and a withheld plan scope both point a Free plan user at Plus or Pro.
        Assert.Equal(detail == "invalid_grant" || code == ChatGptPlan.PlanNotGrantedCode,
            body.Contains("Free plan", StringComparison.Ordinal));
        Assert.Equal(scenario == "scope_in_callback" ? 0 : 1, handler.Calls);
        Assert.Null(await credentials.GetAsync("Ru", ChatGptPlan.RefreshAccount, default));
        // The issued client id is kept, so the retry reauthorizes instead of registering again.
        var retry = await session.StartSignInAsync(default);
        session.CancelSignIn(retry.FlowId);
        Assert.Equal("oaiapp_9", Query(retry.AuthorizeUri)["client_id"]);
    }

    private static JsonObject WithScope(JsonObject tokens, string scope)
    {
        tokens["scope"] = scope;
        return tokens;
    }

    [Fact]
    public async Task A_denied_sign_in_ends_named_and_stores_nothing()
    {
        var credentials = new EphemeralTestCredentialStore();
        var handler = new TokenHandler(_ => Json(HttpStatusCode.OK, Tokens("x", "y")));
        using var session = new ChatGptPlanSession(credentials, new HttpClient(handler), new FixedClock(Now));
        var start = await session.StartSignInAsync(default);
        var query = Query(start.AuthorizeUri);

        using var browser = new HttpClient();
        await browser.GetAsync(query["redirect_uri"] + "?error=access_denied&state=" + Uri.EscapeDataString(query["state"]));

        var status = await WaitForEndAsync(session, start.FlowId);
        Assert.Equal("failed", status.State);
        Assert.Equal("chatgpt_sign_in_denied", status.Code);
        Assert.Equal(0, handler.Calls);
        Assert.Null(await credentials.GetAsync("Ru", ChatGptPlan.RefreshAccount, default));
    }

    [Fact]
    public async Task Removing_the_provider_signs_out_and_says_when_revocation_is_unconfirmed()
    {
        var credentials = await SignedInAsync();
        var handler = new TokenHandler(_ => Json(HttpStatusCode.OK, Tokens("a", null)), discoveryFails: true);
        using var session = new ChatGptPlanSession(credentials, new HttpClient(handler), new FixedClock(Now));
        var store = new InMemorySettings();
        var transition = new SettingsTransitionService(store, credentials, chatGptPlan: session);

        var result = await transition.RemoveProviderAsync("chatgpt", default);

        Assert.True(result.Success);
        Assert.Equal("chatgpt_revocation_unconfirmed", result.Code);
        Assert.Null(await credentials.GetAsync("Ru", ChatGptPlan.RefreshAccount, default));
        Assert.False((await session.ReadAccountAsync(default)).SignedIn);
    }

    [Fact]
    public async Task A_refused_client_id_is_dropped_so_the_next_sign_in_registers_anew()
    {
        var credentials = await SignedInAsync();
        var handler = new TokenHandler(_ => Json(HttpStatusCode.Unauthorized, new JsonObject { ["error"] = "invalid_client" }));
        using var session = new ChatGptPlanSession(credentials, new HttpClient(handler), new FixedClock(Now));

        var error = await Assert.ThrowsAsync<ProviderCatalogException>(() => session.GetAccessTokenAsync(default));

        Assert.Equal(ChatGptPlan.ClientInvalidCode, error.Code);
        Assert.False((await session.ReadAccountAsync(default)).SignedIn);
        var start = await session.StartSignInAsync(default);
        session.CancelSignIn(start.FlowId);
        var query = Query(start.AuthorizeUri);
        Assert.Equal(ChatGptPlan.DynamicClientId, query["client_id"]);
        Assert.Equal("urn:uuid:host-1", query["ext_agent_host_id"]);
    }

    [Fact]
    public async Task Choosing_the_plan_in_settings_keeps_it_as_its_own_backend()
    {
        var root = NewRoot();
        try
        {
            var paths = DataPaths.Resolve(root, root, root, root);
            var settings = new SettingsStore(paths);
            var credentials = await SignedInAsync();
            using (var host = new BackendWebApplicationFactory(dataPaths: paths, credentialStore: credentials, settingsStore: settings))
            using (var client = host.CreateAuthenticatedClient())
            {
                using var saved = await client.PostAsJsonAsync("/settings", new { backend_choice = "chatgpt", model = "gpt-plan" });
                Assert.True(saved.IsSuccessStatusCode, await saved.Content.ReadAsStringAsync());
                var read = await client.GetFromJsonAsync<JsonElement>("/settings");
                Assert.True(read.GetProperty("has_chatgpt_plan").GetBoolean());
                Assert.Equal("user@example.com", read.GetProperty("chatgpt_plan_email").GetString());
            }

            var stored = await settings.ReadAsync(default);
            Assert.Equal(ChatGptPlan.Backend, stored.Backend);
            Assert.Equal("gpt-plan", stored.Model);
        }
        finally
        {
            DeleteRoot(root);
        }
    }

    [Fact]
    public async Task A_pinned_plan_run_sends_a_current_token_under_the_same_pin()
    {
        var root = NewRoot();
        try
        {
            var settings = new SettingsStore(DataPaths.Resolve(root, root, root, root));
            await settings.SaveAsync((await settings.ReadAsync(default)) with { Backend = ChatGptPlan.Backend, Model = "gpt-plan" }, default);
            await using var harness = await BackendHarnessTestFixture.CreateAsync();
            var run = await harness.SeedRunAsync();
            var credentials = await SignedInAsync();
            var clock = new FixedClock(Now);
            var tokens = new TokenHandler(_ =>
            {
                clock.Ticks++;
                return Json(HttpStatusCode.OK, Tokens("access-" + clock.Ticks, "refresh-" + (clock.Ticks + 1)));
            });
            using var session = new ChatGptPlanSession(credentials, new HttpClient(tokens), clock);
            var catalog = new ProviderCatalogService(new HttpClient(new PlanCatalogHandler()), credentials, TimeProvider.System,
                chatGptPlan: session);
            await using var factory = new AgentProviderSnapshotFactory(settings, credentials, catalog,
                new SqliteAgentRunProviderSelectionStore(harness.Options), (_, _) => Task.FromResult(false), chatGptPlan: session);

            var first = await factory.GetAsync(run.Run.RunId, default);
            clock.Now = Now.AddMinutes(56);
            var second = await factory.GetAsync(run.Run.RunId, default);

            Assert.Equal(ChatGptPlan.Backend, first.Backend);
            Assert.Equal("https://api.openai.com/v1/responses", first.Endpoint.AbsoluteUri);
            Assert.Equal("gpt-plan", first.Model);
            Assert.Equal("access-1", first.Credential);
            Assert.Equal("access-2", second.Credential);
            Assert.Equal(first.Endpoint, second.Endpoint);
            Assert.Equal(first.Model, second.Model);
            Assert.Equal(first.RequestOptions?.ToJsonString(), second.RequestOptions?.ToJsonString());
            Assert.Equal("refresh-3", await credentials.GetAsync("Ru", ChatGptPlan.RefreshAccount, default));
        }
        finally
        {
            DeleteRoot(root);
        }
    }

    [Fact]
    public async Task A_signed_out_plan_fails_its_run_and_names_its_catalog_error()
    {
        var root = NewRoot();
        try
        {
            var settings = new SettingsStore(DataPaths.Resolve(root, root, root, root));
            await settings.SaveAsync((await settings.ReadAsync(default)) with { Backend = ChatGptPlan.Backend, Model = "gpt-plan" }, default);
            await using var harness = await BackendHarnessTestFixture.CreateAsync();
            var run = await harness.SeedRunAsync();
            var credentials = await SignedInAsync();
            var tokens = new TokenHandler(_ => Json(HttpStatusCode.BadRequest, new JsonObject { ["error"] = "invalid_grant" }));
            using var session = new ChatGptPlanSession(credentials, new HttpClient(tokens), new FixedClock(Now));
            var catalog = new ProviderCatalogService(new HttpClient(new PlanCatalogHandler()), credentials, TimeProvider.System,
                chatGptPlan: session);
            await using var factory = new AgentProviderSnapshotFactory(settings, credentials, catalog,
                new SqliteAgentRunProviderSelectionStore(harness.Options), (_, _) => Task.FromResult(false), chatGptPlan: session);

            var listed = await catalog.GetAsync(await settings.ReadAsync(default), refresh: false, default);
            Assert.Equal("error", listed.Status);
            Assert.Equal(ChatGptPlan.SignInRequiredCode, listed.ErrorCode);
            var error = await Assert.ThrowsAsync<ProviderCatalogException>(() => factory.GetAsync(run.Run.RunId, default));
            Assert.NotEqual("provider_configuration_changed", error.Code);
            Assert.False((await session.ReadAccountAsync(default)).SignedIn);
        }
        finally
        {
            DeleteRoot(root);
        }
    }

    private static string NewRoot() => Path.Combine(Path.GetTempPath(), "ru-chatgpt-plan-" + Guid.NewGuid().ToString("N"));

    private static void DeleteRoot(string root)
    {
        SqliteTestPools.ClearHarnessDatabase(DataPaths.Resolve(root, root, root, root).AgentHarnessDatabase);
        if (Directory.Exists(root)) Directory.Delete(root, true);
    }

    private sealed class PlanCatalogHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal("https://api.openai.com/v1/models", request.RequestUri!.GetLeftPart(UriPartial.Path));
            Assert.Equal("Bearer", request.Headers.Authorization?.Scheme);
            return Task.FromResult(Json(HttpStatusCode.OK, new JsonObject
            {
                ["models"] = new JsonArray(new JsonObject
                {
                    ["slug"] = "gpt-plan",
                    ["visibility"] = "list",
                    ["context_window"] = 272000,
                }),
            }));
        }
    }

    private static async Task<ChatGptSignInStatus> WaitForEndAsync(ChatGptPlanSession session, string flowId)
    {
        for (var attempt = 0; attempt < 200; attempt++)
        {
            var status = session.GetSignInStatus(flowId)!;
            if (status.State != "pending") return status;
            await Task.Delay(25);
        }

        throw new TimeoutException("The sign-in did not finish.");
    }

    private static async Task<EphemeralTestCredentialStore> SignedInAsync()
    {
        var credentials = new EphemeralTestCredentialStore();
        await credentials.SetAsync("Ru", ChatGptPlan.RefreshAccount, "refresh-1", default);
        await credentials.SetAsync("Ru", ChatGptPlan.RegistrationAccount,
            """{"host_id":"urn:uuid:host-1","client_id":"oaiapp_1","sign_in_id":"abc","email":"user@example.com"}""", default);
        return credentials;
    }

    private static Dictionary<string, string> Query(Uri uri) =>
        uri.Query.TrimStart('?').Split('&').Select(pair => pair.Split('=', 2))
            .ToDictionary(pair => Uri.UnescapeDataString(pair[0]), pair => Uri.UnescapeDataString(pair[1]));

    private static string IdToken(string audience, string nonce, DateTimeOffset expires)
    {
        static string Part(JsonObject value) => Convert.ToBase64String(Encoding.UTF8.GetBytes(value.ToJsonString()))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
        return Part(new JsonObject { ["alg"] = "RS256" }) + "." + Part(new JsonObject
        {
            ["iss"] = "https://auth.openai.com",
            ["aud"] = audience,
            ["sub"] = "user-1",
            ["email"] = "user@example.com",
            ["nonce"] = nonce,
            ["exp"] = expires.ToUnixTimeSeconds(),
        }) + ".signature";
    }

    private static JsonObject Tokens(string access, string? refresh, string? idToken = null)
    {
        var value = new JsonObject { ["access_token"] = access, ["token_type"] = "Bearer", ["expires_in"] = 3600 };
        if (refresh is not null) value["refresh_token"] = refresh;
        if (idToken is not null) value["id_token"] = idToken;
        return value;
    }

    private static HttpResponseMessage Json(HttpStatusCode status, JsonObject body) =>
        new(status) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };

    private sealed class TokenHandler(
        Func<Dictionary<string, string>, HttpResponseMessage> answer,
        TimeSpan? delay = null,
        bool discoveryFails = false) : HttpMessageHandler
    {
        private int _calls;
        public int Calls => Volatile.Read(ref _calls);
        public Dictionary<string, string>? LastForm { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri == ChatGptPlan.DiscoveryUri)
                return discoveryFails ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) : Json(HttpStatusCode.OK, new JsonObject());
            Assert.Equal(ChatGptPlan.TokenUri, request.RequestUri);
            Assert.Equal("application/x-www-form-urlencoded", request.Content!.Headers.ContentType!.MediaType);
            var form = (await request.Content.ReadAsStringAsync(cancellationToken)).Split('&')
                .Select(pair => pair.Split('=', 2))
                .ToDictionary(pair => Uri.UnescapeDataString(pair[0]), pair => Uri.UnescapeDataString(pair[1].Replace('+', ' ')));
            Interlocked.Increment(ref _calls);
            LastForm = form;
            if (delay is { } wait) await Task.Delay(wait, cancellationToken);
            return answer(form);
        }
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public int Ticks { get; set; }
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class InMemorySettings : ISettingsStore
    {
        private SettingsSnapshot _value = new(new JsonObject(), ChatGptPlan.Backend, "gpt-6.2-sol", "", "", "", "");
        public Task<SettingsSnapshot> ReadAsync(CancellationToken cancellationToken) => Task.FromResult(_value);
        public Task SaveAsync(SettingsSnapshot snapshot, CancellationToken cancellationToken)
        {
            _value = snapshot;
            return Task.CompletedTask;
        }
    }
}
