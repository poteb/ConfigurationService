using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using pote.Config.Admin.Api.Changes;
using pote.Config.DataProvider.Interfaces;
using pote.Config.DbModel;
using Environment = pote.Config.DbModel.Environment;

namespace pote.Config.UnitTests.Changes;

/// <summary>The proposed header of a Revert (spec: Revert, Encrypted headers → Writes; task 09 step 1).</summary>
[TestFixture]
public class RevertBuilderTests
{
    private static readonly DateTime T0 = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Replaced = new(2026, 3, 4, 5, 6, 7, DateTimeKind.Unspecified);

    private readonly RevertBuilder _sut = new();

    #region helpers

    private static ConfigurationHeader Header(string id, string name, params Configuration[] sections) => new()
    {
        Id = id, Name = name, CreatedUtc = T0, UpdateUtc = T0, IsActive = true, Version = 3,
        Configurations = sections.Select(s => { s.HeaderId = id; return s; }).ToList()
    };

    private static Configuration Section(string id, string json = "{}", bool active = true, bool deleted = false, bool encrypted = false,
        string[]? apps = null, string[]? envs = null) => new()
    {
        Id = id, Json = json, IsActive = active, Deleted = deleted, IsJsonEncrypted = encrypted, CreatedUtc = T0,
        Applications = (apps ?? new[] { "app1" }).ToList(), Environments = (envs ?? new[] { "env1" }).ToList()
    };

    private static HeaderHistoryEntry Entry(int id, ConfigurationHeader state) => new() { Id = id, CreatedUtc = Replaced, Header = state };

    private static ConfigurationSnapshot Snapshot(params ConfigurationHeader[] headers) => Snapshot(false, headers);

    private static ConfigurationSnapshot Snapshot(bool encryptAllJson, params ConfigurationHeader[] headers)
    {
        var apps = new[] { new Application { Id = "app1", Name = "Billing" }, new Application { Id = "app2", Name = "Shop" } };
        var envs = new[] { new Environment { Id = "env1", Name = "test", AgentsMayWrite = true }, new Environment { Id = "env2", Name = "prod" } };
        return new ConfigurationSnapshot(headers, apps, envs, encryptAllJson,
            new DatabaseStamp(headers.Select(h => new HeaderVersion(h.Id, h.Version)), apps.Select(a => a.Id),
                envs.Select(e => new EnvironmentFlag(e.Id, e.AgentsMayWrite)), encryptAllJson));
    }

    private static void AssertRefused(RebuildResult result, ChangeRefusalCode code, string messagePart)
    {
        Assert.IsTrue(result.IsRefused, "should be refused");
        Assert.IsNull(result.Proposed);
        Assert.IsTrue(result.Refusals.Any(r => r.Code == code && r.Message.Contains(messagePart)),
            $"expected {code} '{messagePart}', got: {string.Join(" | ", result.Refusals)}");
    }

    private static ConfigurationHeader Ok(RebuildResult result)
    {
        Assert.IsFalse(result.IsRefused, string.Join(" | ", result.Refusals));
        return result.Proposed!;
    }

    #endregion

    #region entry and header

    [Test]
    public void EntryNull_Refused()
    {
        var snapshot = Snapshot(Header("h", "Db", Section("s1")));

        AssertRefused(_sut.Build(snapshot, "h", null, CalculatorMode.Agent), ChangeRefusalCode.NotFound, "history entry not found for this configuration");
    }

    [Test]
    public void EntryOfAnotherHeader_Refused()
    {
        var snapshot = Snapshot(Header("h", "Db", Section("s1")), Header("o", "Other", Section("o1")));

        var result = _sut.Build(snapshot, "h", Entry(7, Header("o", "Other", Section("o1"))), CalculatorMode.Human);

        AssertRefused(result, ChangeRefusalCode.NotFound, "history entry not found for this configuration");
    }

    [Test]
    public void HeaderNotLive_Refused()
    {
        var snapshot = Snapshot(Header("o", "Other", Section("o1")));

        AssertRefused(_sut.Build(snapshot, "h", Entry(7, Header("h", "Db", Section("s1"))), CalculatorMode.Agent),
            ChangeRefusalCode.NotFound, ChangeRefusal.ConfigurationNotFoundMessage);
    }

    [Test]
    public void ChangeNote_HistoryIdAndSavedTimeOfTheState()
    {
        var state = Header("h", "Db");
        state.UpdatedBy = "alice";
        state.UpdateUtc = new DateTime(2026, 3, 1, 2, 3, 4, DateTimeKind.Unspecified);

        Assert.AreEqual("Revert to 7 (2026-03-01 02:03:04Z)", RevertBuilder.ChangeNote(Entry(7, state)));
    }

