using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Dapper;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using NSubstitute;
using NUnit.Framework;
using pote.Config.DataProvider.Interfaces;
using pote.Config.DataProvider.SqlServer;
using pote.Config.DbModel;
using pote.Config.Encryption;
using pote.Config.Shared;
using Environment = pote.Config.DbModel.Environment;

namespace pote.Config.UnitTests.SqlServer;

[TestFixture]
public class SqlServerAdminDataProviderTests
{
    private const string EncryptionKey = "detteErEnVildtGodEncryptionKey11";

    /// <summary>32 bytes of base64 that the key of the tests cannot decrypt.</summary>
    private static readonly string Undecryptable = Convert.ToBase64String(new byte[32]);

    private InMemorySqlConnectionFactory _factory = null!;
    private IApplicationDataAccess _applicationDataAccess = null!;
    private IEnvironmentDataAccess _environmentDataAccess = null!;
    private ISecretDataAccess _secretDataAccess = null!;
    private RecordingLogger<AdminDataProvider> _logger = null!;
    private SqliteAdminDataProvider _sut = null!;

    [SetUp]
    public void SetUp()
    {
        _factory = new InMemorySqlConnectionFactory();
        _applicationDataAccess = Substitute.For<IApplicationDataAccess>();
        _environmentDataAccess = Substitute.For<IEnvironmentDataAccess>();
        _secretDataAccess = Substitute.For<ISecretDataAccess>();

        _logger = new RecordingLogger<AdminDataProvider>();
        _sut = new SqliteAdminDataProvider(
            _factory,
            _applicationDataAccess,
            _environmentDataAccess,
            _secretDataAccess,
            new EncryptionSettings { JsonEncryptionKey = EncryptionKey },
            _logger);
    }

    [TearDown]
    public void TearDown()
    {
        _factory.Dispose();
    }

    /// <summary>One warning with exactly this text (the id, and no name, content or exception text) and no exception.</summary>
    private void AssertOneSkipWarning(string expectedMessage)
    {
        var (level, message, exception) = _logger.Entries.Single();
        Assert.That(level, Is.EqualTo(LogLevel.Warning));
        Assert.That(message, Is.EqualTo(expectedMessage));
        Assert.That(exception, Is.Null);
    }

    /// <summary>Replaces a table by a view that cancels the request when a row is read, so the next read is cancelled.</summary>
    private async Task CancelWhenRead(string table, string viewSql, CancellationTokenSource request)
    {
        var conn = await _factory.CreateOpenConnection();
        await using var command = (SqliteCommand)conn.CreateCommand();
        command.Connection!.CreateFunction("cancel_request", () =>
        {
            request.Cancel();
            return "app1";
        });
        await conn.ExecuteAsync($"DROP TABLE [{table}]; CREATE VIEW [{table}] AS {viewSql};");
    }

    #region GetAllConfigurationHeaders

    private async Task InsertConfigurationHeader(string id, string stored)
    {
        var conn = await _factory.CreateOpenConnection();
        await conn.ExecuteAsync("INSERT INTO [ConfigurationHeaders] ([Id], [Name]) VALUES (@id, @name)", new { id, name = "NameOf" + id });
        await conn.ExecuteAsync("INSERT INTO [Configurations] ([Id], [HeaderId], [Json], [IsJsonEncrypted]) VALUES (@sectionId, @id, @stored, 1)", new { sectionId = "s-" + id, id, stored });
    }

    [Test]
    public async Task GetAllConfigurationHeaders_ContentCannotBeDecrypted_SkipsTheHeaderAndLogsItsId()
    {
        await InsertConfigurationHeader("good", EncryptionHandler.Encrypt("{}", EncryptionKey));
        await InsertConfigurationHeader("bad", Undecryptable);

        var result = await _sut.GetAllConfigurationHeaders(CancellationToken.None);

        Assert.That(result.Select(h => h.Id), Is.EqualTo(new[] { "good" }));
        AssertOneSkipWarning("Configuration header bad cannot be decrypted and is not in the list");
    }

    [Test]
    public async Task GetAllConfigurationHeaders_DatabaseErrorInOneHeader_GoesUp()
    {
        await InsertConfigurationHeader("h1", EncryptionHandler.Encrypt("{}", EncryptionKey));
        var conn = await _factory.CreateOpenConnection();
        await conn.ExecuteAsync("DROP TABLE [ConfigurationApplications]");

        Assert.ThrowsAsync<SqliteException>(() => _sut.GetAllConfigurationHeaders(CancellationToken.None));
        Assert.That(_logger.Entries, Is.Empty);
    }

    [Test]
    public async Task GetAllConfigurationHeaders_CancelDuringTheReads_GoesUp()
    {
        await InsertConfigurationHeader("h1", EncryptionHandler.Encrypt("{}", EncryptionKey));
        using var request = new CancellationTokenSource();
        await CancelWhenRead("ConfigurationApplications", "SELECT [Id] AS [ConfigurationId], cancel_request() AS [ApplicationId] FROM [Configurations]", request);

        Assert.CatchAsync<OperationCanceledException>(() => _sut.GetAllConfigurationHeaders(request.Token));
        Assert.That(request.IsCancellationRequested, Is.True, "the cancel must come during the reads");
        Assert.That(_logger.Entries, Is.Empty);
    }

    [Test]
    public async Task GetAllConfigurationHeaders_ReturnsNonDeleted()
    {
        var conn = await _factory.CreateOpenConnection();
        await conn.ExecuteAsync("INSERT INTO [ConfigurationHeaders] ([Id], [Name], [CreatedUtc], [UpdateUtc], [Deleted]) VALUES ('h1', 'Config1', datetime('now'), datetime('now'), 0)");
        await conn.ExecuteAsync("INSERT INTO [ConfigurationHeaders] ([Id], [Name], [CreatedUtc], [UpdateUtc], [Deleted]) VALUES ('h2', 'Config2', datetime('now'), datetime('now'), 0)");
        await conn.ExecuteAsync("INSERT INTO [ConfigurationHeaders] ([Id], [Name], [CreatedUtc], [UpdateUtc], [Deleted]) VALUES ('h3', 'Deleted', datetime('now'), datetime('now'), 1)");

        var result = await _sut.GetAllConfigurationHeaders(CancellationToken.None);

        Assert.AreEqual(2, result.Count);
        Assert.IsTrue(result.All(h => h.Name != "Deleted"));
    }

    [Test]
    public async Task GetAllConfigurationHeaders_Empty_ReturnsEmptyList()
    {
        var result = await _sut.GetAllConfigurationHeaders(CancellationToken.None);

        Assert.AreEqual(0, result.Count);
    }

    #endregion

    #region GetConfiguration (by id)

    [Test]
    public async Task GetConfiguration_ById_ReturnsHeaderWithConfigurations()
    {
        var conn = await _factory.CreateOpenConnection();
        await conn.ExecuteAsync("INSERT INTO [ConfigurationHeaders] ([Id], [Name], [CreatedUtc], [UpdateUtc]) VALUES ('h1', 'TestConfig', datetime('now'), datetime('now'))");
        await conn.ExecuteAsync("INSERT INTO [Configurations] ([Id], [HeaderId], [Json], [CreatedUtc]) VALUES ('c1', 'h1', '{\"key\":\"value\"}', datetime('now'))");
        await conn.ExecuteAsync("INSERT INTO [ConfigurationApplications] ([ConfigurationId], [ApplicationId]) VALUES ('c1', 'app1')");
        await conn.ExecuteAsync("INSERT INTO [ConfigurationEnvironments] ([ConfigurationId], [EnvironmentId]) VALUES ('c1', 'env1')");

        var result = await _sut.GetConfiguration("h1", CancellationToken.None);

        Assert.AreEqual("h1", result.Id);
        Assert.AreEqual("TestConfig", result.Name);
        Assert.AreEqual(1, result.Configurations.Count);
        Assert.AreEqual("{\"key\":\"value\"}", result.Configurations[0].Json);
        Assert.Contains("app1", result.Configurations[0].Applications);
        Assert.Contains("env1", result.Configurations[0].Environments);
    }

    [Test]
    public async Task GetConfiguration_ById_DecryptsEncryptedJson()
    {
        var originalJson = "{\"secret\":\"data\"}";
        var encrypted = EncryptionHandler.Encrypt(originalJson, EncryptionKey);

        var conn = await _factory.CreateOpenConnection();
        await conn.ExecuteAsync("INSERT INTO [ConfigurationHeaders] ([Id], [Name], [CreatedUtc], [UpdateUtc]) VALUES ('h1', 'Test', datetime('now'), datetime('now'))");
        await conn.ExecuteAsync("INSERT INTO [Configurations] ([Id], [HeaderId], [Json], [CreatedUtc], [IsJsonEncrypted]) VALUES ('c1', 'h1', @Json, datetime('now'), 1)", new { Json = encrypted });

        var result = await _sut.GetConfiguration("h1", CancellationToken.None);

        Assert.AreEqual(originalJson, result.Configurations[0].Json);
    }

    [Test]
    public void GetConfiguration_ById_NotFound_ThrowsKeyNotFoundException()
    {
        Assert.ThrowsAsync<KeyNotFoundException>(() => _sut.GetConfiguration("nonexistent", CancellationToken.None));
    }

    #endregion

    #region InsertConfiguration

    [Test]
    public async Task InsertConfiguration_InsertsNewHeader()
    {
        var header = new ConfigurationHeader
        {
            Id = "h1",
            Name = "NewConfig",
            CreatedUtc = DateTime.UtcNow,
            UpdateUtc = DateTime.UtcNow,
            Configurations = new List<Configuration>
            {
                new() { Id = "c1", HeaderId = "h1", Json = "{\"a\":\"b\"}", Applications = new List<string> { "app1" }, Environments = new List<string> { "env1" } }
            }
        };

        await _sut.InsertConfiguration(header, CancellationToken.None);

        var conn = await _factory.CreateOpenConnection();
        var dbHeader = await conn.QueryFirstAsync("SELECT * FROM [ConfigurationHeaders] WHERE [Id] = 'h1'");
        Assert.AreEqual("NewConfig", (string)dbHeader.Name);

        var dbConfig = await conn.QueryFirstAsync("SELECT * FROM [Configurations] WHERE [Id] = 'c1'");
        Assert.IsNotNull(dbConfig);

        var apps = (await conn.QueryAsync<string>("SELECT [ApplicationId] FROM [ConfigurationApplications] WHERE [ConfigurationId] = 'c1'")).ToList();
        Assert.Contains("app1", apps);

        var envs = (await conn.QueryAsync<string>("SELECT [EnvironmentId] FROM [ConfigurationEnvironments] WHERE [ConfigurationId] = 'c1'")).ToList();
        Assert.Contains("env1", envs);
    }

    [Test]
    public async Task InsertConfiguration_UpdatesExistingHeader()
    {
        var conn = await _factory.CreateOpenConnection();
        await conn.ExecuteAsync("INSERT INTO [ConfigurationHeaders] ([Id], [Name], [CreatedUtc], [UpdateUtc]) VALUES ('h1', 'OldName', datetime('now'), datetime('now'))");

        var header = new ConfigurationHeader
        {
            Id = "h1",
            Name = "UpdatedName",
            CreatedUtc = DateTime.UtcNow,
            UpdateUtc = DateTime.UtcNow,
            Configurations = new List<Configuration>()
        };

        await _sut.InsertConfiguration(header, CancellationToken.None);

        var dbHeader = await conn.QueryFirstAsync("SELECT * FROM [ConfigurationHeaders] WHERE [Id] = 'h1'");
        Assert.AreEqual("UpdatedName", (string)dbHeader.Name);
    }

    [Test]
    public async Task InsertConfiguration_SectionSentAsDeleted_IsStoredAsDeleted()
    {
        ConfigurationHeader Header(bool deleted) => new()
        {
            Id = "h1", Name = "Config", CreatedUtc = DateTime.UtcNow, UpdateUtc = DateTime.UtcNow, IsActive = true,
            Configurations = new List<Configuration>
            {
                new() { Id = "c1", HeaderId = "h1", Json = "{}", IsActive = true, Applications = new List<string>(), Environments = new List<string>() },
                new() { Id = "c2", HeaderId = "h1", Json = "{}", IsActive = true, Deleted = deleted, Applications = new List<string>(), Environments = new List<string>() }
            }
        };
        await _sut.InsertConfiguration(Header(false), CancellationToken.None);
        await _sut.InsertConfiguration(Header(true), CancellationToken.None);

        var stored = await _sut.GetConfiguration("h1", CancellationToken.None);
        Assert.IsTrue(stored.Configurations.Single(c => c.Id == "c2").Deleted);
        Assert.IsFalse(stored.Configurations.Single(c => c.Id == "c1").Deleted);
    }

