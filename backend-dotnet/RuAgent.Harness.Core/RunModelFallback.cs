using System.Text.Json;
using System.Text.Json.Serialization;

namespace RuAgent.Harness.Core;

/// <summary>
/// One model of a fallback chain (ADR 0066): the provider/model pair and the reasoning effort
/// the user chose for it. A null effort is the provider's default; it never borrows the effort
/// saved for that model in the chat. Chains compare candidates by <see cref="Intent"/> alone,
/// so one pair appears once whatever its effort.
/// </summary>
public sealed record ModelFallbackCandidate
{
    public const int MaximumEffortChars = 32;

    public ModelFallbackCandidate(RunProviderIntent intent, string? reasoningEffort = null)
    {
        Intent = intent ?? throw new ArgumentNullException(nameof(intent));
        ReasoningEffort = NormalizeEffort(reasoningEffort);
    }

    public RunProviderIntent Intent { get; }

    /// <summary>The chosen level, or null for the provider's default.</summary>
    public string? ReasoningEffort { get; }

    /// <summary>
    /// Null for no choice or <c>default</c>; the trimmed level otherwise. Throws
    /// <see cref="ArgumentException"/> for a value no level could be.
    /// </summary>
    public static string? NormalizeEffort(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var trimmed = value.Trim();
        if (trimmed.Length > MaximumEffortChars || trimmed.Any(char.IsControl))
            throw new ArgumentException("Invalid reasoning effort.", nameof(value));
        return string.Equals(trimmed, "default", StringComparison.OrdinalIgnoreCase) ? null : trimmed;
    }
}

/// <summary>
/// What makes a root run the model fallback of another (ADR 0066): the failed run it continues,
/// its place in the chain (1 to 4), the code that ended that run, and the models still left to
/// try after this one, in the user's order.
/// </summary>
public sealed record RunModelFallback
{
    /// <summary>At most four fallback runs after the selected model (ADR 0066).</summary>
    public const int MaximumHop = 4;

    public RunModelFallback(RunId fallbackOf, int hop, string sourceCode, IReadOnlyList<ModelFallbackCandidate> remaining)
    {
        _ = fallbackOf.Value;
        ArgumentNullException.ThrowIfNull(remaining);
        if (hop is < 1 or > MaximumHop) throw new ArgumentOutOfRangeException(nameof(hop));
        if (string.IsNullOrWhiteSpace(sourceCode) || sourceCode.Length > 64 || sourceCode.Any(char.IsControl))
            throw new ArgumentException("Invalid fallback source code.", nameof(sourceCode));
        if (remaining.Count > MaximumHop - hop || remaining.Any(item => item is null)
            || remaining.Select(item => item.Intent).Distinct().Count() != remaining.Count)
            throw new ArgumentException("Invalid remaining fallback chain.", nameof(remaining));
        FallbackOf = fallbackOf;
        Hop = hop;
        SourceCode = sourceCode;
        Remaining = remaining.ToArray();
    }

    public RunId FallbackOf { get; }
    public int Hop { get; }
    public string SourceCode { get; }
    public IReadOnlyList<ModelFallbackCandidate> Remaining { get; }

    public string SerializeRemaining() =>
        JsonSerializer.Serialize(Remaining
            .Select(item => new Entry(item.Intent.Backend, item.Intent.Model, item.ReasoningEffort)).ToArray());

    /// <summary>Reads a stored chain; throws <see cref="ArgumentException"/> when it is not one.</summary>
    public static IReadOnlyList<ModelFallbackCandidate> DeserializeRemaining(string json)
    {
        Entry[]? entries;
        try { entries = JsonSerializer.Deserialize<Entry[]>(json); }
        catch (JsonException error) { throw new ArgumentException("Invalid remaining fallback chain.", nameof(json), error); }
        if (entries is null || entries.Any(entry => entry is null))
            throw new ArgumentException("Invalid remaining fallback chain.", nameof(json));
        return entries.Select(entry => new ModelFallbackCandidate(
            new RunProviderIntent(entry.Backend, entry.Model), entry.ReasoningEffort)).ToArray();
    }

    // A chain stored before efforts were kept has no reasoning_effort: the provider default.
    private sealed record Entry(
        [property: JsonPropertyName("backend")] string Backend,
        [property: JsonPropertyName("model")] string Model,
        [property: JsonPropertyName("reasoning_effort"),
                   JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ReasoningEffort = null);
}
