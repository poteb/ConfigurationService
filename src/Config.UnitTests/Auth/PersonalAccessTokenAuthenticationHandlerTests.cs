using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;
using NUnit.Framework;
using pote.Config.Admin.Api.Auth;
using pote.Config.DataProvider.Interfaces;
using pote.Config.DbModel;

namespace pote.Config.UnitTests.Auth;

[TestFixture]
public class PersonalAccessTokenAuthenticationHandlerTests
{
    private const string Value = "cpat_AbCdEfGhIjKlMnOpQrStUvWxYz0123456789-_abcdef";

    private IUserDataAccess _users = null!;
    private CapturingLogger _log = null!;
    private ILoggerFactory _loggerFactory = null!;
    private IOptionsMonitor<AuthenticationSchemeOptions> _options = null!;

    [SetUp]
    public void SetUp()
    {
        _users = Substitute.For<IUserDataAccess>();
        _options = Substitute.For<IOptionsMonitor<AuthenticationSchemeOptions>>();
        _options.Get(Arg.Any<string>()).Returns(new AuthenticationSchemeOptions());
        _log = new CapturingLogger();
        _loggerFactory = Substitute.For<ILoggerFactory>();
        _loggerFactory.CreateLogger(Arg.Any<string>()).Returns(_log);
    }

    // A handler instance caches its result per request, so each call gets a fresh one (as ASP.NET Core does).
    private async Task<AuthenticateResult> Authenticate(string? authorizationHeader)
    {
        var handler = new PersonalAccessTokenAuthenticationHandler(_options, _loggerFactory, UrlEncoder.Default, _users);
        var context = new DefaultHttpContext();
        if (authorizationHeader != null)
            context.Request.Headers.Authorization = authorizationHeader;
        var scheme = new AuthenticationScheme(AuthPolicies.TokenSchemeName, null, typeof(PersonalAccessTokenAuthenticationHandler));
        await handler.InitializeAsync(scheme, context);
        return await handler.AuthenticateAsync();
    }

    private TokenUser ValidTokenUser(string role = UserRoles.User) => new()
    {
        TokenId = Guid.NewGuid(),
        TokenName = "laptop",
        Scope = TokenScopes.ReadWrite,
        TokenHash = TokenFormat.Hash(Value),
        UserId = Guid.NewGuid(),
        Username = "anna",
        Role = role,
        ExpiresUtc = DateTime.UtcNow.AddDays(30)
    };

    [Test]
    public async Task MissingHeader_NoResult()
    {
        var result = await Authenticate(null);

        Assert.IsTrue(result.None);
        await _users.DidNotReceiveWithAnyArgs().GetTokenUser(default!, default, default);
    }

    [Test]
    public async Task ValueWithoutPrefix_NoResult()
    {
        var result = await Authenticate("Bearer sessiontoken123");

        Assert.IsTrue(result.None);
        await _users.DidNotReceiveWithAnyArgs().GetTokenUser(default!, default, default);
    }

    [Test]
    public async Task NonBearerHeader_NoResult()
    {
        var result = await Authenticate("Basic " + Value);

        Assert.IsTrue(result.None);
    }

    [Test]
    public async Task UnknownExpiredDeletedOrGuest_Fails()
    {
        // GetTokenUser returns null for an unknown hash, an expired token, a deleted user and the guest.
        _users.GetTokenUser(Arg.Any<byte[]>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>()).Returns((TokenUser?)null);

        var result = await Authenticate("Bearer " + Value);

        Assert.IsFalse(result.Succeeded);
        Assert.IsFalse(result.None);
        Assert.IsNotNull(result.Failure);
        await _users.DidNotReceiveWithAnyArgs().TouchTokenLastUsed(default, default, default);
    }

