using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using pote.Config.Admin.Api.Changes;
using pote.Config.DataProvider.Interfaces;
using pote.Config.DbModel;
using Environment = pote.Config.DbModel.Environment;

namespace pote.Config.UnitTests.Changes;

/// <summary>The input rules and the proposed header of <c>preview_change</c> (spec: Update semantics of preview_change; task 08 step 2).</summary>
[TestFixture]
public class ProposalBuilderTests
{
    private static readonly DateTime T0 = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Now = new(2026, 12, 9, 12, 0, 0, DateTimeKind.Utc);

    private readonly ProposalBuilder _sut = new();

    #region helpers

    private static ConfigurationHeader Header(string id, string name, params Configuration[] sections) => new()
    {
        Id = id, Name = name, CreatedUtc = T0, UpdateUtc = T0, IsActive = true, Version = 3,
        Configurations = sections.Select(s => { s.HeaderId = id; return s; }).ToList()
    };

    private static Configuration Section(string id, string json = "{}", bool active = true, bool deleted = false, bool encrypted = false) => new()
    {
        Id = id, Json = json, IsActive = active, Deleted = deleted, IsJsonEncrypted = encrypted, CreatedUtc = T0,
        Applications = new List<string> { "app1" }, Environments = new List<string> { "env1" }
    };

    private static ConfigurationSnapshot Snapshot(params ConfigurationHeader[] headers) => Snapshot(false, headers);

    private static ConfigurationSnapshot Snapshot(bool encryptAllJson, params ConfigurationHeader[] headers)
    {
        var apps = new[] { new Application { Id = "app1", Name = "Billing" }, new Application { Id = "app2", Name = "Shop" } };
        var envs = new[] { new Environment { Id = "env1", Name = "test", AgentsMayWrite = true }, new Environment { Id = "env2", Name = "prod" } };
        return new ConfigurationSnapshot(headers, apps, envs, encryptAllJson,
            new DatabaseStamp(headers.Select(h => new HeaderVersion(h.Id, h.Version)), apps.Select(a => a.Id),
                envs.Select(e => new EnvironmentFlag(e.Id, e.AgentsMayWrite)), encryptAllJson));
    }

    private static SectionInput In(string json = """{"a":1}""", string? id = null, bool active = true, string[]? apps = null, string[]? envs = null) =>
        new(id, active, apps ?? new[] { "Billing" }, envs ?? new[] { "test" }, json);

    private static ChangeInput Create(string? newName, params SectionInput[] sections) => new(null, null, newName, null, sections);

    private static ChangeInput Update(string name, int? version, params SectionInput[] sections) => new(name, null, null, version, sections);

    private RebuildResult Build(ChangeInput input, ConfigurationSnapshot snapshot, CalculatorMode mode = CalculatorMode.Agent, ProposalIds? ids = null) =>
        _sut.Build(input, snapshot, mode, ids, Now);

    private static string[] Messages(RebuildResult result) => result.Refusals.Select(r => r.Message).ToArray();

    private static void AssertRefused(RebuildResult result, ChangeRefusalCode code, string messagePart)
    {
        Assert.IsTrue(result.IsRefused, "should be refused");
        Assert.IsNull(result.Proposed);
        Assert.IsTrue(result.Refusals.Any(r => r.Code == code && r.Message.Contains(messagePart)),
            $"expected {code} '{messagePart}', got: {string.Join(" | ", result.Refusals)}");
    }

    #endregion

    #region create

    [Test]
    public void Create_BuildsNewHeader_ActiveUnencrypted_SectionsInOrder_IdsResolvedByNameOrId()
    {
        var result = Build(Create("  NewOne  ",
            In("""{"a":1}""", apps: new[] { "billing" }, envs: new[] { "TEST" }),
            In("""{"b":2}""", active: false, apps: new[] { "app2" }, envs: new[] { "env1", "prod" })), Snapshot());

        Assert.IsFalse(result.IsRefused, string.Join(" | ", Messages(result)));
        Assert.IsNull(result.Current);
        var p = result.Proposed!;
        Assert.AreEqual("NewOne", p.Name);
        Assert.IsTrue(p.IsActive);
        Assert.IsFalse(p.IsJsonEncrypted);
        Assert.IsFalse(p.Deleted);
        Assert.AreEqual(Now, p.CreatedUtc);
        Assert.IsTrue(Guid.TryParse(p.Id, out _));
        Assert.AreEqual(2, p.Configurations.Count);
        Assert.AreEqual("""{"a":1}""", p.Configurations[0].Json);
        CollectionAssert.AreEqual(new[] { "app1" }, p.Configurations[0].Applications);
        CollectionAssert.AreEqual(new[] { "env1" }, p.Configurations[0].Environments);
        Assert.IsTrue(p.Configurations[0].IsActive);
        Assert.IsFalse(p.Configurations[1].IsActive);
        CollectionAssert.AreEqual(new[] { "app2" }, p.Configurations[1].Applications);
        CollectionAssert.AreEqual(new[] { "env1", "env2" }, p.Configurations[1].Environments);
        Assert.IsTrue(p.Configurations.All(c => c.HeaderId == p.Id && !c.Deleted && !c.IsJsonEncrypted));
        Assert.AreNotEqual(p.Configurations[0].Id, p.Configurations[1].Id);
    }

