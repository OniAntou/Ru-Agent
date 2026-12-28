using RuApp.Services;
using Xunit;

namespace RuApp.Tests;

public sealed class MarkdownRenderVisibilityTests
{
    [Fact]
    public void Visible_request_renders_and_leaves_nothing_deferred()
    {
        var gate = new MarkdownRenderGate();

        Assert.True(gate.Request(visible: true));
        Assert.False(gate.PendingWhileHidden);
        Assert.False(gate.Resume(visible: true));
    }

    [Fact]
    public void Hidden_request_is_remembered_instead_of_rendering()
    {
        var gate = new MarkdownRenderGate();

        Assert.False(gate.Request(visible: false));
        Assert.False(gate.Request(visible: false));
        Assert.True(gate.PendingWhileHidden);
        Assert.False(gate.Resume(visible: false));

        Assert.True(gate.Resume(visible: true));
        Assert.False(gate.PendingWhileHidden);
        Assert.False(gate.Resume(visible: true));
    }

    [Fact]
    public void A_visible_request_clears_deferred_work_without_a_second_resume()
    {
        var gate = new MarkdownRenderGate();

        Assert.False(gate.Request(visible: false));
        Assert.True(gate.Request(visible: true));
        Assert.False(gate.PendingWhileHidden);
        Assert.False(gate.Resume(visible: true));
    }

    [Fact]
    public void Collapsed_markdown_skips_the_render_and_catches_up_on_reveal()
    {
        string code = GuiSource.Text("Controls", "MarkdownBlock.cs");
        string constructor = GuiSource.MethodBody(code, "MarkdownBlock");
        Assert.Contains("RegisterPropertyChangedCallback(UIElement.VisibilityProperty", constructor, StringComparison.Ordinal);
        Assert.Contains("_renderGate.Resume(Visibility == Visibility.Visible)", constructor, StringComparison.Ordinal);
        Assert.Contains("RenderMarkdown(suppressArrival: true);", constructor, StringComparison.Ordinal);
        Assert.Contains("QueueQuoteBars();", constructor, StringComparison.Ordinal);

        string render = GuiSource.MethodBody(code, "RenderMarkdown");
        int guard = render.IndexOf("_renderGate.Request(Visibility == Visibility.Visible)", StringComparison.Ordinal);
        int prepare = render.IndexOf("MarkdownRenderPlan.PrepareSource", StringComparison.Ordinal);
        Assert.True(guard >= 0, "RenderMarkdown must ask the gate before doing any work.");
        Assert.True(prepare > guard, "A hidden block must skip source preparation and parsing.");
        Assert.Contains("wasEmpty && source.Length > 0 && IsStreaming && !suppressArrival", render, StringComparison.Ordinal);
    }

    [Fact]
    public void The_legacy_reply_block_keeps_its_visible_binding()
    {
        // The optimization lives inside MarkdownBlock; the template still binds the
        // full reply content and decides visibility exactly as before.
        var document = GuiSource.Xml("Views", "ChatView.xaml");
        var legacy = GuiSource.Require(document, "AgentReplyTextBlock");

        Assert.Equal("MarkdownBlock", legacy.Name.LocalName);
        Assert.Equal("{x:Bind Content, Mode=OneWay}", GuiSource.AttributeValue(legacy, "MarkdownText"));
        Assert.StartsWith("{x:Bind ShowLegacyText", GuiSource.AttributeValue(legacy, "Visibility") ?? string.Empty, StringComparison.Ordinal);
    }
}
