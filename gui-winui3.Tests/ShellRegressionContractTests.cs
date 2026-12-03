using Xunit;

namespace RuApp.Tests;

public sealed class ShellRegressionContractTests
{
    [Fact]
    public void Escape_clears_the_settings_search_before_it_closes_settings()
    {
        var body = GuiSource.MethodBody(GuiSource.Text("MainWindow.Sessions.cs"), "OnShellPreviewKeyDown");

        int clear = body.IndexOf("TryClearSearch() == true", StringComparison.Ordinal);
        int close = body.IndexOf("CloseSettingsPopup();", StringComparison.Ordinal);
        Assert.True(clear >= 0 && clear < close, "The search must take the first Escape.");
        Assert.Contains("TryClearSearch()",
            GuiSource.MethodBody(GuiSource.Text("MainWindow.xaml.cs"), "CloseSettingsPopup"), StringComparison.Ordinal);
    }

    [Fact]
    public void A_theme_change_rebinds_the_sidebar_navigation_colours()
    {
        var body = GuiSource.MethodBody(GuiSource.Text("MainWindow.xaml.cs"), "ApplyThemeCore");

        Assert.Contains("RefreshNavColors();", body, StringComparison.Ordinal);
    }
}
