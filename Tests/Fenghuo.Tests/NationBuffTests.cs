using System.Text.Json;
using Fenghuo.Shared.Engine;
using Fenghuo.Shared.Models;
using Fenghuo.Shared.Protocol;
using NUnit.Framework;

namespace Fenghuo.Tests;

// The battle clock and inputs are local values. No running provider, client or database.
[TestFixture]
public sealed class NationBuffTests
{
    private readonly JsonSerializerOptions web = new(JsonSerializerDefaults.Web);
    private BattleEngine b = null!;
    private long clock;
    private const string Speed = "玫瑰", Strike = "比心";
    private NationState Nation(NationId id = NationId.Qi) => b.GetSnapshot().Nations.Single(n => n.Id == id);
    private VisualActionEvent Last => b.GetSnapshot().RecentVisualEvents.Last(e => e.GiftCount > 0);
    private GiftRule SpeedRule => b.GiftRules.Single(r => r.Id == "g_rose");
    private GiftRule StrikeRule => b.GiftRules.Single(r => r.Id == "g_heartstrike");

    [SetUp]
    public void Reset()
    {
        clock = 1_900_000_000_000;
        b = new BattleEngine(enableGiftBands: false, copyNationSnapshots: true);
    }

    private void Begin(GameModeType mode = GameModeType.DualAlliance, bool skipPrep = true)
    {
        b.StartNewMatch(mode, skipPrep);
        Join("first", "齐");
        Join("second", "齐");
        Join("other", "赵");
    }

    private void Join(string uid, string name) => Assert.That(b.ProcessUnifiedEvent(new UnifiedEvent
    {
        User = new EventUser { Id = uid }, Timestamp = clock, Content = name
    }, true).Accepted, Is.True);

    private EventIngestionDecision Receive(string name, string uid = "first", int count = 1, int price = 0) =>
        b.ProcessUnifiedEvent(new UnifiedEvent
        {
            Type = "gift", User = new EventUser { Id = uid }, Timestamp = clock,
            Gift = new GiftPayload { GiftName = name, RepeatCount = count, DiamondValue = price }
        }, true);

    private VisualActionEvent Gift(string name, string uid = "first", int count = 1)
    {
        Assert.That(Receive(name, uid, count).Accepted, Is.True);
        return Last;
    }

    private void Advance(int seconds)
    {
        for (int i = 0; i < seconds; i++) b.TickOneSecond(clock += 1000);
    }

    private static void Effect(NationState n, int speed = 0, int heavy = 0, double speedValue = .12, double heavyValue = .08)
    {
        Assert.That((n.AttackSpeedSeconds, n.AttackSpeedBonus), Is.EqualTo((speed, speed > 0 ? speedValue : 0d)));
        Assert.That((n.HeavyStrikeSeconds, n.HeavyStrikeBonus), Is.EqualTo((heavy, heavy > 0 ? heavyValue : 0d)));
    }

    [TestCase(GameModeType.DualAlliance)]
    [TestCase(GameModeType.ThreeSiegeOne)]
    [TestCase(GameModeType.FourSeals)]
    [TestCase(GameModeType.DiplomacyWar)]
    [TestCase(GameModeType.DuelSiege)]
    [TestCase(GameModeType.OneSiegeThree)]
    public void BuffsArePerArmyAndSymmetricInEveryMode(GameModeType mode)
    {
        b.EnableFieldAuthority();
        Begin(mode);
        SpeedRule.TriggerBroadcast = StrikeRule.TriggerBroadcast = false;
        var before = JsonSerializer.Serialize(b.GetSnapshot().Strongholds);
        foreach (var r in new[] { SpeedRule, StrikeRule })
        {
            r.DamageValue = r.ShieldOrHealValue = 1000;
            r.InstantClearOption = true;
            r.GateAttack = "Aim";
            r.GateDefense = "Stone";
        }
        var speed = Gift(Speed, count: 52);
        Assert.That(speed.ActionType, Is.EqualTo("AttackSpeed"));
        Assert.That(speed.GiftDisplayName, Is.EqualTo("玫瑰 · 刀枪加速"));
        Assert.That(speed.UnitType, Is.EqualTo(UnitType.AttackSpeed));
        Assert.That(speed.SuppressGiftBanner, Is.True);
        Effect(Nation(), 10);
        Effect(Nation(NationId.Chu));
        Effect(Nation(NationId.Zhao));
        var heavy = Gift(Strike, "other", 52);
        Assert.That(heavy.ActionType, Is.EqualTo("HeavyStrike"));
        Assert.That(heavy.GiftDisplayName, Is.EqualTo("比心 · 全军强击"));
        Assert.That(heavy.UnitType, Is.EqualTo(UnitType.HeavyStrike));
        Assert.That(heavy.SuppressGiftBanner, Is.True);
        Effect(Nation(NationId.Zhao), 0, 8);
        Gift(Strike);
        Gift(Speed, "other");
        Effect(Nation(), 10, 8);
        Effect(Nation(NationId.Zhao), 10, 8);
        Effect(Nation(NationId.Yan));
        var after = b.GetSnapshot();
        Assert.That(JsonSerializer.Serialize(after.Strongholds), Is.EqualTo(before));
        Assert.That(after.Nations.All(n => n.Morale == 0 && n.GuardSeconds == 0 &&
            n.ConvoyProgress == 0 && n.SealScore == 0 && n.MatchDamage == 0 && n.MatchDefense == 0), Is.True);
        Assert.That(after.RecentVisualEvents.Count(v => v.GiftCount > 0), Is.EqualTo(4));
        Assert.That(after.RecentVisualEvents.Where(v => v.GiftCount > 0).All(v =>
            v.MoraleGain == 0 && v.Amount == 0 && v.TargetStrongholdId == null && v.InfantryCount == 0), Is.True);
        Assert.That(b.GetAllReports().Any(r => r.EventType == "seal_support"), Is.False);
    }

