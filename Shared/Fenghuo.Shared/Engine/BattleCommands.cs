using Fenghuo.Shared.Models;

namespace Fenghuo.Shared.Engine;

public sealed partial class BattleEngine
{
    // A wall order is valid only in its original area. Unlike a deployment
    // it must never delay a breach, a rout or the raising of the standard.
    private const int CommandLifetime = 7;
    private readonly record struct Order(VisualActionEvent Cue, int Deadline);
    private readonly Queue<Order>[] _commands = [new(), new(), new(), new()];
    private readonly long[] _ordersOffered = new long[4];
    private bool? _commandClient;
    private int _commandClock;
    private bool CommandLedger => _runtimeFieldClock && _marshalLedger && _commandClient != false;

    private int ReadyCommandStage()
    {
        if (IsSealContest) return 3;
        var field = _strongholds.FirstOrDefault(h => h.Status == StrongholdStatus.Active);
        return field == null || field.AwaitingMarch ? 0 : field.StageOrder;
    }

    private void QueueCommand(NationState nation, VisualActionEvent cue)
    {
        if (!CommandLedger || Settled || Phase is not (BattlePhase.Fighting or BattlePhase.FinalBattle))
            return;
        var target = _strongholds.FirstOrDefault(h => h.Id == cue.TargetStrongholdId &&
            h.Status == StrongholdStatus.Active);
        if (target == null || cue.ActionType != "ArrowRain" && target.Id != "yunjinguan") return;
        cue.CommandStage = IsSealContest ? 3 : target.StageOrder;
        var queue = _commands[(int)nation.Id];
        queue.Enqueue(new(cue, _commandClock + CommandLifetime));
        // A command issued on the road belongs to the destination. Keep it
        // off the wire until that scene confirms the march has arrived.
        if (!target.AwaitingMarch && queue.Count <= SortiePage) RevealCommands(nation);
    }

    private void RevealCommands(NationState nation) =>
        nation.PendingCommands = _commands[(int)nation.Id].Take(SortiePage).Select(q => q.Cue).ToArray();

    private void RevealCommands()
    {
        foreach (var n in _nations.Values) RevealCommands(n);
    }

    private void MarkCommandsOffered()
    {
        if (!CommandLedger) return;
        foreach (var n in _nations.Values)
            if (n.PendingCommands.Length != 0)
                _ordersOffered[(int)n.Id] = n.PendingCommands[^1].Sequence;
    }

    private void ClearCommands(bool resetWatermark = true)
    {
        _commandClock = 0;
        Array.Clear(_ordersOffered);
        foreach (var n in _nations.Values)
        {
            _commands[(int)n.Id].Clear();
            n.PendingCommands = [];
            if (resetWatermark) n.CommandThrough = 0;
        }
    }

    private void RetireCommands(string reason)
    {
        foreach (var n in _nations.Values)
        {
            int count = _commands[(int)n.Id].Count;
            if (count != 0) ReportExpired(n, count, reason);
        }
        ClearCommands(resetWatermark:false);
    }

    private void ReportExpired(NationState n, int count, string reason) =>
        AddReport("command_expired", n.Id, null, null, count,
            $"{reason}，{NationLabel(n.Id)}有 {count} 道未确认军令失效");

    private void TickCommands()
    {
        if (!CommandLedger || _gamePulse is not { } pulse || pulse.BattleId != BattleId ||
            pulse.Stage != ReadyCommandStage() || _fieldClock!.GetElapsedTime(pulse.Received) >= pulse.Lifetime)
            return;
        _commandClock++;
        foreach (var n in _nations.Values)
        {
            var queue = _commands[(int)n.Id];
            int before = queue.Count;
            while (queue.TryPeek(out var item) && item.Deadline <= _commandClock) queue.Dequeue();
            if (queue.Count == before) continue;
            RevealCommands(n);
            ReportExpired(n, before - queue.Count, $"交战已过 {CommandLifetime} 秒");
        }
    }

    private bool AcceptCommandReceipts(int stage, long sequence, IReadOnlyDictionary<NationId,FieldStrength> nations)
    {
        if (!_runtimeFieldClock || !_marshalLedger) return false;
        int supplied = 0;
        foreach (var id in _nations.Keys)
        {
            if (!nations.TryGetValue(id, out var sample) || sample is null || sample.CommandThrough < 0)
                return false;
            if (sample.CommandThrough.HasValue) supplied++;
        }
        if (supplied == 0)
        {
            // Legacy clients consume the short visual feed directly. A single
            // missing frame cannot downgrade an established modern connection.
            if (_commandClient.HasValue) return false;
            _commandClient = false;
            ClearCommands(resetWatermark:false);
            return true;
        }
        if (supplied != 4) return false;
        bool changed = _commandClient == false;
        _commandClient = true;
        if (stage != ReadyCommandStage() ||
            Phase is not (BattlePhase.Fighting or BattlePhase.FinalBattle) &&
            !(Phase == BattlePhase.Paused && sequence <= _marshalPauseAt)) return changed;
        foreach (var (id, nation) in _nations)
        {
            int k = (int)id;
            long through = nations[id].CommandThrough!.Value;
            if (through <= nation.CommandThrough || through > _ordersOffered[k]) continue;
            int last = Array.FindIndex(nation.PendingCommands, e => e.Sequence == through && e.CommandStage == stage);
            if (last < 0) continue;
            for (int i = 0; i <= last; i++) _commands[k].Dequeue();
            nation.CommandThrough = through;
            RevealCommands(nation);
            changed = true;
        }
        return changed;
    }
}
