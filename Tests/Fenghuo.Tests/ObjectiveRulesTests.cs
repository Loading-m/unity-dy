using System.Text.Json;
using Fenghuo.Shared.Engine;
using Fenghuo.Shared.Models;
using Fenghuo.Shared.Protocol;
using NUnit.Framework;

namespace Fenghuo.Tests;

// Isolated engine state only. No adapter, socket, local database or Unity player.
[TestFixture]
public sealed class ObjectiveRulesTests
{
    private BattleEngine battle = null!;
    private int serial;

    [SetUp]
    public void Setup()
    {
        battle = new BattleEngine();
        serial = 0;
    }

    private NationState Country(NationId id) => battle.GetSnapshot().Nations.Single(n => n.Id == id);
    private StrongholdState Seal(int lane) => battle.GetSnapshot().Strongholds.Single(s => s.LaneIndex == lane);
    private VisualActionEvent Last => battle.GetSnapshot().RecentVisualEvents.Last();

    private void Input(string uid, string text, int count = 0)
    {
        string key = $"rule_{++serial}";
        var result = battle.ProcessUnifiedEvent(new UnifiedEvent {
            EventId = key, Timestamp = 1800000000000L + serial,
            User = new EventUser { Id = uid, Nickname = uid }, Type = count > 0 ? "gift" : "comment",
            Content = count > 0 ? "" : text,
            Gift = count > 0 ? new GiftPayload {
                GiftName = text, GroupId = key, RepeatCount = count, ComboCount = count
            } : null
        }, bypassAdapterCheck: true);
        Assert.That(result.Accepted, Is.True, result.Reason);
    }

    [TestCase(GameModeType.FourSeals)]
    [TestCase(GameModeType.DiplomacyWar)]
    public void EmptyContestCannotAdvanceOrCreditAnAbsentCountry(GameModeType mode)
    {
        Input("prior", "齐");
        battle.StartNewMatch(mode, skipPrep: true);
        for (int k = 0; k < 40; k++) Assert.That(battle.SettleCombatRound().PushAmount, Is.Zero);
        Assert.That(battle.Settled, Is.False);
        for (int k = 0; k < battle.Config.MatchDurationSeconds; k++) battle.TickOneSecond();
        Assert.That(battle.Settled, Is.True);
        Assert.That(battle.GetSnapshot().Nations.All(n => n.ConvoyProgress == 0 && n.SealScore == 0 &&
            n.HistoricalWins == 0 && n.HistoricalLosses == 0), Is.True);
        Assert.That(battle.WinnerSummary, Does.Contain("无胜方"));
        Assert.That(Last.NationId, Is.Null);
    }

    [TestCase(GameModeType.FourSeals)]
    [TestCase(GameModeType.DiplomacyWar)]
    public void ContestedSealsNeverBreakAndSupportExpiresAfterOneRound(GameModeType mode)
    {
        battle.StartNewMatch(mode, skipPrep: true);
        Input("q", "齐");
        Input("c", "楚");
        for (int lane = 1; lane <= 3; lane++)
        {
            Input("q", "令" + lane);
            Input("c", "令" + lane);
            battle.AdjustStrongholdHp(Seal(lane).Id, 0);
            int credit = 0;
            for (int k = 0; k < 25; k++)
            {
                Input("q", "啤酒", 10);
                Assert.That(Last.ActionType, Is.EqualTo("SpawnTroop"));
                Assert.That(Last.TargetStrongholdId, Is.EqualTo($"seal_{lane}"));
                credit += Last.Amount;
            }
            Assert.That(credit, Is.EqualTo(Seal(lane).MaxHp / 4));
            Assert.That(battle.SettleCombatRound().PushAmount, Is.EqualTo(25));
            Assert.That(Seal(lane).OwnerNation, Is.EqualTo(NationId.Qi));
            Assert.That(battle.SettleCombatRound().PushAmount, Is.Zero);
            Assert.That(Seal(lane).OwnerNation, Is.Null);
        }
        Assert.That(Country(NationId.Qi).MatchDamage, Is.Zero);
        Assert.That(Country(NationId.Qi).MatchKills, Is.Zero);
        Assert.That(Country(NationId.Qi).SealScore, Is.EqualTo(75));
        Assert.That(battle.GetSnapshot().Strongholds.All(h =>
            h.Status == StrongholdStatus.Active && h.BreachedAtMs == null && h.CurrentHp == h.MaxHp), Is.True);
        Assert.That(battle.GetAllReports().All(r => r.EventType != "stronghold_breached"), Is.True);
    }

