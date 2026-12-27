using System.Net.WebSockets;
using System.Text.Json;
using Fenghuo.Server.DanmakuProviders;
using Fenghuo.Server.Hubs;
using Fenghuo.Server.Services;
using Fenghuo.Server.Storage;
using Fenghuo.Shared.Engine;
using Fenghuo.Shared.Models;
using Fenghuo.Shared.Protocol;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace Fenghuo.Tests;

// No endpoints or providers are started. All packets and sockets are local
// values and all persistence is scoped to a unique temporary directory.
[TestFixture, NonParallelizable]
public sealed class RoomGiftIntegrationTests
{
    private const string A = "4201", B = "4202";

    private sealed class Fixture : IDisposable
    {
        private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("fh-room-fixture-");
        public readonly BattleRuntimeService Service;
        public BattleEngine Game => Service.Engine;

        public Fixture(string room = A)
        {
            var old = Environment.GetEnvironmentVariable("FENGHUO_ROOM_ID");
            try
            {
                Environment.SetEnvironmentVariable("FENGHUO_ROOM_ID", room);
                Service = new BattleRuntimeService(new FenghuoRepository(_dir.FullName),
                    new BattleWebSocketHub(), NullLogger<BattleRuntimeService>.Instance);
            }
            finally { Environment.SetEnvironmentVariable("FENGHUO_ROOM_ID", old); }
        }

        public void Dispose()
        {
            Service.Dispose();
            _dir.Delete(recursive: true);
        }
    }

    private static UnifiedEvent Gift(string name, string room = A, long epoch = 1, string user = "tester") =>
        new() { AdapterId = "dyhub", Platform = "douyin", RoomId = room, ConnectionEpoch = epoch,
            Type = "gift", User = new() { Id = user }, Gift = new() { GiftName = name, RepeatCount = 1 } };

    private static UnifiedEvent Join(string user = "tester", long epoch = 1) =>
        new() { AdapterId = "dyhub", Platform = "douyin", RoomId = A, ConnectionEpoch = epoch,
            Type = "comment", Content = "齐", User = new() { Id = user } };

    private static UnifiedEvent Pulse(string room = A, long epoch = 1, bool connected = true) =>
        new() { AdapterId = "dyhub", Platform = "douyin", RoomId = room, ConnectionEpoch = epoch,
            Type = "heartbeat", Health = new AdapterHealthReport { AdapterId = "dyhub",
                RoomId = room, ConnectionEpoch = epoch, Connected = connected } };

    [Test]
    public async Task DeskCanOnlyRenameToObservedNamesInThisConnectionAndRoom()
    {
        using var f = new Fixture();
        var service = f.Service;
        var first = service.ReadDeskGiftRules();
        var beer = first.Rules.Single(r => r.Id == "g_beer");
        var name = beer.GiftName;
        beer.GiftName = "从未出现过的礼物";
        Assert.That(service.SaveDeskGiftRules(first.Rules, first.Revision).Error, Is.Not.Null);
        Assert.That(service.ReadDeskGiftRules().Revision, Is.EqualTo(first.Revision));
        Assert.That((await service.IngestUnifiedEventAsync(Pulse())).Accepted, Is.True);
        Assert.That(service.SaveDeskGiftRules(first.Rules, first.Revision).Error, Is.Not.Null);
        Assert.That((await service.IngestUnifiedEventAsync(Gift("晨风"))).Reason, Is.EqualTo("gift_unmapped"));
        beer.GiftName = "晨风";
        Assert.That(service.SaveDeskGiftRules(first.Rules, first.Revision), Is.EqualTo(((string?)null, true)));
        Assert.That(service.ReadDeskGiftRules().Revision, Is.Not.EqualTo(first.Revision));
        Assert.That(service.SaveDeskGiftRules(first.Rules, first.Revision).Error, Is.EqualTo(BattleRuntimeService.GiftRulesChanged));
        Assert.That((await service.IngestUnifiedEventAsync(Gift("清泉"))).Reason, Is.EqualTo("gift_unmapped"));
        await service.IngestUnifiedEventAsync(Pulse(connected: false));
        var second = service.ReadDeskGiftRules();
        beer = second.Rules.Single(r => r.Id == "g_beer");
        Assert.That(beer.GiftName, Is.EqualTo("晨风").And.Not.EqualTo(name));
        beer.GiftName = "清泉";
        Assert.That(service.SaveDeskGiftRules(second.Rules, second.Revision).Error, Is.Not.Null);
        beer.GiftName = "晨风";
        beer.Enabled = false;
        Assert.That(service.SaveDeskGiftRules(second.Rules, second.Revision), Is.EqualTo(((string?)null, true)));
        Assert.That(service.ObservedGifts(B), Is.Empty);
        Assert.That(f.Game.GetAllPlayers(), Is.Empty);
    }

