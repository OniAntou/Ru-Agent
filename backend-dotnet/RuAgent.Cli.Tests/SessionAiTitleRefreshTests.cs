using System.Text.Json;
using RuAgent.Cli.TerminalGui;
using Xunit;

namespace RuAgent.Cli.Tests;

public sealed class SessionAiTitleRefreshTests
{
    [Fact]
    public async Task Reader_returns_title_and_source_and_keeps_legacy_read_shape()
    {
        static Task<JsonElement> Read(CancellationToken token) => Task.FromResult(JsonDocument.Parse(
            """{"status":"ok","session":{"title":"Tên do AI đặt","title_source":"ai"}}""").RootElement.Clone());

        var info = await TgSessionTitleReader.ReadInfoAsync(Read, default);
        Assert.NotNull(info);
        Assert.Equal("Tên do AI đặt", info.Value.Title);
        Assert.Equal("ai", info.Value.Source);
        Assert.Equal("Tên do AI đặt", await TgSessionTitleReader.ReadAsync(Read, default));
    }

    [Theory]
    [InlineData(null, "Prompt title", "prompt", "Prompt title")]
    [InlineData("Prompt title", "Other prompt text", "prompt", null)]
    [InlineData("Prompt title", "AI title", "ai", "AI title")]
    [InlineData("AI title", "Manual", "manual", null)]
    [InlineData("Current", "   ", "ai", null)]
    public void Probed_title_applies_only_to_blank_header_or_ai_provenance(string? current, string? probed, string? source, string? expected) =>
        Assert.Equal(expected, TgSessionTitleReader.TitleToApply(current, probed, source));

    [Theory]
    [InlineData("ai", false)]
    [InlineData("manual", false)]
    [InlineData("prompt", true)]
    [InlineData("default", true)]
    [InlineData(null, true)]
    public void Probing_stops_once_title_is_ai_or_manual(string? source, bool expected) =>
        Assert.Equal(expected, TgSessionTitleReader.NeedsAiTitleProbes(source));

    [Fact]
    public void Session_replay_reads_title_source_without_breaking_five_field_shape()
    {
        using var doc = JsonDocument.Parse(
            """{"session":{"title":"Tên do AI đặt","title_source":"ai","messages":[{"role":"user","content":"hi"}]}}""");
        var replay = ChatSessionReplay.Parse(doc.RootElement);
        Assert.Equal("Tên do AI đặt", replay.Title);
        Assert.Equal("ai", replay.TitleSource);
    }
}
