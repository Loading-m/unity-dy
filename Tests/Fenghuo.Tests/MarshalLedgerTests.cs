using System.Text.Json;
using Fenghuo.Shared.Engine;
using Fenghuo.Shared.Models;
using Fenghuo.Shared.Protocol;
using NUnit.Framework;

namespace Fenghuo.Tests;

// In-process fixtures only. The game supplies a cumulative receipt at impact.
[TestFixture]
public sealed class MarshalLedgerTests
{
    private sealed class Clock : TimeProvider
    {
        public long Ms = 1_820_000_000_000;
        public override long TimestampFrequency => 1000;
        public override long GetTimestamp() => Ms;
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.FromUnixTimeMilliseconds(Ms);
    }

    private BattleEngine game = null!;
    private Clock clock = null!;
    private int serial;
    private NationState Qi => game.GetSnapshot().Nations.Single(n => n.Id == NationId.Qi);
    private NationState Zhao => game.GetSnapshot().Nations.Single(n => n.Id == NationId.Zhao);

    [SetUp]
    public void Prepare()
    {
        game = new BattleEngine(false, copyNationSnapshots:true);
        clock = new Clock();
        game.EnableRuntimeFieldClock(clock);
    }

    private void Join(string uid, string nation = "齐") => Assert.That(game.ProcessUnifiedEvent(new UnifiedEvent
    {
        User = new EventUser { Id = uid, Nickname = uid }, Content = nation
    }, true).Accepted);

    private EventIngestionDecision Store(string uid, int count, string combo = "", string? eventId = null) =>
        game.ProcessUnifiedEvent(new UnifiedEvent
        {
            AdapterId = "dyhub", Type = "gift", EventId = eventId ?? $"grant-{Interlocked.Increment(ref serial)}",
            User = new EventUser { Id = uid, Nickname = uid }, Timestamp = clock.Ms,
            Gift = new GiftPayload { GiftName = GiftRuleNames.Carnival, GroupId = combo,
                RepeatCount = count, ComboCount = int.MaxValue }
        }, true);

    private bool Receipt(long? qi, long? zhao = null, long? sample = null, string? battle = null,
        int? round = null, int area = 1)
    {
        var nations = Enum.GetValues<NationId>().ToDictionary(id => id, id =>
            new FieldStrength(id is NationId.Qi or NationId.Zhao ? 1 : 0, 0, [0,0,0], 0,
                id == NationId.Qi ? qi : id == NationId.Zhao ? zhao : null));
        game.ReceiveRuntimeField(battle ?? game.BattleId, round ?? game.RoundNumber, area,
            sample ?? ++clock.Ms, nations, out var changed);
        return changed;
    }

