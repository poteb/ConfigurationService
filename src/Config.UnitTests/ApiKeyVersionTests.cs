using NUnit.Framework;
using pote.Config.Encryption;

namespace pote.Config.UnitTests;

[TestFixture]
public class ApiKeyVersionTests
{
    private const string Secret = "TestOnlyEncryptionKey_32_Bytes!!";

    [Test]
    public void SameInput_SameVersion() =>
        // A fixed value: the version must be the same after a restart and on each server.
        Assert.That(ApiKeyVersion.Compute("name", "key", Secret), Is.EqualTo("WXnVNRG-Mm8sdY0EJq6TLR5moNrGIsfurv8SQLqplqM"));

    [TestCase("name", "key2", Secret, TestName = "Another key")]
    [TestCase("name2", "key", Secret, TestName = "Another name")]
    [TestCase("Name", "key", Secret, TestName = "Another case of the name")]
    [TestCase("name", "key", "AnotherTestEncryptionKey32Bytes!", TestName = "Another secret of the server")]
    [TestCase("namek", "ey", Secret, TestName = "Another border between name and key")]
    public void OtherInput_OtherVersion(string name, string key, string secret) =>
        Assert.That(ApiKeyVersion.Compute(name, key, secret), Is.Not.EqualTo(ApiKeyVersion.Compute("name", "key", Secret)));
}
