namespace RuAgent.Runtime.Adapters.Models;

public sealed class ModelProviderException : Exception
{
    /// <summary>
    /// A provider streamed a tool call whose encoded argument JSON went over
    /// <see cref="RuAgent.Protocol.AgentToolArgumentLimits.MaximumArgumentBytes"/>. The model
    /// repairs this by shortening or splitting the call, so <c>ModelStepService</c> maps it
    /// to the model-repairable <c>model_tool_call_invalid</c> code instead of treating it as
    /// a stream or protocol failure.
    /// </summary>
    public const string ToolArgumentsTooLargeCode = "tool_arguments_too_large";

    public ModelProviderException(string code, bool retryable, Exception? innerException = null, TimeSpan? retryAfter = null)
        : base($"model_provider_{code}", innerException)
    {
        Code = code;
        Retryable = retryable;
        RetryAfter = retryAfter is { } delay && delay > TimeSpan.Zero
            ? delay
            : null;
    }

    public string Code { get; }

    public bool Retryable { get; }

    /// <summary>Bounded server retry guidance. It never contains response content.</summary>
    public TimeSpan? RetryAfter { get; }
}
