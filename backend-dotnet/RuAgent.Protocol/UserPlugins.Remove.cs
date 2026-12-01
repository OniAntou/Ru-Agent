namespace RuAgent.Protocol;

/// <summary>
/// Removing a plugin (ADR 0044): the user deletes one plugin folder from <c>~/.ru/plugins</c> or
/// <c>%LOCALAPPDATA%\Ru\plugins</c>, through the Host. Only the user reaches this; the agent cannot
/// write the plugin roots. The plugin is switched off and its approval withdrawn first, so its
/// hooks and MCP servers stop before any file goes, and a plugin later added again with the same id
/// starts off and unapproved.
/// </summary>
public static partial class UserPlugins
{
    /// <summary>
    /// Deletes the plugin's folder and forgets its enabled and approved state. Refuses a folder or
    /// root that is a link, and a folder that holds one, rather than following it; a plugin that is
    /// not installed is reported as <c>plugin_not_found</c>.
    /// </summary>
    public static void Remove(string id, string? localApplicationDataRoot = null, string? userProfileRoot = null)
    {
        if (!IsValidId(id)) throw new ArgumentException("invalid_plugin_id", nameof(id));
        var targets = new List<DirectoryInfo>();
        foreach (var root in new[] { LocalRoot(userProfileRoot), ManagedRoot(localApplicationDataRoot) })
        {
            var rootInfo = new DirectoryInfo(root);
            if (!rootInfo.Exists) continue;
            if (IsLink(rootInfo)) throw new IOException("plugin_root_is_link");
            var folder = new DirectoryInfo(Path.Combine(root, id));
            if (!folder.Exists) continue;
            // Check everything before deleting anything: a link inside means nothing is removed.
            if (IsLink(folder) || folder.EnumerateFileSystemInfos("*", new EnumerationOptions
                {
                    RecurseSubdirectories = true,
                    AttributesToSkip = 0,
                    IgnoreInaccessible = false,
                }).Any(IsLink))
                throw new IOException("plugin_remove_unsafe");
            targets.Add(folder);
        }

        if (targets.Count == 0) throw new IOException("plugin_not_found");

        // Stop its commands first; if a delete then fails the plugin is off, not half-running.
        SetEnabled(id, false, localApplicationDataRoot);
        SetApproval(id, null, localApplicationDataRoot);
        foreach (var folder in targets) folder.Delete(recursive: true);
    }
}
