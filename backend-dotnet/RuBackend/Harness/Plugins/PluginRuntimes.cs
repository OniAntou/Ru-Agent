using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace RuBackend.Harness.Plugins;

/// <summary>
/// One program a plugin's MCP server may run, pinned in Host code (ADR 0044 amendment): where it comes
/// from, how big it is, the SHA-256 of the archive, and who must have signed its executables (null when the
/// publisher does not code-sign, so the SHA-256 pin alone vouches for the bytes). A plugin
/// can only name a runtime (<c>${ru_runtime:name}</c> in its <c>mcp.json</c>); it can never supply a URL
/// or a hash, so no plugin, imported or drafted by an agent, can make Ru download a program.
/// </summary>
public sealed record PluginRuntimePin(
    string Name,
    string Title,
    string Version,
    Architecture Architecture,
    Uri Url,
    long Bytes,
    string Sha256,
    string? SignerName,
    string ExecutableName,
    long MaxUnpackedBytes)
{
    /// <summary>Folder name of this exact build under the runtime's folder.</summary>
    public string Slug => $"{Version}-{Architecture.ToString().ToLowerInvariant()}";

    /// <summary>The release page a person can read before agreeing.</summary>
    public string Source => $"{Url.Host}{string.Join('/', Url.AbsolutePath.Split('/').Take(3))}";
}

/// <summary>The runtimes Ru knows how to fetch, where they live, and how plugins refer to them.</summary>
public static partial class PluginRuntimes
{
    private const string TokenPrefix = "${ru_runtime:";

    /// <summary>Hosts a runtime download may be redirected to; GitHub serves release assets from these.</summary>
    public static readonly IReadOnlyList<string> AllowedHosts =
        ["github.com", "release-assets.githubusercontent.com", "objects.githubusercontent.com"];

    /// <summary>
    /// Cua Driver, built by Cua AI, Inc. (MIT): the release asset's size and SHA-256 are the digest GitHub
    /// published for <c>cua-driver-rs-v0.70.2</c>. The x64 build was verified end to end (hash, Authenticode,
    /// <c>mcp</c> over stdio); the arm64 pin comes from the same release and has not been run.
    /// </summary>
    private static readonly PluginRuntimePin[] Pins =
    [
        new("cua-driver", "Cua Driver", "0.70.2", Architecture.X64,
            new Uri("https://github.com/trycua/cua/releases/download/cua-driver-rs-v0.70.2/cua-driver-rs-0.70.2-windows-x86_64.zip"),
            32_942_191, "a47d9160e985849ceaabea71e3e9e0ef88e1daab27241d22a1f5d357df074a7f",
            "Cua AI, Inc.", "cua-driver.exe", 256L * 1024 * 1024),
        new("cua-driver", "Cua Driver", "0.70.2", Architecture.Arm64,
            new Uri("https://github.com/trycua/cua/releases/download/cua-driver-rs-v0.70.2/cua-driver-rs-0.70.2-windows-arm64.zip"),
            30_677_358, "f856b85ac3eaad38f2568d60d8866c2d49eae808f587ab8411f6c1cab36b3f65",
            "Cua AI, Inc.", "cua-driver.exe", 256L * 1024 * 1024),
        // GitHub's official MCP server (github/github-mcp-server, MIT), stable release v2.3.0. The size and SHA-256 are the
        // digests GitHub published for the release assets. The executable is not Authenticode-signed (checked: NotSigned),
        // so only the SHA-256 pin applies. The x64 build was run end to end (`stdio --read-only`: initialize and 27 tools).
        new("github-mcp-server", "GitHub MCP Server", "2.3.0", Architecture.X64,
            new Uri("https://github.com/github/github-mcp-server/releases/download/v2.3.0/github-mcp-server_Windows_x86_64.zip"),
            9_844_592, "15b658171f82622975f9d72037c7ad1ce8a5124cd1d516925c19c908a5b646d8",
            null, "github-mcp-server.exe", 128L * 1024 * 1024),
        new("github-mcp-server", "GitHub MCP Server", "2.3.0", Architecture.Arm64,
            new Uri("https://github.com/github/github-mcp-server/releases/download/v2.3.0/github-mcp-server_Windows_arm64.zip"),
            8_874_240, "0476af53024a9d9256737592b1e4b70cfb7bd815fd9d43cec4213b6b74856abf",
            null, "github-mcp-server.exe", 128L * 1024 * 1024),
    ];

    [GeneratedRegex(@"\$\{ru_runtime:([a-z][a-z0-9-]{0,31})\}")]
    private static partial Regex TokenPattern();

    public static string Root(string? localApplicationDataRoot = null) =>
        Path.Combine(localApplicationDataRoot ?? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Ru", "runtimes");

    /// <summary>The pin for this CPU, or null when Ru has no build of that runtime for it.</summary>
    public static PluginRuntimePin? For(string name, Architecture? architecture = null)
    {
        var wanted = architecture ?? RuntimeInformation.OSArchitecture;
        return Pins.FirstOrDefault(pin => pin.Name == name && pin.Architecture == wanted);
    }

    /// <summary>Whether any pin of this name exists, for any CPU.</summary>
    public static bool IsKnown(string name) => Pins.Any(pin => pin.Name == name);

    public static string Directory(PluginRuntimePin pin, string? localApplicationDataRoot = null) =>
        Path.Combine(Root(localApplicationDataRoot), pin.Name, pin.Slug);

    /// <summary>The runtime names a piece of configuration refers to, in order of first use.</summary>
    public static IReadOnlyList<string> ReferencedNames(params string?[] texts) =>
        texts.Where(text => text is not null)
            .SelectMany(text => TokenPattern().Matches(text!).Select(match => match.Groups[1].Value))
            .Distinct(StringComparer.Ordinal)
            .ToArray();

    /// <summary>Replaces each known token with its runtime folder; a token with no pin for this CPU is left as written.</summary>
    public static string Expand(string text, string? localApplicationDataRoot = null, Architecture? architecture = null) =>
        TokenPattern().Replace(text, match =>
            For(match.Groups[1].Value, architecture) is { } pin ? Directory(pin, localApplicationDataRoot) : match.Value);

    /// <summary>Whether text still holds a token after expansion.</summary>
    public static bool HasToken(string text) => text.Contains(TokenPrefix, StringComparison.Ordinal);
}
