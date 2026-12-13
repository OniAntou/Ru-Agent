using System.Xml.Linq;
using Xunit;

namespace RuApp.Tests;

/// <summary>
/// Icon and nav buttons without a surface use Ru's quiet template, not WinUI's: the stock
/// template washed them on hover, added a hairline, and dimmed them on press.
/// </summary>
public sealed class QuietButtonStyleTests
{
    private const string Quiet = "{StaticResource RuQuietButtonStyle}";

    [Theory]
    [InlineData("SessionMoreButton", "MainWindow.xaml")]
    [InlineData("SessionDeleteButton", "MainWindow.xaml")]
    [InlineData("WorkspaceNewButton", "MainWindow.xaml")]
    [InlineData("NavCustomize", "MainWindow.xaml")]
    [InlineData("NavChat", "MainWindow.xaml")]
    [InlineData("NavSettings", "MainWindow.xaml")]
    [InlineData("CloseSettingsButton", "MainWindow.xaml")]
    [InlineData("CloseSessionUsageButton", "MainWindow.xaml")]
    [InlineData("ZoomInButton", "Controls", "DocumentPreviewControl.xaml")]
    [InlineData("PreviousPage", "Controls", "DocumentPreviewControl.xaml")]
    [InlineData("RunsToggleButton", "Controls", "SessionUsagePanel.xaml")]
    [InlineData("UserMessageRewind", "Views", "ChatView.xaml")]
    [InlineData("AttachImageButton", "Views", "ChatView.xaml")]
    [InlineData("ContextMeterButton", "Views", "ChatView.xaml")]
    public void Surfaceless_buttons_use_the_quiet_style(string name, params string[] path)
    {
        XElement button = GuiSource.Require(GuiSource.Xml(path), name);
        Assert.Equal(Quiet, (string?)button.Attribute("Style"));
        Assert.Null(button.Attribute("Background"));
    }

    [Fact]
    public void Copy_buttons_under_messages_use_the_quiet_style()
    {
        XDocument chat = GuiSource.Xml("Views", "ChatView.xaml");
        var copies = chat.Descendants()
            .Where(e => e.Name.LocalName == "Button" && (string?)e.Attribute("Click") == "OnCopyUserMessageClick")
            .ToList();
        Assert.Equal(2, copies.Count);
        Assert.All(copies, copy => Assert.Equal(Quiet, (string?)copy.Attribute("Style")));
    }

    [Fact]
    public void The_quiet_style_hovers_with_one_layer_and_keeps_ink_on_press()
    {
        string app = GuiSource.Text("App.xaml");
        int start = app.IndexOf("x:Key=\"RuQuietButtonStyle\"", StringComparison.Ordinal);
        Assert.True(start >= 0);
        string style = app[start..app.IndexOf("</Style>", start, StringComparison.Ordinal)];

        Assert.Contains("x:Name=\"HoverLayer\"", style, StringComparison.Ordinal);
        Assert.Contains("RuAccentSoftBrush", style, StringComparison.Ordinal);
        Assert.Contains("<Setter Target=\"Content.Foreground\" Value=\"{StaticResource RuInkBrush}\" />", style, StringComparison.Ordinal);
        Assert.DoesNotContain("ButtonBackgroundPointerOver", style, StringComparison.Ordinal);
    }
}
