using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NSubstitute;
using NUnit.Framework;
using pote.Config.Admin.Api.Changes;
using pote.Config.DataProvider.Interfaces;
using pote.Config.DbModel;
using Environment = pote.Config.DbModel.Environment;

namespace pote.Config.UnitTests.Changes;

/// <summary>The affected-set computation (spec: Computing the affected set, New-problem rule, Encrypted headers; task 07).</summary>
[TestFixture]
public class AffectedSetCalculatorTests
{
    private const string Secret = "S3cr3t";
    private const string Overlap = "overlapping sections for Billing × test";
    private static readonly DateTime T0 = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly string[] Env1 = { "env1" };
    private static readonly string[] Env2 = { "env2" };
    private static readonly string[] Both = { "env1", "env2" };

    private readonly AffectedSetCalculator _sut = new();

    #region helpers

    private static ConfigurationHeader Header(string id, string name, params Configuration[] sections) => new()
    {
        Id = id, Name = name, CreatedUtc = T0, IsActive = true, Version = 1,
        Configurations = sections.Select(s => { s.HeaderId = id; s.CreatedUtc = T0; return s; }).ToList()
    };

    private static Configuration Section(string id, string json, string[]? envs = null, bool active = true, bool encrypted = false, bool deleted = false) => new()
    {
        Id = id, Json = json, IsActive = active, IsJsonEncrypted = encrypted, Deleted = deleted,
        Applications = new List<string> { "app1" },
        Environments = (envs ?? Env1).ToList()
    };

    /// <summary>The proposed state of <paramref name="current"/>: same id and creation time, new name and sections.</summary>
    private static ConfigurationHeader Proposal(ConfigurationHeader current, string? name, params Configuration[] sections) => new()
    {
        Id = current.Id, Name = name ?? current.Name, CreatedUtc = current.CreatedUtc, IsActive = current.IsActive, Version = current.Version,
        Configurations = sections.Select(s => { s.HeaderId = current.Id; return s; }).ToList()
    };

    private static ConfigurationSnapshot Snapshot(params ConfigurationHeader[] headers) => Snapshot(0, headers);

    private static ConfigurationSnapshot Snapshot(int stampSalt, params ConfigurationHeader[] headers) => Snapshot(
        new[] { new Application { Id = "app1", Name = "Billing" }, new Application { Id = "app2", Name = "Shop" } },
        new[] { new Environment { Id = "env1", Name = "test", AgentsMayWrite = true }, new Environment { Id = "env2", Name = "prod" } },
        stampSalt, headers);

    private static ConfigurationSnapshot Snapshot(Application[] apps, Environment[] envs, int stampSalt, params ConfigurationHeader[] headers) => new(
        headers, apps, envs, false,
        new DatabaseStamp(headers.Select(h => new HeaderVersion(h.Id, h.Version + stampSalt)), apps.Select(a => a.Id),
            envs.Select(e => new EnvironmentFlag(e.Id, e.AgentsMayWrite)), false));

    private Task<AffectedSetResult> Run(ConfigurationSnapshot snapshot, ConfigurationHeader? current, ConfigurationHeader proposed, CalculatorMode mode = CalculatorMode.Agent) =>
        _sut.Calculate(snapshot, current, proposed, mode, CancellationToken.None);

    private static AffectedPair Pair(AffectedSetResult result, string headerId, string envId, string? name = null) =>
        result.Pairs.Single(p => p.HeaderId == headerId && p.EnvironmentId == envId && p.ApplicationId == "app1" && (name == null || p.HeaderName == name));

    private static string Describe(JsonPathDiffEntry e) =>
        $"{e.Op} {e.Path} {e.Before?.ToString(Formatting.None) ?? "-"} {e.After?.ToString(Formatting.None) ?? "-"}";

    private static string[] Diff(AffectedPair pair) => pair.Diff.Select(Describe).ToArray();

    #endregion

    #region candidates and affected environments

