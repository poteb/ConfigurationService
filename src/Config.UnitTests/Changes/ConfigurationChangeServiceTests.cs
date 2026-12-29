using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Dapper;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NUnit.Framework;
using pote.Config.Admin.Api.Changes;
using pote.Config.Admin.Api.Services;
using pote.Config.DataProvider.Interfaces;
using pote.Config.DataProvider.SqlServer;
using pote.Config.DbModel;
using pote.Config.Shared;
using pote.Config.UnitTests.SqlServer;
using Environment = pote.Config.DbModel.Environment;

namespace pote.Config.UnitTests.Changes;

/// <summary>
/// Preview and apply (spec: Proposed Change, Affected-environment rule, New-problem rule, Encrypted headers → Writes,
/// Version and write serialization, Audit; task 08 steps 3–4). The service gets NSubstitute providers that forward to
/// the real SqlServer provider and audit handler on in-memory SQLite (so a test can make one call fail), and the real
/// calculator.
/// </summary>
[TestFixture]
public class ConfigurationChangeServiceTests
{
    private const string EncryptionKey = "TestOnlyEncryptionKey_32_Bytes!!";
    private const string App1 = "app1";
    private const string App2 = "app2";
    private const string Env1 = "env1";
    private const string Env2 = "env2";
    private const string DatabaseId = "d";
    private const string BillingId = "b";
    private const string D1 = "d1";
    private const string B1 = "b1";

    private static readonly Guid TokenId = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");
    private static readonly ChangeOwner Owner = ChangeOwner.Token(TokenId, "gen1");
    private static readonly ChangeActor Agent = new("jdoe", "laptop-claude", "10.1.2.3", CalculatorMode.Agent);
    private static readonly ChangeActor Human = new("alice", null, "10.9.9.9", CalculatorMode.Human);

    private InMemorySqlConnectionFactory _db = null!;
    private HookedProvider _real = null!;
    private AuditLogHandler _realAudit = null!;
    private IAdminDataProvider _data = null!;
    private IAuditLogHandler _audit = null!;
    private ManualTimeProvider _time = null!;
    private ProposedChangeStore _store = null!;
    private MemoryCache _cache = null!;
    private ConfigurationChangeService _sut = null!;
    private CancellationToken Ct => CancellationToken.None;

    #region setup

    /// <summary>The SQLite provider with a hook that runs right after the write lock is taken (a writer that got there first).</summary>
    private sealed class HookedProvider : SqliteAdminDataProvider
    {
        public HookedProvider(SqlConnectionFactory factory) : base(factory, new ApplicationDataAccess(factory), new EnvironmentDataAccess(factory),
            new SecretDataAccess(factory), new EncryptionSettings { JsonEncryptionKey = EncryptionKey }, NullLogger<AdminDataProvider>.Instance)
        {
        }

        public Func<DbConnection, DbTransaction, Task>? AfterLock { get; set; }

        protected override async Task AcquireConfigurationWriteLock(DbConnection connection, DbTransaction transaction, CancellationToken cancellationToken)
        {
            await base.AcquireConfigurationWriteLock(connection, transaction, cancellationToken);
            if (AfterLock != null)
                await AfterLock(connection, transaction);
        }
    }

    /// <summary>A Revert rebuilder stand-in (task 09 brings the real one): the current header with every section's JSON replaced.</summary>
    private sealed class StubRevertRebuilder : IProposalRebuilder
    {
        public ProposedChangeKind Kind => ProposedChangeKind.Revert;

        public Task<RebuildResult> Rebuild(ProposedChange change, ConfigurationSnapshot snapshot, CalculatorMode mode, CancellationToken cancellationToken)
        {
            var current = snapshot.FindHeader(change.HeaderId!)!;
            var proposed = ConfigurationSnapshot.LiveCopy(current);
            proposed.Configurations = current.Configurations.Select(c => new Configuration
            {
                Id = c.Id, HeaderId = c.HeaderId, Json = """{"Timeout":5}""", IsActive = c.IsActive, CreatedUtc = c.CreatedUtc,
                Applications = c.Applications.ToList(), Environments = c.Environments.ToList()
            }).ToList();
            return Task.FromResult(RebuildResult.Success(current, proposed));
        }
    }

