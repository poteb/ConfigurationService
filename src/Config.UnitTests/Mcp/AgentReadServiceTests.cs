using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ModelContextProtocol;
using Newtonsoft.Json.Linq;
using NSubstitute;
using NUnit.Framework;
using pote.Config.Admin.Api.Mcp;
using pote.Config.DataProvider.Interfaces;
using pote.Config.DbModel;
using pote.Config.Shared;
using Environment = pote.Config.DbModel.Environment;

namespace pote.Config.UnitTests.Mcp;

/// <summary>The rules that turn decrypted data into read-tool output (spec: Encrypted headers, Read tools).</summary>
[TestFixture]
public class AgentReadServiceTests
{
    private const string Secret = "S3cr3t-Value";

    private IAdminDataProvider _data = null!;
    private ISecretDataAccess _secrets = null!;
    private IParser _parser = null!;
    private List<ConfigurationHeader> _headers = null!;
    private AgentReadService _sut = null!;

    [SetUp]
    public void SetUp()
    {
        _data = Substitute.For<IAdminDataProvider>();
        _secrets = Substitute.For<ISecretDataAccess>();
        _parser = Substitute.For<IParser>();
        _headers = new List<ConfigurationHeader>();
        _data.GetAllConfigurationHeaders(Arg.Any<CancellationToken>()).Returns(_ => _headers);
        _data.GetApplications(Arg.Any<CancellationToken>()).Returns(new List<Application>
        {
            new() { Id = "app1", Name = "Billing" }, new() { Id = "app2", Name = "Shop" }
        });
        _data.GetEnvironments(Arg.Any<CancellationToken>()).Returns(new List<Environment>
        {
            new() { Id = "env1", Name = "Test", AgentsMayWrite = true }, new() { Id = "env2", Name = "Prod" }
        });
        _sut = new AgentReadService(_data, _secrets, _parser);
    }

    private static Configuration Section(string id, string json, string app = "app1", string env = "env1",
        bool active = true, bool deleted = false, bool encrypted = false) => new()
    {
        Id = id, Json = json, IsActive = active, Deleted = deleted, IsJsonEncrypted = encrypted,
        Applications = new List<string> { app }, Environments = new List<string> { env }
    };

    private ConfigurationHeader AddHeader(string id, string name, params Configuration[] sections)
    {
        var header = new ConfigurationHeader
        {
            Id = id, Name = name, IsActive = true, Version = 3, UpdatedBy = "alice", ChangeNote = "note",
            Configurations = sections.ToList()
        };
        foreach (var s in sections) s.HeaderId = id;
        _headers.Add(header);
        return header;
    }

    // ---- list_configurations -------------------------------------------------------------------

    [Test]
    public async Task ListConfigurations_CountsAndNamesFromLiveSections()
    {
        AddHeader("h1", "Database",
            Section("s1", "{}", "app1", "env1"),
            Section("s2", "{}", "app2", "env2", active: false),
            Section("s3", "{}", "app2", "env2", deleted: true, encrypted: true));

        var row = (await _sut.ListConfigurations(null, default)).Single();

        Assert.AreEqual(2, row.SectionCount);
        CollectionAssert.AreEqual(new[] { "Billing" }, row.Applications);
        CollectionAssert.AreEqual(new[] { "Test" }, row.Environments);
        Assert.IsFalse(row.IsEncrypted, "a soft-deleted encrypted section does not count");
        Assert.AreEqual(3, row.Version);
        Assert.AreEqual("alice", row.UpdatedBy);
    }

    [Test]
    public async Task ListConfigurations_FilterIsCaseInsensitiveSubstring_DeletedHeaderAbsent()
    {
        AddHeader("h1", "Database");
        AddHeader("h2", "Billing");
        AddHeader("h3", "OldDatabase").Deleted = true;

        var rows = await _sut.ListConfigurations("DATA", default);

        CollectionAssert.AreEqual(new[] { "h1" }, rows.Select(r => r.Id));
    }

