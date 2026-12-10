using System.Text.Json;
using RuApp.Views;
using Xunit;

namespace RuApp.Tests;

public sealed class ActivityLogPresentationTests
{
    [Theory]
    [InlineData("agent")]
    [InlineData("chat")]
    public void Conversation_rows_show_their_preview_under_the_chat_badge(string type)
    {
        // The Host records every turn as "agent"; the timeline once formatted only
        // "chat", so each live row read as the bare word "agent".
        using var assistant = JsonDocument.Parse("""{"role":"assistant","preview":"Đã sửa xong lỗi build"}""");
        using var user = JsonDocument.Parse("""{"role":"user","preview":"Sửa lỗi build giúp mình"}""");

        Assert.True(LogView.IsChatType(type));
        Assert.Equal("CHAT", LogView.GetActivityBadge(type));
        Assert.Equal("Ru: Đã sửa xong lỗi build", LogView.Summarize(type, assistant.RootElement));
        Assert.Equal("You: Sửa lỗi build giúp mình", LogView.Summarize(type, user.RootElement));
    }

    [Theory]
    [InlineData("emotion")]
    [InlineData("vts_action")]
    [InlineData("observation_reaction")]
    public void Rows_left_by_retired_surfaces_render_as_plain_info_rows(string type)
    {
        using var data = JsonDocument.Parse("""{"preview":"must not be shown","status":"succeeded"}""");

        Assert.False(LogView.IsChatType(type));
        Assert.Equal(type, LogView.GetActivityBadge(type));
        Assert.Equal(type, LogView.Summarize(type, data.RootElement));
    }
}
