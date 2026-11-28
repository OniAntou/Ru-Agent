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
    /// Characters a single text field in a tool argument may carry. The schema has to
    /// promise only what the byte transport can deliver: one character can reach six
    /// bytes when JSON escapes it (control characters, non-ASCII emitted as <c>\uXXXX</c>),
    /// so this is the whole-call byte bound minus the envelope divided by six. A call
    /// with several text fields (an <c>edit_file</c> batch) must still keep its total
    /// arguments under the byte bound; the tool description says to split such calls.
    /// </summary>
    public const int MaximumContentChars =
        (MaximumArgumentBytes - MaximumEnvelopeBytes) / 6;
}
