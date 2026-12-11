using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Tasks;
using Dapper;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using pote.Config.DataProvider.Interfaces;
using pote.Config.DbModel;
using Environment = pote.Config.DbModel.Environment;

namespace pote.Config.UnitTests.Mcp;

/// <summary>
/// Revert end to end (spec: Revert, Write tools → <c>preview_revert</c>, Audit; task 09 step 4): the agent path over
/// <c>/mcp</c> (<c>preview_revert</c> → <c>apply_change</c>, every agent rule) and the UI path over the REST endpoints
/// with a Session (human mode). Task 05 test host, SQLite-backed SqlServer provider, real audit handler. Tests run one
/// after the other (the database stamp is global) and each seeds headers with names of its own.
/// </summary>
[TestFixture]
public class McpRevertToolTests
{
    private const string SecretValue = "S3cr3t-Revert-Value";

    private const string App1 = "61111111-0000-0000-0000-000000000001";
    private const string EnvTest = "62222222-0000-0000-0000-000000000001";
    private const string EnvTest2 = "62222222-0000-0000-0000-000000000002";
    private const string EnvProd = "62222222-0000-0000-0000-000000000003";

    private AdminApiFactory _factory = null!;
    private McpTestClient _client = null!;
    private McpTestClient _reader = null!;
    private User _uiUser = null!;
    private HttpClient _ui = null!;

    [OneTimeSetUp]
    public async Task OneTimeSetUp()
    {
        _factory = new AdminApiFactory();
        var writer = _factory.Users.AddUser("writer");
        _client = new McpTestClient(_factory, _factory.Users.AddToken(writer, TokenScopes.ReadWrite, name: "writer-agent"));
        await _client.Initialize();
        _reader = new McpTestClient(_factory, _factory.Users.AddToken(_factory.Users.AddUser("reader"), TokenScopes.Read, name: "reader-agent"));
        await _reader.Initialize();
        _uiUser = _factory.Users.AddUser("carol");
        _ui = _factory.CreateClient(_factory.Users.AddSession(_uiUser));

        await WithData(async data =>
        {
            await data.UpsertApplication(new Application { Id = App1, Name = "Billing" }, default);
            await data.UpsertEnvironment(new Environment { Id = EnvTest, Name = "test" }, default);
            await data.UpsertEnvironment(new Environment { Id = EnvProd, Name = "prod" }, default);
            await data.UpsertEnvironment(new Environment { Id = EnvTest2, Name = "test2" }, default);
            await data.SetAgentsMayWrite(EnvTest, true, (_, _, _) => Task.CompletedTask, default);
            await data.SetAgentsMayWrite(EnvTest2, true, (_, _, _) => Task.CompletedTask, default);
        });
    }

    [OneTimeTearDown]
    public async Task OneTimeTearDown()
    {
        _ui.Dispose();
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

    private async Task<T> WithData<T>(Func<IAdminDataProvider, Task<T>> action)
    {
        using var scope = _factory.Services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<IAdminDataProvider>());
    }

    private Task<ConfigurationHeader> Stored(string id) => WithData(data => data.GetConfiguration(id, default, includeHistory: false));

    private Task<List<HeaderHistoryEntry>> History(string id) => WithData(data => data.GetHeaderHistory(id, 1, 50, default));

    private static string Unique(string prefix) => prefix + Guid.NewGuid().ToString("N")[..8];

    private static Configuration DbSection(string id, string json, string[]? envs = null, bool encrypted = false, bool deleted = false) => new()
    {
        Id = id, Json = json, IsActive = true, IsJsonEncrypted = encrypted, Deleted = deleted,
        Applications = new List<string> { App1 }, Environments = (envs ?? new[] { EnvTest }).ToList()
    };

