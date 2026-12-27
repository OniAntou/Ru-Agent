using RuApp.Views;
using RuApp.Controls;
using RuApp.Models;
using RuApp.Services;
using Xunit;

namespace RuApp.Tests;

/// <summary>
/// Follow-up regression contracts for the WinUI rendering and lifetime fixes:
/// the per-row typography subscription, replayed-image hydration tracking, the
/// image viewer's clipboard hand-off, busy-clipboard copy paths, and keyboard
/// access to the message rail. The controls are WinUI elements, so the contracts
/// pin the source seam; pure helpers added with the fixes get behavioural tests
/// beside these.
/// </summary>
public sealed class GuiRenderingFollowupContractTests
{
    [Fact]
    public void Turn_process_disclosure_subscribes_to_typography_only_while_loaded()
    {
        string code = GuiSource.Text("Controls", "TurnProcessDisclosure.xaml.cs");
        string constructor = GuiSource.MethodBody(code, "TurnProcessDisclosure");
        Assert.DoesNotContain("Typography.PropertyChanged +=", constructor, StringComparison.Ordinal);
        Assert.Contains("Typography.PropertyChanged +=", GuiSource.MethodBody(code, "OnLoaded"), StringComparison.Ordinal);
        string unloaded = GuiSource.MethodBody(code, "OnUnloaded");
        Assert.Contains("Typography.PropertyChanged -=", unloaded, StringComparison.Ordinal);
        Assert.Contains("StopAnimation();", unloaded, StringComparison.Ordinal);
        Assert.Contains("UpdateHeader();", GuiSource.MethodBody(code, "OnTypographyChanged"), StringComparison.Ordinal);
    }

    [Fact]
    public void Replayed_image_hydration_tracking_drops_messages_no_longer_in_the_transcript()
    {
        string code = GuiSource.Text("Views", "ChatView.ReplayImages.cs");
        string hydrate = GuiSource.MethodBody(code, "HydrateReplayedImages");
        Assert.Contains("PruneHydrationTracking(_imageHydrationStarted, Messages)", hydrate, StringComparison.Ordinal);
        Assert.Contains("started.RemoveWhere(", code, StringComparison.Ordinal);
    }

    [Fact]
    public void Tool_image_viewer_flushes_clipboard_content_and_ignores_copy_after_close()
    {
        string code = GuiSource.Text("Controls", "ToolImageViewerDialog.cs");
        string copy = GuiSource.MethodBody(code, "CopyAsync");
        Assert.Contains("Clipboard.Flush();", copy, StringComparison.Ordinal);
        Assert.Contains("_lifetime.Token.ThrowIfCancellationRequested();", copy, StringComparison.Ordinal);
        Assert.DoesNotContain("_clipboardStream", code, StringComparison.Ordinal);
    }

