using Fenghuo.Shared.Engine;
using Fenghuo.Shared.Models;
using Fenghuo.Shared.Protocol;
using NUnit.Framework;

namespace Fenghuo.Tests;

[TestFixture]
public sealed class MoraleTests
{
    private BattleEngine engine = null!;
    [SetUp] public void SetUp() => engine = new();
    private int serial;
    private void Send(string uid, string text, bool gift = false, int count = 1)
    {
        var key = $"morale_{++serial}";
        engine.ProcessUnifiedEvent(new UnifiedEvent
        {
            EventId = key, Timestamp = 1800000000000L + serial, Type = gift ? "gift" : "comment",
            User = new EventUser { Id = uid, Nickname = uid }, Content = gift ? "" : text,
            Gift = gift ? new GiftPayload { GiftName = text, GroupId = key, RepeatCount = count, ComboCount = count } : null
        }, bypassAdapterCheck:true);
    }

    private NationState Nation(NationId id) => engine.GetSnapshot().Nations.Single(n => n.Id == id);
    private VisualActionEvent Last => engine.GetSnapshot().RecentVisualEvents.Last();

    [Test]
    public void OnlyGiftedGeneralRalliesOwnNationOncePerSortie()
    {
        engine.StartNewMatch(GameModeType.DualAlliance);
        Send("first", "齐");
        Send("first", "将军令", true);
        engine.ForceStartFighting();
        engine.AppointOffice("first","大将军",false);
        Send("first", "降落伞", true);
        Assert.That(Nation(NationId.Qi).Morale, Is.Zero);
        Send("first", "跑车", true, 9);
        Assert.That(Last.MoraleGain, Is.EqualTo(30));
        Send("first", "跑车", true);
        Assert.That(Last.ActionType, Is.EqualTo("GiftSalute"));
        Assert.That(Last.MoraleGain, Is.Zero);
        Assert.That(Nation(NationId.Qi).Morale, Is.EqualTo(30));
        Assert.That(Nation(NationId.Qi).WarDrumEnergy, Is.Zero);
        Assert.That(engine.GetSnapshot().Nations.Where(n=>n.Id != NationId.Qi).All(n=>n.Morale == 0));
    }

    [Test]
    public void SaturationHoldDecayPauseAndRestartFollowMatchTime()
    {
        engine.StartNewMatch(GameModeType.DualAlliance, skipPrep:true);
        foreach (string id in new[]{"a","b","c","d"})
        {
            Send(id, "赵");
            Send(id, "将军令", true);
        }
        Assert.That(Last.MoraleGain, Is.EqualTo(10));
        engine.PauseMatch();
        for (int i=0; i<30; i++) engine.TickOneSecond();
        engine.ResumeMatch();
        for (int i=0; i<12; i++) engine.TickOneSecond();
        Assert.That(Nation(NationId.Zhao).Morale, Is.EqualTo(100));
        engine.TickOneSecond();
        Assert.That(Nation(NationId.Zhao).Morale, Is.EqualTo(98));
        Send("d","跑车",true);
        Assert.That(Last.MoraleGain, Is.EqualTo(2));
        engine.TickOneSecond();
        Assert.That(Nation(NationId.Zhao).Morale, Is.EqualTo(100));
        engine.StartNewMatch(GameModeType.DualAlliance, skipPrep:true);
        Assert.That(Nation(NationId.Zhao).Morale, Is.Zero);
    }

    [TestCase(GameModeType.ThreeSiegeOne)]
    [TestCase(GameModeType.DualAlliance)]
    public void BothSidesModifyPushButCannotSkipClearance(GameModeType mode)
    {
        engine.StartNewMatch(mode, skipPrep:true);
        Send("attacker","齐");
        Send("guard","赵");
        var baseline=engine.SettleCombatRound().PushAmount;
        Send("attacker","跑车",true);
        Assert.That(engine.SettleCombatRound().PushAmount, Is.GreaterThan(baseline));
        Send("guard","跑车",true);
        Assert.That(engine.SettleCombatRound().PushAmount, Is.EqualTo(baseline));
        engine.AdjustStrongholdHp("qinglandu", 0);
        Send("attacker","将军令",true);
        Assert.That(Last.MoraleGain, Is.EqualTo(30));
        Assert.That(engine.SettleCombatRound().PushAmount, Is.Zero);
        var gate=engine.GetSnapshot().Strongholds.Single(h=>h.Id=="yunjinguan");
        Assert.That(gate.AwaitingClearance);
        Assert.That(gate.CurrentHp, Is.EqualTo(gate.MaxHp));
    }

    [TestCase(GameModeType.FourSeals)]
    [TestCase(GameModeType.DiplomacyWar)]
    public void MoraleBreaksEqualForceTieOnlyAtContestedSeal(GameModeType mode)
    {
        engine.StartNewMatch(mode, skipPrep:true);
        Send("qi","齐");
        Send("chu","楚");
        engine.SettleCombatRound();
        Assert.That(Nation(NationId.Qi).SealScore, Is.Zero);
        Send("qi","将军令",true);
        engine.SettleCombatRound();
        Assert.That(Nation(NationId.Qi).SealScore, Is.EqualTo(25));
        Assert.That(Nation(NationId.Chu).SealScore, Is.Zero);
    }

    [Test]
    public void JointDefenceBuffScalesPlayerContributionAndExpires()
    {
        engine.UpdateConfig(new GameConfig { GeneralMoraleGain=50, MaxMoraleBonus=.2, MoraleHoldSeconds=0, MoraleDecayPerSecond=33 });
        engine.StartNewMatch(GameModeType.OneSiegeThree, skipPrep:true);
        Send("guard","燕");
        Send("guard","将军令",true);
        Send("attack","齐");
        int baseline = BattleEngine.CalculateLanePush(1, 1, 0, 0);
        Assert.That(engine.SettleCombatRound().PushAmount, Is.EqualTo((int)Math.Round(baseline / 1.1)));
        engine.TickOneSecond();
        engine.TickOneSecond();
        Assert.That(Nation(NationId.Yan).Morale, Is.Zero);
    }
}
