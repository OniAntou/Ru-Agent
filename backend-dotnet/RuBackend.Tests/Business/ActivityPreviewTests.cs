using System.Text.Json.Nodes;
using RuBackend.Business.Activity;
using Xunit;

namespace RuBackend.Tests.Business;

public sealed class ActivityPreviewTests
{
    [Fact]
    public void FormatPreview_normalizes_whitespace_and_truncates_to_160_chars()
    {
        var longText = "  Hello   world!  " + new string('a', 200);
        var (preview, origLen, privacyRedacted, truncated) = ActivityPreview.FormatPreview(longText);

        Assert.True(preview.Length <= 160);
        Assert.EndsWith("...", preview);
        Assert.Equal(longText.Length, origLen);
        Assert.False(privacyRedacted);
        Assert.True(truncated);
        Assert.StartsWith("Hello world! aaaa", preview);
    }

    [Fact]
    public void FormatPreview_removes_private_control_metadata_and_secrets()
    {
        var text = "Check this: [[SEARCH: google]] with key sk-1234567890abcdef and Bearer token123 at https://openai.com and C:\\secret\\file.txt";
        var (preview, _, privacyRedacted, truncated) = ActivityPreview.FormatPreview(text);

        Assert.True(privacyRedacted);
        Assert.False(truncated);
        Assert.DoesNotContain("[[SEARCH", preview);
        Assert.DoesNotContain("sk-1234567890abcdef", preview);
        Assert.DoesNotContain("Bearer token123", preview);
        Assert.DoesNotContain("https://openai.com", preview);
        Assert.DoesNotContain("C:\\secret", preview);
        Assert.Contains("[REDACTED_KEY]", preview);
        Assert.Contains("[REDACTED_TOKEN]", preview);
        Assert.Contains("[URL]", preview);
        Assert.Contains("[PATH]", preview);
    }

    [Fact]
    public void FormatPreview_bounds_the_sanitization_input_and_requested_output()
    {
        var (preview, originalLength, privacyRedacted, truncated) = ActivityPreview.FormatPreview(
            new string('x', 60_000),
            int.MaxValue);

        Assert.Equal(60_000, originalLength);
        Assert.False(privacyRedacted);
        Assert.True(truncated);
        Assert.Equal(50_000, preview.Length);

        Assert.Equal(string.Empty, ActivityPreview.FormatPreview("hello", 0).Preview);
        Assert.Equal("..", ActivityPreview.FormatPreview("hello", 2).Preview);
    }

    [Fact]
    public void SanitizeEvent_converts_raw_chat_content_to_preview()
    {
        var rawEvent = new ActivityEvent(
            EventId: null,
            Ts: 100,
            Iso: "2026-08-20T00:00:00Z",
            Type: "chat",
            SessionId: "s1",
            Data: new JsonObject
            {
                ["role"] = "user",
                ["content"] = "Hello Ru!",
            });

        var sanitized = ActivityPreview.SanitizeEvent(rawEvent);

        Assert.NotNull(sanitized.EventId);
        Assert.StartsWith("evt_", sanitized.EventId);
        Assert.False(sanitized.Data.ContainsKey("content"));
        Assert.Equal("Hello Ru!", sanitized.Data["preview"]!.GetValue<string>());
        Assert.Equal(9, sanitized.Data["original_length"]!.GetValue<int>());
        Assert.False(sanitized.Data["redacted"]!.GetValue<bool>());
        Assert.False(sanitized.Data["truncated"]!.GetValue<bool>());
    }

    [Fact]
    public void SanitizeEvent_flags_truncated_without_confusing_it_with_redacted()
    {
        var rawEvent = new ActivityEvent(null, 100, "2026-08-20T00:00:00Z", "chat", "s1", new JsonObject
        {
            ["role"] = "user",
            ["content"] = new string('a', 500),
        });

        var sanitized = ActivityPreview.SanitizeEvent(rawEvent);

        Assert.False(sanitized.Data["redacted"]!.GetValue<bool>());
        Assert.True(sanitized.Data["truncated"]!.GetValue<bool>());
    }

