using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;
using pote.Config.Admin.Api.Auth;
using pote.Config.Admin.Api.Changes;

namespace pote.Config.UnitTests.Changes;

/// <summary>The Proposed Change store (spec: Proposed Change → Store; task 08 step 1).</summary>
[TestFixture]
public class ProposedChangeStoreTests
{
    private static readonly Guid TokenA = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");
    private static readonly Guid TokenB = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000002");

    private ManualTimeProvider _time = null!;
    private TokenEvents _events = null!;
    private ProposedChangeStore _sut = null!;

    [SetUp]
    public void SetUp()
    {
        _time = new ManualTimeProvider();
        _events = new TokenEvents(NullLogger<TokenEvents>.Instance);
        _sut = new ProposedChangeStore(_time, _events);
    }

    [TearDown]
    public void TearDown() => _sut.Dispose();

    private DateTime Now => _time.GetUtcNow().UtcDateTime;

    private static ProposedChange Change(ChangeOwner owner) => new()
    {
        Owner = owner, Kind = ProposedChangeKind.Change, Mode = CalculatorMode.Agent, Fingerprint = "f", ExpectedVersion = 1
    };

    [Test]
    public void Add_SetsRandom128BitHexId_AndAbsoluteTtl()
    {
        var a = _sut.Add(Change(ChangeOwner.Token(TokenA, "g1")));
        var b = _sut.Add(Change(ChangeOwner.Token(TokenA, "g1")));

        StringAssert.IsMatch("^[0-9a-f]{32}$", a.ChangeId);
        Assert.AreNotEqual(a.ChangeId, b.ChangeId);
        Assert.That(a.CreatedUtc, Is.EqualTo(Now).Within(TimeSpan.FromSeconds(5)));
        Assert.AreEqual(a.CreatedUtc + TimeSpan.FromMinutes(15), a.ExpiresUtc);
        Assert.AreEqual(2, _sut.Count);
    }

    [Test]
    public void Add_MoreThan20ForOneOwner_DropsTheOldestOfThatOwner_OtherOwnersKept()
    {
        var a = ChangeOwner.Token(TokenA, "g1");
        var b = ChangeOwner.Token(TokenB, "g1");
        var ofB = _sut.Add(Change(b));
        var ofA = Enumerable.Range(0, ProposedChangeStore.MaxPendingPerOwner + 2).Select(_ => _sut.Add(Change(a))).ToList();

        Assert.AreEqual(ProposedChangeStore.MaxPendingPerOwner + 1, _sut.Count);
        Assert.IsNull(_sut.TryConsume(ofA[0].ChangeId, a, Now), "oldest dropped");
        Assert.IsNull(_sut.TryConsume(ofA[1].ChangeId, a, Now), "second oldest dropped");
        Assert.IsNotNull(_sut.TryConsume(ofA[2].ChangeId, a, Now));
        Assert.IsNotNull(_sut.TryConsume(ofA[^1].ChangeId, a, Now));
        Assert.IsNotNull(_sut.TryConsume(ofB.ChangeId, b, Now), "another owner's change is kept");
    }

    [Test]
    public void MaxPendingPerOwner_Is20()
    {
        Assert.AreEqual(20, ProposedChangeStore.MaxPendingPerOwner);
    }

    [Test]
    public void TryConsume_Owner_GetsTheChangeOnce()
    {
        var owner = ChangeOwner.Token(TokenA, "g1");
        var added = _sut.Add(Change(owner));

        var first = _sut.TryConsume(added.ChangeId, owner, Now);
        var second = _sut.TryConsume(added.ChangeId, owner, Now);

        Assert.AreEqual(added, first);
        Assert.IsNull(second);
    }

    [Test]
    public void TryConsume_UnknownId_Null()
    {
        Assert.IsNull(_sut.TryConsume("0123456789abcdef0123456789abcdef", ChangeOwner.Token(TokenA, "g1"), Now));
    }

    [Test]
    public void TryConsume_AnotherToken_Null_AndTheChangeIsGone()
    {
        var added = _sut.Add(Change(ChangeOwner.Token(TokenA, "g1")));

        Assert.IsNull(_sut.TryConsume(added.ChangeId, ChangeOwner.Token(TokenB, "g1"), Now));
        Assert.IsNull(_sut.TryConsume(added.ChangeId, ChangeOwner.Token(TokenA, "g1"), Now), "consumed whatever the result");
    }

    [Test]
    public void TryConsume_AnotherGeneration_Null()
    {
        var added = _sut.Add(Change(ChangeOwner.Token(TokenA, "g1")));

        Assert.IsNull(_sut.TryConsume(added.ChangeId, ChangeOwner.Token(TokenA, "g2"), Now));
    }

