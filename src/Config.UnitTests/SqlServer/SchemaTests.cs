using System;
using System.Linq;
using System.Threading.Tasks;
using Dapper;
using Microsoft.Data.Sqlite;
using NUnit.Framework;
using pote.Config.DbModel;

namespace pote.Config.UnitTests.SqlServer;

/// <summary>
/// Checks the SQLite test schema for the DARK-47 columns and tables: each new column takes a
/// value and reads it back through Dapper, and the defaults match the SQL Server scripts.
/// </summary>
[TestFixture]
public class SchemaTests
{
    private InMemorySqlConnectionFactory _factory = null!;

    [SetUp]
    public void SetUp()
    {
        _factory = new InMemorySqlConnectionFactory();
    }

    [TearDown]
    public void TearDown()
    {
        _factory.Dispose();
    }

    [Test]
    public async Task Environments_AgentsMayWrite_DefaultsToFalse_AndRoundTrips()
    {
        var conn = await _factory.CreateOpenConnection();
        await conn.ExecuteAsync("INSERT INTO [Environments] ([Id], [Name]) VALUES ('e1', 'Dev')");
        await conn.ExecuteAsync("INSERT INTO [Environments] ([Id], [Name], [AgentsMayWrite]) VALUES ('e2', 'Test', 1)");

        var rows = (await conn.QueryAsync<DbModel.Environment>(
            "SELECT [Id], [Name], [AgentsMayWrite] FROM [Environments] ORDER BY [Id]")).ToList();

        Assert.That(rows, Has.Count.EqualTo(2));
        Assert.That(rows[0].AgentsMayWrite, Is.False);
        Assert.That(rows[1].AgentsMayWrite, Is.True);
    }

    [Test]
    public async Task ConfigurationHeaders_VersionDefaultsToZero_AndAuthorColumnsAreNull()
    {
        var conn = await _factory.CreateOpenConnection();
        await conn.ExecuteAsync("INSERT INTO [ConfigurationHeaders] ([Id], [Name]) VALUES ('h1', 'Base')");

        var header = await conn.QuerySingleAsync<ConfigurationHeader>(
            "SELECT [Id], [Name], [Version], [UpdatedBy], [UpdatedByToken], [ChangeNote] FROM [ConfigurationHeaders] WHERE [Id] = 'h1'");

        Assert.That(header.Version, Is.EqualTo(0));
        Assert.That(header.UpdatedBy, Is.Null);
        Assert.That(header.UpdatedByToken, Is.Null);
        Assert.That(header.ChangeNote, Is.Null);
    }

    [Test]
    public async Task ConfigurationHeaders_VersionAndAuthorColumns_RoundTrip()
    {
        var conn = await _factory.CreateOpenConnection();
        await conn.ExecuteAsync(
            "INSERT INTO [ConfigurationHeaders] ([Id], [Name], [Version], [UpdatedBy], [UpdatedByToken], [ChangeNote]) " +
            "VALUES (@Id, @Name, @Version, @UpdatedBy, @UpdatedByToken, @ChangeNote)",
            new { Id = "h1", Name = "Base", Version = 7, UpdatedBy = "alice", UpdatedByToken = "laptop", ChangeNote = "raise timeout" });

        var header = await conn.QuerySingleAsync<ConfigurationHeader>(
            "SELECT [Id], [Name], [Version], [UpdatedBy], [UpdatedByToken], [ChangeNote] FROM [ConfigurationHeaders] WHERE [Id] = 'h1'");

        Assert.That(header.Version, Is.EqualTo(7));
        Assert.That(header.UpdatedBy, Is.EqualTo("alice"));
        Assert.That(header.UpdatedByToken, Is.EqualTo("laptop"));
        Assert.That(header.ChangeNote, Is.EqualTo("raise timeout"));
    }

    [Test]
    public async Task AuditLog_TokenName_RoundTrips()
    {
        var conn = await _factory.CreateOpenConnection();
        await conn.ExecuteAsync(
            "INSERT INTO [AuditLog] ([EntityType], [EntityId], [CallerIp], [Content], [TokenName]) " +
            "VALUES ('Configuration', 'h1', '127.0.0.1', '', @TokenName)",
            new { TokenName = "laptop" });
        await conn.ExecuteAsync(
            "INSERT INTO [AuditLog] ([EntityType], [EntityId], [CallerIp], [Content]) " +
            "VALUES ('Configuration', 'h2', '127.0.0.1', '')");

        var names = (await conn.QueryAsync<string?>("SELECT [TokenName] FROM [AuditLog] ORDER BY [Id]")).ToList();

        Assert.That(names, Is.EqualTo(new string?[] { "laptop", null }));
    }

