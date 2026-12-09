using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Linq;
using System.Net;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using NSubstitute;
using NUnit.Framework;
using pote.Config.Admin.Api.Auth;
using pote.Config.Admin.Api.Controllers;
using pote.Config.Admin.Api.Model.RequestResponse;
using pote.Config.DataProvider.Interfaces;
using pote.Config.DbModel;
using DbEnvironment = pote.Config.DbModel.Environment;

namespace pote.Config.UnitTests.Controllers;

[TestFixture]
public class EnvironmentsControllerTests
{
    private IAdminDataProvider _dataProvider = null!;
    private IAuditLogHandler _auditLogHandler = null!;
    private MemoryCache _memoryCache = null!;
    private EnvironmentsController _controller = null!;

    [SetUp]
    public void SetUp()
    {
        _dataProvider = Substitute.For<IAdminDataProvider>();
        _auditLogHandler = Substitute.For<IAuditLogHandler>();
        _memoryCache = new MemoryCache(new MemoryCacheOptions());
        _controller = new EnvironmentsController(Substitute.For<ILogger<EnvironmentsController>>(), _dataProvider, _memoryCache, _auditLogHandler);
        var identity = new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.Name, "admin1"),
            new Claim(ClaimTypes.Role, UserRoles.Admin)
        }, "test");
        _controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() };
        _controller.HttpContext.User = new ClaimsPrincipal(identity);
        _controller.HttpContext.Connection.RemoteIpAddress = IPAddress.Parse("10.0.0.7");
    }

    [TearDown]
    public void TearDown()
    {
        _memoryCache.Dispose();
    }

    [Test]
    public void SetAgentsMayWrite_RequiresAdminPolicy_AndIsPutOnItsOwnRoute()
    {
        // A User-role caller fails the AdminOnly policy (403); the policy is enforced through the attribute.
        var method = typeof(EnvironmentsController).GetMethod(nameof(EnvironmentsController.SetAgentsMayWrite))!;
        var attr = method.GetCustomAttributes(typeof(AuthorizeAttribute), false).Cast<AuthorizeAttribute>().Single();
        Assert.AreEqual(AuthPolicies.AdminOnly, attr.Policy);

        var put = method.GetCustomAttributes(typeof(HttpPutAttribute), false).Cast<HttpPutAttribute>().Single();
        Assert.AreEqual("{id}/agents-may-write", put.Template);
    }

    [Test]
    public void OtherEnvironmentActions_KeepRealUserPolicy()
    {
        var classAttr = typeof(EnvironmentsController).GetCustomAttributes(typeof(AuthorizeAttribute), false).Cast<AuthorizeAttribute>().Single();
        Assert.AreEqual(AuthPolicies.RealUser, classAttr.Policy);

        foreach (var name in new[] { nameof(EnvironmentsController.GetAll), nameof(EnvironmentsController.Insert), nameof(EnvironmentsController.Delete) })
        {
            var method = typeof(EnvironmentsController).GetMethod(name)!;
            Assert.IsEmpty(method.GetCustomAttributes(typeof(AuthorizeAttribute), false), $"{name} must not add a policy");
        }
    }

    [TestCase(true, "on")]
    [TestCase(false, "off")]
    public async Task SetAgentsMayWrite_Admin_Returns200_AuditsInSameTransaction(bool value, string content)
    {
        var conn = Substitute.For<DbConnection>();
        var tx = Substitute.For<DbTransaction>();
        _dataProvider.SetAgentsMayWrite("e1", value, Arg.Any<Func<DbConnection, DbTransaction, CancellationToken, Task>>(), Arg.Any<CancellationToken>())
            .Returns(async call =>
            {
                var audit = call.ArgAt<Func<DbConnection, DbTransaction, CancellationToken, Task>>(2);
                await audit(conn, tx, CancellationToken.None);
                return true;
            });

        var result = await _controller.SetAgentsMayWrite("e1", new AgentsMayWriteRequest { Value = value }, CancellationToken.None);

        Assert.IsInstanceOf<OkResult>(result);
        await _auditLogHandler.Received(1).AuditLogInTransaction(conn, tx, "Environment", "e1", "10.0.0.7", "admin1", null, "AgentsMayWriteChanged", content);
        // No second, best-effort audit outside the transaction.
        await _auditLogHandler.DidNotReceiveWithAnyArgs().AuditLogEnvironment(default!, default!, default, default!, default!);
    }

    [Test]
    public async Task SetAgentsMayWrite_UnknownId_Returns404()
    {
        _dataProvider.SetAgentsMayWrite("nope", true, Arg.Any<Func<DbConnection, DbTransaction, CancellationToken, Task>>(), Arg.Any<CancellationToken>())
            .Returns(false);

        var result = await _controller.SetAgentsMayWrite("nope", new AgentsMayWriteRequest { Value = true }, CancellationToken.None);

        Assert.IsInstanceOf<NotFoundResult>(result);
    }

    [Test]
    public async Task Insert_DoesNotTouchAgentsMayWrite()
    {
        var result = await _controller.Insert(new pote.Config.Admin.Api.Model.Environment { Id = "e1", Name = "Dev", AgentsMayWrite = true }, CancellationToken.None);

        Assert.IsInstanceOf<OkResult>(result);
        await _dataProvider.Received(1).UpsertEnvironment(Arg.Is<DbEnvironment>(e => e.Id == "e1" && e.Name == "Dev" && !e.AgentsMayWrite), Arg.Any<CancellationToken>());
        await _dataProvider.DidNotReceiveWithAnyArgs().SetAgentsMayWrite(default!, default, default!, default);
    }

    [Test]
    public async Task GetAll_ReturnsAgentsMayWrite()
    {
        _dataProvider.GetEnvironments(Arg.Any<CancellationToken>()).Returns(new List<DbEnvironment>
        {
            new() { Id = "e1", Name = "Dev", AgentsMayWrite = true },
            new() { Id = "e2", Name = "Prod" }
        });

        var result = await _controller.GetAll(CancellationToken.None);

        var response = (EnvironmentsResponse)((OkObjectResult)result.Result!).Value!;
        Assert.That(response.Environments.Single(e => e.Id == "e1").AgentsMayWrite, Is.True);
        Assert.That(response.Environments.Single(e => e.Id == "e2").AgentsMayWrite, Is.False);
    }
}