    [Test]
    public void Create_WithIds_ReusesHeaderIdSectionIdsAndCreationTime()
    {
        var ids = new ProposalIds("hdr-x", new[] { "s-1", "s-2" }, T0);

        var result = Build(Create("NewOne", In(), In("""{"b":2}""")), Snapshot(), ids: ids);

        Assert.AreEqual("hdr-x", result.Proposed!.Id);
        Assert.AreEqual(T0, result.Proposed.CreatedUtc);
        CollectionAssert.AreEqual(new[] { "s-1", "s-2" }, result.Proposed.Configurations.Select(c => c.Id));
    }

    [Test]
    public void ProposalIds_From_TakesTheNewSectionIdsInListOrder()
    {
        var current = Header("h", "X", Section("s1"));
        var input = Update("X", 3, In(), In(id: "s1"), In());
        var proposed = Build(input, Snapshot(current)).Proposed!;

        var ids = ProposalIds.From(input, proposed);

        Assert.AreEqual("h", ids.HeaderId);
        Assert.AreEqual(T0, ids.CreatedUtc);
        CollectionAssert.AreEqual(new[] { proposed.Configurations[0].Id, proposed.Configurations[2].Id }, ids.NewSectionIds);
        var rebuilt = Build(input, Snapshot(current), ids: ids).Proposed!;
        CollectionAssert.AreEqual(proposed.Configurations.Select(c => c.Id), rebuilt.Configurations.Select(c => c.Id));
    }

    [Test]
    public void Create_NeedsNewName()
    {
        AssertRefused(Build(Create(null, In()), Snapshot()), ChangeRefusalCode.Invalid, "newName");
        AssertRefused(Build(Create("   ", In()), Snapshot()), ChangeRefusalCode.Invalid, "newName");
    }

    [Test]
    public void Create_TakesNoExpectedVersion()
    {
        AssertRefused(Build(new ChangeInput(null, null, "N", 1, new[] { In() }), Snapshot()), ChangeRefusalCode.Invalid, "expectedVersion");
    }

    [Test]
    public void Create_TakesNoSectionIds()
    {
        AssertRefused(Build(Create("N", In(id: "s1")), Snapshot()), ChangeRefusalCode.Invalid, "section id");
    }

    [Test]
    public void Create_NameUsedByLiveHeader_CaseInsensitive_Refused()
    {
        var existing = Header("h", "Database", Section("s1"));

        AssertRefused(Build(Create(" database ", In()), Snapshot(existing)), ChangeRefusalCode.NameTaken, "'database' already exists");
    }

    [Test]
    public void Create_Name200Characters_Allowed_201Refused()
    {
        Assert.IsFalse(Build(Create(new string('n', 200), In()), Snapshot()).IsRefused);
        AssertRefused(Build(Create(new string('n', 201), In()), Snapshot()), ChangeRefusalCode.Invalid, "at most 200 characters");
    }

    [TestCase("A#B")]
    [TestCase("A\"B")]
    [TestCase("A\tB")]
    [TestCase("A\u0001B")]
    public void Create_NameWithHashQuoteOrControlCharacter_Refused(string name)
    {
        AssertRefused(Build(Create(name, In()), Snapshot()), ChangeRefusalCode.Invalid, "newName must not contain");
    }

    [Test]
    public void Rename_InvalidName_Refused()
    {
        var current = Header("h", "Db", Section("s1"));

        AssertRefused(Build(new ChangeInput("Db", null, "Db#2", 3, new[] { In(id: "s1") }), Snapshot(current)), ChangeRefusalCode.Invalid,
            "newName must not contain");
        AssertRefused(Build(new ChangeInput("Db", null, new string('x', 201), 3, new[] { In(id: "s1") }), Snapshot(current)),
            ChangeRefusalCode.Invalid, "at most 200 characters");
    }

