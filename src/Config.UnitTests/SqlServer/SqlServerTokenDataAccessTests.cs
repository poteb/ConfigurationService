using System;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Dapper;
using NUnit.Framework;
using pote.Config.DataProvider.Interfaces;
using pote.Config.DbModel;

namespace pote.Config.UnitTests.SqlServer;

/// <summary>Personal Access Token storage in the SQL Server <c>UserDataAccess</c>, run on SQLite.</summary>
[TestFixture]
public class SqlServerTokenDataAccessTests
{
    private InMemorySqlConnectionFactory _factory = null!;
    private SqliteUserDataAccess _sut = null!;
    private static readonly CancellationToken Ct = CancellationToken.None;

    [SetUp]
    public void SetUp()
    {
        _factory = new InMemorySqlConnectionFactory();
        _sut = new SqliteUserDataAccess(_factory);
    }

    [TearDown]
    public void TearDown()
    {
        _factory.Dispose();
    }

    private async Task<User> AddUser(string username, string role = UserRoles.User, bool isGuest = false, bool deleted = false)
    {
        var user = new User { Username = username, PasswordHash = "x", Role = role, IsGuest = isGuest, Deleted = deleted };
        await _sut.InsertUser(user, Ct);
        return user;
    }

    private static PersonalAccessToken NewToken(Guid userId, string name, DateTime? expiresUtc = null) => new()
    {
        UserId = userId,
        Name = name,
        TokenHash = RandomNumberGenerator.GetBytes(32),
        Scope = TokenScopes.Read,
        CreatedUtc = DateTime.UtcNow,
        ExpiresUtc = expiresUtc ?? DateTime.UtcNow.AddDays(30)
    };

    private async Task<int> CountRows(string table)
    {
        var conn = await _factory.CreateOpenConnection();
        return await conn.ExecuteScalarAsync<int>($"SELECT COUNT(*) FROM [{table}]");
    }

    #region InsertToken / GetTokenUser

    [Test]
    public async Task InsertToken_ThenGetTokenUser_ByHash_ReturnsTokenAndLiveUser()
    {
        var user = await AddUser("anna", UserRoles.Admin);
        var token = NewToken(user.Id, "laptop");
        token.Scope = TokenScopes.ReadWrite;

        var result = await _sut.InsertToken(token, 10, Ct);
        var found = await _sut.GetTokenUser(token.TokenHash, DateTime.UtcNow, Ct);

        Assert.AreEqual(TokenInsertResult.Created, result);
        Assert.IsNotNull(found);
        Assert.AreEqual(token.Id, found!.TokenId);
        Assert.AreEqual("laptop", found.TokenName);
        Assert.AreEqual(TokenScopes.ReadWrite, found.Scope);
        CollectionAssert.AreEqual(token.TokenHash, found.TokenHash);
        Assert.AreEqual(user.Id, found.UserId);
        Assert.AreEqual("anna", found.Username);
        Assert.AreEqual(UserRoles.Admin, found.Role);
    }

    [Test]
    public async Task GetTokenUser_UnknownHash_ReturnsNull()
    {
        var user = await AddUser("anna");
        await _sut.InsertToken(NewToken(user.Id, "laptop"), 10, Ct);

        Assert.IsNull(await _sut.GetTokenUser(RandomNumberGenerator.GetBytes(32), DateTime.UtcNow, Ct));
    }

    [Test]
    public async Task GetTokenUser_Expired_ReturnsNull()
    {
        var user = await AddUser("anna");
        var token = NewToken(user.Id, "laptop", DateTime.UtcNow.AddMinutes(-1));
        await _sut.InsertToken(token, 10, Ct);

        Assert.IsNull(await _sut.GetTokenUser(token.TokenHash, DateTime.UtcNow, Ct));
    }

    [Test]
    public async Task GetTokenUser_UserSoftDeleted_ReturnsNull()
    {
        var user = await AddUser("anna");
        var token = NewToken(user.Id, "laptop");
        await _sut.InsertToken(token, 10, Ct);
        // Flag only (no token cleanup), so the join alone must reject the token.
        var conn = await _factory.CreateOpenConnection();
        await conn.ExecuteAsync("UPDATE [Users] SET [Deleted] = 1 WHERE [Id] = @id", new { id = user.Id });

        Assert.IsNull(await _sut.GetTokenUser(token.TokenHash, DateTime.UtcNow, Ct));
    }

