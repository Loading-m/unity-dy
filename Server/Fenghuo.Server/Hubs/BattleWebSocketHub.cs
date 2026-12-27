using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Channels;
using Fenghuo.Shared.Models;
using Fenghuo.Shared.Protocol;

namespace Fenghuo.Server.Hubs;

public sealed class BattleWebSocketHub
{
    // Each socket drains its own ordered queue. A tab that stops reading must
    // never hold up the simulation tick or another tab's army counts.
    private sealed class Peer(WebSocket socket)
    {
        public WebSocket Socket { get; } = socket;
        private readonly Channel<byte[]> _output = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(64)
        {
            SingleReader = true,
            AllowSynchronousContinuations = false
        });
        private volatile bool _overloaded;

        public bool Post(byte[] frame)
        {
            if (_output.Writer.TryWrite(frame)) return true;
            // Reconnect for a fresh snapshot instead of dropping events or
            // accumulating an unbounded history behind a stalled send.
            _overloaded = true;
            Complete();
            return false;
        }

        public void Complete() => _output.Writer.TryComplete();

        public async Task WriteAsync(CancellationTokenSource lifetime)
        {
            var ct = lifetime.Token;
            try
            {
                await foreach (var bytes in _output.Reader.ReadAllAsync(ct).ConfigureAwait(false))
                {
                    ct.ThrowIfCancellationRequested();
                    if (Socket.State != WebSocketState.Open) return;
                    if (_overloaded) break;
                    // Bound the await as well as the transport. Abort tears down
                    // the pending receive even if SendAsync ignores its token.
                    lifetime.CancelAfter(1000);
                    await Socket.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, ct)
                        .WaitAsync(ct).ConfigureAwait(false);
                    lifetime.CancelAfter(Timeout.Infinite);
                }
                if (!_overloaded) return;
            }
            catch (Exception e) when (e is OperationCanceledException or WebSocketException or
                                      IOException or InvalidOperationException) { }
            Complete();
            lifetime.Cancel();
            Socket.Abort();
        }
    }

    private readonly ConcurrentDictionary<string, Peer> _battleClients = new();
    private readonly ConcurrentDictionary<string, Peer> _adminClients = new();
    private readonly JsonSerializerOptions _jsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public int BattleClientCount => _battleClients.Count;
    public int AdminClientCount => _adminClients.Count;

    public Task HandleBattleClientAsync(WebSocket ws, Func<object> initialSnapshotFactory, CancellationToken ct)
        => HandleClientAsync(ws, initialSnapshotFactory, true, ct);

    public Task HandleAdminClientAsync(WebSocket ws, Func<object> initialSnapshotFactory, CancellationToken ct)
        => HandleClientAsync(ws, initialSnapshotFactory, false, ct);

    private async Task HandleClientAsync(WebSocket ws, Func<object> initialSnapshotFactory, bool battle, CancellationToken ct)
    {
        var peers = battle ? _battleClients : _adminClients;
        var id = Guid.NewGuid().ToString("N");
        var state = initialSnapshotFactory();
        TrackField(state, initializeOnly: true);
        var peer = new Peer(ws);
        peer.Post(JsonSerializer.SerializeToUtf8Bytes(
            new WsEnvelope<object> { Kind = "snapshot", Payload = state }, _jsonOpts));
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(ct);
        peers[id] = peer;
        var writer = peer.WriteAsync(lifetime);
        try
        {
            if (battle) await ReadFieldAsync(peer, lifetime.Token);
            else await DrainUntilCloseAsync(ws, lifetime.Token);
        }
        catch (Exception e) when (lifetime.IsCancellationRequested &&
                                  e is OperationCanceledException or WebSocketException or ObjectDisposedException) { }
        finally
        {
            peers.TryRemove(id, out _);
            peer.Complete();
            if (battle && ReleaseReporter(peer))
            {
                FieldLost?.Invoke();
                var clear = new WsEnvelope<object> { Kind = "field_report", Payload = null };
                BroadcastBytes(_adminClients, JsonSerializer.SerializeToUtf8Bytes(clear, _jsonOpts));
            }
            await writer;
        }
    }

    // Only the selected live game may submit measurements. It never supplies
    // damage amounts, winning nations, positions, or a capture command.
    public Action<string,int,int,long,IReadOnlyDictionary<NationId,FieldStrength>>? FieldObserved { get; set; }
    public Action? FieldLost { get; set; }
    private sealed record FieldPacket(string Kind, long Timestamp, FieldData Payload);
    private sealed record FieldData(string BattleId, int RoundNumber, Dictionary<string, FieldStat> Nations,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Stage = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? Sequence = null);
    // Older game clients did not sample morale. Omit it on relay for those clients.
    private sealed record FieldStat(int Alive, float AttackPercent,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] float? Morale = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Hits = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int[]? Camps = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Pending = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? MarshalConsumed = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? SortieThrough = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? CommandThrough = null);
    private static readonly JsonSerializerOptions FieldJson = new(JsonSerializerDefaults.General)
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        MaxDepth = 5,
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true
    };
    private static readonly string[] NationIds = ["Qi", "Chu", "Yan", "Zhao"];
    private readonly object _fieldLock = new();
    private string? _battle;
    private bool _settled;
    private int _round;
    private Peer? _reporter;
    private long _lastReport;
    private const int MaxAgeMs = 2500;

    private void TrackField(object state, bool initializeOnly = false)
    {
        if (state is not BattleSnapshot snapshot) return;
        lock (_fieldLock)
        {
            if (initializeOnly && _battle != null) return;
            _settled = snapshot.Settled;
            // Settlement advances the round inside one match. Keep the same Unity
            // source and expiry window, but reject packets from the previous round.
            if (_battle == snapshot.BattleId)
            {
                _round = snapshot.RoundNumber;
                return;
            }
            _battle = snapshot.BattleId;
            _round = snapshot.RoundNumber;
            _lastReport = 0;
            _reporter = null;
        }
    }

    private bool ReleaseReporter(Peer peer)
    {
        lock (_fieldLock)
        {
            if (_reporter != peer) return false;
            _reporter = null;
            _lastReport = 0;
            return true;
        }
    }

    private bool IsCurrent(Peer peer, FieldPacket packet)
    {
        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var data = packet.Payload;
        if (packet.Kind != "field_report" || packet.Timestamp < now - MaxAgeMs || packet.Timestamp > now + 500
            || string.IsNullOrWhiteSpace(data.BattleId) || data.Nations.Count != 4) return false;
        foreach (var id in NationIds)
            if (!data.Nations.TryGetValue(id, out var n) || n is null || n.Alive is < 0 or > 2048
                || n.Pending is < 0 or > 2048 || n.MarshalConsumed is < 0 || n.SortieThrough is < 0 || n.CommandThrough is < 0
                || !float.IsFinite(n.AttackPercent) || n.AttackPercent is < 0 or > 25
                || n.Morale is float morale && (!float.IsFinite(morale) || morale is < 0 or > 100)) return false;
        int receiptCount = data.Nations.Values.Count(x => x.SortieThrough.HasValue);
        int commands = data.Nations.Values.Count(x => x.CommandThrough.HasValue);
        if (receiptCount is not (0 or 4) || commands is not (0 or 4)) return false;
        if (data.Stage != null || data.Sequence != null || receiptCount != 0 || commands != 0 ||
            data.Nations.Values.Any(x => x.Camps != null || x.Hits != null || x.MarshalConsumed != null))
        {
            if (data.Stage is not (>= 1 and <= 4) || data.Sequence is null or < 0) return false;
            foreach (var n in data.Nations.Values)
            {
                if (n.Camps is not { Length: 3 } cells || n.Hits is null or < 0 or > 100000000 ||
                    cells.Any(x => x < 0 || x > n.Alive) || cells.Sum() > n.Alive ||
                    (data.Stage != 3 && (cells[1] != 0 || cells[2] != 0))) return false;
            }
        }
        lock (_fieldLock)
        {
            if (_battle != data.BattleId || _round != data.RoundNumber || packet.Timestamp <= _lastReport) return false;
            // An accidentally open editor and the standalone player must not interleave counts.
            if (_reporter != null && _reporter != peer && now - _lastReport < MaxAgeMs) return false;
            _reporter = peer;
            _lastReport = packet.Timestamp;
            return true;
        }
    }

    private async Task ReadFieldAsync(Peer peer, CancellationToken ct)
    {
        var ws = peer.Socket;
        var frame = new byte[2048];
        long throttle = 0;
        string? receiptBattle = null;
        var lastReceipts = new long[4];
        var lastSorties = new long[4];
        var lastCommands = new long[4];
        int expedited = 0;
        while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
        {
            int length = 0;
            ValueWebSocketReceiveResult part;
            do
            {
                if (length == frame.Length) return;
                part = await ws.ReceiveAsync(frame.AsMemory(length), ct);
                if (part.MessageType != WebSocketMessageType.Text) return;
                length += part.Count;
            } while (!part.EndOfMessage);

            var tick = Environment.TickCount64;
            FieldPacket? packet;
            try { packet = JsonSerializer.Deserialize<FieldPacket>(frame.AsSpan(0, length), FieldJson); }
            catch (JsonException) { continue; }
            if (packet?.Payload?.Nations is not { Count: 4 } sample) continue;
            var data = packet.Payload;
            // A hit or arrival can follow a periodic frame. Let each nation
            // expedite one rising receipt per type per window without opening an
            // unbounded bypass or delaying the next ordinary heartbeat.
            bool throttled = tick < throttle && receiptBattle == data.BattleId;
            int rising = 0;
            if (throttled)
            {
                for (int i = 0; i < NationIds.Length; i++)
                {
                    if (!sample.TryGetValue(NationIds[i], out var n) || n == null) continue;
                    if (n.MarshalConsumed > lastReceipts[i]) rising |= 1 << i;
                    if (n.SortieThrough > lastSorties[i]) rising |= 1 << (i+4);
                    if (n.CommandThrough > lastCommands[i]) rising |= 1 << (i+8);
                }
                if ((rising & ~expedited) == 0) continue;
            }
            if (!IsCurrent(peer, packet)) continue;
            if (throttled) expedited |= rising;
            else
            {
                throttle = tick + 334;
                expedited = 0;
                receiptBattle = data.BattleId;
            }
            for (int i = 0; i < NationIds.Length; i++)
            {
                lastReceipts[i] = sample[NationIds[i]].MarshalConsumed ?? 0;
                lastSorties[i] = sample[NationIds[i]].SortieThrough ?? 0;
                lastCommands[i] = sample[NationIds[i]].CommandThrough ?? 0;
            }
            if (FieldObserved != null && data.Stage is int stage && data.Sequence is long sequence)
            {
                var evidence = new Dictionary<NationId,FieldStrength>(4);
                foreach (var id in NationIds)
                {
                    var n = data.Nations[id];
                    evidence[Enum.Parse<NationId>(id)] = new FieldStrength(n.Alive,n.Hits!.Value,n.Camps!,n.Pending,
                        n.MarshalConsumed,n.SortieThrough,n.CommandThrough);
                }
                FieldObserved(data.BattleId,data.RoundNumber,stage,sequence,evidence);
            }
            if (!_adminClients.IsEmpty)
                BroadcastBytes(_adminClients, JsonSerializer.SerializeToUtf8Bytes(packet, FieldJson));
        }
    }

    public async Task HandleIngestAdapterAsync(
        WebSocket ws,
        Func<UnifiedEvent, Task> onEventAsync,
        CancellationToken ct)
    {
        var buffer = new byte[64 * 1024];
        using var ms = new MemoryStream();
        while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
        {
            ms.SetLength(0);
            WebSocketReceiveResult result;
            do
            {
                result = await ws.ReceiveAsync(buffer, ct);
                if (result.MessageType == WebSocketMessageType.Close) return;
                ms.Write(buffer, 0, result.Count);
            } while (!result.EndOfMessage);

            var text = Encoding.UTF8.GetString(ms.ToArray());
            try
            {
                var ev = JsonSerializer.Deserialize<UnifiedEvent>(text, _jsonOpts);
                if (ev is not null)
                {
                    await onEventAsync(ev);
                }
            }
            catch
            {
                // Ignore malformed frame, keep connection alive
            }
        }
    }

    public Task BroadcastSnapshotAsync(object snapshot)
    {
        TrackField(snapshot);
        var envelope = new WsEnvelope<object> { Kind = "snapshot", Payload = snapshot };
        var bytes = JsonSerializer.SerializeToUtf8Bytes(envelope, _jsonOpts);
        BroadcastBytes(_battleClients, bytes);
        BroadcastBytes(_adminClients, bytes);
        return Task.CompletedTask;
    }

    // Public desk decisions go out once, after the authoritative snapshot.
    // Late joiners only get the current state. Do not replay stale decisions.
    private long _noticeSequence = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 1000;
    public void BroadcastNotice(string battleId, string summary)
    {
        if (string.IsNullOrWhiteSpace(summary) || string.IsNullOrEmpty(battleId)) return;
        lock (_fieldLock)
        {
            if (battleId != _battle || _settled) return;
            var notice = new { kind = "control_notice", timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                notice = new { battleId, sequence = ++_noticeSequence, summary } };
            BroadcastBytes(_battleClients, JsonSerializer.SerializeToUtf8Bytes(notice, _jsonOpts));
        }
    }

    public Task BroadcastEventLogAsync(object logEntry)
    {
        var envelope = new WsEnvelope<object> { Kind = "event_log", Payload = logEntry };
        BroadcastBytes(_adminClients, JsonSerializer.SerializeToUtf8Bytes(envelope, _jsonOpts));
        return Task.CompletedTask;
    }

    private static void BroadcastBytes(ConcurrentDictionary<string, Peer> clients, byte[] bytes)
    {
        foreach (var (id, peer) in clients)
            if (!peer.Post(bytes)) clients.TryRemove(id, out _);
    }

    private static async Task DrainUntilCloseAsync(WebSocket ws, CancellationToken ct)
    {
        var buf = new byte[4096];
        while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
        {
            var res = await ws.ReceiveAsync(buf, ct);
            if (res.MessageType == WebSocketMessageType.Close) break;
        }
    }
}
