using System.Text.Json;
using Fenghuo.Server.Hubs;
using Fenghuo.Server.Services;
using Fenghuo.Server.Storage;
using Fenghuo.Shared.Engine;
using Fenghuo.Shared.Models;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace Fenghuo.Tests;

// No listener, network, captured events or wall-clock sleeps. The roster is
// empty by design: a connected renderer is different from soldiers on a point.
[TestFixture]
public sealed class RuntimeFieldClockTests
{
    private sealed class Clock : TimeProvider
    {
        public long Millis = 1_800_000_000_000;
        public override long TimestampFrequency => 1000;
        public override long GetTimestamp() => Millis;
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.FromUnixTimeMilliseconds(Millis);
    }
    private static readonly Dictionary<NationId, FieldStrength> Empty =
        Enum.GetValues<NationId>().ToDictionary(id => id, _ => new FieldStrength(0, 0, [0,0,0]));
    private BattleEngine game = null!;
    private Clock clock = null!;
    private bool Waiting => game.GetSnapshot().WaitingForField;
    private NationState Qi => game.GetSnapshot().Nations.Single(n => n.Id == NationId.Qi);
    private void Send(string? battle = null, int? round = null, long? sample = null, int stage = 1) =>
        game.ReceiveRuntimeField(battle ?? game.BattleId, round ?? game.RoundNumber, stage,
            sample ?? clock.Millis, Empty);

    [SetUp]
    public void Prepare()
    {
        clock = new Clock();
        game = new BattleEngine();
        game.EnableRuntimeFieldClock(clock);
    }

    [Test]
    public void EmptyLobbyAndLastPreparationSecondAreDistinct()
    {
        game.Config.PrepDurationSeconds = 1;
        game.StartNewMatch(GameModeType.DualAlliance);
        Assert.That(Waiting, Is.False);
        game.TickIfFieldPresent();
        Assert.That(game.RemainingSeconds, Is.EqualTo(1));
        Qi.ActivePlayers = 1;
        Assert.That(Waiting, Is.True);
        game.TickIfFieldPresent();
        Assert.That(game.Phase, Is.EqualTo(BattlePhase.Preparing));
        Send();
        Assert.That(Waiting, Is.False);
        Assert.That(game.GetSnapshot().FieldReady, Is.False);
        game.DisconnectRuntimeField();
        game.TickIfFieldPresent();
        Assert.That(game.RemainingSeconds, Is.EqualTo(1));
        clock.Millis += 500;
        Send();
        game.TickIfFieldPresent();
        Assert.That(game.Phase, Is.EqualTo(BattlePhase.Fighting));
        Assert.That(game.RemainingSeconds, Is.EqualTo(game.GetSnapshot().MatchDurationSeconds));
    }

    [TestCase(GameModeType.DualAlliance, 1)]
    [TestCase(GameModeType.ThreeSiegeOne, 1)]
    [TestCase(GameModeType.FourSeals, 3)]
    [TestCase(GameModeType.DiplomacyWar, 3)]
    [TestCase(GameModeType.DuelSiege, 1)]
    [TestCase(GameModeType.OneSiegeThree, 1)]
    public void FirstReportExpiryAndReconnectNeverRepayMissedTime(GameModeType mode, int stage)
    {
        game.StartNewMatch(mode, skipPrep: true);
        int initial = game.RemainingSeconds, interval = game.SecondsUntilNextRound;
        Qi.AttackSpeedSeconds = 10;
        Assert.That(Waiting, Is.True);
        game.TickIfFieldPresent();
        Assert.That(game.RemainingSeconds, Is.EqualTo(initial));
        Send(stage: stage);
        clock.Millis += 2499;
        Assert.That(Waiting, Is.False);
        game.TickIfFieldPresent();
        Assert.That(game.RemainingSeconds, Is.EqualTo(initial - 1));
        clock.Millis++;
        Assert.That(Waiting, Is.True);
        Assert.That(game.GetSnapshot().FieldReady, Is.False);
        for (int i = 0; i < 45; i++)
        {
            clock.Millis += 1000;
            Assert.That(game.TickIfFieldPresent(), Is.False);
        }
        Assert.That(game.RemainingSeconds, Is.EqualTo(initial - 1));
        Assert.That(game.SecondsUntilNextRound, Is.EqualTo(interval - 1));
        Assert.That(Qi.AttackSpeedSeconds, Is.EqualTo(9));
        Assert.That(game.RoundNumber, Is.Zero);
        Send(stage: stage);
        game.TickIfFieldPresent();
        Assert.That(game.RemainingSeconds, Is.EqualTo(initial - 2));
        Assert.That(Qi.AttackSpeedSeconds, Is.EqualTo(8));
    }

