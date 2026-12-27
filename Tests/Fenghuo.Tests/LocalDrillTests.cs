using System.Text.Json;
using Fenghuo.Server.Services;
using Fenghuo.Shared.Engine;
using Fenghuo.Shared.Models;
using Fenghuo.Shared.Protocol;
using NUnit.Framework;

namespace Fenghuo.Tests;

// No HTTP, running service, broadcast, persistence or batch execution here.
[TestFixture]
public sealed class LocalDrillTests
{
    private static UnifiedEvent Input(string type = "comment", string uid = "uid_888", string content = "齐") => new()
    {
        Type = type, AdapterId = "mock", Platform = "mock", RoomId = "local_room",
        User = new EventUser { Id = uid, Nickname = "fixture" },
        Content = type == "comment" ? content : null, LikeCount = type == "like" ? 10 : 0,
        Gift = type == "gift" ? new GiftPayload { GiftName = "小心心", RepeatCount = 1 } : null
    };

    [Test]
    public void AllDeskRequestsDeserializeTheMatchTheOperatorActuallySaw()
    {
        const string body = """{"userId":"uid_888","nickname":"fixture","content":"齐","giftName":"小心心","count":1,"expectedBattleId":"fh_seen"}""";
        var web = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        Assert.That(JsonSerializer.Deserialize<MockCommentRequest>(body, web)!.ExpectedBattleId, Is.EqualTo("fh_seen"));
        Assert.That(JsonSerializer.Deserialize<MockLikeRequest>(body, web)!.ExpectedBattleId, Is.EqualTo("fh_seen"));
        Assert.That(JsonSerializer.Deserialize<MockGiftRequest>(body, web)!.ExpectedBattleId, Is.EqualTo("fh_seen"));
        Assert.That(JsonSerializer.Deserialize<MockBurstRequest>(body, web)!.ExpectedBattleId, Is.EqualTo("fh_seen"));
    }

    [TestCase("comment")]
    [TestCase("like")]
    [TestCase("gift")]
    public void NoDrillWhenStaleConnectedOrSettledEvenBeforeFirstReceivedEvent(string type)
    {
        bool open = false;
        var engine = new BattleEngine(false, () => open);
        var ev = Input(type);
        Assert.That(engine.ProcessLocalDrillEvent(null, ev).Reason, Is.EqualTo("battle_changed"));
        var old = engine.BattleId;
        engine.StartNewMatch(GameModeType.DualAlliance);
        Assert.That(engine.ProcessLocalDrillEvent(old, ev).Reason, Is.EqualTo("battle_changed"));
        open = true;
        Assert.That(engine.GetSnapshot().LiveServiceConnected, Is.True);
        Assert.That(engine.ProcessLocalDrillEvent(engine.BattleId, ev).Reason, Is.EqualTo("live_match_active"));
        open = false;
        var health = new AdapterHealthReport { AdapterId = "dyhub", Connected = true };
        engine.UpdateAdapterHealth(health);
        Assert.That(engine.ProcessLocalDrillEvent(engine.BattleId, ev).Reason, Is.EqualTo("live_match_active"));
        Assert.That(engine.GetSnapshot().LiveParticipation, Is.False);
        Assert.That(engine.GetAllPlayers(), Is.Empty);
        health.Connected = false;
        Assert.That(engine.GetSnapshot().LiveServiceConnected, Is.False);
        if (type != "comment")
        {
            var acknowledged = engine.ProcessLocalDrillEvent(engine.BattleId, Input(type));
            Assert.That(acknowledged.CheerRecorded && !acknowledged.Accepted);
            Assert.That(engine.GetAllPlayers(), Is.Empty);
            Assert.That(engine.ProcessLocalDrillEvent(engine.BattleId, Input()).Accepted);
        }
        Assert.That(engine.ProcessLocalDrillEvent(engine.BattleId, ev).Accepted, Is.True);
        Assert.That(engine.GetAllPlayers().Single().JoinedCurrentMatch, Is.True);
        Assert.That(engine.GetSnapshot().LiveParticipation, Is.False);
        engine.CompleteMatch("终场", []);
        Assert.That(engine.ProcessLocalDrillEvent(engine.BattleId, Input(type)).Reason, Is.EqualTo("match_settled"));
    }

