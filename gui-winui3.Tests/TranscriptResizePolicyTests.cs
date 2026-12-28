using RuApp.Services;
using Xunit;

namespace RuApp.Tests;

/// <summary>
/// The live width preview stays cheap by reflowing only ordinary visible rows. Long
/// prose, code fences and inline code carry embedded controls and decoration redraws,
/// so they keep their old width during a gesture and settle once when it ends.
/// </summary>
public sealed class TranscriptResizePolicyTests
{
    [Fact]
    public void Empty_and_short_plain_rows_stay_on_the_live_preview()
    {
        Assert.False(TranscriptResizePolicy.ShouldDeferLiveReflow(System.Array.Empty<string?>()));
        Assert.False(TranscriptResizePolicy.ShouldDeferLiveReflow(new[] { null, "short question", "A short answer." }));
        Assert.True(TranscriptResizePolicy.ReflowWeight("A short answer with `code`.") < TranscriptResizePolicy.LiveReflowBudget);
    }

    [Fact]
    public void A_long_visible_row_defers_its_reflow()
    {
        var longReply = new string('x', (int)TranscriptResizePolicy.LiveReflowBudget + 1);
        Assert.True(TranscriptResizePolicy.ShouldDeferLiveReflow(new[] { "question", longReply }));
    }

    [Fact]
    public void Code_fences_and_inline_code_weigh_more_than_their_characters()
    {
        string plain = new('x', 1_000);
        string inline = plain + " `code`";
        string fenced = plain + "\n```csharp\nvar x = 1;\n```";
        Assert.Equal(inline.Length + 2 * TranscriptResizePolicy.InlineCodeRunCost,
            TranscriptResizePolicy.ReflowWeight(inline));
        Assert.Equal(fenced.Length + 2 * TranscriptResizePolicy.CodeFenceRunCost,
            TranscriptResizePolicy.ReflowWeight(fenced));
        Assert.True(TranscriptResizePolicy.ShouldDeferLiveReflow(new[] { "question", fenced + new string('x', 2_000) }));
    }

    [Fact]
    public void The_budget_sums_the_rows_on_screen()
    {
        string row = new('x', 2_000);
        Assert.False(TranscriptResizePolicy.ShouldDeferLiveReflow(new[] { row, row }));
        Assert.True(TranscriptResizePolicy.ShouldDeferLiveReflow(new[] { row, row, row, row }));
    }

    [Fact]
    public void A_heavy_greeting_with_inline_code_still_fits_a_live_preview()
    {
        // The short-message transcript realizes rows around the viewport; a handful of
        // ordinary rows must keep the smooth live width preview.
        var rows = new[]
        {
            "Short answer with `inline code` and a brief explanation of the current state. " + new string('x', 40),
            "Short answer with `inline code` and a brief explanation of the current state. " + new string('x', 40),
            "Short answer with `inline code` and a brief explanation of the current state. " + new string('x', 40),
            "Short answer with `inline code` and a brief explanation of the current state. " + new string('x', 40),
        };
        Assert.False(TranscriptResizePolicy.ShouldDeferLiveReflow(rows));
    }
}
