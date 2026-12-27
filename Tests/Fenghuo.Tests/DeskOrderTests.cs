using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text.Json;
using Fenghuo.Server.Hubs;
using Fenghuo.Server.Services;
using Fenghuo.Server.Storage;
using Fenghuo.Shared.Engine;
using Fenghuo.Shared.Models;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace Fenghuo.Tests;

// Real hub serialization over memory-only sinks. The hosted service is never
// started. No listeners, providers, room traffic or viewer events are used.
[TestFixture]
public sealed class DeskOrderTests
{
    [Test]
    public void ObjectiveCommandsNeverResurrectLostHealthAndNoopsHaveNoBulletin()
    {
        var b = new BattleEngine();
        b.EnableFieldAuthority();
        string id = b.BattleId;
        const string target = "qinglandu";
        BattleEngine.OrderReceipt? Adjust(int hp, int? limit = null, int? shield = null, int? delta = null) =>
            b.AdjustLiveObjective(id, target, hp, limit, shield, delta);
        Assert.That(Adjust(100), Is.Null);
        b.ForceStartFighting();
        Assert.That(b.AdjustLiveObjective("stale", target, 1, null, null, null), Is.Null);
        Assert.That(b.AdjustLiveObjective(id, "wangqitai", 1, null, null, null), Is.Null);
        Assert.That(Adjust(0), Is.Null);
        Assert.That(Adjust(100, -1), Is.Null);
        Assert.That(Adjust(100, shield: -1), Is.Null);
        Assert.That(Adjust(100, delta: 201), Is.Null);
        Assert.That(Adjust(100, shield: 0, delta: 200), Is.Null);
        Assert.That(Adjust(400)!.Summary, Is.EqualTo("青岚渡耐久调至40%"));
        Assert.That(Adjust(400)!.Summary, Is.Null);
        Assert.That(Adjust(1000, delta: 200)!.Summary, Is.EqualTo("青岚渡援防+200"));
        Assert.That(Adjust(1000, delta: 200)!.Summary, Is.EqualTo("青岚渡援防+200"));
        var camp = b.GetSnapshot().Strongholds.Single(h => h.Id == target);
        Assert.That(camp.CurrentHp, Is.EqualTo(400));
        Assert.That(camp.Shield, Is.EqualTo(400));
        Assert.That(Adjust(400, shield: 250)!.Summary, Is.EqualTo("青岚渡援防-150"));
        Assert.That(Adjust(400, shield: 250)!.Summary, Is.Null);
        b.PauseMatch();
        Assert.That(Adjust(100), Is.Null);
        b.CompleteMatch("终场", []);
        Assert.That(Adjust(100), Is.Null);
        Assert.That(b.GetAllReports().Count(r => r.EventType == "objective_adjusted"), Is.EqualTo(4));
    }

    [Test]
    public void BallotAndPhaseRequireAnActualStateChange()
    {
        var b = new BattleEngine();
        Assert.That(b.StartLiveBallot(60), Is.Null);
        Assert.That(b.ChangePhaseFromDesk(BattleEngine.DeskOrder.Resume).Summary, Is.Null);
        Assert.That(b.ChangePhaseFromDesk(BattleEngine.DeskOrder.Pause).Summary, Is.Not.Null);
        Assert.That(b.ChangePhaseFromDesk(BattleEngine.DeskOrder.Pause).Summary, Is.Null);
        Assert.That(b.ChangePhaseFromDesk(BattleEngine.DeskOrder.Resume).Summary, Is.EqualTo("继续备战"));
        b.StartNewMatch(GameModeType.DiplomacyWar, skipPrep: true);
        Assert.That(b.StartLiveBallot(60), Is.Null);
        for (int t = 0; t < 65; t++) b.TickOneSecond();
        Assert.That(b.StartLiveBallot(0), Is.Null);
        Assert.That(b.StartLiveBallot(601), Is.Null);
        Assert.That(b.StartLiveBallot(90)?.Summary, Does.Contain("90秒"));
        Assert.That(b.StartLiveBallot(90), Is.Null);
        Assert.That(b.GetAllReports().Count(r => r.EventType == "diplomacy_open"), Is.EqualTo(1));
    }

