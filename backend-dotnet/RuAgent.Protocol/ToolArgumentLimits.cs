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

    /// <summary>
    /// Characters a single text field in a tool argument may carry. JSON escaping doubles
    /// the common cases (newline, quote, backslash), so half the byte bound minus envelope
    /// headroom keeps a schema-valid call inside the whole-call bound; the whole-call bound
    /// still rejects a pathological payload with the named tool error, not the run.
    /// </summary>
    public const int MaximumContentChars = 480_000;
}
