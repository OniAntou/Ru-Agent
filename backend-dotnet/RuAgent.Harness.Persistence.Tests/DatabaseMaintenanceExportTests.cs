using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using Microsoft.Data.Sqlite;
using RuAgent.Harness.Core;
using RuAgent.Harness.Core.Persistence;
using RuAgent.Harness.Persistence.Maintenance;
using RuAgent.Harness.Persistence.Privacy;
using Xunit;

namespace RuAgent.Harness.Persistence.Tests;

[SupportedOSPlatform("windows")]
public sealed class DatabaseMaintenanceExportTests
{
    private const string PayloadText = "{\"tool\":\"read\",\"path\":\"src/app.ts\"}";

    [Fact]
    public async Task Export_decrypts_protected_rows_into_a_private_copy_and_leaves_the_source_unchanged()
    {
        await using var fixture = await HarnessStoreTestFixture.CreateAsync();
        var payloadId = await SeedEncryptedPayloadAsync(fixture);
        WriteFixtureKeyFile(fixture);
        var maintenance = Maintenance(fixture);
        var sourceTables = await TableNamesAsync(fixture.Options.DatabasePath);
        var destination = Path.Combine(fixture.RootPath, "exports", "readable.db");

        var result = await maintenance.ExportDecryptedAsync(destination, CancellationToken.None);

        Assert.Equal("export", result.Operation);
        Assert.Equal("created", result.Status);
        Assert.Contains("export_contains_plaintext", result.Warnings!);
        await using (var export = Open(destination))
        {
            Assert.Equal(PayloadText, await ScalarAsync(export,
                $"SELECT plaintext FROM agent_payloads_plaintext WHERE payload_id = '{payloadId}'"));
            Assert.Equal(@"C:\ru-test-workspace-1",
                await ScalarAsync(export, "SELECT plaintext FROM agent_workspaces_plaintext"));
            // The original columns keep their ciphertext; plaintext lives beside them.
            var ciphertext = (byte[])(await ScalarAsync(export,
                $"SELECT protected_content FROM agent_payloads WHERE payload_id = '{payloadId}'"))!;
            Assert.NotEqual(Encoding.UTF8.GetBytes(PayloadText), ciphertext);
            Assert.Equal(1L, await ScalarAsync(export, "SELECT count(*) FROM ru_export_info"));
            Assert.Equal("delete", await ScalarAsync(export, "PRAGMA journal_mode"));
        }

        // One self-contained file for this user only, and nothing left behind.
        Assert.False(File.Exists(destination + "-wal"));
        Assert.Empty(Directory.GetDirectories(Path.GetDirectoryName(destination)!, ".ru-database-export-*"));
        var security = new FileInfo(destination).GetAccessControl();
        Assert.True(security.AreAccessRulesProtected);
        var rule = Assert.Single(security.GetAccessRules(true, true, typeof(SecurityIdentifier))
            .Cast<FileSystemAccessRule>());
        Assert.Equal(WindowsIdentity.GetCurrent().User, rule.IdentityReference);

        Assert.Equal(sourceTables, await TableNamesAsync(fixture.Options.DatabasePath));
    }

    [Fact]
    public async Task Export_refuses_an_existing_destination_and_a_missing_key()
    {
        await using var fixture = await HarnessStoreTestFixture.CreateAsync();
        await SeedEncryptedPayloadAsync(fixture);
        var maintenance = Maintenance(fixture);
        var destination = Path.Combine(fixture.RootPath, "readable.db");

        var missingKey = await Assert.ThrowsAsync<DatabaseMaintenanceException>(
            () => maintenance.ExportDecryptedAsync(destination, CancellationToken.None));
        Assert.Equal("harness_key_missing", missingKey.ErrorCode);
        Assert.False(File.Exists(destination));

        WriteFixtureKeyFile(fixture);
        await File.WriteAllTextAsync(destination, "keep me");
        var exists = await Assert.ThrowsAsync<DatabaseMaintenanceException>(
            () => maintenance.ExportDecryptedAsync(destination, CancellationToken.None));
        Assert.Equal("database_export_destination_exists", exists.ErrorCode);
        Assert.Equal("keep me", await File.ReadAllTextAsync(destination));
    }

