using RuApp.Models;

namespace RuApp.Services;

/// <summary>The card shows a bounded preview; the panel retains the complete observation.</summary>
internal static class SidePanelSummary
{
    internal const int TaskPreviewLimit = 3;

    internal static IReadOnlyList<AgentTaskRow> PreviewTasks(IReadOnlyList<AgentTaskRow> rows) =>
        rows.OrderByDescending(row => row.State == "running").Take(TaskPreviewLimit).ToArray();

    /// <summary>
    /// The Changes header: the session's true file count, and how many of those files
    /// are on screen when the row cap or the scratch filter holds some back.
    /// </summary>
    internal static string ChangesLabel(int visibleFiles, int totalFiles)
    {
        if (totalFiles <= 0) return "No file changes";
        if (visibleFiles >= totalFiles) return totalFiles == 1 ? "1 file changed" : $"{totalFiles} files changed";
        if (totalFiles == 1 && visibleFiles <= 0) return "1 file hidden";
        return $"Showing {visibleFiles} of {totalFiles} files";
    }
}