    [Test]
    public async Task PersonalAccessTokens_RoundTrip_IncludingGuids()
    {
        var conn = await _factory.CreateOpenConnection();
        var user = new User { Id = Guid.NewGuid(), Username = "alice", PasswordHash = "x", Role = UserRoles.User };
        await InsertUser(conn, user);
        var token = new PersonalAccessToken
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            Name = "laptop",
            TokenHash = Enumerable.Range(0, 32).Select(i => (byte)i).ToArray(),
            Scope = TokenScopes.ReadWrite,
            CreatedUtc = new DateTime(2026, 12, 9, 10, 0, 0, DateTimeKind.Utc),
            ExpiresUtc = new DateTime(2027, 3, 9, 10, 0, 0, DateTimeKind.Utc),
        };
        await InsertToken(conn, token);

        var read = await conn.QuerySingleAsync<PersonalAccessToken>(
            "SELECT * FROM [PersonalAccessTokens] WHERE [Id] = @Id", new { token.Id });

        Assert.That(read.Id, Is.EqualTo(token.Id));
        Assert.That(read.UserId, Is.EqualTo(user.Id));
        Assert.That(read.Name, Is.EqualTo("laptop"));
        Assert.That(read.TokenHash, Is.EqualTo(token.TokenHash));
        Assert.That(read.Scope, Is.EqualTo(TokenScopes.ReadWrite));
        Assert.That(read.CreatedUtc, Is.EqualTo(token.CreatedUtc));
        Assert.That(read.ExpiresUtc, Is.EqualTo(token.ExpiresUtc));
        Assert.That(read.LastUsedUtc, Is.Null);
    }

    [Test]
    public async Task Users_Guid_RoundTrips()
    {
        var conn = await _factory.CreateOpenConnection();
        var user = new User { Id = Guid.NewGuid(), Username = "alice", PasswordHash = "x", Role = UserRoles.Admin };
        await InsertUser(conn, user);

        var read = await conn.QuerySingleAsync<User>("SELECT * FROM [Users] WHERE [Id] = @Id", new { user.Id });

        Assert.That(read.Id, Is.EqualTo(user.Id));
        Assert.That(read.Role, Is.EqualTo(UserRoles.Admin));
        Assert.That(read.Deleted, Is.False);
    }

    [Test]
    public async Task PersonalAccessTokens_NameIsUniquePerUser_CaseInsensitive()
    {
        var conn = await _factory.CreateOpenConnection();
        var user = new User { Id = Guid.NewGuid(), Username = "alice", PasswordHash = "x" };
        await InsertUser(conn, user);
        await InsertToken(conn, NewToken(user.Id, "laptop", 1));

        Assert.ThrowsAsync<SqliteException>(() => InsertToken(conn, NewToken(user.Id, "LAPTOP", 2)));
    }

    [Test]
    public async Task PersonalAccessTokens_TokenHashIsUnique()
    {
        var conn = await _factory.CreateOpenConnection();
        var user = new User { Id = Guid.NewGuid(), Username = "alice", PasswordHash = "x" };
        await InsertUser(conn, user);
        await InsertToken(conn, NewToken(user.Id, "laptop", 1));

        Assert.ThrowsAsync<SqliteException>(() => InsertToken(conn, NewToken(user.Id, "desktop", 1)));
    }

    private static PersonalAccessToken NewToken(Guid userId, string name, byte hashSeed) => new()
    {
        Id = Guid.NewGuid(),
        UserId = userId,
        Name = name,
        TokenHash = Enumerable.Repeat(hashSeed, 32).ToArray(),
        Scope = TokenScopes.Read,
        ExpiresUtc = DateTime.UtcNow.AddDays(90),
    };

    private static Task InsertUser(System.Data.Common.DbConnection conn, User user) => conn.ExecuteAsync(
        "INSERT INTO [Users] ([Id], [Username], [PasswordHash], [Role]) VALUES (@Id, @Username, @PasswordHash, @Role)",
        user);

    private static Task InsertToken(System.Data.Common.DbConnection conn, PersonalAccessToken token) => conn.ExecuteAsync(
        "INSERT INTO [PersonalAccessTokens] ([Id], [UserId], [Name], [TokenHash], [Scope], [CreatedUtc], [ExpiresUtc], [LastUsedUtc]) " +
        "VALUES (@Id, @UserId, @Name, @TokenHash, @Scope, @CreatedUtc, @ExpiresUtc, @LastUsedUtc)",
        token);
}
