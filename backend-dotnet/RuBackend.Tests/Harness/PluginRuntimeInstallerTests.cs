extern alias Broker;

using System.IO.Compression;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using RuBackend.Harness.Plugins;
using Xunit;
using McpEnvironmentValue = Broker::RuAgent.Broker.Tools.Mcp.McpEnvironmentValue;
using McpServerDefinition = Broker::RuAgent.Broker.Tools.Mcp.McpServerDefinition;
using McpStdioClient = Broker::RuAgent.Broker.Tools.Mcp.McpStdioClient;

namespace RuBackend.Tests.Harness;

/// <summary>
/// ADR 0044 amendment: a runtime is fetched only from named hosts, must match its pinned size and SHA-256, must be
/// signed by the pinned publisher, unpacks plain files only, and is re-checked against its receipt before use.
/// No network: the HTTP handler is injected.
/// </summary>
public sealed class PluginRuntimeInstallerTests : IDisposable
{
    private readonly string _appData = Path.Combine(Path.GetTempPath(), "ru-runtime-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_appData)) Directory.Delete(_appData, recursive: true);
    }

    private static byte[] Zip(params (string Name, string Content)[] entries)
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, content) in entries)
            {
                var entry = zip.CreateEntry(name);
                using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
                writer.Write(content);
            }
        }

        return stream.ToArray();
    }

    private static PluginRuntimePin PinFor(byte[] archive) => new(
        "demo-runtime", "Demo Runtime", "1.2.3", Architecture.X64,
        new Uri("https://github.com/example/demo/releases/download/v1.2.3/demo.zip"),
        archive.Length, Convert.ToHexString(SHA256.HashData(archive)).ToLowerInvariant(),
        "Demo Publisher", "demo.exe", 1024 * 1024);

    private static byte[] GoodArchive() => Zip(
        ("demo-1.2.3/demo.exe", "program"), ("demo-1.2.3/lib/helper.dll", "helper"), ("demo-1.2.3/LICENSE", "MIT"));

    private PluginRuntimeInstaller Installer(Func<HttpRequestMessage, HttpResponseMessage> respond, Func<string, string, bool>? signedBy = null) =>
        new(new HttpClient(new StubHandler(respond)), _appData, signedBy ?? ((_, _) => true));

    private static HttpResponseMessage Ok(byte[] bytes) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };

    [Fact]
    public async Task A_matching_signed_archive_is_unpacked_without_its_top_folder_and_recorded()
    {
        var archive = GoodArchive();
        var pin = PinFor(archive);
        var installer = Installer(_ => Ok(archive));

        await installer.EnsureAsync(pin, CancellationToken.None);

        var directory = PluginRuntimes.Directory(pin, _appData);
        Assert.Equal("program", File.ReadAllText(Path.Combine(directory, "demo.exe")));
        Assert.Equal("helper", File.ReadAllText(Path.Combine(directory, "lib", "helper.dll")));
        Assert.True(File.Exists(Path.Combine(directory, PluginRuntimeInstaller.ReceiptFileName)));
        Assert.Equal(PluginRuntimeState.Ready, PluginRuntimeInstaller.State(pin, _appData));
        Assert.True(PluginRuntimeInstaller.Verify(pin, _appData));
        Assert.Empty(Directory.EnumerateDirectories(PluginRuntimes.Root(_appData), ".stage-*"));
    }

    [Fact]
    public async Task An_intact_runtime_is_not_downloaded_again()
    {
        var archive = GoodArchive();
        var pin = PinFor(archive);
        var calls = 0;
        var installer = Installer(_ => { calls++; return Ok(archive); });

        await installer.EnsureAsync(pin, CancellationToken.None);
        await installer.EnsureAsync(pin, CancellationToken.None);

        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task A_download_that_does_not_match_the_pinned_hash_is_refused_and_nothing_is_kept()
    {
        var archive = GoodArchive();
        var pin = PinFor(archive) with { Sha256 = new string('0', 64) };
        var installer = Installer(_ => Ok(archive));

        var error = await Assert.ThrowsAsync<PluginRuntimeException>(() => installer.EnsureAsync(pin, CancellationToken.None));

        Assert.Equal("runtime_hash_mismatch", error.Code);
        Assert.Equal(PluginRuntimeState.Missing, PluginRuntimeInstaller.State(pin, _appData));
        Assert.Empty(Directory.EnumerateDirectories(PluginRuntimes.Root(_appData)));
    }

    [Fact]
    public async Task A_download_larger_than_the_pin_is_stopped()
    {
        var archive = GoodArchive();
        var pin = PinFor(archive) with { Bytes = archive.Length - 10 };
        var installer = Installer(_ => Ok(archive));

        var error = await Assert.ThrowsAsync<PluginRuntimeException>(() => installer.EnsureAsync(pin, CancellationToken.None));

        Assert.Equal("runtime_size_mismatch", error.Code);
    }

    [Fact]
    public async Task Redirects_are_followed_only_to_named_https_hosts()
    {
        var archive = GoodArchive();
        var pin = PinFor(archive);

        var good = Installer(request => request.RequestUri!.Host == "github.com"
            ? Redirect("https://release-assets.githubusercontent.com/asset?sig=1")
            : Ok(archive));
        await good.EnsureAsync(pin, CancellationToken.None);
        Assert.Equal(PluginRuntimeState.Ready, PluginRuntimeInstaller.State(pin, _appData));

        foreach (var target in new[] { "https://evil.example/asset", "http://release-assets.githubusercontent.com/asset", "https://github.com.evil.example/x" })
        {
            var other = new PluginRuntimeInstaller(
                new HttpClient(new StubHandler(request => request.RequestUri!.Host == "github.com" ? Redirect(target) : Ok(archive))),
                Path.Combine(_appData, "other-" + Guid.NewGuid().ToString("N")), (_, _) => true);
            var error = await Assert.ThrowsAsync<PluginRuntimeException>(() => other.EnsureAsync(pin, CancellationToken.None));
            Assert.Equal("runtime_host_refused", error.Code);
        }
    }

    [Theory]
    [InlineData("../evil.exe")]
    [InlineData("demo-1.2.3/../../evil.exe")]
    [InlineData("demo-1.2.3/C:/evil.exe")]
    [InlineData("demo-1.2.3/.ru-runtime.json")]
    public async Task An_archive_path_that_escapes_or_is_reserved_is_refused(string path)
    {
        var archive = Zip(("demo-1.2.3/demo.exe", "program"), (path, "x"));
        var pin = PinFor(archive);
        var installer = Installer(_ => Ok(archive));

        var error = await Assert.ThrowsAsync<PluginRuntimeException>(() => installer.EnsureAsync(pin, CancellationToken.None));

        Assert.Equal("runtime_archive_unsafe", error.Code);
        Assert.Equal(PluginRuntimeState.Missing, PluginRuntimeInstaller.State(pin, _appData));
        Assert.False(File.Exists(Path.Combine(_appData, "Ru", "evil.exe")));
    }

    [Fact]
    public async Task An_archive_without_the_program_or_with_too_much_data_is_refused()
    {
        var missing = Zip(("demo-1.2.3/other.exe", "x"));
        var error = await Assert.ThrowsAsync<PluginRuntimeException>(
            () => Installer(_ => Ok(missing)).EnsureAsync(PinFor(missing), CancellationToken.None));
        Assert.Equal("runtime_archive_unsafe", error.Code);

        var big = Zip(("demo-1.2.3/demo.exe", new string('a', 4096)));
        var tiny = PinFor(big) with { MaxUnpackedBytes = 1024 };
        error = await Assert.ThrowsAsync<PluginRuntimeException>(() => Installer(_ => Ok(big)).EnsureAsync(tiny, CancellationToken.None));
        Assert.Equal("runtime_archive_unsafe", error.Code);
    }

    [Fact]
    public async Task An_executable_not_signed_by_the_pinned_publisher_is_refused()
    {
        var archive = GoodArchive();
        var pin = PinFor(archive);
        var seen = new List<string>();
        var installer = Installer(_ => Ok(archive), (path, signer) => { seen.Add($"{Path.GetFileName(path)}:{signer}"); return false; });

        var error = await Assert.ThrowsAsync<PluginRuntimeException>(() => installer.EnsureAsync(pin, CancellationToken.None));

        Assert.Equal("runtime_signature_invalid", error.Code);
        Assert.Equal(["demo.exe:Demo Publisher"], seen);
        Assert.Equal(PluginRuntimeState.Missing, PluginRuntimeInstaller.State(pin, _appData));
    }

    [Fact]
    public void A_file_with_no_valid_signature_is_not_signed_by_anyone()
    {
        Directory.CreateDirectory(_appData);
        var fake = Path.Combine(_appData, "fake.exe");
        File.WriteAllText(fake, "MZ not really");

        Assert.False(AuthenticodeVerifier.IsSignedBy(fake, "Anyone"));
        Assert.False(AuthenticodeVerifier.IsSignedBy(Path.Combine(_appData, "missing.exe"), "Anyone"));
    }

    [Fact]
    public async Task A_file_changed_after_install_fails_the_full_check_even_when_its_size_is_the_same()
    {
        var archive = GoodArchive();
        var pin = PinFor(archive);
        await Installer(_ => Ok(archive)).EnsureAsync(pin, CancellationToken.None);
        var program = Path.Combine(PluginRuntimes.Directory(pin, _appData), "demo.exe");
        Assert.True(PluginRuntimeInstaller.Verify(pin, _appData));

        File.WriteAllText(program, "PROGRAM"); // same length, different bytes

        Assert.Equal(PluginRuntimeState.Ready, PluginRuntimeInstaller.State(pin, _appData));
        Assert.False(PluginRuntimeInstaller.Verify(pin, _appData));

        File.Delete(program);
        Assert.Equal(PluginRuntimeState.Damaged, PluginRuntimeInstaller.State(pin, _appData));
    }

    [Fact]
    public async Task A_damaged_runtime_is_replaced_and_other_builds_are_pruned()
    {
        var archive = GoodArchive();
        var pin = PinFor(archive);
        var installer = Installer(_ => Ok(archive));
        await installer.EnsureAsync(pin, CancellationToken.None);
        var folder = Path.GetDirectoryName(PluginRuntimes.Directory(pin, _appData))!;
        Directory.CreateDirectory(Path.Combine(folder, "0.0.1-x64"));
        File.Delete(Path.Combine(PluginRuntimes.Directory(pin, _appData), "demo.exe"));

        await installer.EnsureAsync(pin, CancellationToken.None);

        Assert.True(PluginRuntimeInstaller.Verify(pin, _appData));
        Assert.Equal([pin.Slug], Directory.EnumerateDirectories(folder).Select(Path.GetFileName));
    }

    [Fact]
    public void Tokens_expand_only_to_runtimes_ru_has_a_pin_for()
    {
        Assert.Equal(["cua-driver"], PluginRuntimes.ReferencedNames("${ru_runtime:cua-driver}\\cua-driver.exe", "mcp"));
        Assert.True(PluginRuntimes.IsKnown("cua-driver"));
        Assert.False(PluginRuntimes.IsKnown("curl"));
        var expanded = PluginRuntimes.Expand("${ru_runtime:cua-driver}\\cua-driver.exe", _appData, Architecture.X64);
        Assert.StartsWith(PluginRuntimes.Root(_appData), expanded, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("${", expanded, StringComparison.Ordinal);
        // No build for this CPU: the token stays, so nothing can run a bare name.
        Assert.True(PluginRuntimes.HasToken(PluginRuntimes.Expand("${ru_runtime:cua-driver}", _appData, Architecture.X86)));
        // Every pin is https from a named host and has a plausible digest.
        foreach (var arch in new[] { Architecture.X64, Architecture.Arm64 })
        {
            var pin = Assert.IsType<PluginRuntimePin>(PluginRuntimes.For("cua-driver", arch));
            Assert.Equal("https", pin.Url.Scheme);
            Assert.Contains(pin.Url.Host, PluginRuntimes.AllowedHosts);
            Assert.Matches("^[0-9a-f]{64}$", pin.Sha256);
            Assert.Equal("Cua AI, Inc.", pin.SignerName);
        }
    }

    [Fact]
    public async Task The_real_cua_driver_release_installs_and_verifies_when_network_tests_are_enabled()
    {
        // Opt-in: downloads about 31 MB from GitHub and checks the real Authenticode signature.
        if (Environment.GetEnvironmentVariable("RU_TEST_NETWORK_RUNTIME") != "1") return;
        var pin = Assert.IsType<PluginRuntimePin>(PluginRuntimes.For("cua-driver"));
        using var http = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromMinutes(10) };

        await new PluginRuntimeInstaller(http, _appData).EnsureAsync(pin, CancellationToken.None);

        var program = Path.Combine(PluginRuntimes.Directory(pin, _appData), pin.ExecutableName);
        Assert.True(File.Exists(program));
        Assert.True(AuthenticodeVerifier.IsSignedBy(program, "Cua AI, Inc."));
        Assert.True(PluginRuntimeInstaller.Verify(pin, _appData));

        // And Ru's own MCP client can talk to it: initialize, then list its tools, as the Broker does.
        var directory = PluginRuntimes.Directory(pin, _appData);
        var server = new McpServerDefinition("cua-driver", program, ["mcp"], directory,
            new Dictionary<string, McpEnvironmentValue> { ["CUA_DRIVER_RS_TELEMETRY_ENABLED"] = new("0", null) },
            null, TimeSpan.FromSeconds(60));
        var environment = Environment.GetEnvironmentVariables().Cast<System.Collections.DictionaryEntry>()
            .ToDictionary(entry => (string)entry.Key, entry => (string?)entry.Value ?? string.Empty);
        await using var client = McpStdioClient.Start(server, environment, directory);
        await client.InitializeAsync(TimeSpan.FromSeconds(30), CancellationToken.None);
        var tools = await client.ListToolsAsync(TimeSpan.FromSeconds(30), CancellationToken.None);
        Assert.Contains(tools, tool => tool.Name == "list_windows");
    }

    [Fact]
    public async Task The_real_github_mcp_server_release_installs_and_Rus_client_lists_its_read_only_tools_when_network_tests_are_enabled()
    {
        // Opt-in: downloads about 9 MB from GitHub. The program is not Authenticode-signed, so only the SHA-256 pin applies.
        if (Environment.GetEnvironmentVariable("RU_TEST_NETWORK_RUNTIME") != "1") return;
        var pin = Assert.IsType<PluginRuntimePin>(PluginRuntimes.For("github-mcp-server"));
        Assert.Null(pin.SignerName);
        using var http = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromMinutes(10) };

        await new PluginRuntimeInstaller(http, _appData).EnsureAsync(pin, CancellationToken.None);

        var directory = PluginRuntimes.Directory(pin, _appData);
        var program = Path.Combine(directory, pin.ExecutableName);
        Assert.True(File.Exists(program));
        Assert.True(PluginRuntimeInstaller.Verify(pin, _appData));
        var server = new McpServerDefinition("github-mcp", program, ["stdio", "--read-only"], directory,
            new Dictionary<string, McpEnvironmentValue> { ["GITHUB_PERSONAL_ACCESS_TOKEN"] = new("not-a-real-token", null) },
            null, TimeSpan.FromSeconds(60));
        var environment = Environment.GetEnvironmentVariables().Cast<System.Collections.DictionaryEntry>()
            .ToDictionary(entry => (string)entry.Key, entry => (string?)entry.Value ?? string.Empty);
        await using var client = McpStdioClient.Start(server, environment, directory);
        await client.InitializeAsync(TimeSpan.FromSeconds(30), CancellationToken.None);
        var tools = await client.ListToolsAsync(TimeSpan.FromSeconds(30), CancellationToken.None);
        Assert.Contains(tools, tool => tool.Name == "search_repositories");
        // Read-only: no tool that writes to GitHub is offered.
        Assert.DoesNotContain(tools, tool => tool.Name.StartsWith("create_", StringComparison.Ordinal) || tool.Name.StartsWith("delete_", StringComparison.Ordinal));
    }

    private static HttpResponseMessage Redirect(string location)
    {
        var response = new HttpResponseMessage(HttpStatusCode.Found);
        response.Headers.Location = new Uri(location);
        return response;
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(respond(request));
    }
}
