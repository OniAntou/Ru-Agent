using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using RuApp.Services;

namespace RuApp;

/// <summary>
/// Settings &gt; Appearance in the shell: the background layer, the user's color
/// overrides on top of the theme pack, and the sidebar side. Fonts and corner radii
/// are applied before this window exists (<see cref="AppearanceResources"/>).
/// </summary>
public sealed partial class MainWindow
{
    // Enough to lift the card off the picture without hiding it.
    private const double CardOpacityOverBackground = 0.35;

    /// <summary>The fills on the chat and docked side panel that follow the panel opacity over a background.</summary>
    private static readonly string[] BackdropSurfaceBrushKeys =
        ["RuBackdropSurfaceBrush", "RuBackdropInsetBrush", "RuBackdropCodeBrush", "RuBackdropBubbleBrush"];

    private static AppearanceState Appearance => AppearanceState.Instance;

    private AppearanceSidebarSide _appliedSidebarSide = AppearanceSidebarSide.Left;
    private AppearancePreferences? _appliedAppearance;
    private string _appliedLanguage = Localization.English;

    private void InitializeAppearance()
    {
        Appearance.Changed += OnAppearanceChanged;
        AppearanceBackdrop.MediaFailed += OnAppearanceBackgroundFailed;
        VisibilityChanged += (_, args) => AppearanceBackdrop.SetWindowVisible(args.Visible);
        _appliedLanguage = Appearance.Current.Language;
        Localization.Instance.SetLanguage(_appliedLanguage);
        // The startup theme write already used these colors.
        _appliedAppearance = Appearance.Current;
        InitializeNebula();
        ApplyAppearance();
    }

    private static RuThemePalettes.ThemePalette AppearancePaletteFor(UiTheme theme)
    {
        bool isDark = RuThemePalettes.IsDark(theme);
        return AppearancePalette.Build(RuThemePalettes.PaletteFor(theme), Appearance.Current.ColorsFor(isDark), isDark);
    }

    private void OnAppearanceChanged(object? sender, EventArgs e)
    {
        if (!DispatcherQueue.HasThreadAccess)
        {
            DispatcherQueue.TryEnqueue(ApplyAppearance);
            return;
        }

        ApplyAppearance();
    }

    private void ApplyAppearance()
    {
        var preferences = Appearance.Current;
        bool languageChanged = !string.Equals(_appliedLanguage, preferences.Language, StringComparison.Ordinal);
        if (languageChanged)
        {
            _appliedLanguage = preferences.Language;
            Localization.Instance.SetLanguage(preferences.Language);
        }
        bool colorsChanged = _appliedAppearance is null
            || _appliedAppearance.LightColors != preferences.LightColors
            || _appliedAppearance.DarkColors != preferences.DarkColors;
        _appliedAppearance = preferences;

        // Colors live in the theme dictionaries, so a change re-runs the theme write
        // (instantly: the user is watching the swatch they just picked).
        if (colorsChanged && _hasAppliedTheme) ApplyThemeCore(CurrentTheme);

        AppearanceBackdrop.Apply(preferences, Appearance.BackgroundPath);
        ApplySurfaceOpacity();
        ApplySidebarSide(preferences.SidebarSide);
        if (languageChanged)
        {
            ApplySidebarLayout();
            Sidebar.Render();
        }
        NebulaSky.Refresh();
    }

    /// <summary>
    /// Thins the panels over whatever is behind them: the user's picture, else the Nebula
    /// sky as it fades, else nothing. The one writer of these shared brushes' opacity.
    /// </summary>
    private void ApplySurfaceOpacity()
    {
        var preferences = Appearance.Current;
        bool showing = AppearanceBackdrop.IsShowing;
        double sky = NebulaSky.Presence;
        SetBrushOpacity("RuBackdropCanvasBrush", showing || sky > 0 ? 0 : 1);
        SetBrushOpacity("RuBackdropCardBrush",
            showing ? CardOpacityOverBackground : sky > 0 ? 0 : 1);
        double surfaceOpacity = showing ? preferences.PanelOpacity : 1;
        foreach (var key in BackdropSurfaceBrushKeys) SetBrushOpacity(key, surfaceOpacity);
    }

    /// <summary>A file that no longer decodes falls back to no background rather than a blank window.</summary>
    private void OnAppearanceBackgroundFailed(object? sender, EventArgs e)
    {
        GuiDiagnosticWriter.AppendTraceLine("[Appearance] Background media failed to load; cleared.");
        Appearance.Update(current => current with
        {
            BackgroundKind = AppearanceBackgroundKind.None,
            BackgroundFile = null,
        });
    }

    private static void SetBrushOpacity(string key, double opacity)
    {
        if (Application.Current.Resources.TryGetValue(key, out var value) && value is Brush brush) brush.Opacity = opacity;
    }

    /// <summary>
    /// Moves the sidebar (and its resizer) to the other edge by reordering the shell
    /// columns. The rounded corners follow, so the square edge stays on the window edge.
    /// </summary>
    private void ApplySidebarSide(AppearanceSidebarSide side)
    {
        if (side == _appliedSidebarSide) return;
        _appliedSidebarSide = side;
        EndSidebarResize();
        bool right = side == AppearanceSidebarSide.Right;
        var columns = RootLayoutGrid.ColumnDefinitions;
        columns.Clear();
        foreach (var column in right
                     ? new[] { ContentColumn, SidebarDividerColumn, SidebarColumn }
                     : new[] { SidebarColumn, SidebarDividerColumn, ContentColumn })
        {
            columns.Add(column);
        }

        Microsoft.UI.Xaml.Controls.Grid.SetColumn(NavigationSidebar, right ? 2 : 0);
        Microsoft.UI.Xaml.Controls.Grid.SetColumn(ContentSurface, right ? 0 : 2);
        SidebarResizer.IsOnRight = right;
        ApplySidebarLayout();
    }

    /// <summary>
    /// +1 when moving the sidebar edge right widens it (sidebar on the left), -1 when it
    /// narrows it; pointer drags and Ctrl+Left/Right both move the edge with the input.
    /// </summary>
    private double SidebarDragDirection => _appliedSidebarSide == AppearanceSidebarSide.Right ? -1 : 1;
}
