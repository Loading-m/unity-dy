using System.Text.Json;
using Fenghuo.Shared.Engine;
using Fenghuo.Shared.Models;
using Fenghuo.Shared.Protocol;
using Microsoft.AspNetCore.Http;
using NUnit.Framework;

namespace Fenghuo.Tests;

[TestFixture]
public sealed class SettlementAndVotingTests
{
    private BattleEngine engine = null!;

    [SetUp]
    public void Reset() => engine = new BattleEngine();

    private EventIngestionDecision Input(string id, string text, string type = "comment") =>
        engine.ProcessUnifiedEvent(new UnifiedEvent
        {
            User = new EventUser { Id = id, Nickname = id }, Type = type, Content = text, LikeCount = 12,
            Gift = type == "gift" ? new GiftPayload { GiftName = text, RepeatCount = 1 } : null
        }, bypassAdapterCheck: true);

    private static void Error(IResult? error, int status, string reason)
    {
        Assert.That((error as IStatusCodeHttpResult)?.StatusCode, Is.EqualTo(status));
        var response = JsonSerializer.SerializeToElement(((IValueHttpResult)error!).Value);
        Assert.That(response.GetProperty("reason").GetString(), Is.EqualTo(reason));
        Assert.That(response.GetProperty("message").GetString(), Is.Not.Empty);
    }

    private static void Reject(EventIngestionDecision result, string reason)
    {
        Assert.That(result.Accepted, Is.False);
        Assert.That(result.Reason, Is.EqualTo(reason));
        Assert.That(result.EffectiveGiftDelta, Is.Zero);
    }

    [Test]
    public void ManualSettlementRequiresExplicitValidWinnersAndIsIdempotent()
    {
        engine.StartNewMatch(GameModeType.FourSeals, skipPrep: true);
        Input("y", "燕");
        foreach (var request in new SettleMatchRequest?[] {
            null, new(null, null), new(null, []), new(null, [NationId.Qi, (NationId)999]) })
        {
            Error(SettleMatchRequest.Apply(engine, request), 400, "winner_required");
            Assert.That(engine.Settled, Is.False);
            Assert.That(engine.GetAllPlayers().Single().PermanentMerit, Is.Zero);
        }
        var requestOk = new SettleMatchRequest("", [NationId.Yan]);
        Assert.That(SettleMatchRequest.Apply(engine, requestOk), Is.Null);
        Assert.That(engine.WinnerSummary, Does.Contain("燕国"));
        Error(SettleMatchRequest.Apply(engine, requestOk), 409, "match_settled");
        Assert.That(engine.GetAllPlayers().Single().Wins, Is.EqualTo(1));
        Assert.That(engine.GetSnapshot().Nations.Where(n => n.Id != NationId.Yan).All(n => n.HistoricalWins == 0));
    }

    [Test]
    public void ReopenedIdenticalBattleRejectsAllOldDeskActions()
    {
        engine.StartNewMatch(GameModeType.FourSeals, skipPrep:true);
        Input("q", "齐");
        var old = engine.BattleId;
        var current = engine.StartFromDesk(old, GameModeType.FourSeals, skipPrep:true);
        Assert.That(current, Is.Not.EqualTo(old));
        Input("q", "齐");
        int reports = engine.GetAllReports().Count;
        Assert.That(engine.StartFromDesk(old, GameModeType.FourSeals), Is.Null);
        Assert.That(engine.ScoreFromDesk(old, 0, out var error), Is.Null);
        Error(MatchGuardRequest.Refused(error), 409, "battle_changed");
        foreach (var op in Enum.GetValues<BattleEngine.DeskOrder>())
        {
            Assert.That(engine.ChangePhaseFromDesk(op, null, old, out var why), Is.Null);
            Assert.That(why, Is.EqualTo("battle_changed"));
        }
        Assert.That(engine.StartLiveBallot(20, old, out var vote), Is.Null);
        Assert.That(vote, Is.EqualTo("battle_changed"));
        Error(SettleMatchRequest.Apply(engine, new("", [NationId.Qi], old, 0)), 409, "battle_changed");
        Assert.That(engine.Settled, Is.False);
        Assert.That(engine.BattleId, Is.EqualTo(current));
        Assert.That(engine.GetAllReports().Count, Is.EqualTo(reports));
        Assert.That(engine.GetAllPlayers().Single().PermanentMerit, Is.Zero);
        Assert.That(engine.RoundNumber, Is.Zero);
    }

