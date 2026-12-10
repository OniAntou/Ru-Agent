using System.Numerics;
using RuApp.Controls;
using Xunit;

namespace RuApp.Tests;

public sealed class NebulaMeteorsTests
{
    private static NebulaMeteors Fitted()
    {
        var meteors = new NebulaMeteors();
        meteors.Fit(new Vector2(258, 41), new Vector2(1174, 740));
        return meteors;
    }

    [Fact]
    public void The_shower_holds_its_population_for_as_long_as_it_runs()
    {
        var meteors = Fitted();
        for (var i = 0; i < 30 * 120; i++) meteors.Step(1f / 30);

        Assert.InRange(meteors.FaintMeteors.Count, NebulaMeteors.FaintCount / 2, NebulaMeteors.FaintCount * 3 / 2);
        Assert.InRange(meteors.BrightMeteors.Count, NebulaMeteors.BrightCount / 2, NebulaMeteors.BrightCount * 2);
    }

    [Fact]
    public void A_small_resize_keeps_the_meteors_in_flight()
    {
        var meteors = Fitted();
        var flying = meteors.BrightMeteors.ToArray();

        meteors.Fit(new Vector2(268, 41), new Vector2(1164, 740));
        Assert.Equal(flying, meteors.BrightMeteors);

        meteors.Fit(new Vector2(258, 41), new Vector2(1670, 1040));
        Assert.DoesNotContain(flying[0], meteors.BrightMeteors);
    }

    [Fact]
    public void Only_some_bright_meteors_bend()
    {
        var meteors = Fitted();

        Assert.DoesNotContain(meteors.FaintMeteors, meteor => meteor.Bends);
        Assert.InRange(meteors.BrightMeteors.Count(meteor => meteor.Bends), 1, meteors.BrightMeteors.Count / 2);
    }

    [Fact]
    public void Every_meteor_falls_toward_the_lower_left()
    {
        var meteors = Fitted();

        foreach (var meteor in meteors.FaintMeteors.Concat(meteors.BrightMeteors))
        {
            var step = meteor.PointAt(10) - meteor.PointAt(0);
            Assert.True(step.X < 0 && step.Y > 0, $"Heading {step} is not down and to the left.");
        }
    }

    [Fact]
    public void A_meteor_dims_behind_the_greeting()
    {
        var meteor = Fitted().BrightMeteors[0];
        meteor.Age = meteor.Life / 2;
        var greeting = new Vector2(587, 288);

        var behind = NebulaMeteors.AlphaOf(meteor, greeting, greeting);
        var clear = NebulaMeteors.AlphaOf(meteor, new Vector2(100, 600), greeting);

        Assert.True(behind < clear * 0.5f);
    }

    [Fact]
    public void A_sprite_buffer_always_holds_the_shower_of_the_largest_window()
    {
        var meteors = new NebulaMeteors();
        meteors.Fit(new Vector2(260, 40), new Vector2(3600, 2000));
        var sprites = new NebulaSprite[NebulaMeteors.Capacity];
        for (var i = 0; i < 300; i++) meteors.Step(1f / 30);

        var (streaks, glows) = meteors.Write(sprites, new Vector2(1800, 780));

        Assert.True(streaks + glows < NebulaMeteors.Capacity, $"{streaks} streaks and {glows} glows fill the buffer.");
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(30, 30)]
    [InlineData(40, 40)]
    [InlineData(50, 30)]
    [InlineData(81, 1)]
    public void The_clouds_drift_out_and_back_instead_of_running_forever(float time, float expected) =>
        Assert.Equal(expected, NebulaSky.PingPong(time, 40), 3);
}
