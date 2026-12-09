using System.Text.Json.Nodes;
using RuBackend.Business;
using RuBackend.Business.Settings;
using Xunit;

namespace RuBackend.Tests.Business;

public sealed class SettingsStoreTests
{
    [Fact]
    public async Task Read_missing_file_uses_the_current_runtime_defaults()
    {
        var (store, _) = CreateStore();

        var snapshot = await store.ReadAsync(CancellationToken.None);

        Assert.Equal("OpenAI", snapshot.Backend);
        Assert.Equal(string.Empty, snapshot.Model);
    }

    [Fact]
    public async Task Read_observes_a_save_from_another_store_without_a_stale_cache()
    {
        var (store, paths) = CreateStore();
        Directory.CreateDirectory(Path.GetDirectoryName(paths.SettingsFile)!);
        await File.WriteAllTextAsync(paths.SettingsFile, """{"backend":"openai","model":"a"}""");

        Assert.Equal("a", (await store.ReadAsync(CancellationToken.None)).Model);

        var other = new SettingsStore(paths);
        await other.SaveAsync((await other.ReadAsync(default)) with { Model = "bb" }, default);

        Assert.Equal("bb", (await store.ReadAsync(CancellationToken.None)).Model);
    }

    [Fact]
    public async Task Read_recovers_after_a_corrupt_file_is_rewritten()
    {
        // A corrupt legacy file stays unmarked so a repaired file can be imported.
        var (store, paths) = CreateStore();
        Directory.CreateDirectory(Path.GetDirectoryName(paths.SettingsFile)!);
        await File.WriteAllTextAsync(paths.SettingsFile, "{corrupt");

        Assert.Equal("OpenAI", (await store.ReadAsync(CancellationToken.None)).Backend);

        await File.WriteAllTextAsync(paths.SettingsFile, """{"backend":"openai","model":"recovered-model"}""");
        var snapshot = await store.ReadAsync(CancellationToken.None);

        Assert.Equal("OpenAI", snapshot.Backend);
        Assert.Equal("recovered-model", snapshot.Model);
    }

    [Fact]
    public async Task Read_ignores_retired_generation_fields_and_normalizes_other_settings()
    {
        var (store, paths) = CreateStore();
        Directory.CreateDirectory(Path.GetDirectoryName(paths.SettingsFile)!);
        await File.WriteAllTextAsync(paths.SettingsFile, """
            {
              "backend": "kilo",
              "model": "fixture-cloud-model",
              "kilo_model": "",
              "max_tokens": 9999,
              "temperature": 99,
              "top_k": 0,
              "allow_web_search": false,
              "allow_online_search": false,
              "voice_speed": 99,
              "show_subtitles": "yes",
              "voice_style_id": "low_pitch",
              "unknown_future_key": "preserve-me"
            }
            """);

        var snapshot = await store.ReadAsync(CancellationToken.None);

        Assert.Equal("models.dev:kilo", snapshot.Backend);
        Assert.Equal("fixture-cloud-model", snapshot.Model);
        Assert.Null(snapshot.Raw["max_tokens"]);
        Assert.Null(snapshot.Raw["max_new_tokens"]);
        Assert.Null(snapshot.Raw["temperature"]);
        Assert.Null(snapshot.Raw["top_k"]);
        Assert.Null(snapshot.Raw["allow_web_search"]);
        Assert.Null(snapshot.Raw["allow_online_search"]);
        Assert.Null(snapshot.Raw["voice_speed"]);
        Assert.Null(snapshot.Raw["show_subtitles"]);
        Assert.Null(snapshot.Raw["voice_style_id"]);
        Assert.Equal("preserve-me", snapshot.Raw["unknown_future_key"]!.GetValue<string>());
    }

    [Fact]
    public async Task Read_retired_builtin_model_carries_into_the_generic_field()
    {
        var (store, paths) = CreateStore();
        Directory.CreateDirectory(Path.GetDirectoryName(paths.SettingsFile)!);
        await File.WriteAllTextAsync(paths.SettingsFile, """
            {
              "backend": "opencode",
              "model": "",
              "opencode_model": "legacy-model"
            }
            """);

        var snapshot = await store.ReadAsync(CancellationToken.None);

        Assert.Equal("models.dev:opencode", snapshot.Backend);
        Assert.Equal("legacy-model", snapshot.Model);
    }

