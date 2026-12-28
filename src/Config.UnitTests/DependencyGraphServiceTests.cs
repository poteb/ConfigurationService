using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using NSubstitute;
using NUnit.Framework;
using pote.Config.Admin.Api.Mappers;
using pote.Config.Admin.Api.Model.RequestResponse;
using pote.Config.Admin.Api.Services;
using pote.Config.DataProvider.Interfaces;
using pote.Config.DbModel;

namespace pote.Config.UnitTests;

[TestFixture]
public class DependencyGraphServiceTests
{
    private IAdminDataProvider _dataProvider = null!;
    private ISecretDataAccess _secrets = null!;
    private RecordingLogger _logger = null!;

    [SetUp]
    public void SetUp()
    {
        _dataProvider = Substitute.For<IAdminDataProvider>();
        _dataProvider.GetApplications(Arg.Any<CancellationToken>()).Returns(new List<Application>());
        _dataProvider.GetEnvironments(Arg.Any<CancellationToken>()).Returns(new List<Environment>());
        _secrets = Substitute.For<ISecretDataAccess>();
        _logger = new RecordingLogger();
        Secrets();
    }

    private static ConfigurationHeader Header(string id, string name, params Configuration[] sections) =>
        new() { Id = id, Name = name, Configurations = new List<Configuration>(sections) };

    private static Configuration Section(string id, string json, bool deleted = false) =>
        new() { Id = id, Json = json, Deleted = deleted, IsActive = true, Applications = new List<string>(), Environments = new List<string>() };

    private void Configurations(params ConfigurationHeader[] headers) =>
        _dataProvider.GetAllConfigurationHeaders(Arg.Any<CancellationToken>()).Returns(headers.ToList());

    private void Secrets(params SecretName[] secrets) =>
        _secrets.GetSecretIdsAndNames(Arg.Any<CancellationToken>()).Returns(secrets.ToList());

    private Task<DependencyGraphResponse> Graph() =>
        new DependencyGraphService(_dataProvider, _secrets, _logger).GetDependencyGraphAsync(CancellationToken.None);

    private static IEnumerable<string> UsersOf(DependencyGraphResponse graph, string id) =>
        graph.Edges.Where(e => e.ToId == id).Select(e => e.FromId);

    [Test]
    public async Task GetDependencyGraph_LeavesOutTheReferencesOfADeletedSection()
    {
        Configurations(
            Header("target", "Target", Section("s1", "{}")),
            Header("live", "Live", Section("s2", """{"a":"$ref:Target#"}""")),
            Header("old", "Old", Section("s3", "{}"), Section("s4", """{"a":"$ref:Target#"}""", deleted: true)));

        var graph = await Graph();

        Assert.That(UsersOf(graph, "target").Distinct(), Is.EqualTo(new[] { "live" }));
    }

    [Test]
    public async Task GetDependencyGraph_ASecretReferenceIsAUsageOfTheSecret()
    {
        Secrets(new SecretName("pwd", "Pwd"), new SecretName("other", "Other"));
        Configurations(Header("user", "User", Section("s1", """{"a":"$refs:Pwd#"}""")), Header("none", "None", Section("s2", """{"a":"$refs:Unknown#"}""")));

        var graph = await Graph();

        var edge = graph.Edges.Single();
        Assert.That((edge.FromId, edge.FromName, edge.ToId, edge.ToName), Is.EqualTo(("user", "User", "pwd", "Pwd")));
        Assert.That(graph.Vertices.Single(v => v.Id == "pwd").Edges, Is.EqualTo(new[] { edge.Id }));
        Assert.That(graph.Vertices.Single(v => v.Id == "user").Edges, Is.EqualTo(new[] { edge.Id }));
        Assert.That(graph.Vertices.Single(v => v.Id == "other").Edges, Is.Empty);
        // No secret value is read or decrypted for the graph.
        await _dataProvider.DidNotReceiveWithAnyArgs().GetAllSecretHeaders(default);
        await _dataProvider.DidNotReceiveWithAnyArgs().GetSecret(default!, default);
    }

    [Test]
    public async Task GetDependencyGraph_LeavesOutTheSecretReferencesOfADeletedSection()
    {
        Secrets(new SecretName("pwd", "Pwd"));
        Configurations(Header("old", "Old", Section("s1", "{}"), Section("s2", """{"a":"$refs:Pwd#"}""", deleted: true)));

        Assert.That((await Graph()).Edges, Is.Empty);
    }

