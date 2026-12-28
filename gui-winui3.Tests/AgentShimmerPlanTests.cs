using RuApp.Services;
using Xunit;

namespace RuApp.Tests;

public sealed class AgentShimmerPlanTests
{
    [Fact]
    public void Period_and_beam_geometry_match_the_existing_shimmer()
    {
        Assert.Equal(UiTiming.ActivityWavePeriodSeconds, AgentShimmerPlan.Period.TotalSeconds, 6);
        Assert.Equal(1.8, AgentShimmerPlan.Period.TotalSeconds, 6);
        Assert.Equal(0.40, AgentShimmerPlan.BeamRadius, 6);

        var start = AgentShimmerPlan.GradientVector(0, 1, relative: true);
        Assert.Equal(-1.25f, start.StartX, 4);
        Assert.Equal(0.45f, start.EndX, 4);
        Assert.Equal(0.5f, start.Y, 4);

        var end = AgentShimmerPlan.GradientVector(1, 1, relative: true);
        Assert.Equal(0.45f, end.StartX, 4);
        Assert.Equal(2.15f, end.EndX, 4);

        // The fixed thinking-layer span yields the beam width from BeamRadius.
        Assert.Equal(288.0, AgentShimmerPlan.BeamWidth(AgentShimmerPlan.ThinkingSweepSpan), 6);
    }

    [Fact]
    public void Stops_keep_the_aurora_palette_and_fixed_beam_profile()
    {
        var baseColor = Windows.UI.Color.FromArgb(255, 148, 163, 184);
        var stops = AgentShimmerPlan.Stops(baseColor);

        Assert.Equal(AgentShimmerPlan.StopCount, stops.Count);
        Assert.Equal(0f, stops[0].Offset, 6);
        Assert.Equal(1f, stops[^1].Offset, 6);
        Assert.Equal(baseColor, stops[0].Color);
        Assert.Equal(baseColor, stops[^1].Color);
        int middle = stops.Count / 2;
        Assert.Equal(AgentActivityPalette.SampleAuroraColor(0, 0, baseColor), stops[middle].Color);
        Assert.NotEqual(baseColor, stops[middle].Color);
        for (int index = 1; index < stops.Count; index++)
            Assert.True(stops[index].Offset > stops[index - 1].Offset);
    }

    [Fact]
    public void Activity_rows_try_composition_first_and_keep_the_legacy_fallback()
    {
        var feed = GuiSource.Text("Views", "ChatView.AgentFeed.cs");
        Assert.Contains("_waveTimer", feed, StringComparison.Ordinal);
        Assert.Contains("_activeWaveTextBlocks", feed, StringComparison.Ordinal);
        Assert.Contains("LinearGradientBrush", feed, StringComparison.Ordinal);
        Assert.Contains("BrushMappingMode.Absolute", GuiSource.MethodBody(feed, "UseFixedScaleSweep"), StringComparison.Ordinal);

        var start = GuiSource.MethodBody(feed, "StartTextSweep");
        Assert.Contains("StartCompositionSweep", start, StringComparison.Ordinal);
        Assert.Contains("fixedSpan", start, StringComparison.Ordinal);
        Assert.Contains("AnimationsEnabled", start, StringComparison.Ordinal);
        Assert.Contains("CompositionTextShimmer.TryStart", GuiSource.MethodBody(feed, "StartCompositionSweep"), StringComparison.Ordinal);
        Assert.Contains("shimmer.Dispose()", GuiSource.MethodBody(feed, "StopTextSweep"), StringComparison.Ordinal);
        Assert.Contains("_compositionShimmers.Clear()", GuiSource.MethodBody(feed, "StopAllTextSweeps"), StringComparison.Ordinal);
        Assert.Contains("StartTextSweep(thinkingPreview, item, fixedSpan: true)", feed, StringComparison.Ordinal);
    }

