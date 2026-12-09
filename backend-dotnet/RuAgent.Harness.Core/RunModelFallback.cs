using System.Text.Json;
using System.Text.Json.Serialization;

namespace RuAgent.Harness.Core;

/// <summary>
/// What makes a root run the model fallback of another (ADR 0066): the failed run it continues,
/// its place in the chain (1 or 2), the code that ended that run, and the models still left to
/// try after this one, in the user's order.
/// </summary>
public sealed record RunModelFallback
{
    public const int MaximumHop = 2;

    public RunModelFallback(RunId fallbackOf, int hop, string sourceCode, IReadOnlyList<RunProviderIntent> remaining)
    {
        _ = fallbackOf.Value;
        ArgumentNullException.ThrowIfNull(remaining);
        if (hop is < 1 or > MaximumHop) throw new ArgumentOutOfRangeException(nameof(hop));
        if (string.IsNullOrWhiteSpace(sourceCode) || sourceCode.Length > 64 || sourceCode.Any(char.IsControl))
            throw new ArgumentException("Invalid fallback source code.", nameof(sourceCode));
        if (remaining.Count > MaximumHop - hop || remaining.Distinct().Count() != remaining.Count)
            throw new ArgumentException("Invalid remaining fallback chain.", nameof(remaining));
        FallbackOf = fallbackOf;
        Hop = hop;
        SourceCode = sourceCode;
        Remaining = remaining.ToArray();
    }

    public RunId FallbackOf { get; }
    public int Hop { get; }
    public string SourceCode { get; }
    public IReadOnlyList<RunProviderIntent> Remaining { get; }

    public string SerializeRemaining() =>
        JsonSerializer.Serialize(Remaining.Select(item => new Entry(item.Backend, item.Model)).ToArray());

    /// <summary>Reads a stored chain; throws <see cref="ArgumentException"/> when it is not one.</summary>
    public static IReadOnlyList<RunProviderIntent> DeserializeRemaining(string json)
    {
        Entry[]? entries;
        try { entries = JsonSerializer.Deserialize<Entry[]>(json); }
        catch (JsonException error) { throw new ArgumentException("Invalid remaining fallback chain.", nameof(json), error); }
        if (entries is null || entries.Any(entry => entry is null))
            throw new ArgumentException("Invalid remaining fallback chain.", nameof(json));
        return entries.Select(entry => new RunProviderIntent(entry.Backend, entry.Model)).ToArray();
    }

    private sealed record Entry(
        [property: JsonPropertyName("backend")] string Backend,
        [property: JsonPropertyName("model")] string Model);
}
