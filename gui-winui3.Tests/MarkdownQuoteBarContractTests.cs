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
        Assert.Contains("_quoteBars.Children.Add(chip)", chips, StringComparison.Ordinal);
        // The side padding is an empty box in layout, never a space character: a copied
        // selection must hold exactly the reply's text.
        Assert.Contains("new Border { Width = CodeChipPadX", chips, StringComparison.Ordinal);
        Assert.DoesNotContain("\\u200", chips, StringComparison.Ordinal);
        Assert.DoesNotContain("\\u2009", GuiSource.Text("Controls", "MarkdownBlock.cs"), StringComparison.Ordinal);

        var bars = GuiSource.Text("Controls", "MarkdownBlock.QuoteBars.cs");
        Assert.Contains("\"RuInlineCodeBrush\"", bars, StringComparison.Ordinal);
        Assert.Contains("x:Key=\"RuInlineCodeBrush\"", GuiSource.Text("App.xaml"), StringComparison.Ordinal);
    }

    [Fact]
    public void Streaming_redraws_only_the_rows_after_the_retained_prefix()
    {
        // A growing reply replaces only its tail rows. Keeping the already drawn rows'
        // shapes reuses their geometry until the width changes or a layout toggle inside
        // a code card forces a full redraw.
        var rendering = GuiSource.Text("Controls", "MarkdownBlock.Rendering.cs");
        Assert.Contains("_decorationsDirtyFrom = Math.Min(_decorationsDirtyFrom, retained)",
            rendering, StringComparison.Ordinal);
        var bars = GuiSource.Text("Controls", "MarkdownBlock.QuoteBars.cs");
        Assert.Contains("_drawnDecorations", bars, StringComparison.Ordinal);
        Assert.Contains("Math.Abs(width - _decorationsWidth)", bars, StringComparison.Ordinal);
        Assert.Contains("_drawnDecorations.RemoveRange(from", bars, StringComparison.Ordinal);
        var chips = GuiSource.Text("Controls", "MarkdownBlock.CodeChips.cs");
        Assert.Contains("DrawCodeChips(RenderedBlock row", chips, StringComparison.Ordinal);
        Assert.Contains("shapes.Add(chip)", chips, StringComparison.Ordinal);
    }
}
