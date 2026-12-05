using RuApp.Services;
using Xunit;

namespace RuApp.Tests;

public sealed class ReplyTextPacerTests
{
    [Theory]
    [InlineData("", 0)]
    [InlineData("ab", 0)]
    [InlineData("abc", 3)]
    [InlineData("abc", 9)]
    public void A_short_or_shown_remainder_is_shown_whole(string target, int shown) =>
        Assert.Equal(target.Length, ReplyTextPacer.Next(target, shown));

    [Fact]
    public void A_burst_arrives_over_several_steps_that_always_advance()
    {
        var target = string.Concat(Enumerable.Repeat("word ", 100));
        int shown = 0, steps = 0;
        while (shown < target.Length)
        {
            int next = ReplyTextPacer.Next(target, shown);
            Assert.InRange(next, shown + 1, target.Length);
            shown = next;
            steps++;
        }

        // Several renders, yet done within about a second at the 50ms cadence.
        Assert.InRange(steps, 5, 25);
    }

    [Fact]
    public void A_step_ends_on_a_word_when_one_is_near()
    {
        const string target = "alpha beta gamma delta";
        Assert.Equal(' ', target[ReplyTextPacer.Next(target, 0)]);
    }

    [Fact]
    public void A_surrogate_pair_is_never_split()
    {
        var target = string.Concat(Enumerable.Repeat("😀", 40));
        for (int shown = 0; shown < target.Length;)
        {
            shown = ReplyTextPacer.Next(target, shown);
            Assert.Equal(0, shown % 2);
        }
    }
}
