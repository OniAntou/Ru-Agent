using System.Text.Json;
using RuAgent.Protocol.Harness;
using Xunit;

namespace RuAgent.Protocol.Tests;

/// <summary>A steer row names when the run read it, and only a steer row carries a time.</summary>
public sealed class AgentActivitySteerDeliveredAtTests
{
    private static readonly DateTimeOffset Delivered = new(2026, 12, 9, 8, 0, 42, TimeSpan.Zero);

    [Fact]
    public void A_steer_row_round_trips_its_delivered_time()
    {
        var json = AgentActivityWireCodec.Serialize(new AgentActivityWire("act_s1_steer", AgentActivityKind.Steer,
            AgentActivityState.Completed, Detail: "also check the tests", DeliveredAt: Delivered));

        Assert.Contains("\"delivered_at\":", json, StringComparison.Ordinal);
        Assert.Equal(Delivered, AgentActivityWireCodec.Parse(json).DeliveredAt);
    }

    [Fact]
    public void A_steer_row_without_a_time_omits_the_field()
    {
        var json = AgentActivityWireCodec.Serialize(new AgentActivityWire("act_s2_steer", AgentActivityKind.Steer,
            AgentActivityState.Completed, Detail: "hi"));

        Assert.DoesNotContain("delivered_at", json, StringComparison.Ordinal);
        Assert.Null(AgentActivityWireCodec.Parse(json).DeliveredAt);
    }

    [Fact]
    public void Any_other_row_with_a_delivered_time_is_refused()
    {
        Assert.Throws<JsonException>(() => AgentActivityWireCodec.Serialize(new AgentActivityWire(
            "act_tool1", AgentActivityKind.Terminal, AgentActivityState.Completed, DeliveredAt: Delivered)));
        Assert.Throws<JsonException>(() => AgentActivityWireCodec.Parse(
            """{"activity_id":"act_tool1","kind":"terminal","state":"completed","delivered_at":"2026-12-09T08:00:42+00:00"}"""));
    }

    [Theory]
    [InlineData("42")]
    [InlineData("\"yesterday\"")]
    public void A_delivered_time_that_is_not_an_instant_is_refused(string value)
    {
        Assert.Throws<JsonException>(() => AgentActivityWireCodec.Parse(
            $$"""{"activity_id":"act_s3_steer","kind":"steer","state":"completed","delivered_at":{{value}}}"""));
    }
}
