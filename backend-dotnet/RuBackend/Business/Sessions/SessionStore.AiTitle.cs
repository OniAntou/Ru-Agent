using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace RuBackend.Business.Sessions;

public sealed partial class SessionStore
{
    public async Task<bool> TrySetAiTitleAsync(
        string sessionId, string expectedTitle, string title, CancellationToken cancellationToken)
    {
        if (!IsValidSessionId(sessionId) || string.IsNullOrWhiteSpace(title)
            || title.Length > 60 || title.Any(char.IsControl))
            return false;

        try
        {
            await using var connection = await _database.OpenAsync(cancellationToken).ConfigureAwait(false);
            using var transaction = connection.BeginTransaction(deferred: false);
            var current = await LoadUnlockedAsync(sessionId, cancellationToken, connection, transaction).ConfigureAwait(false);
            // Immediate transaction plus provenance check: nothing can interleave between this read and write.
            if (current is null || current.TitleSource is not ("default" or "prompt")
                || !string.Equals(current.Title, expectedTitle, StringComparison.Ordinal))
                return false;

            var updated = current with { Title = title, TitleSource = "ai" };
            // Keep UpdatedAt so applying a title never reorders the sidebar or moves list cursors.
            var metadata = updated with { Messages = [], SourceMessageLedger = null };
            await using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = """
                UPDATE business_sessions
                SET title = $title, title_source = 'ai', summary = $summary, document = $document
                WHERE session_id = $id;
                """;
            command.Parameters.AddWithValue("$id", sessionId);
            command.Parameters.AddWithValue("$title", title);
            command.Parameters.AddWithValue("$summary", JsonSerializer.Serialize(ToSummary(metadata)));
            command.Parameters.AddWithValue("$document", JsonSerializer.SerializeToUtf8Bytes(metadata, JsonOptions));
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            transaction.Commit();
            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception error) when (error is SqliteException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
