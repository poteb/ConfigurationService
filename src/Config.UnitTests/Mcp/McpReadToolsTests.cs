using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using pote.Config.DataProvider.Interfaces;
using pote.Config.DbModel;
using Environment = pote.Config.DbModel.Environment;

namespace pote.Config.UnitTests.Mcp;

/// <summary>
/// The read tools end to end over <c>/mcp</c> (spec: MCP tools → Read tools, Encrypted headers), on the task 05 test
/// host with data seeded through the SQLite-backed SqlServer provider. Every call uses a <c>read</c> token.
/// </summary>
[TestFixture]
public class McpReadToolsTests
{
    private const string SecretValue = "S3cr3t-Value";
    private const string SecretStoreValue = "Secret-Store-Value-42";

    private static readonly string[] ReadToolNames =
    {
        "list_configurations", "list_applications", "list_environments", "get_configuration",
        "resolve_configuration", "find_references", "list_secret_names", "get_configuration_history"
    };

    private AdminApiFactory _factory = null!;
    private McpTestClient _client = null!;

    // Seeded ids
    private const string App1 = "11111111-0000-0000-0000-000000000001";
    private const string App2 = "11111111-0000-0000-0000-000000000002";
    private const string Env1 = "22222222-0000-0000-0000-000000000001";
    private const string Env2 = "22222222-0000-0000-0000-000000000002";
    private const string DatabaseId = "33333333-0000-0000-0000-000000000001";
    private const string EncId = "33333333-0000-0000-0000-000000000002";
    private const string BillingId = "33333333-0000-0000-0000-000000000003";
    private const string InactiveId = "33333333-0000-0000-0000-000000000004";
    private const string GoneId = "33333333-0000-0000-0000-000000000005";
    private const string Dup1Id = "33333333-0000-0000-0000-000000000006";
    private const string Dup2Id = "33333333-0000-0000-0000-000000000007";
    private const string HistId = "33333333-0000-0000-0000-000000000008";
    private const string DeletedSectionId = "44444444-0000-0000-0000-000000000099";

    [OneTimeSetUp]
    public async Task OneTimeSetUp()
    {
        _factory = new AdminApiFactory(mcpEnabled: true);
        var token = _factory.Users.AddToken(_factory.Users.AddUser("reader"), TokenScopes.Read, name: "reader-agent");
        _client = new McpTestClient(_factory, token);
        await _client.Initialize();
        await Seed();
    }

    [OneTimeTearDown]
    public async Task OneTimeTearDown()
    {
        await _client.DisposeAsync();
        _factory.Dispose();
    }

    private static Configuration Section(string json, string app = App1, string env = Env1, bool active = true,
        bool deleted = false, bool encrypted = false, string? id = null) => new()
    {
        Id = id ?? Guid.NewGuid().ToString(), Json = json, IsActive = active, Deleted = deleted, IsJsonEncrypted = encrypted,
        Applications = new List<string> { app }, Environments = new List<string> { env }
    };

    private static ConfigurationHeader Header(string id, string name, params Configuration[] sections) => new()
    {
        Id = id, Name = name, IsActive = true, Configurations = sections.ToList()
    };

