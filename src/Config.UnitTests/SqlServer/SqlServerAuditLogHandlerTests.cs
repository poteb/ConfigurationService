using System;
using System.Threading.Tasks;
using Dapper;
using NUnit.Framework;
using pote.Config.DataProvider.SqlServer;

namespace pote.Config.UnitTests.SqlServer;

/// <summary>
/// Tests for the SqlServer AuditLogHandler against the in-memory SQLite database. The handler's
/// SQL is portable (the time is a parameter, not GETUTCDATE()), so no SQL rewriting is needed.
/// </summary>
[TestFixture]
public class SqlServerAuditLogHandlerTests
{
    private InMemorySqlConnectionFactory _factory = null!;
    private AuditLogHandler _sut = null!;

    [SetUp]
    public void SetUp()
    {
        _factory = new InMemorySqlConnectionFactory();
        _sut = new AuditLogHandler(_factory);
    }

    [TearDown]
    public void TearDown()
    {
        _factory.Dispose();
    }

    [Test]
    public async Task AuditLogConfiguration_InsertsRow()
    {
        await _sut.AuditLogConfiguration("cfg1", "10.0.0.1", "tester", "Insert", "config content");

        var conn = await _factory.CreateOpenConnection();
        var row = await conn.QueryFirstAsync("SELECT * FROM [AuditLog]");
        Assert.AreEqual("Configuration", (string)row.EntityType);
        Assert.AreEqual("cfg1", (string)row.EntityId);
        Assert.AreEqual("10.0.0.1", (string)row.CallerIp);
        Assert.AreEqual("config content", (string)row.Content);
        Assert.AreEqual("tester", (string)row.Username);
        Assert.AreEqual("Insert", (string)row.Action);
        Assert.IsNull((string?)row.TokenName);
    }

    [Test]
    public async Task AuditLogConfiguration_WithTokenName_StoresTokenName()
    {
        await _sut.AuditLogConfiguration("cfg1", "10.0.0.1", "jdoe", "Insert", "config content", "laptop-claude");

        var conn = await _factory.CreateOpenConnection();
        var row = await conn.QueryFirstAsync("SELECT * FROM [AuditLog]");
        Assert.AreEqual("Configuration", (string)row.EntityType);
        Assert.AreEqual("jdoe", (string)row.Username);
        Assert.AreEqual("laptop-claude", (string)row.TokenName);
    }

    [Test]
    public async Task InsertAuditLog_WritesCreatedUtcFromServerClock()
    {
        var before = DateTime.UtcNow.AddSeconds(-1);

        await _sut.AuditLogEnvironment("env1", "10.0.0.2", "tester", "Insert", "env content");

        var conn = await _factory.CreateOpenConnection();
        var created = await conn.ExecuteScalarAsync<DateTime>("SELECT [CreatedUtc] FROM [AuditLog]");
        Assert.That(created, Is.GreaterThanOrEqualTo(before));
        Assert.That(created, Is.LessThanOrEqualTo(DateTime.UtcNow.AddSeconds(1)));
    }

    [Test]
    public async Task AuditLogUser_InsertsRowWithUserEntityType()
    {
        await _sut.AuditLogUser("00000000-0000-0000-0000-000000000001", "10.0.0.9", "admin1", "UserCreated", "anna");

        var conn = await _factory.CreateOpenConnection();
        var row = await conn.QueryFirstAsync("SELECT * FROM [AuditLog]");
        Assert.AreEqual("User", (string)row.EntityType);
        Assert.AreEqual("00000000-0000-0000-0000-000000000001", (string)row.EntityId);
        Assert.AreEqual("admin1", (string)row.Username);
        Assert.AreEqual("UserCreated", (string)row.Action);
        Assert.AreEqual("anna", (string)row.Content);
    }

    [Test]
    public async Task AuditLogToken_InsertsRowWithPersonalAccessTokenEntityType()
    {
        await _sut.AuditLogToken("00000000-0000-0000-0000-000000000002", "10.0.0.9", "jdoe", "TokenRevoked", "revoked by owner");

        var conn = await _factory.CreateOpenConnection();
        var row = await conn.QueryFirstAsync("SELECT * FROM [AuditLog]");
        Assert.AreEqual("PersonalAccessToken", (string)row.EntityType);
        Assert.AreEqual("00000000-0000-0000-0000-000000000002", (string)row.EntityId);
        Assert.AreEqual("jdoe", (string)row.Username);
        Assert.AreEqual("TokenRevoked", (string)row.Action);
        Assert.AreEqual("revoked by owner", (string)row.Content);
    }