    [Test]
    public void SupportIsLocalToNationLaneAndMatchAndNeedsDeployedPlayers()
    {
        battle.StartNewMatch(GameModeType.FourSeals, skipPrep: true);
        Input("q", "齐");
        Input("c", "楚");
        for (int i = 0; i < 6; i++) Input("q", "啤酒", 9);
        for (int i = 0; i < 6; i++) Input("c", "啤酒", 9);
        Assert.That(battle.SettleCombatRound().PushAmount, Is.Zero);
        Input("q", "令2");
        Input("q", "棒棒糖", 1);
        Input("q", "令1");
        Assert.That(battle.SettleCombatRound().PushAmount, Is.Zero);
        Assert.That(Seal(2).OwnerNation, Is.Null);
        Input("q", "棒棒糖", 1);
        battle.StartNewMatch(GameModeType.FourSeals, skipPrep: true);
        Input("q", "齐");
        Input("c", "楚");
        Assert.That(battle.SettleCombatRound().PushAmount, Is.Zero);
    }

    [Test]
    public void AlliesSharePointsButOnlyTheDeployedAllyFliesTheFlag()
    {
        battle.StartNewMatch(GameModeType.DiplomacyWar, skipPrep: true);
        Input("q", "齐");
        Input("c", "楚");
        Input("c", "令2");
        Input("q", "盟楚");
        Input("c", "盟齐");
        battle.SettleCombatRound(1800000001000L);
        Assert.That(Seal(1).OwnerNation, Is.EqualTo(NationId.Qi));
        Assert.That(Seal(2).OwnerNation, Is.EqualTo(NationId.Chu));
        Assert.That(Seal(3).OwnerNation, Is.Null);
        Assert.That(Country(NationId.Qi).SealScore, Is.EqualTo(50));
        Assert.That(Country(NationId.Chu).SealScore, Is.EqualTo(50));
    }

    [TestCase(GameModeType.FourSeals)]
    [TestCase(GameModeType.DiplomacyWar)]
    public void AStalemateWithoutPointsDoesNotInventAWinnerOrALoss(GameModeType mode)
    {
        battle.UpdateConfig(new GameConfig { MatchDurationSeconds = 20, RoundIntervalSeconds = 20 });
        battle.StartNewMatch(mode, skipPrep: true);
        Input("y", "燕");
        Input("z", "赵");
        for (int k = 0; k < 20; k++) battle.TickOneSecond();
        Assert.That(battle.WinnerSummary, Does.Contain("无胜方"));
        Assert.That(Last.NationId, Is.Null);
        Assert.That(battle.GetAllPlayers().All(p => p.Wins == 0 && p.Losses == 0), Is.True);
        Assert.That(battle.GetSnapshot().Nations.All(n => n.HistoricalWins == 0 && n.HistoricalLosses == 0), Is.True);
    }

    [TestCase(GameModeType.FourSeals)]
    [TestCase(GameModeType.DiplomacyWar)]
    public void TimeoutUsesParticipatingCountriesAndRecognizesEqualScores(GameModeType mode)
    {
        battle.UpdateConfig(new GameConfig { MatchDurationSeconds = 20, RoundIntervalSeconds = 20 });
        battle.StartNewMatch(mode, skipPrep: true);
        Input("y", "燕");
        Input("z", "赵");
        Input("z", "令2");
        for (int k = 0; k < 20; k++) battle.TickOneSecond();
        Assert.That(battle.WinnerSummary, Does.Contain("并列"));
        Assert.That(Country(NationId.Qi).HistoricalWins, Is.Zero);
        Assert.That(Country(NationId.Chu).HistoricalWins, Is.Zero);
        Assert.That(Country(NationId.Yan).HistoricalWins, Is.EqualTo(1));
        Assert.That(Country(NationId.Zhao).HistoricalWins, Is.EqualTo(1));
    }