    [SetUp]
    public async Task SetUp()
    {
        _db = new InMemorySqlConnectionFactory();
        _real = new HookedProvider(_db);
        _realAudit = new AuditLogHandler(_db);

        _data = Substitute.For<IAdminDataProvider>();
        _data.ReadStamp(Arg.Any<CancellationToken>()).Returns(ci => _real.ReadStamp(ci.ArgAt<CancellationToken>(0)));
        _data.ReadStamp(Arg.Any<DbConnection>(), Arg.Any<DbTransaction>(), Arg.Any<CancellationToken>())
            .Returns(ci => _real.ReadStamp(ci.ArgAt<DbConnection>(0), ci.ArgAt<DbTransaction>(1), ci.ArgAt<CancellationToken>(2)));
        _data.GetSettings(Arg.Any<CancellationToken>()).Returns(ci => _real.GetSettings(ci.ArgAt<CancellationToken>(0)));
        _data.GetApplications(Arg.Any<CancellationToken>()).Returns(ci => _real.GetApplications(ci.ArgAt<CancellationToken>(0)));
        _data.GetEnvironments(Arg.Any<CancellationToken>()).Returns(ci => _real.GetEnvironments(ci.ArgAt<CancellationToken>(0)));
        _data.GetAllConfigurationHeaders(Arg.Any<CancellationToken>()).Returns(ci => _real.GetAllConfigurationHeaders(ci.ArgAt<CancellationToken>(0)));
        _data.GetLiveHeaderIds(Arg.Any<CancellationToken>()).Returns(ci => _real.GetLiveHeaderIds(ci.ArgAt<CancellationToken>(0)));
        _data.GetConfiguration(Arg.Any<string>(), Arg.Any<CancellationToken>(), Arg.Any<bool>())
            .Returns(ci => _real.GetConfiguration(ci.ArgAt<string>(0), ci.ArgAt<CancellationToken>(1), ci.ArgAt<bool>(2)));
        _data.InsertConfiguration(Arg.Any<ConfigurationHeader>(), Arg.Any<CancellationToken>(), Arg.Any<SaveOptions?>())
            .Returns(ci => _real.InsertConfiguration(ci.ArgAt<ConfigurationHeader>(0), ci.ArgAt<CancellationToken>(1), ci.ArgAt<SaveOptions?>(2)));

        _audit = Substitute.For<IAuditLogHandler>();
        _audit.AuditLogInTransaction(default!, default!, default!, default!, default!, default, default, default!, default!)
            .ReturnsForAnyArgs(ci => _realAudit.AuditLogInTransaction(ci.ArgAt<DbConnection>(0), ci.ArgAt<DbTransaction>(1), ci.ArgAt<string>(2),
                ci.ArgAt<string>(3), ci.ArgAt<string>(4), ci.ArgAt<string?>(5), ci.ArgAt<string?>(6), ci.ArgAt<string>(7), ci.ArgAt<string>(8)));

        _time = new ManualTimeProvider();
        _store = new ProposedChangeStore(_time);
        _cache = new MemoryCache(new MemoryCacheOptions());
        _sut = new ConfigurationChangeService(_data, _audit, _store,
            new IProposalRebuilder[] { new ChangeProposalRebuilder(_time), new StubRevertRebuilder() }, _cache, _time);

        await _real.UpsertApplication(new Application { Id = App1, Name = "Billing" }, Ct);
        await _real.UpsertApplication(new Application { Id = App2, Name = "Shop" }, Ct);
        await _real.UpsertEnvironment(new Environment { Id = Env1, Name = "test" }, Ct);
        await _real.UpsertEnvironment(new Environment { Id = Env2, Name = "prod" }, Ct);
        await _real.SetAgentsMayWrite(Env1, true, (_, _, _) => Task.CompletedTask, Ct);

        // Database (test, both apps) ← Billing (Billing app, test and prod; prod has a pre-existing problem).
        await Save(Header(DatabaseId, "Database", Section(D1, """{"Timeout":30}""", new[] { App1, App2 }, new[] { Env1 })), "alice");
        await Save(Header(BillingId, "Billing", Section(B1, """{"Db":"$ref:Database#"}""", new[] { App1 }, new[] { Env1, Env2 })), "alice");
    }

    [TearDown]
    public void TearDown()
    {
        _store.Dispose();
        _cache.Dispose();
        _db.Dispose();
    }

    private static ConfigurationHeader Header(string id, string name, params Configuration[] sections) => new()
    {
        Id = id, Name = name, IsActive = true, Configurations = sections.Select(s => { s.HeaderId = id; return s; }).ToList()
    };

    private static Configuration Section(string id, string json, string[]? apps = null, string[]? envs = null, bool encrypted = false) => new()
    {
        Id = id, Json = json, IsActive = true, IsJsonEncrypted = encrypted,
        Applications = (apps ?? new[] { App1 }).ToList(), Environments = (envs ?? new[] { Env1 }).ToList()
    };

    private Task<int> Save(ConfigurationHeader header, string? by = null) => _real.InsertConfiguration(header, Ct, new SaveOptions { UpdatedBy = by });

    private static SectionInput In(string json, string? id = null, string[]? apps = null, string[]? envs = null) =>
        new(id, true, apps ?? new[] { "Billing" }, envs ?? new[] { "test" }, json);

    private static ProposalRequest Update(string name, int version, params SectionInput[] sections) =>
        ProposalRequest.Change(new ChangeInput(name, null, null, version, sections));

    private static ProposalRequest Create(string name, params SectionInput[] sections) =>
        ProposalRequest.Change(new ChangeInput(null, null, name, null, sections));

    /// <summary>Database Timeout 30 → 60 (both apps, test).</summary>
    private static ProposalRequest RaiseTimeout() => Update("Database", 1, In("""{"Timeout":60}""", D1, new[] { "Billing", "Shop" }));

    private Task<PreviewResult> Preview(ProposalRequest request, CalculatorMode mode = CalculatorMode.Agent, string? note = null, ChangeOwner? owner = null) =>
        _sut.Preview(owner ?? Owner, request, mode, note, Ct);

