using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using pote.Config.Admin.Api.Changes;
using pote.Config.DataProvider.Interfaces;
using pote.Config.DbModel;
using Environment = pote.Config.DbModel.Environment;

namespace pote.Config.UnitTests.Changes;

/// <summary>The in-memory selection rule (spec: Computing the affected set, step 6; task 07).</summary>
[TestFixture]
public class SnapshotDataProviderTests
{
    private static readonly DateTime T0 = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>A header as the save writes it: every section has the header's <c>CreatedUtc</c>.</summary>
    private static ConfigurationHeader Header(string id, string name, DateTime created, params Configuration[] sections) => new()
    {
        Id = id, Name = name, CreatedUtc = created, IsActive = true,
        Configurations = sections.Select(s => { s.HeaderId = id; s.CreatedUtc = created; return s; }).ToList()
    };

    /// <summary>A header as legacy data can hold it: the sections keep their own times.</summary>
    private static ConfigurationHeader LegacyHeader(string id, string name, DateTime created, params Configuration[] sections) => new()
    {
        Id = id, Name = name, CreatedUtc = created, IsActive = true,
        Configurations = sections.Select(s => { s.HeaderId = id; return s; }).ToList()
    };

    private static Configuration At(Configuration section, DateTime created)
    {
        section.CreatedUtc = created;
        return section;
    }

    private static Configuration Section(string id, string json, string[]? apps = null, string[]? envs = null, bool active = true, bool deleted = false, bool encrypted = false) => new()
    {
        Id = id, Json = json, IsActive = active, Deleted = deleted, IsJsonEncrypted = encrypted,
        Applications = (apps ?? new[] { "app1" }).ToList(),
        Environments = (envs ?? new[] { "env1" }).ToList()
    };

    private static ConfigurationSnapshot Snapshot(params ConfigurationHeader[] headers) => new(
        headers,
        new[] { new Application { Id = "app1", Name = "Billing" }, new Application { Id = "app2", Name = "Shop" } },
        new[] { new Environment { Id = "env1", Name = "test" }, new Environment { Id = "env2", Name = "prod" } },
        false,
        new DatabaseStamp(Array.Empty<HeaderVersion>(), Array.Empty<string>(), Array.Empty<EnvironmentFlag>(), false));

    private static Task<Configuration> Get(IDataProvider provider, string name, string app = "app1", string env = "env1") =>
        provider.GetConfiguration(name, app, env, CancellationToken.None);

    [Test]
    public async Task InactiveSection_Ignored()
    {
        var provider = new SnapshotDataProvider(Snapshot(Header("h1", "A", T0, Section("s1", "{}", active: false))), null, CalculatorMode.Human);

        Assert.AreEqual(string.Empty, (await Get(provider, "A")).Id);
    }

    [Test]
    public async Task SoftDeletedSection_Ignored_InSnapshotAndReplacement()
    {
        var snapshot = Snapshot(Header("h1", "A", T0, Section("s1", "{}", deleted: true)));
        Assert.IsEmpty(snapshot.Headers[0].Configurations);
        Assert.AreEqual(string.Empty, (await Get(new SnapshotDataProvider(snapshot, null, CalculatorMode.Human), "A")).Id);

        var replacement = Header("h1", "A", T0, Section("s2", "{}", deleted: true));
        Assert.AreEqual(string.Empty, (await Get(new SnapshotDataProvider(snapshot, replacement, CalculatorMode.Human), "A")).Id);
    }

    [Test]
    public async Task SoftDeletedHeader_NotInSnapshot()
    {
        var deleted = Header("h1", "A", T0, Section("s1", "{}"));
        deleted.Deleted = true;
        var provider = new SnapshotDataProvider(Snapshot(deleted), null, CalculatorMode.Human);

        Assert.AreEqual(string.Empty, (await Get(provider, "A")).Id);
    }

    [Test]
    public async Task SectionMissingTheApplicationOrEnvironment_Ignored()
    {
        var provider = new SnapshotDataProvider(Snapshot(
            Header("h1", "A", T0, Section("s1", "{}", apps: new[] { "app2" })),
            Header("h2", "B", T0, Section("s2", "{}", envs: new[] { "env2" }))), null, CalculatorMode.Human);

        Assert.AreEqual(string.Empty, (await Get(provider, "A")).Id);
        Assert.AreEqual(string.Empty, (await Get(provider, "B")).Id);
        Assert.AreEqual("s1", (await Get(provider, "A", app: "app2")).Id);
        Assert.AreEqual("s2", (await Get(provider, "B", env: "env2")).Id);
    }

