using Microsoft.Data.Sqlite;
using RuAgent.Harness.Persistence;

namespace RuBackend.Business;

internal sealed class BusinessSqliteDatabase(DataPaths paths)
{
    private readonly HarnessSqliteOptions _options = new(paths.AgentHarnessDatabase);
    private readonly SemaphoreSlim _initializationGate = new(1, 1);
    private bool _isInitialized;

    public async Task<SqliteConnection> OpenAsync(CancellationToken cancellationToken)
    {
        await _initializationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!_isInitialized)
            {
                // Shared with the startup warmup/recovery and the other business stores:
                // the full integrity probe runs once per database path, not once per store
                // on the first request path.
                var health = await HarnessSqliteSchema.EnsureInitializedAsync(_options, cancellationToken).ConfigureAwait(false);
                if (!health.IsAvailable) throw new IOException(health.ErrorCode);
                _isInitialized = true;
            }
        }
        finally { _initializationGate.Release(); }
        return await _options.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
    }
}
