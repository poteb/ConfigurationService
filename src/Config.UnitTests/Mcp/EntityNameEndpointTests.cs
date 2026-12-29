using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Tasks;
using Dapper;
using NUnit.Framework;

namespace pote.Config.UnitTests.Mcp;

/// <summary><c>POST /Applications</c> and <c>POST /Environments</c> on the test host: the answers for a refused name.</summary>
[TestFixture("Applications", "An application")]
[TestFixture("Environments", "An environment")]
public class EntityNameEndpointTests
{
    private readonly string _path;
    private readonly string _entity;
    private AdminApiFactory _factory = null!;
    private HttpClient _http = null!;

    public EntityNameEndpointTests(string path, string entity)
    {
        _path = path;
        _entity = entity;
    }

    [SetUp]
    public async Task SetUp()
    {
        _factory = new AdminApiFactory(mcpEnabled: false);
        _http = _factory.CreateClient(_factory.Users.AddSession(_factory.Users.AddUser("user1")));
        Assert.That((await Post("1", "Shop")).StatusCode, Is.EqualTo(HttpStatusCode.OK));
    }

    [TearDown]
    public void TearDown()
    {
        _http.Dispose();
        _factory.Dispose();
    }

    private Task<HttpResponseMessage> Post(string id, string name) => _http.PostAsJsonAsync($"/{_path}", new { id, name });

    private async Task<int> AuditRows() =>
        await (await _factory.Database.CreateOpenConnection()).ExecuteScalarAsync<int>("SELECT COUNT(*) FROM [AuditLog]");

    [TestCase("")]
    [TestCase("  ")]
    [TestCase("\u200B \u200B")]
    public async Task EmptyName_400(string name) =>
        await AssertRefused(await PostAndKeepState("2", name), HttpStatusCode.BadRequest, "The name must not be empty.");

    [Test]
    public async Task DuplicateName_OtherCaseAndSpaces_409() =>
        await AssertRefused(await PostAndKeepState("2", " sHOP "), HttpStatusCode.Conflict, $"{_entity} named \"Shop\" already exists.");

    [Test]
    public async Task SameRowAgain_AndAnotherName_200()
    {
        Assert.That((await Post("1", "Shop")).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That((await Post("2", "Billing")).StatusCode, Is.EqualTo(HttpStatusCode.OK));
    }

    /// <summary>Posts, and checks that the list and the audit log did not change.</summary>
    private async Task<HttpResponseMessage> PostAndKeepState(string id, string name)
    {
        var list = await _http.GetStringAsync($"/{_path}");
        var audit = await AuditRows();
        Assert.That(audit, Is.EqualTo(1), "the accepted save of the set-up has its audit row");

        var response = await Post(id, name);

        Assert.That(await _http.GetStringAsync($"/{_path}"), Is.EqualTo(list));
        Assert.That(await AuditRows(), Is.EqualTo(audit));
        return response;
    }

    private static async Task AssertRefused(HttpResponseMessage response, HttpStatusCode status, string message)
    {
        Assert.That(response.StatusCode, Is.EqualTo(status));
        // The exact body: the web client reads the lower-case "errors".
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.That(body.RootElement.EnumerateObject().Select(p => p.Name), Is.EqualTo(new[] { "errors" }));
        Assert.That(body.RootElement.GetProperty("errors").EnumerateArray().Select(e => e.GetString()), Is.EqualTo(new[] { message }));
    }
}
