using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using NSubstitute;
using NUnit.Framework;
using pote.Config.Admin.Api.Controllers;
using pote.Config.Admin.Api.Model;
using pote.Config.Admin.Api.Model.RequestResponse;
using pote.Config.Admin.Api.Services;
using pote.Config.DataProvider.Interfaces;

namespace pote.Config.UnitTests.Controllers;

/// <summary>The cache of the dependency graph (DARK-63). Each build ends when the test completes it.</summary>
[TestFixture]
public class DependencyGraphControllerTests
{
    private MemoryCache _memoryCache = null!;
    private List<TaskCompletionSource<DependencyGraphResponse>> _builds = null!;

    [SetUp]
    public void SetUp()
    {
        _memoryCache = new MemoryCache(new MemoryCacheOptions());
        _builds = new List<TaskCompletionSource<DependencyGraphResponse>>();
    }

    [TearDown]
    public void TearDown() => _memoryCache.Dispose();

    [Test]
    public async Task Get_SaveDuringABuild_TheNextReadGivesANewGraph()
    {
        var oldRead = Read();
        await Save();
        var oldGraph = Complete(0);
        Assert.That(await Graph(oldRead), Is.SameAs(oldGraph));

        var newRead = Read();
        Assert.That(_builds, Has.Count.EqualTo(2), "The next read must build again, not take the old graph from the cache.");
        var newGraph = Complete(1);

        Assert.That(await Graph(newRead), Is.SameAs(newGraph));
        Assert.That(await CachedGraph(), Is.SameAs(newGraph));
    }

    [Test]
    public async Task Get_NoSave_TheSecondReadComesFromTheCache()
    {
        var firstRead = Read();
        var graph = Complete(0);
        await firstRead;

        Assert.That(await CachedGraph(), Is.SameAs(graph));
    }

    [Test]
    public async Task Get_AnOldBuildEndsAfterANewerOne_TheNewerGraphStays()
    {
        var oldRead = Read();
        await Save();
        var newRead = Read();
        var newGraph = Complete(1);
        await newRead;
        Complete(0);
        await oldRead;

        Assert.That(await CachedGraph(), Is.SameAs(newGraph));
    }

    [Test]
    public async Task Get_FailedBuild_TheNextReadBuildsAgain()
    {
        var failedRead = Read();
        _builds[0].SetException(new InvalidOperationException("no database"));
        Assert.That(((ObjectResult)(await failedRead).Result!).StatusCode, Is.EqualTo(StatusCodes.Status500InternalServerError));

        var nextRead = Read();
        var graph = Complete(1);

        Assert.That(await Graph(nextRead), Is.SameAs(graph));
    }

    [Test]
    public async Task Get_TwoBuildsOverlapAndTheSecondFails_TheGraphOfTheFirstIsCached()
    {
        var firstRead = Read();
        var secondRead = Read();
        var graph = Complete(0);
        await firstRead;
        _builds[1].SetException(new InvalidOperationException("no database"));
        await secondRead;

        Assert.That(await CachedGraph(), Is.SameAs(graph));
    }

    [Test]
    public async Task Get_SaveWhileTwoBuildsOverlap_TheNextReadBuildsAgain()
    {
        var firstRead = Read();
        var secondRead = Read();
        await Save();
        Complete(1);
        await secondRead;
        Complete(0);
        await firstRead;

        var nextRead = Read();
        Assert.That(_builds, Has.Count.EqualTo(3), "Neither overlapping build may leave its graph in the cache.");
        var graph = Complete(2);

        Assert.That(await Graph(nextRead), Is.SameAs(graph));
    }

    /// <summary>The data provider skips a header that it cannot read, so a cancelled build can end with an incomplete graph.</summary>
    [Test]
    public async Task Get_CancelledRequestWhoseBuildStillEnds_TheNextReadBuildsAgain()
    {
        using var request = new CancellationTokenSource();
        var cancelledRead = Read(request.Token);
        await request.CancelAsync();
        Complete(0);
        await cancelledRead;

        var nextRead = Read();
        Assert.That(_builds, Has.Count.EqualTo(2), "The graph of a cancelled build must not be in the cache.");
        var graph = Complete(1);

        Assert.That(await Graph(nextRead), Is.SameAs(graph));
    }

    /// <summary>Starts a request, with its own controller and service as in the API. It runs until the build waits.</summary>
    private Task<ActionResult<DependencyGraphResponse>> Read(CancellationToken cancellationToken = default)
    {
        var service = Substitute.For<IDependencyGraphService>();
        service.GetDependencyGraphAsync(Arg.Any<CancellationToken>()).Returns(_ =>
        {
            var build = new TaskCompletionSource<DependencyGraphResponse>();
            _builds.Add(build);
            return build.Task;
        });
        return new DependencyGraphController(Substitute.For<ILogger<DependencyGraphController>>(), service, _memoryCache).Get(cancellationToken);
    }

    private DependencyGraphResponse Complete(int build)
    {
        var graph = new DependencyGraphResponse();
        _builds[build].SetResult(graph);
        return graph;
    }

    /// <summary>The graph of a read that must be complete by now. The time limit stops a test that would wait forever.</summary>
    private static async Task<DependencyGraphResponse> Graph(Task<ActionResult<DependencyGraphResponse>> read) =>
        (DependencyGraphResponse)((OkObjectResult)(await read.WaitAsync(TimeSpan.FromSeconds(10))).Result!).Value!;

    /// <summary>A read that must come from the cache: it starts no build.</summary>
    private async Task<DependencyGraphResponse> CachedGraph()
    {
        var builds = _builds.Count;
        var read = Read();
        Assert.That(_builds, Has.Count.EqualTo(builds), "The read must come from the cache.");
        return await Graph(read);
    }

    /// <summary>A real save, so that the test uses the clear of the API.</summary>
    private async Task Save()
    {
        var auditLogHandler = Substitute.For<IAuditLogHandler>();
        auditLogHandler.AuditLogConfiguration(default!, default!, default, default!, default!).ReturnsForAnyArgs(Task.CompletedTask);
        var controller = new ConfigurationsController(Substitute.For<ILogger<ConfigurationsController>>(), Substitute.For<IAdminDataProvider>(), _memoryCache, auditLogHandler)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };
        var result = await controller.Insert(new ConfigurationHeader { Id = "h1", Name = "Test", Configurations = new List<Configuration>() }, CancellationToken.None);
        Assert.That(result, Is.InstanceOf<OkResult>());
    }
}
