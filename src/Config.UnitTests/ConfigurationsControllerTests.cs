using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using NSubstitute;
using NUnit.Framework;
using pote.Config.Admin.Api.Controllers;
using pote.Config.Admin.Api.Helpers;
using pote.Config.Admin.Api.Services;
using pote.Config.Admin.Api.Model;
using pote.Config.Admin.Api.Model.RequestResponse;
using pote.Config.DataProvider.Interfaces;

namespace pote.Config.UnitTests;

[TestFixture]
public class ConfigurationsControllerTests
{
    private ConfigurationsController _controller = null!;
    private IAdminDataProvider _dataProvider = null!;
    private MemoryCache _memoryCache = null!;

    [SetUp]
    public void Setup()
    {
        var logger = Substitute.For<ILogger<ConfigurationsController>>();
        _dataProvider = Substitute.For<IAdminDataProvider>();
        _memoryCache = new MemoryCache(new MemoryCacheOptions());
        var auditLogHandler = Substitute.For<IAuditLogHandler>();
        auditLogHandler.AuditLogConfiguration(default!, default!, default, default!, default!).ReturnsForAnyArgs(Task.CompletedTask);
        _controller = new ConfigurationsController(logger, _dataProvider, _memoryCache, auditLogHandler);
        _controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.Name, "jdoe") }, "Test"))
            }
        };
    }

    [Test]
    public async Task Insert_PassesUserAsAuthor_AndClearsTokenAndNote()
    {
        var header = new ConfigurationHeader
        {
            Name = "Test",
            Configurations = new List<Configuration> { new() { Json = """{"key":"value"}""", Applications = "[]", Environments = "[]" } }
        };

        var result = await _controller.Insert(header, CancellationToken.None);

        Assert.That(result, Is.InstanceOf<OkResult>());
        await _dataProvider.Received(1).InsertConfiguration(
            Arg.Any<Config.DbModel.ConfigurationHeader>(),
            Arg.Any<CancellationToken>(),
            Arg.Is<SaveOptions?>(o => o != null && o.Mode == SaveMode.Upsert && o.UpdatedBy == "jdoe" && o.UpdatedByToken == null && o.ChangeNote == null && o.ExpectedVersion == null));
    }

    [Test]
    public async Task Delete_PassesUserName()
    {
        var result = await _controller.Delete("h1", false);

        Assert.That(result, Is.InstanceOf<OkResult>());
        _dataProvider.Received(1).DeleteConfiguration("h1", false, "jdoe");
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task Delete_ClearsTheDependencyGraphCache(bool permanent)
    {
        _memoryCache.Set(DependencyGraphService.CacheName, new object());

        await _controller.Delete("h1", permanent);

        Assert.That(_memoryCache.TryGetValue(DependencyGraphService.CacheName, out _), Is.False);
    }

    [Test]
    public async Task HeaderHistory_ReturnsTheHeadersOfTheEntries()
    {
        _dataProvider.GetHeaderHistory("h1", 1, 10, Arg.Any<CancellationToken>()).Returns(new List<HeaderHistoryEntry>
        {
            new() { Id = 7, CreatedUtc = DateTime.UtcNow, Header = new Config.DbModel.ConfigurationHeader { Id = "h1", Name = "V2" } },
            new() { Id = 3, CreatedUtc = DateTime.UtcNow, Header = new Config.DbModel.ConfigurationHeader { Id = "h1", Name = "V1" } }
        });
        _dataProvider.GetApplications(Arg.Any<CancellationToken>()).Returns(new List<Config.DbModel.Application>());
        _dataProvider.GetEnvironments(Arg.Any<CancellationToken>()).Returns(new List<Config.DbModel.Environment>());

        var result = await _controller.GetHistory(new HeaderHistoryRequest { Id = "h1", Page = 1, PageSize = 10 }, CancellationToken.None);

        var response = (HeaderHistoryResponse)((OkObjectResult)result.Result!).Value!;
        Assert.That(response.History.Select(h => h.Name), Is.EqualTo(new[] { "V2", "V1" }));
        Assert.That(response.Page, Is.EqualTo(1));
        Assert.That(response.PageSize, Is.EqualTo(10));
    }

    [Test]
    public async Task SectionHistory_ReturnsAuthorAndChangeNoteOfEachEntry()
    {
        Config.DbModel.Configuration Section(string json) => new()
        {
            HeaderId = "h1", Id = "c1", Json = json, IsActive = true,
            Applications = new List<string> { "app1" }, Environments = new List<string> { "env1" }
        };
        _dataProvider.GetConfigurationHistory("h1", "c1", 1, 10, Arg.Any<CancellationToken>()).Returns(new List<SectionHistoryEntry>
        {
            new() { Section = Section("""{"v":3}"""), UpdatedBy = "Paw", UpdatedByToken = "Claude", ChangeNote = "agent note" },
            new() { Section = Section("""{"v":2}"""), UpdatedBy = "jdoe" },
            new() { Section = Section("""{"v":1}""") }
        });
        _dataProvider.GetApplications(Arg.Any<CancellationToken>()).Returns(new List<Config.DbModel.Application> { new() { Id = "app1", Name = "App" } });
        _dataProvider.GetEnvironments(Arg.Any<CancellationToken>()).Returns(new List<Config.DbModel.Environment> { new() { Id = "env1", Name = "Test" } });

        var result = await _controller.GetHistory(new ConfigurationHistoryRequest { HeaderId = "h1", Id = "c1", Page = 1, PageSize = 10 }, CancellationToken.None);

        var response = (ConfigurationHistoryResponse)((OkObjectResult)result.Result!).Value!;
        Assert.That(response.History.Select(h => h.UpdatedBy), Is.EqualTo(new[] { "Paw (token: Claude)", "jdoe", "unknown" }));
        Assert.That(response.History.Select(h => h.ChangeNote), Is.EqualTo(new[] { "agent note", null, null }));
        // The section fields stay as they were.
        Assert.That(response.History.Select(h => h.Json), Is.EqualTo(new[] { """{"v":3}""", """{"v":2}""", """{"v":1}""" }));
        Assert.That(response.History.All(h => h.Id == "c1" && h.HeaderId == "h1" && h.IsActive), Is.True);
        Assert.That(response.History[0].Applications, Does.Contain("\"Name\":\"App\""));
        Assert.That(response.History[0].Environments, Does.Contain("\"Name\":\"Test\""));
    }

    [Test]
    public async Task Insert_ValidJson_ReturnsOk()
    {
        _dataProvider.InsertConfiguration(Arg.Any<Config.DbModel.ConfigurationHeader>(), Arg.Any<CancellationToken>(), Arg.Any<SaveOptions?>())
            .Returns(1);

        var header = new ConfigurationHeader
        {
            Name = "Test",
            Configurations = new List<Configuration>
            {
                new() { Json = """{"key":"value"}""", Applications = "[]", Environments = "[]" }
            }
        };

        var result = await _controller.Insert(header, CancellationToken.None);

        Assert.That(result, Is.InstanceOf<OkResult>());
    }

    [Test]
    public async Task Insert_InvalidJson_ReturnsBadRequest()
    {
        var header = new ConfigurationHeader
        {
            Name = "Test",
            Configurations = new List<Configuration>
            {
                new() { Json = "{invalid json}" }
            }
        };

        var result = await _controller.Insert(header, CancellationToken.None);

        Assert.That(result, Is.TypeOf<BadRequestObjectResult>());
    }

    [Test]
    public async Task Insert_EmptyJson_ReturnsBadRequest()
    {
        var header = new ConfigurationHeader
        {
            Name = "Test",
            Configurations = new List<Configuration>
            {
                new() { Json = "" }
            }
        };

        var result = await _controller.Insert(header, CancellationToken.None);

        Assert.That(result, Is.TypeOf<BadRequestObjectResult>());
    }

    [Test]
    public async Task Insert_MultipleConfigurations_OneInvalid_ReturnsBadRequest()
    {
        var header = new ConfigurationHeader
        {
            Name = "Test",
            Configurations = new List<Configuration>
            {
                new() { Json = """{"key":"value"}""" },
                new() { Json = "not json" }
            }
        };

        var result = await _controller.Insert(header, CancellationToken.None);

        Assert.That(result, Is.TypeOf<BadRequestObjectResult>());
    }

    // A delete of a section is a save with the stored section marked as deleted.
    [TestCase("")]
    [TestCase("{invalid json}")]
    public async Task Insert_DeletedSectionWithoutValidJson_IsSaved(string json)
    {
        var header = new ConfigurationHeader
        {
            Name = "Test",
            Configurations = new List<Configuration>
            {
                new() { Id = "kept", Json = """{"key":"value"}""", Applications = "[]", Environments = "[]" },
                new() { Id = "gone", Json = json, Applications = "[]", Environments = "[]", Deleted = true }
            }
        };

        var result = await _controller.Insert(header, CancellationToken.None);

        Assert.That(result, Is.InstanceOf<OkResult>());
        await _dataProvider.Received(1).InsertConfiguration(
            Arg.Is<Config.DbModel.ConfigurationHeader>(h => h.Configurations.Single(c => c.Id == "gone").Deleted),
            Arg.Any<CancellationToken>(),
            Arg.Any<SaveOptions?>());
    }
}
