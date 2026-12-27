using System.Diagnostics;
using Fenghuo.Server.DanmakuProviders;
using Fenghuo.Server.Storage;
using Fenghuo.Shared.Engine;
using Fenghuo.Shared.Models;
using Fenghuo.Shared.Protocol;
using NUnit.Framework;

namespace Fenghuo.Tests;

[TestFixture]
public sealed class FenghuoCoreTests
{
    [Test]
    public void FreePlayerLaneShift_MatchesExactConversationBenchmarks()
    {
        // Turn 14 exact benchmarks: 6v6 players, stronghold HP = 620
        int pushBalanced = BattleEngine.CalculateLanePush(frontAttackers: 4, frontDefenders: 4, flankAttackers: 2, flankDefenders: 2);
        Assert.That(pushBalanced, Is.EqualTo(115));
        Assert.That(620 - pushBalanced, Is.EqualTo(505));

        int pushFlankShift = BattleEngine.CalculateLanePush(frontAttackers: 3, frontDefenders: 4, flankAttackers: 3, flankDefenders: 2);
        Assert.That(pushFlankShift, Is.EqualTo(123));
        Assert.That(620 - pushFlankShift, Is.EqualTo(497));

        int pushDefenderCounter = BattleEngine.CalculateLanePush(frontAttackers: 3, frontDefenders: 3, flankAttackers: 3, flankDefenders: 3);
        Assert.That(pushDefenderCounter, Is.EqualTo(115));
        Assert.That(620 - pushDefenderCounter, Is.EqualTo(505));
    }

    [Test]
    public void FourStageSiege_UnlocksInOrderAndRemovesWangqitaiReduction()
    {
        var engine = new BattleEngine();
        engine.StartNewMatch(GameModeType.DualAlliance, skipPrep: true);

        var snap = engine.GetSnapshot();
        Assert.That(snap.Strongholds.Single(s => s.Id == "qinglandu").Status, Is.EqualTo(StrongholdStatus.Active));
        Assert.That(snap.Strongholds.Single(s => s.Id == "yunjinguan").Status, Is.EqualTo(StrongholdStatus.Locked));

        // Breach Stage 1 -> unlocks Stage 2
        engine.AdjustStrongholdHp("qinglandu", 0);
        snap = engine.GetSnapshot();
        Assert.That(snap.Strongholds.Single(s => s.Id == "yunjinguan").Status, Is.EqualTo(StrongholdStatus.Active));

        var gate=engine.GetSnapshot().Strongholds.Single(h=>h.Id=="yunjinguan");
        Assert.That(gate.AwaitingClearance);
        var hp=gate.CurrentHp;
        engine.AdjustStrongholdHp("yunjinguan",0);
        Assert.That(gate.CurrentHp,Is.EqualTo(hp));
        Assert.That(engine.ConfirmOuterClear("previous",0),Is.False);
        Assert.That(engine.ConfirmMarchArrival(engine.BattleId,2),Is.True);
        Assert.That(engine.ConfirmOuterClear(engine.BattleId,0),Is.True);
        Assert.That(engine.ConfirmOuterClear(engine.BattleId,0),Is.False);
        // Breach Stage 2 -> unlocks 3 Seals (三印台)
        for(int i=1;i<=4;i++){
            engine.TickOneSecond();engine.TickOneSecond();
            Assert.That(engine.ConfirmRamImpact(engine.BattleId,i),Is.True);
        }
        Assert.That(engine.ConfirmMarchArrival(engine.BattleId,3),Is.True);
        snap = engine.GetSnapshot();
        Assert.That(snap.Strongholds.Where(s => s.StageOrder == 3).All(s => s.Status == StrongholdStatus.Active), Is.True);
        Assert.That(snap.Strongholds.Single(s => s.Id == "wangqitai").DefenseReduction, Is.EqualTo(0.50).Within(0.001));

        // Breach all 3 seals -> unlocks 王旗台 & removes defense reduction & enters FinalBattle
        engine.AdjustStrongholdHp("sanyintai_1", 0);
        engine.AdjustStrongholdHp("sanyintai_2", 0);
        engine.AdjustStrongholdHp("sanyintai_3", 0);
        Assert.That(engine.ConfirmMarchArrival(engine.BattleId,4),Is.True);
        snap = engine.GetSnapshot();
        var king = snap.Strongholds.Single(s => s.Id == "wangqitai");
        Assert.That(king.Status, Is.EqualTo(StrongholdStatus.Active));
        Assert.That(king.DefenseReduction, Is.EqualTo(0.0));
        Assert.That(snap.Phase, Is.EqualTo(BattlePhase.FinalBattle));
    }

