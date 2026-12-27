using Fenghuo.Server.Services;
using Fenghuo.Shared.Engine;
using Fenghuo.Shared.Models;
using Fenghuo.Shared.Protocol;
using NUnit.Framework;

namespace Fenghuo.Tests;

[TestFixture]
public sealed class DeskMusterTests
{
    private static UnifiedEvent Participant(string content) => new()
    {
        Type = "comment", AdapterId = "mock", Platform = "mock", RoomId = "local_room",
        User = new EventUser { Id = "uid_888", Nickname = "试演者" }, Content = content
    };

    [TestCase(GameModeType.DuelSiege, false, 0)]
    [TestCase(GameModeType.OneSiegeThree, false, 0)]
    [TestCase(GameModeType.ThreeSiegeOne, true, 60)]
    [TestCase(GameModeType.DualAlliance, false, 60)]
    [TestCase(GameModeType.DiplomacyWar, false, 30)]
    [TestCase(GameModeType.FourSeals, false, 120)]
    public void ADeskLobbyNeedsAChoiceEvenWithNoCountdown(GameModeType mode,bool skip,int prep)
    {
        var engine=new BattleEngine();
        engine.SelectLiveSource("dyhub",1,"");
        engine.Config.PrepDurationSeconds=prep;
        int wait=skip?0:prep;
        var current=engine.StartFromDesk(engine.BattleId,mode,skip);
        Assert.That(current,Is.Not.Null);
        Assert.That(engine.ChangePhaseFromDesk(BattleEngine.DeskOrder.Start,null,current,out var error),Is.Null);
        Assert.That(error,Is.EqualTo("lobby_empty"));
        engine.ProcessLocalDrillEvent(current, Participant("精彩"));
        for(int s=0;s<145;s++)engine.TickOneSecond();
        Assert.That(engine.RemainingSeconds,Is.EqualTo(wait));
        Assert.That(engine.Phase,Is.EqualTo(BattlePhase.Preparing));
        Assert.That(engine.ProcessLocalDrillEvent(current, Participant("齐")).Accepted);
        if(wait>0)
        {
            Assert.That(engine.RemainingSeconds,Is.EqualTo(wait));
            for(int s=0;s<wait;s++)engine.TickOneSecond();
        }
        Assert.That(engine.Phase,Is.EqualTo(BattlePhase.Fighting));
        Assert.That(engine.RemainingSeconds,Is.EqualTo(engine.Config.MatchDurationSeconds));
        Assert.That(engine.BeginRoomChange("9876"),Is.Not.Null);
        Assert.That(engine.ClosePractice("old",out _),Is.False);
        Assert.That(engine.ClosePractice(current,out _));
        var player=engine.GetAllPlayers().Single();
        Assert.That(player.Wins+player.Losses,Is.Zero);
        Assert.That(engine.WinnerSummary,Does.Contain("不判胜负"));
        Assert.That(engine.ClosePractice(current,out _),Is.False);
    }

    [Test]
    public void EachDifficultyIsAtomicAndTimeChoicesAreIndependent()
    {
        var all=new[]{new DifficultySelection(600,0,500,500,400,1500,1.10),
            new DifficultySelection(600,0,1000,1000,800,3000,1.25),
            new DifficultySelection(600,0,3000,3000,2400,9000,1.50)};
        int allowed=0;
        foreach(var stage in all)
        foreach(int duration in new[]{600,900,1500,2700,5400})
        foreach(int prep in new[]{0,30,45,60,120})
        {
            var choice=stage with { MatchDurationSeconds=duration,PrepDurationSeconds=prep };
            var config=DeskPresets.Select(choice)!;
            Assert.That(config,Is.Not.Null);
            Assert.That(config.MatchDurationSeconds,Is.EqualTo(duration));
            Assert.That(config.PrepDurationSeconds,Is.EqualTo(prep));
            Assert.That(DeskPresets.Select(choice with { MatchDurationSeconds=duration+1 }),Is.Null);
            Assert.That(DeskPresets.Select(choice with { PrepDurationSeconds=prep+1 }),Is.Null);
            foreach(var other in all.Where(v=>v!=stage))
            {
                Assert.That(DeskPresets.Select(choice with { QinglanduHp=other.QinglanduHp }),Is.Null);
                Assert.That(DeskPresets.Select(choice with { YunjinguanHp=other.YunjinguanHp }),Is.Null);
                Assert.That(DeskPresets.Select(choice with { SanyintaiEachHp=other.SanyintaiEachHp }),Is.Null);
                Assert.That(DeskPresets.Select(choice with { WangqitaiHp=other.WangqitaiHp }),Is.Null);
                Assert.That(DeskPresets.Select(choice with { DefenderTroopMultiplier=other.DefenderTroopMultiplier }),Is.Null);
            }
            allowed++;
        }
        Assert.That(allowed,Is.EqualTo(75));
    }
}