    [TestCase(GameModeType.DuelSiege)]
    [TestCase(GameModeType.DualAlliance)]
    [TestCase(GameModeType.OneSiegeThree)]
    [TestCase(GameModeType.ThreeSiegeOne)]
    [TestCase(GameModeType.FourSeals)]
    [TestCase(GameModeType.DiplomacyWar)]
    public void FifoSurvivesHistoryEvictionDisconnectAndAreaChangesAcrossAllModes(GameModeType mode)
    {
        game.StartNewMatch(mode);
        Assert.That(game.GetSnapshot().MarshalLedger);
        Join("first"); Join("next"); Join("other", "赵");
        Assert.That(Store("first", 4).Accepted);
        Assert.That(Store("next", 2).Accepted);
        Assert.That(Store("other", 9).Accepted);
        for (int i=0; i<47; i++) Assert.That(Store("next", 1).Accepted);
        var saved = Qi;
        Assert.That(game.GetSnapshot().RecentVisualEvents.Any(x => x.UserUid == "first"), Is.False);
        Assert.That((saved.MarshalGranted, saved.MarshalConsumed), Is.EqualTo((53L,0L)));
        var wire = JsonSerializer.SerializeToElement(game.GetSnapshot(), new JsonSerializerOptions(JsonSerializerDefaults.Web));
        var head = wire.GetProperty("nations").EnumerateArray().Single(n => n.GetProperty("id").GetString() == "Qi")
            .GetProperty("marshalNext");
        Assert.That((head.GetProperty("nickname").GetString(), head.GetProperty("marshalGranted").GetInt64()),
            Is.EqualTo(("first",4L)));
        Assert.That(Receipt(1,1), Is.False); // preparing
        game.ForceStartFighting();
        Assert.That(Receipt(3,1,area:3));
        Assert.That((Qi.MarshalNext!.UserUid, Zhao.MarshalNext!.UserUid), Is.EqualTo(("first","other")));
        game.DisconnectRuntimeField();
        Assert.That(Receipt(0,0), Is.False); // fresh game starts from zero
        Assert.That(Receipt(4,0,area:4));
        Assert.That((Qi.MarshalNext!.UserUid, Qi.MarshalNext.MarshalGranted), Is.EqualTo(("next",6L)));
        Assert.That((saved.MarshalNext!.UserUid, saved.MarshalConsumed), Is.EqualTo(("first",0L)));
        Assert.That((Qi.MarshalConsumed, Zhao.MarshalConsumed), Is.EqualTo((4L,1L)));
        Assert.That(Receipt(53,9));
        Assert.That(Qi.MarshalNext, Is.Null);
        Assert.That(Zhao.MarshalNext, Is.Null);
        Assert.That(Store("first", 3).Accepted);
        Assert.That((Qi.MarshalNext!.MarshalGranted, Qi.MarshalConsumed), Is.EqualTo((56L,53L)));
    }

    [Test]
    public void LargeRealRepeatDeltaAndDifferentDonorsDoNotOverflowOrReplay()
    {
        Join("one"); Join("two");
        Assert.That(Store("one", 2, "A").EffectiveGiftDelta, Is.EqualTo(2));
        Assert.That(Store("one", int.MaxValue, "A").EffectiveGiftDelta, Is.EqualTo(int.MaxValue - 2));
        Assert.That(Store("one", 3, "A").Accepted, Is.False);
        Assert.That(Store("two", int.MaxValue, "A", "same-id").Accepted);
        Assert.That(Store("one", 1, eventId:"same-id").Reason, Is.EqualTo("duplicate_event_id"));
        Assert.That(Qi.MarshalGranted, Is.EqualTo(2L * int.MaxValue));
        Assert.That(game.GetAllPlayers().All(p=>p.MatchMerit == 10L + 400L*int.MaxValue));
        game.ForceStartFighting();
        Assert.That(Receipt(int.MaxValue));
        Assert.That((Qi.MarshalNext!.Nickname, Qi.MarshalNext.MarshalGranted), Is.EqualTo(("two",2L * int.MaxValue)));
        Assert.That(Receipt(2L * int.MaxValue));
        Assert.That(Store("one", 2, eventId:"same-id").Accepted, Is.False);
        Assert.That(Qi.MarshalNext, Is.Null);
    }

    [Test]
    public void PausedReceiptsMustPredateThePauseAndCannotUseNewTickets()
    {
        Join("one");
        Store("one", 3);
        game.ForceStartFighting();
        clock.Ms += 30;
        var instant = clock.Ms;
        game.PauseMatch();
        Store("one", 5);
        clock.Ms += 50;
        Assert.That(Receipt(1,sample:instant-3));
        Assert.That(Receipt(5,sample:instant-2), Is.False);
        Assert.That(Receipt(2,sample:instant+1), Is.False);
        game.ResumeMatch();
        Assert.That(Receipt(3,sample:instant+5), Is.False);
        Assert.That((Qi.MarshalGranted, Qi.MarshalConsumed), Is.EqualTo((8L,1L)));
        Assert.That(Receipt(4));
        Assert.That(Qi.MarshalNext!.MarshalGranted, Is.EqualTo(8L));
    }