    [Test]
    public async Task InsertSecret_SectionSentAsDeleted_IsStoredAsDeleted()
    {
        SecretHeader Header(bool deleted) => new()
        {
            Id = "sh1", Name = "Secret", CreatedUtc = DateTime.UtcNow, UpdateUtc = DateTime.UtcNow, IsActive = true,
            Secrets = new List<Secret>
            {
                new() { Id = "s1", HeaderId = "sh1", Value = "a", ValueType = "", IsActive = true, Deleted = deleted, Applications = new List<string>(), Environments = new List<string>() }
            }
        };
        await _sut.InsertSecret(Header(false), CancellationToken.None);
        await _sut.InsertSecret(Header(true), CancellationToken.None);

        var conn = await _factory.CreateOpenConnection();
        Assert.AreEqual(1, await conn.ExecuteScalarAsync<long>("SELECT [Deleted] FROM [Secrets] WHERE [Id] = 's1'"));
    }

    [Test]
    public async Task InsertConfiguration_SetsCreatedUtcOnConfigurations()
    {
        var createdUtc = new DateTime(2025, 6, 15, 10, 0, 0, DateTimeKind.Utc);
        var header = new ConfigurationHeader
        {
            Id = "h1",
            Name = "Test",
            CreatedUtc = createdUtc,
            UpdateUtc = DateTime.UtcNow,
            Configurations = new List<Configuration>
            {
                new() { Id = "c1", HeaderId = "h1", Json = "{}" }
            }
        };

        await _sut.InsertConfiguration(header, CancellationToken.None);

        Assert.AreEqual(createdUtc, header.Configurations[0].CreatedUtc);
    }

    [Test]
    public async Task InsertConfiguration_EncryptsWhenHeaderIsJsonEncrypted()
    {
        var header = new ConfigurationHeader
        {
            Id = "h1",
            Name = "Test",
            IsJsonEncrypted = true,
            CreatedUtc = DateTime.UtcNow,
            UpdateUtc = DateTime.UtcNow,
            Configurations = new List<Configuration>
            {
                new() { Id = "c1", HeaderId = "h1", Json = "{\"key\":\"value\"}" }
            }
        };

        await _sut.InsertConfiguration(header, CancellationToken.None);

        Assert.IsTrue(header.Configurations[0].IsJsonEncrypted);

        // Verify stored JSON is not plaintext
        var conn = await _factory.CreateOpenConnection();
        var storedJson = await conn.QueryFirstAsync<string>("SELECT [Json] FROM [Configurations] WHERE [Id] = 'c1'");
        Assert.AreNotEqual("{\"key\":\"value\"}", storedJson);
    }

    [Test]
    public async Task InsertConfiguration_EncryptsWhenSettingsEncryptAllJson()
    {
        var conn = await _factory.CreateOpenConnection();
        await conn.ExecuteAsync("INSERT INTO [Settings] ([Id], [EncryptAllJson]) VALUES (1, 1)");

        var header = new ConfigurationHeader
        {
            Id = "h1",
            Name = "Test",
            CreatedUtc = DateTime.UtcNow,
            UpdateUtc = DateTime.UtcNow,
            Configurations = new List<Configuration>
            {
                new() { Id = "c1", HeaderId = "h1", Json = "{\"key\":\"value\"}" }
            }
        };

        await _sut.InsertConfiguration(header, CancellationToken.None);

        Assert.IsTrue(header.Configurations[0].IsJsonEncrypted);
    }

    #endregion

    #region DeleteConfiguration

