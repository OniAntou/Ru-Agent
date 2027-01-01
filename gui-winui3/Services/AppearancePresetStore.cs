using System.Text.Json;

namespace RuApp.Services;

/// <summary>A named look: colors, fonts, text size, corners and layout. Never a background.</summary>
public sealed record AppearancePreset(string Name, AppearancePreferences Look);

/// <summary>
/// The user's saved looks (<c>%LOCALAPPDATA%\Ru\appearance-presets.json</c>) and the
/// built-in ones. A preset holds everything <see cref="AppearancePreferences"/> does
/// except the background and panel opacity, which name a file in this machine's library;
/// applying one never touches the background. The theme (light or dark) is chosen
/// separately, and the color sets already carry both.
/// </summary>
public sealed class AppearancePresetStore
{
    public const int MaximumPresets = 20;
    public const int MaximumNameLength = 40;

    public static IReadOnlyList<AppearancePreset> BuiltIn { get; } =
    [
        new("Compact", new AppearancePreferences { FontScale = 0.9, CornerStyle = AppearanceCornerStyle.Square }),
        new("Comfortable", new AppearancePreferences { FontScale = 1.1, CornerStyle = AppearanceCornerStyle.Round }),
        new("Large text", new AppearancePreferences { FontScale = 1.25 }),
        new("Minimal", new AppearancePreferences { ShowMessageRail = false }),
    ];

    private sealed record PresetFile(List<AppearancePreset>? Presets);

    private readonly string _filePath;

    public AppearancePresetStore(string? filePath = null)
    {
        _filePath = filePath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Ru",
            "appearance-presets.json");
    }

    /// <summary>A name trimmed to one line of at most <see cref="MaximumNameLength"/> characters, or null when nothing usable is left.</summary>
    public static string? NormalizeName(string? name)
    {
        if (name is null) return null;
        var cleaned = new string(name.Where(c => !char.IsControl(c)).ToArray());
        cleaned = string.Join(' ', cleaned.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        if (cleaned.Length > MaximumNameLength) cleaned = cleaned[..MaximumNameLength].TrimEnd();
        return cleaned.Length == 0 ? null : cleaned;
    }

    public static bool IsBuiltIn(string name) =>
        BuiltIn.Any(preset => string.Equals(preset.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>The current look under a name, without the background.</summary>
    public static AppearancePreset Capture(string name, AppearancePreferences current) =>
        new(name, current.Sanitized() with
        {
            BackgroundKind = AppearanceBackgroundKind.None,
            BackgroundFile = null,
            BackgroundFit = AppearanceBackgroundFit.Fill,
            PanelOpacity = AppearancePreferences.DefaultPanelOpacity,
        });

    /// <summary>The preferences after applying a preset: its look, with this machine's background kept.</summary>
    public static AppearancePreferences Apply(AppearancePreferences current, AppearancePreset preset) =>
        preset.Look.Sanitized() with
        {
            BackgroundKind = current.BackgroundKind,
            BackgroundFile = current.BackgroundFile,
            BackgroundFit = current.BackgroundFit,
            PanelOpacity = current.PanelOpacity,
            Language = current.Language,
        };

    /// <summary>
    /// Adds or replaces a preset by name (case-insensitive). A built-in name, an empty
    /// name or a full list returns null.
    /// </summary>
    public static IReadOnlyList<AppearancePreset>? With(IReadOnlyList<AppearancePreset> presets, string? name, AppearancePreferences current)
    {
        if (NormalizeName(name) is not { } clean || IsBuiltIn(clean)) return null;
        var next = presets.Where(p => !string.Equals(p.Name, clean, StringComparison.OrdinalIgnoreCase)).ToList();
        if (next.Count >= MaximumPresets) return null;
        next.Add(Capture(clean, current));
        return next;
    }

    public IReadOnlyList<AppearancePreset> Load()
    {
        try
        {
            if (!File.Exists(_filePath) || PreferenceFile.ReadOrNull(_filePath) is not { } bytes) return [];
            return Parse(bytes);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>Reads a presets document; every name and look passes the same gates as a typed or imported one.</summary>
    public static IReadOnlyList<AppearancePreset> Parse(ReadOnlySpan<byte> json)
    {
        if (json.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF])) json = json[3..];
        try
        {
            using var document = JsonDocument.Parse(json.ToArray());
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var result = new List<AppearancePreset>();
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty("presets", out var list)
                || list.ValueKind != JsonValueKind.Array) return result;
            foreach (var element in list.EnumerateArray())
            {
                // One bad entry must not discard the rest of the list.
                var preset = ReadPreset(element);
                if (preset is null || NormalizeName(preset.Name) is not { } name) continue;
                if (IsBuiltIn(name) || !seen.Add(name)) continue;
                result.Add(Capture(name, preset.Look));
                if (result.Count == MaximumPresets) break;
            }

            return result;
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or ArgumentException)
        {
            return [];
        }
    }

    private static AppearancePreset? ReadPreset(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object) return null;
        try
        {
            if (!element.TryGetProperty("name", out var name) || name.ValueKind != JsonValueKind.String) return null;
            if (!element.TryGetProperty("look", out var look) || look.ValueKind != JsonValueKind.Object) return null;
            var preferences = look.Deserialize<AppearancePreferences>(AppearancePreferenceStore.JsonOptions);
            return preferences is null ? null : new AppearancePreset(name.GetString()!, preferences.Sanitized());
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or ArgumentException)
        {
            return null;
        }
    }

    public bool TrySave(IReadOnlyList<AppearancePreset> presets)
    {
        var directory = Path.GetDirectoryName(_filePath);
        if (string.IsNullOrWhiteSpace(directory)) return false;
        var temporaryPath = $"{_filePath}.{Guid.NewGuid():N}.tmp";
        try
        {
            Directory.CreateDirectory(directory);
            File.WriteAllText(temporaryPath, JsonSerializer.Serialize(new PresetFile([.. presets]), AppearancePreferenceStore.JsonOptions));
            File.Move(temporaryPath, _filePath, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            return false;
        }
        finally
        {
            try { if (File.Exists(temporaryPath)) File.Delete(temporaryPath); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }
}
