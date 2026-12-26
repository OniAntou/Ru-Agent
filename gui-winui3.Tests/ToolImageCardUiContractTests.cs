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
        Assert.Equal("OnToolImageRetryClick", GuiSource.AttributeValue(card, "RetryRequested"));
    }

    [Fact]
    public void The_card_draws_the_picture_in_its_own_ratio_inside_a_frame_that_holds_its_place()
    {
        var document = GuiSource.Xml("Controls", "ToolImageCardControl.xaml");

        // Expanded and compact each draw the thumbnail; the expanded one is capped, not letterboxed.
        var images = document.Descendants().Where(element => element.Name.LocalName == "Image").ToList();
        Assert.Equal(2, images.Count);
        Assert.All(images, image =>
        {
            Assert.Equal("{x:Bind Item.ToolImagePreview, Mode=OneWay}", GuiSource.AttributeValue(image, "Source"));
            Assert.Equal("Uniform", GuiSource.AttributeValue(image, "Stretch"));
            // A raw accessibility view keeps the row's polite live region from reading the picture.
            Assert.Equal("Raw", GuiSource.AttributeValue(image, "AutomationProperties.AccessibilityView"));
        });
        var expanded = images.Single(image => GuiSource.AttributeValue(image, "MaxWidth") is not null);
        Assert.Equal("480", GuiSource.AttributeValue(expanded, "MaxWidth"));
        Assert.Equal("300", GuiSource.AttributeValue(expanded, "MaxHeight"));

        // The empty frame keeps a minimum so the row does not collapse while the thumbnail loads.
        var frame = GuiSource.Require(document, "ExpandedFrame");
        Assert.Equal("280", GuiSource.AttributeValue(frame, "MinWidth"));
        Assert.Equal("140", GuiSource.AttributeValue(frame, "MinHeight"));
        Assert.Contains("RuCanvasBrush", GuiSource.AttributeValue(frame, "Background")!, StringComparison.Ordinal);

        // The compact line is a fixed small thumbnail.
        Assert.Contains(
            document.Descendants(),
            element => element.Name.LocalName == "Border"
                && GuiSource.AttributeValue(element, "Width") == "72"
                && GuiSource.AttributeValue(element, "Height") == "45");

        var captions = document.Descendants().Where(element =>
            element.Name.LocalName == "TextBlock"
            && GuiSource.AttributeValue(element, "Text") == "{x:Bind Item.ToolImageCaption, Mode=OneWay}").ToList();
        Assert.Equal(2, captions.Count);
        Assert.Contains(
            document.Descendants(),
            element => element.Name.LocalName == "TextBlock"
                && GuiSource.AttributeValue(element, "Text") == "{x:Bind Item.ToolImageStatusText, Mode=OneWay}");

        // The card is a borderless fill in the shared card colour and radius (user decision, 2026-12-06).
        var root = document.Root!.Elements().Single(element => element.Name.LocalName == "Border");
        Assert.Contains("RuBackdropSurfaceBrush", GuiSource.AttributeValue(root, "Background")!, StringComparison.Ordinal);
        Assert.Null(GuiSource.AttributeValue(root, "BorderThickness"));
        Assert.Contains("AppCardCornerRadius", GuiSource.AttributeValue(root, "CornerRadius")!, StringComparison.Ordinal);
    }

    [Fact]
    public void The_card_switches_between_the_expanded_and_compact_shape_on_the_row_state()
    {
        var document = GuiSource.Xml("Controls", "ToolImageCardControl.xaml");
        var expanded = document.Descendants().Single(element =>
            GuiSource.AttributeValue(element, "Visibility")?.StartsWith(
                "{x:Bind Item.IsToolImageExpanded", StringComparison.Ordinal) == true);
        var compact = document.Descendants().Single(element =>
            GuiSource.AttributeValue(element, "Visibility")?.StartsWith(
                "{x:Bind Item.IsToolImageCompact", StringComparison.Ordinal) == true);

        Assert.Equal("StackPanel", expanded.Name.LocalName);
        Assert.Equal("StackPanel", compact.Name.LocalName);
    }

    [Fact]
    public void The_card_opens_only_once_there_is_a_thumbnail_and_names_the_real_action()
    {
        var document = GuiSource.Xml("Controls", "ToolImageCardControl.xaml");
        var links = document.Descendants().Where(element => element.Name.LocalName == "HyperlinkButton").ToList();

        Assert.Equal(2, links.Count);
        Assert.All(links, link =>
        {
            Assert.Equal("OnOpenClick", GuiSource.AttributeValue(link, "Click"));
            // The name follows the image's kind: a read file is not a "screenshot taken by the agent".
            Assert.Equal(
                "{x:Bind Item.ToolImageOpenAutomationName, Mode=OneWay}",
                GuiSource.AttributeValue(link, "AutomationProperties.Name"));
            Assert.Equal(
                "{x:Bind HasPreview(Item.ToolImagePreview), Mode=OneWay}", GuiSource.AttributeValue(link, "IsEnabled"));
        });

        string code = GuiSource.Text("Controls", "ToolImageCardControl.xaml.cs");
        Assert.Contains("DependencyProperty.Register", code, StringComparison.Ordinal);
        Assert.Contains("nameof(Item), typeof(AgentActivityItem)", code, StringComparison.Ordinal);
        Assert.Contains("EventHandler<AgentActivityItem>", code, StringComparison.Ordinal);
        Assert.Contains("Bindings.Update()", code, StringComparison.Ordinal);
        Assert.Contains("bool HasPreview(", code, StringComparison.Ordinal);
    }

    [Fact]
    public void A_failed_card_offers_retry_beside_the_open_link_never_inside_it()
    {
        var document = GuiSource.Xml("Controls", "ToolImageCardControl.xaml");
        var retries = document.Descendants().Where(element =>
            element.Name.LocalName == "Button" && GuiSource.AttributeValue(element, "Content") == "Retry").ToList();

        Assert.Equal(2, retries.Count);
        Assert.All(retries, retry =>
        {
            Assert.Equal("OnRetryClick", GuiSource.AttributeValue(retry, "Click"));
            Assert.Equal(
                "{x:Bind Item.ShowToolImageRetry, Mode=OneWay, Converter={StaticResource BoolToVisibilityConverter}}",
                GuiSource.AttributeValue(retry, "Visibility"));
            // A button nested in the hyperlink button would swallow the click.
            Assert.DoesNotContain(retry.Ancestors(), ancestor => ancestor.Name.LocalName == "HyperlinkButton");
        });

        // The failure line is a polite live region so assistive technology hears it.
        Assert.Contains(
            document.Descendants(),
            element => element.Name.LocalName == "TextBlock"
                && GuiSource.AttributeValue(element, "Text") == "{x:Bind Item.ToolImageStatusText, Mode=OneWay}"
                && GuiSource.AttributeValue(element, "AutomationProperties.LiveSetting") == "Polite");

        string code = GuiSource.Text("Controls", "ToolImageCardControl.xaml.cs");
        Assert.Contains("RetryRequested", code, StringComparison.Ordinal);

        string view = GuiSource.ViewText("ChatView");
        string retry = GuiSource.MethodBody(view, "OnToolImageRetryClick");
        Assert.Contains("ResetToolImageFailure", retry, StringComparison.Ordinal);
        Assert.Contains("EnsureToolImageAsync", retry, StringComparison.Ordinal);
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
    public void Clicking_the_card_opens_the_viewer_on_the_messages_images()
    {
        string code = GuiSource.ViewText("ChatView");

        string open = GuiSource.MethodBody(code, "OnToolImageOpenClick");
        Assert.Contains("ToolImageViewerDialog", open, StringComparison.Ordinal);
        Assert.Contains("ToolImageSiblings", open, StringComparison.Ordinal);
        Assert.Contains("ReadFullAsync", open, StringComparison.Ordinal);
        Assert.Contains("Could not open the screenshot.", open, StringComparison.Ordinal);

        // The viewer steps through the images of the message the row belongs to.
        string siblings = GuiSource.MethodBody(code, "ToolImageSiblings");
        Assert.Contains("AgentActivities", siblings, StringComparison.Ordinal);
        Assert.Contains("IsVisibleInFeed", siblings, StringComparison.Ordinal);

        // The attachment preview is a frameless image overlay with one top-right close X.
        string dialog = GuiSource.MethodBody(code, "ShowImageDialogAsync");
        Assert.Contains("ContentDialogGate.ShowAsync", dialog, StringComparison.Ordinal);
        Assert.DoesNotContain("CloseButtonText", dialog, StringComparison.Ordinal);
        Assert.DoesNotContain("Title =", dialog, StringComparison.Ordinal);
        Assert.DoesNotContain("ScrollViewer", dialog, StringComparison.Ordinal);
        Assert.Contains("Glyph = \"\\uE711\"", dialog, StringComparison.Ordinal);
        Assert.Contains("Close image preview", dialog, StringComparison.Ordinal);
        Assert.Contains("HorizontalAlignment = HorizontalAlignment.Right", dialog, StringComparison.Ordinal);
        Assert.Contains("VerticalAlignment = VerticalAlignment.Top", dialog, StringComparison.Ordinal);
        Assert.Contains("BorderThickness = new Thickness(0)", dialog, StringComparison.Ordinal);
        Assert.Contains("dialog.Hide()", dialog, StringComparison.Ordinal);
        Assert.Contains("Microsoft.UI.Colors.Transparent", dialog, StringComparison.Ordinal);
        string attachment = GuiSource.MethodBody(code, "OnImageAttachmentClick");
        Assert.Contains("ShowImageDialogAsync", attachment, StringComparison.Ordinal);
    }

    [Fact]
    public void Clicking_a_composer_image_thumbnail_opens_the_same_preview()
    {
        var attachments = GuiSource.Require(GuiSource.Xml("Views", "ChatView.xaml"), "AttachmentPreviewList");
        var preview = Assert.Single(attachments.Descendants(), element =>
            element.Name.LocalName == "HyperlinkButton"
            && (string?)element.Attribute("Click") == "OnImageAttachmentClick");

        Assert.Equal("{x:Bind}", (string?)preview.Attribute("Tag"));
        Assert.Contains(preview.Descendants(), element => element.Name.LocalName == "Image");
        Assert.Contains(attachments.Descendants(), element =>
            element.Name.LocalName == "Button"
            && (string?)element.Attribute("Click") == "OnRemoveAttachmentClick");
    }

    [Fact]
    public void The_viewer_is_window_sized_and_offers_zoom_copy_save_and_stepping()
    {
        string viewer = GuiSource.Text("Controls", "ToolImageViewerDialog.cs");

        // The default content cap (548 px) is lifted so the dialog can use the window.
        Assert.Contains("ContentDialogMaxWidth", viewer, StringComparison.Ordinal);
        Assert.Contains("ContentDialogMaxHeight", viewer, StringComparison.Ordinal);
        Assert.Contains("ContentDialogGate.ShowAsync", viewer, StringComparison.Ordinal);
        Assert.Contains("CloseButtonText = \"Close\"", viewer, StringComparison.Ordinal);

        foreach (var name in new[]
        {
            "Previous image", "Next image", "Fit the image to the window", "Show the image at its own size",
            "Zoom out", "Zoom in", "Copy the image", "Save the image to a file",
        })
        {
            Assert.Contains($"\"{name}\"", viewer, StringComparison.Ordinal);
        }

        Assert.Contains("ZoomMode.Enabled", viewer, StringComparison.Ordinal);
        Assert.Contains("SetBitmap", viewer, StringComparison.Ordinal);
        Assert.Contains("FileSavePicker", viewer, StringComparison.Ordinal);
        Assert.Contains("ToolImageFormat.SuggestFileName", viewer, StringComparison.Ordinal);
        Assert.Contains("VirtualKey.Left", viewer, StringComparison.Ordinal);
        Assert.Contains("VirtualKey.Right", viewer, StringComparison.Ordinal);

        // One image is held at a time, and reads end with the dialog.
        string release = GuiSource.MethodBody(viewer, "Release");
        Assert.Contains("_bytes = null", release, StringComparison.Ordinal);
        Assert.Contains("_lifetime.Cancel()", release, StringComparison.Ordinal);
        string load = GuiSource.MethodBody(viewer, "LoadCurrentAsync");
        Assert.Contains("_load?.Cancel()", load, StringComparison.Ordinal);
        Assert.Contains("OperationCanceledException", load, StringComparison.Ordinal);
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
    public void The_grouper_publishes_the_compact_flag_with_the_other_derived_values()
    {
        string grouper = GuiSource.Text("Services", "AgentActivityGrouper.cs");
        string reconcile = GuiSource.MethodBody(grouper, "Reconcile");

        Assert.Contains("CompactOlderScreenshots", reconcile, StringComparison.Ordinal);
        Assert.Contains("SetToolImageCompact", reconcile, StringComparison.Ordinal);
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
