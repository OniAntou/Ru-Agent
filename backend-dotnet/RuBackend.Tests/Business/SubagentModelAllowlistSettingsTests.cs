using System.Net.Http.Json;
using System.Text.Json.Nodes;
using RuBackend.Business;
using RuBackend.Business.Settings;
using Xunit;

namespace RuBackend.Tests.Business;

public sealed class SubagentModelAllowlistSettingsTests
{
    private static JsonObject Entry(string backend, string model, string? effort = null)
    {
        var entry = new JsonObject { ["backend"] = backend, ["model"] = model };
        if (effort is not null) entry["reasoning_effort"] = effort;
        return entry;
    }

    private static SettingsSnapshot Snapshot(JsonObject raw) =>
        new(raw, "OpenAI", "m", "m", string.Empty, "m", "m");

    [Fact]
    public void Allowlist_save_validates_and_normalizes_routes()
    {
        var raw = new JsonObject();
        SubagentModelAllowlist.Apply(new JsonObject
        {
            [SubagentModelAllowlist.Field] = new JsonArray(
                Entry("openai", "gpt-x", " high "),
                Entry("kilo", "vendor/model-y", "default"),
                Entry("custom", "local-model")),
        }, raw);

        var saved = SubagentModelAllowlist.Read(Snapshot(raw));
        Assert.Equal([
            new SubagentModelRoute("OpenAI", "gpt-x", "high"),
            new SubagentModelRoute("models.dev:kilo", "vendor/model-y", "default"),
            new SubagentModelRoute("Custom OpenAI", "local-model"),
        ], saved);
        var stored = raw[SubagentModelAllowlist.Field]!.AsArray();
        Assert.Equal("OpenAI", stored[0]!["backend"]!.GetValue<string>());
        Assert.Equal("high", stored[0]!["reasoning_effort"]!.GetValue<string>());
        Assert.Equal("models.dev:kilo", stored[1]!["backend"]!.GetValue<string>());
        Assert.Equal("default", stored[1]!["reasoning_effort"]!.GetValue<string>());
        Assert.False(((JsonObject)stored[2]!).ContainsKey("reasoning_effort"));

        SubagentModelAllowlist.Apply(new JsonObject { [SubagentModelAllowlist.Field] = new JsonArray() }, raw);
        Assert.False(raw.ContainsKey(SubagentModelAllowlist.Field));
        SubagentModelAllowlist.Apply(new JsonObject { [SubagentModelAllowlist.Field] = null }, raw);
        Assert.False(raw.ContainsKey(SubagentModelAllowlist.Field));
        // Absent or null clears; an empty array also clears and a second clear is harmless.
        Assert.Empty(SubagentModelAllowlist.Read(Snapshot(new JsonObject())));
    }

    [Fact]
    public void Allowlist_save_rejects_malformed_bounds_duplicates_and_unknown_providers()
    {
        var tooMany = new JsonArray(Enumerable.Range(0, SubagentModelAllowlist.MaximumEntries + 1)
            .Select(index => (JsonNode)Entry("OpenAI", "model-" + index)).ToArray());
        foreach (var invalid in new JsonNode?[]
                 {
                     new JsonArray(Entry("not-a-provider", "a")),
                     new JsonArray(Entry("OpenAI", " ")),
                     new JsonArray(Entry("OpenAI", new string('x', SubagentModelAllowlist.MaximumModelChars + 1))),
                     new JsonArray(Entry("OpenAI", "---")),
                     new JsonArray(Entry("OpenAI", "a\u0001b")),
                     new JsonArray(Entry("OpenAI", "a", new string('x', SubagentModelAllowlist.MaximumEffortChars + 1))),
                     new JsonArray(new JsonObject { ["backend"] = "OpenAI", ["model"] = "a", ["reasoning_effort"] = 3 }),
                     new JsonArray(new JsonObject { ["backend"] = "OpenAI", ["model"] = "a", ["effort"] = "high" }),
                     new JsonArray(Entry("OpenAI", "a"), Entry("openai", "A")),
                     new JsonArray(Entry("OpenAI", "a", "low"), Entry("OpenAI", "a", "high")),
                     new JsonArray(new JsonObject { ["backend"] = "OpenAI" }),
                     JsonValue.Create("OpenAI/a"),
                     tooMany,
                 })
        {
            Assert.Throws<ArgumentException>(() =>
                SubagentModelAllowlist.Apply(new JsonObject { [SubagentModelAllowlist.Field] = invalid }, new JsonObject()));
        }
    }

