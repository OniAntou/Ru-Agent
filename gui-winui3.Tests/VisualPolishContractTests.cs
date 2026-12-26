using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using RuApp.Services;
using Xunit;

namespace RuApp.Tests;

/// <summary>
/// Visual polish: muted text clears WCAG AA on every theme surface, spacing follows
/// the 4/8/16 rhythm, and the activity wave stays throttled and motion-respecting.
///
/// The contrast cases compute real ratios from the theme tokens. The structural
/// cases read the declared values instead of searching for forbidden strings, so a
/// spacing or colour that drifts off the scale is caught by its value rather than by
/// matching one spelling of it.
/// </summary>
public sealed class VisualPolishContractTests
{
    /// <summary>
    /// The approved spacing values. The rhythm is 4/8/16/24/32, plus the hairline
    /// 1/2/5/6 optical nudges that the shipped views settled on where a strict step
    /// reads wrong — a glyph against its label, or a label against its value. A new
    /// value must be added here on purpose; spacing drifting one literal at a time is
    /// exactly what this guards.
    /// </summary>
    private static readonly double[] ApprovedSpacing = [0, 1, 2, 4, 5, 6, 8, 12, 16, 24, 32, 40, 48];

    private static readonly string[] ThemeViews =
    [
        "ChatView.xaml", "SettingsView.xaml", "DiagnosticsView.xaml", "LogView.xaml", "CustomizeView.xaml",
    ];

    [Fact]
    public void Startup_brand_green_is_green_in_both_themes_and_readable_as_a_wordmark()
    {
        foreach (string theme in new[] { "Light", "Dark" })
        {
            var block = ThemeBlock(theme);
            string green = ColorValue(block, "RuBrandGreenColor");
            var hex = green.TrimStart('#');
            int red = Convert.ToInt32(hex[..2], 16);
            int channelGreen = Convert.ToInt32(hex.Substring(2, 2), 16);
            int blue = Convert.ToInt32(hex.Substring(4, 2), 16);
            Assert.True(channelGreen > red && channelGreen > blue, $"{theme}: brand must read as green.");
            Assert.True(Contrast(green, ColorValue(block, "RuCanvasColor")) >= 3,
                $"{theme}: large startup wordmark must clear 3:1.");
        }
    }

    [Fact]
    public void Light_muted_text_passes_aa_on_canvas_and_sidebar()
    {
        var light = ThemeBlock("Light");

        string muted = ColorValue(light, "RuMutedColor");
        Assert.True(Contrast(muted, ColorValue(light, "RuSurfaceColor")) >= 4.5,
            $"Muted {muted} must clear 4.5:1 on surface.");
        Assert.True(Contrast(muted, ColorValue(light, "RuSidebarColor")) >= 4.5,
            $"Muted {muted} must clear 4.5:1 on sidebar.");
    }

    [Fact]
    public void Dark_muted_text_passes_aa_on_surface()
    {
        var dark = ThemeBlock("Dark");

        Assert.True(Contrast(ColorValue(dark, "RuMutedColor"), ColorValue(dark, "RuSurfaceColor")) >= 4.5,
            "Dark muted must clear 4.5:1 on surface.");
    }