    [Test]
    public async Task DeleteConfiguration_Permanent_DeletesAllRelatedRows()
    {
        var conn = await _factory.CreateOpenConnection();
        await conn.ExecuteAsync("INSERT INTO [ConfigurationHeaders] ([Id], [Name], [CreatedUtc], [UpdateUtc]) VALUES ('h1', 'Test', datetime('now'), datetime('now'))");
        await conn.ExecuteAsync("INSERT INTO [Configurations] ([Id], [HeaderId], [Json], [CreatedUtc]) VALUES ('c1', 'h1', '{}', datetime('now'))");
        await conn.ExecuteAsync("INSERT INTO [ConfigurationApplications] ([ConfigurationId], [ApplicationId]) VALUES ('c1', 'app1')");
        await conn.ExecuteAsync("INSERT INTO [ConfigurationEnvironments] ([ConfigurationId], [EnvironmentId]) VALUES ('c1', 'env1')");

        _sut.DeleteConfiguration("h1", true);

        Assert.AreEqual(0, await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM [ConfigurationHeaders] WHERE [Id] = 'h1'"));
        Assert.AreEqual(0, await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM [Configurations] WHERE [HeaderId] = 'h1'"));
        Assert.AreEqual(0, await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM [ConfigurationApplications] WHERE [ConfigurationId] = 'c1'"));
        Assert.AreEqual(0, await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM [ConfigurationEnvironments] WHERE [ConfigurationId] = 'c1'"));
    }

    [Test]
    public async Task DeleteConfiguration_NonPermanent_SoftDeletes()
    {
        var conn = await _factory.CreateOpenConnection();
        await conn.ExecuteAsync("INSERT INTO [ConfigurationHeaders] ([Id], [Name], [CreatedUtc], [UpdateUtc], [Deleted]) VALUES ('h1', 'Test', datetime('now'), datetime('now'), 0)");

        _sut.DeleteConfiguration("h1", false);

        var deleted = await conn.ExecuteScalarAsync<int>("SELECT [Deleted] FROM [ConfigurationHeaders] WHERE [Id] = 'h1'");
        Assert.AreEqual(1, deleted);
    }

    #endregion

    #region GetHeaderHistory / GetConfigurationHistory

    [Test]
    public async Task GetHeaderHistory_NoHistory_ReturnsEmptyList()
    {
        var result = await _sut.GetHeaderHistory("h1", 1, 10, CancellationToken.None);

        Assert.AreEqual(0, result.Count);
    }

    [Test]
    public async Task GetHeaderHistory_SnapshotCreatedOnInsert()
    {
        // First insert creates the header (no snapshot yet since it's new)
        var header = new ConfigurationHeader
        {
            Id = "h1", Name = "V1", CreatedUtc = DateTime.UtcNow, UpdateUtc = DateTime.UtcNow,
            Configurations = new List<Configuration> { new() { Id = "c1", HeaderId = "h1", Json = "{\"v\":1}" } }
        };
        await _sut.InsertConfiguration(header, CancellationToken.None);

        // Second insert triggers snapshot of V1 state
        var header2 = new ConfigurationHeader
        {
            Id = "h1", Name = "V2", CreatedUtc = DateTime.UtcNow, UpdateUtc = DateTime.UtcNow,
            Configurations = new List<Configuration>
            {
                new() { Id = "c1", HeaderId = "h1", Json = "{\"v\":1}" },
                new() { Id = "c2", HeaderId = "h1", Json = "{\"v\":2}" }
            }
        };
        await _sut.InsertConfiguration(header2, CancellationToken.None);

        var history = await _sut.GetHeaderHistory("h1", 1, 10, CancellationToken.None);

        Assert.AreEqual(1, history.Count);
        Assert.AreEqual("V1", history[0].Header.Name);
        Assert.AreEqual(1, history[0].Header.Configurations.Count);
    }

    [Test]
    public async Task GetHeaderHistory_MultipleSnapshots_ReturnedNewestFirst()
    {
        // Insert V1
        await _sut.InsertConfiguration(new ConfigurationHeader
        {
            Id = "h1", Name = "V1", CreatedUtc = DateTime.UtcNow, UpdateUtc = DateTime.UtcNow,
            Configurations = new List<Configuration> { new() { Id = "c1", HeaderId = "h1", Json = "{\"v\":1}" } }
        }, CancellationToken.None);

        // Insert V2 (snapshots V1)
        await _sut.InsertConfiguration(new ConfigurationHeader
        {
            Id = "h1", Name = "V2", CreatedUtc = DateTime.UtcNow, UpdateUtc = DateTime.UtcNow,
            Configurations = new List<Configuration> { new() { Id = "c1", HeaderId = "h1", Json = "{\"v\":2}" } }
        }, CancellationToken.None);

        // Insert V3 (snapshots V2)
        await _sut.InsertConfiguration(new ConfigurationHeader
        {
            Id = "h1", Name = "V3", CreatedUtc = DateTime.UtcNow, UpdateUtc = DateTime.UtcNow,
            Configurations = new List<Configuration> { new() { Id = "c1", HeaderId = "h1", Json = "{\"v\":3}" } }
        }, CancellationToken.None);

        var history = await _sut.GetHeaderHistory("h1", 1, 10, CancellationToken.None);

        Assert.AreEqual(2, history.Count);
        // Newest snapshot first (V2), then V1
        Assert.AreEqual("V2", history[0].Header.Name);
        Assert.AreEqual("V1", history[1].Header.Name);
    }

    [Test]
    public async Task GetHeaderHistory_Pagination_FirstPage()
    {
        // Create 3 snapshots by inserting 4 times
        for (var i = 1; i <= 4; i++)
        {
            await _sut.InsertConfiguration(new ConfigurationHeader
            {
                Id = "h1", Name = $"V{i}", CreatedUtc = DateTime.UtcNow, UpdateUtc = DateTime.UtcNow,
                Configurations = new List<Configuration> { new() { Id = "c1", HeaderId = "h1", Json = $"{{\"v\":{i}}}" } }
            }, CancellationToken.None);
        }

        // 3 snapshots total (V1, V2, V3), page 1 size 2 should return V3, V2
        var page1 = await _sut.GetHeaderHistory("h1", 1, 2, CancellationToken.None);
        Assert.AreEqual(2, page1.Count);
        Assert.AreEqual("V3", page1[0].Header.Name);
        Assert.AreEqual("V2", page1[1].Header.Name);
    }

    [Test]
    public async Task GetHeaderHistory_Pagination_SecondPage()
    {
        for (var i = 1; i <= 4; i++)
        {
            await _sut.InsertConfiguration(new ConfigurationHeader
            {
                Id = "h1", Name = $"V{i}", CreatedUtc = DateTime.UtcNow, UpdateUtc = DateTime.UtcNow,
                Configurations = new List<Configuration> { new() { Id = "c1", HeaderId = "h1", Json = $"{{\"v\":{i}}}" } }
            }, CancellationToken.None);
        }

        var page2 = await _sut.GetHeaderHistory("h1", 2, 2, CancellationToken.None);
        Assert.AreEqual(1, page2.Count);
        Assert.AreEqual("V1", page2[0].Header.Name);
    }

    [TestCase(int.MaxValue, 50)]
    [TestCase(int.MaxValue, int.MaxValue)]
    [TestCase(67108865, 64)] // (page - 1) * pageSize = 2^32 wraps to 0 in 32 bits
    public async Task GetHeaderHistory_HugePage_NoOverflow_EmptyPage(int page, int pageSize)
    {
        for (var i = 1; i <= 3; i++)
        {
            await _sut.InsertConfiguration(new ConfigurationHeader
            {
                Id = "h1", Name = $"V{i}", CreatedUtc = DateTime.UtcNow, UpdateUtc = DateTime.UtcNow,
                Configurations = new List<Configuration> { new() { Id = "c1", HeaderId = "h1", Json = $"{{\"v\":{i}}}" } }
            }, CancellationToken.None);
        }

        Assert.IsEmpty(await _sut.GetHeaderHistory("h1", page, pageSize, CancellationToken.None));
        Assert.IsEmpty(await _sut.GetConfigurationHistory("h1", "c1", page, pageSize, CancellationToken.None));
        Assert.AreEqual(2, (await _sut.GetHeaderHistory("h1", 1, 50, CancellationToken.None)).Count);
    }

    [Test]
    public async Task GetHeaderHistory_PageBeyondData_ReturnsEmptyList()
    {
        await _sut.InsertConfiguration(new ConfigurationHeader
        {
            Id = "h1", Name = "V1", CreatedUtc = DateTime.UtcNow, UpdateUtc = DateTime.UtcNow,
            Configurations = new List<Configuration> { new() { Id = "c1", HeaderId = "h1", Json = "{}" } }
        }, CancellationToken.None);
        await _sut.InsertConfiguration(new ConfigurationHeader
        {
            Id = "h1", Name = "V2", CreatedUtc = DateTime.UtcNow, UpdateUtc = DateTime.UtcNow,
            Configurations = new List<Configuration> { new() { Id = "c1", HeaderId = "h1", Json = "{}" } }
        }, CancellationToken.None);

        var result = await _sut.GetHeaderHistory("h1", 5, 10, CancellationToken.None);
        Assert.AreEqual(0, result.Count);
    }

    [Test]
    public async Task GetHeaderHistory_PreservesJunctionTableData()
    {
        // Insert with junction data
        await _sut.InsertConfiguration(new ConfigurationHeader
        {
            Id = "h1", Name = "V1", CreatedUtc = DateTime.UtcNow, UpdateUtc = DateTime.UtcNow,
            Configurations = new List<Configuration>
            {
                new() { Id = "c1", HeaderId = "h1", Json = "{}", Applications = new List<string> { "app1", "app2" }, Environments = new List<string> { "env1" } }
            }
        }, CancellationToken.None);

        // Second insert to trigger snapshot
        await _sut.InsertConfiguration(new ConfigurationHeader
        {
            Id = "h1", Name = "V2", CreatedUtc = DateTime.UtcNow, UpdateUtc = DateTime.UtcNow,
            Configurations = new List<Configuration> { new() { Id = "c1", HeaderId = "h1", Json = "{}" } }
        }, CancellationToken.None);

        var history = await _sut.GetHeaderHistory("h1", 1, 10, CancellationToken.None);
        var config = history[0].Header.Configurations[0];
        Assert.AreEqual(2, config.Applications.Count);
        Assert.Contains("app1", config.Applications);
        Assert.Contains("app2", config.Applications);
        Assert.Contains("env1", config.Environments);
    }

    [Test]
    public async Task GetHeaderHistory_DecryptsEncryptedConfigurations()
    {
        // Insert with encryption enabled
        await _sut.InsertConfiguration(new ConfigurationHeader
        {
            Id = "h1", Name = "V1", IsJsonEncrypted = true, CreatedUtc = DateTime.UtcNow, UpdateUtc = DateTime.UtcNow,
            Configurations = new List<Configuration> { new() { Id = "c1", HeaderId = "h1", Json = "{\"secret\":\"data\"}" } }
        }, CancellationToken.None);

        // Second insert to create snapshot
        await _sut.InsertConfiguration(new ConfigurationHeader
        {
            Id = "h1", Name = "V2", CreatedUtc = DateTime.UtcNow, UpdateUtc = DateTime.UtcNow,
            Configurations = new List<Configuration> { new() { Id = "c1", HeaderId = "h1", Json = "{}" } }
        }, CancellationToken.None);

        var history = await _sut.GetHeaderHistory("h1", 1, 10, CancellationToken.None);

        // The snapshot stored encrypted JSON; GetHeaderHistory should decrypt it
        Assert.AreEqual("{\"secret\":\"data\"}", history[0].Header.Configurations[0].Json);
    }

    [Test]
    public async Task GetHeaderHistory_SnapshotCreatedOnSoftDelete()
    {
        await _sut.InsertConfiguration(new ConfigurationHeader
        {
            Id = "h1", Name = "V1", CreatedUtc = DateTime.UtcNow, UpdateUtc = DateTime.UtcNow,
            Configurations = new List<Configuration> { new() { Id = "c1", HeaderId = "h1", Json = "{\"v\":1}" } }
        }, CancellationToken.None);

        _sut.DeleteConfiguration("h1", false);

        var history = await _sut.GetHeaderHistory("h1", 1, 10, CancellationToken.None);
        Assert.AreEqual(1, history.Count);
        Assert.AreEqual("V1", history[0].Header.Name);
    }

    [Test]
    public async Task GetHeaderHistory_PermanentDelete_RemovesHistory()
    {
        await _sut.InsertConfiguration(new ConfigurationHeader
        {
            Id = "h1", Name = "V1", CreatedUtc = DateTime.UtcNow, UpdateUtc = DateTime.UtcNow,
            Configurations = new List<Configuration> { new() { Id = "c1", HeaderId = "h1", Json = "{}" } }
        }, CancellationToken.None);
        await _sut.InsertConfiguration(new ConfigurationHeader
        {
            Id = "h1", Name = "V2", CreatedUtc = DateTime.UtcNow, UpdateUtc = DateTime.UtcNow,
            Configurations = new List<Configuration> { new() { Id = "c1", HeaderId = "h1", Json = "{}" } }
        }, CancellationToken.None);

        _sut.DeleteConfiguration("h1", true);

        var conn = await _factory.CreateOpenConnection();
        var historyCount = await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM [ConfigurationHeaderHistory] WHERE [HeaderId] = 'h1'");
        Assert.AreEqual(0, historyCount);
    }

    [Test]
    public async Task GetConfigurationHistory_ReturnsMatchingConfiguration()
    {
        await _sut.InsertConfiguration(new ConfigurationHeader
        {
            Id = "h1", Name = "V1", CreatedUtc = DateTime.UtcNow, UpdateUtc = DateTime.UtcNow,
            Configurations = new List<Configuration>
            {
                new() { Id = "c1", HeaderId = "h1", Json = "{\"v\":1}" },
                new() { Id = "c2", HeaderId = "h1", Json = "{\"v\":2}" }
            }
        }, CancellationToken.None);
        // Second insert to create snapshot
        await _sut.InsertConfiguration(new ConfigurationHeader
        {
            Id = "h1", Name = "V2", CreatedUtc = DateTime.UtcNow, UpdateUtc = DateTime.UtcNow,
            Configurations = new List<Configuration> { new() { Id = "c1", HeaderId = "h1", Json = "{\"v\":3}" } }
        }, CancellationToken.None);

        var result = await _sut.GetConfigurationHistory("h1", "c1", 1, 10, CancellationToken.None);

        Assert.AreEqual(1, result.Count);
        Assert.AreEqual("c1", result[0].Section.Id);
        Assert.AreEqual("{\"v\":1}", result[0].Section.Json);
    }

    [Test]
    public async Task GetConfigurationHistory_NoMatch_ReturnsEmptyList()
    {
        await _sut.InsertConfiguration(new ConfigurationHeader
        {
            Id = "h1", Name = "V1", CreatedUtc = DateTime.UtcNow, UpdateUtc = DateTime.UtcNow,
            Configurations = new List<Configuration> { new() { Id = "c1", HeaderId = "h1", Json = "{}" } }
        }, CancellationToken.None);
        await _sut.InsertConfiguration(new ConfigurationHeader
        {
            Id = "h1", Name = "V2", CreatedUtc = DateTime.UtcNow, UpdateUtc = DateTime.UtcNow,
            Configurations = new List<Configuration> { new() { Id = "c1", HeaderId = "h1", Json = "{}" } }
        }, CancellationToken.None);

        var result = await _sut.GetConfigurationHistory("h1", "nonexistent", 1, 10, CancellationToken.None);

        Assert.AreEqual(0, result.Count);
    }

    [Test]
    public async Task GetConfigurationHistory_PreservesJunctionTableData()
    {
        await _sut.InsertConfiguration(new ConfigurationHeader
        {
            Id = "h1", Name = "V1", CreatedUtc = DateTime.UtcNow, UpdateUtc = DateTime.UtcNow,
            Configurations = new List<Configuration>
            {
                new() { Id = "c1", HeaderId = "h1", Json = "{}", Applications = new List<string> { "app1" }, Environments = new List<string> { "env1" } }
            }
        }, CancellationToken.None);
        await _sut.InsertConfiguration(new ConfigurationHeader
        {
            Id = "h1", Name = "V2", CreatedUtc = DateTime.UtcNow, UpdateUtc = DateTime.UtcNow,
            Configurations = new List<Configuration> { new() { Id = "c1", HeaderId = "h1", Json = "{}" } }
        }, CancellationToken.None);

        var result = await _sut.GetConfigurationHistory("h1", "c1", 1, 10, CancellationToken.None);

        Assert.AreEqual(1, result.Count);
        Assert.Contains("app1", result[0].Section.Applications);
        Assert.Contains("env1", result[0].Section.Environments);
    }

    [Test]
    public async Task GetConfigurationHistory_DecryptsEncryptedJson()
    {
        await _sut.InsertConfiguration(new ConfigurationHeader
        {
            Id = "h1", Name = "V1", IsJsonEncrypted = true, CreatedUtc = DateTime.UtcNow, UpdateUtc = DateTime.UtcNow,
            Configurations = new List<Configuration> { new() { Id = "c1", HeaderId = "h1", Json = "{\"secret\":\"data\"}" } }
        }, CancellationToken.None);
        await _sut.InsertConfiguration(new ConfigurationHeader
        {
            Id = "h1", Name = "V2", CreatedUtc = DateTime.UtcNow, UpdateUtc = DateTime.UtcNow,
            Configurations = new List<Configuration> { new() { Id = "c1", HeaderId = "h1", Json = "{}" } }
        }, CancellationToken.None);

        var result = await _sut.GetConfigurationHistory("h1", "c1", 1, 10, CancellationToken.None);

        Assert.AreEqual("{\"secret\":\"data\"}", result[0].Section.Json);
    }

    [Test]
    public async Task GetConfigurationHistory_ReturnsAuthorOfTheSnapshotState()
    {
        // The save copies header.CreatedUtc to every section, and the result is sorted on it: explicit times keep the order.
        var t0 = new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);
        ConfigurationHeader Save(int n) => new()
        {
            Id = "h1", Name = "Cfg", CreatedUtc = t0.AddMinutes(n), UpdateUtc = t0.AddMinutes(n),
            Configurations = new List<Configuration> { new() { Id = "c1", HeaderId = "h1", Json = $"{{\"v\":{n}}}" } }
        };

        await _sut.InsertConfiguration(Save(1), CancellationToken.None, new SaveOptions { UpdatedBy = "Paw", UpdatedByToken = "Claude", ChangeNote = "note 1" });
        await _sut.InsertConfiguration(Save(2), CancellationToken.None, new SaveOptions { UpdatedBy = "jdoe" });
        await _sut.InsertConfiguration(Save(3), CancellationToken.None);

        var result = await _sut.GetConfigurationHistory("h1", "c1", 1, 10, CancellationToken.None);

        Assert.AreEqual(2, result.Count);
        Assert.AreEqual("{\"v\":2}", result[0].Section.Json);
        Assert.AreEqual("jdoe", result[0].UpdatedBy);
        Assert.IsNull(result[0].UpdatedByToken);
        Assert.IsNull(result[0].ChangeNote);
        Assert.AreEqual("{\"v\":1}", result[1].Section.Json);
        Assert.AreEqual("Paw", result[1].UpdatedBy);
        Assert.AreEqual("Claude", result[1].UpdatedByToken);
        Assert.AreEqual("note 1", result[1].ChangeNote);
    }

    #endregion

    #region Save path: versions, modes, author, hooks, stamp

    private static ConfigurationHeader NewHeader(string id, string name, params Configuration[] sections) => new()
    {
        Id = id,
        Name = name,
        IsActive = true,
        CreatedUtc = DateTime.UtcNow,
        UpdateUtc = DateTime.UtcNow,
        Configurations = sections.ToList()
    };

    private static Configuration Section(string id, string headerId, string json = "{}") => new()
    {
        Id = id, HeaderId = headerId, Json = json,
        Applications = new List<string> { "app1" }, Environments = new List<string> { "env1" }
    };

    private async Task<int> VersionOf(string headerId)
    {
        var conn = await _factory.CreateOpenConnection();
        return await conn.ExecuteScalarAsync<int>("SELECT [Version] FROM [ConfigurationHeaders] WHERE [Id] = @headerId", new { headerId });
    }

    private async Task<int> HistoryCount(string headerId)
    {
        var conn = await _factory.CreateOpenConnection();
        return await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM [ConfigurationHeaderHistory] WHERE [HeaderId] = @headerId", new { headerId });
    }

    private async Task<string> StoredJson(string sectionId)
    {
        var conn = await _factory.CreateOpenConnection();
        return await conn.ExecuteScalarAsync<string>("SELECT [Json] FROM [Configurations] WHERE [Id] = @sectionId", new { sectionId });
    }

    [Test]
    public async Task Upsert_VersionStartsAtOneAndAddsOnePerSave()
    {
        var v1 = await _sut.InsertConfiguration(NewHeader("h1", "Cfg", Section("c1", "h1")), CancellationToken.None);
        var v2 = await _sut.InsertConfiguration(NewHeader("h1", "Cfg", Section("c1", "h1")), CancellationToken.None);
        var v3 = await _sut.InsertConfiguration(NewHeader("h1", "Cfg", Section("c1", "h1")), CancellationToken.None);

        Assert.That(new[] { v1, v2, v3 }, Is.EqualTo(new[] { 1, 2, 3 }));
        Assert.That(await VersionOf("h1"), Is.EqualTo(3));
    }

    [Test]
    public async Task Upsert_SetsUpdateUtcToServerTime_KeepsCreatedUtc()
    {
        var created = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var header = NewHeader("h1", "Cfg", Section("c1", "h1"));
        header.CreatedUtc = created;
        header.UpdateUtc = new DateTime(2021, 1, 1, 0, 0, 0, DateTimeKind.Utc); // a stale time from the client
        var before = DateTime.UtcNow.AddSeconds(-1);

        await _sut.InsertConfiguration(header, CancellationToken.None);
        var stored = await _sut.GetConfiguration("h1", CancellationToken.None, includeHistory: false);

        Assert.That(header.UpdateUtc, Is.GreaterThanOrEqualTo(before).And.LessThanOrEqualTo(DateTime.UtcNow.AddSeconds(1)));
        Assert.That(stored.UpdateUtc, Is.EqualTo(header.UpdateUtc).Within(TimeSpan.FromMilliseconds(1)));
        Assert.That(stored.CreatedUtc, Is.EqualTo(created));
    }

    [Test]
    public async Task Upsert_RowWrittenBeforeVersioning_StartsAtZero()
    {
        var conn = await _factory.CreateOpenConnection();
        await conn.ExecuteAsync("INSERT INTO [ConfigurationHeaders] ([Id], [Name], [CreatedUtc], [UpdateUtc]) VALUES ('h1', 'Old', datetime('now'), datetime('now'))");
        Assert.That(await VersionOf("h1"), Is.EqualTo(0));

        var version = await _sut.InsertConfiguration(NewHeader("h1", "Old"), CancellationToken.None);

        Assert.That(version, Is.EqualTo(1));
    }

    [Test]
    public async Task Upsert_WritesUpdatedBy_AndClearsTokenAndNoteWhenNull()
    {
        var conn = await _factory.CreateOpenConnection();
        await conn.ExecuteAsync("INSERT INTO [ConfigurationHeaders] ([Id], [Name], [CreatedUtc], [UpdateUtc], [UpdatedBy], [UpdatedByToken], [ChangeNote]) VALUES ('h1', 'Cfg', datetime('now'), datetime('now'), 'agent', 'laptop', 'note')");

        await _sut.InsertConfiguration(NewHeader("h1", "Cfg"), CancellationToken.None, new SaveOptions { UpdatedBy = "jdoe" });

        var row = await conn.QueryFirstAsync("SELECT [UpdatedBy], [UpdatedByToken], [ChangeNote] FROM [ConfigurationHeaders] WHERE [Id] = 'h1'");
        Assert.That((string)row.UpdatedBy, Is.EqualTo("jdoe"));
        Assert.That((string?)row.UpdatedByToken, Is.Null);
        Assert.That((string?)row.ChangeNote, Is.Null);
    }

    [Test]
    public async Task Upsert_WritesAllAuthorColumns()
    {
        await _sut.InsertConfiguration(NewHeader("h1", "Cfg"), CancellationToken.None,
            new SaveOptions { UpdatedBy = "jdoe", UpdatedByToken = "laptop", ChangeNote = "why" });

        var header = await _sut.GetConfiguration("h1", CancellationToken.None);
        Assert.That(header.UpdatedBy, Is.EqualTo("jdoe"));
        Assert.That(header.UpdatedByToken, Is.EqualTo("laptop"));
        Assert.That(header.ChangeNote, Is.EqualTo("why"));
        Assert.That(header.Version, Is.EqualTo(1));
    }

    [Test]
    public async Task Upsert_TakesWriteLock()
    {
        await _sut.InsertConfiguration(NewHeader("h1", "Cfg"), CancellationToken.None);

        Assert.That(_sut.WriteLockCount, Is.EqualTo(1));
    }

    [Test]
    public async Task ConditionalUpdate_RightVersion_SavesAndReturnsNextVersion()
    {
        await _sut.InsertConfiguration(NewHeader("h1", "Cfg", Section("c1", "h1", "{\"v\":1}")), CancellationToken.None);

        var version = await _sut.InsertConfiguration(NewHeader("h1", "Cfg", Section("c1", "h1", "{\"v\":2}")), CancellationToken.None,
            new SaveOptions { Mode = SaveMode.ConditionalUpdate, ExpectedVersion = 1, UpdatedBy = "jdoe", UpdatedByToken = "laptop", ChangeNote = "bump" });

        Assert.That(version, Is.EqualTo(2));
        var header = await _sut.GetConfiguration("h1", CancellationToken.None);
        Assert.That(header.Configurations.Single().Json, Is.EqualTo("{\"v\":2}"));
        Assert.That(header.UpdatedByToken, Is.EqualTo("laptop"));
        Assert.That(header.ChangeNote, Is.EqualTo("bump"));
    }

    [Test]
    public async Task ConditionalUpdate_StaleVersion_VersionConflict_NothingChanged()
    {
        await _sut.InsertConfiguration(NewHeader("h1", "Cfg", Section("c1", "h1", "{\"v\":1}")), CancellationToken.None);
        await _sut.InsertConfiguration(NewHeader("h1", "Cfg", Section("c1", "h1", "{\"v\":2}")), CancellationToken.None);
        var historyBefore = await HistoryCount("h1");

        var ex = Assert.ThrowsAsync<ConfigurationSaveException>(() => _sut.InsertConfiguration(
            NewHeader("h1", "Renamed", Section("c1", "h1", "{\"v\":3}"), Section("c2", "h1")), CancellationToken.None,
            new SaveOptions { Mode = SaveMode.ConditionalUpdate, ExpectedVersion = 1, UpdatedBy = "agent" }));

        Assert.That(ex!.Kind, Is.EqualTo(ConfigurationSaveErrorKind.VersionConflict));
        Assert.That(await VersionOf("h1"), Is.EqualTo(2));
        Assert.That(await HistoryCount("h1"), Is.EqualTo(historyBefore));
        Assert.That(await StoredJson("c1"), Is.EqualTo("{\"v\":2}"));
        Assert.That(await StoredJson("c2"), Is.Null);
        var header = await _sut.GetConfiguration("h1", CancellationToken.None);
        Assert.That(header.Name, Is.EqualTo("Cfg"));
        Assert.That(header.UpdatedBy, Is.Null);
    }

    [Test]
    public async Task ConditionalUpdate_DeletedHeader_HeaderNotFound()
    {
        await _sut.InsertConfiguration(NewHeader("h1", "Cfg"), CancellationToken.None);
        _sut.DeleteConfiguration("h1", false);
        var version = await VersionOf("h1");

        var ex = Assert.ThrowsAsync<ConfigurationSaveException>(() => _sut.InsertConfiguration(NewHeader("h1", "Cfg"), CancellationToken.None,
            new SaveOptions { Mode = SaveMode.ConditionalUpdate, ExpectedVersion = version }));

        Assert.That(ex!.Kind, Is.EqualTo(ConfigurationSaveErrorKind.HeaderNotFound));
    }

    [Test]
    public void ConditionalUpdate_UnknownHeader_HeaderNotFound()
    {
        var ex = Assert.ThrowsAsync<ConfigurationSaveException>(() => _sut.InsertConfiguration(NewHeader("nope", "Cfg"), CancellationToken.None,
            new SaveOptions { Mode = SaveMode.ConditionalUpdate, ExpectedVersion = 0 }));

        Assert.That(ex!.Kind, Is.EqualTo(ConfigurationSaveErrorKind.HeaderNotFound));
    }

    [Test]
    public async Task ConditionalUpdate_RenameToNameOfOtherLiveHeader_NameTaken()
    {
        await _sut.InsertConfiguration(NewHeader("h1", "Cfg"), CancellationToken.None);
        await _sut.InsertConfiguration(NewHeader("h2", "Database"), CancellationToken.None);

        var ex = Assert.ThrowsAsync<ConfigurationSaveException>(() => _sut.InsertConfiguration(NewHeader("h1", "database"), CancellationToken.None,
            new SaveOptions { Mode = SaveMode.ConditionalUpdate, ExpectedVersion = 1 }));

        Assert.That(ex!.Kind, Is.EqualTo(ConfigurationSaveErrorKind.NameTaken));
        Assert.That(await VersionOf("h1"), Is.EqualTo(1));
        Assert.That(await HistoryCount("h1"), Is.EqualTo(0));
    }

    [Test]
    public async Task ConditionalUpdate_OwnNameInOtherCase_IsAllowed()
    {
        await _sut.InsertConfiguration(NewHeader("h1", "Cfg"), CancellationToken.None);

        var version = await _sut.InsertConfiguration(NewHeader("h1", "CFG"), CancellationToken.None,
            new SaveOptions { Mode = SaveMode.ConditionalUpdate, ExpectedVersion = 1 });

        Assert.That(version, Is.EqualTo(2));
    }

    [Test]
    public async Task ConditionalUpdate_NameNotChanged_SharedWithOtherLiveHeader_IsAllowed()
    {
        // Legacy upserts do not check names, so existing data can hold two live headers with one name.
        await _sut.InsertConfiguration(NewHeader("h1", "Cfg", Section("c1", "h1", "{\"v\":1}")), CancellationToken.None);
        await _sut.InsertConfiguration(NewHeader("h2", "cfg"), CancellationToken.None);

        var version = await _sut.InsertConfiguration(NewHeader("h1", "CFG", Section("c1", "h1", "{\"v\":2}")), CancellationToken.None,
            new SaveOptions { Mode = SaveMode.ConditionalUpdate, ExpectedVersion = 1 });

        Assert.That(version, Is.EqualTo(2));
        Assert.That(await StoredJson("c1"), Is.EqualTo("{\"v\":2}"));
    }

    [Test]
    public async Task ConditionalUpdate_RenameAwayFromSharedName_ToTakenName_NameTaken()
    {
        await _sut.InsertConfiguration(NewHeader("h1", "Cfg"), CancellationToken.None);
        await _sut.InsertConfiguration(NewHeader("h2", "Cfg"), CancellationToken.None);
        await _sut.InsertConfiguration(NewHeader("h3", "Other"), CancellationToken.None);

        var ex = Assert.ThrowsAsync<ConfigurationSaveException>(() => _sut.InsertConfiguration(NewHeader("h1", "other"), CancellationToken.None,
            new SaveOptions { Mode = SaveMode.ConditionalUpdate, ExpectedVersion = 1 }));

        Assert.That(ex!.Kind, Is.EqualTo(ConfigurationSaveErrorKind.NameTaken));
    }

    [Test]
    public async Task ConditionalUpdate_SetsUpdateUtcToServerTime()
    {
        await _sut.InsertConfiguration(NewHeader("h1", "Cfg"), CancellationToken.None);
        var header = NewHeader("h1", "Cfg");
        header.UpdateUtc = new DateTime(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var before = DateTime.UtcNow.AddSeconds(-1);

        await _sut.InsertConfiguration(header, CancellationToken.None, new SaveOptions { Mode = SaveMode.ConditionalUpdate, ExpectedVersion = 1 });

        var stored = await _sut.GetConfiguration("h1", CancellationToken.None);
        Assert.That(stored.UpdateUtc, Is.GreaterThan(before));
    }

    [Test]
    public async Task ConditionalCreate_FreeName_InsertsWithVersionOneAndServerTimes()
    {
        var header = NewHeader("h1", "Database", Section("c1", "h1"));
        header.CreatedUtc = new DateTime(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        header.UpdateUtc = new DateTime(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var before = DateTime.UtcNow.AddSeconds(-1);

        var version = await _sut.InsertConfiguration(header, CancellationToken.None,
            new SaveOptions { Mode = SaveMode.ConditionalCreate, UpdatedBy = "jdoe", UpdatedByToken = "laptop" });

        Assert.That(version, Is.EqualTo(1));
        var stored = await _sut.GetConfiguration("h1", CancellationToken.None);
        Assert.That(stored.CreatedUtc, Is.GreaterThan(before));
        Assert.That(stored.UpdateUtc, Is.GreaterThan(before));
        Assert.That(stored.Configurations.Single().CreatedUtc, Is.GreaterThan(before));
        Assert.That(stored.UpdatedByToken, Is.EqualTo("laptop"));
    }

    [Test]
    public async Task ConditionalCreate_NameTakenCaseInsensitive_NameTaken()
    {
        await _sut.InsertConfiguration(NewHeader("h1", "Database"), CancellationToken.None);

        var ex = Assert.ThrowsAsync<ConfigurationSaveException>(() => _sut.InsertConfiguration(NewHeader("h2", "database", Section("c2", "h2")), CancellationToken.None,
            new SaveOptions { Mode = SaveMode.ConditionalCreate }));

        Assert.That(ex!.Kind, Is.EqualTo(ConfigurationSaveErrorKind.NameTaken));
        var conn = await _factory.CreateOpenConnection();
        Assert.That(await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM [ConfigurationHeaders] WHERE [Id] = 'h2'"), Is.EqualTo(0));
        Assert.That(await StoredJson("c2"), Is.Null);
    }

    [Test]
    public async Task ConditionalCreate_SoftDeletedHeaderWithName_DoesNotBlock()
    {
        await _sut.InsertConfiguration(NewHeader("h1", "Database"), CancellationToken.None);
        _sut.DeleteConfiguration("h1", false);

        var version = await _sut.InsertConfiguration(NewHeader("h2", "Database"), CancellationToken.None,
            new SaveOptions { Mode = SaveMode.ConditionalCreate });

        Assert.That(version, Is.EqualTo(1));
    }

    [TestCase(SaveMode.Upsert)]
    [TestCase(SaveMode.ConditionalUpdate)]
    public async Task Save_SectionIdOfOtherHeader_SectionNotInHeader_OtherSectionUnchanged(SaveMode mode)
    {
        await _sut.InsertConfiguration(NewHeader("h1", "One", Section("c1", "h1", "{\"one\":1}")), CancellationToken.None);
        await _sut.InsertConfiguration(NewHeader("h2", "Two", Section("c2", "h2", "{\"two\":2}")), CancellationToken.None);

        var ex = Assert.ThrowsAsync<ConfigurationSaveException>(() => _sut.InsertConfiguration(
            NewHeader("h1", "One", Section("c1", "h1", "{\"one\":1}"), Section("c2", "h1", "{\"hijack\":true}")), CancellationToken.None,
            new SaveOptions { Mode = mode, ExpectedVersion = 1 }));

        Assert.That(ex!.Kind, Is.EqualTo(ConfigurationSaveErrorKind.SectionNotInHeader));
        Assert.That(await StoredJson("c2"), Is.EqualTo("{\"two\":2}"));
        var conn = await _factory.CreateOpenConnection();
        Assert.That(await conn.ExecuteScalarAsync<string>("SELECT [HeaderId] FROM [Configurations] WHERE [Id] = 'c2'"), Is.EqualTo("h2"));
        Assert.That(await VersionOf("h1"), Is.EqualTo(1));
    }

    [Test]
    public async Task DeleteConfiguration_Soft_IncrementsVersionAndRecordsAuthor()
    {
        await _sut.InsertConfiguration(NewHeader("h1", "Cfg"), CancellationToken.None,
            new SaveOptions { UpdatedBy = "agent", UpdatedByToken = "laptop", ChangeNote = "note" });
        var locksBefore = _sut.WriteLockCount;

        _sut.DeleteConfiguration("h1", false, "jdoe");

        var conn = await _factory.CreateOpenConnection();
        var row = await conn.QueryFirstAsync("SELECT [Version], [Deleted], [UpdatedBy], [UpdatedByToken], [ChangeNote] FROM [ConfigurationHeaders] WHERE [Id] = 'h1'");
        Assert.That((long)row.Version, Is.EqualTo(2));
        Assert.That((long)row.Deleted, Is.EqualTo(1));
        Assert.That((string)row.UpdatedBy, Is.EqualTo("jdoe"));
        Assert.That((string?)row.UpdatedByToken, Is.Null);
        Assert.That((string?)row.ChangeNote, Is.Null);
        Assert.That(_sut.WriteLockCount, Is.EqualTo(locksBefore + 1));
    }

    [Test]
    public async Task DeleteConfiguration_Soft_StampsUpdateUtc_SoTheDeletedStateInHistoryHasTheDeleteTime()
    {
        var header = NewHeader("h1", "Cfg");
        await _sut.InsertConfiguration(header, CancellationToken.None, new SaveOptions { UpdatedBy = "alice" });
        var saved = header.UpdateUtc;
        await Task.Delay(20);

        var before = DateTime.UtcNow;
        _sut.DeleteConfiguration("h1", false, "jdoe");
        var after = DateTime.UtcNow;
        // A later legacy save of the header (an editor that still had it open) puts the deleted state in history.
        await _sut.InsertConfiguration(NewHeader("h1", "Cfg"), CancellationToken.None, new SaveOptions { UpdatedBy = "alice" });

        var deletedState = (await _sut.GetHeaderHistory("h1", 1, 10, CancellationToken.None)).First();
        Assert.That(deletedState.Header.Deleted, Is.True);
        Assert.That(deletedState.Header.UpdatedBy, Is.EqualTo("jdoe"));
        Assert.That(deletedState.SavedUtc, Is.Not.Null);
        Assert.That(deletedState.SavedUtc!.Value, Is.GreaterThan(saved), "not the time of the save before the delete");
        Assert.That(deletedState.SavedUtc!.Value, Is.InRange(before, after));
    }

    [Test]
    public async Task GetHeaderHistory_EntriesCarryIdCreatedUtcAndAuthorOfTheirState_NoVersionInJson()
    {
        await _sut.InsertConfiguration(NewHeader("h1", "V1"), CancellationToken.None,
            new SaveOptions { UpdatedBy = "agent", UpdatedByToken = "laptop", ChangeNote = "first" });
        await _sut.InsertConfiguration(NewHeader("h1", "V2"), CancellationToken.None, new SaveOptions { UpdatedBy = "jdoe" });
        await _sut.InsertConfiguration(NewHeader("h1", "V3"), CancellationToken.None, new SaveOptions { UpdatedBy = "jdoe" });

        var history = await _sut.GetHeaderHistory("h1", 1, 10, CancellationToken.None);

        Assert.That(history, Has.Count.EqualTo(2));
        Assert.That(history.All(e => e.Id > 0), Is.True);
        Assert.That(history[0].Id, Is.Not.EqualTo(history[1].Id));
        Assert.That(history.All(e => e.CreatedUtc > DateTime.UtcNow.AddMinutes(-1)), Is.True);
        var oldest = history[1].Header;
        Assert.That(oldest.Name, Is.EqualTo("V1"));
        Assert.That(oldest.UpdatedBy, Is.EqualTo("agent"));
        Assert.That(oldest.UpdatedByToken, Is.EqualTo("laptop"));
        Assert.That(oldest.ChangeNote, Is.EqualTo("first"));
        Assert.That(history[0].Header.UpdatedBy, Is.EqualTo("jdoe"));
        Assert.That(history[0].Header.ChangeNote, Is.Null);

        var conn = await _factory.CreateOpenConnection();
        var contents = (await conn.QueryAsync<string>("SELECT [Content] FROM [ConfigurationHeaderHistory] WHERE [HeaderId] = 'h1'")).ToList();
        Assert.That(contents.All(c => Newtonsoft.Json.Linq.JObject.Parse(c).Property("Version") == null), Is.True);
        Assert.That(contents.All(c => Newtonsoft.Json.Linq.JObject.Parse(c).Property("UpdatedBy") != null), Is.True);
    }

    [Test]
    public async Task GetHeaderHistoryEntry_ReturnsEntryOfHeader_NullForOtherHeaderOrUnknownId()
    {
        await _sut.InsertConfiguration(NewHeader("h1", "One", Section("c1", "h1", "{\"secret\":1}")), CancellationToken.None);
        await _sut.InsertConfiguration(NewHeader("h1", "One b"), CancellationToken.None);
        await _sut.InsertConfiguration(NewHeader("h2", "Two"), CancellationToken.None);
        await _sut.InsertConfiguration(NewHeader("h2", "Two b"), CancellationToken.None);
        var h1Entry = (await _sut.GetHeaderHistory("h1", 1, 10, CancellationToken.None)).Single();
        var h2Entry = (await _sut.GetHeaderHistory("h2", 1, 10, CancellationToken.None)).Single();

        var own = await _sut.GetHeaderHistoryEntry("h1", h1Entry.Id, CancellationToken.None);
        var other = await _sut.GetHeaderHistoryEntry("h1", h2Entry.Id, CancellationToken.None);
        var unknown = await _sut.GetHeaderHistoryEntry("h1", 9999, CancellationToken.None);

        Assert.That(own, Is.Not.Null);
        Assert.That(own!.Id, Is.EqualTo(h1Entry.Id));
        Assert.That(own.Header.Name, Is.EqualTo("One"));
        Assert.That(own.Header.Configurations.Single().Json, Is.EqualTo("{\"secret\":1}"));
        Assert.That(other, Is.Null);
        Assert.That(unknown, Is.Null);
    }

    [Test]
    public async Task GetHeaderHistoryEntry_DecryptsSections()
    {
        await _sut.InsertConfiguration(new ConfigurationHeader
        {
            Id = "h1", Name = "V1", IsJsonEncrypted = true,
            Configurations = new List<Configuration> { Section("c1", "h1", "{\"secret\":\"data\"}") }
        }, CancellationToken.None);
        await _sut.InsertConfiguration(NewHeader("h1", "V2"), CancellationToken.None);
        var id = (await _sut.GetHeaderHistory("h1", 1, 10, CancellationToken.None)).Single().Id;

        var entry = await _sut.GetHeaderHistoryEntry("h1", id, CancellationToken.None);

        Assert.That(entry!.Header.Configurations.Single().Json, Is.EqualTo("{\"secret\":\"data\"}"));
    }

    [Test]
    public async Task BeforeWrite_RunsUnderLockBeforeSnapshot_SeesPreSaveState()
    {
        await _sut.InsertConfiguration(NewHeader("h1", "Cfg", Section("c1", "h1", "{\"v\":1}")), CancellationToken.None);
        int? seenVersion = null;
        int? seenHistory = null;
        int? seenLocks = null;

        await _sut.InsertConfiguration(NewHeader("h1", "Cfg", Section("c1", "h1", "{\"v\":2}")), CancellationToken.None, new SaveOptions
        {
            Mode = SaveMode.ConditionalUpdate,
            ExpectedVersion = 1,
            BeforeWrite = async (conn, tx, ct) =>
            {
                seenLocks = _sut.WriteLockCount;
                seenVersion = await conn.ExecuteScalarAsync<int>(new CommandDefinition("SELECT [Version] FROM [ConfigurationHeaders] WHERE [Id] = 'h1'", transaction: tx, cancellationToken: ct));
                seenHistory = await conn.ExecuteScalarAsync<int>(new CommandDefinition("SELECT COUNT(*) FROM [ConfigurationHeaderHistory] WHERE [HeaderId] = 'h1'", transaction: tx, cancellationToken: ct));
            }
        });

        Assert.That(seenLocks, Is.EqualTo(2));
        Assert.That(seenVersion, Is.EqualTo(1));
        Assert.That(seenHistory, Is.EqualTo(0));
        Assert.That(await HistoryCount("h1"), Is.EqualTo(1));
    }

    [Test]
    public async Task BeforeWrite_Throws_RollsBackEverything()
    {
        await _sut.InsertConfiguration(NewHeader("h1", "Cfg", Section("c1", "h1", "{\"v\":1}")), CancellationToken.None);

        var ex = Assert.ThrowsAsync<ConfigurationSaveException>(() => _sut.InsertConfiguration(
            NewHeader("h1", "Cfg", Section("c1", "h1", "{\"v\":2}")), CancellationToken.None, new SaveOptions
            {
                Mode = SaveMode.ConditionalUpdate,
                ExpectedVersion = 1,
                BeforeWrite = (_, _, _) => throw new ConfigurationSaveException(ConfigurationSaveErrorKind.StampChanged)
            }));

        Assert.That(ex!.Kind, Is.EqualTo(ConfigurationSaveErrorKind.StampChanged));
        Assert.That(await HistoryCount("h1"), Is.EqualTo(0));
        Assert.That(await VersionOf("h1"), Is.EqualTo(1));
        Assert.That(await StoredJson("c1"), Is.EqualTo("{\"v\":1}"));
    }

    [Test]
    public async Task AfterWrite_SeesWrittenSections_AndThrowRollsBackEverything()
    {
        await _sut.InsertConfiguration(NewHeader("h1", "Cfg", Section("c1", "h1", "{\"v\":1}")), CancellationToken.None);
        string? seenJson = null;
        int? seenVersion = null;

        Assert.ThrowsAsync<InvalidOperationException>(() => _sut.InsertConfiguration(
            NewHeader("h1", "Cfg", Section("c1", "h1", "{\"v\":2}"), Section("c2", "h1", "{\"new\":1}")), CancellationToken.None, new SaveOptions
            {
                Mode = SaveMode.ConditionalUpdate,
                ExpectedVersion = 1,
                AfterWrite = async (conn, tx, ct) =>
                {
                    seenJson = await conn.ExecuteScalarAsync<string>(new CommandDefinition("SELECT [Json] FROM [Configurations] WHERE [Id] = 'c2'", transaction: tx, cancellationToken: ct));
                    seenVersion = await conn.ExecuteScalarAsync<int>(new CommandDefinition("SELECT [Version] FROM [ConfigurationHeaders] WHERE [Id] = 'h1'", transaction: tx, cancellationToken: ct));
                    throw new InvalidOperationException("audit failed");
                }
            }));

        Assert.That(seenJson, Is.EqualTo("{\"new\":1}"));
        Assert.That(seenVersion, Is.EqualTo(2));
        Assert.That(await VersionOf("h1"), Is.EqualTo(1));
        Assert.That(await HistoryCount("h1"), Is.EqualTo(0));
        Assert.That(await StoredJson("c1"), Is.EqualTo("{\"v\":1}"));
        Assert.That(await StoredJson("c2"), Is.Null);
    }

    [Test]
    public async Task ReadStamp_ReturnsLiveHeaderVersionsApplicationsEnvironmentFlagsAndSettings()
    {
        var conn = await _factory.CreateOpenConnection();
        await conn.ExecuteAsync("INSERT INTO [Applications] ([Id], [Name]) VALUES ('app2', 'B'), ('app1', 'A')");
        await conn.ExecuteAsync("INSERT INTO [Environments] ([Id], [Name], [AgentsMayWrite]) VALUES ('env2', 'prod', 0), ('env1', 'test', 1)");
        await conn.ExecuteAsync("INSERT INTO [Settings] ([Id], [EncryptAllJson]) VALUES (1, 1)");
        await _sut.InsertConfiguration(NewHeader("h2", "Two"), CancellationToken.None);
        await _sut.InsertConfiguration(NewHeader("h1", "One"), CancellationToken.None);
        await _sut.InsertConfiguration(NewHeader("h1", "One"), CancellationToken.None);
        await _sut.InsertConfiguration(NewHeader("h3", "Gone"), CancellationToken.None);
        _sut.DeleteConfiguration("h3", false);

        var stamp = await ReadStampInTransaction();

        Assert.That(stamp.Headers, Is.EqualTo(new[] { new HeaderVersion("h1", 2), new HeaderVersion("h2", 1) }));
        Assert.That(stamp.ApplicationIds, Is.EqualTo(new[] { "app1", "app2" }));
        Assert.That(stamp.Environments, Is.EqualTo(new[] { new EnvironmentFlag("env1", true), new EnvironmentFlag("env2", false) }));
        Assert.That(stamp.EncryptAllJson, Is.True);
    }

    [Test]
    public async Task ReadStamp_ChangesAfterAnySave()
    {
        await _sut.InsertConfiguration(NewHeader("h1", "One"), CancellationToken.None);
        var before = await ReadStampInTransaction();
        var same = await ReadStampInTransaction();

        await _sut.InsertConfiguration(NewHeader("h1", "One"), CancellationToken.None);
        var after = await ReadStampInTransaction();

        Assert.That(same, Is.EqualTo(before));
        Assert.That(after, Is.Not.EqualTo(before));
        Assert.That(after.ToCanonicalString(), Is.Not.EqualTo(before.ToCanonicalString()));
    }

    [Test]
    public async Task ReadStamp_OwnConnection_EqualsStampInTransaction()
    {
        var conn = await _factory.CreateOpenConnection();
        await conn.ExecuteAsync("INSERT INTO [Applications] ([Id], [Name]) VALUES ('app1', 'A')");
        await conn.ExecuteAsync("INSERT INTO [Environments] ([Id], [Name], [AgentsMayWrite]) VALUES ('env1', 'test', 1)");
        await _sut.InsertConfiguration(NewHeader("h1", "One"), CancellationToken.None);

        var own = await _sut.ReadStamp(CancellationToken.None);

        Assert.That(own, Is.EqualTo(await ReadStampInTransaction()));
        Assert.That(own.Headers, Is.EqualTo(new[] { new HeaderVersion("h1", 1) }));
    }

    [Test]
    public async Task GetLiveHeaderIds_ReturnsNonDeletedIds()
    {
        await _sut.InsertConfiguration(NewHeader("h1", "One"), CancellationToken.None);
        await _sut.InsertConfiguration(NewHeader("h2", "Two"), CancellationToken.None);
        _sut.DeleteConfiguration("h2", false);

        var ids = await _sut.GetLiveHeaderIds(CancellationToken.None);

        Assert.That(ids, Is.EquivalentTo(new[] { "h1" }));
    }

    private async Task<DatabaseStamp> ReadStampInTransaction()
    {
        var conn = await _factory.CreateOpenConnection();
        await using var tx = await conn.BeginTransactionAsync();
        var stamp = await _sut.ReadStamp(conn, tx, CancellationToken.None);
        await tx.CommitAsync();
        return stamp;
    }

    [Test]
    public void DatabaseStamp_EqualityIgnoresInputOrder()
    {
        var a = new DatabaseStamp(new[] { new HeaderVersion("b", 1), new HeaderVersion("a", 2) }, new[] { "y", "x" }, new[] { new EnvironmentFlag("e2", false), new EnvironmentFlag("e1", true) }, false);
        var b = new DatabaseStamp(new[] { new HeaderVersion("a", 2), new HeaderVersion("b", 1) }, new[] { "x", "y" }, new[] { new EnvironmentFlag("e1", true), new EnvironmentFlag("e2", false) }, false);
        var c = new DatabaseStamp(new[] { new HeaderVersion("a", 3), new HeaderVersion("b", 1) }, new[] { "x", "y" }, new[] { new EnvironmentFlag("e1", true), new EnvironmentFlag("e2", false) }, false);

        Assert.That(a, Is.EqualTo(b));
        Assert.That(a.GetHashCode(), Is.EqualTo(b.GetHashCode()));
        Assert.That(a.ToCanonicalString(), Is.EqualTo(b.ToCanonicalString()));
        Assert.That(a, Is.Not.EqualTo(c));
    }

    #endregion

    #region UpsertEnvironment / DeleteEnvironment

    [Test]
    public async Task UpsertEnvironment_InsertsNew()
    {
        var env = new Environment { Id = "e1", Name = "Staging" };

        await _sut.UpsertEnvironment(env, CancellationToken.None);

        var conn = await _factory.CreateOpenConnection();
        var name = await conn.ExecuteScalarAsync<string>("SELECT [Name] FROM [Environments] WHERE [Id] = 'e1'");
        Assert.AreEqual("Staging", name);
    }

    [Test]
    public async Task UpsertEnvironment_UpdatesExisting()
    {
        var conn = await _factory.CreateOpenConnection();
        await conn.ExecuteAsync("INSERT INTO [Environments] ([Id], [Name]) VALUES ('e1', 'OldName')");

        await _sut.UpsertEnvironment(new Environment { Id = "e1", Name = "NewName" }, CancellationToken.None);

        var name = await conn.ExecuteScalarAsync<string>("SELECT [Name] FROM [Environments] WHERE [Id] = 'e1'");
        Assert.AreEqual("NewName", name);
    }

    [Test]
    public async Task DeleteEnvironment_RemovesEnvironmentAndJoinRows()
    {
        var conn = await _factory.CreateOpenConnection();
        await conn.ExecuteAsync("INSERT INTO [Environments] ([Id], [Name]) VALUES ('e1', 'Dev')");
        await conn.ExecuteAsync("INSERT INTO [ConfigurationEnvironments] ([ConfigurationId], [EnvironmentId]) VALUES ('c1', 'e1')");
        await conn.ExecuteAsync("INSERT INTO [SecretEnvironments] ([SecretId], [EnvironmentId]) VALUES ('s1', 'e1')");

        await _sut.DeleteEnvironment("e1", CancellationToken.None);

        Assert.AreEqual(0, await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM [Environments] WHERE [Id] = 'e1'"));
        Assert.AreEqual(0, await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM [ConfigurationEnvironments] WHERE [EnvironmentId] = 'e1'"));
        Assert.AreEqual(0, await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM [SecretEnvironments] WHERE [EnvironmentId] = 'e1'"));
    }

    [Test]
    public async Task UpsertEnvironment_TakesWriteLock()
    {
        await _sut.UpsertEnvironment(new Environment { Id = "e1", Name = "Staging" }, CancellationToken.None);
        await _sut.UpsertEnvironment(new Environment { Id = "e1", Name = "Renamed" }, CancellationToken.None);

        Assert.That(_sut.WriteLockCount, Is.EqualTo(2));
    }

    [Test]
    public async Task UpsertEnvironment_ChangedName_KeepsAgentsMayWrite()
    {
        var conn = await _factory.CreateOpenConnection();
        await conn.ExecuteAsync("INSERT INTO [Environments] ([Id], [Name], [AgentsMayWrite]) VALUES ('e1', 'OldName', 1)");

        await _sut.UpsertEnvironment(new Environment { Id = "e1", Name = "NewName", AgentsMayWrite = false }, CancellationToken.None);

        Assert.AreEqual("NewName", await conn.ExecuteScalarAsync<string>("SELECT [Name] FROM [Environments] WHERE [Id] = 'e1'"));
        Assert.That(await AgentsMayWriteOf("e1"), Is.True);
    }

    [Test]
    public async Task UpsertEnvironment_New_IgnoresAgentsMayWrite()
    {
        await _sut.UpsertEnvironment(new Environment { Id = "e1", Name = "New", AgentsMayWrite = true }, CancellationToken.None);

        Assert.That(await AgentsMayWriteOf("e1"), Is.False);
    }

    [Test]
    public async Task DeleteEnvironment_TakesWriteLock()
    {
        var conn = await _factory.CreateOpenConnection();
        await conn.ExecuteAsync("INSERT INTO [Environments] ([Id], [Name]) VALUES ('e1', 'Dev')");

        await _sut.DeleteEnvironment("e1", CancellationToken.None);

        Assert.That(_sut.WriteLockCount, Is.EqualTo(1));
    }

    [Test]
    public async Task DeleteEnvironment_FailureInLastStatement_LeavesJunctionRowsInPlace()
    {
        var conn = await _factory.CreateOpenConnection();
        await conn.ExecuteAsync("INSERT INTO [Environments] ([Id], [Name]) VALUES ('e1', 'Dev')");
        await conn.ExecuteAsync("INSERT INTO [ConfigurationEnvironments] ([ConfigurationId], [EnvironmentId]) VALUES ('c1', 'e1')");
        await conn.ExecuteAsync("INSERT INTO [SecretEnvironments] ([SecretId], [EnvironmentId]) VALUES ('s1', 'e1')");
        await conn.ExecuteAsync("CREATE TRIGGER [FailEnvironmentDelete] BEFORE DELETE ON [Environments] BEGIN SELECT RAISE(ABORT, 'delete refused'); END");

        Assert.CatchAsync(() => _sut.DeleteEnvironment("e1", CancellationToken.None));

        Assert.AreEqual(1, await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM [Environments] WHERE [Id] = 'e1'"));
        Assert.AreEqual(1, await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM [ConfigurationEnvironments] WHERE [EnvironmentId] = 'e1'"));
        Assert.AreEqual(1, await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM [SecretEnvironments] WHERE [EnvironmentId] = 'e1'"));
    }

    /// <summary>h1 (live) and h3 (deleted) have a section in the scope, h2 (live) has one in another scope only.</summary>
    private async Task SeedHeadersWithScopedSections(string junctionTable, string scopeColumn, string scopeId, string otherScopeId)
    {
        var conn = await _factory.CreateOpenConnection();
        await conn.ExecuteAsync("INSERT INTO [ConfigurationHeaders] ([Id], [Name], [CreatedUtc], [UpdateUtc], [Deleted], [Version]) VALUES ('h1', 'A', datetime('now'), datetime('now'), 0, 3)");
        await conn.ExecuteAsync("INSERT INTO [ConfigurationHeaders] ([Id], [Name], [CreatedUtc], [UpdateUtc], [Deleted], [Version]) VALUES ('h2', 'B', datetime('now'), datetime('now'), 0, 5)");
        await conn.ExecuteAsync("INSERT INTO [ConfigurationHeaders] ([Id], [Name], [CreatedUtc], [UpdateUtc], [Deleted], [Version]) VALUES ('h3', 'C', datetime('now'), datetime('now'), 1, 7)");
        foreach (var (section, header, scope) in new[] { ("c1", "h1", scopeId), ("c1b", "h1", scopeId), ("c2", "h2", otherScopeId), ("c3", "h3", scopeId) })
        {
            await conn.ExecuteAsync("INSERT INTO [Configurations] ([Id], [HeaderId], [Json], [CreatedUtc]) VALUES (@section, @header, '{}', datetime('now'))", new { section, header });
            await conn.ExecuteAsync($"INSERT INTO [{junctionTable}] ([ConfigurationId], [{scopeColumn}]) VALUES (@section, @scope)", new { section, scope });
        }
    }

    [Test]
    public async Task DeleteEnvironment_AdvancesVersionOfLiveHeadersWithASectionInIt_StampDiffersAfterRecreate()
    {
        var conn = await _factory.CreateOpenConnection();
        await conn.ExecuteAsync("INSERT INTO [Environments] ([Id], [Name], [AgentsMayWrite]) VALUES ('e1', 'Dev', 1)");
        await conn.ExecuteAsync("INSERT INTO [Environments] ([Id], [Name]) VALUES ('e2', 'Prod')");
        await SeedHeadersWithScopedSections("ConfigurationEnvironments", "EnvironmentId", "e1", "e2");
        var before = await _sut.ReadStamp(CancellationToken.None);

        await _sut.DeleteEnvironment("e1", CancellationToken.None);
        await conn.ExecuteAsync("INSERT INTO [Environments] ([Id], [Name], [AgentsMayWrite]) VALUES ('e1', 'Dev', 1)");

        Assert.AreEqual(4, await VersionOf("h1"), "once per header, not per section");
        Assert.AreEqual(5, await VersionOf("h2"));
        Assert.AreEqual(7, await VersionOf("h3"));
        Assert.That(await _sut.ReadStamp(CancellationToken.None), Is.Not.EqualTo(before));
    }

    [Test]
    public async Task DeleteEnvironment_Failure_VersionsUnchanged()
    {
        var conn = await _factory.CreateOpenConnection();
        await conn.ExecuteAsync("INSERT INTO [Environments] ([Id], [Name]) VALUES ('e1', 'Dev')");
        await SeedHeadersWithScopedSections("ConfigurationEnvironments", "EnvironmentId", "e1", "e2");
        await conn.ExecuteAsync("CREATE TRIGGER [FailEnvironmentDelete] BEFORE DELETE ON [Environments] BEGIN SELECT RAISE(ABORT, 'delete refused'); END");

        Assert.CatchAsync(() => _sut.DeleteEnvironment("e1", CancellationToken.None));

        Assert.AreEqual(3, await VersionOf("h1"));
    }

    #endregion

    #region Environment color group

    [Test]
    public async Task EnvironmentColorGroup_DefaultsToNone_AndARenameKeepsIt()
    {
        await _sut.UpsertEnvironment(new Environment { Id = "e1", Name = "Dev" }, CancellationToken.None);
        await _sut.UpsertEnvironment(new Environment { Id = "e2", Name = "Prod" }, CancellationToken.None);
        await _sut.SetEnvironmentColorGroup("e2", "Production", (_, _, _) => Task.CompletedTask, CancellationToken.None);

        await _sut.UpsertEnvironment(new Environment { Id = "e2", Name = "Live" }, CancellationToken.None);

        var groups = await _sut.GetEnvironmentColorGroups(CancellationToken.None);
        CollectionAssert.AreEquivalent(new Dictionary<string, string> { ["e1"] = "None", ["e2"] = "Production" }, groups);
    }

    [Test]
    public async Task SetEnvironmentColorGroup_WithRealAuditHandler_UnderLock_GroupAndAuditRowCommitTogether()
    {
        var conn = await _factory.CreateOpenConnection();
        await conn.ExecuteAsync("INSERT INTO [Environments] ([Id], [Name]) VALUES ('e1', 'Dev')");
        var audit = new AuditLogHandler(_factory);

        var found = await _sut.SetEnvironmentColorGroup("e1", "Development",
            (c, tx, _) => audit.AuditLogInTransaction(c, tx, "Environment", "e1", "10.0.0.1", "user1", null, "ColorGroupChanged", "Development"),
            CancellationToken.None);

        Assert.That(found, Is.True);
        Assert.That(_sut.WriteLockCount, Is.EqualTo(1));
        Assert.AreEqual("Development", (await _sut.GetEnvironmentColorGroups(CancellationToken.None))["e1"]);
        var row = await conn.QuerySingleAsync("SELECT * FROM [AuditLog]");
        Assert.AreEqual("ColorGroupChanged", (string)row.Action);
        Assert.AreEqual("Development", (string)row.Content);
    }

    [Test]
    public async Task SetEnvironmentColorGroup_UnknownId_ReturnsFalse_NoAudit()
    {
        var audited = false;

        var found = await _sut.SetEnvironmentColorGroup("nope", "Test", (_, _, _) => { audited = true; return Task.CompletedTask; }, CancellationToken.None);

        Assert.That(found, Is.False);
        Assert.That(audited, Is.False);
    }

    [Test]
    public async Task SetEnvironmentColorGroup_AuditThrows_GroupUnchanged()
    {
        await _sut.UpsertEnvironment(new Environment { Id = "e1", Name = "Dev" }, CancellationToken.None);

        Assert.ThrowsAsync<InvalidOperationException>(() => _sut.SetEnvironmentColorGroup("e1", "Test", (_, _, _) => throw new InvalidOperationException("audit failed"), CancellationToken.None));

        Assert.AreEqual("None", (await _sut.GetEnvironmentColorGroups(CancellationToken.None))["e1"]);
    }

    [Test]
    public async Task SetEnvironmentColorGroup_DoesNotChangeTheDatabaseStamp()
    {
        await _sut.UpsertEnvironment(new Environment { Id = "e1", Name = "Dev" }, CancellationToken.None);
        var before = await _sut.ReadStamp(CancellationToken.None);

        await _sut.SetEnvironmentColorGroup("e1", "Test", (_, _, _) => Task.CompletedTask, CancellationToken.None);

        Assert.That(await _sut.ReadStamp(CancellationToken.None), Is.EqualTo(before));
    }

    #endregion

    #region SetAgentsMayWrite

    private async Task<bool> AgentsMayWriteOf(string environmentId)
    {
        var conn = await _factory.CreateOpenConnection();
        return await conn.ExecuteScalarAsync<bool>("SELECT [AgentsMayWrite] FROM [Environments] WHERE [Id] = @environmentId", new { environmentId });
    }

    [Test]
    public async Task SetAgentsMayWrite_SetsFlag_RunsAuditOnSameTransaction_UnderLock()
    {
        var conn = await _factory.CreateOpenConnection();
        await conn.ExecuteAsync("INSERT INTO [Environments] ([Id], [Name]) VALUES ('e1', 'Dev')");
        bool? seenFlag = null;
        var seenLocks = -1;

        var found = await _sut.SetAgentsMayWrite("e1", true, async (c, tx, ct) =>
        {
            seenLocks = _sut.WriteLockCount;
            seenFlag = await c.ExecuteScalarAsync<bool>(new CommandDefinition("SELECT [AgentsMayWrite] FROM [Environments] WHERE [Id] = 'e1'", transaction: tx, cancellationToken: ct));
        }, CancellationToken.None);

        Assert.That(found, Is.True);
        Assert.That(seenLocks, Is.EqualTo(1));
        Assert.That(seenFlag, Is.True);
        Assert.That(await AgentsMayWriteOf("e1"), Is.True);

        await _sut.SetAgentsMayWrite("e1", false, (_, _, _) => Task.CompletedTask, CancellationToken.None);
        Assert.That(await AgentsMayWriteOf("e1"), Is.False);
    }

    [Test]
    public async Task SetAgentsMayWrite_UnknownId_ReturnsFalse_NoAudit()
    {
        var audited = false;

        var found = await _sut.SetAgentsMayWrite("nope", true, (_, _, _) => { audited = true; return Task.CompletedTask; }, CancellationToken.None);

        Assert.That(found, Is.False);
        Assert.That(audited, Is.False);
    }

    [Test]
    public async Task SetAgentsMayWrite_AuditThrows_FlagUnchanged()
    {
        var conn = await _factory.CreateOpenConnection();
        await conn.ExecuteAsync("INSERT INTO [Environments] ([Id], [Name]) VALUES ('e1', 'Dev')");

        Assert.ThrowsAsync<InvalidOperationException>(() => _sut.SetAgentsMayWrite("e1", true, (_, _, _) => throw new InvalidOperationException("audit failed"), CancellationToken.None));

        Assert.That(await AgentsMayWriteOf("e1"), Is.False);
    }

    [Test]
    public async Task SetAgentsMayWrite_WithRealAuditHandler_FlagAndAuditRowCommitTogether()
    {
        var conn = await _factory.CreateOpenConnection();
        await conn.ExecuteAsync("INSERT INTO [Environments] ([Id], [Name]) VALUES ('e1', 'Dev')");
        var audit = new AuditLogHandler(_factory);

        await _sut.SetAgentsMayWrite("e1", true,
            (c, tx, ct) => audit.AuditLogInTransaction(c, tx, "Environment", "e1", "10.0.0.1", "admin1", null, "AgentsMayWriteChanged", "on"),
            CancellationToken.None);

        Assert.That(await AgentsMayWriteOf("e1"), Is.True);
        var row = await conn.QuerySingleAsync("SELECT * FROM [AuditLog]");
        Assert.AreEqual("Environment", (string)row.EntityType);
        Assert.AreEqual("AgentsMayWriteChanged", (string)row.Action);
        Assert.AreEqual("on", (string)row.Content);
    }

    #endregion

    #region UpsertApplication / DeleteApplication

    [Test]
    public async Task UpsertApplication_InsertsNew()
    {
        var app = new Application { Id = "a1", Name = "MyApp" };

        await _sut.UpsertApplication(app, CancellationToken.None);

        var conn = await _factory.CreateOpenConnection();
        var name = await conn.ExecuteScalarAsync<string>("SELECT [Name] FROM [Applications] WHERE [Id] = 'a1'");
        Assert.AreEqual("MyApp", name);
    }

    [Test]
    public async Task UpsertApplication_UpdatesExisting()
    {
        var conn = await _factory.CreateOpenConnection();
        await conn.ExecuteAsync("INSERT INTO [Applications] ([Id], [Name]) VALUES ('a1', 'OldName')");

        await _sut.UpsertApplication(new Application { Id = "a1", Name = "NewName" }, CancellationToken.None);

        var name = await conn.ExecuteScalarAsync<string>("SELECT [Name] FROM [Applications] WHERE [Id] = 'a1'");
        Assert.AreEqual("NewName", name);
    }

    [Test]
    public async Task DeleteApplication_RemovesApplicationAndJoinRows()
    {
        var conn = await _factory.CreateOpenConnection();
        await conn.ExecuteAsync("INSERT INTO [Applications] ([Id], [Name]) VALUES ('a1', 'MyApp')");
        await conn.ExecuteAsync("INSERT INTO [ConfigurationApplications] ([ConfigurationId], [ApplicationId]) VALUES ('c1', 'a1')");
        await conn.ExecuteAsync("INSERT INTO [SecretApplications] ([SecretId], [ApplicationId]) VALUES ('s1', 'a1')");

        await _sut.DeleteApplication("a1", CancellationToken.None);

        Assert.AreEqual(0, await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM [Applications] WHERE [Id] = 'a1'"));
        Assert.AreEqual(0, await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM [ConfigurationApplications] WHERE [ApplicationId] = 'a1'"));
        Assert.AreEqual(0, await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM [SecretApplications] WHERE [ApplicationId] = 'a1'"));
    }

    [Test]
    public async Task UpsertApplication_TakesWriteLock()
    {
        await _sut.UpsertApplication(new Application { Id = "a1", Name = "MyApp" }, CancellationToken.None);
        await _sut.UpsertApplication(new Application { Id = "a1", Name = "Renamed" }, CancellationToken.None);

        Assert.That(_sut.WriteLockCount, Is.EqualTo(2));
    }

    [Test]
    public async Task DeleteApplication_TakesWriteLock()
    {
        var conn = await _factory.CreateOpenConnection();
        await conn.ExecuteAsync("INSERT INTO [Applications] ([Id], [Name]) VALUES ('a1', 'MyApp')");

        await _sut.DeleteApplication("a1", CancellationToken.None);

        Assert.That(_sut.WriteLockCount, Is.EqualTo(1));
    }

    [Test]
    public async Task DeleteApplication_FailureInLastStatement_LeavesJunctionRowsInPlace()
    {
        var conn = await _factory.CreateOpenConnection();
        await conn.ExecuteAsync("INSERT INTO [Applications] ([Id], [Name]) VALUES ('a1', 'MyApp')");
        await conn.ExecuteAsync("INSERT INTO [ConfigurationApplications] ([ConfigurationId], [ApplicationId]) VALUES ('c1', 'a1')");
        await conn.ExecuteAsync("INSERT INTO [SecretApplications] ([SecretId], [ApplicationId]) VALUES ('s1', 'a1')");
        await conn.ExecuteAsync("CREATE TRIGGER [FailApplicationDelete] BEFORE DELETE ON [Applications] BEGIN SELECT RAISE(ABORT, 'delete refused'); END");

        Assert.CatchAsync(() => _sut.DeleteApplication("a1", CancellationToken.None));

        Assert.AreEqual(1, await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM [Applications] WHERE [Id] = 'a1'"));
        Assert.AreEqual(1, await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM [ConfigurationApplications] WHERE [ApplicationId] = 'a1'"));
        Assert.AreEqual(1, await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM [SecretApplications] WHERE [ApplicationId] = 'a1'"));
    }

    [Test]
    public async Task DeleteApplication_AdvancesVersionOfLiveHeadersWithASectionInIt_StampDiffersAfterRecreate()
    {
        var conn = await _factory.CreateOpenConnection();
        await conn.ExecuteAsync("INSERT INTO [Applications] ([Id], [Name]) VALUES ('a1', 'MyApp')");
        await conn.ExecuteAsync("INSERT INTO [Applications] ([Id], [Name]) VALUES ('a2', 'Other')");
        await SeedHeadersWithScopedSections("ConfigurationApplications", "ApplicationId", "a1", "a2");
        var before = await _sut.ReadStamp(CancellationToken.None);

        await _sut.DeleteApplication("a1", CancellationToken.None);
        await conn.ExecuteAsync("INSERT INTO [Applications] ([Id], [Name]) VALUES ('a1', 'MyApp')");

        Assert.AreEqual(4, await VersionOf("h1"));
        Assert.AreEqual(5, await VersionOf("h2"));
        Assert.AreEqual(7, await VersionOf("h3"));
        Assert.That(await _sut.ReadStamp(CancellationToken.None), Is.Not.EqualTo(before));
    }

    [Test]
    public async Task DeleteApplication_Failure_VersionsUnchanged()
    {
        var conn = await _factory.CreateOpenConnection();
        await conn.ExecuteAsync("INSERT INTO [Applications] ([Id], [Name]) VALUES ('a1', 'MyApp')");
        await SeedHeadersWithScopedSections("ConfigurationApplications", "ApplicationId", "a1", "a2");
        await conn.ExecuteAsync("CREATE TRIGGER [FailApplicationDelete] BEFORE DELETE ON [Applications] BEGIN SELECT RAISE(ABORT, 'delete refused'); END");

        Assert.CatchAsync(() => _sut.DeleteApplication("a1", CancellationToken.None));

        Assert.AreEqual(3, await VersionOf("h1"));
    }

    #endregion

    #region GetApiKeys / SaveApiKeys

    [Test]
    public async Task GetApiKeys_ReturnsAllKeys()
    {
        var conn = await _factory.CreateOpenConnection();
        await conn.ExecuteAsync("INSERT INTO [ApiKeys] ([Name], [Key]) VALUES ('Prod', 'key1')");
        await conn.ExecuteAsync("INSERT INTO [ApiKeys] ([Name], [Key]) VALUES ('Dev', 'key2')");

        var result = await _sut.GetApiKeys(CancellationToken.None);

        Assert.AreEqual(2, result.Keys.Count);
    }

    [Test]
    public async Task SaveApiKeys_ReplacesAllKeys()
    {
        var conn = await _factory.CreateOpenConnection();
        await conn.ExecuteAsync("INSERT INTO [ApiKeys] ([Name], [Key]) VALUES ('Old', 'old-key')");

        var apiKeys = new ApiKeys
        {
            Keys = new List<ApiKeyEntry>
            {
                new() { Name = "New1", Key = "new-key-1" },
                new() { Name = "New2", Key = "new-key-2" }
            }
        };

        await _sut.SaveApiKeys(apiKeys, CancellationToken.None);

        var count = await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM [ApiKeys]");
        Assert.AreEqual(2, count);

        var keys = (await conn.QueryAsync<string>("SELECT [Key] FROM [ApiKeys]")).ToList();
        Assert.IsFalse(keys.Contains("new-key-1"), "Keys should be stored encrypted, not as plaintext");
        Assert.IsFalse(keys.Contains("new-key-2"), "Keys should be stored encrypted, not as plaintext");
        Assert.IsFalse(keys.Contains("old-key"));

        // Verify round-trip: reading back should decrypt to original values
        var result = await _sut.GetApiKeys(CancellationToken.None);
        Assert.AreEqual(2, result.Keys.Count);
        Assert.IsTrue(result.Keys.Any(k => k.Key == "new-key-1"));
        Assert.IsTrue(result.Keys.Any(k => k.Key == "new-key-2"));
    }

    #endregion

    #region GetSettings / SaveSettings

    [Test]
    public async Task GetSettings_NoRow_ReturnsDefault()
    {
        var result = await _sut.GetSettings(CancellationToken.None);

        Assert.IsNotNull(result);
        Assert.IsFalse(result.EncryptAllJson);
    }

    [Test]
    public async Task GetSettings_ExistingRow_ReturnsSettings()
    {
        var conn = await _factory.CreateOpenConnection();
        await conn.ExecuteAsync("INSERT INTO [Settings] ([Id], [EncryptAllJson]) VALUES (1, 1)");

        var result = await _sut.GetSettings(CancellationToken.None);

        Assert.IsTrue(result.EncryptAllJson);
    }

    [Test]
    public async Task SaveSettings_InsertsNewRow()
    {
        await _sut.SaveSettings(new Settings { EncryptAllJson = true }, CancellationToken.None);

        var conn = await _factory.CreateOpenConnection();
        var val = await conn.ExecuteScalarAsync<int>("SELECT [EncryptAllJson] FROM [Settings] WHERE [Id] = 1");
        Assert.AreEqual(1, val);
    }

    [Test]
    public async Task SaveSettings_UpdatesExistingRow()
    {
        var conn = await _factory.CreateOpenConnection();
        await conn.ExecuteAsync("INSERT INTO [Settings] ([Id], [EncryptAllJson]) VALUES (1, 0)");

        await _sut.SaveSettings(new Settings { EncryptAllJson = true }, CancellationToken.None);

        var val = await conn.ExecuteScalarAsync<int>("SELECT [EncryptAllJson] FROM [Settings] WHERE [Id] = 1");
        Assert.AreEqual(1, val);
    }

    [Test]
    public async Task SaveSettings_TakesWriteLock()
    {
        await _sut.SaveSettings(new Settings { EncryptAllJson = true }, CancellationToken.None);
        await _sut.SaveSettings(new Settings { EncryptAllJson = false }, CancellationToken.None);

        Assert.That(_sut.WriteLockCount, Is.EqualTo(2));
        Assert.That((await _sut.GetSettings(CancellationToken.None)).EncryptAllJson, Is.False);
    }

    #endregion

    #region InsertSecret / DeleteSecret

    [Test]
    public async Task InsertSecret_InsertsHeaderAndSecrets()
    {
        var header = new SecretHeader
        {
            Id = "sh1",
            Name = "MySecret",
            CreatedUtc = DateTime.UtcNow,
            UpdateUtc = DateTime.UtcNow,
            Secrets = new List<Secret>
            {
                new() { Id = "s1", HeaderId = "sh1", Value = "secretvalue", Applications = new List<string> { "app1" }, Environments = new List<string> { "env1" } }
            }
        };

        await _sut.InsertSecret(header, CancellationToken.None);

        var conn = await _factory.CreateOpenConnection();
        var dbHeader = await conn.QueryFirstAsync("SELECT * FROM [SecretHeaders] WHERE [Id] = 'sh1'");
        Assert.AreEqual("MySecret", (string)dbHeader.Name);

        Assert.AreEqual(1, await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM [Secrets] WHERE [HeaderId] = 'sh1'"));
        Assert.AreEqual(1, await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM [SecretApplications] WHERE [SecretId] = 's1'"));
        Assert.AreEqual(1, await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM [SecretEnvironments] WHERE [SecretId] = 's1'"));
    }

    [Test]
    public async Task InsertSecret_EncryptsSecretValues()
    {
        var header = new SecretHeader
        {
            Id = "sh1",
            Name = "MySecret",
            CreatedUtc = DateTime.UtcNow,
            UpdateUtc = DateTime.UtcNow,
            Secrets = new List<Secret>
            {
                new() { Id = "s1", HeaderId = "sh1", Value = "plaintext" }
            }
        };

        await _sut.InsertSecret(header, CancellationToken.None);

        var conn = await _factory.CreateOpenConnection();
        var storedValue = await conn.ExecuteScalarAsync<string>("SELECT [Value] FROM [Secrets] WHERE [Id] = 's1'");
        Assert.AreNotEqual("plaintext", storedValue);
    }

    [Test]
    public async Task InsertSecret_SetsCreatedUtcOnSecrets()
    {
        var createdUtc = new DateTime(2025, 6, 1, 12, 0, 0, DateTimeKind.Utc);
        var header = new SecretHeader
        {
            Id = "sh1",
            Name = "Test",
            CreatedUtc = createdUtc,
            UpdateUtc = DateTime.UtcNow,
            Secrets = new List<Secret>
            {
                new() { Id = "s1", HeaderId = "sh1", Value = "val" }
            }
        };

        await _sut.InsertSecret(header, CancellationToken.None);

        Assert.AreEqual(createdUtc, header.Secrets[0].CreatedUtc);
    }

    [Test]
    public async Task DeleteSecret_RemovesAllRelatedRows()
    {
        var conn = await _factory.CreateOpenConnection();
        await conn.ExecuteAsync("INSERT INTO [SecretHeaders] ([Id], [Name], [CreatedUtc], [UpdateUtc]) VALUES ('sh1', 'Test', datetime('now'), datetime('now'))");
        await conn.ExecuteAsync("INSERT INTO [Secrets] ([Id], [HeaderId], [Value], [CreatedUtc]) VALUES ('s1', 'sh1', 'val', datetime('now'))");
        await conn.ExecuteAsync("INSERT INTO [SecretApplications] ([SecretId], [ApplicationId]) VALUES ('s1', 'app1')");
        await conn.ExecuteAsync("INSERT INTO [SecretEnvironments] ([SecretId], [EnvironmentId]) VALUES ('s1', 'env1')");

        await _sut.DeleteSecret("sh1", CancellationToken.None);

        Assert.AreEqual(0, await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM [SecretHeaders] WHERE [Id] = 'sh1'"));
        Assert.AreEqual(0, await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM [Secrets] WHERE [HeaderId] = 'sh1'"));
        Assert.AreEqual(0, await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM [SecretApplications] WHERE [SecretId] = 's1'"));
        Assert.AreEqual(0, await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM [SecretEnvironments] WHERE [SecretId] = 's1'"));
    }

    #endregion

    #region GetAllSecretHeaders / GetSecret

    private async Task InsertSecretHeader(string id, string stored)
    {
        var conn = await _factory.CreateOpenConnection();
        await conn.ExecuteAsync("INSERT INTO [SecretHeaders] ([Id], [Name]) VALUES (@id, @name)", new { id, name = "NameOf" + id });
        await conn.ExecuteAsync("INSERT INTO [Secrets] ([Id], [HeaderId], [Value]) VALUES (@secretId, @id, @stored)", new { secretId = "s-" + id, id, stored });
    }

    [Test]
    public async Task GetAllSecretHeaders_ContentCannotBeDecrypted_SkipsTheHeaderAndLogsItsId()
    {
        await InsertSecretHeader("good", EncryptionHandler.Encrypt("{}", EncryptionKey));
        await InsertSecretHeader("bad", Undecryptable);

        var result = await _sut.GetAllSecretHeaders(CancellationToken.None);

        Assert.That(result.Select(h => h.Id), Is.EqualTo(new[] { "good" }));
        AssertOneSkipWarning("Secret header bad cannot be decrypted and is not in the list");
    }

    [Test]
    public async Task GetAllSecretHeaders_DatabaseErrorInOneHeader_GoesUp()
    {
        await InsertSecretHeader("h1", EncryptionHandler.Encrypt("{}", EncryptionKey));
        var conn = await _factory.CreateOpenConnection();
        await conn.ExecuteAsync("DROP TABLE [SecretApplications]");

        Assert.ThrowsAsync<SqliteException>(() => _sut.GetAllSecretHeaders(CancellationToken.None));
        Assert.That(_logger.Entries, Is.Empty);
    }

    [Test]
    public async Task GetAllSecretHeaders_CancelDuringTheReads_GoesUp()
    {
        await InsertSecretHeader("h1", EncryptionHandler.Encrypt("{}", EncryptionKey));
        using var request = new CancellationTokenSource();
        await CancelWhenRead("SecretApplications", "SELECT [Id] AS [SecretId], cancel_request() AS [ApplicationId] FROM [Secrets]", request);

        Assert.CatchAsync<OperationCanceledException>(() => _sut.GetAllSecretHeaders(request.Token));
        Assert.That(request.IsCancellationRequested, Is.True, "the cancel must come during the reads");
        Assert.That(_logger.Entries, Is.Empty);
    }

    [Test]
    public async Task GetAllSecretHeaders_ReturnsNonDeleted()
    {
        var conn = await _factory.CreateOpenConnection();
        await conn.ExecuteAsync("INSERT INTO [SecretHeaders] ([Id], [Name], [CreatedUtc], [UpdateUtc], [Deleted]) VALUES ('sh1', 'Secret1', datetime('now'), datetime('now'), 0)");
        await conn.ExecuteAsync("INSERT INTO [SecretHeaders] ([Id], [Name], [CreatedUtc], [UpdateUtc], [Deleted]) VALUES ('sh2', 'Deleted', datetime('now'), datetime('now'), 1)");

        var result = await _sut.GetAllSecretHeaders(CancellationToken.None);

        Assert.AreEqual(1, result.Count);
        Assert.AreEqual("Secret1", result[0].Name);
    }

    [Test]
    public async Task GetSecret_ById_ReturnsHeaderWithDecryptedSecrets()
    {
        var encrypted = EncryptionHandler.Encrypt("mysecret", EncryptionKey);

        var conn = await _factory.CreateOpenConnection();
        await conn.ExecuteAsync("INSERT INTO [SecretHeaders] ([Id], [Name], [CreatedUtc], [UpdateUtc]) VALUES ('sh1', 'MySecret', datetime('now'), datetime('now'))");
        await conn.ExecuteAsync("INSERT INTO [Secrets] ([Id], [HeaderId], [Value], [CreatedUtc]) VALUES ('s1', 'sh1', @Value, datetime('now'))", new { Value = encrypted });
        await conn.ExecuteAsync("INSERT INTO [SecretApplications] ([SecretId], [ApplicationId]) VALUES ('s1', 'app1')");
        await conn.ExecuteAsync("INSERT INTO [SecretEnvironments] ([SecretId], [EnvironmentId]) VALUES ('s1', 'env1')");

        var result = await _sut.GetSecret("sh1", CancellationToken.None);

        Assert.AreEqual("sh1", result.Id);
        Assert.AreEqual("MySecret", result.Name);
        Assert.AreEqual(1, result.Secrets.Count);
        Assert.AreEqual("mysecret", result.Secrets[0].Value);
        Assert.Contains("app1", result.Secrets[0].Applications);
        Assert.Contains("env1", result.Secrets[0].Environments);
    }

    [Test]
    public void GetSecret_ById_NotFound_ThrowsKeyNotFoundException()
    {
        Assert.ThrowsAsync<KeyNotFoundException>(() => _sut.GetSecret("nonexistent", CancellationToken.None));
    }

    #endregion

    #region Delegation tests

    [Test]
    public async Task GetApplications_DelegatesToApplicationDataAccess()
    {
        var apps = new List<Application> { new() { Id = "a1", Name = "App1" } };
        _applicationDataAccess.GetApplications(Arg.Any<CancellationToken>()).Returns(apps);

        var result = await _sut.GetApplications(CancellationToken.None);

        Assert.AreEqual(1, result.Count);
    }

    [Test]
    public async Task GetApplication_DelegatesToApplicationDataAccess()
    {
        _applicationDataAccess.GetApplication("a1", Arg.Any<CancellationToken>()).Returns(new Application { Id = "a1" });

        var result = await _sut.GetApplication("a1", CancellationToken.None);

        Assert.AreEqual("a1", result.Id);
    }

    [Test]
    public async Task GetEnvironments_DelegatesToEnvironmentDataAccess()
    {
        _environmentDataAccess.GetEnvironments(Arg.Any<CancellationToken>()).Returns(new List<Environment> { new() { Id = "e1" } });

        var result = await _sut.GetEnvironments(CancellationToken.None);

        Assert.AreEqual(1, result.Count);
    }

    [Test]
    public async Task GetEnvironment_DelegatesToEnvironmentDataAccess()
    {
        _environmentDataAccess.GetEnvironment("e1", Arg.Any<CancellationToken>()).Returns(new Environment { Id = "e1" });

        var result = await _sut.GetEnvironment("e1", CancellationToken.None);

        Assert.AreEqual("e1", result.Id);
    }

    #endregion
}
