using RuAgent.Cli.Tui;
using Xunit;

namespace RuAgent.Cli.Tests;

/// <summary>
/// Fenced code follows the language named on the fence, while unnamed or unknown
/// fences keep the generic language-agnostic lexer.
/// </summary>
public sealed class TuiCodeHighlightLanguageTests
{
    private static bool HasRun(IReadOnlyList<TranscriptRun> runs, string text, TuiToken token) =>
        runs.Any(run => run.Text == text && run.Token == token);

    [Fact]
    public void PythonFence_PaintsHashCommentsTripleQuotesAndKeywords()
    {
        var runs = TuiCodeHighlight.Tokenize("def f(x): # note", "py");
        Assert.True(HasRun(runs, "def", TuiToken.Brand2));
        Assert.True(HasRun(runs, "# note", TuiToken.Meta));

        var doc = TuiCodeHighlight.Tokenize("\"\"\"docstring\"\"\"", "python");
        Assert.True(HasRun(doc, "\"\"\"docstring\"\"\"", TuiToken.Ok));
    }

    [Fact]
    public void SqlFence_PaintsDoubleDashCommentsAndCaseInsensitiveKeywords()
    {
        var runs = TuiCodeHighlight.Tokenize("SELECT x FROM t -- note", "sql");
        Assert.True(HasRun(runs, "SELECT", TuiToken.Brand2));
        Assert.True(HasRun(runs, "FROM", TuiToken.Brand2));
        Assert.True(HasRun(runs, "-- note", TuiToken.Meta));
    }

    [Fact]
    public void HtmlFence_PaintsCommentsTagsAttributesAndStrings()
    {
        var runs = TuiCodeHighlight.Tokenize("<!-- note --> <div class=\"a\">", "html");
        Assert.True(HasRun(runs, "<!-- note -->", TuiToken.Meta));
        Assert.True(HasRun(runs, "<div", TuiToken.Brand2));
        Assert.True(HasRun(runs, "class", TuiToken.Brand));
        Assert.True(HasRun(runs, "\"a\"", TuiToken.Ok));
    }

    [Fact]
    public void PowerShellAndYaml_PaintHashAndBlockComments()
    {
        var ps = TuiCodeHighlight.Tokenize("<# block #> $x = 1 # note", "powershell");
        Assert.True(HasRun(ps, "<# block #>", TuiToken.Meta));
        Assert.True(HasRun(ps, "# note", TuiToken.Meta));
        Assert.True(HasRun(ps, "1", TuiToken.Brand));

        var yaml = TuiCodeHighlight.Tokenize("port: 8080 # listen", "yaml");
        Assert.True(HasRun(yaml, "8080", TuiToken.Brand));
        Assert.True(HasRun(yaml, "# listen", TuiToken.Meta));
    }

    [Fact]
    public void JavaScriptAndCSharp_PaintTemplateAndVerbatimStrings()
    {
        var js = TuiCodeHighlight.Tokenize("const s = `hi ${x}` // tail", "ts");
        Assert.True(HasRun(js, "`hi ${x}`", TuiToken.Ok));
        Assert.True(HasRun(js, "// tail", TuiToken.Meta));

        var cs = TuiCodeHighlight.Tokenize("var p = @\"C:\\temp\"; // tail", "csharp");
        Assert.True(HasRun(cs, "@\"C:\\temp\"", TuiToken.Ok));
        Assert.True(HasRun(cs, "// tail", TuiToken.Meta));
    }

    [Fact]
    public void UnnamedOrUnknownFence_KeepsTheGenericLexer()
    {
        var plain = TuiCodeHighlight.Tokenize("x = 1 # note", null);
        Assert.False(HasRun(plain, "# note", TuiToken.Meta));
        Assert.Contains(plain, run => run.Text.Contains("# note", StringComparison.Ordinal) && run.Token == TuiToken.Ink);

        var text = TuiCodeHighlight.Tokenize("SELECT x FROM t -- note", "txt");
        Assert.DoesNotContain(text, run => run.Token == TuiToken.Meta);
    }

    [Fact]
    public void PresentationFence_PassesItsLanguageToTheHighlighter()
    {
        var markdown = new TuiMarkdown { HighlightCode = true };
        Assert.Contains("py", Assert.Single(markdown.RenderPresentation("```py", 80)).Text, StringComparison.Ordinal);
        var row = Assert.Single(markdown.RenderPresentation("x = 1 # note", 80));
        Assert.True(HasRun(row.Runs, "# note", TuiToken.Meta));
        Assert.True(HasRun(row.Runs, "1", TuiToken.Brand));
    }

    [Fact]
    public void ClassicFence_PassesItsLanguageToTheHighlighter()
    {
        const TuiColorLevel level = TuiColorLevel.TrueColor;
        using var _ = TuiPalette.PinLevel(level);
        var markdown = new TuiMarkdown { HighlightCode = true };
        Assert.Contains("sql", Assert.Single(markdown.RenderLine("```sql", 80)), StringComparison.Ordinal);
        var row = Assert.Single(markdown.RenderLine("SELECT 1 -- note", 80));
        Assert.Contains(TuiPalette.Paint("SELECT", TuiToken.Brand2), row, StringComparison.Ordinal);
        Assert.Contains(TuiPalette.Paint("-- note", TuiToken.Meta), row, StringComparison.Ordinal);
    }
}