    [Test]
    public async Task GetDependencyGraph_OneEdgePerConfigurationAndSecret()
    {
        Secrets(new SecretName("pwd", "Pwd"));
        Configurations(Header("user", "User", Section("s1", """{"a":"$refs:Pwd#","b":"$refs:Pwd#"}"""), Section("s2", """{"a":"$refs:PWD#"}""")));

        Assert.That(UsersOf(await Graph(), "pwd"), Is.EqualTo(new[] { "user" }));
    }

    [TestCase("Pwd", "$refs:pWD#")]
    [TestCase("Pwd", "$refs:Pwd #")]
    [TestCase("Pwd ", "$refs:Pwd#")]
    public async Task GetDependencyGraph_MatchesTheSecretNameAsTheDatabaseDoes(string name, string reference)
    {
        Secrets(new SecretName("pwd", name));
        Configurations(Header("user", "User", Section("s1", $$"""{"a":"{{reference}}"}""")));

        Assert.That(UsersOf(await Graph(), "pwd"), Is.EqualTo(new[] { "user" }));
    }

    [Test]
    public async Task GetDependencyGraph_TwoSecretsWithOneName_AreBothUsed()
    {
        Secrets(new SecretName("p1", "Pwd"), new SecretName("p2", "pwd"));
        Configurations(Header("user", "User", Section("s1", """{"a":"$refs:Pwd#"}""")));

        Assert.That((await Graph()).Edges.Select(e => e.ToId), Is.EquivalentTo(new[] { "p1", "p2" }));
    }

    [Test]
    public async Task GetDependencyGraph_SecretsDoNotChangeTheOtherUsages()
    {
        _dataProvider.GetApplications(Arg.Any<CancellationToken>()).Returns(new List<Application> { new() { Id = "app", Name = "App" } });
        _dataProvider.GetEnvironments(Arg.Any<CancellationToken>()).Returns(new List<Environment> { new() { Id = "env", Name = "Env" } });
        // The secret has the name of a configuration: only the prefix tells them apart.
        var section = Section("s2", """{"a":"$ref:Target#","b":"$refs:Target#"}""");
        section.Applications.Add("app");
        section.Environments.Add("env");
        Configurations(Header("target", "Target", Section("s1", "{}")), Header("user", "User", section));
        static List<(string, string, string, string)> Pairs(DependencyGraphResponse graph) =>
            graph.Edges.Where(e => e.ToId != "secret").Select(e => (e.FromId, e.FromName, e.ToId, e.ToName)).ToList();
        var before = Pairs(await Graph());

        Secrets(new SecretName("secret", "Target"));
        var graph = await Graph();

        Assert.That(before.Select(e => e.Item3), Is.EqualTo(new[] { "app", "env", "target" }));
        Assert.That(Pairs(graph), Is.EqualTo(before));
        Assert.That(UsersOf(graph, "secret"), Is.EqualTo(new[] { "user" }));
        Assert.That(graph.Edges.Where(e => e.FromId == "secret"), Is.Empty);
    }

    [Test]
    public async Task GetDependencyGraph_ASectionWithInvalidJson_IsLoggedWithoutItsContent()
    {
        Secrets(new SecretName("pwd", "Pwd"));
        Configurations(
            Header("broken", "Broken", Section("s1", """{"a":"$refs:Pwd#", hunter2 """)),
            Header("user", "User", Section("s2", """{"a":"$refs:Pwd#"}""")));

        var graph = await Graph();

        Assert.That(UsersOf(graph, "pwd"), Is.EqualTo(new[] { "user" }));
        var (level, message, exception) = _logger.Entries.Single();
        Assert.That(level, Is.EqualTo(LogLevel.Warning));
        Assert.That(message, Does.Contain("broken").And.Contain("s1").And.Not.Contain("hunter2").And.Not.Contain("Pwd"));
        Assert.That(exception, Is.Null);
    }

    [Test, Explicit]
    public async Task Test_GetReferenceMap()
    {
        var dataProvider = new TestDataProvider();
        var graphService = new DependencyGraphService(dataProvider, _secrets, _logger);
        var headers = new List<ConfigurationHeader> { dataProvider.GetConfiguration("HeaderId1", CancellationToken.None).Result };
        var applications = await dataProvider.GetApplications(CancellationToken.None);
        var environments = await dataProvider.GetEnvironments(CancellationToken.None);
        var apiHeaders = ConfigurationMapper.ToApi(headers, applications, environments);
        var referenceMap = graphService.GetReferenceMap(apiHeaders);
    }

    private sealed class RecordingLogger : ILogger<DependencyGraphService>
    {
        public List<(LogLevel Level, string Message, System.Exception? Exception)> Entries { get; } = new();
        public System.IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, System.Exception? exception, System.Func<TState, System.Exception?, string> formatter) =>
            Entries.Add((logLevel, formatter(state, exception), exception));
    }
}
