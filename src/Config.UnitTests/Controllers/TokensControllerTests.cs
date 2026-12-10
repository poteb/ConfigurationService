using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using NSubstitute;
using NUnit.Framework;
using pote.Config.Admin.Api.Auth;
using pote.Config.Admin.Api.Controllers;
using pote.Config.Admin.Api.Model.RequestResponse;
using pote.Config.DataProvider.Interfaces;
using pote.Config.DbModel;

namespace pote.Config.UnitTests.Controllers;

[TestFixture]
public class TokensControllerTests
{
    private IUserDataAccess _users = null!;
    private IAuditLogHandler _audit = null!;
    private TokensController _controller = null!;
    private readonly Guid _userId = Guid.NewGuid();
    private static readonly CancellationToken Ct = CancellationToken.None;
    private const string SessionToken = "session-token";

    [SetUp]
    public void SetUp()
    {
        _users = Substitute.For<IUserDataAccess>();
        _audit = Substitute.For<IAuditLogHandler>();
        _users.InsertToken(Arg.Any<PersonalAccessToken>(), Arg.Any<int>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(TokenInsertResult.Created);
        var service = new TokenService(_users, _audit, new TokenEvents(Substitute.For<ILogger<TokenEvents>>()), Substitute.For<ILogger<TokenService>>());
        _controller = new TokensController(Substitute.For<ILogger<TokensController>>(), service);
        _controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() };
        _controller.HttpContext.Connection.RemoteIpAddress = IPAddress.Parse("10.1.2.3");
        SignIn("anna", UserRoles.User);
    }