    [Test]
    public void LegacyStaleOverdrawAndCrossMatchReceiptsCannotDepleteStock()
    {
        Join("viewer");
        game.ForceStartFighting();
        Store("viewer", 12);
        Assert.That(Receipt(2));
        var before = clock.Ms;
        Assert.That(Receipt(3,sample:before), Is.False);
        Assert.That(Receipt(3,round:game.RoundNumber + 1), Is.False);
        Assert.That(Receipt(13), Is.False);
        Assert.That(Receipt(null), Is.False);
        Assert.That(Receipt(-1), Is.False);
        Assert.That(Receipt(1), Is.False);
        Assert.That(Receipt(3,sample:clock.Ms+501), Is.False);
        clock.Ms += 3000;
        Assert.That(Receipt(3,sample:clock.Ms-2500), Is.False);
        Assert.That(Qi.MarshalConsumed, Is.EqualTo(2L));
        var prior = game.BattleId;
        Assert.That(game.CompleteMatch("结束", [NationId.Qi]));
        Assert.That(Store("viewer", 8).Reason, Is.EqualTo("match_settled"));
        Assert.That(Receipt(3), Is.False);
        Assert.That((Qi.MarshalGranted, Qi.MarshalConsumed), Is.EqualTo((0L,0L)));
        Assert.That(Qi.MarshalNext, Is.Null);
        game.StartNewMatch(GameModeType.DuelSiege,skipPrep:true);
        Join("viewer");
        Store("viewer", 5);
        Assert.That(Receipt(3,battle:prior), Is.False);
        Assert.That((Qi.MarshalGranted, Qi.MarshalConsumed), Is.EqualTo((5L,0L)));
        Assert.That(Receipt(1));
    }

    [Test]
    public void DuelCannotWithdrawANationHoldingChargesAfterItsLastDonorLeaves()
    {
        Join("viewer");
        Assert.That(Store("viewer", 6).Accepted);
        Assert.That(game.ChangePlayerNation("viewer", NationId.Zhao));
        var drop = new Dictionary<NationId,FactionSide> {
            [NationId.Qi]=FactionSide.Neutral, [NationId.Chu]=FactionSide.Attacker };
        Assert.That(game.TrySetNationSides(drop,null,out var receipt,out var reason), Is.False);
        Assert.That((reason,receipt), Is.EqualTo(("duel_nation_occupied",(BattleEngine.OrderReceipt?)null)));
        Assert.That((Qi.ActivePlayers,Qi.Side,Qi.MarshalGranted), Is.EqualTo((0,FactionSide.Attacker,6L)));
        var swap = new Dictionary<NationId,FactionSide> {
            [NationId.Qi]=FactionSide.Defender, [NationId.Zhao]=FactionSide.Attacker };
        Assert.That(game.TrySetNationSides(swap,null,out _,out _));
        Assert.That((Qi.Side,Qi.MarshalGranted), Is.EqualTo((FactionSide.Defender,6L)));
        game.StartNewMatch(GameModeType.DuelSiege);
        Assert.That(game.TrySetNationSides(drop,null,out _,out _));
        Assert.That(Qi.MarshalGranted, Is.Zero);
    }

    [Test]
    public void ChargesBelongToTheNationAndRulesOnlyControlNewGifts()
    {
        Join("viewer");
        Assert.That(Store("viewer", 17).Accepted);
        Assert.That(game.ChangePlayerNation("viewer", NationId.Zhao));
        Assert.That(Store("viewer", 5).Accepted);
        game.GiftRules.Single(r => r.UnitType == UnitType.MarshalSkill).Enabled = false;
        Assert.That(Store("viewer", 20).Reason, Is.EqualTo("gift_disabled"));
        Assert.That((Qi.ActivePlayers, Qi.MarshalGranted, Zhao.MarshalGranted), Is.EqualTo((0,17L,5L)));
        Assert.That(Qi.MarshalNext!.UserUid, Is.EqualTo("viewer"));
    }
}
