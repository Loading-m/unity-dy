using Fenghuo.Shared.Engine;
using Fenghuo.Shared.Models;
using Fenghuo.Shared.Protocol;
using NUnit.Framework;

namespace Fenghuo.Tests;

// In-memory fixtures. No service, socket, streamer accounts or room events.
[TestFixture]
public sealed class FieldOccupationTests
{
    private sealed class Clock : TimeProvider
    {
        public long Ms;
        public override long TimestampFrequency => 1000;
        public override long GetTimestamp() => Ms;
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.FromUnixTimeMilliseconds(Ms);
    }

    private Clock clock = null!;
    private BattleEngine engine = null!;
    private long seq;
    private static FieldStrength Force(int centre = 0, int hits = 0, int left = 0, int right = 0, int away = 0,
        int? pending = 0) => new(centre + left + right + away, hits, [centre, left, right], pending);
    private static Dictionary<NationId, FieldStrength> Roster(FieldStrength qi, FieldStrength? zhao = null) => new()
    {
        [NationId.Qi] = qi, [NationId.Chu] = Force(), [NationId.Yan] = Force(), [NationId.Zhao] = zhao ?? Force()
    };

    [SetUp]
    public void Start()
    {
        engine = new BattleEngine();
        clock = new Clock();
        engine.EnableFieldAuthority(clock);
        seq = -1;
    }

    private void Enlist(GameModeType mode = GameModeType.DualAlliance)
    {
        engine.StartNewMatch(mode, skipPrep: true);
        foreach (var nation in new[] {"齐", "赵"})
            Assert.That(engine.ProcessUnifiedEvent(new UnifiedEvent
            {
                User = new EventUser { Id = nation, Nickname = nation }, Content = nation
            }, bypassAdapterCheck: true).Accepted, Is.True);
    }

    private VisualActionEvent Support(string name, string nation = "齐")
    {
        Assert.That(engine.ProcessUnifiedEvent(new UnifiedEvent
        {
            Type = "gift", User = new EventUser { Id = nation, Nickname = nation },
            Gift = new GiftPayload { GiftName = name, RepeatCount = 1 }
        }, bypassAdapterCheck: true).Accepted, Is.True);
        return engine.GetSnapshot().RecentVisualEvents.Last();
    }

    private StrongholdState Active => engine.GetSnapshot().Strongholds.First(h => h.Status == StrongholdStatus.Active);
    private StrongholdState Hold(string id) => engine.GetSnapshot().Strongholds.Single(h => h.Id == id);
    private void Observe(FieldStrength qi, FieldStrength? zhao = null) =>
        Assert.That(engine.ObserveField(engine.BattleId, engine.RoundNumber, Active.StageOrder, ++seq, Roster(qi, zhao)), Is.True);
    private void Seconds(int count, FieldStrength qi, FieldStrength? zhao = null)
    {
        for (int i = 0; i < count; i++)
        {
            clock.Ms += 500;
            Observe(qi, zhao);
            clock.Ms += 500;
            Observe(qi, zhao);
            engine.TickOneSecond();
        }
    }

    [Test]
    public void NoTelemetryEmptyFieldAndTroopsOnTheRoadNeverYieldDamage()
    {
        Assert.That(engine.ObserveField(engine.BattleId, 0, 1, 0, Roster(Force(1))), Is.False);
        engine.ForceStartFighting();
        Seconds(5, Force(1)); // nobody enlisted in this match
        Assert.That(Active.AttackersPresent, Is.Zero);
        Assert.That(Active.CurrentHp, Is.EqualTo(Active.MaxHp));
        Enlist();
        for (int i = 0; i < 45; i++) engine.TickOneSecond();
        Assert.That(engine.GetSnapshot().FieldReady, Is.False);
        Assert.That(engine.LastRound!.Summary, Does.Contain("等待战场回报"));
        Assert.That(engine.GetAllPlayers().All(p => p.MatchMerit >= 16), Is.True);
        Seconds(20, Force(away: 4), Force(6));
        Seconds(5, Force(hits: 200));
        Assert.That(Active.CurrentHp, Is.EqualTo(Active.MaxHp));
        Assert.That(engine.SettleCombatRound().PushAmount, Is.Zero);
        Assert.That(engine.GetSnapshot().FieldReady, Is.True);
    }

    [Test]
    public void InvalidOrReorderedSamplesCannotReplaceOrExtendEvidence()
    {
        Enlist();
        var units = Roster(Force(3), Force(4));
        bool Accept(long s, int stage = 1) => engine.ObserveField(engine.BattleId, 0, stage, s, units);
        Assert.That(Accept(3), Is.True);
        units[NationId.Qi].Camps[0] = 0;
        Assert.That(Accept(3), Is.False);
        Assert.That(Accept(2), Is.False);
        Assert.That(Accept(4, 2), Is.False);
        Assert.That(engine.ObserveField("previous", 0, 1, 4, units), Is.False);
        Assert.That(engine.ObserveField(engine.BattleId, 1, 1, 4, units), Is.False);
        clock.Ms = 2000;
        foreach (var bad in new[] {
            new FieldStrength(1, 0, [2,0,0]), new FieldStrength(1, 0, [-1,0,0]),
            new FieldStrength(1, -1, [1,0,0]), new FieldStrength(1, 0, [1]),
            Force(left: 1), Force(2049)
        })
        {
            units[NationId.Qi] = bad;
            Assert.That(Accept(4), Is.False);
        }
        units.Remove(NationId.Qi);
        Assert.That(Accept(4), Is.False);
        var copy = Active;
        Assert.That(copy.AttackersPresent, Is.EqualTo(3));
        Assert.That(copy.DefendersPresent, Is.EqualTo(4));
        clock.Ms = 2500;
        Assert.That(engine.GetSnapshot().FieldReady, Is.False);
        Assert.That(Active.AttackersPresent, Is.Zero);
        Assert.That(copy.AttackersPresent, Is.EqualTo(3));
    }

    [Test]
    public void HitsAreDeltasAndCannotBeReplayedAfterSilenceOrAcrossPauses()
    {
        Enlist();
        int hp = Active.CurrentHp;
        Seconds(2, Force(3, 75), Force(2));
        Assert.That(Active.CurrentHp, Is.EqualTo(hp));
        Seconds(1, Force(3, 77), Force(2));
        Assert.That(Active.CurrentHp, Is.EqualTo(hp - 2));
        Seconds(1, Force(3, 62), Force(2));
        Seconds(1, Force(3, 77), Force(2, 900));
        Assert.That(engine.SettleCombatRound().PushAmount, Is.EqualTo(2));
        Assert.That(engine.SettleCombatRound().PushAmount, Is.Zero);
        Observe(Force(3, 82), Force(2));
        engine.PauseMatch();
        Assert.That(engine.GetSnapshot().FieldReady, Is.False);
        Assert.That(engine.ObserveField(engine.BattleId, engine.RoundNumber, 1, seq + 1, Roster(Force(3))), Is.False);
        engine.ResumeMatch();
        Seconds(1, Force(3, 200), Force(2));
        Observe(Force(3, 205), Force(2));
        clock.Ms += 2501;
        engine.TickOneSecond();
        Assert.That(engine.GetSnapshot().FieldReady, Is.False);
        Seconds(1, Force(3, 300), Force(2));
        Observe(Force(3, 400), Force(2));
        engine.LoseField();
        engine.TickOneSecond();
        Assert.That(Active.CurrentHp, Is.EqualTo(hp - 2));
        Assert.That(Active.DefendersPresent, Is.Zero);
        Seconds(1, Force(3, 500), Force(2));
        Seconds(1, Force(3, 5000), Force(2));
        Assert.That(Active.CurrentHp, Is.EqualTo(hp - 5));
    }

    [TestCase(GameModeType.DuelSiege)]
    [TestCase(GameModeType.OneSiegeThree)]
    [TestCase(GameModeType.DualAlliance)]
    [TestCase(GameModeType.ThreeSiegeOne)]
    public void LastPointRequiresFourContinuousSecondsEvenAcrossAHeartbeat(GameModeType mode)
    {
        Enlist(mode);
        engine.AdjustStrongholdHp("qinglandu", 0);
        Assert.That(Active.StageOrder, Is.EqualTo(1));
        engine.AdjustStrongholdHp("qinglandu", 1);
        Observe(Force(2));
        Seconds(3, Force(2));
        Assert.That(Active.OccupationSeconds, Is.EqualTo(3));
        Observe(Force(2), Force(1));
        Observe(Force(2, 100), Force(1));
        engine.TickOneSecond();
        Assert.That(Active.CurrentHp, Is.EqualTo(1));
        Assert.That(Active.OccupationSeconds, Is.Zero);
        Observe(Force(2));
        Seconds(3, Force(2));
        Observe(Force());
        Observe(Force(2));
        Seconds(3, Force(2));
        Assert.That(Active.StageOrder, Is.EqualTo(1));
        engine.SettleCombatRound();
        Seconds(1, Force(2));
        Assert.That(Active.StageOrder, Is.EqualTo(2));
        Assert.That(Active.AwaitingMarch && Active.AwaitingClearance, Is.True);
        Assert.That(engine.GetSnapshot().FieldReady, Is.False);
    }

