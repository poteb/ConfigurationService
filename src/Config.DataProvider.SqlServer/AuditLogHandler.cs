using System.Data.Common;
using Dapper;
using pote.Config.DataProvider.Interfaces;

namespace pote.Config.DataProvider.SqlServer;

public class AuditLogHandler : IAuditLogHandler
{
    // CreatedUtc is a parameter (not GETUTCDATE()), so the SQL also runs on SQLite.
    private const string InsertSql =
        "INSERT INTO [AuditLog] ([EntityType], [EntityId], [CallerIp], [Username], [TokenName], [Action], [Content], [CreatedUtc]) " +
        "VALUES (@entityType, @entityId, @callerIp, @username, @tokenName, @action, @content, @createdUtc)";

    private readonly SqlConnectionFactory _connectionFactory;

    public AuditLogHandler(SqlConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    public Task AuditLogConfiguration(string id, string callerIp, string? username, string action, string content) => InsertAuditLog("Configuration", id, callerIp, username, null, action, content);

    public Task AuditLogConfiguration(string id, string callerIp, string? username, string action, string content, string? tokenName) => InsertAuditLog("Configuration", id, callerIp, username, tokenName, action, content);

    public Task AuditLogEnvironment(string id, string callerIp, string? username, string action, string content) => InsertAuditLog("Environment", id, callerIp, username, null, action, content);

    public Task AuditLogApplication(string id, string callerIp, string? username, string action, string content) => InsertAuditLog("Application", id, callerIp, username, null, action, content);

    public Task AuditLogSettings(string id, string callerIp, string? username, string action, string content) => InsertAuditLog("Settings", id, callerIp, username, null, action, content);

    public Task AuditLogApiKeys(string id, string callerIp, string? username, string action, string content) => InsertAuditLog("ApiKeys", id, callerIp, username, null, action, content);

    public Task AuditLogSecrets(string id, string callerIp, string? username, string action, string content) => InsertAuditLog("Secrets", id, callerIp, username, null, action, content);

    public Task AuditLogUser(string entityId, string callerIp, string? username, string action, string content) => InsertAuditLog("User", entityId, callerIp, username, null, action, content);

    public Task AuditLogToken(string tokenId, string callerIp, string? username, string action, string content) => InsertAuditLog("PersonalAccessToken", tokenId, callerIp, username, null, action, content);

    public async Task AuditLogInTransaction(DbConnection connection, DbTransaction transaction, string entityType, string entityId, string callerIp, string? username, string? tokenName, string action, string content)
    {
        await connection.ExecuteAsync(new CommandDefinition(InsertSql,
            Parameters(entityType, entityId, callerIp, username, tokenName, action, content), transaction));
    }

    private async Task InsertAuditLog(string entityType, string entityId, string callerIp, string? username, string? tokenName, string action, string content)
    {
        await using var conn = await _connectionFactory.CreateOpenConnection();
        await conn.ExecuteAsync(InsertSql, Parameters(entityType, entityId, callerIp, username, tokenName, action, content));
    }

    private static object Parameters(string entityType, string entityId, string callerIp, string? username, string? tokenName, string action, string content) =>
        new { entityType, entityId, callerIp, username, tokenName, action, content, createdUtc = DateTime.UtcNow };
}
