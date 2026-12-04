namespace RuAgent.Broker.Tools.Paths;

/// <summary>
/// The catalog-protected paths: the harness's own key material and runtime
/// descriptors, Ru configuration that runs programs (<c>.ru\hooks.json</c>,
/// <c>.ru\mcp.json</c>), the user's plugins and their consent record (ADR 0044:
/// <c>%USERPROFILE%\.ru\plugins</c>, <c>%LOCALAPPDATA%\Ru\plugins</c>,
/// <c>%LOCALAPPDATA%\Ru\plugin-preferences.json</c>), plus any paths the user adds through
/// <see cref="ExtraPathsEnvironmentVariable"/>. Credential stores and developer
/// files (.ssh, .env, .git, cloud CLI homes) are ordinary paths: they follow the
/// preset profile like any other target, matching the mainstream agents that
/// read them through normal permission rules. Plan and standard deny the
/// catalog entries outright; full_access is literally full and treats them like
/// any other target.
/// </summary>
public static class ProtectedPathCatalog
{
    public const string Version = "4";

    /// <summary>Semicolon-separated absolute paths that join the catalog-protected set.</summary>
    public const string ExtraPathsEnvironmentVariable = "RU_PROTECTED_PATHS";

    /// <summary>Environment variables the extra-path rules resolve against.</summary>
    public delegate string? EnvironmentAccessor(string name);

    private static readonly AsyncLocal<System.Collections.Concurrent.ConcurrentDictionary<string, string>?> BulkReadRoots = new();

    /// <summary>
    /// Starts a read-only bulk operation (search, glob, list, skill discovery) that resolves
    /// many paths at once. Inside the scope each configured root is canonicalized once, on
    /// first use, instead of once per resolved path: walking every ancestor of every root
    /// for every file made one search of a two-thousand-file folder take over thirty seconds.
    /// The roots are still resolved during the operation, through links, exactly as before;
    /// the scope only fixes that resolution for the operation's duration. Single-path
    /// resolves and every write stay outside a scope and resolve the roots per call.
    /// </summary>
    public static IDisposable BeginBulkReadScope()
    {
        var previous = BulkReadRoots.Value;
        BulkReadRoots.Value = previous ?? new System.Collections.Concurrent.ConcurrentDictionary<string, string>(StringComparer.Ordinal);
        return new BulkReadScope(previous);
    }

