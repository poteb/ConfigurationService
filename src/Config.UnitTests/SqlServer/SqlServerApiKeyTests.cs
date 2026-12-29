using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Dapper;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;
using pote.Config.Auth;
using pote.Config.DataProvider.Interfaces;
using pote.Config.DataProvider.SqlServer;
using pote.Config.Encryption;
using pote.Config.Shared;

namespace pote.Config.UnitTests.SqlServer;

/// <summary>The calls per API key of the SQL Server provider. The keys are made up.</summary>
[TestFixture]
public class SqlServerApiKeyTests
{
    private const string Secret = "TestOnlyEncryptionKey_32_Bytes!!";

    private InMemorySqlConnectionFactory _factory = null!;
    private HookedProvider _sut = null!;
    private List<string> _audited = null!;

    private sealed class HookedProvider : SqliteAdminDataProvider
    {
        public HookedProvider(SqlConnectionFactory factory) : base(factory, new ApplicationDataAccess(factory), new EnvironmentDataAccess(factory),
            new SecretDataAccess(factory), new EncryptionSettings { JsonEncryptionKey = Secret }, NullLogger<AdminDataProvider>.Instance)
        {
        }

        public Func<DbConnection, DbTransaction, Task>? AfterLock { get; set; }

        protected override async Task AcquireConfigurationWriteLock(DbConnection connection, DbTransaction transaction, CancellationToken cancellationToken)
        {
            await base.AcquireConfigurationWriteLock(connection, transaction, cancellationToken);
            if (AfterLock != null)
                await AfterLock(connection, transaction);
        }
    }

    [SetUp]
    public async Task SetUp()
    {
        _factory = new InMemorySqlConnectionFactory();
        _sut = new HookedProvider(_factory);
        _audited = new List<string>();
        await Insert("shop", EncryptionHandler.Encrypt("csk_shop", Secret));
        // As a row from before the encryption.
        await Insert("old", "csk_plain");
    }

    [TearDown]
    public void TearDown() => _factory.Dispose();

    private async Task Insert(string name, string storedKey) =>
        await (await _factory.CreateOpenConnection()).ExecuteAsync("INSERT INTO [ApiKeys] ([Name], [Key]) VALUES (@name, @storedKey)", new { name, storedKey });

    /// <summary>The rows as they are stored, as "name=encrypted key".</summary>
    private async Task<List<string>> Stored() =>
        (await (await _factory.CreateOpenConnection()).QueryAsync<(string Name, string Key)>("SELECT [Name], [Key] FROM [ApiKeys] ORDER BY [Name]"))
        .Select(r => $"{r.Name}={r.Key}").ToList();

    private static string Row(string name, string key) => $"{name}={EncryptionHandler.Encrypt(key, Secret)}";

    private static string Version(string name, string key) => ApiKeyVersion.Compute(name, key, Secret);

    private Task Audit(DbConnection connection, DbTransaction transaction, string storedName)
    {
        _audited.Add(storedName);
        return Task.CompletedTask;
    }

    private static Task FailingAudit(DbConnection connection, DbTransaction transaction, string storedName) => throw new InvalidOperationException("audit failed");

    private Task<ApiKeyInfo> Add(string name, string key) => _sut.AddApiKey(name, key, Audit, CancellationToken.None);
    private Task<ApiKeyInfo> Change(string name, string version, string? newName, string? newKey) => _sut.ChangeApiKey(name, version, newName, newKey, Audit, CancellationToken.None);
    private Task Delete(string name, string version) => _sut.DeleteApiKey(name, version, Audit, CancellationToken.None);

    private async Task AssertRefused<T>(Func<Task> call, string message) where T : Exception
    {
        var before = await Stored();
        var ex = Assert.ThrowsAsync<T>(() => call())!;
        Assert.That(ex.Message, Is.EqualTo(message));
        Assert.That(await Stored(), Is.EqualTo(before));
        Assert.That(_audited, Is.Empty);
    }

    [Test]
    public async Task Infos_HaveNamesAndVersions_AlsoOfAPlaintextRow()
    {
        var infos = await _sut.GetApiKeyInfos(CancellationToken.None);

        Assert.That(infos, Is.EquivalentTo(new[] { new ApiKeyInfo("shop", Version("shop", "csk_shop")), new ApiKeyInfo("old", Version("old", "csk_plain")) }));
    }

