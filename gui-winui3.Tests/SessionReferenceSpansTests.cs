using RuApp.Services;
using Xunit;

namespace RuApp.Tests;

public sealed class SessionReferenceSpansTests
{
    private const string A = "0123456789abcdef0123456789abcdef";
    private const string B = "fedcba9876543210fedcba9876543210";
    private const string Plan = "Kế hoạch ra mắt";

    private static SessionReferenceSpan Span(int start, string title, string id = A, bool resolved = true) =>
        new(id, title, start, title.Length, resolved);

    [Fact]
    public void Choosing_a_chat_puts_its_title_inline_where_the_query_was_and_never_an_id()
    {
        const string draft = "Ask @ke please";
        var trigger = SessionReferenceText.FindTrigger(draft, 7)!.Value;

        var edit = SessionReferenceSpans.CompleteInline(draft, trigger, A, Plan);

        Assert.Equal("Ask Kế hoạch ra mắt please", edit.Text);
        Assert.Equal("Ask Kế hoạch ra mắt ".Length, edit.CaretIndex);
        Assert.Equal(new SessionReferenceSpan(A, Plan, 4, Plan.Length), edit.Span);
        Assert.Equal(Plan, edit.Text.Substring(edit.Span.Start, edit.Span.Length));
        Assert.DoesNotContain("@session:", edit.Text, StringComparison.Ordinal);
        Assert.DoesNotContain(A, edit.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_title_at_the_end_or_before_punctuation_keeps_one_natural_separator()
    {
        var atEnd = SessionReferenceSpans.CompleteInline("compare @pl", SessionReferenceText.FindTrigger("compare @pl", 11)!.Value, A, "Recent plan");
        Assert.Equal("compare Recent plan ", atEnd.Text);
        Assert.Equal(atEnd.Text.Length, atEnd.CaretIndex);
        Assert.Equal("compare ".Length, atEnd.Span.Start);

        var parens = SessionReferenceSpans.CompleteInline("(@ke)", SessionReferenceText.FindTrigger("(@ke)", 4)!.Value, B, "Fix login bug");
        Assert.Equal("(Fix login bug)", parens.Text);
        Assert.Equal(1, parens.Span.Start);
        Assert.Equal("(Fix login bug".Length, parens.CaretIndex);

        var comma = SessionReferenceSpans.CompleteInline("Ask @ke, please", SessionReferenceText.FindTrigger("Ask @ke, please", 7)!.Value, A, Plan);
        Assert.Equal("Ask Kế hoạch ra mắt, please", comma.Text);
    }

    [Fact]
    public void Inserting_from_the_menu_places_a_title_at_the_caret_with_a_trailing_space()
    {
        var empty = SessionReferenceSpans.InsertInline(string.Empty, 0, A, "Hello em");
        Assert.Equal("Hello em ", empty.Text);
        Assert.Equal(empty.Text.Length, empty.CaretIndex);
        Assert.Equal(new SessionReferenceSpan(A, "Hello em", 0, "Hello em".Length), empty.Span);

        var afterWord = SessionReferenceSpans.InsertInline("So sánh", 7, A, "Hello em");
        Assert.Equal("So sánh Hello em ", afterWord.Text);
        Assert.Equal("So sánh ".Length, afterWord.Span.Start);
        Assert.Equal(afterWord.Text.Length, afterWord.CaretIndex);

        var before = SessionReferenceSpans.InsertInline("please review", 0, B, "Fix login bug");
        Assert.Equal("Fix login bug please review", before.Text);
        Assert.Equal(0, before.Span.Start);
    }

    [Fact]
    public void A_title_span_moves_with_text_typed_or_deleted_around_it()
    {
        var draft = "Ask Kế hoạch ra mắt please";
        var spans = new[] { Span(4, Plan) };

        var before = "Hãy " + draft;
        var shifted = Assert.Single(SessionReferenceSpans.Adjust(spans, draft, before));
        Assert.Equal(4 + "Hãy ".Length, shifted.Start);
        Assert.Equal(Plan, before.Substring(shifted.Start, shifted.Length));

        const string shorter = "Ask Kế hoạch ra mắt please!";
        Assert.Equal(4, SessionReferenceSpans.Adjust(spans, draft, shorter)[0].Start);

        // Typing directly at either edge stays outside the title.
        var typedBefore = "Ask XKế hoạch ra mắt please";
        var edgeStart = Assert.Single(SessionReferenceSpans.Adjust(spans, draft, typedBefore));
        Assert.Equal(5, edgeStart.Start);
        Assert.Equal(Plan, typedBefore.Substring(edgeStart.Start, edgeStart.Length));
        var typedAfter = "Ask Kế hoạch ra mắtX please";
        Assert.Equal(spans[0], Assert.Single(SessionReferenceSpans.Adjust(spans, draft, typedAfter)));

        // Editing the visible title itself detaches the id; the words remain ordinary text.
        Assert.Empty(SessionReferenceSpans.Adjust(spans, draft, "Ask Kế hoạch ra mắtX please".Replace("mắtX", "mặtX")));
        Assert.Empty(SessionReferenceSpans.Adjust(spans, draft, "Ask Kế hoạch ra mắ please"));
        Assert.Empty(SessionReferenceSpans.Adjust(spans, draft, "Ask Kế hoạch ra mắt please".Replace("Kế hoạch", "Kế hoạc")));
    }

    [Fact]
    public void Several_spans_shift_together_and_an_edit_inside_one_detaches_only_that_one()
    {
        var draft = "Xem Kế hoạch ra mắt và Refactor the billing ledger nhé";
        var first = Span(draft.IndexOf("Kế hoạch", StringComparison.Ordinal), Plan);
        var second = Span(draft.IndexOf("Refactor the billing ledger", StringComparison.Ordinal), "Refactor the billing ledger", B);
        var spans = new[] { first, second };

        var prefixed = "Hãy " + draft;
        var shifted = SessionReferenceSpans.Adjust(spans, draft, prefixed);
        Assert.Equal(first.Start + 4, shifted[0].Start);
        Assert.Equal(second.Start + 4, shifted[1].Start);
        Assert.Equal(Plan, prefixed.Substring(shifted[0].Start, shifted[0].Length));
        Assert.Equal("Refactor the billing ledger", prefixed.Substring(shifted[1].Start, shifted[1].Length));

        var edited = draft.Replace("billing", "billng");
        var remaining = Assert.Single(SessionReferenceSpans.Adjust(spans, draft, edited));
        Assert.Equal(A, remaining.SessionId);
        Assert.Equal(first.Start, remaining.Start);
        Assert.Equal(Plan, edited.Substring(remaining.Start, remaining.Length));
    }

    [Fact]
    public void Backspace_or_delete_at_a_link_boundary_removes_the_whole_inline_reference()
    {
        var text = "Ask Kế hoạch ra mắt please";
        var span = Span(4, Plan);
        var spans = new[] { span };
        var afterTrailingSpace = span.End + 1;

        var backspaceAfter = SessionReferenceSpans.RemoveAtCaret(text, afterTrailingSpace, backspace: true, spans);
        Assert.NotNull(backspaceAfter);
        Assert.Equal("Ask please", backspaceAfter.Value.Text);
        Assert.Equal("Ask ".Length, backspaceAfter.Value.CaretIndex);

        var backspaceAtEnd = SessionReferenceSpans.RemoveAtCaret(text, span.End, backspace: true, spans);
        Assert.Equal("Ask please", backspaceAtEnd!.Value.Text);

        var deleteBefore = SessionReferenceSpans.RemoveAtCaret(text, span.Start, backspace: false, spans);
        Assert.Equal("Ask please", deleteBefore!.Value.Text);
        Assert.Equal("Ask ".Length, deleteBefore.Value.CaretIndex);

        Assert.Null(SessionReferenceSpans.RemoveAtCaret(text, 2, backspace: true, spans));
        Assert.Null(SessionReferenceSpans.RemoveAtCaret(text, text.Length, backspace: false, spans));
    }

    [Fact]
    public void Removing_a_title_next_to_punctuation_leaves_the_punctuation_joined()
    {
        var text = "(Kế hoạch ra mắt)";
        var span = Span(1, Plan);

        var removal = SessionReferenceSpans.RemoveAtCaret(text, span.Start, backspace: false, [span]);
        Assert.Equal("()", removal!.Value.Text);
        Assert.Equal(1, removal.Value.CaretIndex);
    }

    [Fact]
    public void A_reference_only_on_a_single_line_gets_a_readable_normalized_title()
    {
        Assert.Equal("Kế hoạch ra mắt", SessionReferenceSpans.NormalizeTitle("  Kế hoạch\n  ra\tmắt "));
        Assert.Equal(SessionReferenceSpans.FallbackTitle, SessionReferenceSpans.NormalizeTitle("   "));
    }
}
