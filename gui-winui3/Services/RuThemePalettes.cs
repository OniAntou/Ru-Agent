using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace RuApp.Services;

/// <summary>
/// Full-palette theme packs. WinUI only resolves Light/Dark theme dictionaries,
/// so a pack is applied by writing its colors into the active base dictionary:
/// every Ru brush stays ThemeResource-bound and updates live. Studio packs carry
/// the exact App.xaml values, so switching back restores pixel-identical colors.
/// </summary>
public static class RuThemePalettes
{
    public sealed record ThemePalette(
        Windows.UI.Color Canvas,
        Windows.UI.Color Sidebar,
        Windows.UI.Color Surface,
        Windows.UI.Color Ink,
        Windows.UI.Color Muted,
        Windows.UI.Color Line,
        Windows.UI.Color Accent,
        Windows.UI.Color AccentSoft,
        Windows.UI.Color AccentHover,
        Windows.UI.Color AccentPressed,
        Windows.UI.Color Success,
        Windows.UI.Color Warning,
        Windows.UI.Color Danger,
        Windows.UI.Color Info,
        Windows.UI.Color Violet,
        Windows.UI.Color Pink,
        Windows.UI.Color ToggleOn,
        Windows.UI.Color ToggleOver,
        Windows.UI.Color TogglePressed,
        Windows.UI.Color SliderValue,
        Windows.UI.Color SliderValueOver,
        Windows.UI.Color SliderThumb,
        Windows.UI.Color SliderThumbOver);

    private static Windows.UI.Color C(byte r, byte g, byte b) =>
        Windows.UI.Color.FromArgb(255, r, g, b);

    public static readonly ThemePalette StudioLight = new(
        C(0xEC, 0xEC, 0xEC), C(0xE2, 0xE2, 0xE2), C(0xF5, 0xF5, 0xF5),
        C(0x0F, 0x17, 0x2A), C(0x58, 0x65, 0x79), C(0xCC, 0xCC, 0xCC),
        C(0x1E, 0x29, 0x3B), C(0xDE, 0xDE, 0xDE), C(0x33, 0x41, 0x55), C(0x0B, 0x12, 0x20),
        C(0x04, 0x78, 0x57), C(0x9A, 0x5B, 0x00), C(0xB9, 0x1C, 0x1C),
        C(0x07, 0x59, 0x85), C(0x7E, 0x22, 0xCE), C(0xBE, 0x12, 0x3C),
        C(0x1E, 0x29, 0x3B), C(0x33, 0x41, 0x55), C(0x47, 0x55, 0x69),
        C(0x1E, 0x29, 0x3B), C(0x33, 0x41, 0x55),
        C(0x1E, 0x29, 0x3B), C(0x33, 0x41, 0x55));

    // Default dark (Graphite): cool neutral grays with a periwinkle accent.
    public static readonly ThemePalette StudioDark = new(
        C(0x15, 0x16, 0x19), C(0x0D, 0x0E, 0x10), C(0x24, 0x26, 0x2C),
        C(0xE3, 0xE5, 0xE9), C(0x9D, 0xA3, 0xAE), C(0x3A, 0x3E, 0x47),
        C(0x7A, 0xA2, 0xF7), C(0x30, 0x33, 0x3B), C(0x93, 0xB4, 0xF9), C(0x5F, 0x87, 0xDB),
        C(0x34, 0xD3, 0x99), C(0xFB, 0xBF, 0x24), C(0xF8, 0x71, 0x71),
        C(0x38, 0xBD, 0xF8), C(0xC0, 0x84, 0xFC), C(0xF4, 0x72, 0xB6),
        C(0x7A, 0xA2, 0xF7), C(0x93, 0xB4, 0xF9), C(0x5F, 0x87, 0xDB),
        C(0x7A, 0xA2, 0xF7), C(0x93, 0xB4, 0xF9),
        C(0x7A, 0xA2, 0xF7), C(0x93, 0xB4, 0xF9));

