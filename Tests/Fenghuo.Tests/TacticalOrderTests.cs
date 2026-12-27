using Fenghuo.Shared.Engine;
using Fenghuo.Shared.Models;
using Fenghuo.Shared.Protocol;
using NUnit.Framework;

namespace Fenghuo.Tests;

[TestFixture]
public sealed class TacticalOrderTests
{
    private BattleEngine engine = null!;
    [SetUp]
    public void Reset() => engine = new BattleEngine();
    private NationState Country(NationId id) => engine.GetSnapshot().Nations.Single(n => n.Id == id);
    private PlayerProfile Player(string id) => engine.GetAllPlayers().Single(p => p.Uid == id);
    private List<VisualActionEvent> Cues => engine.GetSnapshot().RecentVisualEvents;
    private EventIngestionDecision Input(string uid, string command, int likes = 0) =>
        engine.ProcessUnifiedEvent(new UnifiedEvent
        {
            User = new EventUser { Id = uid, Nickname = uid }, Type = likes > 0 ? "like" : "comment",
            Content = command, LikeCount = likes
        }, bypassAdapterCheck: true);
    private void Fill(string uid)
    {
        Input(uid, "", 50);
        Input(uid, "", 50);
    }

    [Test]
    public void AwardFirstJoinOncePerMatchAndNeverPretendALockedSwitchSucceeded()
    {
        engine.StartNewMatch(GameModeType.DualAlliance);
        Input("q", "齐");
        int reports = engine.GetAllReports().Count;
        int visuals = Cues.Count;
        var duplicate = Input("q", "加入齐国");
        Assert.That(duplicate.Accepted, Is.True);
        Assert.That(duplicate.Reason, Is.EqualTo("already_joined"));
        Assert.That(Cues.Count, Is.EqualTo(visuals));
        Assert.That(engine.GetAllReports().Count, Is.EqualTo(reports));
        Input("q", "楚");
        Assert.That(Country(NationId.Qi).ActivePlayers, Is.Zero);
        Assert.That(Country(NationId.Chu).ActivePlayers, Is.EqualTo(1));
        Assert.That(engine.GetAllReports().Last().Value, Is.Zero);
        Assert.That(Player("q").MatchMerit, Is.EqualTo(10));
        engine.ForceStartFighting();
        visuals = Cues.Count;
        var denied = Input("q", "赵");
        Assert.That(denied.Accepted, Is.False);
        Assert.That(denied.Reason, Is.EqualTo("nation_switch_locked"));
        Assert.That(Cues.Count, Is.EqualTo(visuals));
        Assert.That(Player("q").NationId, Is.EqualTo(NationId.Chu));
        engine.Config.AllowMidMatchNationSwitch = true;
        Assert.That(Input("q", "赵").Accepted, Is.True);
        Assert.That(Player("q").NationId, Is.EqualTo(NationId.Zhao));
        Assert.That(Player("q").MatchMerit, Is.EqualTo(10));
        engine.StartNewMatch(GameModeType.OneSiegeThree, skipPrep: true);
        Input("q", "燕");
        Assert.That(Player("q").MatchMerit, Is.EqualTo(10));
        Assert.That(engine.GetAllReports().Last().Value, Is.EqualTo(10));
    }

