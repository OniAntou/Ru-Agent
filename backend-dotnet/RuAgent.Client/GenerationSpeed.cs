using System.Globalization;
using System.Text.Json;

namespace RuAgent.Client;

/// <summary>
/// Tokens per second from the backend's per-request <c>generation_ms</c>, summed over the
/// requests that were timed. A request nobody timed adds nothing, so a speed is never guessed.
/// </summary>
public sealed class GenerationSpeed
{
    /// <summary>Shorter than this is a burst, not a speed.</summary>
    public const int MinMilliseconds = 300;

    /// <summary>Fewer tokens than this say nothing about speed.</summary>
    public const int MinTokens = 5;

    private readonly object _gate = new();
    private long _tokens;
    private long _milliseconds;

    /// <summary>Reads the output tokens and generation time of one usage payload.</summary>
    public static bool TryRead(string content, out int outputTokens, out int generationMs)
    {
        outputTokens = 0; generationMs = 0;
        try
        {
            using var document = JsonDocument.Parse(content);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return false;
            int? Count(string name) => root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number
                && value.TryGetInt32(out var count) && count >= 0 ? count : null;
            if (Count("output_tokens") is not { } tokens || Count("generation_ms") is not { } ms) return false;
            outputTokens = tokens;
            generationMs = ms;
            return true;
        }
        catch (JsonException) { return false; }
    }

    /// <summary>Counts one timed request; bursts and handfuls of tokens are left out.</summary>
    public void Add(int outputTokens, int generationMs)
    {
        if (outputTokens < MinTokens || generationMs < MinMilliseconds) return;
        lock (_gate)
        {
            _tokens += outputTokens;
            _milliseconds += generationMs;
        }
    }

    public void Reset()
    {
        lock (_gate)
        {
            _tokens = 0;
            _milliseconds = 0;
        }
    }

    /// <summary>Tokens per second over everything counted, or null when nothing was timed.</summary>
    public double? TokensPerSecond
    {
        get
        {
            lock (_gate) return _milliseconds > 0 ? _tokens * 1000d / _milliseconds : null;
        }
    }

    /// <summary>"62 tok/s", with one decimal under ten.</summary>
    public static string Format(double rate) =>
        (rate < 10 ? rate.ToString("0.0", CultureInfo.InvariantCulture)
            : Math.Round(rate).ToString("0", CultureInfo.InvariantCulture)) + " tok/s";
}
