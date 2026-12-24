using System.Linq;
using Markdig;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using RuApp.Controls;
using RuApp.Services;
using Xunit;

namespace RuApp.Tests;

public sealed class SessionReferenceDisplayTests
{
    private const string Id = "5d54d12ef4d4f91a77ddff7b70a90afc";
    private const string Other = "11111111111111111111111111111111";

    [Fact]
    public void A_known_mention_in_stored_history_reads_as_its_chat_title()
    {
        var titles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [Id] = "Hello em" };

        var shown = SessionReferenceDisplay.UserMessage($"@session:{Id} hãy đọc đoạn chat này", titles);

        Assert.Equal("Hello em hãy đọc đoạn chat này", shown);
        Assert.DoesNotContain(Id, shown, StringComparison.Ordinal);
    }

    [Fact]
    public void An_unknown_mention_is_removed_with_one_adjacent_space()
    {
        Assert.Equal("hãy đọc đoạn chat này", SessionReferenceDisplay.UserMessage($"@session:{Other} hãy đọc đoạn chat này"));
        var titles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [Id] = "Kế hoạch ra mắt" };
        Assert.Equal("So sánh với Kế hoạch ra mắt.",
            SessionReferenceDisplay.UserMessage($"So sánh @session:{Other} với @session:{Id}.", titles));
        Assert.Equal("", SessionReferenceDisplay.UserMessage($"@session:{Other}"));
    }

    [Fact]
    public void Plain_messages_and_malformed_mentions_are_untouched()
    {
        const string plain = "mail me@session:5d54d12ef4d4f91a77ddff7b70a90afc or @session:short";

        Assert.Equal(plain, SessionReferenceDisplay.UserMessage(plain));
        Assert.Equal("plain text", SessionReferenceDisplay.UserMessage("plain text"));
        Assert.Equal("", SessionReferenceDisplay.UserMessage(null));
    }

    [Fact]
    public void Rebuilt_transcript_renders_stored_mentions_with_readable_titles()
    {
        var rows = SessionTranscriptBuilder.Build(
            [new("user", $"@session:{Id} hãy đọc đoạn chat này", "run-a"),
             new("assistant", "Đã đọc xong.", "run-a")],
            [],
            referenceTitles: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [Id] = "Hello em" });

        Assert.Equal("Hello em hãy đọc đoạn chat này", rows[0].Content);
        var span = Assert.Single(rows[0].SessionReferences);
        Assert.Equal(new SessionReferencePresentationSpan(Id, "Hello em", 0, 8), span);
        Assert.Equal($"[Hello em](ru-session:{Id}) hãy đọc đoạn chat này", rows[0].StyledContent);
    }

    [Fact]
    public void Bubble_markdown_styles_only_the_stored_reference_span()
    {
        const string text = "Hello em hãy đọc Hello em đoạn chat này";
        var spans = new[] { new SessionReferencePresentationSpan(Id, "Hello em", text.LastIndexOf("Hello em", StringComparison.Ordinal), 8) };

        Assert.Equal($"Hello em hãy đọc [Hello em](ru-session:{Id}) đoạn chat này",
            SessionReferenceDisplay.BubbleMarkdown(text, spans));
    }

    [Fact]
    public void A_title_with_markdown_brackets_is_escaped_in_the_bubble_link()
    {
        var message = new RuApp.Models.ChatMessageItem
        {
            Content = "[Kế hoạch] hãy đọc",
            SessionReferences = [new(Id, "[Kế hoạch]", 0, "[Kế hoạch]".Length)],
        };

        Assert.Equal("[Kế hoạch] hãy đọc", message.Content);
        Assert.Equal($@"[\[Kế hoạch\]](ru-session:{Id}) hãy đọc", message.StyledContent);
    }

    [Fact]
    public void Composer_spans_map_onto_the_readable_bubble()
    {
        var spans = SessionReferenceDisplay.FromComposerSpans(
            [new(Id, "Hello em", 0, 8), new("not-an-id", "Plain", 9, 5)]);

        var span = Assert.Single(spans);
        Assert.Equal(new SessionReferencePresentationSpan(Id, "Hello em", 0, 8), span);
    }

    [Fact]
    public void The_bubble_link_renders_the_chat_title_not_its_session_url()
    {
        var markdown = SessionReferenceDisplay.BubbleMarkdown(
            "Hello em hãy đọc đoạn chat này",
            [new(Id, "Hello em", 0, 8)]);
        var link = MarkdownEngine.Parse(markdown).Descendants().OfType<LinkInline>().Single();

        Assert.Equal(SessionReferenceDisplay.LinkScheme + Id, link.Url);
        Assert.Equal("Hello em", MarkdownBlock.SessionReferenceLinkLabel(link));
        Assert.DoesNotContain(Id, MarkdownBlock.SessionReferenceLinkLabel(link), StringComparison.Ordinal);
    }

    [Fact]
    public void An_escaped_title_in_the_bubble_link_parses_back_to_its_plain_label()
    {
        var markdown = SessionReferenceDisplay.BubbleMarkdown(
            "[Kế hoạch] hãy đọc",
            [new(Id, "[Kế hoạch]", 0, "[Kế hoạch]".Length)]);
        var link = MarkdownEngine.Parse(markdown).Descendants().OfType<LinkInline>().Single();

        Assert.Equal("[Kế hoạch]", MarkdownBlock.SessionReferenceLinkLabel(link));
    }

    [Fact]
    public void Only_the_user_bubble_enables_session_reference_links()
    {
        var xaml = GuiSource.Xml("Views", "ChatView.xaml");
        var user = xaml.Descendants().Single(element =>
            (string?)element.Attribute(GuiSource.Xaml + "Name") == "UserTextBlock");
        var assistant = xaml.Descendants().Single(element =>
            (string?)element.Attribute(GuiSource.Xaml + "Name") == "AgentReplyTextBlock");

        Assert.Equal("True", GuiSource.AttributeValue(user, "AllowSessionReferenceLinks"));
        Assert.Equal("{x:Bind StyledContent, Mode=OneWay}", GuiSource.AttributeValue(user, "MarkdownText"));
        Assert.Null(assistant.Attribute(GuiSource.Xaml + "AllowSessionReferenceLinks"));
        Assert.Contains("AllowSessionReferenceLinks", GuiSource.Text("Controls", "MarkdownBlock.cs"));
    }
}