    [Test]
    public async Task DirectAndTransitiveReferences_AreCandidates_AffectedOnlyWhereTheOutputChanged()
    {
        var db = Header("d", "Database", Section("d1", """{"Timeout":30}""", Env1), Section("d2", """{"Timeout":30}""", Env2));
        var billing = Header("b", "Billing", Section("b1", """{"Db":"$ref:database#"}""", Both));
        var top = Header("t", "Top", Section("t1", """{"B":"$ref:Billing#Db"}""", Env1));
        var unrelated = Header("u", "Unrelated", Section("u1", """{"X":1}""", Both));
        var proposed = Proposal(db, null, Section("d1", """{"Timeout":60}""", Env1), Section("d2", """{"Timeout":30}""", Env2));

        var result = await Run(Snapshot(db, billing, top, unrelated), db, proposed);

        CollectionAssert.AreEqual(new[] { "b", "d", "t" }, result.Candidates.Select(c => c.HeaderId));
        Assert.IsTrue(result.Candidates.Single(c => c.HeaderId == "d").IsChangedHeader);
        CollectionAssert.AreEqual(new[] { "env1" }, result.AffectedEnvironmentIds);
        Assert.AreEqual(new AffectedEnvironment("env1", "test", true), result.AffectedEnvironments.Single());
        CollectionAssert.AreEqual(new[] { "changed $.Timeout 30 60" }, Diff(Pair(result, "d", "env1")));
        CollectionAssert.AreEqual(new[] { "changed $.Db.Timeout 30 60" }, Diff(Pair(result, "b", "env1")));
        CollectionAssert.AreEqual(new[] { "changed $.B.Timeout 30 60" }, Diff(Pair(result, "t", "env1")));
        Assert.IsFalse(Pair(result, "d", "env2").Affected);
        Assert.IsFalse(Pair(result, "b", "env2").Affected);
        CollectionAssert.IsEmpty(Pair(result, "b", "env2").Diff);
        Assert.IsFalse(result.StoredOnly);
        Assert.IsFalse(result.HasNewProblems);
        Assert.AreEqual("Billing", Pair(result, "b", "env1").ApplicationName);
        Assert.AreEqual("test", Pair(result, "b", "env1").EnvironmentName);
    }

    [Test]
    public async Task UnchangedOutput_NotAffected_StoredOnly_TimestampRemoved()
    {
        var x = Header("x", "X", Section("x1", """{"a":1}""", Both));
        var proposed = Proposal(x, null, Section("x1", """{ "a" : 1 }""", Both));

        var result = await Run(Snapshot(x), x, proposed);

        Assert.IsFalse(result.Pairs.Any(p => p.Affected));
        CollectionAssert.IsEmpty(result.AffectedEnvironments);
        Assert.IsTrue(result.StoredOnly);
        var pair = Pair(result, "x", "env1");
        Assert.IsNull(pair.Before!.Property("generated_timestamp_utc"));
        Assert.IsTrue(JToken.DeepEquals(JObject.Parse("""{"a":1}"""), pair.Before));
    }

    [Test]
    public async Task IdenticalProposal_NotStoredOnly()
    {
        var x = Header("x", "X", Section("x1", """{"a":1}""", Both));

        var result = await Run(Snapshot(x), x, Proposal(x, null, Section("x1", """{"a":1}""", Both)));

        Assert.IsFalse(result.StoredOnly);
        CollectionAssert.IsEmpty(result.AffectedEnvironments);
    }

    [Test]
    public async Task CreateWithOnlyInactiveSections_StoredOnly()
    {
        var proposed = Header("n", "New", Section("n1", """{"a":1}""", Both, active: false));

        var result = await Run(Snapshot(), null, proposed);

        CollectionAssert.IsEmpty(result.Pairs);
        Assert.IsTrue(result.StoredOnly);
        Assert.IsNull(result.Candidates.Single().NameBefore);
    }

    #endregion

    #region rename and create

    [Test]
    public async Task Rename_ReferencedHeader_ReferencingHeaderGetsANewProblem()
    {
        var db = Header("d", "Database", Section("d1", """{"T":1}""", Env1));
        var billing = Header("b", "Billing", Section("b1", """{"Db":"$ref:Database#"}""", Env1));

        var result = await Run(Snapshot(db, billing), db, Proposal(db, "Db2", Section("d1", """{"T":1}""", Env1)));

        CollectionAssert.AreEqual(new[] { "Reference could not be resolved, $ref:Database#" }, Pair(result, "b", "env1").NewProblems);
        Assert.IsTrue(result.HasNewProblems);
        CollectionAssert.IsEmpty(Pair(result, "d", "env1", "Database").NewProblems);
        CollectionAssert.IsEmpty(Pair(result, "d", "env1", "Db2").NewProblems);
    }

