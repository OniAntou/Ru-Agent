namespace RuApp.Services;

/// <summary>One folder offered by the composer's workspace chip.</summary>
public sealed record WorkspaceChoice(string Key, string Label, string Path, bool IsCurrent);

/// <summary>
/// Pure presentation rules for the composer's workspace chip: what it says, when it can
/// change the folder, and which folders its menu offers.
/// </summary>
public static class WorkspaceChoicePresenter
{
    public const string EmptyLabel = "No workspace";

    /// <summary>True when the chat has no project folder: none chosen, or a Ru-owned scratch folder.</summary>
    public static bool HasNoWorkspace(string? workspace, bool isScratch) =>
        isScratch || ChatHeaderPresentation.WorkspaceName(workspace).Length == 0;

    /// <summary>The folder's own name; a scratch or missing folder reads as "No workspace".</summary>
    public static string ChipLabel(string? workspace, bool isScratch) =>
        HasNoWorkspace(workspace, isScratch) ? EmptyLabel : ChatHeaderPresentation.WorkspaceName(workspace);

    /// <summary>A session keeps its folder once it has messages or a live run.</summary>
    public static bool CanChange(bool hasMessages, bool isRunning) => !hasMessages && !isRunning;

    /// <summary>
    /// Sidebar workspaces that have a folder, in sidebar order, once each. The app root is
    /// the Recents default, not a project, so it is not offered.
    /// </summary>
    public static IReadOnlyList<WorkspaceChoice> Build(
        IReadOnlyList<WorkspaceGroup> groups, string? appRoot, string? currentPath, bool currentIsScratch)
    {
        var current = currentIsScratch ? null : Normalize(currentPath);
        var root = Normalize(appRoot);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var choices = new List<WorkspaceChoice>();
        foreach (var group in groups)
        {
            var path = Normalize(group.Path);
            if (path is null || string.Equals(path, root, StringComparison.OrdinalIgnoreCase)) continue;
            if (!seen.Add(path)) continue;
            choices.Add(new WorkspaceChoice(
                group.Key,
                group.Label,
                group.Path!,
                current is not null && string.Equals(path, current, StringComparison.OrdinalIgnoreCase)));
        }

        return choices;
    }

    private static string? Normalize(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        var trimmed = path.Trim().TrimEnd('\\', '/');
        return trimmed.Length == 0 ? path.Trim() : trimmed;
    }
}