    [Test]
    public async Task GameGetsExactlyOneNoticeAfterTheMatchingSnapshotOnly()
    {
        var dir = Directory.CreateTempSubdirectory("fenghuo-desk-");
        try
        {
            var hub = new BattleWebSocketHub();
            using var runtime = new BattleRuntimeService(new FenghuoRepository(dir.FullName),
                hub, NullLogger<BattleRuntimeService>.Instance);
            var b = runtime.Engine;
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(6));
            using var game = new Sink();
            using var admin = new Sink();
            using var rejoined = new Sink();
            var t1 = hub.HandleBattleClientAsync(game, b.GetSnapshot, deadline.Token);
            var t2 = hub.HandleAdminClientAsync(admin, b.GetSnapshot, deadline.Token);
            var initial = b.BattleId;
            Assert.That(b.ChangePhaseFromDesk(BattleEngine.DeskOrder.Start, null, initial, out var empty), Is.Null);
            Assert.That(empty, Is.EqualTo("lobby_empty"));
            var first = b.ProcessLocalDrillEvent(initial, new Fenghuo.Shared.Protocol.UnifiedEvent {
                Type = "comment", AdapterId = "mock", Platform = "mock", RoomId = "local_room",
                User = new Fenghuo.Shared.Protocol.EventUser { Id = "uid_888", Nickname = "值守者" }, Content = "齐"
            });
            Assert.That(first.Accepted, Is.True);
            async Task Send(BattleEngine.OrderReceipt? result)
            {
                if (result != null) await runtime.BroadcastAsync(result.Summary, result.BattleId);
            }
            await Send(b.ChangePhaseFromDesk(BattleEngine.DeskOrder.Start));
            await Send(b.ChangePhaseFromDesk(BattleEngine.DeskOrder.Start));
            await Send(b.AdjustLiveObjective("stale", "qinglandu", 100, null, null, null));
            await Send(b.AdjustLiveObjective(initial, "qinglandu", 400, null, null, null));
            await Send(b.AdjustLiveObjective(initial, "qinglandu", 400, null, null, null));
            await Send(b.ChangePhaseFromDesk(BattleEngine.DeskOrder.Pause));
            var t3 = hub.HandleBattleClientAsync(rejoined, b.GetSnapshot, deadline.Token);
            hub.BroadcastNotice(initial, " ");
            hub.BroadcastNotice("stale", "过期公告");
            await runtime.BroadcastAsync("错误对局", "stale");
            b.CompleteMatch("终场", []);
            await runtime.BroadcastAsync("终场不再播", initial);
            hub.BroadcastNotice(initial, "迟到通报");
            game.Finish();
            admin.Finish();
            rejoined.Finish();
            await Task.WhenAll(t1, t2, t3);
            Assert.That(admin.Frames.All(IsState), Is.True);
            Assert.That(rejoined.Frames.All(IsState), Is.True);
            Assert.That(admin.Frames.Count, Is.GreaterThan(1));
            Assert.That(rejoined.Frames.Count, Is.GreaterThan(1));
            var frames = game.Frames.ToArray();
            var texts = new List<string>();
            long previous = 0;
            for (int i = 0; i < frames.Length; i++)
            {
                var frame = frames[i];
                if (IsState(frame)) continue;
                Assert.That(frame.GetProperty("kind").GetString(), Is.EqualTo("control_notice"));
                Assert.That(frame.GetProperty("timestamp").GetInt64(), Is.Positive);
                Assert.That(i, Is.Positive);
                Assert.That(IsState(frames[i - 1]), Is.True);
                var state = frames[i - 1].GetProperty("payload");
                var notice = frame.GetProperty("notice");
                Assert.That(state.GetProperty("battleId").GetString(), Is.EqualTo(initial));
                Assert.That(notice.GetProperty("battleId").GetString(), Is.EqualTo(initial));
                long current = notice.GetProperty("sequence").GetInt64();
                Assert.That(current, Is.GreaterThan(previous));
                previous = current;
                texts.Add(notice.GetProperty("summary").GetString()!);
            }
            Assert.That(texts, Is.EqualTo(new[]{"擂鼓开战", "青岚渡耐久调至40%", "主播暂停战局"}));
        }
        finally { dir.Delete(true); }
    }

    [Test]
    public async Task ConcurrentCommandsKeepTheSameSequenceAcrossGameWindows()
    {
        var hub = new BattleWebSocketHub();
        var b = new BattleEngine();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(6));
        using var a = new Sink();
        using var c = new Sink();
        var t1 = hub.HandleBattleClientAsync(a, b.GetSnapshot, deadline.Token);
        var t2 = hub.HandleBattleClientAsync(c, b.GetSnapshot, deadline.Token);
        Parallel.For(0, 24, i => hub.BroadcastNotice(b.BattleId, $"公告{i}"));
        a.Finish();
        c.Finish();
        await Task.WhenAll(t1, t2);
        static long[] Sequences(Sink socket) => socket.Frames.Where(f => !IsState(f))
            .Select(f => f.GetProperty("notice").GetProperty("sequence").GetInt64()).ToArray();
        var seq = Sequences(a);
        Assert.That(seq, Has.Length.EqualTo(24));
        Assert.That(seq, Is.Ordered.And.Unique);
        Assert.That(Sequences(c), Is.EqualTo(seq));
    }

    private static bool IsState(JsonElement e) => e.GetProperty("kind").GetString() == "snapshot";

    private sealed class Sink : WebSocket
    {
        private readonly TaskCompletionSource _close = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly ConcurrentQueue<JsonElement> Frames = new();
        public void Finish() => _close.TrySetResult();
        public override async Task<WebSocketReceiveResult> ReceiveAsync(ArraySegment<byte> buffer, CancellationToken ct)
        {
            await _close.Task.WaitAsync(ct);
            return new(0, WebSocketMessageType.Close, true);
        }
        public override Task SendAsync(ArraySegment<byte> bytes, WebSocketMessageType type, bool end, CancellationToken ct)
        {
            Frames.Enqueue(JsonSerializer.Deserialize<JsonElement>(bytes.AsSpan()));
            return Task.CompletedTask;
        }
        public override WebSocketCloseStatus? CloseStatus => null;
        public override string? CloseStatusDescription => null;
        public override string? SubProtocol => null;
        public override WebSocketState State => WebSocketState.Open;
        public override void Dispose() => Finish();
        public override void Abort() => Finish();
        public override Task CloseAsync(WebSocketCloseStatus status, string? description, CancellationToken ct) => Task.CompletedTask;
        public override Task CloseOutputAsync(WebSocketCloseStatus status, string? description, CancellationToken ct) => Task.CompletedTask;
    }
}
