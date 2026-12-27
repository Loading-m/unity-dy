using System.Net.WebSockets;
using System.Reflection;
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

// No listener, upstream or interactive account. The direct retry loop is a
// cancellation witness, and the standalone converter is a blocking memory read.
[TestFixture, NonParallelizable]
public sealed class SourceControlTests
{
    private const string A="5111", B="5112";
    private const string Endpoint="ws://127.0.0.1:18080/ws";
    private sealed class Fixture:IDisposable
    {
        private readonly DirectoryInfo dir=Directory.CreateTempSubdirectory("fh-source-only-");
        public readonly BattleRuntimeService Desk;
        public readonly BattleWebSocketHub Hub=new();
        public readonly SilentProvider Source=new();
        public Fixture(string room=A)
        {
            string? prior=Environment.GetEnvironmentVariable("FENGHUO_ROOM_ID");
            try
            {
                Environment.SetEnvironmentVariable("FENGHUO_ROOM_ID",room);
                Desk=new(new FenghuoRepository(dir.FullName),Hub,NullLogger<BattleRuntimeService>.Instance);
            }
            finally { Environment.SetEnvironmentVariable("FENGHUO_ROOM_ID",prior); }
            var providers=(Dictionary<string,IDanmakuProvider>)typeof(BattleRuntimeService)
                .GetField("_providers",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(Desk)!;
            providers["dyhub"]=Source;
        }
        public void Dispose(){ Desk.Dispose();dir.Delete(recursive:true); }
        public Task<(bool Ok,string Message)> Disconnect()=>Desk.DisconnectAdapterAsync(
            Desk.Engine.BattleId,Desk.CurrentConnectionEpoch,Desk.CurrentRoomId);
        public Task<(bool Ok,string Message)> Connect(string room=A)=>
            Desk.SwitchAdapterAsync("dyhub",room,Endpoint,CancellationToken.None,Desk.Engine.BattleId,Desk.CurrentConnectionEpoch);
        public Task<EventIngestionDecision> Drill()=>Desk.IngestLocalDrillAsync(Desk.Engine.BattleId,new UnifiedEvent {
            AdapterId="mock",Platform="mock",RoomId="local_room",Type="comment",Content="齐",
            User=new EventUser { Id="uid_888",Nickname="本地自检" }
        });
    }

    private sealed class SilentProvider:IDanmakuProvider
    {
        public string AdapterId=>"dyhub";
        public string DisplayName=>"本机自检";
        public string Description=>"无网络";
        public AdapterHealthReport Health { get;private set; }=new() { AdapterId="dyhub" };
        public int Starts,Stops;
        public CancellationToken Lifetime;
        public Task StartAsync(string room,long epoch,Func<UnifiedEvent,Task> send,CancellationToken ct)
        {
            Starts++;
            Lifetime=ct;
            Health=new(){AdapterId="dyhub",RoomId=room,ConnectionEpoch=epoch,Connected=false};
            return Task.CompletedTask;
        }
        public Task StopAsync(){ Stops++;Health.Connected=false;return Task.CompletedTask; }
        public ValueTask DisposeAsync()=>ValueTask.CompletedTask;
    }

    private static UnifiedEvent Pulse(string room=A,long epoch=1)=>new()
    {
        AdapterId="dyhub",Platform="douyin",RoomId=room,ConnectionEpoch=epoch,Type="heartbeat",
        Health=new(){AdapterId="dyhub",RoomId=room,ConnectionEpoch=epoch,Connected=true}
    };

    private static async Task RefusesUpgrade(BattleRuntimeService desk,string? advertisedRoom=null)
    {
        int accepted=0;
        bool result=await desk.AcceptIngestSocketAsync(()=>
        {
            accepted++;
            throw new InvalidOperationException("An unselected or closed intake upgraded an HTTP connection.");
        },CancellationToken.None,advertisedRoom);
        Assert.That(result,Is.False);
        Assert.That(accepted,Is.Zero);
        var state=desk.Engine.GetSnapshot();
        Assert.That(state.LiveServiceConnected || state.LiveLocked, Is.False);
    }

