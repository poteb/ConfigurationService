using System.Data.Common;
using System.Reflection;
using Dapper;
using Microsoft.Extensions.Logging;
using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;
using pote.Config.DataProvider.Interfaces;
using pote.Config.DbModel;
using pote.Config.Encryption;
using pote.Config.Shared;
using Environment = pote.Config.DbModel.Environment;

namespace pote.Config.DataProvider.SqlServer;

public class AdminDataProvider : IAdminDataProvider
{
    private readonly SqlConnectionFactory _connectionFactory;
    private readonly IApplicationDataAccess _applicationDataAccess;
    private readonly IEnvironmentDataAccess _environmentDataAccess;
    private readonly EncryptionSettings _encryptionSettings;
    private readonly DataProvider _dataProvider;
    private readonly ILogger<AdminDataProvider> _logger;

    public AdminDataProvider(SqlConnectionFactory connectionFactory, IApplicationDataAccess applicationDataAccess, IEnvironmentDataAccess environmentDataAccess, ISecretDataAccess secretDataAccess, EncryptionSettings encryptionSettings, ILogger<AdminDataProvider> logger)
    {
        _connectionFactory = connectionFactory;
        _applicationDataAccess = applicationDataAccess;
        _environmentDataAccess = environmentDataAccess;
        _encryptionSettings = encryptionSettings;
        _logger = logger;

        _dataProvider = new DataProvider(connectionFactory, environmentDataAccess, applicationDataAccess, secretDataAccess, encryptionSettings);
    }

    public async Task<List<ConfigurationHeader>> GetAllConfigurationHeaders(CancellationToken cancellationToken)
    {
        await using var conn = await _connectionFactory.CreateOpenConnection(cancellationToken);
        var headers = (await conn.QueryAsync<ConfigurationHeader>(
            new CommandDefinition($"SELECT {HeaderColumns} FROM [ConfigurationHeaders] WHERE [Deleted] = 0", cancellationToken: cancellationToken))).ToList();

        var result = new List<ConfigurationHeader>();
        foreach (var header in headers)
        {
            var configurations = (await conn.QueryAsync<Configuration>(
                new CommandDefinition("SELECT [Id], [HeaderId], [Json], [CreatedUtc], [IsActive], [Deleted], [IsJsonEncrypted] FROM [Configurations] WHERE [HeaderId] = @Id ORDER BY [CreatedUtc] DESC", new { header.Id }, cancellationToken: cancellationToken))).ToList();

            foreach (var config in configurations)
            {
                config.Applications = (await conn.QueryAsync<string>(
                    new CommandDefinition("SELECT [ApplicationId] FROM [ConfigurationApplications] WHERE [ConfigurationId] = @ConfigId", new { ConfigId = config.Id }, cancellationToken: cancellationToken))).ToList();
                config.Environments = (await conn.QueryAsync<string>(
                    new CommandDefinition("SELECT [EnvironmentId] FROM [ConfigurationEnvironments] WHERE [ConfigurationId] = @ConfigId", new { ConfigId = config.Id }, cancellationToken: cancellationToken))).ToList();
            }

            header.Configurations = configurations;
            // Only the decryption is in the try: a database error or a cancel must not give an incomplete list.
            try
            {
                EncryptionHandler.Decrypt(header.Configurations, _encryptionSettings.JsonEncryptionKey);
            }
            catch (Exception)
            {
                // Without the exception: its text can hold content.
                _logger.LogWarning("Configuration header {HeaderId} cannot be decrypted and is not in the list", header.Id);
                continue;
            }

            result.Add(header);
        }

        return result;
    }

    public async Task<ConfigurationHeader> GetConfiguration(string id, CancellationToken cancellationToken, bool includeHistory = true)
    {
        await using var conn = await _connectionFactory.CreateOpenConnection(cancellationToken);
        var header = await conn.QueryFirstOrDefaultAsync<ConfigurationHeader>(
            new CommandDefinition($"SELECT {HeaderColumns} FROM [ConfigurationHeaders] WHERE [Id] = @id", new { id }, cancellationToken: cancellationToken));
        if (header == null) throw new KeyNotFoundException($"Configuration header not found: {id}");

        var configurations = (await conn.QueryAsync<Configuration>(
            new CommandDefinition("SELECT [Id], [HeaderId], [Json], [CreatedUtc], [IsActive], [Deleted], [IsJsonEncrypted] FROM [Configurations] WHERE [HeaderId] = @id ORDER BY [CreatedUtc] DESC", new { id }, cancellationToken: cancellationToken))).ToList();

        foreach (var config in configurations)
        {
            config.Applications = (await conn.QueryAsync<string>(
                new CommandDefinition("SELECT [ApplicationId] FROM [ConfigurationApplications] WHERE [ConfigurationId] = @ConfigId", new { ConfigId = config.Id }, cancellationToken: cancellationToken))).ToList();
            config.Environments = (await conn.QueryAsync<string>(
                new CommandDefinition("SELECT [EnvironmentId] FROM [ConfigurationEnvironments] WHERE [ConfigurationId] = @ConfigId", new { ConfigId = config.Id }, cancellationToken: cancellationToken))).ToList();
        }

        header.Configurations = configurations;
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
        return await _dataProvider.GetApiKeys(cancellationToken);
    }

    public async Task<string> GetSecretValue(string name, string applicationId, string environmentId, CancellationToken cancellationToken)
    {
        return await _dataProvider.GetSecretValue(name, applicationId, environmentId, cancellationToken);
    }

    public async Task<List<HeaderHistoryEntry>> GetHeaderHistory(string id, int page, int pageSize, CancellationToken cancellationToken)
    {
        await using var conn = await _connectionFactory.CreateOpenConnection(cancellationToken);
        var rows = (await conn.QueryAsync<HistoryRow>(
            new CommandDefinition(
                "SELECT [Id], [Content], [CreatedUtc] FROM [ConfigurationHeaderHistory] WHERE [HeaderId] = @id ORDER BY [CreatedUtc] DESC, [Id] DESC",
                new { id }, cancellationToken: cancellationToken))).ToList();

        return Page(rows, page, pageSize).Select(ToHistoryEntry).ToList();
    }

    /// <summary>
    /// One page of <paramref name="rows"/> (history per header is small, so paging is in memory). The offset is
    /// computed in 64 bits, so a large page number cannot overflow; an offset past the end gives an empty page.
    /// </summary>
    internal static IEnumerable<T> Page<T>(IReadOnlyList<T> rows, int page, int pageSize)
    {
        var offset = Math.Max(0L, ((long)page - 1) * pageSize);
        if (offset >= rows.Count || pageSize <= 0)
            return Enumerable.Empty<T>();
        return rows.Skip((int)offset).Take(pageSize);
    }

    public async Task<HeaderHistoryEntry?> GetHeaderHistoryEntry(string headerId, int historyId, CancellationToken cancellationToken)
    {
        await using var conn = await _connectionFactory.CreateOpenConnection(cancellationToken);
        var row = await conn.QueryFirstOrDefaultAsync<HistoryRow>(
            new CommandDefinition(
                "SELECT [Id], [Content], [CreatedUtc] FROM [ConfigurationHeaderHistory] WHERE [Id] = @historyId AND [HeaderId] = @headerId",
                new { historyId, headerId }, cancellationToken: cancellationToken));
        return row == null ? null : ToHistoryEntry(row);
    }