    [Test]
    public async Task ListConfigurations_InactiveHeaderPresent()
    {
        AddHeader("h1", "Off").IsActive = false;

        var row = (await _sut.ListConfigurations(null, default)).Single();

        Assert.IsFalse(row.IsActive);
    }

    [Test]
    public async Task ListConfigurations_EncryptedBySectionFlag()
    {
        AddHeader("h1", "Enc", Section("s1", "{}", encrypted: true));

        Assert.IsTrue((await _sut.ListConfigurations(null, default)).Single().IsEncrypted);
    }

    // ---- get_configuration ---------------------------------------------------------------------

    [Test]
    public async Task GetConfiguration_Plain_HasJson_NoDeletedSection()
    {
        AddHeader("h1", "Database", Section("s1", """{"a":1}"""), Section("s2", "{}", deleted: true));

        var dto = await _sut.GetConfiguration("database", null, default);

        Assert.AreEqual("h1", dto.Id);
        Assert.AreEqual("note", dto.ChangeNote);
        var section = dto.Sections.Single();
        Assert.AreEqual("""{"a":1}""", section.Json);
        CollectionAssert.AreEqual(new[] { "Billing" }, section.Applications);
        CollectionAssert.AreEqual(new[] { "Test" }, section.Environments);
    }

    [Test]
    public async Task GetConfiguration_EncryptedHeader_NoJsonAnywhere()
    {
        var header = AddHeader("h1", "Enc",
            Section("s1", "{\"p\":\"" + Secret + "\"}", encrypted: true),
            Section("s2", """{"plain":true}"""));

        var dto = await _sut.GetConfiguration(null, "h1", default);

        Assert.IsTrue(dto.IsEncrypted);
        Assert.IsTrue(dto.Sections.All(s => s.Json == null));
        Assert.IsTrue(dto.Sections.Single(s => s.Id == "s1").IsEncrypted);
        Assert.IsFalse(dto.Sections.Single(s => s.Id == "s2").IsEncrypted);
        Assert.AreEqual(2, header.Configurations.Count);
    }

    [Test]
    public async Task GetConfiguration_HeaderFlag_IsEncrypted()
    {
        AddHeader("h1", "Enc", Section("s1", "{}")).IsJsonEncrypted = true;

        var dto = await _sut.GetConfiguration("Enc", null, default);

        Assert.IsTrue(dto.IsEncrypted);
        Assert.IsNull(dto.Sections.Single().Json);
    }

    [Test]
    public void GetConfiguration_DuplicateName_ErrorListsIds()
    {
        AddHeader("h1", "Dup");
        AddHeader("h2", "dup");

        var ex = Assert.ThrowsAsync<McpException>(() => _sut.GetConfiguration("DUP", null, default));

        StringAssert.Contains("h1", ex!.Message);
        StringAssert.Contains("h2", ex.Message);
        StringAssert.Contains("call again with id", ex.Message);
    }

    [Test]
    public async Task GetConfiguration_DuplicateName_ById_Works()
    {
        AddHeader("h1", "Dup");
        AddHeader("h2", "Dup");

        Assert.AreEqual("h2", (await _sut.GetConfiguration(null, "h2", default)).Id);
    }

    [Test]
    public void GetConfiguration_Unknown_NotFound()
    {
        AddHeader("h1", "Deleted").Deleted = true;

        var ex = Assert.ThrowsAsync<McpException>(() => _sut.GetConfiguration("Deleted", null, default));

        Assert.AreEqual("configuration not found", ex!.Message);
    }

    [Test]
    public void GetConfiguration_NeitherNameNorId_Error()
    {
        Assert.ThrowsAsync<McpException>(() => _sut.GetConfiguration(null, null, default));
    }

    // ---- updatedBy display ---------------------------------------------------------------------