    [TestCase(GameModeType.FourSeals)]
    [TestCase(GameModeType.DiplomacyWar)]
    public void ConcurrentEarlyScoresReplaceOneAutomaticTickAndRespectRoundZero(GameModeType mode)
    {
        engine.Config.RoundIntervalSeconds = 8;
        engine.StartNewMatch(mode, skipPrep:true);
        Input("first", "齐");
        var match = engine.BattleId;
        for (int i=0; i<7; i++) engine.TickOneSecond();
        Assert.That(engine.SecondsUntilNextRound, Is.EqualTo(1));
        var answer = new string?[16];
        Parallel.For(0, answer.Length, i =>
        {
            var applied = engine.ScoreFromDesk(match, 0, out var reason);
            answer[i] = applied != null ? "ok" : reason;
        });
        Assert.That(answer.Count(x=>x=="ok"), Is.EqualTo(1));
        Assert.That(answer.Count(x=>x=="round_changed"), Is.EqualTo(15));
        Assert.That(engine.SecondsUntilNextRound, Is.EqualTo(8));
        Assert.That(engine.RoundNumber, Is.EqualTo(1));
        Assert.That(engine.GetSnapshot().Nations.Single(n=>n.Id==NationId.Qi).SealScore, Is.EqualTo(25));
        Assert.That(engine.GetAllPlayers().Single().MatchMerit, Is.EqualTo(18));
        Error(SettleMatchRequest.Apply(engine, new("", [NationId.Qi], match, 0)), 409, "round_changed");
        for (int i=0; i<7; i++) engine.TickOneSecond();
        Assert.That(engine.RoundNumber, Is.EqualTo(1));
        engine.TickOneSecond();
        Assert.That(engine.RoundNumber, Is.EqualTo(2));
        Assert.That(engine.ScoreFromDesk(match, 1, out var reason), Is.Null);
        Error(MatchGuardRequest.Refused(reason), 409, "round_changed");
        Assert.That(SettleMatchRequest.Apply(engine, new("", [NationId.Qi], match, 2)), Is.Null);
        Assert.That(engine.ScoreFromDesk(match, 2, out reason), Is.Null);
        Error(MatchGuardRequest.Refused(reason), 409, "match_settled");
    }

    [Test]
    public void OptionalDeskCommandFieldsBindAndLegacyRequestsStillWork()
    {
        var web = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var body = """{"expectedBattleId":"guard","expectedRoundNumber":0,"winningNations":["Qi"]}""";
        var settle = JsonSerializer.Deserialize<SettleMatchRequest>(body, web)!;
        var score = JsonSerializer.Deserialize<MatchGuardRequest>(body, web)!;
        Assert.That((score.ExpectedBattleId,score.ExpectedRoundNumber), Is.EqualTo(("guard",0)));
        Assert.That((settle.ExpectedBattleId,settle.ExpectedRoundNumber), Is.EqualTo(("guard",0)));
        Assert.That(JsonSerializer.Deserialize<PauseRequest>(body, web)!.ExpectedBattleId, Is.EqualTo("guard"));
        Assert.That(JsonSerializer.Deserialize<StartMatchRequest>(body, web)!.ExpectedBattleId, Is.EqualTo("guard"));
        Assert.That(JsonSerializer.Deserialize<DiplomacyWindowRequest>(body, web)!.ExpectedBattleId, Is.EqualTo("guard"));
        Assert.That(engine.ScoreFromDesk(null,null,out var error), Is.Null);
        Error(MatchGuardRequest.Refused(error), 409, "round_unavailable");
        Assert.That(engine.StartFromDesk(null,GameModeType.FourSeals), Is.Not.Null);
        engine.ChangePhaseFromDesk(BattleEngine.DeskOrder.Start);
        Assert.That(engine.ScoreFromDesk(null,null,out error), Is.Not.Null);
        Assert.That(error, Is.Null);
        Assert.That(engine.RoundNumber, Is.EqualTo(1));
    }

    [TestCase("first", "second", 2, 30, "second")]
    [TestCase("second", "first", 10, 10, "first")]
    [TestCase("first", "second", 10, 10, "first")]
    public void EqualMeritUsesStableMonthThenOrdinalTieBreakWithoutPersonalAwards(
        string one, string two, int older, int newer, string expected)
    {
        Input(one,"齐");
        Input(two,"赵");
        Input("blocked","齐");
        var players = engine.GetAllPlayers().ToDictionary(p => p.Uid);
        players[one].PermanentMerit = older;
        players[two].PermanentMerit = newer;
        players["blocked"].MatchMerit = 900;
        engine.SetPlayerBlocked("blocked",true);
        var before = engine.GetSnapshot().Leaderboards.CurrentMatchTop;
        Assert.That(before.First().Uid, Is.EqualTo(expected));
        Assert.That(before.Count(x=>x.HasCrown), Is.Zero);
        var request = new SettleMatchRequest(null,[NationId.Qi],engine.BattleId,0);
        var results = new IResult?[8];
        Parallel.For(0, results.Length, i=>results[i]=SettleMatchRequest.Apply(engine,request));
        Assert.That(results.Count(x=>x==null), Is.EqualTo(1));
        foreach (var duplicate in results.Where(x=>x!=null)) Error(duplicate,409,"match_settled");
        var after = engine.GetSnapshot();
        Assert.That(after.Leaderboards.CurrentMatchTop.First().Uid, Is.EqualTo(expected));
        Assert.That(after.RecentVisualEvents.Last().UserUid, Is.Null);
        Assert.That(engine.GetAllReports().Last().UserUid, Is.Null);
        Assert.That(players[expected].MatchMerit, Is.EqualTo(10));
        Assert.That(players[one==expected?two:one].MatchMerit, Is.EqualTo(10));
        Assert.That(players["blocked"].PermanentMerit, Is.Zero);
    }

