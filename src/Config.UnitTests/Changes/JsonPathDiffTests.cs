using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using pote.Config.Admin.Api.Changes;

namespace pote.Config.UnitTests.Changes;

/// <summary>The JSON-path diff of the preview result (spec: Preview result, <c>diff</c>).</summary>
[TestFixture]
public class JsonPathDiffTests
{
    private static string Describe(JsonPathDiffEntry e) =>
        $"{e.Op} {e.Path} {e.Before?.ToString(Newtonsoft.Json.Formatting.None) ?? "-"} {e.After?.ToString(Newtonsoft.Json.Formatting.None) ?? "-"}";

    private static string[] Diff(string before, string after) =>
        JsonPathDiff.Compute(JToken.Parse(before), JToken.Parse(after)).Select(Describe).ToArray();

    [Test]
    public void Equal_NoEntries()
    {
        CollectionAssert.IsEmpty(Diff("""{"a":{"b":[1,{"c":true}]}}""", """{"a":{"b":[1,{"c":true}]}}"""));
    }

    [Test]
    public void NestedObjects_ChangedAddedRemoved()
    {
        var diff = Diff("""{"a":{"b":1,"gone":"x"},"same":2}""", """{"a":{"b":2,"new":{"n":1}},"same":2}""");

        CollectionAssert.AreEqual(new[]
        {
            "changed $.a.b 1 2",
            """removed $.a.gone "x" -""",
            """added $.a.new - {"n":1}"""
        }, diff);
    }

    [Test]
    public void Arrays_ByIndex()
    {
        var diff = Diff("""{"a":[1,2,{"x":1}],"b":[1,2,3]}""", """{"a":[1,5,{"x":2},4],"b":[1]}""");

        CollectionAssert.AreEqual(new[]
        {
            "changed $.a[1] 2 5",
            "changed $.a[2].x 1 2",
            "added $.a[3] - 4",
            "removed $.b[1] 2 -",
            "removed $.b[2] 3 -"
        }, diff);
    }

    [Test]
    public void TypeChange_IsOneChangedEntry()
    {
        CollectionAssert.AreEqual(new[] { """changed $.a {"b":1} "text" """.TrimEnd() }, Diff("""{"a":{"b":1}}""", """{"a":"text"}"""));
        CollectionAssert.AreEqual(new[] { "changed $.a 1 \"1\"" }, Diff("""{"a":1}""", """{"a":"1"}"""));
        CollectionAssert.AreEqual(new[] { "changed $.a [1] null" }, Diff("""{"a":[1]}""", """{"a":null}"""));
    }

    [Test]
    public void NullValue_VersusMissingProperty_IsRemoved()
    {
        CollectionAssert.AreEqual(new[] { "removed $.a null -" }, Diff("""{"a":null}""", "{}"));
    }

    [Test]
    public void PropertyNamesThatAreNotIdentifiers_UseBrackets()
    {
        CollectionAssert.AreEqual(new[] { """changed $['a b']['it''s'] 1 2""".Replace("''", "\\'") },
            Diff("""{"a b":{"it's":1}}""", """{"a b":{"it's":2}}"""));
    }

    [Test]
    public void MissingSide_IsOneRootEntry()
    {
        var added = JsonPathDiff.Compute(null, JToken.Parse("""{"a":1}"""));
        var removed = JsonPathDiff.Compute(JToken.Parse("""{"a":1}"""), null);

        CollectionAssert.AreEqual(new[] { """added $ - {"a":1}""" }, added.Select(Describe));
        CollectionAssert.AreEqual(new[] { """removed $ {"a":1} -""" }, removed.Select(Describe));
        CollectionAssert.IsEmpty(JsonPathDiff.Compute(null, null));
    }

    [Test]
    public void PlaceholderVersusLiteral_IsChanged_EvenWhenTheDisplayFormsAreEqual()
    {
        // The comparison runs on the nonce form; the entry values are rendered in the display form.
        var before = JToken.Parse("""{"x":"<encrypted:n0nce: Enc#Pw>"}""");
        var after = JToken.Parse("""{"x":"<encrypted: Enc#Pw>"}""");

        var diff = JsonPathDiff.Compute(before, after, t => JToken.Parse(t.ToString(Newtonsoft.Json.Formatting.None).Replace("<encrypted:n0nce: ", "<encrypted: ")));

        CollectionAssert.AreEqual(new[] { """changed $.x "<encrypted: Enc#Pw>" "<encrypted: Enc#Pw>" """.TrimEnd() }, diff.Select(Describe));
    }

    [Test]
    public void Ops_AreTheWireStrings()
    {
        Assert.AreEqual("added", JsonPathDiff.Added);
        Assert.AreEqual("removed", JsonPathDiff.Removed);
        Assert.AreEqual("changed", JsonPathDiff.Changed);
    }
}
