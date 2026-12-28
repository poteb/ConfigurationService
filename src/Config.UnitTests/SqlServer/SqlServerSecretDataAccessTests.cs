using System.Threading;
using System.Threading.Tasks;
using Dapper;
using NUnit.Framework;
using pote.Config.DataProvider.Interfaces;
using pote.Config.DataProvider.SqlServer;

namespace pote.Config.UnitTests.SqlServer;

[TestFixture]
public class SqlServerSecretDataAccessTests
{
    private InMemorySqlConnectionFactory _factory = null!;
    private SecretDataAccess _sut = null!;

    [SetUp]
    public void SetUp()
    {
        _factory = new InMemorySqlConnectionFactory();
        _sut = new SecretDataAccess(_factory);
    }

    [TearDown]
    public void TearDown()
    {
        _factory.Dispose();
    }

    [Test]
    public async Task GetSecretNames_ReturnsLiveHeaderNamesSorted_DecryptsNothing()
    {
        var conn = await _factory.CreateOpenConnection();
        await conn.ExecuteAsync("INSERT INTO [SecretHeaders] ([Id], [Name], [Deleted]) VALUES ('s2', 'Zeta', 0), ('s1', 'Alpha', 0), ('s3', 'Gone', 1), ('s4', 'Mid', 0)");
        // Values that cannot be decrypted: the call must not touch them.
        await conn.ExecuteAsync("INSERT INTO [Secrets] ([Id], [HeaderId], [Value]) VALUES ('v1', 's1', 'not-encrypted-at-all'), ('v2', 's2', '###')");

        var names = await _sut.GetSecretNames(CancellationToken.None);

        Assert.That(names, Is.EqualTo(new[] { "Alpha", "Mid", "Zeta" }));
    }

    [Test]
    public async Task GetSecretIdsAndNames_ReturnsLiveHeadersSortedByName_DecryptsNothing()
    {
        var conn = await _factory.CreateOpenConnection();
        await conn.ExecuteAsync("INSERT INTO [SecretHeaders] ([Id], [Name], [Deleted]) VALUES ('s2', 'Zeta', 0), ('s1', 'Alpha', 0), ('s3', 'Gone', 1)");
        await conn.ExecuteAsync("INSERT INTO [Secrets] ([Id], [HeaderId], [Value]) VALUES ('v1', 's1', 'not-encrypted-at-all'), ('v2', 's2', '###')");

        var secrets = await _sut.GetSecretIdsAndNames(CancellationToken.None);

        Assert.That(secrets, Is.EqualTo(new[] { new SecretName("s1", "Alpha"), new SecretName("s2", "Zeta") }));
    }

    [Test]
    public async Task GetSecretNames_NoHeaders_ReturnsEmptyList()
    {
        var names = await _sut.GetSecretNames(CancellationToken.None);

        Assert.That(names, Is.Empty);
    }
}
