using System.Collections.Concurrent;
using Fenghuo.Shared.Protocol;

namespace Fenghuo.Shared.Engine;

public sealed class EventIngestionDecision
{
    public bool Accepted { get; init; }
    // A valid cheer may have no tactical order. Ignore duplicate/invalid
    // packets entirely, including for the independent audience acknowledgement.
    public bool CheerRecorded { get; init; }
    public string Reason { get; init; } = "ok";
    /// <summary>
    /// For gift combo events, only the incremental delta count is settled.
    /// </summary>
    public int EffectiveGiftDelta { get; init; }
}

/// <summary>
/// Guarantees single-active-source settlement, eventId deduplication,
/// stale connection epoch rejection, and cross-source gift combo delta tracking.
/// </summary>
public sealed class EventDeduplicator
{
    private readonly object _lock = new();
    private readonly HashSet<string> _seenEventIds = new(StringComparer.Ordinal);
    private readonly Queue<string> _eventOrder = new();
    private readonly Dictionary<string, int> _giftComboSettled = new(StringComparer.Ordinal);
    private readonly int _maxCachedIds;

    public string ActiveAdapterId { get; private set; } = "mock";
    public long ActiveConnectionEpoch { get; private set; } = 1;

    public EventDeduplicator(int maxCachedIds = 100_000)
    {
        _maxCachedIds = maxCachedIds;
    }

    public void SwitchActiveAdapter(string adapterId, long newEpoch)
    {
        lock (_lock)
        {
            ActiveAdapterId = adapterId;
            ActiveConnectionEpoch = newEpoch;
        }
    }

    internal void ClearAccountingScope()
    {
        lock (_lock)
        {
            _seenEventIds.Clear();
            _eventOrder.Clear();
            _giftComboSettled.Clear();
        }
    }

    public void HydrateSeenEventIds(IEnumerable<string> eventIds)
    {
        lock (_lock)
        {
            foreach (var id in eventIds)
            {
                if (_seenEventIds.Add(id))
                {
                    _eventOrder.Enqueue(id);
                }
            }
        }
    }

    public void HydrateGiftCombo(string comboKey, int settledCount)
    {
        lock (_lock)
        {
            if (!_giftComboSettled.TryGetValue(comboKey, out var current) || settledCount > current)
            {
                _giftComboSettled[comboKey] = settledCount;
            }
        }
    }

    public EventIngestionDecision Evaluate(UnifiedEvent ev, bool bypassActiveAdapterCheck = false)
    {
        lock (_lock)
        {
            if (!bypassActiveAdapterCheck && !string.Equals(ev.AdapterId, ActiveAdapterId, StringComparison.OrdinalIgnoreCase))
            {
                return new EventIngestionDecision
                {
                    Accepted = false,
                    Reason = $"inactive_adapter:{ev.AdapterId}!=active:{ActiveAdapterId}"
                };
            }

            if (!bypassActiveAdapterCheck && ev.ConnectionEpoch < ActiveConnectionEpoch)
            {
                return new EventIngestionDecision
                {
                    Accepted = false,
                    Reason = $"stale_epoch:{ev.ConnectionEpoch}<{ActiveConnectionEpoch}"
                };
            }

            if (!string.IsNullOrWhiteSpace(ev.EventId))
            {
                if (_seenEventIds.Contains(ev.EventId))
                {
                    return new EventIngestionDecision
                    {
                        Accepted = false,
                        Reason = "duplicate_event_id"
                    };
                }

                _seenEventIds.Add(ev.EventId);
                _eventOrder.Enqueue(ev.EventId);
                while (_eventOrder.Count > _maxCachedIds)
                {
                    var oldest = _eventOrder.Dequeue();
                    _seenEventIds.Remove(oldest);
                }
            }

            if (string.Equals(ev.Type, "gift", StringComparison.OrdinalIgnoreCase) && ev.Gift is not null)
            {
                var userId = ev.User?.Id ?? "anonymous";
                var giftName = ev.Gift.GiftName;
                var currentTotal = CumulativeGiftCount(ev);

                // Cross-source stable combo key: if groupId is present, key by (userId, giftName, groupId)
                // so switching adapters mid-combo never double-counts previously settled gifts!
                if (!string.IsNullOrWhiteSpace(ev.Gift.GroupId))
                {
                    var comboKey = BuildGiftComboKey(userId, giftName, ev.Gift.GroupId);
                    _giftComboSettled.TryGetValue(comboKey, out var alreadySettled);

                    if (currentTotal <= alreadySettled)
                    {
                        return new EventIngestionDecision
                        {
                            Accepted = false,
                            Reason = $"combo_already_settled:{currentTotal}<={alreadySettled}"
                        };
                    }

                    var delta = currentTotal - alreadySettled;
                    _giftComboSettled[comboKey] = currentTotal;
                    return new EventIngestionDecision
                    {
                        Accepted = true,
                        Reason = "ok_combo_delta",
                        EffectiveGiftDelta = delta
                    };
                }

                return new EventIngestionDecision
                {
                    Accepted = true,
                    Reason = "ok_single_gift",
                    EffectiveGiftDelta = currentTotal
                };
            }

            return new EventIngestionDecision
            {
                Accepted = true,
                Reason = "ok",
                EffectiveGiftDelta = 0
            };
        }
    }

    // DyHub's repeatCount is the running total. comboCount is a fallback,
    // and groupCount is metadata, not another multiplier. Persist this same
    // high-water mark so a reconnect cannot change the next delta.
    public static int CumulativeGiftCount(UnifiedEvent ev)
    {
        if (ev.Gift is not { } gift) return 0;
        if (ev.AdapterId == "dyhub" && gift.RepeatCount > 0) return gift.RepeatCount;
        return Math.Max(1, Math.Max(gift.ComboCount, gift.RepeatCount));
    }

    public static string BuildGiftComboKey(string userId, string giftName, string groupId)
        => $"{userId}|{giftName}|{groupId}";

    public IReadOnlyDictionary<string, int> SnapshotGiftCombos()
    {
        lock (_lock)
        {
            return new Dictionary<string, int>(_giftComboSettled);
        }
    }
}
