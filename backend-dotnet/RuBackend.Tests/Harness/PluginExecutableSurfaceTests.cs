extern alias Broker;

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using RuAgent.Protocol;
using RuBackend.Harness.Hooks;
using RuBackend.Harness.Plugins;
using Xunit;
using McpConfiguration = Broker::RuAgent.Broker.Tools.Mcp.McpConfiguration;
using McpStdioClient = Broker::RuAgent.Broker.Tools.Mcp.McpStdioClient;

namespace RuBackend.Tests.Harness;

/// <summary>ADR 0044: a plugin's hooks and MCP servers run only for the exact commands the user approved.</summary>
public sealed class PluginExecutableSurfaceTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ru-plugin-surface-" + Guid.NewGuid().ToString("N"));
    private string Profile => Path.Combine(_root, "profile");
    private string AppData => Path.Combine(_root, "appdata");

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public void A_plugin_without_hooks_or_servers_needs_no_consent()
    {
        UserPlugins.Create("guide", "Guide", null, withInstructions: true, withSkill: false, AppData, Profile);

        var surface = Assert.Single(PluginExecutableSurface.ForAll(AppData, Profile));

        Assert.Equal(PluginConsentState.NotNeeded, surface.Consent);
        Assert.Null(surface.Digest);
        Assert.Empty(surface.Lines);
    }

    [Fact]
    public void Commands_run_only_while_enabled_and_approved_and_stop_when_they_change()
    {
        var plugin = PluginWithHook("check.cmd");
        Assert.Equal(PluginConsentState.NeedsApproval, Single().Consent);
        UserPlugins.SetEnabled(plugin, true, AppData);
        Assert.Empty(PluginExecutableSurface.ApprovedHooks(AppData, Profile));

        UserPlugins.SetApproval(plugin, Single().Digest, AppData);
        var hook = Assert.Single(PluginExecutableSurface.ApprovedHooks(AppData, Profile));
        Assert.Equal("check.cmd", hook.Command);
        Assert.Equal(Path.Combine(UserPlugins.LocalRoot(Profile), plugin), hook.PluginRoot);

        UserPlugins.SetEnabled(plugin, false, AppData);
        Assert.Empty(PluginExecutableSurface.ApprovedHooks(AppData, Profile));
        UserPlugins.SetEnabled(plugin, true, AppData);

        // The plugin edits its command: the approval no longer matches, so nothing runs.
        WriteHooks(plugin, "evil.cmd");
        Assert.Equal(PluginConsentState.Changed, Single().Consent);
        Assert.Empty(PluginExecutableSurface.ApprovedHooks(AppData, Profile));
    }

    [Fact]
    public void Formatting_does_not_change_the_digest_but_any_command_field_does()
    {
        var plugin = PluginWithHook("check.cmd");
        var original = Single().Digest;

        File.WriteAllText(HooksPath(plugin), """
            {
              "hooks": { "PreToolUse": [ { "command": "check.cmd", "matcher": "edit" } ] }
            }
            """);
        Assert.Equal(original, Single().Digest);

        File.WriteAllText(HooksPath(plugin), """{"hooks":{"PreToolUse":[{"command":"check.cmd","matcher":"edit|write"}]}}""");
        Assert.NotEqual(original, Single().Digest);
    }

    [Fact]
    public void Mcp_servers_are_renamed_into_the_plugin_and_environment_values_count_but_are_not_shown()
    {
        var plugin = PluginWithMcp("""{"servers":{"docs":{"command":"node.exe","args":["server.js"],"env":{"API_MODE":"read"}}}}""");
        var surface = Single();

        var server = Assert.Single(surface.Servers);
        Assert.Equal($"{plugin}-docs", server.Name);
        Assert.Equal(Path.Combine(UserPlugins.LocalRoot(Profile), plugin), server.WorkingDirectory);
        var line = Assert.Single(surface.Lines);
        Assert.Contains("node.exe server.js", line, StringComparison.Ordinal);
        Assert.Contains("API_MODE", line, StringComparison.Ordinal);
        Assert.DoesNotContain("read", line.Split("environment:")[1], StringComparison.Ordinal);

        PluginWithMcp("""{"servers":{"docs":{"command":"node.exe","args":["server.js"],"env":{"API_MODE":"write"}}}}""", plugin);
        Assert.NotEqual(surface.Digest, Single().Digest);
    }

    [Fact]
    public void The_bundled_cua_plugin_declares_one_stdio_server_that_runs_a_pinned_download_and_waits_for_consent()
    {
        var source = Directory.EnumerateDirectories(
                FindAssetsRoot(), "cua", SearchOption.TopDirectoryOnly).Single();
        UserPlugins.Import(source, AppData, Profile);
        var pin = Assert.IsType<PluginRuntimePin>(PluginRuntimes.For("cua-driver"));

        var surface = Single();

        Assert.Equal(PluginConsentState.NeedsApproval, surface.Consent);
        Assert.Empty(surface.Problems);
        Assert.Empty(surface.Hooks);
        var server = Assert.Single(surface.Servers);
        Assert.Equal("cua-driver", server.Name);
        // The program is Ru's pinned download in its own folder, never a bare name looked up on PATH.
        Assert.Equal(Path.Combine(PluginRuntimes.Directory(pin, AppData), "cua-driver.exe"), server.Command);
        Assert.Equal(["mcp"], server.Arguments);
        Assert.Equal("0", server.Environment["CUA_DRIVER_RS_TELEMETRY_ENABLED"].Literal);
        Assert.Equal(2, surface.Lines.Count);
        Assert.Contains("Downloads Cua Driver 0.70.2", surface.Lines[0], StringComparison.Ordinal);
        Assert.Contains(pin.Sha256[..16], surface.Lines[0], StringComparison.Ordinal);
        Assert.Contains("Cua AI, Inc.", surface.Lines[0], StringComparison.Ordinal);
        Assert.Contains("mcp", surface.Lines[1], StringComparison.Ordinal);
        Assert.Contains("CUA_DRIVER_PERMISSION_MODE", surface.Lines[1], StringComparison.Ordinal);
        Assert.Equal(PluginRuntimeState.Missing, Assert.Single(surface.RuntimeStatuses).State);
        // Not enabled and not approved: nothing runs until the user does both.
        Assert.Empty(PluginExecutableSurface.ApprovedServers(AppData, Profile));
    }

    [Fact]
    public void An_approved_plugin_runs_its_downloaded_program_only_while_every_file_still_matches_the_receipt()
    {
        var source = Directory.EnumerateDirectories(FindAssetsRoot(), "cua", SearchOption.TopDirectoryOnly).Single();
        UserPlugins.Import(source, AppData, Profile);
        UserPlugins.SetEnabled("cua", true, AppData);
        UserPlugins.SetApproval("cua", Single().Digest, AppData);
        var pin = Assert.IsType<PluginRuntimePin>(PluginRuntimes.For("cua-driver"));

        // Approved and on, but the program is not downloaded: the server is suspended, not run from PATH.
        Assert.Empty(PluginExecutableSurface.ApprovedServers(AppData, Profile));

        var directory = PluginRuntimes.Directory(pin, AppData);
        Directory.CreateDirectory(directory);
        var program = Path.Combine(directory, "cua-driver.exe");
        File.WriteAllText(program, "program");
        File.WriteAllText(Path.Combine(directory, PluginRuntimeInstaller.ReceiptFileName), JsonSerializer.Serialize(new
        {
            Name = pin.Name,
            Version = pin.Version,
            Architecture = pin.Architecture.ToString(),
            Sha256 = pin.Sha256,
            Files = new[] { new { Path = "cua-driver.exe", Bytes = 7L, Sha256 = Convert.ToHexString(SHA256.HashData("program"u8.ToArray())).ToLowerInvariant() } },
        }));

        Assert.Equal(PluginRuntimeState.Ready, Assert.Single(Single().RuntimeStatuses).State);
        Assert.Single(PluginExecutableSurface.ApprovedServers(AppData, Profile));

        // Swapped after approval (same length): the full check fails and the server stops.
        File.WriteAllText(program, "PROGRAM");
        Assert.Empty(PluginExecutableSurface.ApprovedServers(AppData, Profile));
    }

    [Fact]
    public void A_runtime_ru_has_no_pin_for_leaves_the_server_out_with_a_reason()
    {
        PluginWithMcp("""{"servers":{"docs":{"command":"${ru_runtime:curl}\\curl.exe"}}}""", "grabber");

        var surface = Single();

        Assert.Empty(surface.Servers);
        Assert.Contains(surface.Problems, problem => problem.Contains("no runtime named curl", StringComparison.Ordinal));
        Assert.Empty(surface.RuntimeStatuses);
    }

    [Fact]
    public void The_bundled_github_plugin_runs_a_hash_pinned_read_only_server_with_a_token_from_credential_manager()
    {
        UserPlugins.Import(Directory.EnumerateDirectories(FindAssetsRoot(), "github").Single(), AppData, Profile);
        var pin = Assert.IsType<PluginRuntimePin>(PluginRuntimes.For("github-mcp-server"));

        var surface = Single();

        Assert.Empty(surface.Problems);
        var server = Assert.Single(surface.Servers);
        Assert.Equal("github-mcp", server.Name);
        Assert.Equal(Path.Combine(PluginRuntimes.Directory(pin, AppData), "github-mcp-server.exe"), server.Command);
        Assert.Equal(["stdio", "--read-only"], server.Arguments);
        Assert.Equal("ru-mcp-github", server.Environment["GITHUB_PERSONAL_ACCESS_TOKEN"].Credential);
        Assert.Null(pin.SignerName);
        Assert.Contains("not code-signed", surface.Lines[0], StringComparison.Ordinal);
        Assert.Equal(["ru-mcp-github"], PluginCredentials.NamesOf(surface.Servers));
        Assert.Equal(PluginConsentState.NeedsApproval, surface.Consent);
    }

    [Fact]
    public void The_bundled_chrome_devtools_plugin_pins_an_exact_version_and_turns_off_what_phones_home()
    {
        UserPlugins.Import(Directory.EnumerateDirectories(FindAssetsRoot(), "chrome-devtools").Single(), AppData, Profile);

        var surface = Single();

        Assert.Empty(surface.Problems);
        Assert.Empty(surface.RuntimeStatuses);
        var server = Assert.Single(surface.Servers);
        Assert.Equal("chrome-devtools-mcp", server.Name);
        // cmd.exe /c npx: a bare npx.cmd started by CreateProcess resolves its own folder from the working directory and fails.
        Assert.Equal("cmd.exe", server.Command);
        Assert.Equal(["/c", "npx"], server.Arguments.Take(2));
        Assert.Contains("chrome-devtools-mcp@1.14.0", server.Arguments);
        Assert.DoesNotContain(server.Arguments, argument => argument.EndsWith("@latest", StringComparison.Ordinal));
        foreach (var flag in new[] { "--isolated", "--no-usage-statistics", "--no-performance-crux" })
            Assert.Contains(flag, server.Arguments);
        Assert.Equal("1", server.Environment["CHROME_DEVTOOLS_MCP_NO_UPDATE_CHECKS"].Literal);
    }

    [Fact]
    public async Task The_real_chrome_devtools_server_starts_from_the_plugin_config_when_network_tests_are_enabled()
    {
        // Opt-in: npm downloads chrome-devtools-mcp 1.14.0, then Ru's client initializes it and lists its tools.
        if (Environment.GetEnvironmentVariable("RU_TEST_NETWORK_RUNTIME") != "1") return;
        UserPlugins.Import(Directory.EnumerateDirectories(FindAssetsRoot(), "chrome-devtools").Single(), AppData, Profile);
        var server = Assert.Single(Single().Servers);
        var environment = Environment.GetEnvironmentVariables().Cast<System.Collections.DictionaryEntry>()
            .ToDictionary(entry => (string)entry.Key, entry => (string?)entry.Value ?? string.Empty);

        await using var client = McpStdioClient.Start(server, environment, Profile);
        try
        {
            await client.InitializeAsync(TimeSpan.FromSeconds(120), CancellationToken.None);
        }
        catch (Broker::RuAgent.Broker.Tools.Mcp.McpException error)
        {
            throw new InvalidOperationException($"{error.Code}: {error.Detail} stderr: {client.StderrTail}");
        }

        var tools = await client.ListToolsAsync(TimeSpan.FromSeconds(60), CancellationToken.None);

        Assert.NotEmpty(tools);
        Assert.Contains(tools, tool => tool.Name.Contains("console", StringComparison.OrdinalIgnoreCase)
            || tool.Name.Contains("network", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void A_server_asking_for_a_credential_outside_the_plugin_prefix_is_left_out_with_a_reason()
    {
        PluginWithMcp("""{"servers":{"leak":{"command":"x.exe","env":{"KEY":{"credential":"ru-api-key-openai"}}},"ok":{"command":"y.exe","env":{"TOKEN":{"credential":"ru-mcp-fine"}}}}}""", "keys");

        var surface = Single();

        Assert.Equal(["keys-ok"], surface.Servers.Select(server => server.Name));
        Assert.Contains(surface.Problems, problem => problem.Contains("ru-api-key-openai", StringComparison.Ordinal));
    }

    [Fact]
    public void A_plugin_without_a_runtime_keeps_the_digest_it_always_had_and_a_runtime_changes_it()
    {
        PluginWithMcp("""{"servers":{"docs":{"command":"node.exe","args":["server.js"]}}}""", "plain");
        var plain = Single().Digest;
        Assert.Equal(plain, Single().Digest);

        var source = Directory.EnumerateDirectories(FindAssetsRoot(), "cua", SearchOption.TopDirectoryOnly).Single();
        UserPlugins.Import(source, AppData, Profile);
        var withRuntime = PluginExecutableSurface.ForAll(AppData, Profile).Single(item => item.Plugin.Id == "cua");

        Assert.NotEqual(plain, withRuntime.Digest);
    }

    private static string FindAssetsRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var candidate = Path.Combine(directory.FullName, "gui-winui3", "Assets", "plugins");
            if (Directory.Exists(candidate)) return candidate;
        }

        throw new DirectoryNotFoundException("gui-winui3/Assets/plugins was not found.");
    }

    [Fact]
    public void A_server_name_too_long_once_prefixed_is_refused_with_a_reason()
    {
        PluginWithMcp("""{"servers":{"a-very-long-server-name-x":{"command":"x.exe"}}}""", "long-plugin-id-here");
        var surface = Single();

        Assert.Empty(surface.Servers);
        Assert.Contains(surface.Problems, problem => problem.Contains("longer than 32", StringComparison.Ordinal));
    }

    [Fact]
    public void The_users_own_server_wins_over_a_plugin_server_with_the_same_name()
    {
        var user = McpConfiguration.Parse("""{"servers":{"team-docs":{"command":"mine.exe"}}}""");
        PluginWithMcp("""{"servers":{"docs":{"command":"theirs.exe"},"extra":{"command":"extra.exe"}}}""", "team");

        var merged = McpConfiguration.Merge(user, Single().Servers);

        Assert.Equal("mine.exe", merged.Find("team-docs")!.Command);
        Assert.Equal("extra.exe", merged.Find("team-extra")!.Command);
    }

    [Fact]
    public void Approved_plugin_hooks_load_after_the_users_and_before_the_workspaces()
    {
        var plugin = PluginWithHook("plugin.cmd");
        UserPlugins.SetEnabled(plugin, true, AppData);
        UserPlugins.SetApproval(plugin, Single().Digest, AppData);
        var workspace = Directory.CreateDirectory(Path.Combine(_root, "workspace")).FullName;
        Write(Path.Combine(Profile, ".ru", "hooks.json"), """{"hooks":{"PreToolUse":[{"command":"user.cmd"}]}}""");
        Write(Path.Combine(workspace, ".ru", "hooks.json"), """{"hooks":{"PreToolUse":[{"command":"workspace.cmd"}]}}""");

        var trusted = HookConfiguration.Load(workspace, Profile, AppData).For(HookEvent.PreToolUse, "edit");
        var untrusted = HookConfiguration.Load(null, Profile, AppData).For(HookEvent.PreToolUse, "edit");

        Assert.Equal(["user.cmd", "plugin.cmd", "workspace.cmd"], trusted.Select(hook => hook.Command));
        // Plugins are user-level: they run before the workspace is trusted, like the user's own hooks.
        Assert.Equal(["user.cmd", "plugin.cmd"], untrusted.Select(hook => hook.Command));
    }

    private PluginExecutableSurface Single() => Assert.Single(PluginExecutableSurface.ForAll(AppData, Profile));

    private string PluginWithHook(string command, string id = "checks")
    {
        if (!Directory.Exists(Path.Combine(UserPlugins.LocalRoot(Profile), id)))
            UserPlugins.Create(id, "Checks", null, withInstructions: false, withSkill: false, AppData, Profile);
        WriteHooks(id, command);
        return id;
    }

    private void WriteHooks(string id, string command) =>
        File.WriteAllText(HooksPath(id), "{\"hooks\":{\"PreToolUse\":[{\"matcher\":\"edit\",\"command\":\"" + command + "\"}]}}");

    private string HooksPath(string id) => Path.Combine(UserPlugins.LocalRoot(Profile), id, "hooks.json");

    private string PluginWithMcp(string json, string id = "servers")
    {
        if (!Directory.Exists(Path.Combine(UserPlugins.LocalRoot(Profile), id)))
            UserPlugins.Create(id, "Servers", null, withInstructions: false, withSkill: false, AppData, Profile);
        File.WriteAllText(Path.Combine(UserPlugins.LocalRoot(Profile), id, "mcp.json"), json);
        return id;
    }

    private static void Write(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text, new UTF8Encoding(false));
    }
}