    private async Task<string> PreviewOk(ProposalRequest request, CalculatorMode mode = CalculatorMode.Agent, string? note = null)
    {
        var preview = await Preview(request, mode, note);
        Assert.IsTrue(preview.CanApply, string.Join(" | ", preview.Refusals));
        return preview.ChangeId!;
    }

    private Task<ApplyResult> Apply(string changeId, ChangeActor? actor = null, ChangeOwner? owner = null) =>
        _sut.Apply(owner ?? Owner, changeId, actor ?? Agent, Ct);

    private static void AssertRefused(PreviewResult preview, ChangeRefusalCode code, string messagePart)
    {
        Assert.IsFalse(preview.CanApply);
        Assert.IsNull(preview.ChangeId);
        Assert.IsNull(preview.ExpiresUtc);
        Assert.IsTrue(preview.RefusalDetails.Any(r => r.Code == code && r.Message.Contains(messagePart)),
            $"expected {code} '{messagePart}', got: {string.Join(" | ", preview.RefusalDetails)}");
    }

    private static void AssertRefused(ApplyResult result, ChangeRefusalCode code, string messagePart)
    {
        Assert.IsFalse(result.Succeeded);
        Assert.IsTrue(result.Refusals.Any(r => r.Code == code && r.Message.Contains(messagePart)),
            $"expected {code} '{messagePart}', got: {string.Join(" | ", result.Refusals)}");
    }

    private async Task<int> Version(string id) => (await _real.GetConfiguration(id, Ct, includeHistory: false)).Version;

    private async Task<int> HistoryCount(string id)
    {
        var conn = await _db.CreateOpenConnection();
        return await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM [ConfigurationHeaderHistory] WHERE [HeaderId] = @id", new { id });
    }

    private async Task<List<dynamic>> AuditRows()
    {
        var conn = await _db.CreateOpenConnection();
        return (await conn.QueryAsync("SELECT * FROM [AuditLog] ORDER BY [Id]")).ToList();
    }

    private static string Describe(PreviewDiffEntry e) =>
        $"{e.Op} {e.Path} {(e.Before.HasValue ? e.Before.Value.GetRawText() : "-")} {(e.After.HasValue ? e.After.Value.GetRawText() : "-")}";

    #endregion

    #region preview

    [Test]
    public async Task Preview_Update_CanApply_StoresChange_GroupsPairsWithIdenticalDiffs()
    {
        var preview = await Preview(RaiseTimeout());

        Assert.IsTrue(preview.CanApply, string.Join(" | ", preview.Refusals));
        CollectionAssert.IsEmpty(preview.Refusals);
        StringAssert.IsMatch("^[0-9a-f]{32}$", preview.ChangeId);
        Assert.That(preview.ExpiresUtc, Is.EqualTo(_time.GetUtcNow().UtcDateTime.AddMinutes(15)).Within(TimeSpan.FromSeconds(10)));
        CollectionAssert.AreEqual(new[] { "test" }, preview.AffectedEnvironments);
        Assert.IsFalse(preview.StoredOnly);
        Assert.IsFalse(preview.Truncated);
        Assert.AreEqual(0, preview.OmittedChanges);
        Assert.AreEqual(2, preview.Changes.Count);

        var database = preview.Changes[0];
        Assert.AreEqual("Database", database.Configuration, "the changed header first");
        Assert.IsFalse(database.Encrypted);
        CollectionAssert.AreEquivalent(new[] { new PreviewPair("Billing", "test"), new PreviewPair("Shop", "test") }, database.Pairs);
        CollectionAssert.AreEqual(new[] { "changed $.Timeout 30 60" }, database.Diff.Select(Describe));
        CollectionAssert.IsEmpty(database.NewProblems);

        var billing = preview.Changes[1];
        Assert.AreEqual("Billing", billing.Configuration);
        CollectionAssert.AreEqual(new[] { new PreviewPair("Billing", "test") }, billing.Pairs, "the unchanged prod pair is not listed");
        CollectionAssert.AreEqual(new[] { "changed $.Db.Timeout 30 60" }, billing.Diff.Select(Describe));
        Assert.AreEqual(1, _store.Count);
    }

    [Test]
    public async Task Preview_Json_UsesTheContractNames_OmitsNullIdAndValues()
    {
        var applied = await Preview(RaiseTimeout());
        var refused = await Preview(Update("Database", 0, In("{}", D1)));

        using var ok = JsonDocument.Parse(JsonSerializer.Serialize(applied, PreviewResult.JsonOptions));
        CollectionAssert.AreEqual(
            new[] { "changeId", "expiresUtc", "canApply", "refusals", "affectedEnvironments", "storedOnly", "changes", "truncated", "omittedChanges" },
            ok.RootElement.EnumerateObject().Select(p => p.Name));
        var change = ok.RootElement.GetProperty("changes")[0];
        CollectionAssert.AreEqual(new[] { "configuration", "encrypted", "pairs", "diff", "newProblems" }, change.EnumerateObject().Select(p => p.Name));
        CollectionAssert.AreEqual(new[] { "path", "op", "before", "after" }, change.GetProperty("diff")[0].EnumerateObject().Select(p => p.Name));
        CollectionAssert.AreEqual(new[] { "application", "environment" }, change.GetProperty("pairs")[0].EnumerateObject().Select(p => p.Name));

        using var no = JsonDocument.Parse(JsonSerializer.Serialize(refused, PreviewResult.JsonOptions));
        Assert.IsFalse(no.RootElement.TryGetProperty("changeId", out _));
        Assert.IsFalse(no.RootElement.TryGetProperty("expiresUtc", out _));
        Assert.IsFalse(no.RootElement.TryGetProperty("refusalDetails", out _));
    }

