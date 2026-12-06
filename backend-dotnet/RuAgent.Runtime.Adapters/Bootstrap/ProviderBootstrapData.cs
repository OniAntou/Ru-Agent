using System.Text.Json.Nodes;
using RuAgent.Runtime.Adapters.Models;

namespace RuAgent.Runtime.Adapters.Bootstrap;

/// <summary>
/// The provider identity pinned for one run. Every protocol uses its native tool-calling
/// contract (chat function calls, Responses function-call items, Messages tool-use blocks);
/// there is no other calling mode to pin.
/// </summary>
public sealed record ProviderBootstrapData
{
    public ProviderBootstrapData(
        string backend,
        string protocol,
        Uri endpoint,
        string model,
        string credential,
        JsonObject? requestOptions = null,
        int? maximumOutputTokens = null,
        bool useMaxCompletionTokens = false,
        long? contextWindowTokens = null,
        int? outputTokenReserve = null,
        JsonObject? reducedEffortRequestOptions = null,
        bool replayChatReasoning = false,
        bool? acceptsImageInput = null,
        string? sessionHeaderName = null)
    {
        Backend = Require(backend, 128, nameof(backend));
        Protocol = ProviderProtocols.Require(protocol);
        ArgumentNullException.ThrowIfNull(endpoint);
        if (endpoint.Scheme is not ("http" or "https") || !string.IsNullOrEmpty(endpoint.UserInfo)
            || endpoint.ToString().Length > 2048)
        {
            throw new ArgumentException("Provider endpoint is invalid.", nameof(endpoint));
        }

        Model = Require(model, 256, nameof(model));
        AcceptsImageInput = ModelImage.IsVisionModel(model, acceptsImageInput);
        SessionHeaderName = RequireHeaderName(sessionHeaderName);
        Credential = Require(credential, 4096, nameof(credential), allowEmpty: true);
        Endpoint = endpoint;
        RequestOptions = ProviderRequestOptionsValidator.ValidateAndClone(protocol, requestOptions, nameof(requestOptions));
        SelectedReasoningEffort = ReadEffort(RequestOptions);
        ReducedEffortRequestOptions = reducedEffortRequestOptions is null
            ? null
            : ProviderRequestOptionsValidator.ValidateAndClone(protocol, reducedEffortRequestOptions, nameof(reducedEffortRequestOptions));
        MaximumOutputTokens = ValidateOutputCap(protocol, maximumOutputTokens);
        if (useMaxCompletionTokens && protocol != ProviderProtocols.ChatCompletions)
            throw new ArgumentException("The selected output-cap field is invalid for this protocol.", nameof(useMaxCompletionTokens));
        UseMaxCompletionTokens = useMaxCompletionTokens;
        if (replayChatReasoning && Protocol != ProviderProtocols.ChatCompletions)
            throw new ArgumentException("Chat reasoning replay requires Chat Completions.", nameof(replayChatReasoning));
        ReplayChatReasoning = replayChatReasoning;
        if (contextWindowTokens is <= 0 or > 10_000_000)
            throw new ArgumentException("Context window metadata is invalid.", nameof(contextWindowTokens));
        ContextWindowTokens = contextWindowTokens;
        OutputTokenReserve = outputTokenReserve ?? maximumOutputTokens ?? 8192;
        if (OutputTokenReserve is < 1 or > 128_000
            || maximumOutputTokens is not null && maximumOutputTokens != OutputTokenReserve)
            throw new ArgumentException("Output cap must match the pinned reserve.", nameof(outputTokenReserve));
    }

    public string Backend { get; }

    public string Protocol { get; }

    public Uri Endpoint { get; }

    public string Model { get; }

    /// <summary>The pinned image-input decision, independent of model-name hints.</summary>
    public bool AcceptsImageInput { get; }

