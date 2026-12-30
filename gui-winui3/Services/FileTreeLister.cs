using RuApp.Models;

namespace RuApp.Services;

/// <summary>One directory level's listing and whether the cap cut it short.</summary>
public sealed record FileTreeListing(IReadOnlyList<FileTreeRow> Rows, bool Truncated, bool InstallationFilesHidden = false);

/// <summary>
/// Lists one directory level for the side panel's Files tab: folders first,
/// then files, ordinal case-insensitive, bounded per directory.
///
/// Three name groups are kept apart on purpose. Sensitive names (keys, credentials,
/// environment files) stay out of the tree and are refused by the preview. Generated
/// or noisy folders (.git, node_modules, build output) stay out of the default tree
/// but remain previewable through Markdown links, presented files and Changes rows,
/// and can be shown in the tree on request. Everything else — including
/// <c>packages</c>, which is source in a JavaScript monorepo — is ordinary content.
/// </summary>
public static class FileTreeLister
{
    /// <summary>Entries listed per directory by default; a cut directory reports truncation.</summary>
    public const int MaxEntriesPerDirectory = 1024;

    /// <summary>Credentials, keys and environment folders: hidden from the tree and refused by the preview.</summary>
    private static readonly HashSet<string> SensitiveDirectoryNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ".ssh", "secrets", "credentials",
    };

    /// <summary>Key, credential and environment files: hidden from the tree and refused by the preview.</summary>
    private static readonly HashSet<string> SensitiveFileNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ".env", ".env.local", ".npmrc", ".netrc", "id_rsa", "id_ed25519", "credentials", "secrets",
    };

    /// <summary>Build output, caches and tool folders: hidden from the default tree, previewable.</summary>
    private static readonly HashSet<string> GeneratedDirectoryNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git", ".ru", ".venv", "venv", "node_modules", "bin", "obj", "artifacts",
        "target", "dist", "build", "coverage", ".cache",
    };

    /// <summary>True for a directory or file whose name holds secrets: hidden and refused by the preview.</summary>
    public static bool IsSensitive(string name, bool isDirectory) =>
        isDirectory ? SensitiveDirectoryNames.Contains(name) : SensitiveFileNames.Contains(name);

    /// <summary>True for a generated or noisy folder: hidden from the default tree, still previewable.</summary>
    public static bool IsGenerated(string name, bool isDirectory) =>
        isDirectory && GeneratedDirectoryNames.Contains(name);

    /// <summary>True when the default tree listing leaves the entry out: sensitive names plus generated folders.</summary>
    public static bool IsSkipped(string name, bool isDirectory) =>
        IsSensitive(name, isDirectory) || IsGenerated(name, isDirectory);

    /// <param name="includeGenerated">Show generated folders such as node_modules and dist in the listing.</param>
    public static FileTreeListing List(string directoryPath, int depth, int maxEntries = MaxEntriesPerDirectory, bool includeGenerated = false)
    {
        directoryPath = Path.GetFullPath(directoryPath);
        var entries = new List<FileTreeRow>();
        var installation = InstalledFileTreeFilter.ForDirectory(directoryPath);
        bool truncated = false;
        bool installationFilesHidden = false;
        foreach (var path in Directory.EnumerateFileSystemEntries(directoryPath))
        {
            string name;
            bool isDirectory;
            bool canExpand;
            try
            {
                var attributes = File.GetAttributes(path);
                name = Path.GetFileName(path);
                isDirectory = (attributes & FileAttributes.Directory) != 0;
                canExpand = isDirectory && (attributes & FileAttributes.ReparsePoint) == 0;
            }
            catch (Exception ex) when (
                ex is IOException or
                UnauthorizedAccessException or
                ArgumentException or
                System.Security.SecurityException)
            {
                continue;
            }

            if (IsSensitive(name, isDirectory) || (!includeGenerated && IsGenerated(name, isDirectory)))
            {
                continue;
            }
            if ((!isDirectory || canExpand) && installation?.Hides(path, isDirectory) == true)
            {
                installationFilesHidden = true;
                continue;
            }

            if (entries.Count >= maxEntries)
            {
                truncated = true;
                break;
            }

            entries.Add(new FileTreeRow(name, path, isDirectory, canExpand, depth));
        }

        entries.Sort(Compare);
        return new FileTreeListing(entries, truncated, installationFilesHidden);
    }

    private static int Compare(FileTreeRow left, FileTreeRow right)
    {
        if (left.IsDirectory != right.IsDirectory)
        {
            return left.IsDirectory ? -1 : 1;
        }

        return StringComparer.OrdinalIgnoreCase.Compare(left.Name, right.Name);
    }
}