    [Test]
    public async Task GetTokenUser_GuestUser_ReturnsNull()
    {
        var guest = await AddUser("guest", UserRoles.Admin, isGuest: true);
        var token = NewToken(guest.Id, "laptop");
        var conn = await _factory.CreateOpenConnection();
        await conn.ExecuteAsync(
            "INSERT INTO [PersonalAccessTokens] ([Id], [UserId], [Name], [TokenHash], [Scope], [CreatedUtc], [ExpiresUtc]) VALUES (@Id, @UserId, @Name, @TokenHash, @Scope, @CreatedUtc, @ExpiresUtc)",
            token);

        Assert.IsNull(await _sut.GetTokenUser(token.TokenHash, DateTime.UtcNow, Ct));
    }

    [Test]
    public async Task InsertToken_UserSoftDeleted_UserNotLive()
    {
        var user = await AddUser("anna", deleted: true);

        var result = await _sut.InsertToken(NewToken(user.Id, "laptop"), 10, Ct);

        Assert.AreEqual(TokenInsertResult.UserNotLive, result);
        Assert.AreEqual(0, await CountRows("PersonalAccessTokens"));
    }

    [Test]
    public async Task InsertToken_Guest_UserNotLive()
    {
        var guest = await AddUser("guest", UserRoles.Admin, isGuest: true);

        var result = await _sut.InsertToken(NewToken(guest.Id, "laptop"), 10, Ct);

        Assert.AreEqual(TokenInsertResult.UserNotLive, result);
        Assert.AreEqual(0, await CountRows("PersonalAccessTokens"));
    }

    [Test]
    public async Task InsertToken_MissingUser_UserNotLive()
    {
        var result = await _sut.InsertToken(NewToken(Guid.NewGuid(), "laptop"), 10, Ct);

        Assert.AreEqual(TokenInsertResult.UserNotLive, result);
    }

    [Test]
    public async Task InsertToken_AtLimit_LimitReached()
    {
        var user = await AddUser("anna");
        await _sut.InsertToken(NewToken(user.Id, "one"), 2, Ct);
        await _sut.InsertToken(NewToken(user.Id, "two"), 2, Ct);

        var result = await _sut.InsertToken(NewToken(user.Id, "three"), 2, Ct);

        Assert.AreEqual(TokenInsertResult.LimitReached, result);
        Assert.AreEqual(2, await CountRows("PersonalAccessTokens"));
    }

    [Test]
    public async Task InsertToken_ExpiredTokensCountTowardTheLimit()
    {
        var user = await AddUser("anna");
        await _sut.InsertToken(NewToken(user.Id, "old", DateTime.UtcNow.AddDays(-1)), 1, Ct);

        var result = await _sut.InsertToken(NewToken(user.Id, "new"), 1, Ct);

        Assert.AreEqual(TokenInsertResult.LimitReached, result);
    }

    [Test]
    public async Task InsertToken_DuplicateNameCaseInsensitive_NameTaken()
    {
        var user = await AddUser("anna");
        await _sut.InsertToken(NewToken(user.Id, "Laptop"), 10, Ct);

        var result = await _sut.InsertToken(NewToken(user.Id, "lAPTOP"), 10, Ct);

        Assert.AreEqual(TokenInsertResult.NameTaken, result);
        Assert.AreEqual(1, await CountRows("PersonalAccessTokens"));
    }

    [Test]
    public async Task InsertToken_SameNameForAnotherUser_Created()
    {
        var anna = await AddUser("anna");
        var bob = await AddUser("bob");
        await _sut.InsertToken(NewToken(anna.Id, "laptop"), 10, Ct);

        var result = await _sut.InsertToken(NewToken(bob.Id, "laptop"), 10, Ct);

        Assert.AreEqual(TokenInsertResult.Created, result);
    }

    #endregion

    #region RegenerateToken

