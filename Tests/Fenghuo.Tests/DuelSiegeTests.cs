using System.Text.Json;
using Fenghuo.Server.Hubs;
using Fenghuo.Server.Services;
using Fenghuo.Server.Storage;
using Fenghuo.Shared.Engine;
using Fenghuo.Shared.Models;
using Fenghuo.Shared.Protocol;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace Fenghuo.Tests;

[TestFixture]
public sealed class DuelSiegeTests
{
    private BattleEngine b = null!;
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    [SetUp]
    public void Init() => b = new BattleEngine();

    private EventIngestionDecision Send(string uid, string text, string type = "comment") =>
        b.ProcessUnifiedEvent(new UnifiedEvent
        {
            User = new() { Id = uid, Nickname = uid }, Type = type, Content = text,
            Gift = type == "gift" ? new GiftPayload { GiftName = text, RepeatCount = 1 } : null
        }, bypassAdapterCheck: true);

    private NationState Nation(NationId id) => b.GetSnapshot().Nations.Single(n => n.Id == id);
    private static Dictionary<NationId,FactionSide> Sides(NationId attack, NationId defence) =>
        Enum.GetValues<NationId>().ToDictionary(id => id, id => id == attack ? FactionSide.Attacker :
            id == defence ? FactionSide.Defender : FactionSide.Neutral);

    [Test]
    public void DefaultWireAndEngineSelectTwoNationsAndWaitForActualEnlistment()
    {
        Assert.That(JsonSerializer.Deserialize<StartMatchRequest>("{}", Web)!.Mode, Is.EqualTo(GameModeType.DuelSiege));
        var r = JsonSerializer.Deserialize<StartMatchRequest>(
            """{"mode":"DuelSiege","duelAttacker":"Yan","duelDefender":"Chu"}""", Web)!;
        Assert.That((r.DuelAttacker,r.DuelDefender), Is.EqualTo((NationId.Yan,NationId.Chu)));
        var first = b.GetSnapshot();
        Assert.That(first.Mode, Is.EqualTo(GameModeType.DuelSiege));
        Assert.That(first.Nations.ToDictionary(n => n.Id, n => n.Side), Is.EqualTo(Sides(NationId.Qi,NationId.Zhao)));
        Assert.That(first.DefenderTroopMultiplier, Is.EqualTo(1.25));
        Assert.That(first.Strongholds.All(h => h.OwnerNation == NationId.Zhao), Is.True);
        Assert.That(first.RecentReports.Single().Message, Does.Contain("两国攻城"));
        Assert.That(Send("chat", "路过看看").Accepted, Is.True);
        Assert.That(Send("chu", "楚").Reason, Is.EqualTo("nation_inactive"));
        Assert.That(Send("yan", "加入燕国").Reason, Is.EqualTo("nation_inactive"));
        Assert.That(Send("unknown", "无此礼物", "gift").Reason, Is.EqualTo("gift_unmapped"));
        Assert.That(Send("buff", "玫瑰", "gift").Reason, Is.EqualTo("gift_requires_nation"));
        for (int i = 0; i < 100; ++i) b.TickOneSecond();
        Assert.That(b.RemainingSeconds, Is.EqualTo(60));
        Assert.That(b.GetAllPlayers(), Is.Empty);
        Assert.That(b.GetSnapshot().RecentVisualEvents, Is.Empty);
        Assert.That(b.CompleteMatch("空国", [NationId.Yan]), Is.False);
        Assert.That(SettleMatchRequest.Apply(b, new(null,[NationId.Chu])), Is.Not.Null);
        Assert.That(SettleMatchRequest.Apply(b, new(null,[NationId.Qi])), Is.Not.Null);
        Assert.That(b.Settled, Is.False);
    }

