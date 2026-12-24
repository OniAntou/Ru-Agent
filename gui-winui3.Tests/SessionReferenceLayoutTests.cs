using RuApp.Services;
using Xunit;

namespace RuApp.Tests;

public sealed class SessionReferenceLayoutTests
{
    private static ReferenceCharRect Char(double left, double top, double width = 8, double height = 20) =>
        new(left, left + width, top, top + height);

    [Fact]
    public void Kerning_jitter_and_small_gaps_stay_one_segment_per_line()
    {
        var characters = new[]
        {
            Char(0, 10), Char(7.5, 10.5), Char(16, 10), Char(24, 10.2),
        };

        var segment = Assert.Single(SessionReferenceLayout.Group(characters));

        Assert.Equal(0, segment.Left);
        Assert.Equal(32, segment.Right);
        Assert.Equal(10, segment.Top);
        Assert.Equal(30.5, segment.Bottom, 5);
    }

    [Fact]
    public void A_wrapped_title_becomes_one_segment_per_line_without_chaining_vertical_jitter()
    {
        var characters = new[]
        {
            Char(0, 10), Char(8, 10.4), Char(16, 10),
            Char(0, 30.5), Char(8, 31), Char(16, 30.5),
        };

        var segments = SessionReferenceLayout.Group(characters);

        Assert.Equal(2, segments.Count);
        Assert.Equal(0, segments[0].Left);
        Assert.Equal(24, segments[0].Right);
        Assert.Equal(10, segments[0].Top);
        Assert.Equal(30.4, segments[0].Bottom, 5);
        Assert.Equal(0, segments[1].Left);
        Assert.Equal(24, segments[1].Right);
        Assert.Equal(30.5, segments[1].Top);
        Assert.Equal(51, segments[1].Bottom, 5);
    }

    [Fact]
    public void A_large_horizontal_gap_starts_a_new_segment()
    {
        var characters = new[] { Char(0, 10), Char(40, 10) };

        Assert.Equal(2, SessionReferenceLayout.Group(characters).Count);
    }

    [Fact]
    public void Shift_moves_a_content_rect_into_the_text_box_coordinate_space()
    {
        var segment = new ReferenceLineSegment(0, 24, 10, 30);

        var shifted = SessionReferenceLayout.Shift(segment, 4, 2);

        Assert.Equal(new ReferenceLineSegment(4, 28, 12, 32), shifted);
    }
}
