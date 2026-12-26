using RuApp.Services;
using Xunit;

namespace RuApp.Tests;

public sealed class ChatScrollPolicyTests
{
    [Theory]
    [InlineData(900, 600)]
    [InlineData(-1, 600)]
    [InlineData(double.NaN, 600)]
    [InlineData(900, double.PositiveInfinity)]
    public void Following_never_targets_an_inconsistent_extent(double offset, double maximum)
    {
        Assert.False(ChatScrollPolicy.CanFollow(offset, maximum, following: true));
    }

    [Theory]
    [InlineData(true, 900, 600)]
    [InlineData(false, 900, 600)]
    [InlineData(false, 0, 0)]
    public void Transient_layout_does_not_change_the_readers_follow_intent(bool following, double offset, double maximum)
    {
        Assert.Equal(following, ChatScrollPolicy.FollowAfterViewChange(offset, maximum, following));
    }

    [Fact]
    public void Reading_history_stays_parked_until_the_reader_reaches_the_bottom()
    {
        Assert.False(ChatScrollPolicy.CanFollow(300, 1000, following: false));
        Assert.False(ChatScrollPolicy.FollowAfterViewChange(400, 1000, following: false));
        Assert.True(ChatScrollPolicy.FollowAfterViewChange(1000, 1000, following: false));
        Assert.True(ChatScrollPolicy.CanFollow(1000, 1100, following: true));
    }

    [Fact]
    public void Near_bottom_without_follow_intent_does_not_get_pulled_back()
    {
        // The old 100px near-bottom window let a small upward scroll be yanked back:
        // only the explicit follow flag may authorize automatic movement now.
        Assert.False(ChatScrollPolicy.CanFollow(950, 1000, following: false));
        Assert.False(ChatScrollPolicy.FollowAfterViewChange(950, 1000, following: false));
        Assert.True(ChatScrollPolicy.CanFollow(950, 1000, following: true));
        Assert.True(ChatScrollPolicy.CanFollow(0, 1000, following: true));
    }

    [Theory]
    [InlineData(940)]
    [InlineData(980)]
    [InlineData(998)]
    public void Manual_reading_near_the_bottom_does_not_rearm_layout_follow(double offset)
    {
        Assert.False(ChatScrollPolicy.IsAtBottom(offset, 1000));
        Assert.False(ChatScrollPolicy.FollowAfterViewChange(offset, 1000, following: false));
        Assert.True(ChatScrollPolicy.FollowAfterViewChange(1000, 1000, following: false));
    }

