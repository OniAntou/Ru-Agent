namespace RuAgent.Protocol;

/// <summary>
/// The model-visible tool-call contract's outer argument bound, shared by the JSON
/// schemas, the provider stream assemblers, the harness step model and the payload
/// store. A tool call is one model message argument object, so its bytes are bounded
/// once here instead of by per-field schema numbers nobody enforces.
/// </summary>
public static class AgentToolArgumentLimits
{
    /// <summary>UTF-8 bytes one tool call's argument JSON may hold end to end.</summary>
    public const int MaximumArgumentBytes = 1024 * 1024;

    /// <summary>Room a call's argument JSON needs for keys, path and sibling properties.</summary>
    public const int MaximumEnvelopeBytes = 64 * 1024;

    /// <summary>
    /// Characters a single text field in a tool argument may carry. <see cref="MaximumArgumentBytes"/>
    /// is the authoritative limit: the provider assemblers, the step model and the payload store
    /// reject a call whose encoded argument JSON exceeds it by name. This schema cap is that
    /// whole-call byte budget minus the envelope, so ordinary one-byte-per-character text (ASCII,
    /// or a provider that streams raw UTF-8 with narrow characters) fits the transport at the
    /// schema limit instead of only a sixth of it. JSON escaping still counts against the byte
    /// bound, and a call with several text fields (an <c>edit_file</c> batch) shares it, so the
    /// tool descriptions tell the model to split such calls into smaller ones when the encoded
    /// arguments would exceed 1 MiB.
    /// </summary>
    public const int MaximumContentChars =
        MaximumArgumentBytes - MaximumEnvelopeBytes;
}
