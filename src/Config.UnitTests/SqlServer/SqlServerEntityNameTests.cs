using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Dapper;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;
using pote.Config.DataProvider.Interfaces;
using pote.Config.DataProvider.SqlServer;
using pote.Config.DbModel;
using pote.Config.Shared;
using Environment = pote.Config.DbModel.Environment;

namespace pote.Config.UnitTests.SqlServer;

/// <summary>The name rule (<see cref="EntityNames"/>) in the two upserts of the SQL Server provider.</summary>
[TestFixture("Applications")]
[TestFixture("Environments")]
public class SqlServerEntityNameTests
{
    private readonly string _table;
    private InMemorySqlConnectionFactory _factory = null!;
    private HookedProvider _sut = null!;

    public SqlServerEntityNameTests(string table) => _table = table;

    private sealed class HookedProvider : SqliteAdminDataProvider
    {
        public HookedProvider(SqlConnectionFactory factory) : base(factory, new ApplicationDataAccess(factory), new EnvironmentDataAccess(factory),
            new SecretDataAccess(factory), new EncryptionSettings(), NullLogger<AdminDataProvider>.Instance)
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
    public void SetUp()
    {
        _factory = new InMemorySqlConnectionFactory();
        _sut = new HookedProvider(_factory);
    }

    [TearDown]
    public void TearDown() => _factory.Dispose();

    private Task Save(string id, string name) => _table == "Applications"
        ? _sut.UpsertApplication(new Application { Id = id, Name = name }, CancellationToken.None)
        : _sut.UpsertEnvironment(new Environment { Id = id, Name = name }, CancellationToken.None);

    private async Task Store(params (string Id, string Name)[] rows)
    {
        var conn = await _factory.CreateOpenConnection();
        foreach (var (id, name) in rows)
            await conn.ExecuteAsync($"INSERT INTO [{_table}] ([Id], [Name]) VALUES (@id, @name)", new { id, name });
    }

    private async Task<List<(string Id, string Name)>> Rows()
    {
        var conn = await _factory.CreateOpenConnection();
        return (await conn.QueryAsync<(string, string)>($"SELECT [Id], [Name] FROM [{_table}] ORDER BY [Id]")).ToList();
    }

    [Test]
    public async Task NewAndChangedName_StoredTrimmed()
    {
        await Save("1", " Shop ");
        await Save("2", "Billing");
        await Save("2", "\tOrders");

        Assert.That(await Rows(), Is.EqualTo(new[] { ("1", "Shop"), ("2", "Orders") }));
    }

    [TestCase("3", " sHOP ", EntityNameErrorKind.Taken)]
    [TestCase("2", "shop", EntityNameErrorKind.Taken)]
    [TestCase("3", " ", EntityNameErrorKind.Empty)]
    [TestCase("2", "", EntityNameErrorKind.Empty)]
    public async Task Refused_NothingWritten(string id, string name, EntityNameErrorKind kind)
    {
        await Store(("1", "Shop"), ("2", "Billing"));

        var ex = Assert.ThrowsAsync<EntityNameException>(() => Save(id, name))!;

        Assert.That(ex.Kind, Is.EqualTo(kind));
        Assert.That(await Rows(), Is.EqualTo(new[] { ("1", "Shop"), ("2", "Billing") }));
    }

    [Test]
    public async Task SaveOfAllRows_WithOldBadNames_ChangesNoOtherName()
    {
        var old = new[] { ("1", "Shop"), ("2", "shop"), ("3", "Shop "), ("4", ""), ("5", "Billing") };
        await Store(old);

        foreach (var (id, name) in old.SkipLast(1))
            await Save(id, name);
        await Save("5", "Orders");

        Assert.That(await Rows(), Is.EqualTo(old.SkipLast(1).Append(("5", "Orders"))));
    }

    [Test]
    public async Task NameStoredByAnotherSaveBeforeTheLock_Refused()
    {
        _sut.AfterLock = (conn, tx) => conn.ExecuteAsync($"INSERT INTO [{_table}] ([Id], [Name]) VALUES ('1', 'Shop')", transaction: tx);

        var ex = Assert.ThrowsAsync<EntityNameException>(() => Save("2", "Shop"))!;

        Assert.That(ex.Kind, Is.EqualTo(EntityNameErrorKind.Taken));
        Assert.That(await Rows(), Is.Empty, "the transaction of the refused save is rolled back");
    }
}