    [TestCase("alice", null, "alice")]
    [TestCase("alice", "laptop-agent", "alice (token: laptop-agent)")]
    [TestCase(null, null, "unknown")]
    public void UpdatedByDisplay(string? user, string? token, string expected)
    {
        Assert.AreEqual(expected, AgentReadService.UpdatedByDisplay(user, token));
    }

    // ---- resolve_configuration -----------------------------------------------------------------

    [Test]
    public async Task Resolve_EncryptedHeader_NoParserCall()
    {
        AddHeader("h1", "Enc", Section("s1", "{}", encrypted: true));

        var dto = await _sut.ResolveConfiguration("Enc", null, "Billing", "Test", default);

        Assert.AreEqual(true, dto.Encrypted);
        Assert.IsNull(dto.Output);
        CollectionAssert.IsEmpty(dto.Problems);
        await _parser.DidNotReceiveWithAnyArgs().Parse(default!, default!, default!, default!, default, default!, default!, default!);
    }

    [Test]
    public async Task Resolve_Plain_ParsesBaseRefWithDisplayRedaction_RemovesTimestamp()
    {
        AddHeader("h1", "Billing", Section("s1", "{}"));
        Func<string, string, string>? redact = null;
        string? input = null;
        _parser.Parse(Arg.Do<string>(j => input = j), "app1", "env1", Arg.Any<Action<string>>(), Arg.Any<CancellationToken>(),
                Arg.Any<string>(), Arg.Any<string>(), Arg.Do<Func<string, string, string>>(f => redact = f))
            .Returns(call =>
            {
                call.ArgAt<Action<string>>(3)("Reference could not be resolved, $ref:X#");
                return """{"generated_timestamp_utc":"2026-01-01T00:00:00","Db":"<encrypted: Enc#Password>"}""";
            });

        var dto = await _sut.ResolveConfiguration(null, "h1", "billing", "TEST", default);

        Assert.AreEqual("$ref:Billing#", JObject.Parse(input!)["Base"]!.Value<string>());
        Assert.AreEqual("<encrypted: Enc#Password>", redact!("Enc", "Password"));
        Assert.IsNull(dto.Encrypted);
        var output = dto.Output!.Value;
        Assert.IsFalse(output.TryGetProperty("generated_timestamp_utc", out _));
        Assert.AreEqual("<encrypted: Enc#Password>", output.GetProperty("Db").GetString());
        CollectionAssert.AreEqual(new[] { "Reference could not be resolved, $ref:X#" }, dto.Problems);
    }

    [Test]
    public void Resolve_UnknownApplication_Error()
    {
        AddHeader("h1", "Billing");

        var ex = Assert.ThrowsAsync<McpException>(() => _sut.ResolveConfiguration("Billing", null, "Nope", "Test", default));

        StringAssert.Contains("application", ex!.Message);
    }

    [Test]
    public void Resolve_UnknownEnvironment_Error()
    {
        AddHeader("h1", "Billing");

        var ex = Assert.ThrowsAsync<McpException>(() => _sut.ResolveConfiguration("Billing", null, "Billing", "Nope", default));

        StringAssert.Contains("environment", ex!.Message);
    }

    [Test]
    public void Resolve_ParserThrows_FixedTextWithoutTheExceptionMessage()
    {
        AddHeader("h1", "Billing", Section("s1", "{}"));
        _parser.Parse(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Action<string>>(), Arg.Any<CancellationToken>(),
                Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Func<string, string, string>>())
            .Returns(Task.FromException<string>(new InvalidOperationException("failed near " + Secret)));

        var ex = Assert.ThrowsAsync<McpException>(() => _sut.ResolveConfiguration("Billing", null, "Billing", "Test", default));

        StringAssert.DoesNotContain(Secret, ex!.Message);
        StringAssert.StartsWith("the configuration could not be resolved", ex.Message);
    }