    [Test]
    public async Task GetApiKey_GivesTheKey_ByItsExactName()
    {
        Assert.That(await _sut.GetApiKey("shop", CancellationToken.None), Is.EqualTo(new ApiKeyValue("csk_shop", Version("shop", "csk_shop"))));
        Assert.That(await _sut.GetApiKey("old", CancellationToken.None), Is.EqualTo(new ApiKeyValue("csk_plain", Version("old", "csk_plain"))));
        Assert.That(await _sut.GetApiKey("Shop", CancellationToken.None), Is.Null);
        Assert.That(new ApiKeyValue("csk_shop", "v").ToString(), Does.Not.Contain("csk_shop"));
    }

    [Test]
    public async Task Add_StoresTrimmedAndEncrypted_AndKeepsTheOthers()
    {
        var info = await Add(" new ", " csk_new\t");

        Assert.That(info, Is.EqualTo(new ApiKeyInfo("new", Version("new", "csk_new"))));
        Assert.That(await Stored(), Is.EqualTo(new[] { Row("new", "csk_new"), "old=csk_plain", Row("shop", "csk_shop") }));
        Assert.That(_audited, Is.EqualTo(new[] { "new" }));
        Assert.That(_sut.WriteLockCount, Is.EqualTo(1));
    }

    [Test]
    public async Task Rename_DoesNotTouchTheStoredKey()
    {
        var info = await Change("old", Version("old", "csk_plain"), " renamed ", null);

        Assert.That(info, Is.EqualTo(new ApiKeyInfo("renamed", Version("renamed", "csk_plain"))));
        Assert.That(await Stored(), Is.EqualTo(new[] { "renamed=csk_plain", Row("shop", "csk_shop") }));
        Assert.That(_audited, Is.EqualTo(new[] { "renamed" }));
    }

    [Test]
    public async Task Change_OfTheKey_AndOfBoth()
    {
        var info = await Change("shop", Version("shop", "csk_shop"), null, " csk_2 ");
        Assert.That(info, Is.EqualTo(new ApiKeyInfo("shop", Version("shop", "csk_2"))));

        // The version of the answer is the one for the next change.
        info = await Change("shop", info.Version, "SHOP", "csk_3");

        Assert.That(info, Is.EqualTo(new ApiKeyInfo("SHOP", Version("SHOP", "csk_3"))));
        Assert.That(await Stored(), Is.EquivalentTo(new[] { "old=csk_plain", Row("SHOP", "csk_3") }));
        Assert.That(_sut.WriteLockCount, Is.EqualTo(2));
    }

    [Test]
    public async Task Delete_RemovesOnlyThatRow()
    {
        await Delete("shop", Version("shop", "csk_shop"));

        Assert.That(await Stored(), Is.EqualTo(new[] { "old=csk_plain" }));
        Assert.That(_audited, Is.EqualTo(new[] { "shop" }));
    }

    [Test]
    public async Task ConfigApi_AcceptsTheResult()
    {
        await Add("new", "csk_new");
        await Change("old", Version("old", "csk_plain"), "renamed", null);
        await Change("shop", Version("shop", "csk_shop"), null, "csk_2");

        var validation = new ApiKeyValidation(new DataProvider.SqlServer.DataProvider(_factory, new EnvironmentDataAccess(_factory),
            new ApplicationDataAccess(_factory), new SecretDataAccess(_factory), new EncryptionSettings { JsonEncryptionKey = Secret }));

        Assert.That(await validation.IsValidApiKey("csk_new"), Is.True);
        Assert.That(await validation.IsValidApiKey("csk_plain"), Is.True);
        Assert.That(await validation.IsValidApiKey("csk_2"), Is.True);
        Assert.That(await validation.IsValidApiKey("csk_shop"), Is.False);
    }

    [Test]
    public async Task OldVersionOrMissingRow_IsRefused()
    {
        const string message = "The API key \"shop\" was changed or deleted after you loaded it.";
        var oldVersion = Version("shop", "csk_before");
        await AssertRefused<ApiKeyException>(() => Change("shop", oldVersion, "x", "csk_x"), message);
        await AssertRefused<ApiKeyException>(() => Delete("shop", oldVersion), message);
        await AssertRefused<ApiKeyException>(() => Delete("gone", oldVersion), message.Replace("shop", "gone"));
        await AssertRefused<ApiKeyException>(() => Change("SHOP", Version("shop", "csk_shop"), null, "csk_x"), message.Replace("shop", "SHOP"));
    }

