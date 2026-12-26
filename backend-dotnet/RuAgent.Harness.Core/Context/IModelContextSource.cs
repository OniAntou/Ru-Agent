using System.Collections.ObjectModel;

namespace RuAgent.Harness.Core.Context;

public interface IModelContextSource
{
    Task<ModelContextSourceSnapshot> LoadAsync(
        RunId runId,
        CancellationToken cancellationToken);
}

public sealed record ModelContextSourceSnapshot
{
    public ModelContextSourceSnapshot(
        IReadOnlyList<ModelContextEntry> sessionBase,
        IReadOnlyList<ModelContextEntry> runLocal,
        IReadOnlyList<string>? observedFilePaths = null,
        RunVerificationEvidence? verificationEvidence = null,
        long? newestRunLocalSequence = null)
    {
        ArgumentNullException.ThrowIfNull(sessionBase);
        ArgumentNullException.ThrowIfNull(runLocal);
        SessionBase = Copy(sessionBase, nameof(sessionBase));
        RunLocal = Copy(runLocal, nameof(runLocal));
        ObservedFilePaths = FileObservationPaths.Copy(observedFilePaths);
        VerificationEvidence = verificationEvidence ?? RunVerificationEvidence.Project(RunLocal);
        NewestRunLocalSequence = newestRunLocalSequence;
    }

    public IReadOnlyList<ModelContextEntry> SessionBase { get; }

    public IReadOnlyList<ModelContextEntry> RunLocal { get; }

    /// <summary>Private discovery hints derived before history compaction; never model text or authority.</summary>
    public IReadOnlyList<string> ObservedFilePaths { get; }

    public RunVerificationEvidence VerificationEvidence { get; }

    /// <summary>
    /// The newest sequence in this run's own durable event domain, when the source can name it.
    /// Inherited subagent context is renumbered into the base while run-local events keep their
    /// own 1-based sequences, so a window anchored on the largest entry sequence would lie past
    /// every note the run writes itself.
    /// </summary>
    public long? NewestRunLocalSequence { get; }

    private static IReadOnlyList<ModelContextEntry> Copy(
        IReadOnlyList<ModelContextEntry> source,
        string parameterName)
    {
        var copy = source.ToArray();
        if (copy.Any(entry => entry is null))
        {
            throw new ArgumentException("Context entries cannot contain null.", parameterName);
        }

        return new ReadOnlyCollection<ModelContextEntry>(copy);
    }
}