    [TestCase(GameModeType.DuelSiege)]
    [TestCase(GameModeType.OneSiegeThree)]
    [TestCase(GameModeType.DualAlliance)]
    [TestCase(GameModeType.ThreeSiegeOne)]
    public void QuickFerryCannotFallWhileTheFirstGuardApproaches(GameModeType mode)
    {
        engine.Config.MatchDurationSeconds = 600;
        engine.Config.QinglanduHp = 500;
        Enlist(mode);
        Observe(Force(16), Force(pending:1));
        Seconds(13, Force(16), Force(pending:1));
        Seconds(10, Force(16), Force(away:1));
        Assert.That(Active.WaitingForContact, Is.True);
        Assert.That(Active.CurrentHp, Is.EqualTo(200));
        Assert.That(Active.OccupationSeconds, Is.Zero);
        engine.GiftRules.Single(r => r.Id == "g_order").InstantClearOption = true;
        Support("热气球");
        Assert.That(Active.CurrentHp, Is.EqualTo(1));
        Seconds(1, Force(16), Force(away:1));
        Observe(Force(16), Force(away:1));
        Assert.That(Active.WaitingForContact, Is.False);
        Seconds(3, Force(16), Force(away:1));
        Assert.That(Active.StageOrder, Is.EqualTo(1));
        Seconds(1, Force(16), Force(away:1));
        Assert.That(Active.StageOrder, Is.EqualTo(2));
    }

    [TestCase("attack")]
    [TestCase("defence")]
    [TestCase("empty")]
    public void FirstExchangeOrEmptyApproachEndsFerryProtectionImmediately(string reason)
    {
        Enlist(GameModeType.DuelSiege);
        engine.AdjustStrongholdHp("qinglandu", 1);
        Observe(Force(1, hits:100), Force(away:1, hits:80));
        Seconds(4, Force(1, hits:100), Force(away:1, hits:80));
        Assert.That(Active.WaitingForContact, Is.True);
        var qi = Force(1, hits:reason == "attack" ? 101 : 100);
        var zhao = Force(away:reason == "empty" ? 0 : 1, hits:reason == "defence" ? 81 : 80);
        Observe(qi,zhao);
        Assert.That(Active.WaitingForContact, Is.False);
        Seconds(4, qi,zhao);
        Assert.That(Active.StageOrder, Is.EqualTo(2));
        Assert.That(Active.WaitingForContact, Is.False);
    }

    [Test]
    public void ReinforcementsRemainRealButEvenAClearOrderCannotOwnACamp()
    {
        Enlist();
        int hp = Active.CurrentHp;
        var cue = Support("大啤酒");
        Assert.That(cue.ActionType, Is.EqualTo("SpawnTroop"));
        Assert.That(cue.InfantryCount, Is.EqualTo(3));
        Assert.That(cue.Amount, Is.Zero);
        Observe(Force(away: 1));
        Assert.That(Support("墨镜").Amount, Is.Zero);
        Assert.That(Active.CurrentHp, Is.EqualTo(hp));
        Observe(Force(3), Force(2));
        Assert.That(Support("小心心").Amount, Is.EqualTo(2));
        engine.GiftRules.Single(r => r.Id == "g_order").InstantClearOption = true;
        var general = Support("热气球");
        Assert.That(general.ActionType, Is.EqualTo("GeneralEntrance"));
        Assert.That(general.MoraleGain, Is.EqualTo(30));
        Assert.That(general.Amount, Is.EqualTo(hp - 3));
        Assert.That(Active.CurrentHp, Is.EqualTo(1));
        Assert.That(Support("大啤酒", "赵").Amount, Is.EqualTo(8));
        Assert.That(Active.Shield, Is.EqualTo(8));
        engine.LoseField();
        Assert.That(Support("棒棒糖").Amount, Is.Zero);
        Assert.That(Active.Shield, Is.EqualTo(8));
    }

    private void CrossGate()
    {
        Assert.That(Active.StageOrder, Is.EqualTo(2));
        int hp = Active.CurrentHp;
        Assert.That(engine.ObserveField(engine.BattleId, engine.RoundNumber, 2, ++seq, Roster(Force(3))), Is.False);
        Assert.That(engine.ConfirmOuterClear(engine.BattleId, 0), Is.False);
        Assert.That(engine.ConfirmMarchArrival(engine.BattleId, 2), Is.True);
        Assert.That(engine.ConfirmOuterClear(engine.BattleId, 0), Is.False);
        Observe(Force(), Force(3));
        Assert.That(engine.ConfirmOuterClear(engine.BattleId, 0), Is.False);
        Observe(Force(1));
        engine.LoseField();
        Assert.That(engine.ConfirmOuterClear(engine.BattleId, 0), Is.False);
        Seconds(3, Force(2));
        Assert.That(engine.ConfirmRamImpact(engine.BattleId, 1), Is.False);
        Assert.That(engine.ConfirmOuterClear(engine.BattleId, 0), Is.True);
        Seconds(3, Force());
        Assert.That(engine.ConfirmRamImpact(engine.BattleId, 1), Is.False);
        Assert.That(engine.SettleCombatRound().PushAmount, Is.Zero);
        Assert.That(Active.CurrentHp, Is.EqualTo(hp));
        for (int i = 1; i <= 4; i++)
        {
            Seconds(2, Force(2));
            Assert.That(engine.ConfirmRamImpact(engine.BattleId, i), Is.True);
            Assert.That(engine.ConfirmRamImpact(engine.BattleId, i), Is.False);
        }
        Assert.That(Active.StageOrder, Is.EqualTo(3));
        Assert.That(Active.AwaitingMarch, Is.True);
        Assert.That(engine.ConfirmMarchArrival(engine.BattleId, 3), Is.True);
    }

    private void ReachCamps(GameModeType mode = GameModeType.DualAlliance)
    {
        Enlist(mode);
        Assert.That(engine.GetSnapshot().Strongholds.Select(h => h.DefenseReduction), Is.All.EqualTo(0d));
        engine.AdjustStrongholdHp("qinglandu", 1);
        Observe(Force(1));
        Seconds(4, Force(1));
        CrossGate();
        Assert.That(engine.GetSnapshot().Strongholds.Select(h => h.DefenseReduction), Is.All.EqualTo(0d));
    }

    [TestCase(0, 8)]
    [TestCase(.30, 6)]
    [TestCase(.50, 4)]
    [TestCase(.75, 2)]
    public void LinkedCampReducesOnlyEnemySupportOnceAndNeverDefensiveCover(double fraction, int expected)
    {
        ReachCamps();
        Observe(Force(2), Force(1));
        engine.UpdateConfig(new GameConfig { UnbrokenSealDamageReduction = fraction });
        Assert.That(Active.DefenseReduction, Is.EqualTo(fraction));
        Assert.That(Hold("sanyintai_2").DefenseReduction, Is.Zero);
        Assert.That(Hold("wangqitai").DefenseReduction, Is.Zero);
        int before = Active.CurrentHp;
        Assert.That(Support("大啤酒").Amount, Is.EqualTo(expected));
        Assert.That(Active.CurrentHp, Is.EqualTo(before - expected));
        Assert.That(Support("大啤酒", "赵").Amount, Is.EqualTo(8));
        Assert.That(Active.Shield, Is.EqualTo(8));
        Observe(Force(2), Force(away: 1));
        Assert.That(Active.DefenseReduction, Is.Zero);
        Assert.That(Support("大啤酒").Amount, Is.EqualTo(8));
        Assert.That(Active.Shield, Is.Zero);
    }

