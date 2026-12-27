using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using Fenghuo.Server.Hubs;
using Fenghuo.Shared.Models;
using NUnit.Framework;

namespace Fenghuo.Tests;

// In-memory sockets only. No server, game engine, events, users or database.
[TestFixture]
public sealed class FieldReportTests
{
    private readonly TimeSpan _timeout = TimeSpan.FromSeconds(5);
    private BattleWebSocketHub _hub = null!;
    private BattleSnapshot _state = null!;
    private MemorySocket _admin = null!;
    private Task _watch = null!;
    private CancellationTokenSource _stop = null!;

    [SetUp]
    public void Start()
    {
        _hub = new();
        _state = new() { BattleId = "field-A", RoundNumber = 1 };
        _stop = new(_timeout);
        _admin = new();
        _watch = _hub.HandleAdminClientAsync(_admin, () => _state, _stop.Token);
    }

    [TearDown]
    public async Task Stop()
    {
        _admin.Finish();
        try
        {
            await _watch;
            Assert.That(_hub.AdminClientCount, Is.Zero);
            Assert.That(_hub.BattleClientCount, Is.Zero);
        }
        finally
        {
            _stop.Cancel();
            _stop.Dispose();
            _admin.Dispose();
        }
    }

    private Task Read(MemorySocket game) => _hub.HandleBattleClientAsync(game, () => _state, _stop.Token);
    private static long Now => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    private string Packet(long timestamp) => JsonSerializer.Serialize(new
    {
        kind = "field_report", timestamp,
        payload = new
        {
            battleId = _state.BattleId, roundNumber = _state.RoundNumber,
            nations = new
            {
                Qi = new { alive = 0, attackPercent = 0 },
                Chu = new { alive = 8, attackPercent = 12.25 },
                Yan = new { alive = 17, attackPercent = 9 },
                Zhao = new { alive = 2048, attackPercent = 25 }
            }
        }
    });

    private async Task SendAndClose(string text, WebSocketMessageType type = WebSocketMessageType.Text)
    {
        using var game = new MemorySocket();
        game.Post(text, type: type);
        game.Finish();
        await Read(game);
    }

    [Test]
    public async Task FragmentedReport_OnlyReachesAdmin_PreservesZeroAndClearsOnDisconnect()
    {
        using var game = new MemorySocket();
        var text = Packet(Now);
        game.Post(text[..70], end: false);
        game.Post(text[70..].PadRight(2048 - 70));
        game.Finish();
        await Read(game);
        await _admin.SecondReport.Task.WaitAsync(_timeout);
        Assert.That(game.Reports, Is.Empty);
        var reports = _admin.Reports;
        Assert.That(reports, Has.Length.EqualTo(2));
        Assert.That(JsonElement.DeepEquals(reports[0], JsonSerializer.Deserialize<JsonElement>(text)), Is.True);
        Assert.That(reports[1].GetProperty("payload").ValueKind, Is.EqualTo(JsonValueKind.Null));
    }

    [Test]
    public async Task OccupationEvidence_ReachesOnlyTheCurrentReporterAndDisconnectClearsIt()
    {
        string Message(int[] cells, int stage, int hits, int pending = 2) => JsonSerializer.Serialize(new
        {
            kind = "field_report", timestamp = Now,
            payload = new
            {
                battleId = _state.BattleId, roundNumber = _state.RoundNumber, stage, sequence = 34L,
                nations = new [] { "Qi", "Chu", "Yan", "Zhao" }.ToDictionary(k=>k,
                    _=>new {alive=3, attackPercent=1.2, morale=12,hits,camps=cells,pending})
            }
        });
        var calls = new List<(int, long, int, int, int)>();
        int losses=0;
        _hub.FieldObserved = (_,_,area,sequence,units) =>
            calls.Add((area,sequence,units[NationId.Qi].Hits, units[NationId.Chu].Camps[2],
                units[NationId.Yan].Pending ?? -1));
        _hub.FieldLost=()=>losses++;
        await SendAndClose(Message([1,1],3,7));
        await SendAndClose(Message([1,-1,1],3,7));
        await SendAndClose(Message([2,1,1],3,7));
        await SendAndClose(Message([0,0,2],1,7));
        await SendAndClose(Message([0,0,1],3,-1));
        await SendAndClose(Message([0,0,1],3,7,-1));
        await SendAndClose(Message([0,0,1],3,7,2049));
        await SendAndClose(Packet(Now));
        Assert.That(calls,Is.Empty);
        int previous=losses;
        await SendAndClose(Message([0,1,2],3,7));
        Assert.That(calls,Is.EqualTo(new[]{(3,34L,7,2,2)}));
        Assert.That(losses,Is.EqualTo(previous+1));
    }

