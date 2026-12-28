using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using NUnit.Framework;
using pote.Config.Admin.Api.Mappers;
using pote.Config.Admin.Api.Services;
using pote.Config.DataProvider.Interfaces;
using pote.Config.DbModel;

namespace pote.Config.UnitTests;

[TestFixture]
public class DependencyGraphServiceTests
{
    [Test]
    public async Task GetDependencyGraph_LeavesOutTheReferencesOfADeletedSection()
    {
        static ConfigurationHeader Header(string id, string name, params Configuration[] sections) =>
            new() { Id = id, Name = name, Configurations = new List<Configuration>(sections) };
        static Configuration Section(string id, string json, bool deleted = false) =>
            new() { Id = id, Json = json, Deleted = deleted, IsActive = true, Applications = new List<string>(), Environments = new List<string>() };
        var dataProvider = Substitute.For<IAdminDataProvider>();
        dataProvider.GetApplications(Arg.Any<CancellationToken>()).Returns(new List<Application>());
        dataProvider.GetEnvironments(Arg.Any<CancellationToken>()).Returns(new List<Environment>());
        dataProvider.GetAllConfigurationHeaders(Arg.Any<CancellationToken>()).Returns(new List<ConfigurationHeader>
        {
            Header("target", "Target", Section("s1", "{}")),
            Header("live", "Live", Section("s2", """{"a":"$ref:Target#"}""")),
            Header("old", "Old", Section("s3", "{}"), Section("s4", """{"a":"$ref:Target#"}""", deleted: true))
        });

        var graph = await new DependencyGraphService(dataProvider).GetDependencyGraphAsync(CancellationToken.None);

        Assert.That(graph.Edges.Where(e => e.ToId == "target").Select(e => e.FromId).Distinct(), Is.EqualTo(new[] { "live" }));
    }

    [Test, Explicit]
    public async Task Test_GetReferenceMap()
    {
        var dataProvider = new TestDataProvider();
        var graphService = new DependencyGraphService(dataProvider);
        var headers = new List<ConfigurationHeader> { dataProvider.GetConfiguration("HeaderId1", CancellationToken.None).Result };
        var applications = await dataProvider.GetApplications(CancellationToken.None);
        var environments = await dataProvider.GetEnvironments(CancellationToken.None);
        var apiHeaders = ConfigurationMapper.ToApi(headers, applications, environments);
        var referenceMap = graphService.GetReferenceMap(apiHeaders);
    }
}