    private void SignIn(string username, string role)
    {
        var identity = new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.Name, username),
            new Claim(ClaimTypes.Role, role),
            new Claim(AuthPolicies.UserIdClaim, _userId.ToString()),
            new Claim(AuthPolicies.SessionTokenClaim, SessionToken)
        }, "test", ClaimTypes.Name, ClaimTypes.Role);
        _controller.HttpContext.User = new ClaimsPrincipal(identity);
    }

    private PersonalAccessToken GivenToken(Guid ownerId)
    {
        var token = new PersonalAccessToken { UserId = ownerId, Name = "laptop", Scope = TokenScopes.Read, ExpiresUtc = DateTime.UtcNow.AddDays(1) };
        _users.GetToken(token.Id, Arg.Any<CancellationToken>()).Returns(token);
        return token;
    }

    // ---------- Policies ----------

    [Test]
    public void Controller_RequiresRealUser_AndRoutesApiTokens()
    {
        var authorize = typeof(TokensController).GetCustomAttributes<AuthorizeAttribute>().ToList();
        Assert.AreEqual(1, authorize.Count);
        Assert.AreEqual(AuthPolicies.RealUser, authorize[0].Policy);
        Assert.AreEqual("api/tokens", typeof(TokensController).GetCustomAttribute<RouteAttribute>()!.Template);
        Assert.IsFalse(typeof(TokensController).GetMethods().Any(m => m.GetCustomAttribute<AllowAnonymousAttribute>() != null));
    }

    [Test]
    public void GetAll_RequiresAdmin()
    {
        var method = typeof(TokensController).GetMethod(nameof(TokensController.GetAll))!;
        Assert.AreEqual(AuthPolicies.AdminOnly, method.GetCustomAttribute<AuthorizeAttribute>()!.Policy);
        Assert.AreEqual("all", method.GetCustomAttribute<HttpGetAttribute>()!.Template);
    }

    // ---------- GET ----------

    [Test]
    public async Task GetOwn_ReturnsTheCallersTokens()
    {
        var token = new PersonalAccessToken { UserId = _userId, Name = "laptop", Scope = TokenScopes.Read, ExpiresUtc = DateTime.UtcNow.AddDays(1) };
        _users.GetTokensForUser(_userId, Arg.Any<CancellationToken>()).Returns(new List<PersonalAccessToken> { token });

        var result = await _controller.GetOwn(Ct);

        var list = (List<TokenInfo>)((OkObjectResult)result.Result!).Value!;
        Assert.AreEqual(1, list.Count);
        Assert.AreEqual("laptop", list[0].Name);
    }

    [Test]
    public async Task GetAll_ReturnsAllTokensWithOwner()
    {
        SignIn("admin1", UserRoles.Admin);
        _users.GetAllTokens(Arg.Any<CancellationToken>()).Returns(new List<TokenWithOwner>
        {
            new() { Id = Guid.NewGuid(), Name = "laptop", Owner = "anna" }
        });

        var result = await _controller.GetAll(Ct);

        var list = (List<TokenOwnerInfo>)((OkObjectResult)result.Result!).Value!;
        Assert.AreEqual("anna", list.Single().Owner);
    }

    // ---------- POST create ----------

    [Test]
    public async Task Create_Valid_Returns200WithValue_NoStore_AuditsWithCallerIp()
    {
        var result = await _controller.Create(new CreateTokenRequest { Name = "laptop", Scope = TokenScopes.ReadWrite, ExpiresInDays = 10 }, Ct);

        var body = (CreateTokenResponse)((OkObjectResult)result.Result!).Value!;
        StringAssert.StartsWith("cpat_", body.Token);
        Assert.AreEqual("laptop", body.Name);
        Assert.AreEqual(TokenScopes.ReadWrite, body.Scope);
        Assert.AreNotEqual(Guid.Empty, body.Id);
        Assert.AreEqual("no-store", _controller.Response.Headers.CacheControl.ToString());
        await _users.Received(1).InsertToken(Arg.Is<PersonalAccessToken>(t => t.UserId == _userId), Arg.Any<int>(), SessionToken, Arg.Any<CancellationToken>());
        await _audit.Received(1).AuditLogToken(body.Id.ToString(), "10.1.2.3", "anna", "TokenCreated", Arg.Is<string>(c => !c.Contains(body.Token)));
    }

    [Test]
    public async Task Create_RuleError_Returns400()
    {
        var result = await _controller.Create(new CreateTokenRequest { Name = "bad name", Scope = TokenScopes.Read }, Ct);

        Assert.IsInstanceOf<BadRequestObjectResult>(result.Result);
    }

    [Test]
    public async Task Create_NameTaken_Returns409()
    {
        _users.InsertToken(Arg.Any<PersonalAccessToken>(), Arg.Any<int>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(TokenInsertResult.NameTaken);

        var result = await _controller.Create(new CreateTokenRequest { Name = "laptop", Scope = TokenScopes.Read }, Ct);

        Assert.IsInstanceOf<ConflictObjectResult>(result.Result);
    }

    [Test]
    public async Task Create_LimitReached_Returns400()
    {
        _users.InsertToken(Arg.Any<PersonalAccessToken>(), Arg.Any<int>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(TokenInsertResult.LimitReached);

        var result = await _controller.Create(new CreateTokenRequest { Name = "laptop", Scope = TokenScopes.Read }, Ct);

        Assert.IsInstanceOf<BadRequestObjectResult>(result.Result);
    }

    [Test]
    public async Task Create_IssuingSessionGone_Returns401()
    {
        _users.InsertToken(Arg.Any<PersonalAccessToken>(), Arg.Any<int>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(TokenInsertResult.SessionNotFound);

        var result = await _controller.Create(new CreateTokenRequest { Name = "laptop", Scope = TokenScopes.Read }, Ct);

        Assert.IsInstanceOf<UnauthorizedResult>(result.Result);
    }

    // ---------- POST regenerate ----------

    [Test]
    public async Task Regenerate_Owner_ReturnsNewValueAndExpiry_NoStore()
    {
        var token = GivenToken(_userId);
        _users.RegenerateToken(token.Id, _userId, Arg.Any<byte[]>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>()).Returns(true);

        var result = await _controller.Regenerate(token.Id, new RegenerateTokenRequest { ExpiresInDays = 5 }, Ct);

        var body = (TokenResponse)((OkObjectResult)result.Result!).Value!;
        StringAssert.StartsWith("cpat_", body.Token);
        Assert.That(body.ExpiresUtc, Is.EqualTo(DateTime.UtcNow.AddDays(5)).Within(TimeSpan.FromMinutes(1)));
        Assert.AreEqual("no-store", _controller.Response.Headers.CacheControl.ToString());
    }

    [Test]
    public async Task Regenerate_NoBody_UsesDefaultExpiry()
    {
        var token = GivenToken(_userId);
        _users.RegenerateToken(token.Id, _userId, Arg.Any<byte[]>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>()).Returns(true);

        var result = await _controller.Regenerate(token.Id, null, Ct);

        Assert.IsInstanceOf<OkObjectResult>(result.Result);
    }

    [Test]
    public async Task Regenerate_NotOwner_Returns404_EvenForAdmin()
    {
        SignIn("admin1", UserRoles.Admin);
        var token = GivenToken(Guid.NewGuid());

        var result = await _controller.Regenerate(token.Id, new RegenerateTokenRequest(), Ct);

        Assert.IsInstanceOf<NotFoundResult>(result.Result);
    }

    [Test]
    public async Task Regenerate_BadExpiry_Returns400()
    {
        var token = GivenToken(_userId);

        var result = await _controller.Regenerate(token.Id, new RegenerateTokenRequest { ExpiresInDays = 91 }, Ct);

        Assert.IsInstanceOf<BadRequestObjectResult>(result.Result);
    }

    // ---------- DELETE ----------

    [Test]
    public async Task Delete_Owner_Ok()
    {
        var token = GivenToken(_userId);
        _users.DeleteToken(token.Id, Arg.Any<CancellationToken>()).Returns(true);

        var result = await _controller.Delete(token.Id, Ct);

        Assert.IsInstanceOf<OkResult>(result);
        await _audit.Received(1).AuditLogToken(token.Id.ToString(), "10.1.2.3", "anna", "TokenRevoked", "by owner");
    }

    [Test]
    public async Task Delete_AdminOnAnotherUsersToken_Ok()
    {
        SignIn("admin1", UserRoles.Admin);
        var token = GivenToken(Guid.NewGuid());
        _users.DeleteToken(token.Id, Arg.Any<CancellationToken>()).Returns(true);

        var result = await _controller.Delete(token.Id, Ct);

        Assert.IsInstanceOf<OkResult>(result);
        await _audit.Received(1).AuditLogToken(token.Id.ToString(), "10.1.2.3", "admin1", "TokenRevoked", "by admin admin1");
    }

    [Test]
    public async Task Delete_NotOwnerNotAdmin_Returns404()
    {
        var token = GivenToken(Guid.NewGuid());

        var result = await _controller.Delete(token.Id, Ct);

        Assert.IsInstanceOf<NotFoundResult>(result);
        await _users.DidNotReceiveWithAnyArgs().DeleteToken(default, default);
    }
}