    [Test]
    public void SameKindRefreshesWithoutStackingAndClocksFreezeOnPause()
    {
        Begin();
        Gift(Speed);
        Gift(Strike);
        var old = Nation();
        Advance(2);
        Effect(Nation(), 8, 6);
        Effect(old, 10, 8);
        Assert.That(Gift(Speed).ActionType, Is.EqualTo("GiftSalute"));
        Assert.That(Gift(Strike).ActionType, Is.EqualTo("GiftSalute"));
        Effect(Nation(), 8, 6);
        Gift(Speed, "second", 10);
        Effect(Nation(), 10, 6);
        b.PauseMatch();
        Advance(100);
        Assert.That(Gift(Strike, "second").ActionType, Is.EqualTo("GiftSalute"));
        Effect(Nation(), 10, 6);
        b.ResumeMatch();
        Gift(Strike, "second");
        Effect(Nation(), 10, 8);
        Advance(8);
        Effect(Nation(), 2, 0);
        Advance(2);
        Effect(Nation());
    }

    [Test]
    public void LimitsAreSafeForLegacyConfigAndMalformedValues()
    {
        var defaults = JsonSerializer.Deserialize<GameConfig>("{}", web)!;
        Assert.That(defaults.AttackSpeedEnabled && defaults.HeavyStrikeEnabled, Is.True);
        Assert.That((defaults.AttackSpeedBonus, defaults.AttackSpeedSeconds), Is.EqualTo((.12, 10)));
        Assert.That((defaults.HeavyStrikeBonus, defaults.HeavyStrikeSeconds), Is.EqualTo((.08, 8)));
        Effect(JsonSerializer.Deserialize<NationState>("{}", web)!);
        var cfg = JsonSerializer.Deserialize<GameConfig>(
            """{"attackSpeedBonus":12,"attackSpeedSeconds":60,"heavyStrikeBonus":800,"heavyStrikeSeconds":200}""", web)!;
        b.UpdateConfig(cfg);
        Begin();
        Gift(Speed);
        Gift(Strike);
        Effect(Nation(), 10, 8);
        cfg.AttackSpeedBonus = double.PositiveInfinity;
        cfg.HeavyStrikeBonus = double.NaN;
        cfg.AttackSpeedSeconds = cfg.HeavyStrikeSeconds = -5;
        b.UpdateConfig(cfg);
        Assert.That((cfg.AttackSpeedBonus, cfg.AttackSpeedSeconds, cfg.HeavyStrikeBonus, cfg.HeavyStrikeSeconds),
            Is.EqualTo((0d, 0, 0d, 0)));
        Effect(Nation());
        Assert.That(Receive(Speed, "second").Reason, Is.EqualTo("gift_disabled"));
        Assert.That(Receive(Strike, "second").Reason, Is.EqualTo("gift_disabled"));
        Effect(Nation());
    }