    [Test]
    public async Task Preview_Create_ValueAddedEntryHasNoBefore()
    {
        var preview = await Preview(Create("Fresh", In("""{"A":1}""")));

        Assert.IsTrue(preview.CanApply, string.Join(" | ", preview.Refusals));
        var diff = preview.Changes.Single().Diff.Single();
        Assert.AreEqual("added", diff.Op);
        Assert.AreEqual("$", diff.Path);
        Assert.IsNull(diff.Before);
        Assert.AreEqual("""{"A":1}""", diff.After!.Value.GetRawText());
    }

    [Test]
    public async Task Preview_VersionConflict_NamesAuthorAndTime_NothingStored()
    {
        var preview = await Preview(Update("Database", 7, In("""{"Timeout":60}""", D1)));

        AssertRefused(preview, ChangeRefusalCode.VersionConflict, "version conflict: the configuration was changed by alice at ");
        StringAssert.Contains("read it and preview again", preview.Refusals.Single());
        Assert.AreEqual(0, _store.Count);
    }

    [Test]
    public async Task Preview_UnreadableHeader_Refused()
    {
        _data.GetLiveHeaderIds(Arg.Any<CancellationToken>()).Returns(Task.FromResult(new List<string> { DatabaseId, BillingId, "broken" }));

        AssertRefused(await Preview(RaiseTimeout()), ChangeRefusalCode.Unavailable, "configuration header broken cannot be read");
    }

    [Test]
    public async Task Preview_BuilderRefusals_AreReturned()
    {
        AssertRefused(await Preview(Update("Database", 1, In("{}", D1, apps: new[] { "Nope" }))), ChangeRefusalCode.Invalid, "unknown application 'Nope'");
    }

    [Test]
    public async Task Preview_ChangeNoteTooLong_Refused()
    {
        AssertRefused(await Preview(RaiseTimeout(), note: new string('x', 201)), ChangeRefusalCode.Invalid, "changeNote");
        Assert.IsTrue((await Preview(RaiseTimeout(), note: new string('x', 200))).CanApply);
    }

    [Test]
    public async Task Preview_TooManyResolutions_Refused()
    {
        var apps = new List<string>();
        var envs = new List<string>();
        for (var i = 0; i < 51; i++)
        {
            await _real.UpsertApplication(new Application { Id = $"xa{i}", Name = $"XApp{i}" }, Ct);
            apps.Add($"xa{i}");
        }
        for (var i = 0; i < 50; i++)
        {
            await _real.UpsertEnvironment(new Environment { Id = $"xe{i}", Name = $"XEnv{i}" }, Ct);
            envs.Add($"xe{i}");
        }

        var preview = await Preview(Create("Huge", In("{}", apps: apps.ToArray(), envs: envs.ToArray())));

        AssertRefused(preview, ChangeRefusalCode.TooLarge, "too many configurations");
    }

    [Test]
    public async Task Preview_EnvironmentLimit_Agent_RefusedPerEnvironment_Human_Allowed()
    {
        // Billing covers test and prod; prod does not allow agent writes.
        var request = Update("Billing", 1, In("""{"Db":"$ref:Database#","X":1}""", B1, envs: new[] { "test", "prod" }));

        var agent = await Preview(request);
        var human = await Preview(request, CalculatorMode.Human);

        AssertRefused(agent, ChangeRefusalCode.EnvironmentLimit, "environment 'prod' does not allow agent writes");
        Assert.AreEqual(1, agent.Refusals.Count);
        CollectionAssert.AreEqual(new[] { "prod", "test" }, agent.AffectedEnvironments, "affected environments are shown with refusals");
        Assert.IsNotEmpty(agent.Changes);
        Assert.IsTrue(human.CanApply, string.Join(" | ", human.Refusals));
    }

    [Test]
    public async Task Preview_NewProblem_Refused_PerConfigurationAndPair_BothModes()
    {
        var request = Update("Database", 1, In("""{"Timeout":30,"X":"$ref:Nope#"}""", D1, new[] { "Billing", "Shop" }));

        var agent = await Preview(request);
        var human = await Preview(request, CalculatorMode.Human);

        AssertRefused(agent, ChangeRefusalCode.NewProblem, "new problem in 'Database' for Billing × test, Shop × test: Reference could not be resolved, $ref:Nope#");
        AssertRefused(agent, ChangeRefusalCode.NewProblem, "new problem in 'Billing' for Billing × test: ");
        AssertRefused(human, ChangeRefusalCode.NewProblem, "'Database'");
        Assert.IsTrue(agent.Changes.Any(c => c.Configuration == "Billing" && c.NewProblems.Count > 0));
    }

    [Test]
    public async Task Preview_PreExistingProblem_DoesNotBlock()
    {
        await Save(Header("x", "Dangling", Section("x1", """{"A":"$ref:Nope#","B":1}""")));

        var preview = await Preview(Update("Dangling", 1, In("""{"A":"$ref:Nope#","B":2}""", "x1")));

        Assert.IsTrue(preview.CanApply, string.Join(" | ", preview.Refusals));
    }

