using System.Text.Json;
using RuAgent.Protocol;

namespace RuApp.Services;

/// <summary>A ready-made plugin that ships with the app, one folder under <c>Assets\plugins</c>.</summary>
internal sealed record BundledPlugin(
    string Id,
    string Name,
    string? Description,
    string? Version,
    string Directory,
    bool HasSkills,
    bool HasInstructions,
    string Glyph,
    string? Tint,
    IReadOnlyList<string> Commands,
    string? Setup,
    string? Logo = null,
    BundledCredits? Credits = null,
    BundledLink? SetupLink = null,
    IReadOnlyList<BundledCredentialHint>? CredentialHints = null)
{
    /// <summary>It declares hooks or MCP servers, so Ru asks before they run (ADR 0044).</summary>
    public bool RunsCommands => Commands.Count > 0;
}

/// <summary>A labelled web link; only absolute https addresses are kept.</summary>
internal sealed record BundledLink(string Label, string Url);

/// <summary>
/// Who made what a bundled plugin ships and under which terms: the author of the software it wraps,
/// its licence, where to read the source, who packaged it for Ru, and any notices.
/// </summary>
internal sealed record BundledCredits(
    string Author,
    string? AuthorUrl,
    string? License,
    string? LicenseUrl,
    string? PackagedBy,
    IReadOnlyList<BundledLink> Links,
    IReadOnlyList<string> Notes);

/// <summary>What to call a Credential Manager entry a plugin reads, and what the user should put in it.</summary>
internal sealed record BundledCredentialHint(string Name, string Label, string? Help);

/// <summary>A titled shelf of the Marketplace.</summary>
internal sealed record BundledGroup(string Title, string? Description, IReadOnlyList<BundledPlugin> Plugins);

/// <summary>The Marketplace as laid out by <c>catalog.json</c>: an optional featured plugin and the shelves.</summary>
internal sealed record BundledCatalogView(BundledPlugin? Featured, IReadOnlyList<BundledGroup> Groups);

/// <summary>
/// The Marketplace's ready-made plugins (ADR 0044): plain folders that ship beside the app and
/// are copied into the user's plugins by the same import the Host already offers, so adding one
/// is the user's explicit click, lands switched off, and gives the catalog no execution
/// authority of its own. A folder with an invalid manifest is skipped, never shown half-valid.
/// <c>catalog.json</c> only decides presentation (featured plugin, shelves, icon and tint); it
/// never adds a plugin that has no valid folder.
/// </summary>
internal static partial class BundledPluginCatalog
{
    public const string LayoutFileName = "catalog.json";
    public const string DefaultGlyph = "";
    private const int MaxLayoutBytes = 64 * 1024;

    public static string DefaultRoot => Path.Combine(AppContext.BaseDirectory, "Assets", "plugins");

    public static IReadOnlyList<BundledPlugin> Load(string? root = null) => Read(root).Plugins;

    /// <summary>The shelves and featured plugin; a plugin no shelf names goes on a final "More" shelf.</summary>
    public static BundledCatalogView Layout(string? root = null)
    {
        var (plugins, layout) = Read(root);
        var byId = plugins.ToDictionary(item => item.Id, StringComparer.Ordinal);
        var placed = new HashSet<string>(StringComparer.Ordinal);
        var groups = new List<BundledGroup>();
        foreach (var group in layout?.Groups ?? [])
        {
            var members = (group.Plugins ?? [])
                .Where(id => byId.ContainsKey(id) && placed.Add(id))
                .Select(id => byId[id])
                .ToList();
            if (members.Count > 0 && !string.IsNullOrWhiteSpace(group.Title))
                groups.Add(new BundledGroup(group.Title.Trim(), group.Description?.Trim(), members));
        }

        var rest = plugins.Where(item => !placed.Contains(item.Id)).ToList();
        if (rest.Count > 0) groups.Add(new BundledGroup(groups.Count == 0 ? "Ready to use" : "More", null, rest));
        BundledPlugin? featured = layout?.Featured is { } id && byId.TryGetValue(id, out var found) ? found : null;
        return new BundledCatalogView(featured, groups);
    }

