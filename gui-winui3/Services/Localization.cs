using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace RuApp.Services;

/// <summary>
/// The UI's string catalog, loaded from the embedded Localization/*.json resources.
/// The language can change at runtime (Settings > Appearance): named properties notify
/// x:Bind labels and <see cref="SetLanguage"/> raises them together. Only the strings
/// migrated so far live here; unmigrated views still carry their English literals.
/// </summary>
public sealed partial class Localization : INotifyPropertyChanged
{
    public const string English = "en-US";
    public const string Vietnamese = "vi-VN";
    public const string Chinese = "zh-CN";
    private static readonly string[] Languages = [English, Vietnamese, Chinese];
    private static readonly string[] NotifiedProperties =
    [
        nameof(NavNewChat), nameof(NavCustomize), nameof(NavChat), nameof(NavSettings),
        nameof(SidebarShow), nameof(SidebarHide), nameof(SidebarResize),
    ];

    public static Localization Instance { get; } = new(English);

    private IReadOnlyDictionary<string, string> _strings;
    private readonly IReadOnlyDictionary<string, string> _fallback;

    public Localization() : this(English)
    {
    }

    public Localization(string language)
    {
        Language = NormalizeLanguage(language);
        _fallback = Load(English);
        _strings = Load(Language);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Language { get; private set; }

    public static IReadOnlyList<string> SupportedLanguages => Languages;

    public static string NormalizeLanguage(string? language) =>
        Languages.FirstOrDefault(candidate => string.Equals(candidate, language?.Trim(), StringComparison.OrdinalIgnoreCase))
        ?? English;

    public void SetLanguage(string? language)
    {
        var next = NormalizeLanguage(language);
        if (string.Equals(next, Language, StringComparison.Ordinal)) return;
        Language = next;
        _strings = Load(next);
        foreach (var property in NotifiedProperties)
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
        foreach (var property in GeneratedProperties)
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
    }

    public string Get(string key)
    {
        if (_strings.TryGetValue(key, out var value)) return value;
        return _fallback.TryGetValue(key, out var fallback) ? fallback : key;
    }

    public string Format(string key, params object[] args) =>
        string.Format(CultureInfo.InvariantCulture, Get(key), args);

    /// <summary>Translates a runtime English string when the catalog already has it.</summary>
    public string T(string english)
    {
        foreach (var pair in _fallback)
            if (string.Equals(pair.Value, english, StringComparison.Ordinal)) return Get(pair.Key);
        return english;
    }

    public string NavNewChat => Get("nav.newChat");
    public string NavCustomize => Get("nav.customize");
    public string NavChat => Get("nav.chat");
    public string NavSettings => Get("nav.settings");
    public string SidebarShow => Get("sidebar.show");
    public string SidebarHide => Get("sidebar.hide");
    public string SidebarResize => Get("sidebar.resize");

    private static IReadOnlyDictionary<string, string> Load(string language)
    {
        var assembly = typeof(Localization).Assembly;
        var resource = assembly.GetManifestResourceNames()
            .FirstOrDefault(name => name.EndsWith("." + language + ".json", StringComparison.OrdinalIgnoreCase));
        if (resource is null) return new Dictionary<string, string>(StringComparer.Ordinal);
        using var stream = assembly.GetManifestResourceStream(resource);
        if (stream is null) return new Dictionary<string, string>(StringComparer.Ordinal);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return JsonSerializer.Deserialize<Dictionary<string, string>>(reader.ReadToEnd())
            ?? new Dictionary<string, string>(StringComparer.Ordinal);
    }
}