    [Test]
    public async Task Preview_Truncated_Agent_NoChangeId_Human_HasChangeId()
    {
        var big = "{\"Big\":\"" + new string('x', PreviewResult.MaxChangesBytes + 10) + "\"}";
        var request = Create("Big", In(big));

        var agent = await Preview(request);
        var human = await Preview(request, CalculatorMode.Human);

        AssertRefused(agent, ChangeRefusalCode.Truncated, "split the change or use the admin UI");
        Assert.IsTrue(agent.Truncated);
        Assert.AreEqual(1, agent.OmittedChanges);
        CollectionAssert.IsEmpty(agent.Changes);
        CollectionAssert.AreEqual(new[] { "test" }, agent.AffectedEnvironments, "never cut");
        Assert.IsTrue(human.CanApply);
        Assert.IsNotNull(human.ChangeId);
        Assert.IsTrue(human.Truncated);
    }

    [Test]
    public async Task Preview_Changes_CappedAtTheLimit_InOrder()
    {
        // 30 sections with distinct content, one per environment: 30 entries of ~5 KB = more than 100 KB.
        var sections = new List<SectionInput>();
        for (var i = 0; i < 30; i++)
        {
            await _real.UpsertEnvironment(new Environment { Id = $"we{i}", Name = $"w{i:00}" }, Ct);
            await _real.SetAgentsMayWrite($"we{i}", true, (_, _, _) => Task.CompletedTask, Ct);
            sections.Add(In("{\"V\":\"" + new string((char)('a' + i % 26), 5000) + i + "\"}", envs: new[] { $"w{i:00}" }));
        }

        var preview = await Preview(Create("Wide", sections.ToArray()));

        Assert.IsTrue(preview.Truncated);
        Assert.Greater(preview.OmittedChanges, 0);
        Assert.AreEqual(30, preview.Changes.Count + preview.OmittedChanges);
        Assert.LessOrEqual(JsonSerializer.SerializeToUtf8Bytes(preview.Changes, PreviewResult.JsonOptions).Length, PreviewResult.MaxChangesBytes);
        Assert.AreEqual(30, preview.AffectedEnvironments.Count);
        Assert.IsNull(preview.ChangeId);
    }

    [Test]
    public async Task Preview_EncryptedTarget_Agent_Refused_Human_Allowed()
    {
        await Save(Header("e", "Enc", Section("e1", """{"P":"secret"}""", encrypted: true)));
        var request = Update("Enc", 1, In("""{"P":"other"}""", "e1"));

        AssertRefused(await Preview(request), ChangeRefusalCode.Encrypted, "'Enc' is encrypted");
        Assert.IsTrue((await Preview(request, CalculatorMode.Human)).CanApply);
    }

    /// <summary>Leaf (Billing and Shop, test) ← Enc (encrypted, Billing, test). Leaf has no other referencing header.</summary>
    private async Task SaveLeafReferencedByEncrypted()
    {
        await Save(Header("l", "Leaf", Section("l1", """{"A":1}""", new[] { App1, App2 }, new[] { Env1 })));
        await Save(Header("e", "Enc", Section("e1", """{"L":"$ref:Leaf#"}""", encrypted: true)));
    }

    [Test]
    public async Task Preview_Rename_EncryptedHeaderReferencesIt_Agent_Refused()
    {
        await SaveLeafReferencedByEncrypted();

        var preview = await Preview(ProposalRequest.Change(new ChangeInput("Leaf", null, "Leaf2", 1,
            new[] { In("""{"A":1}""", "l1", new[] { "Billing", "Shop" }) })));

        AssertRefused(preview, ChangeRefusalCode.NewProblem,
            "encrypted configuration 'Enc' references this configuration; a rename or a removed scope could break it, and agents cannot check encrypted content; use the admin UI");
        Assert.IsFalse(preview.Refusals.Any(r => r.Contains("$ref")), "no content in the refusal");
    }

    [Test]
    public async Task Preview_PairRemoved_EncryptedHeaderReferencesIt_Agent_Refused_Human_Allowed()
    {
        await SaveLeafReferencedByEncrypted();
        var request = Update("Leaf", 1, In("""{"A":1}""", "l1", new[] { "Billing" }));

        AssertRefused(await Preview(request), ChangeRefusalCode.NewProblem, "encrypted configuration 'Enc' references this configuration");
        var human = await Preview(request, CalculatorMode.Human);
        Assert.IsTrue(human.CanApply, string.Join(" | ", human.Refusals));
    }

    [Test]
    public async Task Preview_ValueOnly_EncryptedHeaderReferencesIt_Agent_Allowed()
    {
        await SaveLeafReferencedByEncrypted();

        var preview = await Preview(Update("Leaf", 1, In("""{"A":2}""", "l1", new[] { "Billing", "Shop" })));

        Assert.IsTrue(preview.CanApply, string.Join(" | ", preview.Refusals));
        Assert.IsTrue(preview.Changes.Any(c => c.Configuration == "Enc" && c.Encrypted));
    }

