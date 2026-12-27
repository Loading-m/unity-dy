using Fenghuo.Shared.Models;

namespace Fenghuo.Shared.Engine;

public sealed partial class BattleEngine
{
    // Only the service opts in. The exercise player and deterministic fixtures
    // still own their clocks, including when they opt into field occupation.
    private bool _runtimeFieldClock;
    private sealed record GamePulse(string BattleId, int Stage, long Sequence, long Received, TimeSpan Lifetime);
    private GamePulse? _gamePulse;

    public void EnableRuntimeFieldClock(TimeProvider? clock = null)
    {
        lock (_sync)
        {
            EnableFieldAuthority(clock ?? TimeProvider.System);
            _runtimeFieldClock = true;
        }
    }

    // The hub already verified the active Unity peer, packet and all four
    // rosters. Keep this pulse independent of field occupation. Preparations,
    // marches, pauses and score modes legitimately have no occupation sample.
    // Returns true only to the caller that actually settled this battle.
    public bool ReceiveRuntimeField(string battle, int round, int stage, long sequence,
        IReadOnlyDictionary<NationId, FieldStrength> nations)
        => ReceiveRuntimeField(battle, round, stage, sequence, nations, out _);

    public bool ReceiveRuntimeField(string battle, int round, int stage, long sequence,
        IReadOnlyDictionary<NationId, FieldStrength> nations, out bool marshalAdvanced)
        => ReceiveRuntimeField(battle, round, stage, sequence, nations, out marshalAdvanced, out _);

    public bool ReceiveRuntimeField(string battle, int round, int stage, long sequence,
        IReadOnlyDictionary<NationId, FieldStrength> nations, out bool marshalAdvanced, out bool sortiesAdvanced)
        => ReceiveRuntimeField(battle, round, stage, sequence, nations, out marshalAdvanced, out sortiesAdvanced, out _);

    public bool ReceiveRuntimeField(string battle, int round, int stage, long sequence,
        IReadOnlyDictionary<NationId, FieldStrength> nations, out bool marshalAdvanced, out bool sortiesAdvanced,
        out bool commandsAdvanced)
    {
        lock (_sync)
        {
            commandsAdvanced = sortiesAdvanced = marshalAdvanced = false;
            if (!_runtimeFieldClock || Settled || battle != BattleId || round != RoundNumber ||
                stage is < 1 or > 4 || nations is not { Count: 4 } ||
                (_gamePulse is { } previous && previous.BattleId == battle && sequence <= previous.Sequence)) return false;

            // The current game stamps sequence with the sample's UTC millisecond.
            // Charge transit time once, then use the server's monotonic clock so
            // a wall-clock correction cannot lengthen an existing lease.
            long now = _fieldClock!.GetUtcNow().ToUnixTimeMilliseconds();
            if (sequence <= now - FieldLifetime.TotalMilliseconds || sequence > now + 500) return false;
            TimeSpan age = TimeSpan.FromMilliseconds(Math.Max(0, now - sequence));
            // The hub can replace a silent reporter without a clean socket close.
            // Re-detect receipt support on the new lease, keeping every unconfirmed
            // deployment if the replacement also speaks the ledger protocol.
            if (_gamePulse is { } prior && _fieldClock.GetElapsedTime(prior.Received) >= prior.Lifetime)
                _sortieClient = _commandClient = null;
            _gamePulse = new GamePulse(battle, stage, sequence, _fieldClock.GetTimestamp(), FieldLifetime - age);
            // Score modes and marches carry receipts even without occupation evidence.
            marshalAdvanced = AcceptMarshalReceipts(sequence, nations);
            sortiesAdvanced = AcceptSortieReceipts(sequence, nations);
            commandsAdvanced = AcceptCommandReceipts(stage, sequence, nations);
            return ObserveField(battle, round, stage, sequence, nations) && ConfirmFieldVerdict();
        }
    }

    // The last timer tick only nominates a result. Require the next fresh
    // post-tick sample. A reinforcement, dismount, expired feed, pause or
    // stage change can still interrupt the hold before a winner is recorded.
    private void ArmConfirmation(Occupation hold)
    {
        hold.ConfirmAfterMs ??= Math.Max(_fieldSequence, _fieldClock!.GetUtcNow().ToUnixTimeMilliseconds());
    }

    private bool ConfirmFieldVerdict()
    {
        if (RemainingSeconds <= 0 || !FreshField()) return false;
        if (_rout.ConfirmAfterMs is long rout && _fieldSequence > rout && _counterattackSeconds == 1)
            return ConfirmCounterattack();
        var flag = _occupation[0];
        if (flag.ConfirmAfterMs is not long flagTime || _fieldSequence <= flagTime || !flag.RaisingFlag)
            return false;
        var hold = _strongholds.Single(h => h.StageOrder == 4);
        var lead = _nations.Values.Where(n => n.Side == FactionSide.Attacker && HasFieldArmy(n))
            .MaxBy(n => _field![(int)n.Id].Camps[0]);
        if (hold.AttackersPresent <= 0 || hold.DefendersPresent > 0 || lead == null) return false;
        hold.CurrentHp = hold.Shield = 0;
        RecordBreach(hold, lead.Id, null, ram: false, raisedFlag: true);
        CheckStageProgression();
        return Settled;
    }

    public void DisconnectRuntimeField()
    {
        lock (_sync)
        {
            // Keep the last sample number so a buffered packet on a new
            // connection cannot restart this battle's clock.
            if (_gamePulse is { } pulse) _gamePulse = pulse with { Lifetime = TimeSpan.Zero };
            _sortieClient = _commandClient = null;
            LoseField();
        }
    }

    // All reads and writes happen under _sync. Round rollover does not extend
    // an accepted sample's life. A different battle never inherits the pulse.
    private bool WaitingForField()
    {
        if (!_runtimeFieldClock || Settled || Phase is BattlePhase.Paused or BattlePhase.Settlement ||
            (Phase == BattlePhase.Preparing && !_nations.Values.Any(n => n.ActivePlayers > 0))) return false;
        if (_gamePulse is { } pulse && pulse.BattleId == BattleId &&
            _fieldClock!.GetElapsedTime(pulse.Received) < pulse.Lifetime) return false;
        if (_field != null) ClearField();
        return true;
    }

    public bool TickIfFieldPresent()
    {
        lock (_sync)
        {
            if (Settled || Phase is BattlePhase.Paused or BattlePhase.Settlement || WaitingForField()) return false;
            if ((_rout.ConfirmAfterMs != null || _occupation[0].ConfirmAfterMs != null) && FreshField()) return false;
            return TickOneSecond();
        }
    }
}