    private async Task Seed()
    {
        using var scope = _factory.Services.CreateScope();
        var data = scope.ServiceProvider.GetRequiredService<IAdminDataProvider>();
        var ct = CancellationToken.None;

        await data.UpsertApplication(new Application { Id = App1, Name = "Billing" }, ct);
        await data.UpsertApplication(new Application { Id = App2, Name = "Shop" }, ct);
        await data.UpsertEnvironment(new Environment { Id = Env1, Name = "Test" }, ct);
        await data.UpsertEnvironment(new Environment { Id = Env2, Name = "Prod" }, ct);
        await data.SetAgentsMayWrite(Env1, true, (_, _, _) => Task.CompletedTask, ct);

        var author = new SaveOptions { UpdatedBy = "alice", ChangeNote = "seed" };
        await data.InsertConfiguration(Header(DatabaseId, "Database",
            Section("""{"Host":"db1","Password":"$ref:Enc#Password","Cs":"Server=db1;Pwd=($ref:Enc#Password)","Secret":"$refs:ApiKey#"}"""),
            Section("""{"Old":"gone-xyz"}""", app: App2, env: Env2, deleted: true, id: DeletedSectionId)), ct, author);
        await data.InsertConfiguration(Header(EncId, "Enc",
            Section("{\"Password\":\"" + SecretValue + "\",\"Nested\":\"$ref:Database#Host\"}", encrypted: true)), ct, author);
        await data.InsertConfiguration(Header(BillingId, "Billing", Section("""{"Db":"$ref:Database#"}""")), ct,
            new SaveOptions { UpdatedBy = "bob", UpdatedByToken = "bob-agent", ChangeNote = "by agent" });
        var inactive = Header(InactiveId, "Inactive", Section("{}"));
        inactive.IsActive = false;
        await data.InsertConfiguration(inactive, ct);
        await data.InsertConfiguration(Header(GoneId, "Gone", Section("""{"X":"$ref:Database#"}""")), ct);
        data.DeleteConfiguration(GoneId, permanent: false, "alice");
        await data.InsertConfiguration(Header(Dup1Id, "Dup", Section("{}")), ct);
        await data.InsertConfiguration(Header(Dup2Id, "dup", Section("{}")), ct);

        // History: encrypted first, then plain twice (the plain past state is shown, the encrypted one is not).
        var histSection = Guid.NewGuid().ToString();
        var hist = Header(HistId, "Hist", Section("{\"P\":\"" + SecretValue + "\"}", id: histSection));
        hist.IsJsonEncrypted = true;
        await data.InsertConfiguration(hist, ct, new SaveOptions { UpdatedBy = "alice", ChangeNote = "encrypted v1" });
        await data.InsertConfiguration(Header(HistId, "Hist", Section("""{"P":"plain-v2"}""", id: histSection)), ct,
            new SaveOptions { UpdatedBy = "alice", ChangeNote = "plain v2" });
        await data.InsertConfiguration(Header(HistId, "Hist", Section("""{"P":"plain-v3"}""", id: histSection)), ct,
            new SaveOptions { UpdatedBy = "alice", ChangeNote = "plain v3" });

        var secretHeaderId = Guid.NewGuid().ToString();
        await data.InsertSecret(new SecretHeader
        {
            Id = secretHeaderId, Name = "ApiKey", IsActive = true,
            Secrets = new List<Secret>
            {
                new() { HeaderId = secretHeaderId, Value = SecretStoreValue, ValueType = "string", Applications = new() { App1 }, Environments = new() { Env1 } }
            }
        }, ct);
    }

    private static Dictionary<string, object?> Args(params (string Key, object? Value)[] pairs) =>
        pairs.ToDictionary(p => p.Key, p => p.Value);

    /// <summary>Calls a tool. Errors must be tool results with <c>isError: true</c>, not protocol errors.</summary>
    private Task<(string Json, bool IsError)> Call(string tool, Dictionary<string, object?>? args = null) =>
        _client.CallTool(tool, args);

    private async Task<JsonElement> CallOk(string tool, Dictionary<string, object?>? args = null)
    {
        var (json, isError) = await Call(tool, args);
        Assert.IsFalse(isError, $"{tool} failed: {json}");
        StringAssert.DoesNotContain(SecretValue, json);
        StringAssert.DoesNotContain(SecretStoreValue, json);
        StringAssert.DoesNotContain("\"$id\"", json);
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.Clone();
    }

    private async Task<string> CallError(string tool, Dictionary<string, object?>? args = null)
    {
        var (text, isError) = await Call(tool, args);
        Assert.IsTrue(isError, $"{tool} should fail: {text}");
        StringAssert.DoesNotContain(SecretValue, text);
        return text;
    }

    private static string[] Strings(JsonElement array) => array.EnumerateArray().Select(e => e.GetString()!).ToArray();

    // ---- tools/list ----------------------------------------------------------------------------

    [Test]
    public async Task ToolsList_HasTheEightReadTools_ReadOnly()
    {
        var tools = await _client.ListTools();

        foreach (var name in ReadToolNames)
        {
            var tool = tools.SingleOrDefault(t => t.Name == name);
            Assert.IsNotNull(tool, name);
            Assert.AreEqual(true, tool!.ProtocolTool.Annotations?.ReadOnlyHint, name);
            Assert.IsFalse(string.IsNullOrWhiteSpace(tool.Description), name);
        }
        StringAssert.Contains("$refs:", tools.Single(t => t.Name == "resolve_configuration").Description);
    }