    [Test]
    public async Task TheCheck_RunsAfterTheLock()
    {
        _sut.AfterLock = (conn, tx) => conn.ExecuteAsync("UPDATE [ApiKeys] SET [Key] = 'csk_other_user' WHERE [Name] = 'shop'", transaction: tx);

        Assert.That(Assert.ThrowsAsync<ApiKeyException>(() => Change("shop", Version("shop", "csk_shop"), null, "csk_x"))!.Kind, Is.EqualTo(ApiKeyErrorKind.Changed));
        Assert.That(Assert.ThrowsAsync<ApiKeyException>(() => Delete("shop", Version("shop", "csk_shop")))!.Kind, Is.EqualTo(ApiKeyErrorKind.Changed));

        _sut.AfterLock = (conn, tx) => conn.ExecuteAsync("INSERT INTO [ApiKeys] ([Name], [Key]) VALUES ('new', 'csk_other_user')", transaction: tx);
        Assert.ThrowsAsync<EntityNameException>(() => Add("NEW", "csk_x"));
        Assert.That(await Stored(), Is.EqualTo(new[] { "old=csk_plain", Row("shop", "csk_shop") }));
    }

    [Test]
    public async Task NameAndKeyRules()
    {
        var version = Version("shop", "csk_shop");
        await AssertRefused<EntityNameException>(() => Add(" SHOP ", "csk_x"), "An API key named \"shop\" already exists.");
        await AssertRefused<EntityNameException>(() => Change("shop", version, "Old", null), "An API key named \"old\" already exists.");
        await AssertRefused<EntityNameException>(() => Add(" ", "csk_x"), "The name must not be empty.");
        await AssertRefused<EntityNameException>(() => Add(new string('x', 201), "csk_x"), "The name is too long (at most 200 characters).");
        await AssertRefused<ApiKeyException>(() => Add("new", " \t"), "The key must not be empty.");
        await AssertRefused<ApiKeyException>(() => Change("shop", version, null, ""), "The key must not be empty.");
        await AssertRefused<ApiKeyException>(() => Add("new", new string('k', 368)), "The key is too long.");
        // The limit is in bytes.
        await AssertRefused<ApiKeyException>(() => Add("new", new string('æ', 184)), "The key is too long.");
        await AssertRefused<ApiKeyException>(() => Change("shop", version, null, null), "There is nothing to change.");
        await AssertRefused<ApiKeyException>(() => Change("shop", version, "shop ", null), "There is nothing to change.");
    }

    [Test]
    public async Task TheLongestNameAndKey_AreStored()
    {
        var name = new string('x', 200);
        await Add(name, new string('k', 367));

        Assert.That((await _sut.GetApiKey(name, CancellationToken.None))!.Key, Has.Length.EqualTo(367));
        Assert.That((await Stored()).Max(row => row.Length) - name.Length - 1, Is.LessThanOrEqualTo(500));
    }

    [Test]
    public async Task ANameThatOnlyTheDatabaseFindsEqual_IsTaken()
    {
        var conn = await _factory.CreateOpenConnection();
        await using var command = (SqliteCommand)conn.CreateCommand();
        command.Connection!.CreateCollation("IGNORE_DASH", (a, b) => string.CompareOrdinal(a.Replace("-", ""), b.Replace("-", "")));
        await conn.ExecuteAsync("DROP TABLE [ApiKeys]; CREATE TABLE [ApiKeys] ([Name] TEXT NOT NULL COLLATE IGNORE_DASH PRIMARY KEY, [Key] TEXT NOT NULL)");
        await Insert("shop", "csk_shop");

        await AssertRefused<EntityNameException>(() => Add("sh-op", "csk_x"), "An API key named \"shop\" already exists.");
        // Its own name is not another row.
        await Change("shop", Version("shop", "csk_shop"), "sh-op", null);
        Assert.That(await Stored(), Is.EqualTo(new[] { "sh-op=csk_shop" }));
    }

    [Test]
    public async Task AFailedAudit_WritesNothing()
    {
        var before = await Stored();

        Assert.ThrowsAsync<InvalidOperationException>(() => _sut.AddApiKey("new", "csk_new", FailingAudit, CancellationToken.None));
        Assert.ThrowsAsync<InvalidOperationException>(() => _sut.ChangeApiKey("shop", Version("shop", "csk_shop"), "x", "csk_x", FailingAudit, CancellationToken.None));
        Assert.ThrowsAsync<InvalidOperationException>(() => _sut.DeleteApiKey("shop", Version("shop", "csk_shop"), FailingAudit, CancellationToken.None));

        Assert.That(await Stored(), Is.EqualTo(before));
    }
}
