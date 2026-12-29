using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using pote.Config.DataProvider.Interfaces;
using pote.Config.DataProvider.SqlServer;
using pote.Config.Shared;

namespace pote.Config.UnitTests.SqlServer;

/// <summary>
/// Test subclass of the SQL Server <see cref="AdminDataProvider"/> for the SQLite-backed tests:
/// SQLite has no <c>sp_getapplock</c>, so the configuration write lock is a no-op that only
/// counts how often it was taken.
/// </summary>
public class SqliteAdminDataProvider : AdminDataProvider
{
    public SqliteAdminDataProvider(SqlConnectionFactory connectionFactory, IApplicationDataAccess applicationDataAccess, IEnvironmentDataAccess environmentDataAccess, ISecretDataAccess secretDataAccess, EncryptionSettings encryptionSettings, ILogger<AdminDataProvider> logger)
        : base(connectionFactory, applicationDataAccess, environmentDataAccess, secretDataAccess, encryptionSettings, logger)
    {
    }

    /// <summary>How many times a write lock was taken.</summary>
    public int WriteLockCount { get; private set; }

    protected override Task AcquireConfigurationWriteLock(DbConnection connection, DbTransaction transaction, CancellationToken cancellationToken)
    {
        WriteLockCount++;
        return Task.CompletedTask;
    }

    protected override void AcquireConfigurationWriteLockSync(DbConnection connection, DbTransaction transaction)
    {
        WriteLockCount++;
    }
}