    // ---- list_configurations -------------------------------------------------------------------

    [Test]
    public async Task ListConfigurations_Shape()
    {
        var rows = await CallOk("list_configurations");

        var byId = rows.EnumerateArray().ToDictionary(r => r.GetProperty("id").GetString()!);
        Assert.IsFalse(byId.ContainsKey(GoneId), "soft-deleted header absent");
        var db = byId[DatabaseId];
        Assert.AreEqual("Database", db.GetProperty("name").GetString());
        Assert.IsTrue(db.GetProperty("isActive").GetBoolean());
        Assert.IsFalse(db.GetProperty("isEncrypted").GetBoolean());
        Assert.AreEqual(1, db.GetProperty("sectionCount").GetInt32(), "soft-deleted section not counted");
        CollectionAssert.AreEqual(new[] { "Billing" }, Strings(db.GetProperty("applications")));
        CollectionAssert.AreEqual(new[] { "Test" }, Strings(db.GetProperty("environments")));
        Assert.AreEqual(1, db.GetProperty("version").GetInt32());
        Assert.AreEqual("alice", db.GetProperty("updatedBy").GetString());
        Assert.IsTrue(db.TryGetProperty("updatedUtc", out _));
        Assert.IsFalse(byId[InactiveId].GetProperty("isActive").GetBoolean(), "inactive header present");
        Assert.IsTrue(byId[EncId].GetProperty("isEncrypted").GetBoolean());
        Assert.AreEqual("bob (token: bob-agent)", byId[BillingId].GetProperty("updatedBy").GetString());
        Assert.AreEqual("unknown", byId[InactiveId].GetProperty("updatedBy").GetString());
    }

    [Test]
    public async Task ListConfigurations_Filter()
    {
        var rows = await CallOk("list_configurations", Args(("filter", "DUP")));

        CollectionAssert.AreEquivalent(new[] { Dup1Id, Dup2Id }, rows.EnumerateArray().Select(r => r.GetProperty("id").GetString()));
    }

    // ---- list_applications / list_environments / list_secret_names -----------------------------

    [Test]
    public async Task ListApplications_Shape()
    {
        var rows = await CallOk("list_applications");

        var billing = rows.EnumerateArray().Single(r => r.GetProperty("name").GetString() == "Billing");
        Assert.AreEqual(App1, billing.GetProperty("id").GetString());
    }

    [Test]
    public async Task ListEnvironments_Shape()
    {
        var rows = await CallOk("list_environments");

        var byName = rows.EnumerateArray().ToDictionary(r => r.GetProperty("name").GetString()!);
        Assert.AreEqual(Env1, byName["Test"].GetProperty("id").GetString());
        Assert.IsTrue(byName["Test"].GetProperty("agentsMayWrite").GetBoolean());
        Assert.IsFalse(byName["Prod"].GetProperty("agentsMayWrite").GetBoolean());
        CollectionAssert.AreEquivalent(new[] { "id", "name", "agentsMayWrite" }, byName["Test"].EnumerateObject().Select(p => p.Name));
    }

    [Test]
    public async Task ListSecretNames_IsOneJsonArrayOfNames()
    {
        var names = await CallOk("list_secret_names");

        CollectionAssert.AreEqual(new[] { "ApiKey" }, Strings(names));
    }

    // ---- get_configuration ---------------------------------------------------------------------

    [Test]
    public async Task GetConfiguration_Shape_NoDeletedSection()
    {
        var dto = await CallOk("get_configuration", Args(("name", "database")));

        Assert.AreEqual(DatabaseId, dto.GetProperty("id").GetString());
        Assert.AreEqual("seed", dto.GetProperty("changeNote").GetString());
        Assert.AreEqual(1, dto.GetProperty("version").GetInt32());
        var sections = dto.GetProperty("sections").EnumerateArray().ToList();
        Assert.AreEqual(1, sections.Count);
        Assert.AreNotEqual(DeletedSectionId, sections[0].GetProperty("id").GetString());
        StringAssert.Contains("$ref:Enc#Password", sections[0].GetProperty("json").GetString());
        CollectionAssert.AreEqual(new[] { "Billing" }, Strings(sections[0].GetProperty("applications")));
    }