    [TestCase(GameModeType.FourSeals)]
    [TestCase(GameModeType.DiplomacyWar)]
    [TestCase(GameModeType.DuelSiege)]
    [TestCase(GameModeType.OneSiegeThree)]
    [TestCase(GameModeType.DualAlliance)]
    [TestCase(GameModeType.ThreeSiegeOne)]
    public void FieldGuardIsOwnNationOnlyFixedDurationAndCannotStack(GameModeType mode)
    {
        battle.StartNewMatch(mode, skipPrep: true);
        Input("z", "赵");
        Input("q", "齐");
        Input("q", "守护盾", 100);
        Assert.That(Last.ActionType, Is.EqualTo("ShieldDome"));
        Assert.That(Last.TargetStrongholdId, Is.Null);
        Assert.That(Last.Amount, Is.EqualTo(12));
        var owner = Country(NationId.Qi);
        Assert.That(owner.GuardSeconds, Is.EqualTo(12));
        Assert.That(owner.GuardReduction, Is.EqualTo(.12));
        Assert.That(Country(NationId.Zhao).GuardSeconds, Is.Zero);
        for (int k = 0; k < 5; k++) battle.TickOneSecond();
        Assert.That(owner.GuardSeconds, Is.EqualTo(7));
        for (int k = 0; k < 25; k++)
        {
            Input("q" + k, "齐");
            Input("q" + k, "守护盾", 4);
        }
        Assert.That(owner.GuardSeconds, Is.EqualTo(12));
        Assert.That(owner.GuardReduction, Is.EqualTo(.12));
        Assert.That(owner.MatchDefense, Is.EqualTo(120));
        Assert.That(battle.GetSnapshot().Strongholds.All(h => h.Shield == 0), Is.True);
        battle.PauseMatch();
        for (int k = 0; k < 50; k++) battle.TickOneSecond();
        Assert.That(owner.GuardSeconds, Is.EqualTo(12));
        battle.ResumeMatch();
        for (int k = 0; k < 12; k++) battle.TickOneSecond();
        Assert.That(owner.GuardSeconds, Is.Zero);
        Assert.That(owner.GuardReduction, Is.Zero);
    }

    [TestCase(GameModeType.DualAlliance)]
    [TestCase(GameModeType.ThreeSiegeOne)]
    public void CampaignDefendersRetainBoundedCityShieldAndNeverGetBothBuffs(GameModeType mode)
    {
        battle.StartNewMatch(mode, skipPrep: true);
        var objective = battle.GetSnapshot().Strongholds.Single(h => h.Status == StrongholdStatus.Active);
        for (int k = 0; k < 12; k++)
        {
            string uid = "z" + k;
            Input(uid, "赵");
            Input(uid, "守护盾", 4);
            Assert.That(Last.TargetStrongholdId, Is.EqualTo(objective.Id));
            Assert.That(Country(NationId.Zhao).GuardReduction, Is.Zero);
            Assert.That(Last.Amount, Is.InRange(0, 150));
        }
        Assert.That(objective.Shield, Is.EqualTo(objective.MaxHp));
        Assert.That(Country(NationId.Zhao).MatchDefense, Is.EqualTo(objective.MaxHp));
        Assert.That(Last.Amount, Is.Zero);
        Assert.That(objective.CurrentHp, Is.EqualTo(objective.MaxHp));
    }

    [Test]
    public void RotatedAlliancesAndSnapshotFieldsFollowTheActualSide()
    {
        battle.StartNewMatch(GameModeType.DualAlliance, skipPrep: true, rotateDualAllianceSides: true);
        Input("def", "齐");
        Input("atk", "燕");
        Input("def", "守护盾", 1);
        var fort = battle.GetSnapshot().Strongholds.Single(h => h.Status == StrongholdStatus.Active);
        Assert.That(fort.Shield, Is.EqualTo(120));
        Input("atk", "守护盾", 1);
        Assert.That(fort.Shield, Is.EqualTo(120));
        var state = JsonSerializer.SerializeToElement(Country(NationId.Yan), JsonSerializerOptions.Web);
        Assert.That(state.GetProperty("guardReduction").GetDouble(), Is.EqualTo(.12));
        Assert.That(state.GetProperty("guardSeconds").GetInt32(), Is.EqualTo(12));
        battle.CompleteMatch("本局结束", new[] { NationId.Yan });
        Assert.That(Country(NationId.Yan).GuardSeconds, Is.Zero);
        battle.StartNewMatch(GameModeType.FourSeals);
        Input("atk", "燕");
        Input("atk", "守护盾", 1);
        Assert.That(Country(NationId.Yan).GuardReduction, Is.Zero);
    }
}