    [Test]
    public async Task ANewLabelIsNotASummonAndSavingDoesNotReplayTheReceipt()
    {
        using var f = new Fixture();
        var service = f.Service;
        f.Game.ForceStartFighting();
        var draft = service.Repository.LoadGiftRules();
        draft.Single(r => r.Id == "g_beer").Enabled = false;
        Assert.That(service.SaveGiftRules(draft).Error, Is.Null);
        Assert.That((await service.IngestUnifiedEventAsync(Gift("大啤酒"))).Reason, Is.EqualTo("gift_disabled"));
        Assert.That((await service.IngestUnifiedEventAsync(Gift("比心"))).Reason, Is.EqualTo("gift_requires_nation"));
        Assert.That(f.Game.GetAllPlayers(), Is.Empty);
        Assert.That(service.ObservedGifts(A), Is.EquivalentTo(new[] { "大啤酒", "比心" }));
        Assert.That(f.Game.GetSnapshot().CheerGifts, Is.EqualTo(2));

        var raw = """{"type":"gift","roomId":"4201","id":"first","user":{"id":"test-a"},"data":{"giftName":"新名甲","repeatCount":1,"diamondCount":1000}}""";
        var unknown = DyHubProvider.TranslateDyHubJson(raw, A, 1)!;
        Assert.That((await service.IngestUnifiedEventAsync(unknown)).Reason, Is.EqualTo("gift_unmapped"));
        Assert.That(service.ObservedGifts(A), Is.EquivalentTo(new[] { "大啤酒", "比心", "新名甲" }));
        Assert.That(f.Game.GetAllPlayers(), Is.Empty);
        Assert.That(f.Game.GetSnapshot().RecentVisualEvents, Is.Empty);

        draft = service.Repository.LoadGiftRules();
        draft.Add(new GiftRule { Id = "test-gift", GiftName = "新名甲", UnitType = UnitType.Infantry, InfantryPerGift = 2 });
        Assert.That(service.SaveGiftRules(draft).Error, Is.Null);
        Assert.That((await service.IngestUnifiedEventAsync(unknown)).Reason, Is.EqualTo("duplicate_event_id"));
        Assert.That(f.Game.GetAllPlayers(), Is.Empty);
        Assert.That(f.Game.GetSnapshot().CheerGifts, Is.EqualTo(3));
        Assert.That((await service.IngestUnifiedEventAsync(Join(unknown.User!.Id))).Accepted, Is.True);
        var next = DyHubProvider.TranslateDyHubJson(raw.Replace("first","next"), A, 1)!;
        Assert.That((await service.IngestUnifiedEventAsync(next)).Accepted, Is.True);
        var action = f.Game.GetSnapshot().RecentVisualEvents.Single(v => v.GiftCount > 0);
        Assert.That((action.GiftName, action.ActionType, action.InfantryCount), Is.EqualTo(("新名甲", "SpawnTroop", 2)));
        Assert.That(service.ObservedGifts(A).Length, Is.EqualTo(3));
        Assert.That(service.ObservedGifts(B), Is.Empty);
    }

