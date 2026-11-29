using System.Text.Json;
using RuAgent.Protocol.Harness;
using Xunit;

namespace RuAgent.Protocol.Tests;

/// <summary>
/// A completed tool row that returned an image names its stored image payload, and only that
/// (ADR 0026 amendment 2026-11-29).
/// </summary>
public sealed class AgentActivityImagePayloadTests
{
    private const string PayloadId = "payload_0123456789abcdef0123456789abcdef";

    [Fact]
    public void A_completed_tool_row_round_trips_its_image_payload_id()
    {
        var json = AgentActivityWireCodec.Serialize(new AgentActivityWire(
            "act_tool1", AgentActivityKind.Web, AgentActivityState.Completed,
            ToolDisplay: "Browser", ImagePayloadId: PayloadId));

        Assert.Contains($"\"image_payload_id\":\"{PayloadId}\"", json, StringComparison.Ordinal);
        Assert.Equal(PayloadId, AgentActivityWireCodec.Parse(json).ImagePayloadId);
    }

    [Fact]
    public void A_row_without_an_image_carries_no_image_field()
    {
        var json = AgentActivityWireCodec.Serialize(new AgentActivityWire(
            "act_tool2", AgentActivityKind.Web, AgentActivityState.Completed));

        Assert.DoesNotContain("image_payload_id", json, StringComparison.Ordinal);
        Assert.Null(AgentActivityWireCodec.Parse(json).ImagePayloadId);
    }

    [Fact]
    public void An_unfinished_row_cannot_name_an_image_payload()
    {
        Assert.Throws<JsonException>(() => AgentActivityWireCodec.Serialize(new AgentActivityWire(
            "act_tool3", AgentActivityKind.Web, AgentActivityState.Started, ImagePayloadId: PayloadId)));
        Assert.Throws<JsonException>(() => AgentActivityWireCodec.Serialize(new AgentActivityWire(
            "act_tool3", AgentActivityKind.Web, AgentActivityState.Failed, ImagePayloadId: PayloadId)));
    }

    [Theory]
    [InlineData("payload_0123")]
    [InlineData("payload_0123456789ABCDEF0123456789abcdef")]
    [InlineData("payload_zzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzz")]
    [InlineData("secret_0123456789abcdef0123456789abcdef")]
    [InlineData("payload_0123456789abcdef0123456789abcde")]
    [InlineData("payload_0123456789abcdef0123456789abcdef0")]
    public void Any_other_id_shape_is_refused(string id)
    {
        Assert.Throws<JsonException>(() => AgentActivityWireCodec.Serialize(new AgentActivityWire(
            "act_tool4", AgentActivityKind.Web, AgentActivityState.Completed, ImagePayloadId: id)));
    }
}
