using System.Text.RegularExpressions;
using RuAgent.Broker.Tools.Mcp;
using RuBackend.Business.Settings;

namespace RuBackend.Harness.Plugins;

/// <summary>
/// The secrets a plugin's MCP servers read from Windows Credential Manager (ADR 0044 amendment). A plugin may only
/// name entries that start with <c>ru-mcp-</c>, the same prefix the MCP documentation uses, so it can never ask Ru to
/// hand it another program's or a provider's key. The user stores a value from the plugin's page; the Host writes only
/// an entry the plugin's current servers declare, never reads one back to a client, and the model has no route here.
/// </summary>
public sealed partial class PluginCredentials(IWindowsCredentialApi api)
{
    public const string Prefix = "ru-mcp-";
    public const string UserName = "mcp";
    public const int MaxSecretCharacters = 1024;

    [GeneratedRegex("^ru-mcp-[a-z0-9][a-z0-9-]{0,47}$")]
    private static partial Regex NamePattern();

    public static bool IsAllowedName(string? name) => name is not null && NamePattern().IsMatch(name);

    /// <summary>Every credential entry name a server uses, in order of first use.</summary>
    public static IReadOnlyList<string> NamesOf(IEnumerable<McpServerDefinition> servers) =>
        servers.SelectMany(server => server.Environment.Values.Select(value => value.Credential).Append(server.BearerCredential))
            .OfType<string>()
            .Distinct(StringComparer.Ordinal)
            .ToArray();

    public bool IsStored(string name) => IsAllowedName(name) && api.Read(name) is not null;

    public void Set(string name, string secret)
    {
        if (!IsAllowedName(name)) throw new ArgumentException("plugin_credential_name_invalid", nameof(name));
        if (string.IsNullOrWhiteSpace(secret) || secret.Length > MaxSecretCharacters || secret.Contains('\0'))
            throw new ArgumentException("plugin_credential_value_invalid", nameof(secret));
        api.Write(name, UserName, secret.Trim());
    }

    public void Clear(string name)
    {
        if (!IsAllowedName(name)) throw new ArgumentException("plugin_credential_name_invalid", nameof(name));
        api.Delete(name);
    }
}