    [Test]
    public void TryConsume_AnotherOwnerKindWithTheSameId_Null()
    {
        var added = _sut.Add(Change(ChangeOwner.User(TokenA)));

        Assert.IsNull(_sut.TryConsume(added.ChangeId, new ChangeOwner(OwnerKind.Token, TokenA.ToString(), null), Now));
    }

    [Test]
    public void TryConsume_UserOwner_AnySessionOfTheUser()
    {
        var added = _sut.Add(Change(ChangeOwner.User(TokenA)));

        Assert.IsNotNull(_sut.TryConsume(added.ChangeId, ChangeOwner.User(TokenA), Now));
    }

    [Test]
    public void TryConsume_AfterExpiry_Null()
    {
        var owner = ChangeOwner.Token(TokenA, "g1");
        var added = _sut.Add(Change(owner));

        Assert.IsNull(_sut.TryConsume(added.ChangeId, owner, added.ExpiresUtc));
    }

    [Test]
    public void TryConsume_JustBeforeExpiry_Succeeds()
    {
        var owner = ChangeOwner.Token(TokenA, "g1");
        var added = _sut.Add(Change(owner));

        Assert.IsNotNull(_sut.TryConsume(added.ChangeId, owner, added.ExpiresUtc.AddTicks(-1)));
    }

    [Test]
    public void TryConsume_Parallel_ExactlyOneWins()
    {
        var owner = ChangeOwner.Token(TokenA, "g1");
        for (var round = 0; round < 50; round++)
        {
            var added = _sut.Add(Change(owner));
            var wins = new ConcurrentBag<ProposedChange>();
            Parallel.For(0, 16, _ =>
            {
                var got = _sut.TryConsume(added.ChangeId, owner, Now);
                if (got != null)
                    wins.Add(got);
            });
            Assert.AreEqual(1, wins.Count, $"round {round}");
        }
    }

    [Test]
    public void TokenInvalidated_DropsThatTokensChanges_Only()
    {
        var a1 = _sut.Add(Change(ChangeOwner.Token(TokenA, "g1")));
        var a2 = _sut.Add(Change(ChangeOwner.Token(TokenA, "g1")));
        var b = _sut.Add(Change(ChangeOwner.Token(TokenB, "g1")));

        _events.RaiseTokenInvalidated(TokenA);

        Assert.IsNull(_sut.TryConsume(a1.ChangeId, ChangeOwner.Token(TokenA, "g1"), Now));
        Assert.IsNull(_sut.TryConsume(a2.ChangeId, ChangeOwner.Token(TokenA, "g1"), Now));
        Assert.IsNotNull(_sut.TryConsume(b.ChangeId, ChangeOwner.Token(TokenB, "g1"), Now));
    }

    [Test]
    public void ChangeAddedAfterInvalidation_WithTheOldGeneration_CannotBeConsumedWithTheNewGeneration()
    {
        // A preview that was in flight during a Regenerate stores its change after the event.
        _events.RaiseTokenInvalidated(TokenA);
        var late = _sut.Add(Change(ChangeOwner.Token(TokenA, "old")));

        Assert.IsNull(_sut.TryConsume(late.ChangeId, ChangeOwner.Token(TokenA, "new"), Now));
    }

    [Test]
    public void DropForOwner_DropsOnlyThatOwner()
    {
        var user = _sut.Add(Change(ChangeOwner.User(TokenA)));
        var token = _sut.Add(Change(ChangeOwner.Token(TokenA, "g1")));

        _sut.DropForOwner(OwnerKind.User, TokenA.ToString());

        Assert.IsNull(_sut.TryConsume(user.ChangeId, ChangeOwner.User(TokenA), Now));
        Assert.IsNotNull(_sut.TryConsume(token.ChangeId, ChangeOwner.Token(TokenA, "g1"), Now));
    }

    [Test]
    public void Sweep_RemovesExpiredChanges_KeepsLiveOnes()
    {
        var owner = ChangeOwner.Token(TokenA, "g1");
        _sut.Add(Change(owner));
        _time.Advance(TimeSpan.FromMinutes(10));
        var live = _sut.Add(Change(owner));
        _time.Advance(TimeSpan.FromMinutes(6));

        _sut.Sweep();

        Assert.AreEqual(1, _sut.Count);
        Assert.IsNotNull(_sut.TryConsume(live.ChangeId, owner, Now));
    }

    [Test]
    public void Dispose_UnsubscribesFromTokenEvents()
    {
        _sut.Dispose();

        Assert.DoesNotThrow(() => _events.RaiseTokenInvalidated(TokenA));
    }
}
