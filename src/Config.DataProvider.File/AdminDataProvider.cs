using System.Data.Common;
using Microsoft.Extensions.Logging;
using Newtonsoft.Json;
using pote.Config.DataProvider.Interfaces;
using pote.Config.DbModel;
using pote.Config.Encryption;
using pote.Config.Shared;
using Environment=pote.Config.DbModel.Environment;

namespace pote.Config.DataProvider.File;

public class AdminDataProvider : IAdminDataProvider
{
    private readonly IFileHandler _fileHandler;
    private readonly IApplicationDataAccess _applicationDataAccess;
    private readonly IEnvironmentDataAccess _environmentDataAccess;
    private readonly EncryptionSettings _encryptionSettings;
    private readonly DataProvider _dataProvider;
    private readonly ILogger<AdminDataProvider> _logger;

    public AdminDataProvider(IFileHandler fileHandler, IApplicationDataAccess applicationDataAccess, IEnvironmentDataAccess environmentDataAccess, ISecretDataAccess secretDataAccess, EncryptionSettings encryptionSettings, ILogger<AdminDataProvider> logger)
    {
        _fileHandler = fileHandler;
        _applicationDataAccess = applicationDataAccess;
        _environmentDataAccess = environmentDataAccess;
        _encryptionSettings = encryptionSettings;
        _logger = logger;

        _dataProvider = new DataProvider(fileHandler, environmentDataAccess, applicationDataAccess, secretDataAccess, encryptionSettings);
    }

    public async Task<List<ConfigurationHeader>> GetAllConfigurationHeaders(CancellationToken cancellationToken)
    {
        var result = new List<ConfigurationHeader>();
        foreach (var id in HeaderIds(_fileHandler.GetConfigurationFiles()))
        {
            // The read is not in the try: a file access error or a cancel must not give an incomplete list.
            var json = await _fileHandler.GetConfigurationContent(id, cancellationToken);
            try
            {
                result.Add(ParseConfiguration(id, json));
            }
            catch (Exception)
            {
                // Without the exception: its text can hold content.
                _logger.LogWarning("Configuration header {HeaderId} cannot be read or decrypted and is not in the list", id);
            }
        }

        return result;
    }

    public async Task<ConfigurationHeader> GetConfiguration(string id, CancellationToken cancellationToken, bool includeHistory = true)
    {
        return ParseConfiguration(id, await _fileHandler.GetConfigurationContent(id, cancellationToken));
    }

    private ConfigurationHeader ParseConfiguration(string id, string json)
    {
        var header = JsonConvert.DeserializeObject<ConfigurationHeader>(json);
        if (header == null) throw new KeyNotFoundException($"Could not read json from file {id}");
        EncryptionHandler.Decrypt(header.Configurations, _encryptionSettings.JsonEncryptionKey);
        return header;
    }

    public async Task<Configuration> GetConfiguration(string name, string applicationId, string environment, CancellationToken cancellationToken)
    {
        var configuration = await _dataProvider.GetConfiguration(name, applicationId, environment, cancellationToken);
        EncryptionHandler.Decrypt(configuration, _encryptionSettings.JsonEncryptionKey);
        return configuration;
    }

    public async Task<ApiKeys> GetApiKeys(CancellationToken cancellationToken)
    {
        var apiKeyString = await _fileHandler.GetApiKeys(cancellationToken);
        var apiKeys = JsonConvert.DeserializeObject<ApiKeys>(apiKeyString, new ApiKeyEntryConverter());
        if (apiKeys == null) return new ApiKeys();
        EncryptionHandler.Decrypt(apiKeys, _encryptionSettings.JsonEncryptionKey);
        return apiKeys;
    }

    public async Task<string> GetSecretValue(string name, string applicationId, string environmentId, CancellationToken cancellationToken)
    {
        return await _dataProvider.GetSecretValue(name, applicationId, applicationId, cancellationToken);
    }

    // The Admin API does not start with this provider (UserDataAccess); Config.Api reads the keys with GetApiKeys.
    private static NotSupportedException ApiKeysNotSupported() => new("The file data provider does not support the administration of API keys.");

    public Task<List<ApiKeyInfo>> GetApiKeyInfos(CancellationToken cancellationToken) => throw ApiKeysNotSupported();
    public Task<ApiKeyValue?> GetApiKey(string name, CancellationToken cancellationToken) => throw ApiKeysNotSupported();
    public Task<ApiKeyInfo> AddApiKey(string name, string key, ApiKeyAudit audit, CancellationToken cancellationToken) => throw ApiKeysNotSupported();
    public Task<ApiKeyInfo> ChangeApiKey(string name, string version, string? newName, string? newKey, ApiKeyAudit audit, CancellationToken cancellationToken) => throw ApiKeysNotSupported();
    public Task DeleteApiKey(string name, string version, ApiKeyAudit audit, CancellationToken cancellationToken) => throw ApiKeysNotSupported();

