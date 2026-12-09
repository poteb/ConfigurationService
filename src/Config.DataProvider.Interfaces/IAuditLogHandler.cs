using System.Data.Common;

namespace pote.Config.DataProvider.Interfaces;

public interface IAuditLogHandler
{
    Task AuditLogConfiguration(string id, string callerIp, string? username, string action, string content);
    /// <summary>As the five-parameter overload, and records the name of the Personal Access Token that acted.</summary>
    Task AuditLogConfiguration(string id, string callerIp, string? username, string action, string content, string? tokenName);
    Task AuditLogEnvironment(string id, string callerIp, string? username, string action, string content);
    Task AuditLogApplication(string id, string callerIp, string? username, string action, string content);
    Task AuditLogSettings(string id, string callerIp, string? username, string action, string content);
    Task AuditLogApiKeys(string id, string callerIp, string? username, string action, string content);
    Task AuditLogSecrets(string id, string callerIp, string? username, string action, string content);
    Task AuditLogUser(string entityId, string callerIp, string? username, string action, string content);
    /// <summary>Personal Access Token events (<c>EntityType</c> <c>PersonalAccessToken</c>, entity id = token id). Never pass a token value.</summary>
    Task AuditLogToken(string tokenId, string callerIp, string? username, string action, string content);

    /// <summary>
    /// Writes an audit row on the given connection and transaction, so it commits or rolls back
    /// with the caller's write. Throws on failure (the caller's transaction must then roll back).
    /// </summary>
    Task AuditLogInTransaction(DbConnection connection, DbTransaction transaction, string entityType, string entityId, string callerIp, string? username, string? tokenName, string action, string content);
}
