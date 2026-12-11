using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using pote.Config.Admin.Api.Mcp;
using pote.Config.DbModel;

namespace pote.Config.UnitTests.Mcp;

/// <summary>The reference scan (spec: Computing the affected set, step 2).</summary>
[TestFixture]
public class ReferenceScannerTests
{
    private static ConfigurationHeader Header(string id, string name, params string[] sectionJson) => new()
    {
        Id = id,
        Name = name,
        Configurations = sectionJson.Select((json, i) => new Configuration { Id = $"{id}-s{i}", HeaderId = id, Json = json }).ToList()
    };

    private static ReferenceScan Scan(params ConfigurationHeader[] headers) => ReferenceScanner.Scan(headers);

    [Test]
    public void WholeValueAndPath_Collected()
    {
        var scan = Scan(
            Header("a", "A", """{"X":"$ref:B#","Y":{"Z":"$ref:C#Path.To"}}"""),
            Header("b", "B", "{}"),
            Header("c", "C", "{}"));

        CollectionAssert.AreEquivalent(new[] { "B", "C" }, scan.References("a"));
        CollectionAssert.AreEquivalent(new[] { "a" }, scan.ReferencedBy("B"));
        CollectionAssert.AreEquivalent(new[] { "a" }, scan.ReferencedBy("C"));
    }

    [Test]
    public void NameMatching_IsCaseInsensitive()
    {
        var scan = Scan(
            Header("a", "A", """{"X":"$ref:database#"}"""),
            Header("d", "Database", "{}"));

        CollectionAssert.AreEquivalent(new[] { "a" }, scan.ReferencedBy("DATABASE"));
        CollectionAssert.AreEquivalent(new[] { "a" }, scan.ReferencedByHeader("d"));
        Assert.IsTrue(scan.References("a").Contains("Database"));
    }

    [Test]
    public void EscapedRef_IsDecodedAndFound()
    {
        // $ is '$': JToken.Parse decodes the escape, as the parser sees it.
        var scan = Scan(Header("a", "A", """{"X":"$ref:B#"}"""));

        CollectionAssert.AreEquivalent(new[] { "B" }, scan.References("a"));
    }

    [Test]
    public void ParenthesesForm_AllReferencesInString()
    {
        var scan = Scan(Header("a", "A", """{"Cs":"Server=($ref:Host#Name);Password=($ref:Enc#Password)"}"""));

        CollectionAssert.AreEquivalent(new[] { "Host", "Enc" }, scan.References("a"));
    }

    [Test]
    public void ParenthesesThenWholeValue_BothFound()
    {
        var scan = Scan(Header("a", "A", """{"X":"($ref:P#x) $ref:Q#y"}"""));

        CollectionAssert.AreEquivalent(new[] { "P", "Q" }, scan.References("a"));
    }

    [Test]
    public void ComputedName_HeaderMarkedUnresolved_WrittenNameKept_ComputedNameNotRecorded()
    {
        var scan = Scan(
            Header("a", "A", """{"X":"$ref:($ref:Names#target)#"}"""),
            Header("b", "B", """{"Y":"prefix($ref:Names#target)suffix","Z":"$ref:C#"}"""),
            Header("c", "C", """{"V":"$ref:x($ref:Names#target)#Path"}"""));

        CollectionAssert.AreEquivalent(new[] { "a", "c" }, scan.UnresolvedReferenceHeaderIds);
        CollectionAssert.AreEquivalent(new[] { "Names" }, scan.References("a"));
        CollectionAssert.AreEquivalent(new[] { "Names", "C" }, scan.References("b"));
        CollectionAssert.AreEquivalent(new[] { "Names" }, scan.References("c"));
    }

    [Test]
    public void PlainReferences_NoUnresolvedHeaders()
    {
        var scan = Scan(Header("a", "A", """{"X":"($ref:P#x) $ref:Q#y","Y":"$ref:B#"}"""));

        CollectionAssert.IsEmpty(scan.UnresolvedReferenceHeaderIds);
    }

    [Test]
    public void StringsInArrays_AreNotReferences_ButObjectsInArraysAre()
    {
        var scan = Scan(Header("a", "A", """{"List":["$ref:B#",{"Inner":"$ref:C#"}]}"""));

        CollectionAssert.AreEquivalent(new[] { "C" }, scan.References("a"));
    }