    [Test]
    public async Task RealCatalogAndCombatAgreeOnTheSelectedSource()
    {
        using var f = new Fixture();
        f.Game.ForceStartFighting();
        var otherCasing = Gift("小心心", B);
        otherCasing.AdapterId = "DyHub";
        var wrongInnerRoom = Pulse(connected:false);
        wrongInnerRoom.Health!.RoomId = B;
        var wrongInnerEpoch = Pulse(connected:false);
        wrongInnerEpoch.Health!.ConnectionEpoch = 2;
        var wrongInnerAdapter = Pulse(connected:false);
        wrongInnerAdapter.Health!.AdapterId = "mock";
        var missingId = Gift("热气球");
        missingId.EventId = "";
        var otherPlatform = Gift("大啤酒");
        otherPlatform.Platform = "mock";
        foreach (var packet in new[] { Gift("小心心", B), otherCasing, Gift("小心心", epoch:0),
                     Gift("跑车", epoch:2), Pulse(B,0,false), Pulse(B,1,false), Pulse(A,2,false),
                     wrongInnerRoom, wrongInnerEpoch, wrongInnerAdapter, missingId, otherPlatform })
            Assert.That((await f.Service.IngestUnifiedEventAsync(packet)).Accepted, Is.False);
        Assert.That(f.Game.GetAllPlayers(), Is.Empty);
        Assert.That(f.Game.Phase, Is.EqualTo(BattlePhase.Fighting));
        Assert.That(f.Service.ObservedGifts(A), Is.Empty);
        Assert.That(f.Service.ObservedGifts(B), Is.Empty);
        Assert.That((await f.Service.IngestUnifiedEventAsync(Pulse())).Accepted, Is.True);
        Assert.That(f.Game.GetSnapshot().CheerTotal, Is.Zero);
        Assert.That((await f.Service.IngestUnifiedEventAsync(Join())).Accepted, Is.True);
        Assert.That((await f.Service.IngestUnifiedEventAsync(Gift("小心心"))).Accepted, Is.True);
        Assert.That(f.Game.GetSnapshot().CheerGifts, Is.EqualTo(1));
        Assert.That(f.Service.ObservedGifts(A), Is.EqualTo(new[]{"小心心"}));
    }

    [Test]
    public void RoomChangesRetainOnlyTheNamesActuallySeenInEachRoom()
    {
        var engine = new BattleEngine();
        var index = new RoomGiftNames();
        string selected = A;
        long epoch = 1;
        void Switch(string room)
        {
            // A new room may only own a new battle. Discovery is retained per room.
            if (engine.LiveLocked) engine.StartNewMatch(GameModeType.DuelSiege);
            selected = room;
            engine.SelectLiveSource("dyhub", ++epoch, selected);
        }
        bool Record(UnifiedEvent packet)
        {
            var result = engine.ProcessUnifiedEvent(packet);
            return index.Observe(packet, result, selected, epoch);
        }
        Switch(A);
        Assert.That(Record(Gift("甲", A, 2)), Is.True);
        Switch(B);
        Assert.That(Record(Gift("乙", B, 3)), Is.True);
        Assert.That(Record(Gift("大啤酒", A, 3)), Is.False);
        Assert.That(Record(Gift("小心心", B, 2)), Is.False);
        Switch(A);
        Assert.That(Record(Gift("热气球", A, 2)), Is.False);
        Assert.That(Record(Gift("甲", A, 4)), Is.False);
        Assert.That(index.ForRoom(A), Is.EqualTo(new[]{"甲"}));
        Assert.That(index.ForRoom(B), Is.EqualTo(new[]{"乙"}));
        Assert.That(engine.GetAllPlayers(), Is.Empty);
    }

    [Test]
    public async Task LocalLobbyHasNoUnscopedLiveInputAndCanStillDrillOffline()
    {
        using var f = new Fixture("local_room");
        Assert.That((await f.Service.IngestUnifiedEventAsync(Gift("小心心"))).Accepted, Is.False);
        Assert.That((await f.Service.IngestUnifiedEventAsync(Pulse("local_room"))).Accepted, Is.False);
        Assert.That(f.Game.GetAllPlayers(), Is.Empty);
        var drill = new UnifiedEvent { AdapterId = "mock", Platform = "mock", RoomId = "local_room",
            User = new() { Id = "uid_888" }, Type = "comment", Content = "齐" };
        Assert.That(f.Game.ProcessLocalDrillEvent(f.Game.BattleId, drill).Accepted, Is.True);
        Assert.That(f.Game.GetSnapshot().LiveParticipation, Is.False);
    }

    [Test]
    public void AlreadyUnifiedInputNeverReplacesExplicitSourceMetadata()
    {
        var data = Gift("小心心", epoch:2);
        Assert.That(DyHubProvider.TranslateDyHubJson(JsonSerializer.Serialize(data), A, 1), Is.Null);
        data.ConnectionEpoch = 1;
        data.AdapterId = "mock";
        Assert.That(DyHubProvider.TranslateDyHubJson(JsonSerializer.Serialize(data), A, 1), Is.Null);
        data.AdapterId = "dyhub";
        Assert.That(DyHubProvider.TranslateDyHubJson(JsonSerializer.Serialize(data), A, 1)?.Gift?.GiftName,
            Is.EqualTo("小心心"));
    }