    [Test]
    public void RealParticipationStillProtectsTheMatchWhenDisconnectedAndAfterRoomSelection()
    {
        var engine = new BattleEngine();
        engine.SelectLiveSource("dyhub", 1, "123");
        engine.UpdateAdapterHealth(new AdapterHealthReport { AdapterId = "dyhub", Connected = false });
        var received = new UnifiedEvent
        {
            AdapterId = "dyhub", Platform = "douyin", RoomId = "123", Content = "齐",
            User = new EventUser { Id = "test-real-source" }
        };
        Assert.That(engine.ProcessUnifiedEvent(received).Accepted, Is.True);
        engine.SelectLiveSource("dyhub", 2, "456");
        Assert.That(engine.GetSnapshot().LiveParticipation, Is.True);
        Assert.That(engine.GetSnapshot().LiveServiceConnected, Is.False);
        foreach (string type in new[] { "comment", "like", "gift" })
            Assert.That(engine.ProcessLocalDrillEvent(engine.BattleId, Input(type)).Reason, Is.EqualTo("live_match_active"));
        string batchUid = BattleRuntimeService.PlanMockBurst(1, false, [])[0].Uid;
        Assert.That(engine.ProcessLocalDrillEvent(engine.BattleId, Input(uid: batchUid), batch: true).Reason,
            Is.EqualTo("live_match_active"));
        Assert.That(engine.GetAllPlayers().Count, Is.EqualTo(1));
        engine.StartNewMatch(GameModeType.ThreeSiegeOne);
        Assert.That(engine.GetSnapshot().LiveParticipation, Is.False);
        Assert.That(engine.ProcessLocalDrillEvent(engine.BattleId, Input()).Accepted, Is.True);
    }

    [Test]
    public void AllowOnlyTheEightBuiltInsOrAnExistingBatchSeat()
    {
        var engine = new BattleEngine();
        var id = engine.BattleId;
        string slot = BattleRuntimeService.PlanMockBurst(1, false, [])[0].Uid;
        foreach (string uid in new[] { "uid_887", "uid_896", "mock_u_", "12345", "user", slot, slot[..^1] + "500", slot + "\n" })
            Assert.That(engine.ProcessLocalDrillEvent(id, Input(uid: uid)).Reason, Is.EqualTo("local_viewer_required"));
        Assert.That(engine.GetAllPlayers(), Is.Empty);
        foreach (int i in Enumerable.Range(888, 8))
            Assert.That(engine.ProcessLocalDrillEvent(id, Input(uid: "uid_" + i)).Accepted, Is.True);
        Assert.That(engine.ProcessLocalDrillEvent(id, Input(uid: slot), batch: true).Accepted, Is.True);
        Assert.That(engine.ProcessLocalDrillEvent(id, Input("like", slot)).Accepted, Is.True);
        Assert.That(engine.GetAllPlayers().Count, Is.EqualTo(9));
        Assert.That(engine.ProcessLocalDrillEvent(id, Input("heartbeat")).Reason, Is.EqualTo("invalid_drill_source"));
        var wrongRoom = Input();
        wrongRoom.RoomId = "123";
        Assert.That(engine.ProcessLocalDrillEvent(id, wrongRoom).Reason, Is.EqualTo("invalid_drill_source"));
    }

    [Test]
    public void SingleVoteNeverOpensAClosedWindowOrAwardsUnacceptedMerit()
    {
        var engine = new BattleEngine();
        engine.StartNewMatch(GameModeType.DiplomacyWar, skipPrep: true);
        Assert.That(engine.ProcessLocalDrillEvent(engine.BattleId, Input()).Accepted, Is.True);
        engine.OpenDiplomacyVoting(1);
        engine.TickOneSecond();
        Assert.That(engine.GetSnapshot().Diplomacy.VotingOpen, Is.False);
        var before = engine.GetAllPlayers().Single().MatchMerit;
        var result = engine.ProcessLocalDrillEvent(engine.BattleId, Input(content: "盟楚"));
        Assert.That(result.Reason, Is.EqualTo("voting_closed"));
        Assert.That(engine.GetSnapshot().Diplomacy.VotingOpen, Is.False);
        Assert.That(engine.GetAllPlayers().Single().MatchMerit, Is.EqualTo(before));
    }
}