    private static (IReadOnlyList<BundledPlugin> Plugins, LayoutFile? Layout) Read(string? root)
    {
        root ??= DefaultRoot;
        if (!System.IO.Directory.Exists(root)) return ([], null);
        var layout = ReadLayout(Path.Combine(root, LayoutFileName));
        var found = new List<BundledPlugin>();
        foreach (var folder in new DirectoryInfo(root).EnumerateDirectories().OrderBy(item => item.Name, StringComparer.Ordinal))
        {
            if (folder.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
            var manifest = UserPlugins.ReadManifest(folder.FullName, out _);
            if (manifest is null || !string.Equals(manifest.Id, folder.Name, StringComparison.Ordinal)) continue;
            LayoutPlugin? style = null;
            layout?.Plugins?.TryGetValue(manifest.Id, out style);
            found.Add(new BundledPlugin(
                manifest.Id,
                manifest.Name,
                manifest.Description,
                manifest.Version,
                folder.FullName,
                System.IO.Directory.Exists(Path.Combine(folder.FullName, "skills")),
                File.Exists(Path.Combine(folder.FullName, "AGENTS.md")),
                string.IsNullOrEmpty(style?.Glyph) ? DefaultGlyph : style!.Glyph!,
                style?.Tint,
                CommandLines(folder.FullName),
                SetupFor(layout, manifest.Id)?.Text,
                LogoFile(folder.FullName),
                CreditsFor(layout, manifest.Id),
                LinkOf(SetupFor(layout, manifest.Id)?.Link),
                HintsFor(layout, manifest.Id)));
        }

        return (found, layout);
    }

    /// <summary>
    /// What the plugin would run, for the Details dialog: one line per MCP server ("server: command args")
    /// and a note when it has hooks. Read only to describe; the Host recomputes and approves the real surface.
    /// </summary>
    /// <summary>A plugin's own logo: <c>logo.svg</c> in its folder, small, drawn dark on a light tile.</summary>
    public static string? LogoFile(string directory)
    {
        var file = new FileInfo(Path.Combine(directory, "logo.svg"));
        return file.Exists && file.Length <= MaxLogoBytes && !file.Attributes.HasFlag(FileAttributes.ReparsePoint) ? file.FullName : null;
    }

    private const int MaxLogoBytes = 64 * 1024;

    private static List<string> CommandLines(string directory)
    {
        var lines = new List<string>();
        try
        {
            var mcp = new FileInfo(Path.Combine(directory, "mcp.json"));
            if (mcp.Exists && mcp.Length <= MaxLayoutBytes)
            {
                using var document = JsonDocument.Parse(File.ReadAllText(mcp.FullName));
                if (document.RootElement.TryGetProperty("servers", out var servers) && servers.ValueKind == JsonValueKind.Object)
                {
                    foreach (var server in servers.EnumerateObject())
                    {
                        var command = server.Value.TryGetProperty("command", out var value) ? value.GetString() : null;
                        var args = server.Value.TryGetProperty("args", out var list) && list.ValueKind == JsonValueKind.Array
                            ? string.Join(' ', list.EnumerateArray().Select(item => item.GetString()))
                            : string.Empty;
                        // A runtime token is Ru's own pinned download; show it as such rather than as a raw placeholder.
                        command = command is null ? null : RuntimeToken().Replace(command, "<$1, downloaded by Ru>");
                        lines.Add($"{server.Name}: {command} {args}".TrimEnd());
                    }
                }
            }

            if (File.Exists(Path.Combine(directory, "hooks.json"))) lines.Add("Hooks around tool calls (see hooks.json)");
        }
        catch (Exception error) when (error is IOException or JsonException or UnauthorizedAccessException)
        {
            lines.Add("Commands could not be read; Ru will show them before turning the plugin on.");
        }

        return lines;
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"\$\{ru_runtime:([a-z0-9-]+)\}")]
    private static partial System.Text.RegularExpressions.Regex RuntimeToken();

    private static LayoutSetup? SetupFor(LayoutFile? layout, string id) =>
        layout?.Setup is { } setup && setup.TryGetValue(id, out var entry) ? entry : null;

    private static BundledCredits? CreditsFor(LayoutFile? layout, string id)
    {
        if (layout?.Credits is not { } all || !all.TryGetValue(id, out var credits) || string.IsNullOrWhiteSpace(credits.Author)) return null;
        return new BundledCredits(
            credits.Author.Trim(),
            HttpsUrl(credits.AuthorUrl),
            credits.License,
            HttpsUrl(credits.LicenseUrl),
            credits.PackagedBy,
            (credits.Links ?? []).Select(LinkOf).OfType<BundledLink>().ToList(),
            (credits.Notes ?? []).Where(note => !string.IsNullOrWhiteSpace(note)).ToList());
    }

    private static List<BundledCredentialHint> HintsFor(LayoutFile? layout, string id) =>
        layout?.Credentials is { } all && all.TryGetValue(id, out var hints)
            ? hints.Where(pair => !string.IsNullOrWhiteSpace(pair.Value.Label))
                .Select(pair => new BundledCredentialHint(pair.Key, pair.Value.Label!.Trim(), pair.Value.Help?.Trim())).ToList()
            : [];

    private static BundledLink? LinkOf(LayoutLink? link) =>
        link is not null && !string.IsNullOrWhiteSpace(link.Label) && HttpsUrl(link.Url) is { } url ? new BundledLink(link.Label.Trim(), url) : null;

    /// <summary>The address if it is an absolute https URL, else null: a catalog never opens anything else.</summary>
    private static string? HttpsUrl(string? value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps ? uri.AbsoluteUri : null;

    private static LayoutFile? ReadLayout(string path)
    {
        try
        {
            var file = new FileInfo(path);
            if (!file.Exists || file.Length > MaxLayoutBytes) return null;
            return JsonSerializer.Deserialize<LayoutFile>(File.ReadAllText(path), LayoutJson);
        }
        catch (Exception error) when (error is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static readonly JsonSerializerOptions LayoutJson = new() { PropertyNameCaseInsensitive = true };

    private sealed record LayoutFile(
        string? Featured,
        Dictionary<string, LayoutPlugin>? Plugins,
        List<LayoutGroup>? Groups,
        Dictionary<string, LayoutSetup>? Setup,
        Dictionary<string, LayoutCredits>? Credits,
        Dictionary<string, Dictionary<string, LayoutCredentialHint>>? Credentials);

    private sealed record LayoutCredentialHint(string? Label, string? Help);

    private sealed record LayoutSetup(string? Text, LayoutLink? Link);

    private sealed record LayoutLink(string Label, string Url);

    private sealed record LayoutCredits(
        string Author,
        string? AuthorUrl,
        string? License,
        string? LicenseUrl,
        string? PackagedBy,
        List<LayoutLink>? Links,
        List<string>? Notes);

    private sealed record LayoutPlugin(string? Glyph, string? Tint);

    private sealed record LayoutGroup(string Title, string? Description, List<string>? Plugins);
}