    [Fact]
    public async Task Read_malformed_json_falls_back_to_defaults()
    {
        var (store, paths) = CreateStore();
        Directory.CreateDirectory(Path.GetDirectoryName(paths.SettingsFile)!);
        await File.WriteAllTextAsync(paths.SettingsFile, "{not-json");

        var snapshot = await store.ReadAsync(CancellationToken.None);

        Assert.Equal("OpenAI", snapshot.Backend);
        Assert.Empty(snapshot.Raw);
    }

    [Fact]
    public async Task Read_unknown_backend_stays_unselected_instead_of_falling_back_to_a_default()
    {
        var (store, paths) = CreateStore();
        Directory.CreateDirectory(Path.GetDirectoryName(paths.SettingsFile)!);
        await File.WriteAllTextAsync(paths.SettingsFile, """
            {
              "backend": "future-provider",
              "opencode_model": "must-not-be-selected"
            }
            """);

        var snapshot = await store.ReadAsync(CancellationToken.None);

        Assert.Equal(string.Empty, snapshot.Backend);
    }

    [Fact]
    public async Task Save_preserves_unknown_properties_and_removes_credential_fields()
    {
        var (store, paths) = CreateStore();
        Directory.CreateDirectory(Path.GetDirectoryName(paths.SettingsFile)!);
        await File.WriteAllTextAsync(paths.SettingsFile, """
            {
              "backend": "llama.cpp",
              "unknown_future_key": "preserve-me",
              "max_tokens": 256,
              "max_new_tokens": 512,
              "temperature": 0.7,
              "top_k": 50,
              "allow_web_search": false,
              "allow_online_search": false,
              "api_key": "must-not-survive",
              "opencode_api_key": "must-not-survive",
              "kilo_api_key": "must-not-survive",
              "gemini_vision_api_key": "must-not-survive"
            }
            """);
        var current = await store.ReadAsync(CancellationToken.None);

        Assert.Null(current.Raw["api_key"]);
        Assert.Null(current.Raw["opencode_api_key"]);
        Assert.Null(current.Raw["kilo_api_key"]);
        Assert.Null(current.Raw["gemini_vision_api_key"]);

        await store.SaveAsync(current, CancellationToken.None);

        var persisted = JsonNode.Parse(await BusinessSqliteTestData.ReadSettingsAsync(paths))!.AsObject();
        Assert.Equal("preserve-me", persisted["unknown_future_key"]!.GetValue<string>());
        Assert.Null(persisted["max_tokens"]);
        Assert.Null(persisted["max_new_tokens"]);
        Assert.Null(persisted["temperature"]);
        Assert.Null(persisted["top_k"]);
        Assert.Null(persisted["allow_web_search"]);
        Assert.Null(persisted["allow_online_search"]);
        Assert.Null(persisted["api_key"]);
        Assert.Null(persisted["opencode_api_key"]);
        Assert.Null(persisted["kilo_api_key"]);
        Assert.Null(persisted["gemini_vision_api_key"]);
    }

