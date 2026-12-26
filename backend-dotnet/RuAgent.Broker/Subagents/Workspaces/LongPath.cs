namespace RuAgent.Broker.Subagents.Workspaces;

/// <summary>
/// A subagent worktree lives below Ru's own state directory
/// (<c>%LOCALAPPDATA%\Ru\subagent-workspaces\snapshot_&lt;32&gt;\agent_&lt;32&gt;</c>),
/// so even a short workspace path can push a deep repository file past the
/// Windows MAX_PATH limit. Some file APIs (notably <c>File.Copy</c>) still
/// enforce that limit without an extended-length prefix, even when
/// LongPathsEnabled is set. Only IO calls use the prefix; policy and containment
/// checks keep the ordinary canonical path.
/// </summary>
internal static class LongPath
{
    private const string ExtendedPrefix = @"\\?\";
    private const string ExtendedUncPrefix = @"\\?\UNC\";

    public static string ForFileIo(string path)
    {
        if (!OperatingSystem.IsWindows() || !Path.IsPathFullyQualified(path))
        {
            return path;
        }

        // Win32 extended-length paths accept only backslash separators.
        path = path.Replace(Path.AltDirectorySeparatorChar, Path.DirectorySeparatorChar);
        if (path.StartsWith(ExtendedPrefix, StringComparison.Ordinal))
        {
            return path;
        }

        return path.StartsWith(@"\\", StringComparison.Ordinal)
            ? ExtendedUncPrefix + path[2..]
            : ExtendedPrefix + path;
    }
}
