using Xunit;

namespace RuAgent.Client.Tests;

public sealed class GenerationSpeedTests
{
    [Fact]
    public void A_payload_with_tokens_and_a_generation_time_is_read()
    {
        Assert.True(GenerationSpeed.TryRead("""{"input_tokens":10,"output_tokens":120,"generation_ms":2000}""",
            out var tokens, out var milliseconds));
        Assert.Equal(120, tokens);
        Assert.Equal(2000, milliseconds);
    }

    [Theory]
    [InlineData("""{"output_tokens":120}""")]
    [InlineData("""{"generation_ms":2000}""")]
    [InlineData("""{"output_tokens":-1,"generation_ms":2000}""")]
    [InlineData("[1]")]
    [InlineData("not json")]
    public void An_untimed_or_malformed_payload_is_refused(string content)
    {
        Assert.False(GenerationSpeed.TryRead(content, out _, out _));
    }

    [Fact]
    public void A_turn_divides_timed_tokens_by_timed_time_and_skips_bursts()
    {
        var speed = new GenerationSpeed();
        Assert.Null(speed.TokensPerSecond);

        speed.Add(100, 2000);
        speed.Add(300, 3000);
        speed.Add(1000, 299);
        speed.Add(4, 5000);

        Assert.Equal(80, speed.TokensPerSecond);
        speed.Reset();
        Assert.Null(speed.TokensPerSecond);
    }

    [Theory]
    [InlineData(4.26, "4.3 tok/s")]
    [InlineData(61.6, "62 tok/s")]
    public void Speed_reads_with_one_decimal_only_under_ten(double rate, string expected)
    {
        Assert.Equal(expected, GenerationSpeed.Format(rate));
    }
}
