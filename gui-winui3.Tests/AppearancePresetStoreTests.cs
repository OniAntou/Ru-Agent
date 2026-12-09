using System.Text;
using RuApp.Services;
using Xunit;

namespace RuApp.Tests;

public sealed class AppearancePresetStoreTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "ru-preset-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true);
    }

    [Theory]
    [InlineData("  Night   work ", "Night work")]
    [InlineData("a\tb\r\nc", "abc")]
    [InlineData("   ", null)]
    [InlineData(null, null)]
    public void Names_are_one_clean_line(string? input, string? expected)
    {
        Assert.Equal(expected, AppearancePresetStore.NormalizeName(input));
    }

    [Fact]
    public void A_long_name_is_cut_to_the_limit()
    {
        var name = AppearancePresetStore.NormalizeName(new string('x', 200));

        Assert.Equal(AppearancePresetStore.MaximumNameLength, name!.Length);
    }

    [Fact]
    public void A_captured_look_leaves_out_the_background()
    {
        var look = new AppearancePreferences
        {
            BackgroundKind = AppearanceBackgroundKind.Image,
            BackgroundFile = "bg-0123456789abcdef.png",
            PanelOpacity = 0.4,
            FontScale = 1.25,
        };

        var preset = AppearancePresetStore.Capture("Mine", look);

        Assert.Equal(AppearanceBackgroundKind.None, preset.Look.BackgroundKind);
        Assert.Null(preset.Look.BackgroundFile);
        Assert.Equal(1.25, preset.Look.FontScale);
    }

    [Fact]
    public void Applying_a_preset_keeps_this_machines_background()
    {
        var current = new AppearancePreferences
        {
            BackgroundKind = AppearanceBackgroundKind.None,
            PanelOpacity = 0.5,
            ShowMessageRail = true,
        };
        var preset = new AppearancePreset("Minimal", new AppearancePreferences { ShowMessageRail = false, FontScale = 0.9 });

        var applied = AppearancePresetStore.Apply(current, preset);

        Assert.False(applied.ShowMessageRail);
        Assert.Equal(0.9, applied.FontScale);
        Assert.Equal(0.5, applied.PanelOpacity);
    }

    [Fact]
    public void Saving_replaces_a_name_case_insensitively_and_refuses_built_in_names()
    {
        var first = AppearancePresetStore.With([], "Mine", new AppearancePreferences { FontScale = 1.1 })!;
        var second = AppearancePresetStore.With(first, "mine", new AppearancePreferences { FontScale = 1.25 })!;

        Assert.Single(second);
        Assert.Equal(1.25, second[0].Look.FontScale);
        Assert.Null(AppearancePresetStore.With(first, "compact", AppearancePreferences.Default));
        Assert.Null(AppearancePresetStore.With(first, "  ", AppearancePreferences.Default));
    }

    [Fact]
    public void The_list_is_capped()
    {
        IReadOnlyList<AppearancePreset> presets = [];
        for (int i = 0; i < AppearancePresetStore.MaximumPresets; i++)
        {
            presets = AppearancePresetStore.With(presets, $"Look {i}", AppearancePreferences.Default)!;
        }

        Assert.Null(AppearancePresetStore.With(presets, "One more", AppearancePreferences.Default));
        Assert.NotNull(AppearancePresetStore.With(presets, "Look 3", AppearancePreferences.Default));
    }

    [Fact]
    public void Presets_round_trip_through_the_file()
    {
        var store = new AppearancePresetStore(Path.Combine(_directory, "presets.json"));
        var saved = AppearancePresetStore.With([], "Night", new AppearancePreferences
        {
            FontScale = 1.1,
            CornerStyle = AppearanceCornerStyle.Round,
            DarkColors = new AppearanceColorSet(Canvas: "#101010"),
            ShowThemeButton = false,
        })!;

        Assert.True(store.TrySave(saved));
        var loaded = store.Load();

        var preset = Assert.Single(loaded);
        Assert.Equal("Night", preset.Name);
        Assert.Equal(1.1, preset.Look.FontScale);
        Assert.Equal(AppearanceCornerStyle.Round, preset.Look.CornerStyle);
        Assert.Equal("#101010", preset.Look.DarkColors.Canvas);
        Assert.False(preset.Look.ShowThemeButton);
    }

    [Fact]
    public void A_hand_edited_file_passes_every_gate()
    {
        var json = """
        {"presets":[
          {"name":"  Ok\tName ","look":{"uiFont":"C:\\evil.ttf","fontScale":99,"backgroundKind":"image","backgroundFile":"x.png"}},
          {"name":"okname","look":{}},
          {"name":"Compact","look":{}},
          {"name":"","look":{}},
          {"name":"No look"},
          null
        ]}
        """;

        var loaded = AppearancePresetStore.Parse(Encoding.UTF8.GetBytes(json));

        var preset = Assert.Single(loaded);
        Assert.Equal("OkName", preset.Name);
        Assert.Null(preset.Look.UiFont);
        Assert.Equal(AppearancePreferences.MaximumFontScale, preset.Look.FontScale);
        Assert.Null(preset.Look.BackgroundFile);
    }

    [Fact]
    public void A_missing_or_broken_file_means_no_saved_presets()
    {
        var path = Path.Combine(_directory, "presets.json");
        Assert.Empty(new AppearancePresetStore(path).Load());

        Directory.CreateDirectory(_directory);
        File.WriteAllText(path, "{ not json");
        Assert.Empty(new AppearancePresetStore(path).Load());
    }
}
