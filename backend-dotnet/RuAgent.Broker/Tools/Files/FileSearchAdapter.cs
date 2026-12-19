using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using RuAgent.Broker.Tools.Paths;

namespace RuAgent.Broker.Tools.Files;

public sealed class FileSearchAdapter
{
    public const int MaxSearchConcurrency = 8;
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
    private readonly string _workspaceRoot;
    private readonly CanonicalPathResolver _resolver;
    private readonly int _maxSearchConcurrency;

    public FileSearchAdapter(string workspaceRoot, int maxSearchConcurrency = 4, bool allowProtectedPaths = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(workspaceRoot);
        _workspaceRoot = Path.GetFullPath(workspaceRoot);
        _resolver = new CanonicalPathResolver(_workspaceRoot, allowProtectedPaths);
        _maxSearchConcurrency = Math.Clamp(maxSearchConcurrency, 1, MaxSearchConcurrency);
    }

    private static readonly HashSet<string> AlwaysGeneratedDirectories =
        new(["node_modules", "__pycache__", ".git"], StringComparer.OrdinalIgnoreCase);
    private static readonly string[] ProjectFilePatterns = ["*.csproj", "*.fsproj", "*.vbproj", "package.json"];

    /// <summary>
    /// Skips VCS and dependency/build-output directories during recursive traversal.
    /// `bin`/`obj` are pruned only beside a project file so a source folder of that
    /// name is still searched; naming such a directory as the search path searches it.
    /// </summary>
    private static bool IsGeneratedDirectory(string parent, string directory, Dictionary<string, bool> projectDirectories)
    {
        var name = Path.GetFileName(directory);
        if (AlwaysGeneratedDirectories.Contains(name)) return true;
        if (!name.Equals("bin", StringComparison.OrdinalIgnoreCase) && !name.Equals("obj", StringComparison.OrdinalIgnoreCase)) return false;
        if (projectDirectories.TryGetValue(parent, out var hasProject)) return hasProject;
        try { hasProject = ProjectFilePatterns.Any(pattern => Directory.EnumerateFiles(parent, pattern).Any()); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { hasProject = false; }
        projectDirectories[parent] = hasProject;
        return hasProject;
    }

    public Task<JsonObject> ExecuteAsync(JsonObject arguments, CancellationToken cancellationToken) =>
        ExecuteConcurrentAsync(arguments, cancellationToken);

    private async Task<JsonObject> ExecuteConcurrentAsync(JsonObject arguments, CancellationToken cancellationToken)
    {
        using var bulkRead = ProtectedPathCatalog.BeginBulkReadScope();
        ArgumentNullException.ThrowIfNull(arguments);
        var basePath = GetOptionalString(arguments, "path") ?? ".";
        var query = GetRequiredString(arguments, "query");
        if (query.Length == 0 || query.Length > FileToolLimits.MaxQueryLength || query.Contains('\0')) throw new ArgumentException("invalid_query");
        var fileGlob = GetOptionalString(arguments, "file_glob");
        if (fileGlob is not null && fileGlob.Length > FileToolLimits.MaxPatternLength) throw new ArgumentException("pattern_too_long");
        var caseSensitive = arguments["case_sensitive"] is JsonValue cs && cs.TryGetValue<bool>(out var csValue) && csValue;
        var isRegex = arguments["is_regex"] is JsonValue re && re.TryGetValue<bool>(out var reValue) && reValue;
        Regex? queryRegex = null;
        if (isRegex)
        {
            try { queryRegex = new Regex(query, (caseSensitive ? RegexOptions.None : RegexOptions.IgnoreCase) | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(200)); }
            catch (ArgumentException) { throw new ArgumentException("invalid_regex"); }
        }
        var maxResults = arguments["max_results"] is JsonValue max && max.TryGetValue<int>(out var maxValue) ? maxValue : FileToolLimits.DefaultMaxResults;
        if (maxResults < 1 || maxResults > FileToolLimits.MaxResults) throw new ArgumentException("invalid_max_results");
        var offset = arguments["offset"] is JsonValue off && off.TryGetValue<int>(out var offValue) ? offValue : 0;
        if (offset < 0 || offset > FileToolLimits.MaxOffset) throw new ArgumentException("invalid_offset");
        var mode = ReadOutputMode(arguments);
        var contextLines = ReadContextLines(arguments);
        // Context belongs to a line result; a file or count result has no line to surround.
        if (contextLines > 0 && mode != SearchOutputMode.Content) throw new ArgumentException("context_requires_content_mode");
        // One extra match distinguishes a full final page from a known next page.
        // Nonzero offsets are skipped in-order below, without retaining their JSON.
        var collectLimit = maxResults + 1;
        var fileGlobRegex = fileGlob is null ? null : new FileGlobPattern(fileGlob);
        var baseResolved = ResolveChecked(basePath);
        var stopwatch = Stopwatch.StartNew();
        var candidates = new List<(string Path, string Relative)>();
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var traversalCapped = false;
        var excludedBySize = 0;
        if (!Directory.Exists(baseResolved.CanonicalPath))
        {
            // A file path searches just that file through the same guards
            // (protected/outside already rejected above; hard-link and size
            // below). Anything else is still not_a_directory.
            if (!File.Exists(baseResolved.CanonicalPath))
            {
                throw new IOException("not_a_directory");
            }

            var relative = WorkspacePathGuard.ToWorkspaceRelative(_resolver.CanonicalRoot, baseResolved.CanonicalPath);
            if (fileGlobRegex is null
                || fileGlobRegex.IsMatch(relative))
            {
                try
                {
                    HardLinkGuard.RequireSingleLink(baseResolved.CanonicalPath);
                    var info = new FileInfo(baseResolved.CanonicalPath);
                    if (info.Exists && info.Length > FileToolLimits.MaxSearchFileSize) excludedBySize++;
                    if (info.Exists && info.Length <= FileToolLimits.MaxSearchFileSize)
                    {
                        candidates.Add((baseResolved.CanonicalPath, relative));
                    }
                }
                catch
                {
                    // Guarded file: search nothing rather than fail the call.
                }
            }
        }
        else
        {
        var stack = new Stack<string>([baseResolved.CanonicalPath]);
        var projectDirectories = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        while (stack.Count > 0 && candidates.Count < FileToolLimits.MaxEntries * 32)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (stopwatch.ElapsedMilliseconds > FileToolLimits.MaxTimeMs) { traversalCapped = true; break; }
            var current = stack.Pop();
            if (!visited.Add(current)) continue;
            if (visited.Count > FileToolLimits.MaxEntries * 16) { traversalCapped = true; break; }
            IEnumerable<FileSystemInfo> entries;
            try { entries = new DirectoryInfo(current).EnumerateFileSystemInfos(); }
            catch (UnauthorizedAccessException) { continue; }
            catch (IOException) { continue; }
            foreach (var item in entries)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (stopwatch.ElapsedMilliseconds > FileToolLimits.MaxTimeMs) { traversalCapped = true; break; }
                // Enumeration already carries attributes, so a plain file that cannot
                // match the glob is dropped before the per-entry path resolution
                // (handle open + final-path lookup), which dominates build-output trees.
                if (fileGlobRegex is not null
                    && (item.Attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) == 0
                    && !fileGlobRegex.IsMatch(WorkspacePathGuard.ToWorkspaceRelative(_resolver.CanonicalRoot, item.FullName)))
                    continue;
                var entry = item.FullName;
                ResolvedPath resolved;
                try { resolved = _resolver.Resolve(entry); } catch { continue; }
                if (resolved.IsProtected || resolved.IsOutsideWorkspace) continue;
                if (Directory.Exists(resolved.CanonicalPath))
                {
                    if (!IsGeneratedDirectory(current, resolved.CanonicalPath, projectDirectories)) stack.Push(resolved.CanonicalPath);
                    continue;
                }
                var relative = WorkspacePathGuard.ToWorkspaceRelative(_resolver.CanonicalRoot, resolved.CanonicalPath);
                if (fileGlobRegex is not null && !fileGlobRegex.IsMatch(relative)) continue;
                try
                {
                    HardLinkGuard.RequireSingleLink(resolved.CanonicalPath);
                    var info = new FileInfo(resolved.CanonicalPath);
                    if (!info.Exists) continue;
                    if (info.Length > FileToolLimits.MaxSearchFileSize) { excludedBySize++; continue; }
                }
                catch { continue; }
                candidates.Add((resolved.CanonicalPath, relative));
                if (candidates.Count >= FileToolLimits.MaxEntries * 32) { traversalCapped = true; break; }
            }
        }
        }

