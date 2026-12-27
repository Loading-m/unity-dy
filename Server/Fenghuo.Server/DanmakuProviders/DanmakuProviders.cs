using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Fenghuo.Shared.Protocol;

namespace Fenghuo.Server.DanmakuProviders;

public interface IDanmakuProvider : IAsyncDisposable
{
    string AdapterId { get; }
    string DisplayName { get; }
    string Description { get; }
    AdapterHealthReport Health { get; }
    Task StartAsync(string roomId, long connectionEpoch, Func<UnifiedEvent, Task> emitAsync, CancellationToken ct);
    Task StopAsync();
}

/// <summary>
/// DyHub (Chrome + CDP) primary provider: connects to DyHub WebSocket or receives via /ws/ingest.
/// Translates DyHub chat/gift/like/member/room_status payloads into UnifiedEvent v1.0.
/// </summary>
public sealed class DyHubProvider : IDanmakuProvider
{
    public string AdapterId => "dyhub";
    public string DisplayName => "弹幕服务";
    public string Description => "接收抖音直播互动，各通道按本次连接实际收到的事件确认";
    public AdapterHealthReport Health { get; private set; } = new()
    {
        AdapterId = "dyhub",
        Connected = false,
        Message = "弹幕服务待连接"
    };

    private CancellationTokenSource? _cts;
    private Task? _loopTask;
    private bool? _login;
    private bool _giftsEnabled = true;
    // Transport edges are not audience messages. Intentional cancellation
    // while the desk switches rooms must never pause the new connection.
    internal Action<AdapterHealthReport>? ConnectionChanged { get; init; }
    public string EndpointUrl { get; set; } = Environment.GetEnvironmentVariable("DYHUB_WS_URL") ?? "ws://127.0.0.1:18080/ws";

    public static bool IsLocalEndpoint(string? endpoint, string roomId) =>
        Uri.TryCreate(endpoint,UriKind.Absolute,out var uri) && uri.Scheme=="ws" && uri.IsLoopback &&
        uri.Host is "127.0.0.1" or "[::1]" or "localhost" && uri.Port>0 &&
        string.IsNullOrEmpty(uri.UserInfo) && string.IsNullOrEmpty(uri.Fragment) &&
        (string.IsNullOrEmpty(uri.Query) || uri.Query=="?roomId="+roomId);

    public Task StartAsync(string roomId, long connectionEpoch, Func<UnifiedEvent, Task> emitAsync, CancellationToken ct)
    {
        if (!DyHubIngestSession.IsRoom(roomId) || !IsLocalEndpoint(EndpointUrl,roomId))
            throw new ArgumentException("请先核对本机弹幕服务地址和房间号。");
        _cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        Health = new AdapterHealthReport
        {
            AdapterId = AdapterId,
            RoomId = roomId,
            ConnectionEpoch = connectionEpoch,
            Connected = false,
            Message = "正在连接本机弹幕服务"
        };
        _loopTask = Task.Run(() => RunWsLoopAsync(roomId, connectionEpoch, emitAsync, _cts.Token), _cts.Token);
        return Task.CompletedTask;
    }

