using NUnit.Framework;
using pote.Config.DataProvider.Interfaces;

namespace pote.Config.UnitTests;

[TestFixture]
public class EntityNamesTests
{
    private static readonly (string Id, string? Name)[] Stored =
        { ("a1", "Shop"), ("a2", "Billing"), ("a3", "Shop "), ("a4", ""), ("a5", null) };

    [TestCase(null, " Orders\t", "Orders", TestName = "New name: trimmed")]
    [TestCase("a2", "billing", "billing", TestName = "Only the case of its own name: accepted")]
    [TestCase("a2", " Billing ", "Billing", TestName = "Only the spaces of its own name: trimmed")]
    [TestCase("a1", "Shop", "Shop", TestName = "Unchanged old duplicate: accepted")]
    [TestCase("a3", "Shop ", "Shop ", TestName = "Unchanged old duplicate with a space: not trimmed")]
    [TestCase("a4", "", "", TestName = "Unchanged old empty name: accepted")]
    [TestCase("a5", null, "", TestName = "Unchanged old null name: accepted")]
    public void Accepted(string? storedId, string? name, string expected)
    {
        Assert.That(EntityNames.CheckApplication(storedId, name, Stored), Is.EqualTo(expected));
    }

    [TestCase(null, "")]
    [TestCase(null, null)]
    [TestCase(null, " \t\r\n\u00A0")]
    [TestCase(null, "\u200B")]
    [TestCase(null, "\u200B \u200B")]
    [TestCase("a2", " ")]
    [TestCase("a4", " ")]
    public void Empty(string? storedId, string? name)
    {
        var ex = Assert.Throws<EntityNameException>(() => EntityNames.CheckApplication(storedId, name, Stored))!;

        Assert.That(ex.Kind, Is.EqualTo(EntityNameErrorKind.Empty));
        Assert.That(ex.Message, Is.EqualTo("The name must not be empty."));
    }

    [TestCase(null, "Billing")]
    [TestCase(null, " bILLING\t")]
    [TestCase("a1", "Billing")]
    public void Taken(string? storedId, string name)
    {
        var ex = Assert.Throws<EntityNameException>(() => EntityNames.CheckApplication(storedId, name, Stored))!;

        Assert.That(ex.Kind, Is.EqualTo(EntityNameErrorKind.Taken));
        Assert.That(ex.Message, Is.EqualTo("An application named \"Billing\" already exists."));
    }

    [Test]
    public void Taken_ByAnOldNameWithASpace_AndAChangedOldDuplicate()
    {
        Assert.Throws<EntityNameException>(() => EntityNames.CheckApplication("a2", "Shop", new (string, string?)[] { ("a2", "Billing"), ("a3", "Shop ") }));
        Assert.Throws<EntityNameException>(() => EntityNames.CheckApplication("a1", "shop", Stored));
    }

    [Test]
    public void ApiKey_TheNameIsTheIdOfTheRow()
    {
        var longName = new string('x', 201);
        var stored = new[] { "shop", "billing ", longName };

        Assert.That(EntityNames.CheckApiKey("shop", "Shop", stored), Is.EqualTo("Shop"));
        Assert.That(EntityNames.CheckApiKey("billing ", "billing ", stored), Is.EqualTo("billing "));
        Assert.That(EntityNames.CheckApiKey(longName, longName, stored), Is.EqualTo(longName));
        Assert.That(EntityNames.CheckApiKey(null, new string('y', 200) + " ", stored), Has.Length.EqualTo(200));

        var taken = Assert.Throws<EntityNameException>(() => EntityNames.CheckApiKey("shop", "Billing", stored))!;
        Assert.That(taken.Message, Is.EqualTo("An API key named \"billing \" already exists."));
        var tooLong = Assert.Throws<EntityNameException>(() => EntityNames.CheckApiKey(null, new string('y', 201), stored))!;
        Assert.That(tooLong.Kind, Is.EqualTo(EntityNameErrorKind.TooLong));
    }

    [Test]
    public void Environment_HasItsOwnMessage()
    {
        var ex = Assert.Throws<EntityNameException>(() => EntityNames.CheckEnvironment(null, "test", new (string, string?)[] { ("e1", "Test") }))!;

        Assert.That(ex.Message, Is.EqualTo("An environment named \"Test\" already exists."));
    }
}
