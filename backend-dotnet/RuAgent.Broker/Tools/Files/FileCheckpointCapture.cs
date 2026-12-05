namespace RuAgent.Broker.Tools.Files;

/// <summary>
/// One change a structured file tool made: the file's hash and content before it, and the hash
/// after it. <see cref="Order"/> is monotonic across the process and across restarts, so a run's
/// earliest pre-image and latest after-hash can be told apart when tool calls flush out of order.
/// </summary>
public sealed record FileCheckpointObservation(
    string CanonicalPath,
    string? RelativePath,
    long Order,
    string BeforeSha256,
    string AfterSha256,
    byte[]? BeforeContent);

/// <summary>Persists the changes a run's tool calls made, for session rewind (ADR 0059).</summary>
public interface IFileCheckpointSink
{
    /// <summary>Records one tool call's changes. It must not throw: a failure is the sink's to record.</summary>
    Task RecordAsync(string runId, IReadOnlyList<FileCheckpointObservation> observations, CancellationToken cancellationToken);
}

/// <summary>
/// Collects the changes <see cref="FileMutationGuard"/> makes inside one tool execution. The
/// scope is ambient (async-local) so every structured file adapter, the patch rollback journal and
/// the subagent apply are covered without threading a recorder through each of them.
/// </summary>
internal static class FileCheckpointCapture
{
    /// <summary>Pre-images larger than this keep only their hash.</summary>
    public const int MaxContentBytes = 4 * 1024 * 1024;

    private static readonly AsyncLocal<Scope?> Current = new();
    private static long _lastOrder;

    public static bool IsActive => Current.Value is not null;

    public static Scope Begin(string workspaceRoot)
    {
        var scope = new Scope(Path.TrimEndingDirectorySeparator(Path.GetFullPath(workspaceRoot)), Current.Value);
        Current.Value = scope;
        return scope;
    }

    /// <summary>Called by the guard after a change it verified; the bytes are the file's previous content.</summary>
    public static void Observe(string path, string beforeHash, byte[]? beforeContent, string afterHash)
    {
        if (Current.Value is not { } scope) return;
        var canonical = Path.GetFullPath(path);
        var content = beforeContent is { Length: <= MaxContentBytes } ? beforeContent : null;
        scope.Add(new FileCheckpointObservation(
            canonical,
            scope.Relative(canonical),
            NextOrder(),
            beforeHash,
            afterHash,
            FileHashService.IsMissing(beforeHash) ? null : content));
    }

    private static long NextOrder()
    {
        while (true)
        {
            var last = Volatile.Read(ref _lastOrder);
            var next = Math.Max(last + 1, DateTime.UtcNow.Ticks);
            if (Interlocked.CompareExchange(ref _lastOrder, next, last) == last) return next;
        }
    }

    internal sealed class Scope : IDisposable
    {
        private readonly string _root;
        private readonly Scope? _previous;
        private readonly List<FileCheckpointObservation> _observations = [];
        private bool _disposed;

        internal Scope(string root, Scope? previous)
        {
            _root = root;
            _previous = previous;
        }

        internal void Add(FileCheckpointObservation observation)
        {
            lock (_observations) _observations.Add(observation);
        }

        /// <summary>Takes what was observed so far.</summary>
        public IReadOnlyList<FileCheckpointObservation> Drain()
        {
            lock (_observations)
            {
                var drained = _observations.ToArray();
                _observations.Clear();
                return drained;
            }
        }

        internal string? Relative(string canonicalPath)
        {
            var prefix = _root + Path.DirectorySeparatorChar;
            if (!canonicalPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return null;
            var relative = canonicalPath[prefix.Length..].Replace(Path.DirectorySeparatorChar, '/');
            return relative.Length == 0 || relative.Split('/').Any(segment => segment is "" or "." or "..") ? null : relative;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (ReferenceEquals(Current.Value, this)) Current.Value = _previous;
        }
    }
}