    [Test]
    public async Task Rename_ThatBreaksAComputedReference_IsANewProblem()
    {
        // Billing names its target through Names#Target: the scan cannot tell it references Database.
        var db = Header("d", "Database", Section("d1", """{"T":1}""", Env1));
        var names = Header("n", "Names", Section("n1", """{"Target":"Database"}""", Env1));
        var billing = Header("b", "Billing", Section("b1", """{"Db":"$ref:($ref:Names#Target)#"}""", Env1));
        var unrelated = Header("u", "Unrelated", Section("u1", """{"X":1}""", Env1));

        var result = await Run(Snapshot(db, names, billing, unrelated), db, Proposal(db, "Db2", Section("d1", """{"T":1}""", Env1)));

        CollectionAssert.AreEqual(new[] { "b", "d" }, result.Candidates.Select(c => c.HeaderId));
        var pair = Pair(result, "b", "env1");
        Assert.IsTrue(pair.Affected);
        CollectionAssert.AreEqual(new[] { "Reference could not be resolved, $ref:Database#" }, pair.NewProblems);
        Assert.IsTrue(result.HasNewProblems);
    }

    [Test]
    public async Task ComputedReference_HeaderAndItsReferencers_AreCandidatesInEveryPreview()
    {
        var x = Header("x", "X", Section("x1", """{"a":1}""", Env1));
        var computed = Header("c", "Computed", Section("c1", """{"V":"$ref:($ref:Names#Target)#"}""", Env1));
        var top = Header("t", "Top", Section("t1", """{"C":"$ref:Computed#"}""", Env1));

        var result = await Run(Snapshot(x, computed, top), x, Proposal(x, null, Section("x1", """{"a":2}""", Env1)));

        CollectionAssert.AreEqual(new[] { "c", "t", "x" }, result.Candidates.Select(c => c.HeaderId));
        Assert.IsFalse(Pair(result, "c", "env1").Affected);
    }

    [Test]
    public async Task Rename_WithoutReferences_EveryEnvironmentAffected_OldPairsRemoved_NewPairsAdded()
    {
        var x = Header("x", "Lonely", Section("x1", """{"a":1}""", Both));

        var result = await Run(Snapshot(x), x, Proposal(x, "Renamed", Section("x1", """{"a":1}""", Both)));

        CollectionAssert.AreEqual(new[] { "env2", "env1" }, result.AffectedEnvironmentIds); // sorted by name: prod, test
        Assert.IsFalse(result.StoredOnly);
        Assert.IsFalse(result.HasNewProblems);
        foreach (var env in Both)
        {
            var removed = Pair(result, "x", env, "Lonely");
            Assert.IsTrue(removed.InBefore && !removed.InAfter && removed.Affected);
            CollectionAssert.AreEqual(new[] { """removed $ {"a":1} -""" }, Diff(removed));
            CollectionAssert.AreEqual(new[] { "Reference could not be resolved, $ref:Lonely#" }, removed.AfterProblems);
            CollectionAssert.IsEmpty(removed.NewProblems);

            var added = Pair(result, "x", env, "Renamed");
            Assert.IsTrue(!added.InBefore && added.InAfter && added.Affected);
            CollectionAssert.AreEqual(new[] { """added $ - {"a":1}""" }, Diff(added));
            CollectionAssert.IsEmpty(added.NewProblems);
        }
    }

    [Test]
    public async Task Create_ThatMakesADanglingReferenceResolve_ReferencingHeaderAffected()
    {
        var billing = Header("b", "Billing", Section("b1", """{"C":"$ref:Cache#"}""", Env1));
        var created = Header("c", "Cache", Section("c1", """{"Size":1}""", Env1));

        var result = await Run(Snapshot(billing), null, created);

        CollectionAssert.AreEqual(new[] { "b", "c" }, result.Candidates.Select(c => c.HeaderId));
        var pair = Pair(result, "b", "env1");
        Assert.IsTrue(pair.Affected);
        CollectionAssert.AreEqual(new[] { """changed $.C "$ref:Cache#" {"Size":1}""" }, Diff(pair));
        CollectionAssert.AreEqual(new[] { "Reference could not be resolved, $ref:Cache#" }, pair.BeforeProblems);
        CollectionAssert.IsEmpty(pair.NewProblems);
        CollectionAssert.AreEqual(new[] { """added $ - {"Size":1}""" }, Diff(Pair(result, "c", "env1")));
        Assert.IsFalse(result.HasNewProblems);
    }