    [Test]
    public async Task AuditLogInTransaction_WritesOnGivenTransaction_CommitsWithIt()
    {
        var conn = await _factory.CreateOpenConnection();
        await using (var tx = await conn.BeginTransactionAsync())
        {
            await _sut.AuditLogInTransaction(conn, tx, "Configuration", "h1", "10.0.0.1", "jdoe", "laptop-claude", "Insert", "content");
            await tx.CommitAsync();
        }

        var row = await conn.QueryFirstAsync("SELECT * FROM [AuditLog]");
        Assert.AreEqual("Configuration", (string)row.EntityType);
        Assert.AreEqual("h1", (string)row.EntityId);
        Assert.AreEqual("jdoe", (string)row.Username);
        Assert.AreEqual("laptop-claude", (string)row.TokenName);
        Assert.AreEqual("Insert", (string)row.Action);
        Assert.AreEqual("content", (string)row.Content);
    }

    [Test]
    public async Task AuditLogInTransaction_RollsBackWithTransaction()
    {
        var conn = await _factory.CreateOpenConnection();
        await using (var tx = await conn.BeginTransactionAsync())
        {
            await _sut.AuditLogInTransaction(conn, tx, "Environment", "e1", "10.0.0.1", "admin1", null, "AgentsMayWriteChanged", "on");
            Assert.AreEqual(1, await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM [AuditLog]", transaction: tx));
            await tx.RollbackAsync();
        }

        Assert.AreEqual(0, await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM [AuditLog]"));
    }

    [Test]
    public async Task AuditLogInTransaction_Failure_Throws()
    {
        var conn = await _factory.CreateOpenConnection();
        await using var tx = await conn.BeginTransactionAsync();

        // EntityType is NOT NULL, so the insert fails; the caller must see the failure.
        Assert.CatchAsync(() => _sut.AuditLogInTransaction(conn, tx, null!, "e1", "10.0.0.1", "admin1", null, "AgentsMayWriteChanged", "on"));
    }

    [Test]
    public async Task AuditLogEnvironment_InsertsRow()
    {
        await _sut.AuditLogEnvironment("env1", "10.0.0.2", "tester", "Insert", "env content");

        var conn = await _factory.CreateOpenConnection();
        var row = await conn.QueryFirstAsync("SELECT * FROM [AuditLog]");
        Assert.AreEqual("Environment", (string)row.EntityType);
        Assert.AreEqual("env1", (string)row.EntityId);
    }

    [Test]
    public async Task AuditLogApplication_InsertsRow()
    {
        await _sut.AuditLogApplication("app1", "10.0.0.3", "tester", "Insert", "app content");

        var conn = await _factory.CreateOpenConnection();
        var row = await conn.QueryFirstAsync("SELECT * FROM [AuditLog]");
        Assert.AreEqual("Application", (string)row.EntityType);
        Assert.AreEqual("app1", (string)row.EntityId);
    }

    [Test]
    public async Task AuditLogSettings_InsertsRow()
    {
        await _sut.AuditLogSettings("s1", "10.0.0.4", "tester", "Save", "settings content");

        var conn = await _factory.CreateOpenConnection();
        var row = await conn.QueryFirstAsync("SELECT * FROM [AuditLog]");
        Assert.AreEqual("Settings", (string)row.EntityType);
    }

    [Test]
    public async Task AuditLogApiKeys_InsertsRow()
    {
        await _sut.AuditLogApiKeys("k1", "10.0.0.5", "tester", "Save", "apikeys content");

        var conn = await _factory.CreateOpenConnection();
        var row = await conn.QueryFirstAsync("SELECT * FROM [AuditLog]");
        Assert.AreEqual("ApiKeys", (string)row.EntityType);
    }

    [Test]
    public async Task AuditLogSecrets_InsertsRow()
    {
        await _sut.AuditLogSecrets("sec1", "10.0.0.6", "tester", "Insert", "secret content");

        var conn = await _factory.CreateOpenConnection();
        var row = await conn.QueryFirstAsync("SELECT * FROM [AuditLog]");
        Assert.AreEqual("Secrets", (string)row.EntityType);
        Assert.AreEqual("sec1", (string)row.EntityId);
    }

    [Test]
    public async Task MultipleAuditLogs_InsertMultipleRows()
    {
        await _sut.AuditLogConfiguration("c1", "ip1", "u1", "Insert", "content1");
        await _sut.AuditLogEnvironment("e1", "ip2", "u2", "Insert", "content2");

        var conn = await _factory.CreateOpenConnection();
        var count = await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM [AuditLog]");
        Assert.AreEqual(2, count);
    }
}
