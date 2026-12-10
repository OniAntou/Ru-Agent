using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;
using RuBackend.Business;
using RuBackend.Business.Activity;
using RuBackend.Business.Sessions;
using RuBackend.Business.Settings;

namespace RuBackend.Tests.Business;

internal static class BusinessSqliteTestData
{
    public static async Task<string> ReadSettingsAsync(DataPaths paths)
    {
        await using var connection = await OpenAsync(paths);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT document FROM business_settings WHERE id = 1;";
        return (string)(await command.ExecuteScalarAsync())!;
    }

    public static async Task<string[]> ReadActivityAsync(DataPaths paths)
    {
        await using var connection = await OpenAsync(paths);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT document FROM business_activity ORDER BY sequence;";
        await using var reader = await command.ExecuteReaderAsync();
        var rows = new List<string>();
        while (await reader.ReadAsync()) rows.Add(reader.GetString(0));
        return rows.ToArray();
    }

    /// <summary>Stores a raw settings document, as a released build would have left it.</summary>
    public static async Task SeedSettingsAsync(DataPaths paths, string document)
    {
        await new SettingsStore(paths).ReadAsync(default);
        await using var connection = await OpenAsync(paths);
        await using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO business_settings(id, document) VALUES (1, $document) ON CONFLICT(id) DO UPDATE SET document = excluded.document;";
        command.Parameters.AddWithValue("$document", document);
        await command.ExecuteNonQueryAsync();
    }

    /// <summary>Stores raw activity documents, unsanitized, as a released build may have left them.</summary>
    public static async Task SeedActivityAsync(DataPaths paths, params string[] documents)
    {
        await new ActivityLogStore(paths).ReadAsync(1, default);
        await using var connection = await OpenAsync(paths);
        using var transaction = connection.BeginTransaction();
        foreach (var document in documents)
        {
            var root = (JsonObject)JsonNode.Parse(document)!;
            await using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "INSERT INTO business_activity(event_id, timestamp, document) VALUES ($id, $timestamp, $document);";
            command.Parameters.AddWithValue("$id", (object?)root["event_id"]?.GetValue<string>() ?? DBNull.Value);
            command.Parameters.AddWithValue("$timestamp", root["ts"]!.GetValue<double>());
            command.Parameters.AddWithValue("$document", document);
            await command.ExecuteNonQueryAsync();
        }
        transaction.Commit();
    }

    /// <summary>Stores whole session documents under their own ids, as released builds left them.</summary>
    public static async Task SeedSessionsAsync(DataPaths paths, params SessionDocument[] documents)
    {
        await new SessionStore(paths).ListAsync(default);
        await using var connection = await OpenAsync(paths);
        using var transaction = connection.BeginTransaction();
        foreach (var document in documents)
        {
            await SessionStore.WriteUnlockedAsync(document, connection, transaction, default);
            await SessionStore.InsertMessagesAsync(document.Messages, document.Id, 0, connection, transaction, default);
            foreach (var (sourceId, fingerprint) in document.SourceMessageLedger ?? new Dictionary<string, string>())
            {
                await using var receipt = connection.CreateCommand();
                receipt.Transaction = transaction;
                receipt.CommandText = "INSERT INTO business_session_source_receipts(session_id, source_message_id, fingerprint) VALUES ($id, $source, $fingerprint);";
                receipt.Parameters.AddWithValue("$id", document.Id);
                receipt.Parameters.AddWithValue("$source", sourceId);
                receipt.Parameters.AddWithValue("$fingerprint", fingerprint);
                await receipt.ExecuteNonQueryAsync();
            }
        }
        transaction.Commit();
    }

    public static async Task ExecuteAsync(DataPaths paths, string sql)
    {
        await using var connection = await OpenAsync(paths);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<SqliteConnection> OpenAsync(DataPaths paths)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = paths.AgentHarnessDatabase,
            Mode = SqliteOpenMode.ReadWrite,
            Pooling = false,
        }.ToString());
        await connection.OpenAsync();
        return connection;
    }
}