    [Test]
    public void MarchReportsRunTheClockWithoutInventingAnOccupation()
    {
        game.ForceStartFighting();
        Qi.ActivePlayers = 1;
        game.AdjustStrongholdHp("qinglandu", 1);
        var force = new Dictionary<NationId,FieldStrength>(Empty) { [NationId.Qi] = new(3, 0, [3,0,0]) };
        for (int tick = 0; tick <= 4; ++tick)
        {
            clock.Millis += 1000;
            game.ReceiveRuntimeField(game.BattleId, game.RoundNumber, 1, clock.Millis, force);
            game.TickIfFieldPresent();
        }
        StrongholdState Gate() => game.GetSnapshot().Strongholds.Single(h => h.StageOrder == 2);
        Assert.That(Gate().AwaitingMarch, Is.True);
        int initial = game.RemainingSeconds, gate = Gate().CurrentHp;
        for (int tick = 0; tick < 5; ++tick)
        {
            clock.Millis += 1000;
            Send(stage:2);
            game.TickIfFieldPresent();
        }
        Assert.That(Waiting, Is.False);
        Assert.That(game.GetSnapshot().FieldReady, Is.False);
        Assert.That(game.RemainingSeconds, Is.EqualTo(initial - 5));
        Assert.That(Gate().CurrentHp, Is.EqualTo(gate));
        game.DisconnectRuntimeField();
        Send(stage:2); // delayed duplicate
        Assert.That(Waiting, Is.True);
        game.TickIfFieldPresent();
        Assert.That(game.RemainingSeconds, Is.EqualTo(initial - 5));
        clock.Millis += 500;
        Send(stage:2);
        Assert.That(game.ConfirmMarchArrival(game.BattleId, 2), Is.True);
        Assert.That(Waiting, Is.False);
        Assert.That(game.ConfirmOuterClear(game.BattleId, 0), Is.False);
    }

    [Test]
    public void RoundRolloverRetainsOnlyTheUnexpiredSampleAndNewBattleNeedsNewReporter()
    {
        game.Config.RoundIntervalSeconds = 1;
        game.StartNewMatch(GameModeType.OneSiegeThree, skipPrep:true);
        var original = game.BattleId;
        Send();
        clock.Millis += 1000;
        game.TickIfFieldPresent();
        Assert.That(game.RoundNumber, Is.EqualTo(1));
        Assert.That(Waiting, Is.False);
        Send(round:0);
        clock.Millis += 1500;
        Assert.That(Waiting, Is.True);
        Send();
        Assert.That(Waiting, Is.False);
        game.StartNewMatch(GameModeType.OneSiegeThree, skipPrep:true);
        Assert.That(Waiting, Is.True);
        Send(battle:original, round:0);
        Assert.That(Waiting, Is.True);
        Send();
        Assert.That(Waiting, Is.False);
    }

    [Test]
    public void DelayedFutureOrDuplicateDataCannotExtendLifetime()
    {
        game.ForceStartFighting();
        Send(sample:clock.Millis - 2500);
        Send(sample:clock.Millis + 501);
        Send(stage:5);
        Assert.That(Waiting, Is.True);
        long sample = clock.Millis - 2100;
        Send(sample:sample);
        Assert.That(Waiting, Is.False);
        clock.Millis += 399;
        Send(sample:sample);
        Assert.That(Waiting, Is.False);
        clock.Millis++;
        Assert.That(Waiting, Is.True);
        Assert.That(game.GetSnapshot().FieldReady, Is.False);
    }

    [Test]
    public void DisconnectReconnectAndExpiryCannotResumePauseOrReopenSettlement()
    {
        game.ForceStartFighting();
        int initial = game.RemainingSeconds;
        Send();
        game.PauseMatch();
        game.DisconnectRuntimeField();
        Assert.That(Waiting, Is.False);
        clock.Millis += 5000;
        Send();
        game.TickIfFieldPresent();
        Assert.That(game.Phase, Is.EqualTo(BattlePhase.Paused));
        Assert.That(game.RemainingSeconds, Is.EqualTo(initial));
        game.ResumeMatch();
        Assert.That(Waiting, Is.False);
        game.DisconnectRuntimeField();
        Assert.That(Waiting, Is.True);
        game.PauseMatch();
        game.ResumeMatch();
        Assert.That(Waiting, Is.True);
        game.TickIfFieldPresent();
        Assert.That(game.RemainingSeconds, Is.EqualTo(initial));
        game.CompleteMatch("结束", []);
        int final = game.RemainingSeconds;
        clock.Millis += 500;
        Send();
        Assert.That(game.TickIfFieldPresent(), Is.False);
        Assert.That(Waiting, Is.False);
        Assert.That(game.Phase, Is.EqualTo(BattlePhase.Settlement));
        Assert.That(game.RemainingSeconds, Is.EqualTo(final));
    }

    [Test]
    public void DirectTicksStayIndependentForExercisesAndOccupationTests()
    {
        var offline = new BattleEngine();
        offline.EnableFieldAuthority(clock);
        offline.ForceStartFighting();
        int initial = offline.RemainingSeconds;
        Assert.That(offline.GetSnapshot().WaitingForField, Is.False);
        offline.TickOneSecond();
        Assert.That(offline.RemainingSeconds, Is.EqualTo(initial - 1));
    }

    [Test]
    public void RuntimeUsesHubEvidenceAndPublishesWaitingFlagWithoutStartingService()
    {
        var dir = Directory.CreateTempSubdirectory("fenghuo-clock-tests-");
        try
        {
            var hub = new BattleWebSocketHub();
            using var runtime = new BattleRuntimeService(new FenghuoRepository(dir.FullName),
                hub, NullLogger<BattleRuntimeService>.Instance);
            game = runtime.Engine;
            game.ForceStartFighting();
            var first = JsonSerializer.SerializeToElement(game.GetSnapshot(), JsonSerializerOptions.Web);
            Assert.That(first.GetProperty("waitingForField").GetBoolean(), Is.True);
            hub.FieldObserved!(game.BattleId, 0, 1, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), Empty);
            Assert.That(Waiting, Is.False);
            hub.FieldLost!();
            Assert.That(Waiting, Is.True);
            Assert.That(game.GetSnapshot().FieldReady, Is.False);
        }
        finally { dir.Delete(recursive:true); }
    }
}
