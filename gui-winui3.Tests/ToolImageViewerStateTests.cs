using RuApp.Services;
using Xunit;

namespace RuApp.Tests;

public sealed class ToolImageViewerStateTests
{
    [Fact]
    public void The_viewer_starts_on_the_clicked_image_and_steps_within_the_series()
    {
        var state = new ToolImageViewerState(count: 3, startIndex: 1);

        Assert.Equal("2 of 3", state.CounterText);
        Assert.True(state.CanGoPrevious);
        Assert.True(state.CanGoNext);

        Assert.True(state.Next());
        Assert.Equal(2, state.Index);
        Assert.False(state.CanGoNext);
        Assert.False(state.Next());
        Assert.Equal(2, state.Index);

        Assert.True(state.Previous());
        Assert.True(state.Previous());
        Assert.False(state.Previous());
        Assert.Equal(0, state.Index);
        Assert.Equal("1 of 3", state.CounterText);
    }

    [Fact]
    public void A_lone_image_has_no_counter_and_nowhere_to_step()
    {
        var state = new ToolImageViewerState(count: 1, startIndex: 0);

        Assert.Equal(string.Empty, state.CounterText);
        Assert.False(state.CanGoPrevious);
        Assert.False(state.CanGoNext);
    }

    [Theory]
    [InlineData(-4, 0)]
    [InlineData(9, 2)]
    public void A_start_outside_the_series_is_clamped(int start, int expected) =>
        Assert.Equal(expected, new ToolImageViewerState(3, start).Index);

    [Fact]
    public void Stepping_resets_the_view_to_fit()
    {
        var state = new ToolImageViewerState(count: 2, startIndex: 0);
        state.ActualSize();
        Assert.False(state.FitToWindow);

        state.Next();

        Assert.True(state.FitToWindow);
    }

    [Fact]
    public void Zoom_steps_by_a_quarter_and_stays_in_range()
    {
        Assert.Equal(1.25, ToolImageViewerState.NextZoom(1.0, zoomIn: true), 3);
        Assert.Equal(0.8, ToolImageViewerState.NextZoom(1.0, zoomIn: false), 3);
        Assert.Equal(ToolImageViewerState.MaximumZoom, ToolImageViewerState.NextZoom(7.9, zoomIn: true));
        Assert.Equal(ToolImageViewerState.MinimumZoom, ToolImageViewerState.NextZoom(0.26, zoomIn: false));
    }

    [Fact]
    public void An_empty_series_is_rejected() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new ToolImageViewerState(0, 0));
}
