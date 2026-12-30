using Xunit;

namespace RuApp.Tests;

public sealed class ShellLayoutContractTests
{
    [Fact]
    public void ContentIsTheRaisedCardAndTheSidebarIsFlat()
    {
        var xaml = GuiSource.Xml("MainWindow.xaml");
        var card = GuiSource.Require(xaml, "ContentSurface");
        var sidebar = GuiSource.Require(xaml, "NavigationSidebar");

        Assert.Same(card, GuiSource.Require(xaml, "ContentFrame").Parent);
        Assert.Equal("1", GuiSource.AttributeValue(card, "BorderThickness"));
        Assert.Equal("0", GuiSource.AttributeValue(sidebar, "BorderThickness"));
        Assert.Null(sidebar.Attribute("CornerRadius"));
        // A sidebar fill of its own would show as a panel over a custom background.
        Assert.Equal("Transparent", GuiSource.AttributeValue(sidebar, "Background"));
    }
}
