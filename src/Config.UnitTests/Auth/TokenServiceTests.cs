using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using NSubstitute;
using NUnit.Framework;
using pote.Config.Admin.Api.Auth;
using pote.Config.DataProvider.Interfaces;
using pote.Config.DbModel;

namespace pote.Config.UnitTests.Auth;

[TestFixture]
public class TokenServiceTests
{
    private IUserDataAccess _users = null!;
    private IAuditLogHandler _audit = null!;
    private TokenEvents _events = null!;
    private List<Guid> _invalidated = null!;
    private TokenService _sut = null!;

    private static readonly Guid UserId = Guid.NewGuid();
    private const string Ip = "10.0.0.1";
    private static readonly CancellationToken Ct = CancellationToken.None;
    private const string Session = "session-token";

    [SetUp]
    public void SetUp()
    {
        _users = Substitute.For<IUserDataAccess>();
        _audit = Substitute.For<IAuditLogHandler>();
        _events = new TokenEvents(Substitute.For<ILogger<TokenEvents>>());
        _invalidated = new List<Guid>();
        _events.TokenInvalidated += id => _invalidated.Add(id);
        _users.InsertToken(Arg.Any<PersonalAccessToken>(), Arg.Any<int>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(TokenInsertResult.Created);
        _sut = new TokenService(_users, _audit, _events, Substitute.For<ILogger<TokenService>>());
    }

    private PersonalAccessToken? CapturedInsert()
    {
        PersonalAccessToken? captured = null;
        foreach (var call in _users.ReceivedCalls())
            if (call.GetMethodInfo().Name == nameof(IUserDataAccess.InsertToken))
                captured = (PersonalAccessToken)call.GetArguments()[0]!;
        return captured;
    }

    // ---------- Create ----------

    [Test]
    public async Task Create_Valid_StoresOnlyTheHashAndReturnsTheValue()
    {
        var result = await _sut.Create(UserId, "anna", Session, "  laptop  ", TokenScopes.ReadWrite, null, Ip, Ct);

        Assert.AreEqual(TokenResultStatus.Ok, result.Status);
        StringAssert.StartsWith("cpat_", result.Value);
        var stored = CapturedInsert()!;
        CollectionAssert.AreEqual(TokenFormat.Hash(result.Value!), stored.TokenHash);
        Assert.AreEqual(UserId, stored.UserId);
        Assert.AreEqual("laptop", stored.Name);
        Assert.AreEqual(TokenScopes.ReadWrite, stored.Scope);
        Assert.AreEqual(stored.Id, result.Id);
        Assert.AreEqual("laptop", result.Name);
        Assert.AreEqual(TokenScopes.ReadWrite, result.Scope);
        Assert.AreEqual(stored.ExpiresUtc, result.ExpiresUtc);
        await _users.Received(1).InsertToken(Arg.Any<PersonalAccessToken>(), TokenService.MaxTokensPerUser, Session, Arg.Any<CancellationToken>());
        Assert.AreEqual(10, TokenService.MaxTokensPerUser);
    }

    [Test]
    public async Task Create_NoExpiry_Defaults30Days()
    {
        var result = await _sut.Create(UserId, "anna", Session, "laptop", TokenScopes.Read, null, Ip, Ct);

        Assert.That(result.ExpiresUtc, Is.EqualTo(DateTime.UtcNow.AddDays(30)).Within(TimeSpan.FromMinutes(1)));
    }

    [TestCase(1)]
    [TestCase(90)]
    public async Task Create_ExpiryAtTheEdges_Ok(int days)
    {
        var result = await _sut.Create(UserId, "anna", Session, "laptop", TokenScopes.Read, days, Ip, Ct);

        Assert.AreEqual(TokenResultStatus.Ok, result.Status);
        Assert.That(result.ExpiresUtc, Is.EqualTo(DateTime.UtcNow.AddDays(days)).Within(TimeSpan.FromMinutes(1)));
    }

    [TestCase(0)]
    [TestCase(-1)]
    [TestCase(91)]
    public async Task Create_ExpiryOutOfRange_Invalid(int days)
    {
        var result = await _sut.Create(UserId, "anna", Session, "laptop", TokenScopes.Read, days, Ip, Ct);

        Assert.AreEqual(TokenResultStatus.Invalid, result.Status);
        Assert.IsNotNull(result.Error);
        await _users.DidNotReceive().InsertToken(Arg.Any<PersonalAccessToken>(), Arg.Any<int>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [TestCase("")]
    [TestCase("my token")]
    public async Task Create_InvalidName_Invalid(string name)
    {
        var result = await _sut.Create(UserId, "anna", Session, name, TokenScopes.Read, null, Ip, Ct);

        Assert.AreEqual(TokenResultStatus.Invalid, result.Status);
        await _users.DidNotReceive().InsertToken(Arg.Any<PersonalAccessToken>(), Arg.Any<int>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [TestCase("")]
    [TestCase("write")]
    [TestCase("READ")]
    [TestCase(null)]
    public async Task Create_InvalidScope_Invalid(string? scope)
    {
        var result = await _sut.Create(UserId, "anna", Session, "laptop", scope, null, Ip, Ct);

        Assert.AreEqual(TokenResultStatus.Invalid, result.Status);
        await _users.DidNotReceive().InsertToken(Arg.Any<PersonalAccessToken>(), Arg.Any<int>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [TestCase(TokenInsertResult.NameTaken, TokenResultStatus.NameTaken)]
    [TestCase(TokenInsertResult.LimitReached, TokenResultStatus.LimitReached)]
    [TestCase(TokenInsertResult.UserNotLive, TokenResultStatus.Invalid)]
    [TestCase(TokenInsertResult.SessionNotFound, TokenResultStatus.Unauthorized)]
    public async Task Create_InsertRejected_MapsStatus_NoValueNoAudit(TokenInsertResult insert, TokenResultStatus expected)
    {
        _users.InsertToken(Arg.Any<PersonalAccessToken>(), Arg.Any<int>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(insert);

        var result = await _sut.Create(UserId, "anna", Session, "laptop", TokenScopes.Read, null, Ip, Ct);

        Assert.AreEqual(expected, result.Status);
        Assert.IsNull(result.Value);
        Assert.IsNotNull(result.Error);
        await _audit.DidNotReceiveWithAnyArgs().AuditLogToken(default!, default!, default, default!, default!);
    }

    [Test]
    public async Task Create_AuditsTokenCreated_WithoutTheValue()
    {
        var result = await _sut.Create(UserId, "anna", Session, "laptop", TokenScopes.ReadWrite, 7, Ip, Ct);

        await _audit.Received(1).AuditLogToken(result.Id.ToString(), Ip, "anna", "TokenCreated",
            Arg.Is<string>(c => c.Contains("laptop") && c.Contains(TokenScopes.ReadWrite) && !c.Contains(result.Value!) && !c.Contains("cpat_")));
    }

    [Test]
    public async Task Create_RunsCleanupOfTokensExpiredMoreThan30DaysAgo()
    {
        await _sut.Create(UserId, "anna", Session, "laptop", TokenScopes.Read, null, Ip, Ct);

        await _users.Received(1).CleanupExpiredTokens(
            Arg.Is<DateTime>(d => Math.Abs((d - DateTime.UtcNow.AddDays(-30)).TotalMinutes) < 1), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task Create_CleanupFails_StillCreates()
    {
        _users.CleanupExpiredTokens(Arg.Any<DateTime>(), Arg.Any<CancellationToken>()).Returns(Task.FromException(new InvalidOperationException("db")));

        var result = await _sut.Create(UserId, "anna", Session, "laptop", TokenScopes.Read, null, Ip, Ct);

        Assert.AreEqual(TokenResultStatus.Ok, result.Status);
    }

    [Test]
    public async Task Create_AuditFails_StillReturnsTheValue()
    {
        _audit.AuditLogToken(default!, default!, default, default!, default!).ReturnsForAnyArgs(Task.FromException(new InvalidOperationException("audit")));

        var result = await _sut.Create(UserId, "anna", Session, "laptop", TokenScopes.Read, null, Ip, Ct);

        Assert.AreEqual(TokenResultStatus.Ok, result.Status);
        Assert.IsNotNull(result.Value);
    }

    // ---------- Regenerate ----------

    private PersonalAccessToken GivenToken(Guid ownerId, string name = "laptop")
    {
        var token = new PersonalAccessToken { UserId = ownerId, Name = name, Scope = TokenScopes.Read, ExpiresUtc = DateTime.UtcNow.AddDays(-1) };
        _users.GetToken(token.Id, Arg.Any<CancellationToken>()).Returns(token);
        return token;
    }

    [Test]
    public async Task Regenerate_Owner_NewValueStoredAsHash_AuditsAndInvalidates()
    {
        var token = GivenToken(UserId);
        byte[]? newHash = null;
        _users.RegenerateToken(token.Id, UserId, Arg.Do<byte[]>(h => newHash = h), Arg.Any<DateTime>(), Arg.Any<CancellationToken>()).Returns(true);

        var result = await _sut.Regenerate(token.Id, UserId, "anna", 60, Ip, Ct);

        Assert.AreEqual(TokenResultStatus.Ok, result.Status);
        StringAssert.StartsWith("cpat_", result.Value);
        CollectionAssert.AreEqual(TokenFormat.Hash(result.Value!), newHash);
        Assert.That(result.ExpiresUtc, Is.EqualTo(DateTime.UtcNow.AddDays(60)).Within(TimeSpan.FromMinutes(1)));
        await _audit.Received(1).AuditLogToken(token.Id.ToString(), Ip, "anna", "TokenRegenerated",
            Arg.Is<string>(c => c.Contains("laptop") && !c.Contains("cpat_")));
        CollectionAssert.AreEqual(new[] { token.Id }, _invalidated);
    }

    [Test]
    public async Task Regenerate_NoExpiry_Defaults30Days()
    {
        var token = GivenToken(UserId);
        _users.RegenerateToken(token.Id, UserId, Arg.Any<byte[]>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>()).Returns(true);

        var result = await _sut.Regenerate(token.Id, UserId, "anna", null, Ip, Ct);

        Assert.That(result.ExpiresUtc, Is.EqualTo(DateTime.UtcNow.AddDays(30)).Within(TimeSpan.FromMinutes(1)));
    }

    [Test]
    public async Task Regenerate_NotOwner_NotFound()
    {
        var token = GivenToken(Guid.NewGuid());

        var result = await _sut.Regenerate(token.Id, UserId, "anna", null, Ip, Ct);

        Assert.AreEqual(TokenResultStatus.NotFound, result.Status);
        await _users.DidNotReceiveWithAnyArgs().RegenerateToken(default, default, default!, default, default);
        Assert.IsEmpty(_invalidated);
    }

    [Test]
    public async Task Regenerate_Missing_NotFound()
    {
        var result = await _sut.Regenerate(Guid.NewGuid(), UserId, "anna", null, Ip, Ct);

        Assert.AreEqual(TokenResultStatus.NotFound, result.Status);
    }

    [Test]
    public async Task Regenerate_StoreRejects_NotFound_NoEventNoAudit()
    {
        var token = GivenToken(UserId);
        _users.RegenerateToken(token.Id, UserId, Arg.Any<byte[]>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>()).Returns(false);

        var result = await _sut.Regenerate(token.Id, UserId, "anna", null, Ip, Ct);

        Assert.AreEqual(TokenResultStatus.NotFound, result.Status);
        Assert.IsNull(result.Value);
        Assert.IsEmpty(_invalidated);
        await _audit.DidNotReceiveWithAnyArgs().AuditLogToken(default!, default!, default, default!, default!);
    }

    [TestCase(0)]
    [TestCase(91)]
    public async Task Regenerate_ExpiryOutOfRange_Invalid(int days)
    {
        var token = GivenToken(UserId);

        var result = await _sut.Regenerate(token.Id, UserId, "anna", days, Ip, Ct);

        Assert.AreEqual(TokenResultStatus.Invalid, result.Status);
        await _users.DidNotReceiveWithAnyArgs().RegenerateToken(default, default, default!, default, default);
    }

    // ---------- Revoke ----------

    [Test]
    public async Task Revoke_Owner_DeletesAuditsByOwnerAndInvalidates()
    {
        var token = GivenToken(UserId);
        _users.DeleteToken(token.Id, Arg.Any<CancellationToken>()).Returns(true);

        var ok = await _sut.Revoke(token.Id, UserId, "anna", isAdmin: false, Ip, Ct);

        Assert.IsTrue(ok);
        await _users.Received(1).DeleteToken(token.Id, Arg.Any<CancellationToken>());
        await _audit.Received(1).AuditLogToken(token.Id.ToString(), Ip, "anna", "TokenRevoked", "by owner");
        CollectionAssert.AreEqual(new[] { token.Id }, _invalidated);
    }

    [Test]
    public async Task Revoke_AdminOnAnotherUsersToken_AuditsByAdmin()
    {
        var token = GivenToken(Guid.NewGuid());
        _users.DeleteToken(token.Id, Arg.Any<CancellationToken>()).Returns(true);

        var ok = await _sut.Revoke(token.Id, UserId, "admin1", isAdmin: true, Ip, Ct);

        Assert.IsTrue(ok);
        await _audit.Received(1).AuditLogToken(token.Id.ToString(), Ip, "admin1", "TokenRevoked", "by admin admin1");
        CollectionAssert.AreEqual(new[] { token.Id }, _invalidated);
    }

    [Test]
    public async Task Revoke_AdminOnOwnToken_AuditsByOwner()
    {
        var token = GivenToken(UserId);
        _users.DeleteToken(token.Id, Arg.Any<CancellationToken>()).Returns(true);

        await _sut.Revoke(token.Id, UserId, "admin1", isAdmin: true, Ip, Ct);

        await _audit.Received(1).AuditLogToken(token.Id.ToString(), Ip, "admin1", "TokenRevoked", "by owner");
    }

    [Test]
    public async Task Revoke_NotOwnerNotAdmin_False_NothingDeleted()
    {
        var token = GivenToken(Guid.NewGuid());

        var ok = await _sut.Revoke(token.Id, UserId, "anna", isAdmin: false, Ip, Ct);

        Assert.IsFalse(ok);
        await _users.DidNotReceiveWithAnyArgs().DeleteToken(default, default);
        Assert.IsEmpty(_invalidated);
    }

    [Test]
    public async Task Revoke_Missing_False()
    {
        var ok = await _sut.Revoke(Guid.NewGuid(), UserId, "admin1", isAdmin: true, Ip, Ct);

        Assert.IsFalse(ok);
        await _users.DidNotReceiveWithAnyArgs().DeleteToken(default, default);
    }

    [Test]
    public async Task Revoke_DeletedConcurrently_False_NoEvent()
    {
        var token = GivenToken(UserId);
        _users.DeleteToken(token.Id, Arg.Any<CancellationToken>()).Returns(false);

        var ok = await _sut.Revoke(token.Id, UserId, "anna", isAdmin: false, Ip, Ct);

        Assert.IsFalse(ok);
        Assert.IsEmpty(_invalidated);
    }

    // ---------- Lists ----------

    [Test]
    public async Task ListOwn_MapsTheSpecFields()
    {
        var token = new PersonalAccessToken
        {
            UserId = UserId, Name = "laptop", Scope = TokenScopes.Read,
            CreatedUtc = DateTime.UtcNow.AddDays(-1), ExpiresUtc = DateTime.UtcNow.AddDays(29), LastUsedUtc = DateTime.UtcNow
        };
        _users.GetTokensForUser(UserId, Arg.Any<CancellationToken>()).Returns(new List<PersonalAccessToken> { token });

        var list = await _sut.ListOwn(UserId, Ct);

        Assert.AreEqual(1, list.Count);
        Assert.AreEqual(token.Id, list[0].Id);
        Assert.AreEqual("laptop", list[0].Name);
        Assert.AreEqual(TokenScopes.Read, list[0].Scope);
        Assert.AreEqual(token.CreatedUtc, list[0].CreatedUtc);
        Assert.AreEqual(token.ExpiresUtc, list[0].ExpiresUtc);
        Assert.AreEqual(token.LastUsedUtc, list[0].LastUsedUtc);
    }

    [Test]
    public async Task ListAll_MapsNameOwnerLastUsedOnly()
    {
        var row = new TokenWithOwner { Id = Guid.NewGuid(), Name = "laptop", UserId = UserId, Owner = "anna", LastUsedUtc = DateTime.UtcNow };
        _users.GetAllTokens(Arg.Any<CancellationToken>()).Returns(new List<TokenWithOwner> { row });

        var list = await _sut.ListAll(Ct);

        Assert.AreEqual(1, list.Count);
        Assert.AreEqual(row.Id, list[0].Id);
        Assert.AreEqual("laptop", list[0].Name);
        Assert.AreEqual("anna", list[0].Owner);
        Assert.AreEqual(row.LastUsedUtc, list[0].LastUsedUtc);
    }

    // ---------- Events ----------

    [Test]
    public void TokenEvents_FailingSubscriber_DoesNotStopOthers()
    {
        var events = new TokenEvents(Substitute.For<ILogger<TokenEvents>>());
        var seen = new List<Guid>();
        events.TokenInvalidated += _ => throw new InvalidOperationException("boom");
        events.TokenInvalidated += id => seen.Add(id);
        var id = Guid.NewGuid();

        events.RaiseTokenInvalidated(id);

        CollectionAssert.AreEqual(new[] { id }, seen);
    }
}