    private HeaderHistoryEntry ToHistoryEntry(HistoryRow row)
    {
        var header = JsonConvert.DeserializeObject<ConfigurationHeader>(row.Content)
                     ?? new ConfigurationHeader { Id = Guid.Empty.ToString(), Name = "Unable to read json" };
        EncryptionHandler.Decrypt(header.Configurations, _encryptionSettings.JsonEncryptionKey);
        return new HeaderHistoryEntry { Id = row.Id, CreatedUtc = row.CreatedUtc, Header = header };
    }

    public async Task<List<SectionHistoryEntry>> GetConfigurationHistory(string headerId, string id, int page, int pageSize, CancellationToken cancellationToken)
    {
        await using var conn = await _connectionFactory.CreateOpenConnection(cancellationToken);
        var rows = (await conn.QueryAsync<string>(
            new CommandDefinition(
                "SELECT [Content] FROM [ConfigurationHeaderHistory] WHERE [HeaderId] = @headerId ORDER BY [CreatedUtc] DESC",
                new { headerId }, cancellationToken: cancellationToken))).ToList();

        var paged = Page(rows, page, pageSize);
        var result = new List<SectionHistoryEntry>();
        foreach (var json in paged)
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
        using var conn = _connectionFactory.CreateOpenConnectionSync();
        using var transaction = conn.BeginTransaction();
        AcquireConfigurationWriteLockSync(conn, transaction);

        // Snapshot current state to history before deleting
        SnapshotToHistorySync(conn, transaction, id);

        if (permanent)
        {
            conn.Execute("DELETE FROM [ConfigurationHeaderHistory] WHERE [HeaderId] = @id", new { id }, transaction);
            var configIds = conn.Query<string>("SELECT [Id] FROM [Configurations] WHERE [HeaderId] = @id", new { id }, transaction).ToList();
            foreach (var configId in configIds)
            {
                conn.Execute("DELETE FROM [ConfigurationApplications] WHERE [ConfigurationId] = @configId", new { configId }, transaction);
                conn.Execute("DELETE FROM [ConfigurationEnvironments] WHERE [ConfigurationId] = @configId", new { configId }, transaction);
            }
            conn.Execute("DELETE FROM [Configurations] WHERE [HeaderId] = @id", new { id }, transaction);
            conn.Execute("DELETE FROM [ConfigurationHeaders] WHERE [Id] = @id", new { id }, transaction);
        }
        else
        {
            // A soft delete is a save of the header: it stamps UpdateUtc with server time like every save, so a deleted
            // state that reaches history (a later save of the header) has the time of its delete (DARK-52).
            conn.Execute(
                "UPDATE [ConfigurationHeaders] SET [Deleted] = 1, [UpdateUtc] = @now, [Version] = [Version] + 1, [UpdatedBy] = @deletedBy, [UpdatedByToken] = NULL, [ChangeNote] = NULL WHERE [Id] = @id",
                new { id, deletedBy, now = DateTime.UtcNow }, transaction);
        }
        transaction.Commit();
    }

    public async Task<int> InsertConfiguration(ConfigurationHeader header, CancellationToken cancellationToken, SaveOptions? options = null)
    {
        options ??= new SaveOptions();
        if (options.Mode == SaveMode.ConditionalUpdate && options.ExpectedVersion == null)
            throw new ArgumentException("A conditional update needs an expected version.", nameof(options));

        // Every save stamps UpdateUtc with server time (the history "Current" row shows it). A conditional create
        // also gets server time as CreatedUtc; the legacy upsert keeps the CreatedUtc the caller sent.
        var now = DateTime.UtcNow;
        header.UpdateUtc = now;
        if (options.Mode == SaveMode.ConditionalCreate) header.CreatedUtc = now;

        await using var conn = await _connectionFactory.CreateOpenConnection(cancellationToken);
        await using var transaction = await conn.BeginTransactionAsync(cancellationToken);
        await AcquireConfigurationWriteLock(conn, transaction, cancellationToken);

        // EncryptAllJson is read under the write lock, so it cannot change before the commit.
        var encryptAllJson = await ReadEncryptAllJson(conn, transaction, cancellationToken);
        header.Configurations.ForEach(c =>
        {
            c.CreatedUtc = header.CreatedUtc;
            c.IsJsonEncrypted = c.IsJsonEncrypted || header.IsJsonEncrypted || encryptAllJson;
            EncryptionHandler.Encrypt(c, _encryptionSettings.JsonEncryptionKey);
        });

        if (options.BeforeWrite != null)
            await options.BeforeWrite(conn, transaction, cancellationToken);

        // Snapshot current state to history before modifying
        await SnapshotToHistory(conn, transaction, header.Id, cancellationToken);

        switch (options.Mode)
        {
            case SaveMode.ConditionalUpdate:
                await ConditionalUpdateHeader(conn, transaction, header, options, cancellationToken);
                break;
            case SaveMode.ConditionalCreate:
                await ConditionalCreateHeader(conn, transaction, header, options, cancellationToken);
                break;
            default:
                await UpsertHeader(conn, transaction, header, options, cancellationToken);
                break;
        }

        foreach (var config in header.Configurations)
            await WriteSection(conn, transaction, header.Id, config, cancellationToken);

        if (options.AfterWrite != null)
            await options.AfterWrite(conn, transaction, cancellationToken);

        var version = await conn.ExecuteScalarAsync<int>(new CommandDefinition(
            "SELECT [Version] FROM [ConfigurationHeaders] WHERE [Id] = @Id", new { header.Id }, transaction, cancellationToken: cancellationToken));

        await transaction.CommitAsync(cancellationToken);
        header.Version = version;
        return version;
    }

    private static async Task UpsertHeader(DbConnection conn, DbTransaction transaction, ConfigurationHeader header, SaveOptions options, CancellationToken cancellationToken)
    {
        var existingHeader = await conn.QueryFirstOrDefaultAsync<string>(
            new CommandDefinition("SELECT [Id] FROM [ConfigurationHeaders] WHERE [Id] = @Id", new { header.Id }, transaction, cancellationToken: cancellationToken));

        var parameters = new
        {
            header.Id, header.Name, header.CreatedUtc, header.UpdateUtc, header.Deleted, header.IsActive, header.IsJsonEncrypted,
            options.UpdatedBy, options.UpdatedByToken, options.ChangeNote
        };

        if (existingHeader != null)
        {
            await conn.ExecuteAsync(new CommandDefinition(
                "UPDATE [ConfigurationHeaders] SET [Name] = @Name, [UpdateUtc] = @UpdateUtc, [Deleted] = @Deleted, [IsActive] = @IsActive, [IsJsonEncrypted] = @IsJsonEncrypted, " +
                "[Version] = [Version] + 1, [UpdatedBy] = @UpdatedBy, [UpdatedByToken] = @UpdatedByToken, [ChangeNote] = @ChangeNote WHERE [Id] = @Id",
                parameters, transaction, cancellationToken: cancellationToken));
        }
        else
        {
            await conn.ExecuteAsync(new CommandDefinition(
                "INSERT INTO [ConfigurationHeaders] ([Id], [Name], [CreatedUtc], [UpdateUtc], [Deleted], [IsActive], [IsJsonEncrypted], [Version], [UpdatedBy], [UpdatedByToken], [ChangeNote]) " +
                "VALUES (@Id, @Name, @CreatedUtc, @UpdateUtc, @Deleted, @IsActive, @IsJsonEncrypted, 1, @UpdatedBy, @UpdatedByToken, @ChangeNote)",
                parameters, transaction, cancellationToken: cancellationToken));
        }
    }