    [Test]
    public void ChangeNote_StateWithoutAuthor_BeforeTheReplacedTime()
    {
        // Saved before saves recorded the author: UpdateUtc is what the client sent, not the save time.
        Assert.AreEqual("Revert to 7 (before 2026-03-04 05:06:07Z)", RevertBuilder.ChangeNote(Entry(7, Header("h", "Db"))));
    }

    #endregion

    #region encryption

    [TestCase(true, false, false)]
    [TestCase(false, true, false)]
    [TestCase(false, false, true)]
    public void Agent_EncryptedCurrent_Refused(bool headerFlag, bool sectionFlag, bool onlyDeletedSectionFlag)
    {
        var current = Header("h", "Db", Section("s1", encrypted: sectionFlag), Section("s0", deleted: true, encrypted: onlyDeletedSectionFlag));
        current.IsJsonEncrypted = headerFlag;
        var entry = Entry(7, Header("h", "Db", Section("s1", """{"a":1}""")));

        var result = _sut.Build(Snapshot(current), "h", entry, CalculatorMode.Agent);

        if (onlyDeletedSectionFlag)
            Ok(result); // a soft-deleted section does not count
        else
            AssertRefused(result, ChangeRefusalCode.Encrypted, "'Db' is encrypted");
    }

    [TestCase(true, false)]
    [TestCase(false, true)]
    public void Agent_EncryptedEntry_Refused(bool headerFlag, bool sectionFlag)
    {
        var state = Header("h", "Db", Section("s1", """{"a":1}""", encrypted: sectionFlag));
        state.IsJsonEncrypted = headerFlag;

        var result = _sut.Build(Snapshot(Header("h", "Db", Section("s1"))), "h", Entry(7, state), CalculatorMode.Agent);

        AssertRefused(result, ChangeRefusalCode.Encrypted, "history entry 7");
    }

    [Test]
    public void Agent_EncryptedEntry_OnlyADeletedSection_Allowed()
    {
        var state = Header("h", "Db", Section("s1", """{"a":1}"""), Section("s0", deleted: true, encrypted: true));

        var proposed = Ok(_sut.Build(Snapshot(Header("h", "Db", Section("s1"))), "h", Entry(7, state), CalculatorMode.Agent));

        Assert.IsFalse(proposed.IsJsonEncrypted);
        Assert.IsTrue(proposed.Configurations.All(c => !c.IsJsonEncrypted));
    }

    [Test]
    public void Agent_EncryptAllJson_Refused()
    {
        var result = _sut.Build(Snapshot(true, Header("h", "Db", Section("s1"))), "h", Entry(7, Header("h", "Db", Section("s1", """{"a":1}"""))),
            CalculatorMode.Agent);

        AssertRefused(result, ChangeRefusalCode.EncryptAllJson, "EncryptAllJson");
    }

    [Test]
    public void Human_EncryptedCurrentAndEntry_EncryptAllJson_Allowed_HeaderFlagEncryptsEverySection()
    {
        var current = Header("h", "Db", Section("s1", encrypted: true));
        current.IsJsonEncrypted = true;
        var state = Header("h", "Db", Section("s1", """{"p":"old"}""", encrypted: true), Section("s2", """{"q":1}"""));
        state.IsJsonEncrypted = true;

        var proposed = Ok(_sut.Build(Snapshot(true, current), "h", Entry(7, state), CalculatorMode.Human));

        Assert.IsTrue(proposed.IsJsonEncrypted);
        Assert.IsTrue(proposed.Configurations.Single(c => c.Id == "s1").IsJsonEncrypted);
        Assert.IsTrue(proposed.Configurations.Single(c => c.Id == "s2").IsJsonEncrypted, "the resulting header flag encrypts every section");
        Assert.AreEqual("""{"p":"old"}""", proposed.Configurations.Single(c => c.Id == "s1").Json);
    }

    [Test]
    public void Human_UnencryptedEntry_OfAnEncryptedHeader_KeepsItEncrypted()
    {
        var current = Header("h", "Db", Section("s1", encrypted: true));
        current.IsJsonEncrypted = true;

        var proposed = Ok(_sut.Build(Snapshot(current), "h", Entry(7, Header("h", "Db", Section("s1", """{"a":1}"""))), CalculatorMode.Human));

        Assert.IsTrue(proposed.IsJsonEncrypted, "a revert never lowers encryption");
        Assert.IsTrue(proposed.Configurations.Single().IsJsonEncrypted);
    }

