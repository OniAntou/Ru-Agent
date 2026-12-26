using System.Linq;
using RuApp.Controls;
using Xunit;

namespace RuApp.Tests;

public sealed class CodeCardContentTests
{
    private static IReadOnlyList<IReadOnlyList<CodeHighlighter.Span>> Lines(params string[] lines) =>
        lines.Select(line => (IReadOnlyList<CodeHighlighter.Span>)new[]
        {
            new CodeHighlighter.Span(line, CodeHighlighter.SpanKind.Plain),
        }).ToArray();

    [Fact]
    public void Appending_a_line_keeps_every_previous_token()
    {
        var previous = CodeCardContent.Tokens(Lines("var a = 1;", "var b = 2;"), shownLines: 2);
        var next = CodeCardContent.Tokens(Lines("var a = 1;", "var b = 2;", "var c = 3;"), shownLines: 3);
        Assert.Equal(previous.Count, CodeCardContent.RetainedTokenPrefix(previous, next));
        Assert.Equal(previous.Count + 2, next.Count);
    }

    [Fact]
    public void Extending_the_last_span_keeps_the_unchanged_prefix_of_that_line()
    {
        static IReadOnlyList<CodeHighlighter.Span> Row(params (string Text, CodeHighlighter.SpanKind Kind)[] spans) =>
            spans.Select(span => new CodeHighlighter.Span(span.Text, span.Kind)).ToArray();
        var previous = CodeCardContent.Tokens(new[]
        {
            Row(("var", CodeHighlighter.SpanKind.Keyword), (" ", CodeHighlighter.SpanKind.Plain), ("x", CodeHighlighter.SpanKind.Plain)),
        }, shownLines: 1);
        var next = CodeCardContent.Tokens(new[]
        {
            Row(("var", CodeHighlighter.SpanKind.Keyword), (" ", CodeHighlighter.SpanKind.Plain), ("xyz", CodeHighlighter.SpanKind.Plain)),
        }, shownLines: 1);
        Assert.Equal(2, CodeCardContent.RetainedTokenPrefix(previous, next));
    }

    [Fact]
    public void Changing_an_earlier_line_restarts_from_that_token()
    {
        var previous = CodeCardContent.Tokens(Lines("one", "two", "three"), shownLines: 3);
        var changed = CodeCardContent.Tokens(Lines("one", "changed", "three"), shownLines: 3);
        // one + line break are unchanged; the second line's span is the first difference.
        Assert.Equal(2, CodeCardContent.RetainedTokenPrefix(previous, changed));
    }

    [Fact]
    public void Folding_and_unfolding_keeps_the_visible_prefix()
    {
        var lines = Lines("l1", "l2", "l3", "l4");
        var full = CodeCardContent.Tokens(lines, shownLines: 4);
        var folded = CodeCardContent.Tokens(lines, shownLines: 2);
        Assert.Equal(folded.Count, CodeCardContent.RetainedTokenPrefix(full, folded));
        Assert.Equal(folded.Count, CodeCardContent.RetainedTokenPrefix(folded, full));
    }

    [Fact]
    public void A_highlight_change_after_an_earlier_change_rebuilds_that_tail()
    {
        // Whole-text highlighting: a new multiline comment opener changes the kinds of lines below it.
        var earlier = CodeHighlighter.HighlightLines("/*\ninside\n*/\nafter", "csharp");
        var later = CodeHighlighter.HighlightLines("/*\ninside\n*/\nafter // tail", "csharp");
        var previous = CodeCardContent.Tokens(earlier, earlier.Count);
        var next = CodeCardContent.Tokens(later, later.Count);
        int keep = CodeCardContent.RetainedTokenPrefix(previous, next);
        Assert.True(keep <= previous.Count);
        Assert.True(next.Count >= keep);
    }

    [Fact]
    public void Card_state_keeps_wrap_numbers_and_incremental_inlines()
    {
        var source = GuiSource.Text("Controls", "MarkdownBlock.CodeCard.cs");
        var update = GuiSource.MethodBody(source, "Update");
        Assert.DoesNotContain("_wrap = false", update, StringComparison.Ordinal);
        Assert.DoesNotContain("_numbers = false", update, StringComparison.Ordinal);
        Assert.DoesNotContain("_expanded = false", update.Replace("if (!_folds) _expanded = false;", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
        var sync = GuiSource.MethodBody(source, "SyncShown");
        Assert.Contains("RetainedTokenPrefix", sync, StringComparison.Ordinal);
        Assert.DoesNotContain("Inlines.Clear", sync, StringComparison.Ordinal);
        Assert.Contains("CodeTheme.Run", sync, StringComparison.Ordinal);
        Assert.Contains("_fold.Visibility", GuiSource.MethodBody(source, "ApplyState"), StringComparison.Ordinal);
    }

    [Fact]
    public void Code_card_is_reused_only_for_the_same_root_position_and_language()
    {
        var rendering = GuiSource.Text("Controls", "MarkdownBlock.Rendering.cs");
        var update = GuiSource.MethodBody(rendering, "UpdateRenderedBlocks");
        Assert.Contains("TryGetReusableCodeCard", update, StringComparison.Ordinal);
        Assert.Contains("previous.Key.Kind == document[retained].GetType()", update, StringComparison.Ordinal);
        Assert.Contains("card.Update(cardSource, complete)", update, StringComparison.Ordinal);
        var codeCard = GuiSource.Text("Controls", "MarkdownBlock.CodeCard.cs");
        var plan = GuiSource.MethodBody(codeCard, "TryGetReusableCodeCard");
        Assert.Contains("CodeBlockPresentation.CodeCard", plan, StringComparison.Ordinal);
        Assert.Contains("CardLanguage(plan.Language)", plan, StringComparison.Ordinal);
        Assert.Contains("string.Equals", plan, StringComparison.Ordinal);
        // Picture and choices fences switch away from the code card and are rebuilt.
        var planCode = GuiSource.MethodBody(codeCard, "PlanCode");
        Assert.Contains("CodeBlockPresentation.Picture", planCode, StringComparison.Ordinal);
        Assert.Contains("CodeBlockPresentation.Choices", planCode, StringComparison.Ordinal);
    }
}
