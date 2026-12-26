using RuApp.Services;
using Xunit;

namespace RuApp.Tests;

public sealed class MotionPerformanceContractTests
{
    [Fact]
    public void Activity_and_thinking_text_use_composition_pulse_without_a_wave_timer()
    {
        var feed = GuiSource.Text("Views", "ChatView.AgentFeed.cs");
        Assert.DoesNotContain("_waveTimer", feed, StringComparison.Ordinal);
        Assert.DoesNotContain("OnWaveTimerTick", feed, StringComparison.Ordinal);
        Assert.DoesNotContain("LinearGradientBrush", feed, StringComparison.Ordinal);
        Assert.DoesNotContain("UseFixedScaleSweep", feed, StringComparison.Ordinal);
        var start = GuiSource.MethodBody(feed, "StartTextSweep");
        Assert.Contains("CompositionPulse.Start", start, StringComparison.Ordinal);
        Assert.Contains("ActivityWavePeriodSeconds", start, StringComparison.Ordinal);
        Assert.Contains("CompositionPulse.Stop", GuiSource.MethodBody(feed, "StopTextSweep"), StringComparison.Ordinal);
        Assert.Contains("CompositionPulse.Stop", GuiSource.MethodBody(feed, "StopAllTextSweeps"), StringComparison.Ordinal);
    }

    [Fact]
    public void Session_title_motion_uses_composition_pulse_and_keeps_preference_observation()
    {
        var wave = GuiSource.Text("MainWindow.SessionWave.cs");
        Assert.DoesNotContain("_sessionWaveTimer", wave, StringComparison.Ordinal);
        Assert.DoesNotContain("LinearGradientBrush", wave, StringComparison.Ordinal);
        Assert.DoesNotContain("PaintSessionTitleWaves", wave, StringComparison.Ordinal);
        Assert.Contains("CompositionPulse.Start", wave, StringComparison.Ordinal);
        Assert.Contains("CompositionPulse.Stop", wave, StringComparison.Ordinal);
        Assert.Contains("RuInfoBrush", wave, StringComparison.Ordinal);
        Assert.Contains("AnimationsEnabledChanged +=", wave, StringComparison.Ordinal);
        Assert.Contains("AnimationsEnabledChanged -=", GuiSource.MethodBody(wave, "StopSessionTitleWaves"), StringComparison.Ordinal);
    }

    [Fact]
    public void Composition_pulse_is_scalar_opacity_with_forever_iteration()
    {
        var pulse = GuiSource.Text("Services", "CompositionPulse.cs");
        Assert.Contains("CreateScalarKeyFrameAnimation", pulse, StringComparison.Ordinal);
        Assert.Contains("InsertKeyFrame", pulse, StringComparison.Ordinal);
        Assert.Contains("IterationBehavior.Forever", pulse, StringComparison.Ordinal);
        Assert.Contains("StartAnimation(\"Opacity\"", pulse, StringComparison.Ordinal);
        Assert.Contains("StopAnimation(\"Opacity\"", pulse, StringComparison.Ordinal);
        Assert.InRange((double)CompositionPulse.DefaultLowOpacity, 0.2, 0.8);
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