    [Test]
    public async Task EmptyApplicationOrEnvironmentList_MatchesNothing()
    {
        var provider = new SnapshotDataProvider(Snapshot(
            Header("h1", "A", T0, Section("s1", "{}", apps: Array.Empty<string>())),
            Header("h2", "B", T0, Section("s2", "{}", envs: Array.Empty<string>()))), null, CalculatorMode.Human);

        Assert.AreEqual(string.Empty, (await Get(provider, "A")).Id);
        Assert.AreEqual(string.Empty, (await Get(provider, "B")).Id);
    }

    [Test]
    public async Task Name_IsCaseInsensitive()
    {
        var provider = new SnapshotDataProvider(Snapshot(Header("h1", "Database", T0, Section("s1", """{"a":1}"""))), null, CalculatorMode.Human);

        var result = await Get(provider, "dATAbase");

        Assert.AreEqual("s1", result.Id);
        Assert.AreEqual("h1", result.HeaderId);
        Assert.AreEqual("""{"a":1}""", result.Json);
    }

    [Test]
    public async Task InactiveHeader_StillResolves()
    {
        var header = Header("h1", "A", T0, Section("s1", "{}"));
        header.IsActive = false;
        var provider = new SnapshotDataProvider(Snapshot(header), null, CalculatorMode.Human);

        Assert.AreEqual("s1", (await Get(provider, "A")).Id);
    }

    [Test]
    public async Task OverlapInOneHeader_TieReported_FirstSectionIdWins()
    {
        var ties = new List<string>();
        var provider = new SnapshotDataProvider(Snapshot(Header("h1", "A", T0, Section("s2", "{}"), Section("s1", "{}"))), null, CalculatorMode.Human, ties.Add);
        var reversed = new SnapshotDataProvider(Snapshot(Header("h1", "A", T0, Section("s1", "{}"), Section("s2", "{}"))), null, CalculatorMode.Human, ties.Add);

        Assert.AreEqual("s1", (await Get(provider, "a")).Id);
        Assert.AreEqual("s1", (await Get(reversed, "a")).Id);
        CollectionAssert.AreEqual(new[] { "a", "a" }, ties);
    }

    [Test]
    public async Task Replacement_IsUsed_AndOldNameOfRenameResolvesToNothing()
    {
        var snapshot = Snapshot(Header("h1", "Old", T0, Section("s1", """{"v":1}""")));
        var renamed = Header("h1", "New", T0, Section("s1", """{"v":2}"""));
        var provider = new SnapshotDataProvider(snapshot, renamed, CalculatorMode.Human);

        Assert.AreEqual(string.Empty, (await Get(provider, "Old")).Id);
        Assert.AreEqual("""{"v":2}""", (await Get(provider, "New")).Json);
        Assert.AreEqual("""{"v":1}""", (await Get(new SnapshotDataProvider(snapshot, null, CalculatorMode.Human), "Old")).Json);
    }

    [Test]
    public async Task Replacement_WithNewId_IsAdded()
    {
        var snapshot = Snapshot(Header("h1", "A", T0, Section("s1", "{}")));
        var provider = new SnapshotDataProvider(snapshot, Header("h2", "B", T0, Section("s2", "{}")), CalculatorMode.Human);

        Assert.AreEqual("s1", (await Get(provider, "A")).Id);
        Assert.AreEqual("s2", (await Get(provider, "B")).Id);
    }

    [Test]
    public async Task TwoLiveHeadersWithTheSameName_NewerWins_NoTie()
    {
        var ties = new List<string>();
        var provider = new SnapshotDataProvider(Snapshot(
            Header("h1", "A", T0, Section("s1", "{}")),
            Header("h2", "a", T0.AddMinutes(1), Section("s2", "{}"))), null, CalculatorMode.Human, ties.Add);

        Assert.AreEqual("s2", (await Get(provider, "A")).Id);
        CollectionAssert.IsEmpty(ties);
    }

    [Test]
    public async Task TwoLiveHeadersWithTheSameName_EqualCreatedUtc_TieReported()
    {
        var ties = new List<string>();
        var provider = new SnapshotDataProvider(Snapshot(
            Header("h1", "A", T0, Section("sB", "{}")),
            Header("h2", "A", T0, Section("sA", "{}"))), null, CalculatorMode.Human, ties.Add);

        Assert.AreEqual("sA", (await Get(provider, "A")).Id);
        CollectionAssert.AreEqual(new[] { "A" }, ties);
    }

    [Test]
    public async Task LegacySections_NewestSectionTimeWins_LikeSql_NotTheHeaderTime()
    {
        // h1 is the newer header, but h2's section is newer: SQL orders by the section's CreatedUtc.
        var ties = new List<string>();
        var provider = new SnapshotDataProvider(Snapshot(
            LegacyHeader("h1", "A", T0.AddHours(1), At(Section("s1", "{}"), T0)),
            LegacyHeader("h2", "A", T0, At(Section("s2", "{}"), T0.AddMinutes(30)))), null, CalculatorMode.Human, ties.Add);

        var result = await Get(provider, "A");

        Assert.AreEqual("s2", result.Id);
        Assert.AreEqual(T0.AddMinutes(30), result.CreatedUtc);
        CollectionAssert.IsEmpty(ties);
    }

