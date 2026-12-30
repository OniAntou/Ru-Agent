using RuApp.Services;
using Xunit;

namespace RuApp.Tests;

/// <summary>
/// The hover marquee for long sidebar session titles: the timing plan is pure and
/// tested directly; the markup and lifecycle checks pin the WinUI seam that plays it.
/// </summary>
public sealed class SessionTitleMarqueeTests
{
    [Fact]
    public void A_title_that_fits_never_scrolls()
    {
        Assert.False(SessionTitleMarqueePlan.NeedsScroll(120, 140));
        Assert.False(SessionTitleMarqueePlan.NeedsScroll(140.4, 140));
        Assert.True(SessionTitleMarqueePlan.NeedsScroll(140.6, 140));
        Assert.True(SessionTitleMarqueePlan.NeedsScroll(320, 140));
        Assert.False(SessionTitleMarqueePlan.NeedsScroll(double.NaN, 140));
        Assert.False(SessionTitleMarqueePlan.NeedsScroll(150, double.PositiveInfinity));
    }

    [Fact]
    public void A_hovered_title_glides_to_its_end_holds_then_returns_to_the_start()
    {
        const double overflow = 124;
        var frames = SessionTitleMarqueePlan.KeyFrames(overflow);

        Assert.Equal(5, frames.Count);
        Assert.Equal(0, frames[0].Seconds, 6);
        Assert.Equal(0, frames[0].OffsetX, 6);
        Assert.Equal(-overflow, frames[1].OffsetX, 6);
        Assert.Equal(-overflow, frames[2].OffsetX, 6);
        Assert.Equal(0, frames[3].OffsetX, 6);
        Assert.Equal(0, frames[4].OffsetX, 6);
        for (int index = 1; index < frames.Count; index++)
            Assert.True(frames[index].Seconds > frames[index - 1].Seconds);

        Assert.Equal(
            SessionTitleMarqueePlan.ScrollPixelsPerSecond,
            overflow / frames[1].Seconds,
            6);
        Assert.Equal(SessionTitleMarqueePlan.EndHoldSeconds, frames[2].Seconds - frames[1].Seconds, 6);
        Assert.Equal(SessionTitleMarqueePlan.StartHoldSeconds, frames[4].Seconds - frames[3].Seconds, 6);
    }

    [Fact]
    public void Scroll_duration_is_bounded_for_barely_and_very_long_titles()
    {
        var barely = SessionTitleMarqueePlan.KeyFrames(1);
        Assert.Equal(SessionTitleMarqueePlan.MinimumScrollSeconds, barely[1].Seconds, 6);
        Assert.Equal(-1, barely[1].OffsetX, 6);

        var veryLong = SessionTitleMarqueePlan.KeyFrames(1000);
        Assert.Equal(SessionTitleMarqueePlan.MaximumScrollSeconds, veryLong[1].Seconds, 6);
        Assert.Equal(-1000, veryLong[1].OffsetX, 6);
        // The return burns the same time as the outward glide, so both directions
        // read at the same pace.
        Assert.Equal(veryLong[1].Seconds, veryLong[3].Seconds - veryLong[2].Seconds, 6);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-4)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void Invalid_or_zero_overflow_produces_no_frames(double overflow)
    {
        Assert.Empty(SessionTitleMarqueePlan.KeyFrames(overflow));
    }

    [Fact]
    public void The_session_title_sits_in_a_clipped_viewport_with_hover_handlers()
    {
        var document = GuiSource.Xml("MainWindow.xaml");
        var viewport = GuiSource.Require(document, "SessionTitleViewport");
        var title = GuiSource.Require(document, "SessionTitleText");

        Assert.Equal("Grid", viewport.Name.LocalName);
        // Only a Canvas parent leaves the overflowing text unclipped while it slides.
        Assert.Equal("Canvas", title.Parent!.Name.LocalName);
        Assert.Same(viewport, title.Parent.Parent);
        Assert.Equal("0", GuiSource.AttributeValue(viewport, "Column"));
        Assert.Equal("0,0,6,0", GuiSource.AttributeValue(viewport, "Margin"));
        Assert.Equal("Transparent", GuiSource.AttributeValue(viewport, "Background"));
        Assert.Equal("26", GuiSource.AttributeValue(viewport, "MinHeight"));

        // Pointer enter/exit belong to the title slot, not the whole row: the
        // timestamp and hover buttons keep their own behavior without starting motion.
        Assert.Equal("SessionTitle_PointerEntered", GuiSource.AttributeValue(viewport, "PointerEntered"));
        Assert.Equal("SessionTitle_PointerExited", GuiSource.AttributeValue(viewport, "PointerExited"));
        Assert.Equal("SessionTitleViewport_SizeChanged", GuiSource.AttributeValue(viewport, "SizeChanged"));
        Assert.Equal("SessionTitleViewport_Loaded", GuiSource.AttributeValue(viewport, "Loaded"));
        Assert.Equal("SessionTitleViewport_Unloaded", GuiSource.AttributeValue(viewport, "Unloaded"));

        // The title keeps its rest state (ellipsis, wave hook, title binding).
        Assert.Equal("CharacterEllipsis", GuiSource.AttributeValue(title, "TextTrimming"));
        Assert.Equal("{x:Bind Title, Mode=OneWay}", GuiSource.AttributeValue(title, "Text"));
        Assert.Contains("OnSessionTitleLoaded", GuiSource.AttributeValue(title, "Loaded"));
        Assert.Contains("OnSessionTitleUnloaded", GuiSource.AttributeValue(title, "Unloaded"));
        Assert.Contains("OnSessionTitleDataContextChanged", GuiSource.AttributeValue(title, "DataContextChanged"));

        var template = document.Descendants()
            .First(element => element.Attribute(GuiSource.Xaml + "Key")?.Value == "WorkspaceSessionTemplate");
        var row = template.Elements().First();
        Assert.Equal("{x:Bind TooltipText, Mode=OneWay}", GuiSource.AttributeValue(row, "ToolTipService.ToolTip"));
        Assert.Contains("SessionRowActionsCell", GuiSource.NamedElements(document).Keys);
    }