    [Test]
    public async Task Preview_PairRemoved_OnlyAnUnrelatedHeaderIsEncrypted_Agent_Allowed()
    {
        await Save(Header("l", "Leaf", Section("l1", """{"A":1}""", new[] { App1, App2 }, new[] { Env1 })));
        await Save(Header("e", "Enc", Section("e1", """{"P":"secret"}""", encrypted: true)));

        var preview = await Preview(Update("Leaf", 1, In("""{"A":1}""", "l1", new[] { "Billing" })));

        Assert.IsTrue(preview.CanApply, string.Join(" | ", preview.Refusals));
    }

    [Test]
    public async Task Preview_EncryptAllJson_Agent_Refused()
    {
        await _real.SaveSettings(new Settings { EncryptAllJson = true }, Ct);

        AssertRefused(await Preview(RaiseTimeout()), ChangeRefusalCode.EncryptAllJson, "EncryptAllJson");
    }

    #endregion

    #region apply

    [Test]
    public async Task Apply_Update_SavesConditionally_WithAuthorNoteAndAuditInTheTransaction_ClearsTheGraphCache()
    {
        _cache.Set(DependencyGraphService.CacheName, "graph");
        var changeId = await PreviewOk(RaiseTimeout(), note: "raise timeout");
        var before = DateTime.UtcNow.AddSeconds(-1);

        var result = await Apply(changeId);

        Assert.IsTrue(result.Succeeded, string.Join(" | ", result.Refusals));
        Assert.AreEqual(DatabaseId, result.Applied!.Id);
        Assert.AreEqual("Database", result.Applied.Name);
        Assert.AreEqual(2, result.Applied.Version);
        Assert.That(result.Applied.UpdatedUtc, Is.GreaterThanOrEqualTo(before).And.LessThanOrEqualTo(DateTime.UtcNow.AddSeconds(1)));

        var saved = await _real.GetConfiguration(DatabaseId, Ct, includeHistory: false);
        Assert.AreEqual("""{"Timeout":60}""", saved.Configurations.Single().Json);
        Assert.AreEqual("jdoe", saved.UpdatedBy);
        Assert.AreEqual("laptop-claude", saved.UpdatedByToken);
        Assert.AreEqual("raise timeout", saved.ChangeNote);
        Assert.IsTrue(saved.IsActive);

        await _data.Received(1).InsertConfiguration(Arg.Any<ConfigurationHeader>(), Arg.Any<CancellationToken>(),
            Arg.Is<SaveOptions>(o => o.Mode == SaveMode.ConditionalUpdate && o.ExpectedVersion == 1 && o.BeforeWrite != null && o.AfterWrite != null));
        var audit = (await AuditRows()).Single();
        Assert.AreEqual("Configuration", (string)audit.EntityType);
        Assert.AreEqual(DatabaseId, (string)audit.EntityId);
        Assert.AreEqual("Insert", (string)audit.Action);
        Assert.AreEqual("jdoe", (string)audit.Username);
        Assert.AreEqual("laptop-claude", (string)audit.TokenName);
        Assert.AreEqual("10.1.2.3", (string)audit.CallerIp);
        Assert.AreEqual("raise timeout", (string)audit.Content);
        Assert.IsFalse(_cache.TryGetValue(DependencyGraphService.CacheName, out _));
        Assert.AreEqual(0, _store.Count);
    }

    [Test]
    public async Task Apply_Create_SavesConditionalCreate_WithThePreviewIds()
    {
        var preview = await Preview(Create("Fresh", In("""{"A":1}"""), In("""{"B":1}""", envs: new[] { "test" }, apps: new[] { "Shop" })));
        Assert.IsTrue(preview.CanApply, string.Join(" | ", preview.Refusals));

        var result = await Apply(preview.ChangeId!);

        Assert.IsTrue(result.Succeeded, string.Join(" | ", result.Refusals));
        Assert.AreEqual("Fresh", result.Applied!.Name);
        Assert.AreEqual(1, result.Applied.Version);
        var saved = await _real.GetConfiguration(result.Applied.Id, Ct, includeHistory: false);
        Assert.IsTrue(saved.IsActive);
        Assert.IsFalse(saved.IsJsonEncrypted);
        Assert.AreEqual(2, saved.Configurations.Count);
        await _data.Received(1).InsertConfiguration(Arg.Any<ConfigurationHeader>(), Arg.Any<CancellationToken>(),
            Arg.Is<SaveOptions>(o => o.Mode == SaveMode.ConditionalCreate && o.ExpectedVersion == null));
    }