    [Test]
    public void ManualHpAdjustment_CannotSkipSiegeOrReduceAnUnclearedGateByClamping()
    {
        var engine = new BattleEngine();
        engine.StartNewMatch(GameModeType.DualAlliance, skipPrep: true);
        var king = engine.GetSnapshot().Strongholds.Single(h => h.Id == "wangqitai");
        engine.AdjustStrongholdHp("wangqitai", 0);
        Assert.That(engine.Settled, Is.False);
        Assert.That(king.Status, Is.EqualTo(StrongholdStatus.Locked));
        Assert.That(king.CurrentHp, Is.EqualTo(king.MaxHp));

        engine.AdjustStrongholdHp("qinglandu", 0);
        var gate = engine.GetSnapshot().Strongholds.Single(h => h.Id == "yunjinguan");
        int original = gate.CurrentHp;
        engine.AdjustStrongholdHp(gate.Id, original, maxHp: 1);
        Assert.That(gate.AwaitingClearance, Is.True);
        Assert.That(gate.MaxHp, Is.EqualTo(original));
        Assert.That(gate.CurrentHp, Is.EqualTo(original));

        Assert.That(engine.ConfirmMarchArrival(engine.BattleId,2),Is.True);
        Assert.That(engine.ConfirmOuterClear(engine.BattleId, 0), Is.True);
        engine.AdjustStrongholdHp(gate.Id, original, maxHp: original - 1);
        Assert.That(gate.CurrentHp, Is.EqualTo(original - 1));
    }

    [Test]
    public void DiplomacyWar_QiPlusChuMutualVote_DefeatsYan3AndExpiresAfter60s()
    {
        // Turn 16 exact scenario: Central seal (lane 1): Qi 2, Chu 2, Yan 3, Zhao 1
        var engine = new BattleEngine();
        engine.StartNewMatch(GameModeType.DiplomacyWar, skipPrep: true);
        var now = 1_800_000_000_000L;

        void AddPlayer(string uid, string nationCmd)
        {
            engine.ProcessUnifiedEvent(new UnifiedEvent
            {
                AdapterId = "mock", ConnectionEpoch = 1, Type = "comment", Timestamp = now,
                User = new EventUser { Id = uid, Nickname = uid }, Content = nationCmd
            });
        }

        AddPlayer("q1", "齐"); AddPlayer("q2", "齐");
        AddPlayer("c1", "楚"); AddPlayer("c2", "楚");
        AddPlayer("y1", "燕"); AddPlayer("y2", "燕"); AddPlayer("y3", "燕");
        AddPlayer("z1", "赵");

        // Before alliance: Yan (3) wins seal_1
        engine.SettleCombatRound(now);
        var beforeSnap = engine.GetSnapshot();
        Assert.That(beforeSnap.Nations.Single(n => n.Id == NationId.Yan).SealScore, Is.EqualTo(25));
        Assert.That(beforeSnap.Nations.Single(n => n.Id == NationId.Qi).SealScore, Is.EqualTo(0));

        // Mutual diplomacy votes: Qi -> 盟楚, Chu -> 盟齐
        engine.ProcessUnifiedEvent(new UnifiedEvent
        {
            AdapterId = "mock", ConnectionEpoch = 1, Type = "comment", Timestamp = now,
            User = new EventUser { Id = "q1", Nickname = "q1" }, Content = "盟楚"
        });
        engine.ProcessUnifiedEvent(new UnifiedEvent
        {
            AdapterId = "mock", ConnectionEpoch = 1, Type = "comment", Timestamp = now,
            User = new EventUser { Id = "c1", Nickname = "c1" }, Content = "盟齐"
        });

        var alliedSnap = engine.GetSnapshot();
        Assert.That(alliedSnap.Diplomacy.ActiveAlliances.Count, Is.EqualTo(1));

        // Now Qi(2)+Chu(2)=4 beats Yan(3), both Qi and Chu gain +25 shared seal score!
        engine.SettleCombatRound(now + 1000);
        var afterRound = engine.GetSnapshot();
        Assert.That(afterRound.Nations.Single(n => n.Id == NationId.Qi).SealScore, Is.EqualTo(25));
        Assert.That(afterRound.Nations.Single(n => n.Id == NationId.Chu).SealScore, Is.EqualTo(25));
        Assert.That(afterRound.Nations.Single(n => n.Id == NationId.Yan).SealScore, Is.EqualTo(25)); // unchanged

        // After 60 seconds, alliance dissolves automatically
        engine.TickOneSecond(now + 61_000);
        engine.SettleCombatRound(now + 62_000);
        var expiredSnap = engine.GetSnapshot();
        Assert.That(expiredSnap.Nations.Single(n => n.Id == NationId.Yan).SealScore, Is.EqualTo(50));
    }

