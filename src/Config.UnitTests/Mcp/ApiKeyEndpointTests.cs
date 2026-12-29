using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Dapper;
using NUnit.Framework;
using pote.Config.Encryption;

namespace pote.Config.UnitTests.Mcp;

/// <summary><c>ApiKeys</c> on the test host. The keys are made up.</summary>
[TestFixture]
public class ApiKeyEndpointTests
{
    private AdminApiFactory _factory = null!;
    private HttpClient _http = null!;
    /// <summary>The text of each answer other than show and copy.</summary>
    private List<string> _answers = null!;

    [SetUp]
    public async Task SetUp()
    {
        _factory = new AdminApiFactory(mcpEnabled: false);
        _http = _factory.CreateClient(_factory.Users.AddSession(_factory.Users.AddUser("user1")));
        _answers = new List<string>();
        await Insert("shop", "csk_shop");
        await Insert("billing", "csk_billing");
    }

    [TearDown]
    public void TearDown()
    {
        _http.Dispose();
        _factory.Dispose();
    }

    private async Task Execute(string sql, object? parameters = null) =>
        await (await _factory.Database.CreateOpenConnection()).ExecuteAsync(sql, parameters);

    private Task Insert(string name, string key) =>
        Execute("INSERT INTO [ApiKeys] ([Name], [Key]) VALUES (@name, @key)", new { name, key = EncryptionHandler.Encrypt(key, AdminApiFactory.EncryptionKey) });

    private async Task<List<string>> AuditRows() =>
        (await (await _factory.Database.CreateOpenConnection()).QueryAsync<(string Type, string Id, string User, string Action, string Content)>(
            "SELECT [EntityType], [EntityId], [Username], [Action], [Content] FROM [AuditLog] ORDER BY [Id]"))
        .Select(r => $"{r.Type} {r.Id} {r.User} {r.Action} {r.Content}").ToList();

    private async Task<(HttpStatusCode Status, JsonElement Body)> Post(string call, object body)
    {
        using var response = await _http.PostAsJsonAsync($"/ApiKeys/{call}", body);
        Assert.That(response.Headers.CacheControl?.ToString(), Is.EqualTo("no-store"));
        var text = await response.Content.ReadAsStringAsync();
        if (!response.IsSuccessStatusCode || (call != "show" && call != "copy"))
            _answers.Add(text);
        return (response.StatusCode, text == "" ? default : JsonDocument.Parse(text).RootElement);
    }

    private async Task<Dictionary<string, string>> List()
    {
        using var response = await _http.GetAsync("/ApiKeys");
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(response.Headers.CacheControl?.ToString(), Is.EqualTo("no-store"));
        var text = await response.Content.ReadAsStringAsync();
        _answers.Add(text);
        var keys = JsonDocument.Parse(text).RootElement.GetProperty("keys").EnumerateArray().ToList();
        foreach (var key in keys)
            Assert.That(key.EnumerateObject().Select(p => p.Name), Is.EqualTo(new[] { "name", "version" }));
        return keys.ToDictionary(k => k.GetProperty("name").GetString()!, k => k.GetProperty("version").GetString()!);
    }

    private async Task AssertRefused(string call, object body, HttpStatusCode status, string message)
    {
        var list = await List();
        var audit = await AuditRows();

        var (actual, answer) = await Post(call, body);

        Assert.That(actual, Is.EqualTo(status));
        // The exact body: the web client reads the lower-case "errors".
        Assert.That(answer.EnumerateObject().Select(p => p.Name), Is.EqualTo(new[] { "errors" }));
        Assert.That(answer.GetProperty("errors").EnumerateArray().Select(e => e.GetString()), Is.EqualTo(new[] { message }));
        Assert.That(await List(), Is.EqualTo(list));
        Assert.That(await AuditRows(), Is.EqualTo(audit));
    }