    #endregion

    #region ambiguous application and environment names

    private static ConfigurationSnapshot SnapshotWithSharedNames(params ConfigurationHeader[] headers)
    {
        var apps = new[] { new Application { Id = "app1", Name = "Billing" }, new Application { Id = "app3", Name = "BILLING" } };
        var envs = new[] { new Environment { Id = "env1", Name = "test", AgentsMayWrite = true }, new Environment { Id = "env3", Name = "Test" } };
        return new ConfigurationSnapshot(headers, apps, envs, false,
            new DatabaseStamp(headers.Select(h => new HeaderVersion(h.Id, h.Version)), apps.Select(a => a.Id),
                envs.Select(e => new EnvironmentFlag(e.Id, e.AgentsMayWrite)), false));
    }

    [Test]
    public void AmbiguousApplicationOrEnvironmentName_RefusedWithIds()
    {
        var apps = Build(Create("N", In(apps: new[] { "billing" }, envs: new[] { "env1" })), SnapshotWithSharedNames());
        AssertRefused(apps, ChangeRefusalCode.Invalid, "app1, app3");
        StringAssert.Contains("id", Messages(apps).Single());

        var envs = Build(Create("N", In(apps: new[] { "app1" }, envs: new[] { "TEST" })), SnapshotWithSharedNames());
        AssertRefused(envs, ChangeRefusalCode.Invalid, "env1, env3");
    }

    [Test]
    public void AmbiguousName_ById_Allowed()
    {
        var result = Build(Create("N", In(apps: new[] { "APP3" }, envs: new[] { "env3" })), SnapshotWithSharedNames());

        Assert.IsFalse(result.IsRefused, string.Join(" | ", Messages(result)));
        CollectionAssert.AreEqual(new[] { "app3" }, result.Proposed!.Configurations[0].Applications);
        CollectionAssert.AreEqual(new[] { "env3" }, result.Proposed.Configurations[0].Environments);
    }

    #endregion

    #region sections

    [Test]
    public void NoSections_Refused()
    {
        AssertRefused(Build(Create("N"), Snapshot()), ChangeRefusalCode.Invalid, "at least one section");
    }

    [Test]
    public void Json_NotValid_Refused()
    {
        AssertRefused(Build(Create("N", In("{not json")), Snapshot()), ChangeRefusalCode.Invalid, "section 1: json is not valid JSON");
    }

    [Test]
    public void Json_NotAnObject_Refused()
    {
        AssertRefused(Build(Create("N", In("{}"), In("[1,2]")), Snapshot()), ChangeRefusalCode.Invalid, "section 2: json must be a JSON object");
        AssertRefused(Build(Create("N", In("\"text\"")), Snapshot()), ChangeRefusalCode.Invalid, "section 1: json must be a JSON object");
    }

    [Test]
    public void Section_NeedsApplicationAndEnvironment()
    {
        AssertRefused(Build(Create("N", In(apps: Array.Empty<string>())), Snapshot()), ChangeRefusalCode.Invalid, "section 1: needs at least one application");
        AssertRefused(Build(Create("N", In(envs: Array.Empty<string>())), Snapshot()), ChangeRefusalCode.Invalid, "section 1: needs at least one environment");
    }

    [Test]
    public void UnknownApplicationOrEnvironment_Refused()
    {
        AssertRefused(Build(Create("N", In(apps: new[] { "Nope" })), Snapshot()), ChangeRefusalCode.Invalid, "unknown application 'Nope'");
        AssertRefused(Build(Create("N", In(envs: new[] { "staging" })), Snapshot()), ChangeRefusalCode.Invalid, "unknown environment 'staging'");
    }

    [Test]
    public void AllRefusalsAreReported()
    {
        var result = Build(Create(null, In("[]", apps: new[] { "Nope" })), Snapshot());

        Assert.GreaterOrEqual(result.Refusals.Count, 3, string.Join(" | ", Messages(result)));
    }

    #endregion

    #region update

    [Test]
    public void Update_NeedsExpectedVersion()
    {
        var current = Header("h", "X", Section("s1"));

        AssertRefused(Build(Update("X", null, In(id: "s1")), Snapshot(current)), ChangeRefusalCode.Invalid, "expectedVersion");
    }