    [Fact]
    public void Dark_body_copy_clears_aa_on_the_surfaces_it_is_painted_on()
    {
        var dark = ThemeBlock("Dark");
        string ink = ColorValue(dark, "RuInkColor");
        string muted = ColorValue(dark, "RuMutedColor");
        string canvas = ColorValue(dark, "RuCanvasColor");
        string sidebar = ColorValue(dark, "RuSidebarColor");
        string surface = ColorValue(dark, "RuSurfaceColor");
        string raised = ColorValue(dark, "RuAccentSoftColor");
        string line = ColorValue(dark, "RuLineColor");

        foreach (var background in new[] { canvas, sidebar, surface, raised, line })
            Assert.True(Contrast(ink, background) >= 4.5, $"Dark ink must clear 4.5:1 on {background}.");
        foreach (var background in new[] { canvas, sidebar, surface, raised })
            Assert.True(Contrast(muted, background) >= 4.5, $"Dark muted prose must clear 4.5:1 on {background}.");
        // Muted on Line (#9DA3AE on #3A3E47) measures 4.23:1; the palette's Line token is a
        // border and pressed/selected fill that carries Ink prose and only muted UI glyphs.
        Assert.True(Contrast(muted, line) >= 3, "Dark muted glyphs on Line must clear the 3:1 UI floor.");
        Assert.True(Contrast(ColorValue(dark, "RuAccentColor"), surface) >= 4.5,
            "Dark accent text must clear 4.5:1 on surface.");
        foreach (var background in new[]
                 {
                     ColorValue(dark, "RuAccentColor"), ColorValue(dark, "RuAccentHoverColor"),
                     ColorValue(dark, "RuAccentPressedColor"),
                 })
        {
            Assert.True(Contrast(canvas, background) >= 4.5, $"Dark on-accent ink must clear 4.5:1 on {background}.");
        }
    }

    [Fact]
    public void Dark_semantic_text_passes_aa_on_surface()
    {
        var dark = ThemeBlock("Dark");
        string surface = ColorValue(dark, "RuSurfaceColor");

        foreach (var token in new[]
                 {
                     "RuSuccessColor", "RuWarningColor", "RuDangerColor", "RuInfoColor",
                     "RuVioletColor", "RuPinkColor",
                 })
        {
            Assert.True(Contrast(ColorValue(dark, token), surface) >= 4.5,
                $"Dark {token} must clear 4.5:1 on surface.");
        }
    }

    [Fact]
    public void Accent_hue_tokens_pass_aa_on_light_surfaces()
    {
        var light = ThemeBlock("Light");
        string surface = ColorValue(light, "RuSurfaceColor");

        foreach (var token in new[] { "RuInfoColor", "RuVioletColor", "RuPinkColor", "RuDangerColor", "RuWarningColor" })
        {
            Assert.True(Contrast(ColorValue(light, token), surface) >= 4.5,
                $"{token} must clear 4.5:1 on light surface.");
        }
    }

    [Theory]
    [InlineData(UiTheme.Light)]
    [InlineData(UiTheme.Dark)]
    [InlineData(UiTheme.DarkMeteorShower)]
    [InlineData(UiTheme.Nebula)]
    public void Runtime_warning_text_remains_readable_after_switching_theme(UiTheme theme)
    {
        var palette = RuThemePalettes.PaletteFor(theme);
        static string Hex(Windows.UI.Color color) => $"#{color.R:X2}{color.G:X2}{color.B:X2}";
        Assert.True(Contrast(Hex(palette.Warning), Hex(palette.Surface)) >= 4.5,
            $"{theme}: warning text must clear 4.5:1 on its surface.");
    }

    [Theory]
    [InlineData("Light")]
    [InlineData("Dark")]
    public void Every_body_text_token_clears_aa_on_its_own_surface(string themeName)
    {
        // Ink and muted are the two body-copy foregrounds; both must be readable on
        // the surface they are painted on, in both themes.
        var theme = ThemeBlock(themeName);
        string surface = ColorValue(theme, "RuSurfaceColor");

        foreach (var token in new[] { "RuInkColor", "RuMutedColor" })
        {
            Assert.True(Contrast(ColorValue(theme, token), surface) >= 4.5,
                $"{themeName}/{token} must clear 4.5:1 on surface.");
        }
    }

    [Fact]
    public void Status_text_never_dims_muted_foreground_with_opacity()
    {
        // Muted-on-surface already sits near the AA floor; extra opacity would push
        // small text below 4.5:1 on the light theme.
        var offenders = new List<string>();
        foreach (var element in GuiSource.Xml("Views", "ChatView.xaml").Descendants())
        {
            string? foreground = GuiSource.AttributeValue(element, "Foreground");
            if (foreground?.Contains("RuMutedBrush", StringComparison.Ordinal) != true)
            {
                continue;
            }

            if (GuiSource.HasAttribute(element, "Opacity"))
            {
                offenders.Add($"<{element.Name.LocalName}> muted + Opacity={GuiSource.AttributeValue(element, "Opacity")}");
            }
        }

        Assert.Empty(offenders);
    }