    private async Task RunWsLoopAsync(string roomId, long epoch, Func<UnifiedEvent, Task> emitAsync, CancellationToken ct)
    {
        var buf = new byte[64 * 1024];
        while (!ct.IsCancellationRequested)
        {
            var reason = "弹幕服务已断开，等待重连";
            try
            {
                using var ws = new ClientWebSocket();
                ws.Options.Proxy = null;
                ws.Options.SetRequestHeader("X-Fenghuo-Room-Status", "1");
                await ws.ConnectAsync(new Uri(EndpointUrl), ct);
                ResetEvidence();
                Health.EventsReceived = 0;
                Health.Connected = true;
                Describe("等待直播互动");
                ConnectionChanged?.Invoke(Health);

                using var ms = new MemoryStream();
                while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
                {
                    ms.SetLength(0);
                    WebSocketReceiveResult res;
                    do
                    {
                        res = await ws.ReceiveAsync(buf, ct);
                        if (res.MessageType == WebSocketMessageType.Close) break;
                        ms.Write(buf, 0, res.Count);
                    } while (!res.EndOfMessage);

                    if (res.MessageType == WebSocketMessageType.Close) break;
                    if (ms.Length == 0) continue;
                    var raw = Encoding.UTF8.GetString(ms.ToArray());
                    var unified = ReadInteraction(raw, roomId, epoch);
                    if (unified is null) continue;
                    Health.LastFrameAtMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                    Health.EventsReceived++;
                    if (unified.Type == "comment") Health.CommentChannelOk = true;
                    if (unified.Type == "like") Health.LikeChannelOk = true;
                    if (unified.Type == "gift" && _giftsEnabled) Health.GiftChannelOk = true;
                    Describe("收到直播互动");
                    await emitAsync(unified);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception)
            {
                reason = "弹幕服务等待重连，请核对本机采集端";
            }
            finally
            {
                bool dropped = Health.Connected && !ct.IsCancellationRequested;
                Disconnected(ct.IsCancellationRequested ? "已停止" : reason);
                if (dropped) ConnectionChanged?.Invoke(Health);
            }
            try { await Task.Delay(3000, ct); }
            catch (OperationCanceledException) { break; }
        }
    }

    // BattleRuntimeService also holds this report in its snapshots. Reset it in place.
    private void ResetEvidence()
    {
        _login = null;
        _giftsEnabled = true;
        Health.LoggedIn = Health.CommentChannelOk = Health.LikeChannelOk = Health.GiftChannelOk = false;
        Health.LastFrameAtMs = 0;
    }

    private void Disconnected(string reason)
    {
        ResetEvidence();
        Health.Connected = false;
        Health.Message = reason;
    }

    private void Describe(string phase)
    {
        var login = _login switch { true => "上游已确认登录", false => "上游未登录", null => "登录未确认" };
        var gift = !_giftsEnabled ? "礼物已关闭" : Health.GiftChannelOk ? "已收到礼物" : "礼物待验证";
        Health.Message = $"采集器已连接 · {phase} · {login} · {gift}";
    }

    private void RoomStatus(JsonElement data)
    {
        if (data.ValueKind != JsonValueKind.Object) return;
        var status = data.TryGetProperty("status", out var s) ? s.ToString() : "";
        var phase = data.TryGetProperty("phase", out var p) ? p.ToString() : "";
        if (status is "connecting" or "closed" or "stopped" or "error" ||
            phase is "waiting-socket" or "waiting-push" or "quiet")
            ResetEvidence();
        else if (data.TryGetProperty("loggedIn", out var login) &&
                 login.ValueKind is JsonValueKind.True or JsonValueKind.False)
        {
            _login = login.GetBoolean();
            Health.LoggedIn = _login.Value;
            if (!Health.LoggedIn) Health.GiftChannelOk = false;
        }
        if (data.TryGetProperty("giftsEnabled", out var enabled) &&
            enabled.ValueKind is JsonValueKind.True or JsonValueKind.False)
            _giftsEnabled = enabled.GetBoolean();
        if (!_giftsEnabled || (data.TryGetProperty("giftChannelOk", out var ok) && ok.ValueKind == JsonValueKind.False))
            Health.GiftChannelOk = false;
        Describe(phase switch
        {
            "waiting-socket" => "等待直播间连接",
            "waiting-push" => "等待直播推送",
            "quiet" => "直播推送中断",
            "receiving" when Health.LastFrameAtMs == 0 => "收到推送，等待互动",
            _ => status switch
            {
                "closed" or "stopped" => "直播间已停止",
                "error" => "直播间异常",
                "connecting" => "直播间连接中",
                _ => Health.LastFrameAtMs > 0 ? "收到直播互动" : "等待直播互动"
            }
        });
    }

    private UnifiedEvent? ReadInteraction(string raw, string roomId, long epoch)
    {
        try
        {
            using var doc = JsonDocument.Parse(raw);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("type", out var type)) return null;
            if (type.ValueKind != JsonValueKind.String) return null;
            if (type.GetString() is "roomStatus" or "room_status")
            {
                // Status is evidence too. Unknown rooms must never change
                // the login/channel indicators of the selected connection.
                if (!DyHubIngestSession.IsRoom(roomId) || ReadId(root,"roomId") != roomId ||
                    root.TryGetProperty("platform", out var platform) && platform.GetString() != "douyin")
                    return null;
                if (root.TryGetProperty("data", out var data)) RoomStatus(data);
                return null;
            }
            if (root.TryGetProperty("roomId", out var room) && room.ToString() != roomId) return null;
            if (type.GetString() is not ("chat" or "comment" or "gift" or "like" or "member" or "member_join" or "follow"))
                return null;
            var ev = Translate(root, roomId, epoch);
            if (ev is null || string.IsNullOrWhiteSpace(ev.User?.Id) || ev.Platform != "douyin") return null;
            return ev.Type switch
            {
                "comment" when string.IsNullOrWhiteSpace(ev.Content) => null,
                "like" when ev.LikeCount <= 0 => null,
                "gift" when !_giftsEnabled || string.IsNullOrWhiteSpace(ev.Gift?.GiftName) || ev.Gift.RepeatCount <= 0 => null,
                _ => ev
            };
        }
        catch (JsonException) { Health.EventsDropped++; return null; }
        catch (InvalidOperationException) { Health.EventsDropped++; return null; }
    }