    [Test]
    public async Task RegenerateToken_KeepsIdAndOldHashStopsMatching()
    {
        var user = await AddUser("anna");
        var token = NewToken(user.Id, "laptop");
        await _sut.InsertToken(token, 10, Ct);
        await _sut.TouchTokenLastUsed(token.Id, DateTime.UtcNow, Ct);
        var newHash = RandomNumberGenerator.GetBytes(32);
        var newExpiry = DateTime.UtcNow.AddDays(60);

        var ok = await _sut.RegenerateToken(token.Id, user.Id, newHash, newExpiry, Ct);

        Assert.IsTrue(ok);
        Assert.IsNull(await _sut.GetTokenUser(token.TokenHash, DateTime.UtcNow, Ct));
        var found = await _sut.GetTokenUser(newHash, DateTime.UtcNow, Ct);
        Assert.IsNotNull(found);
        Assert.AreEqual(token.Id, found!.TokenId);
        Assert.AreEqual("laptop", found.TokenName);
        var stored = await _sut.GetToken(token.Id, Ct);
        Assert.IsNull(stored!.LastUsedUtc);
        Assert.AreEqual(newExpiry, stored.ExpiresUtc);
    }

    [Test]
    public async Task RegenerateToken_ExpiredToken_Works()
    {
        var user = await AddUser("anna");
        var token = NewToken(user.Id, "laptop", DateTime.UtcNow.AddDays(-5));
        await _sut.InsertToken(token, 10, Ct);
        var newHash = RandomNumberGenerator.GetBytes(32);

        var ok = await _sut.RegenerateToken(token.Id, user.Id, newHash, DateTime.UtcNow.AddDays(30), Ct);

        Assert.IsTrue(ok);
        Assert.IsNotNull(await _sut.GetTokenUser(newHash, DateTime.UtcNow, Ct));
    }

    [Test]
    public async Task RegenerateToken_AnotherUsersToken_ReturnsFalse()
    {
        var anna = await AddUser("anna");
        var bob = await AddUser("bob");
        var token = NewToken(anna.Id, "laptop");
        await _sut.InsertToken(token, 10, Ct);

        var ok = await _sut.RegenerateToken(token.Id, bob.Id, RandomNumberGenerator.GetBytes(32), DateTime.UtcNow.AddDays(30), Ct);

        Assert.IsFalse(ok);
        Assert.IsNotNull(await _sut.GetTokenUser(token.TokenHash, DateTime.UtcNow, Ct));
    }

    [Test]
    public async Task RegenerateToken_OwnerSoftDeleted_ReturnsFalse()
    {
        var user = await AddUser("anna");
        var token = NewToken(user.Id, "laptop");
        await _sut.InsertToken(token, 10, Ct);
        var conn = await _factory.CreateOpenConnection();
        await conn.ExecuteAsync("UPDATE [Users] SET [Deleted] = 1 WHERE [Id] = @id", new { id = user.Id });
        var newHash = RandomNumberGenerator.GetBytes(32);

        var ok = await _sut.RegenerateToken(token.Id, user.Id, newHash, DateTime.UtcNow.AddDays(30), Ct);

        Assert.IsFalse(ok);
        var stored = await conn.ExecuteScalarAsync<byte[]>("SELECT [TokenHash] FROM [PersonalAccessTokens] WHERE [Id] = @id", new { id = token.Id });
        CollectionAssert.AreEqual(token.TokenHash, stored);
    }

    #endregion

    #region Lists, get, delete

    [Test]
    public async Task GetTokensForUser_ReturnsOnlyOwnTokens_IncludingExpired()
    {
        var anna = await AddUser("anna");
        var bob = await AddUser("bob");
        await _sut.InsertToken(NewToken(anna.Id, "laptop"), 10, Ct);
        await _sut.InsertToken(NewToken(anna.Id, "old", DateTime.UtcNow.AddDays(-1)), 10, Ct);
        await _sut.InsertToken(NewToken(bob.Id, "desktop"), 10, Ct);

        var tokens = await _sut.GetTokensForUser(anna.Id, Ct);

        CollectionAssert.AreEquivalent(new[] { "laptop", "old" }, tokens.Select(t => t.Name).ToArray());
        Assert.IsTrue(tokens.All(t => t.UserId == anna.Id));
    }

