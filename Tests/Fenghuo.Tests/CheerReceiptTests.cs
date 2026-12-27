using System.Text.Json;
using Fenghuo.Shared.Engine;
using Fenghuo.Shared.Models;
using Fenghuo.Shared.Protocol;
using NUnit.Framework;

namespace Fenghuo.Tests;

// Direct in-memory engine values only. This fixture has no socket, provider,
// service, database, renderer or connection to any viewer.
[TestFixture]
public sealed class CheerReceiptTests
{
    private const string Room = "7301";
    private BattleEngine _game = null!;
    private BattleSnapshot State => _game.GetSnapshot();
    private CheerReceipt Last => State.RecentCheers[^1];

    [SetUp]
    public void Begin()
    {
        _game = new(false, copyNationSnapshots: true);
        _game.SelectLiveSource("dyhub", 1, Room);
    }

    private static UnifiedEvent Packet(string kind, string text = "", int count = 1, string id = "v") =>
        new() { AdapterId = "dyhub", Platform = "douyin", RoomId = Room, Type = kind,
            User = new() { Id = id, Nickname = "秋风" },
            Content = kind == "comment" ? text : null, LikeCount = kind == "like" ? count : 0,
            Gift = kind == "gift" ? new() { GiftName = text, RepeatCount = count, DiamondValue = 1200 } : null };

    private EventIngestionDecision Deliver(UnifiedEvent packet) => _game.ProcessUnifiedEvent(packet);

    private void Join() => Assert.That(Deliver(Packet("comment", "齐")).Accepted, Is.True);

    [TestCase(false)]
    [TestCase(true)]
    public void LiveCheeringNeverPicksANationOrInfersTheEffectFromPrice(bool legacyPriceTable)
    {
        _game = new(legacyPriceTable);
        _game.SelectLiveSource("dyhub", 1, Room);
        foreach (string name in new[] { "小心心", "跑车", "玫瑰", "比心", "嘉年华", "未知礼物" })
        {
            var r = Deliver(Packet("gift", name, 3));
            Assert.That(r.Accepted, Is.False);
            Assert.That(r.CheerRecorded, Is.True);
            Assert.That(Last.Reason, Is.EqualTo(name == "未知礼物" ? "gift_unmapped" : "gift_requires_nation"));
        }
        Assert.That(Deliver(Packet("like", count: 72)).CheerRecorded);
        Assert.That(Deliver(Packet("comment", "令2")).CheerRecorded);
        Assert.That(Deliver(Packet("comment", "加油呀！")).CheerRecorded);
        Assert.That((State.CheerTotal, State.CheerGifts, State.CheerLikes, State.CheerComments),
            Is.EqualTo((92L, 18L, 72L, 2L)));
        Assert.That(_game.GetAllPlayers(), Is.Empty);
        Assert.That(State.Nations.All(n => n.ActivePlayers == 0 && n.MarshalGranted == 0));
        Assert.That(State.RecentVisualEvents, Is.Empty);
        _game.TickOneSecond();
        Assert.That(State.RemainingSeconds, Is.EqualTo(_game.Config.PrepDurationSeconds));

        Join();
        _game.ForceStartFighting();
        var unknown = Deliver(Packet("gift", "另一个未配置"));
        Assert.That(unknown.Reason, Is.EqualTo("gift_unmapped"));
        Assert.That(unknown.CheerRecorded);
        Assert.That(State.RecentVisualEvents.Any(x => x.GiftCount > 0), Is.False);
    }

    [Test]
    public void CooldownPauseAndStockHaveIndependentTruthfulOutcomes()
    {
        Join();
        Deliver(Packet("gift", "跑车", 2));
        Assert.That(Last.Reason, Is.EqualTo("preparing"));
        Deliver(Packet("gift", "嘉年华", 3));
        Assert.That(Last.Reason, Is.EqualTo("stored"));
        _game.ForceStartFighting();
        Deliver(Packet("gift", "跑车"));
        Assert.That(Last.Reason, Is.EqualTo("order"));
        Deliver(Packet("gift", "跑车", 7));
        Assert.That(Last.Reason, Is.EqualTo("cooldown"));
        _game.PauseMatch();
        Deliver(Packet("gift", "小心心", 4));
        Assert.That(Last.Reason, Is.EqualTo("paused"));
        Deliver(Packet("gift", "嘉年华", 9));
        Assert.That(Last.Reason, Is.EqualTo("stored"));
        Assert.That(State.Nations.Single(n => n.Id == NationId.Qi).MarshalGranted, Is.EqualTo(12));
        Assert.That(State.CheerGifts, Is.EqualTo(26));
        Assert.That(State.RecentVisualEvents.Count(v => v.ActionType == "GeneralEntrance"), Is.EqualTo(1));
        _game.ResumeMatch();
        Deliver(Packet("gift", "玫瑰", 2));
        Assert.That(Last.Reason, Is.EqualTo("buff"));
        _game.GiftRules.Single(r => r.Id == "g_heartstrike").Enabled = false;
        var off = Deliver(Packet("gift", "比心", 3));
        Assert.That(off.CheerRecorded && !off.Accepted);
        Assert.That(Last.Reason, Is.EqualTo("gift_disabled"));
        Assert.That(State.CheerGifts, Is.EqualTo(31));
    }