    [TestCase("local_room"),TestCase(""),TestCase("0"),TestCase("0123"),TestCase("18446744073709551616")]
    public async Task UnselectedOrInvalidRoomNeverAcceptsAHandshakeOrChangesHealth(string room)
    {
        using var f=new Fixture(room);
        Assert.That(f.Desk.ConnectionRequested,Is.False);
        Assert.That(f.Desk.Engine.GetSnapshot().ConnectionRequested,Is.False);
        await RefusesUpgrade(f.Desk);
        Assert.That((await f.Desk.IngestUnifiedEventAsync(Pulse())).Accepted,Is.False);
        Assert.That((await f.Drill()).Accepted,Is.True);
        await RefusesUpgrade(f.Desk);
        Assert.That((await f.Connect()).Ok,Is.False);
        Assert.That(f.Source.Starts,Is.Zero);
    }

    [Test]
    public async Task ExplicitDisconnectStopsPendingRetryAndKeepsOnlyTheDisplayRoom()
    {
        using var f=new Fixture("local_room");
        using var request=new CancellationTokenSource();
        var desk=f.Desk;
        var started=await desk.SwitchAdapterAsync("dyhub",A,Endpoint,request.Token);
        Assert.That(started.Ok);
        var lifetime=f.Source.Lifetime;
        request.Cancel();
        Assert.That(lifetime.IsCancellationRequested,Is.False);
        var state=desk.Engine.GetSnapshot();
        Assert.That(state.ConnectionRequested);
        Assert.That(state.LiveServiceConnected || state.LiveLocked || state.DrillLocked,Is.False);
        Assert.That((await f.Drill()).Accepted,Is.False);
        Assert.That(lifetime.IsCancellationRequested,Is.False);
        var previous=desk.CurrentConnectionEpoch;
        Assert.That((await f.Disconnect()).Ok);
        Assert.That(lifetime.IsCancellationRequested);
        Assert.That(desk.CurrentRoomId,Is.EqualTo(A));
        Assert.That(desk.CurrentConnectionEpoch,Is.GreaterThan(previous));
        Assert.That(desk.Engine.GetSnapshot().ConnectionRequested,Is.False);
        Assert.That((await desk.IngestUnifiedEventAsync(Pulse(A,previous))).Accepted,Is.False);
        Assert.That((await desk.IngestUnifiedEventAsync(Pulse(A,desk.CurrentConnectionEpoch))).Accepted,Is.False);
        await RefusesUpgrade(desk);
        Assert.That((await f.Drill()).Accepted);
        Assert.That((await desk.IngestUnifiedEventAsync(Pulse(A,desk.CurrentConnectionEpoch))).Accepted,Is.False);
        Assert.That(desk.Engine.GetSnapshot().DataScope,Is.EqualTo("drill"));
        Assert.That(desk.Engine.GetSnapshot().LiveServiceConnected,Is.False);
    }

    [Test]
    public async Task StaleCommandsCannotStopOrRetargetANewerSelection()
    {
        using var f=new Fixture();
        var desk=f.Desk;
        var battle=desk.Engine.BattleId;
        long epoch=desk.CurrentConnectionEpoch;
        Assert.That((await f.Connect(B)).Ok);
        var loop=f.Source.Lifetime;
        Assert.That((await desk.DisconnectAdapterAsync(battle,epoch,A)).Ok,Is.False);
        Assert.That((await desk.DisconnectAdapterAsync(battle,epoch,B)).Ok,Is.False);
        Assert.That((await desk.DisconnectAdapterAsync(battle,desk.CurrentConnectionEpoch,A)).Ok,Is.False);
        Assert.That((await desk.SwitchAdapterAsync("dyhub",A,Endpoint,CancellationToken.None,battle,epoch)).Ok,Is.False);
        desk.Engine.StartNewMatch(GameModeType.DuelSiege);
        Assert.That((await desk.DisconnectAdapterAsync(battle,desk.CurrentConnectionEpoch,B)).Ok,Is.False);
        Assert.That(loop.IsCancellationRequested,Is.False);
        Assert.That(f.Source.Starts,Is.EqualTo(1));
        Assert.That((await f.Disconnect()).Ok);
        Assert.That(loop.IsCancellationRequested);
        Assert.That((await f.Disconnect()).Ok,Is.False);
    }

