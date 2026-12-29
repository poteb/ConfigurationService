using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Newtonsoft.Json;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using NUnit.Framework;
using pote.Config.DataProvider.File;
using pote.Config.DataProvider.Interfaces;
using pote.Config.DbModel;
using pote.Config.Encryption;
using pote.Config.Shared;
using Environment = pote.Config.DbModel.Environment;

namespace pote.Config.UnitTests;

[TestFixture]
public class FileAdminDataProviderTests
{
    private const string EncryptionKey = "detteErEnVildtGodEncryptionKey11";

    /// <summary>32 bytes of base64 that the key of the tests cannot decrypt.</summary>
    private static readonly string Undecryptable = Convert.ToBase64String(new byte[32]);

    private IFileHandler _fileHandler = null!;
    private IApplicationDataAccess _applicationDataAccess = null!;
    private IEnvironmentDataAccess _environmentDataAccess = null!;
    private ISecretDataAccess _secretDataAccess = null!;
    private RecordingLogger<AdminDataProvider> _logger = null!;
    private AdminDataProvider _sut = null!;

    [SetUp]
    public void SetUp()
    {
        _fileHandler = Substitute.For<IFileHandler>();
        _applicationDataAccess = Substitute.For<IApplicationDataAccess>();
        _environmentDataAccess = Substitute.For<IEnvironmentDataAccess>();
        _secretDataAccess = Substitute.For<ISecretDataAccess>();
        _applicationDataAccess.GetApplications(Arg.Any<CancellationToken>()).Returns(new List<Application>());
        _environmentDataAccess.GetEnvironments(Arg.Any<CancellationToken>()).Returns(new List<Environment>());

        _fileHandler.GetSettings(Arg.Any<CancellationToken>()).Returns("{}");

        _logger = new RecordingLogger<AdminDataProvider>();
        _sut = new AdminDataProvider(
            _fileHandler,
            _applicationDataAccess,
            _environmentDataAccess,
            _secretDataAccess,
            new EncryptionSettings { JsonEncryptionKey = EncryptionKey },
            _logger);
    }

    /// <summary>One warning with exactly this text (the id, and no name, content or exception text) and no exception.</summary>
    private void AssertOneSkipWarning(string expectedMessage)
    {
        var (level, message, exception) = _logger.Entries.Single();
        Assert.That(level, Is.EqualTo(LogLevel.Warning));
        Assert.That(message, Is.EqualTo(expectedMessage));
        Assert.That(exception, Is.Null);
    }

    #region GetEnvironments / GetEnvironment

    [Test]
    public async Task GetEnvironments_DelegatesToEnvironmentDataAccess()
    {
        var envs = new List<Environment>
        {
            new() { Id = "id1", Name = "Dev" },
            new() { Id = "id2", Name = "Prod" }
        };
        _environmentDataAccess.GetEnvironments(Arg.Any<CancellationToken>()).Returns(envs);

        var result = await _sut.GetEnvironments(CancellationToken.None);

        Assert.AreEqual(2, result.Count);
        Assert.AreEqual("Dev", result[0].Name);
        Assert.AreEqual("Prod", result[1].Name);
    }

    [Test]
    public async Task GetEnvironment_DelegatesToEnvironmentDataAccess()
    {
        var env = new Environment { Id = "id1", Name = "Dev" };
        _environmentDataAccess.GetEnvironment("id1", Arg.Any<CancellationToken>()).Returns(env);

        var result = await _sut.GetEnvironment("id1", CancellationToken.None);

        Assert.AreEqual("id1", result.Id);
        Assert.AreEqual("Dev", result.Name);
    }

    #endregion

    #region GetApplications / GetApplication

    [Test]
    public async Task GetApplications_DelegatesToApplicationDataAccess()
    {
        var apps = new List<Application> { new() { Id = "a1", Name = "App1" } };
        _applicationDataAccess.GetApplications(Arg.Any<CancellationToken>()).Returns(apps);

        var result = await _sut.GetApplications(CancellationToken.None);

        Assert.AreEqual(1, result.Count);
        Assert.AreEqual("App1", result[0].Name);
    }

    [Test]
    public async Task GetApplication_DelegatesToApplicationDataAccess()
    {
        var app = new Application { Id = "a1", Name = "App1" };
        _applicationDataAccess.GetApplication("a1", Arg.Any<CancellationToken>()).Returns(app);

        var result = await _sut.GetApplication("a1", CancellationToken.None);

        Assert.AreEqual("a1", result.Id);
    }

    #endregion

    #region UpsertEnvironment / DeleteEnvironment

