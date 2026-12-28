using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Dapper;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using pote.Config.DataProvider.Interfaces;
using pote.Config.DbModel;

namespace pote.Config.UnitTests.Mcp;

/// <summary><c>GET /DependencyGraph</c> on the test host: the wiring, the stored data and the JSON the client reads.</summary>
[TestFixture]
public class DependencyGraphEndpointTests
{
    private const string App = "11111111-0000-0000-0000-000000000001";
    private const string Env = "22222222-0000-0000-0000-000000000001";
    private const string PlainId = "33333333-0000-0000-0000-000000000001";
    private const string EncryptedId = "33333333-0000-0000-0000-000000000002";
    private const string SecretId = "55555555-0000-0000-0000-000000000001";
    private const string BrokenSecretId = "55555555-0000-0000-0000-000000000002";
    private const string DeletedSecretId = "55555555-0000-0000-0000-000000000003";
    private const string SecretValue = "hunter2-secret-value";

    [Test]
    public async Task Get_HasTheUsagesOfTheSecrets_AndNoSecretValue()
    {
        using var factory = new AdminApiFactory(mcpEnabled: false);
        await Seed(factory);
        using var http = factory.CreateClient(factory.Users.AddSession(factory.Users.AddUser("reader")));

        var response = await http.GetAsync("/DependencyGraph");

        var json = await response.Content.ReadAsStringAsync();
        Assert.That(response.IsSuccessStatusCode, Is.True, json);
        Assert.That(json, Does.Not.Contain(SecretValue));
        using var document = JsonDocument.Parse(json);
        // The field names are those of the web client and of its e2e mock (e2e/mocks.ts, MockEdge).
        var edges = document.RootElement.GetProperty("edges").EnumerateArray()
            .Select(e => (FromId: Text(e, "fromId"), FromName: Text(e, "fromName"), ToId: Text(e, "toId"), ToName: Text(e, "toName")))
            .Where(e => e.ToId is not (App or Env));
        Assert.That(edges, Is.EquivalentTo(new[]
        {
            (PlainId, "Plain", SecretId, "ApiKey"),
            (EncryptedId, "Encrypted", SecretId, "ApiKey"),
            (PlainId, "Plain", BrokenSecretId, "Broken")
        }));
        var vertices = document.RootElement.GetProperty("vertices").EnumerateArray().Select(v => Text(v, "id"));
        Assert.That(vertices, Is.EquivalentTo(new[] { App, Env, PlainId, EncryptedId, SecretId, BrokenSecretId }), "the deleted secret has no vertex");
    }

    private static string Text(JsonElement element, string name) => element.GetProperty(name).GetString()!;

    private static async Task Seed(AdminApiFactory factory)
    {
        using var scope = factory.Services.CreateScope();
        var data = scope.ServiceProvider.GetRequiredService<IAdminDataProvider>();
        var ct = CancellationToken.None;
        await data.UpsertApplication(new Application { Id = App, Name = "App" }, ct);
        await data.UpsertEnvironment(new Environment { Id = Env, Name = "Env" }, ct);
        await data.InsertConfiguration(Header(PlainId, "Plain", """{"a":"$refs:ApiKey#","b":"$refs:Broken#","c":"$refs:Gone#"}""", encrypted: false), ct);
        await data.InsertConfiguration(Header(EncryptedId, "Encrypted", """{"a":"$refs:ApiKey#"}""", encrypted: true), ct);
        await data.InsertSecret(Secret(SecretId, "ApiKey"), ct);
        await data.InsertSecret(Secret(BrokenSecretId, "Broken"), ct);
        var deleted = Secret(DeletedSecretId, "Gone");
        deleted.Deleted = true;
        await data.InsertSecret(deleted, ct);

        var conn = await factory.Database.CreateOpenConnection(ct);
        var stored = await conn.ExecuteScalarAsync<string>("SELECT [Json] FROM [Configurations] WHERE [HeaderId] = @EncryptedId", new { EncryptedId });
        Assert.That(stored, Does.Not.Contain("ApiKey"), "the configuration is stored encrypted");
        // The value of another key: 32 bytes of base64 that this key cannot decrypt.
        await conn.ExecuteAsync("UPDATE [Secrets] SET [Value] = @Value WHERE [HeaderId] = @BrokenSecretId",
            new { Value = System.Convert.ToBase64String(new byte[32]), BrokenSecretId });
        Assert.That((await data.GetAllSecretHeaders(ct)).Select(s => s.Id), Is.EqualTo(new[] { SecretId }), "the broken value cannot be decrypted");
    }

    private static ConfigurationHeader Header(string id, string name, string json, bool encrypted) => new()
    {
        Id = id, Name = name, IsActive = true, IsJsonEncrypted = encrypted,
        Configurations = new List<Configuration>
        {
            new() { HeaderId = id, Json = json, IsActive = true, IsJsonEncrypted = encrypted, Applications = new() { App }, Environments = new() { Env } }
        }
    };

    private static SecretHeader Secret(string id, string name) => new()
    {
        Id = id, Name = name, IsActive = true,
        Secrets = new List<Secret> { new() { HeaderId = id, Value = SecretValue, Applications = new() { App }, Environments = new() { Env } } }
    };
}