    // Meteor retains its original slate palette independently of default Dark.
    /// <summary>Deep navy that sits on the Nebula sky; semantic colors match Meteor.</summary>
    private static readonly ThemePalette NebulaNight = new(
        C(0x0B, 0x10, 0x22), C(0x09, 0x0D, 0x1C), C(0x15, 0x1C, 0x36),
        C(0xEE, 0xF2, 0xFF), C(0x97, 0xA3, 0xC4), C(0x2A, 0x35, 0x58),
        C(0xDC, 0xE6, 0xFF), C(0x1F, 0x2A, 0x4D), C(0xEE, 0xF2, 0xFF), C(0xC3, 0xD1, 0xF5),
        C(0x34, 0xD3, 0x99), C(0xFB, 0xBF, 0x24), C(0xF8, 0x71, 0x71),
        C(0x38, 0xBD, 0xF8), C(0xC0, 0x84, 0xFC), C(0xF4, 0x72, 0xB6),
        C(0xDC, 0xE6, 0xFF), C(0xEE, 0xF2, 0xFF), C(0xFF, 0xFF, 0xFF),
        C(0xDC, 0xE6, 0xFF), C(0xEE, 0xF2, 0xFF),
        C(0xDC, 0xE6, 0xFF), C(0xEE, 0xF2, 0xFF));

    private static readonly ThemePalette MeteorDark = new(
        C(0x16, 0x18, 0x1D), C(0x11, 0x13, 0x17), C(0x20, 0x23, 0x2A),
        C(0xF1, 0xF5, 0xF9), C(0x94, 0xA3, 0xB8), C(0x33, 0x41, 0x55),
        C(0xE2, 0xE8, 0xF0), C(0x28, 0x2D, 0x37), C(0xF1, 0xF5, 0xF9), C(0xCB, 0xD5, 0xE1),
        C(0x34, 0xD3, 0x99), C(0xFB, 0xBF, 0x24), C(0xF8, 0x71, 0x71),
        C(0x38, 0xBD, 0xF8), C(0xC0, 0x84, 0xFC), C(0xF4, 0x72, 0xB6),
        C(0xE2, 0xE8, 0xF0), C(0xF8, 0xFA, 0xFC), C(0xFF, 0xFF, 0xFF),
        C(0xE2, 0xE8, 0xF0), C(0xF8, 0xFA, 0xFC),
        C(0xE2, 0xE8, 0xF0), C(0xF8, 0xFA, 0xFC));

    public static bool IsDark(UiTheme theme) =>
        theme is UiTheme.Dark or UiTheme.DarkMeteorShower or UiTheme.Nebula;

    public static string BaseKey(UiTheme theme) =>
        IsDark(theme) ? "Dark" : "Light";

    public static ThemePalette PaletteFor(UiTheme theme) => theme switch
    {
        UiTheme.Dark => StudioDark,
        UiTheme.DarkMeteorShower => MeteorDark,
        UiTheme.Nebula => NebulaNight,
        _ => StudioLight,
    };

    private static ResourceDictionary? _controlResources;

    /// <summary>
    /// Stock control keys only take effect from a dictionary merged after
    /// <c>XamlControlsResources</c>; the application's own theme dictionaries lose to it.
    /// </summary>
    private static ResourceDictionary ControlTheme(string key)
    {
        if (_controlResources is null)
        {
            _controlResources = new ResourceDictionary();
            Application.Current.Resources.MergedDictionaries.Add(_controlResources);
        }

        if (!_controlResources.ThemeDictionaries.ContainsKey(key))
        {
            _controlResources.ThemeDictionaries[key] = new ResourceDictionary();
        }

        return (ResourceDictionary)_controlResources.ThemeDictionaries[key];
    }

    private static void SetColor(ResourceDictionary dict, string key, Windows.UI.Color color) =>
        dict[key] = color;

    private static void SetBrush(ResourceDictionary dict, string key, Windows.UI.Color color) =>
        dict[key] = new SolidColorBrush(color);

    /// <summary>
    /// Writes the pack into the active Light/Dark dictionary. Callers flip
    /// RequestedTheme around this call so ThemeResource bindings re-resolve even
    /// when the base (Light/Dark) did not change.
    /// </summary>
    public static void Apply(UiTheme theme) => Apply(theme, PaletteFor(theme));