    [Test]
    public void BuffWireIncludesOnlyTheMatchingPairAndNeverReplaysAnOldEffect()
    {
        Begin(skipPrep: false);
        JsonElement Wire(VisualActionEvent ev) => JsonSerializer.SerializeToElement(ev, web);
        var prep = Wire(Gift(Strike));
        Assert.That(prep.GetProperty("actionType").GetString(), Is.EqualTo("GiftSalute"));
        Assert.That(prep.GetProperty("giftDisplayName").GetString(), Is.EqualTo(Strike));
        Assert.That(prep.TryGetProperty("heavyStrikeSeconds", out _), Is.False);
        Effect(Nation());
        b.ForceStartFighting();
        var heavy = Wire(Gift(Strike));
        Assert.That(heavy.GetProperty("heavyStrikeSeconds").GetInt32(), Is.EqualTo(8));
        Assert.That(heavy.GetProperty("heavyStrikeBonus").GetDouble(), Is.EqualTo(.08));
        Assert.That(heavy.TryGetProperty("attackSpeedSeconds", out _), Is.False);
        var speed = Wire(Gift(Speed));
        Assert.That(speed.GetProperty("attackSpeedSeconds").GetInt32(), Is.EqualTo(10));
        Assert.That(speed.GetProperty("attackSpeedBonus").GetDouble(), Is.EqualTo(.12));
        Assert.That(speed.TryGetProperty("heavyStrikeBonus", out _), Is.False);
        Advance(3);
        var plain = Wire(Gift("热气球"));
        Assert.That(plain.TryGetProperty("attackSpeedBonus", out _), Is.False);
        Assert.That(plain.TryGetProperty("heavyStrikeBonus", out _), Is.False);
        var wire = JsonSerializer.SerializeToElement(Nation(), web);
        Assert.That(wire.GetProperty("attackSpeedSeconds").GetInt32(), Is.EqualTo(7));
        Assert.That(wire.GetProperty("heavyStrikeSeconds").GetInt32(), Is.EqualTo(5));
        Effect(wire.Deserialize<NationState>(web)!, 7, 5);
    }

    [Test]
    public void LowerLimitsClipExistingEffectsButIncreasingOrReEnablingNeverCreatesOne()
    {
        Begin();
        Gift(Speed);
        Gift(Strike);
        b.UpdateConfig(new GameConfig
        {
            AttackSpeedBonus = .06, AttackSpeedSeconds = 5, HeavyStrikeBonus = .03, HeavyStrikeSeconds = 4
        });
        Effect(Nation(), 5, 4, .06, .03);
        Advance(1);
        b.UpdateConfig(new GameConfig());
        Effect(Nation(), 4, 3, .06, .03);
        SpeedRule.Enabled = false;
        b.UpdateGiftRules(b.GiftRules);
        Effect(Nation(), 0, 3, heavyValue: .03);
        StrikeRule.Enabled = false;
        b.UpdateGiftRules(b.GiftRules);
        b.UpdateConfig(new GameConfig());
        Assert.That(b.Config.HeavyStrikeEnabled || b.Config.AttackSpeedEnabled, Is.False);
        Effect(Nation());
        Assert.That(Receive(Strike, "second").Reason, Is.EqualTo("gift_disabled"));
        SpeedRule.Enabled = true;
        b.UpdateGiftRules(b.GiftRules);
        Effect(Nation());
        Gift(Speed, "second");
        Effect(Nation(), 10);
        SpeedRule.Enabled = false;
        b.UpdateGiftRules(b.GiftRules);
        Effect(Nation());
        Assert.That(Receive(Speed).Reason, Is.EqualTo("gift_disabled"));
    }

    [Test]
    public void AStableMappingSurvivesRenamingButNeverFollowsAnotherRoleOrWallOrder()
    {
        Begin();
        SpeedRule.GiftName = "试验甲";
        StrikeRule.GiftName = "试验乙";
        b.UpdateGiftRules(b.GiftRules);
        Assert.That(Gift(SpeedRule.GiftName).GiftDisplayName, Is.EqualTo("试验甲 · 刀枪加速"));
        Assert.That(Gift(StrikeRule.GiftName).GiftDisplayName, Is.EqualTo("试验乙 · 全军强击"));
        Effect(Nation(), 10, 8);
        SpeedRule.UnitType = StrikeRule.UnitType = UnitType.Archer;
        SpeedRule.GateAttack = "Aim";
        StrikeRule.GateDefense = "Timber";
        b.UpdateGiftRules(b.GiftRules);
        Effect(Nation());
        b.AdjustStrongholdHp("qinglandu", 0);
        Assert.That(Receive(SpeedRule.GiftName, "second").Reason, Is.EqualTo("gift_disabled"));
        Assert.That(Receive(StrikeRule.GiftName, "other").Reason, Is.EqualTo("gift_disabled"));
        Effect(Nation());
        Effect(Nation(NationId.Zhao));
    }