    [Test]
    public void ThreeSiegeOne_And_OneSiegeThree_ModesOperateCorrectly()
    {
        var engine = new BattleEngine();
        engine.StartNewMatch(GameModeType.ThreeSiegeOne, skipPrep: true, threeSiegeDefender: NationId.Zhao);
        var snap3v1 = engine.GetSnapshot();
        Assert.That(snap3v1.Nations.Single(n => n.Id == NationId.Zhao).Side, Is.EqualTo(FactionSide.Defender));
        Assert.That(snap3v1.Nations.Count(n => n.Side == FactionSide.Attacker), Is.EqualTo(3));

        // Compare defender bonus effect
        int noBonus = BattleEngine.CalculateLanePush(4, 4, 2, 2, defenderBonus: 0.0);
        int withBonus = BattleEngine.CalculateLanePush(4, 4, 2, 2, defenderBonus: 0.45);
        Assert.That(withBonus, Is.LessThan(noBonus));

        engine.StartNewMatch(GameModeType.OneSiegeThree, skipPrep: true);
        var joint = engine.GetSnapshot();
        Assert.That(joint.Nations.Single(n => n.Id == NationId.Qi).Side, Is.EqualTo(FactionSide.Attacker));
        Assert.That(joint.Nations.Count(n => n.Side == FactionSide.Defender), Is.EqualTo(3));
        Assert.That(engine.SettleCombatRound().PushAmount, Is.Zero);
    }

    [Test]
    public void MonthlyMixedMerit_NationSwitch_And_SqliteWalPersistence()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"fenghuo_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var repo = new FenghuoRepository(tempDir);
            var engine = new BattleEngine();
            var cfg = new GameConfig { AllowMidMatchNationSwitch = true };
            var seedPlayer = new PlayerProfile
            {
                Uid = "uid_888",
                Nickname = "醉清风",
                NationId = NationId.Qi,
                PermanentMerit = 900,
                SeasonMerit = 900,
                NationHistoricalMerit = new Dictionary<NationId, long> { [NationId.Qi] = 900 }
            };
            engine.HydratePersistentState(cfg, BattleEngine.DefaultGiftRules(), new[] { seedPlayer }, Array.Empty<NationState>());

            // Two battles in the same month. Placement alone grants no award.
            engine.StartNewMatch(GameModeType.DualAlliance, skipPrep: true);
            var p = engine.GetAllPlayers().Single(x => x.Uid == "uid_888");
            p.MatchMerit = 37;
            Assert.That(engine.CompleteMatch("齐国胜", new[] { NationId.Qi }), Is.True);
            // Calling CompleteMatch again must be idempotent (no double credit!)
            Assert.That(engine.CompleteMatch("重复结算", new[] { NationId.Qi }), Is.False);

            Assert.That(repo.PersistBattleState(engine.GetSnapshot(), engine.GetAllPlayers(), engine.GetAllReports()), Is.True);
            // Persisting same settled battleId again returns false (idempotent DB lock)
            Assert.That(repo.PersistBattleState(engine.GetSnapshot(), engine.GetAllPlayers(), engine.GetAllReports()), Is.False);

            repo.SaveConfig(engine.Config);
            // Switching nations does not transfer earlier country merit.
            engine.StartNewMatch(GameModeType.DualAlliance, skipPrep: true);
            engine.ChangePlayerNation("uid_888", NationId.Yan);
            engine.ProcessUnifiedEvent(new UnifiedEvent
            {
                AdapterId = "mock", ConnectionEpoch = 1, Type = "comment",
                User = new EventUser { Id = "uid_other", Nickname = "其他侠客" }, Content = "楚"
            });
            engine.GetAllPlayers().Single(x => x.Uid == "uid_other").MatchMerit = 100;
            engine.GetAllPlayers().Single(x => x.Uid == "uid_888").MatchMerit = 18;
            engine.CompleteMatch("第二局结算", new[] { NationId.Yan });
            repo.PersistBattleState(engine.GetSnapshot(), engine.GetAllPlayers(), engine.GetAllReports());

            // Simulate process restart: reload fresh engine from SQLite WAL + test Backup/Restore!
            var backupFile = repo.CreateBackup("unit_test");
            Assert.That(repo.ListBackups(), Does.Contain(backupFile));