    [Test]
    public async Task LegacySections_InOneHeader_NewerSectionWins_NoTie()
    {
        var ties = new List<string>();
        var provider = new SnapshotDataProvider(Snapshot(
            LegacyHeader("h1", "A", T0, At(Section("s1", "{}"), T0.AddMinutes(2)), At(Section("s0", "{}"), T0.AddMinutes(1)))),
            null, CalculatorMode.Human, ties.Add);

        Assert.AreEqual("s1", (await Get(provider, "A")).Id);
        CollectionAssert.IsEmpty(ties);
    }

    [Test]
    public async Task LegacySections_EqualTopSectionTime_TieReported()
    {
        var ties = new List<string>();
        var provider = new SnapshotDataProvider(Snapshot(
            LegacyHeader("h1", "A", T0.AddHours(1), At(Section("sB", "{}"), T0)),
            LegacyHeader("h2", "A", T0, At(Section("sA", "{}"), T0))), null, CalculatorMode.Human, ties.Add);

        Assert.AreEqual("sA", (await Get(provider, "A")).Id);
        CollectionAssert.AreEqual(new[] { "A" }, ties);
    }

    [Test]
    public async Task Replacement_ModelsTheSave_SectionsGetTheHeaderTime()
    {
        // Before: the legacy h1 section (old time) loses to h2. The proposal for h1 is saved with h1's CreatedUtc on
        // every section, which is newer than h2's section: after the save SQL picks h1.
        var legacy = LegacyHeader("h1", "A", T0.AddHours(1), At(Section("s1", """{"v":1}"""), T0));
        var other = LegacyHeader("h2", "A", T0, At(Section("s2", """{"v":2}"""), T0.AddMinutes(30)));
        var snapshot = Snapshot(legacy, other);
        var proposed = LegacyHeader("h1", "A", T0.AddHours(1), At(Section("s1", """{"v":3}"""), T0));

        Assert.AreEqual("s2", (await Get(new SnapshotDataProvider(snapshot, null, CalculatorMode.Human), "A")).Id);
        var after = await Get(new SnapshotDataProvider(snapshot, proposed, CalculatorMode.Human), "A");
        Assert.AreEqual("s1", after.Id);
        Assert.AreEqual(T0.AddHours(1), after.CreatedUtc);
        Assert.AreEqual(T0, proposed.Configurations[0].CreatedUtc, "the caller's proposal is not changed");
    }

    [Test]
    public async Task AgentMode_KeepsEncryptedMarker_HumanMode_ClearsIt_JsonAsIs()
    {
        var sectionFlag = Header("h1", "Enc", T0, Section("s1", """{"pw":"x"}""", encrypted: true));
        var headerFlag = Header("h2", "Enc2", T0, Section("s2", """{"pw":"y"}"""));
        headerFlag.IsJsonEncrypted = true;
        var snapshot = Snapshot(sectionFlag, headerFlag);

        var agent = new SnapshotDataProvider(snapshot, null, CalculatorMode.Agent);
        var human = new SnapshotDataProvider(snapshot, null, CalculatorMode.Human);

        Assert.IsTrue((await Get(agent, "Enc")).IsJsonEncrypted);
        Assert.IsTrue((await Get(agent, "Enc2")).IsJsonEncrypted);
        var plain = await Get(human, "Enc");
        Assert.IsFalse(plain.IsJsonEncrypted);
        Assert.AreEqual("""{"pw":"x"}""", plain.Json);
        Assert.IsFalse((await Get(human, "Enc2")).IsJsonEncrypted);
    }

    [Test]
    public async Task ApplicationsAndEnvironments_FromSnapshot_SecretsAndKeysNotSupported()
    {
        var provider = new SnapshotDataProvider(Snapshot(), null, CalculatorMode.Human);

        CollectionAssert.AreEqual(new[] { "app1", "app2" }, (await provider.GetApplications(CancellationToken.None)).Select(a => a.Id));
        CollectionAssert.AreEqual(new[] { "env1", "env2" }, (await provider.GetEnvironments(CancellationToken.None)).Select(e => e.Id));
        Assert.AreEqual("app2", (await provider.GetApplication("shop", CancellationToken.None)).Id);
        Assert.AreEqual("env2", (await provider.GetEnvironment("PROD", CancellationToken.None)).Id);
        Assert.Throws<NotSupportedException>(() => provider.GetApiKeys(CancellationToken.None));
        Assert.Throws<NotSupportedException>(() => provider.GetSecretValue("s", "app1", "env1", CancellationToken.None));
    }
}
