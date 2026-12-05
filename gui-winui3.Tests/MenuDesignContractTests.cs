using System.Numerics;
using RuApp.Services;
using Windows.Foundation;
using Xunit;

namespace RuApp.Tests;

/// <summary>Ru's menus are text only, drawn by its own templates, and grow from the press.</summary>
public sealed class MenuDesignContractTests
{
    [Theory]
    [InlineData("MainWindow.xaml")]
    [InlineData("Views/ChatView.xaml")]
    [InlineData("Views/CustomizeView.xaml")]
    [InlineData("Controls/AgentSidePanelControl.xaml")]
    public void A_menu_is_text_only_and_leaves_its_opening_to_Ru(string file)
    {
        var document = GuiSource.Xml(file.Split('/'));
        var menus = document.Descendants().Where(element => element.Name.LocalName == "MenuFlyout").ToArray();

        Assert.NotEmpty(menus);
        Assert.All(menus, menu => Assert.Equal("False", (string?)menu.Attribute("AreOpenCloseAnimationsEnabled")));
        Assert.DoesNotContain(document.Descendants(),
            element => element.Name.LocalName.Contains("FlyoutItem.Icon", StringComparison.Ordinal)
                || element.Name.LocalName.Contains("FlyoutSubItem.Icon", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("MenuFlyoutPresenter")]
    [InlineData("MenuFlyoutItem")]
    [InlineData("ToggleMenuFlyoutItem")]
    [InlineData("MenuFlyoutSubItem")]
    [InlineData("MenuFlyoutSeparator")]
    public void Every_menu_part_has_Rus_own_template(string type)
    {
        var style = GuiSource.Xml("App.xaml").Descendants().Single(element =>
            element.Name.LocalName == "Style" && (string?)element.Attribute("TargetType") == type);

        Assert.Null(style.Attribute("BasedOn"));
        Assert.Contains(style.Descendants(), element => element.Name.LocalName == "ControlTemplate");
    }

    [Fact]
    public void A_menu_grows_from_the_nearby_press_and_otherwise_from_its_corner()
    {
        var corner = new Point(100, 100);

        Assert.Equal(new Vector3(0, 0, 0), MenuMotion.Origin(null, corner, 200, 120));
        // A button just under a menu that opened upward.
        Assert.Equal(new Vector3(20, 120, 0), MenuMotion.Origin(new Point(120, 240), corner, 200, 120));
        // A stale press somewhere else in the window.
        Assert.Equal(new Vector3(0, 0, 0), MenuMotion.Origin(new Point(900, 700), corner, 200, 120));
    }
}