    #endregion

    #region removal and overlap

    [TestCase("deleted")]
    [TestCase("inactive")]
    [TestCase("narrowed")]
    public async Task RemovedCoverage_IsRemovedAndExempt(string how)
    {
        ConfigurationHeader x;
        ConfigurationHeader proposed;
        if (how == "narrowed")
        {
            x = Header("x", "X", Section("x1", """{"v":1}""", Both));
            proposed = Proposal(x, null, Section("x1", """{"v":1}""", Env1));
        }
        else
        {
            x = Header("x", "X", Section("x1", """{"v":1}""", Env1), Section("x2", """{"v":2}""", Env2));
            proposed = Proposal(x, null, Section("x1", """{"v":1}""", Env1),
                Section("x2", """{"v":2}""", Env2, deleted: how == "deleted", active: how != "inactive"));
        }

        var result = await Run(Snapshot(x), x, proposed);

        var removed = Pair(result, "x", "env2");
        Assert.IsTrue(removed.InBefore && !removed.InAfter && removed.Affected);
        Assert.AreEqual(1, removed.Diff.Count);
        Assert.AreEqual(JsonPathDiff.Removed, removed.Diff[0].Op);
        Assert.AreEqual("$", removed.Diff[0].Path);
        CollectionAssert.Contains(removed.AfterProblems, "Reference could not be resolved, $ref:X#");
        CollectionAssert.IsEmpty(removed.NewProblems);
        Assert.IsFalse(Pair(result, "x", "env1").Affected);
        CollectionAssert.AreEqual(new[] { "env2" }, result.AffectedEnvironmentIds);
        Assert.IsFalse(result.HasNewProblems);
    }

    [Test]
    public async Task RemovedCoverage_StillReferenced_ReferencingHeaderGetsANewProblem()
    {
        var x = Header("x", "X", Section("x1", """{"v":1}""", Env1), Section("x2", """{"v":2}""", Env2));
        var billing = Header("b", "Billing", Section("b1", """{"x":"$ref:X#v"}""", Env2));
        var proposed = Proposal(x, null, Section("x1", """{"v":1}""", Env1), Section("x2", """{"v":2}""", Env2, deleted: true));

        var result = await Run(Snapshot(x, billing), x, proposed);

        CollectionAssert.AreEqual(new[] { "Reference could not be resolved, $ref:X#v" }, Pair(result, "b", "env2").NewProblems);
        CollectionAssert.IsEmpty(Pair(result, "x", "env2").NewProblems);
        Assert.IsTrue(result.HasNewProblems);
    }

    [Test]
    public async Task OverlapInTheProposal_IsANewProblem()
    {
        var x = Header("x", "X", Section("x1", """{"v":1}""", Env1));
        var proposed = Proposal(x, null, Section("x1", """{"v":1}""", Env1), Section("x3", """{"v":9}""", Env1));

        var result = await Run(Snapshot(x), x, proposed);

        var pair = Pair(result, "x", "env1");
        Assert.IsTrue(pair.Affected);
        CollectionAssert.Contains(pair.NewProblems, Overlap);
        Assert.IsTrue(result.HasNewProblems);
    }

    [Test]
    public async Task OverlapThatExistedBefore_Affected_NotNew()
    {
        var x = Header("x", "X", Section("x1", """{"v":1}""", Both));
        var other = Header("o", "Other", Section("o1", """{"a":"$ref:X#v"}""", Env1), Section("o2", """{"a":"$ref:X#v"}""", Env1));
        var proposed = Proposal(x, null, Section("x1", """{"v":1}""", Env1), Section("x2", """{"v":2}""", Env2));

        var result = await Run(Snapshot(x, other), x, proposed);

        var pair = Pair(result, "o", "env1");
        Assert.IsTrue(pair.Affected);
        CollectionAssert.IsEmpty(pair.Diff);
        CollectionAssert.Contains(pair.BeforeProblems, Overlap);
        CollectionAssert.IsEmpty(pair.NewProblems);
        Assert.IsFalse(Pair(result, "x", "env1").Affected);
        Assert.IsFalse(result.HasNewProblems);
        CollectionAssert.AreEquivalent(new[] { "env1", "env2" }, result.AffectedEnvironmentIds);
    }

