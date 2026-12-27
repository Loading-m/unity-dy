using Fenghuo.Shared.Models;

namespace Fenghuo.Shared.Engine;

public sealed partial class BattleEngine
{
    // A short visual history is unsuitable as a delivery queue. Only genuine
    // deployments enter this FIFO, independent of banners, combat HP and merit.
    private const int SortiePage = 6;
    private readonly Queue<VisualActionEvent>[] _sorties = [new(), new(), new(), new()];
    private readonly long[] _offeredThrough = new long[4];
    private bool? _sortieClient;
    private bool DeliveryLedger => _runtimeFieldClock && _marshalLedger && _sortieClient != false;

    private void ClearSorties(bool resetWatermark = true)
    {
        Array.Clear(_offeredThrough);
        foreach (var n in _nations.Values)
        {
            _sorties[(int)n.Id].Clear();
            n.PendingSorties = [];
            if (resetWatermark) n.SortieThrough = 0;
        }
    }

    private void QueueSortie(NationState nation, VisualActionEvent cue)
    {
        if (!DeliveryLedger || Settled || Phase is not (BattlePhase.Fighting or BattlePhase.FinalBattle))
            return;
        var queue = _sorties[(int)nation.Id];
        queue.Enqueue(cue);
        // Replace the page instead of mutating an earlier snapshot.
        if (queue.Count <= SortiePage) nation.PendingSorties = queue.ToArray();
    }

    private void MarkSortiesOffered()
    {
        if (!DeliveryLedger) return;
        foreach (var n in _nations.Values)
            if (n.PendingSorties.Length > 0)
                _offeredThrough[(int)n.Id] = n.PendingSorties[^1].Sequence;
    }

    private bool AwaitingSorties(FactionSide side) => DeliveryLedger &&
        _nations.Values.Any(n => n.Side == side && n.PendingSorties.Length > 0);

    // Acknowledging a national prefix means the game has resolved all earlier
    // entries (admitted, queued, or explicitly at capacity). It never confirms
    // a number of live soldiers, or credits the underlying gift again.
    private bool AcceptSortieReceipts(long sequence, IReadOnlyDictionary<NationId, FieldStrength> nations)
    {
        if (!_runtimeFieldClock || !_marshalLedger) return false;
        int supplied = 0;
        foreach (var id in _nations.Keys)
        {
            if (!nations.TryGetValue(id, out var sample) || sample is null || sample.SortieThrough < 0)
                return false;
            if (sample.SortieThrough.HasValue) supplied++;
        }
        if (supplied == 0)
        {
            // Legacy games already receive deployments through ordinary cues.
            // Do not stall a verdict on an acknowledgement they cannot send.
            if (_sortieClient.HasValue) return false;
            _sortieClient = false;
            ClearSorties(resetWatermark:false);
            return true;
        }
        if (supplied != 4) return false;
        bool changed = _sortieClient == false;
        _sortieClient = true;
        if (Phase is not (BattlePhase.Fighting or BattlePhase.FinalBattle) &&
            !(Phase == BattlePhase.Paused && sequence <= _marshalPauseAt)) return changed;
        foreach (var (id, nation) in _nations)
        {
            int k = (int)id;
            long through = nations[id].SortieThrough!.Value;
            if (through <= nation.SortieThrough || through > _offeredThrough[k]) continue;
            int last = Array.FindIndex(nation.PendingSorties, e => e.Sequence == through);
            if (last < 0) continue;
            var queue = _sorties[k];
            for (int i = 0; i <= last; i++) queue.Dequeue();
            nation.SortieThrough = through;
            nation.PendingSorties = queue.Take(SortiePage).ToArray();
            changed = true;
        }
        return changed;
    }
}
