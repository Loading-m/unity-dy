using Fenghuo.Shared.Models;

namespace Fenghuo.Shared.Engine;

public sealed partial class BattleEngine
{
    // One FIFO entry per accepted delta, never one allocation per item. All
    // access is under _sync. The visual history may be evicted independently.
    private readonly bool _marshalLedger;
    private readonly Queue<VisualActionEvent>[] _marshalBatches = [new(), new(), new(), new()];
    // The shared dedup cache is finite and also carries ordinary chat. Keep
    // accepted skill ids for this whole battle, including fully used batches.
    private readonly HashSet<string> _marshalEventIds = new(StringComparer.Ordinal);
    private readonly long[] _marshalAtPause = new long[4];
    private long _marshalPauseAt, _marshalResumedAt;

    private void ResetMarshalLedger()
    {
        _marshalPauseAt = _marshalResumedAt = 0;
        _marshalEventIds.Clear();
        Array.Clear(_marshalAtPause);
        foreach (var nation in _nations.Values)
        {
            _marshalBatches[(int)nation.Id].Clear();
            nation.MarshalGranted = nation.MarshalConsumed = 0;
            nation.MarshalNext = null;
        }
    }

    private void GrantMarshalBatch(NationState nation, VisualActionEvent cue, string eventId)
    {
        if (!_marshalLedger) return; // Recorded exercises consume their own event stream.
        if (!string.IsNullOrWhiteSpace(eventId)) _marshalEventIds.Add(eventId);
        cue.MarshalGranted = nation.MarshalGranted = checked(nation.MarshalGranted + cue.Amount);
        var batches = _marshalBatches[(int)nation.Id];
        batches.Enqueue(cue);
        nation.MarshalNext = batches.Peek();
    }

    private void FreezeMarshalAcknowledgements()
    {
        if (!_runtimeFieldClock) return;
        // An impact immediately before pause can still be in transit. Its
        // timestamp and its ticket must both precede the pause barrier.
        _marshalPauseAt = _fieldClock!.GetUtcNow().ToUnixTimeMilliseconds();
        _marshalResumedAt = 0;
        foreach (var nation in _nations.Values)
            _marshalAtPause[(int)nation.Id] = Phase is BattlePhase.Fighting or BattlePhase.FinalBattle
                ? nation.MarshalGranted : 0;
    }

    // Called only for fresh, strictly ordered reports from the active game
    // in this match and round. Receipt numbers are cumulative, never deltas.
    private bool AcceptMarshalReceipts(long sequence, IReadOnlyDictionary<NationId, FieldStrength> nations)
    {
        if (!_marshalLedger || Phase is not (BattlePhase.Fighting or BattlePhase.FinalBattle or BattlePhase.Paused))
            return false;
        bool beforePause = _marshalPauseAt > 0 && sequence <= _marshalPauseAt;
        if (!beforePause && (Phase == BattlePhase.Paused || sequence < _marshalResumedAt)) return false;

        bool advanced = false;
        foreach (var (id, nation) in _nations)
        {
            if (nation.Side == FactionSide.Neutral || !nations.TryGetValue(id, out var sample) ||
                sample?.MarshalConsumed is not long total || total <= nation.MarshalConsumed ||
                total > nation.MarshalGranted || (beforePause && total > _marshalAtPause[(int)id])) continue;
            var batches = _marshalBatches[(int)id];
            while (batches.TryPeek(out var head) && head.MarshalGranted <= total) batches.Dequeue();
            nation.MarshalNext = batches.TryPeek(out var next) ? next : null;
            nation.MarshalConsumed = total;
            advanced = true;
        }
        return advanced;
    }
}