    private static async Task ConditionalUpdateHeader(DbConnection conn, DbTransaction transaction, ConfigurationHeader header, SaveOptions options, CancellationToken cancellationToken)
    {
        // Only a rename needs a free name: header names are not unique in existing data, so a plain update of a header
        // that shares its name must still save. The stored name is read under the write lock.
        var storedName = await conn.QueryFirstOrDefaultAsync<string>(new CommandDefinition(
            "SELECT [Name] FROM [ConfigurationHeaders] WHERE [Id] = @Id", new { header.Id }, transaction, cancellationToken: cancellationToken));
        if (storedName == null || !string.Equals(storedName, header.Name, StringComparison.OrdinalIgnoreCase))
            await EnsureNameFree(conn, transaction, header.Name, header.Id, cancellationToken);

        var rows = await conn.ExecuteAsync(new CommandDefinition(
            "UPDATE [ConfigurationHeaders] SET [Name] = @Name, [UpdateUtc] = @UpdateUtc, [IsActive] = @IsActive, [IsJsonEncrypted] = @IsJsonEncrypted, " +
            "[Version] = [Version] + 1, [UpdatedBy] = @UpdatedBy, [UpdatedByToken] = @UpdatedByToken, [ChangeNote] = @ChangeNote " +
            "WHERE [Id] = @Id AND [Version] = @ExpectedVersion AND [Deleted] = 0",
            new
            {
                header.Id, header.Name, header.UpdateUtc, header.IsActive, header.IsJsonEncrypted,
                options.UpdatedBy, options.UpdatedByToken, options.ChangeNote, options.ExpectedVersion
            }, transaction, cancellationToken: cancellationToken));
        if (rows == 1) return;

        var live = await conn.ExecuteScalarAsync<int>(new CommandDefinition(
            "SELECT COUNT(*) FROM [ConfigurationHeaders] WHERE [Id] = @Id AND [Deleted] = 0", new { header.Id }, transaction, cancellationToken: cancellationToken));
        throw new ConfigurationSaveException(live == 0 ? ConfigurationSaveErrorKind.HeaderNotFound : ConfigurationSaveErrorKind.VersionConflict);
    }

    private static async Task ConditionalCreateHeader(DbConnection conn, DbTransaction transaction, ConfigurationHeader header, SaveOptions options, CancellationToken cancellationToken)
    {
        await EnsureNameFree(conn, transaction, header.Name, null, cancellationToken);

        await conn.ExecuteAsync(new CommandDefinition(
            "INSERT INTO [ConfigurationHeaders] ([Id], [Name], [CreatedUtc], [UpdateUtc], [Deleted], [IsActive], [IsJsonEncrypted], [Version], [UpdatedBy], [UpdatedByToken], [ChangeNote]) " +
            "VALUES (@Id, @Name, @CreatedUtc, @UpdateUtc, 0, @IsActive, @IsJsonEncrypted, 1, @UpdatedBy, @UpdatedByToken, @ChangeNote)",
            new
            {
                header.Id, header.Name, header.CreatedUtc, header.UpdateUtc, header.IsActive, header.IsJsonEncrypted,
                options.UpdatedBy, options.UpdatedByToken, options.ChangeNote
            }, transaction, cancellationToken: cancellationToken));
    }

    /// <summary>
    /// Throws <see cref="ConfigurationSaveErrorKind.NameTaken"/> when another live header has the name
    /// (case-insensitive). Runs under the write lock, so it is atomic with respect to other writers.
    /// </summary>
    private static async Task EnsureNameFree(DbConnection conn, DbTransaction transaction, string name, string? exceptId, CancellationToken cancellationToken)
    {
        var sql = "SELECT COUNT(*) FROM [ConfigurationHeaders] WHERE [Deleted] = 0 AND LOWER([Name]) = LOWER(@Name)" +
                  (exceptId == null ? "" : " AND [Id] <> @ExceptId");
        var count = await conn.ExecuteScalarAsync<int>(new CommandDefinition(sql, new { Name = name, ExceptId = exceptId }, transaction, cancellationToken: cancellationToken));
        if (count > 0)
            throw new ConfigurationSaveException(ConfigurationSaveErrorKind.NameTaken, $"A configuration named '{name}' already exists.");
    }

    /// <summary>
    /// Inserts or updates one section of <paramref name="headerId"/> and rewrites its junction rows.
    /// A section id that belongs to another header is refused, so it can never be changed here.
    /// </summary>
    private static async Task WriteSection(DbConnection conn, DbTransaction transaction, string headerId, Configuration config, CancellationToken cancellationToken)
    {
        var owner = await conn.QueryFirstOrDefaultAsync<string>(
            new CommandDefinition("SELECT [HeaderId] FROM [Configurations] WHERE [Id] = @Id", new { config.Id }, transaction, cancellationToken: cancellationToken));

        if (owner != null)
        {
            if (!string.Equals(owner, headerId, StringComparison.OrdinalIgnoreCase))
                throw new ConfigurationSaveException(ConfigurationSaveErrorKind.SectionNotInHeader, $"Section '{config.Id}' belongs to another configuration.");

            var rows = await conn.ExecuteAsync(new CommandDefinition(
                "UPDATE [Configurations] SET [Json] = @Json, [CreatedUtc] = @CreatedUtc, [IsActive] = @IsActive, [Deleted] = @Deleted, [IsJsonEncrypted] = @IsJsonEncrypted WHERE [Id] = @Id AND [HeaderId] = @HeaderId",
                new { config.Id, HeaderId = headerId, config.Json, config.CreatedUtc, config.IsActive, config.Deleted, config.IsJsonEncrypted }, transaction, cancellationToken: cancellationToken));
            if (rows == 0)
                throw new ConfigurationSaveException(ConfigurationSaveErrorKind.SectionNotInHeader, $"Section '{config.Id}' belongs to another configuration.");

            await conn.ExecuteAsync(new CommandDefinition("DELETE FROM [ConfigurationApplications] WHERE [ConfigurationId] = @Id", new { config.Id }, transaction, cancellationToken: cancellationToken));
            await conn.ExecuteAsync(new CommandDefinition("DELETE FROM [ConfigurationEnvironments] WHERE [ConfigurationId] = @Id", new { config.Id }, transaction, cancellationToken: cancellationToken));
        }
        else
        {
            await conn.ExecuteAsync(new CommandDefinition(
                "INSERT INTO [Configurations] ([Id], [HeaderId], [Json], [CreatedUtc], [IsActive], [Deleted], [IsJsonEncrypted]) VALUES (@Id, @HeaderId, @Json, @CreatedUtc, @IsActive, @Deleted, @IsJsonEncrypted)",
                new { config.Id, HeaderId = headerId, config.Json, config.CreatedUtc, config.IsActive, config.Deleted, config.IsJsonEncrypted }, transaction, cancellationToken: cancellationToken));
        }

        foreach (var appId in config.Applications)
            await conn.ExecuteAsync(new CommandDefinition("INSERT INTO [ConfigurationApplications] ([ConfigurationId], [ApplicationId]) VALUES (@ConfigId, @AppId)", new { ConfigId = config.Id, AppId = appId }, transaction, cancellationToken: cancellationToken));
        foreach (var envId in config.Environments)
            await conn.ExecuteAsync(new CommandDefinition("INSERT INTO [ConfigurationEnvironments] ([ConfigurationId], [EnvironmentId]) VALUES (@ConfigId, @EnvId)", new { ConfigId = config.Id, EnvId = envId }, transaction, cancellationToken: cancellationToken));
    }

