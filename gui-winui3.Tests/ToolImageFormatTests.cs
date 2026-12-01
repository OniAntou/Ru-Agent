using RuApp.Services;
using Xunit;

namespace RuApp.Tests;

public sealed class ToolImageFormatTests
{
    [Fact]
    public void The_extension_follows_the_encoding_not_the_caption()
    {
        Assert.Equal(".png", ToolImageFormat.DetectExtension(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }));
        Assert.Equal(".jpg", ToolImageFormat.DetectExtension(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 }));
        Assert.Equal(".gif", ToolImageFormat.DetectExtension("GIF89a"u8));
        Assert.Equal(".bmp", ToolImageFormat.DetectExtension("BM...."u8));
        Assert.Equal(".webp", ToolImageFormat.DetectExtension("RIFF\0\0\0\0WEBPVP8 "u8));
    }

    [Fact]
    public void An_unrecognised_or_short_payload_saves_as_png()
    {
        Assert.Equal(".png", ToolImageFormat.DetectExtension(ReadOnlySpan<byte>.Empty));
        Assert.Equal(".png", ToolImageFormat.DetectExtension(new byte[] { 1, 2, 3 }));
    }

    [Fact]
    public void The_suggested_name_is_a_safe_slug_of_the_caption()
    {
        var jpeg = new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 };

        Assert.Equal("computer-screenshot.jpg", ToolImageFormat.SuggestFileName("Computer screenshot", jpeg));
        Assert.Equal("browser-screenshot-1280-720.jpg", ToolImageFormat.SuggestFileName("Browser screenshot · 1280×720", jpeg));
        Assert.Equal("image.png", ToolImageFormat.SuggestFileName("../..\\:*?\"", new byte[] { 0 }));
    }

    [Fact]
    public void A_long_caption_is_bounded()
    {
        var name = ToolImageFormat.SuggestFileName(new string('a', 400), new byte[] { 0 });

        Assert.True(name.Length <= 48 + ".png".Length);
    }
}