    [Test]
    public async Task ImmediateMarshalReceiptsBypassOrdinaryThrottleOncePerNationAndRetainLongCounts()
    {
        var now = Now;
        string Frame(int offset, long qi, long zhao) => JsonSerializer.Serialize(new
        {
            kind = "field_report", timestamp = now + offset,
            payload = new
            {
                battleId = _state.BattleId, roundNumber = _state.RoundNumber, stage = 3, sequence = now + offset,
                nations = new[] { "Qi", "Chu", "Yan", "Zhao" }.ToDictionary(k => k,
                    k => new { alive=3, attackPercent=1.2, morale=12, hits=3, camps=new[] { 0,1,1 }, pending=0,
                        marshalConsumed = k == "Qi" ? qi : k == "Zhao" ? zhao : 0 })
            }
        });
        var calls = new List<(long?,long?)>();
        _hub.FieldObserved = (_,_,_,_,units) => calls.Add((units[NationId.Qi].MarshalConsumed, units[NationId.Zhao].MarshalConsumed));
        using var game = new MemorySocket();
        game.Post(Frame(0, 0, -1));
        game.Post(Frame(1, 0, 0));
        game.Post(Frame(2, 3000000000, 0));
        game.Post(Frame(3, 3000000000, 0)); // repeated acknowledgement
        game.Post(Frame(4, 3000000000, 1));
        game.Post(Frame(5, 3000000001, 1)); // same window, already expedited Qi
        game.Finish();
        await Read(game);
        Assert.That(calls, Is.EqualTo(new[] { (0L,0L), (3000000000L,0L), (3000000000L,1L) }));
        await _admin.WaitForMessages(4);
        Assert.That(_admin.Reports[1].GetProperty("payload").GetProperty("nations").GetProperty("Qi")
            .GetProperty("marshalConsumed").GetInt64(), Is.EqualTo(3000000000L));
    }

    [Test]
    public async Task SortieReceiptsRequireFourCountriesAndExpediteAnArrivalAfterAnArtHit()
    {
        var now = Now;
        string PacketAt(int offset,long? q,long? z,long use=0) => JsonSerializer.Serialize(new
        {
            kind="field_report", timestamp=now+offset,
            payload=new { battleId=_state.BattleId,roundNumber=_state.RoundNumber,stage=1,sequence=now+offset,
                nations=new[]{"Qi","Chu","Yan","Zhao"}.ToDictionary(id=>id,id=>new {
                    alive=1,attackPercent=1,hits=2,camps=new[]{0,0,0},pending=0,
                    marshalConsumed=id=="Qi"?use:0,sortieThrough=id=="Qi"?q:id=="Zhao"?z:0 }) }
        });
        using var game = new MemorySocket();
        var calls=new List<(long?,long?)>();
        _hub.FieldObserved=(_,_,_,_,units)=>calls.Add((units[NationId.Qi].MarshalConsumed,units[NationId.Qi].SortieThrough));
        game.Post(PacketAt(0,2,null)); // partial capability
        game.Post(PacketAt(1,-1,0));
        game.Post(PacketAt(2,0,0));
        game.Post(PacketAt(3,0,0,1));
        game.Post(PacketAt(4,4000000000,0,1));
        game.Finish();
        await Read(game);
        Assert.That(calls,Is.EqualTo(new[]{(0L,0L),(1L,0L),(1L,4000000000L)}));
    }