    [Test]
    public void Resolve_AmbiguousApplicationName_ErrorListsIds()
    {
        AddHeader("h1", "Billing", Section("s1", "{}"));
        _data.GetApplications(Arg.Any<CancellationToken>()).Returns(new List<Application>
        {
            new() { Id = "app1", Name = "Billing" }, new() { Id = "app3", Name = "BILLING" }
        });

        var ex = Assert.ThrowsAsync<McpException>(() => _sut.ResolveConfiguration("Billing", null, "billing", "Test", default));

        StringAssert.Contains("app1", ex!.Message);
        StringAssert.Contains("app3", ex.Message);
        StringAssert.Contains("id", ex.Message);
    }

    [Test]
    public void Resolve_AmbiguousEnvironmentName_ErrorListsIds()
    {
        AddHeader("h1", "Billing", Section("s1", "{}"));
        _data.GetEnvironments(Arg.Any<CancellationToken>()).Returns(new List<Environment>
        {
            new() { Id = "env1", Name = "Test" }, new() { Id = "env3", Name = "test" }
        });

        var ex = Assert.ThrowsAsync<McpException>(() => _sut.ResolveConfiguration("Billing", null, "Billing", "TEST", default));

        StringAssert.Contains("env1", ex!.Message);
        StringAssert.Contains("env3", ex.Message);
    }

    [Test]
    public async Task Resolve_AmbiguousApplicationName_ById_Works()
    {
        AddHeader("h1", "Billing", Section("s1", "{}"));
        _data.GetApplications(Arg.Any<CancellationToken>()).Returns(new List<Application>
        {
            new() { Id = "app1", Name = "Billing" }, new() { Id = "app3", Name = "Billing" }
        });
        _parser.Parse(Arg.Any<string>(), "app3", "env1", Arg.Any<Action<string>>(), Arg.Any<CancellationToken>(),
                Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Func<string, string, string>>())
            .Returns("""{"a":1}""");

        var dto = await _sut.ResolveConfiguration("Billing", null, "app3", "Test", default);

        Assert.AreEqual(1, dto.Output!.Value.GetProperty("a").GetInt32());
    }

    [Test]
    public void Resolve_ByIdOnSharedName_ErrorListsIds()
    {
        AddHeader("h1", "Dup");
        AddHeader("h2", "DUP");

        var ex = Assert.ThrowsAsync<McpException>(() => _sut.ResolveConfiguration(null, "h1", "Billing", "Test", default));

        StringAssert.Contains("h1", ex!.Message);
        StringAssert.Contains("h2", ex.Message);
    }

    // ---- find_references -----------------------------------------------------------------------

    [Test]
    public async Task FindReferences_DirectTransitiveAndOwn()
    {
        AddHeader("db", "Database", Section("s1", """{"Host":"$ref:Hosts#Main"}"""));
        AddHeader("hosts", "Hosts", Section("s2", "{}"));
        AddHeader("billing", "Billing", Section("s3", """{"Db":"$ref:database#"}"""));
        AddHeader("shop", "Shop", Section("s4", """{"B":"($ref:Billing#Db)"}"""));

        var dto = await _sut.FindReferences("Database", null, default);

        CollectionAssert.AreEqual(new[] { "Billing" }, dto.ReferencedBy);
        CollectionAssert.AreEqual(new[] { "Billing", "Shop" }, dto.ReferencedByTransitive);
        CollectionAssert.AreEqual(new[] { "Hosts" }, dto.References);
    }

    [Test]
    public async Task FindReferences_DanglingNameKeptAsWritten()
    {
        AddHeader("a", "A", Section("s1", """{"X":"$ref:Missing#"}"""));

        var dto = await _sut.FindReferences("A", null, default);

        CollectionAssert.AreEqual(new[] { "Missing" }, dto.References);
    }