    [Test]
    public async Task EachCall_WorksAndHasItsAuditRow()
    {
        var versions = await List();

        var (status, shown) = await Post("show", new { name = "shop" });
        Assert.That(status, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(shown.GetProperty("key").GetString(), Is.EqualTo("csk_shop"));
        Assert.That(shown.GetProperty("version").GetString(), Is.EqualTo(versions["shop"]));
        Assert.That((await Post("copy", new { name = "billing" })).Body.GetProperty("key").GetString(), Is.EqualTo("csk_billing"));

        Assert.That((await Post("add", new { name = " Ærø ", key = "csk_new" })).Body.GetProperty("name").GetString(), Is.EqualTo("Ærø"));
        var (_, changed) = await Post("change", new { name = "shop", version = versions["shop"], newKey = "csk_2" });
        // The version of the answer is good for the next call.
        var (_, renamed) = await Post("change", new { name = "shop", version = changed.GetProperty("version").GetString(), newName = "store" });
        Assert.That((await Post("delete", new { name = "billing", version = versions["billing"] })).Status, Is.EqualTo(HttpStatusCode.OK));

        versions = await List();
        Assert.That(versions.Keys, Is.EquivalentTo(new[] { "Ærø", "store" }));
        Assert.That(versions["store"], Is.EqualTo(renamed.GetProperty("version").GetString()));
        Assert.That((await Post("copy", new { name = "store" })).Body.GetProperty("key").GetString(), Is.EqualTo("csk_2"));
        Assert.That(await AuditRows(), Is.EqualTo(new[]
        {
            "ApiKeys 0 user1 Show {\"name\":\"shop\"}",
            "ApiKeys 0 user1 Copy {\"name\":\"billing\"}",
            "ApiKeys 0 user1 Add {\"name\":\"Ærø\"}",
            "ApiKeys 0 user1 Change {\"name\":\"shop\",\"keyChanged\":true}",
            "ApiKeys 0 user1 Change {\"name\":\"shop\",\"newName\":\"store\",\"keyChanged\":false}",
            "ApiKeys 0 user1 Delete {\"name\":\"billing\"}",
            "ApiKeys 0 user1 Copy {\"name\":\"store\"}"
        }));
    }

    [Test]
    public async Task TwoUsers_DifferentKeys_BothSucceed_TheSameKey_409()
    {
        var loaded = await List();
        Assert.That((await Post("change", new { name = "shop", version = loaded["shop"], newKey = "csk_a" })).Status, Is.EqualTo(HttpStatusCode.OK));
        Assert.That((await Post("change", new { name = "billing", version = loaded["billing"], newKey = "csk_b" })).Status, Is.EqualTo(HttpStatusCode.OK));

        const string message = "The API key \"shop\" was changed or deleted after you loaded it.";
        await AssertRefused("change", new { name = "shop", version = loaded["shop"], newKey = "csk_c" }, HttpStatusCode.Conflict, message);
        await AssertRefused("delete", new { name = "shop", version = loaded["shop"] }, HttpStatusCode.Conflict, message);
        await AssertRefused("delete", new { name = "gone", version = "x" }, HttpStatusCode.Conflict, message.Replace("shop", "gone"));
        Assert.That((await Post("show", new { name = "shop" })).Body.GetProperty("key").GetString(), Is.EqualTo("csk_a"));
    }

    [Test]
    public async Task OtherRefusals()
    {
        var version = (await List())["shop"];
        await AssertRefused("add", new { name = " SHOP", key = "csk_x" }, HttpStatusCode.Conflict, "An API key named \"shop\" already exists.");
        await AssertRefused("change", new { name = "shop", version, newName = "Billing" }, HttpStatusCode.Conflict, "An API key named \"billing\" already exists.");
        await AssertRefused("add", new { name = "", key = "csk_x" }, HttpStatusCode.BadRequest, "The name must not be empty.");
        await AssertRefused("add", new { name = new string('x', 201), key = "csk_x" }, HttpStatusCode.BadRequest, "The name is too long (at most 200 characters).");
        await AssertRefused("add", new { name = "new", key = " " }, HttpStatusCode.BadRequest, "The key must not be empty.");
        await AssertRefused("add", new { name = "new", key = new string('k', 368) }, HttpStatusCode.BadRequest, "The key is too long.");
        await AssertRefused("change", new { name = "shop", version }, HttpStatusCode.BadRequest, "There is nothing to change.");
        await AssertRefused("show", new { name = "gone" }, HttpStatusCode.NotFound, "The API key \"gone\" does not exist any more.");
        await AssertRefused("copy", new { name = "Shop" }, HttpStatusCode.NotFound, "The API key \"Shop\" does not exist any more.");
    }

    [TestCase("a/b %2F+c?d#e\\")]
    [TestCase("")]
    [TestCase(" a ")]
    public async Task AnyStoredName_CanBeUsed(string name)
    {
        await Insert(name, "csk_odd");

        Assert.That((await Post("show", new { name })).Body.GetProperty("key").GetString(), Is.EqualTo("csk_odd"));
        var (status, changed) = await Post("change", new { name, version = (await List())[name], newKey = "csk_odd2" });
        Assert.That(status, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(changed.GetProperty("name").GetString(), Is.EqualTo(name));
        Assert.That((await Post("delete", new { name, version = changed.GetProperty("version").GetString() })).Status, Is.EqualTo(HttpStatusCode.OK));
        Assert.That((await List()).Keys, Is.EquivalentTo(new[] { "shop", "billing" }));
    }

    [Test]
    public async Task WithoutAnAuditRow_NoKeyAndNoChange()
    {
        var before = await List();
        await Execute("CREATE TRIGGER [NoAudit] BEFORE INSERT ON [AuditLog] BEGIN SELECT RAISE(ABORT, 'audit refused'); END");

        foreach (var (call, body, error) in new (string, object, string)[]
                 {
                     ("show", new { name = "shop" }, "Failed to get the API key."),
                     ("copy", new { name = "shop" }, "Failed to get the API key."),
                     ("add", new { name = "new", key = "csk_x" }, "Failed to add the API key."),
                     ("change", new { name = "shop", version = before["shop"], newKey = "csk_x" }, "Failed to change the API key."),
                     ("delete", new { name = "shop", version = before["shop"] }, "Failed to delete the API key.")
                 })
        {
            var (status, answer) = await Post(call, body);
            Assert.That(status, Is.EqualTo(HttpStatusCode.InternalServerError), call);
            Assert.That(answer.GetProperty("detail").GetString(), Is.EqualTo(error));
        }

        Assert.That(string.Join("", _answers), Does.Not.Contain("audit refused").And.Not.Contain("csk_"));
        Assert.That(await List(), Is.EqualTo(before));
    }

    [Test]
    public async Task TheFullListPost_IsGone_AndChangesNothing()
    {
        var before = await List();

        using var response = await _http.PostAsJsonAsync("/ApiKeys", new { keys = new object[0] });

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.MethodNotAllowed));
        Assert.That(await List(), Is.EqualTo(before));
    }