    [Test]
    public void LinkedCampHitFractionsCarryAndLastCampLosesProtectionAtTheBreach()
    {
        ReachCamps();
        var rear = Force(1);
        Observe(Force(1), rear);
        int before = Active.CurrentHp;
        Seconds(1, Force(1, 1), rear);
        Assert.That(Active.CurrentHp, Is.EqualTo(before));
        Seconds(1, Force(1, 2), rear);
        Assert.That(Active.CurrentHp, Is.EqualTo(before - 1));
        engine.AdjustStrongholdHp("sanyintai_2", 1);
        engine.AdjustStrongholdHp("sanyintai_3", 1);
        var split = Force(1, 2, left: 1);
        Observe(split, rear);
        Seconds(4, split, rear);
        Assert.That(Hold("sanyintai_2").Status, Is.EqualTo(StrongholdStatus.Breached));
        Assert.That(Active.DefenseReduction, Is.EqualTo(.5));
        split = Force(1, 2, right: 1);
        Observe(split, rear);
        Seconds(4, split, rear);
        Assert.That(Hold("sanyintai_3").Status, Is.EqualTo(StrongholdStatus.Breached));
        Assert.That(Active.DefendersPresent, Is.EqualTo(1));
        Assert.That(Active.DefenseReduction, Is.Zero);
        Seconds(1, Force(1, 4), rear);
        Assert.That(Active.CurrentHp, Is.EqualTo(before - 3));
        Assert.That(Support("大啤酒").Amount, Is.EqualTo(8));
    }

    [Test]
    public void CampDefenseNeverSticksAfterDataExpiresPauseDisconnectOrNewMatch()
    {
        ReachCamps();
        Observe(Force(), Force(1));
        Assert.That(Active.DefenseReduction, Is.EqualTo(.5));
        clock.Ms += 2500;
        Assert.That(Active.DefenseReduction, Is.Zero);
        Observe(Force(1), Force(1));
        engine.PauseMatch();
        Assert.That(Active.DefenseReduction, Is.Zero);
        engine.ResumeMatch();
        Observe(Force(1), Force(1));
        engine.LoseField();
        Assert.That(Active.DefenseReduction, Is.Zero);
        Observe(Force(1), Force(1));
        engine.StartNewMatch(GameModeType.ThreeSiegeOne);
        Assert.That(engine.GetSnapshot().Strongholds.Select(h => h.DefenseReduction), Is.All.EqualTo(0d));
    }

    [Test]
    public void ThreeCampsUseRealZonesWithoutDuplicatingHitsOrRequiringPlayerLaneChanges()
    {
        // Check hit accounting independently from the linked-garrison modifier.
        engine.UpdateConfig(new GameConfig { UnbrokenSealDamageReduction = 0 });
        ReachCamps();
        var guard = Force(1, left: 1, right: 1);
        Seconds(1, guard, guard);
        Seconds(1, guard with { Hits = 3 }, guard);
        Assert.That(engine.LastRound!.PushAmount, Is.EqualTo(3));
        Assert.That(engine.SettleCombatRound().PushAmount, Is.Zero);
        foreach (int id in new[] {1, 2, 3})
        {
            var h = Hold("sanyintai_" + id);
            Assert.That(h.CurrentHp, Is.EqualTo(h.MaxHp - 1));
            engine.AdjustStrongholdHp(h.Id, 1);
        }
        Observe(Force(left: 2));
        Seconds(4, Force(left: 2));
        Assert.That(Hold("sanyintai_2").Status, Is.EqualTo(StrongholdStatus.Breached));
        Assert.That(Hold("sanyintai_3").Status, Is.EqualTo(StrongholdStatus.Active));
        Assert.That(Hold("sanyintai_1").Status, Is.EqualTo(StrongholdStatus.Active));
        Observe(Force(1, right: 1));
        Seconds(4, Force(1, right: 1));
        Assert.That(engine.GetAllPlayers().All(p => p.CurrentLane == 1), Is.True);
        Assert.That(Active.StageOrder, Is.EqualTo(4));
        Assert.That(Active.AwaitingMarch, Is.True);
        Assert.That(engine.ConfirmMarchArrival(engine.BattleId, 4), Is.True);
        Assert.That(engine.Phase, Is.EqualTo(BattlePhase.FinalBattle));
        engine.AdjustStrongholdHp("wangqitai", 1);
        Observe(Force(1));
        Seconds(6, Force(1));
        Assert.That(Active.CurrentHp, Is.EqualTo(1));
        Assert.That(Active.OccupationSeconds, Is.EqualTo(6));
        Seconds(1, Force(1));
        Assert.That(engine.Settled, Is.True);
        Assert.That(engine.GetSnapshot().FieldReady, Is.False);
        Assert.That(engine.GetAllReports().Count(r => r.EventType == "stronghold_breached"), Is.EqualTo(6));
        Assert.That(engine.GetAllReports().Count(r => r.EventType == "settlement"), Is.EqualTo(1));
    }

    private void ReachFlag(GameModeType mode = GameModeType.DualAlliance, bool noDefendingViewer = false)
    {
        ReachCamps(mode);
        if (noDefendingViewer) Assert.That(engine.SetPlayerBlocked("赵", true));
        foreach (var id in new[] { "sanyintai_1", "sanyintai_2", "sanyintai_3" })
            engine.AdjustStrongholdHp(id, 1);
        var force = Force(1, left:1, right:1);
        Observe(force);
        Seconds(4, force);
        Assert.That(Active.StageOrder, Is.EqualTo(4));
        Assert.That(Active.AwaitingMarch, Is.True);
        Assert.That(engine.ObserveField(engine.BattleId, engine.RoundNumber, 4, ++seq, Roster(Force(9))), Is.False);
        Assert.That(engine.ConfirmMarchArrival(engine.BattleId, 4), Is.True);
        Assert.That(engine.GetSnapshot().FieldReady, Is.False);
    }

    [TestCase(GameModeType.DuelSiege,1)]
    [TestCase(GameModeType.ThreeSiegeOne,1)]
    [TestCase(GameModeType.DualAlliance,2)]
    [TestCase(GameModeType.OneSiegeThree,3)]
    public void EachRealPalaceCommanderBlocksCaptureWithoutInventingSpectators(GameModeType mode, int count)
    {
        ReachFlag(mode, true);
        var guard = engine.GetSnapshot().Nations.Where(n=>n.Side == FactionSide.Defender).ToArray();
        Assert.That(guard.Length,Is.EqualTo(count));
        Assert.That(guard.All(n=>n.ActivePlayers==0));
        void Step(Dictionary<NationId,FieldStrength> roster)
        {
            clock.Ms += 1000;
            Assert.That(engine.ObserveField(engine.BattleId,engine.RoundNumber,4,++seq,roster));
            engine.TickOneSecond();
            Assert.That(engine.Settled,Is.False);
            Assert.That(Active.OccupationSeconds,Is.Zero);
        }
        var arriving = Roster(Force(1));
        foreach(var n in guard) arriving[n.Id]=Force(pending:1);
        for (int i=0;i<8;i++) Step(arriving);
        Assert.That(Active.DefendersPresent,Is.Zero);
        foreach(var n in guard) arriving[n.Id]=Force(1);
        Step(arriving);
        Assert.That(Active.DefendersPresent,Is.EqualTo(count));
        foreach(var n in guard)
        {
            var last=Roster(Force(1));
            last[n.Id]=Force(away:1);
            for (int i=0;i<8;i++) Step(last);
        }
        Observe(Force(1));
        Seconds(7,Force(1));
        Assert.That(engine.Settled);
        Assert.That(guard.All(n=>n.ActivePlayers==0 && n.HistoricalWins==0 && n.HistoricalLosses==0));
    }

    private bool SentField(int stage, FieldStrength qi, FieldStrength zhao, long q=0, long z=0)
    {
        clock.Ms+=500;
        var data = Roster(qi,zhao).ToDictionary(p=>p.Key,p=>p.Value with {
            SortieThrough=p.Key==NationId.Qi?q:p.Key==NationId.Zhao?z:0 });
        return engine.ReceiveRuntimeField(engine.BattleId,engine.RoundNumber,stage,clock.Ms,data);
    }

    [Test]
    public void UnconfirmedGateDefenderBlocksClearEvenAfterItsBannerWasEvicted()
    {
        Enlist(GameModeType.DuelSiege);
        engine.AdjustStrongholdHp("qinglandu",1);
        Observe(Force(1));
        Seconds(4,Force(1));
        Assert.That(engine.ConfirmMarchArrival(engine.BattleId,2));
        engine.EnableRuntimeFieldClock(clock);
        SentField(2,Force(2),Force());
        var gift=Support("大啤酒","赵");
        for(int i=0;i<44;i++) Support("棒棒糖");
        var state=engine.GetSnapshot();
        Assert.That(state.RecentVisualEvents.All(e=>e.ActionType=="GateAim" && e.GiftCount==1 && e.Amount==0));
        Assert.That(state.Nations.Single(n=>n.Id==NationId.Qi).PendingSorties,Is.Empty);
        Assert.That(state.Nations.Single(n=>n.Id==NationId.Zhao).PendingSorties.Single().Sequence,Is.EqualTo(gift.Sequence));
        SentField(2,Force(2),Force());
        Assert.That(engine.ConfirmOuterClear(engine.BattleId,state.RecentVisualEvents.Last().Sequence), Is.False);
        SentField(2,Force(2),Force(),z:gift.Sequence);
        Assert.That(engine.ConfirmOuterClear(engine.BattleId,gift.Sequence));
    }