    [Test]
    public async Task CommandReceiptsRequireFourValidCountriesAndCanFollowTheOtherTwoReceiptsImmediately()
    {
        long now=Now;
        string Frame(int dt,long? q,long? z,long art=0,long unit=0) => JsonSerializer.Serialize(new
        {
            kind="field_report",timestamp=now+dt,
            payload=new {battleId=_state.BattleId,roundNumber=_state.RoundNumber,stage=2,sequence=now+dt,
                nations=new[]{"Qi","Chu","Yan","Zhao"}.ToDictionary(id=>id,id=>new {
                    alive=2048,attackPercent=25f,morale=100f,hits=100000000,camps=new[]{2048,0,0},pending=2048,
                    marshalConsumed=id=="Qi"?art:0,sortieThrough=id=="Qi"?unit:0,
                    commandThrough=id=="Qi"?q:id=="Zhao"?z:0 }) }
        });
        using var game = new MemorySocket();
        var seen = new List<long?>();
        _hub.FieldObserved=(_,_,_,_,units)=>seen.Add(units[NationId.Qi].CommandThrough);
        game.Post(Frame(0,2,null));
        game.Post(Frame(1,-1,0));
        game.Post(Frame(2,0,0));
        game.Post(Frame(3,0,0,1));
        game.Post(Frame(4,0,0,1,4000000000));
        game.Post(Frame(5,5000000000,0,1,4000000000));
        game.Post(Frame(6,5000000001,0,1,4000000000));
        game.Finish();
        await Read(game);
        Assert.That(seen,Is.EqualTo(new long?[]{0,0,0,5000000000}));
    }

    [Test]
    public async Task SameSampleMoraleAndAttack_AreRelayedTogether_WithoutChangingServerOrDrums()
    {
        _state.Nations.Add(new NationState { Id = NationId.Qi, Morale = 10, WarDrumEnergy = 37 });
        var text = JsonSerializer.Serialize(new
        {
            kind = "field_report", timestamp = Now,
            payload = new
            {
                battleId = _state.BattleId, roundNumber = _state.RoundNumber,
                nations = new
                {
                    Qi = new { alive = 10, attackPercent = 1.2, morale = 12 },
                    Chu = new { alive = 0, attackPercent = 0, morale = 0 },
                    Yan = new { alive = 8, attackPercent = 25, morale = 100 },
                    Zhao = new { alive = 7, attackPercent = 4.75, morale = 47.5 }
                }
            }
        });
        await SendAndClose(text);
        await _admin.SecondReport.Task.WaitAsync(_timeout);
        Assert.That(JsonElement.DeepEquals(_admin.Reports[0], JsonSerializer.Deserialize<JsonElement>(text)), Is.True);
        Assert.That(_state.Nations[0].Morale, Is.EqualTo(10));
        Assert.That(_state.Nations[0].WarDrumEnergy, Is.EqualTo(37));
    }