    [Fact]
    public void Layout_follow_uses_one_rendering_controller_and_removes_old_paths()
    {
        var code = GuiSource.ViewText("ChatView");
        var initialize = GuiSource.MethodBody(code, "InitializeChatScrolling");
        Assert.Contains("new TranscriptScrollController(", initialize);
        Assert.Contains("new CompositionTranscriptFrameSource()", initialize);
        Assert.DoesNotContain("LayoutUpdated", initialize);
        var dispose = GuiSource.MethodBody(code, "DisposeChatScrolling");
        Assert.Contains("_transcriptScroll.Dispose()", dispose);
        Assert.Contains("RemoveHandler", dispose);

        var frames = GuiSource.Text("Services", "CompositionTranscriptFrameSource.cs");
        Assert.Contains("CompositionTarget.Rendering += OnRendering", frames);
        Assert.Contains("CompositionTarget.Rendering -= OnRendering", frames);

        // The old duplicate follow mechanisms are gone from the view entirely.
        foreach (var obsolete in new[]
                 {
                     "_followOutput", "OnTranscriptLayoutUpdated", "QueueScrollRetry",
                     "RetryScrollAfterLayout", "ScrollChangeMinIntervalMs", "_handlingTranscriptLayout",
                 })
        {
            Assert.DoesNotContain(obsolete, code, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void New_layout_extent_does_not_stop_following_without_reader_input()
    {
        Assert.True(ChatScrollPolicy.FollowAfterViewChange(1000, 1400, following: true));
        // Wheel/pointer/navigation input clears the latch in the view first.
        Assert.False(ChatScrollPolicy.FollowAfterViewChange(1000, 1400, following: false));
    }

    [Fact]
    public void Virtualized_extent_changes_keep_offsets_and_settle_active_follow()
    {
        var document = GuiSource.Xml("Views", "ChatView.xaml");
        var panel = GuiSource.NamedElements(document)["ChatListView"]
            .Descendants().Single(element => element.Name.LocalName == "ItemsStackPanel");
        Assert.Equal("KeepScrollOffset", (string?)panel.Attribute("ItemsUpdatingScrollMode"));
        var body = GuiSource.MethodBody(GuiSource.ViewText("ChatView"), "OnChatScrollViewChanged");
        Assert.Contains("ObserveViewChanged", body, StringComparison.Ordinal);
        Assert.Contains("IsIntermediate", body, StringComparison.Ordinal);
        var controller = GuiSource.Text("Services", "TranscriptScrollController.cs");
        Assert.Contains("ChatScrollPolicy.FollowAfterViewChange", GuiSource.MethodBody(controller, "ObserveViewChanged"));
    }

    [Fact]
    public void Reader_input_is_wired_before_the_view_loads_its_scroll_host()
    {
        var text = GuiSource.ViewText("ChatView");
        Assert.True(text.IndexOf("InitializeChatScrolling();", StringComparison.Ordinal)
            < text.IndexOf("this.Loaded +=", StringComparison.Ordinal));
        var initialize = GuiSource.MethodBody(text, "InitializeChatScrolling");
        Assert.Contains("PointerWheelChangedEvent", initialize, StringComparison.Ordinal);
        Assert.Contains("KeyDownEvent", initialize, StringComparison.Ordinal);
        Assert.Contains("PointerPressedEvent", initialize, StringComparison.Ordinal);

        // Pressing the pointer only observes selection candidates; a click on Copy or
        // an activity row must not clear follow.
        foreach (var member in new[] { "OnTranscriptPointerPressed", "OnTranscriptPointerReleased", "OnTranscriptPointerCanceled" })
        {
            var body = GuiSource.MethodBody(text, member);
            Assert.DoesNotContain("StopFollowing", body, StringComparison.Ordinal);
            Assert.DoesNotContain("StopFollowingTranscript", body, StringComparison.Ordinal);
        }
        var wheel = GuiSource.MethodBody(text, "OnTranscriptWheel");
        Assert.Contains("StopsFollowOnWheelDelta", wheel, StringComparison.Ordinal);
        Assert.Contains("StopFollowingTranscript", wheel, StringComparison.Ordinal);
        var key = GuiSource.MethodBody(text, "OnTranscriptScrollKey");
        Assert.Contains("StopsFollowOnKey", key, StringComparison.Ordinal);
        Assert.Contains("StopFollowingTranscript", key, StringComparison.Ordinal);

        var dispose = GuiSource.MethodBody(text, "DisposeChatScrolling");
        Assert.DoesNotContain("if (!_newMessagesPillWired) return", dispose, StringComparison.Ordinal);
    }

    [Fact]
    public void Explicit_follow_stops_remain_at_message_rail_older_activity_and_history_paging()
    {
        Assert.Contains("StopFollowingTranscript()", GuiSource.Text("Views", "ChatView.MessageRail.cs"), StringComparison.Ordinal);
        Assert.Contains("StopFollowingTranscript()", GuiSource.Text("Views", "ChatView.OlderActivity.cs"), StringComparison.Ordinal);
        Assert.Contains("StopFollowingTranscript()", GuiSource.Text("Views", "ChatView.SessionHistoryPaging.cs"), StringComparison.Ordinal);
        var paging = GuiSource.MethodBody(GuiSource.Text("Views", "ChatView.SessionHistoryPaging.cs"), "OnLoadEarlierHistoryClick");
        Assert.Contains("_transcriptScroll.RestoreCapturedAnchor(additions.Length, preservedOffset)", paging, StringComparison.Ordinal);
    }

    [Fact]
    public void Bulk_layout_callback_flushes_layout_and_checks_its_session_before_scrolling()
    {
        var body = GuiSource.MethodBody(GuiSource.ViewText("ChatView"), "RunAfterLayout");
        Assert.Contains("ChatListView.UpdateLayout()", body, StringComparison.Ordinal);
        Assert.Contains("_sessionOpenGeneration", body, StringComparison.Ordinal);
        Assert.Contains("_scrollInteractionGeneration", body, StringComparison.Ordinal);
        Assert.True(body.IndexOf("UpdateLayout()", StringComparison.Ordinal) < body.IndexOf("action()", StringComparison.Ordinal));
    }

    [Fact]
    public void Session_open_targets_the_latest_item_instead_of_an_estimated_pixel_extent()
    {
        var code = GuiSource.ViewText("ChatView");
        Assert.Contains("_transcriptScroll.JumpToLatest()", GuiSource.MethodBody(code, "ScrollToLatestAfterLayout"), StringComparison.Ordinal);
        var body = GuiSource.MethodBody(code, "ScrollTranscriptToLatest");
        Assert.Contains("ScrollIntoView", body, StringComparison.Ordinal);
        Assert.Contains("KeepLastItemInView", body, StringComparison.Ordinal);
    }

    [Fact]
    public void Session_open_positions_after_layout_in_the_replacement_dispatcher_turn()
    {
        var code = GuiSource.ViewText("ChatView");
        var open = GuiSource.MethodBody(code, "OpenSessionAsync");
        Assert.True(open.IndexOf("Messages.ReplaceAll(opened)", StringComparison.Ordinal)
            < open.IndexOf("PositionOpenedTranscript()", StringComparison.Ordinal));
        var position = GuiSource.MethodBody(code, "PositionOpenedTranscript");
        Assert.True(position.IndexOf("UpdateLayout()", StringComparison.Ordinal)
            < position.IndexOf("ScrollToLatestAfterLayout()", StringComparison.Ordinal));
        Assert.DoesNotContain("TryEnqueue", position);
        Assert.DoesNotContain("await ", position);
    }

    [Fact]
    public void Latest_row_stays_anchored_until_reader_input_releases_it()
    {
        var code = GuiSource.ViewText("ChatView");
        var latest = GuiSource.MethodBody(code, "ScrollTranscriptToLatest");
        Assert.Contains("ItemsUpdatingScrollMode.KeepLastItemInView", latest);
        Assert.Contains("disableAnimation: true", latest);
        var pin = GuiSource.MethodBody(code, "ApplyTranscriptPin");
        Assert.Contains("ItemsUpdatingScrollMode.KeepScrollOffset", pin);
        Assert.Contains("ItemsUpdatingScrollMode.KeepLastItemInView", pin);
        var stop = GuiSource.MethodBody(code, "StopFollowingTranscript");
        Assert.Contains("_transcriptScroll.StopFollowing()", stop);
        Assert.Contains("_scrollInteractionGeneration++", stop);
        Assert.Contains("StopFollowingTranscript()", GuiSource.MethodBody(code, "OnTranscriptScrollKey"));
        var turn = GuiSource.MethodBody(code, "JumpToLatestForNewTurn");
        Assert.Contains("_transcriptScroll.ResumeFollowing()", turn);
        Assert.Contains("JumpToLatestForNewTurn", code);
    }

    [Theory]
    [InlineData(700, 0, -30, 2000, 730)]
    [InlineData(700, 0, 20, 2000, 680)]
    [InlineData(0, 0, 20, 2000, 0)]
    [InlineData(700, 0, -30, 710, 710)]
    public void Restore_keeps_the_visible_item_at_its_previous_screen_position(double offset, double y, double savedY, double maximum, double expected)
    {
        Assert.Equal(expected, ChatScrollPolicy.RestoreAnchorOffset(offset, y, savedY, maximum));
    }
}