    [Fact]
    public async Task Concurrent_saves_leave_one_complete_row_and_no_settings_file()
    {
        var (store, paths) = CreateStore();
        var current = await store.ReadAsync(CancellationToken.None);
        var saves = Enumerable.Range(1, 32)
            .Select(_ => store.SaveAsync(current, CancellationToken.None));

        await Task.WhenAll(saves);

        var persisted = JsonNode.Parse(await BusinessSqliteTestData.ReadSettingsAsync(paths))!.AsObject();
        Assert.Null(persisted["max_tokens"]);
        Assert.Null(persisted["max_new_tokens"]);
        Assert.Null(persisted["temperature"]);
        Assert.Null(persisted["top_k"]);
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(paths.SettingsFile)!, "*.tmp"));
    }

    [Fact]
    public async Task Read_retired_local_provider_fields_are_scrubbed_from_the_snapshot()
    {
        var (store, paths) = CreateStore();
        Directory.CreateDirectory(Path.GetDirectoryName(paths.SettingsFile)!);
        await File.WriteAllTextAsync(paths.SettingsFile, """
            {
              "backend": "custom",
              "ollama_model": "qwen3:8b",
              "ollama_url": "http://127.0.0.1:11434/v1",
              "lmstudio_model": "local-model",
              "lmstudio_url": "http://127.0.0.1:1234/v1",
              "custom_url": "http://10.0.0.5:8000/v1"
            }
            """);

        var snapshot = await store.ReadAsync(CancellationToken.None);

        Assert.Equal("Custom OpenAI", snapshot.Backend);
        Assert.Equal("http://10.0.0.5:8000/v1", snapshot.CustomUrl);
        Assert.Null(snapshot.Raw["ollama_model"]);
        Assert.Null(snapshot.Raw["ollama_url"]);
        Assert.Null(snapshot.Raw["lmstudio_model"]);
        Assert.Null(snapshot.Raw["lmstudio_url"]);

        await store.SaveAsync(snapshot, CancellationToken.None);
        var persisted = JsonNode.Parse(await BusinessSqliteTestData.ReadSettingsAsync(paths))!.AsObject();
        Assert.Null(persisted["ollama_model"]);
        Assert.Null(persisted["ollama_url"]);
        Assert.Null(persisted["lmstudio_model"]);
        Assert.Null(persisted["lmstudio_url"]);
    }

    [Fact]
    public async Task Save_persists_the_new_backend_fields_and_strips_custom_api_key()
    {
        var (store, paths) = CreateStore();
        Directory.CreateDirectory(Path.GetDirectoryName(paths.SettingsFile)!);
        await File.WriteAllTextAsync(paths.SettingsFile, """
            {
              "backend": "custom",
              "custom_api_key": "must-not-survive"
            }
            """);
        var current = await store.ReadAsync(CancellationToken.None);

        Assert.Null(current.Raw["custom_api_key"]);

        await store.SaveAsync(
            current with
            {
                Backend = "Custom OpenAI",
                CustomModel = "my-model",
                CustomUrl = "http://localhost:9000/v1",
            },
            CancellationToken.None);

        var persisted = JsonNode.Parse(await BusinessSqliteTestData.ReadSettingsAsync(paths))!.AsObject();
        Assert.Equal("Custom OpenAI", persisted["backend"]!.GetValue<string>());
        Assert.Equal("my-model", persisted["custom_model"]!.GetValue<string>());
        Assert.Equal("http://localhost:9000/v1", persisted["custom_url"]!.GetValue<string>());
        Assert.Null(persisted["custom_api_key"]);
    }

    [Fact]
    public async Task Read_retired_gguf_backend_migrates_to_opencode_without_legacy_model()
    {
        var (store, paths) = CreateStore();
        Directory.CreateDirectory(Path.GetDirectoryName(paths.SettingsFile)!);
        await File.WriteAllTextAsync(paths.SettingsFile, """
            {
              "backend": "llama.cpp",
              "model": "LFM2.5-2.6B-Q4_K_M.gguf"
            }
            """);

        var snapshot = await store.ReadAsync(CancellationToken.None);

        Assert.Equal("models.dev:opencode", snapshot.Backend);
        Assert.Equal("LFM2.5-2.6B-Q4_K_M.gguf", snapshot.Model);
    }

    [Fact]
    public async Task Read_uppercase_retired_gguf_backend_still_migrates_without_legacy_model()
    {
        var (store, paths) = CreateStore();
        Directory.CreateDirectory(Path.GetDirectoryName(paths.SettingsFile)!);
        await File.WriteAllTextAsync(paths.SettingsFile, """
            {
              "backend": "LLAMA.CPP",
              "model": "LFM2.5-2.6B-Q4_K_M.gguf"
            }
            """);

        var snapshot = await store.ReadAsync(CancellationToken.None);

        Assert.Equal("models.dev:opencode", snapshot.Backend);
    }

    [Fact]
    public async Task Save_never_persists_a_retired_gguf_legacy_model()
    {
        var (store, paths) = CreateStore();
        Directory.CreateDirectory(Path.GetDirectoryName(paths.SettingsFile)!);
        await File.WriteAllTextAsync(paths.SettingsFile, """
            {
              "backend": "llama.cpp",
              "model": "LFM2.5-2.6B-Q4_K_M.gguf"
            }
            """);
        var current = await store.ReadAsync(CancellationToken.None);

        await store.SaveAsync(
            current with { Backend = "models.dev:opencode" },
            CancellationToken.None);

        var persisted = JsonNode.Parse(await BusinessSqliteTestData.ReadSettingsAsync(paths))!.AsObject();
        Assert.Equal("models.dev:opencode", persisted["backend"]!.GetValue<string>());
        Assert.Null(persisted["model"]);

        // The in-memory candidate clears the dead filename too: a re-read must
        // not resurrect the .gguf value.
        var reread = await store.ReadAsync(CancellationToken.None);
        Assert.Equal(string.Empty, reread.Model);
    }

    [Fact]
    public async Task Save_rejects_overlong_model_without_changing_the_settings_row()
    {
        var (store, paths) = CreateStore();
        var current = await store.ReadAsync(CancellationToken.None);
        await store.SaveAsync(current, CancellationToken.None);
        var before = await BusinessSqliteTestData.ReadSettingsAsync(paths);

        await Assert.ThrowsAsync<ArgumentException>(() => store.SaveAsync(
            current with { Model = new string('m', 257) },
            CancellationToken.None));

        Assert.Equal(before, await BusinessSqliteTestData.ReadSettingsAsync(paths));
    }

    [Fact]
    public async Task Save_rejects_an_oversized_unknown_settings_document()
    {
        var (store, paths) = CreateStore();
        var current = await store.ReadAsync(CancellationToken.None);
        var raw = current.Raw.DeepClone().AsObject();
        raw["unknown_future_payload"] = new string('x', 1 * 1024 * 1024);

        await Assert.ThrowsAsync<InvalidDataException>(() => store.SaveAsync(
            current with { Raw = raw },
            CancellationToken.None));

        Assert.False(File.Exists(paths.SettingsFile));
    }

    [Fact]
    public async Task Read_missing_file_uses_the_compaction_defaults()
    {
        var (store, _) = CreateStore();

        var snapshot = await store.ReadAsync(CancellationToken.None);

        Assert.Equal(0.80, snapshot.CompactionTriggerRatio);
        Assert.Equal(0.62, snapshot.CompactionTargetRatio);
    }

    [Fact]
    public async Task Read_keeps_models_dev_backend()
    {
        var (store, paths) = CreateStore();
        Directory.CreateDirectory(Path.GetDirectoryName(paths.SettingsFile)!);
        await File.WriteAllTextAsync(paths.SettingsFile, """{"backend":"Models.Dev:OpenRouter"}""");

        var snapshot = await store.ReadAsync(CancellationToken.None);

        Assert.Equal("models.dev:openrouter", snapshot.Backend);
    }

    [Fact]
    public async Task Save_round_trips_provider_id()
    {
        var (store, paths) = CreateStore();
        var current = await store.ReadAsync(CancellationToken.None);
        Assert.Equal(string.Empty, current.ProviderId);

        await store.SaveAsync(current with { ProviderId = "openrouter" }, CancellationToken.None);

        var persisted = JsonNode.Parse(await BusinessSqliteTestData.ReadSettingsAsync(paths))!.AsObject();
        Assert.Equal("openrouter", persisted["provider_id"]!.GetValue<string>());

        var reloaded = await store.ReadAsync(CancellationToken.None);
        Assert.Equal("openrouter", reloaded.ProviderId);
    }

    [Fact]
    public async Task Save_round_trips_compaction_ratios()
    {
        var (store, paths) = CreateStore();
        var current = await store.ReadAsync(CancellationToken.None);

        await store.SaveAsync(
            current with
            {
                CompactionTriggerRatio = 0.75,
                CompactionTargetRatio = 0.50,
            },
            CancellationToken.None);

        var persisted = JsonNode.Parse(await BusinessSqliteTestData.ReadSettingsAsync(paths))!.AsObject();
        Assert.Equal(0.75, persisted["compaction_trigger_ratio"]!.GetValue<double>());
        Assert.Equal(0.50, persisted["compaction_target_ratio"]!.GetValue<double>());

        var reloaded = await store.ReadAsync(CancellationToken.None);
        Assert.Equal(0.75, reloaded.CompactionTriggerRatio);
        Assert.Equal(0.50, reloaded.CompactionTargetRatio);
    }

    [Fact]
    public async Task Save_round_trips_the_compaction_trigger_tokens_and_null_removes_them()
    {
        var (store, paths) = CreateStore();
        var current = await store.ReadAsync(CancellationToken.None);
        Assert.Null(current.CompactionTriggerTokens);

        await store.SaveAsync(current with { CompactionTriggerTokens = 400_000 }, CancellationToken.None);

        var persisted = JsonNode.Parse(await BusinessSqliteTestData.ReadSettingsAsync(paths))!.AsObject();
        Assert.Equal(400_000, persisted["compaction_trigger_tokens"]!.GetValue<long>());
        var reloaded = await store.ReadAsync(CancellationToken.None);
        Assert.Equal(400_000, reloaded.CompactionTriggerTokens);

        await store.SaveAsync(reloaded with { CompactionTriggerTokens = null }, CancellationToken.None);

        persisted = JsonNode.Parse(await BusinessSqliteTestData.ReadSettingsAsync(paths))!.AsObject();
        Assert.False(persisted.ContainsKey("compaction_trigger_tokens"));
        Assert.Null((await store.ReadAsync(CancellationToken.None)).CompactionTriggerTokens);
    }

    [Fact]
    public async Task The_subagent_trigger_is_stored_apart_from_the_run_trigger()
    {
        var (store, paths) = CreateStore();
        var current = await store.ReadAsync(CancellationToken.None);
        Assert.Null(current.SubagentCompactionTriggerTokens);

        await store.SaveAsync(current with { SubagentCompactionTriggerTokens = 120_000 }, CancellationToken.None);

        var persisted = JsonNode.Parse(await BusinessSqliteTestData.ReadSettingsAsync(paths))!.AsObject();
        Assert.Equal(120_000, persisted["subagent_compaction_trigger_tokens"]!.GetValue<long>());
        Assert.False(persisted.ContainsKey("compaction_trigger_tokens"));
        var reloaded = await store.ReadAsync(CancellationToken.None);
        Assert.Equal(120_000, reloaded.SubagentCompactionTriggerTokens);
        Assert.Null(reloaded.CompactionTriggerTokens);

        await store.SaveAsync(reloaded with { SubagentCompactionTriggerTokens = 5 }, CancellationToken.None);

        persisted = JsonNode.Parse(await BusinessSqliteTestData.ReadSettingsAsync(paths))!.AsObject();
        Assert.False(persisted.ContainsKey("subagent_compaction_trigger_tokens"));
    }

    [Theory]
    [InlineData("31999")]
    [InlineData("-1")]
    [InlineData("100000001")]
    [InlineData("400000.5")]
    [InlineData("\"400000\"")]
    [InlineData("true")]
    public async Task Read_an_invalid_compaction_trigger_tokens_value_as_automatic(string node)
    {
        var (store, paths) = CreateStore();
        Directory.CreateDirectory(Path.GetDirectoryName(paths.SettingsFile)!);
        await File.WriteAllTextAsync(paths.SettingsFile,
            $$"""{"compaction_trigger_tokens": {{node}}, "subagent_compaction_trigger_tokens": {{node}}}""");

        var snapshot = await store.ReadAsync(CancellationToken.None);

        Assert.Null(snapshot.CompactionTriggerTokens);
        Assert.Null(snapshot.SubagentCompactionTriggerTokens);
    }

    [Fact]
    public async Task Save_an_out_of_range_compaction_trigger_tokens_value_persists_automatic()
    {
        var (store, paths) = CreateStore();
        var current = await store.ReadAsync(CancellationToken.None);

        await store.SaveAsync(current with { CompactionTriggerTokens = 5 }, CancellationToken.None);

        var persisted = JsonNode.Parse(await BusinessSqliteTestData.ReadSettingsAsync(paths))!.AsObject();
        Assert.False(persisted.ContainsKey("compaction_trigger_tokens"));
    }

    [Theory]
    [InlineData(0.0, 0.62)]
    [InlineData(1.5, 0.62)]
    [InlineData(1.0, 0.62)]
    [InlineData(0.62, 0.62)]
    [InlineData(0.50, 0.62)]
    [InlineData(double.NaN, 0.62)]
    [InlineData(double.PositiveInfinity, 0.62)]
    [InlineData(0.80, 0.0)]
    [InlineData(0.80, 1.5)]
    [InlineData(0.80, 1.0)]
    [InlineData(0.80, 0.80)]
    [InlineData(0.80, double.NaN)]
    [InlineData(0.80, double.PositiveInfinity)]
    public async Task Read_invalid_compaction_ratios_fall_back_to_defaults(
        double triggerRatio,
        double targetRatio)
    {
        var (store, paths) = CreateStore();
        Directory.CreateDirectory(Path.GetDirectoryName(paths.SettingsFile)!);
        var triggerNode = double.IsNaN(triggerRatio) || double.IsInfinity(triggerRatio)
            ? "null"
            : triggerRatio.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var targetNode = double.IsNaN(targetRatio) || double.IsInfinity(targetRatio)
            ? "null"
            : targetRatio.ToString(System.Globalization.CultureInfo.InvariantCulture);
        await File.WriteAllTextAsync(paths.SettingsFile, $$"""
            {
              "compaction_trigger_ratio": {{triggerNode}},
              "compaction_target_ratio": {{targetNode}}
            }
            """);

        var snapshot = await store.ReadAsync(CancellationToken.None);

        Assert.Equal(0.80, snapshot.CompactionTriggerRatio);
        Assert.Equal(0.62, snapshot.CompactionTargetRatio);
    }

    [Fact]
    public async Task Read_missing_compaction_ratios_fall_back_to_defaults()
    {
        var (store, paths) = CreateStore();
        Directory.CreateDirectory(Path.GetDirectoryName(paths.SettingsFile)!);
        await File.WriteAllTextAsync(paths.SettingsFile, """
            {
              "backend": "kilo"
            }
            """);

        var snapshot = await store.ReadAsync(CancellationToken.None);

        Assert.Equal(0.80, snapshot.CompactionTriggerRatio);
        Assert.Equal(0.62, snapshot.CompactionTargetRatio);
    }

    [Fact]
    public async Task Read_trigger_at_exactly_one_falls_back_to_defaults()
    {
        var (store, paths) = CreateStore();
        Directory.CreateDirectory(Path.GetDirectoryName(paths.SettingsFile)!);
        await File.WriteAllTextAsync(paths.SettingsFile, """
            {
              "compaction_trigger_ratio": 1.0,
              "compaction_target_ratio": 0.50
            }
            """);

        var snapshot = await store.ReadAsync(CancellationToken.None);

        Assert.Equal(0.80, snapshot.CompactionTriggerRatio);
        Assert.Equal(0.62, snapshot.CompactionTargetRatio);
    }

    [Fact]
    public async Task Read_trigger_just_below_one_is_accepted()
    {
        var (store, paths) = CreateStore();
        Directory.CreateDirectory(Path.GetDirectoryName(paths.SettingsFile)!);
        await File.WriteAllTextAsync(paths.SettingsFile, """
            {
              "compaction_trigger_ratio": 0.99,
              "compaction_target_ratio": 0.50
            }
            """);

        var snapshot = await store.ReadAsync(CancellationToken.None);

        Assert.Equal(0.99, snapshot.CompactionTriggerRatio);
        Assert.Equal(0.50, snapshot.CompactionTargetRatio);
    }

    [Theory]
    [InlineData(0.0, 0.50)]
    [InlineData(1.0, 0.50)]
    [InlineData(1.5, 0.50)]
    [InlineData(0.50, 0.62)]
    [InlineData(0.80, 0.0)]
    [InlineData(0.80, 1.5)]
    public async Task Save_invalid_compaction_ratios_persist_defaults(
        double triggerRatio,
        double targetRatio)
    {
        var (store, paths) = CreateStore();
        var current = await store.ReadAsync(CancellationToken.None);

        await store.SaveAsync(
            current with
            {
                CompactionTriggerRatio = triggerRatio,
                CompactionTargetRatio = targetRatio,
            },
            CancellationToken.None);

        var persisted = JsonNode.Parse(await BusinessSqliteTestData.ReadSettingsAsync(paths))!.AsObject();
        Assert.Equal(0.80, persisted["compaction_trigger_ratio"]!.GetValue<double>());
        Assert.Equal(0.62, persisted["compaction_target_ratio"]!.GetValue<double>());

        var reloaded = await store.ReadAsync(CancellationToken.None);
        Assert.Equal(0.80, reloaded.CompactionTriggerRatio);
        Assert.Equal(0.62, reloaded.CompactionTargetRatio);
    }

    private static (SettingsStore Store, DataPaths Paths) CreateStore()
    {
        var root = Path.Combine(Path.GetTempPath(), "ru-settings-tests", Guid.NewGuid().ToString("N"));
        var paths = new DataPaths(Path.Combine(root, "settings.json"),
            Path.Combine(root, "sessions"),
            Path.Combine(root, "activity.jsonl"));
        return (new SettingsStore(paths), paths);
    }
}