    [Test]
    public void SettlementLocksAllScoringInputsUntilTheNextMatchButAllowsChat()
    {
        engine.StartNewMatch(GameModeType.DiplomacyWar, skipPrep: true);
        Input("q", "齐");
        engine.CompleteMatch("齐国胜", [NationId.Qi]);
        var profile = JsonSerializer.Serialize(engine.GetAllPlayers());
        var nations = JsonSerializer.Serialize(engine.GetSnapshot().Nations);
        int visualCount = engine.GetSnapshot().RecentVisualEvents.Count;
        foreach (var command in new[] { "齐", "令3", "冲锋", "防守", "盟楚" })
            Reject(Input("q", command), "match_settled");
        Reject(Input("q", "热气球", "gift"), "match_settled");
        Reject(Input("other", "", "like"), "match_settled");
        Assert.That(Input("viewer", "好看").Accepted, Is.True);
        Assert.That(JsonSerializer.Serialize(engine.GetAllPlayers()), Is.EqualTo(profile));
        Assert.That(JsonSerializer.Serialize(engine.GetSnapshot().Nations), Is.EqualTo(nations));
        Assert.That(engine.GetSnapshot().RecentVisualEvents.Count, Is.EqualTo(visualCount));
        engine.StartNewMatch(GameModeType.DualAlliance);
        Assert.That(Input("q", "赵").Accepted, Is.True);
        Assert.That(engine.GetAllPlayers().Single().NationId, Is.EqualTo(NationId.Zhao));
    }

    [TestCase("齐", "comment")]
    [TestCase("令1", "comment")]
    [TestCase("大啤酒", "gift")]
    [TestCase("", "like")]
    public void NormalFirstInteractionStillStartsTheWaitingClock(string text, string type)
    {
        Assert.That(Input("guest", "好看").Accepted, Is.True);
        Reject(Input("guest", "盟楚"), "diplomacy_unavailable");
        engine.TickOneSecond();
        Assert.That(engine.GetAllPlayers(), Is.Empty);
        Assert.That(engine.RemainingSeconds, Is.EqualTo(engine.Config.PrepDurationSeconds));
        Assert.That(Input("q", text, type).Accepted, Is.True);
        engine.TickOneSecond();
        Assert.That(engine.GetSnapshot().Nations.Sum(n => n.ActivePlayers), Is.EqualTo(1));
        Assert.That(engine.RemainingSeconds, Is.EqualTo(engine.Config.PrepDurationSeconds - 1));
    }

    [Test]
    public void OnlyAnEligibleCurrentMemberMayEarnCreditForOneVote()
    {
        Input("q", "齐");
        engine.StartNewMatch(GameModeType.DiplomacyWar, skipPrep: true);
        Reject(Input("q", "盟楚"), "diplomacy_join_first");
        Assert.That(engine.GetSnapshot().Nations.Sum(n => n.ActivePlayers), Is.Zero);
        Input("q", "齐");
        Input("c", "楚");
        var q = engine.GetAllPlayers().Single(p => p.Uid == "q");
        long initial = q.MatchMerit;
        Reject(Input("q", "盟齐"), "cannot_ally_self");
        Assert.That(Input("q", "盟楚").Accepted, Is.True);
        Reject(Input("q", "盟楚"), "duplicate_vote");
        Assert.That(Input("c", "盟齐").Accepted, Is.True);
        Assert.That(engine.GetSnapshot().Diplomacy.ActiveAlliances.Count, Is.EqualTo(1));
        Reject(Input("q", "盟楚"), "already_allied");
        Assert.That(q.MatchMerit, Is.EqualTo(initial + 5));
        for (int i = 0; i < 60; i++) engine.TickOneSecond();
        long before = q.MatchMerit;
        Reject(Input("q", "盟燕"), "voting_closed");
        Assert.That(q.MatchMerit, Is.EqualTo(before));
    }

    [TestCase("switch")]
    [TestCase("admin")]
    [TestCase("block")]
    public void APlayerWhoLeavesASideCannotSupplyBothHalvesOfAVote(string action)
    {
        engine.StartNewMatch(GameModeType.DiplomacyWar);
        Input("q", "齐");
        Assert.That(Input("q", "盟楚").Accepted, Is.True);
        if (action == "switch") Input("q", "楚");
        else if (action == "admin") engine.ChangePlayerNation("q", NationId.Chu);
        else engine.SetPlayerBlocked("q", true);
        Assert.That(engine.GetSnapshot().Diplomacy.PendingVotes, Is.Empty);
        string voter = action == "block" ? "c" : "q";
        Input(voter, "楚");
        Assert.That(Input(voter, "盟齐").Accepted, Is.True);
        Assert.That(engine.GetSnapshot().Diplomacy.ActiveAlliances, Is.Empty);
    }
}