    [Fact]
    public void Prototype_uses_a_gradient_mask_surface_and_releases_resources()
    {
        var shimmer = GuiSource.Text("Services", "CompositionTextShimmer.cs");
        foreach (var member in new[]
                 {
                     "CreateLinearGradientBrush", "CreateMaskBrush", "CreateVisualSurface",
                     "CreateVector2KeyFrameAnimation", "IterationBehavior.Forever", "StartAnimation",
                     "SetElementChildVisual", "StopAnimation", "ActualThemeChanged", "SizeChanged",
                     "XamlRoot", "LayoutUpdated", "MappingMode", "RuMutedBrush",
                 })
        {
            Assert.Contains(member, shimmer, StringComparison.Ordinal);
        }
        Assert.Contains("SetElementChildVisual(_host, null!)", shimmer, StringComparison.Ordinal);
        Assert.Contains("_gradient.StopAnimation", shimmer, StringComparison.Ordinal);
        Assert.Contains("_sprite.Dispose()", shimmer, StringComparison.Ordinal);
        Assert.DoesNotContain("DispatcherQueueTimer", shimmer, StringComparison.Ordinal);
        Assert.DoesNotContain("DispatcherQueue", shimmer, StringComparison.Ordinal);
    }

    [Fact]
    public void Thinking_line_and_session_title_stay_on_the_existing_fixed_shimmer()
    {
        var wave = GuiSource.Text("MainWindow.SessionWave.cs");
        Assert.Contains("_sessionWaveTimer", wave, StringComparison.Ordinal);
        Assert.Contains("LinearGradientBrush", wave, StringComparison.Ordinal);
        Assert.Contains("DispatcherQueue.CreateTimer", wave, StringComparison.Ordinal);
        Assert.DoesNotContain("CompositionTextShimmer", wave, StringComparison.Ordinal);

        var feed = GuiSource.Text("Views", "ChatView.AgentFeed.cs");
        Assert.Contains("internal const double ThinkingSweepSpan = 360", feed, StringComparison.Ordinal);
        Assert.Contains("UseFixedScaleSweep", feed, StringComparison.Ordinal);
    }

    [Fact]
    public void Layout_updated_handlers_exit_early_and_unsubscribe_when_idle()
    {
        var rail = GuiSource.Text("Views", "ChatView.MessageRail.cs");
        Assert.DoesNotContain("ChatListView.LayoutUpdated += OnMessageRailLayoutUpdated;",
            GuiSource.MethodBody(rail, "InitializeMessageRail"), StringComparison.Ordinal);
        Assert.Contains("SetMessageRailLayoutSubscription", GuiSource.MethodBody(rail, "UpdateMessageRailVisibility"), StringComparison.Ordinal);
        Assert.Contains("ChatListView.LayoutUpdated -= OnMessageRailLayoutUpdated",
            GuiSource.MethodBody(rail, "SetMessageRailLayoutSubscription"), StringComparison.Ordinal);
        Assert.Contains("!_messageRailLayoutWired", GuiSource.MethodBody(rail, "OnMessageRailLayoutUpdated"), StringComparison.Ordinal);

        var preview = GuiSource.Text("Controls", "DocumentPreviewControl.xaml.cs");
        var handler = GuiSource.MethodBody(preview, "OnPreviewLayoutUpdated");
        Assert.Contains("IsLoaded", handler, StringComparison.Ordinal);
        Assert.Contains("_active", handler, StringComparison.Ordinal);
        Assert.Contains("LayoutUpdated -= OnPreviewLayoutUpdated", preview, StringComparison.Ordinal);

        var side = GuiSource.Text("MainWindow.SidePanel.cs");
        Assert.Contains("_closed", GuiSource.MethodBody(side, "OnTitleBarLayoutUpdated"), StringComparison.Ordinal);
        Assert.Contains("AppTitleBar.LayoutUpdated -= OnTitleBarLayoutUpdated", GuiSource.ViewText("MainWindow"), StringComparison.Ordinal);
    }
}
