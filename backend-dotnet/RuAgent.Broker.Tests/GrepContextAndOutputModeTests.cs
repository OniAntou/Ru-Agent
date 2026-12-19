using System.Text.Json.Nodes;
using RuAgent.Broker.Tools.Files;
using Xunit;

namespace RuAgent.Broker.Tests;

/// <summary>
/// Regex-timeout and wide-context paging cases consume a CPU core for a few hundred
/// milliseconds; keep them off the parallel collections so timing-sensitive Jint
/// script tests elsewhere in the suite keep their wall-clock budgets.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class GrepWorkloadCollection
{
    public const string Name = "grep-workloads";
}

/// <summary>
/// context_lines carries the lines around each content match, and output_mode
/// files/count return one result per matching file, paged by file.
/// </summary>
[Collection(GrepWorkloadCollection.Name)]
public sealed class GrepContextAndOutputModeTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ru-grep-modes-" + Guid.NewGuid().ToString("N"));

    public GrepContextAndOutputModeTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public async Task Context_lines_surround_each_match_and_stop_at_the_file_edges()
    {
        Write("a.cs", "one\ntwo\nneedle first\nthree\nfour\nfive\nneedle last");

        var result = await Search(new JsonObject { ["query"] = "needle", ["context_lines"] = 2 });

        var matches = result["results"]!.AsArray();
        Assert.Equal(2, matches.Count);
        Assert.Equal(["one", "two"], Lines(matches[0]!["before"]));
        Assert.Equal(["three", "four"], Lines(matches[0]!["after"]));
        Assert.Equal(["four", "five"], Lines(matches[1]!["before"]));
        Assert.Empty(Lines(matches[1]!["after"]));
    }

    [Fact]
    public async Task The_last_match_of_a_full_page_still_gets_its_following_lines()
    {
        Write("a.cs", "needle 1\nafter 1\nneedle 2\nafter 2");

        var result = await Search(new JsonObject { ["query"] = "needle", ["context_lines"] = 1, ["max_results"] = 1 });

        var match = Assert.Single(result["results"]!.AsArray());
        Assert.Equal(["after 1"], Lines(match!["after"]));
        Assert.Equal(1, result["next_offset"]!.GetValue<int>());
    }

    [Fact]
    public async Task Context_lines_on_a_later_page_come_from_the_file_not_the_skipped_matches()
    {
        Write("a.cs", "before\nneedle 1\nneedle 2\nafter");

        var result = await Search(new JsonObject { ["query"] = "needle", ["context_lines"] = 1, ["offset"] = 1 });

        var match = Assert.Single(result["results"]!.AsArray());
        Assert.Equal(3, match!["line"]!.GetValue<int>());
        Assert.Equal(["needle 1"], Lines(match["before"]));
        Assert.Equal(["after"], Lines(match["after"]));
    }

    [Fact]
    public async Task Matches_without_context_lines_carry_no_context_fields()
    {
        Write("a.cs", "needle");

        var result = await Search(new JsonObject { ["query"] = "needle" });

        var match = Assert.Single(result["results"]!.AsArray())!.AsObject();
        Assert.False(match.ContainsKey("before"));
        Assert.False(match.ContainsKey("after"));
        Assert.Equal("content", result["output_mode"]!.GetValue<string>());
    }

    [Fact]
    public async Task A_page_of_wide_context_stops_under_the_output_cap_with_a_cursor()
    {
        var wide = new string('x', 512);
        var lines = Enumerable.Range(0, 600).Select(index => index % 2 == 0 ? "needle " + wide : wide);
        Write("a.cs", string.Join("\n", lines));

        var result = await Search(new JsonObject { ["query"] = "needle", ["context_lines"] = FileToolLimits.MaxContextLines, ["max_results"] = 512 });

        var count = result["count"]!.GetValue<int>();
        Assert.InRange(count, 1, 299);
        Assert.Equal(count, result["next_offset"]!.GetValue<int>());
        Assert.True(System.Text.Encoding.UTF8.GetByteCount(result.ToJsonString()) < 4 * 1024 * 1024);
    }

    [Fact]
    public async Task Files_mode_lists_each_matching_file_once()
    {
        Write("a.cs", "needle\nneedle");
        Write("b.cs", "nothing");
        Write("c.cs", "needle");

        var result = await Search(new JsonObject { ["query"] = "needle", ["output_mode"] = "files" });

        Assert.Equal(["a.cs", "c.cs"], Paths(result));
        Assert.False(result["results"]![0]!.AsObject().ContainsKey("count"));
        Assert.Equal("files", result["output_mode"]!.GetValue<string>());
    }

    [Fact]
    public async Task Count_mode_counts_matching_lines_per_file()
    {
        Write("a.cs", "needle\nneedle needle\nother");
        Write("c.cs", "needle");

        var result = await Search(new JsonObject { ["query"] = "needle", ["output_mode"] = "count" });

        var entries = result["results"]!.AsArray();
        Assert.Equal(2, entries[0]!["count"]!.GetValue<int>());
        Assert.Equal(1, entries[1]!["count"]!.GetValue<int>());
    }

    [Fact]
    public async Task Files_mode_pages_by_file()
    {
        Write("a.cs", "needle\nneedle\nneedle");
        Write("b.cs", "needle");
        Write("c.cs", "needle");

        var first = await Search(new JsonObject { ["query"] = "needle", ["output_mode"] = "files", ["max_results"] = 2 });
        var second = await Search(new JsonObject { ["query"] = "needle", ["output_mode"] = "files", ["max_results"] = 2, ["offset"] = 2 });

        Assert.Equal(["a.cs", "b.cs"], Paths(first));
        Assert.Equal(2, first["next_offset"]!.GetValue<int>());
        Assert.Equal(["c.cs"], Paths(second));
        Assert.Null(second["next_offset"]);
    }

    [Theory]
    [InlineData("files")]
    [InlineData("count")]
    public async Task Context_lines_outside_content_mode_are_refused(string mode)
    {
        Write("a.cs", "needle");

        var error = await Assert.ThrowsAsync<ArgumentException>(() =>
            Search(new JsonObject { ["query"] = "needle", ["output_mode"] = mode, ["context_lines"] = 1 }));

        Assert.Equal("context_requires_content_mode", error.Message);
    }

    [Fact]
    public async Task Unknown_output_mode_and_out_of_range_context_are_refused()
    {
        Write("a.cs", "needle");

        var mode = await Assert.ThrowsAsync<ArgumentException>(() =>
            Search(new JsonObject { ["query"] = "needle", ["output_mode"] = "lines" }));
        var context = await Assert.ThrowsAsync<ArgumentException>(() =>
            Search(new JsonObject { ["query"] = "needle", ["context_lines"] = FileToolLimits.MaxContextLines + 1 }));

        Assert.Equal("invalid_output_mode", mode.Message);
        Assert.Equal("invalid_context_lines", context.Message);
    }

    [Fact]
    public async Task Adjacent_windows_each_keep_their_own_context()
    {
        Write("a.cs", "alpha\nneedle one\nneedle two\ngamma\ndelta\nneedle three");

        var result = await Search(new JsonObject { ["query"] = "needle", ["context_lines"] = 1, ["output_mode"] = "content" });

        var matches = result["results"]!.AsArray();
        Assert.Equal(3, matches.Count);
        Assert.Equal(["alpha"], Lines(matches[0]!["before"]));
        Assert.Equal(["needle two"], Lines(matches[0]!["after"]));
        Assert.Equal(["needle one"], Lines(matches[1]!["before"]));
        Assert.Equal(["gamma"], Lines(matches[1]!["after"]));
        Assert.Equal(["delta"], Lines(matches[2]!["before"]));
        Assert.Empty(Lines(matches[2]!["after"]));
        Assert.Equal("content", result["output_mode"]!.GetValue<string>());
    }

    [Fact]
    public async Task Context_honours_bom_crlf_blank_lines_and_file_edges()
    {
        var bom = new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: true);
        File.WriteAllText(Path.Combine(_root, "bom.txt"), "before\r\nneedle\r\n\r\nafter\r\n", bom);

        var result = await Search(new JsonObject { ["query"] = "needle", ["context_lines"] = 2 });

        var match = Assert.Single(result["results"]!.AsArray());
        Assert.Equal(2, match!["line"]!.GetValue<int>());
        Assert.Equal(["before"], Lines(match["before"]));
        Assert.Equal(["", "after"], Lines(match["after"]));
        Assert.DoesNotContain("\uFEFF", match["before"]![0]!.GetValue<string>(), StringComparison.Ordinal);

        File.WriteAllText(Path.Combine(_root, "bom-first.txt"), "needle first\r\nafter\r\n", bom);
        var first = await Search(new JsonObject { ["query"] = "^needle", ["is_regex"] = true, ["context_lines"] = 1, ["path"] = "bom-first.txt" });
        var firstMatch = Assert.Single(first["results"]!.AsArray());
        Assert.Equal(1, firstMatch!["line"]!.GetValue<int>());
        Assert.Equal(1, firstMatch["column"]!.GetValue<int>());
        Assert.Empty(Lines(firstMatch["before"]));
        Assert.Equal(["after"], Lines(firstMatch["after"]));

        Write("single.txt", "needle");
        var single = await Search(new JsonObject { ["query"] = "needle", ["context_lines"] = 1, ["path"] = "single.txt" });
        var singleMatch = Assert.Single(single["results"]!.AsArray());
        Assert.Empty(Lines(singleMatch!["before"]));
        Assert.Empty(Lines(singleMatch["after"]));
    }

    [Fact]
    public async Task Context_and_preview_cuts_never_split_surrogate_pairs()
    {
        Write("a.cs", new string('a', 510) + "\U0001F600tail\nneedle\n" + string.Concat(Enumerable.Repeat("\U0001F600", 300)));
        var result = await Search(new JsonObject { ["query"] = "needle", ["context_lines"] = 1 });

        var match = Assert.Single(result["results"]!.AsArray());
        var before = match!["before"]![0]!.GetValue<string>();
        var after = match["after"]![0]!.GetValue<string>();
        Assert.Equal(new string('a', 510) + "\U0001F600", before);
        Assert.Equal(string.Concat(Enumerable.Repeat("\U0001F600", 256)), after);
        Assert.DoesNotContain("\uFFFD", before, StringComparison.Ordinal);
        Assert.DoesNotContain("\uFFFD", after, StringComparison.Ordinal);
        Assert.Equal(512, after.Length);

        // A cut landing on the high half of a pair drops the half rather than emit a replacement character.
        Write("odd.cs", new string('a', 511) + "\U0001F600tail\nneedle\nok");
        var odd = await Search(new JsonObject { ["query"] = "needle", ["context_lines"] = 1, ["path"] = "odd.cs" });
        var oddBefore = Assert.Single(odd["results"]!.AsArray())!["before"]![0]!.GetValue<string>();
        Assert.Equal(new string('a', 511), oddBefore);

        // The preview starts one unit earlier when its normal start would be a low surrogate.
        var line = new string('a', 127) + "\U0001F600" + new string('b', 127) + "needle" + string.Concat(Enumerable.Repeat("\U0001F600", 200));
        Write("preview.cs", line);
        var previewResult = await Search(new JsonObject { ["query"] = "needle", ["path"] = "preview.cs" });
        var previewMatch = Assert.Single(previewResult["results"]!.AsArray());
        var preview = previewMatch!["preview"]!.GetValue<string>();
        Assert.Equal(257, previewMatch["column"]!.GetValue<int>());
        Assert.Equal(128, previewMatch["preview_column"]!.GetValue<int>());
        Assert.StartsWith("\U0001F600", preview, StringComparison.Ordinal);
        Assert.Contains("needle", preview, StringComparison.Ordinal);
        Assert.True(preview.Length <= 512);
        Assert.DoesNotContain("\uFFFD", preview, StringComparison.Ordinal);
        Assert.False(char.IsHighSurrogate(preview[^1]));
    }

    [Fact]
    public async Task Context_paging_visits_every_match_with_the_right_neighbours()
    {
        Write("a.cs", "a0\nneedle a1\nneedle a2\na3");
        Write("b.cs", "needle b1\nb2");
        var expected = new Dictionary<string, (int Line, string[] Before, string[] After)>
        {
            ["a.cs:2"] = (2, ["a0"], ["needle a2"]),
            ["a.cs:3"] = (3, ["needle a1"], ["a3"]),
            ["b.cs:1"] = (1, [], ["b2"]),
        };

        var seen = new List<string>();
        var offset = 0;
        for (var pages = 0; pages < 10; pages++)
        {
            var page = await Search(new JsonObject { ["query"] = "needle", ["context_lines"] = 1, ["max_results"] = 1, ["offset"] = offset });
            var row = Assert.Single(page["results"]!.AsArray());
            var key = row!["path"]!.GetValue<string>() + ":" + row["line"]!.GetValue<int>();
            var (line, before, after) = expected[key];
            Assert.Equal(line, row["line"]!.GetValue<int>());
            Assert.Equal(before, Lines(row["before"]));
            Assert.Equal(after, Lines(row["after"]));
            Assert.Equal(offset, page["offset"]!.GetValue<int>());
            seen.Add(key);
            if (page["next_offset"] is null) break;
            offset = page["next_offset"]!.GetValue<int>();
        }

        Assert.Equal(["a.cs:2", "a.cs:3", "b.cs:1"], seen);
    }

    [Fact]
    public async Task Wide_multibyte_context_pages_stay_under_the_cap_and_reach_every_match()
    {
        var contextLine = new string('é', 512);
        var lines = Enumerable.Range(0, 600).Select(index => index % 2 == 0 ? "needle" : contextLine);
        Write("a.cs", string.Join("\n", lines));

        var seen = new List<int>();
        var offset = 0;
        var firstCount = -1;
        var pages = 0;
        while (true)
        {
            var page = await Search(new JsonObject
            {
                ["query"] = "needle", ["context_lines"] = FileToolLimits.MaxContextLines,
                ["max_results"] = 128, ["offset"] = offset,
            });
            var rows = page["results"]!.AsArray();
            var count = page["count"]!.GetValue<int>();
            Assert.InRange(count, 1, 128);
            Assert.Equal(rows.Count, count);
            Assert.Equal(offset, page["offset"]!.GetValue<int>());
            Assert.False(page["scan_incomplete"]!.GetValue<bool>());
            Assert.True(System.Text.Encoding.UTF8.GetByteCount(page.ToJsonString()) < 4 * 1024 * 1024);
            if (pages == 0)
            {
                firstCount = count;
                Assert.True(page["truncated"]!.GetValue<bool>());
                Assert.Equal(count, page["next_offset"]!.GetValue<int>());
            }

            foreach (var row in rows)
            {
                var line = row!["line"]!.GetValue<int>();
                seen.Add(line);
                Assert.Equal(Math.Min(FileToolLimits.MaxContextLines, line - 1), row["before"]!.AsArray().Count);
                Assert.Equal(Math.Min(FileToolLimits.MaxContextLines, 600 - line), row["after"]!.AsArray().Count);
            }

            if (page["next_offset"] is null) break;
            var next = page["next_offset"]!.GetValue<int>();
            Assert.Equal(offset + count, next);
            offset = next;
            pages++;
            Assert.True(pages < 50, "context paging did not converge");
        }

        Assert.True(firstCount is > 0 and < 128, $"expected the context budget to shorten the first page, got {firstCount}");
        Assert.Equal(Enumerable.Range(0, 300).Select(index => index * 2 + 1), seen);
    }

    [Fact]
    public async Task Files_and_count_modes_page_by_file_to_completion()
    {
        Write("a.cs", "needle\nneedle\nneedle");
        Write("b.cs", "needle");
        Write("c.cs", "needle");

        var first = await Search(new JsonObject { ["query"] = "needle", ["output_mode"] = "files", ["max_results"] = 2 });
        var second = await Search(new JsonObject { ["query"] = "needle", ["output_mode"] = "files", ["max_results"] = 2, ["offset"] = 2 });
        Assert.Equal(["a.cs", "b.cs"], Paths(first));
        Assert.Equal(2, first["count"]!.GetValue<int>());
        Assert.Equal(2, first["next_offset"]!.GetValue<int>());
        Assert.True(first["truncated"]!.GetValue<bool>());
        Assert.False(first["scan_incomplete"]!.GetValue<bool>());
        Assert.Equal(["c.cs"], Paths(second));
        Assert.Equal(1, second["count"]!.GetValue<int>());
        Assert.Null(second["next_offset"]);
        Assert.False(second["truncated"]!.GetValue<bool>());

        var countFirst = await Search(new JsonObject { ["query"] = "needle", ["output_mode"] = "count", ["max_results"] = 2 });
        var countFirstRows = countFirst["results"]!.AsArray();
        Assert.Equal(["a.cs", "b.cs"], countFirstRows.Select(row => row!["path"]!.GetValue<string>()).ToArray());
        Assert.Equal([3, 1], countFirstRows.Select(row => row!["count"]!.GetValue<int>()).ToArray());
        Assert.Equal(2, countFirst["count"]!.GetValue<int>());
        Assert.Equal(2, countFirst["next_offset"]!.GetValue<int>());
        Assert.True(countFirst["truncated"]!.GetValue<bool>());

        var countSecond = await Search(new JsonObject { ["query"] = "needle", ["output_mode"] = "count", ["max_results"] = 2, ["offset"] = 2 });
        var countSecondRow = Assert.Single(countSecond["results"]!.AsArray());
        Assert.Equal("c.cs", countSecondRow!["path"]!.GetValue<string>());
        Assert.Equal(1, countSecondRow["count"]!.GetValue<int>());
        Assert.Null(countSecond["next_offset"]);
        Assert.False(countSecond["truncated"]!.GetValue<bool>());

        // Cursors count files, not the matching lines inside them.
        var singleFile = await Search(new JsonObject { ["query"] = "needle", ["output_mode"] = "count", ["max_results"] = 1, ["offset"] = 1 });
        Assert.Equal("b.cs", Assert.Single(singleFile["results"]!.AsArray())!["path"]!.GetValue<string>());
        Assert.Equal(2, singleFile["next_offset"]!.GetValue<int>());

        var exact = await Search(new JsonObject { ["query"] = "needle", ["output_mode"] = "count", ["max_results"] = 3 });
        Assert.Equal(3, exact["results"]!.AsArray().Count);
        Assert.Null(exact["next_offset"]);
        Assert.False(exact["truncated"]!.GetValue<bool>());

        var beyond = await Search(new JsonObject { ["query"] = "needle", ["output_mode"] = "files", ["offset"] = 3 });
        Assert.Empty(beyond["results"]!.AsArray());
        Assert.Equal(0, beyond["count"]!.GetValue<int>());
        Assert.Null(beyond["next_offset"]);
        Assert.False(beyond["truncated"]!.GetValue<bool>());
    }

    [Fact]
    public async Task File_modes_apply_path_glob_case_and_regex_filters()
    {
        Write("src/a.cs", "foo.bar\nneedle needle");
        Write("src/b.txt", "fooXbar\nneedle");
        Write("tests/c.cs", "foo.bar\nFOO.BAR\nneedle");

        async Task<(string Path, int Count)[]> Counts(JsonObject arguments)
        {
            arguments["output_mode"] = "count";
            var result = await Search(arguments);
            Assert.Equal("count", result["output_mode"]!.GetValue<string>());
            return result["results"]!.AsArray()
                .Select(row => (row!["path"]!.GetValue<string>(), row["count"]!.GetValue<int>()))
                .ToArray();
        }

        Assert.Equal([("src/a.cs", 1), ("tests/c.cs", 2)], await Counts(new JsonObject { ["query"] = "foo.bar" }));
        Assert.Equal([("src/a.cs", 1), ("tests/c.cs", 1)], await Counts(new JsonObject { ["query"] = "foo.bar", ["case_sensitive"] = true }));
        Assert.Equal([("src/a.cs", 1), ("src/b.txt", 1), ("tests/c.cs", 2)], await Counts(new JsonObject { ["query"] = "foo.bar", ["is_regex"] = true }));
        Assert.Equal([("src/a.cs", 1), ("src/b.txt", 1), ("tests/c.cs", 1)], await Counts(new JsonObject { ["query"] = "foo.bar", ["is_regex"] = true, ["case_sensitive"] = true }));

        var globbed = await Search(new JsonObject { ["query"] = "needle", ["path"] = "src", ["file_glob"] = "*.cs", ["output_mode"] = "files" });
        Assert.Equal(["src/a.cs"], Paths(globbed));

        var mismatched = await Search(new JsonObject { ["query"] = "needle", ["path"] = "src/a.cs", ["file_glob"] = "*.txt", ["output_mode"] = "count" });
        Assert.Empty(mismatched["results"]!.AsArray());
        Assert.Equal(0, mismatched["count"]!.GetValue<int>());
        Assert.False(mismatched["scan_incomplete"]!.GetValue<bool>());
    }

    [Fact]
    public async Task File_modes_skip_binary_files_and_count_only_searchable_ones()
    {
        Write("a.txt", "needle\nneedle");
        Write("b.bin", "needle\0tail");
        Write("c.txt", "needle");

        var files = await Search(new JsonObject { ["query"] = "needle", ["output_mode"] = "files" });
        Assert.Equal(["a.txt", "c.txt"], Paths(files));
        Assert.Equal(1, files["skipped"]!.GetValue<int>());
        Assert.False(files["scan_incomplete"]!.GetValue<bool>());
        Assert.False(files["truncated"]!.GetValue<bool>());

        var count = await Search(new JsonObject { ["query"] = "needle", ["output_mode"] = "count" });
        var rows = count["results"]!.AsArray();
        Assert.Equal(["a.txt", "c.txt"], rows.Select(row => row!["path"]!.GetValue<string>()).ToArray());
        Assert.Equal([2, 1], rows.Select(row => row!["count"]!.GetValue<int>()).ToArray());
        Assert.Equal(1, count["skipped"]!.GetValue<int>());

        var explicitBinary = await Search(new JsonObject { ["query"] = "needle", ["path"] = "b.bin", ["output_mode"] = "files" });
        Assert.Empty(explicitBinary["results"]!.AsArray());
        Assert.Equal(1, explicitBinary["skipped"]!.GetValue<int>());
        Assert.False(explicitBinary["scan_incomplete"]!.GetValue<bool>());
    }

    [Theory]
    [InlineData("files")]
    [InlineData("count")]
    public async Task File_modes_accept_an_explicit_zero_context(string mode)
    {
        Write("a.cs", "needle");

        var result = await Search(new JsonObject { ["query"] = "needle", ["output_mode"] = mode, ["context_lines"] = 0 });

        var row = Assert.Single(result["results"]!.AsArray())!.AsObject();
        Assert.Equal("a.cs", row["path"]!.GetValue<string>());
        Assert.False(row.ContainsKey("before"));
        Assert.False(row.ContainsKey("after"));
        Assert.Equal(mode == "count", row.ContainsKey("count"));
    }

    [Theory]
    [InlineData("{\"query\":\"needle\",\"context_lines\":\"2\"}", "invalid_context_lines")]
    [InlineData("{\"query\":\"needle\",\"context_lines\":2.0}", "invalid_context_lines")]
    [InlineData("{\"query\":\"needle\",\"context_lines\":true}", "invalid_context_lines")]
    [InlineData("{\"query\":\"needle\",\"context_lines\":null}", "invalid_context_lines")]
    [InlineData("{\"query\":\"needle\",\"context_lines\":-1}", "invalid_context_lines")]
    [InlineData("{\"query\":\"needle\",\"context_lines\":11}", "invalid_context_lines")]
    [InlineData("{\"query\":\"needle\",\"output_mode\":null}", "invalid_output_mode")]
    [InlineData("{\"query\":\"needle\",\"output_mode\":1}", "invalid_output_mode")]
    [InlineData("{\"query\":\"needle\",\"output_mode\":true}", "invalid_output_mode")]
    [InlineData("{\"query\":\"needle\",\"output_mode\":\"FILES\"}", "invalid_output_mode")]
    public async Task Mistyped_or_out_of_range_new_fields_are_refused_without_silent_defaults(string json, string error)
    {
        Write("a.cs", "needle");
        var arguments = System.Text.Json.Nodes.JsonNode.Parse(json)!.AsObject();

        var exception = await Assert.ThrowsAsync<ArgumentException>(() => Search(arguments));

        Assert.Equal(error, exception.Message);
    }

    [Fact]
    public async Task A_timed_out_line_marks_content_and_count_scans_incomplete()
    {
        var slow = new string('a', 50) + "!";
        Write("slow.txt", "a\n" + slow + "\naaa");
        Write("zero.txt", "x\n" + slow + "\nzzz");
        static JsonObject RegexArgs() => new() { ["query"] = "(a+)+$", ["is_regex"] = true };

        var contentArgs = RegexArgs();
        contentArgs["context_lines"] = 1;
        var content = await Search(contentArgs);
        Assert.True(content["scan_incomplete"]!.GetValue<bool>());
        Assert.True(content["truncated"]!.GetValue<bool>());
        var matches = content["results"]!.AsArray();
        Assert.Equal(2, matches.Count);
        Assert.Equal([slow], Lines(matches[0]!["after"]));
        Assert.Equal([slow], Lines(matches[1]!["before"]));

        var countArgs = RegexArgs();
        countArgs["output_mode"] = "count";
        var count = await Search(countArgs);
        Assert.True(count["scan_incomplete"]!.GetValue<bool>());
        Assert.True(count["truncated"]!.GetValue<bool>());
        var rows = count["results"]!.AsArray();
        Assert.Equal(["slow.txt", "zero.txt"], rows.Select(row => row!["path"]!.GetValue<string>()).ToArray());
        Assert.Equal([2, 0], rows.Select(row => row!["count"]!.GetValue<int>()).ToArray());
        Assert.All(rows, row => Assert.True(row!["partial"]!.GetValue<bool>()));
    }

    private static string[] Lines(JsonNode? node) =>
        node!.AsArray().Select(item => item!.GetValue<string>()).ToArray();

    private static string[] Paths(JsonObject result) =>
        result["results"]!.AsArray().Select(item => item!["path"]!.GetValue<string>()).ToArray();

    private Task<JsonObject> Search(JsonObject arguments) =>
        new FileSearchAdapter(_root).ExecuteAsync(arguments, CancellationToken.None);

    private void Write(string relative, string content)
    {
        var path = Path.Combine(_root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }
}
