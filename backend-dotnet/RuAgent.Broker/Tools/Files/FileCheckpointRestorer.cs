using RuAgent.Broker.Tools.Paths;

namespace RuAgent.Broker.Tools.Files;

/// <summary>How one file came out of a rewind restore.</summary>
public sealed record FileCheckpointRestoreResult(string Status, string? Code = null)
{
    public const string Restored = "restored";
    public const string AlreadyRestored = "already_restored";
    public const string Skipped = "skipped";

    public static FileCheckpointRestoreResult Skip(string code) => new(Skipped, code);
}

/// <summary>
/// Puts a workspace file back to its content before a rewound run changed it (ADR 0059). The
/// write goes through <see cref="FileMutationGuard"/>, the same held-handle, hash-checked path the
/// structured file tools use, and only when the file still holds exactly what the agent left:
/// anything else changed it since, and the restore leaves it alone.
/// </summary>
public static class FileCheckpointRestorer
{
    /// <summary>
    /// What a restore would do now, without writing: <see cref="FileCheckpointRestoreResult.Restored"/>
    /// means the file still holds what the agent left and would be restored.
    /// </summary>
    public static FileCheckpointRestoreResult Inspect(
        string workspaceRoot,
        string relativePath,
        string expectedCurrentSha256,
        string targetSha256)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(workspaceRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(relativePath);
        FileHashService.ValidateExpectedSha256(expectedCurrentSha256);
        FileHashService.ValidateExpectedSha256(targetSha256);
        if (Resolve(workspaceRoot, relativePath, out var resolved) is { } refused) return refused;
        try
        {
            return Compare(FileHashService.GetCurrentHash(resolved.CanonicalPath), expectedCurrentSha256, targetSha256);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return FileCheckpointRestoreResult.Skip("restore_io_failed");
        }
    }

    /// <param name="expectedCurrentSha256">What the rewound runs left: a SHA-256, or <see cref="FileHashService.Missing"/>.</param>
    /// <param name="targetSha256">The pre-run state: a SHA-256, or <see cref="FileHashService.Missing"/> to delete.</param>
    /// <param name="targetContent">The pre-run bytes; null when the target is missing.</param>
    public static FileCheckpointRestoreResult Restore(
        string workspaceRoot,
        string relativePath,
        string expectedCurrentSha256,
        string targetSha256,
        byte[]? targetContent)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(workspaceRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(relativePath);
        FileHashService.ValidateExpectedSha256(expectedCurrentSha256);
        FileHashService.ValidateExpectedSha256(targetSha256);
        var deleting = FileHashService.IsMissing(targetSha256);
        if (deleting != targetContent is null
            || targetContent is not null && FileHashService.ComputeBytesHash(targetContent) != targetSha256)
        {
            return FileCheckpointRestoreResult.Skip("checkpoint_corrupt");
        }

        if (Resolve(workspaceRoot, relativePath, out var resolved) is { } refused) return refused;
        try
        {
            var state = Compare(FileHashService.GetCurrentHash(resolved.CanonicalPath), expectedCurrentSha256, targetSha256);
            if (state.Status != FileCheckpointRestoreResult.Restored) return state;
            if (deleting) FileMutationGuard.DeleteIfHashMatches(resolved.CanonicalPath, expectedCurrentSha256);
            else FileMutationGuard.ReplaceIfHashMatches(resolved.CanonicalPath, targetContent!, expectedCurrentSha256);
            return new(FileCheckpointRestoreResult.Restored);
        }
        catch (UnauthorizedAccessException error) when (error.Message == "workspace_changed")
        {
            return FileCheckpointRestoreResult.Skip("changed_since_agent");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return FileCheckpointRestoreResult.Skip(error.Message == "file_too_large" ? "file_too_large" : "restore_io_failed");
        }
    }

    private static FileCheckpointRestoreResult Compare(string current, string expectedCurrentSha256, string targetSha256)
    {
        if (current == targetSha256) return new(FileCheckpointRestoreResult.AlreadyRestored);
        return current == expectedCurrentSha256
            ? new(FileCheckpointRestoreResult.Restored)
            : FileCheckpointRestoreResult.Skip("changed_since_agent");
    }

    private static FileCheckpointRestoreResult? Resolve(string workspaceRoot, string relativePath, out ResolvedPath resolved)
    {
        try
        {
            resolved = new CanonicalPathResolver(workspaceRoot).Resolve(relativePath);
        }
        catch (Exception error) when (error is ArgumentException or UnauthorizedAccessException or IOException)
        {
            resolved = null!;
            return FileCheckpointRestoreResult.Skip("restore_path_invalid");
        }

        // A protected path is never written by a rewind, whatever the run's profile was.
        if (resolved.IsOutsideWorkspace) return FileCheckpointRestoreResult.Skip("outside_workspace");
        return resolved.IsProtected ? FileCheckpointRestoreResult.Skip("protected_path") : null;
    }
}
