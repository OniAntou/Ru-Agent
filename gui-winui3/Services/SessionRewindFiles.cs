using System.Text.Json;

namespace RuApp.Services;

/// <summary>One file in a rewind preview or result (ADR 0059).</summary>
internal sealed record RewindFileItem(string? Path, string Action, string Status, string? Code);

/// <summary>
/// The file side of a rewind as the Host reports it: what a preview would restore, or what a
/// rewind restored and left alone. Pure, so the dialog and status text are testable.
/// </summary>
internal sealed record RewindFileReport(
    IReadOnlyList<RewindFileItem> Files,
    int OutsideWorkspaceCount,
    bool Incomplete,
    bool RunActive)
{
    internal const int MaxPreviewLines = 8;

    /// <summary>At least one file would be restored.</summary>
    internal bool CanRestore => Files.Any(file => file.Status == "ready");

    /// <summary>The rewind touches files, so the user chooses between chat only and chat and files.</summary>
    internal bool NeedsChoice => Files.Count > 0 || OutsideWorkspaceCount > 0 || Incomplete;

    internal static RewindFileReport? Parse(JsonElement report)
    {
        if (report.ValueKind != JsonValueKind.Object) return null;
        var files = new List<RewindFileItem>();
        if (report.TryGetProperty("files", out var list) && list.ValueKind == JsonValueKind.Array)
        {
            foreach (var file in list.EnumerateArray())
            {
                if (file.ValueKind != JsonValueKind.Object) continue;
                files.Add(new RewindFileItem(
                    String(file, "path"),
                    String(file, "action") ?? "restore",
                    String(file, "status") ?? "skipped",
                    String(file, "code")));
            }
        }

        return new RewindFileReport(
            files,
            report.TryGetProperty("outside_workspace_count", out var outside) && outside.TryGetInt32(out var count) ? Math.Max(0, count) : 0,
            report.TryGetProperty("incomplete", out var incomplete) && incomplete.ValueKind == JsonValueKind.True,
            report.TryGetProperty("run_active", out var active) && active.ValueKind == JsonValueKind.True);
    }

    /// <summary>The dialog's file list: one line per file, capped, then the notes.</summary>
    internal IReadOnlyList<string> PreviewLines()
    {
        var lines = Files.Take(MaxPreviewLines).Select(PreviewLine).ToList();
        if (Files.Count > MaxPreviewLines) lines.Add($"…and {Files.Count - MaxPreviewLines} more");
        if (OutsideWorkspaceCount > 0)
            lines.Add($"{OutsideWorkspaceCount} {Plural(OutsideWorkspaceCount, "file")} outside the workspace can't be restored.");
        if (Incomplete) lines.Add("Some changes from these turns weren't recorded and can't be restored.");
        return lines;
    }

    /// <summary>The status line after a rewind that restored files, or null when nothing needs saying.</summary>
    internal string? ResultSummary()
    {
        var restored = Files.Count(file => file.Status == "restored");
        var skipped = Files.Where(file => file.Status == "skipped").ToArray();
        if (skipped.Length == 0 && OutsideWorkspaceCount == 0 && !Incomplete)
            return restored == 0 ? null : $"Rewound. {restored} {Plural(restored, "file")} restored.";
        var parts = new List<string> { $"Rewound. {restored} {Plural(restored, "file")} restored" };
        if (skipped.Length > 0)
        {
            var first = skipped[0];
            parts.Add($"{skipped.Length} left unchanged ({first.Path ?? "a file"}: {Reason(first.Code)}"
                + (skipped.Length > 1 ? ", …)" : ")"));
        }

        if (OutsideWorkspaceCount > 0) parts.Add($"{OutsideWorkspaceCount} outside the workspace not restored");
        if (Incomplete) parts.Add("some changes weren't recorded");
        return string.Join("; ", parts) + ".";
    }

    private static string PreviewLine(RewindFileItem file)
    {
        var path = file.Path ?? "(unknown file)";
        return file.Status switch
        {
            "ready" => file.Action switch
            {
                "delete" => $"{path} — will be deleted (the agent created it)",
                "recreate" => $"{path} — will be restored (the agent deleted it)",
                _ => $"{path} — will be restored",
            },
            "already_restored" => $"{path} — already back to its earlier content",
            _ => $"{path} — left unchanged: {Reason(file.Code)}",
        };
    }

    internal static string Reason(string? code) => code switch
    {
        "changed_since_agent" or "changed_outside_agent" => "changed outside the agent since",
        "checkpoint_expired" => "its saved copy has expired",
        "checkpoint_unavailable" => "it was too large to save",
        "protected_path" => "it is a protected path",
        "outside_workspace" => "it is outside the workspace",
        "workspace_unavailable" => "the workspace is unavailable",
        "file_too_large" => "it is too large",
        _ => "it could not be restored",
    };

    private static string Plural(int count, string noun) => count == 1 ? noun : noun + "s";

    private static string? String(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