    /// <summary>A UI-style save by "alice" (legacy upsert): the first save creates the header, each later one adds a history entry.</summary>
    private async Task Save(string id, string name, params Configuration[] sections)
    {
        var header = new ConfigurationHeader
        {
            Id = id, Name = name, IsActive = true, Configurations = sections.ToList(),
            CreatedUtc = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc), UpdateUtc = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc)
        };
        header.Configurations.ForEach(c => c.HeaderId = id);
        await WithData(data => data.InsertConfiguration(header, default, new SaveOptions { UpdatedBy = "alice" }));
    }

    /// <summary>Saves version 1 and version 2 of a header; returns the history id of version 1.</summary>
    private async Task<int> TwoVersions(string id, string name, Configuration[] v1, Configuration[] v2, string? name2 = null)
    {
        await Save(id, name, v1);
        await Save(id, name2 ?? name, v2);
        return (await History(id)).Single().Id;
    }

    private static Dictionary<string, object?> Args(params (string Key, object? Value)[] pairs) => pairs.ToDictionary(p => p.Key, p => p.Value);

    private static Dictionary<string, object?> RevertArgs(string id, int historyId, int version) =>
        Args(("id", id), ("historyId", historyId), ("expectedVersion", version));

    private static void AssertNoSecret(string text) => StringAssert.DoesNotContain(SecretValue, text);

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

    private Task<JsonElement> PreviewRevert(string id, int historyId, int version) => CallOk(_client, "preview_revert", RevertArgs(id, historyId, version));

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

    private async Task<int> HistoryRowCount()
    {
        var conn = await _factory.Database.CreateOpenConnection();
        return await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM [ConfigurationHeaderHistory]");
    }

    private static async Task<(HttpStatusCode Status, JsonElement Body)> Send(HttpClient http, HttpMethod method, string url, object? body = null)
    {
        using var request = new HttpRequestMessage(method, url);
        if (body != null)
            request.Content = JsonContent.Create(body);
        using var response = await http.SendAsync(request);
        var text = await response.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(string.IsNullOrEmpty(text) ? "null" : text);
        return (response.StatusCode, doc.RootElement.Clone());
    }

    private Task<(HttpStatusCode Status, JsonElement Body)> UiPreview(string id, int historyId, int version, HttpClient? http = null) =>
        Send(http ?? _ui, HttpMethod.Post, $"/Configurations/{id}/revert/preview", new { historyId, expectedVersion = version });

    private Task<(HttpStatusCode Status, JsonElement Body)> UiApply(string changeId, HttpClient? http = null) =>
        Send(http ?? _ui, HttpMethod.Post, "/Configurations/revert/apply", new { changeId });

    private async Task<string> UiPreviewOk(string id, int historyId, int version)
    {
        var (status, preview) = await UiPreview(id, historyId, version);
        Assert.AreEqual(HttpStatusCode.OK, status, preview.ToString());
        Assert.IsTrue(preview.GetProperty("canApply").GetBoolean(), preview.ToString());
        return preview.GetProperty("changeId").GetString()!;
    }

    private async Task WithEncryptAllJson(Func<Task> action)
    {
        await WithData(data => data.SaveSettings(new Settings { EncryptAllJson = true }, default));
        try
        {
            await action();
        }
        finally
        {
            await WithData(data => data.SaveSettings(new Settings { EncryptAllJson = false }, default));
        }
    }

    #endregion

    #region tools/list and scope

    [Test]
    public async Task ToolsList_PreviewRevert_ReadOnlyHint()
    {
        var tool = (await _client.ListTools()).Single(t => t.Name == "preview_revert");

        Assert.AreEqual(true, tool.ProtocolTool.Annotations?.ReadOnlyHint);
        Assert.AreNotEqual(true, tool.ProtocolTool.Annotations?.DestructiveHint);
    }

    [Test]
    public async Task ReadToken_ToolError()
    {
        var id = Guid.NewGuid().ToString();
        var historyId = await TwoVersions(id, Unique("ReadOnly"), new[] { DbSection(Guid.NewGuid().ToString(), """{"A":1}""") },
            new[] { DbSection(Guid.NewGuid().ToString(), """{"A":2}""") });

        StringAssert.Contains("read+write", await CallError(_reader, "preview_revert", RevertArgs(id, historyId, 2)));
    }

    #endregion

    #region agent

    [Test]
    public async Task Agent_Revert_RestoresContent_AddsOneHistoryEntry_AuditRevert()
    {
        var id = Guid.NewGuid().ToString();
        var name = Unique("Restore");
        var s1 = Guid.NewGuid().ToString();
        var historyId = await TwoVersions(id, name, new[] { DbSection(s1, """{"Timeout":30}""") }, new[] { DbSection(s1, """{"Timeout":60}""") });
        var entryBefore = (await History(id)).Single();
        var historyRowsBefore = await HistoryRowCount();

        var preview = await CallOk(_client, "preview_revert", Args(("name", name.ToLowerInvariant()), ("historyId", historyId), ("expectedVersion", 2)));
        Assert.IsTrue(preview.GetProperty("canApply").GetBoolean(), preview.ToString());
        var diff = preview.GetProperty("changes")[0].GetProperty("diff")[0];
        Assert.AreEqual("$.Timeout", diff.GetProperty("path").GetString());
        Assert.AreEqual(60, diff.GetProperty("before").GetInt32());
        Assert.AreEqual(30, diff.GetProperty("after").GetInt32());

        var applied = await CallOk(_client, "apply_change", Args(("changeId", preview.GetProperty("changeId").GetString())));

        Assert.AreEqual(3, applied.GetProperty("version").GetInt32());
        var stored = await Stored(id);
        Assert.AreEqual("""{"Timeout":30}""", stored.Configurations.Single().Json);
        var note = $"Revert to {historyId} ({entryBefore.SavedUtc!.Value:u})";
        Assert.AreEqual(note, stored.ChangeNote);
        Assert.AreEqual("writer", stored.UpdatedBy);
        Assert.AreEqual("writer-agent", stored.UpdatedByToken);

        // History only grows: one new entry (the state the revert replaced); the old entry is unchanged.
        Assert.AreEqual(historyRowsBefore + 1, await HistoryRowCount());
        var history = await History(id);
        Assert.AreEqual(2, history.Count);
        var old = history.Single(e => e.Id == historyId);
        Assert.AreEqual(entryBefore.CreatedUtc, old.CreatedUtc);
        Assert.AreEqual("""{"Timeout":30}""", old.Header.Configurations.Single().Json);
        Assert.AreEqual("""{"Timeout":60}""", history.Single(e => e.Id != historyId).Header.Configurations.Single().Json);

        var audit = (await AuditRows(id)).Single();
        Assert.AreEqual("Revert", (string)audit.Action);
        Assert.AreEqual("writer", (string)audit.Username);
        Assert.AreEqual("writer-agent", (string)audit.TokenName);
        Assert.AreEqual(note, (string)audit.Content);

        var config = await CallOk(_client, "get_configuration", Args(("id", id)));
        Assert.AreEqual(note, config.GetProperty("changeNote").GetString());
    }

    [Test]
    public async Task Agent_EntryOfAnotherHeader_Refused()
    {
        var id = Guid.NewGuid().ToString();
        await TwoVersions(id, Unique("Mine"), new[] { DbSection(Guid.NewGuid().ToString(), """{"A":1}""") }, new[] { DbSection(Guid.NewGuid().ToString(), """{"A":2}""") });
        var otherId = Guid.NewGuid().ToString();
        var foreignEntry = await TwoVersions(otherId, Unique("Theirs"), new[] { DbSection(Guid.NewGuid().ToString(), """{"B":1}""") },
            new[] { DbSection(Guid.NewGuid().ToString(), """{"B":2}""") });

        AssertRefused(await PreviewRevert(id, foreignEntry, 2), "history entry not found for this configuration");
        Assert.AreEqual(2, (await Stored(otherId)).Version);
    }

    [Test]
    public async Task Agent_EncryptedEntry_Refused_NoSecret()
    {
        var id = Guid.NewGuid().ToString();
        var s1 = Guid.NewGuid().ToString();
        var historyId = await TwoVersions(id, Unique("WasLocked"), new[] { DbSection(s1, "{\"P\":\"" + SecretValue + "\"}", encrypted: true) },
            new[] { DbSection(s1, """{"P":"plain"}""") });
        Assert.IsFalse((await Stored(id)).Configurations.Single().IsJsonEncrypted, "unencrypted now");

        AssertRefused(await PreviewRevert(id, historyId, 2), $"history entry {historyId}");
    }

    [Test]
    public async Task Agent_EncryptedHeaderNow_Refused()
    {
        var id = Guid.NewGuid().ToString();
        var name = Unique("Locked");
        var s1 = Guid.NewGuid().ToString();
        var historyId = await TwoVersions(id, name, new[] { DbSection(s1, """{"P":"plain"}""") }, new[] { DbSection(s1, "{\"P\":\"" + SecretValue + "\"}", encrypted: true) });

        AssertRefused(await PreviewRevert(id, historyId, 2), $"'{name}' is encrypted");
    }

    [Test]
    public async Task Agent_EnvironmentLimit_Applies()
    {
        var id = Guid.NewGuid().ToString();
        var s1 = Guid.NewGuid().ToString();
        var historyId = await TwoVersions(id, Unique("Prod"), new[] { DbSection(s1, """{"A":1}""", new[] { EnvProd }) },
            new[] { DbSection(s1, """{"A":2}""", new[] { EnvProd }) });

        var preview = await PreviewRevert(id, historyId, 2);

        AssertRefused(preview, "environment 'prod' does not allow agent writes");
        CollectionAssert.AreEqual(new[] { "prod" }, Strings(preview.GetProperty("affectedEnvironments")));
    }

    [Test]
    public async Task Agent_RefTargetDeletedSince_NewProblem()
    {
        var target = Unique("Target");
        var targetId = Guid.NewGuid().ToString();
        await Save(targetId, target, DbSection(Guid.NewGuid().ToString(), """{"T":1}"""));
        var id = Guid.NewGuid().ToString();
        var name = Unique("Ref");
        var s1 = Guid.NewGuid().ToString();
        var historyId = await TwoVersions(id, name, new[] { DbSection(s1, "{\"A\":\"$ref:" + target + "#\"}") }, new[] { DbSection(s1, """{"A":1}""") });
        await WithData(data => { data.DeleteConfiguration(targetId, false, "alice"); return Task.CompletedTask; });

        AssertRefused(await PreviewRevert(id, historyId, 2), $"new problem in '{name}' for Billing × test: Reference could not be resolved");
    }

    [Test]
    public async Task Agent_EncryptAllJsonOn_Refused()
    {
        var id = Guid.NewGuid().ToString();
        var s1 = Guid.NewGuid().ToString();
        var historyId = await TwoVersions(id, Unique("All"), new[] { DbSection(s1, """{"A":1}""") }, new[] { DbSection(s1, """{"A":2}""") });

        await WithEncryptAllJson(async () => AssertRefused(await PreviewRevert(id, historyId, 2), "EncryptAllJson"));
    }

    [Test]
    public async Task Agent_RestoresASoftDeletedSection_AndASectionWithoutEnvironments_Applies()
    {
        var id = Guid.NewGuid().ToString();
        var s1 = Guid.NewGuid().ToString();
        var s2 = Guid.NewGuid().ToString();
        var s3 = Guid.NewGuid().ToString();
        var historyId = await TwoVersions(id, Unique("Restore"),
            new[] { DbSection(s1, """{"A":1}"""), DbSection(s2, """{"B":1}""", new[] { EnvTest2 }), DbSection(s3, """{"C":1}""", Array.Empty<string>()) },
            new[] { DbSection(s1, """{"A":1}"""), DbSection(s2, """{"B":2}""", new[] { EnvTest2 }, deleted: true), DbSection(s3, """{"C":1}""", Array.Empty<string>(), deleted: true) });

        var preview = await PreviewRevert(id, historyId, 2);
        Assert.IsTrue(preview.GetProperty("canApply").GetBoolean(), preview.ToString());
        await CallOk(_client, "apply_change", Args(("changeId", preview.GetProperty("changeId").GetString())));

        var stored = await Stored(id);
        Assert.AreEqual(3, stored.Version);
        var restored = stored.Configurations.Single(c => c.Id == s2);
        Assert.IsFalse(restored.Deleted);
        Assert.AreEqual("""{"B":1}""", restored.Json);
        var noEnvironments = stored.Configurations.Single(c => c.Id == s3);
        Assert.IsFalse(noEnvironments.Deleted);
        Assert.IsEmpty(noEnvironments.Environments);
    }

    [Test]
    public async Task Agent_SectionAddedSince_SoftDeleted()
    {
        var id = Guid.NewGuid().ToString();
        var s1 = Guid.NewGuid().ToString();
        var added = Guid.NewGuid().ToString();
        var historyId = await TwoVersions(id, Unique("Added"), new[] { DbSection(s1, """{"A":1}""") },
            new[] { DbSection(s1, """{"A":1}"""), DbSection(added, """{"N":1}""", new[] { EnvTest }) });

        var preview = await PreviewRevert(id, historyId, 2);
        await CallOk(_client, "apply_change", Args(("changeId", preview.GetProperty("changeId").GetString())));

        Assert.IsTrue((await Stored(id)).Configurations.Single(c => c.Id == added).Deleted);
    }

    [Test]
    public async Task Agent_RestoredNameTakenByAnotherLiveHeader_Refused()
    {
        var id = Guid.NewGuid().ToString();
        var oldName = Unique("OldName");
        var s1 = Guid.NewGuid().ToString();
        var historyId = await TwoVersions(id, oldName, new[] { DbSection(s1, """{"A":1}""") }, new[] { DbSection(s1, """{"A":1}""") }, Unique("NewName"));
        await Save(Guid.NewGuid().ToString(), oldName.ToUpperInvariant(), DbSection(Guid.NewGuid().ToString(), """{"X":1}"""));

        AssertRefused(await PreviewRevert(id, historyId, 2), $"a configuration named '{oldName}' already exists");
    }

    [Test]
    public async Task Agent_UnknownHeader_ToolError()
    {
        StringAssert.Contains("configuration not found", await CallError(_client, "preview_revert", RevertArgs(Guid.NewGuid().ToString(), 1, 1)));
    }

    [Test]
    public async Task AfterAnAgentUpdate_Revisions_ShowTheAgentAsAuthor()
    {
        var id = Guid.NewGuid().ToString();
        var s1 = Guid.NewGuid().ToString();
        await Save(id, Unique("Authored"), DbSection(s1, """{"A":1}"""));
        var preview = await CallOk(_client, "preview_change", Args(("id", id), ("expectedVersion", 1), ("changeNote", "agent note"),
            ("sections", new[] { new Dictionary<string, object?> { ["id"] = s1, ["isActive"] = true, ["applications"] = new[] { "Billing" }, ["environments"] = new[] { "test" }, ["json"] = """{"A":2}""" } })));
        await CallOk(_client, "apply_change", Args(("changeId", preview.GetProperty("changeId").GetString())));

        var (status, revisions) = await Send(_ui, HttpMethod.Get, $"/Configurations/{id}/revisions");

        Assert.AreEqual(HttpStatusCode.OK, status, revisions.ToString());
        var current = revisions.GetProperty("current");
        Assert.AreEqual("writer (token: writer-agent)", current.GetProperty("updatedBy").GetString());
        Assert.AreEqual("agent note", current.GetProperty("changeNote").GetString());
        Assert.AreEqual(2, current.GetProperty("version").GetInt32());
        var entry = revisions.GetProperty("entries").EnumerateArray().Single();
        Assert.AreEqual((await History(id)).Single().Id, entry.GetProperty("historyId").GetInt32());
        Assert.AreEqual("alice", entry.GetProperty("updatedBy").GetString());
        Assert.AreEqual(JsonValueKind.Null, entry.GetProperty("changeNote").ValueKind);
        Assert.IsTrue(entry.TryGetProperty("replacedUtc", out _));
        Assert.IsTrue(entry.TryGetProperty("savedUtc", out _));
    }

    /// <summary>
    /// DARK-52 proof (local): an agent save at t1, then a UI save at t2. The history entry of the agent's state has the
    /// agent's save time t1 (not t2, when the UI save replaced it) next to the agent as author, in the revisions of the
    /// UI and in <c>get_configuration_history</c>, and the note of a revert to that entry names t1.
    /// </summary>
    [Test]
    public async Task AgentSaveThenUiSave_EntryOfTheAgentState_HasTheAgentSaveTime_AndTheRevertNoteNamesIt()
    {
        var id = Guid.NewGuid().ToString();
        var name = Unique("Saved");
        var s1 = Guid.NewGuid().ToString();
        await Save(id, name, DbSection(s1, """{"A":1}"""));
        var preview = await CallOk(_client, "preview_change", Args(("id", id), ("expectedVersion", 1), ("changeNote", "agent note"),
            ("sections", new[] { new Dictionary<string, object?> { ["id"] = s1, ["isActive"] = true, ["applications"] = new[] { "Billing" }, ["environments"] = new[] { "test" }, ["json"] = """{"A":2}""" } })));
        await CallOk(_client, "apply_change", Args(("changeId", preview.GetProperty("changeId").GetString())));
        var t1 = DateTime.SpecifyKind((await Stored(id)).UpdateUtc, DateTimeKind.Utc);
        await Task.Delay(50);
        await Save(id, name, DbSection(s1, """{"A":3}"""));
        var t2 = DateTime.SpecifyKind((await Stored(id)).UpdateUtc, DateTimeKind.Utc);
        Assert.Greater(t2, t1);
        var agentEntry = (await History(id)).First();
        var replaced = DateTime.SpecifyKind(agentEntry.CreatedUtc, DateTimeKind.Utc);
        Assert.GreaterOrEqual(replaced, t2, "the UI save at t2 replaced the agent's state");

        // UI revisions: the agent's row has time t1, the agent as author and the agent's note.
        var (status, revisions) = await Send(_ui, HttpMethod.Get, $"/Configurations/{id}/revisions");
        Assert.AreEqual(HttpStatusCode.OK, status, revisions.ToString());
        var row = revisions.GetProperty("entries")[0];
        Assert.AreEqual(agentEntry.Id, row.GetProperty("historyId").GetInt32());
        Assert.AreEqual("writer (token: writer-agent)", row.GetProperty("updatedBy").GetString());
        Assert.AreEqual("agent note", row.GetProperty("changeNote").GetString());
        Assert.AreEqual(t1, row.GetProperty("savedUtc").GetDateTime().ToUniversalTime());
        Assert.AreEqual(replaced, row.GetProperty("replacedUtc").GetDateTime().ToUniversalTime());
        StringAssert.EndsWith("Z", row.GetProperty("savedUtc").GetString());

        // get_configuration_history: the same times.
        var history = await CallOk(_client, "get_configuration_history", Args(("id", id)));
        var mcpRow = history.GetProperty("entries")[0];
        Assert.AreEqual(agentEntry.Id, mcpRow.GetProperty("historyId").GetInt32());
        Assert.AreEqual("writer (token: writer-agent)", mcpRow.GetProperty("updatedBy").GetString());
        Assert.AreEqual(t1, mcpRow.GetProperty("savedUtc").GetDateTime().ToUniversalTime());
        Assert.AreEqual(replaced, mcpRow.GetProperty("replacedUtc").GetDateTime().ToUniversalTime());

        // The revert note names t1.
        var revert = await PreviewRevert(id, agentEntry.Id, 3);
        Assert.IsTrue(revert.GetProperty("canApply").GetBoolean(), revert.ToString());
        await CallOk(_client, "apply_change", Args(("changeId", revert.GetProperty("changeId").GetString())));
        Assert.AreEqual($"Revert to {agentEntry.Id} ({t1:u})", (await Stored(id)).ChangeNote);
    }

    #endregion

    #region UI (Session, human mode)

    [Test]
    public async Task Ui_Revisions_Paging_And_Unknown404()
    {
        var id = Guid.NewGuid().ToString();
        var s1 = Guid.NewGuid().ToString();
        await Save(id, Unique("Paged"), DbSection(s1, """{"A":1}"""));
        await Save(id, Unique("Paged"), DbSection(s1, """{"A":2}"""));
        await Save(id, Unique("Paged"), DbSection(s1, """{"A":3}"""));

        var (status, page2) = await Send(_ui, HttpMethod.Get, $"/Configurations/{id}/revisions?page=2&pageSize=1");
        Assert.AreEqual(HttpStatusCode.OK, status);
        Assert.AreEqual((await History(id)).Last().Id, page2.GetProperty("entries").EnumerateArray().Single().GetProperty("historyId").GetInt32());
        Assert.AreEqual(3, page2.GetProperty("current").GetProperty("version").GetInt32());

        Assert.AreEqual(HttpStatusCode.NotFound, (await Send(_ui, HttpMethod.Get, $"/Configurations/{Guid.NewGuid()}/revisions")).Status);
        Assert.AreEqual(HttpStatusCode.BadRequest, (await Send(_ui, HttpMethod.Get, $"/Configurations/{id}/revisions?pageSize=51")).Status);
    }

    [Test]
    public async Task Ui_EncryptedHeader_DecryptedDiffOnlyForTheSession_AppliesAndStaysEncrypted_AuditCarriesTheNote()
    {
        var id = Guid.NewGuid().ToString();
        var s1 = Guid.NewGuid().ToString();
        var historyId = await TwoVersions(id, Unique("Vault"), new[] { DbSection(s1, "{\"P\":\"" + SecretValue + "\"}", encrypted: true) },
            new[] { DbSection(s1, """{"P":"rotated"}""", encrypted: true) });
        var saved = (await History(id)).Single().SavedUtc!.Value;

        // The agent gets a refusal without the value; a token cannot use the Session endpoints.
        AssertRefused(await PreviewRevert(id, historyId, 2), "is encrypted");
        using (var tokenHttp = _factory.CreateClient(_factory.Users.AddToken(_factory.Users.AddUser(Unique("t")), TokenScopes.ReadWrite)))
            Assert.AreEqual(HttpStatusCode.Unauthorized, (await UiPreview(id, historyId, 2, tokenHttp)).Status);

        var (status, preview) = await UiPreview(id, historyId, 2);
        Assert.AreEqual(HttpStatusCode.OK, status, preview.ToString());
        Assert.IsTrue(preview.GetProperty("canApply").GetBoolean(), preview.ToString());
        var change = preview.GetProperty("changes")[0];
        Assert.IsFalse(change.GetProperty("encrypted").GetBoolean());
        var diff = change.GetProperty("diff")[0];
        Assert.AreEqual("rotated", diff.GetProperty("before").GetString());
        Assert.AreEqual(SecretValue, diff.GetProperty("after").GetString());

        var (applyStatus, applied) = await UiApply(preview.GetProperty("changeId").GetString()!);

        Assert.AreEqual(HttpStatusCode.OK, applyStatus, applied.ToString());
        Assert.AreEqual(3, applied.GetProperty("version").GetInt32());
        var stored = await Stored(id);
        Assert.IsTrue(stored.Configurations.Single().IsJsonEncrypted, "a human revert keeps the entry's encryption");
        Assert.AreEqual("{\"P\":\"" + SecretValue + "\"}", stored.Configurations.Single().Json);
        var conn = await _factory.Database.CreateOpenConnection();
        var raw = await conn.ExecuteScalarAsync<string>("SELECT [Json] FROM [Configurations] WHERE [Id] = @s1", new { s1 });
        StringAssert.DoesNotContain(SecretValue, raw, "stored encrypted");

        var note = $"Revert to {historyId} ({saved:u})";
        Assert.AreEqual(note, stored.ChangeNote);
        Assert.AreEqual("carol", stored.UpdatedBy);
        Assert.IsNull(stored.UpdatedByToken);
        var audit = (await AuditRows(id)).Single();
        Assert.AreEqual("Configuration", (string)audit.EntityType);
        Assert.AreEqual("Revert", (string)audit.Action);
        Assert.AreEqual("carol", (string)audit.Username);
        Assert.IsNull((string?)audit.TokenName);
        Assert.AreEqual(note, (string)audit.Content);
    }

    [Test]
    public async Task Ui_EnvironmentLimitIgnored_EncryptAllJsonDoesNotBlock()
    {
        var id = Guid.NewGuid().ToString();
        var s1 = Guid.NewGuid().ToString();
        var historyId = await TwoVersions(id, Unique("ProdUi"), new[] { DbSection(s1, """{"A":1}""", new[] { EnvProd }) },
            new[] { DbSection(s1, """{"A":2}""", new[] { EnvProd }) });

        await WithEncryptAllJson(async () =>
        {
            var changeId = await UiPreviewOk(id, historyId, 2);
            var (status, applied) = await UiApply(changeId);
            Assert.AreEqual(HttpStatusCode.OK, status, applied.ToString());
        });

        var stored = await Stored(id);
        Assert.AreEqual("""{"A":1}""", stored.Configurations.Single().Json);
        Assert.IsTrue(stored.Configurations.Single().IsJsonEncrypted, "the save encrypts while EncryptAllJson is on");
    }

    [Test]
    public async Task Ui_TruncatedPreview_CanStillBeApplied()
    {
        var v1 = new List<Configuration>();
        var v2 = new List<Configuration>();
        for (var i = 0; i < 30; i++)
        {
            var envId = Guid.NewGuid().ToString();
            await WithData(data => data.UpsertEnvironment(new Environment { Id = envId, Name = Unique("wide") }, default));
            var sectionId = Guid.NewGuid().ToString();
            v1.Add(DbSection(sectionId, "{\"V\":\"" + new string((char)('a' + i % 26), 5000) + i + "\"}", new[] { envId }));
            v2.Add(DbSection(sectionId, "{\"V\":" + i + "}", new[] { envId }));
        }
        var id = Guid.NewGuid().ToString();
        var historyId = await TwoVersions(id, Unique("Wide"), v1.ToArray(), v2.ToArray());

        var (status, preview) = await UiPreview(id, historyId, 2);

        Assert.AreEqual(HttpStatusCode.OK, status, preview.ToString());
        Assert.IsTrue(preview.GetProperty("truncated").GetBoolean());
        Assert.Greater(preview.GetProperty("omittedChanges").GetInt32(), 0);
        Assert.IsTrue(preview.GetProperty("canApply").GetBoolean());
        var (applyStatus, applied) = await UiApply(preview.GetProperty("changeId").GetString()!);
        Assert.AreEqual(HttpStatusCode.OK, applyStatus, applied.ToString());
        Assert.AreEqual(3, applied.GetProperty("version").GetInt32());
    }

    [Test]
    public async Task Ui_VersionConflict_AtPreviewAndAtApply_409()
    {
        var id = Guid.NewGuid().ToString();
        var name = Unique("Conflict");
        var s1 = Guid.NewGuid().ToString();
        var historyId = await TwoVersions(id, name, new[] { DbSection(s1, """{"A":1}""") }, new[] { DbSection(s1, """{"A":2}""") });

        var (previewStatus, refused) = await UiPreview(id, historyId, 1);
        Assert.AreEqual(HttpStatusCode.Conflict, previewStatus);
        Assert.IsFalse(refused.GetProperty("canApply").GetBoolean());
        StringAssert.Contains("version conflict", refused.GetProperty("refusals").ToString());

        var changeId = await UiPreviewOk(id, historyId, 2);
        await Save(id, name, DbSection(s1, """{"A":3}"""));

        var (applyStatus, body) = await UiApply(changeId);
        Assert.AreEqual(HttpStatusCode.Conflict, applyStatus);
        StringAssert.Contains("version conflict: the configuration was changed by alice", body.GetProperty("refusals")[0].GetString());
        Assert.AreEqual("""{"A":3}""", (await Stored(id)).Configurations.Single().Json);
    }

    [Test]
    public async Task Ui_NewProblem_PreviewShowsIt_Apply422AfterIt()
    {
        var target = Unique("UiTarget");
        var targetId = Guid.NewGuid().ToString();
        await Save(targetId, target, DbSection(Guid.NewGuid().ToString(), """{"T":1}"""));
        var id = Guid.NewGuid().ToString();
        var s1 = Guid.NewGuid().ToString();
        var historyId = await TwoVersions(id, Unique("UiRef"), new[] { DbSection(s1, "{\"A\":\"$ref:" + target + "#\"}") }, new[] { DbSection(s1, """{"A":1}""") });

        // Apply after the referenced header is deleted: the fingerprint has changed (stale) → 422.
        var changeId = await UiPreviewOk(id, historyId, 2);
        await WithData(data => { data.DeleteConfiguration(targetId, false, "alice"); return Task.CompletedTask; });
        var (applyStatus, body) = await UiApply(changeId);
        Assert.AreEqual((HttpStatusCode)422, applyStatus, body.ToString());

        var (status, preview) = await UiPreview(id, historyId, 2);
        Assert.AreEqual(HttpStatusCode.OK, status);
        Assert.IsFalse(preview.GetProperty("canApply").GetBoolean());
        StringAssert.Contains("Reference could not be resolved", preview.GetProperty("refusals").ToString());
    }

    [Test]
    public async Task Ui_ChangeOfAnotherUser_404_UnknownEntry_404()
    {
        var id = Guid.NewGuid().ToString();
        var s1 = Guid.NewGuid().ToString();
        var historyId = await TwoVersions(id, Unique("Owner"), new[] { DbSection(s1, """{"A":1}""") }, new[] { DbSection(s1, """{"A":2}""") });
        var changeId = await UiPreviewOk(id, historyId, 2);

        using var other = _factory.CreateClient(_factory.Users.AddSession(_factory.Users.AddUser(Unique("dave"))));
        var (status, body) = await UiApply(changeId, other);
        Assert.AreEqual(HttpStatusCode.NotFound, status);
        StringAssert.Contains("change not found or expired", body.ToString());
        Assert.AreEqual(2, (await Stored(id)).Version);

        // The owner's change was consumed by the attempt: a change can be claimed once.
        Assert.AreEqual(HttpStatusCode.NotFound, (await UiApply(changeId)).Status);

        var (entryStatus, entryBody) = await UiPreview(id, historyId + 100000, 2);
        Assert.AreEqual(HttpStatusCode.NotFound, entryStatus);
        StringAssert.Contains("history entry not found for this configuration", entryBody.ToString());
    }

    [Test]
    public async Task Ui_WorksWithMcpOff()
    {
        using var factory = new AdminApiFactory(mcpEnabled: false);
        using var http = factory.CreateClient(factory.Users.AddSession(factory.Users.AddUser("erin")));
        var id = Guid.NewGuid().ToString();
        var s1 = Guid.NewGuid().ToString();
        using (var scope = factory.Services.CreateScope())
        {
            var data = scope.ServiceProvider.GetRequiredService<IAdminDataProvider>();
            await data.UpsertApplication(new Application { Id = App1, Name = "Billing" }, default);
            await data.UpsertEnvironment(new Environment { Id = EnvTest, Name = "test" }, default);
            foreach (var json in new[] { """{"A":1}""", """{"A":2}""" })
                await data.InsertConfiguration(new ConfigurationHeader
                {
                    Id = id, Name = "OffHeader", IsActive = true,
                    Configurations = new List<Configuration> { new() { Id = s1, HeaderId = id, Json = json, Applications = new() { App1 }, Environments = new() { EnvTest } } }
                }, default, new SaveOptions { UpdatedBy = "alice" });
        }

        var (revisionsStatus, revisions) = await Send(http, HttpMethod.Get, $"/Configurations/{id}/revisions");
        Assert.AreEqual(HttpStatusCode.OK, revisionsStatus, revisions.ToString());
        var historyId = revisions.GetProperty("entries")[0].GetProperty("historyId").GetInt32();
        var (previewStatus, preview) = await UiPreview(id, historyId, 2, http);
        Assert.AreEqual(HttpStatusCode.OK, previewStatus, preview.ToString());
        var (applyStatus, applied) = await UiApply(preview.GetProperty("changeId").GetString()!, http);
        Assert.AreEqual(HttpStatusCode.OK, applyStatus, applied.ToString());
        Assert.AreEqual(3, applied.GetProperty("version").GetInt32());
    }

    #endregion
}
