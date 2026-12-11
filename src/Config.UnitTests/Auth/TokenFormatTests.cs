using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using pote.Config.Admin.Api.Auth;

namespace pote.Config.UnitTests.Auth;

[TestFixture]
public class TokenFormatTests
{
    [Test]
    public void Create_StartsWithPrefix()
    {
        var value = TokenFormat.Create();

        StringAssert.StartsWith("cpat_", value);
    }

    [Test]
    public void Create_Has256BitsOfBase64UrlAfterThePrefix()
    {
        var value = TokenFormat.Create();
        var body = value["cpat_".Length..];

        // 32 bytes -> 43 base64url characters without padding.
        Assert.AreEqual(43, body.Length);
        Assert.IsTrue(body.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'), body);
    }

    [Test]
    public void Create_IsUnique()
    {
        var values = new HashSet<string>();
        for (var i = 0; i < 1000; i++)
            Assert.IsTrue(values.Add(TokenFormat.Create()));
    }

    [Test]
    public void Hash_IsStableSha256()
    {
        var value = TokenFormat.Create();

        var first = TokenFormat.Hash(value);
        var second = TokenFormat.Hash(value);

        Assert.AreEqual(32, first.Length);
        CollectionAssert.AreEqual(first, second);
    }

    [Test]
    public void Hash_KnownValue()
    {
        // SHA-256("abc")
        var expected = System.Convert.FromHexString("BA7816BF8F01CFEA414140DE5DAE2223B00361A396177A9CB410FF61F20015AD");

        CollectionAssert.AreEqual(expected, TokenFormat.Hash("abc"));
    }

    [Test]
    public void Hash_DifferentValues_DifferentHashes()
    {
        CollectionAssert.AreNotEqual(TokenFormat.Hash(TokenFormat.Create()), TokenFormat.Hash(TokenFormat.Create()));
    }

    [TestCase("cpat_abc", true)]
    [TestCase("cpat_", true)]
    [TestCase("CPAT_abc", false)]
    [TestCase("abc", false)]
    [TestCase("", false)]
    [TestCase(null, false)]
    public void LooksLikeToken(string? value, bool expected)
    {
        Assert.AreEqual(expected, TokenFormat.LooksLikeToken(value));
    }
}
