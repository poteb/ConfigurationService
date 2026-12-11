using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Dapper;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NUnit.Framework;
using pote.Config.Admin.Api.Mcp.Tools;
using pote.Config.DataProvider.Interfaces;
using pote.Config.DbModel;
using pote.Config.UnitTests.Changes;
using Environment = pote.Config.DbModel.Environment;

namespace pote.Config.UnitTests.Mcp;

/// <summary>
/// <c>preview_change</c> and <c>apply_change</c> end to end over <c>/mcp</c> (spec: Write tools, Proposed Change,
/// Affected-environment rule, New-problem rule, Encrypted headers, Audit; task 08 step 6), on the task 05 test host
/// with the SQLite-backed SqlServer provider and the real audit handler. Tests run one after the other (the database
/// stamp is global) and each seeds headers with names of its own.
/// </summary>
[TestFixture]
public class McpWriteToolsTests
{
    private const string SecretValue = "S3cr3t-Write-Value";

    private const string App1 = "51111111-0000-0000-0000-000000000001";
    private const string App2 = "51111111-0000-0000-0000-000000000002";
    private const string EnvTest = "52222222-0000-0000-0000-000000000001";
    private const string EnvTest2 = "52222222-0000-0000-0000-000000000002";
    private const string EnvProd = "52222222-0000-0000-0000-000000000003";

    private static readonly string[] ReadToolNames =
    {
        "list_configurations", "list_applications", "list_environments", "get_configuration",
        "resolve_configuration", "find_references", "list_secret_names", "get_configuration_history"
    };