    [Test]
    public void ComboReceiptsCountOnlyThePositiveDeltaAndDoNotUseTroopOrMeritCaps()
    {
        Join();
        _game.ForceStartFighting();
        var rule = _game.GiftRules.Single(r => r.Id == "g_beer");
        rule.TriggerBroadcast = false;
        var once = Packet("gift", "大啤酒");
        once.Gift!.GroupId = "A";
        Deliver(once);
        Assert.That(Deliver(once).CheerRecorded, Is.False);
        foreach (int count in new[] { 3, 3, 2, 5, 105 })
        {
            var p = Packet("gift", "大啤酒", count);
            p.Gift!.GroupId = "A";
            Deliver(p);
        }
        var snapshot = State;
        Assert.That(snapshot.RecentCheers.Where(x => x.Kind == "gift").Select(x => x.Units),
            Is.EqualTo(new[] { 1, 2, 2, 100 }));
        Assert.That(snapshot.CheerGifts, Is.EqualTo(105));
        Assert.That(snapshot.RecentVisualEvents.Last().InfantryCount, Is.EqualTo(12));
        Assert.That(snapshot.RecentVisualEvents.Last().SuppressGiftBanner);
        Assert.That(Last.Reason, Is.EqualTo("order"));
        Deliver(Packet("like", count: 100));
        Deliver(Packet("like", count: 100));
        Deliver(Packet("like", count: 10));
        Assert.That(Last.Reason, Is.EqualTo("capped"));
        Assert.That(State.CheerLikes, Is.EqualTo(210));
        Assert.That(State.Nations.Single(n => n.Id == NationId.Qi).WarDrumEnergy, Is.EqualTo(100));
        Assert.That(snapshot.CheerLikes, Is.Zero);
        Assert.That(snapshot.RecentCheers[^1].Kind, Is.EqualTo("gift"));
    }

    [TestCase(0,0)]
    [TestCase(1,1)]
    [TestCase(999999,99)]
    [TestCase(int.MaxValue,int.MaxValue)]
    public void OrdinaryViewerHasFreeMeritAndTheSamePositiveUnitsRegardlessOfPriceOrLevel(int price,int level)
    {
        Join();
        _game.ForceStartFighting();
        var user = _game.GetAllPlayers().Single();
        Assert.That(user.OfficeTitle,Is.Null);
        Assert.That(user.MatchMerit,Is.EqualTo(10));
        Deliver(Packet("comment","令2"));
        Assert.That(user.MatchMerit,Is.EqualTo(14));
        Deliver(Packet("like",count:20));
        Assert.That(user.MatchMerit,Is.EqualTo(18));
        var p = Packet("gift","小心心",3);
        p.User!.PayLevel = level;
        p.Gift!.DiamondValue = price;
        Assert.That(Deliver(p).CheerRecorded);
        Assert.That(user.MatchMerit,Is.EqualTo(33));
        Assert.That(State.CheerGifts,Is.EqualTo(3));
        Assert.That(State.CheerTotal,Is.EqualTo(25));
        Assert.That(State.RecentVisualEvents[^1].InfantryCount,Is.EqualTo(3));
        Assert.That(Last.Units,Is.EqualTo(3));
        Assert.That(Last.Reason,Is.EqualTo("order"));
    }

    [Test]
    public void FullFortCountsTheItemWithoutInventingAnotherShield()
    {
        Assert.That(Deliver(Packet("comment","赵")).Accepted);
        _game.ForceStartFighting();
        for (int i=0;i<10;i++)
        {
            var guard=Packet("gift","礼花筒");
            guard.Timestamp=1_800_000_000_000+i*10_000L;
            Assert.That(Deliver(guard).CheerRecorded);
        }
        var fort = State.Strongholds.Single(h=>h.Id=="qinglandu");
        Assert.That(fort.Shield, Is.EqualTo(fort.MaxHp));
        Assert.That(Last.Reason, Is.EqualTo("capped"));
        Assert.That(Last.Units, Is.EqualTo(1));
        Assert.That(State.CheerGifts, Is.EqualTo(10));
        Assert.That(State.RecentVisualEvents.Last().Amount, Is.Zero);
    }