    [Test]
    public async Task InvalidOrOutOfScopeReports_AreDroppedBeforeBroadcast()
    {
        var text = Packet(Now);
        string[] invalid =
        [
            "", "{}", "null", "{", text.Replace("field_report", "unknown"),
            text.Replace("field-A", "field-B"), text.Replace("\"roundNumber\":1", "\"roundNumber\":0"),
            text.Replace("\"Yan\"", "\"Unknown\""), text.Replace("\"Yan\"", "\"Qi\""),
            text.Replace("\"alive\":0,", ""), text.Replace("\"alive\":0,", "\"alive\":0,\"alive\":0,"),
            text.Replace("\"alive\":0", "\"alive\":-1"), text.Replace("\"alive\":2048", "\"alive\":2049"),
            text.Replace("12.25", "1.2,\"morale\":-1"), text.Replace("12.25", "1.2,\"morale\":101"),
            text.Replace("12.25", "1.2,\"morale\":1e300"), text.Replace("12.25", "1.2,\"warDrumEnergy\":42"),
            text.Replace("12.25", "1e300"), text.Replace("12.25", "25.1"), text.Replace("12.25", "-1"),
            text.Replace("\"alive\":0", "\"alive\":0,\"extra\":1"), text.Replace("{\"kind\"", "{\"extra\":1,\"kind\""),
            text.Replace("{\"alive\":0,\"attackPercent\":0}", "null"), Packet(Now - 60_000), Packet(Now + 60_000)
        ];
        foreach (var bad in invalid)
        {
            Assert.That(bad, Is.Not.EqualTo(text));
            // Use a fresh connection for each input to avoid false positives from rate limiting.
            await SendAndClose(bad);
            Assert.That(_admin.Reports, Is.Empty, bad);
        }
        await SendAndClose(Packet(Now), WebSocketMessageType.Binary);
        using var oversized = new MemorySocket();
        oversized.Post(Packet(Now).PadRight(2048), end: false);
        oversized.Post(" ");
        oversized.Finish();
        await Read(oversized);
        _admin.Finish();
        await _watch; // Flush all accepted writes before asserting none were forwarded.
        Assert.That(_admin.Reports, Is.Empty);
    }

    [Test]
    public async Task SecondClient_CannotOverwriteOrClearLiveSource_ButCanTakeOverAfterClose()
    {
        using var first = new MemorySocket();
        first.Post(Packet(Now - 100));
        var active = Read(first);
        await _admin.FirstReport.Task.WaitAsync(_timeout);
        await SendAndClose(Packet(Now));
        Assert.That(_admin.Reports, Has.Length.EqualTo(1));
        first.Finish();
        await active;
        await SendAndClose(Packet(Now));
        await _admin.WaitForMessages(5);
        Assert.That(_admin.Reports.Select(p => p.GetProperty("payload").ValueKind),
            Is.EqualTo(new[] { JsonValueKind.Object, JsonValueKind.Null, JsonValueKind.Object, JsonValueKind.Null }));
    }

    [Test]
    public async Task NextRound_RetainsActiveSource_ButRejectsOutdatedPackets()
    {
        using var first = new MemorySocket();
        first.Post(Packet(Now - 100));
        var active = Read(first);
        await _admin.FirstReport.Task.WaitAsync(_timeout);
        var stale = Packet(Now);
        _state = new() { BattleId = _state.BattleId, RoundNumber = 2 };
        await _hub.BroadcastSnapshotAsync(_state);
        await SendAndClose(Packet(Now));
        Assert.That(_admin.Reports, Has.Length.EqualTo(1), "The other window must not take over every round.");
        first.Finish();
        await active;
        await _admin.SecondReport.Task.WaitAsync(_timeout);
        Assert.That(_admin.Reports[1].GetProperty("payload").ValueKind, Is.EqualTo(JsonValueKind.Null));
        await SendAndClose(stale);
        Assert.That(_admin.Reports, Has.Length.EqualTo(2), "An earlier round must stay invalid after disconnect.");
        await SendAndClose(Packet(Now));
        await _admin.WaitForMessages(6);
        Assert.That(_admin.Reports[2].GetProperty("payload").GetProperty("roundNumber").GetInt32(), Is.EqualTo(2));
    }

    [Test]
    public async Task ChangingBattle_RejectsPriorReport_AndLateCloseCannotClearNewSource()
    {
        const string battleId = "field-B";
        const int round = 1;
        using var first = new MemorySocket();
        first.Post(Packet(Now - 100));
        var oldLoop = Read(first);
        await _admin.FirstReport.Task.WaitAsync(_timeout);
        var stale = Packet(Now);
        _state = new() { BattleId = battleId, RoundNumber = round };
        await _hub.BroadcastSnapshotAsync(_state);
        await SendAndClose(stale);
        Assert.That(_admin.Reports, Has.Length.EqualTo(1));
        using var current = new MemorySocket();
        current.Post(Packet(Now));
        var newLoop = Read(current);
        await _admin.SecondReport.Task.WaitAsync(_timeout);
        first.Finish();
        await oldLoop;
        Assert.That(_admin.Reports, Has.Length.EqualTo(2));
        var payload = _admin.Reports[1].GetProperty("payload");
        Assert.That(payload.GetProperty("battleId").GetString(), Is.EqualTo(battleId));
        Assert.That(payload.GetProperty("roundNumber").GetInt32(), Is.EqualTo(round));
        current.Finish();
        await newLoop;
        await _admin.WaitForMessages(5);
        Assert.That(_admin.Reports, Has.Length.EqualTo(3));
    }

