using System.Data.Common;
using pote.Config.DbModel;

namespace pote.Config.DataProvider.Interfaces;

public interface IAdminDataProvider : IDataProvider
{
    /// <summary>Returns all configurations (without history)</summary>
    Task<List<ConfigurationHeader>> GetAllConfigurationHeaders(CancellationToken cancellationToken);
    /// <summary>Returns a configuration (with its history)</summary>
    Task<ConfigurationHeader> GetConfiguration(string id, CancellationToken cancellationToken, bool includeHistory = true);
    /// <summary>History entries of a header (state before each save), newest first.</summary>
    Task<List<HeaderHistoryEntry>> GetHeaderHistory(string id, int page, int pageSize, CancellationToken cancellationToken);
    /// <summary>One history entry of a header; <c>null</c> when it does not exist or belongs to another header.</summary>
    Task<HeaderHistoryEntry?> GetHeaderHistoryEntry(string headerId, int historyId, CancellationToken cancellationToken);
    Task<List<Configuration>> GetConfigurationHistory(string headerId, string id, int page, int pageSize, CancellationToken cancellationToken);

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

    //Task<Configuration> Update(Configuration configuration, CancellationToken cancellationToken);
    
    Task UpsertEnvironment(DbModel.Environment environment, CancellationToken cancellationToken);
    Task DeleteEnvironment(string id, CancellationToken cancellationToken);
    
    Task UpsertApplication(DbModel.Application application, CancellationToken cancellationToken);
    Task DeleteApplication(string id, CancellationToken cancellationToken);
    
    Task<Settings> GetSettings(CancellationToken cancellationToken);
    Task SaveSettings(Settings settings, CancellationToken cancellationToken);
    
    Task SaveApiKeys(ApiKeys apiKeys, CancellationToken cancellationToken);

    Task InsertSecret(SecretHeader header, CancellationToken cancellationToken);
    Task DeleteSecret(string id, CancellationToken cancellationToken);
    Task<List<SecretHeader>> GetAllSecretHeaders(CancellationToken cancellationToken);
    Task<SecretHeader> GetSecret(string id, CancellationToken cancellationToken, bool includeHistory = true);
}