    [Test]
    public void Update_UnknownTarget_Refused()
    {
        AssertRefused(Build(Update("Missing", 1, In()), Snapshot()), ChangeRefusalCode.Invalid, "configuration not found");
        AssertRefused(Build(new ChangeInput(null, "nope", null, 1, new[] { In() }), Snapshot()), ChangeRefusalCode.Invalid, "configuration not found");
    }

    [Test]
    public void Update_AmbiguousName_RefusedWithIds()
    {
        var a = Header("h1", "Dup", Section("s1"));
        var b = Header("h2", "dup", Section("s2"));

        AssertRefused(Build(Update("DUP", 3, In()), Snapshot(a, b)), ChangeRefusalCode.Invalid, "h1, h2");
    }

    [Test]
    public void Update_ById_NameMustMatch()
    {
        var current = Header("h", "X", Section("s1"));

        Assert.IsFalse(Build(new ChangeInput(null, "H", null, 3, new[] { In(id: "s1") }), Snapshot(current)).IsRefused);
        AssertRefused(Build(new ChangeInput("Y", "h", null, 3, new[] { In(id: "s1") }), Snapshot(current)), ChangeRefusalCode.Invalid, "different configurations");
    }

    [Test]
    public void Update_KeepsHeaderFlagsAndCreationTime_ReplacesSections_SoftDeletesTheRest_LeavesDeletedAlone()
    {
        var current = Header("h", "X",
            Section("s1", """{"old":1}"""),
            Section("s2", """{"keep":2}""", active: false),
            Section("s3", """{"gone":3}""", deleted: true));
        current.IsActive = false;

        var result = Build(Update("x", 3, In("""{"new":1}""", id: "S1", active: false), In("""{"added":1}""")), Snapshot(current));

        Assert.IsFalse(result.IsRefused, string.Join(" | ", Messages(result)));
        Assert.AreEqual("h", result.Current!.Id);
        var p = result.Proposed!;
        Assert.AreEqual("h", p.Id);
        Assert.AreEqual("X", p.Name, "no rename keeps the stored name");
        Assert.IsFalse(p.IsActive, "header active flag kept");
        Assert.AreEqual(T0, p.CreatedUtc);
        Assert.AreEqual(3, p.Configurations.Count, "s1, new, s2 (deleted); s3 untouched");
        Assert.AreEqual("s1", p.Configurations[0].Id, "id as stored");
        Assert.AreEqual("""{"new":1}""", p.Configurations[0].Json);
        Assert.IsFalse(p.Configurations[0].IsActive);
        Assert.AreEqual("""{"added":1}""", p.Configurations[1].Json);
        Assert.AreEqual("s2", p.Configurations[2].Id);
        Assert.IsTrue(p.Configurations[2].Deleted);
        Assert.AreEqual("""{"keep":2}""", p.Configurations[2].Json);
        Assert.IsFalse(p.Configurations.Any(c => c.Id == "s3"));
        Assert.IsFalse(current.Configurations[1].Deleted, "the snapshot's section objects are not changed");
    }

    [Test]
    public void Update_SectionIdListedTwice_Refused()
    {
        var current = Header("h", "X", Section("s1"));

        AssertRefused(Build(Update("X", 3, In(id: "s1"), In(id: "S1")), Snapshot(current)), ChangeRefusalCode.Invalid, "listed twice");
    }

    [Test]
    public void Update_SectionOfAnotherHeader_Refused()
    {
        var current = Header("h", "X", Section("s1"));
        var other = Header("o", "Other", Section("o1"));

        AssertRefused(Build(Update("X", 3, In(id: "o1")), Snapshot(current, other)), ChangeRefusalCode.Invalid, "'o1' is not a section of this configuration");
    }

    [Test]
    public void Update_SoftDeletedSectionId_Refused()
    {
        var current = Header("h", "X", Section("s1"), Section("s9", deleted: true));

        AssertRefused(Build(Update("X", 3, In(id: "s9")), Snapshot(current)), ChangeRefusalCode.Invalid, "'s9' is not a section of this configuration");
    }

