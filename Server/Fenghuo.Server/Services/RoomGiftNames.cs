using Fenghuo.Shared.Engine;
using Fenghuo.Shared.Protocol;

namespace Fenghuo.Server.Services;

/// <summary>
/// A session index of live labels by selected room. No sender or payment data
/// is retained. A name here says nothing about whether a battle effect ran.
/// </summary>
public sealed class RoomGiftNames
{
    private readonly object _sync = new();
    private readonly Dictionary<string, HashSet<string>> _rooms = new(StringComparer.Ordinal);

    public bool Observe(UnifiedEvent ev, EventIngestionDecision result, string selectedRoom, long epoch)
    {
        if (ev.AdapterId != "dyhub" || ev.Platform != "douyin" ||
            !string.Equals(ev.Type, "gift", StringComparison.OrdinalIgnoreCase) ||
            ev.ConnectionEpoch != epoch || ev.RoomId != selectedRoom ||
            string.IsNullOrWhiteSpace(selectedRoom) || !selectedRoom.All(char.IsAsciiDigit) ||
            string.IsNullOrWhiteSpace(ev.User?.Id) || string.IsNullOrWhiteSpace(ev.EventId) ||
            ev.Gift is not { RepeatCount: > 0, DiamondValue: >= 0 } gift ||
            (!result.Accepted && result.Reason is not ("gift_unmapped" or "gift_disabled"
                or "gift_requires_nation" or "match_settled")))
            return false;

        var name = gift.GiftName?.Trim();
        if (string.IsNullOrEmpty(name) || name.Any(char.IsControl)) return false;
        lock (_sync)
        {
            if (!_rooms.TryGetValue(selectedRoom, out var names))
                _rooms.Add(selectedRoom, names = new(StringComparer.OrdinalIgnoreCase));
            return names.Add(name);
        }
    }

    public string[] ForRoom(string room)
    {
        lock (_sync)
            return _rooms.TryGetValue(room, out var gifts)
                ? gifts.Order(StringComparer.OrdinalIgnoreCase).ToArray() : [];
    }
}