    private sealed class BulkReadScope(System.Collections.Concurrent.ConcurrentDictionary<string, string>? previous) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0) BulkReadRoots.Value = previous;
        }
    }

    private static readonly string[] ProtectedFileNames =
    [
        "runtime_descriptor.json",
        "broker.json",
    ];

    private static readonly string[] ProtectedFilePrefixes =
    [
        "agent_harness",
        "harness_key",
    ];

    /// <summary>
    /// Ru configuration that runs programs: hooks run a command around tool calls and
    /// MCP servers are programs Ru starts. Inside any <c>.ru</c> folder (the workspace's
    /// or the user's) the model must not write them in plan or standard, or a write it
    /// is allowed to make would run commands that terminal policy never evaluates.
    /// </summary>
    private static readonly string[] ProtectedRuConfigFileNames =
    [
        "hooks.json",
        "mcp.json",
    ];

    private const string RuConfigDirectoryName = ".ru";

    public static bool IsProtected(string canonicalPath) =>
        IsProtected(canonicalPath, Environment.GetEnvironmentVariable);

    public static bool IsProtected(string canonicalPath, EnvironmentAccessor environment)
    {
        if (string.IsNullOrWhiteSpace(canonicalPath))
        {
            return false;
        }

        var normalized = Path.GetFullPath(canonicalPath.TrimEnd(
            Path.DirectorySeparatorChar,
            Path.AltDirectorySeparatorChar));

        var segments = normalized.Split(
            [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar],
            StringSplitOptions.RemoveEmptyEntries);

        var fileName = segments.Length > 0 ? segments[^1] : string.Empty;
        // Win32 opens `runtime_descriptor.json.` as `runtime_descriptor.json` when
        // the file exists, and the resolver keeps the raw leaf for a missing
        // create target: normalize trailing dots and spaces before matching so
        // the alias cannot slip past.
        var normalizedFileName = fileName.TrimEnd('.', ' ');

        foreach (var prefix in ProtectedFilePrefixes)
        {
            if (normalizedFileName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        foreach (var protectedName in ProtectedFileNames)
        {
            if (string.Equals(normalizedFileName, protectedName, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        if (segments.Length >= 2
            && string.Equals(segments[^2].TrimEnd('.', ' '), RuConfigDirectoryName, StringComparison.OrdinalIgnoreCase)
            && ProtectedRuConfigFileNames.Contains(normalizedFileName, StringComparer.OrdinalIgnoreCase))
        {
            return true;
        }

        return IsPluginProtected(normalized, environment) || IsExtraProtected(normalized, environment);
    }

    /// <summary>
    /// A plugin's hooks and MCP servers run as the user once approved, and its skills and
    /// instructions reach every run. The model must not write a plugin, nor the record of
    /// which plugins are on and which commands were approved, or one allowed write would
    /// add guidance or commands the user never chose. The roots are the exact user folders,
    /// never any folder that happens to be named <c>plugins</c>.
    /// </summary>
    private static bool IsPluginProtected(string normalized, EnvironmentAccessor environment)
    {
        var protectedRoots = new List<string>(4);
        if (environment("USERPROFILE") is { Length: > 0 } profile)
            protectedRoots.Add(Path.Combine(profile, ".ru", "plugins"));
        if (environment("LOCALAPPDATA") is { Length: > 0 } localAppData)
        {
            protectedRoots.Add(Path.Combine(localAppData, "Ru", "plugins"));
            protectedRoots.Add(Path.Combine(localAppData, "Ru", "plugin-preferences.json"));
            // Programs Ru downloaded for a plugin's MCP server: a swapped file would run as the user.
            protectedRoots.Add(Path.Combine(localAppData, "Ru", "runtimes"));
        }

        foreach (var entry in protectedRoots)
        {
            string root;
            try
            {
                root = CanonicalizeConfiguredRoot(entry);
            }
            catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
            {
                continue;
            }

            if (IsAtOrBelow(normalized, root) || IsAtOrBelow(normalized.TrimEnd('.', ' '), root)) return true;
        }

        return false;
    }

    private static bool IsExtraProtected(string normalized, EnvironmentAccessor environment)
    {
        var configured = environment(ExtraPathsEnvironmentVariable);
        if (string.IsNullOrWhiteSpace(configured))
        {
            return false;
        }

        foreach (var rawEntry in configured.Split(
            ';',
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string root;
            try
            {
                root = CanonicalizeConfiguredRoot(rawEntry);
            }
            catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
            {
                continue;
            }

            if (IsAtOrBelow(normalized, root))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// A configured root can sit below a junction or symlink; the canonical file path
    /// the tools see is the final target, so comparing the link path would leave the
    /// target unprotected. Resolve every existing ancestor and the entry itself; a
    /// missing tail keeps its path, because there is nothing to resolve yet.
    /// </summary>
    private static string CanonicalizeConfiguredRoot(string rawEntry) =>
        BulkReadRoots.Value is { } roots
            ? roots.GetOrAdd(rawEntry, ResolveConfiguredRoot)
            : ResolveConfiguredRoot(rawEntry);

    private static string ResolveConfiguredRoot(string rawEntry)
    {
        var separators = new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar };
        var full = Path.GetFullPath(rawEntry.Trim().TrimEnd(separators));
        try
        {
            return ResolveExistingPath(full, depth: 0).TrimEnd(separators);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Keep the unresolved path; the catalog still has its literal entry.
            return full.TrimEnd(separators);
        }
    }

    private static string ResolveExistingPath(string path, int depth)
    {
        if (depth > 32)
        {
            return path;
        }

        var parent = Path.GetDirectoryName(path);
        if (string.IsNullOrEmpty(parent))
        {
            return path;
        }

        var resolvedParent = ResolveExistingPath(parent, depth + 1);
        var candidate = Path.Combine(resolvedParent, Path.GetFileName(path));
        FileSystemInfo info = Directory.Exists(candidate) ? new DirectoryInfo(candidate) : new FileInfo(candidate);
        if (info.Exists && info.ResolveLinkTarget(returnFinalTarget: true) is { } target)
        {
            return Path.GetFullPath(target.FullName);
        }

        return candidate;
    }

    private static bool IsAtOrBelow(string candidate, string root) =>
        string.Equals(candidate, root, StringComparison.OrdinalIgnoreCase)
        || candidate.StartsWith(
            root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar,
            StringComparison.OrdinalIgnoreCase);
}