    [Test]
    public async Task AnActiveBattleStaysBoundToItsOwnRoomUntilANewMatch()
    {
        using var f=new Fixture();
        var desk=f.Desk;
        var join=Pulse();
        join.Health=null;join.Type="comment";join.Content="齐";join.User=new(){Id="source-control-test"};
        Assert.That((await desk.IngestUnifiedEventAsync(join)).Accepted);
        desk.Engine.ForceStartFighting();
        var match=desk.Engine.BattleId;
        Assert.That((await f.Disconnect()).Ok);
        var stopped=desk.Engine.GetSnapshot();
        Assert.That(stopped.LiveLocked);
        Assert.That(stopped.LiveServiceConnected || stopped.ConnectionRequested,Is.False);
        Assert.That(stopped.Phase,Is.EqualTo(BattlePhase.Paused));
        Assert.That(stopped.BattleId,Is.EqualTo(match));
        Assert.That((await f.Drill()).Accepted,Is.False);
        Assert.That((await f.Connect(B)).Ok,Is.False);
        Assert.That((await f.Connect(A)).Ok);
        Assert.That((await desk.IngestUnifiedEventAsync(Pulse(A,desk.CurrentConnectionEpoch))).Accepted);
        Assert.That(desk.Engine.Phase,Is.EqualTo(BattlePhase.Paused));
        Assert.That((await f.Disconnect()).Ok);
        desk.Engine.CompleteMatch("本机自检",[]);
        desk.Engine.StartNewMatch(GameModeType.DuelSiege);
        Assert.That((await f.Drill()).Accepted);
        Assert.That(desk.Engine.GetSnapshot().DataScope,Is.EqualTo("drill"));
        Assert.That(desk.Engine.GetSnapshot().LiveLocked,Is.False);
    }

    [Test]
    public async Task WrongConverterRoomStopsBeforeConnectingToTheOldUpstream()
    {
        using var f=new Fixture();
        await RefusesUpgrade(f.Desk,B);
        await RefusesUpgrade(f.Desk,"");
        await RefusesUpgrade(f.Desk,A+","+B);
        var socket=new PendingSocket();
        var read=f.Desk.AcceptIngestSocketAsync(()=>Task.FromResult<WebSocket>(socket),CancellationToken.None,A);
        await socket.Started.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.That((await f.Connect(B)).Ok);
        Assert.That(await read.WaitAsync(TimeSpan.FromSeconds(3)),Is.True);
        Assert.That(socket.Ended);
        await RefusesUpgrade(f.Desk,A);
        await RefusesUpgrade(f.Desk,B);
        await RefusesUpgrade(f.Desk);
        Assert.That((await f.Disconnect()).Ok);
        await RefusesUpgrade(f.Desk,B);
    }

    [Test]
    public async Task DirectConnectAndRetryExcludeEvenASameRoomConverter()
    {
        using var f=new Fixture();
        Assert.That((await f.Connect()).Ok);
        var lifetime=f.Source.Lifetime;
        await RefusesUpgrade(f.Desk,A);
        await RefusesUpgrade(f.Desk);
        Assert.That(lifetime.IsCancellationRequested,Is.False);
        Assert.That((await f.Drill()).Accepted,Is.False);
        Assert.That((await f.Disconnect()).Ok);
        Assert.That(lifetime.IsCancellationRequested);
        Assert.That((await f.Drill()).Accepted);
        await RefusesUpgrade(f.Desk,A);
    }

    [Test]
    public async Task CancellingTheIntakeReleasesAllOverlappingReceivers()
    {
        using var f=new Fixture();
        var desk=f.Desk;
        var sockets=new[]{new PendingSocket(),new PendingSocket()};
        var reads=sockets.Select(ws=>desk.AcceptIngestSocketAsync(()=>Task.FromResult<WebSocket>(ws),CancellationToken.None)).ToArray();
        await Task.WhenAll(sockets.Select(s=>s.Started.Task)).WaitAsync(TimeSpan.FromSeconds(3));
        Assert.That(desk.Engine.GetSnapshot().LiveServiceConnected);
        Assert.That((await f.Disconnect()).Ok);
        await Task.WhenAll(reads).WaitAsync(TimeSpan.FromSeconds(3));
        Assert.That(sockets.All(s=>s.Ended));
        await RefusesUpgrade(desk);
        Assert.That((await f.Drill()).Accepted);
    }