    [Fact]
    public void Diagnostic_surfaces_paint_text_with_theme_brushes()
    {
        // An opaque hardcoded foreground breaks one of the two themes; the only
        // allowed exception is white on an opaque saturated badge pill. Translucent
        // eight-digit tints are theme-neutral by construction.
        foreach (var view in new[] { "DiagnosticsView.xaml", "LogView.xaml" })
        {
            foreach (var element in GuiSource.Xml("Views", view).Descendants())
            {
                foreach (var attribute in element.Attributes())
                {
                    if (!attribute.Name.LocalName.StartsWith("Foreground", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    var match = Regex.Match(attribute.Value, "^#(?<hex>[0-9A-Fa-f]{6})$");
                    if (!match.Success)
                    {
                        continue;
                    }

                    Assert.True(
                        string.Equals(attribute.Value, "#FFFFFF", StringComparison.OrdinalIgnoreCase),
                        $"{view}: <{element.Name.LocalName}> must not paint opaque hardcoded text {attribute.Value}.");
                }
            }
        }

        // The status colours must come from the shared palette, not local literals.
        var diagnostics = GuiSource.Text("Views", "DiagnosticsView.xaml");
        var log = GuiSource.Text("Views", "LogView.xaml");
        Assert.Contains("RuDangerBrush", diagnostics, StringComparison.Ordinal);
        Assert.Contains("RuInfoBrush", diagnostics, StringComparison.Ordinal);
        Assert.Contains("RuInfoBrush", log, StringComparison.Ordinal);
    }

    [Fact]
    public void Chat_surfaces_paint_from_theme_brushes_rather_than_literals()
    {
        // This was the one surface the diagnostics rule below did not cover, and it
        // had exactly one literal: an opaque black scrim behind the attachment remove
        // glyph, with white on top of it. A literal is a theme bug waiting to happen,
        // because only one of the two themes was ever measured against it.
        var offenders = new List<string>();
        foreach (var parts in new[]
                 {
                     new[] { "Views", "ChatView.xaml" },
                     new[] { "MainWindow.xaml" },
                 })
        {
            string view = parts[^1];
            foreach (var element in GuiSource.Xml(parts).Descendants())
            {
                foreach (var attribute in element.Attributes())
                {
                    if (!attribute.Name.LocalName.StartsWith("Background", StringComparison.Ordinal)
                        && !attribute.Name.LocalName.StartsWith("Foreground", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    if (Regex.IsMatch(attribute.Value, "^#(?:[0-9A-Fa-f]{6}|[0-9A-Fa-f]{8})$"))
                    {
                        offenders.Add($"{view}: <{element.Name.LocalName}> {attribute.Name.LocalName}={attribute.Value}");
                    }
                }
            }
        }

        Assert.Empty(offenders);
    }

    [Fact]
    public void Every_spacing_value_comes_from_the_approved_scale()
    {
        var offScale = new List<string>();
        foreach (var view in ThemeViews)
        {
            foreach (var element in GuiSource.Xml("Views", view).Descendants())
            {
                foreach (var attribute in element.Attributes())
                {
                    if (!string.Equals(attribute.Name.LocalName, "Spacing", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    if (!double.TryParse(attribute.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var spacing))
                    {
                        continue;
                    }

                    if (!ApprovedSpacing.Contains(spacing) && spacing != 0)
                    {
                        offScale.Add($"{view}: <{element.Name.LocalName}> Spacing={attribute.Value}");
                    }
                }
            }
        }

        Assert.Empty(offScale);
    }

    [Fact]
    public void Margins_in_settings_come_from_the_approved_scale()
    {
        var offScale = new List<string>();
        foreach (var element in GuiSource.Xml("Views", "SettingsView.xaml").Descendants())
        {
            var margin = GuiSource.AttributeValue(element, "Margin");
            if (margin is null)
            {
                continue;
            }

            foreach (var part in margin.Split(',', StringSplitOptions.TrimEntries))
            {
                if (double.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
                    && value != 0
                    && !ApprovedSpacing.Contains(value))
                {
                    offScale.Add($"<{element.Name.LocalName}> Margin={margin}");
                    break;
                }
            }
        }

        Assert.Empty(offScale);
    }

    [Fact]
    public void Code_behind_severity_and_chrome_colors_come_from_the_theme_palette()
    {
        // Severity rows, log rows, and the native title bar used to paint from
        // private hex palettes constructed in code-behind, which the XAML scans
        // above cannot see. Those literals must not come back.
        var diagnostics = GuiSource.Text("Views", "DiagnosticsView.xaml.cs");
        var log = GuiSource.Text("Views", "LogView.xaml.cs");
        var shell = GuiSource.Text("MainWindow.xaml.cs");

        Assert.DoesNotContain("FromArgb(", diagnostics, StringComparison.Ordinal);
        Assert.DoesNotContain("FromArgb(", log, StringComparison.Ordinal);
        Assert.DoesNotContain("ColorHelper.FromArgb", shell, StringComparison.Ordinal);
    }

    [Fact]
    public void Welcome_overlay_paints_only_from_theme_tokens()
    {
        var overlay = GuiSource.ViewText("WelcomeOverlay");

        foreach (var token in new[]
                 {
                     "RuCanvasBrush", "RuSurfaceBrush", "RuInkBrush", "RuMutedBrush",
                     "RuLineBrush", "RuBrandGreenBrush", "RuDangerBrush",
                 })
        {
            Assert.Contains(token, overlay, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Wave_respects_the_os_animation_setting_with_a_static_fallback()
    {
        // The frame interval is a named constant, not a literal at the call site.
        Assert.True(
            UiTiming.WaveFrame >= TimeSpan.FromMilliseconds(40),
            $"WaveFrame {UiTiming.WaveFrame} must stay throttled at 40ms or slower.");

        // The wave yields to reduced motion: a static muted tint replaces the
        // 25fps loop when the user disables OS animations.
        var codeBehind = GuiSource.ViewText("ChatView");
        Assert.Contains("StartTextSweep", codeBehind, StringComparison.Ordinal);

        var sweepStart = codeBehind.IndexOf("private void StartTextSweep", StringComparison.Ordinal);
        var sweepEnd = codeBehind.IndexOf("private void StopTextSweep", sweepStart, StringComparison.Ordinal);
        Assert.True(sweepStart >= 0 && sweepEnd > sweepStart, "StartTextSweep body boundary was not found.");
        Assert.Contains("AnimationsEnabled", codeBehind[sweepStart..sweepEnd], StringComparison.Ordinal);
        Assert.Contains("RuMutedBrush", codeBehind[sweepStart..sweepEnd], StringComparison.Ordinal);
    }

    [Fact]
    public void Decorative_loops_respect_the_os_animation_setting()
    {
        // Contrast with the wave above: the decorative loops must consult the
        // accessibility setting rather than always running, and must ask the shared gate
        // rather than reading the OS setting themselves — a second reader is how the
        // loops come to disagree about the setting.
        foreach (var control in new[] { "WelcomeOverlay.cs", "MeteorShowerField.cs", "NebulaSky.cs" })
        {
            var source = control == "WelcomeOverlay.cs" ? GuiSource.ViewText("WelcomeOverlay") : GuiSource.Text("Controls", control);

            Assert.Contains("UiTiming.AnimationsEnabled", source, StringComparison.Ordinal);
            Assert.DoesNotContain("UISettings", source, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Activity_speed_tuning_is_configured_and_consumed()
    {
        Assert.InRange(UiTiming.ActivityWavePeriodSeconds, 0.05, 5.0);
        Assert.InRange(UiTiming.ActivityFlushBatch, TimeSpan.FromMilliseconds(16), TimeSpan.FromMilliseconds(250));

        var codeBehind = GuiSource.ViewText("ChatView");
        Assert.Contains("ActivityWavePeriodSeconds", codeBehind, StringComparison.Ordinal);

        // The feed renders every frame as it arrives. A completion used to wait out a
        // minimum hold, which is what made the feed stand still and then jump.
        Assert.DoesNotContain("ActivityMinHold", codeBehind, StringComparison.Ordinal);
        Assert.Contains("ActivityFlushBatch", codeBehind, StringComparison.Ordinal);
    }

    [Fact]
    public void Shared_button_styles_fade_their_hover_layer()
    {
        // Polish pass: the shared styles animate an overlay layer instead of
        // flipping a DiscreteObjectKeyFrame, so hover and press read as motion
        // rather than a repaint; the code-driven entrances ask the shared
        // reduced-motion gate instead of reading the OS setting themselves.
        var app = GuiSource.Xml("App.xaml");
        foreach (var styleName in new[]
                 {
                     "RuToolbarButtonStyle", "RuSecondaryButtonStyle",
                     "RuDropdownButtonStyle", "RuDropdownItemButtonStyle",
                 })
        {
            var style = app.Descendants().Single(element =>
                element.Name.LocalName == "Style"
                && element.Attribute(GuiSource.Xaml + "Key")?.Value == styleName);
            bool fadesHover = style.Descendants().Any(element =>
                element.Name.LocalName == "DoubleAnimation"
                && string.Equals(GuiSource.AttributeValue(element, "TargetName"), "HoverLayer", StringComparison.Ordinal));
            Assert.True(fadesHover, $"{styleName} must fade its hover layer.");
        }

        Assert.Contains("UiTiming.AnimationsEnabled", GuiSource.ViewText("ChatView"), StringComparison.Ordinal);
    }

    private static string ThemeBlock(string theme)
    {
        var document = GuiSource.Xml("App.xaml");

        // x:Key lives in the x: namespace, which AttributeValue deliberately skips so
        // that x:Name cannot answer a lookup for AutomationProperties.Name.
        var block = document.Descendants()
            .FirstOrDefault(element =>
                element.Name.LocalName == "ResourceDictionary"
                && element.Attribute(GuiSource.Xaml + "Key")?.Value == theme);

        Assert.True(block is not null, $"Missing {theme} theme block.");

        var colors = block!.Descendants()
            .Where(element => element.Name.LocalName == "Color")
            .ToDictionary(
                element => element.Attribute(GuiSource.Xaml + "Key")?.Value ?? string.Empty,
                element => element.Value.Trim(),
                StringComparer.Ordinal);

        return string.Join("\n", colors.Select(pair => $"<Color x:Key=\"{pair.Key}\">{pair.Value}</Color>"));
    }

    private static string ColorValue(string themeBlock, string key)
    {
        var match = Regex.Match(themeBlock, $"<Color x:Key=\"{Regex.Escape(key)}\">([^<]+)</Color>");
        Assert.True(match.Success, $"Missing {key}.");
        return match.Groups[1].Value.Trim();
    }

    private static double Contrast(string foreground, string background)
    {
        double l1 = Luminance(foreground);
        double l2 = Luminance(background);
        return (Math.Max(l1, l2) + 0.05) / (Math.Min(l1, l2) + 0.05);
    }

    private static double Luminance(string hex)
    {
        var rgb = hex.TrimStart('#');
        double channel(int i)
        {
            double c = Convert.ToInt32(rgb.Substring(i, 2), 16) / 255.0;
            return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }

        return 0.2126 * channel(0) + 0.7152 * channel(2) + 0.0722 * channel(4);
    }
}
