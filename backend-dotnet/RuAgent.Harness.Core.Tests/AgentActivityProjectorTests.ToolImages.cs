using System.Text;
using RuAgent.Harness.Core.Persistence;
using RuAgent.Protocol;
using RuAgent.Protocol.Harness;
using Xunit;

namespace RuAgent.Harness.Core.Tests;

/// <summary>
/// A completed tool result that carried an image names the stored image payload (ADR 0026
/// amendment 2026-11-29): live derives the id from the receipt, replay supplies the id it
/// verified against the store.
/// </summary>
public sealed partial class AgentActivityProjectorTests
{
    private static readonly PayloadId ImageResultPayload =
        new("payload_33333333333333333333333333333333");

    [Fact]
    public void A_completed_tool_with_an_image_names_its_image_payload()
    {
        var activity = AgentActivityProjector.ProjectTool(
            Proposal("read", "{\"path\":\"chart.png\"}"),
            AgentActivityState.Completed,
            ReceiptWithImage(ImageResultPayload));

        Assert.Equal(ToolImagePayloadId.For(ImageResultPayload).Value, activity.ImagePayloadId);
    }

    [Fact]
    public void A_completed_tool_without_an_image_names_no_image_payload()
    {
        var activity = AgentActivityProjector.ProjectTool(
            Proposal("read", "{\"path\":\"chart.txt\"}"),
            AgentActivityState.Completed,
            Receipt("{\"content\":\"text\"}"));

        Assert.Null(activity.ImagePayloadId);
    }

    [Fact]
    public void A_running_or_failed_row_never_names_an_image_payload()
    {
        var verified = new PayloadId("payload_44444444444444444444444444444444");

        Assert.Null(AgentActivityProjector.ProjectTool(
            Proposal("read", "{\"path\":\"chart.png\"}"),
            AgentActivityState.Started,
            imagePayloadId: verified).ImagePayloadId);
        Assert.Null(AgentActivityProjector.ProjectTool(
            Proposal("read", "{\"path\":\"chart.png\"}"),
            AgentActivityState.Failed,
            Receipt("{\"error\":\"denied\"}", code: "denied"),
            imagePayloadId: verified).ImagePayloadId);
    }

    [Fact]
    public void A_verified_replay_image_payload_id_is_used_as_given()
    {
        var verified = new PayloadId("payload_55555555555555555555555555555555");

        var activity = AgentActivityProjector.ProjectTool(
            Proposal("browser", "{\"action\":\"screenshot\"}"),
            AgentActivityState.Completed,
            Receipt("{\"action\":\"screenshot\"}"),
            imagePayloadId: verified);

        Assert.Equal(verified.Value, activity.ImagePayloadId);
    }

    private static ToolExecutionReceipt ReceiptWithImage(PayloadId resultPayloadId) =>
        new(
            new ExecutionId("exec_66666666666666666666666666666666"),
            new ToolCallId("call_44444444444444444444444444444444"),
            ToolExecutionOutcome.Succeeded,
            "ok",
            resultPayloadId,
            sideEffectsPossible: false,
            modelContent: Encoding.UTF8.GetBytes("{\"path\":\"chart.png\"}"),
            contentEncoding: HarnessPayloadEncoding.Json,
            image: new ToolOutputImage("image/png", new byte[] { 1, 2, 3 }));
}