    [Fact]
    public void The_row_actions_cell_is_addressed_explicitly_after_wrapping_the_title()
    {
        var document = GuiSource.Xml("MainWindow.xaml");
        var actionsCell = GuiSource.Require(document, "SessionRowActionsCell");
        Assert.Equal("Grid", actionsCell.Name.LocalName);
        Assert.Equal("2", GuiSource.AttributeValue(actionsCell, "Column"));
        Assert.True(GuiSource.IsDescendantOf(GuiSource.Require(document, "SessionMoreButton"), actionsCell));
        Assert.True(GuiSource.IsDescendantOf(GuiSource.Require(document, "SessionDeleteButton"), actionsCell));
        Assert.True(GuiSource.IsDescendantOf(GuiSource.Require(document, "SessionTimeText"), actionsCell));

        // The title viewport is also a Grid child now. The reveal helper must ask
        // for the trailing cell by name, not take the first Grid it happens to find.
        var reveal = GuiSource.MethodBody(GuiSource.ViewText("MainWindow"), "SetSessionRowActionsVisible");
        Assert.Contains("FindName(\"SessionRowActionsCell\")", reveal, StringComparison.Ordinal);
        Assert.DoesNotContain("OfType<Grid>", reveal, StringComparison.Ordinal);
        Assert.DoesNotContain("Children[0]", reveal, StringComparison.Ordinal);
    }

    [Fact]
    public void The_marquee_only_plays_for_overflowing_titles_and_resets_to_the_ellipsis()
    {
        var code = GuiSource.Text("MainWindow.SessionTitleMarquee.cs");

        var schedule = GuiSource.MethodBody(code, "ScheduleSessionTitleMarquee");
        Assert.Contains("SessionTitleMarqueePlan.NeedsScroll", schedule, StringComparison.Ordinal);
        Assert.Contains("StartSessionTitleHoverTimer", schedule, StringComparison.Ordinal);
        Assert.Contains("_sessionWaveAnimationsEnabled", schedule, StringComparison.Ordinal);
        Assert.Contains("SetSessionTitleTooltipSuppressed(state, true)", schedule, StringComparison.Ordinal);
        Assert.Contains(
            "HoverDelayMilliseconds",
            GuiSource.MethodBody(code, "StartSessionTitleHoverTimer"),
            StringComparison.Ordinal);
        Assert.Contains("PlaySessionTitleMarquee", GuiSource.MethodBody(code, "OnSessionTitleHoverDelayElapsed"), StringComparison.Ordinal);

        var play = GuiSource.MethodBody(code, "PlaySessionTitleMarquee");
        Assert.Contains("SessionTitleMarqueePlan.KeyFrames", play, StringComparison.Ordinal);
        Assert.Contains("DoubleAnimationUsingKeyFrames", play, StringComparison.Ordinal);
        Assert.Contains("RepeatBehavior.Forever", play, StringComparison.Ordinal);
        Assert.Contains("TextTrimming.None", play, StringComparison.Ordinal);
        Assert.Contains("ClearValue(FrameworkElement.MaxWidthProperty)", play, StringComparison.Ordinal);
        Assert.Contains("storyboard.Begin()", play, StringComparison.Ordinal);

        var stop = GuiSource.MethodBody(code, "StopSessionTitleMarquee");
        Assert.Contains("Storyboard?.Stop()", stop, StringComparison.Ordinal);
        Assert.Contains("TextTrimming.CharacterEllipsis", stop, StringComparison.Ordinal);
        Assert.Contains("FitSessionTitleToSlot", stop, StringComparison.Ordinal);
        Assert.Contains("SetSessionTitleTooltipSuppressed(state, false)", stop, StringComparison.Ordinal);

        var clip = GuiSource.MethodBody(code, "UpdateSessionTitleClip");
        Assert.Contains("RectangleGeometry", clip, StringComparison.Ordinal);
        Assert.Contains("viewport.ActualWidth", clip, StringComparison.Ordinal);
        Assert.Contains("SessionTitleClipOverscan", clip, StringComparison.Ordinal);

        // A sidebar poll that rerenders rows must not restart a marquee whose
        // geometry did not change; only a real width/text change replays it.
        var refresh = GuiSource.MethodBody(code, "RefreshSessionTitleMarqueeLayout");
        Assert.Contains("bool changed = UpdateSessionTitleMarqueeMetrics", refresh, StringComparison.Ordinal);
        Assert.Contains("if (changed) PlaySessionTitleMarquee(state)", refresh, StringComparison.Ordinal);
        Assert.Contains("StartSessionTitleHoverTimer(state)", refresh, StringComparison.Ordinal);
        var metrics = GuiSource.MethodBody(code, "UpdateSessionTitleMarqueeMetrics");
        Assert.Contains("bool changed = state.TitleWidth != titleWidth || state.Overflow != overflow", metrics, StringComparison.Ordinal);
        Assert.Contains("return changed", metrics, StringComparison.Ordinal);
    }