    [Test]
    public async Task LooksUpByHashOfTheValue()
    {
        var expected = TokenFormat.Hash(Value);
        _users.GetTokenUser(Arg.Any<byte[]>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>()).Returns(ValidTokenUser());

        await Authenticate("Bearer " + Value);

        await _users.Received(1).GetTokenUser(Arg.Is<byte[]>(h => h.SequenceEqual(expected)), Arg.Any<DateTime>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task Valid_ProducesTokenClaimsAndNoGuestClaim()
    {
        var tokenUser = ValidTokenUser(UserRoles.Admin);
        _users.GetTokenUser(Arg.Any<byte[]>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>()).Returns(tokenUser);

        var result = await Authenticate("Bearer " + Value);

        Assert.IsTrue(result.Succeeded);
        var principal = result.Principal!;
        Assert.AreEqual("anna", principal.Identity!.Name);
        Assert.IsTrue(principal.IsInRole(UserRoles.Admin));
        Assert.AreEqual(tokenUser.UserId.ToString(), principal.FindFirstValue(AuthPolicies.UserIdClaim));
        Assert.AreEqual(tokenUser.TokenId.ToString(), principal.FindFirstValue(AuthPolicies.TokenIdClaim));
        Assert.AreEqual("laptop", principal.FindFirstValue(AuthPolicies.TokenNameClaim));
        Assert.AreEqual(TokenScopes.ReadWrite, principal.FindFirstValue(AuthPolicies.TokenScopeClaim));
        Assert.AreEqual(Convert.ToHexStringLower(tokenUser.TokenHash)[..16], principal.FindFirstValue(AuthPolicies.TokenGenerationClaim));
        Assert.IsNull(principal.FindFirst(AuthPolicies.GuestClaim));
        Assert.IsNull(principal.FindFirst("sessionToken"));
        Assert.AreEqual(AuthPolicies.TokenSchemeName, result.Ticket!.AuthenticationScheme);
    }

    [Test]
    public async Task Valid_TouchesLastUsed()
    {
        var tokenUser = ValidTokenUser();
        _users.GetTokenUser(Arg.Any<byte[]>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>()).Returns(tokenUser);

        await Authenticate("Bearer " + Value);

        await _users.Received(1).TouchTokenLastUsed(tokenUser.TokenId, Arg.Any<DateTime>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task TouchLastUsedFails_StillAuthenticates_LogsAWarningWithoutValueOrHash()
    {
        var tokenUser = ValidTokenUser();
        _users.GetTokenUser(Arg.Any<byte[]>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>()).Returns(tokenUser);
        _users.TouchTokenLastUsed(Arg.Any<Guid>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new TimeoutException("database timeout")));

        var result = await Authenticate("Bearer " + Value);

        Assert.IsTrue(result.Succeeded);
        Assert.AreEqual("anna", result.Principal!.Identity!.Name);
        Assert.AreEqual(1, _log.Entries.Count(e => e.Level == LogLevel.Warning && e.Message.Contains("database timeout")));
        var hash = Convert.ToHexStringLower(TokenFormat.Hash(Value));
        foreach (var message in _log.Messages)
        {
            StringAssert.DoesNotContain(Value, message);
            StringAssert.DoesNotContain(hash[..16], message.ToLowerInvariant());
        }
    }

    [Test]
    public async Task Role_IsReadLive()
    {
        var tokenUser = ValidTokenUser(UserRoles.User);
        _users.GetTokenUser(Arg.Any<byte[]>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>()).Returns(tokenUser);
        var first = await Authenticate("Bearer " + Value);

        tokenUser.Role = UserRoles.Admin;
        var second = await Authenticate("Bearer " + Value);

        Assert.IsFalse(first.Principal!.IsInRole(UserRoles.Admin));
        Assert.IsTrue(second.Principal!.IsInRole(UserRoles.Admin));
    }

    [Test]
    public async Task Generation_ChangesWithTheStoredHash()
    {
        var tokenUser = ValidTokenUser();
        _users.GetTokenUser(Arg.Any<byte[]>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>()).Returns(tokenUser);
        var before = (await Authenticate("Bearer " + Value)).Principal!.FindFirstValue(AuthPolicies.TokenGenerationClaim);

        tokenUser.TokenHash = TokenFormat.Hash(Value + "regenerated");
        var after = (await Authenticate("Bearer " + Value)).Principal!.FindFirstValue(AuthPolicies.TokenGenerationClaim);

        Assert.AreEqual(16, before!.Length);
        Assert.AreNotEqual(before, after);
    }

    [Test]
    public async Task Value_IsNeverLogged()
    {
        _users.GetTokenUser(Arg.Any<byte[]>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>()).Returns((TokenUser?)null);
        await Authenticate("Bearer " + Value);
        _users.GetTokenUser(Arg.Any<byte[]>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>()).Returns(ValidTokenUser());
        await Authenticate("Bearer " + Value);

        foreach (var message in _log.Messages)
            StringAssert.DoesNotContain(Value, message);
    }

    private sealed class CapturingLogger : ILogger
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = new();

        public IEnumerable<string> Messages => Entries.Select(e => e.Message);

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            Entries.Add((logLevel, formatter(state, exception) + " " + exception));
        }
    }
}
