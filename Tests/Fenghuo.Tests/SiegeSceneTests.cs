using System.Linq;
using Fenghuo.Shared.Engine;
using Fenghuo.Shared.Models;
using NUnit.Framework;

namespace Fenghuo.Tests;

// Direct objective controls only. No chat, gift, adapter or playback fixtures.
[TestFixture]
public sealed class SiegeSceneTests
{
    [Test]
    public void EmptyLobbyHoldsUntilThisMatchActuallyHasParticipants()
    {
        var battle = new BattleEngine();
        var old = new PlayerProfile { Uid="old-record", NationId=NationId.Qi, JoinedCurrentMatch=true,
            OfficePermanent=true, OfficeTitle="国王" };
        battle.HydratePersistentState(new GameConfig(), [], [old], []);
        foreach (var mode in Enum.GetValues<GameModeType>().Where(BattleEngine.IsPlayable))
        {
            battle.StartNewMatch(mode);
            for (int i=0;i<180;i++) battle.TickOneSecond();
            var lobby=battle.GetSnapshot();
            Assert.That(lobby.Nations.Sum(n=>n.ActivePlayers),Is.Zero);
            Assert.That(lobby.Phase, Is.EqualTo(BattlePhase.Preparing));
            Assert.That(lobby.RemainingSeconds,Is.EqualTo(60));
            Assert.That(lobby.RoundNumber,Is.Zero);
        }
    }

    [TestCase(GameModeType.DualAlliance)]
    [TestCase(GameModeType.ThreeSiegeOne)]
    [TestCase(GameModeType.DuelSiege)]
    [TestCase(GameModeType.OneSiegeThree)]
    public void FourObjectivesRequireClearanceThreeSealsAndRoyalFlag(GameModeType mode)
    {
        var engine = new BattleEngine();
        engine.StartNewMatch(mode, skipPrep:true);
        var id = engine.BattleId;
        StrongholdState Gate() => engine.GetSnapshot().Strongholds.Single(s=>s.Id=="yunjinguan");
        int Active() => engine.GetSnapshot().Strongholds.First(s=>s.Status==StrongholdStatus.Active).StageOrder;
        void WaitForSwing() { engine.TickOneSecond(); engine.TickOneSecond(); engine.TickOneSecond(); }
        Assert.That(Active(), Is.EqualTo(1));
        engine.AdjustStrongholdHp("qinglandu",0);
        Assert.That(Active(), Is.EqualTo(2));
        Assert.That(engine.ConfirmOuterClear(id,0),Is.False);
        Assert.That(engine.ConfirmMarchArrival("not-this-round",2), Is.False);
        Assert.That(engine.ConfirmMarchArrival(id,3), Is.False);
        engine.PauseMatch();
        Assert.That(engine.ConfirmMarchArrival(id,2), Is.False);
        engine.ResumeMatch();
        Assert.That(engine.ConfirmMarchArrival(id,2), Is.True);
        Assert.That(engine.ConfirmMarchArrival(id,2), Is.False);
        WaitForSwing();
        Assert.That(engine.ConfirmRamImpact(id,1), Is.False);
        Assert.That(engine.ConfirmOuterClear(id,0), Is.True);
        Assert.That(engine.ConfirmRamImpact(id,1), Is.False);
        engine.AdjustStrongholdHp("yunjinguan",0);
        Assert.That(Gate().CurrentHp,Is.GreaterThan(0));
        WaitForSwing();
        engine.PauseMatch();
        Assert.That(engine.ConfirmRamImpact(id,1), Is.False);
        engine.ResumeMatch();
        Assert.That(engine.ConfirmRamImpact("stale",1), Is.False);
        Assert.That(engine.ConfirmRamImpact(id,3), Is.False);
        for(int i=1;i<=4;i++){
            Assert.That(engine.ConfirmRamImpact(id,i), Is.True);
            Assert.That(engine.ConfirmRamImpact(id,i), Is.False);
            Assert.That(engine.ConfirmRamImpact(id,i+1), Is.False);
            Assert.That(Gate().RamHits, Is.EqualTo(i));
            if(i<4){Assert.That(Active(), Is.EqualTo(2));WaitForSwing();}
        }
        Assert.That(Active(), Is.EqualTo(3));
        engine.AdjustStrongholdHp("sanyintai_2",0);
        Assert.That(engine.GetSnapshot().Strongholds.Count(s=>s.StageOrder==3&&s.AwaitingMarch&&s.CurrentHp>0),Is.EqualTo(3));
        Assert.That(engine.ConfirmMarchArrival(id,3), Is.True);
        Assert.That(engine.GetSnapshot().Strongholds.Count(s=>s.Status==StrongholdStatus.Active), Is.EqualTo(3));
        engine.AdjustStrongholdHp("wangqitai",0);
        foreach(int i in new[]{2,3}){
            engine.AdjustStrongholdHp("sanyintai_"+i,0);
            Assert.That(Active(), Is.EqualTo(3));
            Assert.That(engine.GetSnapshot().Settled, Is.False);
        }
        engine.AdjustStrongholdHp("sanyintai_1",0);
        Assert.That(Active(), Is.EqualTo(4));
        engine.AdjustStrongholdHp("wangqitai",0);
        engine.AdjustStrongholdHp("qinglandu",500);
        Assert.That(Active(),Is.EqualTo(4));
        Assert.That(engine.Phase, Is.EqualTo(BattlePhase.Fighting));
        Assert.That(engine.ConfirmMarchArrival(id,4), Is.True);
        Assert.That(engine.Phase, Is.EqualTo(BattlePhase.FinalBattle));
        Assert.That(engine.GetSnapshot().Settled, Is.False);
        engine.AdjustStrongholdHp("wangqitai",0);
        Assert.That(engine.GetSnapshot().Settled, Is.True);
    }

    [Test]
    public void GateShieldTakesDamageBeforeWood()
    {
        var engine = new BattleEngine();
        engine.StartNewMatch(GameModeType.DualAlliance, skipPrep:true);
        engine.AdjustStrongholdHp("qinglandu",0);
        engine.AdjustStrongholdHp("yunjinguan",1000,1000,300);
        Assert.That(engine.ConfirmMarchArrival(engine.BattleId,2),Is.True);
        Assert.That(engine.ConfirmOuterClear(engine.BattleId,0), Is.True);
        engine.TickOneSecond(); engine.TickOneSecond(); engine.TickOneSecond();
        Assert.That(engine.ConfirmRamImpact(engine.BattleId,1),Is.True);
        var gate=engine.GetSnapshot().Strongholds.Single(s=>s.Id=="yunjinguan");
        Assert.That(gate.Shield,Is.EqualTo(50));
        Assert.That(gate.CurrentHp,Is.EqualTo(1000));
    }
}