    [Test]
    public async Task TieBetweenTwoHeadersWithTheSameName_AffectedWithAmbiguousProblem()
    {
        var x = Header("x", "X", Section("x1", """{"v":1}""", Env1));
        var shared1 = Header("s1", "Shared", Section("sa", """{"x":"$ref:X#v"}""", Env1));
        var shared2 = Header("s2", "Shared", Section("sb", """{"y":2}""", Env1));
        var user = Header("u", "User", Section("u1", """{"s":"$ref:Shared#"}""", Env1));
        var proposed = Proposal(x, null, Section("x1", """{"v":1}""", Env1));

        var result = await Run(Snapshot(x, shared1, shared2, user), x, proposed);

        var pair = Pair(result, "u", "env1");
        Assert.IsTrue(pair.Affected);
        CollectionAssert.Contains(pair.BeforeProblems, "ambiguous configuration name Shared");
        CollectionAssert.IsEmpty(pair.NewProblems);
    }

    #endregion

    #region encrypted content

    private static ConfigurationHeader Enc() =>
        Header("e", "Enc", Section("e1", "{\"Pw\":\"hunter2-" + Secret + "\",\"A\":\"a-" + Secret + "\",\"B\":\"b-" + Secret + "\"}", Both, encrypted: true));

    [Test]
    public async Task AgentMode_NoDecryptedValueInTheResult_EncryptedCandidateAndPlaceholderPairsAffected()
    {
        var enc = Enc();
        var x = Header("x", "X", Section("x1", """{"x":"$ref:Enc#Pw","v":1}""", Env1), Section("x2", """{"x":"$ref:Enc#Pw","v":1}""", Env2));
        var encRefs = Header("er", "EncRefs", Section("er1", "{\"Pw\":\"er-" + Secret + "\",\"X\":\"$ref:X#\"}", Both, encrypted: true));
        var y = Header("y", "Y", Section("y1", """{"e":"$ref:EncRefs#Pw"}""", Both));
        var proposed = Proposal(x, null, Section("x1", """{"x":"$ref:Enc#Pw","v":2}""", Env1), Section("x2", """{"x":"$ref:Enc#Pw","v":1}""", Env2));

        var result = await Run(Snapshot(enc, x, encRefs, y), x, proposed);

        var serialized = JsonConvert.SerializeObject(result);
        StringAssert.DoesNotContain(Secret, serialized);
        Assert.IsFalse(Regex.IsMatch(serialized, "<encrypted:[^ ]"), "no nonce placeholder may leave the calculator");

        CollectionAssert.AreEqual(new[] { "er", "x", "y" }, result.Candidates.Select(c => c.HeaderId));
        Assert.IsTrue(result.Candidates.Single(c => c.HeaderId == "er").Encrypted);
        foreach (var env in Both)
        {
            var encrypted = Pair(result, "er", env);
            Assert.IsTrue(encrypted.Encrypted && encrypted.Affected);
            Assert.IsNull(encrypted.Before);
            Assert.IsNull(encrypted.After);
            CollectionAssert.IsEmpty(encrypted.Diff);

            // Y's real output changes through EncRefs, which the redacted comparison cannot see.
            Assert.IsTrue(Pair(result, "y", env).Affected);
            CollectionAssert.IsEmpty(Pair(result, "y", env).Diff);
        }

        Assert.IsTrue(Pair(result, "x", "env1").Affected);
        Assert.IsFalse(Pair(result, "x", "env2").Affected);
        Assert.AreEqual("<encrypted: Enc#Pw>", Pair(result, "x", "env2").Before!["x"]!.Value<string>());
        CollectionAssert.AreEquivalent(new[] { "env1", "env2" }, result.AffectedEnvironmentIds);
    }

