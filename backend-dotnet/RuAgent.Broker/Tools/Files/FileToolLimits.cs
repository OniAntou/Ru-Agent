namespace RuAgent.Broker.Tools.Files;

public static class FileToolLimits
{
    public const int MaxEntries = 2048;
    public const int MaxResults = 512;
    public const int MaxGlobResults = 512;
    public const int MaxSearchResults = 512;
    public const int MaxReadBytes = 4 * 1024 * 1024;
    public const int MaxReadOutputBytes = 4 * 1024 * 1024;

    /// <summary>
    /// Largest file the line-addressed <c>read_file</c> snapshot loads whole. It is
    /// deliberately separate from <see cref="FileEditAdapter.MaxFileBytes"/>, the write
    /// bound: a change to what an edit may replace must not silently widen how much memory
    /// a read may take. It is the 4 MiB the model-facing description promises.
    /// </summary>
    public const int MaxLineSnapshotBytes = 4 * 1024 * 1024;

    public const int MaxPathLength = 4096;

    /// <summary>
    /// Largest file that document extraction reads whole (PDF and Office path). There is no
    /// product size policy: the bound is the largest managed array, so the single buffer the
    /// read allocates at the checked length, plus its one-byte growth probe, always fits. The
    /// buffer is returned without a full-size copy, so a document costs about its own size in
    /// memory, not twice it. The windowed text read keeps <see cref="MaxReadBytes"/>; a
    /// document parser needs the complete container.
    /// </summary>
    public const int MaxDocumentBytes = 0x7FFFFFC7 - 1;

    /// <summary>Parsing a document is slower than hashing a text window.</summary>
    public const int MaxDocumentTimeMs = 120_000;
    public const int MaxPatternLength = 512;
    public const int MaxQueryLength = 2048;
    public const int MaxSearchFileSize = 64 * 1024 * 1024;
    public const int MaxTimeMs = 60_000;
    public const int DefaultMaxEntries = 512;
    public const int DefaultMaxResults = 128;
    public const int DefaultReadLimit = 1024 * 1024;
    public const int MaxRecoveryBytes = 4 * 1024 * 1024;
    public const int HardMaxRecoveryBytes = MaxRecoveryBytes;

    /// <summary>
    /// How far into ordered grep results a page may start. Each page re-scans
    /// files; this bound limits retained matches and offset work.
    /// </summary>
    public const int MaxOffset = 1_000_000;

    public static int ValidateRecoveryBytes(int value)
    {
        if (value < 1 || value > HardMaxRecoveryBytes)
        {
            throw new ArgumentOutOfRangeException(nameof(value), "Recovery cap must be between 1 byte and 4 MiB.");
        }

        return value;
    }
}