            var reloadedRepo = new FenghuoRepository(tempDir);
            var reloadedPlayer = reloadedRepo.LoadAllPlayers().Single(x => x.Uid == "uid_888");
            Assert.That(reloadedPlayer.PermanentMerit, Is.EqualTo(955));
            Assert.That(reloadedPlayer.NationHistoricalMerit[NationId.Qi], Is.EqualTo(937));
            Assert.That(reloadedPlayer.NationHistoricalMerit[NationId.Yan], Is.EqualTo(18));
            Assert.That(reloadedPlayer.SeasonMerit, Is.EqualTo(955));
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
        }
    }

    [Test]
    public void CrossSourceGiftComboDedup_StaleEpochRejection_And_UltimateDamageCap()
    {
        var engine = new BattleEngine();
        engine.StartNewMatch(GameModeType.DualAlliance, skipPrep: true);
        engine.Deduplicator.SwitchActiveAdapter("dyhub", newEpoch: 10);

        // 1. Event from inactive adapter ('livetap') is rejected
        var inactiveRes = engine.ProcessUnifiedEvent(new UnifiedEvent
        {
            AdapterId = "livetap", ConnectionEpoch = 10, EventId = "ev_inactive", Type = "comment",
            User = new EventUser { Id = "u1", Nickname = "大侠" }, Content = "齐"
        });
        Assert.That(inactiveRes.Accepted, Is.False);

        // 2. Event from stale connectionEpoch (< 10) is rejected
        var staleRes = engine.ProcessUnifiedEvent(new UnifiedEvent
        {
            AdapterId = "dyhub", ConnectionEpoch = 9, EventId = "ev_stale", Type = "comment",
            User = new EventUser { Id = "u1", Nickname = "大侠" }, Content = "齐"
        });
        Assert.That(staleRes.Accepted, Is.False);

        // 3. Valid join + gift combo=2 via DyHub
        engine.ProcessUnifiedEvent(new UnifiedEvent
        {
            AdapterId = "dyhub", ConnectionEpoch = 10, EventId = "ev_join", Type = "comment",
            User = new EventUser { Id = "u1", Nickname = "大侠" }, Content = "齐"
        });
        var gift1 = engine.ProcessUnifiedEvent(new UnifiedEvent
        {
            AdapterId = "dyhub", ConnectionEpoch = 10, EventId = "ev_g1", Type = "gift",
            User = new EventUser { Id = "u1", Nickname = "大侠" },
            Gift = new GiftPayload { GiftName = "啤酒", RepeatCount = 2, ComboCount = 2, GroupId = "grp_99" }
        });
        Assert.That(gift1.Accepted, Is.True);
        Assert.That(gift1.EffectiveGiftDelta, Is.EqualTo(2));

        // 4. Duplicate eventId rejected
        var dup = engine.ProcessUnifiedEvent(new UnifiedEvent
        {
            AdapterId = "dyhub", ConnectionEpoch = 10, EventId = "ev_g1", Type = "gift",
            User = new EventUser { Id = "u1", Nickname = "大侠" },
            Gift = new GiftPayload { GiftName = "啤酒", RepeatCount = 2, ComboCount = 2, GroupId = "grp_99" }
        });
        Assert.That(dup.Accepted, Is.False);

        // 5. Hot-swap to LiveTap mid-combo: comboCount=2 rejected, comboCount=5 settles ONLY delta=3!
        engine.Deduplicator.SwitchActiveAdapter("livetap", newEpoch: 11);
        var crossDup = engine.ProcessUnifiedEvent(new UnifiedEvent
        {
            AdapterId = "livetap", ConnectionEpoch = 11, EventId = "ev_lt_2", Type = "gift",
            User = new EventUser { Id = "u1", Nickname = "大侠" },
            Gift = new GiftPayload { GiftName = "啤酒", RepeatCount = 2, ComboCount = 2, GroupId = "grp_99" }
        });
        Assert.That(crossDup.Accepted, Is.False);

        var crossDelta = engine.ProcessUnifiedEvent(new UnifiedEvent
        {
            AdapterId = "livetap", ConnectionEpoch = 11, EventId = "ev_lt_5", Type = "gift",
            User = new EventUser { Id = "u1", Nickname = "大侠" },
            Gift = new GiftPayload { GiftName = "啤酒", RepeatCount = 5, ComboCount = 5, GroupId = "grp_99", RepeatEnd = true }
        });
        Assert.That(crossDelta.Accepted, Is.True);
        Assert.That(crossDelta.EffectiveGiftDelta, Is.EqualTo(3));

        // 6. Ultimate gift (跑车) is capped at 15% of stronghold MaxHp (150 on 1000 HP 青岚渡) by default
        int hpBefore = engine.GetSnapshot().Strongholds.Single(s => s.Id == "qinglandu").CurrentHp;
        engine.ProcessUnifiedEvent(new UnifiedEvent
        {
            AdapterId = "livetap", ConnectionEpoch = 11, EventId = "ev_car", Type = "gift",
            User = new EventUser { Id = "u1", Nickname = "大侠" },
            Gift = new GiftPayload { GiftName = "跑车", RepeatCount = 1, ComboCount = 1, GroupId = "grp_car" }
        });
        int hpAfter = engine.GetSnapshot().Strongholds.Single(s => s.Id == "qinglandu").CurrentHp;
        Assert.That(hpBefore - hpAfter, Is.EqualTo(150));
    }

    [Test]
    public void DyHubTranslator_ParsesOfficialDyHubSchema()
    {
        const string dyhubJson = """
        {
          "id": "7681626144000791846",
          "roomId": "123456789",
          "platform": "douyin",
          "type": "chat",
          "user": {
            "id": "101652211600",
            "nickname": "醉清风",
            "avatar": "https://example.com/avatar.jpg",
            "secUid": "MS4wLjAB...",
            "payLevel": 23
          },
          "data": { "content": "加入齐国" }
        }
        """;

        var ev = DyHubProvider.TranslateDyHubJson(dyhubJson, "fallback", 3);
        Assert.That(ev, Is.Not.Null);
        Assert.That(ev!.Type, Is.EqualTo("comment"));
        Assert.That(ev.User!.Id, Is.EqualTo("101652211600"));
        Assert.That(ev.User.SecUid, Is.EqualTo("MS4wLjAB..."));
        Assert.That(ev.Content, Is.EqualTo("加入齐国"));
        Assert.That(CommandParser.Parse(ev.Content).TargetNation, Is.EqualTo(NationId.Qi));
    }

    [Test]
    public void PerformanceTarget_500LogicalPlayers_Under300msP95()
    {
        var engine = new BattleEngine();
        engine.StartNewMatch(GameModeType.DualAlliance, skipPrep: true);
        var nations = new[] { "齐", "楚", "燕", "赵" };
        var sw = Stopwatch.StartNew();

        for (int i = 0; i < 500; i++)
        {
            engine.ProcessUnifiedEvent(new UnifiedEvent
            {
                AdapterId = "mock", ConnectionEpoch = 1, EventId = $"perf_{i}", Type = "comment",
                User = new EventUser { Id = $"perf_u_{i}", Nickname = $"侠客{i}" },
                Content = nations[i % 4]
            });
        }
        engine.SettleCombatRound();
        sw.Stop();

        Assert.That(engine.GetAllPlayers().Count, Is.EqualTo(500));
        Assert.That(sw.ElapsedMilliseconds, Is.LessThan(300), $"Expected 500 events + settlement < 300ms, took {sw.ElapsedMilliseconds}ms");
    }

    [TestCase("小心心","SpawnTroop")]
    [TestCase("啤酒","SpawnTroop")]
    [TestCase("棒棒糖","ArrowRain")]
    [TestCase("大嘴巴","ArrowRain")]
    [TestCase("降落伞","CavalryCharge")]
    [TestCase("守护盾","ShieldDome")]
    [TestCase("将军令","GeneralEntrance")]
    [TestCase("跑车","GeneralEntrance")]
    public void VisualsAreStableAcrossSnapshotsAndDeduplicated(string gift, string action)
    {
        var engine = new BattleEngine();
        engine.StartNewMatch(GameModeType.DualAlliance, skipPrep: true);
        var user = new EventUser { Id = "vfx", Nickname = "云骑" };
        engine.ProcessUnifiedEvent(new UnifiedEvent { EventId="join", User=user, Type="comment",
            Content = gift == "守护盾" ? "燕" : "齐" }, true);
        var e = new UnifiedEvent { EventId="one", Type="gift", User=user,
            Gift = new GiftPayload { GiftName=gift, RepeatCount=2, ComboCount=2, GroupId="g" } };
        engine.ProcessUnifiedEvent(e,true);
        var first = engine.GetSnapshot().RecentVisualEvents.Last();
        engine.ProcessUnifiedEvent(e,true);
        var snapshot = engine.GetSnapshot();
        Assert.That(first.ActionType, Is.EqualTo(action));
        Assert.That(first.GiftCount, Is.EqualTo(2));
        Assert.That(first.GiftName, Is.EqualTo(gift));
        Assert.That(first.Sequence, Is.GreaterThan(snapshot.RecentVisualEvents.First().Sequence));
        Assert.That(snapshot.RecentVisualEvents.Last().Sequence, Is.EqualTo(first.Sequence));
    }
}
