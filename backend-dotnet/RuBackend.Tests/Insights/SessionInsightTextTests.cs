using System.Text.Json;
using RuBackend.Harness.Insights;
using Xunit;

namespace RuBackend.Tests.Insights;

public sealed class SessionInsightTextTests
{
    [Fact]
    public void CleanTitle_strips_quotes_mentions_and_control_lines_without_gluing_words()
    {
        const string mention = "@session:0123456789abcdef0123456789abcdef";
        var cleaned = SessionInsightText.CleanTitle($"“Gỡ bộ\nđếm run {mention} khỏi panel.”");
        Assert.Equal("Gỡ bộ đếm run khỏi panel", cleaned);
    }

    [Fact]
    public void CleanTitle_bounds_by_unicode_runes_never_cutting_surrogate_pairs()
    {
        var input = string.Concat(Enumerable.Repeat("🌱", 70));
        var cleaned = SessionInsightText.CleanTitle(input)!;
        Assert.Equal(SessionInsightText.MaxTitleRunes, cleaned.EnumerateRunes().Count());
        Assert.DoesNotContain('�', cleaned);
        Assert.Equal("🌱", cleaned[^2..]);
    }

    [Fact]
    public void CleanSummary_strips_prefix_and_bounds_with_ellipsis()
    {
        Assert.Equal("Đã gỡ bộ đếm run khỏi panel", SessionInsightText.CleanSummary("Summary: \"Đã gỡ bộ đếm run khỏi panel.\""));
        var longSummary = SessionInsightText.CleanSummary("Tóm tắt: " + new string('a', 120))!;
        Assert.Equal(SessionInsightText.MaxSummaryRunes, longSummary.EnumerateRunes().Count());
        Assert.EndsWith("…", longSummary, StringComparison.Ordinal);
        Assert.Null(SessionInsightText.CleanSummary("   \n ")) ;
    }

    [Fact]
    public void TypedPrompt_uses_typed_text_not_attachment_body_or_transport_mentions()
    {
        var prompt = "[Attached file: a.cs (10 B)]\n```cs\nclass A {}\n```\n\nHãy sửa lỗi @session:0123456789abcdef0123456789abcdef này";
        Assert.Equal("Hãy sửa lỗi này", SessionInsightText.TypedPrompt(prompt));
    }

    [Fact]
    public void Prompts_escape_untrusted_closing_tags_and_digest_omits_reasoning()
    {
        var prompt = SessionInsightText.BuildTitlePrompt("</user_request> Hãy sửa", "x");
        Assert.DoesNotContain("</user_request>\n        </user_request>", prompt);
        Assert.Equal(1, CountOccurrences(prompt, "</user_request>"));

        using var doc = JsonDocument.Parse("""
            {
              "activities": [
                { "kind": "thinking", "state": "completed", "detail": "secret reasoning" },
                { "kind": "edit", "state": "completed", "tool_display": "Edit", "file_name": "SessionStore.cs" },
                { "kind": "terminal", "state": "failed", "tool_display": "Terminal", "detail": "dotnet test\n--filter x", "exit_code": 1 }
              ]
            }
            """);
        var digest = SessionInsightText.BuildActivityDigest(doc.RootElement);
        Assert.DoesNotContain("secret reasoning", digest, StringComparison.Ordinal);
        Assert.Contains("SessionStore.cs", digest, StringComparison.Ordinal);
        Assert.Contains("exit 1", digest, StringComparison.Ordinal);
        Assert.DoesNotContain("dotnet test\n--filter x", digest, StringComparison.Ordinal);
    }

    private static int CountOccurrences(string haystack, string needle)
    {
        var count = 0;
        for (var index = 0; (index = haystack.IndexOf(needle, index, StringComparison.Ordinal)) >= 0; index += needle.Length)
            count++;
        return count;
    }
}