    /// <summary>
    /// Writes <paramref name="p"/> (a theme pack, or one adjusted by the user's
    /// appearance overrides) into the theme's base dictionary.
    /// </summary>
    public static void Apply(UiTheme theme, ThemePalette p)
    {
        if (Application.Current?.Resources.ThemeDictionaries[BaseKey(theme)] is not ResourceDictionary dict)
        {
            return;
        }

        var controls = ControlTheme(BaseKey(theme));
        var hover = theme == UiTheme.Dark ? p.Surface : p.Canvas;
        SetColor(dict, "RuCanvasColor", p.Canvas);
        SetColor(dict, "RuSidebarColor", p.Sidebar);
        SetColor(dict, "RuSurfaceColor", p.Surface);
        SetColor(dict, "RuInkColor", p.Ink);
        SetColor(dict, "RuMutedColor", p.Muted);
        SetColor(dict, "RuLineColor", p.Line);
        SetColor(dict, "RuAccentColor", p.Accent);
        SetColor(dict, "RuAccentSoftColor", p.AccentSoft);
        SetColor(dict, "RuAccentHoverColor", p.AccentHover);
        SetColor(dict, "RuAccentPressedColor", p.AccentPressed);
        SetColor(dict, "RuSuccessColor", p.Success);
        SetColor(dict, "RuWarningColor", p.Warning);
        SetColor(dict, "RuDangerColor", p.Danger);
        SetColor(dict, "RuInfoColor", p.Info);
        SetColor(dict, "RuVioletColor", p.Violet);
        SetColor(dict, "RuPinkColor", p.Pink);

        SetBrush(controls, "ToggleSwitchFillOn", p.ToggleOn);
        SetBrush(controls, "ToggleSwitchFillOnPointerOver", p.ToggleOver);
        SetBrush(controls, "ToggleSwitchFillOnPressed", p.TogglePressed);
        SetBrush(controls, "ToggleSwitchStrokeOn", p.ToggleOn);
        SetBrush(controls, "ToggleSwitchStrokeOnPointerOver", p.ToggleOver);
        SetBrush(controls, "ToggleSwitchStrokeOnPressed", p.TogglePressed);
        SetBrush(controls, "SliderTrackValueFill", p.SliderValue);
        SetBrush(controls, "SliderTrackValueFillPointerOver", p.SliderValueOver);
        SetBrush(controls, "SliderThumbBackground", p.SliderThumb);
        SetBrush(controls, "SliderThumbBackgroundPointerOver", p.SliderThumbOver);
        SetBrush(controls, "ComboBoxItemPillFillBrush", p.Accent);

        SetBrush(controls, "ButtonBackgroundPointerOver", hover);
        SetBrush(controls, "ButtonBackgroundPressed", p.AccentSoft);
        SetBrush(controls, "ButtonForegroundPointerOver", p.Ink);
        SetBrush(controls, "ButtonForegroundPressed", p.Ink);

        SetBrush(controls, "SubtleFillColorSecondary", hover);
        SetBrush(controls, "SubtleFillColorTertiary", p.AccentSoft);

        SetBrush(controls, "ListViewItemBackgroundPointerOver", hover);
        SetBrush(controls, "ListViewItemBackgroundPressed", p.AccentSoft);
        SetBrush(controls, "ListViewItemBackgroundSelected", p.AccentSoft);
        SetBrush(controls, "ListViewItemBackgroundSelectedPointerOver", p.Line);
        SetBrush(controls, "ListViewItemBackgroundSelectedPressed", p.Line);
        SetBrush(controls, "ListViewItemForegroundPointerOver", p.Ink);
        SetBrush(controls, "ListViewItemForegroundSelected", p.Ink);
        SetBrush(controls, "ListViewItemForegroundSelectedPointerOver", p.Ink);

        SetBrush(controls, "ComboBoxBackground", p.Canvas);
        SetBrush(controls, "ComboBoxBackgroundPointerOver", p.AccentSoft);
        SetBrush(controls, "ComboBoxBackgroundPressed", p.Line);
        SetBrush(controls, "ComboBoxBackgroundDisabled", p.Canvas);
        SetBrush(controls, "ComboBoxBackgroundUnfocused", p.Canvas);
        SetBrush(controls, "ComboBoxBackgroundFocused", p.Canvas);
        SetBrush(controls, "ComboBoxBackgroundBorderBrushFocused", p.Ink);
        SetBrush(controls, "ComboBoxBackgroundBorderBrushUnfocused", p.Line);
        SetBrush(controls, "ComboBoxForeground", p.Ink);
        SetBrush(controls, "ComboBoxForegroundPointerOver", p.Ink);
        SetBrush(controls, "ComboBoxForegroundPressed", p.Ink);
        SetBrush(controls, "ComboBoxForegroundDisabled", p.Muted);
        SetBrush(controls, "ComboBoxForegroundFocused", p.Ink);
        SetBrush(controls, "ComboBoxForegroundFocusedPressed", p.Ink);
        SetBrush(controls, "ComboBoxBorderBrush", p.Line);
        SetBrush(controls, "ComboBoxBorderBrushPointerOver", p.Muted);
        SetBrush(controls, "ComboBoxBorderBrushPressed", p.Accent);
        SetBrush(controls, "ComboBoxBorderBrushDisabled", p.Line);
        SetBrush(controls, "ComboBoxDropDownGlyphForeground", p.Muted);
        SetBrush(controls, "ComboBoxDropDownGlyphForegroundDisabled", p.Muted);
        SetBrush(controls, "ComboBoxDropDownGlyphForegroundFocused", p.Ink);
        SetBrush(controls, "ComboBoxDropDownForeground", p.Ink);
        SetBrush(controls, "ComboBoxDropDownBackground", p.Surface);
        SetBrush(controls, "ComboBoxDropDownBorderBrush", p.Line);
        SetBrush(controls, "ComboBoxPlaceHolderForeground", p.Muted);
        SetBrush(controls, "ComboBoxPlaceHolderForegroundPointerOver", p.Muted);
        SetBrush(controls, "ComboBoxPlaceHolderForegroundPressed", p.Ink);
        SetBrush(controls, "ComboBoxPlaceHolderForegroundDisabled", p.Muted);
        SetBrush(controls, "ComboBoxPlaceHolderForegroundFocused", p.Muted);
        SetBrush(controls, "ComboBoxItemForeground", p.Ink);
        SetBrush(controls, "ComboBoxItemForegroundPointerOver", p.Ink);
        SetBrush(controls, "ComboBoxItemForegroundPressed", p.Ink);
        SetBrush(controls, "ComboBoxItemForegroundSelected", p.Ink);
        SetBrush(controls, "ComboBoxItemForegroundSelectedPointerOver", p.Ink);
        SetBrush(controls, "ComboBoxItemForegroundDisabled", p.Muted);
        SetBrush(controls, "ComboBoxItemBackgroundPointerOver", hover);
        SetBrush(controls, "ComboBoxItemBackgroundPressed", p.AccentSoft);
        SetBrush(controls, "ComboBoxItemBackgroundSelected", p.AccentSoft);
        SetBrush(controls, "ComboBoxItemBackgroundSelectedUnfocused", p.AccentSoft);
        SetBrush(controls, "ComboBoxItemBackgroundSelectedPointerOver", p.Line);
        SetBrush(controls, "ComboBoxItemBackgroundSelectedPressed", p.Line);
        SetBrush(controls, "ComboBoxDropDownBackgroundPointerOver", p.AccentSoft);
        SetBrush(controls, "ComboBoxDropDownBackgroundPointerPressed", p.Line);

        // Graphite Dark lays dropdown/flyout rows on Surface, so hover and press need
        // their own steps above it; other packs keep their existing flyout steps.
        if (theme == UiTheme.Dark)
        {
            SetBrush(controls, "ComboBoxItemBackgroundPointerOver", p.AccentSoft);
            SetBrush(controls, "ComboBoxItemBackgroundPressed", p.Line);
            SetBrush(controls, "MenuFlyoutItemBackgroundPointerOver", p.AccentSoft);
            SetBrush(controls, "MenuFlyoutItemBackgroundPressed", p.Line);
            SetBrush(controls, "MenuFlyoutSubItemBackgroundPointerOver", p.AccentSoft);
            SetBrush(controls, "MenuFlyoutSubItemBackgroundPressed", p.Line);
            SetBrush(controls, "MenuFlyoutSubItemBackgroundSubMenuOpened", p.AccentSoft);
        }
        else if (IsDark(theme))
        {
            foreach (var key in new[]
                     {
                         "MenuFlyoutItemBackgroundPointerOver", "MenuFlyoutItemBackgroundPressed",
                         "MenuFlyoutSubItemBackgroundPointerOver", "MenuFlyoutSubItemBackgroundPressed",
                         "MenuFlyoutSubItemBackgroundSubMenuOpened",
                     })
            {
                controls.Remove(key);
            }
        }

        foreach (var (key, color) in RuControlColors.For(p)) SetBrush(controls, key, color);
    }
}
