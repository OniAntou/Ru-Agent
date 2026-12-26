using System.Text.RegularExpressions;
using System.Xml.Linq;
using RuApp.Services;
using Xunit;

namespace RuApp.Tests;

public sealed class StudioDarkPaletteConsistencyTests
{
    private static string Hex(Windows.UI.Color color) => $"#{color.R:X2}{color.G:X2}{color.B:X2}";

    [Fact]
    public void DefaultPacksKeepMeteorIndependent()
    {
        var meteor = RuThemePalettes.PaletteFor(UiTheme.DarkMeteorShower);
        Assert.Equal(new[] { "#16181D", "#111317", "#20232A", "#F1F5F9", "#94A3B8", "#334155", "#282D37" },
            new[] { meteor.Canvas, meteor.Sidebar, meteor.Surface, meteor.Ink, meteor.Muted, meteor.Line, meteor.AccentSoft }.Select(Hex));
        Assert.Equal("#E2E8F0", Hex(meteor.Accent));
        Assert.Same(RuThemePalettes.StudioDark, RuThemePalettes.PaletteFor(UiTheme.Dark));
        Assert.Same(RuThemePalettes.StudioLight, RuThemePalettes.PaletteFor(UiTheme.Light));
        Assert.NotEqual(meteor.Canvas, RuThemePalettes.StudioDark.Canvas);
    }

    [Fact]
    public void NebulaPackIsItsOwnNavySet()
    {
        var nebula = RuThemePalettes.PaletteFor(UiTheme.Nebula);
        Assert.Equal(new[] { "#0B1022", "#090D1C", "#151C36", "#EEF2FF", "#97A3C4", "#2A3558", "#1F2A4D", "#DCE6FF" },
            new[] { nebula.Canvas, nebula.Sidebar, nebula.Surface, nebula.Ink, nebula.Muted, nebula.Line, nebula.AccentSoft, nebula.Accent }.Select(Hex));
        Assert.True(RuThemePalettes.IsDark(UiTheme.Nebula));
    }

    [Fact]
    public void StudioDarkIsTheGraphitePalette()
    {
        var palette = RuThemePalettes.StudioDark;

        Assert.Equal(new[]
        {
            "#151619", "#0D0E10", "#24262C", "#E3E5E9", "#9DA3AE", "#3A3E47",
            "#7AA2F7", "#30333B", "#93B4F9", "#5F87DB",
            "#34D399", "#FBBF24", "#F87171", "#38BDF8", "#C084FC", "#F472B6",
            "#7AA2F7", "#93B4F9", "#5F87DB",
            "#7AA2F7", "#93B4F9", "#7AA2F7", "#93B4F9",
        }, new[]
        {
            palette.Canvas, palette.Sidebar, palette.Surface, palette.Ink, palette.Muted, palette.Line,
            palette.Accent, palette.AccentSoft, palette.AccentHover, palette.AccentPressed,
            palette.Success, palette.Warning, palette.Danger, palette.Info, palette.Violet, palette.Pink,
            palette.ToggleOn, palette.ToggleOver, palette.TogglePressed,
            palette.SliderValue, palette.SliderValueOver, palette.SliderThumb, palette.SliderThumbOver,
        }.Select(Hex));

        Assert.Equal(palette.Accent, palette.ToggleOn);
        Assert.Equal(palette.AccentHover, palette.ToggleOver);
        Assert.Equal(palette.AccentPressed, palette.TogglePressed);
        Assert.Equal(palette.Accent, palette.SliderValue);
        Assert.Equal(palette.AccentHover, palette.SliderValueOver);
        Assert.Equal(palette.Accent, palette.SliderThumb);
        Assert.Equal(palette.AccentHover, palette.SliderThumbOver);
        Assert.True(AppearancePalette.RelativeLuminance(palette.Sidebar) < AppearancePalette.RelativeLuminance(palette.Canvas));
        Assert.True(AppearancePalette.RelativeLuminance(palette.Canvas) < AppearancePalette.RelativeLuminance(palette.Surface));
        Assert.True(AppearancePalette.RelativeLuminance(palette.Surface) < AppearancePalette.RelativeLuminance(palette.AccentSoft));
        Assert.True(AppearancePalette.RelativeLuminance(palette.AccentSoft) < AppearancePalette.RelativeLuminance(palette.Line));
    }