    [Test]
    public void OrdersCanChangeButMeritAndDrummingAreOncePerPlayerPerRound()
    {
        engine.StartNewMatch(GameModeType.DualAlliance, skipPrep: true);
        Input("q", "令1");
        Input("q", "冲锋");
        Assert.That(Cues.Last().ActionType, Is.EqualTo("DrumBeat"));
        Assert.That(Cues.Last().Amount, Is.EqualTo(4));
        foreach (var text in new[] { "令1", "令2", "令3", "防守", "守城", "集火", "布阵" })
            Input("q", text);
        Assert.That(Player("q").CurrentLane, Is.EqualTo(3));
        Assert.That(Player("q").Stance, Is.EqualTo("Defend"));
        Assert.That(Player("q").MatchMerit, Is.EqualTo(7));
        Assert.That(Cues.Count(c => c.ActionType == "DrumBeat"), Is.EqualTo(1));
        Assert.That(Cues.Any(c => c.ActionType is "ShieldDome" or "CavalryCharge"), Is.False);
        Assert.That(Country(NationId.Qi).WarDrumEnergy, Is.EqualTo(4));
        Input("b", "齐");
        Input("b", "防守");
        Assert.That(Country(NationId.Qi).WarDrumEnergy, Is.EqualTo(8));
        engine.SettleCombatRound();
        long before = Player("q").MatchMerit;
        Input("q", "令2");
        Input("q", "防守");
        Assert.That(Player("q").MatchMerit, Is.EqualTo(before + 7));
        Assert.That(Country(NationId.Qi).WarDrumEnergy, Is.EqualTo(4));
        engine.StartNewMatch(GameModeType.DualAlliance);
        Input("q", "令3");
        Input("q", "冲锋");
        Assert.That(Player("q").MatchMerit, Is.EqualTo(7));
    }

    [Test]
    public void OnlyCrossingFullEnergyTriggersABurstAndItNeverAddsMorale()
    {
        engine.ForceStartFighting();
        Input("q", "", 50);
        Input("q", "", 48);
        long merit = Player("q").MatchMerit;
        Input("q", "进攻");
        Assert.That(Cues.Last().ActionType, Is.EqualTo("WarDrumBurst"));
        Assert.That(Cues.Last().Amount, Is.EqualTo(2));
        Assert.That(Cues.Last().BannerText, Does.Not.Contain("士气"));
        Input("q", "", 10);
        Input("q", "", 10);
        Assert.That(Cues.Count(c => c.ActionType == "WarDrumBurst"), Is.EqualTo(1));
        Assert.That(Player("q").MatchMerit, Is.EqualTo(merit + 3 + 2 + 2));
        Assert.That(Country(NationId.Qi).Morale, Is.Zero);
        Assert.That(Country(NationId.Qi).WarDrumEnergy, Is.EqualTo(100));
        engine.SettleCombatRound();
        Input("q", "", 50);
        Assert.That(Cues.Count(c => c.ActionType == "WarDrumBurst"), Is.EqualTo(2));
        Assert.That(Cues.Last().Amount, Is.EqualTo(15));
    }

    [TestCase(GameModeType.ThreeSiegeOne)]
    [TestCase(GameModeType.DualAlliance)]
    public void EqualDrumsCancelAndEitherSideCanBenefit(GameModeType mode)
    {
        int Push(bool attack, bool defend)
        {
            engine.StartNewMatch(mode, skipPrep: true);
            Input("q", "齐");
            Input("z", "赵");
            if (attack) Fill("q");
            if (defend) Fill("z");
            return engine.SettleCombatRound().PushAmount;
        }
        int baseline = Push(false, false);
        Assert.That(Push(true, false), Is.GreaterThan(baseline));
        Assert.That(Push(false, true), Is.LessThan(baseline));
        Assert.That(Push(true, true), Is.EqualTo(baseline));
        Assert.That(Country(NationId.Qi).WarDrumEnergy, Is.EqualTo(85));
        Assert.That(Country(NationId.Zhao).WarDrumEnergy, Is.EqualTo(85));
        Assert.That(BattleEngine.CalculateLanePush(2, 2, 0, 0, 0, 0, 2),
            Is.EqualTo(BattleEngine.CalculateLanePush(2, 2, 0, 0, 0, 0, .25)));
    }