    [Test]
    public void InvalidPairOrObsoleteRequestCannotEraseAnExistingMatch()
    {
        Send("q", "齐");
        string id = b.BattleId;
        Assert.That(BattleEngine.ValidDuelPair(null, null), Is.True);
        Assert.That(BattleEngine.ValidDuelPair(null, NationId.Qi), Is.False);
        Assert.That(BattleEngine.ValidDuelPair(NationId.Zhao, null), Is.False);
        Assert.That(BattleEngine.ValidDuelPair((NationId)100, NationId.Yan), Is.False);
        Assert.Throws<ArgumentException>(() => b.StartNewMatch(GameModeType.DuelSiege,
            duelAttacker: NationId.Yan, duelDefender: NationId.Yan));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            b.StartNewMatch(GameModeType.OneSiegeThree, oneSiegeAttacker: (NationId)99));
        Assert.Throws<ArgumentOutOfRangeException>(() => b.StartNewMatch((GameModeType)100));
        Assert.That(b.BattleId, Is.EqualTo(id));
        Assert.That(Nation(NationId.Qi).ActivePlayers, Is.EqualTo(1));
    }

    [Test]
    public void RetiredModeRemainsReadableButCannotRunInEitherEngine()
    {
        var old = JsonSerializer.Deserialize<BattleSnapshot>(
            """{"mode":"DragonEscort","nations":[{"id":"Chu","convoyProgress":701.25}]}""",Web)!;
        Assert.That((int)old.Mode, Is.EqualTo(4));
        Assert.That(old.Nations.Single().ConvoyProgress, Is.EqualTo(701.25));
        Assert.That(JsonSerializer.Deserialize<GameModeType>("4"), Is.EqualTo(old.Mode));
        Assert.That(Enum.GetValues<GameModeType>().Where(BattleEngine.IsPlayable),
            Is.EquivalentTo(new[] {GameModeType.DuelSiege,GameModeType.DualAlliance,GameModeType.ThreeSiegeOne,
                GameModeType.OneSiegeThree,GameModeType.FourSeals,GameModeType.DiplomacyWar}));
        var id = b.BattleId;
        Assert.Throws<ArgumentOutOfRangeException>(() => b.StartNewMatch(old.Mode));
        Assert.Throws<ArgumentOutOfRangeException>(() => BattleExercise.Create(147, old.Mode));
        Assert.That(b.BattleId, Is.EqualTo(id));
    }

    [Test]
    public void CustomRosterLimitsImplicitJoinsAndLocalBatchToCurrentParticipants()
    {
        b.HydratePersistentState(new(), [], [new PlayerProfile { Uid = "old", NationId = NationId.Zhao }], []);
        b.StartNewMatch(GameModeType.DuelSiege, duelAttacker: NationId.Yan, duelDefender: NationId.Chu);
        Assert.That(Send("old", "", "like").Accepted);
        Assert.That(Send("fresh", "啤酒", "gift").Accepted);
        Assert.That(Send("lane", "令2").Accepted);
        Assert.That(Send("stance", "冲锋").Accepted);
        Assert.That(b.GetAllPlayers().All(p => p.JoinedCurrentMatch && p.NationId is NationId.Chu or NationId.Yan));
        Assert.That(Nation(NationId.Yan).ActivePlayers, Is.EqualTo(2));
        Assert.That(Nation(NationId.Chu).ActivePlayers, Is.EqualTo(2));
        Assert.That(b.GetSnapshot().RecentVisualEvents.All(e => e.InfantryCount == 0));
        Assert.That(b.ChangePlayerNation("lane", NationId.Zhao, out var error), Is.False);
        Assert.That(error, Is.EqualTo("nation_inactive"));
        var plan = BattleRuntimeService.PlanMockBurst(500, true, b.GiftRules, b.GetSnapshot());
        Assert.That(plan.GroupBy(s => s.Nation).ToDictionary(g => g.Key,g => g.Count()),
            Is.EqualTo(new Dictionary<string,int> { ["燕"] = 250, ["楚"] = 250 }));
        foreach (var country in plan.GroupBy(s => s.Nation))
            Assert.That(country.Select(s => s.Lane).Distinct(), Is.EquivalentTo(new[]{"令1","令2","令3"}));
        Assert.That(plan.Count(s => s.GiftName != null), Is.EqualTo(b.GiftRules.Count(r => r.Enabled)));
    }

    [Test]
    public void RetiredCountryIncumbentMayBeReleasedButNeverAutoSwitched()
    {
        var old = new PlayerProfile { Uid = "old", NationId = NationId.Yan,
            OfficePermanent = true, OfficeTitle = "元帅" };
        b.HydratePersistentState(new(), [], [old], []);
        foreach (var rejected in new[] { Send("old","燕"), Send("old","令1"), Send("old","防守"),
            Send("old","", "like"), Send("old","啤酒","gift") })
            Assert.That(rejected.Reason, Is.EqualTo("nation_inactive"));
        Assert.That(Send("old", "齐").Reason, Is.EqualTo("office_transfer_requires_release"));
        Assert.That(old.JoinedCurrentMatch, Is.False);
        Assert.That(old.NationId, Is.EqualTo(NationId.Yan));
        Assert.That(b.OfficeCandidates(NationId.Yan), Is.Empty);
        Assert.That(b.ChangeOffice("old", "大将军", true, NationId.Yan, out var err), Is.Null);
        Assert.That(err, Is.EqualTo("nation_inactive"));
        Assert.That(b.ChangeOffice("old", null, false, NationId.Yan, out _), Is.Not.Null);
        Assert.That(b.ChangePlayerNation("old", NationId.Zhao), Is.True);
        Assert.That(Send("old","赵").Accepted, Is.True);
        Assert.That(b.AppointOffice("old","大都督",true), Is.True);
        Assert.That(old.NationId, Is.EqualTo(NationId.Zhao));
        Assert.That(b.OfficeCandidates(NationId.Zhao).Single().Uid, Is.EqualTo("old"));
    }

    [Test]
    public void PrepareMaySwapSidesButNeverSilentlyExcludeMembers()
    {
        Send("q","齐");
        Send("z","赵");
        Assert.That(b.TrySetNationSides(Sides(NationId.Zhao, NationId.Qi), null, out _, out _), Is.True);
        Assert.That(b.GetSnapshot().Strongholds.All(h => h.OwnerNation == NationId.Qi), Is.True);
        b.SetPlayerBlocked("q", true);
        Assert.That(b.TrySetNationSides(Sides(NationId.Zhao, NationId.Yan),
            new Dictionary<NationId,string> { [NationId.Qi] = "不应写入" }, out _, out var error), Is.False);
        Assert.That(error, Is.EqualTo("duel_nation_occupied"));
        Assert.That(Nation(NationId.Qi).Name, Is.EqualTo("齐国"));
        var wrong = Sides(NationId.Zhao, NationId.Qi);
        wrong[NationId.Yan] = FactionSide.Independent;
        Assert.That(b.TrySetNationSides(wrong, null, out _, out error), Is.False);
        Assert.That(error, Is.EqualTo("sides_require_1v1"));
        b.SetPlayerBlocked("q", false);
        b.ForceStartFighting();
        Assert.That(b.TrySetNationSides(Sides(NationId.Qi, NationId.Zhao), null, out _, out error), Is.False);
        Assert.That(error, Is.EqualTo("sides_prepare_only"));
    }

    [TestCase(0,1)]
    [TestCase(1.35,1.35)]
    [TestCase(3,2)]
    [TestCase(double.NaN,1.25)]
    public void StrengthIsBoundedAndLockedPerMatch(double input, double expected)
    {
        Assert.That(JsonSerializer.Deserialize<GameConfig>("{}",Web)!.DefenderTroopMultiplier, Is.EqualTo(1.25));
        foreach (var mode in Enum.GetValues<GameModeType>().Where(BattleEngine.IsPlayable))
        {
            b.UpdateConfig(new() { DefenderTroopMultiplier = input });
            b.StartNewMatch(mode);
            double factor = BattleEngine.IsSiege(mode) ? expected : 1;
            Assert.That(b.GetSnapshot().DefenderTroopMultiplier, Is.EqualTo(factor));
            b.UpdateConfig(new() { DefenderTroopMultiplier = 1.64 });
            b.ForceStartFighting();
            Assert.That(JsonSerializer.SerializeToElement(b.GetSnapshot(),Web)
                .GetProperty("defenderTroopMultiplier").GetDouble(), Is.EqualTo(factor));
        }
    }

    [TestCase(GameModeType.DuelSiege)]
    [TestCase(GameModeType.OneSiegeThree)]
    [TestCase(GameModeType.DualAlliance)]
    [TestCase(GameModeType.ThreeSiegeOne)]
    public void IsolatedSqliteRestoresAllowedDifficultyAndPreservesExplicitRoster(GameModeType mode)
    {
        var dir = Directory.CreateTempSubdirectory("duel-restore-");
        try
        {
            var db = new FenghuoRepository(dir.FullName);
            db.SaveConfig(new() { DefenderTroopMultiplier = 1.7 });
            using var runtime = new BattleRuntimeService(db, new BattleWebSocketHub(), NullLogger<BattleRuntimeService>.Instance);
            var game = runtime.Engine;
            Assert.That(game.Mode, Is.EqualTo(GameModeType.DuelSiege));
            Assert.That(game.GetSnapshot().DefenderTroopMultiplier, Is.EqualTo(1.7));
            game.StartNewMatch(mode, threeSiegeDefender: NationId.Chu, duelAttacker: NationId.Yan,
                duelDefender: NationId.Chu, oneSiegeAttacker: NationId.Yan);
            if (mode == GameModeType.DualAlliance)
                Assert.That(game.TrySetNationSides(new Dictionary<NationId,FactionSide>
                {
                    [NationId.Chu] = FactionSide.Defender, [NationId.Yan] = FactionSide.Attacker
                }, null, out _, out _), Is.True);
            var before = game.GetSnapshot().Nations.Select(n => n.Side).ToArray();
            string path = db.CreateBackup("roster");
            game.UpdateConfig(new GameConfig { DefenderTroopMultiplier = 2 });
            db.SaveConfig(game.Config);
            Assert.That(runtime.RestoreWhenIdle(path,game.BattleId).Ok, Is.True);
            Assert.That(game.Mode, Is.EqualTo(mode));
            Assert.That(game.GetSnapshot().Nations.Select(n => n.Side), Is.EqualTo(before));
            Assert.That(game.GetSnapshot().Strongholds.All(h => h.OwnerNation is { } owner &&
                before[(int)owner] == FactionSide.Defender), Is.True);
            // Restoring an old hand-set multiplier cannot bypass the desk preset.
            Assert.That(game.GetSnapshot().DefenderTroopMultiplier, Is.EqualTo(1.25));
            Assert.That(db.LoadConfig().DefenderTroopMultiplier, Is.EqualTo(1.25));
        }
        finally { dir.Delete(true); }
    }

    [TestCase(GameModeType.DuelSiege, 1, 65432)]
    [TestCase(GameModeType.DuelSiege, 2, 88888)]
    [TestCase(GameModeType.OneSiegeThree, 1, 70128)]
    [TestCase(GameModeType.OneSiegeThree, 2, 81934)]
    public void ExerciseCopiesLockedRosterOnlyForTheMatchingMode(GameModeType mode, double strength, int seed)
    {
        b.UpdateConfig(new GameConfig { DefenderTroopMultiplier = strength });
        b.StartNewMatch(mode, duelAttacker:NationId.Zhao, duelDefender:NationId.Yan, oneSiegeAttacker:NationId.Zhao);
        Assert.That(b.TrySetNationSides(null, new Dictionary<NationId,string>
            { [NationId.Zhao]="玄甲军" }, out _, out _));
        b.UpdateConfig(new GameConfig { DefenderTroopMultiplier=1.38 });
        var current = b.GetSnapshot();
        var roles = current.Nations.ToDictionary(n => n.Id, n => n.Side);
        var result = JsonSerializer.SerializeToElement(BattleExercise.Create(seed,mode,current:current));
        var frames = result.GetProperty("frames").EnumerateArray().ToArray();
        var first = frames[12].Deserialize<BattleSnapshot>(Web)!;
        Assert.That(first.BattleId, Is.Not.EqualTo(b.BattleId));
        Assert.That(first.Nations.ToDictionary(n => n.Id,n => n.Side), Is.EqualTo(roles));
        Assert.That(first.Nations.Single(n=>n.Id == NationId.Zhao).Name, Is.EqualTo("玄甲军"));
        Assert.That(first.DefenderTroopMultiplier, Is.EqualTo(strength));
        Assert.That(first.Nations.All(n => n.Side == FactionSide.Neutral ? n.ActivePlayers == 0 : n.ActivePlayers > 0));
        Assert.That(first.Nations.Sum(n => n.ActivePlayers), Is.EqualTo(56));
        Assert.That(frames.SelectMany(f => f.GetProperty("recentVisualEvents").EnumerateArray())
            .Where(a => a.GetProperty("actionType").GetString() == "GeneralEntrance")
            .Select(a=>roles[a.GetProperty("nationId").Deserialize<NationId>(Web)]).Distinct(),
            Is.EquivalentTo(new[] {FactionSide.Attacker,FactionSide.Defender}));
        var final = frames[^1].Deserialize<BattleSnapshot>(Web)!;
        Assert.That(final.Settled, Is.True);
        Assert.That(final.Strongholds.Count(h => h.Status == StrongholdStatus.Breached), Is.EqualTo(6));
        Assert.That(final.WinnerSummary, Does.Contain("玄甲军"));
        Assert.That(b.GetAllPlayers(), Is.Empty);
        Assert.That(b.GetSnapshot().Nations.Sum(n => n.ActivePlayers), Is.Zero);
        Assert.That(b.Phase, Is.EqualTo(BattlePhase.Preparing));
    }

    [Test]
    public void MismatchedExerciseDoesNotLeakClosedSlotsOrSettings()
    {
        b.UpdateConfig(new GameConfig { DefenderTroopMultiplier = 2 });
        b.StartNewMatch(GameModeType.DuelSiege, duelAttacker: NationId.Yan, duelDefender: NationId.Chu);
        var result = JsonSerializer.SerializeToElement(BattleExercise.Create(39,GameModeType.OneSiegeThree,current:b.GetSnapshot()));
        var opening = result.GetProperty("frames")[0].Deserialize<BattleSnapshot>(Web)!;
        Assert.That(opening.DefenderTroopMultiplier, Is.EqualTo(1.25));
        Assert.That(opening.Nations.Single(n => n.Side == FactionSide.Attacker).Id, Is.EqualTo(NationId.Qi));
        Assert.That(opening.Nations.Count(n => n.Side == FactionSide.Defender), Is.EqualTo(3));
    }

    [Test]
    public void JointDefenceAllowsOnlyOneAttackerAndTimelyReassignment()
    {
        b.StartNewMatch(GameModeType.OneSiegeThree, oneSiegeAttacker:NationId.Chu);
        Assert.That(Nation(NationId.Chu).Side, Is.EqualTo(FactionSide.Attacker));
        Send("q","齐");
        Send("c","楚");
        var bad = new Dictionary<NationId,FactionSide> { [NationId.Qi] = FactionSide.Attacker };
        Assert.That(b.TrySetNationSides(bad, null, out _, out var reason), Is.False);
        Assert.That(reason, Is.EqualTo("sides_require_1v3"));
        bad[NationId.Chu] = FactionSide.Defender;
        Assert.That(b.TrySetNationSides(bad, null, out _, out _));
        Assert.That(b.GetSnapshot().Strongholds.All(h=>h.OwnerNation == NationId.Chu), Is.True);
        b.ForceStartFighting();
        Assert.That(b.TrySetNationSides(Sides(NationId.Qi,NationId.Chu),null,out _,out reason), Is.False);
        Assert.That(reason, Is.EqualTo("sides_prepare_only"));
    }

    [Test]
    public void JointTimeoutCreditsOnlyTheActualDefendingCountries()
    {
        b.UpdateConfig(new GameConfig { MatchDurationSeconds = 5 });
        b.StartNewMatch(GameModeType.OneSiegeThree, skipPrep:true);
        Send("q","齐");
        Send("y","燕");
        Send("z","赵");
        for(int i=0;i<5;i++) b.TickOneSecond();
        Assert.That(b.WinnerSummary, Does.Contain("燕国").And.Contain("赵国").And.Not.Contain("楚国"));
        Assert.That(Nation(NationId.Chu).HistoricalWins + Nation(NationId.Chu).HistoricalLosses, Is.Zero);
        Assert.That(Nation(NationId.Yan).HistoricalWins, Is.EqualTo(1));
        Assert.That(Nation(NationId.Zhao).HistoricalWins, Is.EqualTo(1));
        Assert.That(Nation(NationId.Qi).HistoricalLosses, Is.EqualTo(1));
    }
}
