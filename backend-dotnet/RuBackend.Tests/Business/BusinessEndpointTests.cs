using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using RuBackend.Business;
using RuBackend.Business.Sessions;
using RuBackend.Business.Settings;
using RuBackend.Conversation;
using RuBackend.Tests.Fakes;
using Xunit;

namespace RuBackend.Tests.Business;

public sealed partial class BusinessEndpointTests
{
    [Fact]
    public async Task Session_create_accepts_optional_source_and_lists_it_durably()
    {
        using var data = TemporaryBusinessData.Create();
        using var factory = CreateAspNetFactory(data.Paths);
        using var client = factory.CreateAuthenticatedClient();
        foreach (var source in new string?[] { null, "gui", "cli" })
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/sessions/new");
            if (source is not null) request.Headers.Add("X-Ru-Client-Source", source);
            using var response = await client.SendAsync(request);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var id = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("session_id").GetString();
            using var listing = await client.GetAsync("/sessions");
            var row = (await listing.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("sessions")
                .EnumerateArray().Single(row => row.GetProperty("id").GetString() == id);
            Assert.Equal(source, row.GetProperty("client_source").GetString());
        }
        using var exportSession = await client.PostAsync("/sessions/new", null);
        var exportId = (await exportSession.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("session_id").GetString()!;
        var store = factory.Services.GetRequiredService<ISessionStore>();
        Assert.NotNull(await store.GetAsync(exportId, CancellationToken.None));
        using var invalid = new HttpRequestMessage(HttpMethod.Post, "/sessions/new");
        invalid.Headers.Add("X-Ru-Client-Source", "unknown");
        using var denied = await client.SendAsync(invalid);
        Assert.Equal(HttpStatusCode.BadRequest, denied.StatusCode);
        using var final = await client.GetAsync("/sessions");
        Assert.Equal(4, (await final.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("sessions").GetArrayLength());
    }

    [Fact]
    public async Task GetSettings_returns_aliases_and_only_credential_presence()
    {
        using var data = TemporaryBusinessData.Create();
        await File.WriteAllTextAsync(
            data.Paths.SettingsFile,
            "{\"backend\":\"openai\",\"openai_model\":\"gpt-4o\",\"max_tokens\":128,\"allow_web_search\":false}");
        var credentials = new FakeCredentialStore();
        credentials.Seed("Ru", "openai_api_key", "private-openai-key");
        using var factory = CreateAspNetFactory(data.Paths, credentials: credentials);
        using var client = factory.CreateAuthenticatedClient();

        using var response = await client.GetAsync("/settings");
        var payload = await response.Content.ReadFromJsonAsync<JsonElement>();
        var raw = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("ok", payload.GetProperty("status").GetString());
        Assert.Equal("OpenAI", payload.GetProperty("backend").GetString());
        Assert.Equal("openai", payload.GetProperty("backend_choice").GetString());
        Assert.DoesNotContain("max_tokens", raw, StringComparison.Ordinal);
        Assert.DoesNotContain("max_new_tokens", raw, StringComparison.Ordinal);
        Assert.DoesNotContain("temperature", raw, StringComparison.Ordinal);
        Assert.DoesNotContain("top_k", raw, StringComparison.Ordinal);
        Assert.DoesNotContain("allow_web_search", raw, StringComparison.Ordinal);
        Assert.DoesNotContain("allow_online_search", raw, StringComparison.Ordinal);
        Assert.True(payload.GetProperty("has_openai_api_key").GetBoolean());
        Assert.Equal(string.Empty, payload.GetProperty("openai_api_key").GetString());
        Assert.DoesNotContain("private-openai-key", raw, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_search_provider_is_saved_with_its_own_key_and_only_its_presence_is_read_back()
    {
        using var data = TemporaryBusinessData.Create();
        await File.WriteAllTextAsync(data.Paths.SettingsFile, "{\"backend\":\"openai\",\"openai_model\":\"gpt-4o\"}");
        var credentials = new FakeCredentialStore();
        using var factory = CreateAspNetFactory(data.Paths, credentials: credentials);
        using var client = factory.CreateAuthenticatedClient();

        // A provider without a key would fail every search, so the save is refused.
        using var keyless = await client.PostAsJsonAsync("/settings", new { web_search_provider = "brave" });
        Assert.Contains("web_search_key_required", await keyless.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        // A key must name its provider, so it cannot land under another service's account.
        using var orphan = await client.PostAsJsonAsync("/settings", new { web_search_api_key = "private-search-key" });
        Assert.NotEqual("success", (string?)JsonNode.Parse(await orphan.Content.ReadAsStringAsync())!["status"]);

        using var saved = await client.PostAsJsonAsync("/settings",
            new { web_search_provider = "brave", web_search_api_key = "private-search-key" });
        Assert.Equal("success", (string?)JsonNode.Parse(await saved.Content.ReadAsStringAsync())!["status"]);

        using var settings = await client.GetAsync("/settings");
        var raw = await settings.Content.ReadAsStringAsync();
        var body = JsonNode.Parse(raw)!;
        Assert.Equal("brave", (string?)body["web_search_provider"]);
        Assert.Equal("brave", (string?)Assert.Single(body["web_search_keys"]!.AsArray()));
        Assert.DoesNotContain("private-search-key", raw, StringComparison.Ordinal);

        // Back to the free engines; the key stays in the vault for a later switch back.
        using var cleared = await client.PostAsJsonAsync("/settings", new JsonObject { ["web_search_provider"] = null });
        Assert.Equal("success", (string?)JsonNode.Parse(await cleared.Content.ReadAsStringAsync())!["status"]);
        var after = JsonNode.Parse(await (await client.GetAsync("/settings")).Content.ReadAsStringAsync())!;
        Assert.Null(after["web_search_provider"]);
        Assert.Single(after["web_search_keys"]!.AsArray());
    }

    [Fact]
    public async Task The_auto_compaction_trigger_is_set_read_back_kept_by_other_saves_and_cleared()
    {
        using var data = TemporaryBusinessData.Create();
        await File.WriteAllTextAsync(data.Paths.SettingsFile, "{\"backend\":\"openai\",\"openai_model\":\"gpt-4o\"}");
        using var factory = CreateAspNetFactory(data.Paths, credentials: new FakeCredentialStore());
        using var client = factory.CreateAuthenticatedClient();
        async Task<JsonNode> ReadAsync() =>
            JsonNode.Parse(await (await client.GetAsync("/settings")).Content.ReadAsStringAsync())!;
        async Task<string?> SaveAsync(JsonObject payload) =>
            (string?)JsonNode.Parse(await (await client.PostAsJsonAsync("/settings", payload)).Content.ReadAsStringAsync())!["status"];

        var initial = await ReadAsync();
        Assert.True(initial.AsObject().ContainsKey("compaction_trigger_tokens"));
        Assert.Null(initial["compaction_trigger_tokens"]);

        Assert.Equal("success", await SaveAsync(new JsonObject { ["compaction_trigger_tokens"] = 400_000 }));
        Assert.Equal(400_000, (long?)(await ReadAsync())["compaction_trigger_tokens"]);

        // A save that does not name the field keeps it.
        Assert.Equal("success", await SaveAsync(new JsonObject { ["openai_model"] = "gpt-4.1" }));
        Assert.Equal(400_000, (long?)(await ReadAsync())["compaction_trigger_tokens"]);

        // Out-of-range, fractional and non-numeric values are refused, not replaced by a default.
        foreach (var invalid in new JsonNode?[] { 31_999, 100_000_001, 400_000.5, "400000", true })
        {
            Assert.NotEqual("success", await SaveAsync(new JsonObject { ["compaction_trigger_tokens"] = invalid }));
            Assert.Equal(400_000, (long?)(await ReadAsync())["compaction_trigger_tokens"]);
        }

        Assert.Equal("success", await SaveAsync(new JsonObject { ["compaction_trigger_tokens"] = null }));
        Assert.Null((await ReadAsync())["compaction_trigger_tokens"]);
    }

    [Fact]
    public async Task The_subagent_compaction_trigger_is_saved_and_cleared_on_its_own()
    {
        using var data = TemporaryBusinessData.Create();
        await File.WriteAllTextAsync(data.Paths.SettingsFile, "{\"backend\":\"openai\",\"openai_model\":\"gpt-4o\"}");
        using var factory = CreateAspNetFactory(data.Paths, credentials: new FakeCredentialStore());
        using var client = factory.CreateAuthenticatedClient();
        async Task<JsonNode> ReadAsync() =>
            JsonNode.Parse(await (await client.GetAsync("/settings")).Content.ReadAsStringAsync())!;
        async Task<string?> SaveAsync(JsonObject payload) =>
            (string?)JsonNode.Parse(await (await client.PostAsJsonAsync("/settings", payload)).Content.ReadAsStringAsync())!["status"];

        var initial = await ReadAsync();
        Assert.True(initial.AsObject().ContainsKey("subagent_compaction_trigger_tokens"));
        Assert.Null(initial["subagent_compaction_trigger_tokens"]);

        Assert.Equal("success", await SaveAsync(new JsonObject { ["compaction_trigger_tokens"] = 400_000 }));
        Assert.Equal("success", await SaveAsync(new JsonObject { ["subagent_compaction_trigger_tokens"] = 120_000 }));
        var both = await ReadAsync();
        Assert.Equal(400_000, (long?)both["compaction_trigger_tokens"]);
        Assert.Equal(120_000, (long?)both["subagent_compaction_trigger_tokens"]);

        Assert.NotEqual("success", await SaveAsync(new JsonObject { ["subagent_compaction_trigger_tokens"] = 31_999 }));
        Assert.Equal(120_000, (long?)(await ReadAsync())["subagent_compaction_trigger_tokens"]);

        Assert.Equal("success", await SaveAsync(new JsonObject { ["subagent_compaction_trigger_tokens"] = null }));
        var cleared = await ReadAsync();
        Assert.Null(cleared["subagent_compaction_trigger_tokens"]);
        Assert.Equal(400_000, (long?)cleared["compaction_trigger_tokens"]);
    }

    [Fact]
    public async Task PostSettingsProviderRemove_deletes_only_the_named_provider_credential()
    {
        using var data = TemporaryBusinessData.Create();
        await File.WriteAllTextAsync(
            data.Paths.SettingsFile,
            "{\"backend\":\"openai\",\"openai_model\":\"gpt-4o\"}");
        var credentials = new FakeCredentialStore();
        credentials.Seed("Ru", "openai_api_key", "private-openai-key");
        credentials.Seed("Ru", "custom_api_key", "private-custom-key");
        using var factory = CreateAspNetFactory(data.Paths, credentials: credentials);
        using var client = factory.CreateAuthenticatedClient();

        using var response = await client.PostAsJsonAsync(
            "/settings/provider/remove",
            new { backend_choice = "openai" });
        var payload = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("success", payload.GetProperty("status").GetString());

        using var settings = await client.GetAsync("/settings");
        var raw = await settings.Content.ReadAsStringAsync();
        var body = JsonNode.Parse(raw)!;
        Assert.False(body["has_openai_api_key"]!.GetValue<bool>());
        Assert.True(body["has_custom_api_key"]!.GetValue<bool>());
        Assert.DoesNotContain("private-openai-key", raw, StringComparison.Ordinal);
        Assert.DoesNotContain("private-custom-key", raw, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PostSettingsProviderRemove_is_idempotent_and_rejects_unknown_alias()
    {
        using var data = TemporaryBusinessData.Create();
        await File.WriteAllTextAsync(
            data.Paths.SettingsFile,
            "{\"backend\":\"openai\",\"openai_model\":\"gpt-4o\"}");
        var credentials = new FakeCredentialStore();
        credentials.Seed("Ru", "openai_api_key", "private-openai-key");
        using var factory = CreateAspNetFactory(data.Paths, credentials: credentials);
        using var client = factory.CreateAuthenticatedClient();

        using var unknown = await client.PostAsJsonAsync(
            "/settings/provider/remove",
            new { backend_choice = "banana" });
        Assert.Equal(
            "error",
            (await unknown.Content.ReadFromJsonAsync<JsonElement>())
                .GetProperty("status").GetString());

        for (var attempt = 0; attempt < 2; attempt++)
        {
            using var removed = await client.PostAsJsonAsync(
                "/settings/provider/remove",
                new { backend_choice = "openai" });
            Assert.Equal(
                "success",
                (await removed.Content.ReadFromJsonAsync<JsonElement>())
                    .GetProperty("status").GetString());
        }
    }

    [Fact]
    public async Task GetSettings_unknown_persisted_backend_never_reports_opencode()
    {
        using var data = TemporaryBusinessData.Create();
        await File.WriteAllTextAsync(data.Paths.SettingsFile, "{\"backend\":\"future-provider\"}");
        using var factory = CreateAspNetFactory(data.Paths);
        using var client = factory.CreateAuthenticatedClient();

        using var response = await client.GetAsync("/settings");
        var payload = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(string.Empty, payload.GetProperty("backend").GetString());
        Assert.Equal(string.Empty, payload.GetProperty("backend_choice").GetString());
    }

    [Fact]
    public async Task PostSettings_persists_without_secrets()
    {
        using var data = TemporaryBusinessData.Create();
        var credentials = new FakeCredentialStore();
        using var factory = CreateAspNetFactory(
            data.Paths,
            credentials: credentials);
        using var client = factory.CreateAuthenticatedClient();

        using var response = await client.PostAsJsonAsync(
            "/settings",
            new
            {
                backend_choice = "openai",
                openai_model = "gpt-4o",
                openai_api_key = "new-private-key",
                max_new_tokens = 192,
                allow_online_search = false,
            });
        var payload = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("success", payload.GetProperty("status").GetString());
        Assert.Equal(
            "new-private-key",
            await credentials.GetAsync("Ru", "openai_api_key", CancellationToken.None));
        var persisted = await BusinessSqliteTestData.ReadSettingsAsync(data.Paths);
        Assert.Contains("gpt-4o", persisted, StringComparison.Ordinal);
        Assert.DoesNotContain("new-private-key", persisted, StringComparison.Ordinal);
        Assert.DoesNotContain("api_key", persisted, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("max_tokens", persisted, StringComparison.Ordinal);
        Assert.DoesNotContain("max_new_tokens", persisted, StringComparison.Ordinal);
        Assert.DoesNotContain("temperature", persisted, StringComparison.Ordinal);
        Assert.DoesNotContain("top_k", persisted, StringComparison.Ordinal);
        Assert.DoesNotContain("allow_web_search", persisted, StringComparison.Ordinal);
        Assert.DoesNotContain("allow_online_search", persisted, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PostSettings_stores_secret_byte_exact_without_trimming()
    {
        using var data = TemporaryBusinessData.Create();
        var credentials = new FakeCredentialStore();
        using var factory = CreateAspNetFactory(
            data.Paths,
            credentials: credentials);
        using var client = factory.CreateAuthenticatedClient();

        using var response = await client.PostAsJsonAsync(
            "/settings",
            new
            {
                backend_choice = "openai",
                openai_model = "gpt-4o",
                openai_api_key = "  padded-private-key  ",
                max_new_tokens = 192,
                allow_online_search = false,
            });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(
            "  padded-private-key  ",
            await credentials.GetAsync("Ru", "openai_api_key", CancellationToken.None));
    }

    [Fact]
    public async Task PostSettings_with_gguf_payload_migrates_to_models_dev()
    {
        using var data = TemporaryBusinessData.Create();
        using var factory = CreateAspNetFactory(data.Paths);
        using var client = factory.CreateAuthenticatedClient();

        using var response = await client.PostAsJsonAsync(
            "/settings",
            new
            {
                backend_choice = "gguf",
                model = "LFM2.5-2.6B-Q4_K_M.gguf",
            });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var persisted = JsonNode.Parse(await BusinessSqliteTestData.ReadSettingsAsync(data.Paths))!.AsObject();
        Assert.Equal("models.dev:opencode", persisted["backend"]!.GetValue<string>());
    }

    [Fact]
    public async Task PostSettings_saves_custom_backend_with_model_and_url()
    {
        using var data = TemporaryBusinessData.Create();
        var credentials = new FakeCredentialStore();
        using var factory = CreateAspNetFactory(
            data.Paths,
            credentials: credentials);
        using var client = factory.CreateAuthenticatedClient();

        using var response = await client.PostAsJsonAsync(
            "/settings",
            new
            {
                backend_choice = "custom",
                custom_model = "my-model",
                custom_url = "http://127.0.0.1:9000/v1",
            });
        var payload = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("success", payload.GetProperty("status").GetString());
        var persisted = JsonNode.Parse(await BusinessSqliteTestData.ReadSettingsAsync(data.Paths))!.AsObject();
        Assert.Equal("Custom OpenAI", persisted["backend"]!.GetValue<string>());
        Assert.Equal("my-model", persisted["custom_model"]!.GetValue<string>());
        Assert.Equal("http://127.0.0.1:9000/v1", persisted["custom_url"]!.GetValue<string>());
    }

    [Fact]
    public async Task PostSettings_persists_cloudflare_account_id_as_plain_text()
    {
        using var data = TemporaryBusinessData.Create();
        var credentials = new FakeCredentialStore();
        using var factory = CreateAspNetFactory(
            data.Paths,
            credentials: credentials);
        using var client = factory.CreateAuthenticatedClient();

        using var response = await client.PostAsJsonAsync(
            "/settings",
            new
            {
                backend_choice = "models.dev:cloudflare-workers-ai",
                cloudflare_account_id = "abc123",
            });
        var payload = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("success", payload.GetProperty("status").GetString());
        var persisted = JsonNode.Parse(await BusinessSqliteTestData.ReadSettingsAsync(data.Paths))!.AsObject();
        Assert.Equal("abc123", persisted["cloudflare_account_id"]!.GetValue<string>());

        var settings = JsonNode.Parse(await client.GetStringAsync("/settings"))!;
        Assert.Equal("abc123", settings["cloudflare_account_id"]!.GetValue<string>());
    }

    [Fact]
    public async Task PostSettings_custom_backend_stores_key_as_credential_and_never_in_file()
    {
        using var data = TemporaryBusinessData.Create();
        var credentials = new FakeCredentialStore();
        using var factory = CreateAspNetFactory(
            data.Paths,
            credentials: credentials);
        using var client = factory.CreateAuthenticatedClient();

        using var response = await client.PostAsJsonAsync(
            "/settings",
            new
            {
                backend_choice = "custom",
                custom_model = "my-model",
                custom_url = "http://localhost:9000/v1",
                custom_api_key = "private-custom-key",
            });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(
            "private-custom-key",
            await credentials.GetAsync("Ru", "custom_api_key", CancellationToken.None));
        var persisted = await BusinessSqliteTestData.ReadSettingsAsync(data.Paths);
        Assert.DoesNotContain("private-custom-key", persisted, StringComparison.Ordinal);
        Assert.DoesNotContain("custom_api_key", persisted, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task GetSettings_returns_the_new_backend_fields_and_custom_key_presence()
    {
        using var data = TemporaryBusinessData.Create();
        await File.WriteAllTextAsync(
            data.Paths.SettingsFile,
            "{\"backend\":\"custom\",\"custom_model\":\"my-model\",\"custom_url\":\"http://localhost:9000/v1\"}");
        var credentials = new FakeCredentialStore();
        credentials.Seed("Ru", "custom_api_key", "private-custom-key");
        using var factory = CreateAspNetFactory(data.Paths, credentials: credentials);
        using var client = factory.CreateAuthenticatedClient();

        using var response = await client.GetAsync("/settings");
        var payload = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("custom", payload.GetProperty("backend_choice").GetString());
        Assert.Equal("my-model", payload.GetProperty("custom_model").GetString());
        Assert.Equal("http://localhost:9000/v1", payload.GetProperty("custom_url").GetString());
        Assert.True(payload.GetProperty("has_custom_api_key").GetBoolean());
        Assert.Equal(string.Empty, payload.GetProperty("custom_api_key").GetString());
    }

    [Fact]
    public async Task PostSettings_without_a_url_preserves_the_hand_edited_backend_url()
    {
        using var data = TemporaryBusinessData.Create();
        await File.WriteAllTextAsync(
            data.Paths.SettingsFile,
            "{\"backend\":\"custom\",\"custom_model\":\"my-model\",\"custom_url\":\"http://10.0.0.5:9000/v1\"}");
        using var factory = CreateAspNetFactory(data.Paths);
        using var client = factory.CreateAuthenticatedClient();

        using var response = await client.PostAsJsonAsync(
            "/settings",
            new
            {
                backend_choice = "custom",
                custom_model = "my-model",
            });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var persisted = JsonNode.Parse(await BusinessSqliteTestData.ReadSettingsAsync(data.Paths))!.AsObject();
        Assert.Equal("http://10.0.0.5:9000/v1", persisted["custom_url"]!.GetValue<string>());
    }

    [Fact]
    public async Task Computer_use_is_always_on_so_a_saved_opt_in_is_dropped_and_a_new_one_is_refused()
    {
        using var data = TemporaryBusinessData.Create();
        await File.WriteAllTextAsync(data.Paths.SettingsFile, "{\"backend\":\"openai\",\"openai_model\":\"gpt-4o\",\"computer_use_enabled\":false}");
        using var factory = CreateAspNetFactory(data.Paths);
        using var client = factory.CreateAuthenticatedClient();

        using (var before = await client.GetAsync("/settings"))
            Assert.False((await before.Content.ReadFromJsonAsync<JsonObject>())!.ContainsKey("computer_use_enabled"));

        using (var rejected = await client.PostAsJsonAsync("/settings", new { computer_use_enabled = true }))
            Assert.Equal("error", (await rejected.Content.ReadFromJsonAsync<JsonObject>())!["status"]!.GetValue<string>());

        using (var saved = await client.PostAsJsonAsync("/settings", new { openai_model = "gpt-4o-mini" }))
            Assert.Equal("success", (await saved.Content.ReadFromJsonAsync<JsonObject>())!["status"]!.GetValue<string>());
        var persisted = JsonNode.Parse(await BusinessSqliteTestData.ReadSettingsAsync(data.Paths))!.AsObject();
        Assert.False(persisted.ContainsKey("computer_use_enabled"));
        Assert.Equal("gpt-4o-mini", persisted["openai_model"]!.GetValue<string>());
    }

    [Fact]
    public async Task Advisor_belongs_to_each_session_and_starts_off()
    {
        using var data = TemporaryBusinessData.Create();
        // A global advisor an older build saved is no longer read, shown or kept.
        await File.WriteAllTextAsync(data.Paths.SettingsFile,
            "{\"backend\":\"openai\",\"openai_model\":\"gpt-4o\",\"advisor_backend\":\"Anthropic\",\"advisor_model\":\"claude-opus-5-5\"}");
        using var factory = CreateAspNetFactory(data.Paths);
        using var client = factory.CreateAuthenticatedClient();

        using (var settings = await client.GetAsync("/settings"))
        {
            var body = (await settings.Content.ReadFromJsonAsync<JsonObject>())!;
            Assert.False(body.ContainsKey("advisor_backend"));
            Assert.False(body.ContainsKey("advisor_model"));
        }

        using (var refused = await client.PostAsJsonAsync("/settings", new { advisor_backend = "anthropic", advisor_model = "claude-opus-5-5" }))
            Assert.Equal("error", (await refused.Content.ReadFromJsonAsync<JsonObject>())!["status"]!.GetValue<string>());

        const string first = "0123456789abcdef0123456789abcdef";
        const string second = "fedcba9876543210fedcba9876543210";
        using (var fresh = await client.GetAsync($"/agent/v1/sessions/{first}/advisor"))
        {
            var body = (await fresh.Content.ReadFromJsonAsync<JsonObject>())!;
            Assert.Equal(first, body["session_id"]!.GetValue<string>());
            Assert.Null(body["advisor_model"]);
        }

        using (var saved = await client.PutAsJsonAsync($"/agent/v1/sessions/{first}/advisor",
            new { advisor_backend = "anthropic", advisor_model = " claude-opus-5-5 " }))
        {
            Assert.True(saved.IsSuccessStatusCode);
            var body = (await saved.Content.ReadFromJsonAsync<JsonObject>())!;
            Assert.Equal("Anthropic", body["advisor_backend"]!.GetValue<string>());
            Assert.Equal("claude-opus-5-5", body["advisor_model"]!.GetValue<string>());
        }

        using (var other = await client.GetAsync($"/agent/v1/sessions/{second}/advisor"))
            Assert.Null((await other.Content.ReadFromJsonAsync<JsonObject>())!["advisor_model"]);

        using (var half = await client.PutAsJsonAsync($"/agent/v1/sessions/{first}/advisor", new { advisor_model = "gpt-5" }))
            Assert.Equal(System.Net.HttpStatusCode.BadRequest, half.StatusCode);
        using (var unknown = await client.PutAsJsonAsync($"/agent/v1/sessions/{first}/advisor", new { advisor_backend = "nowhere", advisor_model = "m" }))
            Assert.Equal(System.Net.HttpStatusCode.BadRequest, unknown.StatusCode);
        using (var badId = await client.GetAsync("/agent/v1/sessions/not-a-session/advisor"))
            Assert.Equal(System.Net.HttpStatusCode.BadRequest, badId.StatusCode);
        using (var unchanged = await client.GetAsync($"/agent/v1/sessions/{first}/advisor"))
            Assert.Equal("claude-opus-5-5", (await unchanged.Content.ReadFromJsonAsync<JsonObject>())!["advisor_model"]!.GetValue<string>());

        using (var cleared = await client.PutAsync($"/agent/v1/sessions/{first}/advisor", JsonContent.Create(
            new JsonObject { ["advisor_backend"] = null, ["advisor_model"] = null })))
            Assert.True(cleared.IsSuccessStatusCode);
        using (var off = await client.GetAsync($"/agent/v1/sessions/{first}/advisor"))
            Assert.Null((await off.Content.ReadFromJsonAsync<JsonObject>())!["advisor_model"]);
    }

    [Fact]
    public async Task PostSettings_selected_model_saves_one_atomic_candidate()
    {
        using var data = TemporaryBusinessData.Create();
        await File.WriteAllTextAsync(
            data.Paths.SettingsFile,
            "{\"backend\":\"openai\",\"openai_model\":\"old-openai\",\"anthropic_model\":\"old-anthropic\"}");
        using var factory = CreateAspNetFactory(data.Paths);
        using var client = factory.CreateAuthenticatedClient();

        using var response = await client.PostAsJsonAsync("/settings", new
        {
            backend_choice = "openai",
            selected_model = "gpt-4o",
        });
        var payload = await response.Content.ReadFromJsonAsync<JsonObject>();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("success", payload!["status"]!.GetValue<string>());
        var persisted = JsonNode.Parse(await BusinessSqliteTestData.ReadSettingsAsync(data.Paths))!.AsObject();
        Assert.Equal("OpenAI", persisted["backend"]!.GetValue<string>());
        Assert.Equal("gpt-4o", persisted["openai_model"]!.GetValue<string>());
        Assert.Equal("old-anthropic", persisted["anthropic_model"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("openai", "OpenAI", "openai_model")]
    [InlineData("anthropic", "Anthropic", "anthropic_model")]
    [InlineData("custom", "Custom OpenAI", "custom_model")]
    public async Task PostSettings_selected_model_table_covers_every_alias(
        string alias,
        string expectedBackend,
        string expectedModelField)
    {
        using var data = TemporaryBusinessData.Create();
        await File.WriteAllTextAsync(
            data.Paths.SettingsFile,
            "{\"backend\":\"openai\",\"openai_model\":\"old-openai\",\"anthropic_model\":\"old-anthropic\"}");
        using var factory = CreateAspNetFactory(data.Paths);
        using var client = factory.CreateAuthenticatedClient();

        using var response = await client.PostAsJsonAsync("/settings", new
        {
            backend_choice = alias,
            selected_model = "grouped-model",
        });
        var payload = await response.Content.ReadFromJsonAsync<JsonObject>();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("success", payload!["status"]!.GetValue<string>());
        var persisted = JsonNode.Parse(await BusinessSqliteTestData.ReadSettingsAsync(data.Paths))!.AsObject();
        Assert.Equal(expectedBackend, persisted["backend"]!.GetValue<string>());
        Assert.Equal("grouped-model", persisted[expectedModelField]!.GetValue<string>());
        if (expectedModelField != "openai_model")
        {
            Assert.Equal("old-openai", persisted["openai_model"]!.GetValue<string>());
        }
    }

    [Fact]
    public async Task PostSettings_generic_backend_stores_model_in_shared_field()
    {
        using var data = TemporaryBusinessData.Create();
        await File.WriteAllTextAsync(
            data.Paths.SettingsFile,
            "{\"backend\":\"openai\",\"openai_model\":\"openai/old\"}");
        using var factory = CreateAspNetFactory(data.Paths);
        using var client = factory.CreateAuthenticatedClient();

        using var response = await client.PostAsJsonAsync("/settings", new
        {
            backend_choice = "models.dev:openrouter",
            selected_model = "generic-model",
        });
        var payload = await response.Content.ReadFromJsonAsync<JsonObject>();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("success", payload!["status"]!.GetValue<string>());
        var persisted = JsonNode.Parse(await BusinessSqliteTestData.ReadSettingsAsync(data.Paths))!.AsObject();
        Assert.Equal("models.dev:openrouter", persisted["backend"]!.GetValue<string>());
        Assert.Equal("generic-model", persisted["model"]!.GetValue<string>());
        Assert.Equal("openai/old", persisted["openai_model"]!.GetValue<string>());
    }

    public static TheoryData<string> InvalidModelSelectionPayloads => new()
    {
        """{"backend_choice":"unknown-provider","selected_model":"grouped-model"}""",
        """{"backend_choice":"models.dev:bad/id","selected_model":"grouped-model"}""",
        """{"backend_choice":"openai","selected_model":""}""",
        """{"backend_choice":"openai","selected_model":"   "}""",
        """{"selected_model":"openai-model"}""",
        """{"backend_choice":"openai","selected_model":"grouped-model","voice_speed":1.5}""",
        """{"backend_choice":"openai","selected_model":"grouped-model","openai_model":"other-model"}""",
        """{"backend_choice":"openai","selected_model":"grouped-model","model":"legacy-model"}""",
        """{"backend_choice":"openai","selected_model":"grouped-model","openai_api_key":"private-key"}""",
        """{"backend_choice":"openai","selected_model":"grouped-model","unknown_provider_url":"http://127.0.0.1:9999/v1"}""",
        """{"backend_choice":"openai","selected_model":"grouped-model","reasoning_effort":"high","reasoning_model":"grouped-model","reasoning_identity":"openai"}""",
    };

    [Theory]
    [MemberData(nameof(InvalidModelSelectionPayloads))]
    public async Task PostSettings_invalid_selected_model_payloads_fail_closed(string json)
    {
        using var data = TemporaryBusinessData.Create();
        await File.WriteAllTextAsync(
            data.Paths.SettingsFile,
            "{\"backend\":\"opencode\",\"opencode_model\":\"opencode/free\",\"kilo_model\":\"old-kilo\"}");
        await new SettingsStore(data.Paths).ReadAsync(default);
        var originalSettings = await BusinessSqliteTestData.ReadSettingsAsync(data.Paths);
        using var factory = CreateAspNetFactory(data.Paths);
        using var client = factory.CreateAuthenticatedClient();

        using var content = new StringContent(json, Encoding.UTF8, "application/json");
        using var response = await client.PostAsync("/settings", content);
        var payload = await response.Content.ReadFromJsonAsync<JsonObject>();

        Assert.Equal("error", payload!["status"]!.GetValue<string>());
        Assert.Equal(originalSettings, await BusinessSqliteTestData.ReadSettingsAsync(data.Paths));
    }

    [Fact]
    public async Task PostSettings_selected_model_longer_than_256_characters_fails_closed()
    {
        using var data = TemporaryBusinessData.Create();
        await File.WriteAllTextAsync(
            data.Paths.SettingsFile,
            "{\"backend\":\"openai\",\"openai_model\":\"openai/old\"}");
        await new SettingsStore(data.Paths).ReadAsync(default);
        var originalSettings = await BusinessSqliteTestData.ReadSettingsAsync(data.Paths);
        using var factory = CreateAspNetFactory(data.Paths);
        using var client = factory.CreateAuthenticatedClient();

        var json = "{\"backend_choice\":\"openai\",\"selected_model\":\"" + new string('a', 257) + "\"}";
        using var content = new StringContent(json, Encoding.UTF8, "application/json");
        using var response = await client.PostAsync("/settings", content);
        var payload = await response.Content.ReadFromJsonAsync<JsonObject>();

        Assert.Equal("error", payload!["status"]!.GetValue<string>());
        Assert.Equal(originalSettings, await BusinessSqliteTestData.ReadSettingsAsync(data.Paths));
    }

    [Fact]
    public async Task Session_routes_create_list_activate_and_delete_the_same_document()
    {
        using var data = TemporaryBusinessData.Create();
        using var factory = CreateAspNetFactory(data.Paths);
        using var client = factory.CreateAuthenticatedClient();

        using var createdResponse = await client.PostAsync("/sessions/new", null);
        var created = await createdResponse.Content.ReadFromJsonAsync<JsonElement>();
        var sessionId = created.GetProperty("session_id").GetString()!;
        using var listResponse = await client.GetAsync("/sessions");
        var listed = await listResponse.Content.ReadFromJsonAsync<JsonElement>();
        using var activateResponse = await client.PostAsync(
            $"/sessions/{sessionId}/activate",
            null);
        var activated = await activateResponse.Content.ReadFromJsonAsync<JsonElement>();
        using var deleteResponse = await client.DeleteAsync($"/sessions/{sessionId}");
        using var missingResponse = await client.PostAsync(
            $"/sessions/{sessionId}/activate",
            null);
        var missing = await missingResponse.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal("ok", created.GetProperty("status").GetString());
        Assert.Equal(sessionId, created.GetProperty("session").GetProperty("id").GetString());
        Assert.Equal(sessionId, listed.GetProperty("sessions")[0].GetProperty("id").GetString());
        Assert.False(listed.GetProperty("sessions_truncated").GetBoolean());
        Assert.Equal(sessionId, activated.GetProperty("session").GetProperty("id").GetString());
        Assert.Equal("ok", (await deleteResponse.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("status").GetString());
        Assert.Equal("error", missing.GetProperty("status").GetString());
    }

    [Fact]
    public async Task Empty_only_delete_removes_an_abandoned_draft_and_keeps_a_started_chat()
    {
        using var data = TemporaryBusinessData.Create();
        using var factory = CreateAspNetFactory(data.Paths);
        using var client = factory.CreateAuthenticatedClient();
        var store = factory.Services.GetRequiredService<ISessionStore>();

        async Task<string> CreateAsync()
        {
            using var response = await client.PostAsync("/sessions/new", null);
            return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("session_id").GetString()!;
        }

        var draft = await CreateAsync();
        var started = await CreateAsync();
        Assert.True(await store.AppendAsync(started, [new SessionMessage("user", "first prompt")], CancellationToken.None));

        using var draftResponse = await client.DeleteAsync($"/sessions/{draft}?if_empty=true");
        using var startedResponse = await client.DeleteAsync($"/sessions/{started}?if_empty=true");

        Assert.Equal("ok", (await draftResponse.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("status").GetString());
        Assert.Equal("ok", (await startedResponse.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("status").GetString());
        Assert.Null(await store.GetAsync(draft, CancellationToken.None));
        Assert.NotNull(await store.GetAsync(started, CancellationToken.None));
    }

    [Fact]
    public async Task Missing_session_delete_returns_a_stable_error()
    {
        using var data = TemporaryBusinessData.Create();
        using var factory = CreateAspNetFactory(data.Paths);
        using var client = factory.CreateAuthenticatedClient();

        using var response = await client.DeleteAsync("/sessions/missing-session");
        var payload = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal("error", payload.GetProperty("status").GetString());
    }

    [Fact]
    public async Task Session_rewind_endpoint_works_correctly()
    {
        using var data = TemporaryBusinessData.Create();
        using var factory = CreateAspNetFactory(data.Paths);
        using var client = factory.CreateAuthenticatedClient();

        using var createdResponse = await client.PostAsync("/sessions/new", null);
        var created = await createdResponse.Content.ReadFromJsonAsync<JsonElement>();
        var sessionId = created.GetProperty("session_id").GetString()!;

        using var rewindResponse = await client.PostAsJsonAsync($"/sessions/{sessionId}/rewind", new { to_message_index = 0 });
        var rewound = await rewindResponse.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("ok", rewound.GetProperty("status").GetString());
        Assert.Equal(sessionId, rewound.GetProperty("session").GetProperty("id").GetString());
        Assert.False(rewound.TryGetProperty("files", out _));
    }

    [Fact]
    public async Task Session_rewind_preview_and_file_rewind_report_the_files()
    {
        using var data = TemporaryBusinessData.Create();
        using var factory = CreateAspNetFactory(data.Paths);
        using var client = factory.CreateAuthenticatedClient();

        using var createdResponse = await client.PostAsync("/sessions/new", null);
        var sessionId = (await createdResponse.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("session_id").GetString()!;

        using var previewResponse = await client.PostAsJsonAsync($"/sessions/{sessionId}/rewind/preview", new { to_message_index = 0 });
        var preview = await previewResponse.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("ok", preview.GetProperty("status").GetString());
        Assert.Equal(0, preview.GetProperty("files").GetProperty("files").GetArrayLength());
        Assert.False(preview.GetProperty("files").GetProperty("run_active").GetBoolean());

        using var rewindResponse = await client.PostAsJsonAsync($"/sessions/{sessionId}/rewind",
            new { to_message_index = 0, restore_files = true });
        var rewound = await rewindResponse.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("ok", rewound.GetProperty("status").GetString());
        Assert.Equal(0, rewound.GetProperty("files").GetProperty("files").GetArrayLength());

        using var missingResponse = await client.PostAsJsonAsync("/sessions/missing-session/rewind/preview", new { to_message_index = 0 });
        Assert.Equal("error", (await missingResponse.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("status").GetString());
    }

    [Fact]
    public async Task Session_list_carries_workspace_of_latest_run()
    {
        using var data = TemporaryBusinessData.Create();
        using var factory = CreateAspNetFactory(data.Paths);
        using var client = factory.CreateAuthenticatedClient();

        using var createdResponse = await client.PostAsync("/sessions/new", null);
        var created = await createdResponse.Content.ReadFromJsonAsync<JsonElement>();
        var sessionId = created.GetProperty("session_id").GetString()!;

        var workspacePath = Path.Combine(Path.GetTempPath(), "ru-ws-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(workspacePath);
        try
        {
            using var runResponse = await client.PostAsJsonAsync("/agent/v1/runs", new
            {
                session_id = sessionId,
                workspace_path = workspacePath,
                prompt = "do it",
                preset = "standard",
                idempotency_key = Guid.NewGuid().ToString("N"),
            });
            Assert.Equal(HttpStatusCode.Created, runResponse.StatusCode);

            var listed = await client.GetFromJsonAsync<JsonElement>("/sessions");
            JsonElement? entry = null;
            foreach (var element in listed.GetProperty("sessions").EnumerateArray())
            {
                if (element.GetProperty("id").GetString() == sessionId)
                {
                    entry = element;
                }
            }

            Assert.NotNull(entry);
            Assert.Equal(Path.GetFileName(workspacePath), entry.Value.GetProperty("workspace_label").GetString());
            Assert.Equal(workspacePath, entry.Value.GetProperty("workspace_path").GetString());
            Assert.False(string.IsNullOrEmpty(entry.Value.GetProperty("workspace_id").GetString()));
        }
        finally
        {
            Directory.Delete(workspacePath, recursive: true);
        }
    }

    [Fact]
    public async Task Session_list_leaves_workspace_null_without_runs()
    {
        using var data = TemporaryBusinessData.Create();
        using var factory = CreateAspNetFactory(data.Paths);
        using var client = factory.CreateAuthenticatedClient();

        using var createdResponse = await client.PostAsync("/sessions/new", null);
        var created = await createdResponse.Content.ReadFromJsonAsync<JsonElement>();
        var sessionId = created.GetProperty("session_id").GetString()!;

        var listed = await client.GetFromJsonAsync<JsonElement>("/sessions");
        JsonElement? entry = null;
        foreach (var element in listed.GetProperty("sessions").EnumerateArray())
        {
            if (element.GetProperty("id").GetString() == sessionId)
            {
                entry = element;
            }
        }

        Assert.NotNull(entry);
        Assert.Equal(JsonValueKind.Null, entry.Value.GetProperty("workspace_id").ValueKind);
        Assert.Equal(JsonValueKind.Null, entry.Value.GetProperty("workspace_label").ValueKind);
        Assert.Equal(JsonValueKind.Null, entry.Value.GetProperty("workspace_path").ValueKind);
        Assert.False(entry.Value.GetProperty("is_agent_running").GetBoolean());
        Assert.Equal(JsonValueKind.Null, entry.Value.GetProperty("agent_wait").ValueKind);
        Assert.Equal(JsonValueKind.Null, entry.Value.GetProperty("last_run_status").ValueKind);
    }

    [Fact]
    public async Task Session_list_projects_legacy_branch_metadata()
    {
        using var data = TemporaryBusinessData.Create();
        var sessionId = Guid.NewGuid().ToString("N");
        var now = DateTimeOffset.UtcNow;
        Directory.CreateDirectory(data.Paths.SessionDirectory);
        await File.WriteAllTextAsync(
            Path.Combine(data.Paths.SessionDirectory, sessionId + ".json"),
            JsonSerializer.Serialize(new
            {
                id = sessionId,
                title = "legacy branch",
                created_at = now,
                updated_at = now,
                messages = Array.Empty<object>(),
                parent_session_id = "parent-session",
                forked_from_message_id = "msg-2",
            }));
        using var factory = CreateAspNetFactory(data.Paths);
        using var client = factory.CreateAuthenticatedClient();

        var listed = await client.GetFromJsonAsync<JsonElement>("/sessions");
        JsonElement? entry = null;
        foreach (var element in listed.GetProperty("sessions").EnumerateArray())
        {
            if (element.GetProperty("id").GetString() == sessionId)
            {
                entry = element;
            }
        }

        Assert.NotNull(entry);
        Assert.Equal("parent-session", entry.Value.GetProperty("parent_session_id").GetString());
        Assert.Equal("msg-2", entry.Value.GetProperty("forked_from_message_id").GetString());
    }

    [Fact]
    public async Task Session_list_caps_results_and_reports_when_more_sessions_exist()
    {
        using var data = TemporaryBusinessData.Create();
        Directory.CreateDirectory(data.Paths.SessionDirectory);
        var now = DateTimeOffset.UtcNow;
        for (var index = 0; index < 501; index++)
        {
            var id = index.ToString("x32");
            await File.WriteAllTextAsync(
                Path.Combine(data.Paths.SessionDirectory, id + ".json"),
                JsonSerializer.Serialize(new
                {
                    id,
                    title = $"session-{index}",
                    created_at = now,
                    updated_at = now.AddSeconds(index),
                    messages = Array.Empty<object>(),
                }));
        }

        using var factory = CreateAspNetFactory(data.Paths);
        using var client = factory.CreateAuthenticatedClient();

        var listed = await client.GetFromJsonAsync<JsonElement>("/sessions");

        Assert.Equal(500, listed.GetProperty("sessions").GetArrayLength());
        Assert.True(listed.GetProperty("sessions_truncated").GetBoolean());
    }

    [Fact]
    public async Task Activity_routes_preserve_existing_response_shapes()
    {
        using var data = TemporaryBusinessData.Create();
        await File.WriteAllTextAsync(
            data.Paths.ActivityLogFile,
            "{\"ts\":1,\"iso\":\"1970-01-01T00:00:01+00:00\",\"type\":\"synthetic\",\"session_id\":null,\"data\":{\"count\":1}}\n");
        using var factory = CreateAspNetFactory(data.Paths);
        using var client = factory.CreateAuthenticatedClient();

        var activity = await client.GetFromJsonAsync<JsonElement>("/activity-log?limit=200");
        using var cleared = await client.DeleteAsync("/activity-log");

        Assert.Equal("ok", activity.GetProperty("status").GetString());
        Assert.Equal("synthetic", activity.GetProperty("events")[0].GetProperty("type").GetString());
        Assert.Equal("ok", (await cleared.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("status").GetString());
        Assert.True(File.Exists(data.Paths.ActivityLogFile));
        Assert.Empty(await BusinessSqliteTestData.ReadActivityAsync(data.Paths));
    }

    [Fact]
    public async Task Session_list_ignores_legacy_file_edits_after_import()
    {
        using var data = TemporaryBusinessData.Create();
        var sessionId = Guid.NewGuid().ToString("N");
        Directory.CreateDirectory(data.Paths.SessionDirectory);
        var path = Path.Combine(data.Paths.SessionDirectory, sessionId + ".json");
        await File.WriteAllTextAsync(path, SessionJson(sessionId, "before replacement", 0));
        using var factory = CreateAspNetFactory(data.Paths);
        var store = factory.Services.GetRequiredService<ISessionStore>();

        var first = await store.ListAsync(CancellationToken.None);
        Assert.Equal("before replacement", Assert.Single(first).Title);

        await File.WriteAllTextAsync(path, SessionJson(sessionId, "after replacement", 1));
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddSeconds(2));
        var second = await store.ListAsync(CancellationToken.None);

        Assert.Equal("before replacement", Assert.Single(second).Title);
    }

    private static string SessionJson(string id, string title, int messageCount) =>
        JsonSerializer.Serialize(new
        {
            id,
            title,
            created_at = DateTimeOffset.UnixEpoch,
            updated_at = DateTimeOffset.UnixEpoch.AddSeconds(messageCount),
            messages = Enumerable.Range(0, messageCount)
                .Select(index => new { role = "user", content = $"message-{index}" })
                .ToArray(),
        });

    private static BackendWebApplicationFactory CreateAspNetFactory(
        DataPaths paths,
        ICredentialStore? credentials = null) =>
        new(
            dataPaths: paths,
            credentialStore: credentials ?? new FakeCredentialStore(),
            diagnosticEmitter: new DiscardingDiagnosticEmitter());

    private sealed class FakeCredentialStore : ICredentialStore
    {
        private readonly Dictionary<(string Service, string Account), string> _values = [];

        public void Seed(string service, string account, string value) =>
            _values[(service, account)] = value;

        public Task<string?> GetAsync(
            string serviceName,
            string accountName,
            CancellationToken cancellationToken) =>
            Task.FromResult(_values.GetValueOrDefault((serviceName, accountName)));

        public Task SetAsync(
            string serviceName,
            string accountName,
            string secret,
            CancellationToken cancellationToken)
        {
            _values[(serviceName, accountName)] = secret;
            return Task.CompletedTask;
        }

        public Task DeleteAsync(
            string serviceName,
            string accountName,
            CancellationToken cancellationToken)
        {
            _values.Remove((serviceName, accountName));
            return Task.CompletedTask;
        }
    }

    private sealed class TemporaryBusinessData : IDisposable
    {
        private TemporaryBusinessData(string root, DataPaths paths)
        {
            Root = root;
            Paths = paths;
        }

        public string Root { get; }

        public DataPaths Paths { get; }

        public static TemporaryBusinessData Create()
        {
            var root = Path.Combine(
                Path.GetTempPath(),
                "ru-business-endpoints-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            return new TemporaryBusinessData(
                root,
                new DataPaths(Path.Combine(root, "settings.json"),
                    Path.Combine(root, "sessions"),
                    Path.Combine(root, "activity.jsonl")));
        }

        public void Dispose()
        {
            // Only this test's harness pool: the process-global ClearAllPools() used to
            // race pooled connections held by tests running in other collections.
            SqliteTestPools.ClearHarnessDatabase(Paths.AgentHarnessDatabase);

            if (Directory.Exists(Root))
            {
                Directory.Delete(Root, recursive: true);
            }
        }
    }
}