    [Test]
    public async Task AgentMode_PathChangeOfAnEncryptedReference_IsAChange()
    {
        var enc = Enc();
        var x = Header("x", "X", Section("x1", """{"x":"$ref:Enc#A"}""", Env1));

        var result = await Run(Snapshot(enc, x), x, Proposal(x, null, Section("x1", """{"x":"$ref:Enc#B"}""", Env1)));

        CollectionAssert.AreEqual(new[] { """changed $.x "<encrypted: Enc#A>" "<encrypted: Enc#B>" """.TrimEnd() }, Diff(Pair(result, "x", "env1")));
    }

    [Test]
    public async Task AgentMode_GuessOracle_RightAndWrongGuessLookTheSame()
    {
        var enc = Enc();
        var x = Header("x", "X", Section("x1", """{"x":"$ref:Enc#Pw"}""", Env1));
        var snapshot = Snapshot(enc, x);

        var wrong = await Run(snapshot, x, Proposal(x, null, Section("x1", """{"x":"guess"}""", Env1)));
        var right = await Run(snapshot, x, Proposal(x, null, Section("x1", "{\"x\":\"hunter2-" + Secret + "\"}", Env1)));

        foreach (var result in new[] { wrong, right })
        {
            var pair = Pair(result, "x", "env1");
            Assert.IsTrue(pair.Affected);
            Assert.AreEqual(1, pair.Diff.Count);
            Assert.AreEqual(("$.x", "changed", "<encrypted: Enc#Pw>"), (pair.Diff[0].Path, pair.Diff[0].Op, pair.Diff[0].Before!.Value<string>()));
            CollectionAssert.IsEmpty(pair.NewProblems);
        }

        CollectionAssert.AreEqual(wrong.AffectedEnvironmentIds, right.AffectedEnvironmentIds);
        CollectionAssert.AreEqual(wrong.Pairs.Select(p => (p.HeaderId, p.EnvironmentId, p.Affected, p.Diff.Count)),
            right.Pairs.Select(p => (p.HeaderId, p.EnvironmentId, p.Affected, p.Diff.Count)));
    }

    [Test]
    public async Task AgentMode_LiteralEqualToTheDisplayForm_IsAChange()
    {
        var enc = Enc();
        var x = Header("x", "X", Section("x1", """{"x":"$ref:Enc#Pw"}""", Env1));

        var result = await Run(Snapshot(enc, x), x, Proposal(x, null, Section("x1", """{"x":"<encrypted: Enc#Pw>"}""", Env1)));

        var pair = Pair(result, "x", "env1");
        Assert.IsTrue(pair.Affected);
        CollectionAssert.AreEqual(new[] { """changed $.x "<encrypted: Enc#Pw>" "<encrypted: Enc#Pw>" """.TrimEnd() }, Diff(pair));
    }

    [Test]
    public async Task AgentMode_EncryptedCandidate_AllItsPairsAffected()
    {
        var x = Header("x", "X", Section("x1", """{"v":1}""", Env1), Section("x2", """{"v":1}""", Env2));
        var encRefs = Header("er", "EncRefs", Section("er1", "{\"Pw\":\"er-" + Secret + "\",\"X\":\"$ref:X#\"}", Both, encrypted: true));
        var proposed = Proposal(x, null, Section("x1", """{"v":2}""", Env1), Section("x2", """{"v":1}""", Env2));

        var result = await Run(Snapshot(x, encRefs), x, proposed);

        Assert.IsFalse(Pair(result, "x", "env2").Affected);
        Assert.IsTrue(Pair(result, "er", "env2").Affected);
        CollectionAssert.AreEquivalent(new[] { "env1", "env2" }, result.AffectedEnvironmentIds);
    }

    [Test]
    public async Task HumanMode_RealDiff()
    {
        var enc = Enc();
        var x = Header("x", "X", Section("x1", """{"x":"$ref:Enc#Pw"}""", Env1));

        var result = await Run(Snapshot(enc, x), x, Proposal(x, null, Section("x1", """{"x":"other"}""", Env1)), CalculatorMode.Human);

        CollectionAssert.AreEqual(new[] { "changed $.x \"hunter2-" + Secret + "\" \"other\"" }, Diff(Pair(result, "x", "env1")));
    }

