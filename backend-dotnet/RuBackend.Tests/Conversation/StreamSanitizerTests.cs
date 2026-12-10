using System.Text;
using RuBackend.Conversation;
using Xunit;

namespace RuBackend.Tests.Conversation;

public sealed class StreamSanitizerTests
{
    private readonly StreamSanitizer _sanitizer = new();

    [Fact]
    public void Append_accepts_incremental_overlapping_and_cumulative_provider_text()
    {
        var raw = _sanitizer.Append(string.Empty, "Chào ");
        raw = _sanitizer.Append(raw, "o anh");
        Assert.Equal("Chào anh", raw);

        raw = _sanitizer.Append(raw, "Chào anh nhé");
        Assert.Equal("Chào anh nhé", raw);
        Assert.Equal(raw, _sanitizer.Append(raw, "Chào"));
    }

    [Fact]
    public void Visible_shows_bracketed_text_as_soon_as_it_streams()
    {
        // The retired voice surface's [[VTS:]] / [search:] markers are no longer held
        // back: a reply streams every character, including a partial "[[" or "[SEAR".
        var raw = _sanitizer.Append(string.Empty, "arr[[i");
        Assert.Equal("arr[[i", _sanitizer.Visible(raw));
        raw = _sanitizer.Append(raw, "]] và [SEARCH: x]");
        Assert.Equal("arr[[i]] và [SEARCH: x]", _sanitizer.Visible(raw));
    }

    [Fact]
    public void Visible_normalizes_to_NFC_without_altering_normal_brackets()
    {
        var decomposed = "Cha\u0300o anh dùng [value]";

        var visible = _sanitizer.Visible(decomposed);

        Assert.Equal("Chào anh dùng [value]", visible);
        Assert.True(visible.IsNormalized(NormalizationForm.FormC));
    }
}
