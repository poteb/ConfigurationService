using System;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using pote.Config.DataProvider.SqlServer;

namespace pote.Config.UnitTests.SqlServer;

/// <summary>
/// Test subclass of the SQL Server <see cref="UserDataAccess"/> for the SQLite-backed tests:
/// SQLite has no <c>sp_getapplock</c>, no table hints and no <c>DELETE TOP</c>, and reports unique violations as
/// <see cref="SqliteException"/> with error code 19 (SQLITE_CONSTRAINT).
/// </summary>
public class SqliteUserDataAccess : UserDataAccess
{
    public SqliteUserDataAccess(SqlConnectionFactory connectionFactory) : base(connectionFactory)
    {
    }

    /// <summary>How many times the AdminRail lock was taken.</summary>
    public int AdminRailLockCount { get; private set; }

    protected override Task AcquireAdminRailLock(DbConnection connection, DbTransaction transaction, CancellationToken cancellationToken)
    {
        AdminRailLockCount++;
        return Task.CompletedTask;
    }

    protected override string LockLiveUserSql =>
        "SELECT [Id] FROM [Users] WHERE [Id] = @UserId AND [Deleted] = 0 AND [IsGuest] = 0";

    protected override string CleanupExpiredTokensSql =>
        "DELETE FROM [PersonalAccessTokens] WHERE rowid IN (SELECT rowid FROM [PersonalAccessTokens] WHERE [ExpiresUtc] < @cutoff LIMIT 1000)";

    protected override bool IsUniqueViolation(Exception exception) =>
        exception is SqliteException { SqliteErrorCode: 19 };
}