    /// <summary>File history has no row ids: every entry has <c>Id = 0</c> and no <c>CreatedUtc</c>.</summary>
    public async Task<List<HeaderHistoryEntry>> GetHeaderHistory(string id, int page, int pageSize, CancellationToken cancellationToken)
    {
        var historyJson = await _fileHandler.GetHeaderHistory(id, page, pageSize, cancellationToken);
        var result = new List<HeaderHistoryEntry>();
        foreach (var json in historyJson)
        {
            var header = JsonConvert.DeserializeObject<ConfigurationHeader>(json) 
                                ?? new ConfigurationHeader { Id = Guid.Empty.ToString(), Name = "Unable to read json"};
            EncryptionHandler.Decrypt(header.Configurations, _encryptionSettings.JsonEncryptionKey);
            result.Add(new HeaderHistoryEntry { Id = 0, Header = header });
        }
        return result;
    }

    public Task<HeaderHistoryEntry?> GetHeaderHistoryEntry(string headerId, int historyId, CancellationToken cancellationToken)
    {
        throw new NotSupportedException("History entries by id are not supported by the file data provider.");
    }
    
    /// <summary>
    /// The author fields come from the snapshot. Snapshots written by this provider have none (it ignores author
    /// columns), so they are usually <c>null</c>.
    /// </summary>
    public async Task<List<SectionHistoryEntry>> GetConfigurationHistory(string headerId, string id, int page, int pageSize, CancellationToken cancellationToken)
    {
        var historyJson = await _fileHandler.GetHeaderHistory(headerId, page, pageSize, cancellationToken);
        var result = new List<SectionHistoryEntry>();
        foreach (var json in historyJson)
        {
            var header = JsonConvert.DeserializeObject<ConfigurationHeader>(json);
            var configuration = header?.Configurations.FirstOrDefault(c => c.Id == id);
            if (header == null || configuration == null) continue;
            EncryptionHandler.Decrypt(configuration, _encryptionSettings.JsonEncryptionKey);
            result.Add(new SectionHistoryEntry
            {
                Section = configuration, UpdatedBy = header.UpdatedBy, UpdatedByToken = header.UpdatedByToken, ChangeNote = header.ChangeNote
            });
        }
        return result.OrderByDescending(e => e.Section.CreatedUtc).ToList();
    }

    public void DeleteConfiguration(string id, bool permanent, string? deletedBy = null)
    {
        _fileHandler.DeleteConfiguration(id, permanent);
    }

    /// <summary>
    /// Legacy upsert only: author columns and hooks are ignored and the returned version is 0.
    /// Conditional modes throw <see cref="NotSupportedException"/>.
    /// </summary>
    public async Task<int> InsertConfiguration(ConfigurationHeader header, CancellationToken cancellationToken, SaveOptions? options = null)
    {
        if (options != null && options.Mode != SaveMode.Upsert)
            throw new NotSupportedException($"Save mode {options.Mode} is not supported by the file data provider.");

        var settings = await GetSettings(cancellationToken);
        header.Configurations.ForEach(c =>
        {
            c.CreatedUtc = header.CreatedUtc;
            c.IsJsonEncrypted = c.IsJsonEncrypted || header.IsJsonEncrypted || settings.EncryptAllJson;
            EncryptionHandler.Encrypt(c, _encryptionSettings.JsonEncryptionKey);
        });
        await _fileHandler.WriteConfigurationContent(header.Id, JsonConvert.SerializeObject(header), cancellationToken);
        return 0;
    }

    public Task<DatabaseStamp> ReadStamp(DbConnection connection, DbTransaction transaction, CancellationToken cancellationToken)
    {
        throw new NotSupportedException("The file data provider has no database stamp.");
    }

    public Task<DatabaseStamp> ReadStamp(CancellationToken cancellationToken)
    {
        throw new NotSupportedException("The file data provider has no database stamp.");
    }

    /// <summary>The ids of the header files (a soft delete moves the file to the history folder).</summary>
    public Task<List<string>> GetLiveHeaderIds(CancellationToken cancellationToken)
    {
        return Task.FromResult(HeaderIds(_fileHandler.GetConfigurationFiles()).ToList());
    }

    /// <summary>
    /// The ids of the header files. Another file in the folder is not a header: the file handler reads and writes only
    /// <c>id.txt</c>, and it replaces an extension in the id, so it cannot read <c>id.old.txt</c>.
    /// </summary>
    private static IEnumerable<string> HeaderIds(IEnumerable<string> files) =>
        files.Where(f => Path.GetExtension(f).Equals(".txt", StringComparison.OrdinalIgnoreCase))
            .Select(f => Path.GetFileNameWithoutExtension(f))
            .Where(id => id.Length > 0 && !id.Contains('.'));

    
    public async Task UpsertEnvironment(Environment environment, CancellationToken cancellationToken)
    {
        // No lock here (legacy provider): two saves at the same time can still store the same name.
        var stored = (await GetEnvironments(cancellationToken)).Select(s => (s.Id, (string?)s.Name)).ToList();
        var existing = stored.Select(s => s.Id).FirstOrDefault(id => id == environment.Id);
        var toStore = new Environment
        {
            Id = environment.Id,
            Name = EntityNames.CheckEnvironment(existing, environment.Name, stored),
            AgentsMayWrite = environment.AgentsMayWrite
        };
        await _fileHandler.WriteEnvironmentContent(environment.Id, JsonConvert.SerializeObject(toStore), cancellationToken);
    }