    [Test]
    public async Task FindReferences_EncryptedContentNeverExposed()
    {
        AddHeader("enc", "Enc", Section("s1", """{"X":"$ref:Database#"}""", encrypted: true));
        AddHeader("db", "Database", Section("s2", "{}"));

        var forEnc = await _sut.FindReferences("Enc", null, default);
        var forDb = await _sut.FindReferences("Database", null, default);

        CollectionAssert.IsEmpty(forEnc.References);
        CollectionAssert.IsEmpty(forDb.ReferencedBy);
        CollectionAssert.IsEmpty(forDb.ReferencedByTransitive);
    }

    [Test]
    public async Task FindReferences_EncryptedTarget_ReadableReferencersListed_OwnReferencesEmpty()
    {
        AddHeader("enc", "Enc", Section("s1", """{"X":"$ref:Hosts#"}""", encrypted: true));
        AddHeader("hosts", "Hosts", Section("s2", "{}"));
        AddHeader("billing", "Billing", Section("s3", """{"Pw":"$ref:enc#Password"}"""));
        AddHeader("shop", "Shop", Section("s4", """{"B":"$ref:Billing#"}"""));

        var dto = await _sut.FindReferences(null, "enc", default);

        CollectionAssert.AreEqual(new[] { "Billing" }, dto.ReferencedBy);
        CollectionAssert.AreEqual(new[] { "Billing", "Shop" }, dto.ReferencedByTransitive);
        CollectionAssert.IsEmpty(dto.References);
    }

    // ---- list_applications / list_environments / list_secret_names -----------------------------

    [Test]
    public async Task ListEnvironments_HasAgentsMayWrite()
    {
        var rows = await _sut.ListEnvironments(default);

        Assert.IsTrue(rows.Single(e => e.Name == "Test").AgentsMayWrite);
        Assert.IsFalse(rows.Single(e => e.Name == "Prod").AgentsMayWrite);
    }

    [Test]
    public async Task ListApplications_IdAndName()
    {
        var rows = await _sut.ListApplications(default);

        CollectionAssert.AreEquivalent(new[] { "Billing", "Shop" }, rows.Select(a => a.Name));
    }

    [Test]
    public async Task ListSecretNames_FromNamesOnlyQuery()
    {
        _secrets.GetSecretNames(Arg.Any<CancellationToken>()).Returns(new List<string> { "ApiKey", "DbPassword" });

        CollectionAssert.AreEqual(new[] { "ApiKey", "DbPassword" }, await _sut.ListSecretNames(default));
        await _data.DidNotReceiveWithAnyArgs().GetAllSecretHeaders(default);
    }

    // ---- get_configuration_history -------------------------------------------------------------

    private static HeaderHistoryEntry Entry(int id, ConfigurationHeader state) =>
        new() { Id = id, CreatedUtc = new DateTime(2026, 1, id, 0, 0, 0, DateTimeKind.Utc), Header = state };

