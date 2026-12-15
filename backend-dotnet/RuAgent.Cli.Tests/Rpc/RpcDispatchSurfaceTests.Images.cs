using System.Drawing;
using System.Drawing.Imaging;
using System.Text.Json;
using RuAgent.Cli.Rpc;
using Xunit;

namespace RuAgent.Cli.Tests.Rpc;

public sealed partial class RpcDispatchSurfaceTests
{
    private static string WritePng(string directory, string name, int width = 8, int height = 6)
    {
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, name);
        using var bitmap = new Bitmap(width, height);
        using (var graphics = Graphics.FromImage(bitmap)) graphics.Clear(Color.CornflowerBlue);
        bitmap.Save(path, ImageFormat.Png);
        return path;
    }

    private static string ScratchDir() => Path.Combine(Path.GetTempPath(), "ru-rpc-images-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task Image_check_describes_an_image_and_refuses_a_file_that_is_not_one()
    {
        var dir = ScratchDir();
        try
        {
            var png = WritePng(dir, "shot.png", 8, 6);
            var fake = Path.Combine(dir, "notes.png");
            await File.WriteAllTextAsync(fake, "just text with an image name");
            var dispatcher = await CreateInitializedAsync(_ => Task.FromResult(RpcTestHost.Json("{\"status\":\"ok\"}")));

            var described = (await dispatcher.DispatchAsync(
                Req("image.check", JsonSerializer.Serialize(new { path = png })), CancellationToken.None))!;
            var refused = await Assert.ThrowsAsync<RpcDispatchException>(() => dispatcher.DispatchAsync(
                Req("image.check", JsonSerializer.Serialize(new { path = fake })), CancellationToken.None));

            Assert.Equal("shot.png", described["name"]!.GetValue<string>());
            Assert.Equal(8, described["width"]!.GetValue<int>());
            Assert.Equal(6, described["height"]!.GetValue<int>());
            Assert.Equal(png, described["path"]!.GetValue<string>());
            Assert.False(string.IsNullOrEmpty(refused.RuCode));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task A_steer_carries_its_images_as_data_urls_and_may_have_no_text()
    {
        var dir = ScratchDir();
        try
        {
            var png = WritePng(dir, "shot.png");
            var runId = "run_" + new string('b', 32);
            string? body = null;
            var dispatcher = await CreateInitializedAsync(async request =>
            {
                body = await request.Content!.ReadAsStringAsync();
                return (await AnswerSteerAsync(runId, "pending", request)).Response;
            });

            await dispatcher.DispatchAsync(
                Req("run.steer", JsonSerializer.Serialize(new { runId, images = new[] { png } })), CancellationToken.None);

            using var doc = JsonDocument.Parse(body!);
            var images = doc.RootElement.GetProperty("images").EnumerateArray().Select(i => i.GetString()!).ToArray();
            Assert.Single(images);
            Assert.StartsWith("data:image/png;base64,", images[0]);
            // The user's own file is theirs to keep.
            Assert.True(File.Exists(png));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task A_steer_with_a_path_that_is_not_an_image_sends_nothing()
    {
        var dir = ScratchDir();
        try
        {
            Directory.CreateDirectory(dir);
            var missing = Path.Combine(dir, "gone.png");
            List<string> seen = [];
            var dispatcher = await CreateInitializedAsync(_ => Task.FromResult(RpcTestHost.Json("{\"status\":\"ok\"}")), seen);

            await Assert.ThrowsAsync<RpcDispatchException>(() => dispatcher.DispatchAsync(
                Req("run.steer", JsonSerializer.Serialize(new { runId = "run_" + new string('c', 32), text = "look", images = new[] { missing } })),
                CancellationToken.None));

            Assert.DoesNotContain(seen, call => call.Contains("/steers", StringComparison.Ordinal));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task Too_many_images_are_refused_before_any_is_read()
    {
        var dispatcher = await CreateInitializedAsync(_ => Task.FromResult(RpcTestHost.Json("{\"status\":\"ok\"}")));
        var paths = Enumerable.Range(0, 11).Select(i => $"C:/nowhere/{i}.png").ToArray();

        var error = await Assert.ThrowsAsync<RpcDispatchException>(() => dispatcher.DispatchAsync(
            Req("run.steer", JsonSerializer.Serialize(new { runId = "run_" + new string('d', 32), text = "x", images = paths })),
            CancellationToken.None));

        Assert.Equal(RpcProtocol.InvalidParams, error.RpcErrorCode);
    }
}