    [Test]
    public async Task HumanMode_EncryptedCandidate_IsResolved()
    {
        var x = Header("x", "X", Section("x1", """{"v":1}""", Env1));
        var encRefs = Header("er", "EncRefs", Section("er1", """{"X":"$ref:X#v"}""", Env1, encrypted: true));

        var result = await Run(Snapshot(x, encRefs), x, Proposal(x, null, Section("x1", """{"v":2}""", Env1)), CalculatorMode.Human);

        var pair = Pair(result, "er", "env1");
        Assert.IsFalse(pair.Encrypted);
        CollectionAssert.AreEqual(new[] { "changed $.X 1 2" }, Diff(pair));
    }

    #endregion

    #region failures and limits

    [Test]
    public async Task ExceptionDuringResolution_IsAProblem_WithoutContent()
    {
        var bad = Header("bad", "Bad", Section("bad1", "\"content-" + Secret + "\"", Env1));
        var x = Header("x", "X", Section("x1", """{"x":"$ref:Bad#"}""", Env1));

        var result = await Run(Snapshot(bad, x), x, Proposal(x, null, Section("x1", """{"x":"$ref:Bad#","y":1}""", Env1)), CalculatorMode.Human);

        var pair = Pair(result, "x", "env1");
        var problem = pair.BeforeProblems.Single();
        StringAssert.StartsWith("resolution failed: ", problem);
        StringAssert.DoesNotContain(Secret, problem);
        CollectionAssert.AreEqual(pair.BeforeProblems, pair.AfterProblems);
        CollectionAssert.IsEmpty(pair.NewProblems);
    }

    [Test]
    public void MoreThan5000Resolutions_ChangeTooLarge()
    {
        var apps = Enumerable.Range(0, 51).Select(i => new Application { Id = $"a{i}", Name = $"A{i}" }).ToArray();
        var envs = Enumerable.Range(0, 50).Select(i => new Environment { Id = $"e{i}", Name = $"E{i}" }).ToArray();
        var section = new Configuration { Id = "x1", Json = "{}", IsActive = true, Applications = apps.Select(a => a.Id).ToList(), Environments = envs.Select(e => e.Id).ToList() };
        var x = Header("x", "X", section);
        var proposed = Proposal(x, null, new Configuration { Id = "x1", Json = """{"a":1}""", IsActive = true, Applications = section.Applications.ToList(), Environments = section.Environments.ToList() });

        var ex = Assert.ThrowsAsync<ChangeTooLargeException>(() => Run(Snapshot(apps, envs, 0, x), x, proposed));
        Assert.AreEqual(51 * 50 * 2, ex!.Resolutions);
    }

    #endregion

    #region fingerprint

    [Test]
    public async Task Fingerprint_SameInput_SameHash_AnyChange_NewHash()
    {
        var enc = Enc();
        var x = Header("x", "X", Section("x1", """{"x":"$ref:Enc#Pw"}""", Env1));
        var proposal = Proposal(x, null, Section("x1", """{"x":"$ref:Enc#Pw","v":1}""", Env1));

        var first = await Run(Snapshot(enc, x), x, proposal);
        var second = await Run(Snapshot(enc, x), x, proposal);
        var otherOutput = await Run(Snapshot(enc, x), x, Proposal(x, null, Section("x1", """{"x":"$ref:Enc#Pw","v":2}""", Env1)));
        var otherProblem = await Run(Snapshot(enc, x), x, Proposal(x, null, Section("x1", """{"x":"$ref:Enc#Pw","v":1,"m":"($ref:Missing#)"}""", Env1)));
        var otherStamp = await Run(Snapshot(1, enc, x), x, proposal);

        StringAssert.IsMatch("^[0-9a-f]{64}$", first.Fingerprint);
        Assert.AreEqual(first.Fingerprint, second.Fingerprint);
        Assert.AreNotEqual(first.Fingerprint, otherOutput.Fingerprint);
        Assert.AreNotEqual(first.Fingerprint, otherProblem.Fingerprint);
        Assert.AreNotEqual(first.Fingerprint, otherStamp.Fingerprint);
    }

