extern alias Broker;

using RuBackend.Business.Settings;
using RuBackend.Harness.Plugins;
using Xunit;
using McpEnvironmentValue = Broker::RuAgent.Broker.Tools.Mcp.McpEnvironmentValue;
using McpServerDefinition = Broker::RuAgent.Broker.Tools.Mcp.McpServerDefinition;

namespace RuBackend.Tests.Harness;

/// <summary>ADR 0044 amendment: a plugin's credentials are limited to ru-mcp-* entries it declares, and are write-only from the page.</summary>
public sealed class PluginCredentialsTests
{
    [Theory]
    [InlineData("ru-mcp-github", true)]
    [InlineData("ru-mcp-a", true)]
    [InlineData("ru-mcp-", false)]
    [InlineData("ru-mcp-Upper", false)]
    [InlineData("ru-mcp-with space", false)]
    [InlineData("ru-api-key-openai", false)]
    [InlineData("git:https://github.com", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Only_ru_mcp_entries_are_allowed_names(string? name, bool allowed) =>
        Assert.Equal(allowed, PluginCredentials.IsAllowedName(name));

    [Fact]
    public void A_value_is_stored_under_the_mcp_account_and_cleared_by_name_and_never_for_a_foreign_entry()
    {
        var api = new FakeApi();
        var credentials = new PluginCredentials(api);

        Assert.False(credentials.IsStored("ru-mcp-github"));
        credentials.Set("ru-mcp-github", "  ghp_example  ");
        Assert.True(credentials.IsStored("ru-mcp-github"));
        Assert.Equal(("mcp", "ghp_example"), api.Entries["ru-mcp-github"]);

        credentials.Clear("ru-mcp-github");
        Assert.False(credentials.IsStored("ru-mcp-github"));

        Assert.Throws<ArgumentException>(() => credentials.Set("ru-api-key-openai", "x"));
        Assert.Throws<ArgumentException>(() => credentials.Clear("ru-api-key-openai"));
        Assert.Throws<ArgumentException>(() => credentials.Set("ru-mcp-github", " "));
        Assert.Throws<ArgumentException>(() => credentials.Set("ru-mcp-github", new string('x', PluginCredentials.MaxSecretCharacters + 1)));
        Assert.Empty(api.Entries);
        // A foreign entry is never reported as stored, even when it exists.
        api.Entries["ru-api-key-openai"] = ("u", "secret");
        Assert.False(credentials.IsStored("ru-api-key-openai"));
    }

    [Fact]
    public void Names_come_from_environment_credentials_and_bearer_tokens_without_repeats()
    {
        var servers = new[]
        {
            new McpServerDefinition("a", "a.exe", [], null,
                new Dictionary<string, McpEnvironmentValue> { ["TOKEN"] = new(null, "ru-mcp-one"), ["MODE"] = new("read", null) },
                null, TimeSpan.FromSeconds(60)),
            new McpServerDefinition("b", "b.exe", [], null, new Dictionary<string, McpEnvironmentValue> { ["T"] = new(null, "ru-mcp-one") },
                null, TimeSpan.FromSeconds(60), BearerCredential: "ru-mcp-two"),
        };

        Assert.Equal(["ru-mcp-one", "ru-mcp-two"], PluginCredentials.NamesOf(servers));
    }

    private sealed class FakeApi : IWindowsCredentialApi
    {
        public Dictionary<string, (string User, string Secret)> Entries { get; } = new(StringComparer.Ordinal);

        public WindowsCredentialEntry? Read(string targetName) =>
            Entries.TryGetValue(targetName, out var entry) ? new WindowsCredentialEntry(entry.User, entry.Secret) : null;

        public void Write(string targetName, string userName, string secret) => Entries[targetName] = (userName, secret);

        public void Delete(string targetName) => Entries.Remove(targetName);
    }
}