    [Test]
    public async Task OnlyLosingTheCurrentConnectedSourcePausesOnce()
    {
        using var f = new Fixture();
        f.Game.ForceStartFighting();
        await f.Service.IngestUnifiedEventAsync(Pulse(connected:false));
        Assert.That(f.Game.Phase, Is.EqualTo(BattlePhase.Fighting));
        await f.Service.IngestUnifiedEventAsync(Pulse());
        await f.Service.IngestUnifiedEventAsync(Pulse(B, 1, false));
        await f.Service.IngestUnifiedEventAsync(Pulse(A, 2, false));
        Assert.That(f.Game.Phase, Is.EqualTo(BattlePhase.Fighting));
        await f.Service.IngestUnifiedEventAsync(Pulse(connected:false));
        Assert.That(f.Game.Phase, Is.EqualTo(BattlePhase.Paused));
        f.Game.ResumeMatch();
        await f.Service.IngestUnifiedEventAsync(Pulse(connected:false));
        Assert.That(f.Game.Phase, Is.EqualTo(BattlePhase.Fighting));
        await f.Service.IngestUnifiedEventAsync(Pulse());
        f.Game.PauseMatch("人工暂停");
        await f.Service.IngestUnifiedEventAsync(Pulse(connected:false));
        await f.Service.IngestUnifiedEventAsync(Pulse());
        Assert.That(f.Game.Phase, Is.EqualTo(BattlePhase.Paused));
        var pauses = f.Game.GetAllReports().Where(r => r.EventType == "pause").ToArray();
        Assert.That(pauses, Has.Length.EqualTo(2));
        Assert.That(pauses[^1].Message, Does.Contain("人工暂停"));
    }

    [Test]
    public void DirectInPlaceHealthChangesStayScopedToTheSelectedRoomAndEpoch()
    {
        using var f = new Fixture();
        f.Game.ForceStartFighting();
        var old = Pulse().Health!;
        f.Game.UpdateAdapterHealth(old);
        f.Game.SelectLiveSource("dyhub", 2, B);
        old.Connected = false;
        f.Game.UpdateAdapterHealth(old);
        var current = Pulse(B, 2, false).Health!;
        f.Game.UpdateAdapterHealth(current);
        Assert.That(f.Game.Phase, Is.EqualTo(BattlePhase.Fighting));
        current.Connected = true;
        f.Game.UpdateAdapterHealth(current);
        current.Connected = false;
        f.Game.UpdateAdapterHealth(current);
        Assert.That(f.Game.Phase, Is.EqualTo(BattlePhase.Paused));
        current.Connected = true;
        f.Game.UpdateAdapterHealth(current);
        Assert.That(f.Game.Phase, Is.EqualTo(BattlePhase.Paused));
    }

    [Test]
    public async Task FailedHandshakeIsNotALossButClosingAnActiveConverterIs()
    {
        using var f = new Fixture();
        f.Game.ForceStartFighting();
        using var pending = new MemoryChannel(Pulse(epoch:3, connected:false));
        await f.Service.HandleIngestSocketAsync(pending, CancellationToken.None);
        Assert.That(f.Game.Phase, Is.EqualTo(BattlePhase.Fighting));
        using var closed = new MemoryChannel(Pulse(epoch:4));
        await f.Service.HandleIngestSocketAsync(closed, CancellationToken.None);
        Assert.That(f.Game.Phase, Is.EqualTo(BattlePhase.Paused));
        Assert.That(f.Game.GetSnapshot().LiveServiceConnected, Is.False);
        Assert.That(f.Game.GetAllPlayers(), Is.Empty);
        Assert.That(f.Service.ObservedGifts(A), Is.Empty);
    }

