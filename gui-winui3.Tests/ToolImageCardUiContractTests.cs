using System.Reflection;
using System.Xml.Linq;
using RuApp.Models;
using Xunit;

namespace RuApp.Tests;

/// <summary>
/// The picture card a tool row shows, and the wiring that starts and drops its thumbnail read.
/// The model covers the state; this covers the markup the state reaches and the seam where the
/// view decides when an image is read.
/// </summary>
public sealed class ToolImageCardUiContractTests
{
    [Fact]
    public void The_activity_row_offers_a_picture_card_beside_the_other_panels()
    {
        var template = ActivityTemplate();
        var card = Assert.Single(
            template.Descendants(), element => element.Name.LocalName == "ToolImageCardControl");

        // Same panel slot as the edit preview and the terminal card; the row is never both.
        Assert.Equal("2", GuiSource.AttributeValue(card, "Grid.Row"));
        Assert.Equal("0,8,0,2", GuiSource.AttributeValue(card, "Margin"));
        Assert.Equal("{x:Bind}", GuiSource.AttributeValue(card, "Item"));
        Assert.Equal(
            "{x:Bind ShowToolImageCard, Mode=OneWay, Converter={StaticResource BoolToVisibilityConverter}}",
            GuiSource.AttributeValue(card, "Visibility"));
        Assert.Equal("OnToolImageOpenClick", GuiSource.AttributeValue(card, "OpenRequested"));
    }

    [Fact]
    public void The_card_draws_a_fixed_frame_with_a_caption_and_a_loading_line()
    {
        var document = GuiSource.Xml("Controls", "ToolImageCardControl.xaml");

        var image = Assert.Single(document.Descendants(), element => element.Name.LocalName == "Image");
        Assert.Equal("{x:Bind Item.ToolImagePreview, Mode=OneWay}", GuiSource.AttributeValue(image, "Source"));
        Assert.Equal("Uniform", GuiSource.AttributeValue(image, "Stretch"));
        // A raw accessibility view keeps the row's polite live region from reading the picture.
        Assert.Equal("Raw", GuiSource.AttributeValue(image, "AutomationProperties.AccessibilityView"));

        var caption = Assert.Single(
            document.Descendants(),
            element => element.Name.LocalName == "TextBlock"
                && GuiSource.AttributeValue(element, "Text") == "{x:Bind Item.ToolImageCaption, Mode=OneWay}");
        Assert.Equal("11.5", GuiSource.AttributeValue(caption, "FontSize"));

        Assert.Contains(
            document.Descendants(),
            element => element.Name.LocalName == "TextBlock"
                && GuiSource.AttributeValue(element, "Text") == "{x:Bind Item.ToolImageStatusText, Mode=OneWay}");

        // A fixed 240x150 frame: the row's height must not jump when the thumbnail arrives.
        var frame = document.Descendants().Single(element =>
            element.Name.LocalName == "Border"
            && GuiSource.AttributeValue(element, "Width") == "240"
            && GuiSource.AttributeValue(element, "Height") == "150");
        Assert.Contains("RuCanvasBrush", GuiSource.AttributeValue(frame, "Background")!, StringComparison.Ordinal);

        // The card itself uses the shared card chrome, not new colours.
        var root = document.Root!.Elements().Single();
        Assert.Contains("RuBackdropSurfaceBrush", GuiSource.AttributeValue(root, "Background")!, StringComparison.Ordinal);
        Assert.Contains("RuLineBrush", GuiSource.AttributeValue(root, "BorderBrush")!, StringComparison.Ordinal);
        Assert.Contains("AppCardCornerRadius", GuiSource.AttributeValue(root, "CornerRadius")!, StringComparison.Ordinal);
    }

    [Fact]
    public void The_card_opens_only_once_there_is_a_thumbnail_and_names_the_action()
    {
        var document = GuiSource.Xml("Controls", "ToolImageCardControl.xaml");
        var link = Assert.Single(document.Descendants(), element => element.Name.LocalName == "HyperlinkButton");

        Assert.Equal("OnOpenClick", GuiSource.AttributeValue(link, "Click"));
        Assert.Equal(
            "Screenshot taken by the agent, open full size",
            GuiSource.AttributeValue(link, "AutomationProperties.Name"));
        Assert.Equal("{x:Bind HasPreview(Item.ToolImagePreview), Mode=OneWay}", GuiSource.AttributeValue(link, "IsEnabled"));

        string code = GuiSource.Text("Controls", "ToolImageCardControl.xaml.cs");
        Assert.Contains("DependencyProperty.Register", code, StringComparison.Ordinal);
        Assert.Contains("nameof(Item), typeof(AgentActivityItem)", code, StringComparison.Ordinal);
        Assert.Contains("EventHandler<AgentActivityItem>", code, StringComparison.Ordinal);
        Assert.Contains("Bindings.Update()", code, StringComparison.Ordinal);
        Assert.Contains("bool HasPreview(", code, StringComparison.Ordinal);
    }