    [Test]
    public void UnclaimedOrQueuedFinalDefenderRequiresFreshSevenSecondsAfterDeployment()
    {
        ReachFlag(GameModeType.DuelSiege);
        engine.EnableRuntimeFieldClock(clock);
        SentField(4,Force(1),Force());
        var gift = Support("跑车","赵");
        void Step(long z, FieldStrength guard)
        {
            SentField(4,Force(1),guard,z:z);
            SentField(4,Force(1),guard,z:z);
            engine.TickIfFieldPresent();
            Assert.That(engine.Settled,Is.False);
        }
        for (int i=0;i<8;i++) Step(0,Force());
        Assert.That(Active.OccupationSeconds,Is.Zero);
        for (int i=0;i<8;i++) Step(gift.Sequence,Force(pending:1));
        Assert.That(Active.OccupationSeconds,Is.Zero);
        Step(gift.Sequence,Force(away:1));
        SentField(4,Force(1),Force(),z:gift.Sequence);
        for (int i=0;i<7;i++) Step(gift.Sequence,Force());
        Assert.That(SentField(4,Force(1),Force(),z:gift.Sequence));
        Assert.That(engine.Settled);
    }

    [Test]
    public void RivalCannotClaimRoutWhileNewAttackersAreStillUndelivered()
    {
        Enlist(GameModeType.DuelSiege);
        engine.EnableRuntimeFieldClock(clock);
        SentField(1,Force(1),Force(1));
        SentField(1,Force(),Force(1,hits:1));
        Assert.That(Counter,Is.EqualTo(45));
        var order=Support("墨镜");
        for(int i=0;i<48;i++)
        {
            SentField(1,Force(),Force(1,hits:1));
            SentField(1,Force(),Force(1,hits:1));
            engine.TickIfFieldPresent();
        }
        Assert.That(Counter,Is.Zero);
        Assert.That(engine.Settled,Is.False);
        SentField(1,Force(pending:1),Force(1),q:order.Sequence);
        Assert.That(Counter,Is.Zero);
        SentField(1,Force(),Force(1),q:order.Sequence);
        Assert.That(Counter,Is.EqualTo(45));
    }

    [TestCase(GameModeType.DuelSiege, 900)]
    [TestCase(GameModeType.OneSiegeThree, 1500)]
    [TestCase(GameModeType.DualAlliance, 5400)]
    [TestCase(GameModeType.ThreeSiegeOne, 600)]
    public void EmptyFortYieldsInSevenBattleSecondsWithoutInventingDamageOrKills(GameModeType mode, int duration)
    {
        engine.Config.MatchDurationSeconds = duration;
        ReachFlag(mode);
        Assert.That(Active.MaxHp, Is.EqualTo(duration * 2));
        engine.AdjustStrongholdHp(Active.Id, Active.MaxHp, shield:10_000);
        Seconds(9, Force(away:3));
        Assert.That(Active.OccupationSeconds, Is.Zero);
        Observe(Force(1));
        for (int second = 1; second <= 6; ++second)
        {
            Seconds(1, Force(1));
            Assert.That(Active.OccupationSeconds, Is.EqualTo(second));
        }
        Assert.That(Active.Shield, Is.GreaterThan(0));
        long damage = engine.GetSnapshot().Nations.Sum(n => n.MatchDamage);
        long kills = engine.GetSnapshot().Nations.Sum(n => n.MatchKills);
        Seconds(1, Force(1));
        Assert.That(engine.Settled, Is.True);
        Assert.That(engine.WinnerSummary, Does.Contain("进攻方"));
        var flag = Hold("wangqitai");
        Assert.That(flag.OwnerNation, Is.EqualTo(NationId.Qi));
        Assert.That(flag.Status, Is.EqualTo(StrongholdStatus.Breached));
        Assert.That(flag.CurrentHp + flag.Shield, Is.Zero);
        Assert.That(engine.GetSnapshot().Nations.Sum(n => n.MatchDamage), Is.EqualTo(damage));
        Assert.That(engine.GetSnapshot().Nations.Sum(n => n.MatchKills), Is.EqualTo(kills));
        Assert.That(engine.GetAllReports().Last(r => r.EventType == "stronghold_breached").Message, Does.Contain("固守7秒"));
        Assert.That(engine.ObserveField(engine.BattleId, engine.RoundNumber, 4, ++seq, Roster(Force(2))), Is.False);
        Assert.That(engine.GetAllReports().Count(r => r.EventType == "settlement"), Is.EqualTo(1));
    }

    [Test]
    public void EveryDefenderReturnOrAttackerWithdrawalResetsTheFlagBetweenTicks()
    {
        ReachFlag();
        Observe(Force(1));
        foreach (var (attack, defence) in new[] {
            (Force(1), Force(away:1)), (Force(1), Force(1)), (Force(away:1), Force()), (Force(), Force()) })
        {
            Seconds(6, Force(1));
            Assert.That(Active.OccupationSeconds, Is.EqualTo(6));
            clock.Ms += 500;
            Observe(attack, defence);
            Assert.That(Active.OccupationSeconds, Is.Zero);
            clock.Ms += 500;
            Observe(Force(1));
            engine.TickOneSecond();
            Assert.That(Active.OccupationSeconds, Is.Zero);
        }
        Seconds(7, Force(1));
        Assert.That(engine.Settled, Is.True);
    }

    [TestCase(GameModeType.DuelSiege)]
    [TestCase(GameModeType.DualAlliance)]
    [TestCase(GameModeType.ThreeSiegeOne)]
    [TestCase(GameModeType.OneSiegeThree)]
    public void RoyalGuardAnywhereAndQueuedReinforcementsPreventBreachAtOneHp(GameModeType mode)
    {
        ReachFlag(mode);
        engine.AdjustStrongholdHp("wangqitai", 1);
        Observe(Force(2), Force(away:1));
        engine.GiftRules.Single(r => r.Id == "g_order").InstantClearOption = true;
        Assert.That(Support("热气球").Amount, Is.Zero);
        Seconds(12, Force(2), Force(away:1));
        Seconds(12, Force(2), Force(pending:1));
        Seconds(12, Force(2), Force(pending:null));
        Assert.That(engine.Settled, Is.False);
        Assert.That(Active.CurrentHp, Is.EqualTo(1));
        Assert.That(Active.OccupationSeconds, Is.Zero);
        Observe(Force(1));
        Seconds(6, Force(1));
        Assert.That(Active.OccupationSeconds, Is.EqualTo(6));
        Support("大啤酒","赵");
        Assert.That(Active.OccupationSeconds, Is.Zero);
        engine.TickOneSecond();
        Assert.That(engine.Settled, Is.False);
        Observe(Force(1));
        Seconds(6, Force(1));
        Support("墨镜","赵");
        Assert.That(Active.OccupationSeconds, Is.Zero);
        Observe(Force(1));
        Seconds(6, Force(1));
        Support("跑车","赵");
        Assert.That(Active.OccupationSeconds, Is.Zero);
        Observe(Force(1));
        Seconds(6, Force(1));
        Assert.That(engine.ProcessUnifiedEvent(new UnifiedEvent
        {
            User = new EventUser { Id = "late", Nickname = "late" }, Content = "赵"
        }, true).Accepted, Is.True);
        Assert.That(Active.OccupationSeconds, Is.Zero);
        Observe(Force(1));
        Seconds(6, Force(1));
        Support("棒棒糖","赵");
        Support("玫瑰","赵");
        Assert.That(Active.OccupationSeconds, Is.EqualTo(6));
        Seconds(1, Force(1));
        Assert.That(engine.WinnerSummary, Does.Contain("齐国").And.Not.Contain("楚国").And.Not.Contain("燕国"));
        Assert.That(engine.GetSnapshot().Nations.Where(n => n.ActivePlayers == 0)
            .All(n => n.HistoricalWins == 0 && n.HistoricalLosses == 0), Is.True);
    }

