using System.Data.Common;
using pote.Config.DbModel;

namespace pote.Config.DataProvider.Interfaces;

public interface IAdminDataProvider : IDataProvider
{
    /// <summary>
    /// Returns all configurations (without history). A header whose content cannot be decrypted (or parsed, in the file
    /// provider) is left out, with a warning in the log. Every other error, and a cancel, goes to the caller.
    /// </summary>
    Task<List<ConfigurationHeader>> GetAllConfigurationHeaders(CancellationToken cancellationToken);
    /// <summary>Returns a configuration (with its history)</summary>
    Task<ConfigurationHeader> GetConfiguration(string id, CancellationToken cancellationToken, bool includeHistory = true);
    /// <summary>History entries of a header (state before each save), newest first.</summary>
    Task<List<HeaderHistoryEntry>> GetHeaderHistory(string id, int page, int pageSize, CancellationToken cancellationToken);
    /// <summary>One history entry of a header; <c>null</c> when it does not exist or belongs to another header.</summary>
    Task<HeaderHistoryEntry?> GetHeaderHistoryEntry(string headerId, int historyId, CancellationToken cancellationToken);
    /// <summary>
    /// History of one section: its state in each header history entry that holds it, newest first, with the
    /// author of that state.
    /// </summary>
    Task<List<SectionHistoryEntry>> GetConfigurationHistory(string headerId, string id, int page, int pageSize, CancellationToken cancellationToken);

    /// <summary>Deletes a header. A soft delete increments its version and records <paramref name="deletedBy"/> as the author.</summary>
    void DeleteConfiguration(string id, bool permanent, string? deletedBy = null);
    /// <summary>
    /// Saves a header with its sections in one transaction under the configuration write lock.
    /// Returns the header's new version. Throws <see cref="ConfigurationSaveException"/> when the
    /// save is refused (nothing is written then).
    /// </summary>
    Task<int> InsertConfiguration(ConfigurationHeader header, CancellationToken cancellationToken, SaveOptions? options = null);

    /// <summary>Reads the <see cref="DatabaseStamp"/> on the given connection and transaction.</summary>
    Task<DatabaseStamp> ReadStamp(DbConnection connection, DbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Reads the <see cref="DatabaseStamp"/> on a connection of its own (no write lock).</summary>
    Task<DatabaseStamp> ReadStamp(CancellationToken cancellationToken);

    /// <summary>
    /// The ids of all live (not deleted) headers, read without their sections. Compared with
    /// <see cref="GetAllConfigurationHeaders"/>, which skips a header it cannot decrypt.
    /// </summary>
    Task<List<string>> GetLiveHeaderIds(CancellationToken cancellationToken);

    //Task<Configuration> Update(Configuration configuration, CancellationToken cancellationToken);
    
    /// <summary>Inserts an environment or renames it, under the write lock. Never changes "Agents may write".
    /// Throws <see cref="EntityNameException"/> when a new or changed name is empty or taken. A new or changed name is stored trimmed; an unchanged name stays as it is.</summary>
    Task UpsertEnvironment(DbModel.Environment environment, CancellationToken cancellationToken);
    /// <summary>Deletes an environment and its junction rows in one transaction under the write lock.</summary>
    Task DeleteEnvironment(string id, CancellationToken cancellationToken);
    /// <summary>
    /// Sets "Agents may write" of an environment in one transaction: write lock, update,
    /// <paramref name="audit"/> on the same connection and transaction, commit. Returns <c>false</c>
    /// (nothing written) for an unknown id. When <paramref name="audit"/> throws, nothing is written.
    /// </summary>
    Task<bool> SetAgentsMayWrite(string id, bool value, Func<DbConnection, DbTransaction, CancellationToken, Task> audit, CancellationToken cancellationToken);

    /// <summary>
    /// The display color group per environment id. Separate from <c>GetEnvironments</c>, which Config.Api calls on every
    /// resolution: a display-only column must not be able to stop that.
    /// </summary>
    Task<Dictionary<string, string>> GetEnvironmentColorGroups(CancellationToken cancellationToken);
    /// <summary>Sets the display color group of an environment. Same transaction contract as <see cref="SetAgentsMayWrite"/>.</summary>
    Task<bool> SetEnvironmentColorGroup(string id, string value, Func<DbConnection, DbTransaction, CancellationToken, Task> audit, CancellationToken cancellationToken);

    /// <summary>Inserts an application or renames it, under the write lock.
    /// Throws <see cref="EntityNameException"/> when a new or changed name is empty or taken. A new or changed name is stored trimmed; an unchanged name stays as it is.</summary>
    Task UpsertApplication(DbModel.Application application, CancellationToken cancellationToken);
    /// <summary>Deletes an application and its junction rows in one transaction under the write lock.</summary>
    Task DeleteApplication(string id, CancellationToken cancellationToken);

    Task<Settings> GetSettings(CancellationToken cancellationToken);
    /// <summary>Saves the settings under the write lock.</summary>
    Task SaveSettings(Settings settings, CancellationToken cancellationToken);
    
    /// <summary>The names and versions of all API keys, without the keys.</summary>
    Task<List<ApiKeyInfo>> GetApiKeyInfos(CancellationToken cancellationToken);
    /// <summary>One API key by its exact name; <c>null</c> when it is not stored.</summary>
    Task<ApiKeyValue?> GetApiKey(string name, CancellationToken cancellationToken);
    /// <summary>
    /// Adds one API key in one transaction: write lock, checks, insert, <paramref name="audit"/>, commit. The name and the key
    /// are stored trimmed. Throws <see cref="EntityNameException"/> or <see cref="ApiKeyException"/> when it is refused.
    /// </summary>
    Task<ApiKeyInfo> AddApiKey(string name, string key, ApiKeyAudit audit, CancellationToken cancellationToken);
    /// <summary>
    /// Changes the name, the key or both of one API key; <c>null</c> stays as it is stored. Same transaction contract and
    /// exceptions as <see cref="AddApiKey"/>. Refused as <see cref="ApiKeyErrorKind.Changed"/> when the row is not the loaded one.
    /// </summary>
    Task<ApiKeyInfo> ChangeApiKey(string name, string version, string? newName, string? newKey, ApiKeyAudit audit, CancellationToken cancellationToken);
    /// <summary>Deletes one API key. Same contract as <see cref="ChangeApiKey"/>.</summary>
    Task DeleteApiKey(string name, string version, ApiKeyAudit audit, CancellationToken cancellationToken);

    Task InsertSecret(SecretHeader header, CancellationToken cancellationToken);
    Task DeleteSecret(string id, CancellationToken cancellationToken);
    /// <summary>Returns all secrets with their values. Skips a header by the same rule as <see cref="GetAllConfigurationHeaders"/>.</summary>
    Task<List<SecretHeader>> GetAllSecretHeaders(CancellationToken cancellationToken);
    Task<SecretHeader> GetSecret(string id, CancellationToken cancellationToken, bool includeHistory = true);
}