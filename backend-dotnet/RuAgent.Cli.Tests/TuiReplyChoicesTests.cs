using RuAgent.Cli.Tui;
using Xunit;

namespace RuAgent.Cli.Tests;

public sealed class TuiReplyChoicesTests
{
    /// <summary>The terminal has no buttons, so suggested replies read as a list to type from.</summary>
    [Fact]
    public void A_choices_fence_lists_each_reply_in_both_renderers()
    {
        var classic = new TuiMarkdown { HighlightCode = true };
        var screen = new TuiMarkdown { HighlightCode = true };
        string[] lines = ["```choices", "Run the tests", "", "Commit", "```"];

        var printed = lines.SelectMany(line => classic.RenderLine(line, 40)).ToArray();
        var presented = lines.SelectMany(line => screen.RenderPresentation(line, 40))
            .Select(row => string.Concat(row.Runs.Select(run => run.Text))).ToArray();

        Assert.Equal(["  • Run the tests", "  • Commit"], printed.Skip(1));
        Assert.Equal(["  • Run the tests", "  • Commit"], presented.Skip(1));
        Assert.False(classic.InFence);
        Assert.False(screen.InFence);
    }
}