    [TestCase(GameModeType.DualAlliance)]
    [TestCase(GameModeType.ThreeSiegeOne)]
    public void FallenAlliesShareTheWinButUnrepresentedCountriesDoNot(GameModeType mode)
    {
        ReachFlag(mode);
        Assert.That(engine.ProcessUnifiedEvent(new UnifiedEvent
        {
            User = new EventUser { Id = "ally", Nickname = "ally" }, Content = "楚"
        }, true).Accepted, Is.True);
        var troops = Roster(Force(1));
        troops[NationId.Chu] = Force(away:2);
        Assert.That(engine.ObserveField(engine.BattleId, engine.RoundNumber, 4, ++seq, troops), Is.True);
        Seconds(7, Force(1));
        Assert.That(engine.WinnerSummary, Does.Contain("齐国").And.Contain("楚国").And.Not.Contain("燕国"));
        Assert.That(engine.GetSnapshot().Nations.Where(n => n.HistoricalWins > 0).Select(n => n.Id),
            Is.EquivalentTo(new[]{NationId.Qi,NationId.Chu}));
    }

    private int Counter => engine.GetSnapshot().CounterattackSeconds;
    private void Rout()
    {
        Observe(Force(1, hits:100), Force(1,hits:90));
        Observe(Force(hits:100), Force(1,hits:91));
        Assert.That(Counter, Is.EqualTo(45));
    }

    [Test]
    public void DuelOnlyAfterMeleeRequiresFortyFiveDistinctBattleSeconds()
    {
        Enlist(GameModeType.DuelSiege);
        int hp = Active.CurrentHp;
        Seconds(55, Force(), Force(away:3));
        Assert.That(Counter, Is.Zero);
        Observe(Force(away:2, hits:20), Force(1, hits:99));
        Seconds(46, Force(hits:20), Force(1, hits:99));
        Assert.That(Counter, Is.Zero);
        Rout();
        Seconds(44, Force(hits:100), Force(1,hits:91));
        Assert.That(Counter, Is.EqualTo(1));
        Assert.That(Active.CurrentHp, Is.EqualTo(hp));
        for (int i = 0; i < 8; i++) engine.TickOneSecond();
        Assert.That(Counter, Is.EqualTo(1));
        Assert.That(engine.Settled, Is.False);
        Seconds(1, Force(hits:100), Force(1,hits:91));
        Assert.That(engine.Settled, Is.True);
        Assert.That(engine.WinnerSummary, Does.Contain("赵国").And.Contain("反击获胜"));
        Assert.That(Counter, Is.Zero);
        Assert.That(engine.GetSnapshot().Nations.Single(n => n.Id == NationId.Zhao).HistoricalWins, Is.EqualTo(1));
        Assert.That(engine.GetSnapshot().Nations.Single(n => n.Id == NationId.Qi).HistoricalLosses, Is.EqualTo(1));
        Assert.That(engine.GetAllReports().Count(r => r.EventType == "settlement"), Is.EqualTo(1));
    }

    [TestCase("pause")]
    [TestCase("disconnect")]
    [TestCase("expired")]
    [TestCase("missing")]
    [TestCase("newMatch")]
    [TestCase("noOpponent")]
    [TestCase("pending")]
    [TestCase("army")]
    [TestCase("join")]
    [TestCase("infantry")]
    [TestCase("general")]
    [TestCase("rider")]
    public void RoutIsCancelledBeforeTheLastSecond(string reason)
    {
        Enlist(GameModeType.DuelSiege);
        Rout();
        Seconds(44, Force(hits:100), Force(1,hits:91));
        Assert.That(Counter, Is.EqualTo(1));
        switch (reason)
        {
            case "pause": engine.PauseMatch(); engine.ResumeMatch(); break;
            case "disconnect": engine.LoseField(); break;
            case "expired": clock.Ms += 2500; break;
            case "missing": Observe(Force(pending:null), Force(1)); break;
            case "newMatch": Enlist(GameModeType.DuelSiege); break;
            case "noOpponent": Observe(Force(), Force(pending:1)); break;
            case "pending": Observe(Force(pending:2), Force(1)); break;
            case "army": Observe(Force(away:1), Force(1)); break;
            case "join":
                Assert.That(engine.ProcessUnifiedEvent(new UnifiedEvent
                {
                    User = new EventUser { Id = "reserve", Nickname = "reserve" }, Content = "齐"
                }, true).Accepted, Is.True);
                break;
            case "infantry": Support("大啤酒"); break;
            case "general": Support("跑车"); break;
            case "rider": Support("墨镜"); break;
        }
        Assert.That(Counter, Is.Zero);
        engine.TickOneSecond();
        Assert.That(engine.Settled, Is.False);
        Seconds(1, Force(), Force(1));
        Assert.That(Counter, Is.EqualTo(0).Or.GreaterThanOrEqualTo(44));
        Assert.That(engine.Settled, Is.False);
    }

    [Test]
    public void CoalitionRoutNeedsNinetySecondsOnEachFront(
        [Values(GameModeType.OneSiegeThree, GameModeType.DualAlliance, GameModeType.ThreeSiegeOne)] GameModeType mode,
        [Range(1,3)] int stage)
    {
        if (stage == 3) ReachCamps(mode);
        else
        {
            Enlist(mode);
            if (stage == 2)
            {
                engine.AdjustStrongholdHp("qinglandu", 1);
                Observe(Force(1));
                Seconds(4, Force(1));
                Assert.That(engine.ConfirmMarchArrival(engine.BattleId, 2));
            }
        }
        Assert.That(Active.StageOrder, Is.EqualTo(stage));
        Seconds(2, Force(), Force(away:24,hits:13));
        Assert.That(Counter, Is.Zero, "previous-stage hits are not contact");
        Observe(Force(1), Force(1,hits:13));
        Observe(Force(), Force(1,hits:14));
        Assert.That(Counter, Is.EqualTo(90));
        Seconds(49, Force(), Force(1,hits:14));
        Assert.That(Counter, Is.EqualTo(41));
        Assert.That(engine.Settled, Is.False);
        Seconds(40, Force(), Force(1,hits:14));
        Assert.That(Counter, Is.EqualTo(1));
        Assert.That(engine.Settled, Is.False);
        Seconds(1, Force(), Force(1,hits:14));
        Assert.That(engine.WinnerSummary, Does.Contain("90 秒").And.Contain("反击获胜"));
        Assert.That(engine.GetAllReports().Count(r=>r.EventType=="settlement"), Is.EqualTo(1));
    }

    [TestCase("army")]
    [TestCase("pending")]
    [TestCase("missing")]
    [TestCase("noGuard")]
    [TestCase("order")]
    [TestCase("join")]
    [TestCase("stale")]
    [TestCase("disconnect")]
    [TestCase("pause")]
    [TestCase("settle")]
    public void CoalitionWaitsForFreshConfirmationAndAnyAlliedRelief(string reason)
    {
        Enlist();
        void Join(string uid) => Assert.That(engine.ProcessUnifiedEvent(new UnifiedEvent {
            User = new EventUser { Id = uid, Nickname = uid }, Content = "楚"
        },true).Accepted);
        Join("楚");
        engine.EnableRuntimeFieldClock(clock);
        clock.Ms = 1_902_000_000_000;
        bool Sample(int qi=0, int chu=0, int guard=24, int? waiting=0, int age=0)
        {
            var data=Roster(Force(away:qi),Force(away:guard,hits:qi==0?9:8));
            data[NationId.Chu]=Force(away:chu,pending:waiting);
            foreach (var id in data.Keys.ToArray()) data[id]=data[id] with { SortieThrough=0 };
            return engine.ReceiveRuntimeField(engine.BattleId,engine.RoundNumber,1,clock.Ms-age,data);
        }
        Sample(qi:1,chu:2);
        clock.Ms+=500; Sample(chu:1);
        Assert.That(Counter,Is.Zero);
        clock.Ms+=500; Sample(waiting:1);
        Assert.That(Counter,Is.Zero);
        clock.Ms+=500; Sample();
        Assert.That(Counter,Is.EqualTo(90));
        for (int i=0;i<90;i++)
        {
            clock.Ms+=1000;
            Assert.That(Sample(),Is.False);
            engine.TickIfFieldPresent();
        }
        Assert.That(Counter,Is.EqualTo(1));
        Assert.That(engine.Settled,Is.False);
        switch (reason)
        {
            case "order": Support("墨镜","楚"); Assert.That(Counter,Is.Zero); break;
            case "join": Join("新援"); Assert.That(Counter,Is.Zero); break;
            case "disconnect": engine.DisconnectRuntimeField(); break;
            case "pause": engine.PauseMatch(); engine.ResumeMatch(); break;
            case "stale": clock.Ms+=2500; break;
        }
        clock.Ms+=500;
        bool completed=Sample(chu:reason=="army"?1:0,guard:reason=="noGuard"?0:24,
            waiting:reason=="missing"?null:reason=="pending"?1:0);
        Assert.That(completed,Is.EqualTo(reason=="settle"));
        Assert.That(engine.Settled,Is.EqualTo(completed));
        Assert.That(Counter,Is.EqualTo(reason=="join"?90:0));
    }

