namespace RuApp.Services;

/// <summary>
/// Recolors the stock WinUI control resources from a Ru theme pack, so inputs, toggles,
/// progress, lists and scroll bars never fall back to the Windows accent. Written by
/// <see cref="RuThemePalettes.Apply(UiTheme, RuThemePalettes.ThemePalette)"/>, so every
/// theme pack and the user's own colors reach them too.
/// </summary>
public static class RuControlColors
{
    private static readonly string[] Rest = ["", "PointerOver", "Pressed"];

    public static IReadOnlyDictionary<string, Windows.UI.Color> For(RuThemePalettes.ThemePalette p)
    {
        var map = new Dictionary<string, Windows.UI.Color>(StringComparer.Ordinal);
        var clear = Windows.UI.Color.FromArgb(0, 0, 0, 0);
        void Set(Windows.UI.Color color, params string[] keys)
        {
            foreach (var key in keys) map[key] = color;
        }

        // TextBox, PasswordBox, NumberBox: a canvas well with a hairline that turns to ink on focus.
        Set(p.Canvas, "TextControlBackground", "TextControlBackgroundPointerOver", "TextControlBackgroundFocused");
        Set(p.Line, "TextControlBorderBrush");
        Set(p.Muted, "TextControlBorderBrushPointerOver", "TextControlPlaceholderForeground",
            "TextControlPlaceholderForegroundPointerOver", "TextControlPlaceholderForegroundFocused",
            "TextControlButtonForeground");
        Set(p.Ink, "TextControlBorderBrushFocused", "TextControlForeground", "TextControlForegroundPointerOver",
            "TextControlForegroundFocused", "TextControlButtonForegroundPointerOver");

        foreach (var state in Rest)
        {
            var on = state == "PointerOver" ? p.AccentHover : state == "Pressed" ? p.AccentPressed : p.Accent;
            Set(on, "CheckBoxCheckBackgroundFillChecked" + state, "CheckBoxCheckBackgroundStrokeChecked" + state,
                "CheckBoxCheckBackgroundFillIndeterminate" + state, "CheckBoxCheckBackgroundStrokeIndeterminate" + state,
                "AccentButtonBackground" + state);
            Set(p.Canvas, "CheckBoxCheckGlyphForegroundChecked" + state, "CheckBoxCheckGlyphForegroundIndeterminate" + state,
                "AccentButtonForeground" + state, "ToggleSwitchKnobFillOn" + state);
            Set(clear, "CheckBoxCheckBackgroundFillUnchecked" + state, "ToggleSwitchStrokeOff" + state);
            Set(p.Muted, "CheckBoxCheckBackgroundStrokeUnchecked" + state, "ToggleSwitchKnobFillOff" + state);
            Set(p.Line, "ToggleSwitchFillOff" + state);
            Set(p.Ink, "HyperlinkButtonForeground" + state);
        }

        Set(clear, "SliderInlineTickBarFill");
        Set(p.Ink, "SliderOuterThumbBackground", "ProgressBarForeground", "ProgressRingForegroundThemeBrush");
        Set(p.Line, "SliderTrackFill", "SliderTrackFillPointerOver", "SliderTrackFillPressed", "ProgressBarBackground");

        Set(p.Accent, "AccentFillColorDefaultBrush", "AccentTextFillColorPrimaryBrush",
            "AccentTextFillColorSecondaryBrush", "AccentTextFillColorTertiaryBrush");
        Set(p.AccentHover, "AccentFillColorSecondaryBrush");
        Set(p.AccentPressed, "AccentFillColorTertiaryBrush");

        // Buttons without a style of their own read as secondary buttons.
        Set(clear, "ButtonBackground");
        Set(p.Line, "ButtonBorderBrush");
        Set(p.AccentSoft, "ToggleButtonBackgroundChecked", "ToggleButtonBackgroundCheckedPointerOver",
            "ToggleButtonBackgroundCheckedPressed");
        Set(p.Ink, "ToggleButtonForegroundChecked", "ToggleButtonForegroundCheckedPointerOver",
            "ToggleButtonForegroundCheckedPressed");
        Set(clear, "ToggleButtonBorderBrushChecked", "ToggleButtonBorderBrushCheckedPointerOver",
            "ToggleButtonBorderBrushCheckedPressed");

        // Disabled states would otherwise keep the accent, or fill a button the outlined ones are not.
        Set(clear, "ButtonBackgroundDisabled");
        Set(p.Line, "ButtonBorderBrushDisabled", "SliderThumbBackgroundDisabled", "SliderTrackValueFillDisabled",
            "CheckBoxCheckBackgroundFillCheckedDisabled", "CheckBoxCheckBackgroundFillIndeterminateDisabled",
            "ToggleSwitchFillOnDisabled", "ToggleSwitchStrokeOnDisabled", "ToggleButtonBackgroundCheckedDisabled");
        Set(p.Muted, "HyperlinkButtonForegroundDisabled");
        Set(p.AccentSoft, "TextControlButtonBackgroundPressed");

        // WinUI draws selected text white, so the highlight has to stay dark enough in both themes.
        bool lightCanvas = p.Canvas.R + p.Canvas.G + p.Canvas.B > 382;
        Set(lightCanvas ? p.Muted : p.Line, "TextControlSelectionHighlightColor");

        // Scroll bars: a thumb only, with no track and no visible arrows.
        Set(p.Line, "ScrollBarThumbFill", "ScrollBarPanningThumbBackground");
        Set(p.Muted, "ScrollBarThumbFillPointerOver", "ScrollBarThumbFillPressed");
        Set(clear, "ScrollBarBackground", "ScrollBarBackgroundPointerOver", "ScrollBarTrackFill",
            "ScrollBarTrackFillPointerOver", "ScrollBarTrackStroke", "ScrollBarTrackStrokePointerOver",
            "ScrollBarButtonArrowForeground", "ScrollBarButtonArrowForegroundPointerOver",
            "ScrollBarButtonArrowForegroundPressed");
        return map;
    }
}
