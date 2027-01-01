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

    [Fact]
    public void Inline_code_sits_on_a_chip_drawn_behind_the_text()
    {
        // RichTextBlock has no run background; the chip is drawn on the same canvas as the
        // quote bars, so the code stays selectable text that wraps on its baseline.
        var chips = GuiSource.Text("Controls", "MarkdownBlock.CodeChips.cs");
        Assert.Contains("TakeOverlayRect(ref used)", chips, StringComparison.Ordinal);
        // The side padding is an empty box in layout, never a space character: a copied
        // selection must hold exactly the reply's text.
        Assert.Contains("new Border { Width = CodeChipPadX", chips, StringComparison.Ordinal);
        Assert.DoesNotContain("\\u200", chips, StringComparison.Ordinal);
        Assert.DoesNotContain("\\u2009", GuiSource.Text("Controls", "MarkdownBlock.cs"), StringComparison.Ordinal);

        var bars = GuiSource.Text("Controls", "MarkdownBlock.QuoteBars.cs");
        Assert.Contains("_quoteBars.Children.Add(rect)", bars, StringComparison.Ordinal);
        Assert.Contains("\"RuInlineCodeBrush\"", bars, StringComparison.Ordinal);
        Assert.Contains("x:Key=\"RuInlineCodeBrush\"", GuiSource.Text("App.xaml"), StringComparison.Ordinal);
    }
}