    [Test]
    public void CoalitionCannotBridgeTheExpiredLeaseOfALateSample()
    {
        Enlist();
        engine.EnableRuntimeFieldClock(clock);
        clock.Ms=10_000;
        void Sample(long time, int alive) => engine.ReceiveRuntimeField(engine.BattleId,engine.RoundNumber,1,time,
            Roster(Force(away:alive), Force(away:1,hits:alive==0?1:0)));
        Sample(clock.Ms,1);
        clock.Ms+=2400;
        Sample(clock.Ms-2200,0);
        Assert.That(Counter,Is.EqualTo(90));
        clock.Ms+=301;
        Sample(clock.Ms,0); // new pulse after the prior sample's remaining 300 ms
        Assert.That(Counter,Is.Zero);
    }

    [TestCase(GameModeType.DuelSiege)]
    [TestCase(GameModeType.OneSiegeThree)]
    [TestCase(GameModeType.DualAlliance)]
    [TestCase(GameModeType.ThreeSiegeOne)]
    public void SoldiersAtCourtCanRepelWithoutFakingAViewer(GameModeType mode)
    {
        ReachFlag(mode,true);
        var attacker=engine.GetAllPlayers().Single(p=>p.Uid=="齐");
        int losses=attacker.Losses;
        Seconds(46,Force(),Force(away:1));
        Assert.That(Counter,Is.Zero, "an empty flag without combat is not a rout");
        Rout();
        Seconds(44,Force(hits:100),Force(1,hits:91));
        Assert.That(Counter,Is.EqualTo(1));
        Observe(Force(hits:100,pending:1),Force(1,hits:91));
        Assert.That(Counter,Is.Zero, "even the last packet may contain reinforcements");
        Observe(Force(hits:100),Force(1,hits:91));
        Seconds(44,Force(hits:100),Force(1,hits:91));
        Assert.That(engine.Settled,Is.False);
        Seconds(1,Force(hits:100),Force(1,hits:91));
        Assert.That(engine.WinnerSummary,Does.Contain("殿前守将反击获胜"));
        Assert.That(engine.GetSnapshot().Nations.Where(n=>n.Side==FactionSide.Defender)
            .All(n=>n.ActivePlayers==0&&n.HistoricalWins==0));
        Assert.That(engine.GetAllPlayers().Single(p=>p.Uid=="齐").Losses,Is.EqualTo(losses+1));
    }

    [Test]
    public void ThreeUnrepresentedGuardsAreRealAndRestartAfterACompletePause()
    {
        ReachFlag(GameModeType.OneSiegeThree,true);
        void Send(int alive,int hits,int reserve=0)
        {
            var teams=Roster(Force(alive,hits:1,pending:reserve));
            teams[NationId.Yan]=Force(away:1,hits:hits);
            teams[NationId.Chu]=Force(away:1);
            teams[NationId.Zhao]=Force(away:1);
            Assert.That(engine.ObserveField(engine.BattleId,engine.RoundNumber,4,++seq,teams));
        }
        void Step(int hits)
        {
            clock.Ms+=1000;
            Send(0,hits);
            engine.TickOneSecond();
        }
        Send(2,1);Send(0,2);
        for(int i=0;i<17;i++)Step(2);
        Assert.That(Counter,Is.EqualTo(28));
        engine.PauseMatch();
        clock.Ms+=60_000;
        engine.ResumeMatch();
        Assert.That(Counter,Is.Zero);
        Send(0,2);Send(0,2);
        Assert.That(Counter,Is.EqualTo(45));
        for(int i=0;i<45;i++)Step(2);
        Assert.That(engine.Settled,Is.True);
        Assert.That(engine.WinnerSummary,Does.Contain("殿前守将"));
    }

    [TestCase(GameModeType.DualAlliance)]
    [TestCase(GameModeType.ThreeSiegeOne)]
    public void NoCounterWhileAnAlliedCountryHasAnArmyOrAQueue(GameModeType mode)
    {
        ReachFlag(mode);
        Assert.That(engine.ProcessUnifiedEvent(new UnifiedEvent {
            User = new EventUser { Id = "楚", Nickname = "楚" }, Content = "楚"
        },true).Accepted);
        var teams=Roster(Force(1,hits:5),Force(1,hits:3));
        void Send() => Assert.That(engine.ObserveField(engine.BattleId,engine.RoundNumber,4,++seq,teams));
        teams[NationId.Chu]=Force(away:1);
        Send();
        teams[NationId.Qi]=Force(hits:6);
        Send();
        Assert.That(Counter,Is.Zero);
        teams[NationId.Chu]=Force(pending:1);
        Send();
        Assert.That(Counter,Is.Zero);
        teams[NationId.Chu]=Force();
        Send();
        Assert.That(Counter,Is.EqualTo(45));
        Seconds(44,Force(hits:6),Force(1,hits:3));
        Assert.That(Counter,Is.EqualTo(1));
        Support("跑车","楚");
        Assert.That(Counter,Is.Zero);
        Assert.That(engine.Settled,Is.False);
    }

    [TestCase(GameModeType.DuelSiege)]
    [TestCase(GameModeType.DualAlliance)]
    public void MarchDoesNotCarryRoutProofIntoTheNextStage(GameModeType mode)
    {
        Enlist(mode);
        Observe(Force(1), Force(1));
        Observe(Force(), Force(1,hits:1));
        Assert.That(Counter, Is.EqualTo(mode==GameModeType.DuelSiege?45:90));
        engine.AdjustStrongholdHp("qinglandu", 1);
        Observe(Force(1));
        Seconds(4, Force(1));
        Assert.That(Active.AwaitingMarch, Is.True);
        Assert.That(engine.ConfirmMarchArrival(engine.BattleId, 2), Is.True);
        Seconds(50, Force(hits:100), Force(away:1,hits:91));
        Assert.That(Counter, Is.Zero);
        Assert.That(engine.Settled, Is.False);
    }

    [Test]
    public void LateRuntimePacketCannotSpendTheFinalCounterattackSecondOrAQueuedOrder()
    {
        Enlist(GameModeType.DuelSiege);
        engine.EnableRuntimeFieldClock(clock);
        void Sample(long timestamp, int attackers, int hits, int pending = 0) =>
            engine.ReceiveRuntimeField(engine.BattleId,engine.RoundNumber,1,timestamp,
                Roster(Force(away:attackers,pending:pending),Force(away:1,hits:hits)));
        clock.Ms = 1_902_000_000_000;
        Sample(clock.Ms,1,0);
        clock.Ms += 500;
        Sample(clock.Ms,0,1);
        Assert.That(Counter, Is.EqualTo(45));
        for (int i = 0; i < 44; ++i)
        {
            clock.Ms += 1000;
            Sample(clock.Ms,0,1);
            engine.TickIfFieldPresent();
        }
        Assert.That(Counter, Is.EqualTo(1));
        clock.Ms += 1000;
        Sample(clock.Ms - 500,0,1);
        engine.TickIfFieldPresent();
        Assert.That(Counter, Is.EqualTo(1));
        Support("跑车");
        Sample(clock.Ms - 100,0,1);
        Assert.That(Counter, Is.Zero);
        clock.Ms += 100;
        Sample(clock.Ms,0,1,pending:1);
        engine.TickIfFieldPresent();
        Assert.That(Counter, Is.Zero);
        Assert.That(engine.Settled, Is.False);
        clock.Ms += 500;
        Sample(clock.Ms,0,1);
        Assert.That(Counter, Is.EqualTo(45));
        engine.DisconnectRuntimeField();
        Assert.That(Counter, Is.Zero);
        Assert.That(engine.GetSnapshot().WaitingForField, Is.True);
    }