    [TestCase("wss://127.0.0.1:18080/ws")]
    [TestCase("ws://example.invalid/ws")]
    [TestCase("ws://127.0.0.1:18080/ws?roomId=123")]
    [TestCase("ws://127.0.0.1:18080/ws#other")]
    public async Task RemoteOrMismatchedAddressNeverStartsTheProvider(string endpoint)
    {
        using var f=new Fixture("local_room");
        var result=await f.Desk.SwitchAdapterAsync("dyhub",A,endpoint,CancellationToken.None);
        Assert.That(result.Ok,Is.False);
        Assert.That(f.Source.Starts,Is.Zero);
        Assert.That(f.Source.Stops,Is.Zero);
        Assert.That(f.Desk.ConnectionRequested,Is.False);
    }

    [Test]
    public void OnlyADirectStatusFromTheSelectedRoomMayConfirmLogin()
    {
        var provider=new DyHubProvider();
        var read=typeof(DyHubProvider).GetMethod("ReadInteraction",BindingFlags.Instance|BindingFlags.NonPublic)!;
        void Status(string? room,string? platform,bool loggedIn=true)
        {
            var fields=new Dictionary<string,object>{{"type","roomStatus"},{"data",new{loggedIn}}};
            if (room!=null) fields["roomId"]=room;
            if (platform!=null) fields["platform"]=platform;
            Assert.That(read.Invoke(provider,[JsonSerializer.Serialize(fields),A,1L]),Is.Null);
        }
        Status(null,"douyin");Status(B,"douyin");Status(A,"other");
        Assert.That(provider.Health.LoggedIn,Is.False);
        Status(A,"douyin");
        Assert.That(provider.Health.LoggedIn);
        Status(null,null,false);Status(B,"douyin",false);Status(A,"other",false);
        Assert.That(provider.Health.LoggedIn);
        Status(A,null,false);
        Assert.That(provider.Health.LoggedIn,Is.False);
    }

    [Test]
    public async Task RejectedExternalMockDoesNotAppearInTheDeskLog()
    {
        using var f=new Fixture("local_room");
        using var end=new CancellationTokenSource();
        var socket=new PendingSocket{Capture=true};
        var pump=f.Hub.HandleAdminClientAsync(socket,()=>new{online=false},end.Token);
        try
        {
            await socket.Started.Task.WaitAsync(TimeSpan.FromSeconds(3));
            var packet=Pulse();
            packet.AdapterId="mock";
            packet.User=new EventUser {Id="inactive",Nickname="UNSELECTED_TEST_NAME"};
            Assert.That((await f.Desk.IngestUnifiedEventAsync(packet)).Accepted,Is.False);
            await f.Hub.BroadcastEventLogAsync(new{complete="SOURCE_TEST_END"});
            await socket.Drained.Task.WaitAsync(TimeSpan.FromSeconds(3));
            Assert.That(socket.Frames.Count,Is.EqualTo(2)); // initial state + marker
            Assert.That(socket.Frames.Any(x=>x.Contains("UNSELECTED_TEST_NAME")),Is.False);
        }
        finally { end.Cancel();await pump.WaitAsync(TimeSpan.FromSeconds(3)); }
    }

    private sealed class PendingSocket:WebSocket
    {
        public TaskCompletionSource Started {get;}=new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool Ended;
        public bool Capture;
        public readonly List<string> Frames=[];
        public TaskCompletionSource Drained {get;}=new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override WebSocketState State => Ended?WebSocketState.Aborted:WebSocketState.Open;
        public override WebSocketCloseStatus? CloseStatus=>null;
        public override string? CloseStatusDescription=>null;
        public override string? SubProtocol=>null;
        public override async Task<WebSocketReceiveResult> ReceiveAsync(ArraySegment<byte> buffer, CancellationToken ct)
        {
            Started.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan,ct);
            throw new InvalidOperationException("No data source");
        }
        public override void Abort()=>Ended=true;
        public override void Dispose()=>Ended=true;
        public override Task CloseAsync(WebSocketCloseStatus status,string? text,CancellationToken ct)=>Task.CompletedTask;
        public override Task CloseOutputAsync(WebSocketCloseStatus status,string? text,CancellationToken ct)=>Task.CompletedTask;
        public override Task SendAsync(ArraySegment<byte> buffer,WebSocketMessageType type,bool end,CancellationToken ct)
        {
            if (!Capture) throw new InvalidOperationException("This test only accepts local cancellation.");
            string payload=System.Text.Encoding.UTF8.GetString(buffer.AsSpan());
            Frames.Add(payload);
            if (payload.Contains("SOURCE_TEST_END")) Drained.TrySetResult();
            return Task.CompletedTask;
        }
    }
}