    /// <summary>The task 05 host with a test clock (Proposed Change expiry).</summary>
    private sealed class Factory : AdminApiFactory
    {
        public ManualTimeProvider Clock { get; } = new();

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<TimeProvider>();
                services.AddSingleton<TimeProvider>(Clock);
            });
        }
    }

    private Factory _factory = null!;
    private User _writer = null!;
    private string _writerToken = null!;
    private McpTestClient _client = null!;
    private McpTestClient _reader = null!;

    [OneTimeSetUp]
    public async Task OneTimeSetUp()
    {
        _factory = new Factory();
        _writer = _factory.Users.AddUser("writer");
        _writerToken = _factory.Users.AddToken(_writer, TokenScopes.ReadWrite, name: "writer-agent");
        _client = new McpTestClient(_factory, _writerToken);
        await _client.Initialize();
        _reader = new McpTestClient(_factory, _factory.Users.AddToken(_factory.Users.AddUser("reader"), TokenScopes.Read, name: "reader-agent"));
        await _reader.Initialize();

        await WithData(async data =>
        {
            await data.UpsertApplication(new Application { Id = App1, Name = "Billing" }, default);
            await data.UpsertApplication(new Application { Id = App2, Name = "Shop" }, default);
            await data.UpsertEnvironment(new Environment { Id = EnvTest, Name = "test" }, default);
            await data.UpsertEnvironment(new Environment { Id = EnvTest2, Name = "test2" }, default);
            await data.UpsertEnvironment(new Environment { Id = EnvProd, Name = "prod" }, default);
            await data.SetAgentsMayWrite(EnvTest, true, (_, _, _) => Task.CompletedTask, default);
            await data.SetAgentsMayWrite(EnvTest2, true, (_, _, _) => Task.CompletedTask, default);
        });
    }

    [OneTimeTearDown]
    public async Task OneTimeTearDown()
    {
        await _client.DisposeAsync();
        await _reader.DisposeAsync();
        _factory.Dispose();
    }

    #region helpers

    private async Task WithData(Func<IAdminDataProvider, Task> action)
    {
        using var scope = _factory.Services.CreateScope();
        await action(scope.ServiceProvider.GetRequiredService<IAdminDataProvider>());
    }

    private async Task<ConfigurationHeader> Stored(string id)
    {
        using var scope = _factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IAdminDataProvider>().GetConfiguration(id, default, includeHistory: false);
    }

    private static string Unique(string prefix) => prefix + Guid.NewGuid().ToString("N")[..8];

    private static Configuration DbSection(string json, string[]? envs = null, string[]? apps = null, bool encrypted = false, string? id = null) => new()
    {
        Id = id ?? Guid.NewGuid().ToString(), Json = json, IsActive = true, IsJsonEncrypted = encrypted,
        Applications = (apps ?? new[] { App1 }).ToList(), Environments = (envs ?? new[] { EnvTest }).ToList()
    };

    /// <summary>Seeds a header through the provider (a UI-style save by "alice"); returns its id.</summary>
    private async Task<string> Seed(string name, params Configuration[] sections) => await Seed(name, true, sections);

    private async Task<string> Seed(string name, bool isActive, params Configuration[] sections)
    {
        var header = new ConfigurationHeader
        {
            Id = Guid.NewGuid().ToString(), Name = name, IsActive = isActive, Configurations = sections.ToList(),
            CreatedUtc = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc), UpdateUtc = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc)
        };
        header.Configurations.ForEach(c => c.HeaderId = header.Id);
        await WithData(data => data.InsertConfiguration(header, default, new SaveOptions { UpdatedBy = "alice" }));
        return header.Id;
    }

    private static Dictionary<string, object?> Sec(string json, string[]? envs = null, string[]? apps = null, string? id = null, bool isActive = true) => new()
    {
        ["id"] = id, ["isActive"] = isActive, ["applications"] = apps ?? new[] { "Billing" }, ["environments"] = envs ?? new[] { "test" }, ["json"] = json
    };

    private static Dictionary<string, object?> Args(params (string Key, object? Value)[] pairs) => pairs.ToDictionary(p => p.Key, p => p.Value);

    private static Dictionary<string, object?> CreateArgs(string newName, params Dictionary<string, object?>[] sections) =>
        Args(("newName", newName), ("sections", sections));

    private static Dictionary<string, object?> UpdateArgs(string name, int version, params Dictionary<string, object?>[] sections) =>
        Args(("name", name), ("expectedVersion", version), ("sections", sections));

    private static void AssertNoSecret(string text)
    {
        StringAssert.DoesNotContain(SecretValue, text);
        StringAssert.DoesNotContain("\"$id\"", text);
    }

    private static async Task<JsonElement> CallOk(McpTestClient client, string tool, Dictionary<string, object?> args)
    {
        var (json, isError) = await client.CallTool(tool, args);
        Assert.IsFalse(isError, $"{tool} failed: {json}");
        AssertNoSecret(json);
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.Clone();
    }

    private static async Task<string> CallError(McpTestClient client, string tool, Dictionary<string, object?> args)
    {
        var (text, isError) = await client.CallTool(tool, args);
        Assert.IsTrue(isError, $"{tool} should fail: {text}");
        AssertNoSecret(text);
        return text;
    }

    private Task<JsonElement> Preview(Dictionary<string, object?> args, McpTestClient? client = null) => CallOk(client ?? _client, "preview_change", args);

    private async Task<string> PreviewOk(Dictionary<string, object?> args, McpTestClient? client = null)
    {
        var preview = await Preview(args, client);
        Assert.IsTrue(preview.GetProperty("canApply").GetBoolean(), preview.ToString());
        return preview.GetProperty("changeId").GetString()!;
    }

    private Task<JsonElement> ApplyOk(string changeId, McpTestClient? client = null) =>
        CallOk(client ?? _client, "apply_change", Args(("changeId", changeId)));

    private Task<string> ApplyError(string changeId, McpTestClient? client = null) =>
        CallError(client ?? _client, "apply_change", Args(("changeId", changeId)));

    /// <summary>The API and the SQLite provider return UTC times without a kind.</summary>
    private static DateTime Utc(DateTime value) => value.Kind == DateTimeKind.Utc ? value : DateTime.SpecifyKind(value, DateTimeKind.Utc);

    private static string[] Strings(JsonElement array) => array.EnumerateArray().Select(e => e.GetString()!).ToArray();

    private static void AssertRefused(JsonElement preview, string messagePart)
    {
        Assert.IsFalse(preview.GetProperty("canApply").GetBoolean(), preview.ToString());
        Assert.IsFalse(preview.TryGetProperty("changeId", out _), "no changeId with refusals");
        var refusals = Strings(preview.GetProperty("refusals"));
        Assert.IsTrue(refusals.Any(r => r.Contains(messagePart)), $"expected '{messagePart}', got: {string.Join(" | ", refusals)}");
    }

    private async Task<List<dynamic>> AuditRows(string entityId)
    {
        var conn = await _factory.Database.CreateOpenConnection();
        return (await conn.QueryAsync("SELECT * FROM [AuditLog] WHERE [EntityId] = @entityId ORDER BY [Id]", new { entityId })).ToList();
    }

    private async Task<McpTestClient> NewWriterClient(string? token = null)
    {
        var client = new McpTestClient(_factory, token ?? _factory.Users.AddToken(_factory.Users.AddUser(Unique("w")), TokenScopes.ReadWrite));
        await client.Initialize();
        return client;
    }

    #endregion

    #region tools/list and scope

    [Test]
    public async Task ToolsList_IsTheElevenToolsOfTheSpec()
    {
        var tools = await _client.ListTools();

        CollectionAssert.AreEquivalent(ReadToolNames.Concat(new[] { "preview_change", "preview_revert", "apply_change" }), tools.Select(t => t.Name));
        Assert.AreEqual(11, tools.Count);
        var preview = tools.Single(t => t.Name == "preview_change");
        Assert.AreEqual(true, preview.ProtocolTool.Annotations?.ReadOnlyHint);
        Assert.AreEqual(true, tools.Single(t => t.Name == "preview_revert").ProtocolTool.Annotations?.ReadOnlyHint);
        var apply = tools.Single(t => t.Name == "apply_change");
        Assert.AreEqual(true, apply.ProtocolTool.Annotations?.DestructiveHint);
        Assert.AreNotEqual(true, apply.ProtocolTool.Annotations?.ReadOnlyHint);
        StringAssert.StartsWith(WriteTools.ApplyDescriptionStart, apply.Description);
        StringAssert.StartsWith("Show the diff to the user before you call this.", apply.Description);
    }

    [Test]
    public async Task ReadToken_BothWriteTools_AreToolErrors()
    {
        var name = Unique("ReadOnly");
        await Seed(name, DbSection("""{"A":1}"""));

        StringAssert.Contains("read+write", await CallError(_reader, "preview_change", UpdateArgs(name, 1, Sec("""{"A":2}"""))));
        StringAssert.Contains("read+write", await CallError(_reader, "apply_change", Args(("changeId", "0123456789abcdef0123456789abcdef"))));
    }

    [Test]
    public async Task UnreadableInput_IsAToolError()
    {
        StringAssert.Contains("sections is required", await CallError(_client, "preview_change", Args(("newName", Unique("X")))));
        StringAssert.Contains("isActive is required", await CallError(_client, "preview_change",
            Args(("newName", Unique("X")), ("sections", new[] { new Dictionary<string, object?> { ["applications"] = new[] { "Billing" }, ["environments"] = new[] { "test" }, ["json"] = "{}" } }))));
        StringAssert.Contains("json must be a JSON object", await CallError(_client, "preview_change",
            CreateArgs(Unique("X"), new Dictionary<string, object?> { ["isActive"] = true, ["applications"] = new[] { "Billing" }, ["environments"] = new[] { "test" }, ["json"] = 5 })));
    }

    #endregion

    #region happy paths

    [Test]
    public async Task Create_PreviewApply_AuthorNoteAndAuditRow()
    {
        var name = Unique("Created");
        var before = DateTime.UtcNow.AddSeconds(-1);

        var preview = await Preview(Args(("newName", name), ("changeNote", "first version"),
            ("sections", new[] { Sec("""{"Url":"https://a"}"""), Sec("""{"Url":"https://b"}""", apps: new[] { "shop" }) })));
        Assert.IsTrue(preview.GetProperty("canApply").GetBoolean(), preview.ToString());
        CollectionAssert.AreEqual(new[] { "test" }, Strings(preview.GetProperty("affectedEnvironments")));
        Assert.IsTrue(preview.TryGetProperty("expiresUtc", out _));
        Assert.AreEqual(0, preview.GetProperty("omittedChanges").GetInt32());

        var applied = await ApplyOk(preview.GetProperty("changeId").GetString()!);

        var id = applied.GetProperty("id").GetString()!;
        Assert.AreEqual(name, applied.GetProperty("name").GetString());
        Assert.AreEqual(1, applied.GetProperty("version").GetInt32());
        Assert.That(Utc(applied.GetProperty("updatedUtc").GetDateTime()), Is.InRange(before, DateTime.UtcNow.AddSeconds(1)));

        var config = await CallOk(_client, "get_configuration", Args(("id", id)));
        Assert.AreEqual("writer (token: writer-agent)", config.GetProperty("updatedBy").GetString());
        Assert.AreEqual("first version", config.GetProperty("changeNote").GetString());
        Assert.IsTrue(config.GetProperty("isActive").GetBoolean());
        Assert.IsFalse(config.GetProperty("isEncrypted").GetBoolean());
        Assert.AreEqual(2, config.GetProperty("sections").GetArrayLength());

        var audit = (await AuditRows(id)).Single();
        Assert.AreEqual("Configuration", (string)audit.EntityType);
        Assert.AreEqual("Insert", (string)audit.Action);
        Assert.AreEqual("writer", (string)audit.Username);
        Assert.AreEqual("writer-agent", (string)audit.TokenName);
        Assert.AreEqual("first version", (string)audit.Content);
    }

    [Test]
    public async Task Update_PreviewApply_KeepsHeaderFlags_ServerTime_HistoryShowsAuthorAndNote()
    {
        var name = Unique("Updated");
        var sectionId = Guid.NewGuid().ToString();
        var id = await Seed(name, isActive: false, DbSection("""{"Timeout":30}""", id: sectionId));
        var before = DateTime.UtcNow.AddSeconds(-1);

        var preview = await Preview(Args(("name", name), ("expectedVersion", 1), ("changeNote", "raise timeout"),
            ("sections", new[] { Sec("""{"Timeout":60}""", id: sectionId) })));
        Assert.IsTrue(preview.GetProperty("canApply").GetBoolean(), preview.ToString());
        var change = preview.GetProperty("changes")[0];
        Assert.AreEqual(name, change.GetProperty("configuration").GetString());
        var diff = change.GetProperty("diff")[0];
        Assert.AreEqual("$.Timeout", diff.GetProperty("path").GetString());
        Assert.AreEqual("changed", diff.GetProperty("op").GetString());
        Assert.AreEqual(30, diff.GetProperty("before").GetInt32());
        Assert.AreEqual(60, diff.GetProperty("after").GetInt32());

        var applied = await ApplyOk(preview.GetProperty("changeId").GetString()!);

        Assert.AreEqual(2, applied.GetProperty("version").GetInt32());
        var stored = await Stored(id);
        Assert.IsFalse(stored.IsActive, "header active flag kept");
        Assert.IsFalse(stored.IsJsonEncrypted);
        Assert.IsFalse(stored.Configurations.Single().IsJsonEncrypted);
        Assert.AreEqual("""{"Timeout":60}""", stored.Configurations.Single().Json);
        Assert.That(Utc(stored.UpdateUtc), Is.InRange(before, DateTime.UtcNow.AddSeconds(1)), "server time, not the seeded 2020");

        var history = await CallOk(_client, "get_configuration_history", Args(("id", id)));
        Assert.AreEqual("writer (token: writer-agent)", history.GetProperty("current").GetProperty("updatedBy").GetString());
        Assert.AreEqual("raise timeout", history.GetProperty("current").GetProperty("changeNote").GetString());
        Assert.AreEqual("alice", history.GetProperty("entries")[0].GetProperty("updatedBy").GetString());
        Assert.AreEqual("writer-agent", (string)(await AuditRows(id)).Single().TokenName);
    }

    #endregion

    #region environment limit

    [Test]
    public async Task EnvironmentLimit_OneAffectedEnvironmentOff_Refused()
    {
        var name = Unique("TwoEnvs");
        var sectionId = Guid.NewGuid().ToString();
        await Seed(name, DbSection("""{"A":1}""", new[] { EnvTest, EnvProd }, id: sectionId));

        var preview = await Preview(UpdateArgs(name, 1, Sec("""{"A":2}""", new[] { "test", "prod" }, id: sectionId)));

        AssertRefused(preview, "environment 'prod' does not allow agent writes");
        CollectionAssert.AreEquivalent(new[] { "test", "prod" }, Strings(preview.GetProperty("affectedEnvironments")));
    }

    [Test]
    public async Task EnvironmentLimit_EnvironmentAffectedOnlyThroughATransitiveDifferentlyCasedReference_Refused()
    {
        // A (test) ← B "$ref:<a lower>#" (test) ← Enc "$ref:<b upper>#" (prod, encrypted: all its pairs count as affected).
        var a = Unique("Alpha");
        var b = Unique("Beta");
        var aSection = Guid.NewGuid().ToString();
        await Seed(a, DbSection("""{"V":1}""", id: aSection));
        await Seed(b, DbSection("{\"A\":\"$ref:" + a.ToLowerInvariant() + "#\"}"));
        await Seed(Unique("Enc"), DbSection("{\"P\":\"" + SecretValue + "\",\"B\":\"$ref:" + b.ToUpperInvariant() + "#\"}", new[] { EnvProd }, encrypted: true));

        var preview = await Preview(UpdateArgs(a, 1, Sec("""{"V":2}""", id: aSection)));

        AssertRefused(preview, "environment 'prod' does not allow agent writes");
        CollectionAssert.AreEquivalent(new[] { "test", "prod" }, Strings(preview.GetProperty("affectedEnvironments")));
        Assert.IsTrue(preview.GetProperty("changes").EnumerateArray().Any(c => c.GetProperty("encrypted").GetBoolean()));
    }

    #endregion

    #region new-problem rule

    [Test]
    public async Task NewProblem_Refused()
    {
        var name = Unique("Np");
        var sectionId = Guid.NewGuid().ToString();
        await Seed(name, DbSection("""{"A":1}""", id: sectionId));

        var preview = await Preview(UpdateArgs(name, 1, Sec("{\"A\":\"$ref:" + Unique("Missing") + "#\"}", id: sectionId)));

        AssertRefused(preview, $"new problem in '{name}' for Billing × test: Reference could not be resolved");
    }

    [Test]
    public async Task PreExistingProblem_DoesNotBlock()
    {
        var name = Unique("Pre");
        var sectionId = Guid.NewGuid().ToString();
        var missing = Unique("Missing");
        await Seed(name, DbSection("{\"A\":\"$ref:" + missing + "#\",\"B\":1}", id: sectionId));

        await PreviewOk(UpdateArgs(name, 1, Sec("{\"A\":\"$ref:" + missing + "#\",\"B\":2}", id: sectionId)));
    }

    [Test]
    public async Task RemovingAPair_Allowed_UnlessReferenced()
    {
        var free = Unique("Free");
        var freeTest = Guid.NewGuid().ToString();
        await Seed(free, DbSection("""{"A":1}""", id: freeTest), DbSection("""{"A":2}""", new[] { EnvTest2 }));
        var used = Unique("Used");
        var usedTest = Guid.NewGuid().ToString();
        await Seed(used, DbSection("""{"A":1}""", id: usedTest), DbSection("""{"A":2}""", new[] { EnvTest2 }));
        var user = Unique("User");
        await Seed(user, DbSection("{\"U\":\"$ref:" + used + "#\"}", new[] { EnvTest2 }));

        var allowed = await Preview(UpdateArgs(free, 1, Sec("""{"A":1}""", id: freeTest)));
        var refused = await Preview(UpdateArgs(used, 1, Sec("""{"A":1}""", id: usedTest)));

        Assert.IsTrue(allowed.GetProperty("canApply").GetBoolean(), allowed.ToString());
        CollectionAssert.AreEqual(new[] { "test2" }, Strings(allowed.GetProperty("affectedEnvironments")));
        var removed = allowed.GetProperty("changes")[0].GetProperty("diff")[0];
        Assert.AreEqual("removed", removed.GetProperty("op").GetString());
        Assert.AreEqual("$", removed.GetProperty("path").GetString());
        AssertRefused(refused, $"new problem in '{user}'");
    }

    [Test]
    public async Task Rename_RefusedWhileReferenced()
    {
        var name = Unique("Database");
        var sectionId = Guid.NewGuid().ToString();
        await Seed(name, DbSection("""{"A":1}""", id: sectionId));
        var billing = Unique("Billing");
        await Seed(billing, DbSection("{\"Db\":\"$ref:" + name + "#\"}"));

        var preview = await Preview(Args(("name", name), ("expectedVersion", 1), ("newName", Unique("Renamed")),
            ("sections", new[] { Sec("""{"A":1}""", id: sectionId) })));

        AssertRefused(preview, $"new problem in '{billing}'");
    }

    [Test]
    public async Task Rename_Unreferenced_AllItsEnvironmentsAreAffected()
    {
        var name = Unique("Lonely");
        var s1 = Guid.NewGuid().ToString();
        var s2 = Guid.NewGuid().ToString();
        await Seed(name, DbSection("""{"A":1}""", id: s1), DbSection("""{"A":2}""", new[] { EnvTest2 }, id: s2));

        var preview = await Preview(Args(("name", name), ("expectedVersion", 1), ("newName", Unique("Renamed")),
            ("sections", new[] { Sec("""{"A":1}""", id: s1), Sec("""{"A":2}""", new[] { "test2" }, id: s2) })));

        Assert.IsTrue(preview.GetProperty("canApply").GetBoolean(), preview.ToString());
        CollectionAssert.AreEquivalent(new[] { "test", "test2" }, Strings(preview.GetProperty("affectedEnvironments")));
    }

    #endregion

    #region between preview and apply

    [Test]
    public async Task StaleVersion_SaveThroughTheRestApi_VersionConflict()
    {
        var name = Unique("Stale");
        var sectionId = Guid.NewGuid().ToString();
        var id = await Seed(name, DbSection("""{"A":1}""", id: sectionId));
        var changeId = await PreviewOk(UpdateArgs(name, 1, Sec("""{"A":2}""", id: sectionId)));

        using var http = _factory.CreateClient(_factory.Users.AddSession(_factory.Users.AddUser(Unique("ui"))));
        using var response = await http.PostAsJsonAsync("/Configurations", new
        {
            Id = id, Name = name, IsActive = true,
            Configurations = new[]
            {
                new
                {
                    HeaderId = id, Id = sectionId, Json = """{"A":3}""", IsActive = true,
                    Applications = JsonSerializer.Serialize(new[] { new { Id = App1, Name = "Billing" } }),
                    Environments = JsonSerializer.Serialize(new[] { new { Id = EnvTest, Name = "test" } })
                }
            }
        });
        response.EnsureSuccessStatusCode();

        StringAssert.Contains("version conflict: the configuration was changed by ", await ApplyError(changeId));
        Assert.AreEqual("""{"A":3}""", (await Stored(id)).Configurations.Single().Json);
    }

    [Test]
    public async Task ReferencingHeaderChangedBetweenPreviewAndApply_FingerprintRefusal()
    {
        var name = Unique("Target");
        var sectionId = Guid.NewGuid().ToString();
        var id = await Seed(name, DbSection("""{"A":1}""", id: sectionId));
        var referencing = new ConfigurationHeader
        {
            Id = Guid.NewGuid().ToString(), Name = Unique("Referencing"), IsActive = true,
            Configurations = new List<Configuration> { DbSection("{\"T\":\"$ref:" + name + "#\"}") }
        };
        await WithData(data => data.InsertConfiguration(referencing, default));
        var changeId = await PreviewOk(UpdateArgs(name, 1, Sec("""{"A":2}""", id: sectionId)));

        referencing.Configurations[0].Json = "{\"T\":\"$ref:" + name + "#\",\"X\":1}";
        await WithData(data => data.InsertConfiguration(referencing, default));

        StringAssert.Contains("the configurations changed since the preview; preview again", await ApplyError(changeId));
        Assert.AreEqual(1, (await Stored(id)).Version);
    }

    [Test]
    public async Task EnvironmentFlagFlippedBetweenPreviewAndApply_FingerprintRefusal()
    {
        var name = Unique("Flip");
        var sectionId = Guid.NewGuid().ToString();
        await Seed(name, DbSection("""{"A":1}""", id: sectionId));
        var changeId = await PreviewOk(UpdateArgs(name, 1, Sec("""{"A":2}""", id: sectionId)));

        await WithData(data => data.SetAgentsMayWrite(EnvProd, true, (_, _, _) => Task.CompletedTask, default));
        try
        {
            StringAssert.Contains("preview again", await ApplyError(changeId));
        }
        finally
        {
            await WithData(data => data.SetAgentsMayWrite(EnvProd, false, (_, _, _) => Task.CompletedTask, default));
        }
    }

    #endregion

    #region change ids

    [Test]
    public async Task ApplyTwice_SecondNotFound()
    {
        var name = Unique("Twice");
        var sectionId = Guid.NewGuid().ToString();
        await Seed(name, DbSection("""{"A":1}""", id: sectionId));
        var changeId = await PreviewOk(UpdateArgs(name, 1, Sec("""{"A":2}""", id: sectionId)));

        await ApplyOk(changeId);
        StringAssert.Contains("change not found or expired", await ApplyError(changeId));
    }

    [Test]
    public async Task ParallelApplies_ExactlyOneSucceeds()
    {
        var name = Unique("Parallel");
        var sectionId = Guid.NewGuid().ToString();
        var id = await Seed(name, DbSection("""{"A":1}""", id: sectionId));
        var changeId = await PreviewOk(UpdateArgs(name, 1, Sec("""{"A":2}""", id: sectionId)));
        await using var second = await NewWriterClient(_writerToken);

        var results = await Task.WhenAll(_client.CallTool("apply_change", Args(("changeId", changeId))),
            second.CallTool("apply_change", Args(("changeId", changeId))));

        Assert.AreEqual(1, results.Count(r => !r.IsError), string.Join(" | ", results.Select(r => r.Json)));
        StringAssert.Contains("change not found or expired", results.Single(r => r.IsError).Json);
        Assert.AreEqual(2, (await Stored(id)).Version);
    }

    [Test]
    public async Task AnotherToken_NotFound()
    {
        var name = Unique("Other");
        var sectionId = Guid.NewGuid().ToString();
        await Seed(name, DbSection("""{"A":1}""", id: sectionId));
        var changeId = await PreviewOk(UpdateArgs(name, 1, Sec("""{"A":2}""", id: sectionId)));
        await using var other = await NewWriterClient();

        StringAssert.Contains("change not found or expired", await ApplyError(changeId, other));
    }

    [Test]
    public async Task AfterRegenerateOfTheOwningToken_NotFound()
    {
        var name = Unique("Regen");
        var sectionId = Guid.NewGuid().ToString();
        await Seed(name, DbSection("""{"A":1}""", id: sectionId));
        var (row, oldValue) = _factory.Users.AddTokenRow(_writer, TokenScopes.ReadWrite);
        string changeId;
        await using (var before = await NewWriterClient(oldValue))
            changeId = await PreviewOk(UpdateArgs(name, 1, Sec("""{"A":2}""", id: sectionId)), before);

        var newValue = _factory.Users.Regenerate(row.Id);
        await using var after = await NewWriterClient(newValue);

        StringAssert.Contains("change not found or expired", await ApplyError(changeId, after));
    }

    [Test]
    public async Task Expired_NotFound()
    {
        var name = Unique("Expiry");
        var sectionId = Guid.NewGuid().ToString();
        var id = await Seed(name, DbSection("""{"A":1}""", id: sectionId));
        var changeId = await PreviewOk(UpdateArgs(name, 1, Sec("""{"A":2}""", id: sectionId)));

        _factory.Clock.Advance(TimeSpan.FromMinutes(16));
        try
        {
            StringAssert.Contains("change not found or expired", await ApplyError(changeId));
        }
        finally
        {
            _factory.Clock.Reset();
        }
        Assert.AreEqual(1, (await Stored(id)).Version);
    }

    #endregion

    #region input rules and encryption

    [Test]
    public async Task ForeignSectionId_Refused_OtherHeaderUnchanged()
    {
        var name = Unique("Mine");
        await Seed(name, DbSection("""{"A":1}"""));
        var foreignSection = Guid.NewGuid().ToString();
        var otherId = await Seed(Unique("Theirs"), DbSection("""{"B":1}""", id: foreignSection));

        var preview = await Preview(UpdateArgs(name, 1, Sec("""{"B":"taken"}""", id: foreignSection)));

        AssertRefused(preview, $"section '{foreignSection}' is not a section of this configuration");
        var other = await Stored(otherId);
        Assert.AreEqual(1, other.Version);
        Assert.AreEqual("""{"B":1}""", other.Configurations.Single().Json);
    }

    [Test]
    public async Task EncryptedTarget_Refused()
    {
        var name = Unique("Locked");
        var sectionId = Guid.NewGuid().ToString();
        await Seed(name, DbSection("{\"P\":\"" + SecretValue + "\"}", id: sectionId, encrypted: true));

        AssertRefused(await Preview(UpdateArgs(name, 1, Sec("""{"P":"guess"}""", id: sectionId))), $"'{name}' is encrypted");
    }

    [Test]
    public async Task EncryptAllJsonOn_Refused()
    {
        await WithData(data => data.SaveSettings(new Settings { EncryptAllJson = true }, default));
        try
        {
            AssertRefused(await Preview(CreateArgs(Unique("New"), Sec("{}"))), "EncryptAllJson");
        }
        finally
        {
            await WithData(data => data.SaveSettings(new Settings { EncryptAllJson = false }, default));
        }
    }

    [Test]
    public async Task ReferenceToAnEncryptedHeader_ShowsThePlaceholder_NeverTheValue()
    {
        var enc = Unique("Vault");
        await Seed(enc, DbSection("{\"Password\":\"" + SecretValue + "\"}", encrypted: true));
        var name = Unique("UsesVault");
        var sectionId = Guid.NewGuid().ToString();
        await Seed(name, DbSection("""{"A":1}""", id: sectionId));

        var preview = await Preview(UpdateArgs(name, 1, Sec("{\"A\":1,\"Pwd\":\"$ref:" + enc + "#Password\"}", id: sectionId)));

        Assert.IsTrue(preview.GetProperty("canApply").GetBoolean(), preview.ToString());
        var diff = preview.GetProperty("changes")[0].GetProperty("diff")[0];
        Assert.AreEqual("$.Pwd", diff.GetProperty("path").GetString());
        Assert.AreEqual($"<encrypted: {enc}#Password>", diff.GetProperty("after").GetString());
        var applied = await ApplyOk(preview.GetProperty("changeId").GetString()!);
        Assert.AreEqual(2, applied.GetProperty("version").GetInt32());
    }

    #endregion

    #region size limits

    [Test]
    public async Task OversizedPreview_Truncated_OmittedChanges_NoChangeId()
    {
        var sections = new List<Dictionary<string, object?>>();
        for (var i = 0; i < 30; i++)
        {
            var envName = Unique("wide");
            var envId = Guid.NewGuid().ToString();
            await WithData(async data =>
            {
                await data.UpsertEnvironment(new Environment { Id = envId, Name = envName }, default);
                await data.SetAgentsMayWrite(envId, true, (_, _, _) => Task.CompletedTask, default);
            });
            sections.Add(Sec("{\"V\":\"" + new string((char)('a' + i % 26), 5000) + i + "\"}", new[] { envName }));
        }

        var preview = await Preview(CreateArgs(Unique("Wide"), sections.ToArray()));

        Assert.IsFalse(preview.GetProperty("canApply").GetBoolean());
        Assert.IsTrue(preview.GetProperty("truncated").GetBoolean());
        Assert.Greater(preview.GetProperty("omittedChanges").GetInt32(), 0);
        Assert.IsFalse(preview.TryGetProperty("changeId", out _));
        Assert.AreEqual(30, preview.GetProperty("affectedEnvironments").GetArrayLength());
        StringAssert.Contains("split the change or use the admin UI", preview.GetProperty("refusals").ToString());
    }

    [Test]
    public async Task MoreThan5000Resolutions_Refused()
    {
        var apps = new List<string>();
        var envs = new List<string>();
        await WithData(async data =>
        {
            for (var i = 0; i < 51; i++)
            {
                var app = new Application { Id = Guid.NewGuid().ToString(), Name = Unique("manyapp") };
                await data.UpsertApplication(app, default);
                apps.Add(app.Id);
            }
            for (var i = 0; i < 50; i++)
            {
                var env = new Environment { Id = Guid.NewGuid().ToString(), Name = Unique("manyenv") };
                await data.UpsertEnvironment(env, default);
                envs.Add(env.Id);
            }
        });

        var preview = await Preview(CreateArgs(Unique("Huge"), Sec("{}", envs.ToArray(), apps.ToArray())));

        AssertRefused(preview, "change affects too many configurations for an agent preview; use the admin UI");
    }

    #endregion
}
