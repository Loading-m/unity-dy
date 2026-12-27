using System.Text.Json.Serialization;

namespace Fenghuo.Shared.Protocol;

public sealed class UnifiedEvent
{
    [JsonPropertyName("schemaVersion")]
    public string SchemaVersion { get; set; } = "1.0";

    [JsonPropertyName("adapterId")]
    public string AdapterId { get; set; } = "mock";

    [JsonPropertyName("connectionEpoch")]
    public long ConnectionEpoch { get; set; } = 1;

    [JsonPropertyName("sequence")]
    public long Sequence { get; set; }

    [JsonPropertyName("platform")]
    public string Platform { get; set; } = "douyin";

    [JsonPropertyName("roomId")]
    public string RoomId { get; set; } = "local_room";

    [JsonPropertyName("eventId")]
    public string EventId { get; set; } = Guid.NewGuid().ToString("N");

    /// <summary>
    /// comment | gift | like | member_join | follow | room_status | heartbeat
    /// </summary>
    [JsonPropertyName("type")]
    public string Type { get; set; } = "comment";

    [JsonPropertyName("timestamp")]
    public long Timestamp { get; set; } = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    [JsonPropertyName("user")]
    public EventUser? User { get; set; }

    [JsonPropertyName("content")]
    public string? Content { get; set; }

    [JsonPropertyName("likeCount")]
    public int LikeCount { get; set; }

    [JsonPropertyName("gift")]
    public GiftPayload? Gift { get; set; }

    [JsonPropertyName("health")]
    public AdapterHealthReport? Health { get; set; }
}

public sealed class EventUser
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("secUid")]
    public string? SecUid { get; set; }

    [JsonPropertyName("nickname")]
    public string Nickname { get; set; } = string.Empty;

    [JsonPropertyName("avatar")]
    public string? Avatar { get; set; }

    [JsonPropertyName("payLevel")]
    public int PayLevel { get; set; }

    [JsonPropertyName("fansClubLevel")]
    public int FansClubLevel { get; set; }

    [JsonPropertyName("clientDevice")]
    public string ClientDevice { get; set; } = "unknown";
}

public sealed class GiftPayload
{
    [JsonPropertyName("giftId")]
    public string? GiftId { get; set; }

    [JsonPropertyName("giftName")]
    public string GiftName { get; set; } = string.Empty;

    [JsonPropertyName("repeatCount")]
    public int RepeatCount { get; set; } = 1;

    [JsonPropertyName("comboCount")]
    public int ComboCount { get; set; } = 1;

    [JsonPropertyName("groupCount")]
    public int GroupCount { get; set; } = 1;

    [JsonPropertyName("combo")]
    public bool Combo { get; set; }

    [JsonPropertyName("sendType")]
    public int SendType { get; set; }

    [JsonPropertyName("groupId")]
    public string GroupId { get; set; } = string.Empty;

    [JsonPropertyName("repeatEnd")]
    public bool RepeatEnd { get; set; }

    [JsonPropertyName("diamondValue")]
    public int DiamondValue { get; set; }
}

public sealed class AdapterHealthReport
{
    [JsonPropertyName("adapterId")]
    public string AdapterId { get; set; } = string.Empty;

    [JsonPropertyName("connected")]
    public bool Connected { get; set; }

    [JsonPropertyName("loggedIn")]
    public bool LoggedIn { get; set; }

    [JsonPropertyName("commentChannelOk")]
    public bool CommentChannelOk { get; set; }

    [JsonPropertyName("likeChannelOk")]
    public bool LikeChannelOk { get; set; }

    [JsonPropertyName("giftChannelOk")]
    public bool GiftChannelOk { get; set; }

    [JsonPropertyName("roomId")]
    public string RoomId { get; set; } = string.Empty;

    [JsonPropertyName("lastFrameAtMs")]
    public long LastFrameAtMs { get; set; }

    [JsonPropertyName("eventsReceived")]
    public long EventsReceived { get; set; }

    [JsonPropertyName("eventsDropped")]
    public long EventsDropped { get; set; }

    [JsonPropertyName("connectionEpoch")]
    public long ConnectionEpoch { get; set; }

    [JsonPropertyName("message")]
    public string Message { get; set; } = string.Empty;
}

public sealed class WsEnvelope<T>
{
    [JsonPropertyName("kind")]
    public string Kind { get; set; } = string.Empty;

    [JsonPropertyName("timestamp")]
    public long Timestamp { get; set; } = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    [JsonPropertyName("payload")]
    public T? Payload { get; set; }
}

public sealed class CameraControlState
{
    /// <summary>
    /// Fixed portrait output. Legacy controller requests cannot change the broadcast aspect.
    /// </summary>
    [JsonPropertyName("viewportMode")]
    public string ViewportMode => "portrait_3x4";

    /// <summary>
    /// overview | follow | stronghold | closeup
    /// </summary>
    [JsonPropertyName("cameraPreset")]
    public string CameraPreset { get; set; } = "overview";

    // Zero selects the Inspector value. The client consumes each framing change once.
    public float OverviewZoom { get; set; }
    public int ViewRevision { get; set; }

    [JsonPropertyName("focusStrongholdId")]
    public string? FocusStrongholdId { get; set; }

    [JsonPropertyName("focusPlayerUid")]
    public string? FocusPlayerUid { get; set; }

    /// <summary>
    /// low | medium | high
    /// </summary>
    [JsonPropertyName("qualityLevel")]
    public string QualityLevel { get; set; } = "high";

    [JsonPropertyName("vfxLevel")]
    public string VfxLevel { get; set; } = "high";

    [JsonPropertyName("showSafeZones")]
    public bool ShowSafeZones { get; set; }
}