    [Test]
    public void Human_SectionFlags_EntryFlagOrCurrentFlagOfTheSameSection()
    {
        // Current: header unencrypted, s1 encrypted, s2 plain. Entry: s1 plain, s2 plain, s3 encrypted, s4 plain.
        var current = Header("h", "Db", Section("s1", encrypted: true), Section("s2"));
        var state = Header("h", "Db", Section("s1", """{"a":1}"""), Section("s2", """{"b":1}"""),
            Section("s3", """{"c":1}""", encrypted: true), Section("s4", """{"d":1}"""));

        var proposed = Ok(_sut.Build(Snapshot(current), "h", Entry(7, state), CalculatorMode.Human));

        Assert.IsFalse(proposed.IsJsonEncrypted);
        Assert.IsTrue(proposed.Configurations.Single(c => c.Id == "s1").IsJsonEncrypted, "current section flag kept");
        Assert.IsFalse(proposed.Configurations.Single(c => c.Id == "s2").IsJsonEncrypted);
        Assert.IsTrue(proposed.Configurations.Single(c => c.Id == "s3").IsJsonEncrypted, "entry section flag kept");
        Assert.IsFalse(proposed.Configurations.Single(c => c.Id == "s4").IsJsonEncrypted);
    }

    [Test]
    public void Human_EncryptedHeaderFlagOnlyInTheEntry_EncryptsTheResult()
    {
        var state = Header("h", "Db", Section("s1", """{"a":1}"""));
        state.IsJsonEncrypted = true;

        var proposed = Ok(_sut.Build(Snapshot(Header("h", "Db", Section("s1"))), "h", Entry(7, state), CalculatorMode.Human));

        Assert.IsTrue(proposed.IsJsonEncrypted);
        Assert.IsTrue(proposed.Configurations.Single().IsJsonEncrypted);
    }

    #endregion

    #region content

    [Test]
    public void Proposal_EntryContent_CurrentHeaderFields_NewObjects()
    {
        var current = Header("h", "Db", Section("s1", """{"a":2}"""));
        current.IsActive = false;
        current.UpdatedBy = "bob";
        var state = Header("h", "Db", Section("s1", """{"a":1}""", active: false, apps: new[] { "app1", "app2" }, envs: new[] { "env1", "env2" }));
        state.IsActive = true;
        var snapshot = Snapshot(current);
        var live = snapshot.FindHeader("h")!;

        var result = _sut.Build(snapshot, "h", Entry(7, state), CalculatorMode.Agent);

        var proposed = Ok(result);
        Assert.AreSame(live, result.Current, "the current header is the snapshot's own object");
        Assert.AreNotSame(live, proposed);
        Assert.AreEqual("h", proposed.Id);
        Assert.AreEqual(3, proposed.Version);
        Assert.AreEqual(T0, proposed.CreatedUtc);
        Assert.IsFalse(proposed.IsActive, "header active flag stays as it is now");
        Assert.IsFalse(proposed.Deleted);
        var section = proposed.Configurations.Single();
        Assert.AreNotSame(state.Configurations[0], section);
        Assert.AreNotSame(live.Configurations[0], section);
        Assert.AreEqual("s1", section.Id);
        Assert.AreEqual("h", section.HeaderId);
        Assert.AreEqual("""{"a":1}""", section.Json);
        Assert.IsFalse(section.IsActive, "section active flag from the entry");
        Assert.IsFalse(section.Deleted);
        CollectionAssert.AreEqual(new[] { "app1", "app2" }, section.Applications);
        CollectionAssert.AreEqual(new[] { "env1", "env2" }, section.Environments);
    }

    [Test]
    public void SectionAddedSince_SoftDeleted()
    {
        var current = Header("h", "Db", Section("s1", """{"a":2}"""), Section("new", """{"n":1}"""));

        var proposed = Ok(_sut.Build(Snapshot(current), "h", Entry(7, Header("h", "Db", Section("s1", """{"a":1}"""))), CalculatorMode.Agent));

        Assert.AreEqual(2, proposed.Configurations.Count);
        Assert.IsFalse(proposed.Configurations.Single(c => c.Id == "s1").Deleted);
        var added = proposed.Configurations.Single(c => c.Id == "new");
        Assert.IsTrue(added.Deleted);
        Assert.AreEqual("""{"n":1}""", added.Json);
    }