    public Task DeleteEnvironment(string id, CancellationToken cancellationToken)
    {
        _fileHandler.DeleteEnvironment(id);
        return Task.CompletedTask;
    }

    public Task<bool> SetAgentsMayWrite(string id, bool value, Func<DbConnection, DbTransaction, CancellationToken, Task> audit, CancellationToken cancellationToken)
    {
        throw new NotSupportedException("The file data provider does not support \"Agents may write\".");
    }

    /// <summary>Not stored by the file provider: every environment has the default group.</summary>
    public Task<Dictionary<string, string>> GetEnvironmentColorGroups(CancellationToken cancellationToken) =>
        Task.FromResult(new Dictionary<string, string>());

    public Task<bool> SetEnvironmentColorGroup(string id, string value, Func<DbConnection, DbTransaction, CancellationToken, Task> audit, CancellationToken cancellationToken)
    {
        throw new NotSupportedException("The file data provider does not support environment color groups.");
    }


    public async Task UpsertApplication(Application application, CancellationToken cancellationToken)
    {
        // No lock here (legacy provider): two saves at the same time can still store the same name.
        var stored = (await GetApplications(cancellationToken)).Select(s => (s.Id, (string?)s.Name)).ToList();
        var existing = stored.Select(s => s.Id).FirstOrDefault(id => id == application.Id);
        var toStore = new Application
        {
            Id = application.Id,
            Name = EntityNames.CheckApplication(existing, application.Name, stored)
        };
        await _fileHandler.WriteApplicationContent(application.Id, JsonConvert.SerializeObject(toStore), cancellationToken);
    }

    public Task DeleteApplication(string id, CancellationToken cancellationToken)
    {
        _fileHandler.DeleteApplication(id);
        return Task.CompletedTask;
    }

    public async Task<List<Application>> GetApplications(CancellationToken cancellationToken)
    {
        return await _applicationDataAccess.GetApplications(cancellationToken);
    }

    public async Task<Application> GetApplication(string idOrName, CancellationToken cancellationToken)
    {
        return await _applicationDataAccess.GetApplication(idOrName, cancellationToken);
    }

    public async Task<List<Environment>> GetEnvironments(CancellationToken cancellationToken)
    {
        return await _environmentDataAccess.GetEnvironments(cancellationToken);
    }

    public Task<Environment> GetEnvironment(string idOrName, CancellationToken cancellationToken)
    {
        return _environmentDataAccess.GetEnvironment(idOrName, cancellationToken);
    }


    public async Task<Settings> GetSettings(CancellationToken cancellationToken)
    {
        var json = await _fileHandler.GetSettings(cancellationToken);
        if (string.IsNullOrWhiteSpace(json)) return new Settings();
        return JsonConvert.DeserializeObject<Settings>(json) ?? new Settings();
    }

    public async Task SaveSettings(Settings settings, CancellationToken cancellationToken)
    {
        await _fileHandler.SaveSettings(JsonConvert.SerializeObject(settings), cancellationToken);
    }

    public async Task InsertSecret(SecretHeader header, CancellationToken cancellationToken)
    {
        header.Secrets.ForEach(c =>
        {
            c.CreatedUtc = header.CreatedUtc;
            EncryptionHandler.Encrypt(c, _encryptionSettings.JsonEncryptionKey);
        });
        await _fileHandler.WriteSecretContent(header.Id, JsonConvert.SerializeObject(header), cancellationToken);
    }

    public Task DeleteSecret(string id, CancellationToken cancellationToken)
    {
        _fileHandler.DeleteSecret(id);
        return Task.CompletedTask;
    }

    public async Task<List<SecretHeader>> GetAllSecretHeaders(CancellationToken cancellationToken)
    {
        var result = new List<SecretHeader>();
        foreach (var id in HeaderIds(_fileHandler.GetSecretFiles()))
        {
            // The read is not in the try: a file access error or a cancel must not give an incomplete list.
            var json = await _fileHandler.GetSecretContent(id, cancellationToken);
            try
            {
                result.Add(ParseSecret(id, json));
            }
            catch (Exception)
            {
                // Without the exception: its text can hold content.
                _logger.LogWarning("Secret header {HeaderId} cannot be read or decrypted and is not in the list", id);
            }
        }

        return result;
    }

    public async Task<SecretHeader> GetSecret(string id, CancellationToken cancellationToken, bool includeHistory = true)
    {
        return ParseSecret(id, await _fileHandler.GetSecretContent(id, cancellationToken));
    }

    private SecretHeader ParseSecret(string id, string json)
    {
        var header = JsonConvert.DeserializeObject<SecretHeader>(json);
        if (header == null) throw new KeyNotFoundException($"Could not read json from file {id}");
        EncryptionHandler.Decrypt(header.Secrets, _encryptionSettings.JsonEncryptionKey);
        return header;
    }
}