using RuBackend.Conversation;
using Xunit;

namespace RuBackend.Tests.Conversation;

public sealed class MetadataPolicyTests
{
    private readonly MetadataPolicy _policy = new();

    [Theory]
    [InlineData("Hay quá! [[EMO:joy]] [[VTS:vts_01, expr_01, vts_02]]")]
    [InlineData("Hay quá! [[VTS:vts_99]]")]
    [InlineData("Hay quá! [[VTS:vts_01,vts_01]]")]
    [InlineData("Hay quá! [[VTS:]]")]
    [InlineData("Hay quá! [[VOICE_PACE:quick]]")]
    public void StripVoiceMarkers_strips_every_private_marker_shape(string raw)
    {
        var visible = _policy.StripVoiceMarkers(raw);

        Assert.Equal("Hay quá!", visible);
        Assert.DoesNotContain("[[VTS:", visible, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("[[VOICE_PACE:", visible, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("[[EMO:", visible, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void StripVoiceMarkers_removes_vts_voice_and_emotion_metadata_anywhere()
    {
        var visible = _policy.StripVoiceMarkers(
            "A [[VTS:vts_01]] B [[VOICE_PACE:quick]] [[EMO:joy]] C");

        Assert.Equal("A B C", visible);
    }

    [Fact]
    public void StripVoiceMarkers_removes_the_unterminated_marker_tail()
    {
        var visible = _policy.StripVoiceMarkers("Xin chào [[VTS:smile");

        Assert.Equal("Xin chào", visible);
    }

    [Fact]
    public void Marker_only_reply_becomes_the_controlled_safe_text()
    {
        var visible = _policy.StripVoiceMarkers(
            "[[EMO:joy]] [[VTS:vts_01]] [[VOICE_PACE:quick]]");

        Assert.Equal(MetadataPolicy.EmptyResponseText, visible);
    }
}
