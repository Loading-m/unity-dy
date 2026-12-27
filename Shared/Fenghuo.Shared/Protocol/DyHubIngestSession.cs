namespace Fenghuo.Shared.Protocol;

// Only the standalone converter has two independent epochs. The room and
// server selection are fixed when this local ingest socket is accepted.
public sealed class DyHubIngestSession(string room, long serverEpoch)
{
    private long _upstreamEpoch;

    public static bool IsRoom(string? room) => room is { Length: >= 1 and <= 20 } &&
        room[0] != '0' && room.All(char.IsAsciiDigit) && ulong.TryParse(room,out _);

    public static bool Matches(UnifiedEvent ev, string room, long epoch)
    {
        if (!IsRoom(room) || ev.RoomId != room || epoch <= 0 ||
            ev.ConnectionEpoch != epoch || ev.AdapterId != "dyhub" || ev.Platform != "douyin")
            return false;
        if (ev.Type == "heartbeat")
            return ev.Health is { AdapterId: "dyhub" } health && health.RoomId == room &&
                   health.ConnectionEpoch == epoch;
        return ev.Health == null;
    }

    // The converter always sends a heartbeat first, including after upstream
    // reconnects. Neither an interaction nor a heartbeat from a different room
    // may select a new epoch. The hub passes one freshly decoded packet at a time.
    public bool TryMap(UnifiedEvent ev)
    {
        if (!Matches(ev, room, ev.ConnectionEpoch)) return false;
        if (ev.Type == "heartbeat")
        {
            if (ev.ConnectionEpoch < _upstreamEpoch) return false;
            _upstreamEpoch = ev.ConnectionEpoch;
            ev.Health!.ConnectionEpoch = serverEpoch;
        }
        else if (ev.ConnectionEpoch != _upstreamEpoch) return false;
        ev.ConnectionEpoch = serverEpoch;
        return true;
    }
}