    [Fact]
    public async Task SettingsStore_round_trips_allowlist_and_reads_invalid_storage_as_empty()
    {
        var root = Path.Combine(Path.GetTempPath(), "ru-settings-tests", Guid.NewGuid().ToString("N"));
        var paths = new DataPaths(Path.Combine(root, "settings.json"), Path.Combine(root, "sessions"),
            Path.Combine(root, "activity.jsonl"));
        var store = new SettingsStore(paths);
        var current = await store.ReadAsync(default);
        Assert.Empty(current.SubagentModelAllowlist);

        var raw = current.Raw.DeepClone().AsObject();
        raw[SubagentModelAllowlist.Field] = new JsonArray(Entry("openai", "gpt-x", " high "));
        await store.SaveAsync(current with { Raw = raw }, default);

        var persisted = JsonNode.Parse(await BusinessSqliteTestData.ReadSettingsAsync(paths))!.AsObject();
        var stored = Assert.Single(persisted[SubagentModelAllowlist.Field]!.AsArray());
        Assert.Equal("OpenAI", stored!["backend"]!.GetValue<string>());
        Assert.Equal("high", stored["reasoning_effort"]!.GetValue<string>());
        var reloaded = await store.ReadAsync(default);
        Assert.Equal([new SubagentModelRoute("OpenAI", "gpt-x", "high")], reloaded.SubagentModelAllowlist);

        await store.SaveAsync(reloaded with { Raw = new JsonObject { [SubagentModelAllowlist.Field] = new JsonArray() } }, default);
        persisted = JsonNode.Parse(await BusinessSqliteTestData.ReadSettingsAsync(paths))!.AsObject();
        Assert.False(persisted.ContainsKey(SubagentModelAllowlist.Field));

        await BusinessSqliteTestData.SeedSettingsAsync(paths,
            "{\"subagent_model_allowlist\":[{\"backend\":\"not-a-provider\",\"model\":\"a\"}]}");
        var invalid = await store.ReadAsync(default);
        Assert.Empty(invalid.SubagentModelAllowlist);
        Assert.False(invalid.Raw.ContainsKey(SubagentModelAllowlist.Field));

        await BusinessSqliteTestData.SeedSettingsAsync(paths,
            "{\"subagent_model_allowlist\":[{\"backend\":\"openai\",\"model\":\"gpt-x\"}]}");
        var normalized = await store.ReadAsync(default);
        Assert.Equal([new SubagentModelRoute("OpenAI", "gpt-x")], normalized.SubagentModelAllowlist);
        Assert.Equal("OpenAI", normalized.Raw[SubagentModelAllowlist.Field]![0]!["backend"]!.GetValue<string>());
    }

    [Fact]
    public async Task Direct_save_rejects_invalid_allowlist_instead_of_persisting_it()
    {
        var root = Path.Combine(Path.GetTempPath(), "ru-settings-tests", Guid.NewGuid().ToString("N"));
        var paths = new DataPaths(Path.Combine(root, "settings.json"), Path.Combine(root, "sessions"),
            Path.Combine(root, "activity.jsonl"));
        var store = new SettingsStore(paths);
        var current = await store.ReadAsync(default);
        var raw = new JsonObject { [SubagentModelAllowlist.Field] = new JsonArray(Entry("ghost", "x")) };

        await Assert.ThrowsAsync<ArgumentException>(() => store.SaveAsync(current with { Raw = raw }, default));
        Assert.False((await store.ReadAsync(default)).Raw.ContainsKey(SubagentModelAllowlist.Field));
    }

    [Fact]
    public async Task Settings_endpoint_returns_validates_keeps_and_clears_the_allowlist_document()
    {
        using var factory = new BackendWebApplicationFactory();
        using var client = factory.CreateAuthenticatedClient();
        async Task<JsonNode> ReadAsync() =>
            JsonNode.Parse(await (await client.GetAsync("/settings")).Content.ReadAsStringAsync())!;
        async Task<string?> SaveAsync(JsonObject payload) =>
            (string?)JsonNode.Parse(await (await client.PostAsJsonAsync("/settings", payload)).Content.ReadAsStringAsync())!["status"];

        Assert.Null((await ReadAsync())[SubagentModelAllowlist.Field]);
        Assert.Equal("success", await SaveAsync(new JsonObject
        {
            [SubagentModelAllowlist.Field] = new JsonArray(Entry("openai", "gpt-x", "high")),
        }));
        var stored = Assert.Single((await ReadAsync())[SubagentModelAllowlist.Field]!.AsArray())!;
        Assert.Equal("OpenAI", stored["backend"]!.GetValue<string>());
        Assert.Equal("gpt-x", stored["model"]!.GetValue<string>());
        Assert.Equal("high", stored["reasoning_effort"]!.GetValue<string>());

        // A save that does not name the field keeps it.
        Assert.Equal("success", await SaveAsync(new JsonObject { ["openai_model"] = "gpt-4.1" }));
        Assert.Single((await ReadAsync())[SubagentModelAllowlist.Field]!.AsArray());

        // Invalid values are refused and leave the stored allowlist unchanged.
        Assert.NotEqual("success", await SaveAsync(new JsonObject
        {
            [SubagentModelAllowlist.Field] = new JsonArray(Entry("not-a-provider", "x")),
        }));
        Assert.Single((await ReadAsync())[SubagentModelAllowlist.Field]!.AsArray());

        Assert.Equal("success", await SaveAsync(new JsonObject { [SubagentModelAllowlist.Field] = null }));
        Assert.Null((await ReadAsync())[SubagentModelAllowlist.Field]);
    }
}