    [Test]
    public void FinalStandingsRemainImmutableUntilNewBattleResetsAllCheers()
    {
        Join();
        Deliver(Packet("gift", "嘉年华", 10));
        Assert.That(_game.CompleteMatch("终场", [NationId.Qi]));
        var before = State;
        var profile = _game.GetAllPlayers().Single();
        var merits = (profile.MatchMerit, profile.PermanentMerit, profile.SeasonMerit);
        foreach (var packet in new[] { Packet("like", count: 26), Packet("gift", "嘉年华", 8),
                                        Packet("comment", "令1"), Packet("comment", "精彩") })
        {
            Assert.That(Deliver(packet).CheerRecorded);
            Assert.That(Last.Reason, Is.EqualTo("match_settled"));
        }
        Assert.That(State.CheerTotal - before.CheerTotal, Is.EqualTo(36));
        Assert.That(State.Nations.All(n => n.MarshalGranted == 0 && n.MarshalConsumed == 0));
        Assert.That(State.RecentVisualEvents.Count, Is.EqualTo(before.RecentVisualEvents.Count));
        Assert.That((profile.MatchMerit, profile.PermanentMerit, profile.SeasonMerit), Is.EqualTo(merits));
        Assert.That(State.WinnerSummary, Is.EqualTo(before.WinnerSummary));
        _game.StartNewMatch(GameModeType.DuelSiege);
        Assert.That(State.RecentCheers, Is.Empty);
        Assert.That(State.CheerTotal, Is.Zero);
        Deliver(Packet("gift", "小心心"));
        Assert.That(Last.Sequence, Is.EqualTo(1));
        Assert.That(Last.Reason, Is.EqualTo("gift_requires_nation"));
    }

    [Test]
    public void EmptyInvisibleWrongSourceAndBlockedInputsCannotGetAcknowledged()
    {
        var wrong = Packet("gift", "热气球");
        wrong.RoomId = "1001";
        var stale = Packet("like");
        stale.ConnectionEpoch = 0;
        var blank = Packet("comment", "你好", id: "\u200b");
        var noId = Packet("gift", "比心");
        noId.EventId = "\u200b";
        var events = new[] { wrong, stale, blank, noId, Packet("comment", " \u200b\u2060\u3000"),
            Packet("comment", "\u3164\u2800\ufeff\u0301"), Packet("comment", "\n"),
            Packet("comment", "齐\r\n楚"), Packet("comment", "齐\u2028"),
            Packet("like", count: -1), Packet("like", count: 0), Packet("gift", "小心心", 0),
            Packet("gift", "\u200b"), Packet("gift", "热气球\n"), Packet("gift", " ", 5) };
        foreach (var invalid in events)
        {
            var r = Deliver(invalid);
            Assert.That(r.Accepted || r.CheerRecorded, Is.False, $"bad {invalid.Type}: {r.Reason}");
        }
        Assert.That(_game.LiveLocked, Is.False);
        Assert.That(State.CheerTotal, Is.Zero);
        Join();
        Assert.That(_game.SetPlayerBlocked("v", true), Is.True);
        Assert.That(Deliver(Packet("gift", "小心心")).CheerRecorded, Is.False);
        Assert.That(State.CheerTotal, Is.EqualTo(1));
    }

    [Test]
    public void FastMixedFeedPreservesCountsRecentDonorsAndOnlyASafeShortName()
    {
        for (int i=0;i<23;i++) Deliver(Packet("gift", "旁观", 3));
        Parallel.For(0, 150, i => Deliver(Packet("comment", "观众原文"+i)));
        var current = Packet("comment", "此段不可上屏", id: "private-uid");
        current.User!.Nickname = "\n\u202e<风>\u200b  🌙0123456789012🌸";
        Deliver(current);
        Assert.That(Last.Nickname, Does.StartWith("风🌙"));
        Assert.That(Last.Nickname.Length, Is.LessThanOrEqualTo(16));
        Assert.That(Last.Nickname, Does.Not.Contain("\ufffd"));
        Assert.That(State.CheerTotal, Is.EqualTo(220));
        Assert.That(State.RecentCheers, Has.Length.EqualTo(16));
        Assert.That(State.RecentCheers.Where(x => x.Kind == "gift").Select(x => x.Sequence),
            Is.EqualTo(Enumerable.Range(16, 8).Select(x => (long)x)));
        var wire = JsonSerializer.Serialize(State.RecentCheers, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.That(wire, Does.Not.Contain("private-uid"));
        var latest = JsonDocument.Parse(wire).RootElement.EnumerateArray().Last();
        Assert.That(latest.EnumerateObject().Select(x => x.Name),
            Is.EquivalentTo(new[]{"sequence", "timestampMs", "kind", "units", "nickname", "reason"}));
        var more = Packet("gift", "旁观", int.MaxValue);
        more.User!.Nickname = "\u200b";
        Deliver(more);
        Assert.That(Last.Nickname, Is.EqualTo("观众"));
        Assert.That(State.CheerGifts, Is.EqualTo(69L+int.MaxValue));
    }
}
