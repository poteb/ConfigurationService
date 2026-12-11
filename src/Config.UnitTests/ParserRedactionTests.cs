using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using NSubstitute;
using NUnit.Framework;
using pote.Config.DataProvider.Interfaces;
using pote.Config.DbModel;
using pote.Config.Encryption;
using Environment = pote.Config.DbModel.Environment;

namespace pote.Config.UnitTests;

/// <summary>Agent-mode redaction in the parser (spec: Computing the affected set, step 6; Encrypted headers).</summary>
[TestFixture]
public class ParserRedactionTests
{
    private const string Key = "detteErEnVildtGodEncryptionKey11";
    private const string SecretValue = "S3cr3t-Value";

    private static readonly Func<string, string, string> Display = (n, f) => $"<encrypted: {n}#{f}>";

    private IDataProvider _data = null!;
    private Parser.Parser _parser = null!;

    [SetUp]
    public void SetUp()
    {
        _data = Substitute.For<IDataProvider>();
        _data.GetApplications(Arg.Any<CancellationToken>()).Returns(new List<Application> { new() { Id = "app1", Name = "unittest" } });
        _data.GetEnvironments(Arg.Any<CancellationToken>()).Returns(new List<Environment> { new() { Id = "env1", Name = "test" } });
        _data.GetConfiguration(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(_ => new Configuration());

        Plain("Plain", """{"A":"one","Nested":{"B":"two"}}""");
        Encrypted("Enc", """{"Password":""" + "\"" + SecretValue + "\"" + ""","Inner":"$ref:Missing#","Deep":{"X":"$ref:Plain#A"}}""");
        Plain("RefersToEnc", """{"Db":"$ref:Enc#Password","Other":"$ref:Plain#A"}""");
        _parser = new Parser.Parser(_data);
    }

    private void Plain(string name, string json) =>
        _data.GetConfiguration(name, "app1", "env1", Arg.Any<CancellationToken>())
            .Returns(_ => new Configuration { HeaderId = name + "-id", Json = json });

    private void Encrypted(string name, string json) =>
        _data.GetConfiguration(name, "app1", "env1", Arg.Any<CancellationToken>())
            .Returns(_ => new Configuration { HeaderId = name + "-id", Json = EncryptionHandler.Encrypt(json, Key), IsJsonEncrypted = true });

    private async Task<(JObject Output, List<string> Problems)> Parse(string json, Func<string, string, string>? redact)
    {
        var problems = new List<string>();
        var result = await _parser.Parse(json, "unittest", "test", problems.Add, CancellationToken.None, Key, redactPlaceholder: redact);
        return (JObject.Parse(result), problems);
    }

    [Test]
    public async Task WholeValue_EncryptedHeader_IsPlaceholder()
    {
        var (output, problems) = await Parse("""{"Value":"$ref:Enc#"}""", Display);

        Assert.AreEqual("<encrypted: Enc#>", output["Value"]!.Value<string>());
        CollectionAssert.IsEmpty(problems);
    }

    [Test]
    public async Task PathValue_EncryptedHeader_IsPlaceholderWithPath()
    {
        var (output, _) = await Parse("""{"Value":"$ref:Enc#Password"}""", Display);

        Assert.AreEqual("<encrypted: Enc#Password>", output["Value"]!.Value<string>());
    }

    [Test]
    public async Task ParenthesesForm_EncryptedHeader_ReplacedInsideString()
    {
        var (output, _) = await Parse("""{"Value":"Server=x;Password=($ref:Enc#Password);Other=($ref:Plain#A)"}""", Display);

        Assert.AreEqual("Server=x;Password=<encrypted: Enc#Password>;Other=one", output["Value"]!.Value<string>());
    }

    [Test]
    public async Task Base_ToEncryptedHeader_KeptWithRedaction()
    {
        var (output, _) = await Parse("""{"Base":"$ref:Enc#"}""", Display);

        Assert.AreEqual("<encrypted: Enc#>", output["Base"]!.Value<string>());
        Assert.IsNull(output["Password"]);
    }

    [Test]
    public async Task Base_PlainStringUnresolved_RemovedWithoutRedaction()
    {
        var (output, problems) = await Parse("""{"Base":"$ref:Missing#","Keep":1}""", null);

        Assert.IsNull(output.Property("Base"));
        Assert.AreEqual(1, output["Keep"]!.Value<int>());
        Assert.AreEqual(1, problems.Count);
    }

    [Test]
    public async Task Base_PlainStringUnresolved_RemovedWithRedaction()
    {
        var (output, problems) = await Parse("""{"Base":"$ref:Missing#","Keep":1}""", Display);

        Assert.IsNull(output.Property("Base"));
        Assert.AreEqual(1, problems.Count);
    }

    [Test]
    public async Task Base_LiteralStringEqualToPlaceholderText_RemovedWithRedaction()
    {
        // Only placeholders this parse produced are kept; a literal that looks like one is not.
        var (output, _) = await Parse("""{"Base":"<encrypted: Enc#>"}""", Display);

        Assert.IsNull(output.Property("Base"));
    }

    [Test]
    public async Task NestedRefInsideEncryptedContent_NotFollowed()
    {
        var (output, problems) = await Parse("""{"Value":"$ref:Enc#"}""", Display);

        Assert.AreEqual("<encrypted: Enc#>", output["Value"]!.Value<string>());
        CollectionAssert.IsEmpty(problems, "no 'Reference could not be resolved' from $ref:Missing# inside Enc");
        await _data.DidNotReceive().GetConfiguration("Missing", Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
        StringAssert.DoesNotContain(SecretValue, output.ToString());
    }

    [Test]
    public async Task ReferenceThroughPlainHeader_ToEncrypted_IsPlaceholder()
    {
        var (output, _) = await Parse("""{"Base":"$ref:RefersToEnc#"}""", Display);

        Assert.AreEqual("<encrypted: Enc#Password>", output["Db"]!.Value<string>());
        Assert.AreEqual("one", output["Other"]!.Value<string>());
        StringAssert.DoesNotContain(SecretValue, output.ToString());
    }

    [Test]
    public async Task NonEncrypted_UnchangedByRedaction()
    {
        var input = """{"Base":"$ref:Plain#","V":"$ref:Plain#Nested.B","P":"x($ref:Plain#A)y"}""";

        var (redacted, redactedProblems) = await Parse(input, Display);
        var (plain, plainProblems) = await Parse(input, null);

        redacted.Remove("generated_timestamp_utc");
        plain.Remove("generated_timestamp_utc");
        Assert.IsTrue(JToken.DeepEquals(plain, redacted), redacted.ToString());
        Assert.AreEqual("one", redacted["A"]!.Value<string>());
        Assert.AreEqual("two", redacted["V"]!.Value<string>());
        Assert.AreEqual("xoney", redacted["P"]!.Value<string>());
        CollectionAssert.AreEqual(plainProblems, redactedProblems);
    }

    [Test]
    public async Task WithoutRedaction_EncryptedIsDecrypted()
    {
        var (output, _) = await Parse("""{"Value":"$ref:Enc#Password"}""", null);

        Assert.AreEqual(SecretValue, output["Value"]!.Value<string>());
    }

    [Test]
    public async Task PlaceholderFunction_GetsNameAsWrittenAndField()
    {
        var calls = new List<(string, string)>();
        var (output, _) = await Parse("""{"Value":"$ref:Enc#Deep.X"}""", (n, f) => { calls.Add((n, f)); return "P1"; });

        Assert.AreEqual("P1", output["Value"]!.Value<string>());
        CollectionAssert.AreEqual(new[] { ("Enc", "Deep.X") }, calls);
    }
}