    private static async Task<bool> ReadEncryptAllJson(DbConnection conn, DbTransaction? transaction, CancellationToken cancellationToken)
    {
        var settings = await conn.QueryFirstOrDefaultAsync<Settings>(
            new CommandDefinition("SELECT [EncryptAllJson] FROM [Settings] WHERE [Id] = 1", transaction: transaction, cancellationToken: cancellationToken));
        return settings?.EncryptAllJson ?? false;
    }

    public Task<DatabaseStamp> ReadStamp(DbConnection connection, DbTransaction transaction, CancellationToken cancellationToken) =>
        ReadStampCore(connection, transaction, cancellationToken);

    public async Task<DatabaseStamp> ReadStamp(CancellationToken cancellationToken)
    {
        await using var conn = await _connectionFactory.CreateOpenConnection(cancellationToken);
        return await ReadStampCore(conn, null, cancellationToken);
    }

    public async Task<List<string>> GetLiveHeaderIds(CancellationToken cancellationToken)
    {
        await using var conn = await _connectionFactory.CreateOpenConnection(cancellationToken);
        return (await conn.QueryAsync<string>(new CommandDefinition(
            "SELECT [Id] FROM [ConfigurationHeaders] WHERE [Deleted] = 0", cancellationToken: cancellationToken))).ToList();
    }

    private async Task<DatabaseStamp> ReadStampCore(DbConnection connection, DbTransaction? transaction, CancellationToken cancellationToken)
    {
        var headers = await connection.QueryAsync<HeaderVersionRow>(new CommandDefinition(
            "SELECT [Id], [Version] FROM [ConfigurationHeaders] WHERE [Deleted] = 0", transaction: transaction, cancellationToken: cancellationToken));
        var applicationIds = await connection.QueryAsync<string>(new CommandDefinition(
            "SELECT [Id] FROM [Applications]", transaction: transaction, cancellationToken: cancellationToken));
        var environments = await connection.QueryAsync<EnvironmentFlagRow>(new CommandDefinition(
            "SELECT [Id], [AgentsMayWrite] FROM [Environments]", transaction: transaction, cancellationToken: cancellationToken));
        var encryptAllJson = await ReadEncryptAllJson(connection, transaction, cancellationToken);

        return new DatabaseStamp(
            headers.Select(h => new HeaderVersion(h.Id, h.Version)),
            applicationIds,
            environments.Select(e => new EnvironmentFlag(e.Id, e.AgentsMayWrite)),
            encryptAllJson);
    }

    private const string ConfigurationWriteLockSql = """
        DECLARE @rc INT;
        EXEC @rc = sp_getapplock @Resource = N'ConfigService.ConfigurationWrite', @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 10000;
        SELECT @rc;
        """;

    /// <summary>
    /// Takes the exclusive configuration write lock for the transaction (released at commit or
    /// rollback). Every configuration, application, environment, "Agents may write", settings and API key
    /// write takes it first, so writes are serialized; readers are not blocked. Overridden in the
    /// SQLite-backed tests.
    /// </summary>
    protected internal virtual async Task AcquireConfigurationWriteLock(DbConnection connection, DbTransaction transaction, CancellationToken cancellationToken)
    {
        var rc = await connection.ExecuteScalarAsync<int>(new CommandDefinition(ConfigurationWriteLockSql, transaction: transaction, cancellationToken: cancellationToken));
        if (rc < 0) throw new TimeoutException($"Could not take the configuration write lock (sp_getapplock returned {rc}).");
    }

    /// <summary>Synchronous variant of <see cref="AcquireConfigurationWriteLock"/>.</summary>
    protected internal virtual void AcquireConfigurationWriteLockSync(DbConnection connection, DbTransaction transaction)
    {
        var rc = connection.ExecuteScalar<int>(ConfigurationWriteLockSql, transaction: transaction);
        if (rc < 0) throw new TimeoutException($"Could not take the configuration write lock (sp_getapplock returned {rc}).");
    }

    // Application, environment, "Agents may write" and settings writes take the same write lock as
    // configuration writes: the agent apply re-checks application ids, environment flags and
    // EncryptAllJson under that lock, so every writer of them must take it.

