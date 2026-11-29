using System.Text;
using System.Text.Json;
using RuAgent.Harness.Core;
using RuAgent.Harness.Core.Persistence;
using Xunit;

namespace RuBackend.Tests.Harness;

/// <summary>
/// The authenticated client reads a stored tool image through the existing payload route
/// (ADR 0026 amendment 2026-11-29): the image is no longer model-only, and its base64 body is
/// accepted under the image bound even when it exceeds the generic text bound.
/// </summary>
public sealed class AgentToolImagePayloadTests
{
    [Fact]
    public async Task The_payload_route_serves_a_tool_image_the_client_can_read()
    {
        await using var fixture = await BackendHarnessTestFixture.CreateAsync();
        var output = new HarnessPayloadIntent(
            new PayloadId("payload_11111111111111111111111111111111"),
            HarnessPayloadKind.ToolOutput,
            HarnessPayloadAudience.AuthenticatedClient | HarnessPayloadAudience.ModelContext,
            HarnessPayloadEncoding.Json,
            4096,
            Encoding.UTF8.GetBytes("{\"path\":\"shot.png\",\"media_type\":\"image/png\"}"));
        var image = Png(1024, fill: 7);
        var imageId = ToolImagePayloadId.For(output.PayloadId);
        var created = await fixture.SeedRunAsync(payloads:
        [
            output,
            new HarnessPayloadIntent(imageId, HarnessPayloadKind.ToolImage,
                HarnessPayloadAudience.AuthenticatedClient | HarnessPayloadAudience.ModelContext,
                HarnessPayloadEncoding.Opaque, image.Length, image),
        ]);

        var bundle = new AgentV1ServiceTestBuilder(fixture).Build();
        var result = await bundle.Queries.GetPayloadAsync(
            created.Run.RunId.Value, imageId.Value, CancellationToken.None);

        Assert.Equal(200, result.StatusCode);
        var body = JsonSerializer.SerializeToElement(result.Body);
        Assert.Equal("toolimage", body.GetProperty("kind").GetString());
        Assert.Equal("opaque", body.GetProperty("encoding").GetString());
        Assert.Equal(Convert.ToBase64String(image), body.GetProperty("content").GetString());
    }

    [Fact]
    public async Task A_tool_image_above_the_generic_text_bound_is_still_served()
    {
        await using var fixture = await BackendHarnessTestFixture.CreateAsync();
        var output = new HarnessPayloadIntent(
            new PayloadId("payload_22222222222222222222222222222222"),
            HarnessPayloadKind.ToolOutput,
            HarnessPayloadAudience.AuthenticatedClient | HarnessPayloadAudience.ModelContext,
            HarnessPayloadEncoding.Json,
            4096,
            Encoding.UTF8.GetBytes("{\"path\":\"shot.png\"}"));
        // 3.2 MiB encodes to about 4.47 million base64 characters: above the generic
        // 4 MiB text response bound, below a legal 4 MiB tool image's own bound.
        var image = Png(3 * 1024 * 1024 + 200 * 1024, fill: 9);
        var imageId = ToolImagePayloadId.For(output.PayloadId);
        var created = await fixture.SeedRunAsync(payloads:
        [
            output,
            new HarnessPayloadIntent(imageId, HarnessPayloadKind.ToolImage,
                HarnessPayloadAudience.AuthenticatedClient | HarnessPayloadAudience.ModelContext,
                HarnessPayloadEncoding.Opaque, image.Length, image),
        ]);

        var bundle = new AgentV1ServiceTestBuilder(fixture).Build();
        var result = await bundle.Queries.GetPayloadAsync(
            created.Run.RunId.Value, imageId.Value, CancellationToken.None);

        Assert.Equal(200, result.StatusCode);
        var content = JsonSerializer.SerializeToElement(result.Body).GetProperty("content").GetString()!;
        Assert.True(content.Length > 4 * 1024 * 1024, $"content was {content.Length} characters");
        Assert.Equal(image, Convert.FromBase64String(content));
    }

    private static byte[] Png(int length, byte fill)
    {
        var bytes = new byte[length];
        Array.Fill(bytes, fill);
        byte[] signature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        signature.CopyTo(bytes, 0);
        return bytes;
    }
}