    [Test]
    public async Task History_PerEntryEncryptionRule()
    {
        var current = AddHeader("h1", "Db", Section("s1", """{"now":1}"""));
        _data.GetConfiguration("h1", Arg.Any<CancellationToken>(), Arg.Any<bool>()).Returns(current);
        var encryptedPast = new ConfigurationHeader
        {
            Id = "h1", Name = "Db", IsActive = true, UpdatedBy = "bob", UpdatedByToken = "agent-1", ChangeNote = "old",
            UpdateUtc = new DateTime(2025, 12, 31, 8, 0, 0, DateTimeKind.Unspecified),
            Configurations = new List<Configuration> { Section("s1", "{\"p\":\"" + Secret + "\"}", encrypted: true) }
        };
        var plainPast = new ConfigurationHeader
        {
            Id = "h1", Name = "Db", IsActive = false, UpdatedBy = null,
            Configurations = new List<Configuration>
            {
                Section("s1", """{"was":1}"""),
                Section("s9", "{\"p\":\"" + Secret + "\"}", deleted: true, encrypted: true)
            }
        };
        _data.GetHeaderHistory("h1", 1, 10, Arg.Any<CancellationToken>())
            .Returns(new List<HeaderHistoryEntry> { Entry(2, encryptedPast), Entry(1, plainPast) });

        var dto = await _sut.GetConfigurationHistory("Db", null, 1, 10, default);

        Assert.AreEqual("""{"now":1}""", dto.Current.Sections.Single().Json);
        var enc = dto.Entries[0];
        Assert.AreEqual(2, enc.HistoryId);
        Assert.IsTrue(enc.Encrypted);
        Assert.IsNull(enc.Sections);
        Assert.IsNull(enc.IsActive);
        Assert.AreEqual("bob (token: agent-1)", enc.UpdatedBy);
        Assert.AreEqual("old", enc.ChangeNote);
        Assert.AreEqual(new DateTime(2025, 12, 31, 8, 0, 0, DateTimeKind.Utc), enc.SavedUtc, "the time of the save that made the state");
        Assert.AreEqual(DateTimeKind.Utc, enc.SavedUtc!.Value.Kind);
        Assert.AreEqual(new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc), enc.ReplacedUtc);
        var plain = dto.Entries[1];
        Assert.IsNull(plain.SavedUtc, "a state with no recorded author has no known save time");
        Assert.IsFalse(plain.Encrypted, "only a soft-deleted section was encrypted");
        Assert.AreEqual(false, plain.IsActive);
        Assert.AreEqual("unknown", plain.UpdatedBy);
        Assert.AreEqual("""{"was":1}""", plain.Sections!.Single().Json);
    }

    [Test]
    public async Task History_CurrentHeaderEncrypted_EveryEntryIsMetadataOnly()
    {
        // A human encrypted a header that was plaintext: v2 (current) encrypted, v1 plaintext with the same value.
        var current = AddHeader("h1", "Db", Section("s1", "{\"p\":\"" + Secret + "\"}", encrypted: true));
        _data.GetConfiguration("h1", Arg.Any<CancellationToken>(), Arg.Any<bool>()).Returns(current);
        var plainV1 = new ConfigurationHeader
        {
            Id = "h1", Name = "Db", IsActive = true, UpdatedBy = "alice", ChangeNote = "v1",
            Configurations = new List<Configuration> { Section("s1", "{\"p\":\"" + Secret + "\"}") }
        };
        _data.GetHeaderHistory("h1", 1, 10, Arg.Any<CancellationToken>())
            .Returns(new List<HeaderHistoryEntry> { Entry(1, plainV1) });

        var dto = await _sut.GetConfigurationHistory("Db", null, 1, 10, default);

        var entry = dto.Entries.Single();
        Assert.IsTrue(entry.Encrypted);
        Assert.IsNull(entry.Sections);
        Assert.IsNull(entry.IsActive);
        Assert.AreEqual("alice", entry.UpdatedBy);
        Assert.AreEqual("v1", entry.ChangeNote);
        Assert.IsTrue(dto.Current.Sections.All(s => s.Json == null));
    }

    [TestCase(0, 10)]
    [TestCase(1, 0)]
    [TestCase(1, 51)]
    public void History_PagingOutOfRange_Error(int page, int pageSize)
    {
        AddHeader("h1", "Db");

        Assert.ThrowsAsync<McpException>(() => _sut.GetConfigurationHistory("Db", null, page, pageSize, default));
    }

    [Test]
    public async Task History_PageSize50_Allowed()
    {
        var current = AddHeader("h1", "Db");
        _data.GetConfiguration("h1", Arg.Any<CancellationToken>(), Arg.Any<bool>()).Returns(current);
        _data.GetHeaderHistory("h1", 2, 50, Arg.Any<CancellationToken>()).Returns(new List<HeaderHistoryEntry>());

        var dto = await _sut.GetConfigurationHistory(null, "h1", 2, 50, default);

        CollectionAssert.IsEmpty(dto.Entries);
    }
}
