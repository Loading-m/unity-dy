using Fenghuo.Server.Services;
using Fenghuo.Shared.Engine;
using Fenghuo.Shared.Protocol;
using NUnit.Framework;

namespace Fenghuo.Tests;

[TestFixture]
public sealed class RoomGiftNamesTests
{
    private static UnifiedEvent Label(string name = "新礼物") => new()
    {
        AdapterId = "dyhub", Type = "gift", ConnectionEpoch = 3, RoomId = "123",
        User = new() { Id = "test" }, Gift = new() { GiftName = name }
    };

    [TestCase("ok", true)]
    [TestCase("gift_unmapped", true)]
    [TestCase("gift_disabled", true)]
    [TestCase("gift_requires_nation", true)]
    [TestCase("match_settled", true)]
    [TestCase("user_blocked", false)]
    [TestCase("duplicate_event_id", false)]
    [TestCase("invalid_gift", false)]
    public void NamesDoNotImplySettlement(string reason, bool discover)
    {
        var index = new RoomGiftNames();
        var result = new EventIngestionDecision { Accepted = reason == "ok", Reason = reason };
        Assert.That(index.Observe(Label(" Thuglife "), result, "123", 3), Is.EqualTo(discover));
        Assert.That(index.Observe(Label("THUGLIFE"), result, "123", 3), Is.False);
        Assert.That(index.ForRoom("123"), Is.EqualTo(discover ? new[] { "Thuglife" } : Array.Empty<string>()));
        Assert.That(index.ForRoom("321"), Is.Empty);
    }

    [Test]
    public void IgnoreDrillsOldConnectionsAndOtherRooms()
    {
        var index = new RoomGiftNames();
        var ok = new EventIngestionDecision { Accepted = true };
        var ev = Label();
        Assert.That(index.Observe(ev,ok,"321",3), Is.False);
        Assert.That(index.Observe(ev,ok,"123",4), Is.False);
        ev.AdapterId = ev.Platform = "mock";
        Assert.That(index.Observe(ev,ok,"123",3), Is.False);
        ev = Label();
        ev.RoomId = "local_room";
        Assert.That(index.Observe(ev,ok,"local_room",3), Is.False);
        Assert.That(index.Observe(Label(" \t"),ok,"123",3), Is.False);
        Assert.That(index.ForRoom("123"), Is.Empty);
        Assert.That(index.Observe(Label(),ok,"123",3), Is.True);
        var snapshot = index.ForRoom("123");
        snapshot[0] = "改名";
        ev = Label("另一款");
        ev.RoomId = "321";
        Assert.That(index.Observe(ev,ok,"321",3), Is.True);
        Assert.That(index.ForRoom("123"), Is.EqualTo(new[] { "新礼物" }));
        Assert.That(index.ForRoom("321"), Is.EqualTo(new[] { "另一款" }));
    }
}