    [Test]
    public void OriginalCavalryAndMarshalNoLongerTriggerArmyBuffs()
    {
        Begin();
        Assert.That(Gift("墨镜").ActionType, Is.EqualTo("CavalryCharge"));
        Assert.That(Gift("Thuglife", "other").ActionType, Is.EqualTo("CavalryCharge"));
        var general = Gift("跑车");
        Assert.That(general.ActionType, Is.EqualTo("GeneralEntrance"));
        Assert.That(general.MoraleGain, Is.EqualTo(30));
        Effect(Nation());
        Effect(Nation(NationId.Zhao));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void NoImplicitRecruitmentOrPriceFallbackBeforeJoining(bool bands)
    {
        b = new BattleEngine(enableGiftBands: bands);
        Assert.That(Receive(Speed, price:1200).Reason, Is.EqualTo("gift_requires_nation"));
        b.TickOneSecond();
        Assert.That(b.RemainingSeconds, Is.EqualTo(60));
        b.ForceStartFighting();
        Assert.That(Receive(Strike, price:1).Reason, Is.EqualTo("gift_requires_nation"));
        Assert.That(b.GetAllPlayers(), Is.Empty);
        Assert.That(b.GetSnapshot().RecentVisualEvents, Is.Empty);
        Join("first", "齐");
        Assert.That(Receive(Speed,price:1200).Accepted, Is.True);
        Assert.That(Last.ActionType, Is.EqualTo("AttackSpeed"));
        Assert.That(Receive(Strike, price:1).Accepted, Is.True);
        Assert.That(Last.ActionType, Is.EqualTo("HeavyStrike"));
        Assert.That(Nation().ActivePlayers, Is.EqualTo(1));
        Effect(Nation(),10,8);
        b.StartNewMatch(GameModeType.OneSiegeThree, skipPrep:true);
        Assert.That(Receive(Speed).Reason, Is.EqualTo("gift_requires_nation"));
        Assert.That(Nation().ActivePlayers, Is.Zero);
        Effect(Nation());
        SpeedRule.Enabled = false;
        Assert.That(Receive(Speed, price: 1200).Reason, Is.EqualTo("gift_disabled"));
        StrikeRule.GiftName = "改名";
        Assert.That(Receive(Strike, price: 1).Accepted, Is.False);
        Assert.That(b.GetSnapshot().Nations.Sum(n=>n.ActivePlayers), Is.Zero);
    }

    [Test]
    public void UnlistedBandFallbackNeverGrantsNamedEffects()
    {
        b = new BattleEngine(enableGiftBands: true, copyNationSnapshots: true);
        Begin();
        Assert.That(Receive("非绑定甲", price: 100).Accepted, Is.True);
        Assert.That(Last.ActionType, Is.EqualTo("CavalryCharge"));
        Assert.That(Receive("非绑定乙", price: 1200).Accepted, Is.True);
        Assert.That(Last.ActionType, Is.EqualTo("GeneralEntrance"));
        Effect(Nation());
    }

    [Test]
    public void EmptyArmySettlementNewBattleAndRestorationCannotCarryEffects()
    {
        Begin();
        Gift(Speed);
        Gift(Strike, "other");
        b.SetPlayerBlocked("first", true);
        Effect(Nation(), 10);
        b.SetPlayerBlocked("second", true);
        Effect(Nation());
        Effect(Nation(NationId.Zhao), 0, 8);
        var saved = b.GetSnapshot().Nations;
        b.StartNewMatch(GameModeType.OneSiegeThree);
        Effect(Nation(NationId.Zhao));
        b.HydratePersistentState(new GameConfig(), [], [], saved);
        Effect(Nation(NationId.Zhao));
        Join("other", "赵");
        b.ForceStartFighting();
        Gift(Speed, "other");
        Gift(Strike, "other");
        Effect(Nation(NationId.Zhao), 10, 8);
        b.CompleteMatch("终场", []);
        Effect(Nation(NationId.Zhao));
    }
}