    [Test]
    public async Task ABadBody_400_WithNoStoreAndNoKey()
    {
        using var response = await _http.PostAsync("/ApiKeys/add", new StringContent("{\"name\":null,\"key\":\"csk_marker\"}", Encoding.UTF8, "application/json"));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(response.Headers.CacheControl?.ToString(), Is.EqualTo("no-store"));
        Assert.That(await response.Content.ReadAsStringAsync(), Does.Not.Contain("csk_marker"));
    }

    [Test]
    public async Task GuestAndAnonymous_AreRefusedOnEachCall()
    {
        using var guest = _factory.CreateClient(_factory.Users.AddSession(_factory.Users.AddUser("guest", guest: true)));
        using var anonymous = _factory.CreateClient(null);
        var body = new { name = "shop", version = "x", key = "csk_x", newKey = "csk_x" };

        foreach (var (client, status) in new[] { (guest, HttpStatusCode.Forbidden), (anonymous, HttpStatusCode.Unauthorized) })
        {
            Assert.That((await client.GetAsync("/ApiKeys")).StatusCode, Is.EqualTo(status));
            foreach (var call in new[] { "show", "copy", "add", "change", "delete" })
                Assert.That((await client.PostAsJsonAsync($"/ApiKeys/{call}", body)).StatusCode, Is.EqualTo(status), call);
        }
        Assert.That(await AuditRows(), Is.Empty);
    }

    [Test]
    public async Task NoKey_InAnAnswer_AnAuditRowOrTheLog()
    {
        const string first = "csk_marker_one", second = "csk_marker_two";
        await Post("add", new { name = "m", key = first });
        await Post("add", new { name = "m", key = second });
        await Post("add", new { name = "long", key = second + new string('k', 400) });
        var old = (await List())["m"];
        await Post("change", new { name = "m", version = old, newKey = second });
        await Post("change", new { name = "m", version = old, newKey = first });
        await Post("show", new { name = "m" });
        await Post("copy", new { name = "m" });
        await Post("delete", new { name = "m", version = old });
        await Execute("ALTER TABLE [ApiKeys] RENAME TO [Gone]");
        Assert.That((await Post("change", new { name = "m", version = old, newKey = first })).Status, Is.EqualTo(HttpStatusCode.InternalServerError));
        Assert.That((await _http.GetAsync("/ApiKeys")).StatusCode, Is.EqualTo(HttpStatusCode.InternalServerError));

        var log = string.Join("\n", _factory.LogLines);
        // The log is the one of these calls.
        Assert.That(log, Does.Contain("API key write failed"));
        var places = string.Join("\n", _answers.Concat(await AuditRows()).Append(log));
        foreach (var key in new[] { first, second })
        {
            Assert.That(places, Does.Not.Contain(key));
            Assert.That(places, Does.Not.Contain(EncryptionHandler.Encrypt(key, AdminApiFactory.EncryptionKey)));
        }
        Assert.That(places, Does.Not.Contain("csk_marker"));
    }
}