    [Fact]
    public void The_marquee_releases_its_timers_subscriptions_and_tooltip_on_teardown()
    {
        var code = GuiSource.Text("MainWindow.SessionTitleMarquee.cs");
        var timer = GuiSource.MethodBody(code, "OnSessionTitleHoverDelayElapsed");
        Assert.Contains("PointerInside", timer, StringComparison.Ordinal);

        var unbind = GuiSource.MethodBody(code, "UnbindSessionTitleMarqueeSession");
        Assert.Contains("PropertyChanged -=", unbind, StringComparison.Ordinal);
        Assert.Contains("DetachSessionTitleMarquee", GuiSource.MethodBody(code, "SessionTitleViewport_Unloaded"), StringComparison.Ordinal);
        Assert.Contains("AttachSessionTitleMarquee", GuiSource.MethodBody(code, "SessionTitleViewport_Loaded"), StringComparison.Ordinal);
        Assert.Contains("StopSessionTitleMarquee", GuiSource.MethodBody(code, "SessionTitle_PointerExited"), StringComparison.Ordinal);

        var stop = GuiSource.MethodBody(code, "StopSessionTitleMarquee");
        Assert.Contains("HoverTimer?.Stop()", stop, StringComparison.Ordinal);
        Assert.Contains("Storyboard?.Stop()", stop, StringComparison.Ordinal);
        Assert.Contains("state.Storyboard = null", stop, StringComparison.Ordinal);
        var stopAll = GuiSource.MethodBody(code, "StopSessionTitleMarquees");
        Assert.Contains("UnbindSessionTitleMarqueeSession(state)", stopAll, StringComparison.Ordinal);
        Assert.Contains("_sessionTitleMarquees.Clear()", stopAll, StringComparison.Ordinal);

        // Recycled rows rebind before restoring the tooltip, keep pointer state so a
        // stationary hover can re-arm, and remeasure once the new title binding lands.
        var recycle = GuiSource.MethodBody(code, "SessionTitleViewport_DataContextChanged");
        int bindAt = recycle.IndexOf("BindSessionTitleMarqueeSession(state, session)", StringComparison.Ordinal);
        int stopAt = recycle.IndexOf("StopSessionTitleMarquee(state)", StringComparison.Ordinal);
        Assert.True(bindAt >= 0 && stopAt > bindAt, "the new session must bind before the old tooltip is restored");
        Assert.Contains("ScheduleSessionTitleMarquee(state)", recycle, StringComparison.Ordinal);
        Assert.DoesNotContain("PointerInside = false", recycle, StringComparison.Ordinal);

        var tooltip = GuiSource.MethodBody(code, "SetSessionTitleTooltipSuppressed");
        Assert.Contains("ToolTipService.SetToolTip", tooltip, StringComparison.Ordinal);
        Assert.Contains("SavedTooltip", tooltip, StringComparison.Ordinal);
        Assert.Contains("state.Session?.TooltipText", tooltip, StringComparison.Ordinal);

        var wave = GuiSource.Text("MainWindow.SessionWave.cs");
        Assert.Contains("RefreshSessionTitleMarquees", GuiSource.MethodBody(wave, "RefreshSessionMotionPreference"), StringComparison.Ordinal);
        Assert.Contains("StopSessionTitleMarquees", GuiSource.MethodBody(wave, "StopSessionTitleWaves"), StringComparison.Ordinal);
        Assert.Contains("RefreshSessionTitleMarquees", GuiSource.MethodBody(GuiSource.ViewText("MainWindow"), "OnSidebarRendered"), StringComparison.Ordinal);
    }
}