    [Test]
    public async Task GetConfiguration_Encrypted_NoJson()
    {
        var dto = await CallOk("get_configuration", Args(("id", EncId)));

        Assert.IsTrue(dto.GetProperty("isEncrypted").GetBoolean());
        var section = dto.GetProperty("sections").EnumerateArray().Single();
        Assert.IsFalse(section.TryGetProperty("json", out _));
        Assert.IsTrue(section.GetProperty("isEncrypted").GetBoolean());
    }

    [Test]
    public async Task GetConfiguration_RawJsonHasNoReferencePreservation()
    {
        var (json, isError) = await Call("get_configuration", Args(("name", "Database")));

        Assert.IsFalse(isError, json);
        StringAssert.DoesNotContain("\"$id\"", json);
        StringAssert.DoesNotContain("\"$values\"", json);
    }

    [Test]
    public async Task GetConfiguration_DuplicateName_ErrorWithIds()
    {
        var message = await CallError("get_configuration", Args(("name", "Dup")));

        StringAssert.Contains(Dup1Id, message);
        StringAssert.Contains(Dup2Id, message);
    }

    [Test]
    public async Task GetConfiguration_SoftDeleted_NotFound()
    {
        StringAssert.Contains("configuration not found", await CallError("get_configuration", Args(("id", GoneId))));
    }

    // ---- resolve_configuration -----------------------------------------------------------------

    [Test]
    public async Task Resolve_ReferenceToEncrypted_ShowsPlaceholder()
    {
        var dto = await CallOk("resolve_configuration", Args(("name", "Database"), ("application", "Billing"), ("environment", "test")));

        var output = dto.GetProperty("output");
        Assert.IsFalse(output.TryGetProperty("generated_timestamp_utc", out _));
        Assert.AreEqual("db1", output.GetProperty("Host").GetString());
        Assert.AreEqual("<encrypted: Enc#Password>", output.GetProperty("Password").GetString());
        Assert.AreEqual("Server=db1;Pwd=<encrypted: Enc#Password>", output.GetProperty("Cs").GetString());
        Assert.AreEqual("$refs:ApiKey#", output.GetProperty("Secret").GetString(), "secret references pass through");
        CollectionAssert.IsEmpty(dto.GetProperty("problems").EnumerateArray());
        Assert.IsFalse(dto.TryGetProperty("encrypted", out _));
    }

    [Test]
    public async Task Resolve_Transitive_ById()
    {
        var dto = await CallOk("resolve_configuration", Args(("id", BillingId), ("application", App1), ("environment", Env1)));

        Assert.AreEqual("<encrypted: Enc#Password>", dto.GetProperty("output").GetProperty("Db").GetProperty("Password").GetString());
    }

    [Test]
    public async Task Resolve_NoSectionForPair_Problem()
    {
        var dto = await CallOk("resolve_configuration", Args(("name", "Database"), ("application", "Shop"), ("environment", "Prod")));

        StringAssert.Contains("Reference could not be resolved", dto.GetProperty("problems")[0].GetString());
    }

    [Test]
    public async Task Resolve_EncryptedHeader_EncryptedTrue()
    {
        var dto = await CallOk("resolve_configuration", Args(("name", "Enc"), ("application", "Billing"), ("environment", "Test")));

        Assert.IsTrue(dto.GetProperty("encrypted").GetBoolean());
        CollectionAssert.IsEmpty(dto.GetProperty("problems").EnumerateArray());
        Assert.IsFalse(dto.TryGetProperty("output", out _));
    }

    [Test]
    public async Task Resolve_UnknownApplicationOrEnvironment_Error()
    {
        StringAssert.Contains("application", await CallError("resolve_configuration", Args(("name", "Database"), ("application", "Nope"), ("environment", "Test"))));
        StringAssert.Contains("environment", await CallError("resolve_configuration", Args(("name", "Database"), ("application", "Billing"), ("environment", "Nope"))));
    }