    public static UnifiedEvent? TranslateDyHubJson(string rawJson, string fallbackRoomId, long epoch)
    {
        try
        {
            using var doc = JsonDocument.Parse(rawJson);
            return Translate(doc.RootElement, fallbackRoomId, epoch);
        }
        catch (JsonException) { return null; }
    }

    private static int? NonNegativeInt(JsonElement data, string key)
    {
        if (!data.TryGetProperty(key, out var value) || value.ValueKind == JsonValueKind.Null) return null;
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out var n) || n < 0)
            throw new JsonException("Invalid non-negative integer");
        return n;
    }

    private static string? ReadId(JsonElement data, string key)
    {
        if (!data.TryGetProperty(key, out var value) || value.ValueKind == JsonValueKind.Null) return null;
        if (value.ValueKind == JsonValueKind.String) return value.GetString();
        if (value.ValueKind == JsonValueKind.Number && value.TryGetUInt64(out var n) && n <= 9007199254740991)
            return value.GetRawText();
        throw new JsonException("ID must be a string or a safe integer");
    }

    private static UnifiedEvent? Translate(JsonElement root, string fallbackRoomId, long epoch)
    {
        try
        {
            var roomSelected = ulong.TryParse(fallbackRoomId, out _);
            // Check both formats before the socket marks a channel as receiving.
            if (root.TryGetProperty("schemaVersion", out _))
            {
                var parsed = root.Deserialize<UnifiedEvent>(new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                if (parsed is not null)
                {
                    if (roomSelected && parsed.RoomId != fallbackRoomId) return null;
                    // Native packets have no adapter metadata. On already
                    // unified packets only fill absent fields, never overwrite
                    // an explicitly different source or obsolete connection.
                    foreach (var property in root.EnumerateObject())
                    {
                        if (property.Name.Equals("adapterId", StringComparison.OrdinalIgnoreCase) && parsed.AdapterId != "dyhub")
                            return null;
                        if (property.Name.Equals("connectionEpoch", StringComparison.OrdinalIgnoreCase) && parsed.ConnectionEpoch != epoch)
                            return null;
                    }
                    parsed.AdapterId = "dyhub";
                    parsed.ConnectionEpoch = epoch;
                    return parsed;
                }
            }

            var type = root.TryGetProperty("type", out var tEl) ? tEl.GetString() ?? "chat" : "chat";
            var mappedType = type switch
            {
                "chat" or "comment" => "comment",
                "gift" => "gift",
                "like" => "like",
                "member" or "member_join" => "member_join",
                "follow" => "follow",
                _ => "room_status"
            };

            var userEl = root.TryGetProperty("user", out var u) ? u : default;
            var dataEl = root.TryGetProperty("data", out var d) ? d : default;
            // A configured numeric room is a filter, never evidence that an
            // unlabelled interaction came from the selected broadcaster.
            var hasRoom = root.TryGetProperty("roomId", out var room);
            if (roomSelected && mappedType != "room_status" &&
                (!hasRoom || ReadId(root, "roomId") != fallbackRoomId)) return null;

            var ev = new UnifiedEvent
            {
                SchemaVersion = "1.0",
                AdapterId = "dyhub",
                ConnectionEpoch = epoch,
                Platform = root.TryGetProperty("platform", out var pf) ? pf.GetString() ?? "douyin" : "douyin",
                RoomId = hasRoom ? room.ToString() : fallbackRoomId,
                EventId = ReadId(root, "id") ?? Guid.NewGuid().ToString("N"),
                Type = mappedType,
                Timestamp = (root.TryGetProperty("ts", out var time) || root.TryGetProperty("timestamp", out time))
                    && time.ValueKind == JsonValueKind.Number && time.TryGetInt64(out var ms) && ms > 0
                    ? ms : DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                User = userEl.ValueKind == JsonValueKind.Object
                    ? new EventUser
                    {
                        Id = ReadId(userEl, "id") ?? "",
                        SecUid = userEl.TryGetProperty("secUid", out var su) ? su.GetString() : null,
                        Nickname = userEl.TryGetProperty("nickname", out var nn) ? nn.GetString() ?? "" : "",
                        Avatar = userEl.TryGetProperty("avatar", out var av) ? av.GetString() : null,
                        PayLevel = userEl.TryGetProperty("payLevel", out var pl) && pl.TryGetInt32(out var plv) ? plv : 0
                    }
                    : null
            };

            if (mappedType == "comment" && dataEl.ValueKind == JsonValueKind.Object)
            {
                ev.Content = dataEl.TryGetProperty("content", out var c) ? c.GetString() : null;
            }
            else if (mappedType == "like" && dataEl.ValueKind == JsonValueKind.Object)
            {
                ev.LikeCount = dataEl.TryGetProperty("count", out var lc) && lc.TryGetInt32(out var lcv) ? lcv : 1;
            }
            else if (mappedType == "gift" && dataEl.ValueKind == JsonValueKind.Object)
            {
                var repeat = NonNegativeInt(dataEl, "repeatCount") ?? 0;
                var combo = NonNegativeInt(dataEl, "comboCount") ?? 0;
                var group = dataEl.TryGetProperty("groupId", out var gp) ? gp.ToString().Trim() : "";
                if (group == "0") group = "";
                var end = dataEl.TryGetProperty("repeatEnd", out var re) && re.ValueKind == JsonValueKind.True;
                if (group.Length == 0 && (repeat > 1 || combo > 1 || end)) return null;
                ev.Gift = new GiftPayload
                {
                    GiftId = dataEl.TryGetProperty("giftId", out var gid) ? gid.ToString() : null,
                    GiftName = dataEl.TryGetProperty("giftName", out var gn) ? gn.GetString() ?? "" : "",
                    RepeatCount = repeat > 0 ? repeat : Math.Max(1, combo),
                    ComboCount = combo,
                    GroupCount = Math.Max(1, NonNegativeInt(dataEl, "groupCount") ?? 1),
                    Combo = dataEl.TryGetProperty("combo", out var capable) && capable.ValueKind == JsonValueKind.True,
                    SendType = NonNegativeInt(dataEl, "sendType") ?? 0,
                    DiamondValue = NonNegativeInt(dataEl, "diamondCount") ?? NonNegativeInt(dataEl, "diamondValue") ?? 0,
                    GroupId = group,
                    RepeatEnd = end
                };
            }

            return ev;
        }
        catch
        {
            return null;
        }
    }

    public async Task StopAsync()
    {
        if (_cts is not null)
        {
            await _cts.CancelAsync();
            if (_loopTask is not null)
            {
                try { await _loopTask; } catch { }
            }
            _cts.Dispose();
            _cts = null;
        }
        Disconnected("已停止");
    }

    public ValueTask DisposeAsync() => new(StopAsync());
}