    [Test]
    public async Task GetAllTokens_IncludesOwnerUsername()
    {
        var anna = await AddUser("anna");
        var bob = await AddUser("bob");
        var annaToken = NewToken(anna.Id, "laptop");
        await _sut.InsertToken(annaToken, 10, Ct);
        await _sut.InsertToken(NewToken(bob.Id, "desktop"), 10, Ct);

        var all = await _sut.GetAllTokens(Ct);

        Assert.AreEqual(2, all.Count);
        var row = all.Single(t => t.Id == annaToken.Id);
        Assert.AreEqual("laptop", row.Name);
        Assert.AreEqual("anna", row.Owner);
        Assert.AreEqual(anna.Id, row.UserId);
    }

    [Test]
    public async Task GetToken_ReturnsRow_OrNull()
    {
        var user = await AddUser("anna");
        var token = NewToken(user.Id, "laptop");
        await _sut.InsertToken(token, 10, Ct);

        var found = await _sut.GetToken(token.Id, Ct);

        Assert.AreEqual("laptop", found!.Name);
        Assert.AreEqual(user.Id, found.UserId);
        Assert.IsNull(await _sut.GetToken(Guid.NewGuid(), Ct));
    }

    [Test]
    public async Task DeleteToken_RemovesRow_ReturnsWhetherDeleted()
    {
        var user = await AddUser("anna");
        var token = NewToken(user.Id, "laptop");
        await _sut.InsertToken(token, 10, Ct);

        Assert.IsTrue(await _sut.DeleteToken(token.Id, Ct));
        Assert.IsFalse(await _sut.DeleteToken(token.Id, Ct));
        Assert.IsNull(await _sut.GetTokenUser(token.TokenHash, DateTime.UtcNow, Ct));
    }

    [Test]
    public async Task DeleteTokensForUser_RemovesOnlyThatUsersTokens()
    {
        var anna = await AddUser("anna");
        var bob = await AddUser("bob");
        await _sut.InsertToken(NewToken(anna.Id, "a1"), 10, Ct);
        await _sut.InsertToken(NewToken(anna.Id, "a2"), 10, Ct);
        await _sut.InsertToken(NewToken(bob.Id, "b1"), 10, Ct);

        await _sut.DeleteTokensForUser(anna.Id, Ct);

        Assert.AreEqual(0, (await _sut.GetTokensForUser(anna.Id, Ct)).Count);
        Assert.AreEqual(1, (await _sut.GetTokensForUser(bob.Id, Ct)).Count);
    }

    #endregion

    #region TouchTokenLastUsed

    [Test]
    public async Task TouchTokenLastUsed_UpdatesAtMostOncePerMinute()
    {
        var user = await AddUser("anna");
        var token = NewToken(user.Id, "laptop");
        await _sut.InsertToken(token, 10, Ct);
        var t0 = new DateTime(2026, 12, 9, 10, 0, 0, DateTimeKind.Utc);

        await _sut.TouchTokenLastUsed(token.Id, t0, Ct);
        Assert.AreEqual(t0, (await _sut.GetToken(token.Id, Ct))!.LastUsedUtc);

        await _sut.TouchTokenLastUsed(token.Id, t0.AddSeconds(30), Ct);
        Assert.AreEqual(t0, (await _sut.GetToken(token.Id, Ct))!.LastUsedUtc);

        await _sut.TouchTokenLastUsed(token.Id, t0.AddMinutes(2), Ct);
        Assert.AreEqual(t0.AddMinutes(2), (await _sut.GetToken(token.Id, Ct))!.LastUsedUtc);
    }

    #endregion

    #region CleanupExpiredTokens

    [Test]
    public async Task CleanupExpiredTokens_DeletesOnlyTokensExpiredBeforeTheCutoff()
    {
        var user = await AddUser("anna");
        var cutoff = new DateTime(2026, 12, 9, 10, 0, 0, DateTimeKind.Utc);
        var old = NewToken(user.Id, "old", cutoff.AddDays(-1));
        var justBefore = NewToken(user.Id, "just-before", cutoff.AddSeconds(-1));
        var atCutoff = NewToken(user.Id, "at-cutoff", cutoff);
        var live = NewToken(user.Id, "live", cutoff.AddDays(30));
        foreach (var token in new[] { old, justBefore, atCutoff, live })
            await _sut.InsertToken(token, 10, Ct);

        await _sut.CleanupExpiredTokens(cutoff, Ct);

        CollectionAssert.AreEquivalent(new[] { "at-cutoff", "live" }, (await _sut.GetTokensForUser(user.Id, Ct)).Select(t => t.Name));
    }

