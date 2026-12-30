using RuApp.Models;
using RuApp.Services;
using Xunit;

namespace RuApp.Tests;

public sealed class SessionReferenceTextTests
{
    [Fact]
    public void The_gui_mirrors_the_hosts_eight_reference_limit() =>
        Assert.Equal(8, SessionReferenceText.MaximumReferences);

    private const string A = "0123456789abcdef0123456789abcdef";
    private const string B = "fedcba9876543210fedcba9876543210";

    [Fact]
    public void A_copied_reference_is_the_mention_the_Host_resolves()
    {
        // ADR 0071: a root session id after "@session:", nothing else.
        Assert.Equal("@session:0123456789abcdef0123456789abcdef", SessionReferenceText.For(" 0123456789abcdef0123456789abcdef "));
    }

    [Fact]
    public void Only_canonical_mentions_are_references()
    {
        var text = $"see @session:{A}. mail me@session:{B} and x@session:{A} and @sessions:{A} and @session:{A}0 and @session:{B}";
        Assert.Equal([A, B], SessionReferenceText.Ids(text));
        Assert.Equal(2, SessionReferenceText.Occurrences(text).Count);
        Assert.Equal(2, SessionReferenceText.Occurrences($"(@session:{A}) @session:{B}").Count);
    }

    [Theory]
    [InlineData("Summarize @ke", "ke", 10)]
    [InlineData("Ask (@", "", 5)]
    [InlineData("@ke hoạch", "ke hoạch", 0)]
    [InlineData("See @one then @two", "two", 14)]
    public void Typing_at_a_word_boundary_opens_a_query(string draft, string query, int start)
    {
        var trigger = SessionReferenceText.FindTrigger(draft, draft.Length);
        Assert.NotNull(trigger);
        Assert.Equal(query, trigger.Value.Query);
        Assert.Equal(start, trigger.Value.Start);
        Assert.Equal(draft.Length, trigger.Value.End);
    }

    [Theory]
    [InlineData("me@example.com", 14)]
    [InlineData("double@@name", 12)]
    [InlineData("line one @name\nmore", 20)]
    [InlineData("@session:" + A, 41)]
    [InlineData("plain text", 10)]
    public void Addresses_raw_mentions_and_newlines_are_not_a_search(string draft, int caret)
    {
        Assert.Null(SessionReferenceText.FindTrigger(draft, caret));
    }

    [Fact]
    public void A_query_is_measured_to_the_caret_and_stops_at_a_newline_or_the_bound()
    {
        Assert.Null(SessionReferenceText.FindTrigger("@" + new string('x', SessionReferenceText.MaximumQueryLength + 1), 1 + SessionReferenceText.MaximumQueryLength + 1));
        var middle = "@ke ta";
        Assert.Equal("ke", SessionReferenceText.FindTrigger(middle, 3)!.Value.Query);
        Assert.Null(SessionReferenceText.FindTrigger("@ke\n", 4));
    }

    [Fact]
    public void Only_thirty_two_lowercase_hex_characters_are_a_session_id()
    {
        Assert.True(SessionReferenceText.IsCanonicalId(A));
        Assert.False(SessionReferenceText.IsCanonicalId(A.ToUpperInvariant()));
        Assert.False(SessionReferenceText.IsCanonicalId(A[..31]));
        Assert.False(SessionReferenceText.IsCanonicalId(A + "0"));
        Assert.False(SessionReferenceText.IsCanonicalId("session:" + A));
        Assert.False(SessionReferenceText.IsCanonicalId(null));
    }

    [Fact]
    public void Removing_a_session_takes_its_text_and_adjacent_space_but_nothing_else()
    {
        var draft = $"Compare @session:{A} with @session:{B}.";
        Assert.Equal($"Compare with @session:{B}.", SessionReferenceText.Remove(draft, A).Text);
        Assert.Equal($"Compare @session:{A} with.", SessionReferenceText.Remove(draft, B).Text);
        Assert.Equal($"only @session:{A} and @session:{A} left", SessionReferenceText.Remove($"@session:{B} only @session:{A} and @session:{A} left", B).Text);
        Assert.Equal("", SessionReferenceText.Remove(SessionReferenceText.For(A), A).Text);
        Assert.Equal("untouched", SessionReferenceText.Remove("untouched", A).Text);
    }
}