    [Test]
    public void RoyalHoldRequiresFreshPostOrderEvidenceAcrossAllThreeGuards()
    {
        ReachFlag(GameModeType.OneSiegeThree);
        engine.EnableRuntimeFieldClock(clock);
        void Sample(long stamp, int reserves = 0, int field = 0)
        {
            var roster = Roster(Force(2));
            roster[NationId.Yan] = Force(pending:reserves);
            roster[NationId.Chu] = Force(away:field);
            engine.ReceiveRuntimeField(engine.BattleId, engine.RoundNumber, 4, stamp, roster);
        }
        Sample(clock.Ms);
        for(int i = 0; i < 6; ++i)
        {
            clock.Ms += 1000;
            Sample(clock.Ms);
            engine.TickIfFieldPresent();
        }
        Assert.That(Active.OccupationSeconds, Is.EqualTo(6));
        clock.Ms += 1000;
        foreach (string country in new[]{"楚","燕"})
            Assert.That(engine.ProcessUnifiedEvent(new UnifiedEvent
            {
                User = new EventUser { Id = country, Nickname = country }, Content = country
            }, true).Accepted, Is.True);
        Sample(clock.Ms - 100);
        engine.TickIfFieldPresent();
        Assert.That(Active.OccupationSeconds, Is.Zero);
        for(int i = 0; i < 17; ++i)
        {
            clock.Ms += 1000;
            Sample(clock.Ms, i<8 ? 1 : 0, i<8 ? 0 : 1);
            engine.TickIfFieldPresent();
            Assert.That(Active.OccupationSeconds, Is.Zero);
        }
        Assert.That(engine.Settled, Is.False);
    }

    [TestCase(1.0)]
    [TestCase(1.25)]
    [TestCase(2.0)]
    public void IdenticalRealTroopsAndHitsAreNotMultipliedASecondTime(double factor)
    {
        engine.UpdateConfig(new GameConfig { DefenderTroopMultiplier = factor });
        Enlist(GameModeType.DuelSiege);
        int starting = Active.CurrentHp;
        Observe(Force(1),Force(2));
        Seconds(1,Force(1,hits:3),Force(2));
        Assert.That(Active.CurrentHp, Is.EqualTo(starting - 3));
        Assert.That(Active.DefendersPresent, Is.EqualTo(2));
        Assert.That(engine.SettleCombatRound().FrontDefenders, Is.EqualTo(2));
        Assert.That(Active.CurrentHp, Is.EqualTo(starting - 3));
    }

    [Test]
    public void OutsideDefenceKeepsOrdinaryDurabilityAndInsideDefenceStillNeedsHits()
    {
        ReachFlag();
        Seconds(12, Force(3), Force(away:2));
        Assert.That(Active.OccupationSeconds, Is.Zero);
        Assert.That(Active.CurrentHp, Is.InRange(2, Active.MaxHp - 1));
        int hp = Active.CurrentHp;
        Seconds(9, Force(3), Force(1));
        Assert.That(Active.CurrentHp, Is.EqualTo(hp));
        Seconds(1, Force(3, hits:2), Force(1));
        Assert.That(Active.CurrentHp, Is.EqualTo(hp - 2));
        engine.AdjustStrongholdHp(Active.Id, 1);
        Observe(Force(1), Force(away:1));
        Seconds(4, Force(1), Force(away:1));
        Assert.That(engine.Settled, Is.False);
        Assert.That(Active.CurrentHp, Is.EqualTo(1));
        Observe(Force(1));
        Seconds(7, Force(1));
        Assert.That(engine.Settled, Is.True);
    }

    [Test]
    public void FlagDoesNotInheritPauseDisconnectExpiredOrPreviousBattleTime()
    {
        ReachFlag();
        Observe(Force(1));
        Seconds(6, Force(1));
        engine.PauseMatch();
        Assert.That(Active.OccupationSeconds, Is.Zero);
        clock.Ms += 60_000;
        Assert.That(engine.ObserveField(engine.BattleId, engine.RoundNumber, 4, ++seq, Roster(Force(1))), Is.False);
        engine.ResumeMatch();
        Observe(Force(1));
        Seconds(6, Force(1));
        engine.LoseField();
        Assert.That(Active.OccupationSeconds, Is.Zero);
        Observe(Force(1));
        Seconds(6, Force(1));
        clock.Ms += 2500;
        Observe(Force(1));
        Assert.That(Active.OccupationSeconds, Is.Zero);
        Seconds(6, Force(1));
        var previous = engine.BattleId;
        engine.StartNewMatch(GameModeType.ThreeSiegeOne);
        Assert.That(engine.ObserveField(previous, engine.RoundNumber, 4, ++seq, Roster(Force(1))), Is.False);
        Assert.That(Hold("wangqitai").Status, Is.EqualTo(StrongholdStatus.Locked));
        Assert.That(Hold("wangqitai").OccupationSeconds, Is.Zero);
        Assert.That(engine.RemainingSeconds, Is.EqualTo(60));
        Assert.That(engine.TickOneSecond(), Is.False);
        Assert.That(engine.RemainingSeconds, Is.EqualTo(60));
    }

