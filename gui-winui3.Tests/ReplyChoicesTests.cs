using System.Collections.ObjectModel;
using RuApp.Controls;
using RuApp.Models;
using RuApp.Services;
using Xunit;

namespace RuApp.Tests;

public sealed class ReplyChoicesTests
{
    [Fact]
    public void One_choice_per_line_with_optional_list_markers()
    {
        Assert.Equal(["Chạy test", "Commit đi", "Stop here"], ReplyChoices.Parse("Chạy test\n\n- Commit đi\n* Stop here"));
        Assert.True(ReplyChoices.IsChoices(" Choices "));
        Assert.False(ReplyChoices.IsChoices("text"));
    }

    [Theory]
    [InlineData("/skills")]
    [InlineData("- /compact")]
    [InlineData("!dir")]
    [InlineData("@file.txt")]
    [InlineData("#note")]
    [InlineData("safe‮elif")]
    [InlineData("zero​width")]
    [InlineData("tab\there")]
    public void A_line_that_could_act_or_mislead_keeps_the_whole_block_as_source(string line) =>
        Assert.Empty(ReplyChoices.Parse("Yes\n" + line));

    [Fact]
    public void Count_length_and_duplicates_are_bounded()
    {
        string eight = string.Join('\n', Enumerable.Range(1, 8).Select(number => "Option " + number));

        Assert.Equal(ReplyChoices.MaxChoices, ReplyChoices.Parse(eight).Count);
        Assert.Empty(ReplyChoices.Parse(eight + "\nOption 9"));
        Assert.Empty(ReplyChoices.Parse(new string('a', ReplyChoices.MaxChoiceChars + 1)));
        Assert.Empty(ReplyChoices.Parse("Yes\nYes"));
        Assert.Empty(ReplyChoices.Parse("  \n"));
    }

    [Fact]
    public void A_reply_closes_once_a_user_message_follows_it()
    {
        var answered = new ChatMessageItem { Role = "assistant" };
        var user = new ChatMessageItem { Role = "user" };
        var latest = new ChatMessageItem { Role = "assistant" };

        ReplyChoices.CloseAnswered([answered, user, latest]);
        Assert.False(answered.ChoicesOpen);
        Assert.True(latest.ChoicesOpen);

        ReplyChoices.CloseAnswered([answered, latest]);
        Assert.True(answered.ChoicesOpen);
    }

    [Fact]
    public void Text_segments_follow_their_reply_including_ones_added_later()
    {
        var message = new ChatMessageItem { Role = "assistant", Segments = new ObservableCollection<AssistantSegment>() };
        var early = new TextSegment("a");
        message.Segments.Add(early);

        message.ChoiceSent = true;
        var late = new TextSegment("b");
        message.Segments.Add(late);

        Assert.False(early.ChoicesOpen);
        Assert.False(late.ChoicesOpen);
        message.ChoiceSent = false;
        Assert.True(early.ChoicesOpen && late.ChoicesOpen);

        message.FollowedByUser = true;
        var rebuilt = new TextSegment("c");
        message.Segments = new ObservableCollection<AssistantSegment> { rebuilt };
        Assert.False(rebuilt.ChoicesOpen);
    }

    [Theory]
    [InlineData("```svg\n<svg/>\n```")]
    [InlineData("```choices\nYes\n```")]
    public void A_settling_reply_is_rendered_again_for_either_fence(string source) =>
        Assert.True(MarkdownPictures.MayHold(source));

    [Fact]
    public void Closed_choices_leave_the_reply_instead_of_staying_greyed_out()
    {
        // Once chosen or answered, the row is not built at all; a change of state rebuilds
        // the reply from its first choice block, keeping everything above it.
        string choices = File.ReadAllText(Source("Controls", "MarkdownBlock.Choices.cs"));
        string block = File.ReadAllText(Source("Controls", "MarkdownBlock.cs"));

        Assert.Contains("if (!widgets.ChoicesOpen())", choices, StringComparison.Ordinal);
        Assert.DoesNotContain("IsEnabled", choices, StringComparison.Ordinal);
        Assert.Contains("FindIndex(row => row.IsChoices)", block, StringComparison.Ordinal);
        Assert.Contains("RenderMarkdown()", GuiSource.MethodBody(block, "ApplyChoicesOpen"), StringComparison.Ordinal);
    }

    [Fact]
    public void Only_the_reply_templates_offer_widgets_and_a_click_goes_through_the_composer()
    {
        string xaml = File.ReadAllText(Source("Views", "ChatView.xaml"));
        string handler = File.ReadAllText(Source("Views", "ChatView.Choices.cs"));

        Assert.Equal(2, xaml.Split("AllowReplyWidgets=\"True\"").Length - 1);
        Assert.Contains("SendCurrentMessageAsync()", handler, StringComparison.Ordinal);
        Assert.Contains("SteerOrQueueCurrentComposerTurnAsync()", handler, StringComparison.Ordinal);
        Assert.Contains("Composer.Attachments.Count > 0", handler, StringComparison.Ordinal);
    }

    private static string Source(params string[] parts)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "RuAgent.slnx")))
        {
            directory = directory.Parent;
        }

        Assert.NotNull(directory);
        return Path.Combine([directory.FullName, "gui-winui3", .. parts]);
    }
}
