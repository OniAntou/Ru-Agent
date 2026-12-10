using RuBackend.Conversation;
using Xunit;

namespace RuBackend.Tests.Conversation;

public sealed class MetadataPolicyTests
{
    private readonly MetadataPolicy _policy = new();

    [Theory]
    [InlineData("Use arr[search: i] here")]
    [InlineData("Xin chào [[VTS:smile")]
    [InlineData("Mở [APP_OPEN:notepad] rồi [VOLUME:50]")]
    public void VisibleText_keeps_bracketed_text_the_retired_voice_surface_used_as_markers(string raw)
    {
        // Nothing teaches these markers any more; a reply that contains them
        // literally (an index expression, a quoted log line) shows as written.
        Assert.Equal(raw, _policy.VisibleText(raw));
    }

    [Fact]
    public void VisibleText_collapses_horizontal_whitespace_and_bounds_blank_lines()
    {
        Assert.Equal("A B\n\nC", _policy.VisibleText("A \t B  \n\n\n\nC  "));
    }

    [Fact]
    public void Blank_reply_becomes_the_controlled_safe_text()
    {
        Assert.Equal(MetadataPolicy.EmptyResponseText, _policy.VisibleText(" \n\t "));
    }
}