    /// <summary>
    /// The conversation-id header this provider requires on every generation, or
    /// null when it needs none. Pinned with the provider so a run cannot drift
    /// onto a header set the selection did not choose.
    /// </summary>
    public string? SessionHeaderName { get; }

    public string Credential { get; private set; }

    public JsonObject? RequestOptions { get; private set; }

    /// <summary>The user-selected effort, retained when an individual repair uses reduced effort.</summary>
    public string SelectedReasoningEffort { get; }

    /// <summary>
    /// Request options for the lowest reasoning effort the model offers, when that differs from
    /// <see cref="RequestOptions"/>. Used after a reply was cut off by the output limit.
    /// </summary>
    public JsonObject? ReducedEffortRequestOptions { get; private set; }

    /// <summary>A copy that sends the reduced-effort options; this instance when there are none.</summary>
    public ProviderBootstrapData WithReducedEffort()
    {
        if (ReducedEffortRequestOptions is not { } reduced) return this;
        var copy = (ProviderBootstrapData)MemberwiseClone();
        copy.RequestOptions = (JsonObject)reduced.DeepClone();
        copy.ReducedEffortRequestOptions = null;
        return copy;
    }

    /// <summary>
    /// A copy that sends another credential for the same pinned identity. Used for a
    /// short-lived token that is refreshed between steps (ADR 0060); everything else the
    /// pin chose stays as it was.
    /// </summary>
    public ProviderBootstrapData WithCredential(string credential)
    {
        var checkedCredential = Require(credential, 4096, nameof(credential), allowEmpty: false);
        if (string.Equals(checkedCredential, Credential, StringComparison.Ordinal)) return this;
        var copy = (ProviderBootstrapData)MemberwiseClone();
        copy.Credential = checkedCredential;
        return copy;
    }

    public int? MaximumOutputTokens { get; }

    public bool UseMaxCompletionTokens { get; }
    public bool ReplayChatReasoning { get; }

    public long? ContextWindowTokens { get; }

    public int OutputTokenReserve { get; }

    private static int? ValidateOutputCap(string protocol, int? value)
    {
        if (value is null)
        {
            if (protocol == ProviderProtocols.AnthropicMessages)
                throw new ArgumentException("Anthropic requires an output cap.", nameof(value));
            return null;
        }
        if (value is < 1 or > 128000) throw new ArgumentException("Output cap is invalid.", nameof(value));
        if (protocol == ProviderProtocols.AnthropicMessages && value > AnthropicMessagesModelProvider.MaximumSupportedOutputTokens)
            throw new ArgumentException("Anthropic output cap exceeds the adapter limit.", nameof(value));
        return value;
    }

    private static string ReadEffort(JsonObject? options)
    {
        var value = options?["reasoning_effort"]?.GetValue<string>()
            ?? options?["reasoning"]?["effort"]?.GetValue<string>();
        return value is "none" or "minimal" or "low" or "medium" or "high" or "xhigh" or "max" ? value : "unknown";
    }

    /// <summary>
    /// A provider-supplied header name is an HTTP token: letters, digits and hyphens.
    /// Anything else is rejected here rather than on the wire.
    /// </summary>
    private static string? RequireHeaderName(string? value)
    {
        if (value is null)
        {
            return null;
        }

        var trimmed = value.Trim();
        if (trimmed.Length is 0 or > 64
            || trimmed.Any(character => !(char.IsAsciiLetterOrDigit(character) || character == '-')))
        {
            throw new ArgumentException("Provider session header name is invalid.", nameof(value));
        }

        return trimmed.ToLowerInvariant();
    }

    private static string Require(string? value, int maximum, string parameterName, bool allowEmpty = false)
    {
        if (value is null || value.Length > maximum || value.Contains('\0')
            || value.Any(char.IsControl) || (!allowEmpty && string.IsNullOrWhiteSpace(value)))
        {
            throw new ArgumentException("Provider bootstrap value is invalid.", parameterName);
        }

        return value;
    }
}
