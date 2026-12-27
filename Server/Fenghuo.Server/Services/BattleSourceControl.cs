using System.Net.WebSockets;
using Fenghuo.Server.DanmakuProviders;
using Fenghuo.Shared.Models;
using Fenghuo.Shared.Protocol;

namespace Fenghuo.Server.Services;

public sealed partial class BattleRuntimeService
{
    // Never reuse an intake count across epochs. An old receive loop may be
    // unwinding after a new room has already connected.
    private sealed class Link(string room, long epoch, bool direct=false)
    {
        internal readonly string Room = room;
        internal readonly long Epoch = epoch;
        internal readonly bool Direct = direct;
        internal readonly CancellationTokenSource Stop = new();
        internal int Sockets;
        internal bool HasSockets => Volatile.Read(ref Sockets)>0;
    }

    private volatile Link _link = new("local_room",1);

    public async Task<(bool Ok, string Message)> SwitchAdapterAsync(string adapterId, string? roomId,
        string? endpointUrl, CancellationToken ct, string? expectedBattleId=null, long? expectedConnectionEpoch=null)
    {
        if (string.IsNullOrEmpty(adapterId) || !_providers.TryGetValue(adapterId,out var provider))
            return (false,"请选择可用的弹幕服务。");
        string room = string.IsNullOrWhiteSpace(roomId) ? CurrentRoomId : roomId.Trim();
        if (!DyHubIngestSession.IsRoom(room))
            return (false,"请先填写正确的直播间号。");
        // Apply the same local-only constraint to the inherited setting and
        // a manually selected endpoint. A hostname or credential is never echoed.
        string? address = string.IsNullOrWhiteSpace(endpointUrl)
            ? (provider as DyHubProvider)?.EndpointUrl : endpointUrl.Trim();
        if (!DyHubProvider.IsLocalEndpoint(address,room))
            return (false,"请使用本机弹幕服务地址，并核对房间号。");
        ct.ThrowIfCancellationRequested();
        if (Engine.BeginRoomChange(room,expectedBattleId,expectedConnectionEpoch) is { } reason)
            return (false,reason);
        try
        {
            Link current = await ReplaceLinkAsync(room,provider,true);
            if (provider is DyHubProvider dyhub) dyhub.EndpointUrl = address!;
            // Closing the browser request must not become a background retry
            // policy. This selection owns the loop until changed or stopped.
            await provider.StartAsync(room,current.Epoch,IngestUnifiedEventAsync,current.Stop.Token);
            Engine.UpdateAdapterHealth(provider.Health,autoPauseOnFault:false);
        }
        finally { Engine.EndRoomChange(); }
        await BroadcastAsync();
        return (true,$"已选房间 {room}，请核对弹幕服务连接状态。");
    }

    public async Task<(bool Ok, string Message)> DisconnectAdapterAsync(string? expectedBattleId,
        long? expectedConnectionEpoch, string? roomId)
    {
        var before = _link;
        if (string.IsNullOrEmpty(expectedBattleId) || roomId!=before.Room ||
            expectedConnectionEpoch!=before.Epoch || !ConnectionRequested ||
            Engine.BeginRoomChange(before.Room,expectedBattleId,expectedConnectionEpoch)!=null)
            return (false,"战局或弹幕连接已变化，请刷新后再断开。");
        try
        {
            await ReplaceLinkAsync(before.Room,_providers["dyhub"],false);
        }
        finally { Engine.EndRoomChange(); }
        await BroadcastAsync();
        return (true,Engine.LiveLocked
            ? "已断开并停止重试。本局可重连原房间，另开新局后才能改做演练。"
            : "已断开并停止重试，不会自动重连。");
    }

    // BeginRoomChange owns serialization. No network or cancellation callback
    // is awaited while the engine or the database is locked.
    private async Task<Link> ReplaceLinkAsync(string room, IDanmakuProvider provider, bool requested)
    {
        var old = _link;
        await old.Stop.CancelAsync();
        await provider.StopAsync();
        // A dashboard selection owns the direct connection, including while
        // retrying. Only the explicit standalone launch accepts converters.
        var current = new Link(room,old.Epoch+1,direct:requested);
        Engine.WithinAccounting(() =>
        {
            _link=current;
            Engine.SelectLiveSource("dyhub",current.Epoch,current.Room,requested);
            Engine.UpdateAdapterHealth(new AdapterHealthReport {
                AdapterId="dyhub",ConnectionEpoch=current.Epoch,RoomId=room,
                Message=requested ? "等待弹幕连接" : "弹幕服务已断开"
            },autoPauseOnFault:false);
            if (!requested)
            {
                if (Engine.LiveLocked && !Engine.Settled &&
                    Engine.Phase is BattlePhase.Fighting or BattlePhase.FinalBattle)
                    Engine.PauseMatch("弹幕服务已断开，请重连原房间后继续本局");
                if (!Engine.LiveLocked) Engine.EnsureDataScope(true);
            }
            return true;
        });
        old.Stop.Dispose();
        return current;
    }

    // Reserve under the same lock as the drill/room decision, before the
    // HTTP upgrade or any increment visible to liveServiceConnected.
    public Task<bool> AcceptIngestSocketAsync(Func<Task<WebSocket>> accept, CancellationToken ct,
        string? advertisedRoom=null) => ReadConverterAsync(accept,true,ct,advertisedRoom);

    public Task HandleIngestSocketAsync(WebSocket ws,CancellationToken ct)
        => ReadConverterAsync(()=>Task.FromResult(ws),false,ct,null);

    private async Task<bool> ReadConverterAsync(Func<Task<WebSocket>> accept,bool ownsSocket,CancellationToken ct,string? advertisedRoom)
    {
        var link=_link;
        using var cancel=Engine.WithinAccounting(() =>
        {
            // Current converters advertise their room before opening the upstream.
            // Headerless legacy converters still validate every pulse and event.
            if (ct.IsCancellationRequested || _link!=link || link.Direct ||
                (advertisedRoom != null && advertisedRoom != link.Room) ||
                !Engine.CanAcceptConverter(link.Room,link.Epoch))
                return null;
            var lease=CancellationTokenSource.CreateLinkedTokenSource(link.Stop.Token,ct);
            Interlocked.Increment(ref link.Sockets);
            return lease;
        });
        if (cancel==null) return false;
        WebSocket? socket=null;
        try
        {
            socket=await accept();
            using var stop=cancel.Token.Register(static s=>((WebSocket)s!).Abort(),socket);
            var converter=new DyHubIngestSession(link.Room,link.Epoch);
            await _hub.HandleIngestAdapterAsync(socket,ev=>
                !cancel.IsCancellationRequested && _link==link && converter.TryMap(ev)
                    ? IngestUnifiedEventAsync(ev) : Task.CompletedTask,cancel.Token);
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
        catch (WebSocketException) { }
        finally
        {
            if (Interlocked.Decrement(ref link.Sockets)==0 && _link==link)
                Engine.ReleaseConverterHealth(link.Room,link.Epoch);
            if (ownsSocket) socket?.Dispose();
        }
        return true;
    }
}