    [Test]
    public async Task ParallelSnapshots_AndReport_ShareOneWriterPerSocket()
    {
        using var game = new MemorySocket();
        _admin.HoldReport = new(TaskCreationOptions.RunContinuationsAsynchronously);
        game.Post(Packet(Now));
        var active = Read(game);
        await _admin.FirstReport.Task.WaitAsync(_timeout);
        var writes = Enumerable.Range(0, 16).Select(_ => _hub.BroadcastSnapshotAsync(_state)).ToArray();
        _admin.HoldReport.SetResult();
        await Task.WhenAll(writes);
        game.Finish();
        await active;
        await _admin.SecondReport.Task.WaitAsync(_timeout);
        Assert.That(game.OverlappingWrites || _admin.OverlappingWrites, Is.False);
        Assert.That(game.Messages, Has.Count.EqualTo(17));
        Assert.That(_admin.Messages, Has.Count.EqualTo(19)); // Initial snapshot, report, 16 snapshots, clear.
    }

    [Test]
    public async Task UnresponsiveAdmin_CannotDelaySnapshotOrDisconnect_AndTimesOutLocally()
    {
        // This transport never completes SendAsync, even when the token is cancelled.
        using var slow = new MemorySocket
        {
            HoldReport = new(TaskCreationOptions.RunContinuationsAsynchronously),
            IgnoreCancellation = true
        };
        var stalled = _hub.HandleAdminClientAsync(slow, () => _state, _stop.Token);
        using var game = new MemorySocket();
        game.Post(Packet(Now));
        var active = Read(game);
        try
        {
            await slow.FirstReport.Task.WaitAsync(_timeout);
            await _hub.BroadcastSnapshotAsync(_state);
            game.Finish();
            await active.WaitAsync(_timeout);
            await _admin.SecondReport.Task.WaitAsync(_timeout);
            Assert.That(slow.Aborted, Is.False, "Healthy peers must progress before the slow send times out.");
            Assert.That(_admin.Messages.Select(m => m.GetProperty("kind").GetString()),
                Is.EqualTo(new[] { "snapshot", "field_report", "snapshot", "field_report" }));
            Assert.That(_admin.Reports.Last().GetProperty("payload").ValueKind, Is.EqualTo(JsonValueKind.Null));
            await stalled.WaitAsync(TimeSpan.FromSeconds(3));
            Assert.That(slow.Aborted, Is.True);
            Assert.That(_hub.AdminClientCount, Is.EqualTo(1));
            Assert.That(_admin.Aborted, Is.False);
        }
        finally { slow.HoldReport.TrySetResult(); }
    }