    [Test]
    public async Task Resolve_ByIdOnDuplicatedName_Error()
    {
        var message = await CallError("resolve_configuration", Args(("id", Dup1Id), ("application", "Billing"), ("environment", "Test")));

        StringAssert.Contains(Dup1Id, message);
        StringAssert.Contains(Dup2Id, message);
    }

    // ---- find_references -----------------------------------------------------------------------

    [Test]
    public async Task FindReferences_Shape()
    {
        var dto = await CallOk("find_references", Args(("name", "Database")));

        CollectionAssert.AreEqual(new[] { "Billing" }, Strings(dto.GetProperty("referencedBy")), "soft-deleted Gone and encrypted Enc not shown");
        CollectionAssert.AreEqual(new[] { "Billing" }, Strings(dto.GetProperty("referencedByTransitive")));
        CollectionAssert.AreEqual(new[] { "Enc" }, Strings(dto.GetProperty("references")));
    }

    // ---- get_configuration_history -------------------------------------------------------------

    [Test]
    public async Task History_EncryptedEntryIsMetadataOnly()
    {
        var dto = await CallOk("get_configuration_history", Args(("name", "Hist")));

        var current = dto.GetProperty("current");
        Assert.AreEqual(3, current.GetProperty("version").GetInt32());
        Assert.AreEqual("plain v3", current.GetProperty("changeNote").GetString());
        StringAssert.Contains("plain-v3", current.GetProperty("sections")[0].GetProperty("json").GetString());

        var entries = dto.GetProperty("entries").EnumerateArray().ToList();
        Assert.AreEqual(2, entries.Count);
        var plain = entries[0];
        Assert.IsFalse(plain.GetProperty("encrypted").GetBoolean());
        Assert.AreEqual("plain v2", plain.GetProperty("changeNote").GetString());
        Assert.IsTrue(plain.GetProperty("isActive").GetBoolean());
        StringAssert.Contains("plain-v2", plain.GetProperty("sections")[0].GetProperty("json").GetString());
        Assert.Greater(plain.GetProperty("historyId").GetInt32(), 0);
        Assert.IsTrue(plain.TryGetProperty("replacedUtc", out _));
        Assert.AreEqual(JsonValueKind.String, plain.GetProperty("savedUtc").ValueKind);
        Assert.LessOrEqual(plain.GetProperty("savedUtc").GetDateTime(), plain.GetProperty("replacedUtc").GetDateTime(),
            "a state is saved before the next save replaces it");

        var encrypted = entries[1];
        Assert.IsTrue(encrypted.GetProperty("encrypted").GetBoolean());
        Assert.AreEqual("encrypted v1", encrypted.GetProperty("changeNote").GetString());
        Assert.AreEqual("alice", encrypted.GetProperty("updatedBy").GetString());
        Assert.IsFalse(encrypted.TryGetProperty("sections", out _));
        Assert.IsFalse(encrypted.TryGetProperty("isActive", out _));
    }

    [Test]
    public async Task History_Paging()
    {
        var dto = await CallOk("get_configuration_history", Args(("id", HistId), ("page", 2), ("pageSize", 1)));

        var entry = dto.GetProperty("entries").EnumerateArray().Single();
        Assert.IsTrue(entry.GetProperty("encrypted").GetBoolean());
        StringAssert.Contains("50", await CallError("get_configuration_history", Args(("id", HistId), ("pageSize", 51))));
    }

    // ---- Redaction across every tool -----------------------------------------------------------

    [Test]
    public async Task NoToolOutputContainsADecryptedValue()
    {
        // CallOk / CallError assert the absence of the seeded secret values in every result.
        await CallOk("list_configurations");
        await CallOk("list_applications");
        await CallOk("list_environments");
        await CallOk("list_secret_names");
        foreach (var id in new[] { DatabaseId, EncId, BillingId, HistId })
        {
            await CallOk("get_configuration", Args(("id", id)));
            await CallOk("find_references", Args(("id", id)));
            await CallOk("get_configuration_history", Args(("id", id)));
            foreach (var (app, env) in new[] { ("Billing", "Test"), ("Shop", "Prod"), ("Billing", "Prod") })
                await CallOk("resolve_configuration", Args(("id", id), ("application", app), ("environment", env)));
        }
        await CallError("get_configuration", Args(("name", "Dup")));
    }
}