    [Test]
    public async Task Apply_AnotherWriterRightAfterTheCommit_ResultIsThisSave()
    {
        var changeId = await PreviewOk(RaiseTimeout());
        DateTime savedUpdateUtc = default;
        _data.InsertConfiguration(Arg.Any<ConfigurationHeader>(), Arg.Any<CancellationToken>(), Arg.Any<SaveOptions?>())
            .Returns(async ci =>
            {
                var header = ci.ArgAt<ConfigurationHeader>(0);
                var version = await _real.InsertConfiguration(header, ci.ArgAt<CancellationToken>(1), ci.ArgAt<SaveOptions?>(2));
                savedUpdateUtc = (await _real.GetConfiguration(header.Id, Ct, includeHistory: false)).UpdateUtc;
                // A concurrent edit commits before the apply builds its result.
                await Save(Header(DatabaseId, "Renamed", Section(D1, """{"Timeout":90}""", new[] { App1, App2 }, new[] { Env1 })), "bob");
                return version;
            });

        var result = await Apply(changeId);

        Assert.IsTrue(result.Succeeded, string.Join(" | ", result.Refusals));
        Assert.AreEqual(DatabaseId, result.Applied!.Id);
        Assert.AreEqual("Database", result.Applied.Name);
        Assert.AreEqual(2, result.Applied.Version);
        Assert.AreEqual(savedUpdateUtc, result.Applied.UpdatedUtc);
        Assert.AreEqual(3, (await _real.GetConfiguration(DatabaseId, Ct, includeHistory: false)).Version);
    }

    [Test]
    public async Task Apply_HeaderPermanentlyDeletedRightAfterTheCommit_StillSucceeds()
    {
        var changeId = await PreviewOk(RaiseTimeout());
        _data.InsertConfiguration(Arg.Any<ConfigurationHeader>(), Arg.Any<CancellationToken>(), Arg.Any<SaveOptions?>())
            .Returns(async ci =>
            {
                var header = ci.ArgAt<ConfigurationHeader>(0);
                var version = await _real.InsertConfiguration(header, ci.ArgAt<CancellationToken>(1), ci.ArgAt<SaveOptions?>(2));
                _real.DeleteConfiguration(header.Id, permanent: true);
                return version;
            });

        var result = await Apply(changeId);

        Assert.IsTrue(result.Succeeded, string.Join(" | ", result.Refusals));
        Assert.AreEqual(2, result.Applied!.Version);
        Assert.AreEqual("Database", result.Applied.Name);
    }

    [Test]
    public async Task Apply_UnknownId_NotFound()
    {
        AssertRefused(await Apply("0123456789abcdef0123456789abcdef"), ChangeRefusalCode.NotFound, "change not found or expired");
    }

    [Test]
    public async Task Apply_Twice_SecondNotFound()
    {
        var changeId = await PreviewOk(RaiseTimeout());

        Assert.IsTrue((await Apply(changeId)).Succeeded);
        AssertRefused(await Apply(changeId), ChangeRefusalCode.NotFound, "change not found");
    }

    [Test]
    public async Task Apply_AnotherOwner_NotFound_AndTheChangeIsConsumed()
    {
        var changeId = await PreviewOk(RaiseTimeout());

        AssertRefused(await Apply(changeId, owner: ChangeOwner.Token(Guid.NewGuid(), "gen1")), ChangeRefusalCode.NotFound, "change not found");
        AssertRefused(await Apply(changeId), ChangeRefusalCode.NotFound, "change not found");
    }

    [Test]
    public async Task Apply_ActorInAnotherMode_NotFound()
    {
        var changeId = await PreviewOk(RaiseTimeout());

        AssertRefused(await Apply(changeId, Human), ChangeRefusalCode.NotFound, "change not found");
    }

    [Test]
    public async Task Apply_Expired_NotFound()
    {
        var changeId = await PreviewOk(RaiseTimeout());
        _time.Advance(TimeSpan.FromMinutes(16));

        AssertRefused(await Apply(changeId), ChangeRefusalCode.NotFound, "change not found");
        Assert.AreEqual(1, await Version(DatabaseId));
    }

    [Test]
    public async Task Apply_VersionChangedSincePreview_VersionConflict_ConsumedOnFailure()
    {
        var changeId = await PreviewOk(RaiseTimeout());
        await Save(Header(DatabaseId, "Database", Section(D1, """{"Timeout":45}""", new[] { App1, App2 })), "bob");

        AssertRefused(await Apply(changeId), ChangeRefusalCode.VersionConflict, "changed by bob at");
        AssertRefused(await Apply(changeId), ChangeRefusalCode.NotFound, "change not found");
        await _data.DidNotReceiveWithAnyArgs().InsertConfiguration(default!, default, default);
    }

    [Test]
    public async Task Apply_TargetDeletedSincePreview_Refused()
    {
        var changeId = await PreviewOk(RaiseTimeout());
        _real.DeleteConfiguration(DatabaseId, permanent: false, "bob");

        AssertRefused(await Apply(changeId), ChangeRefusalCode.Invalid, "configuration not found");
    }

    [Test]
    public async Task Apply_ReferencingHeaderChangedSincePreview_Stale()
    {
        var changeId = await PreviewOk(RaiseTimeout());
        await Save(Header(BillingId, "Billing", Section(B1, """{"Db":"$ref:Database#","New":1}""", new[] { App1 }, new[] { Env1, Env2 })), "bob");

        AssertRefused(await Apply(changeId), ChangeRefusalCode.Stale, "the configurations changed since the preview; preview again");
        Assert.AreEqual(1, await Version(DatabaseId));
    }

    [Test]
    public async Task Apply_EnvironmentFlagFlippedSincePreview_Stale()
    {
        var changeId = await PreviewOk(RaiseTimeout());
        await _real.SetAgentsMayWrite(Env1, false, (_, _, _) => Task.CompletedTask, Ct);

        AssertRefused(await Apply(changeId), ChangeRefusalCode.Stale, "preview again");
    }

