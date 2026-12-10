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
    }
}
