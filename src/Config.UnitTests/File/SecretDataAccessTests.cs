using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using NSubstitute;
using NUnit.Framework;
using pote.Config.DataProvider.File;
using pote.Config.DataProvider.Interfaces;
using pote.Config.DbModel;

namespace pote.Config.UnitTests;

[TestFixture]
public class FileSecretDataAccessTests
{
    private string _dir = null!;
    private IFileHandler _fileHandler = null!;
    private SecretDataAccess _sut = null!;

    [SetUp]
    public void SetUp()
    {
        _dir = Path.Combine(Path.GetTempPath(), "cfg-secret-names-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
        _fileHandler = Substitute.For<IFileHandler>();
        _sut = new SecretDataAccess(_fileHandler);
    }

    [TearDown]
    public void TearDown()
    {
        Directory.Delete(_dir, true);
    }

    private string WriteHeader(string name, bool deleted)
    {
        var header = new SecretHeader
        {
            Name = name,
            Deleted = deleted,
            // Not decryptable: the call must not try.
            Secrets = new List<Secret> { new() { Value = "###not-encrypted###" } }
        };
        var path = Path.Combine(_dir, header.Id + ".json");
        File.WriteAllText(path, JsonConvert.SerializeObject(header));
        return path;
    }

    [Test]
    public async Task GetSecretNames_ReturnsLiveNamesSorted_DecryptsNothing()
    {
        var files = new[] { WriteHeader("Zeta", false), WriteHeader("alpha", false), WriteHeader("Gone", true), WriteHeader("Mid", false) };
        _fileHandler.GetSecretFiles().Returns(files);

        var names = await _sut.GetSecretNames(CancellationToken.None);

        Assert.That(names, Is.EqualTo(new[] { "alpha", "Mid", "Zeta" }));
    }

    [Test]
    public async Task GetSecretIdsAndNames_ReturnsLiveHeadersSortedByName_DecryptsNothing()
    {
        var files = new[] { WriteHeader("Zeta", false), WriteHeader("alpha", false), WriteHeader("Gone", true) };
        _fileHandler.GetSecretFiles().Returns(files);

        var secrets = await _sut.GetSecretIdsAndNames(CancellationToken.None);

        Assert.That(secrets, Is.EqualTo(new[]
        {
            new SecretName(Path.GetFileNameWithoutExtension(files[1]), "alpha"),
            new SecretName(Path.GetFileNameWithoutExtension(files[0]), "Zeta")
        }));
    }
}
