using NUnit.Framework;
using pote.Config.Admin.Api.Auth;

namespace pote.Config.UnitTests.Auth;

[TestFixture]
public class TokenNameRulesTests
{
    [TestCase("laptop-claude")]
    [TestCase("a")]
    [TestCase("Build.Agent_01")]
    [TestCase("12345678901234567890123456789012345678901234567890")] // 50 chars
    public void Validate_Valid_ReturnsNull(string name)
    {
        Assert.IsNull(TokenNameRules.Validate(name, out var trimmed));
        Assert.AreEqual(name, trimmed);
    }

    [Test]
    public void Validate_TrimsWhitespace()
    {
        Assert.IsNull(TokenNameRules.Validate("  laptop  ", out var trimmed));
        Assert.AreEqual("laptop", trimmed);
    }

    [TestCase("")]
    [TestCase("   ")]
    [TestCase(null)]
    public void Validate_Empty_ReturnsError(string? name)
    {
        Assert.IsNotNull(TokenNameRules.Validate(name, out _));
    }

    [Test]
    public void Validate_TooLong_ReturnsError()
    {
        Assert.IsNotNull(TokenNameRules.Validate(new string('a', 51), out _));
    }

    [TestCase("my token")]
    [TestCase("laptop@home")]
    [TestCase("<script>")]
    [TestCase("bærbar")]
    [TestCase("a/b")]
    public void Validate_InvalidCharacters_ReturnsError(string name)
    {
        Assert.IsNotNull(TokenNameRules.Validate(name, out _));
    }
}
