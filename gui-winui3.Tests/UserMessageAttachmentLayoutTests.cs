using System.Xml.Linq;
using Xunit;

namespace RuApp.Tests;

public sealed class UserMessageAttachmentLayoutTests
{
    [Fact]
    public void Attachment_only_messages_show_no_empty_text_bubble_and_caption_changes_notify_the_view()
    {
        var message = new RuApp.Models.ChatMessageItem();
        message.Attachments.Add(new RuApp.Models.ImageAttachmentItem { FileName = "photo.png" });
        Assert.True(message.HasAttachments);
        Assert.False(message.HasText);
        var changed = new List<string?>();
        message.PropertyChanged += (_, args) => changed.Add(args.PropertyName);

        message.Content = "Here is the image";

        Assert.True(message.HasText);
        Assert.Contains(nameof(message.HasText), changed);
        message.Content = " \n ";
        Assert.False(message.HasText);
    }

    [Fact]
    public void Hydrating_attachments_after_the_row_is_bound_notifies_the_view()
    {
        var message = new RuApp.Models.ChatMessageItem();
        var changed = new List<string?>();
        message.PropertyChanged += (_, args) => changed.Add(args.PropertyName);
        Assert.False(message.HasAttachments);

        // Reopened chats add the loaded thumbnail to the existing collection once the
        // restored row is already on screen, so the flag derived from its count must change.
        message.Attachments.Add(new RuApp.Models.ImageAttachmentItem { FileName = "photo.png" });
        Assert.True(message.HasAttachments);
        Assert.Contains(nameof(RuApp.Models.ChatMessageItem.HasAttachments), changed);

        changed.Clear();
        message.Attachments.Clear();
        Assert.False(message.HasAttachments);
        Assert.Contains(nameof(RuApp.Models.ChatMessageItem.HasAttachments), changed);

        changed.Clear();
        message.Attachments = new System.Collections.ObjectModel.ObservableCollection<RuApp.Models.ImageAttachmentItem>
        {
            new() { FileName = "other.png" }
        };
        Assert.True(message.HasAttachments);
        Assert.Contains(nameof(RuApp.Models.ChatMessageItem.HasAttachments), changed);
    }

    [Fact]
    public void A_long_message_bubble_leaves_a_fifth_of_the_column_free_and_follows_its_width()
    {
        var message = new RuApp.Models.ChatMessageItem { ContentWidth = 1000 };
        Assert.Equal(800, message.UserBubbleMaxWidth);
        var changed = new List<string?>();
        message.PropertyChanged += (_, args) => changed.Add(args.PropertyName);

        message.ContentWidth = 700;

        Assert.Equal(560, message.UserBubbleMaxWidth);
        Assert.Contains(nameof(message.UserBubbleMaxWidth), changed);
        var bubble = GuiSource.Require(GuiSource.Xml("Views", "ChatView.xaml"), "UserTextBubble");
        Assert.Equal("{x:Bind UserBubbleMaxWidth, Mode=OneWay}", GuiSource.AttributeValue(bubble, "MaxWidth"));
        Assert.Equal("Right", GuiSource.AttributeValue(bubble, "HorizontalAlignment"));
    }

    [Fact]
    public void Images_and_files_are_outside_the_text_bubble()
    {
        var template = GuiSource.Xml("Views", "ChatView.xaml").Descendants()
            .Single(element => (string?)element.Attribute(GuiSource.Xaml + "Key") == "UserMessageTemplate");
        var text = template.Descendants().Single(element =>
            (string?)element.Attribute(GuiSource.Xaml + "Name") == "UserTextBlock");
        var bubble = text.Ancestors().First(element => element.Name.LocalName == "Border");
        var attachments = template.Descendants().Single(element => element.Name.LocalName == "ItemsControl"
            && ((string?)element.Attribute("ItemsSource"))?.Contains("Attachments", StringComparison.Ordinal) == true);

        Assert.False(GuiSource.IsDescendantOf(attachments, bubble),
            "Attachments must be separate from the user's text bubble.");
        Assert.Contains(attachments.Ancestors(), element => ReferenceEquals(element, bubble.Parent));
        Assert.Contains(attachments.Descendants(), element => element.Name.LocalName == "HyperlinkButton"
            && (string?)element.Attribute("Click") == "OnImageAttachmentClick");
        Assert.Contains(bubble.Parent!.Descendants(), element => element.Name.LocalName == "MenuFlyoutItem"
            && (string?)element.Attribute("Click") == "OnCopyMessageContentClick");
        Assert.Contains("HasText", GuiSource.AttributeValue(bubble, "Visibility"));
    }

    [Fact]
    public void A_reopened_image_count_is_rendered_beside_the_attachment_row()
    {
        var template = GuiSource.Xml("Views", "ChatView.xaml").Descendants()
            .Single(element => (string?)element.Attribute(GuiSource.Xaml + "Key") == "UserMessageTemplate");

        Assert.Contains(template.Descendants(), element =>
            (string?)element.Attribute("Text") == "{x:Bind MissingImagesLabel, Mode=OneWay}");
        Assert.Contains(template.Descendants(), element =>
            ((string?)element.Attribute("Visibility"))?.Contains("HasMissingImages", StringComparison.Ordinal) == true);
    }
}