    [Test]
    public async Task Fingerprint_PlaceholderVersusEqualLiteral_Differ()
    {
        var enc = Enc();
        var x = Header("x", "X", Section("x1", """{"x":"$ref:Enc#Pw"}""", Env1));
        var snapshot = Snapshot(enc, x);

        var same = await Run(snapshot, x, Proposal(x, null, Section("x1", """{"x":"$ref:Enc#Pw"}""", Env1)));
        var literal = await Run(snapshot, x, Proposal(x, null, Section("x1", """{"x":"<encrypted: Enc#Pw>"}""", Env1)));

        Assert.AreNotEqual(same.Fingerprint, literal.Fingerprint);
    }

    #endregion

    #region snapshot loader

    private static DatabaseStamp Stamp(int version) =>
        new(new[] { new HeaderVersion("h1", version) }, new[] { "app1" }, new[] { new EnvironmentFlag("env1", true) }, false);

    private static IAdminDataProvider LoaderData(params DatabaseStamp[] stamps)
    {
        var data = Substitute.For<IAdminDataProvider>();
        data.ReadStamp(Arg.Any<CancellationToken>()).Returns(stamps[0], stamps.Skip(1).ToArray());
        data.GetSettings(Arg.Any<CancellationToken>()).Returns(new Settings());
        data.GetApplications(Arg.Any<CancellationToken>()).Returns(_ => new List<Application> { new() { Id = "app1", Name = "Billing" } });
        data.GetEnvironments(Arg.Any<CancellationToken>()).Returns(_ => new List<Environment> { new() { Id = "env1", Name = "test", AgentsMayWrite = true } });
        data.GetAllConfigurationHeaders(Arg.Any<CancellationToken>()).Returns(_ => new List<ConfigurationHeader> { Header("h1", "One", Section("s1", "{}"), Section("s2", "{}", deleted: true)) });
        data.GetLiveHeaderIds(Arg.Any<CancellationToken>()).Returns(_ => new List<string> { "h1" });
        return data;
    }

    [Test]
    public async Task Loader_StableStamp_LoadsTheSnapshot()
    {
        var data = LoaderData(Stamp(1), Stamp(1));

        var snapshot = await new SnapshotLoader(data).Load(CancellationToken.None);

        Assert.AreEqual(Stamp(1), snapshot.Stamp);
        Assert.AreEqual("h1", snapshot.Headers.Single().Id);
        CollectionAssert.AreEqual(new[] { "s1" }, snapshot.Headers.Single().Configurations.Select(c => c.Id));
        Assert.AreEqual("app1", snapshot.Applications.Single().Id);
        Assert.IsTrue(snapshot.Environments.Single().AgentsMayWrite);
        Assert.IsFalse(snapshot.EncryptAllJson);
    }

    [Test]
    public async Task Loader_StampChangesBetweenTheReads_Retries()
    {
        var data = LoaderData(Stamp(1), Stamp(2), Stamp(2), Stamp(2));

        var snapshot = await new SnapshotLoader(data).Load(CancellationToken.None);

        Assert.AreEqual(Stamp(2), snapshot.Stamp);
        await data.Received(2).GetAllConfigurationHeaders(Arg.Any<CancellationToken>());
    }

    [Test]
    public void Loader_ThreeChanges_SnapshotException()
    {
        var data = LoaderData(Stamp(1), Stamp(2), Stamp(3), Stamp(4), Stamp(5), Stamp(6), Stamp(7), Stamp(7));

        var ex = Assert.ThrowsAsync<SnapshotException>(() => new SnapshotLoader(data).Load(CancellationToken.None));

        Assert.AreEqual("configuration is changing, try again", ex!.Message);
        data.Received(3).GetAllConfigurationHeaders(Arg.Any<CancellationToken>());
    }

    [Test]
    public void Loader_LiveHeaderThatCannotBeRead_SnapshotException()
    {
        var data = LoaderData(Stamp(1), Stamp(1));
        data.GetLiveHeaderIds(Arg.Any<CancellationToken>()).Returns(_ => new List<string> { "h1", "broken" });

        var ex = Assert.ThrowsAsync<SnapshotException>(() => new SnapshotLoader(data).Load(CancellationToken.None));

        StringAssert.Contains("broken", ex!.Message);
        StringAssert.Contains("cannot be read", ex.Message);
    }

    #endregion
}