    [Fact]
    public void The_view_starts_a_thumbnail_read_for_a_realized_row_and_drops_a_queued_one()
    {
        string code = GuiSource.ViewText("ChatView");

        // A realized row, not every row in history, asks for its image.
        string attach = GuiSource.MethodBody(code, "AttachActivityItem");
        Assert.Contains("EnsureToolImageAsync", attach, StringComparison.Ordinal);
        // The completed frame can arrive after the row was realized.
        Assert.Contains("ImagePayloadId", attach, StringComparison.Ordinal);

        string unloaded = GuiSource.MethodBody(code, "OnActivityItemUnloaded");
        Assert.Contains("CancelPending", unloaded, StringComparison.Ordinal);

        Assert.True(GuiSource.HasMember(code, "EnsureToolImageAsync"));
        string ensure = GuiSource.MethodBody(code, "EnsureToolImageAsync");
        Assert.Contains("LoadToolImageAsync", ensure, StringComparison.Ordinal);
        Assert.Contains("OwnerRunId", ensure, StringComparison.Ordinal);
        Assert.Contains("_toolImageViewLifetime", ensure, StringComparison.Ordinal);

        // The loader owns the retry budget; the view only starts it for a realized row.
        string load = GuiSource.MethodBody(code, "LoadToolImageAsync");
        Assert.Contains("loader.EnsureAsync", load, StringComparison.Ordinal);
        Assert.Contains("OperationCanceledException", load, StringComparison.Ordinal);

        // The read is view-scoped and cancelled with the view.
        string dispose = GuiSource.MethodBody(code, "Dispose");
        Assert.Contains("_toolImageViewLifetime", dispose, StringComparison.Ordinal);
        Assert.Contains(".Cancel()", dispose, StringComparison.Ordinal);
    }

    [Fact]
    public void Clicking_the_card_reads_the_full_image_and_shows_a_dialog()
    {
        string code = GuiSource.ViewText("ChatView");

        string open = GuiSource.MethodBody(code, "OnToolImageOpenClick");
        Assert.Contains("ReadFullAsync", open, StringComparison.Ordinal);
        Assert.Contains("DecodeFullImageAsync", open, StringComparison.Ordinal);
        Assert.Contains("Could not open the screenshot.", open, StringComparison.Ordinal);

        string dialog = GuiSource.MethodBody(code, "ShowImageDialogAsync");
        Assert.Contains("ContentDialogGate.ShowAsync", dialog, StringComparison.Ordinal);
        Assert.Contains("CloseButtonText = \"Close\"", dialog, StringComparison.Ordinal);
        Assert.Contains("XamlRoot", dialog, StringComparison.Ordinal);

        // The attachment preview shares the extracted dialog helper instead of keeping a copy.
        string attachment = GuiSource.MethodBody(code, "OnImageAttachmentClick");
        Assert.Contains("ShowImageDialogAsync", attachment, StringComparison.Ordinal);
    }

    [Fact]
    public void An_image_row_is_never_grouped_away()
    {
        string grouper = GuiSource.Text("Services", "AgentActivityGrouper.cs");
        string collapse = GuiSource.MethodBody(grouper, "CollapseIdenticalCompleted");

        Assert.Contains("current.ImagePayloadId", collapse, StringComparison.Ordinal);
        Assert.Contains("previous.ImagePayloadId", collapse, StringComparison.Ordinal);
    }

    [Fact]
    public void The_payload_id_stays_off_the_public_presentation_surface()
    {
        // The id is a reference the view reads through; the row's public surface is the card,
        // not the encrypted payload the id points at. Reasoning derives from the same rule.
        var publicProperty = typeof(AgentActivityItem).GetProperty(
            "ImagePayloadId", BindingFlags.Public | BindingFlags.Instance);
        var internalProperty = typeof(AgentActivityItem).GetProperty(
            "ImagePayloadId", BindingFlags.NonPublic | BindingFlags.Instance);

        Assert.Null(publicProperty);
        Assert.NotNull(internalProperty);
        Assert.True(typeof(AgentActivityItem).GetProperty("ShowToolImageCard")!.GetMethod!.IsPublic);
    }

    private static XElement ActivityTemplate()
    {
        var template = GuiSource.Xml("Views", "ChatView.xaml").Descendants()
            .FirstOrDefault(element => element.Attribute(GuiSource.Xaml + "Key")?.Value == "AgentActivityTemplate");
        Assert.True(template is not null, "AgentActivityTemplate must exist.");
        return template!;
    }
}
