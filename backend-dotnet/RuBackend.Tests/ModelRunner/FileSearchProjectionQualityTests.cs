using System.Text.Json;
using System.Text.Json.Nodes;
using RuBackend.Harness.Prompting;
using Xunit;

namespace RuBackend.Tests.ModelRunner;

public sealed class FileSearchProjectionQualityTests
{
    [Fact]
    public void Incomplete_scan_without_a_known_next_page_does_not_invent_a_cursor()
    {
        const string source = """{"results":[],"count":0,"truncated":true,"scan_incomplete":true,"offset":0,"next_offset":null}""";
        using var arguments = JsonDocument.Parse("""{"query":"needle"}""");
        var output = StructuredToolOutputProjector.Project("grep", arguments.RootElement, source, 2000,
            ToolOutputProjectionUnit.Utf16Characters, (_, _) => throw new InvalidOperationException());
        Assert.DoesNotContain("projection_next_offset", output);
        using var parsed = JsonDocument.Parse(output);
        Assert.True(parsed.RootElement.GetProperty("scan_incomplete").GetBoolean());
    }

    [Fact]
    public void Incomplete_scan_with_null_receipt_cursor_does_not_gain_a_projection_cursor_when_clipped()
    {
        var results = new JsonArray();
        for (var index = 0; index < 100; index++)
        {
            results.Add(new JsonObject
            {
                ["path"] = $"src/File{index:D3}.cs",
                ["line"] = index + 1,
                ["column"] = 1,
                ["preview"] = new string('x', 200),
            });
        }

        var source = new JsonObject
        {
            ["results"] = results,
            ["count"] = 100,
            ["truncated"] = true,
            ["scan_incomplete"] = true,
            ["offset"] = 0,
            ["next_offset"] = null,
        }.ToJsonString();
        using var arguments = JsonDocument.Parse("""{"query":"needle"}""");
        var output = StructuredToolOutputProjector.Project("grep", arguments.RootElement, source, 2000,
            ToolOutputProjectionUnit.Utf16Characters, (_, _) => throw new InvalidOperationException());
        using var parsed = JsonDocument.Parse(output);
        var root = parsed.RootElement;

        Assert.True(root.GetProperty("scan_incomplete").GetBoolean());
        Assert.Equal(JsonValueKind.Null, root.GetProperty("next_offset").ValueKind);
        Assert.False(root.GetProperty("has_more").GetBoolean());
        Assert.Contains("Narrow the search", root.GetProperty("continuation_note").GetString());
        Assert.False(root.TryGetProperty("projection_next_offset", out _));
        Assert.False(root.TryGetProperty("projection_has_more", out _));
    }

    [Fact]
    public void Files_mode_projection_advances_by_visible_files_from_the_requested_offset()
    {
        var results = new JsonArray();
        for (var index = 0; index < 40; index++)
            results.Add(new JsonObject { ["path"] = $"src/Feature{index:D3}.cs" });
        var source = new JsonObject
        {
            ["results"] = results,
            ["count"] = 40,
            ["output_mode"] = "files",
            ["truncated"] = true,
            ["offset"] = 7,
            ["next_offset"] = 47,
            ["scan_incomplete"] = false,
        }.ToJsonString();
        using var arguments = JsonDocument.Parse("""{"query":"needle","output_mode":"files","offset":7,"max_results":40}""");

        var output = StructuredToolOutputProjector.Project("grep", arguments.RootElement, source, 500,
            ToolOutputProjectionUnit.Utf16Characters, (_, _) => throw new InvalidOperationException());
        using var parsed = JsonDocument.Parse(output);
        var root = parsed.RootElement;
        var visible = root.GetProperty("results").GetArrayLength();

        Assert.InRange(visible, 1, 39);
        Assert.True(output.Length <= 500);
        Assert.Equal("files", root.GetProperty("output_mode").GetString());
        Assert.Equal(visible, root.GetProperty("projection_visible_results").GetInt32());
        Assert.True(root.GetProperty("has_more").GetBoolean());
        Assert.Equal(7 + visible, root.GetProperty("next_offset").GetInt32());
        Assert.Equal("src/Feature000.cs", root.GetProperty("results")[0].GetProperty("path").GetString());
        Assert.All(root.GetProperty("results").EnumerateArray(), row =>
        {
            Assert.True(row.TryGetProperty("path", out _));
            Assert.False(row.TryGetProperty("preview", out _));
        });
    }

    [Fact]
    public void Context_results_are_clipped_only_whole_and_advance_by_match_count()
    {
        var results = new JsonArray();
        for (var index = 0; index < 12; index++)
        {
            results.Add(new JsonObject
            {
                ["path"] = "src/a.cs",
                ["line"] = index * 3 + 2,
                ["column"] = 1,
                ["preview_column"] = 1,
                ["preview"] = "needle",
                ["line_text"] = "needle",
                ["before"] = new JsonArray("before one", "before two"),
                ["after"] = new JsonArray("after one", "after two"),
            });
        }
        var source = new JsonObject
        {
            ["results"] = results,
            ["count"] = 12,
            ["output_mode"] = "content",
            ["truncated"] = true,
            ["offset"] = 5,
            ["next_offset"] = 17,
            ["scan_incomplete"] = false,
        }.ToJsonString();
        using var arguments = JsonDocument.Parse("""{"query":"needle","context_lines":2,"offset":5,"max_results":12}""");

        var output = StructuredToolOutputProjector.Project("grep", arguments.RootElement, source, 900,
            ToolOutputProjectionUnit.Utf16Characters, (_, _) => throw new InvalidOperationException());
        using var parsed = JsonDocument.Parse(output);
        var root = parsed.RootElement;
        var visible = root.GetProperty("results").GetArrayLength();

        Assert.InRange(visible, 1, 11);
        Assert.True(output.Length <= 900);
        Assert.Equal("content", root.GetProperty("output_mode").GetString());
        Assert.Equal(visible, root.GetProperty("projection_visible_results").GetInt32());
        Assert.True(root.GetProperty("has_more").GetBoolean());
        Assert.Equal(5 + visible, root.GetProperty("next_offset").GetInt32());
        Assert.All(root.GetProperty("results").EnumerateArray(), row =>
        {
            Assert.Equal(2, row.GetProperty("before").GetArrayLength());
            Assert.Equal(2, row.GetProperty("after").GetArrayLength());
            Assert.Equal("before one", row.GetProperty("before")[0].GetString());
            Assert.Equal("after two", row.GetProperty("after")[1].GetString());
        });
    }
}