    [Test]
    public void SecretReferences_AreNotConfigurationReferences()
    {
        var scan = Scan(Header("a", "A", """{"X":"$refs:Secret#"}"""));

        CollectionAssert.IsEmpty(scan.References("a"));
    }

    [Test]
    public void SoftDeletedSection_Ignored()
    {
        var header = Header("a", "A", """{"X":"$ref:B#"}""", """{"Y":"$ref:C#"}""");
        header.Configurations[1].Deleted = true;

        var scan = Scan(header);

        CollectionAssert.AreEquivalent(new[] { "B" }, scan.References("a"));
        CollectionAssert.IsEmpty(scan.ReferencedBy("C"));
    }

    [Test]
    public void SoftDeletedHeader_Ignored()
    {
        var header = Header("a", "A", """{"X":"$ref:B#"}""");
        header.Deleted = true;

        var scan = Scan(header);

        CollectionAssert.IsEmpty(scan.ReferencedBy("B"));
    }

    [Test]
    public void DanglingNames_Kept()
    {
        var scan = Scan(Header("a", "A", """{"X":"$ref:Missing#"}"""));

        CollectionAssert.AreEquivalent(new[] { "Missing" }, scan.References("a"));
        CollectionAssert.AreEquivalent(new[] { "a" }, scan.ReferencedBy("missing"));
    }

    [Test]
    public void Transitive_FollowsChain()
    {
        var scan = Scan(
            Header("base", "Base1", "{}"),
            Header("mid", "Mid", """{"X":"$ref:Base1#"}"""),
            Header("top", "Top", """{"X":"$ref:mid#"}"""),
            Header("other", "Other", "{}"));

        CollectionAssert.AreEquivalent(new[] { "mid", "top" }, scan.TransitiveReferencedBy("Base1"));
        CollectionAssert.AreEquivalent(new[] { "mid", "top" }, scan.TransitiveReferencedByHeader("base"));
        CollectionAssert.AreEquivalent(new[] { "top" }, scan.TransitiveReferencedByHeader("mid"));
    }

    [Test]
    public void Transitive_CyclesTerminate()
    {
        var scan = Scan(
            Header("a", "A", """{"X":"$ref:B#"}"""),
            Header("b", "B", """{"X":"$ref:A#"}"""),
            Header("self", "Self", """{"X":"$ref:Self#"}"""));

        CollectionAssert.AreEquivalent(new[] { "a", "b" }, scan.TransitiveReferencedByHeader("a"));
        CollectionAssert.AreEquivalent(new[] { "self" }, scan.TransitiveReferencedByHeader("self"));
    }

    [Test]
    public void UnparseableSection_RecordedAsScanError()
    {
        var scan = Scan(
            Header("bad", "Bad", "{not json", """{"X":"$ref:B#"}"""),
            Header("ok", "Ok", "{}"));

        Assert.IsTrue(scan.Errors.ContainsKey("bad"));
        Assert.IsFalse(scan.Errors.ContainsKey("ok"));
        CollectionAssert.AreEquivalent(new[] { "B" }, scan.References("bad"), "the other sections are still scanned");
    }

    [Test]
    public void UnknownHeader_EmptySets()
    {
        var scan = Scan();

        CollectionAssert.IsEmpty(scan.References("nope"));
        CollectionAssert.IsEmpty(scan.ReferencedByHeader("nope"));
        CollectionAssert.IsEmpty(scan.TransitiveReferencedByHeader("nope"));
    }

    [Test]
    public void DuplicateNames_ReferenceCountsForEveryHeaderWithTheName()
    {
        var scan = Scan(
            Header("d1", "Dup", """{"X":"$ref:Leaf#"}"""),
            Header("d2", "dup", "{}"),
            Header("top", "Top", """{"X":"$ref:Dup#"}"""),
            Header("leaf", "Leaf", "{}"));

        CollectionAssert.AreEquivalent(new[] { "top" }, scan.ReferencedByHeader("d2"));
        CollectionAssert.AreEquivalent(new[] { "d1", "top" }, scan.TransitiveReferencedByHeader("leaf"));
        Assert.AreEqual(2, scan.HeaderIdsNamed("DUP").Count);
        Assert.IsInstanceOf<IReadOnlyCollection<string>>(scan.HeaderIdsNamed("x"));
    }
}
