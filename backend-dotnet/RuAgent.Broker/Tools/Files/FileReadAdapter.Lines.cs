using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using RuAgent.Broker.Tools.Paths;

namespace RuAgent.Broker.Tools.Files;

public sealed partial class FileReadAdapter
{
    public const int MaximumLineOutputBytes = 32 * 1024;

    public async ValueTask<JsonObject> ExecuteLinesAsync(JsonObject arguments, CancellationToken ct)
    {
        var path = GetRequiredString(arguments, "path");
        if (path.Length > FileToolLimits.MaxPathLength) throw new ArgumentException("path_too_long");
        var first = LineArgument(arguments, "start_line", 1, 1_000_000);
        var count = LineArgument(arguments, "line_count", 200, 1000);
        var target = _resolver.Resolve(path);
        if (target.IsProtected) throw new UnauthorizedAccessException("protected_path");
        if (target.IsOutsideWorkspace)
            throw FileReadFailureHints.WithHint(new UnauthorizedAccessException("outside_workspace"), FileReadFailureHints.OutsideWorkspace);
        if (!File.Exists(target.CanonicalPath))
        {
            if (Directory.Exists(target.CanonicalPath)) throw new IOException("is_directory");
            throw new FileNotFoundException("file_not_found");
        }
        // Line addressing is for text. Send images, PDFs and documents to read, which
        // extracts them, instead of failing them as undecodable bytes.
        var extension = Path.GetExtension(target.CanonicalPath);
        if (WorkspaceImageProbe.HasImageExtension(target.CanonicalPath)
            || string.Equals(extension, ".pdf", StringComparison.OrdinalIgnoreCase)
            || FileOfficeTextExtractor.IsSupported(extension))
            throw new FileReadDocumentException(
                "read_file_text_only",
                "read_file returns lines of a text file. Call read for this file instead (pages=\"1-10\" selects PDF pages or document parts).");
        // A bounded snapshot avoids returning pages assembled from different file revisions.
        using var stream = _lineReadOpener(target.CanonicalPath);
        HardLinkGuard.RequireFinalPathMatches(stream.SafeFileHandle, target.CanonicalPath);
        using var bytes = new MemoryStream();
        var buffer = new byte[64 * 1024];
        while (true)
        {
            var read = await stream.ReadAsync(buffer, ct).ConfigureAwait(false);
            if (read == 0) break;
            if (bytes.Length + read > FileToolLimits.MaxLineSnapshotBytes) throw new ArgumentException("read_line_scan_limit");
            bytes.Write(buffer, 0, read);
        }
        ct.ThrowIfCancellationRequested();
        string text;
        try { text = StrictUtf8.GetString(bytes.GetBuffer(), 0, (int)bytes.Length); }
        catch (DecoderFallbackException error)
        {
            var head = bytes.GetBuffer().AsSpan(0, (int)Math.Min(bytes.Length, FileReadFailureHints.SniffBytes));
            if (bytes.GetBuffer().AsSpan(0, (int)bytes.Length).Contains((byte)0))
                throw new FileReadDocumentException("binary_file_unsupported", FileReadFailureHints.Binary(head, bytes.Length), error);
            throw FileReadFailureHints.WithHint(new ArgumentException("invalid_utf8", error), FileReadFailureHints.NotUtf8(head));
        }
        var position = 0;
        var line = 1;
        while (line < first && position < text.Length)
        {
            ct.ThrowIfCancellationRequested();
            var end = text.IndexOf('\n', position);
            position = end < 0 ? text.Length : end + 1;
            line++;
        }
        var content = new StringBuilder();
        var output = new JsonObject
        {
            ["path"] = WorkspacePathGuard.ToWorkspaceRelative(_resolver.CanonicalRoot, target.CanonicalPath),
            ["start_line"] = first, ["line_count"] = 0, ["content"] = "",
            ["has_more"] = false, ["next_line"] = null, ["cursor_unit"] = "line_1_based",
            ["sha256"] = FileHashService.ComputeBytesHash(bytes.ToArray()),
        };
        // Serialize the envelope once with an empty page. Each line then only adds
        // its escaped JSON bytes to that fixed size; serializing the whole object per
        // line made the page scan quadratic in the number of returned lines.
        var envelopeJsonBytes = Encoding.UTF8.GetByteCount(output.ToJsonString());
        var contentBudget = MaximumLineOutputBytes - 512 - envelopeJsonBytes;
        var contentJsonBytes = 0;
        var returned = 0;
        while (position < text.Length && returned < count)
        {
            ct.ThrowIfCancellationRequested();
            var end = text.IndexOf('\n', position);
            end = end < 0 ? text.Length : end + 1;
            var segment = text.AsSpan(position, end - position);
            var escapedBytes = Encoding.UTF8.GetByteCount(JsonEncodedText.Encode(segment).Value);
            if (contentJsonBytes + escapedBytes > contentBudget)
            {
                if (returned == 0) throw new ArgumentException("read_line_too_long");
                break;
            }

            content.Append(segment);
            contentJsonBytes += escapedBytes;
            position = end;
            returned++;
        }

        output["content"] = content.ToString();
        output["line_count"] = returned;
        output["has_more"] = position < text.Length;
        if (position < text.Length) output["next_line"] = first + returned;
        // Same contract as the byte pager: an empty page explains itself, and a
        // partial page says where the next one starts.
        if (returned == 0 && text.Length == 0)
        {
            output["notice"] = "the file exists but is empty (0 bytes).";
        }
        else if (returned == 0)
        {
            output["notice"] = $"start_line {first} is past the last line; the file has {line - 1} lines.";
        }
        else if (position < text.Length)
        {
            output["notice"] = $"more lines remain; continue at next_line {first + returned}.";
        }

        return output;
    }

    private static FileStream OpenLineRead(string path)
    {
        try
        {
            return HardLinkGuard.OpenRead(path, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete, 81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
        }
        catch (FileNotFoundException error) { throw new FileNotFoundException("file_not_found", error); }
        catch (DirectoryNotFoundException error) { throw new FileNotFoundException("file_not_found", error); }
    }

    private static int LineArgument(JsonObject arguments, string name, int fallback, int maximum)
    {
        if (!arguments.ContainsKey(name)) return fallback;
        if (arguments[name] is JsonValue value && value.TryGetValue<int>(out var number) && number >= 1 && number <= maximum)
            return number;
        throw new ArgumentException("invalid_" + name);
    }
}
