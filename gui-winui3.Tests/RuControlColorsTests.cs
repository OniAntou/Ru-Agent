using RuApp.Services;
using Xunit;

namespace RuApp.Tests;

/// <summary>Stock WinUI controls take their colors from the active pack, never the Windows accent.</summary>
public sealed class RuControlColorsTests
{
    [Theory]
    [InlineData(UiTheme.Light)]
    [InlineData(UiTheme.Dark)]
    [InlineData(UiTheme.DarkMeteorShower)]
    [InlineData(UiTheme.Nebula)]
    public void Accent_surfaces_follow_the_pack(UiTheme theme)
    {
        var palette = RuThemePalettes.PaletteFor(theme);
        var colors = RuControlColors.For(palette);

        Assert.Equal(palette.Ink, colors["TextControlBorderBrushFocused"]);
        Assert.Equal(palette.Accent, colors["CheckBoxCheckBackgroundFillChecked"]);
        Assert.Equal(palette.Ink, colors["ProgressBarForeground"]);
        Assert.Equal(palette.Ink, colors["ProgressRingForegroundThemeBrush"]);
        Assert.Equal(palette.AccentSoft, colors["ToggleButtonBackgroundChecked"]);
        // Text and glyphs sitting on an accent fill use the dark canvas, not the pale ink.
        Assert.Equal(palette.Canvas, colors["AccentButtonForeground"]);
        Assert.Equal(palette.Canvas, colors["CheckBoxCheckGlyphForegroundChecked"]);
        Assert.Equal(palette.Canvas, colors["ToggleSwitchKnobFillOn"]);
    }

    [Fact]
    public void Graphite_dark_keeps_hover_pressed_and_selected_on_separate_steps()
    {
        var palette = RuThemePalettes.StudioDark;

        Assert.Equal(palette.Accent, palette.ToggleOn);
        Assert.Equal(palette.AccentHover, palette.ToggleOver);
        Assert.Equal(palette.AccentPressed, palette.TogglePressed);
        Assert.NotEqual(palette.Surface, palette.AccentSoft);
        Assert.NotEqual(palette.AccentSoft, palette.Line);
    }
}