    [Test]
    public void Rename_Trimmed_NameUsedByAnotherLiveHeader_Refused_OwnNameInOtherCaseAllowed()
    {
        var current = Header("h", "X", Section("s1"));
        var other = Header("o", "Other", Section("o1"));

        AssertRefused(Build(new ChangeInput("X", null, "OTHER", 3, new[] { In(id: "s1") }), Snapshot(current, other)), ChangeRefusalCode.NameTaken, "OTHER");
        var ok = Build(new ChangeInput("X", null, " x ", 3, new[] { In(id: "s1") }), Snapshot(current, other));
        Assert.IsFalse(ok.IsRefused);
        Assert.AreEqual("x", ok.Proposed!.Name);
        AssertRefused(Build(new ChangeInput("X", null, "  ", 3, new[] { In(id: "s1") }), Snapshot(current)), ChangeRefusalCode.Invalid, "newName");
    }

    [Test]
    public void Update_NameSharedWithAnotherLiveHeader_NotRenamed_Allowed()
    {
        // Header names are not unique in existing data; only a create or a rename needs a free name.
        var current = Header("h", "X", Section("s1"));
        var other = Header("o", "x", Section("o1"));

        Assert.IsFalse(Build(new ChangeInput(null, "h", null, 3, new[] { In(id: "s1") }), Snapshot(current, other)).IsRefused);
        var sameName = Build(new ChangeInput(null, "h", " X ", 3, new[] { In(id: "s1") }), Snapshot(current, other));
        Assert.IsFalse(sameName.IsRefused, string.Join(" | ", sameName.Refusals));
    }

    [Test]
    public void Rebuild_TargetDeletedSincePreview_Refused()
    {
        var ids = new ProposalIds("h", Array.Empty<string>(), T0);

        AssertRefused(Build(Update("X", 3, In(id: "s1")), Snapshot(), ids: ids), ChangeRefusalCode.Invalid, "configuration not found");
    }

    [Test]
    public void Rebuild_UsesTheHeaderIdNotTheName()
    {
        // Renamed by someone else since the preview: the id still finds it (the fingerprint catches the rename).
        var current = Header("h", "Renamed", Section("s1"));
        var ids = new ProposalIds("h", Array.Empty<string>(), T0);

        var result = Build(Update("X", 3, In(id: "s1")), Snapshot(current), ids: ids);

        Assert.IsFalse(result.IsRefused, string.Join(" | ", Messages(result)));
        Assert.AreEqual("Renamed", result.Proposed!.Name);
    }

    #endregion

    #region encryption

    [Test]
    public void Agent_EncryptedTarget_HeaderFlag_Refused()
    {
        var current = Header("h", "X", Section("s1"));
        current.IsJsonEncrypted = true;

        AssertRefused(Build(Update("X", 3, In(id: "s1")), Snapshot(current)), ChangeRefusalCode.Encrypted, "'X' is encrypted");
    }

    [Test]
    public void Agent_EncryptedTarget_SectionFlag_Refused_DeletedSectionFlagIgnored()
    {
        var encrypted = Header("h", "X", Section("s1"), Section("s2", encrypted: true));
        var deletedEncrypted = Header("d", "D", Section("d1"), Section("d2", encrypted: true, deleted: true));

        AssertRefused(Build(Update("X", 3, In(id: "s1")), Snapshot(encrypted)), ChangeRefusalCode.Encrypted, "encrypted");
        Assert.IsFalse(Build(Update("D", 3, In(id: "d1")), Snapshot(deletedEncrypted)).IsRefused);
    }

    [Test]
    public void Agent_EncryptAllJson_Refused_ForCreateAndUpdate()
    {
        var current = Header("h", "X", Section("s1"));

        AssertRefused(Build(Create("N", In()), Snapshot(true)), ChangeRefusalCode.EncryptAllJson, "EncryptAllJson");
        AssertRefused(Build(Update("X", 3, In(id: "s1")), Snapshot(true, current)), ChangeRefusalCode.EncryptAllJson, "EncryptAllJson");
    }

    [Test]
    public void Human_EncryptedTarget_KeepsFlags()
    {
        var current = Header("h", "X", Section("s1", encrypted: true));
        current.IsJsonEncrypted = true;

        var result = Build(Update("X", 3, In(id: "s1"), In()), Snapshot(true, current), CalculatorMode.Human);

        Assert.IsFalse(result.IsRefused, string.Join(" | ", Messages(result)));
        Assert.IsTrue(result.Proposed!.IsJsonEncrypted);
        Assert.IsTrue(result.Proposed.Configurations[0].IsJsonEncrypted, "existing section keeps its flag");
        Assert.IsFalse(result.Proposed.Configurations[1].IsJsonEncrypted, "the proposal never sets a flag itself");
    }

    #endregion
}