    [Test]
    public void SectionDeletedSince_RestoredWithItsOldId_DeletedEntrySectionsLeftOut()
    {
        // Now: s1 live, s2 soft-deleted (not in the snapshot). Entry: s1 and s2 live, s3 already soft-deleted then.
        var current = Header("h", "Db", Section("s1", """{"a":2}"""), Section("s2", """{"b":2}""", deleted: true));
        var state = Header("h", "Db", Section("s1", """{"a":1}"""), Section("s2", """{"b":1}"""), Section("s3", """{"c":1}""", deleted: true));

        var proposed = Ok(_sut.Build(Snapshot(current), "h", Entry(7, state), CalculatorMode.Agent));

        CollectionAssert.AreEquivalent(new[] { "s1", "s2" }, proposed.Configurations.Select(c => c.Id));
        var restored = proposed.Configurations.Single(c => c.Id == "s2");
        Assert.IsFalse(restored.Deleted);
        Assert.AreEqual("""{"b":1}""", restored.Json);
    }

    [Test]
    public void SectionLiveNow_DeletedInTheEntry_SoftDeleted()
    {
        var current = Header("h", "Db", Section("s1", """{"a":2}"""), Section("s2", """{"b":2}"""));
        var state = Header("h", "Db", Section("s1", """{"a":1}"""), Section("s2", """{"b":1}""", deleted: true));

        var proposed = Ok(_sut.Build(Snapshot(current), "h", Entry(7, state), CalculatorMode.Agent));

        var s2 = proposed.Configurations.Single(c => c.Id == "s2");
        Assert.IsTrue(s2.Deleted);
        Assert.AreEqual("""{"b":2}""", s2.Json, "a soft-deleted section keeps its current content");
    }

    [Test]
    public void RenamedSince_NameRestored()
    {
        var proposed = Ok(_sut.Build(Snapshot(Header("h", "DbNew", Section("s1"))), "h", Entry(7, Header("h", "DbOld", Section("s1"))), CalculatorMode.Agent));

        Assert.AreEqual("DbOld", proposed.Name);
    }

    [Test]
    public void RestoredNameTakenByAnotherLiveHeader_Refused()
    {
        var snapshot = Snapshot(Header("h", "DbNew", Section("s1")), Header("o", "dbold", Section("o1")));

        AssertRefused(_sut.Build(snapshot, "h", Entry(7, Header("h", "DbOld", Section("s1"))), CalculatorMode.Human),
            ChangeRefusalCode.NameTaken, "'DbOld' already exists");
    }

    [TestCase(CalculatorMode.Agent)]
    [TestCase(CalculatorMode.Human)]
    public void NameNotChanged_SharedWithAnotherLiveHeader_Allowed(CalculatorMode mode)
    {
        // Header names are not unique in existing data; a revert that keeps the name is not a rename.
        var snapshot = Snapshot(Header("h", "Db", Section("s1")), Header("o", "db", Section("o1")));

        var proposed = Ok(_sut.Build(snapshot, "h", Entry(7, Header("h", "DB", Section("s1", """{"a":1}"""))), mode));

        Assert.AreEqual("DB", proposed.Name);
    }

    [Test]
    public void DeletedApplicationAndEnvironment_Dropped_SectionWithoutAny_Kept()
    {
        var state = Header("h", "Db",
            Section("s1", """{"a":1}""", apps: new[] { "gone-app", "APP1" }, envs: new[] { "env1", "gone-env" }),
            Section("s2", """{"b":1}""", apps: new[] { "gone-app" }, envs: new[] { "gone-env" }));

        var proposed = Ok(_sut.Build(Snapshot(Header("h", "Db", Section("s1"))), "h", Entry(7, state), CalculatorMode.Agent));

        var s1 = proposed.Configurations.Single(c => c.Id == "s1");
        CollectionAssert.AreEqual(new[] { "app1" }, s1.Applications);
        CollectionAssert.AreEqual(new[] { "env1" }, s1.Environments);
        var s2 = proposed.Configurations.Single(c => c.Id == "s2");
        Assert.IsFalse(s2.Deleted);
        Assert.IsEmpty(s2.Applications);
        Assert.IsEmpty(s2.Environments);
    }

    [Test]
    public void SectionWithoutApplicationsOrEnvironments_AndNonObjectJson_NotInputRules()
    {
        var state = Header("h", "Db", Section("s1", "[1,2]", apps: Array.Empty<string>(), envs: Array.Empty<string>()));

        var proposed = Ok(_sut.Build(Snapshot(Header("h", "Db", Section("s1"))), "h", Entry(7, state), CalculatorMode.Agent));

        Assert.AreEqual("[1,2]", proposed.Configurations.Single().Json);
    }

    #endregion
}