    [Test]
    public void RealTimeSamplesCannotReplaceBattleSecondsAndBattleTicksCannotReuseASample()
    {
        ReachFlag();
        Observe(Force(1));
        for (int i = 0; i < 16; i++)
        {
            clock.Ms += 500;
            Observe(Force(1));
        }
        Assert.That(Active.OccupationSeconds, Is.Zero);
        engine.TickOneSecond();
        Assert.That(Active.OccupationSeconds, Is.EqualTo(1));
        for (int i = 0; i < 10; i++) engine.TickOneSecond();
        Assert.That(Active.OccupationSeconds, Is.EqualTo(1));
        Seconds(6, Force(1));
        Assert.That(engine.Settled, Is.True);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void RoyalGuardStillCountsAfterTheLastViewerLeavesBeforeTheirFirstReport(bool transfer)
    {
        ReachFlag(GameModeType.OneSiegeThree);
        Assert.That(transfer ? engine.ChangePlayerNation("赵",NationId.Qi) : engine.SetPlayerBlocked("赵",true),
            Is.True);
        engine.AdjustStrongholdHp("wangqitai",1);
        Observe(Force(1),Force(away:1));
        Seconds(10,Force(1),Force(away:1));
        Seconds(8,Force(1),Force(pending:1));
        Assert.That(Active.OccupationSeconds, Is.Zero);
        Assert.That(engine.Settled, Is.False);
        Observe(Force(1));
        Seconds(7,Force(1));
        Assert.That(engine.Settled, Is.True);
    }

    [TestCase("arrival")]
    [TestCase("pending")]
    [TestCase("order")]
    [TestCase("ability")]
    [TestCase("empty")]
    public void RoyalVerdictRequiresPostTickEvidenceAndRespectsSimultaneousOrders(string reason)
    {
        ReachFlag(GameModeType.DuelSiege);
        engine.EnableRuntimeFieldClock(clock);
        bool Sample(long time, FieldStrength? guard = null) => engine.ReceiveRuntimeField(
            engine.BattleId,engine.RoundNumber,4,time,Roster(Force(1),guard));
        Sample(clock.Ms);
        for (int i = 0; i < 7; i++)
        {
            clock.Ms += 1000;
            Assert.That(Sample(clock.Ms), Is.False);
            engine.TickIfFieldPresent();
        }
        Assert.That(Active.OccupationSeconds, Is.EqualTo(6));
        Assert.That(engine.Settled, Is.False);
        Assert.That(Sample(clock.Ms), Is.False);
        if (reason == "order") Support("跑车","赵");
        if (reason == "ability") Assert.That(Support("嘉年华","赵").ActionType, Is.EqualTo("MarshalSkill"));
        clock.Ms += 500;
        var defender = reason switch
        {
            "arrival" => Force(away:1),
            "pending" => Force(pending:1),
            _ => Force()
        };
        bool taken = reason is "empty" or "ability";
        Assert.That(Sample(clock.Ms,defender), Is.EqualTo(taken));
        Assert.That(engine.Settled, Is.EqualTo(taken));
        if (!taken) Assert.That(Active.OccupationSeconds, Is.Zero);
        Assert.That(Sample(clock.Ms+1,defender), Is.False);
        Assert.That(engine.GetAllReports().Count(r => r.EventType == "settlement"), Is.EqualTo(taken ? 1 : 0));
    }

    [TestCase("order")]
    [TestCase("pending")]
    [TestCase("empty")]
    public void CounterattackVerdictRespectsReinforcementsOnTheLastTick(string reason)
    {
        Enlist(GameModeType.DuelSiege);
        engine.EnableRuntimeFieldClock(clock);
        clock.Ms = 1_902_000_000_000;
        bool Sample(int attack = 0,int pending = 0) => engine.ReceiveRuntimeField(
            engine.BattleId,engine.RoundNumber,1,clock.Ms,
            Roster(Force(away:attack,pending:pending),Force(away:1,hits:attack == 1 ? 0 : 1)));
        Sample(1);
        clock.Ms += 500;
        Sample();
        Assert.That(Counter, Is.EqualTo(45));
        for (int i = 0; i < 45; i++)
        {
            clock.Ms += 1000;
            Assert.That(Sample(), Is.False);
            engine.TickIfFieldPresent();
        }
        Assert.That(Counter, Is.EqualTo(1));
        Assert.That(engine.Settled, Is.False);
        if (reason == "order") Support("墨镜");
        clock.Ms += 500;
        bool settled = reason == "empty";
        Assert.That(Sample(pending:reason == "pending" ? 1 : 0), Is.EqualTo(settled));
        Assert.That(engine.Settled, Is.EqualTo(settled));
        if (!settled) Assert.That(Counter, Is.Not.EqualTo(1));
        Assert.That(engine.GetAllReports().Count(r => r.EventType == "settlement"), Is.EqualTo(settled ? 1 : 0));
    }

    [Test]
    public void DelayedRuntimeEvidenceCannotSkipTheLastSecondOrBridgeAnExpiredLease()
    {
        ReachFlag();
        engine.EnableRuntimeFieldClock(clock);
        void Send(long sample) =>
            engine.ReceiveRuntimeField(engine.BattleId, engine.RoundNumber, 4, sample, Roster(Force(1)));
        void Step(int count)
        {
            for (int i = 0; i < count; i++)
            {
                clock.Ms += 1000;
                Send(clock.Ms);
                engine.TickIfFieldPresent();
            }
        }
        Send(clock.Ms);
        Step(6);
        long last = clock.Ms;
        Assert.That(Active.OccupationSeconds, Is.EqualTo(6));
        clock.Ms += 1000;
        Send(last);
        engine.TickIfFieldPresent();
        Assert.That(Active.OccupationSeconds, Is.EqualTo(6));
        clock.Ms += 1200;
        Send(last + 1); // New packet, but it measures only 1 ms more occupation.
        engine.TickIfFieldPresent();
        Assert.That(Active.OccupationSeconds, Is.EqualTo(6));
        clock.Ms += 302; // Lease expires before the next tick or snapshot.
        Send(clock.Ms);
        engine.TickIfFieldPresent();
        Assert.That(Active.OccupationSeconds, Is.Zero);
        Step(6);
        engine.DisconnectRuntimeField();
        Send(clock.Ms);
        Assert.That(engine.GetSnapshot().WaitingForField, Is.True);
        Assert.That(Active.OccupationSeconds, Is.Zero);
        clock.Ms += 500;
        Send(clock.Ms);
        Step(3);
        engine.SettleCombatRound();
        Assert.That(Active.OccupationSeconds, Is.EqualTo(3));
        Step(4);
        Assert.That(Active.OccupationSeconds, Is.EqualTo(6));
        Assert.That(engine.Settled, Is.False);
        clock.Ms += 500;
        Send(clock.Ms);
        Assert.That(engine.WinnerSummary, Does.Contain("进攻方"));
    }

    [Test]
    public void AtTheDeadlineTheDefenceWinsEvenOnTheLastFlagSecond()
    {
        engine.Config.MatchDurationSeconds = 29; // fixture takes 22 battle seconds to reach the flag
        ReachFlag();
        Assert.That(engine.RemainingSeconds, Is.EqualTo(7));
        Observe(Force(1));
        Seconds(7, Force(1));
        Assert.That(engine.WinnerSummary, Does.Contain("防守方"));
        Assert.That(Hold("wangqitai").Status, Is.EqualTo(StrongholdStatus.Active));
        Assert.That(engine.GetAllReports().Count(r => r.EventType == "settlement"), Is.EqualTo(1));
    }

    [Test]
    public void AlliedCreditFollowsOccupantsAndHitSourcesWithoutDoubleCounting()
    {
        Enlist();
        Assert.That(engine.ProcessUnifiedEvent(new UnifiedEvent
        {
            User = new EventUser { Id = "楚", Nickname = "楚" }, Content = "楚"
        }, bypassAdapterCheck: true).Accepted, Is.True);

        long Credit(NationId country) => engine.GetSnapshot().Nations.Single(n => n.Id == country).MatchDamage;
        void Step(int qiHits, int chuHits, int defenders)
        {
            clock.Ms += 1000;
            var units = Roster(Force(3, qiHits), Force(defenders));
            units[NationId.Chu] = Force(1, chuHits);
            Assert.That(engine.ObserveField(engine.BattleId, engine.RoundNumber, 1, ++seq, units), Is.True);
            engine.TickOneSecond();
        }
        Step(0, 0, 0);
        Assert.That(Credit(NationId.Qi), Is.EqualTo(9));
        Assert.That(Credit(NationId.Chu), Is.EqualTo(3));
        Step(0, 0, 3);
        Step(0, 5, 3);
        Assert.That(Credit(NationId.Qi), Is.EqualTo(9));
        Assert.That(Credit(NationId.Chu), Is.EqualTo(6));
        for (int i = 1; i <= 4; i++) Step(i * 2, 5 + i * 2, 3);
        Assert.That(Credit(NationId.Qi), Is.EqualTo(15));
        Assert.That(Credit(NationId.Chu), Is.EqualTo(12));
        Assert.That(Active.MaxHp - Active.CurrentHp, Is.EqualTo(27));
        Assert.That(engine.GetSnapshot().Nations.Sum(n => n.MatchDamage), Is.EqualTo(27));
    }

    [Test]
    public void UnopposedCampaignTakesMinutesAndNeverAutoAdvancesAfterRestart()
    {
        Enlist();
        var oldId = engine.BattleId;
        void Occupy(int stage, FieldStrength force)
        {
            for (int i = 0; i < 200 && !engine.Settled && Active.StageOrder == stage; i++)
                Seconds(1, force);
            Assert.That(engine.Settled || Active.StageOrder != stage, Is.True);
        }
        Occupy(1, Force(15));
        CrossGate();
        Occupy(3, Force(5, left: 5, right: 5));
        Assert.That(engine.ConfirmMarchArrival(engine.BattleId, 4), Is.True);
        long arrival = clock.Ms;
        Assert.That(arrival, Is.InRange(150_000L, 160_000L));
        Occupy(4, Force(15));
        Assert.That(engine.Settled, Is.True);
        // This fixture skips marches and starts sampling 0.5s after arrival.
        Assert.That(clock.Ms - arrival, Is.InRange(7_000L, 8_000L));
        Enlist();
        Assert.That(engine.ObserveField(oldId, 0, 1, ++seq, Roster(Force(2))), Is.False);
        Assert.That(engine.GetSnapshot().FieldReady, Is.False);
        for (int i = 0; i < 20; i++) engine.TickOneSecond();
        Assert.That(Active.CurrentHp, Is.EqualTo(Active.MaxHp));
    }

    [Test]
    public void DrumsAndMoraleFollowDeployedTroopsWhileTheClockStillExpires()
    {
        Enlist();
        var qi = engine.GetSnapshot().Nations.Single(n => n.Id == NationId.Qi);
        var zhao = engine.GetSnapshot().Nations.Single(n => n.Id == NationId.Zhao);
        qi.WarDrumEnergy = 100;
        engine.SettleCombatRound();
        Assert.That(qi.WarDrumEnergy, Is.EqualTo(100));
        Seconds(2, Force(away: 1));
        engine.SettleCombatRound();
        Assert.That(qi.WarDrumEnergy, Is.EqualTo(100));
        qi.Morale = 100;
        int hp = Active.CurrentHp;
        Seconds(4, Force(1));
        Assert.That(hp - Active.CurrentHp, Is.GreaterThan(48));
        engine.SettleCombatRound();
        Assert.That(qi.WarDrumEnergy, Is.EqualTo(85));
        hp = Active.CurrentHp;
        qi.Morale = qi.WarDrumEnergy = 0;
        zhao.WarDrumEnergy = 100;
        for (int i = 0; i < 10; i++) Seconds(1, Force(1, hits: i + 1), Force(1));
        Assert.That(hp - Active.CurrentHp, Is.InRange(9, 10));
        engine.LoseField();
        while (!engine.Settled) engine.TickOneSecond();
        Assert.That(engine.WinnerSummary, Does.Contain("防守方"));
    }

    [TestCase(GameModeType.FourSeals)]
    [TestCase(GameModeType.DiplomacyWar)]
    public void OpenContestsKeepTheirOwnScoring(GameModeType mode)
    {
        Enlist(mode);
        Assert.That(engine.ObserveField(engine.BattleId, 0, 1, 0, Roster(Force())), Is.False);
        // Split the two nations between camps so they are not tied for first.
        Assert.That(engine.ProcessUnifiedEvent(new UnifiedEvent
        {
            User = new EventUser { Id = "赵", Nickname = "赵" }, Content = "令2"
        }, bypassAdapterCheck: true).Accepted, Is.True);
        engine.SettleCombatRound();
        Assert.That(engine.GetSnapshot().Nations.Any(n => n.SealScore > 0), Is.True);
    }
}
