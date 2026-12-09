using RuAgent.Protocol.Providers;

namespace RuApp.Services;

/// <summary>
/// The one row a model fallback shows in the transcript (ADR 0066). The fallback run repeats
/// the failed run's request, so its user message is drawn as this notice instead of a second
/// copy of the same bubble. It names the provider too: a fallback may keep the model and
/// change only the provider, and "switched to gpt-5" alone would read as no change at all.
/// </summary>
public static class ModelFallbackPresentation
{
    /// <summary>The chat row role of a fallback notice.</summary>
    public const string Role = "model_fallback";

    public static string Notice(string? model, string? backend, string? sourceCode)
    {
        string reason = sourceCode switch
        {
            "provider_quota_exhausted" => "quota ran out",
            "provider_payment_required" => "the account needs credit",
            "provider_rate_limited" => "still rate limited after retries",
            _ => "a usage limit was reached",
        };
        string? provider = string.IsNullOrWhiteSpace(backend) ? null : ProviderAliases.ShortName(backend);
        string target = (string.IsNullOrWhiteSpace(model), provider) switch
        {
            (false, { } name) => $"{model} · {name}",
            (false, null) => model!,
            (true, { } name) => name,
            _ => "the next fallback model",
        };
        return $"Switched to {target}: {reason}.";
    }
}
