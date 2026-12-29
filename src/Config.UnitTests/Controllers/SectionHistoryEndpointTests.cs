using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using NSubstitute;
using NUnit.Framework;
using pote.Config.Admin.Api.Controllers;
using pote.Config.Admin.Api.Model.RequestResponse;
using pote.Config.DataProvider.Interfaces;
using pote.Config.DataProvider.SqlServer;
using pote.Config.DbModel;
using pote.Config.Encryption;
using pote.Config.Shared;
using pote.Config.UnitTests.SqlServer;

namespace pote.Config.UnitTests.Controllers;

/// <summary>
/// <c>POST Configurations/history</c> on the SQLite-backed SQL Server provider, so the stored history snapshots go
/// through the endpoint. Mirrors the DARK-50 proof on Test02: an older save without author, the agent save with
/// <c>McpChecklistProbe</c> and its change note, then a human save.
/// </summary>
[TestFixture]
public class SectionHistoryEndpointTests
{
    private const string ProbeNote = "DARK-47 checklist M5: add test key McpChecklistProbe (will be reverted)";
    private const string ProbeJson = """{"A":1,"McpChecklistProbe":"M5"}""";

    private InMemorySqlConnectionFactory _factory = null!;
    private SqliteAdminDataProvider _provider = null!;
    private ConfigurationsController _controller = null!;

    [SetUp]
    public void SetUp()
    {
        _factory = new InMemorySqlConnectionFactory();
        var applications = Substitute.For<IApplicationDataAccess>();
        applications.GetApplications(Arg.Any<CancellationToken>()).Returns(new List<Application> { new() { Id = "app1", Name = "TurplanService" } });
        var environments = Substitute.For<IEnvironmentDataAccess>();
        environments.GetEnvironments(Arg.Any<CancellationToken>()).Returns(new List<DbModel.Environment> { new() { Id = "env1", Name = "Test02" } });

        _provider = new SqliteAdminDataProvider(_factory, applications, environments, Substitute.For<ISecretDataAccess>(),
            new EncryptionSettings { JsonEncryptionKey = "detteErEnVildtGodEncryptionKey11" }, Substitute.For<ILogger<AdminDataProvider>>());
        _controller = new ConfigurationsController(Substitute.For<ILogger<ConfigurationsController>>(), _provider,
            new MemoryCache(new MemoryCacheOptions()), Substitute.For<IAuditLogHandler>());
    }

    [TearDown]
    public void TearDown() => _factory.Dispose();

    private static ConfigurationHeader State(int minute, string json)
    {
        // The save copies header.CreatedUtc to every section, and the history is sorted on it: explicit times keep the order.
        var time = new DateTime(2026, 12, 11, 9, minute, 0, DateTimeKind.Utc);
        return new ConfigurationHeader
        {
            Id = "h1", Name = "Base-TurplanService-1", IsActive = true, CreatedUtc = time, UpdateUtc = time,
            Configurations = new List<Configuration>
            {
                new()
                {
                    Id = "c1", HeaderId = "h1", Json = json,
                    Applications = new List<string> { "app1" }, Environments = new List<string> { "env1" }
                }
            }
        };
    }

    [Test]
    public async Task SectionHistory_ShowsTheAgentAuthorAndNote_AndUnknownForOlderEntries()
    {
        await _provider.InsertConfiguration(State(1, """{"A":1}"""), CancellationToken.None); // before DARK-47: no author
        await _provider.InsertConfiguration(State(2, ProbeJson), CancellationToken.None,
            new SaveOptions { UpdatedBy = "Paw", UpdatedByToken = "Claude", ChangeNote = ProbeNote });
        await _provider.InsertConfiguration(State(3, """{"A":1}"""), CancellationToken.None, new SaveOptions { UpdatedBy = "jdoe" });

        var result = await _controller.GetHistory(
            new ConfigurationHistoryRequest { HeaderId = "h1", Id = "c1", Page = 1, PageSize = 10 }, CancellationToken.None);

        var history = ((ConfigurationHistoryResponse)((OkObjectResult)result.Result!).Value!).History;
        Assert.That(history, Has.Count.EqualTo(2));

        var probe = history.Single(h => h.Json.Contains("McpChecklistProbe"));
        Assert.That(probe.Json, Is.EqualTo(ProbeJson));
        Assert.That(probe.UpdatedBy, Is.EqualTo("Paw (token: Claude)"));
        Assert.That(probe.ChangeNote, Is.EqualTo(ProbeNote));
        Assert.That(probe.Environments, Does.Contain("Test02"));

        var older = history.Single(h => !h.Json.Contains("McpChecklistProbe"));
        Assert.That(older.UpdatedBy, Is.EqualTo("unknown"));
        Assert.That(older.ChangeNote, Is.Null);

        Assert.That(history[0], Is.SameAs(probe), "newest first");
    }
}
