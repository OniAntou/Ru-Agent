using RuApp.Models;
using RuApp.Services;
using Xunit;

namespace RuApp.Tests;

public sealed class ReplyTextPacingTests
{
    private const long Cadence = 50;

    private static ChatMessageItem Streaming(string content = "") =>
        new() { Role = "assistant", Content = content, IsStreaming = true };

    [Fact]
    public void A_delta_renders_now_once_the_cadence_has_passed_and_waits_otherwise()
    {
        var pacing = new ReplyTextPacing();
        var message = Streaming();

        Assert.Equal(0, pacing.Defer(message, "hello", now: 1_000, Cadence));
        pacing.MarkApplied(now: 1_000);
        Assert.Equal(30, pacing.Defer(message, "hello world", now: 1_020, Cadence));
    }

    [Fact]
    public void A_burst_is_shown_in_slices_and_its_end_is_left_to_the_flush()
    {
        var pacing = new ReplyTextPacing();
        var message = Streaming();
        var target = string.Concat(Enumerable.Repeat("word ", 40));
        pacing.Defer(message, target, now: 0, Cadence);

        var slice = Assert.IsType<ReplyTextSlice>(pacing.NextSlice(message, textBase: 0, animationsEnabled: true));
        Assert.True(slice.Text.Length is > 0 and < 200);
        Assert.StartsWith(slice.Text, target, StringComparison.Ordinal);
        Assert.Equal(target, slice.Target);

        message.Content = target[..(target.Length - 2)];
        Assert.Null(pacing.NextSlice(message, textBase: 0, animationsEnabled: true));
    }

    [Fact]
    public void Pacing_stops_for_animations_off_rewritten_text_another_message_or_a_settled_turn()
    {
        var target = string.Concat(Enumerable.Repeat("word ", 40));
        ReplyTextPacing Owing(ChatMessageItem message)
        {
            var pacing = new ReplyTextPacing();
            pacing.Defer(message, target, now: 0, Cadence);
            return pacing;
        }

        var message = Streaming();
        Assert.Null(Owing(message).NextSlice(message, 0, animationsEnabled: false));
        Assert.Null(Owing(message).NextSlice(Streaming(), 0, animationsEnabled: true));

        var rewritten = Streaming("something else");
        Assert.Null(Owing(rewritten).NextSlice(rewritten, 0, animationsEnabled: true));

        var settled = Streaming();
        settled.IsStreaming = false;
        Assert.Null(Owing(settled).NextSlice(settled, 0, animationsEnabled: true));
    }

    [Fact]
    public void After_a_steer_slices_continue_past_the_text_earlier_bubbles_show()
    {
        var pacing = new ReplyTextPacing();
        var message = Streaming("ab");
        var target = "earlier " + "ab" + string.Concat(Enumerable.Repeat("word ", 40));
        pacing.Defer(message, target, now: 0, Cadence);

        var slice = Assert.IsType<ReplyTextSlice>(pacing.NextSlice(message, textBase: 8, animationsEnabled: true));
        Assert.True(slice.Text.Length > 10);
        Assert.StartsWith("earlier ab", slice.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_flush_takes_the_owed_text_once_and_never_overwrites_a_settled_turn()
    {
        var pacing = new ReplyTextPacing();
        var message = Streaming("hel");
        pacing.Defer(message, "hello", now: 0, Cadence);

        var owed = pacing.TakeFlush(message);
        Assert.Equal((message, "hello"), owed);
        Assert.Null(pacing.TakeFlush(message));

        pacing.Defer(message, "hello again", now: 0, Cadence);
        message.IsStreaming = false;
        Assert.Null(pacing.TakeFlush(message));

        var shown = Streaming("same");
        pacing.Defer(shown, "same", now: 0, Cadence);
        Assert.Null(pacing.TakeFlush(shown));

        pacing.Defer(Streaming(), "other", now: 0, Cadence);
        Assert.Null(pacing.TakeFlush(Streaming()));
    }
}