    #endregion

    #region User delete and credential revocation

    [Test]
    public async Task SoftDeleteUser_RemovesTokens()
    {
        await AddUser("admin1", UserRoles.Admin);
        var user = await AddUser("anna");
        var token = NewToken(user.Id, "laptop");
        await _sut.InsertToken(token, 10, Ct);

        var deleted = await _sut.SoftDeleteUser(user.Id, Ct);

        Assert.IsTrue(deleted);
        Assert.AreEqual(1, _sut.AdminRailLockCount);
        Assert.AreEqual(0, await CountRows("PersonalAccessTokens"));
        // Restore does not bring tokens back.
        await _sut.RestoreUser(user.Id, Ct);
        Assert.IsNull(await _sut.GetTokenUser(token.TokenHash, DateTime.UtcNow, Ct));
    }

    [Test]
    public async Task SoftDeleteUser_LastAdmin_IsBlockedAndKeepsTokens()
    {
        var admin = await AddUser("admin1", UserRoles.Admin);
        await _sut.InsertToken(NewToken(admin.Id, "laptop"), 10, Ct);

        var deleted = await _sut.SoftDeleteUser(admin.Id, Ct);

        Assert.IsFalse(deleted);
        Assert.AreEqual(1, await CountRows("PersonalAccessTokens"));
    }

    [Test]
    public async Task InsertToken_AfterSoftDelete_UserNotLive_SoNoTokenOutlivesTheDelete()
    {
        await AddUser("admin1", UserRoles.Admin);
        var user = await AddUser("anna");
        await _sut.SoftDeleteUser(user.Id, Ct);

        var result = await _sut.InsertToken(NewToken(user.Id, "laptop"), 10, Ct);
        await _sut.RestoreUser(user.Id, Ct);

        Assert.AreEqual(TokenInsertResult.UserNotLive, result);
        Assert.AreEqual(0, (await _sut.GetTokensForUser(user.Id, Ct)).Count);
    }

    [Test]
    public async Task RevokeCredentialsForUser_DeletesSessionsAndTokens()
    {
        var anna = await AddUser("anna");
        var bob = await AddUser("bob");
        await _sut.InsertSession(new Session { Token = "s1", UserId = anna.Id, ExpiresUtc = DateTime.UtcNow.AddHours(1) }, Ct);
        await _sut.InsertSession(new Session { Token = "s2", UserId = bob.Id, ExpiresUtc = DateTime.UtcNow.AddHours(1) }, Ct);
        await _sut.InsertToken(NewToken(anna.Id, "laptop"), 10, Ct);
        await _sut.InsertToken(NewToken(bob.Id, "desktop"), 10, Ct);

        await _sut.RevokeCredentialsForUser(anna.Id, Ct);

        Assert.AreEqual(1, await CountRows("Sessions"));
        Assert.AreEqual(1, await CountRows("PersonalAccessTokens"));
        Assert.AreEqual(1, (await _sut.GetTokensForUser(bob.Id, Ct)).Count);
    }

    [Test]
    public async Task RevokeCredentialsForUser_TokenDeleteFails_SessionDeleteIsRolledBack()
    {
        var anna = await AddUser("anna");
        await _sut.InsertSession(new Session { Token = "s1", UserId = anna.Id, ExpiresUtc = DateTime.UtcNow.AddHours(1) }, Ct);
        var conn = await _factory.CreateOpenConnection();
        await conn.ExecuteAsync("DROP TABLE [PersonalAccessTokens]");

        Assert.ThrowsAsync<Microsoft.Data.Sqlite.SqliteException>(() => _sut.RevokeCredentialsForUser(anna.Id, Ct));

        Assert.AreEqual(1, await CountRows("Sessions"));
    }

    #endregion
}