    [Test]
    public async Task Apply_EncryptAllJsonTurnedOnSincePreview_Refused()
    {
        var changeId = await PreviewOk(RaiseTimeout());
        await _real.SaveSettings(new Settings { EncryptAllJson = true }, Ct);

        var result = await Apply(changeId);

        Assert.IsFalse(result.Succeeded);
        Assert.IsTrue(result.Refusals.Any(r => r.Code is ChangeRefusalCode.EncryptAllJson or ChangeRefusalCode.Stale), string.Join(" | ", result.Refusals));
        Assert.AreEqual(1, await Version(DatabaseId));
    }

    [TestCase(ConfigurationSaveErrorKind.VersionConflict, ChangeRefusalCode.VersionConflict, "version conflict")]
    [TestCase(ConfigurationSaveErrorKind.NameTaken, ChangeRefusalCode.NameTaken, "'Database' already exists")]
    [TestCase(ConfigurationSaveErrorKind.SectionNotInHeader, ChangeRefusalCode.Invalid, "belongs to another configuration")]
    [TestCase(ConfigurationSaveErrorKind.HeaderNotFound, ChangeRefusalCode.Invalid, "configuration not found")]
    [TestCase(ConfigurationSaveErrorKind.StampChanged, ChangeRefusalCode.Stale, "preview again")]
    public async Task Apply_SaveRefused_Mapped(ConfigurationSaveErrorKind kind, ChangeRefusalCode code, string message)
    {
        var changeId = await PreviewOk(RaiseTimeout());
        _data.InsertConfiguration(Arg.Any<ConfigurationHeader>(), Arg.Any<CancellationToken>(), Arg.Any<SaveOptions?>())
            .Returns(Task.FromException<int>(new ConfigurationSaveException(kind)));

        AssertRefused(await Apply(changeId), code, message);
    }

    [Test]
    public async Task Apply_StampChangedUnderTheLock_RollsBack_NoHistoryNoAudit()
    {
        var changeId = await PreviewOk(RaiseTimeout());
        var historyBefore = await HistoryCount(DatabaseId);
        // A writer that committed between the recompute and the lock: Billing's version moves.
        _real.AfterLock = (connection, transaction) =>
            connection.ExecuteAsync("UPDATE [ConfigurationHeaders] SET [Version] = [Version] + 1 WHERE [Id] = @id", new { id = BillingId }, transaction);

        var result = await Apply(changeId);

        _real.AfterLock = null;
        AssertRefused(result, ChangeRefusalCode.Stale, "preview again");
        Assert.AreEqual(1, await Version(DatabaseId));
        Assert.AreEqual(historyBefore, await HistoryCount(DatabaseId), "no history row");
        CollectionAssert.IsEmpty(await AuditRows(), "no audit row");
        await _audit.DidNotReceiveWithAnyArgs().AuditLogInTransaction(default!, default!, default!, default!, default!, default, default, default!, default!);
    }

    [Test]
    public async Task Apply_AuditFails_RollsBackTheSave()
    {
        var changeId = await PreviewOk(RaiseTimeout());
        var historyBefore = await HistoryCount(DatabaseId);
        _audit.AuditLogInTransaction(default!, default!, default!, default!, default!, default, default, default!, default!)
            .ReturnsForAnyArgs(Task.FromException(new InvalidOperationException("audit table gone")));

        Assert.ThrowsAsync<InvalidOperationException>(() => Apply(changeId));

        var saved = await _real.GetConfiguration(DatabaseId, Ct, includeHistory: false);
        Assert.AreEqual(1, saved.Version);
        Assert.AreEqual("""{"Timeout":30}""", saved.Configurations.Single().Json);
        Assert.AreEqual(historyBefore, await HistoryCount(DatabaseId));
    }

    [Test]
    public async Task Apply_Human_SkipsTheEnvironmentLimit_NoTokenName()
    {
        var changeId = await PreviewOk(Update("Billing", 1, In("""{"Db":"$ref:Database#","X":1}""", B1, envs: new[] { "test", "prod" })), CalculatorMode.Human);

        var result = await Apply(changeId, Human);

        Assert.IsTrue(result.Succeeded, string.Join(" | ", result.Refusals));
        var audit = (await AuditRows()).Single();
        Assert.AreEqual("alice", (string)audit.Username);
        Assert.IsNull((string?)audit.TokenName);
    }

    [Test]
    public async Task Apply_Revert_WritesTheRevertAction()
    {
        var preview = await _sut.Preview(Owner, new ProposalRequest(ProposedChangeKind.Revert, null, DatabaseId, 42, 1), CalculatorMode.Agent,
            "Revert to 42 (2026-01-01 00:00:00Z)", Ct);
        Assert.IsTrue(preview.CanApply, string.Join(" | ", preview.Refusals));

        var result = await Apply(preview.ChangeId!);

        Assert.IsTrue(result.Succeeded, string.Join(" | ", result.Refusals));
        var audit = (await AuditRows()).Single();
        Assert.AreEqual("Revert", (string)audit.Action);
        Assert.AreEqual("Revert to 42 (2026-01-01 00:00:00Z)", (string)audit.Content);
    }

    #endregion
}
