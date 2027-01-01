using System.Text.RegularExpressions;
using Xunit;

namespace RuApp.Tests;

public sealed class IconContractTests
{
    [Theory]
    [InlineData("MainWindow.xaml")]
    public void EveryNamedIconExists(string file)
    {
        var markup = GuiSource.Text(file);
        var icons = GuiSource.Text("Icons.xaml");
        var used = Regex.Matches(markup, @"\{StaticResource (RuIcon\w+)\}").Select(m => m.Groups[1].Value).Distinct().ToList();

        // A missing key is a XAML load crash, which no compiler step reports.
        Assert.NotEmpty(used);
        Assert.All(used, key => Assert.Contains($"x:Key=\"{key}\"", icons, StringComparison.Ordinal));
    }
}