    [Fact]
    public async Task Export_with_another_users_key_fails_by_name_and_writes_nothing()
    {
        await using var fixture = await HarnessStoreTestFixture.CreateAsync();
        await SeedEncryptedPayloadAsync(fixture);
        WriteKeyFile(fixture, Enumerable.Repeat((byte)0x11, 32).ToArray());
        var destination = Path.Combine(fixture.RootPath, "readable.db");

        var error = await Assert.ThrowsAsync<DatabaseMaintenanceException>(
            () => Maintenance(fixture).ExportDecryptedAsync(destination, CancellationToken.None));

        Assert.Equal("database_key_mismatch", error.ErrorCode);
        Assert.False(File.Exists(destination));
        Assert.Empty(Directory.GetDirectories(fixture.RootPath, ".ru-database-export-*"));
    }

    private static DatabaseMaintenanceService Maintenance(HarnessStoreTestFixture fixture) =>
        new(fixture.Options, Path.Combine(fixture.RootPath, "harness_key.dat"));

    private static async Task<string> SeedEncryptedPayloadAsync(HarnessStoreTestFixture fixture)
    {
        await fixture.RegisterWorkspaceAsync(1);
        var run = fixture.NewRun(1, 1, 1);
        await fixture.CreateEventStore().TryCreateRunAsync(run, CancellationToken.None);
        var payloadId = "payload_" + Guid.NewGuid().ToString("N");
        var intent = new HarnessPayloadIntent(new PayloadId(payloadId), HarnessPayloadKind.ToolArguments,
            HarnessPayloadAudience.AuthenticatedClient, HarnessPayloadEncoding.Json, 1024,
            Encoding.UTF8.GetBytes(PayloadText));
        var envelope = await new HarnessPayloadCryptography(new FakeHarnessKeyStore())
            .EncryptAsync(run.Run.RunId, intent, CancellationToken.None);
        await using var connection = fixture.CreateRawConnection();
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO agent_payloads(
                payload_id, run_id, kind, audience, encoding, byte_cap, protected_content,
                protection_version, nonce, authentication_tag, created_at_utc)
            VALUES ($payload, $run, 2, 1, 1, 1024, $content, $version, $nonce, $tag,
                '2026-12-01T00:00:00.0000000+00:00');
            """;
        command.Parameters.AddWithValue("$payload", payloadId);
        command.Parameters.AddWithValue("$run", run.Run.RunId.Value);
        command.Parameters.AddWithValue("$content", envelope.Ciphertext.ToArray());
        command.Parameters.AddWithValue("$version", envelope.ProtectionVersion);
        command.Parameters.AddWithValue("$nonce", envelope.Nonce.ToArray());
        command.Parameters.AddWithValue("$tag", envelope.AuthenticationTag.ToArray());
        await command.ExecuteNonQueryAsync();
        return payloadId;
    }

    /// <summary>The fixture's rows use <see cref="FakeHarnessKeyStore"/>'s key; wrap it as Ru would.</summary>
    private static void WriteFixtureKeyFile(HarnessStoreTestFixture fixture) =>
        WriteKeyFile(fixture, Enumerable.Repeat((byte)0x5a, 32).ToArray());

    private static void WriteKeyFile(HarnessStoreTestFixture fixture, byte[] key)
    {
        var wrapped = ProtectedData.Protect(key, WindowsDpapiKeyStore.DpapiEntropy, DataProtectionScope.CurrentUser);
        File.WriteAllBytes(Path.Combine(fixture.RootPath, "harness_key.dat"), [.. "RUHK1"u8, .. wrapped]);
    }

    private static SqliteConnection Open(string path)
    {
        var connection = new SqliteConnection($"Data Source={path};Mode=ReadOnly;Pooling=False");
        connection.Open();
        return connection;
    }

    private static async Task<object?> ScalarAsync(SqliteConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return await command.ExecuteScalarAsync();
    }

    private static async Task<string[]> TableNamesAsync(string databasePath)
    {
        await using var connection = Open(databasePath);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT name FROM sqlite_master WHERE type IN ('table','view') ORDER BY name";
        var names = new List<string>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync()) names.Add(reader.GetString(0));
        return names.ToArray();
    }
}
