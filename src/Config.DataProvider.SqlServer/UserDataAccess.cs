using System.Data.Common;
using Dapper;
using Microsoft.Data.SqlClient;
using pote.Config.DataProvider.Interfaces;
using pote.Config.DbModel;

namespace pote.Config.DataProvider.SqlServer;

public class UserDataAccess : IUserDataAccess
{
    private readonly SqlConnectionFactory _connectionFactory;

    public UserDataAccess(SqlConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    public async Task<int> CountUsers(CancellationToken cancellationToken)
    {
        await using var conn = await _connectionFactory.CreateOpenConnection(cancellationToken);
        return await conn.ExecuteScalarAsync<int>(new CommandDefinition(
            "SELECT COUNT(*) FROM [Users]", cancellationToken: cancellationToken));
    }

    public async Task<List<User>> GetUsers(CancellationToken cancellationToken)
    {
        await using var conn = await _connectionFactory.CreateOpenConnection(cancellationToken);
        var users = await conn.QueryAsync<User>(new CommandDefinition(
            "SELECT * FROM [Users] ORDER BY [Username]", cancellationToken: cancellationToken));
        return users.ToList();
    }

    public async Task<User?> GetUserByUsername(string username, CancellationToken cancellationToken)
    {
        await using var conn = await _connectionFactory.CreateOpenConnection(cancellationToken);
        return await conn.QueryFirstOrDefaultAsync<User>(new CommandDefinition(
            "SELECT * FROM [Users] WHERE [Username] = @username", new { username }, cancellationToken: cancellationToken));
    }

    public async Task<User?> GetUserById(Guid id, CancellationToken cancellationToken)
    {
        await using var conn = await _connectionFactory.CreateOpenConnection(cancellationToken);
        return await conn.QueryFirstOrDefaultAsync<User>(new CommandDefinition(
            "SELECT * FROM [Users] WHERE [Id] = @id", new { id }, cancellationToken: cancellationToken));
    }

    public async Task InsertUser(User user, CancellationToken cancellationToken)
    {
        const string sql = """
            INSERT INTO [Users] ([Id], [Username], [PasswordHash], [Role], [IsGuest], [Deleted], [CreatedUtc], [LastLoginUtc])
            VALUES (@Id, @Username, @PasswordHash, @Role, @IsGuest, @Deleted, @CreatedUtc, @LastLoginUtc)
            """;
        await using var conn = await _connectionFactory.CreateOpenConnection(cancellationToken);
        try
        {
            await conn.ExecuteAsync(new CommandDefinition(sql, user, cancellationToken: cancellationToken));
        }
        catch (Exception ex) when (user.IsGuest && IsUniqueViolation(ex))
        {
            // Multi-instance guest bootstrap: losing the duplicate-key race is success.
        }
    }

    /// <summary>Unique index or primary key violation (SQL Server errors 2601 and 2627).</summary>
    protected virtual bool IsUniqueViolation(Exception exception) =>
        exception is SqlException { Number: 2601 or 2627 };

    private const string AdminRailLockSql = "EXEC sp_getapplock @Resource = N'ConfigService.AdminRail', @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 5000;";

    /// <summary>
    /// Serializes every mutation that could violate the last-active-admin rail.
    /// Plain in-statement EXISTS checks are not enough under READ COMMITTED:
    /// two concurrent demotions could each see the other admin and both succeed.
    /// </summary>
    protected virtual Task AcquireAdminRailLock(DbConnection connection, DbTransaction transaction, CancellationToken cancellationToken) =>
        connection.ExecuteAsync(new CommandDefinition(AdminRailLockSql, transaction: transaction, cancellationToken: cancellationToken));

    public async Task<bool> SoftDeleteUser(Guid id, CancellationToken cancellationToken)
    {
        const string sql = """
            UPDATE [Users] SET [Deleted] = 1
            WHERE [Id] = @id AND [Deleted] = 0
              AND ([Role] <> @adminRole OR EXISTS (
                    SELECT 1 FROM [Users] u2
                    WHERE u2.[Role] = @adminRole AND u2.[Deleted] = 0 AND u2.[Id] <> @id))
            """;
        await using var conn = await _connectionFactory.CreateOpenConnection(cancellationToken);
        await using var tx = await conn.BeginTransactionAsync(cancellationToken);
        await AcquireAdminRailLock(conn, tx, cancellationToken);
        var rows = await conn.ExecuteAsync(new CommandDefinition(sql, new { id, adminRole = UserRoles.Admin }, tx, cancellationToken: cancellationToken));
        if (rows == 1)
        {
            await conn.ExecuteAsync(new CommandDefinition("DELETE FROM [Sessions] WHERE [UserId] = @id", new { id }, tx, cancellationToken: cancellationToken));
            await conn.ExecuteAsync(new CommandDefinition("DELETE FROM [PasswordResets] WHERE [UserId] = @id", new { id }, tx, cancellationToken: cancellationToken));
            await conn.ExecuteAsync(new CommandDefinition("DELETE FROM [PersonalAccessTokens] WHERE [UserId] = @id", new { id }, tx, cancellationToken: cancellationToken));
        }
        await tx.CommitAsync(cancellationToken);
        return rows == 1;
    }

    public async Task RestoreUser(Guid id, CancellationToken cancellationToken)
    {
        await using var conn = await _connectionFactory.CreateOpenConnection(cancellationToken);
        await conn.ExecuteAsync(new CommandDefinition(
            "UPDATE [Users] SET [Deleted] = 0 WHERE [Id] = @id AND [Deleted] = 1", new { id }, cancellationToken: cancellationToken));
    }

    public async Task PermanentlyDeleteUser(Guid id, CancellationToken cancellationToken)
    {
        await using var conn = await _connectionFactory.CreateOpenConnection(cancellationToken);
        await conn.ExecuteAsync(new CommandDefinition(
            "DELETE FROM [Users] WHERE [Id] = @id AND [Deleted] = 1", new { id }, cancellationToken: cancellationToken));
    }

    public async Task HardDeleteGuest(CancellationToken cancellationToken)
    {
        await using var conn = await _connectionFactory.CreateOpenConnection(cancellationToken);
        await conn.ExecuteAsync(new CommandDefinition(
            "DELETE FROM [Users] WHERE [IsGuest] = 1", cancellationToken: cancellationToken));
    }

    public async Task<bool> UpdateRole(Guid id, string role, CancellationToken cancellationToken)
    {
        const string sql = """
            UPDATE [Users] SET [Role] = @role
            WHERE [Id] = @id AND [Deleted] = 0
              AND (@role = @adminRole OR [Role] <> @adminRole OR EXISTS (
                    SELECT 1 FROM [Users] u2
                    WHERE u2.[Role] = @adminRole AND u2.[Deleted] = 0 AND u2.[Id] <> @id))
            """;
        await using var conn = await _connectionFactory.CreateOpenConnection(cancellationToken);
        await using var tx = await conn.BeginTransactionAsync(cancellationToken);
        await AcquireAdminRailLock(conn, tx, cancellationToken);
        var rows = await conn.ExecuteAsync(new CommandDefinition(sql, new { id, role, adminRole = UserRoles.Admin }, tx, cancellationToken: cancellationToken));
        await tx.CommitAsync(cancellationToken);
        return rows == 1;
    }

    public async Task UpdateLastLogin(Guid id, DateTime utc, CancellationToken cancellationToken)
    {
        await using var conn = await _connectionFactory.CreateOpenConnection(cancellationToken);
        await conn.ExecuteAsync(new CommandDefinition(
            "UPDATE [Users] SET [LastLoginUtc] = @utc WHERE [Id] = @id", new { id, utc }, cancellationToken: cancellationToken));
    }

    public async Task<bool> UpdatePasswordHash(Guid id, string newHash, string? expectedOldHash, CancellationToken cancellationToken)
    {
        const string sql = """
            UPDATE [Users] SET [PasswordHash] = @newHash
            WHERE [Id] = @id AND (@expectedOldHash IS NULL OR [PasswordHash] = @expectedOldHash)
            """;
        await using var conn = await _connectionFactory.CreateOpenConnection(cancellationToken);
        var rows = await conn.ExecuteAsync(new CommandDefinition(sql, new { id, newHash, expectedOldHash }, cancellationToken: cancellationToken));
        return rows == 1;
    }

    public async Task<List<UserInvite>> GetInvites(CancellationToken cancellationToken)
    {
        await using var conn = await _connectionFactory.CreateOpenConnection(cancellationToken);
        var invites = await conn.QueryAsync<UserInvite>(new CommandDefinition(
            "SELECT * FROM [UserInvites] WHERE [ExpiresUtc] > GETUTCDATE() ORDER BY [Username]", cancellationToken: cancellationToken));
        return invites.ToList();
    }

    public async Task UpsertInvite(UserInvite invite, CancellationToken cancellationToken)
    {
        const string sql = """
            DELETE FROM [UserInvites] WHERE [Username] = @Username;
            INSERT INTO [UserInvites] ([Id], [Token], [Username], [Role], [CreatedBy], [ExpiresUtc])
            VALUES (@Id, @Token, @Username, @Role, @CreatedBy, @ExpiresUtc);
            """;
        await using var conn = await _connectionFactory.CreateOpenConnection(cancellationToken);
        await using var tx = await conn.BeginTransactionAsync(cancellationToken);
        await conn.ExecuteAsync(new CommandDefinition(sql, invite, tx, cancellationToken: cancellationToken));
        await tx.CommitAsync(cancellationToken);
    }

    public async Task<Guid?> DeleteInvite(string username, CancellationToken cancellationToken)
    {
        await using var conn = await _connectionFactory.CreateOpenConnection(cancellationToken);
        return await conn.QueryFirstOrDefaultAsync<Guid?>(new CommandDefinition(
            "DELETE FROM [UserInvites] OUTPUT DELETED.[Id] WHERE [Username] = @username", new { username }, cancellationToken: cancellationToken));
    }

    public async Task<UserInvite?> ConsumeInvite(string token, CancellationToken cancellationToken)
    {
        // Atomic single-use consumption: concurrent redemptions cannot both get a row.
        const string sql = """
            DELETE FROM [UserInvites]
            OUTPUT DELETED.[Id], DELETED.[Token], DELETED.[Username], DELETED.[Role], DELETED.[CreatedBy], DELETED.[ExpiresUtc]
            WHERE [Token] = @token AND [ExpiresUtc] > GETUTCDATE()
            """;
        await using var conn = await _connectionFactory.CreateOpenConnection(cancellationToken);
        return await conn.QueryFirstOrDefaultAsync<UserInvite>(new CommandDefinition(sql, new { token }, cancellationToken: cancellationToken));
    }

    public async Task UpsertReset(PasswordReset reset, CancellationToken cancellationToken)
    {
        const string sql = """
            DELETE FROM [PasswordResets] WHERE [UserId] = @UserId;
            INSERT INTO [PasswordResets] ([Id], [Token], [UserId], [ExpiresUtc])
            VALUES (@Id, @Token, @UserId, @ExpiresUtc);
            """;
        await using var conn = await _connectionFactory.CreateOpenConnection(cancellationToken);
        await using var tx = await conn.BeginTransactionAsync(cancellationToken);
        await conn.ExecuteAsync(new CommandDefinition(sql, reset, tx, cancellationToken: cancellationToken));
        await tx.CommitAsync(cancellationToken);
    }

    public async Task<PasswordReset?> ConsumeReset(string token, CancellationToken cancellationToken)
    {
        const string sql = """
            DELETE FROM [PasswordResets]
            OUTPUT DELETED.[Id], DELETED.[Token], DELETED.[UserId], DELETED.[ExpiresUtc]
            WHERE [Token] = @token AND [ExpiresUtc] > GETUTCDATE()
            """;
        await using var conn = await _connectionFactory.CreateOpenConnection(cancellationToken);
        return await conn.QueryFirstOrDefaultAsync<PasswordReset>(new CommandDefinition(sql, new { token }, cancellationToken: cancellationToken));
    }

    public async Task DeleteResetsForUser(Guid userId, CancellationToken cancellationToken)
    {
        await using var conn = await _connectionFactory.CreateOpenConnection(cancellationToken);
        await conn.ExecuteAsync(new CommandDefinition(
            "DELETE FROM [PasswordResets] WHERE [UserId] = @userId", new { userId }, cancellationToken: cancellationToken));
    }

    public async Task InsertSession(Session session, CancellationToken cancellationToken)
    {
        await using var conn = await _connectionFactory.CreateOpenConnection(cancellationToken);
        await conn.ExecuteAsync(new CommandDefinition(
            "INSERT INTO [Sessions] ([Token], [UserId], [CreatedUtc], [ExpiresUtc]) VALUES (@Token, @UserId, @CreatedUtc, @ExpiresUtc)",
            session, cancellationToken: cancellationToken));
    }

    public async Task<SessionUser?> GetSessionUser(string token, CancellationToken cancellationToken)
    {
        // Joined to the live user row: role changes, soft deletes, and hard deletes
        // take effect on the next request. Expiry is authoritative here regardless of cleanup.
        const string sql = """
            SELECT u.[Id] AS UserId, u.[Username], u.[Role], u.[IsGuest], s.[ExpiresUtc]
            FROM [Sessions] s
            INNER JOIN [Users] u ON u.[Id] = s.[UserId]
            WHERE s.[Token] = @token AND s.[ExpiresUtc] > GETUTCDATE() AND u.[Deleted] = 0
            """;
        await using var conn = await _connectionFactory.CreateOpenConnection(cancellationToken);
        return await conn.QueryFirstOrDefaultAsync<SessionUser>(new CommandDefinition(sql, new { token }, cancellationToken: cancellationToken));
    }

    public async Task DeleteSession(string token, CancellationToken cancellationToken)
    {
        await using var conn = await _connectionFactory.CreateOpenConnection(cancellationToken);
        await conn.ExecuteAsync(new CommandDefinition(
            "DELETE FROM [Sessions] WHERE [Token] = @token", new { token }, cancellationToken: cancellationToken));
    }

    public async Task DeleteSessionsForUser(Guid userId, CancellationToken cancellationToken)
    {
        await using var conn = await _connectionFactory.CreateOpenConnection(cancellationToken);
        await conn.ExecuteAsync(new CommandDefinition(
            "DELETE FROM [Sessions] WHERE [UserId] = @userId", new { userId }, cancellationToken: cancellationToken));
    }

    public async Task DeleteOtherSessionsForUser(Guid userId, string keepToken, CancellationToken cancellationToken)
    {
        await using var conn = await _connectionFactory.CreateOpenConnection(cancellationToken);
        await conn.ExecuteAsync(new CommandDefinition(
            "DELETE FROM [Sessions] WHERE [UserId] = @userId AND [Token] <> @keepToken",
            new { userId, keepToken }, cancellationToken: cancellationToken));
    }

    public async Task CleanupExpired(CancellationToken cancellationToken)
    {
        // Bounded batches so a large backlog on a quiet system cannot block the login path.
        const string sql = """
            DELETE TOP (1000) FROM [Sessions] WHERE [ExpiresUtc] < GETUTCDATE();
            DELETE TOP (1000) FROM [UserInvites] WHERE [ExpiresUtc] < GETUTCDATE();
            DELETE TOP (1000) FROM [PasswordResets] WHERE [ExpiresUtc] < GETUTCDATE();
            """;
        await using var conn = await _connectionFactory.CreateOpenConnection(cancellationToken);
        await conn.ExecuteAsync(new CommandDefinition(sql, cancellationToken: cancellationToken));
    }

    public async Task<bool> ResetPasswordAndRevokeCredentials(Guid userId, string newHash, CancellationToken cancellationToken)
    {
        await using var conn = await _connectionFactory.CreateOpenConnection(cancellationToken);
        await using var tx = await conn.BeginTransactionAsync(cancellationToken);
        // The update locks the user row until the commit: a concurrent InsertToken waits on its owner-row lock and
        // then finds its Session gone.
        var rows = await conn.ExecuteAsync(new CommandDefinition(
            "UPDATE [Users] SET [PasswordHash] = @newHash WHERE [Id] = @userId", new { userId, newHash }, tx, cancellationToken: cancellationToken));
        if (rows != 1)
        {
            await tx.RollbackAsync(cancellationToken);
            return false;
        }

        await conn.ExecuteAsync(new CommandDefinition("DELETE FROM [Sessions] WHERE [UserId] = @userId", new { userId }, tx, cancellationToken: cancellationToken));
        await conn.ExecuteAsync(new CommandDefinition("DELETE FROM [PersonalAccessTokens] WHERE [UserId] = @userId", new { userId }, tx, cancellationToken: cancellationToken));
        await tx.CommitAsync(cancellationToken);
        return true;
    }

    // ---------- Personal Access Tokens ----------

    /// <summary>
    /// Locks the owner row for the rest of the transaction and returns it only when the user is live
    /// (not soft-deleted, not guest). A concurrent soft delete then either waits for the token write
    /// (and deletes the new token with the user's other tokens) or wins and makes this check fail.
    /// Parameter: <c>@UserId</c>.
    /// </summary>
    protected virtual string LockLiveUserSql =>
        "SELECT [Id] FROM [Users] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = @UserId AND [Deleted] = 0 AND [IsGuest] = 0";

    private async Task<bool> LockLiveUser(DbConnection conn, DbTransaction tx, Guid userId, CancellationToken cancellationToken)
    {
        var id = await conn.QueryFirstOrDefaultAsync<Guid?>(new CommandDefinition(LockLiveUserSql, new { UserId = userId }, tx, cancellationToken: cancellationToken));
        return id != null;
    }

    public async Task<TokenInsertResult> InsertToken(PersonalAccessToken token, int maxPerUser, string sessionToken, CancellationToken cancellationToken)
    {
        const string insertSql = """
            INSERT INTO [PersonalAccessTokens] ([Id], [UserId], [Name], [TokenHash], [Scope], [CreatedUtc], [ExpiresUtc], [LastUsedUtc])
            VALUES (@Id, @UserId, @Name, @TokenHash, @Scope, @CreatedUtc, @ExpiresUtc, @LastUsedUtc)
            """;
        await using var conn = await _connectionFactory.CreateOpenConnection(cancellationToken);
        await using var tx = await conn.BeginTransactionAsync(cancellationToken);
        if (!await LockLiveUser(conn, tx, token.UserId, cancellationToken))
            return TokenInsertResult.UserNotLive;

        // Under the owner-row lock: a password reset that revoked the issuing Session has committed before this
        // read, or waits for this transaction (and then deletes the new token too).
        var session = await conn.ExecuteScalarAsync<int>(new CommandDefinition(
            "SELECT COUNT(*) FROM [Sessions] WHERE [Token] = @sessionToken AND [UserId] = @UserId",
            new { sessionToken, token.UserId }, tx, cancellationToken: cancellationToken));
        if (session == 0)
            return TokenInsertResult.SessionNotFound;

        var count = await conn.ExecuteScalarAsync<int>(new CommandDefinition(
            "SELECT COUNT(*) FROM [PersonalAccessTokens] WHERE [UserId] = @UserId", new { token.UserId }, tx, cancellationToken: cancellationToken));
        if (count >= maxPerUser)
            return TokenInsertResult.LimitReached;

        // The owner row is locked, so no other create for this user can slip in between check and insert.
        var sameName = await conn.ExecuteScalarAsync<int>(new CommandDefinition(
            "SELECT COUNT(*) FROM [PersonalAccessTokens] WHERE [UserId] = @UserId AND LOWER([Name]) = LOWER(@Name)",
            new { token.UserId, token.Name }, tx, cancellationToken: cancellationToken));
        if (sameName > 0)
            return TokenInsertResult.NameTaken;

        try
        {
            await conn.ExecuteAsync(new CommandDefinition(insertSql, token, tx, cancellationToken: cancellationToken));
        }
        catch (Exception ex) when (IsUniqueViolation(ex))
        {
            // Backstop for the unique (UserId, Name) index.
            return TokenInsertResult.NameTaken;
        }
        await tx.CommitAsync(cancellationToken);
        return TokenInsertResult.Created;
    }

    public async Task<bool> RegenerateToken(Guid tokenId, Guid ownerId, byte[] newHash, DateTime expiresUtc, CancellationToken cancellationToken)
    {
        const string sql = """
            UPDATE [PersonalAccessTokens] SET [TokenHash] = @newHash, [ExpiresUtc] = @expiresUtc, [LastUsedUtc] = NULL
            WHERE [Id] = @tokenId AND [UserId] = @ownerId
            """;
        await using var conn = await _connectionFactory.CreateOpenConnection(cancellationToken);
        await using var tx = await conn.BeginTransactionAsync(cancellationToken);
        if (!await LockLiveUser(conn, tx, ownerId, cancellationToken))
            return false;
        var rows = await conn.ExecuteAsync(new CommandDefinition(sql, new { tokenId, ownerId, newHash, expiresUtc }, tx, cancellationToken: cancellationToken));
        await tx.CommitAsync(cancellationToken);
        return rows == 1;
    }

    public async Task<TokenUser?> GetTokenUser(byte[] tokenHash, DateTime now, CancellationToken cancellationToken)
    {
        // Joined to the live user row: Role changes and user deletes take effect on the next request.
        // Expiry is authoritative here regardless of cleanup.
        const string sql = """
            SELECT t.[Id] AS TokenId, t.[Name] AS TokenName, t.[Scope], t.[TokenHash],
                   u.[Id] AS UserId, u.[Username], u.[Role], t.[ExpiresUtc]
            FROM [PersonalAccessTokens] t
            INNER JOIN [Users] u ON u.[Id] = t.[UserId]
            WHERE t.[TokenHash] = @tokenHash AND t.[ExpiresUtc] > @now AND u.[Deleted] = 0 AND u.[IsGuest] = 0
            """;
        await using var conn = await _connectionFactory.CreateOpenConnection(cancellationToken);
        return await conn.QueryFirstOrDefaultAsync<TokenUser>(new CommandDefinition(sql, new { tokenHash, now }, cancellationToken: cancellationToken));
    }

    // List and single-row reads leave TokenHash out: nothing outside validation needs the hash.
    private const string TokenColumns = "[Id], [UserId], [Name], [Scope], [CreatedUtc], [ExpiresUtc], [LastUsedUtc]";

    public async Task<List<PersonalAccessToken>> GetTokensForUser(Guid userId, CancellationToken cancellationToken)
    {
        await using var conn = await _connectionFactory.CreateOpenConnection(cancellationToken);
        var tokens = await conn.QueryAsync<PersonalAccessToken>(new CommandDefinition(
            $"SELECT {TokenColumns} FROM [PersonalAccessTokens] WHERE [UserId] = @userId ORDER BY [Name]",
            new { userId }, cancellationToken: cancellationToken));
        return tokens.ToList();
    }

    public async Task<List<TokenWithOwner>> GetAllTokens(CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT t.[Id], t.[Name], t.[UserId], u.[Username] AS Owner, t.[LastUsedUtc]
            FROM [PersonalAccessTokens] t
            INNER JOIN [Users] u ON u.[Id] = t.[UserId]
            ORDER BY u.[Username], t.[Name]
            """;
        await using var conn = await _connectionFactory.CreateOpenConnection(cancellationToken);
        var tokens = await conn.QueryAsync<TokenWithOwner>(new CommandDefinition(sql, cancellationToken: cancellationToken));
        return tokens.ToList();
    }

    public async Task<PersonalAccessToken?> GetToken(Guid id, CancellationToken cancellationToken)
    {
        await using var conn = await _connectionFactory.CreateOpenConnection(cancellationToken);
        return await conn.QueryFirstOrDefaultAsync<PersonalAccessToken>(new CommandDefinition(
            $"SELECT {TokenColumns} FROM [PersonalAccessTokens] WHERE [Id] = @id", new { id }, cancellationToken: cancellationToken));
    }

    public async Task<bool> DeleteToken(Guid id, CancellationToken cancellationToken)
    {
        await using var conn = await _connectionFactory.CreateOpenConnection(cancellationToken);
        var rows = await conn.ExecuteAsync(new CommandDefinition(
            "DELETE FROM [PersonalAccessTokens] WHERE [Id] = @id", new { id }, cancellationToken: cancellationToken));
        return rows == 1;
    }

    public async Task DeleteTokensForUser(Guid userId, CancellationToken cancellationToken)
    {
        await using var conn = await _connectionFactory.CreateOpenConnection(cancellationToken);
        await conn.ExecuteAsync(new CommandDefinition(
            "DELETE FROM [PersonalAccessTokens] WHERE [UserId] = @userId", new { userId }, cancellationToken: cancellationToken));
    }

    public async Task TouchTokenLastUsed(Guid id, DateTime now, CancellationToken cancellationToken)
    {
        // Guarded: a busy agent writes at most once per minute per token.
        const string sql = """
            UPDATE [PersonalAccessTokens] SET [LastUsedUtc] = @now
            WHERE [Id] = @id AND ([LastUsedUtc] IS NULL OR [LastUsedUtc] < @cutoff)
            """;
        var cutoff = now.AddMinutes(-1);
        await using var conn = await _connectionFactory.CreateOpenConnection(cancellationToken);
        await conn.ExecuteAsync(new CommandDefinition(sql, new { id, now, cutoff }, cancellationToken: cancellationToken));
    }

    public async Task CleanupExpiredTokens(DateTime cutoff, CancellationToken cancellationToken)
    {
        // Bounded batch, as CleanupExpired does for sessions.
        await using var conn = await _connectionFactory.CreateOpenConnection(cancellationToken);
        await conn.ExecuteAsync(new CommandDefinition(CleanupExpiredTokensSql, new { cutoff }, cancellationToken: cancellationToken));
    }

    /// <summary>
    /// Deletes one bounded batch (1000 rows) of tokens that expired before <c>@cutoff</c>. SQL Server only
    /// (<c>DELETE TOP</c>); the SQLite test subclass replaces it.
    /// </summary>
    protected virtual string CleanupExpiredTokensSql =>
        "DELETE TOP (1000) FROM [PersonalAccessTokens] WHERE [ExpiresUtc] < @cutoff";
}
