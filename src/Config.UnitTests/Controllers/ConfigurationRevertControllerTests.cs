using System;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.Extensions.Logging;
using NSubstitute;
using NUnit.Framework;
using pote.Config.Admin.Api.Auth;
using pote.Config.Admin.Api.Changes;
using pote.Config.Admin.Api.Controllers;
using pote.Config.Admin.Api.Model.RequestResponse;

namespace pote.Config.UnitTests.Controllers;

/// <summary>The UI Revert endpoints with an NSubstitute service (task 09 step 3): routes, policy, status codes, owner binding.</summary>
[TestFixture]
public class ConfigurationRevertControllerTests
{
    private static readonly Guid UserA = Guid.Parse("aaaaaaaa-0000-0000-0000-00000000000a");
    private static readonly Guid UserB = Guid.Parse("bbbbbbbb-0000-0000-0000-00000000000b");

    private IConfigurationRevertService _service = null!;
    private ConfigurationRevertController _controller = null!;

    [SetUp]
    public void SetUp()
    {
        _service = Substitute.For<IConfigurationRevertService>();
        _controller = new ConfigurationRevertController(Substitute.For<ILogger<ConfigurationRevertController>>(), _service);
        SignIn(UserA, "alice");
    }

    private void SignIn(Guid userId, string username)
    {
        var identity = new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.Name, username),
            new Claim(AuthPolicies.UserIdClaim, userId.ToString())
        }, "test");
        _controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() };
        _controller.HttpContext.User = new ClaimsPrincipal(identity);
        _controller.HttpContext.Connection.RemoteIpAddress = IPAddress.Parse("10.0.0.7");
    }

    private static string Template<TAttribute>(string action) where TAttribute : HttpMethodAttribute =>
        typeof(ConfigurationRevertController).GetMethod(action)!.GetCustomAttribute<TAttribute>()!.Template!;

    private static PreviewResult Refused(ChangeRefusalCode code) => PreviewResult.Refused(new[] { new ChangeRefusal(code, "nope") });

    #region routes and policy

    [Test]
    public void Routes_MatchTheSpec()
    {
        Assert.AreEqual("Configurations", typeof(ConfigurationRevertController).GetCustomAttribute<RouteAttribute>()!.Template);
        Assert.AreEqual("{id}/revisions", Template<HttpGetAttribute>(nameof(ConfigurationRevertController.GetRevisions)));
        Assert.AreEqual("{id}/revert/preview", Template<HttpPostAttribute>(nameof(ConfigurationRevertController.Preview)));
        Assert.AreEqual("revert/apply", Template<HttpPostAttribute>(nameof(ConfigurationRevertController.Apply)));
    }

    [Test]
    public void Policy_IsRealUser_OnEveryAction()
    {
        var classAttr = typeof(ConfigurationRevertController).GetCustomAttributes<AuthorizeAttribute>().Single();
        Assert.AreEqual(AuthPolicies.RealUser, classAttr.Policy);
        foreach (var method in new[] { nameof(ConfigurationRevertController.GetRevisions), nameof(ConfigurationRevertController.Preview), nameof(ConfigurationRevertController.Apply) })
        {
            Assert.IsEmpty(typeof(ConfigurationRevertController).GetMethod(method)!.GetCustomAttributes<AuthorizeAttribute>(), $"{method} must not change the policy");
            Assert.IsEmpty(typeof(ConfigurationRevertController).GetMethod(method)!.GetCustomAttributes<AllowAnonymousAttribute>(), $"{method} must not allow anonymous");
        }
    }

    #endregion

    #region revisions

    [Test]
    public async Task Revisions_Found_200()
    {
        var response = new ConfigurationRevisionsResponse { Current = new RevisionCurrent { Version = 4, UpdatedBy = "jdoe (token: laptop)" } };
        _service.GetRevisions("h", 2, 5, Arg.Any<CancellationToken>()).Returns(response);

        var result = await _controller.GetRevisions("h", 2, 5, CancellationToken.None);

        Assert.AreSame(response, ((OkObjectResult)result.Result!).Value);
    }

    [Test]
    public async Task Revisions_UnknownHeader_404()
    {
        _service.GetRevisions("h", 1, 10, Arg.Any<CancellationToken>()).Returns((ConfigurationRevisionsResponse?)null);

        var result = await _controller.GetRevisions("h", 1, 10, CancellationToken.None);

        Assert.IsInstanceOf<NotFoundResult>(result.Result);
    }

    [TestCase(0, 10)]
    [TestCase(1, 0)]
    [TestCase(1, 51)]
    public async Task Revisions_BadPaging_400(int page, int pageSize)
    {
        var result = await _controller.GetRevisions("h", page, pageSize, CancellationToken.None);

        Assert.IsInstanceOf<BadRequestObjectResult>(result.Result);
        await _service.DidNotReceiveWithAnyArgs().GetRevisions(default!, default, default, default);
    }

    #endregion

    #region preview

    [Test]
    public async Task Preview_HumanMode_OwnerIsTheSessionUser_200()
    {
        var preview = new PreviewResult { CanApply = true, ChangeId = "c1" };
        _service.Preview(ChangeOwner.User(UserA), "h", 7, 3, CalculatorMode.Human, Arg.Any<CancellationToken>()).Returns(preview);

        var result = await _controller.Preview("h", new RevertPreviewRequest { HistoryId = 7, ExpectedVersion = 3 }, CancellationToken.None);

        Assert.AreSame(preview, ((OkObjectResult)result.Result!).Value);
    }

    [Test]
    public async Task Preview_OtherRefusals_200WithTheRefusals()
    {
        var preview = Refused(ChangeRefusalCode.NewProblem);
        _service.Preview(default!, default!, default, default, default, default).ReturnsForAnyArgs(preview);

        var result = await _controller.Preview("h", new RevertPreviewRequest { HistoryId = 7, ExpectedVersion = 3 }, CancellationToken.None);

        Assert.AreSame(preview, ((OkObjectResult)result.Result!).Value);
    }

    [Test]
    public async Task Preview_EntryOrHeaderNotFound_404()
    {
        var preview = Refused(ChangeRefusalCode.NotFound);
        _service.Preview(default!, default!, default, default, default, default).ReturnsForAnyArgs(preview);

        var result = await _controller.Preview("h", new RevertPreviewRequest { HistoryId = 7, ExpectedVersion = 3 }, CancellationToken.None);

        Assert.AreSame(preview, ((NotFoundObjectResult)result.Result!).Value);
    }

    [Test]
    public async Task Preview_VersionConflict_409()
    {
        var preview = Refused(ChangeRefusalCode.VersionConflict);
        _service.Preview(default!, default!, default, default, default, default).ReturnsForAnyArgs(preview);

        var result = await _controller.Preview("h", new RevertPreviewRequest { HistoryId = 7, ExpectedVersion = 3 }, CancellationToken.None);

        Assert.AreSame(preview, ((ConflictObjectResult)result.Result!).Value);
    }

    #endregion

    #region apply

    [Test]
    public async Task Apply_Succeeded_200Version_ActorIsTheSessionUserWithoutToken()
    {
        _service.Apply(default!, default!, default!, default).ReturnsForAnyArgs(ApplyResult.Success(new AppliedChange("h", "Db", 5, DateTime.UtcNow)));

        var result = await _controller.Apply(new RevertApplyRequest { ChangeId = "c1" }, CancellationToken.None);

        Assert.AreEqual(5, ((RevertApplyResponse)((OkObjectResult)result.Result!).Value!).Version);
        await _service.Received(1).Apply(ChangeOwner.User(UserA), "c1", new ChangeActor("alice", null, "10.0.0.7", CalculatorMode.Human), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task Apply_ChangeOfUserA_ByUserB_404()
    {
        // The store binds a change to its owner: user B's owner does not match user A's change (NotFound).
        _service.Apply(ChangeOwner.User(UserA), "c1", Arg.Any<ChangeActor>(), Arg.Any<CancellationToken>())
            .Returns(ApplyResult.Success(new AppliedChange("h", "Db", 5, DateTime.UtcNow)));
        _service.Apply(ChangeOwner.User(UserB), "c1", Arg.Any<ChangeActor>(), Arg.Any<CancellationToken>())
            .Returns(ApplyResult.Refused(ChangeRefusal.NotFound()));
        SignIn(UserB, "bob");

        var result = await _controller.Apply(new RevertApplyRequest { ChangeId = "c1" }, CancellationToken.None);

        var body = (RevertRefusalResponse)((NotFoundObjectResult)result.Result!).Value!;
        CollectionAssert.AreEqual(new[] { ChangeRefusal.NotFoundMessage }, body.Refusals);
    }

    [Test]
    public async Task Apply_VersionConflict_409()
    {
        _service.Apply(default!, default!, default!, default).ReturnsForAnyArgs(
            ApplyResult.Refused(new ChangeRefusal(ChangeRefusalCode.VersionConflict, "version conflict: …")));

        var result = await _controller.Apply(new RevertApplyRequest { ChangeId = "c1" }, CancellationToken.None);

        CollectionAssert.AreEqual(new[] { "version conflict: …" }, ((RevertRefusalResponse)((ConflictObjectResult)result.Result!).Value!).Refusals);
    }

    [TestCase(ChangeRefusalCode.Stale)]
    [TestCase(ChangeRefusalCode.NewProblem)]
    [TestCase(ChangeRefusalCode.NameTaken)]
    public async Task Apply_OtherRefusals_422WithTheList(ChangeRefusalCode code)
    {
        _service.Apply(default!, default!, default!, default).ReturnsForAnyArgs(
            ApplyResult.Refused(new[] { new ChangeRefusal(code, "first"), new ChangeRefusal(ChangeRefusalCode.Invalid, "second") }));

        var result = await _controller.Apply(new RevertApplyRequest { ChangeId = "c1" }, CancellationToken.None);

        CollectionAssert.AreEqual(new[] { "first", "second" }, ((RevertRefusalResponse)((UnprocessableEntityObjectResult)result.Result!).Value!).Refusals);
    }

    #endregion
}