    [Fact]
    public void Copy_path_handlers_survive_a_busy_clipboard()
    {
        foreach (var (file, member) in new[]
                 {
                     ("DocumentPreviewControl.xaml.cs", "OnCopyPath"),
                     ("AgentSidePanelControl.Changes.cs", "OnChangeCopyPathClick"),
                 })
        {
            string body = GuiSource.MethodBody(GuiSource.Text("Controls", file), member);
            Assert.Contains("Clipboard.SetContent(package);", body, StringComparison.Ordinal);
            Assert.Contains("try", body, StringComparison.Ordinal);
            Assert.Contains("catch", body, StringComparison.Ordinal);
            Assert.Contains("GuiDiagnosticWriter.AppendTraceLine", body, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Message_rail_is_keyboard_operable_and_announces_the_selected_message()
    {
        string code = GuiSource.Text("Controls", "MessageRailControl.cs");
        Assert.Contains("IsTabStop = true", code, StringComparison.Ordinal);
        Assert.Contains("KeyDown += OnRailKeyDown", code, StringComparison.Ordinal);
        string key = GuiSource.MethodBody(code, "OnRailKeyDown");
        Assert.Contains("VirtualKey.Down", key, StringComparison.Ordinal);
        Assert.Contains("VirtualKey.Up", key, StringComparison.Ordinal);
        Assert.Contains("VirtualKey.Enter", key, StringComparison.Ordinal);
        Assert.Contains("MessageInvoked?.Invoke(this, _keyboardMessage)", key, StringComparison.Ordinal);
        Assert.Contains("AutomationProperties.SetLiveSetting", code, StringComparison.Ordinal);
        Assert.Contains("AutomationProperties.SetHelpText", code, StringComparison.Ordinal);
        Assert.Contains("AutomationProperties.SetName", code, StringComparison.Ordinal);
    }

    [Fact]
    public void Hydration_tracking_keeps_only_messages_still_present_in_the_transcript()
    {
        var kept = new ChatMessageItem();
        var left = new ChatMessageItem();
        var started = new HashSet<ChatMessageItem>(ReferenceEqualityComparer.Instance) { kept, left };

        ChatView.PruneHydrationTracking(started, new[] { kept });

        Assert.Single(started);
        Assert.Contains(kept, started);
        Assert.DoesNotContain(left, started);
    }

    [Fact]
    public void Hydration_tracking_does_not_confuse_distinct_messages()
    {
        // The set is keyed by instance, so a message that is not present by reference is
        // dropped even if another message compares equal in every visible field.
        var shown = new ChatMessageItem();
        var equalButGone = new ChatMessageItem();
        var started = new HashSet<ChatMessageItem>(ReferenceEqualityComparer.Instance) { shown, equalButGone };

        ChatView.PruneHydrationTracking(started, new[] { shown });

        Assert.Equal(new[] { shown }, started.ToArray());
    }

    [Theory]
    [InlineData(-1, 5, 1, 0)]
    [InlineData(-1, 5, -1, 4)]
    [InlineData(2, 5, 1, 3)]
    [InlineData(2, 5, -1, 1)]
    [InlineData(0, 5, -1, 0)]
    [InlineData(4, 5, 1, 4)]
    [InlineData(0, 0, 1, -1)]
    public void Message_rail_keyboard_stepping_starts_and_clamps_at_the_ends(
        int current, int count, int direction, int expected) =>
        Assert.Equal(expected, MessageRailKeyboard.Step(current, count, direction));

    [Fact]
    public void Sandbox_picture_cache_is_bounded_by_bytes_as_well_as_count()
    {
        // Sixty-four pictures at the per-picture decode limit is hundreds of megabytes;
        // the cache keeps a byte budget of its own and evicts the least recently used.
        Assert.Contains("MaxCachedBytes", GuiSource.Text("Services", "SandboxRenderPolicy.cs"), StringComparison.Ordinal);
        string renderer = GuiSource.Text("Services", "SandboxRenderer.cs");
        Assert.Contains("SandboxPictureCache", renderer, StringComparison.Ordinal);
        Assert.Contains("SandboxRenderPolicy.MaxCachedBytes", renderer, StringComparison.Ordinal);
        Assert.DoesNotContain("_cacheIndex", renderer, StringComparison.Ordinal);
    }

    [Fact]
    public void Sandbox_picture_cache_evicts_the_oldest_picture_when_the_byte_budget_is_exceeded()
    {
        var cache = new SandboxPictureCache(maxPictures: 10, maxBytes: 250);
        cache.Remember("a", Picture(100));
        cache.Remember("b", Picture(100));
        cache.Remember("c", Picture(100));

        Assert.Equal(2, cache.Count);
        Assert.True(cache.TotalBytes <= 250);
        Assert.False(cache.TryGet("a", out _));
        Assert.True(cache.TryGet("b", out _));
        Assert.True(cache.TryGet("c", out _));
    }

    [Fact]
    public void Sandbox_picture_cache_keeps_recently_read_pictures_and_still_caps_the_count()
    {
        var byBytes = new SandboxPictureCache(maxPictures: 10, maxBytes: 250);
        byBytes.Remember("a", Picture(100));
        byBytes.Remember("b", Picture(100));
        Assert.True(byBytes.TryGet("a", out _));
        byBytes.Remember("c", Picture(100));
        Assert.True(byBytes.TryGet("a", out _));
        Assert.False(byBytes.TryGet("b", out _));

        var byCount = new SandboxPictureCache(maxPictures: 2, maxBytes: 1_000_000);
        byCount.Remember("a", Picture(10));
        byCount.Remember("b", Picture(10));
        byCount.Remember("c", Picture(10));
        Assert.Equal(2, byCount.Count);
        Assert.False(byCount.TryGet("a", out _));
        Assert.True(byCount.TryGet("c", out _));
    }

    [Fact]
    public void Sandbox_picture_cache_does_not_keep_a_picture_larger_than_its_whole_budget()
    {
        var cache = new SandboxPictureCache(maxPictures: 10, maxBytes: 100);
        cache.Remember("big", Picture(101));

        Assert.False(cache.TryGet("big", out _));
        Assert.Equal(0, cache.Count);
        Assert.Equal(0, cache.TotalBytes);
    }

    private static SandboxPicture Picture(int bytes) => new(new byte[bytes], 10, 10, 0);
}