        // Nonzero offsets scan candidates sequentially so skipped matches never
        // become retained JSON and parallel files cannot multiply page allocation.
        candidates.Sort((left, right) => StringComparer.Ordinal.Compare(left.Relative, right.Relative));
        var scannedFiles = 0;
        var skippedFiles = 0;
        var searchIncomplete = false;
        var results = new List<JsonObject>();
        var skippedForOffset = 0;
        if (offset > 0)
        {
            var remainingSkip = offset;
            foreach (var candidate in candidates)
            {
                if (results.Count >= collectLimit) break;
                cancellationToken.ThrowIfCancellationRequested();
                if (stopwatch.ElapsedMilliseconds > FileToolLimits.MaxTimeMs) { traversalCapped = true; break; }
                var outcome = await SearchCandidateAsync(candidate.Path, candidate.Relative, query,
                    queryRegex, caseSensitive, mode, contextLines, collectLimit - results.Count, remainingSkip, stopwatch, cancellationToken).ConfigureAwait(false);
                scannedFiles++;
                if (outcome.Skipped) skippedFiles++;
                searchIncomplete |= outcome.Incomplete;
                remainingSkip -= outcome.SkippedMatches;
                results.AddRange(outcome.Matches);
            }
            skippedForOffset = offset - remainingSkip;
        }
        else
        {
            // Keep the common first-page path parallel while bounding each batch
            // to the page and one lookahead, independent of the offset ceiling.
            for (var index = 0; index < candidates.Count && results.Count < collectLimit; index += _maxSearchConcurrency)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (stopwatch.ElapsedMilliseconds > FileToolLimits.MaxTimeMs) { traversalCapped = true; break; }
                var batchSize = Math.Min(_maxSearchConcurrency, candidates.Count - index);
                var batch = new Task<FileSearchOutcome>[batchSize];
                for (var batchIndex = 0; batchIndex < batchSize; batchIndex++)
                {
                    var candidate = candidates[index + batchIndex];
                    batch[batchIndex] = SearchCandidateAsync(candidate.Path, candidate.Relative, query,
                        queryRegex, caseSensitive, mode, contextLines, collectLimit, 0, stopwatch, cancellationToken);
                }
                var completed = await Task.WhenAll(batch).ConfigureAwait(false);
                scannedFiles += completed.Length;
                foreach (var outcome in completed)
                {
                    if (outcome.Skipped) skippedFiles++;
                    searchIncomplete |= outcome.Incomplete;
                    results.AddRange(outcome.Matches.Take(collectLimit - results.Count));
                }
            }
        }

        var final = results.Take(maxResults).ToList();
        var hasMore = results.Count > maxResults;
        if (contextLines > 0 && TrimToContextBudget(final)) hasMore = true;
        var incomplete = traversalCapped || searchIncomplete || excludedBySize > 0;
        int? nextOffset = hasMore && offset + final.Count <= FileToolLimits.MaxOffset ? offset + final.Count : null;
        stopwatch.Stop();
        var output = new JsonObject
        {
            ["results"] = new JsonArray(final.Select(result => (JsonNode)result).ToArray()),
            ["count"] = final.Count,
            ["output_mode"] = ModeName(mode),
            ["truncated"] = incomplete || hasMore,
            ["offset"] = offset,
            ["next_offset"] = nextOffset,
            ["scan_incomplete"] = incomplete,
            ["discovered_files"] = candidates.Count,
            ["scanned_files"] = scannedFiles,
            ["scanned_directories"] = visited.Count,
            ["skipped"] = skippedFiles + excludedBySize,
            ["excluded_by_size"] = excludedBySize,
            ["duration_ms"] = (int)stopwatch.ElapsedMilliseconds,
        };
        // An empty complete scan explains itself. A partial scan must not claim
        // there were no matches: scan_incomplete/excluded_by_size describe it.
        // A later page or skipped files also mean "no matches" would overclaim.
        if (final.Count == 0 && !incomplete)
        {
            output["notice"] = skippedForOffset > 0
                ? skippedFiles > 0
                    ? "no matches were found on this page; some files were skipped."
                    : "no matches were found at this offset."
                : skippedFiles > 0
                    ? "no matches were found in the searched files; some files were skipped."
                    : "no matches were found for the query.";
        }

        return output;
    }

    private async Task<FileSearchOutcome> SearchCandidateAsync(string path, string relative, string query, Regex? queryRegex, bool caseSensitive, SearchOutputMode mode, int contextLines, int collectLimit, int skipMatches, Stopwatch budget, CancellationToken cancellationToken)
    {
        try
        {
            HardLinkGuard.RequireSingleLink(path);
            var text = await Task.Run(() =>
            {
                using var stream = HardLinkGuard.OpenRead(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096, FileOptions.SequentialScan);
                HardLinkGuard.RequireFinalPathMatches(stream.SafeFileHandle, path);
                return ReadSearchText(stream, FileToolLimits.MaxSearchFileSize, 8000, cancellationToken);
            }, cancellationToken).ConfigureAwait(false);
            if (text is null) return FileSearchOutcome.SkippedFile;
            var matches = new List<JsonObject>();
            using var reader = new StringReader(text);
            string? line;
            var lineNumber = 0;
            var incomplete = false;
            var skippedMatches = 0;
            var matchingLines = 0;
            // Context is kept streaming: the last context_lines lines wait in a ring for the
            // next match, and a match stays open until its following lines have been read.
            var before = contextLines > 0 ? new Queue<string>(contextLines) : null;
            var awaitingAfter = new List<(JsonArray After, int Remaining)>();
            var collecting = true;
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                // Once the lookahead match and its trailing context are read, stop
                // without reading another line; a page that already has its results
                // must not become incomplete because the clock ran out afterwards.
                if (!collecting && awaitingAfter.Count == 0) break;
                line = reader.ReadLine();
                if (line is null) break;
                // Check the budget only for a real remaining line, so reaching EOF at
                // the limit still reports a complete scan.
                if (budget.ElapsedMilliseconds > FileToolLimits.MaxTimeMs) { incomplete = true; break; }
                lineNumber++;
                for (var open = awaitingAfter.Count - 1; open >= 0; open--)
                {
                    var (after, remaining) = awaitingAfter[open];
                    after.Add(ContextText(line));
                    if (remaining == 1) awaitingAfter.RemoveAt(open);
                    else awaitingAfter[open] = (after, remaining - 1);
                }
                if (!collecting) continue;

                Match? match = null;
                if (queryRegex is not null)
                {
                    try
                    {
                        match = queryRegex.Match(line);
                    }
                    catch (RegexMatchTimeoutException)
                    {
                        // Catastrophic backtracking on one line must not fail the
                        // whole search, but the caller must know the scan is incomplete.
                        incomplete = true;
                        RememberBefore(before, contextLines, line);
                        continue;
                    }
                }

                var index = queryRegex is null ? line.IndexOf(query, caseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase) : (match!.Success ? match.Index : -1);
                if (index >= 0 && mode != SearchOutputMode.Content)
                {
                    matchingLines++;
                    // A file result is decided by its first matching line; a count reads the whole file.
                    if (mode == SearchOutputMode.Files) break;
                    continue;
                }
                if (index >= 0)
                {
                    if (skippedMatches < skipMatches)
                    {
                        skippedMatches++;
                        RememberBefore(before, contextLines, line);
                        continue;
                    }
                    var previewStart = line.Length > 512 ? Math.Max(0, index - 128) : 0;
                    // Do not begin a preview or end a context line inside a surrogate pair.
                    if (previewStart > 0 && char.IsLowSurrogate(line[previewStart])) previewStart--;
                    var preview = TextWindow(line, previewStart, 512);
                    var result = new JsonObject { ["path"] = relative, ["line"] = lineNumber, ["column"] = index + 1,
                        ["preview_column"] = previewStart + 1, ["preview"] = preview, ["line_text"] = preview };
                    if (before is not null)
                    {
                        var after = new JsonArray();
                        result["before"] = new JsonArray(before.Select(item => (JsonNode)item).ToArray());
                        result["after"] = after;
                        awaitingAfter.Add((after, contextLines));
                    }
                    matches.Add(result);
                    if (matches.Count == collectLimit) collecting = false;
                }
                RememberBefore(before, contextLines, line);
            }

            if (mode != SearchOutputMode.Content)
            {
                if (matchingLines > 0)
                {
                    // Files and counts page by file: an earlier page's files are skipped whole.
                    if (skipMatches > 0) return new FileSearchOutcome(Array.Empty<JsonObject>(), false, incomplete, 1);
                    var entry = new JsonObject { ["path"] = relative };
                    if (mode == SearchOutputMode.Count)
                    {
                        entry["count"] = matchingLines;
                        if (incomplete) entry["partial"] = true;
                    }
                    matches.Add(entry);
                }
                else if (mode == SearchOutputMode.Count && incomplete && skipMatches == 0)
                {
                    // The scan was cut short before any matching line was counted; keep
                    // the file visible as a lower bound instead of silently omitting it.
                    matches.Add(new JsonObject { ["path"] = relative, ["count"] = 0, ["partial"] = true });
                }
            }
            return new FileSearchOutcome(matches, false, incomplete, skippedMatches);
        }
        catch (OperationCanceledException) { throw; }
        catch (UnauthorizedAccessException) { return FileSearchOutcome.SkippedFile; }
        catch (IOException) { return FileSearchOutcome.SkippedFile; }
        catch (ArgumentException) { return FileSearchOutcome.SkippedFile; }
    }

    private enum SearchOutputMode { Content, Files, Count }

    private static SearchOutputMode ReadOutputMode(JsonObject arguments)
    {
        if (!arguments.TryGetPropertyValue("output_mode", out var node)) return SearchOutputMode.Content;
        if (node is not JsonValue raw || !raw.TryGetValue<string>(out var value)) throw new ArgumentException("invalid_output_mode");
        return value switch
        {
            "content" => SearchOutputMode.Content,
            "files" => SearchOutputMode.Files,
            "count" => SearchOutputMode.Count,
            _ => throw new ArgumentException("invalid_output_mode"),
        };
    }

    private static int ReadContextLines(JsonObject arguments)
    {
        if (!arguments.TryGetPropertyValue("context_lines", out var node)) return 0;
        if (node is not JsonValue raw || !raw.TryGetValue<int>(out var lines)
            || lines < 0 || lines > FileToolLimits.MaxContextLines) throw new ArgumentException("invalid_context_lines");
        return lines;
    }

    private static string ModeName(SearchOutputMode mode) => mode switch
    {
        SearchOutputMode.Content => "content",
        SearchOutputMode.Files => "files",
        SearchOutputMode.Count => "count",
        _ => throw new ArgumentOutOfRangeException(nameof(mode)),
    };

    // Context lines can make a full page larger than the tool output cap, which would
    // fail the whole call; a shorter page with a cursor keeps every match reachable.
    private static bool TrimToContextBudget(List<JsonObject> page)
    {
        var bytes = 0;
        for (var index = 0; index < page.Count; index++)
        {
            bytes += Encoding.UTF8.GetByteCount(page[index].ToJsonString());
            if (bytes <= FileToolLimits.MaxContextPageBytes || index == 0) continue;
            page.RemoveRange(index, page.Count - index);
            return true;
        }
        return false;
    }

    private static string ContextText(string line) => TextWindow(line, 0, 512);

    // Bounds count UTF-16 code units, but a cut never splits a surrogate pair.
    private static string TextWindow(string line, int start, int maxLength)
    {
        var length = Math.Min(maxLength, line.Length - start);
        if (length > 0 && start + length < line.Length
            && char.IsHighSurrogate(line[start + length - 1]) && char.IsLowSurrogate(line[start + length]))
            length--;
        return line.Substring(start, length);
    }

    private static void RememberBefore(Queue<string>? before, int contextLines, string line)
    {
        if (before is null) return;
        if (before.Count == contextLines) before.Dequeue();
        before.Enqueue(ContextText(line));
    }

    private sealed record FileSearchOutcome(IReadOnlyList<JsonObject> Matches, bool Skipped, bool Incomplete = false, int SkippedMatches = 0)
    {
        public static FileSearchOutcome SkippedFile => new(Array.Empty<JsonObject>(), true);
    }

    private ResolvedPath ResolveChecked(string input)
    {
        try
        {
            var resolved = _resolver.Resolve(input);
            if (resolved.IsProtected)
            {
                throw new UnauthorizedAccessException("protected_path");
            }

            if (resolved.IsOutsideWorkspace)
            {
                throw new UnauthorizedAccessException("outside_workspace");
            }

            return resolved;
        }
        catch (ArgumentException ex)
        {
            throw new ArgumentException("invalid_path", ex);
        }
    }

    internal static string? ReadSearchText(Stream stream, int maximumBytes, int binaryProbeBytes, CancellationToken cancellationToken)
    {
        if (maximumBytes < 1) throw new ArgumentOutOfRangeException(nameof(maximumBytes));
        if (binaryProbeBytes < 0) throw new ArgumentOutOfRangeException(nameof(binaryProbeBytes));
        // Probe for binary (zero byte) while retaining prefix
        var probeLength = Math.Min(binaryProbeBytes, maximumBytes);
        using var output = new MemoryStream(Math.Min(maximumBytes, 81920));
        var buffer = new byte[Math.Min(maximumBytes, 81920)];
        var totalRead = 0;
        var probeChecked = 0;

        while (totalRead < maximumBytes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var toRead = Math.Min(buffer.Length, maximumBytes - totalRead);
            if (toRead == 0) break;
            var read = stream.Read(buffer, 0, toRead);
            if (read == 0) break;

            // Check binary within probe window
            var checkUpTo = Math.Min(read, Math.Max(0, probeLength - probeChecked));
            for (int i = 0; i < checkUpTo; i++)
            {
                if (buffer[i] == 0) return null;
            }
            probeChecked += read;

            if (output.Length > maximumBytes - read)
            {
                throw new ArgumentException("file_too_large");
            }
            output.Write(buffer, 0, read);
            totalRead += read;

            // If we have already read beyond probe and the stream still has more, continue; the loop will detect overflow on next iteration
            // Also check if stream has more data beyond maximumBytes by attempting one more byte
            if (totalRead >= maximumBytes)
            {
                // Peek one more byte to detect file_too_large due to concurrent growth
                var peek = stream.ReadByte();
                if (peek != -1)
                {
                    throw new ArgumentException("file_too_large");
                }
                break;
            }
        }

        // If totalRead == 0, empty file -> return empty string (not binary)
        try
        {
            var bytes = output.GetBuffer().AsSpan(0, checked((int)output.Length));
            // A UTF-8 signature is encoding metadata, not a column on line one.
            if (bytes.StartsWith("\uFEFF"u8)) bytes = bytes[3..];
            return StrictUtf8.GetString(bytes);
        }
        catch (DecoderFallbackException ex)
        {
            throw new ArgumentException("invalid_utf8", ex);
        }
    }

    private static string GetRequiredString(JsonObject obj, string key)
    {
        if (obj[key] is JsonValue v && v.TryGetValue<string>(out var s) && !string.IsNullOrWhiteSpace(s))
        {
            return s;
        }

        throw new ArgumentException($"missing_{key}");
    }

    private static string? GetOptionalString(JsonObject obj, string key) =>
        obj[key] is JsonValue v && v.TryGetValue<string>(out var s) && !string.IsNullOrWhiteSpace(s) ? s : null;
}