    [Test]
    public async Task UpsertEnvironment_WritesSerializedEnvironment()
    {
        var env = new Environment { Id = "env1", Name = "Staging" };

        await _sut.UpsertEnvironment(env, CancellationToken.None);

        await _fileHandler.Received(1).WriteEnvironmentContent("env1", Arg.Is<string>(s => s.Contains("Staging")), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task UpsertEnvironment_NewName_WrittenTrimmed()
    {
        await _sut.UpsertEnvironment(new Environment { Id = "x", Name = " Shop " }, CancellationToken.None);

        await _fileHandler.Received(1).WriteEnvironmentContent("x", Arg.Is<string>(s => s.Contains("\"Name\":\"Shop\"")), Arg.Any<CancellationToken>());
    }

    [TestCase(" sHOP ", EntityNameErrorKind.Taken)]
    [TestCase(" ", EntityNameErrorKind.Empty)]
    public async Task UpsertEnvironment_RefusedName_NothingWritten(string name, EntityNameErrorKind kind)
    {
        _environmentDataAccess.GetEnvironments(Arg.Any<CancellationToken>()).Returns(new List<Environment> { new() { Id = "1", Name = "Shop" }, new() { Id = "2", Name = "Billing" } });

        foreach (var id in new[] { "2", "new" })
        {
            var ex = Assert.ThrowsAsync<EntityNameException>(() => _sut.UpsertEnvironment(new Environment { Id = id, Name = name }, CancellationToken.None))!;
            Assert.That(ex.Kind, Is.EqualTo(kind));
        }

        await _fileHandler.DidNotReceiveWithAnyArgs().WriteEnvironmentContent(default!, default!, default);
    }

    [TestCase("1", "Shop")]
    [TestCase("2", "Shop ")]
    [TestCase("3", "")]
    public async Task UpsertEnvironment_UnchangedOldBadName_WrittenAsItIs(string id, string name)
    {
        _environmentDataAccess.GetEnvironments(Arg.Any<CancellationToken>()).Returns(new List<Environment>
            { new() { Id = "1", Name = "Shop" }, new() { Id = "2", Name = "Shop " }, new() { Id = "3", Name = "" }, new() { Id = "4", Name = null! } });

        await _sut.UpsertEnvironment(new Environment { Id = id, Name = name }, CancellationToken.None);

        await _fileHandler.Received(1).WriteEnvironmentContent(id, Arg.Is<string>(s => s.Contains($"\"Name\":\"{name}\"")), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task DeleteEnvironment_CallsFileHandler()
    {
        await _sut.DeleteEnvironment("env1", CancellationToken.None);

        _fileHandler.Received(1).DeleteEnvironment("env1");
    }

    #endregion

    #region UpsertApplication / DeleteApplication

    [Test]
    public async Task UpsertApplication_WritesSerializedApplication()
    {
        var app = new Application { Id = "app1", Name = "MyApp" };

        await _sut.UpsertApplication(app, CancellationToken.None);

        await _fileHandler.Received(1).WriteApplicationContent("app1", Arg.Is<string>(s => s.Contains("MyApp")), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task UpsertApplication_NewName_WrittenTrimmed()
    {
        await _sut.UpsertApplication(new Application { Id = "x", Name = " Shop " }, CancellationToken.None);

        await _fileHandler.Received(1).WriteApplicationContent("x", Arg.Is<string>(s => s.Contains("\"Name\":\"Shop\"")), Arg.Any<CancellationToken>());
    }

    [TestCase(" sHOP ", EntityNameErrorKind.Taken)]
    [TestCase(" ", EntityNameErrorKind.Empty)]
    public async Task UpsertApplication_RefusedName_NothingWritten(string name, EntityNameErrorKind kind)
    {
        _applicationDataAccess.GetApplications(Arg.Any<CancellationToken>()).Returns(new List<Application> { new() { Id = "1", Name = "Shop" }, new() { Id = "2", Name = "Billing" } });

        foreach (var id in new[] { "2", "new" })
        {
            var ex = Assert.ThrowsAsync<EntityNameException>(() => _sut.UpsertApplication(new Application { Id = id, Name = name }, CancellationToken.None))!;
            Assert.That(ex.Kind, Is.EqualTo(kind));
        }

        await _fileHandler.DidNotReceiveWithAnyArgs().WriteApplicationContent(default!, default!, default);
    }

    [TestCase("1", "Shop")]
    [TestCase("2", "Shop ")]
    [TestCase("3", "")]
    public async Task UpsertApplication_UnchangedOldBadName_WrittenAsItIs(string id, string name)
    {
        _applicationDataAccess.GetApplications(Arg.Any<CancellationToken>()).Returns(new List<Application>
            { new() { Id = "1", Name = "Shop" }, new() { Id = "2", Name = "Shop " }, new() { Id = "3", Name = "" }, new() { Id = "4", Name = null! } });

        await _sut.UpsertApplication(new Application { Id = id, Name = name }, CancellationToken.None);

        await _fileHandler.Received(1).WriteApplicationContent(id, Arg.Is<string>(s => s.Contains($"\"Name\":\"{name}\"")), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task DeleteApplication_CallsFileHandler()
    {
        await _sut.DeleteApplication("app1", CancellationToken.None);

        _fileHandler.Received(1).DeleteApplication("app1");
    }

    #endregion

    #region GetConfiguration (by id)

    [Test]
    public async Task GetConfiguration_ById_DeserializesHeader()
    {
        var header = new ConfigurationHeader
        {
            Id = "h1",
            Name = "TestConfig",
            Configurations = new List<Configuration>
            {
                new() { Id = "c1", Json = """{"key":"value"}""" }
            }
        };
        _fileHandler.GetConfigurationContent("h1", Arg.Any<CancellationToken>())
            .Returns(JsonConvert.SerializeObject(header));

        var result = await _sut.GetConfiguration("h1", CancellationToken.None);

        Assert.AreEqual("h1", result.Id);
        Assert.AreEqual("TestConfig", result.Name);
        Assert.AreEqual(1, result.Configurations.Count);
        Assert.AreEqual("c1", result.Configurations[0].Id);
    }

    [Test]
    public async Task GetConfiguration_ById_DecryptsEncryptedJson()
    {
        var originalJson = """{"secret":"data"}""";
        var encrypted = EncryptionHandler.Encrypt(originalJson, EncryptionKey);
        var header = new ConfigurationHeader
        {
            Id = "h1",
            Configurations = new List<Configuration>
            {
                new() { Id = "c1", Json = encrypted, IsJsonEncrypted = true }
            }
        };
        _fileHandler.GetConfigurationContent("h1", Arg.Any<CancellationToken>())
            .Returns(JsonConvert.SerializeObject(header));

        var result = await _sut.GetConfiguration("h1", CancellationToken.None);

        Assert.AreEqual(originalJson, result.Configurations[0].Json);
    }

    [Test]
    public void GetConfiguration_ById_NullJson_ThrowsKeyNotFoundException()
    {
        _fileHandler.GetConfigurationContent("missing", Arg.Any<CancellationToken>())
            .Returns("null");

        Assert.ThrowsAsync<KeyNotFoundException>(() => _sut.GetConfiguration("missing", CancellationToken.None));
    }

    #endregion

    #region GetAllConfigurationHeaders

    private static string ConfigurationHeaderJson(string id, string stored) => JsonConvert.SerializeObject(
        new ConfigurationHeader { Id = id, Name = "NameOf" + id, Configurations = new List<Configuration> { new() { Json = stored, IsJsonEncrypted = true } } });

    [Test]
    public async Task GetAllConfigurationHeaders_ContentCannotBeDecrypted_SkipsTheHeaderAndLogsItsId()
    {
        _fileHandler.GetConfigurationFiles().Returns(new[] { "/configs/bad.txt", "/configs/good.txt" });
        _fileHandler.GetConfigurationContent("bad", Arg.Any<CancellationToken>()).Returns(ConfigurationHeaderJson("bad", Undecryptable));
        _fileHandler.GetConfigurationContent("good", Arg.Any<CancellationToken>()).Returns(ConfigurationHeaderJson("good", EncryptionHandler.Encrypt("{}", EncryptionKey)));

        var result = await _sut.GetAllConfigurationHeaders(CancellationToken.None);

        Assert.That(result.Select(h => h.Id), Is.EqualTo(new[] { "good" }));
        AssertOneSkipWarning("Configuration header bad cannot be read or decrypted and is not in the list");
    }

    [Test]
    public async Task GetAllConfigurationHeaders_InvalidJson_SkipsTheHeaderAndLogsItsId()
    {
        _fileHandler.GetConfigurationFiles().Returns(new[] { "/configs/bad.txt" });
        _fileHandler.GetConfigurationContent("bad", Arg.Any<CancellationToken>()).Returns("{ hunter2");

        Assert.That(await _sut.GetAllConfigurationHeaders(CancellationToken.None), Is.Empty);
        AssertOneSkipWarning("Configuration header bad cannot be read or decrypted and is not in the list");
    }

    [Test]
    public void GetAllConfigurationHeaders_FileCannotBeRead_GoesUp()
    {
        _fileHandler.GetConfigurationFiles().Returns(new[] { "/configs/h1.txt" });
        _fileHandler.GetConfigurationContent("h1", Arg.Any<CancellationToken>()).ThrowsAsync(new IOException("locked"));

        Assert.ThrowsAsync<IOException>(() => _sut.GetAllConfigurationHeaders(CancellationToken.None));
        Assert.That(_logger.Entries, Is.Empty);
    }

    [Test]
    public void GetAllConfigurationHeaders_CancelDuringTheReads_GoesUp()
    {
        using var request = new CancellationTokenSource();
        _fileHandler.GetConfigurationFiles().Returns(new[] { "/configs/h1.txt" });
        _fileHandler.GetConfigurationContent("h1", Arg.Any<CancellationToken>()).Returns(ci =>
        {
            request.Cancel();
            return Task.FromCanceled<string>(ci.ArgAt<CancellationToken>(1));
        });

        Assert.CatchAsync<OperationCanceledException>(() => _sut.GetAllConfigurationHeaders(request.Token));
        Assert.That(_logger.Entries, Is.Empty);
    }

    [Test]
    public async Task GetAllConfigurationHeaders_AFileThatIsNotAHeader_IsNotRead()
    {
        _fileHandler.GetConfigurationFiles().Returns(new[] { "/configs/h1.bak", "/configs/h1.old.txt", "/configs/h1..txt", "/configs/.txt" });

        Assert.That(await _sut.GetAllConfigurationHeaders(CancellationToken.None), Is.Empty);
        await _fileHandler.DidNotReceiveWithAnyArgs().GetConfigurationContent(default!, default);
        Assert.That(_logger.Entries, Is.Empty);
    }

    [Test]
    public async Task GetAllConfigurationHeaders_ReturnsAllHeaders()
    {
        var header1 = new ConfigurationHeader { Id = "h1", Name = "Config1", Configurations = new List<Configuration>() };
        var header2 = new ConfigurationHeader { Id = "h2", Name = "Config2", Configurations = new List<Configuration>() };

        _fileHandler.GetConfigurationFiles().Returns(new[] { "/configs/h1.txt", "/configs/h2.txt" });
        _fileHandler.GetConfigurationContent("h1", Arg.Any<CancellationToken>())
            .Returns(JsonConvert.SerializeObject(header1));
        _fileHandler.GetConfigurationContent("h2", Arg.Any<CancellationToken>())
            .Returns(JsonConvert.SerializeObject(header2));

        var result = await _sut.GetAllConfigurationHeaders(CancellationToken.None);

        Assert.AreEqual(2, result.Count);
        Assert.AreEqual("Config1", result[0].Name);
        Assert.AreEqual("Config2", result[1].Name);
    }

    [Test]
    public async Task GetAllConfigurationHeaders_SkipsBadFiles()
    {
        var header1 = new ConfigurationHeader { Id = "h1", Name = "Config1", Configurations = new List<Configuration>() };

        _fileHandler.GetConfigurationFiles().Returns(new[] { "/configs/h1.txt", "/configs/bad.txt" });
        _fileHandler.GetConfigurationContent("h1", Arg.Any<CancellationToken>())
            .Returns(JsonConvert.SerializeObject(header1));
        _fileHandler.GetConfigurationContent("bad", Arg.Any<CancellationToken>())
            .Returns("null");

        var result = await _sut.GetAllConfigurationHeaders(CancellationToken.None);

        Assert.AreEqual(1, result.Count);
        Assert.AreEqual("Config1", result[0].Name);
    }

    [Test]
    public async Task GetAllConfigurationHeaders_EmptyFiles_ReturnsEmptyList()
    {
        _fileHandler.GetConfigurationFiles().Returns(Array.Empty<string>());

        var result = await _sut.GetAllConfigurationHeaders(CancellationToken.None);

        Assert.AreEqual(0, result.Count);
    }

    #endregion

    #region InsertConfiguration

    [Test]
    public async Task InsertConfiguration_WritesSerializedHeader()
    {
        var header = new ConfigurationHeader
        {
            Id = "h1",
            Name = "TestConfig",
            CreatedUtc = DateTime.UtcNow,
            Configurations = new List<Configuration>
            {
                new() { Id = "c1", Json = """{"key":"value"}""" }
            }
        };

        await _sut.InsertConfiguration(header, CancellationToken.None);

        await _fileHandler.Received(1).WriteConfigurationContent("h1", Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task InsertConfiguration_SetsCreatedUtcOnConfigurations()
    {
        var createdUtc = new DateTime(2025, 1, 15, 10, 0, 0, DateTimeKind.Utc);
        var header = new ConfigurationHeader
        {
            Id = "h1",
            CreatedUtc = createdUtc,
            Configurations = new List<Configuration>
            {
                new() { Id = "c1", Json = """{"key":"value"}""" }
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
            IsJsonEncrypted = true,
            Configurations = new List<Configuration>
            {
                new() { Id = "c1", Json = """{"key":"value"}""" }
            }
        };

        await _sut.InsertConfiguration(header, CancellationToken.None);

        Assert.IsTrue(header.Configurations[0].IsJsonEncrypted);
    }

    [Test]
    public async Task InsertConfiguration_EncryptsWhenSettingsEncryptAllJson()
    {
        _fileHandler.GetSettings(Arg.Any<CancellationToken>())
            .Returns(JsonConvert.SerializeObject(new Settings { EncryptAllJson = true }));

        var header = new ConfigurationHeader
        {
            Id = "h1",
            Configurations = new List<Configuration>
            {
                new() { Id = "c1", Json = """{"key":"value"}""" }
            }
        };

        await _sut.InsertConfiguration(header, CancellationToken.None);

        Assert.IsTrue(header.Configurations[0].IsJsonEncrypted);
    }

    [Test]
    public async Task InsertConfiguration_EncryptsWhenConfigurationIsJsonEncrypted()
    {
        var header = new ConfigurationHeader
        {
            Id = "h1",
            Configurations = new List<Configuration>
            {
                new() { Id = "c1", Json = """{"key":"value"}""", IsJsonEncrypted = true }
            }
        };

        await _sut.InsertConfiguration(header, CancellationToken.None);

        // Verify the json was encrypted (not the original plaintext)
        await _fileHandler.Received(1).WriteConfigurationContent("h1",
            Arg.Is<string>(s => !s.Contains(@"{""key"":""value""}")),
            Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task InsertConfiguration_Upsert_IgnoresOptionsAndReturnsZero()
    {
        var hookRan = false;
        var header = new ConfigurationHeader { Id = "h1", Configurations = new List<Configuration>() };

        var version = await _sut.InsertConfiguration(header, CancellationToken.None, new SaveOptions
        {
            UpdatedBy = "jdoe",
            BeforeWrite = (_, _, _) => { hookRan = true; return Task.CompletedTask; }
        });

        Assert.AreEqual(0, version);
        Assert.IsFalse(hookRan);
        await _fileHandler.Received(1).WriteConfigurationContent("h1", Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [TestCase(SaveMode.ConditionalUpdate)]
    [TestCase(SaveMode.ConditionalCreate)]
    public void InsertConfiguration_ConditionalModes_NotSupported(SaveMode mode)
    {
        var header = new ConfigurationHeader { Id = "h1", Configurations = new List<Configuration>() };

        Assert.ThrowsAsync<NotSupportedException>(() => _sut.InsertConfiguration(header, CancellationToken.None, new SaveOptions { Mode = mode, ExpectedVersion = 1 }));
        _fileHandler.DidNotReceiveWithAnyArgs().WriteConfigurationContent(default!, default!, default);
    }

    [Test]
    public void ReadStamp_NotSupported()
    {
        Assert.ThrowsAsync<NotSupportedException>(() => _sut.ReadStamp(null!, null!, CancellationToken.None));
    }

    [Test]
    public void ReadStamp_OwnConnection_NotSupported()
    {
        Assert.ThrowsAsync<NotSupportedException>(() => _sut.ReadStamp(CancellationToken.None));
    }

    [Test]
    public async Task GetLiveHeaderIds_AreTheFileNames()
    {
        _fileHandler.GetConfigurationFiles().Returns(new[] { @"c:\config\h1.txt", @"c:\config\h2.txt", @"c:\config\stray.bak", @"c:\config\h1.old.txt", @"c:\config\h1..txt", @"c:\config\.txt" });

        var ids = await _sut.GetLiveHeaderIds(CancellationToken.None);

        CollectionAssert.AreEquivalent(new[] { "h1", "h2" }, ids);
    }

    [Test]
    public void SetAgentsMayWrite_NotSupported()
    {
        Assert.ThrowsAsync<NotSupportedException>(() => _sut.SetAgentsMayWrite("e1", true, (_, _, _) => Task.CompletedTask, CancellationToken.None));
    }

    [Test]
    public async Task EnvironmentColorGroups_EmptyAndNotSettable()
    {
        Assert.That(await _sut.GetEnvironmentColorGroups(CancellationToken.None), Is.Empty);
        Assert.ThrowsAsync<NotSupportedException>(() => _sut.SetEnvironmentColorGroup("e1", "Test", (_, _, _) => Task.CompletedTask, CancellationToken.None));
    }

    #endregion

    #region DeleteConfiguration

    [Test]
    public void DeleteConfiguration_Permanent_CallsFileHandler()
    {
        _sut.DeleteConfiguration("h1", true);

        _fileHandler.Received(1).DeleteConfiguration("h1", true);
    }

    [Test]
    public void DeleteConfiguration_NonPermanent_CallsFileHandler()
    {
        _sut.DeleteConfiguration("h1", false);

        _fileHandler.Received(1).DeleteConfiguration("h1", false);
    }

    #endregion

    #region GetHeaderHistory

    [Test]
    public async Task GetHeaderHistory_DeserializesAllEntries()
    {
        var h1 = new ConfigurationHeader { Id = "h1", Name = "V1", Configurations = new List<Configuration>() };
        var h2 = new ConfigurationHeader { Id = "h1", Name = "V2", Configurations = new List<Configuration>() };

        _fileHandler.GetHeaderHistory("h1", 1, 10, Arg.Any<CancellationToken>())
            .Returns(new List<string>
            {
                JsonConvert.SerializeObject(h1),
                JsonConvert.SerializeObject(h2)
            });

        var result = await _sut.GetHeaderHistory("h1", 1, 10, CancellationToken.None);

        Assert.AreEqual(2, result.Count);
        Assert.IsTrue(result.All(e => e.Id == 0));
        Assert.AreEqual("V1", result[0].Header.Name);
        Assert.AreEqual("V2", result[1].Header.Name);
    }

    [Test]
    public async Task GetHeaderHistory_NullDeserialization_ReturnsPlaceholder()
    {
        _fileHandler.GetHeaderHistory("h1", 1, 10, Arg.Any<CancellationToken>())
            .Returns(new List<string> { "null" });

        var result = await _sut.GetHeaderHistory("h1", 1, 10, CancellationToken.None);

        Assert.AreEqual(1, result.Count);
        Assert.AreEqual(Guid.Empty.ToString(), result[0].Header.Id);
        Assert.AreEqual("Unable to read json", result[0].Header.Name);
    }

    [Test]
    public async Task GetHeaderHistory_EmptyList_ReturnsEmptyList()
    {
        _fileHandler.GetHeaderHistory("h1", 1, 10, Arg.Any<CancellationToken>())
            .Returns(new List<string>());

        var result = await _sut.GetHeaderHistory("h1", 1, 10, CancellationToken.None);

        Assert.AreEqual(0, result.Count);
    }

    [Test]
    public async Task GetHeaderHistory_DecryptsEncryptedConfigurations()
    {
        var originalJson = """{"secret":"data"}""";
        var encrypted = EncryptionHandler.Encrypt(originalJson, EncryptionKey);
        var header = new ConfigurationHeader
        {
            Id = "h1",
            Configurations = new List<Configuration>
            {
                new() { Id = "c1", Json = encrypted, IsJsonEncrypted = true }
            }
        };

        _fileHandler.GetHeaderHistory("h1", 1, 10, Arg.Any<CancellationToken>())
            .Returns(new List<string> { JsonConvert.SerializeObject(header) });

        var result = await _sut.GetHeaderHistory("h1", 1, 10, CancellationToken.None);

        Assert.AreEqual(originalJson, result[0].Header.Configurations[0].Json);
    }

    [Test]
    public void GetHeaderHistoryEntry_NotSupported()
    {
        Assert.ThrowsAsync<NotSupportedException>(() => _sut.GetHeaderHistoryEntry("h1", 1, CancellationToken.None));
    }

    #endregion

    #region GetConfigurationHistory

    [Test]
    public async Task GetConfigurationHistory_ReturnsMatchingConfigurations()
    {
        var config = new Configuration { Id = "c1", Json = """{"a":"b"}""", CreatedUtc = new DateTime(2025, 1, 1) };
        var header = new ConfigurationHeader
        {
            Id = "h1",
            Configurations = new List<Configuration> { config }
        };

        _fileHandler.GetHeaderHistory("h1", 1, 10, Arg.Any<CancellationToken>())
            .Returns(new List<string> { JsonConvert.SerializeObject(header) });

        var result = await _sut.GetConfigurationHistory("h1", "c1", 1, 10, CancellationToken.None);

        Assert.AreEqual(1, result.Count);
        Assert.AreEqual("c1", result[0].Section.Id);
    }

    [Test]
    public async Task GetConfigurationHistory_SkipsEntriesWithoutMatchingConfig()
    {
        var header = new ConfigurationHeader
        {
            Id = "h1",
            Configurations = new List<Configuration>
            {
                new() { Id = "c2", Json = """{"a":"b"}""" }
            }
        };

        _fileHandler.GetHeaderHistory("h1", 1, 10, Arg.Any<CancellationToken>())
            .Returns(new List<string> { JsonConvert.SerializeObject(header) });

        var result = await _sut.GetConfigurationHistory("h1", "c1", 1, 10, CancellationToken.None);

        Assert.AreEqual(0, result.Count);
    }

    [Test]
    public async Task GetConfigurationHistory_OrdersByCreatedUtcDescending()
    {
        var older = new ConfigurationHeader
        {
            Id = "h1",
            Configurations = new List<Configuration>
            {
                new() { Id = "c1", Json = """{"v":1}""", CreatedUtc = new DateTime(2025, 1, 1) }
            }
        };
        var newer = new ConfigurationHeader
        {
            Id = "h1",
            Configurations = new List<Configuration>
            {
                new() { Id = "c1", Json = """{"v":2}""", CreatedUtc = new DateTime(2025, 6, 1) }
            }
        };

        _fileHandler.GetHeaderHistory("h1", 1, 10, Arg.Any<CancellationToken>())
            .Returns(new List<string>
            {
                JsonConvert.SerializeObject(older),
                JsonConvert.SerializeObject(newer)
            });

        var result = await _sut.GetConfigurationHistory("h1", "c1", 1, 10, CancellationToken.None);

        Assert.AreEqual(2, result.Count);
        Assert.IsTrue(result[0].Section.CreatedUtc > result[1].Section.CreatedUtc);
    }

    [Test]
    public async Task GetConfigurationHistory_ReadsAuthorFromTheSnapshot()
    {
        var withAuthor = new ConfigurationHeader
        {
            Id = "h1", UpdatedBy = "Paw", UpdatedByToken = "Claude", ChangeNote = "note",
            Configurations = new List<Configuration> { new() { Id = "c1", Json = """{"v":2}""", CreatedUtc = new DateTime(2025, 6, 1) } }
        };
        var withoutAuthor = new ConfigurationHeader
        {
            Id = "h1",
            Configurations = new List<Configuration> { new() { Id = "c1", Json = """{"v":1}""", CreatedUtc = new DateTime(2025, 1, 1) } }
        };

        _fileHandler.GetHeaderHistory("h1", 1, 10, Arg.Any<CancellationToken>())
            .Returns(new List<string> { JsonConvert.SerializeObject(withAuthor), JsonConvert.SerializeObject(withoutAuthor) });

        var result = await _sut.GetConfigurationHistory("h1", "c1", 1, 10, CancellationToken.None);

        Assert.AreEqual(2, result.Count);
        Assert.AreEqual("Paw", result[0].UpdatedBy);
        Assert.AreEqual("Claude", result[0].UpdatedByToken);
        Assert.AreEqual("note", result[0].ChangeNote);
        Assert.IsNull(result[1].UpdatedBy);
        Assert.IsNull(result[1].UpdatedByToken);
        Assert.IsNull(result[1].ChangeNote);
    }

    #endregion

    #region GetApiKeys / SaveApiKeys

    [Test]
    public async Task GetApiKeys_DeserializesApiKeys()
    {
        var apiKeys = new ApiKeys { Keys = new List<ApiKeyEntry> { new() { Name = "Test", Key = "key123" } } };
        _fileHandler.GetApiKeys(Arg.Any<CancellationToken>())
            .Returns(JsonConvert.SerializeObject(apiKeys));

        var result = await _sut.GetApiKeys(CancellationToken.None);

        Assert.AreEqual(1, result.Keys.Count);
        Assert.AreEqual("key123", result.Keys[0].Key);
    }

    [Test]
    public async Task GetApiKeys_NullDeserialization_ReturnsEmptyApiKeys()
    {
        _fileHandler.GetApiKeys(Arg.Any<CancellationToken>()).Returns("null");

        var result = await _sut.GetApiKeys(CancellationToken.None);

        Assert.IsNotNull(result);
        Assert.AreEqual(0, result.Keys.Count);
    }

    [Test]
    public async Task SaveApiKeys_SerializesAndSaves()
    {
        var apiKeys = new ApiKeys { Keys = new List<ApiKeyEntry> { new() { Name = "Test", Key = "key123" } } };

        await _sut.SaveApiKeys(apiKeys, CancellationToken.None);

        await _fileHandler.Received(1).SaveApiKeys(Arg.Is<string>(s => !s.Contains("key123") && s.Contains("Test")), Arg.Any<CancellationToken>());
    }

    #endregion

    #region GetSettings / SaveSettings

    [Test]
    public async Task GetSettings_DeserializesSettings()
    {
        _fileHandler.GetSettings(Arg.Any<CancellationToken>())
            .Returns(JsonConvert.SerializeObject(new Settings { EncryptAllJson = true }));

        var result = await _sut.GetSettings(CancellationToken.None);

        Assert.IsTrue(result.EncryptAllJson);
    }

    [Test]
    public async Task GetSettings_EmptyJson_ReturnsDefaultSettings()
    {
        _fileHandler.GetSettings(Arg.Any<CancellationToken>()).Returns("");

        var result = await _sut.GetSettings(CancellationToken.None);

        Assert.IsNotNull(result);
        Assert.IsFalse(result.EncryptAllJson);
    }

    [Test]
    public async Task GetSettings_WhitespaceJson_ReturnsDefaultSettings()
    {
        _fileHandler.GetSettings(Arg.Any<CancellationToken>()).Returns("   ");

        var result = await _sut.GetSettings(CancellationToken.None);

        Assert.IsNotNull(result);
    }

    [Test]
    public async Task GetSettings_NullDeserialization_ReturnsDefaultSettings()
    {
        _fileHandler.GetSettings(Arg.Any<CancellationToken>()).Returns("null");

        var result = await _sut.GetSettings(CancellationToken.None);

        Assert.IsNotNull(result);
    }

    [Test]
    public async Task SaveSettings_SerializesAndSaves()
    {
        var settings = new Settings { EncryptAllJson = true };

        await _sut.SaveSettings(settings, CancellationToken.None);

        await _fileHandler.Received(1).SaveSettings(Arg.Is<string>(s => s.Contains("true")), Arg.Any<CancellationToken>());
    }

    #endregion

    #region InsertSecret / DeleteSecret

    [Test]
    public async Task InsertSecret_WritesSerializedHeader()
    {
        var header = new SecretHeader
        {
            Id = "s1",
            Name = "MySecret",
            CreatedUtc = DateTime.UtcNow,
            Secrets = new List<Secret>
            {
                new() { Id = "sv1", Value = "supersecret" }
            }
        };

        await _sut.InsertSecret(header, CancellationToken.None);

        await _fileHandler.Received(1).WriteSecretContent("s1", Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task InsertSecret_SetsCreatedUtcOnSecrets()
    {
        var createdUtc = new DateTime(2025, 3, 1, 12, 0, 0, DateTimeKind.Utc);
        var header = new SecretHeader
        {
            Id = "s1",
            CreatedUtc = createdUtc,
            Secrets = new List<Secret>
            {
                new() { Id = "sv1", Value = "supersecret" }
            }
        };

        await _sut.InsertSecret(header, CancellationToken.None);

        Assert.AreEqual(createdUtc, header.Secrets[0].CreatedUtc);
    }

    [Test]
    public async Task InsertSecret_EncryptsSecretValues()
    {
        var header = new SecretHeader
        {
            Id = "s1",
            Secrets = new List<Secret>
            {
                new() { Id = "sv1", Value = "supersecret" }
            }
        };

        await _sut.InsertSecret(header, CancellationToken.None);

        // The value should have been encrypted (not plaintext)
        await _fileHandler.Received(1).WriteSecretContent("s1",
            Arg.Is<string>(s => !s.Contains("supersecret")),
            Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task DeleteSecret_CallsFileHandler()
    {
        await _sut.DeleteSecret("s1", CancellationToken.None);

        _fileHandler.Received(1).DeleteSecret("s1");
    }

    #endregion

    #region GetAllSecretHeaders

    private static string SecretHeaderJson(string id, string stored) => JsonConvert.SerializeObject(
        new SecretHeader { Id = id, Name = "NameOf" + id, Secrets = new List<Secret> { new() { Value = stored } } });

    [Test]
    public async Task GetAllSecretHeaders_ContentCannotBeDecrypted_SkipsTheHeaderAndLogsItsId()
    {
        _fileHandler.GetSecretFiles().Returns(new[] { "/secrets/bad.txt", "/secrets/good.txt" });
        _fileHandler.GetSecretContent("bad", Arg.Any<CancellationToken>()).Returns(SecretHeaderJson("bad", Undecryptable));
        _fileHandler.GetSecretContent("good", Arg.Any<CancellationToken>()).Returns(SecretHeaderJson("good", EncryptionHandler.Encrypt("{}", EncryptionKey)));

        var result = await _sut.GetAllSecretHeaders(CancellationToken.None);

        Assert.That(result.Select(h => h.Id), Is.EqualTo(new[] { "good" }));
        AssertOneSkipWarning("Secret header bad cannot be read or decrypted and is not in the list");
    }

    [Test]
    public async Task GetAllSecretHeaders_InvalidJson_SkipsTheHeaderAndLogsItsId()
    {
        _fileHandler.GetSecretFiles().Returns(new[] { "/secrets/bad.txt" });
        _fileHandler.GetSecretContent("bad", Arg.Any<CancellationToken>()).Returns("{ hunter2");

        Assert.That(await _sut.GetAllSecretHeaders(CancellationToken.None), Is.Empty);
        AssertOneSkipWarning("Secret header bad cannot be read or decrypted and is not in the list");
    }

    [Test]
    public void GetAllSecretHeaders_FileCannotBeRead_GoesUp()
    {
        _fileHandler.GetSecretFiles().Returns(new[] { "/secrets/h1.txt" });
        _fileHandler.GetSecretContent("h1", Arg.Any<CancellationToken>()).ThrowsAsync(new IOException("locked"));

        Assert.ThrowsAsync<IOException>(() => _sut.GetAllSecretHeaders(CancellationToken.None));
        Assert.That(_logger.Entries, Is.Empty);
    }

    [Test]
    public void GetAllSecretHeaders_CancelDuringTheReads_GoesUp()
    {
        using var request = new CancellationTokenSource();
        _fileHandler.GetSecretFiles().Returns(new[] { "/secrets/h1.txt" });
        _fileHandler.GetSecretContent("h1", Arg.Any<CancellationToken>()).Returns(ci =>
        {
            request.Cancel();
            return Task.FromCanceled<string>(ci.ArgAt<CancellationToken>(1));
        });

        Assert.CatchAsync<OperationCanceledException>(() => _sut.GetAllSecretHeaders(request.Token));
        Assert.That(_logger.Entries, Is.Empty);
    }

    [Test]
    public async Task GetAllSecretHeaders_AFileThatIsNotAHeader_IsNotRead()
    {
        _fileHandler.GetSecretFiles().Returns(new[] { "/secrets/h1.bak", "/secrets/h1.old.txt", "/secrets/h1..txt", "/secrets/.txt" });

        Assert.That(await _sut.GetAllSecretHeaders(CancellationToken.None), Is.Empty);
        await _fileHandler.DidNotReceiveWithAnyArgs().GetSecretContent(default!, default);
        Assert.That(_logger.Entries, Is.Empty);
    }

    [Test]
    public async Task GetAllSecretHeaders_ReturnsAllHeaders()
    {
        var header = new SecretHeader
        {
            Id = "s1",
            Name = "Secret1",
            Secrets = new List<Secret>()
        };

        _fileHandler.GetSecretFiles().Returns(new[] { "/secrets/s1.txt" });
        _fileHandler.GetSecretContent("s1", Arg.Any<CancellationToken>())
            .Returns(JsonConvert.SerializeObject(header));

        var result = await _sut.GetAllSecretHeaders(CancellationToken.None);

        Assert.AreEqual(1, result.Count);
        Assert.AreEqual("Secret1", result[0].Name);
    }

    [Test]
    public async Task GetAllSecretHeaders_SkipsBadFiles()
    {
        _fileHandler.GetSecretFiles().Returns(new[] { "/secrets/bad.txt" });
        _fileHandler.GetSecretContent("bad", Arg.Any<CancellationToken>())
            .Returns("null");

        var result = await _sut.GetAllSecretHeaders(CancellationToken.None);

        Assert.AreEqual(0, result.Count);
    }

    [Test]
    public async Task GetAllSecretHeaders_EmptyFiles_ReturnsEmptyList()
    {
        _fileHandler.GetSecretFiles().Returns(Array.Empty<string>());

        var result = await _sut.GetAllSecretHeaders(CancellationToken.None);

        Assert.AreEqual(0, result.Count);
    }

    #endregion

    #region GetSecret (by id)

    [Test]
    public async Task GetSecret_ById_DeserializesHeader()
    {
        var originalValue = "MySecretValue";
        var encrypted = EncryptionHandler.Encrypt(originalValue, EncryptionKey);
        var header = new SecretHeader
        {
            Id = "s1",
            Name = "MySecret",
            Secrets = new List<Secret>
            {
                new() { Id = "sv1", Value = encrypted }
            }
        };
        _fileHandler.GetSecretContent("s1", Arg.Any<CancellationToken>())
            .Returns(JsonConvert.SerializeObject(header));

        var result = await _sut.GetSecret("s1", CancellationToken.None);

        Assert.AreEqual("s1", result.Id);
        Assert.AreEqual("MySecret", result.Name);
        Assert.AreEqual(1, result.Secrets.Count);
        Assert.AreEqual(originalValue, result.Secrets[0].Value);
    }

    [Test]
    public async Task GetSecret_ById_DecryptsEncryptedValues()
    {
        var originalValue = "supersecret";
        var encrypted = EncryptionHandler.Encrypt(originalValue, EncryptionKey);
        var header = new SecretHeader
        {
            Id = "s1",
            Secrets = new List<Secret>
            {
                new() { Id = "sv1", Value = encrypted }
            }
        };
        _fileHandler.GetSecretContent("s1", Arg.Any<CancellationToken>())
            .Returns(JsonConvert.SerializeObject(header));

        var result = await _sut.GetSecret("s1", CancellationToken.None);

        Assert.AreEqual(originalValue, result.Secrets[0].Value);
    }

    [Test]
    public void GetSecret_ById_NullJson_ThrowsKeyNotFoundException()
    {
        _fileHandler.GetSecretContent("missing", Arg.Any<CancellationToken>())
            .Returns("null");

        Assert.ThrowsAsync<KeyNotFoundException>(() => _sut.GetSecret("missing", CancellationToken.None));
    }

    #endregion
}
