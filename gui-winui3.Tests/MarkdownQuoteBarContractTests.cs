using Xunit;

namespace RuApp.Tests;

public sealed class MarkdownQuoteBarContractTests
{
    [Fact]
    public void A_quote_is_marked_by_a_drawn_bar_not_by_a_glyph_in_the_text()
    {
        var block = GuiSource.Text("Controls", "MarkdownBlock.cs");

        Assert.DoesNotContain("▌", GuiSource.MethodBody(block, "Quote"), StringComparison.Ordinal);
        // The bar never takes a click or a selection drag from the text above it, and it
        // fades in with that text.
        Assert.Contains("_quoteBars = new() { IsHitTestVisible = false }", block, StringComparison.Ordinal);
        Assert.Contains("GetElementVisual(_surface)", GuiSource.MethodBody(block, "PlayArrival"), StringComparison.Ordinal);
    }
}
