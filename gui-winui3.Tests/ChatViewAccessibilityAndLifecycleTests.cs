using System.Reflection;
using System.Xml.Linq;
using RuAgent.Client;
using RuAgent.Protocol.Harness;
using RuApp.Models;
using Xunit;

namespace RuApp.Tests;

/// <summary>
/// Follow-up accessibility and lifecycle contracts for the transcript: a disposed view
/// must stop listening to the controller's reasoning previews, and a presented file row
/// must offer a keyboard-invokable, named action next to its pointer shortcut.
/// </summary>
public sealed class ChatViewAccessibilityAndLifecycleTests
{
    [Fact]
    public void Dispose_detaches_the_reasoning_preview_subscription()
    {
        string code = GuiSource.ViewText("ChatView");
        Assert.Contains("ReasoningPreviewReceived += OnAgentReasoningPreviewReceived", code, StringComparison.Ordinal);

        string dispose = GuiSource.MethodBody(code, "Dispose");
        Assert.Contains("ReasoningPreviewReceived -= OnAgentReasoningPreviewReceived", dispose, StringComparison.Ordinal);
    }

    [Fact]
    public void Presented_file_rows_expose_a_focusable_open_action()
    {
        XElement template = ActivityTemplate();
        var open = Assert.Single(template.Descendants(), element =>
            element.Name.LocalName is "Button" or "HyperlinkButton"
            && GuiSource.AttributeValue(element, "Click") == "OnDeliverableOpenClick");
        Assert.Equal("{x:Bind}", GuiSource.AttributeValue(open, "Tag"));
        Assert.Equal("3", GuiSource.AttributeValue(open, "Grid.Column"));
        Assert.Contains("ShowDeliverableOpen", GuiSource.AttributeValue(open, "Visibility") ?? string.Empty, StringComparison.Ordinal);
        Assert.Contains("DeliverableOpenAutomationName", GuiSource.AttributeValue(open, "Name") ?? string.Empty, StringComparison.Ordinal);

        string code = GuiSource.ViewText("ChatView");
        string handler = GuiSource.MethodBody(code, "OnDeliverableOpenClick");
        Assert.Contains("AgentActivityKind.Deliverable", handler, StringComparison.Ordinal);
        Assert.Contains("OpenPresentedFileAsync(", handler, StringComparison.Ordinal);

        // The whole-header pointer shortcut must not fire a second open when the button itself was clicked.
        Assert.Contains("ButtonBase", GuiSource.MethodBody(code, "IsInsideToggle"), StringComparison.Ordinal);
    }

    [Fact]
    public void Only_a_deliverable_with_a_path_offers_the_open_action()
    {
        var itemType = typeof(AgentActivityItem);
        var show = itemType.GetProperty("ShowDeliverableOpen", BindingFlags.Public | BindingFlags.Instance);
        var name = itemType.GetProperty("DeliverableOpenAutomationName", BindingFlags.Public | BindingFlags.Instance);
        Assert.NotNull(show);
        Assert.NotNull(name);

        static AgentActivityModel Model(string id, AgentActivityKind kind, string? relativePath) => new(
            id, kind, AgentActivityState.Completed, FileName: "report.md", LineStart: null, LineEnd: null,
            Symbol: null, Count: null, Added: null, Removed: null, DurationMs: null, SafeCode: "presented",
            ToolDisplay: "present", DurableSequence: 1, TransientSequence: null, RelativePath: relativePath);

        var deliverable = new AgentActivityItem(Model("act_deliverable", AgentActivityKind.Deliverable, "out/report.md"));
        Assert.Equal(true, show!.GetValue(deliverable));
        Assert.Contains("report.md", (string?)name!.GetValue(deliverable) ?? string.Empty, StringComparison.Ordinal);

        var noPath = new AgentActivityItem(Model("act_deliverable_nopath", AgentActivityKind.Deliverable, null));
        Assert.Equal(false, show.GetValue(noPath));

        var terminal = new AgentActivityItem(Model("act_terminal", AgentActivityKind.Terminal, "out/report.md"));
        Assert.Equal(false, show.GetValue(terminal));
    }

    [Fact]
    public void Image_preview_does_not_open_after_the_session_changed_during_the_full_size_read()
    {
        string handler = GuiSource.MethodBody(GuiSource.ViewText("ChatView"), "OnImageAttachmentClick");
        Assert.Contains("string? sessionId = _activeSessionId;", handler, StringComparison.Ordinal);
        int read = handler.IndexOf("FullSizePreviewAsync", StringComparison.Ordinal);
        int guard = handler.IndexOf("_sessionOpenGeneration != generation", StringComparison.Ordinal);
        int show = handler.IndexOf("ShowImageDialogAsync", StringComparison.Ordinal);
        Assert.True(read >= 0 && guard > read, "The preview must re-check session ownership after the full-size read.");
        Assert.True(show > guard, "The ownership guard must run before the preview dialog opens.");
    }

    private static XElement ActivityTemplate()
    {
        var xaml = GuiSource.Xml("Views", "ChatView.xaml");
        return xaml.Descendants().FirstOrDefault(element =>
                   element.Attribute(GuiSource.Xaml + "Key")?.Value == "AgentActivityTemplate")
               ?? throw new InvalidOperationException("AgentActivityTemplate not found.");
    }
}
