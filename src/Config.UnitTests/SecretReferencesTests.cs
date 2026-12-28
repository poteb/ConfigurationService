using NUnit.Framework;
using pote.Config.Admin.Api.Services;

namespace pote.Config.UnitTests;

/// <summary>The rules of the middleware's <c>SecretResolver</c>, on the string values of a section.</summary>
[TestFixture]
public class SecretReferencesTests
{
    [TestCase("""{"a":"$refs:Pwd#"}""", "Pwd", TestName = "NamesIn_Plain")]
    [TestCase("""{"a":{"b":[1,{"c":"$refs:Deep#"},"$refs:Item#"]}}""", "Deep,Item", TestName = "NamesIn_NestedAndInAnArray")]
    [TestCase("""{"a":"$refs:Pwd","b":"x"}""", "Pwd", TestName = "NamesIn_WithoutHash")]
    [TestCase("""{"a":"Server=x;Pwd=$refs:Pwd#;y"}""", "Pwd", TestName = "NamesIn_TextAround")]
    [TestCase("""{"a":"$refs:First#$refs:Second#"}""", "First", TestName = "NamesIn_OnlyTheFirstOfOneString")]
    [TestCase("""{"a":"$refs:Pwd#","b":"$refs:PWD#"}""", "Pwd", TestName = "NamesIn_OneNameInTwoCases")]
    [TestCase("""{"a":"$refs:Pwd  #"}""", "Pwd", TestName = "NamesIn_SpacesAtTheEnd")]
    [TestCase("""{"a":"$refs:N\u00f8gle#"}""", "N\u00f8gle", TestName = "NamesIn_EscapedCharacters")]
    [TestCase("""{"a":"$ref:Config#","b":"$REFS:Pwd#","c":"Pwd"}""", "", TestName = "NamesIn_OtherSyntax")]
    [TestCase("""{"$refs:Pwd#":"x" /* $refs:Pwd# */}""", "", TestName = "NamesIn_PropertyNameAndComment")]
    [TestCase("\"$refs:Pwd#\"", "Pwd", TestName = "NamesIn_TheWholeSectionIsAString")]
    [TestCase("""[]""", "", TestName = "NamesIn_Empty")]
    public void NamesIn(string json, string expected)
    {
        Assert.That(SecretReferences.NamesIn(json), Is.EquivalentTo(expected.Split(',', System.StringSplitOptions.RemoveEmptyEntries)));
    }

    [TestCase("")]
    [TestCase("""{"a":"$refs:Pwd#" """)]
    public void NamesIn_InvalidJson_IsNull(string json)
    {
        Assert.That(SecretReferences.NamesIn(json), Is.Null);
    }
}