    [Test]
    public async Task ConverterHandshakeScopedUpstreamReconnectAndCleanDisconnect()
    {
        using var f = new Fixture();
        using var ws = new MemoryChannel(
            Gift("热气球", epoch:3), Pulse(epoch:3), Join(epoch:3), Gift("小心心", epoch:3),
            Gift("跑车", epoch:4), Pulse(epoch:4), Pulse(B,5), Gift("加油鸭",B,5),
            Gift("棒棒糖", epoch:3), Pulse(epoch:3), Gift("大啤酒", epoch:4));
        await f.Service.HandleIngestSocketAsync(ws, CancellationToken.None);
        Assert.That(f.Service.CurrentConnectionEpoch, Is.EqualTo(1));
        Assert.That(f.Service.ObservedGifts(A), Is.EquivalentTo(new[]{"小心心","大啤酒"}));
        Assert.That(f.Service.ObservedGifts(B), Is.Empty);
        Assert.That(f.Game.GetSnapshot().RecentVisualEvents.Count(e => e.GiftCount > 0), Is.EqualTo(2));
        Assert.That(f.Game.GetSnapshot().LiveServiceConnected, Is.False);
        Assert.That(f.Game.GetSnapshot().LiveParticipation, Is.True);
    }

    [Test]
    public async Task SimultaneousLabelsAndRuleChangesDoNotDuplicateReceiptsOrCrossRooms()
    {
        using var f = new Fixture();
        var service = f.Service;
        for (int i=0; i<32; i++)
            Assert.That((await service.IngestUnifiedEventAsync(Join("local" + i))).Accepted, Is.True);
        Task<EventIngestionDecision> Read(UnifiedEvent e) => Task.Run(() => service.IngestUnifiedEventAsync(e));
        var packets = Enumerable.Range(0,128).Select(i => Gift("本房" + (i % 16), user: "viewer" + i))
            .Concat(Enumerable.Range(0,64).Select(i => Gift("外房" + i, B, user: "other" + i)))
            .Concat(Enumerable.Range(0,32).SelectMany(i =>
            {
                var one = Gift("小心心", user: "local" + i);
                return new[]{one, one};
            })).Select(Read).ToArray();
        var save = Task.Run(() =>
        {
            for (int i=0;i<5;i++)
            {
                var rules = service.Repository.LoadGiftRules();
                rules.Single(r => r.Id=="g_rose").Enabled = i%2==0;
                Assert.That(service.SaveGiftRules(rules).Error, Is.Null);
                Assert.That(service.ObservedGifts(B), Is.Empty);
            }
        });
        var results = await Task.WhenAll(packets);
        await save;
        Assert.That(results.Count(r => r.Accepted), Is.EqualTo(32));
        Assert.That(results.Count(r => r.CheerRecorded), Is.EqualTo(160));
        Assert.That(f.Game.GetSnapshot().CheerGifts, Is.EqualTo(160));
        Assert.That(results.Count(r => r.Reason == "duplicate_event_id"), Is.EqualTo(32));
        Assert.That(f.Game.GetAllPlayers().Count, Is.EqualTo(32));
        Assert.That(service.ObservedGifts(A), Is.EquivalentTo(
            Enumerable.Range(0,16).Select(i => "本房" + i).Append("小心心")));
        Assert.That(service.ObservedGifts(B), Is.Empty);
    }

    private sealed class MemoryChannel(params UnifiedEvent[] packets) : WebSocket
    {
        private int _next;
        public override WebSocketState State => WebSocketState.Open;
        public override WebSocketCloseStatus? CloseStatus => null;
        public override string? CloseStatusDescription => null;
        public override string? SubProtocol => null;
        public override Task<WebSocketReceiveResult> ReceiveAsync(ArraySegment<byte> buffer, CancellationToken ct)
        {
            if (_next >= packets.Length)
                return Task.FromResult(new WebSocketReceiveResult(0, WebSocketMessageType.Close, true));
            var body = JsonSerializer.SerializeToUtf8Bytes(packets[_next++]);
            body.CopyTo(buffer.AsSpan());
            return Task.FromResult(new WebSocketReceiveResult(body.Length, WebSocketMessageType.Text, true));
        }
        public override void Abort() {}
        public override void Dispose() {}
        public override Task CloseAsync(WebSocketCloseStatus status, string? text, CancellationToken ct) =>
            Task.CompletedTask;
        public override Task CloseOutputAsync(WebSocketCloseStatus status, string? text, CancellationToken ct) =>
            Task.CompletedTask;
        public override Task SendAsync(ArraySegment<byte> buffer, WebSocketMessageType type, bool end, CancellationToken ct) =>
            throw new InvalidOperationException("Unexpected outbound message");
    }
}