    [Fact]
    public void StartupAndRuntimeDefaultPacksAgreeAndDarkUsesColorResources()
    {
        var key = XNamespace.Get("http://schemas.microsoft.com/winfx/2006/xaml") + "Key";
        foreach (var (themeName, theme) in new[] { ("Light", UiTheme.Light), ("Dark", UiTheme.Dark) })
        {
            var themeDictionary = XDocument.Load(GuiSource.Path("App.xaml")).Descendants()
                .Single(element => element.Name.LocalName == "ResourceDictionary" && (string?)element.Attribute(key) == themeName);
            var startupValues = themeDictionary.Elements()
                .Where(element => element.Name.LocalName == "Color")
                .ToDictionary(element => (string)element.Attribute(key)!, element => element.Value.Trim());
            var runtimePalette = RuThemePalettes.PaletteFor(theme);
            var colors = new Dictionary<string, Windows.UI.Color>
            {
                ["RuCanvasColor"] = runtimePalette.Canvas, ["RuSidebarColor"] = runtimePalette.Sidebar,
                ["RuSurfaceColor"] = runtimePalette.Surface, ["RuInkColor"] = runtimePalette.Ink,
                ["RuMutedColor"] = runtimePalette.Muted, ["RuLineColor"] = runtimePalette.Line,
                ["RuAccentColor"] = runtimePalette.Accent, ["RuAccentSoftColor"] = runtimePalette.AccentSoft,
                ["RuAccentHoverColor"] = runtimePalette.AccentHover, ["RuAccentPressedColor"] = runtimePalette.AccentPressed,
                ["RuSuccessColor"] = runtimePalette.Success, ["RuWarningColor"] = runtimePalette.Warning,
                ["RuDangerColor"] = runtimePalette.Danger, ["RuInfoColor"] = runtimePalette.Info,
                ["RuVioletColor"] = runtimePalette.Violet, ["RuPinkColor"] = runtimePalette.Pink,
            };
            foreach (var (name, color) in colors)
                Assert.Equal(Hex(color), startupValues[name]);
        }

        var palette = RuThemePalettes.StudioDark;
        var dark = XDocument.Load(GuiSource.Path("App.xaml")).Descendants()
            .Single(element => element.Name.LocalName == "ResourceDictionary" && (string?)element.Attribute(key) == "Dark");
        var darkColors = dark.Elements()
            .Where(element => element.Name.LocalName == "Color")
            .ToDictionary(element => (string)element.Attribute(key)!, element => element.Value.Trim());
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var element in dark.Elements())
        {
            string name = (string)element.Attribute(key)!;
            if (element.Name.LocalName == "Color")
            {
                values[name] = element.Value.Trim();
            }
            else if (element.Name.LocalName == "SolidColorBrush")
            {
                string color = ((string?)element.Attribute("Color") ?? string.Empty).Trim();
                var reference = Regex.Match(color, @"^\{ThemeResource (Ru\w+Color)\}$");
                values[name] = reference.Success ? darkColors[reference.Groups[1].Value] : color;
            }
        }

        // Every opaque Dark brush token reuses the Ru* color it names.
        foreach (var brush in dark.Elements().Where(element => element.Name.LocalName == "SolidColorBrush"))
        {
            string? color = ((string?)brush.Attribute("Color"))?.Trim();
            if (color == "Transparent") continue;
            var reference = Regex.Match(color ?? string.Empty, @"^\{ThemeResource (Ru\w+Color)\}$");
            Assert.True(reference.Success, $"{brush.Attribute(key)} should reference a Ru* color resource, got {color}.");
            Assert.True(darkColors.ContainsKey(reference.Groups[1].Value), $"{brush.Attribute(key)} references missing {reference.Groups[1].Value}.");
        }

        foreach (var name in new[] { "ButtonBackgroundPointerOver", "ListViewItemBackgroundPointerOver" })
            Assert.Equal(values["RuSurfaceColor"], values[name]);
        Assert.Equal(values["RuAccentSoftColor"], values["ButtonBackgroundPressed"]);
        Assert.Equal(values["RuAccentSoftColor"], values["ListViewItemBackgroundSelected"]);
        Assert.Equal(values["RuLineColor"], values["ListViewItemBackgroundSelectedPointerOver"]);
        Assert.Equal(values["RuInkColor"], values["ButtonForegroundPointerOver"]);
        Assert.Equal(values["RuAccentColor"], values["ToggleSwitchFillOn"]);
        Assert.Equal(values["RuAccentHoverColor"], values["ToggleSwitchFillOnPointerOver"]);
        Assert.Equal(values["RuAccentPressedColor"], values["ToggleSwitchFillOnPressed"]);
        Assert.Equal(values["RuAccentColor"], values["SliderTrackValueFill"]);
        Assert.Equal(values["RuAccentHoverColor"], values["SliderThumbBackgroundPointerOver"]);
        Assert.Equal(values["RuAccentColor"], values["ComboBoxItemPillFillBrush"]);
        Assert.Equal(values["RuCanvasColor"], values["ComboBoxBackground"]);
        Assert.Equal(values["RuAccentSoftColor"], values["ComboBoxBackgroundPointerOver"]);
        Assert.Equal(values["RuLineColor"], values["ComboBoxBackgroundPressed"]);
        Assert.Equal(values["RuLineColor"], values["ComboBoxBorderBrush"]);
        Assert.Equal(values["RuAccentColor"], values["ComboBoxBorderBrushPressed"]);
        Assert.Equal(values["RuSurfaceColor"], values["ComboBoxDropDownBackground"]);
        Assert.Equal(values["RuMutedColor"], values["ComboBoxPlaceHolderForeground"]);
        Assert.Equal(values["RuInkColor"], values["ComboBoxItemForeground"]);
        Assert.Equal(values["RuAccentSoftColor"], values["ComboBoxItemBackgroundPointerOver"]);
        Assert.Equal(values["RuLineColor"], values["ComboBoxItemBackgroundPressed"]);
        Assert.Equal(values["RuAccentSoftColor"], values["ComboBoxItemBackgroundSelected"]);
        Assert.Equal(values["RuLineColor"], values["ComboBoxItemBackgroundSelectedPointerOver"]);
        Assert.Equal(values["RuAccentSoftColor"], values["MenuFlyoutItemBackgroundPointerOver"]);
        Assert.Equal(values["RuLineColor"], values["MenuFlyoutItemBackgroundPressed"]);
        Assert.Equal(values["RuAccentSoftColor"], values["MenuFlyoutSubItemBackgroundPointerOver"]);
        Assert.Equal(values["RuLineColor"], values["MenuFlyoutSubItemBackgroundPressed"]);
        Assert.Equal(values["RuAccentSoftColor"], values["MenuFlyoutSubItemBackgroundSubMenuOpened"]);

        Assert.NotEqual(values["ComboBoxDropDownBackground"], values["ComboBoxItemBackgroundPointerOver"]);
        Assert.NotEqual(values["ComboBoxItemBackgroundPointerOver"], values["ComboBoxItemBackgroundPressed"]);
        Assert.NotEqual(palette.Surface, palette.AccentSoft);
        Assert.NotEqual(palette.AccentSoft, palette.Line);
    }
}
