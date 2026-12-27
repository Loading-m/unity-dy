using Fenghuo.Server.Services;
using Fenghuo.Shared.Models;
using NUnit.Framework;
using System.Text.Json;

namespace Fenghuo.Tests;

[TestFixture]
public sealed class ExerciseTests
{
    [Test]
    public void RecordedRehearsalUsesCurrentAudienceGiftNames()
    {
        var result = JsonSerializer.SerializeToElement(BattleExercise.Create(65008, GameModeType.OneSiegeThree));
        var gifts = result.GetProperty("frames").EnumerateArray()
            .SelectMany(f => f.GetProperty("recentVisualEvents").EnumerateArray())
            .Where(e => e.GetProperty("giftCount").GetInt32() > 0)
            .Select(e => e.GetProperty("giftDisplayName").GetString()!)
            .ToArray();
        Assert.That(gifts.All(label => !string.IsNullOrWhiteSpace(label)));
        var names = gifts.Select(label => label.Split('·')[0].Trim()).ToHashSet();
        Assert.That(names, Is.SupersetOf(new[] { "热气球", "墨镜", "大啤酒", "加油鸭", "礼花筒" }));
        Assert.That(names.Intersect(new[] { "将军令", "降落伞", "Thuglife", "啤酒", "大嘴巴", "守护盾" }), Is.Empty);
    }

    [TestCase(GameModeType.DuelSiege, 61483)]
    [TestCase(GameModeType.DuelSiege, 43711)]
    [TestCase(GameModeType.DualAlliance, 61483)]
    [TestCase(GameModeType.ThreeSiegeOne, 43711)]
    [TestCase(GameModeType.FourSeals, 33691)]
    [TestCase(GameModeType.DiplomacyWar, 78246)]
    [TestCase(GameModeType.OneSiegeThree, 86741)]
    [TestCase(GameModeType.OneSiegeThree, 65008)]
    public void RehearsalReachesSettlement(GameModeType mode, int seed)
    {
        var result = JsonSerializer.SerializeToElement(BattleExercise.Create(seed, mode));
        var timeline = result.GetProperty("frames").EnumerateArray().ToArray();
        Assert.That(result.GetProperty("gifts").GetInt32(), Is.GreaterThan(0));
        Assert.That(timeline[0].GetProperty("phase").GetString(), Is.EqualTo("Preparing"));
        Assert.That(timeline.All(f => f.GetProperty("mode").GetString() == mode.ToString()));
        Assert.That(timeline.All(f => !f.GetProperty("deliveryLedger").GetBoolean() &&
            !f.GetProperty("marshalLedger").GetBoolean() && !f.GetProperty("commandLedger").GetBoolean() &&
            f.GetProperty("nations").EnumerateArray().All(n => n.GetProperty("marshalGranted").GetInt64() == 0 &&
                n.GetProperty("marshalConsumed").GetInt64() == 0 && !n.TryGetProperty("marshalNext", out _) &&
                n.GetProperty("pendingSorties").GetArrayLength()==0 && n.GetProperty("sortieThrough").GetInt64()==0 &&
                n.GetProperty("pendingCommands").GetArrayLength()==0 && n.GetProperty("commandThrough").GetInt64()==0)));
        Assert.That(timeline[12].GetProperty("nations").EnumerateArray().Sum(n => n.GetProperty("activePlayers").GetInt32()), Is.EqualTo(56));
        Assert.That(timeline[^1].GetProperty("settled").GetBoolean(), Is.True);
        Assert.That(timeline[^1].GetProperty("winnerSummary").GetString(), Is.Not.Empty);
        var rallies = timeline.SelectMany(frame => frame.GetProperty("recentVisualEvents").EnumerateArray()
            .Where(ev => ev.GetProperty("moraleGain").GetDouble() > 0)
            .Select(ev => (Frame:frame, Event:ev))).ToList();
        Assert.That(rallies, Is.Not.Empty);
        foreach (var (frame, ev) in rallies)
        {
            Assert.That(ev.GetProperty("actionType").GetString(), Is.EqualTo("GeneralEntrance"));
            Assert.That(ev.GetProperty("giftCount").GetInt32(), Is.Positive);
            var sender = ev.GetProperty("nationId").GetString();
            var morale = frame.GetProperty("nations").EnumerateArray()
                .Single(n => n.GetProperty("id").GetString() == sender).GetProperty("morale").GetDouble();
            Assert.That(morale, Is.InRange(ev.GetProperty("moraleGain").GetDouble(), 100d));
        }
        var skills = timeline.SelectMany(f => f.GetProperty("recentVisualEvents").EnumerateArray())
            .Where(a => a.GetProperty("actionType").GetString() == "MarshalSkill").ToArray();
        Assert.That(skills, Is.Not.Empty);
        Assert.That(skills.All(a => a.GetProperty("amount").GetInt32() == 1 &&
            a.GetProperty("giftName").GetString() == "嘉年华"), Is.True);
        foreach (var skill in skills)
            Assert.That(rallies.Any(r => r.Event.GetProperty("nationId").GetString() == skill.GetProperty("nationId").GetString()
                && r.Event.GetProperty("sequence").GetInt64() < skill.GetProperty("sequence").GetInt64()));
        if (Fenghuo.Shared.Engine.BattleEngine.IsSiege(mode))
        {
            var sides = timeline[12].GetProperty("nations").EnumerateArray()
                .ToDictionary(a => a.GetProperty("id").GetString()!, a => a.GetProperty("side").GetString());
            var gifts = timeline.SelectMany(f => f.GetProperty("recentVisualEvents").EnumerateArray())
                .Where(a => a.GetProperty("actionType").GetString() == "GeneralEntrance").ToArray();
            Assert.That(gifts.All(a => a.GetProperty("giftCount").GetInt32() > 0));
            Assert.That(gifts.Select(a => sides[a.GetProperty("nationId").GetString()!]).Distinct(),
                Is.EquivalentTo(new[] { "Attacker", "Defender" }));
            foreach (string side in new[]{"Attacker", "Defender"})
            {
                var commander = gifts.First(a => sides[a.GetProperty("nationId").GetString()!] == side);
                var nation = commander.GetProperty("nationId").GetString();
                var charges = skills.Where(a => a.GetProperty("nationId").GetString() == nation).ToArray();
                Assert.That(charges, Has.Length.EqualTo(3), "An ally without the general cannot spend his charges");
                Assert.That(charges.All(a => a.GetProperty("sequence").GetInt64() >
                    commander.GetProperty("sequence").GetInt64()));
            }
            int[] stages = timeline.SelectMany(f => f.GetProperty("strongholds").EnumerateArray())
                .Where(h => h.GetProperty("status").GetString() == "Active")
                .Select(h => h.GetProperty("stageOrder").GetInt32()).Distinct().ToArray();
            Assert.That(stages, Is.EqualTo(new[] { 1, 2, 3, 4 }));
            Assert.That(timeline[^1].GetProperty("strongholds").EnumerateArray()
                .Count(h => h.GetProperty("status").GetString() == "Breached"), Is.EqualTo(6));
        }
        else if (mode == GameModeType.DiplomacyWar)
        {
            Assert.That(timeline.Any(f => f.GetProperty("diplomacy").GetProperty("activeAlliances")
                .EnumerateArray().Any(a => a.GetProperty("active").GetBoolean())));
        }
        else
        {
            Assert.That(timeline[^1].GetProperty("nations").EnumerateArray()
                .Max(n => n.GetProperty("sealScore").GetInt32()), Is.GreaterThan(0));
        }
    }

