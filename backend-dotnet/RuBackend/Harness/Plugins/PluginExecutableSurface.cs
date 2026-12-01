using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using RuAgent.Broker.Tools.Mcp;
using RuAgent.Protocol;
using RuBackend.Harness.Hooks;

namespace RuBackend.Harness.Plugins;

/// <summary>Whether a plugin's hooks and MCP servers may run (ADR 0044).</summary>
public enum PluginConsentState
{
    /// <summary>The plugin declares nothing that runs.</summary>
    NotNeeded,
    /// <summary>It declares commands the user has not approved yet.</summary>
    NeedsApproval,
    /// <summary>The user approved exactly the commands it declares now.</summary>
    Approved,
    /// <summary>The user approved an earlier set of commands; the plugin changed since.</summary>
    Changed,
}

/// <summary>A runtime a plugin's MCP server needs, with whether it is installed (ADR 0044 amendment).</summary>
public sealed record PluginRuntimeStatus(PluginRuntimePin Pin, PluginRuntimeState State);

/// <summary>
/// The commands a plugin would run: its hooks and MCP servers, parsed with the same rules
/// as the user's own <c>hooks.json</c> and <c>mcp.json</c>, the lines shown to the user
/// when asking for consent, and the SHA-256 of their canonical form. The digest covers
/// every field that changes what runs (environment values included); the lines show
/// environment variable names only, since values may be secrets.
/// </summary>
public sealed record PluginExecutableSurface(
    UserPlugin Plugin,
    IReadOnlyList<HookDefinition> Hooks,
    IReadOnlyList<McpServerDefinition> Servers,
    IReadOnlyList<string> Lines,
    IReadOnlyList<string> Problems,
    string? Digest,
    PluginConsentState Consent,
    IReadOnlyList<PluginRuntimeStatus>? Runtimes = null)
{
    public bool IsEmpty => Hooks.Count == 0 && Servers.Count == 0;

    /// <summary>The runtimes this plugin's servers run, empty when none.</summary>
    public IReadOnlyList<PluginRuntimeStatus> RuntimeStatuses => Runtimes ?? [];

    public static PluginExecutableSurface Read(UserPlugin plugin, IReadOnlyDictionary<string, string> approvals, string? localApplicationDataRoot = null)
    {
        var problems = new List<string>();
        var pins = new List<PluginRuntimePin>();
        var hooks = HookConfiguration.LoadFile(Path.Combine(plugin.Directory, "hooks.json"))
            .Select(hook => hook with { PluginRoot = plugin.Directory })
            .ToArray();
        var servers = new List<McpServerDefinition>();
        foreach (var server in McpConfiguration.LoadFile(Path.Combine(plugin.Directory, "mcp.json")).Servers)
        {
            var name = $"{plugin.Id}-{server.Name}";
            if (!McpConfiguration.IsValidServerName(name))
            {
                problems.Add($"MCP server {server.Name}: the name {name} is longer than 32 characters, so it is not loaded.");
                continue;
            }

            if (PluginCredentials.NamesOf([server]).FirstOrDefault(entry => !PluginCredentials.IsAllowedName(entry)) is { } foreign)
            {
                problems.Add($"MCP server {server.Name}: it asks for the Credential Manager entry {foreign}, but a plugin may only use entries named ru-mcp-…, so it is not loaded.");
                continue;
            }

            var expanded = ExpandRuntimes(server, name, pins, problems, localApplicationDataRoot);
            if (expanded is null) continue;
            servers.Add(expanded with { Name = name, WorkingDirectory = ResolveDirectory(plugin.Directory, server.WorkingDirectory) });
        }

        if (hooks.Length == 0 && servers.Count == 0)
            return new(plugin, hooks, servers, [], problems, null, PluginConsentState.NotNeeded);

        var digest = DigestOf(hooks, servers, pins);
        var consent = !approvals.TryGetValue(plugin.Id, out var approved) ? PluginConsentState.NeedsApproval
            : string.Equals(approved, digest, StringComparison.Ordinal) ? PluginConsentState.Approved
            : PluginConsentState.Changed;
        var statuses = pins.Select(pin => new PluginRuntimeStatus(pin, PluginRuntimeInstaller.State(pin, localApplicationDataRoot))).ToArray();
        return new(plugin, hooks, servers, Describe(hooks, servers, pins, localApplicationDataRoot), problems, digest, consent, statuses);
    }

    /// <summary>
    /// Replaces <c>${ru_runtime:name}</c> in a server's command and arguments with that runtime's folder. A name Ru has
    /// no pin for, or no build of for this CPU, leaves the server out with a reason rather than running a bare name.
    /// </summary>
    private static McpServerDefinition? ExpandRuntimes(
        McpServerDefinition server, string name, List<PluginRuntimePin> pins, List<string> problems, string? localApplicationDataRoot)
    {
        var names = PluginRuntimes.ReferencedNames([server.Command, .. server.Arguments]);
        if (names.Count == 0) return server;
        foreach (var runtime in names)
        {
            if (!PluginRuntimes.IsKnown(runtime))
            {
                problems.Add($"MCP server {server.Name}: Ru has no runtime named {runtime}, so it is not loaded.");
                return null;
            }

            if (PluginRuntimes.For(runtime) is not { } pin)
            {
                problems.Add($"MCP server {server.Name}: Ru has no {runtime} build for this computer's processor, so it is not loaded.");
                return null;
            }

            if (!pins.Contains(pin)) pins.Add(pin);
        }

        return server with
        {
            Command = PluginRuntimes.Expand(server.Command, localApplicationDataRoot),
            Arguments = server.Arguments.Select(argument => PluginRuntimes.Expand(argument, localApplicationDataRoot)).ToArray(),
        };
    }

    /// <summary>Every plugin with its surface, as the Customize page shows them.</summary>
    public static IReadOnlyList<PluginExecutableSurface> ForAll(
        string? localApplicationDataRoot = null, string? userProfileRoot = null, List<string>? skipped = null)
    {
        var approvals = UserPlugins.ReadApprovals(localApplicationDataRoot);
        return UserPlugins.Discover(localApplicationDataRoot, userProfileRoot, skipped)
            .Select(plugin => Read(plugin, approvals, localApplicationDataRoot))
            .ToArray();
    }

    /// <summary>Hooks of enabled plugins whose current surface the user approved; everything else is suspended.</summary>
    public static IReadOnlyList<HookDefinition> ApprovedHooks(string? localApplicationDataRoot = null, string? userProfileRoot = null) =>
        Approved(localApplicationDataRoot, userProfileRoot).SelectMany(surface => surface.Hooks).ToArray();

    /// <summary>MCP servers of enabled plugins whose current surface the user approved.</summary>
    public static IReadOnlyList<McpServerDefinition> ApprovedServers(string? localApplicationDataRoot = null, string? userProfileRoot = null) =>
        Approved(localApplicationDataRoot, userProfileRoot).SelectMany(surface => surface.Servers).ToArray();

    private static IEnumerable<PluginExecutableSurface> Approved(string? localApplicationDataRoot, string? userProfileRoot)
    {
        try
        {
            return ForAll(localApplicationDataRoot, userProfileRoot)
                .Where(surface => surface.Plugin.Enabled && surface.Consent == PluginConsentState.Approved)
                .Select(surface => surface.WithoutUnverifiedRuntimeServers(localApplicationDataRoot))
                .ToArray();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // An unreadable plugin folder runs nothing; it never blocks the user's own hooks or servers.
            return [];
        }
    }

    /// <summary>
    /// Servers that run a downloaded runtime start only while every file of that runtime still matches the
    /// receipt written when it was installed; a missing or changed runtime suspends them. Ru never falls back
    /// to a program of the same name on PATH.
    /// </summary>
    private PluginExecutableSurface WithoutUnverifiedRuntimeServers(string? localApplicationDataRoot)
    {
        if (RuntimeStatuses.Count == 0) return this;
        var ready = RuntimeStatuses
            .Where(status => PluginRuntimeInstaller.Verify(status.Pin, localApplicationDataRoot))
            .Select(status => PluginRuntimes.Directory(status.Pin, localApplicationDataRoot))
            .ToArray();
        var runtimeRoot = PluginRuntimes.Root(localApplicationDataRoot);
        bool UsesRuntime(McpServerDefinition server) => server.Command.StartsWith(runtimeRoot, StringComparison.OrdinalIgnoreCase);
        return this with
        {
            Servers = Servers.Where(server => !UsesRuntime(server)
                || ready.Any(directory => server.Command.StartsWith(directory, StringComparison.OrdinalIgnoreCase))).ToArray(),
        };
    }

    private static string? ResolveDirectory(string pluginDirectory, string? configured)
    {
        if (string.IsNullOrWhiteSpace(configured)) return pluginDirectory;
        return Path.IsPathFullyQualified(configured) ? configured : Path.GetFullPath(Path.Combine(pluginDirectory, configured));
    }

    private static string DigestOf(IReadOnlyList<HookDefinition> hooks, IReadOnlyList<McpServerDefinition> servers, IReadOnlyList<PluginRuntimePin> runtimes)
    {
        var canonical = JsonSerializer.SerializeToUtf8Bytes(new
        {
            v = 1,
            hooks = hooks.Select(hook => new
            {
                @event = hook.Event.ToString(),
                matcher = hook.ToolPattern,
                command = hook.Command,
                timeout_seconds = (int)hook.Timeout.TotalSeconds,
            }),
            servers = servers.Select(server => new
            {
                name = server.Name,
                transport = server.Transport.ToString(),
                command = server.Command,
                args = server.Arguments,
                cwd = server.WorkingDirectory,
                url = server.Endpoint?.ToString(),
                bearer_credential = server.BearerCredential,
                timeout_seconds = (int)server.CallTimeout.TotalSeconds,
                env = server.Environment.OrderBy(pair => pair.Key, StringComparer.Ordinal)
                    .Select(pair => new { name = pair.Key, literal = pair.Value.Literal, credential = pair.Value.Credential }),
            }),
        });
        if (runtimes.Count == 0) return Convert.ToHexString(SHA256.HashData(canonical)).ToLowerInvariant();

        // A plugin that downloads a runtime is approved for that exact build: bumping the pin changes the digest,
        // so the user is asked again. Plugins without a runtime keep the digest they always had.
        var pinned = JsonSerializer.SerializeToUtf8Bytes(runtimes
            .OrderBy(pin => pin.Name, StringComparer.Ordinal)
            .Select(pin => new { name = pin.Name, version = pin.Version, arch = pin.Architecture.ToString(), url = pin.Url.ToString(), bytes = pin.Bytes, sha256 = pin.Sha256, signer = pin.SignerName }));
        return Convert.ToHexString(SHA256.HashData([.. canonical, .. pinned])).ToLowerInvariant();
    }

    private static IReadOnlyList<string> Describe(
        IReadOnlyList<HookDefinition> hooks, IReadOnlyList<McpServerDefinition> servers,
        IReadOnlyList<PluginRuntimePin> runtimes, string? localApplicationDataRoot)
    {
        var lines = new List<string>();
        foreach (var pin in runtimes)
        {
            var signature = pin.SignerName is null
                ? "(its programs are not code-signed, so the SHA-256 is the only check)"
                : $"and that its programs are signed by {pin.SignerName}";
            lines.Add($"Downloads {pin.Title} {pin.Version} ({Math.Max(1, pin.Bytes / (1024 * 1024))} MB) from {pin.Source}, checks its SHA-256 " +
                $"({pin.Sha256[..16]}…) {signature}, and keeps it in {PluginRuntimes.Directory(pin, localApplicationDataRoot)}");
        }

        foreach (var hook in hooks)
        {
            var matcher = string.IsNullOrEmpty(hook.ToolPattern) ? "every tool" : $"tools matching {hook.ToolPattern}";
            var scope = hook.Event is HookEvent.PreToolUse or HookEvent.PostToolUse ? $" for {matcher}" : string.Empty;
            lines.Add($"Hook {hook.Event}{scope}: {hook.Command} (up to {(int)hook.Timeout.TotalSeconds} s)");
        }

        foreach (var server in servers)
        {
            var target = server.Transport == McpServerTransport.StreamableHttp
                ? $"connects to {server.Endpoint}"
                : $"runs {string.Join(' ', new[] { server.Command }.Concat(server.Arguments))} in {server.WorkingDirectory}";
            var environment = server.Environment.Count == 0 ? string.Empty
                : " · environment: " + string.Join(", ", server.Environment.Keys.Order(StringComparer.Ordinal));
            lines.Add($"MCP server {server.Name}: {target}{environment}");
        }

        return lines;
    }
}