    [Fact]
    public void SanitizeEvent_converts_agent_reply_to_the_same_safe_preview_shape()
    {
        var sanitized = ActivityPreview.SanitizeEvent(
            new ActivityEvent(
                "agent:run:step:assistant",
                100,
                "2026-08-20T00:00:00Z",
                "agent",
                "s1",
                new JsonObject
                {
                    ["role"] = "assistant",
                    ["content"] = "Visible reply [[VTS:smile]]",
                    ["emotion"] = "joy",
                }));

        Assert.Equal("agent", sanitized.Type);
        Assert.Equal("assistant", sanitized.Data["role"]!.GetValue<string>());
        Assert.Equal("Visible reply", sanitized.Data["preview"]!.GetValue<string>());
        Assert.False(sanitized.Data.ContainsKey("content"));
    }

    [Fact]
    public void SanitizeEvent_reduces_retired_activity_types_to_the_bounded_generic_fields()
    {
        // VTS, emotion and screen observation were removed; their stored rows keep only
        // the generic status/category/duration fields and never any free text.
        var emotion = ActivityPreview.SanitizeEvent(new ActivityEvent(null, 100, "2026-08-20T00:00:00Z", "emotion", null, new JsonObject
        {
            ["emotion"] = "happy",
            ["status"] = "succeeded",
            ["secret_key"] = "bad",
        }));
        Assert.Equal("emotion", emotion.Type);
        Assert.Equal("succeeded", emotion.Data["status"]!.GetValue<string>());
        Assert.False(emotion.Data.ContainsKey("emotion"));
        Assert.False(emotion.Data.ContainsKey("secret_key"));

        var vts = ActivityPreview.SanitizeEvent(new ActivityEvent(null, 100, "2026-08-20T00:00:00Z", "vts_action", null, new JsonObject
        {
            ["category"] = "hotkey",
            ["status"] = "succeeded",
            ["private_vts_code"] = "hidden",
        }));
        Assert.Equal("hotkey", vts.Data["category"]!.GetValue<string>());
        Assert.False(vts.Data.ContainsKey("private_vts_code"));

        var observation = ActivityPreview.SanitizeEvent(new ActivityEvent(null, 100, "2026-08-20T00:00:00Z", "observation", null, new JsonObject
        {
            ["status"] = "completed",
            ["duration_ms"] = 123.456,
            ["screenshot_b64"] = "data",
        }));
        Assert.Equal("completed", observation.Data["status"]!.GetValue<string>());
        Assert.Equal(123.46, observation.Data["duration_ms"]!.GetValue<double>());
        Assert.False(observation.Data.ContainsKey("screenshot_b64"));

        var reaction = ActivityPreview.SanitizeEvent(new ActivityEvent(null, 100, "2026-08-20T00:00:00Z", "observation_reaction", "s1", new JsonObject
        {
            ["text"] = "React Bearer token123 and sk-1234567890abcdef",
            ["preview"] = "React",
            ["scene"] = "living room",
            ["private_payload"] = "must not persist",
        }));
        Assert.Equal("observation_reaction", reaction.Type);
        Assert.Equal("s1", reaction.SessionId);
        foreach (var key in new[] { "text", "preview", "scene", "private_payload" })
        {
            Assert.False(reaction.Data.ContainsKey(key), key);
        }
    }

    [Theory]
    [InlineData("string")]
    [InlineData("negative")]
    [InlineData("huge")]
    public void SanitizeEvent_uses_bounded_original_length_fallback_for_invalid_metadata(string metadataKind)
    {
        const string text = "A short activity";
        JsonNode metadata = metadataKind switch
        {
            "string" => JsonValue.Create("25")!,
            "negative" => JsonValue.Create(-1)!,
            "huge" => JsonValue.Create(50_001_000)!,
            _ => throw new ArgumentOutOfRangeException(nameof(metadataKind)),
        };

        foreach (var (type, textKey) in new[]
        {
            ("chat", "content"),
            ("agent", "content"),
        })
        {
            var rawEvent = new ActivityEvent(null, 100, "2026-08-20T00:00:00Z", type, "s1", new JsonObject
            {
                [textKey] = text,
                ["original_length"] = metadata.DeepClone(),
            });

            var sanitized = ActivityPreview.SanitizeEvent(rawEvent);

            Assert.Equal(text.Length, sanitized.Data["original_length"]!.GetValue<int>());
            Assert.InRange(sanitized.Data["original_length"]!.GetValue<int>(), 0, 50_000);
        }
    }
}
