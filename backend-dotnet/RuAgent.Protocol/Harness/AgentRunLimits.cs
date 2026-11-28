namespace RuAgent.Protocol.Harness;

/// <summary>
/// The create-run API's input bounds, shared by the Host and every client so a
/// composed prompt or an attached image is checked against the same number the
/// Host enforces.
/// </summary>
public static class AgentRunLimits
{
    /// <summary>
    /// Characters one run prompt may carry, typed text and inlined attachments
    /// together. It is the outer UI bound; <see cref="MaxPromptBytes"/> is the
    /// byte bound the Host and every client must also enforce, because the
    /// prompt is stored as a UTF-8 <c>UserPrompt</c> payload and one text file
    /// can hold far more than one byte per character.
    /// </summary>
    public const int MaxPromptChars = 1_000_000;

    /// <summary>
    /// UTF-8 bytes one run prompt or steer text may carry. A prompt must satisfy
    /// both <see cref="MaxPromptChars"/> and this bound; the UI keeps the
    /// character bound, the Host enforces this one before the prompt is stored.
    /// The <c>UserPrompt</c> payload policy is twice this budget so known-secret
    /// redaction has headroom; without the byte bound a one-million-character
    /// non-ASCII prompt overflowed the payload and surfaced as a storage error.
    /// Over RPC the 1 MiB frame bound still applies first.
    /// </summary>
    public const int MaxPromptBytes = 1024 * 1024;

    /// <summary>
    /// Images one message (a run's prompt or a steer) may carry, and one model request to a
    /// hosted provider. Raised from 4; the decoded total below keeps any number of them
    /// inside the transport bound and the request size providers accept.
    /// </summary>
    public const int MaxImages = 10;

    /// <summary>
    /// Images one model request carries when the model runs on this machine or the local
    /// network, where many vision servers take only a few images per request.
    /// </summary>
    public const int MaxImagesPerLocalRequest = 4;

    /// <summary>Decoded bytes of one image attachment.</summary>
    public const long MaxImageBytes = 4L * 1024 * 1024;

    /// <summary>
    /// Decoded bytes of all of one message's images, and of one request's. 16 MiB is what four
    /// images at the per-image bound already reached; as base64 it stays under the 24 MiB
    /// request body the Host reads and well under providers' request size limits.
    /// </summary>
    public const long MaxTotalImageBytes = 16L * 1024 * 1024;

    /// <summary>Characters of one <c>data:image/…;base64,</c> URL.</summary>
    public const int MaxImageDataUrlChars = 5_600_000;
}