    [Test]
    public void FullLengthExercises_MaintainProperPacingInEverySiege()
    {
        foreach (var (mode, seed) in new[]
        {
            (GameModeType.DualAlliance, 61483),
            (GameModeType.ThreeSiegeOne, 43711),
            (GameModeType.DuelSiege, 86741),
            (GameModeType.OneSiegeThree, 78246)
        })
        {
            var result = JsonSerializer.SerializeToElement(BattleExercise.Create(seed, mode, full: true));
            var timeline = result.GetProperty("frames").EnumerateArray().ToArray();
            double simSeconds = (timeline.Length - 1) * 0.5;
            Assert.That(timeline[^1].GetProperty("settled").GetBoolean(), Is.True, $"{mode} should settle");
            Assert.That(simSeconds, Is.GreaterThan(420), $"{mode} full rehearsal should not finish prematurely (<7 min), was {simSeconds}s");
        }
    }

    [Test]
    public void OuterClearance_HandlesPauseResumeAndLateDefenderSortieRace()
    {
        var engine = new Fenghuo.Shared.Engine.BattleEngine();
        engine.StartNewMatch(GameModeType.DualAlliance, skipPrep: true);
        engine.AdjustStrongholdHp("qinglandu", 0);

        var gate = engine.GetSnapshot().Strongholds.Single(s => s.Id == "yunjinguan");
        Assert.That(gate.Status, Is.EqualTo(StrongholdStatus.Active));
        Assert.That(gate.AwaitingClearance, Is.True);
        Assert.That(gate.AwaitingMarch, Is.True);
        Assert.That(engine.ConfirmOuterClear(engine.BattleId, 999), Is.False, "The column has not reached the gate yet");
        Assert.That(engine.ConfirmMarchArrival(engine.BattleId, 2), Is.True);

        // Cannot clear while paused
        engine.PauseMatch("test pause");
        Assert.That(engine.ConfirmOuterClear(engine.BattleId, 999), Is.False);
        engine.ResumeMatch();

        // Late-arriving defender GeneralEntrance advances _lastSortie; stale sequence must be rejected!
        var defUser = new Fenghuo.Shared.Protocol.EventUser { Id = "def_marshal", Nickname = "守关大将" };
        engine.ProcessUnifiedEvent(new Fenghuo.Shared.Protocol.UnifiedEvent
        {
            EventId = "def_join", Type = "comment", User = defUser, Content = "赵"
        }, bypassAdapterCheck: true);
        engine.ProcessUnifiedEvent(new Fenghuo.Shared.Protocol.UnifiedEvent
        {
            EventId = "def_sortie", Type = "gift", User = defUser,
            Gift = new Fenghuo.Shared.Protocol.GiftPayload { GiftName = "将军令", RepeatCount = 1, ComboCount = 1, GroupId = "g_def" }
        }, bypassAdapterCheck: true);

        long latestSeq = engine.GetSnapshot().RecentVisualEvents.Last().Sequence;
        Assert.That(engine.ConfirmOuterClear(engine.BattleId, latestSeq - 1), Is.False, "Must reject ack older than latest defender sortie");
        Assert.That(engine.GetSnapshot().Strongholds.Single(s => s.Id == "yunjinguan").AwaitingClearance, Is.True);

        // Once Unity observes >= latestSeq and clears all outside defenders, confirmation succeeds
        Assert.That(engine.ConfirmOuterClear(engine.BattleId, latestSeq), Is.True);
        Assert.That(engine.GetSnapshot().Strongholds.Single(s => s.Id == "yunjinguan").AwaitingClearance, Is.False);
    }
}
