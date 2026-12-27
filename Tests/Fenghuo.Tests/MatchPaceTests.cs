using System.Text.Json;
using Fenghuo.Shared.Engine;
using Fenghuo.Shared.Models;
using Fenghuo.Shared.Protocol;
using NUnit.Framework;

namespace Fenghuo.Tests;

[TestFixture]
public sealed class MatchPaceTests
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    [TestCase(600, .86f, .80f, .875f, 400)]
    [TestCase(900, .93f, .90f, .95f, 600)]
    [TestCase(1500, 1f, 1f, 1f, 1000)]
    [TestCase(2700, 1.10f, 1.12f, 1.0833333f, 1800)]
    [TestCase(5400, 1.18f, 1.25f, 1.1666667f, 3600)]
    public void EachPresetMatchesAllSiegesAndWirePreview(int seconds, float troop, float marshal, float horse, int ferry)
    {
        var config = new GameConfig { MatchDurationSeconds = seconds };
        var preview = JsonSerializer.SerializeToElement(config, Web);
        int[] expected = [ferry, ferry, ferry * 4 / 5, ferry * 4 / 5, ferry * 4 / 5, ferry * 3];
        Assert.That(preview.GetProperty("qinglanduStartHp").GetInt32(), Is.EqualTo(expected[0]));
        Assert.That(preview.GetProperty("yunjinguanStartHp").GetInt32(), Is.EqualTo(expected[1]));
        Assert.That(preview.GetProperty("sanyintaiEachStartHp").GetInt32(), Is.EqualTo(expected[2]));
        Assert.That(preview.GetProperty("wangqitaiStartHp").GetInt32(), Is.EqualTo(expected[5]));
        var engine = new BattleEngine();
        engine.UpdateConfig(config);
        foreach (var mode in new[] { GameModeType.DualAlliance, GameModeType.ThreeSiegeOne, GameModeType.DuelSiege, GameModeType.OneSiegeThree })
        {
            engine.StartNewMatch(mode, skipPrep: true);
            var s = engine.GetSnapshot();
            Assert.That(s.RemainingSeconds, Is.EqualTo(seconds));
            Assert.That(s.Strongholds.Select(h => h.MaxHp), Is.EqualTo(expected));
            Assert.That(s.Strongholds.Select(h => h.CurrentHp), Is.EqualTo(expected));
            var state = JsonSerializer.SerializeToElement(s, Web);
            foreach (var data in new[] { preview, state })
            {
                Assert.That(data.GetProperty("matchDurationSeconds").GetInt32(), Is.EqualTo(seconds));
                Assert.That(data.GetProperty("troopHealthScale").GetSingle(), Is.EqualTo(troop));
                Assert.That(data.GetProperty("marshalHealthScale").GetSingle(), Is.EqualTo(marshal));
                Assert.That(data.GetProperty("horseHealthScale").GetSingle(), Is.EqualTo(horse));
            }
            Assert.That(4.8f * s.HorseHealthScale, Is.LessThanOrEqualTo(5.60001f));
        }
    }

    [TestCase(true)]
    [TestCase(false)]
    public void SavingTheNextPresetCannotRetuneAPreparingOrFightingMatch(bool force)
    {
        var engine = new BattleEngine();
        var first = new GameConfig { MatchDurationSeconds = 600, PrepDurationSeconds = 1 };
        engine.HydratePersistentState(first, [], [], []);
        var next = new GameConfig { MatchDurationSeconds = 5400, PrepDurationSeconds = 30, YunjinguanHp = 500 };
        engine.UpdateConfig(next);
        engine.TickOneSecond();
        var lobby = engine.GetSnapshot();
        Assert.That(lobby.RemainingSeconds, Is.EqualTo(1), "An empty lobby must not count down.");
        Assert.That(lobby.MatchDurationSeconds, Is.EqualTo(600));
        Assert.That(lobby.TroopHealthScale, Is.EqualTo(.86f));
        Assert.That(lobby.Strongholds[1].MaxHp, Is.EqualTo(400));
        if (force) engine.ForceStartFighting();
        else
        {
            Assert.That(engine.ProcessUnifiedEvent(new UnifiedEvent
            {
                User = new EventUser { Id = "pace", Nickname = "pace" }, Content = "齐"
            }, bypassAdapterCheck: true).Accepted, Is.True);
            engine.TickOneSecond();
        }
        var fighting = engine.GetSnapshot();
        Assert.That(fighting.Phase, Is.EqualTo(BattlePhase.Fighting));
        Assert.That(fighting.RemainingSeconds, Is.EqualTo(600));
        next.MatchDurationSeconds = 2700;
        engine.TickOneSecond();
        var active = engine.GetSnapshot();
        Assert.That(active.RemainingSeconds, Is.EqualTo(599));
        Assert.That(active.MatchDurationSeconds, Is.EqualTo(600));
        Assert.That(active.MarshalHealthScale, Is.EqualTo(.8f));
        Assert.That(active.HorseHealthScale, Is.EqualTo(.875f));
        Assert.That(active.Strongholds[1].MaxHp, Is.EqualTo(400));
        next.MatchDurationSeconds = 5400;
        engine.StartNewMatch(GameModeType.DualAlliance);
        var fresh = engine.GetSnapshot();
        Assert.That(fresh.RemainingSeconds, Is.EqualTo(30));
        Assert.That(fresh.MatchDurationSeconds, Is.EqualTo(5400));
        Assert.That(fresh.TroopHealthScale, Is.EqualTo(1.18f));
        Assert.That(fresh.Strongholds[1].MaxHp, Is.EqualTo(1800));
        engine.ForceStartFighting();
        Assert.That(engine.GetSnapshot().RemainingSeconds, Is.EqualTo(5400));
    }

    [TestCase(500, 400, 1500)]
    [TestCase(1000, 800, 3000)]
    [TestCase(3000, 2400, 9000)]
    public void RepeatedConfigRoundTripsDoNotCompoundDurability(int ferry, int camp, int royal)
    {
        var config = new GameConfig
        {
            QinglanduHp = ferry, YunjinguanHp = ferry, SanyintaiEachHp = camp, WangqitaiHp = royal
        };
        var engine = new BattleEngine();
        foreach (var seconds in new[] { 600, 5400, 900, 1500 })
        {
            config.MatchDurationSeconds = seconds;
            config = JsonSerializer.Deserialize<GameConfig>(JsonSerializer.Serialize(config, Web), Web)!;
            engine.UpdateConfig(config);
            engine.StartNewMatch(GameModeType.ThreeSiegeOne);
            Assert.That(engine.GetSnapshot().Strongholds.Select(h => h.MaxHp),
                Is.EqualTo(new[] { ferry, ferry, camp, camp, camp, royal }.Select(hp => hp * seconds / 1500)));
            Assert.That(config.QinglanduHp, Is.EqualTo(ferry));
            Assert.That(config.WangqitaiHp, Is.EqualTo(royal));
        }
    }

    [TestCase(0)]
    [TestCase(84)]
    [TestCase(115)]
    [TestCase(599)]
    [TestCase(1200)]
    [TestCase(int.MaxValue)]
    public void CustomClocksKeepAuthoredDurabilityAndNeutralHealth(int seconds)
    {
        var engine = new BattleEngine();
        engine.UpdateConfig(new GameConfig { MatchDurationSeconds = seconds, QinglanduHp = 119, YunjinguanHp = 207 });
        engine.StartNewMatch(GameModeType.DualAlliance, skipPrep: true);
        var state = engine.GetSnapshot();
        Assert.That(state.MatchDurationSeconds, Is.EqualTo(seconds));
        Assert.That(state.RemainingSeconds, Is.EqualTo(seconds));
        Assert.That(state.Strongholds[0].MaxHp, Is.EqualTo(119));
        Assert.That(state.Strongholds[1].MaxHp, Is.EqualTo(207));
        Assert.That(new[] { state.TroopHealthScale, state.MarshalHealthScale, state.HorseHealthScale }, Is.All.EqualTo(1f));
    }

    [TestCase(GameModeType.DiplomacyWar, 753)]
    [TestCase(GameModeType.FourSeals, 753)]
    public void NonSiegeModesOnlyApplyPersonnelScales(GameModeType mode, int expected)
    {
        var engine = new BattleEngine();
        engine.UpdateConfig(new GameConfig { MatchDurationSeconds = 5400, SanyintaiEachHp = 753 });
        engine.StartNewMatch(mode);
        var s = engine.GetSnapshot();
        Assert.That(s.Strongholds.Select(h => h.MaxHp), Is.All.EqualTo(expected));
        Assert.That(s.TroopHealthScale, Is.EqualTo(1.18f));
        Assert.That(s.MarshalHealthScale, Is.EqualTo(1.25f));
        Assert.That(s.HorseHealthScale, Is.EqualTo(1.1666667f));
    }

    [Test]
    public void StalePreviewFieldsAreIgnoredAndLegacySnapshotsRemainNeutral()
    {
        var cfg = JsonSerializer.Deserialize<GameConfig>(
            """{"matchDurationSeconds":600,"qinglanduStartHp":999,"troopHealthScale":25,"yunjinguanHp":1}""", Web)!;
        Assert.That(cfg.TroopHealthScale, Is.EqualTo(.86f));
        Assert.That(cfg.QinglanduStartHp, Is.EqualTo(400));
        Assert.That(cfg.YunjinguanStartHp, Is.EqualTo(1));
        cfg.MatchDurationSeconds = 5400;
        cfg.WangqitaiHp = int.MaxValue;
        Assert.That(cfg.WangqitaiStartHp, Is.EqualTo(int.MaxValue));
        var s = JsonSerializer.Deserialize<BattleSnapshot>("{}", Web)!;
        Assert.That(s.MatchDurationSeconds, Is.EqualTo(1500));
        Assert.That(new[] { s.TroopHealthScale, s.MarshalHealthScale, s.HorseHealthScale }, Is.All.EqualTo(1f));
    }
}