    [Test]
    public async Task Cancellation_AbortsThePendingWrite_WithoutClosingOtherClients()
    {
        using var request = new CancellationTokenSource();
        using var slow = new MemorySocket { HoldReport = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        var listener = _hub.HandleAdminClientAsync(slow, () => _state, request.Token);
        await SendAndClose(Packet(Now));
        await slow.FirstReport.Task.WaitAsync(_timeout);
        request.Cancel();
        await listener.WaitAsync(_timeout);
        await _admin.SecondReport.Task.WaitAsync(_timeout);
        Assert.That(slow.Aborted, Is.True);
        Assert.That(_hub.AdminClientCount, Is.EqualTo(1));
        Assert.That(_admin.Aborted, Is.False);
    }

    [Test]
    public async Task FullBacklog_DetachesOnlyTheSlowReader()
    {
        using var slow = new MemorySocket { HoldReport = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        var stalled = _hub.HandleAdminClientAsync(slow, () => _state, _stop.Token);
        using var game = new MemorySocket();
        game.Post(Packet(Now));
        var active = Read(game);
        await slow.FirstReport.Task.WaitAsync(_timeout);
        for (var i = 0; i < 80; i++)
        {
            await _hub.BroadcastSnapshotAsync(_state);
            await game.WaitForMessages(2 + i);
            await _admin.WaitForMessages(3 + i);
        }
        Assert.That(_hub.AdminClientCount, Is.EqualTo(1));
        slow.HoldReport.SetResult();
        await stalled.WaitAsync(_timeout);
        game.Finish();
        await active;
        await _admin.SecondReport.Task.WaitAsync(_timeout);
        Assert.That(slow.Aborted, Is.True);
        Assert.That(slow.Messages, Has.Count.EqualTo(2));
        Assert.That(_admin.Messages, Has.Count.EqualTo(83));
        Assert.That(game.Messages, Has.Count.EqualTo(81));
    }

    private sealed class MemorySocket : WebSocket
    {
        private readonly Channel<(string Body, bool End, WebSocketMessageType Type)> _input =
            Channel.CreateUnbounded<(string, bool, WebSocketMessageType)>();
        private int _writers;
        private readonly SemaphoreSlim _written = new(0);
        public async Task WaitForMessages(int count)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            while (Messages.Count < count) await _written.WaitAsync(timeout.Token);
        }

        public bool Aborted { get; private set; }
        public bool IgnoreCancellation { get; init; }
        public bool OverlappingWrites { get; private set; }
        public ConcurrentQueue<JsonElement> Messages { get; } = new();
        public JsonElement[] Reports => Messages.Where(IsReport).ToArray();
        private static bool IsReport(JsonElement message) => message.GetProperty("kind").GetString() == "field_report";
        public TaskCompletionSource FirstReport { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource SecondReport { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource? HoldReport { get; set; }

        public void Post(string text, bool end = true, WebSocketMessageType type = WebSocketMessageType.Text) =>
            _input.Writer.TryWrite((text, end, type));
        public void Finish() => _input.Writer.TryComplete();

        public override async Task<WebSocketReceiveResult> ReceiveAsync(ArraySegment<byte> buffer, CancellationToken ct)
        {
            if (!await _input.Reader.WaitToReadAsync(ct)) return new(0, WebSocketMessageType.Close, true);
            var (body, end, type) = await _input.Reader.ReadAsync(ct);
            return new(Encoding.UTF8.GetBytes(body, buffer.AsSpan()), type, end);
        }

        public override async Task SendAsync(ArraySegment<byte> bytes, WebSocketMessageType type, bool end, CancellationToken ct)
        {
            if (Interlocked.Increment(ref _writers) > 1) OverlappingWrites = true;
            try
            {
                var message = JsonSerializer.Deserialize<JsonElement>(bytes.AsSpan());
                Messages.Enqueue(message);
                _written.Release();
                if (!IsReport(message)) return;
                if (!FirstReport.TrySetResult()) SecondReport.TrySetResult();
                if (HoldReport != null)
                {
                    if (IgnoreCancellation) await HoldReport.Task;
                    else await HoldReport.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
                }
            }
            finally { Interlocked.Decrement(ref _writers); }
        }

        public override WebSocketCloseStatus? CloseStatus => null;
        public override string? CloseStatusDescription => null;
        public override string? SubProtocol => null;
        public override WebSocketState State => Aborted ? WebSocketState.Aborted : WebSocketState.Open;
        public override void Dispose() => Finish();
        public override void Abort() { Aborted = true; Finish(); }
        public override Task CloseAsync(WebSocketCloseStatus status, string? description, CancellationToken ct) => Task.CompletedTask;
        public override Task CloseOutputAsync(WebSocketCloseStatus status, string? description, CancellationToken ct) => Task.CompletedTask;
    }
}