    public async Task UpsertEnvironment(Environment environment, CancellationToken cancellationToken)
    {
        // Name only: "Agents may write" and the color group change only through their own setters.
        await using var conn = await _connectionFactory.CreateOpenConnection(cancellationToken);
        await using var transaction = await conn.BeginTransactionAsync(cancellationToken);
        await AcquireConfigurationWriteLock(conn, transaction, cancellationToken);
        var existing = await conn.QueryFirstOrDefaultAsync<string>(
            new CommandDefinition("SELECT [Id] FROM [Environments] WHERE [Id] = @Id", new { environment.Id }, transaction, cancellationToken: cancellationToken));
        var stored = await conn.QueryAsync<(string Id, string? Name)>(
            new CommandDefinition("SELECT [Id], [Name] FROM [Environments]", transaction: transaction, cancellationToken: cancellationToken));
        // Under the write lock, so two saves at the same time cannot store the same name.
        var name = EntityNames.CheckEnvironment(existing, environment.Name, stored.ToList());
        if (existing != null)
            await conn.ExecuteAsync(new CommandDefinition("UPDATE [Environments] SET [Name] = @Name WHERE [Id] = @Id", new { environment.Id, Name = name }, transaction, cancellationToken: cancellationToken));
        else
            await conn.ExecuteAsync(new CommandDefinition("INSERT INTO [Environments] ([Id], [Name]) VALUES (@Id, @Name)", new { environment.Id, Name = name }, transaction, cancellationToken: cancellationToken));
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task DeleteEnvironment(string id, CancellationToken cancellationToken)
    {
        await using var conn = await _connectionFactory.CreateOpenConnection(cancellationToken);
        await using var transaction = await conn.BeginTransactionAsync(cancellationToken);
        await AcquireConfigurationWriteLock(conn, transaction, cancellationToken);
        // The coverage of every header with a section in this scope changes: advance its version, so the database stamp
        // changes too (a delete and re-create with the same id and flag must not restore the old stamp).
        await conn.ExecuteAsync(new CommandDefinition(
            "UPDATE [ConfigurationHeaders] SET [Version] = [Version] + 1 WHERE [Deleted] = 0 AND [Id] IN (" +
            "SELECT c.[HeaderId] FROM [Configurations] c INNER JOIN [ConfigurationEnvironments] ce ON ce.[ConfigurationId] = c.[Id] WHERE ce.[EnvironmentId] = @id)",
            new { id }, transaction, cancellationToken: cancellationToken));
        await conn.ExecuteAsync(new CommandDefinition("DELETE FROM [ConfigurationEnvironments] WHERE [EnvironmentId] = @id", new { id }, transaction, cancellationToken: cancellationToken));
        await conn.ExecuteAsync(new CommandDefinition("DELETE FROM [SecretEnvironments] WHERE [EnvironmentId] = @id", new { id }, transaction, cancellationToken: cancellationToken));
        await conn.ExecuteAsync(new CommandDefinition("DELETE FROM [Environments] WHERE [Id] = @id", new { id }, transaction, cancellationToken: cancellationToken));
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task<bool> SetAgentsMayWrite(string id, bool value, Func<DbConnection, DbTransaction, CancellationToken, Task> audit, CancellationToken cancellationToken) =>
        await UpdateEnvironment("UPDATE [Environments] SET [AgentsMayWrite] = @value WHERE [Id] = @id", new { id, value }, audit, cancellationToken);

    public async Task<Dictionary<string, string>> GetEnvironmentColorGroups(CancellationToken cancellationToken)
    {
        await using var conn = await _connectionFactory.CreateOpenConnection(cancellationToken);
        var rows = await conn.QueryAsync<(string Id, string ColorGroup)>(new CommandDefinition(
            "SELECT [Id], [ColorGroup] FROM [Environments]", cancellationToken: cancellationToken));
        return rows.ToDictionary(r => r.Id, r => r.ColorGroup);
    }

    public async Task<bool> SetEnvironmentColorGroup(string id, string value, Func<DbConnection, DbTransaction, CancellationToken, Task> audit, CancellationToken cancellationToken) =>
        await UpdateEnvironment("UPDATE [Environments] SET [ColorGroup] = @value WHERE [Id] = @id", new { id, value }, audit, cancellationToken);

    /// <summary>One environment update and its audit row in one transaction, under the write lock. False (nothing written) when no row matches.</summary>
    private async Task<bool> UpdateEnvironment(string sql, object parameters, Func<DbConnection, DbTransaction, CancellationToken, Task> audit, CancellationToken cancellationToken)
    {
        await using var conn = await _connectionFactory.CreateOpenConnection(cancellationToken);
        await using var transaction = await conn.BeginTransactionAsync(cancellationToken);
        await AcquireConfigurationWriteLock(conn, transaction, cancellationToken);
        var rows = await conn.ExecuteAsync(new CommandDefinition(sql, parameters, transaction, cancellationToken: cancellationToken));
        if (rows == 0)
        {
            await transaction.RollbackAsync(cancellationToken);
            return false;
        }

        await audit(conn, transaction, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    public async Task UpsertApplication(Application application, CancellationToken cancellationToken)
    {
        await using var conn = await _connectionFactory.CreateOpenConnection(cancellationToken);
        await using var transaction = await conn.BeginTransactionAsync(cancellationToken);
        await AcquireConfigurationWriteLock(conn, transaction, cancellationToken);
        var existing = await conn.QueryFirstOrDefaultAsync<string>(
            new CommandDefinition("SELECT [Id] FROM [Applications] WHERE [Id] = @Id", new { application.Id }, transaction, cancellationToken: cancellationToken));
        var stored = await conn.QueryAsync<(string Id, string? Name)>(
            new CommandDefinition("SELECT [Id], [Name] FROM [Applications]", transaction: transaction, cancellationToken: cancellationToken));
        // Under the write lock, so two saves at the same time cannot store the same name.
        var name = EntityNames.CheckApplication(existing, application.Name, stored.ToList());
        if (existing != null)
            await conn.ExecuteAsync(new CommandDefinition("UPDATE [Applications] SET [Name] = @Name WHERE [Id] = @Id", new { application.Id, Name = name }, transaction, cancellationToken: cancellationToken));
        else
            await conn.ExecuteAsync(new CommandDefinition("INSERT INTO [Applications] ([Id], [Name]) VALUES (@Id, @Name)", new { application.Id, Name = name }, transaction, cancellationToken: cancellationToken));
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task DeleteApplication(string id, CancellationToken cancellationToken)
    {
        await using var conn = await _connectionFactory.CreateOpenConnection(cancellationToken);
        await using var transaction = await conn.BeginTransactionAsync(cancellationToken);
        await AcquireConfigurationWriteLock(conn, transaction, cancellationToken);
        // See DeleteEnvironment: the headers whose coverage changes advance their version.
        await conn.ExecuteAsync(new CommandDefinition(
            "UPDATE [ConfigurationHeaders] SET [Version] = [Version] + 1 WHERE [Deleted] = 0 AND [Id] IN (" +
            "SELECT c.[HeaderId] FROM [Configurations] c INNER JOIN [ConfigurationApplications] ca ON ca.[ConfigurationId] = c.[Id] WHERE ca.[ApplicationId] = @id)",
            new { id }, transaction, cancellationToken: cancellationToken));
        await conn.ExecuteAsync(new CommandDefinition("DELETE FROM [ConfigurationApplications] WHERE [ApplicationId] = @id", new { id }, transaction, cancellationToken: cancellationToken));
        await conn.ExecuteAsync(new CommandDefinition("DELETE FROM [SecretApplications] WHERE [ApplicationId] = @id", new { id }, transaction, cancellationToken: cancellationToken));
        await conn.ExecuteAsync(new CommandDefinition("DELETE FROM [Applications] WHERE [Id] = @id", new { id }, transaction, cancellationToken: cancellationToken));
        await transaction.CommitAsync(cancellationToken);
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
        await using var conn = await _connectionFactory.CreateOpenConnection(cancellationToken);
        var settings = await conn.QueryFirstOrDefaultAsync<Settings>(
            new CommandDefinition("SELECT [EncryptAllJson] FROM [Settings] WHERE [Id] = 1", cancellationToken: cancellationToken));
        return settings ?? new Settings();
    }

    public async Task SaveSettings(Settings settings, CancellationToken cancellationToken)
    {
        await using var conn = await _connectionFactory.CreateOpenConnection(cancellationToken);
        await using var transaction = await conn.BeginTransactionAsync(cancellationToken);
        await AcquireConfigurationWriteLock(conn, transaction, cancellationToken);
        var existing = await conn.QueryFirstOrDefaultAsync<int?>(
            new CommandDefinition("SELECT [Id] FROM [Settings] WHERE [Id] = 1", transaction: transaction, cancellationToken: cancellationToken));
        if (existing != null)
            await conn.ExecuteAsync(new CommandDefinition("UPDATE [Settings] SET [EncryptAllJson] = @EncryptAllJson WHERE [Id] = 1", new { settings.EncryptAllJson }, transaction, cancellationToken: cancellationToken));
        else
            await conn.ExecuteAsync(new CommandDefinition("INSERT INTO [Settings] ([Id], [EncryptAllJson]) VALUES (1, @EncryptAllJson)", new { settings.EncryptAllJson }, transaction, cancellationToken: cancellationToken));
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task<List<ApiKeyInfo>> GetApiKeyInfos(CancellationToken cancellationToken) =>
        (await _dataProvider.GetApiKeys(cancellationToken)).Keys.Select(k => new ApiKeyInfo(k.Name, VersionOf(k.Name, k.Key))).ToList();

    public async Task<ApiKeyValue?> GetApiKey(string name, CancellationToken cancellationToken)
    {
        var entry = (await _dataProvider.GetApiKeys(cancellationToken)).Keys.FirstOrDefault(k => k.Name == name);
        return entry == null ? null : new ApiKeyValue(entry.Key, VersionOf(entry.Name, entry.Key));
    }

    public async Task<ApiKeyInfo> AddApiKey(string name, string key, ApiKeyAudit audit, CancellationToken cancellationToken)
    {
        await using var conn = await _connectionFactory.CreateOpenConnection(cancellationToken);
        await using var transaction = await conn.BeginTransactionAsync(cancellationToken);
        var stored = await LockAndReadApiKeys(conn, transaction, cancellationToken);

        var newName = await CheckApiKeyName(conn, transaction, null, name, stored, cancellationToken);
        var (newKey, encrypted) = CheckApiKeyValue(key);
        await conn.ExecuteAsync(new CommandDefinition("INSERT INTO [ApiKeys] ([Name], [Key]) VALUES (@Name, @Key)", new { Name = newName, Key = encrypted }, transaction, cancellationToken: cancellationToken));

        await audit(conn, transaction, newName);
        await transaction.CommitAsync(cancellationToken);
        return new ApiKeyInfo(newName, VersionOf(newName, newKey));
    }

    public async Task<ApiKeyInfo> ChangeApiKey(string name, string version, string? newName, string? newKey, ApiKeyAudit audit, CancellationToken cancellationToken)
    {
        await using var conn = await _connectionFactory.CreateOpenConnection(cancellationToken);
        await using var transaction = await conn.BeginTransactionAsync(cancellationToken);
        var stored = await LockAndReadApiKeys(conn, transaction, cancellationToken);
        var row = FindLoadedApiKey(stored, name, version);

        var nameToStore = newName == null ? row.Name : await CheckApiKeyName(conn, transaction, row.Name, newName, stored, cancellationToken);
        if (nameToStore == row.Name && newKey == null)
            throw new ApiKeyException(ApiKeyErrorKind.Invalid, "There is nothing to change.");

        var keyNow = row.Key;
        // One UPDATE, so the key is never absent. A rename does not touch the stored key.
        if (newKey == null)
            await conn.ExecuteAsync(new CommandDefinition("UPDATE [ApiKeys] SET [Name] = @NewName WHERE [Name] = @Name", new { row.Name, NewName = nameToStore }, transaction, cancellationToken: cancellationToken));
        else
        {
            (keyNow, var encrypted) = CheckApiKeyValue(newKey);
            await conn.ExecuteAsync(new CommandDefinition("UPDATE [ApiKeys] SET [Name] = @NewName, [Key] = @Key WHERE [Name] = @Name", new { row.Name, NewName = nameToStore, Key = encrypted }, transaction, cancellationToken: cancellationToken));
        }

        await audit(conn, transaction, nameToStore);
        await transaction.CommitAsync(cancellationToken);
        return new ApiKeyInfo(nameToStore, VersionOf(nameToStore, keyNow));
    }

    public async Task DeleteApiKey(string name, string version, ApiKeyAudit audit, CancellationToken cancellationToken)
    {
        await using var conn = await _connectionFactory.CreateOpenConnection(cancellationToken);
        await using var transaction = await conn.BeginTransactionAsync(cancellationToken);
        var row = FindLoadedApiKey(await LockAndReadApiKeys(conn, transaction, cancellationToken), name, version);

        await conn.ExecuteAsync(new CommandDefinition("DELETE FROM [ApiKeys] WHERE [Name] = @Name", new { row.Name }, transaction, cancellationToken: cancellationToken));

        await audit(conn, transaction, row.Name);
        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>The length of <c>ApiKeys.Key</c>, which holds the encrypted text.</summary>
    private const int MaxEncryptedApiKeyLength = 500;

    private string VersionOf(string name, string key) => ApiKeyVersion.Compute(name, key, _encryptionSettings.JsonEncryptionKey);

    /// <summary>All API keys, decrypted, read under the write lock, so that they stay as they are until the commit.</summary>
    private async Task<List<ApiKeyEntry>> LockAndReadApiKeys(DbConnection conn, DbTransaction transaction, CancellationToken cancellationToken)
    {
        await AcquireConfigurationWriteLock(conn, transaction, cancellationToken);
        var rows = await conn.QueryAsync<ApiKeyEntry>(new CommandDefinition("SELECT [Name], [Key] FROM [ApiKeys]", transaction: transaction, cancellationToken: cancellationToken));
        return EncryptionHandler.Decrypt(new ApiKeys { Keys = rows.ToList() }, _encryptionSettings.JsonEncryptionKey).Keys;
    }

    private ApiKeyEntry FindLoadedApiKey(List<ApiKeyEntry> stored, string name, string version)
    {
        var row = stored.FirstOrDefault(k => k.Name == name);
        if (row == null || VersionOf(row.Name, row.Key) != version)
            throw new ApiKeyException(ApiKeyErrorKind.Changed, $"The API key \"{name}\" was changed or deleted after you loaded it.");
        return row;
    }

    private static async Task<string> CheckApiKeyName(DbConnection conn, DbTransaction transaction, string? storedName, string name, List<ApiKeyEntry> stored, CancellationToken cancellationToken)
    {
        var result = EntityNames.CheckApiKey(storedName, name, stored.Select(k => k.Name));
        // The collation of the primary key can find more names equal than the comparison in C#.
        var same = await conn.QueryFirstOrDefaultAsync<string>(
            new CommandDefinition("SELECT [Name] FROM [ApiKeys] WHERE [Name] = @Name", new { Name = result }, transaction, cancellationToken: cancellationToken));
        if (same != null && same != storedName)
            throw EntityNames.ApiKeyNameTaken(same);
        return result;
    }

    private (string Key, string Encrypted) CheckApiKeyValue(string key)
    {
        // An HTTP header has no outer spaces, so a key that has them never matches.
        var trimmed = key.Trim();
        if (trimmed == "")
            throw new ApiKeyException(ApiKeyErrorKind.Invalid, "The key must not be empty.");
        var encrypted = EncryptionHandler.Encrypt(trimmed, _encryptionSettings.JsonEncryptionKey);
        if (encrypted.Length > MaxEncryptedApiKeyLength)
            throw new ApiKeyException(ApiKeyErrorKind.Invalid, "The key is too long.");
        return (trimmed, encrypted);
    }

    public async Task InsertSecret(SecretHeader header, CancellationToken cancellationToken)
    {
        header.Secrets.ForEach(s =>
        {
            s.CreatedUtc = header.CreatedUtc;
            EncryptionHandler.Encrypt(s, _encryptionSettings.JsonEncryptionKey);
        });

        await using var conn = await _connectionFactory.CreateOpenConnection(cancellationToken);
        await using var transaction = await conn.BeginTransactionAsync(cancellationToken);

        // Upsert header
        var existingHeader = await conn.QueryFirstOrDefaultAsync<string>(
            new CommandDefinition("SELECT [Id] FROM [SecretHeaders] WHERE [Id] = @Id", new { header.Id }, transaction, cancellationToken: cancellationToken));

        if (existingHeader != null)
        {
            await conn.ExecuteAsync(new CommandDefinition(
                "UPDATE [SecretHeaders] SET [Name] = @Name, [UpdateUtc] = @UpdateUtc, [Deleted] = @Deleted, [IsActive] = @IsActive WHERE [Id] = @Id",
                new { header.Id, header.Name, header.UpdateUtc, header.Deleted, header.IsActive }, transaction, cancellationToken: cancellationToken));
        }
        else
        {
            await conn.ExecuteAsync(new CommandDefinition(
                "INSERT INTO [SecretHeaders] ([Id], [Name], [CreatedUtc], [UpdateUtc], [Deleted], [IsActive]) VALUES (@Id, @Name, @CreatedUtc, @UpdateUtc, @Deleted, @IsActive)",
                new { header.Id, header.Name, header.CreatedUtc, header.UpdateUtc, header.Deleted, header.IsActive }, transaction, cancellationToken: cancellationToken));
        }

        // Insert each secret version
        foreach (var secret in header.Secrets)
        {
            var existingSecret = await conn.QueryFirstOrDefaultAsync<string>(
                new CommandDefinition("SELECT [Id] FROM [Secrets] WHERE [Id] = @Id", new { secret.Id }, transaction, cancellationToken: cancellationToken));

            if (existingSecret != null)
            {
                await conn.ExecuteAsync(new CommandDefinition(
                    "UPDATE [Secrets] SET [Value] = @Value, [ValueType] = @ValueType, [CreatedUtc] = @CreatedUtc, [IsActive] = @IsActive, [Deleted] = @Deleted WHERE [Id] = @Id",
                    new { secret.Id, secret.Value, secret.ValueType, secret.CreatedUtc, secret.IsActive, secret.Deleted }, transaction, cancellationToken: cancellationToken));

                await conn.ExecuteAsync(new CommandDefinition("DELETE FROM [SecretApplications] WHERE [SecretId] = @Id", new { secret.Id }, transaction, cancellationToken: cancellationToken));
                await conn.ExecuteAsync(new CommandDefinition("DELETE FROM [SecretEnvironments] WHERE [SecretId] = @Id", new { secret.Id }, transaction, cancellationToken: cancellationToken));
            }
            else
            {
                await conn.ExecuteAsync(new CommandDefinition(
                    "INSERT INTO [Secrets] ([Id], [HeaderId], [Value], [ValueType], [CreatedUtc], [IsActive], [Deleted]) VALUES (@Id, @HeaderId, @Value, @ValueType, @CreatedUtc, @IsActive, @Deleted)",
                    new { secret.Id, secret.HeaderId, secret.Value, secret.ValueType, secret.CreatedUtc, secret.IsActive, secret.Deleted }, transaction, cancellationToken: cancellationToken));
            }

            foreach (var appId in secret.Applications)
                await conn.ExecuteAsync(new CommandDefinition("INSERT INTO [SecretApplications] ([SecretId], [ApplicationId]) VALUES (@SecretId, @AppId)", new { SecretId = secret.Id, AppId = appId }, transaction, cancellationToken: cancellationToken));
            foreach (var envId in secret.Environments)
                await conn.ExecuteAsync(new CommandDefinition("INSERT INTO [SecretEnvironments] ([SecretId], [EnvironmentId]) VALUES (@SecretId, @EnvId)", new { SecretId = secret.Id, EnvId = envId }, transaction, cancellationToken: cancellationToken));
        }

        await transaction.CommitAsync(cancellationToken);
    }

    public async Task DeleteSecret(string id, CancellationToken cancellationToken)
    {
        await using var conn = await _connectionFactory.CreateOpenConnection(cancellationToken);
        await using var transaction = await conn.BeginTransactionAsync(cancellationToken);

        var secretIds = (await conn.QueryAsync<string>(
            new CommandDefinition("SELECT [Id] FROM [Secrets] WHERE [HeaderId] = @id", new { id }, transaction, cancellationToken: cancellationToken))).ToList();

        foreach (var secretId in secretIds)
        {
            await conn.ExecuteAsync(new CommandDefinition("DELETE FROM [SecretApplications] WHERE [SecretId] = @secretId", new { secretId }, transaction, cancellationToken: cancellationToken));
            await conn.ExecuteAsync(new CommandDefinition("DELETE FROM [SecretEnvironments] WHERE [SecretId] = @secretId", new { secretId }, transaction, cancellationToken: cancellationToken));
        }

        await conn.ExecuteAsync(new CommandDefinition("DELETE FROM [Secrets] WHERE [HeaderId] = @id", new { id }, transaction, cancellationToken: cancellationToken));
        await conn.ExecuteAsync(new CommandDefinition("DELETE FROM [SecretHeaders] WHERE [Id] = @id", new { id }, transaction, cancellationToken: cancellationToken));
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task<List<SecretHeader>> GetAllSecretHeaders(CancellationToken cancellationToken)
    {
        await using var conn = await _connectionFactory.CreateOpenConnection(cancellationToken);
        var headers = (await conn.QueryAsync<SecretHeader>(
            new CommandDefinition("SELECT [Id], [Name], [CreatedUtc], [UpdateUtc], [Deleted], [IsActive] FROM [SecretHeaders] WHERE [Deleted] = 0", cancellationToken: cancellationToken))).ToList();

        var result = new List<SecretHeader>();
        foreach (var header in headers)
        {
            var secrets = (await conn.QueryAsync<Secret>(
                new CommandDefinition("SELECT [Id], [HeaderId], [Value], [ValueType], [CreatedUtc], [IsActive], [Deleted] FROM [Secrets] WHERE [HeaderId] = @Id ORDER BY [CreatedUtc] DESC", new { header.Id }, cancellationToken: cancellationToken))).ToList();

            foreach (var secret in secrets)
            {
                secret.Applications = (await conn.QueryAsync<string>(
                    new CommandDefinition("SELECT [ApplicationId] FROM [SecretApplications] WHERE [SecretId] = @SecretId", new { SecretId = secret.Id }, cancellationToken: cancellationToken))).ToList();
                secret.Environments = (await conn.QueryAsync<string>(
                    new CommandDefinition("SELECT [EnvironmentId] FROM [SecretEnvironments] WHERE [SecretId] = @SecretId", new { SecretId = secret.Id }, cancellationToken: cancellationToken))).ToList();
            }

            header.Secrets = secrets;
            // Only the decryption is in the try: a database error or a cancel must not give an incomplete list.
            try
            {
                EncryptionHandler.Decrypt(header.Secrets, _encryptionSettings.JsonEncryptionKey);
            }
            catch (Exception)
            {
                // Without the exception: its text can hold content.
                _logger.LogWarning("Secret header {HeaderId} cannot be decrypted and is not in the list", header.Id);
                continue;
            }

            result.Add(header);
        }

        return result;
    }

    public async Task<SecretHeader> GetSecret(string id, CancellationToken cancellationToken, bool includeHistory = true)
    {
        await using var conn = await _connectionFactory.CreateOpenConnection(cancellationToken);
        var header = await conn.QueryFirstOrDefaultAsync<SecretHeader>(
            new CommandDefinition("SELECT [Id], [Name], [CreatedUtc], [UpdateUtc], [Deleted], [IsActive] FROM [SecretHeaders] WHERE [Id] = @id", new { id }, cancellationToken: cancellationToken));
        if (header == null) throw new KeyNotFoundException($"Secret header not found: {id}");

        var secrets = (await conn.QueryAsync<Secret>(
            new CommandDefinition("SELECT [Id], [HeaderId], [Value], [ValueType], [CreatedUtc], [IsActive], [Deleted] FROM [Secrets] WHERE [HeaderId] = @id ORDER BY [CreatedUtc] DESC", new { id }, cancellationToken: cancellationToken))).ToList();

        foreach (var secret in secrets)
        {
            secret.Applications = (await conn.QueryAsync<string>(
                new CommandDefinition("SELECT [ApplicationId] FROM [SecretApplications] WHERE [SecretId] = @SecretId", new { SecretId = secret.Id }, cancellationToken: cancellationToken))).ToList();
            secret.Environments = (await conn.QueryAsync<string>(
                new CommandDefinition("SELECT [EnvironmentId] FROM [SecretEnvironments] WHERE [SecretId] = @SecretId", new { SecretId = secret.Id }, cancellationToken: cancellationToken))).ToList();
        }

        header.Secrets = secrets;
        EncryptionHandler.Decrypt(header.Secrets, _encryptionSettings.JsonEncryptionKey);
        return header;
    }

    /// <summary>
    /// Snapshots the current state of a ConfigurationHeader (with all its configurations and junction data)
    /// into the ConfigurationHeaderHistory table. No-op if the header doesn't exist yet.
    /// </summary>
    private async Task SnapshotToHistory(DbConnection conn, DbTransaction transaction, string headerId, CancellationToken cancellationToken)
    {
        var header = await conn.QueryFirstOrDefaultAsync<ConfigurationHeader>(
            new CommandDefinition($"SELECT {HeaderColumns} FROM [ConfigurationHeaders] WHERE [Id] = @headerId", new { headerId }, transaction, cancellationToken: cancellationToken));
        if (header == null) return;

        var configurations = (await conn.QueryAsync<Configuration>(
            new CommandDefinition("SELECT [Id], [HeaderId], [Json], [CreatedUtc], [IsActive], [Deleted], [IsJsonEncrypted] FROM [Configurations] WHERE [HeaderId] = @headerId ORDER BY [CreatedUtc] DESC", new { headerId }, transaction, cancellationToken: cancellationToken))).ToList();

        foreach (var config in configurations)
        {
            config.Applications = (await conn.QueryAsync<string>(
                new CommandDefinition("SELECT [ApplicationId] FROM [ConfigurationApplications] WHERE [ConfigurationId] = @ConfigId", new { ConfigId = config.Id }, transaction, cancellationToken: cancellationToken))).ToList();
            config.Environments = (await conn.QueryAsync<string>(
                new CommandDefinition("SELECT [EnvironmentId] FROM [ConfigurationEnvironments] WHERE [ConfigurationId] = @ConfigId", new { ConfigId = config.Id }, transaction, cancellationToken: cancellationToken))).ToList();
        }

        header.Configurations = configurations;
        var content = JsonConvert.SerializeObject(header, HistorySnapshotSettings);

        await conn.ExecuteAsync(new CommandDefinition(
            "INSERT INTO [ConfigurationHeaderHistory] ([HeaderId], [Content], [CreatedUtc]) VALUES (@HeaderId, @Content, @CreatedUtc)",
            new { HeaderId = headerId, Content = content, CreatedUtc = DateTime.UtcNow }, transaction, cancellationToken: cancellationToken));
    }

    private void SnapshotToHistorySync(DbConnection conn, DbTransaction transaction, string headerId)
    {
        var header = conn.QueryFirstOrDefault<ConfigurationHeader>(
            $"SELECT {HeaderColumns} FROM [ConfigurationHeaders] WHERE [Id] = @headerId", new { headerId }, transaction);
        if (header == null) return;

        var configurations = conn.Query<Configuration>(
            "SELECT [Id], [HeaderId], [Json], [CreatedUtc], [IsActive], [Deleted], [IsJsonEncrypted] FROM [Configurations] WHERE [HeaderId] = @headerId ORDER BY [CreatedUtc] DESC", new { headerId }, transaction).ToList();

        foreach (var config in configurations)
        {
            config.Applications = conn.Query<string>(
                "SELECT [ApplicationId] FROM [ConfigurationApplications] WHERE [ConfigurationId] = @ConfigId", new { ConfigId = config.Id }, transaction).ToList();
            config.Environments = conn.Query<string>(
                "SELECT [EnvironmentId] FROM [ConfigurationEnvironments] WHERE [ConfigurationId] = @ConfigId", new { ConfigId = config.Id }, transaction).ToList();
        }

        header.Configurations = configurations;
        var content = JsonConvert.SerializeObject(header, HistorySnapshotSettings);

        conn.Execute(
            "INSERT INTO [ConfigurationHeaderHistory] ([HeaderId], [Content], [CreatedUtc]) VALUES (@HeaderId, @Content, @CreatedUtc)",
            new { HeaderId = headerId, Content = content, CreatedUtc = DateTime.UtcNow }, transaction);
    }

    /// <summary>Header columns of every explicit header select (keep in step with <see cref="ConfigurationHeader"/>).</summary>
    private const string HeaderColumns = "[Id], [Name], [CreatedUtc], [UpdateUtc], [Deleted], [IsActive], [IsJsonEncrypted], [Version], [UpdatedBy], [UpdatedByToken], [ChangeNote]";

    /// <summary>
    /// History snapshots leave out <see cref="ConfigurationHeader.Version"/>: a restored state gets a
    /// new version from the save, never the old one. (DbModel has no Newtonsoft reference, so this
    /// serializer setting stands in for a <c>[JsonIgnore]</c>.)
    /// </summary>
    private static readonly JsonSerializerSettings HistorySnapshotSettings = new() { ContractResolver = new HistorySnapshotContractResolver() };

    private sealed class HistorySnapshotContractResolver : DefaultContractResolver
    {
        protected override JsonProperty CreateProperty(MemberInfo member, MemberSerialization memberSerialization)
        {
            var property = base.CreateProperty(member, memberSerialization);
            if (property.DeclaringType == typeof(ConfigurationHeader) && property.UnderlyingName == nameof(ConfigurationHeader.Version))
                property.Ignored = true;
            return property;
        }
    }

    private sealed class HistoryRow
    {
        public int Id { get; set; }
        public string Content { get; set; } = string.Empty;
        public DateTime CreatedUtc { get; set; }
    }

    private sealed class HeaderVersionRow
    {
        public string Id { get; set; } = string.Empty;
        public int Version { get; set; }
    }

    private sealed class EnvironmentFlagRow
    {
        public string Id { get; set; } = string.Empty;
        public bool AgentsMayWrite { get; set; }
    }
}