    [TestCase(GameModeType.FourSeals)]
    [TestCase(GameModeType.DiplomacyWar)]
    public void SealDrumUsesOnlyTheDeployedForceWithATenPercentLimit(GameModeType mode)
    {
        engine.StartNewMatch(mode, skipPrep: true);
        Input("q", "齐");
        Input("z", "赵");
        Fill("q");
        Fill("z");
        Assert.That(engine.SettleCombatRound().PushAmount, Is.Zero);
        Assert.That(Country(NationId.Zhao).WarDrumEnergy, Is.EqualTo(85));
        Fill("q");
        Assert.That(engine.SettleCombatRound().PushAmount, Is.EqualTo(25));
        Assert.That(Country(NationId.Qi).SealScore, Is.EqualTo(25));
        Assert.That(engine.GetSnapshot().Strongholds.Where(h => h.LaneIndex != 1).All(h => h.OwnerNation == null));
        engine.StartNewMatch(mode, skipPrep: true);
        for (int n = 0; n < 10; n++) Input("q" + n, "齐");
        for (int n = 0; n < 11; n++) Input("c" + n, "楚");
        Fill("q0");
        Assert.That(engine.SettleCombatRound().PushAmount, Is.Zero);
    }

    [Test]
    public void JointDefenceSpendsFifteenWhenArmyIsPresent()
    {
        engine.StartNewMatch(GameModeType.OneSiegeThree, skipPrep: true);
        Input("q", "齐");
        Input("z", "赵");
        Fill("z");
        engine.SettleCombatRound();
        Assert.That(engine.LastRound!.PushAmount, Is.LessThan(BattleEngine.CalculateLanePush(1, 1, 0, 0)));
        Assert.That(Country(NationId.Zhao).WarDrumEnergy, Is.EqualTo(85));
    }

    [TestCase(GameModeType.DualAlliance)]
    [TestCase(GameModeType.ThreeSiegeOne)]
    [TestCase(GameModeType.FourSeals)]
    [TestCase(GameModeType.DiplomacyWar)]
    [TestCase(GameModeType.DuelSiege)]
    [TestCase(GameModeType.OneSiegeThree)]
    public void EmptyArmyCannotApplyStoredDrums(GameModeType mode)
    {
        engine.StartNewMatch(mode, skipPrep: true);
        Input("q", "齐");
        Fill("q");
        engine.SetPlayerBlocked("q", true);
        Assert.That(engine.SettleCombatRound().PushAmount, Is.Zero);
        Assert.That(Country(NationId.Qi).WarDrumEnergy, Is.EqualTo(100));
        Assert.That(Country(NationId.Qi).SealScore, Is.Zero);
        Assert.That(Country(NationId.Qi).ConvoyProgress, Is.Zero);
    }

    [Test]
    public void DrumsDoNotDrainOnTheRoadOrWhileClearingAndDrainOnceAcrossThreeSeals()
    {
        engine.ForceStartFighting();
        Input("q", "齐");
        Fill("q");
        engine.AdjustStrongholdHp("qinglandu", 0);
        engine.SettleCombatRound();
        Assert.That(Country(NationId.Qi).WarDrumEnergy, Is.EqualTo(100));
        Assert.That(engine.ConfirmMarchArrival(engine.BattleId, 2), Is.True);
        engine.SettleCombatRound();
        Assert.That(Country(NationId.Qi).WarDrumEnergy, Is.EqualTo(100));
        Assert.That(engine.ConfirmOuterClear(engine.BattleId, 0), Is.True);
        engine.SettleCombatRound();
        Assert.That(Country(NationId.Qi).WarDrumEnergy, Is.EqualTo(85));
        for (int hit = 1; hit <= 4; hit++)
        {
            for (int i = 0; i < 3; i++) engine.TickOneSecond();
            Assert.That(engine.ConfirmRamImpact(engine.BattleId, hit), Is.True);
        }
        Assert.That(engine.ConfirmMarchArrival(engine.BattleId, 3), Is.True);
        engine.SettleCombatRound();
        Assert.That(Country(NationId.Qi).WarDrumEnergy, Is.EqualTo(70));
    }
}
