using Fenghuo.Shared.Models;

namespace Fenghuo.Shared.Engine;

public sealed partial class BattleEngine
{
    // The local exercise player has no Unity telemetry source. Live servers
    // opt in once and never fall back to simulated pushes, even on disconnect.
    private const int HoldSeconds = 4;
    private const int FlagSeconds = 7;
    private static readonly TimeSpan FieldLifetime = TimeSpan.FromMilliseconds(2500);
    private TimeSpan _fieldLease = FieldLifetime;
    private TimeProvider? _fieldClock;
    private bool FieldSiege => _fieldClock != null && IsSiege(Mode);
    private long _fieldSequence = -1, _spentSequence = -1, _fieldTimestamp;
    private int _fieldProgress;
    private int _royalDefenders;
    private bool _ferryContact;
    private FieldStrength[]? _field;
    private readonly Occupation[] _occupation = [new(), new(), new()];

    private sealed class Occupation
    {
        public long? AloneSince;
        public long? FlagSampleMs;
        public long? ConfirmAfterMs;
        public bool RaisingFlag;
        public readonly double[] Hits = new double[4], CreditBalance = new double[4];
        public double Fraction;
        public void ResetHold()
        {
            AloneSince = FlagSampleMs = ConfirmAfterMs = null;
            RaisingFlag = false;
        }
        public void Clear()
        {
            ResetHold();
            Fraction = 0;
            Array.Clear(Hits);
            Array.Clear(CreditBalance);
        }
    }

    public void EnableFieldAuthority() => EnableFieldAuthority(TimeProvider.System);

    public void EnableFieldAuthority(TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(clock);
        lock (_sync)
        {
            if (_fieldClock != null) return;
            _fieldClock = clock;
            ClearField();
        }
    }

    public void LoseField()
    {
        lock (_sync) ClearField(resetSequence: true);
    }

    private void ClearField(bool resetSequence = false)
    {
        if (_fieldClock == null) return;
        if (resetSequence) _fieldSequence = -1;
        _spentSequence = -1;
        _field = null;
        ResetCounterattack(clearEngagement: true);
        _assaultOrderAfter = _defenceOrderAfter = null;
        _fieldProgress = 0;
        foreach (var lane in _occupation) lane.Clear();
        foreach (var h in _strongholds)
        {
            h.AttackersPresent = h.DefendersPresent = h.OccupationSeconds = 0;
            h.WaitingForContact = false;
            h.DefenseReduction = 0;
        }
    }

    // Mutual defence protects only the occupied camp, while at least one
    // other camp still stands. A separate report is not needed after a breach.
    private void RefreshCampDefense()
    {
        if (!FieldSiege) return;
        static bool Standing(StrongholdState h) => h.StageOrder == 3 && h.Status == StrongholdStatus.Active
            && !h.AwaitingMarch && h.CurrentHp > 0;
        bool linked = FreshField() && _strongholds.Count(Standing) >= 2;
        double rate = Math.Clamp(Config.UnbrokenSealDamageReduction, 0, 1);
        foreach (var h in _strongholds)
            h.DefenseReduction = linked && Standing(h) && h.DefendersPresent > 0 ? rate : 0;
    }

    // All field reads and writes share _sync with gifts, ticks and snapshots.
    // Elapsed time is local and monotonic. The sender's sequence is only an order.
    private bool FreshField()
    {
        if (_field == null) return false;
        if (_fieldClock!.GetElapsedTime(_fieldTimestamp) < _fieldLease) return true;
        ClearField();
        return false;
    }

    private bool HasFieldArmy(NationState nation) =>
        nation.ActivePlayers > 0 && _field![(int)nation.Id].Alive > 0;

    public bool ObserveField(string battleId, int roundNumber, int stage, long sequence,
        IReadOnlyDictionary<NationId, FieldStrength> nations)
    {
        lock (_sync)
        {
            if (!FieldSiege || Settled || Phase is not (BattlePhase.Fighting or BattlePhase.FinalBattle)
                || battleId != BattleId || roundNumber != RoundNumber || sequence <= _fieldSequence
                || nations is not { Count: 4 }
                || !_strongholds.Any(h => h.Status == StrongholdStatus.Active && h.StageOrder == stage && !h.AwaitingMarch))
                return false;

            var next = new FieldStrength[4];
            bool occupiedCourt = false;
            int committed = _royalDefenders;
            foreach (var n in _nations.Values)
            {
                if (!nations.TryGetValue(n.Id, out var data) || data?.Camps is not { Length: 3 }
                    || data.Alive is < 0 or > 2048 || data.Pending is < 0 or > 2048 ||
                    data.Hits is < 0 or > 100_000_000) return false;
                int[] camps = (int[])data.Camps.Clone();
                if (camps.Any(x => x < 0 || x > data.Alive) || camps.Sum() > data.Alive
                    || stage != 3 && (camps[1] != 0 || camps[2] != 0)) return false;
                // At the final standard each defending nation fields a real
                // palace commander, even when no viewer has joined that side.
                // Do not invent bodies or treat queued officers as occupants.
                bool palace = stage == 4 && n.Side == FactionSide.Defender;
                if (palace)
                {
                    int bit = 1 << (int)n.Id;
                    if (n.ActivePlayers > 0 || data.Alive > 0 || data.Pending > 0) committed |= bit;
                    if ((committed & bit) != 0 && (data.Alive > 0 || data.Pending != 0))
                        occupiedCourt = true;
                }
                // Unknown/empty nations cannot seed a ghost army before the first entry.
                next[(int)n.Id] = (palace || n.ActivePlayers > 0) && n.Side != FactionSide.Neutral
                    ? data with { Camps = camps }
                    : new FieldStrength(0, data.Hits, [0, 0, 0], data.Pending == null ? null : 0);
            }

            var previous = FreshField() ? _field : null;
            _royalDefenders = committed;
            _field = next;
            _fieldSequence = sequence;
            _fieldTimestamp = _fieldClock!.GetTimestamp();
            // A delayed packet has already spent part of its lease in transit.
            // Do not bridge an expired flag hold if a new report beats the next tick.
            var pulse = _runtimeFieldClock && _gamePulse?.Sequence == sequence ? _gamePulse : null;
            _fieldLease = pulse?.Lifetime ?? FieldLifetime;
            ObserveCounterattack(previous, (_assaultOrderAfter == null || sequence > _assaultOrderAfter) &&
                !AwaitingSorties(FactionSide.Attacker), pulse?.Sequence);
            bool emptyFort = stage == 4 && Phase == BattlePhase.FinalBattle && !occupiedCourt &&
                !AwaitingSorties(FactionSide.Defender) &&
                (_defenceOrderAfter == null || sequence > _defenceOrderAfter) &&
                _strongholds.All(h => h.StageOrder == 4 || h.Status == StrongholdStatus.Breached);
            bool approaching = stage == 1 && WaitForFerryContact(previous, next);
            foreach (var h in _strongholds)
            {
                if (h.Status != StrongholdStatus.Active) continue;
                int i = h.LaneIndex - 1;
                var lane = _occupation[i];
                h.AttackersPresent = h.DefendersPresent = 0;
                foreach (var n in _nations.Values)
                {
                    int here = next[(int)n.Id].Camps[i];
                    if (here == 0) lane.Hits[(int)n.Id] = 0;
                    if (n.Side == FactionSide.Attacker) h.AttackersPresent += here;
                    else if (n.Side == FactionSide.Defender) h.DefendersPresent += here;
                }

                // A half-second incursion between ticks also breaks a hold.
                h.WaitingForContact = approaching && h.AttackersPresent > 0 && h.DefendersPresent == 0;
                if (h.AttackersPresent == 0 || stage == 2 || h.DefendersPresent > 0 || h.WaitingForContact)
                {
                    h.OccupationSeconds = 0;
                    if (h.AttackersPresent == 0 || stage == 2 || h.WaitingForContact) lane.Clear();
                    else lane.ResetHold();
                }
                else
                {
                    Array.Clear(lane.Hits);
                    // A reinforcement anywhere on the battlefield interrupts the
                    // flag, even if it has not walked into the capture zone yet.
                    if (lane.AloneSince == null || lane.RaisingFlag != emptyFort)
                    {
                        lane.ConfirmAfterMs = null;
                        lane.AloneSince = _fieldTimestamp;
                        lane.RaisingFlag = emptyFort;
                        lane.FlagSampleMs = emptyFort ? pulse?.Sequence : null;
                        h.OccupationSeconds = 0;
                    }
                    if (stage != 4) h.OccupationSeconds = HeldSeconds(lane, HoldSeconds);
                }
            }

            if (stage == 3) RefreshCampDefense();

            // A fresh connection, march, pause or timeout only sets a baseline.
            // Apportion a country's real hits among contested camps exactly once.
            if (previous != null && stage != 2)
            {
                foreach (var n in _nations.Values)
                {
                    int country = (int)n.Id;
                    if (n.Side != FactionSide.Attacker || !HasFieldArmy(n)) continue;
                    var force = next[country];
                    int delta = force.Hits - previous[country].Hits;
                    // A counter rollback is not a second set of hits. Re-baseline
                    // only when the connection, match, or objective changes.
                    if (delta < 0) next[country] = force with { Hits = previous[country].Hits };
                    if (delta <= 0) continue;
                    int total = 0;
                    foreach (var h in _strongholds)
                        if (h.Status == StrongholdStatus.Active && h.DefendersPresent > 0)
                            total += force.Camps[h.LaneIndex - 1];
                    if (total == 0) continue;
                    foreach (var h in _strongholds)
                    {
                        if (h.Status != StrongholdStatus.Active || h.DefendersPresent == 0) continue;
                        int i = h.LaneIndex - 1;
                        _occupation[i].Hits[country] += (double)delta * force.Camps[i] / total;
                    }
                }
            }
            return true;
        }
    }

    private bool CanSpendFieldDrums() =>
        FreshField() && _strongholds.Any(h => h.Status == StrongholdStatus.Active && h.StageOrder != 2 &&
            !h.WaitingForContact && h.AttackersPresent > 0);

    // The first company starts in the south. Defenders must traverse the
    // postern and bridge. Avoid free uncontested damage while they approach.
    // A real exchange, an empty garrison or 24 combat seconds ends the wait.
    private bool WaitForFerryContact(FieldStrength[]? previous, FieldStrength[] current)
    {
        if (_ferryContact || _matchElapsedSeconds >= 24) return false;
        bool approaching = false, attack = false, defence = false, hit = false;
        foreach (var n in _nations.Values)
        {
            if (n.ActivePlayers <= 0 || n.Side == FactionSide.Neutral) continue;
            int i = (int)n.Id;
            if (n.Side == FactionSide.Defender && (current[i].Alive > 0 || current[i].Pending > 0))
                approaching = true;
            if (previous == null || previous[i].Alive <= 0) continue;
            if (n.Side == FactionSide.Attacker) attack = true;
            if (n.Side == FactionSide.Defender) defence = true;
            if (current[i].Hits > previous[i].Hits) hit = true;
        }
        _ferryContact = attack && defence && hit;
        return approaching && !_ferryContact;
    }

    private int FieldSupport(StrongholdState target, int damage)
    {
        if (!FreshField() || target.AwaitingMarch || target.AwaitingClearance || target.AttackersPresent == 0)
            return 0;
        return (int)Math.Clamp((long)damage, 0, Math.Max(0L, (long)target.CurrentHp + target.Shield - 1));
    }

    private int HeldSeconds(Occupation lane, int limit)
    {
        if (lane.AloneSince is not long start) return 0;
        double seconds = _fieldClock!.GetElapsedTime(start, _fieldTimestamp).TotalSeconds;
        // The verified game timestamps can only shorten the observed duration.
        // A burst of late arrivals or replayed ticks cannot create time.
        if (lane.FlagSampleMs is long first) seconds = Math.Min(seconds, (_fieldSequence - first) / 1000d);
        return (int)Math.Clamp(seconds, 0, limit);
    }

    // Steady occupation takes about 70–120 seconds per default landmark;
    // under fire only observed hits count, with a much smaller per-second cap.
    // Fractional bonuses carry over so one hit still benefits from a war drum.
    private void AdvanceFieldOccupation()
    {
        if (!FreshField() || _spentSequence == _fieldSequence) return;
        _spentSequence = _fieldSequence;
        if (AdvanceCounterattack()) return;
        bool changed = false;
        Span<double> contribution = stackalloc double[4];
        foreach (var h in _strongholds)
        {
            if (h.Status != StrongholdStatus.Active || h.AwaitingMarch || h.AwaitingClearance || h.WaitingForContact
                || h.StageOrder == 2 || h.AttackersPresent == 0) continue;
            // At the deadline the defending side has already held out.
            if (h.StageOrder == 4 && RemainingSeconds <= 0) continue;
            int i = h.LaneIndex - 1;
            var lane = _occupation[i];
            bool contested = h.DefendersPresent > 0;
            double rate = contested ? Math.Min(3, lane.Hits.Sum()) :
                (h.StageOrder == 4 ? 24 : 10) + Math.Min(4, Math.Sqrt(h.AttackersPresent));
            if (rate <= 0) continue;

            contribution.Clear();
            NationState? lead = null;
            int largest = 0;
            double attack = 0, defence = 0;
            foreach (var n in _nations.Values)
            {
                int troops = _field![(int)n.Id].Camps[i];
                if (troops <= 0) continue;
                double bonus = troops * (DrumBonus(n) + MoraleBonus(n.Id));
                if (n.Side == FactionSide.Attacker)
                {
                    attack += bonus;
                    contribution[(int)n.Id] = contested ? lane.Hits[(int)n.Id] : troops;
                    if (troops > largest) { largest = troops; lead = n; }
                }
                else if (n.Side == FactionSide.Defender) defence += bonus;
            }
            Array.Clear(lane.Hits);
            if (lead == null) continue;
            if (lane.RaisingFlag)
            {
                // Charge at most one battle second per distinct, live observation.
                // The final point cannot fall early, even with just one HP left.
                h.OccupationSeconds = Math.Min(h.OccupationSeconds + 1, HeldSeconds(lane, FlagSeconds));
                if (h.OccupationSeconds == FlagSeconds)
                {
                    if (_runtimeFieldClock)
                    {
                        h.OccupationSeconds = FlagSeconds - 1;
                        ArmConfirmation(lane);
                        continue;
                    }
                    // Capture forfeits the remaining fortifications. They are
                    // neither weapon damage nor an additional soldier kill.
                    h.CurrentHp = h.Shield = 0;
                    RecordBreach(h, lead.Id, null, ram: false, raisedFlag: true);
                    changed = true;
                    continue;
                }
            }
            double scale = (1 + attack / h.AttackersPresent) / (1 + defence / Math.Max(1, h.DefendersPresent));
            if (Mode == GameModeType.ThreeSiegeOne) scale /= 1 + Math.Max(0, Config.ThreeSiegeOneDefenderBonus);
            lane.Fraction += rate * scale * (1 - Math.Clamp(h.DefenseReduction, 0, 1));
            int push = (int)lane.Fraction;
            lane.Fraction -= push;
            // At the royal standard only a verified full seven-second hold can end
            // the match. A surviving general outside the circle still defends it.
            int floor = h.StageOrder == 4 || contested || HeldSeconds(lane, HoldSeconds) < HoldSeconds ? 1 : 0;
            push = (int)Math.Min(push, (long)h.CurrentHp + h.Shield - floor);
            if (push <= 0) continue;

            ApplyDamageToStronghold(h, push, lead.Id, null, contribution: contribution);
            _fieldProgress += push;
            if (h.Status != StrongholdStatus.Breached) continue;
            h.AttackersPresent = h.DefendersPresent = h.OccupationSeconds = 0;
            lane.Clear();
            changed = true;
        }
        if (changed)
        {
            RefreshCampDefense();
            CheckStageProgression();
        }
    }

    // Keep integer credits equal to actual damage. Retaining fractional
    // balances prevents a small allied force losing every one-point tie.
    private void CreditFieldDamage(StrongholdState camp, int damage, ReadOnlySpan<double> contribution)
    {
        var balance = _occupation[camp.LaneIndex - 1].CreditBalance;
        double total = 0;
        foreach (double share in contribution) total += share;
        if (total <= 0) return;
        for (int i = 0; i < contribution.Length; i++)
            balance[i] += damage * contribution[i] / total;
        // At most the small capped amount of a single occupation tick.
        for (int point = 0; point < damage; point++)
        {
            int winner = -1;
            for (int i = 0; i < contribution.Length; i++)
                if (contribution[i] > 0 && (winner < 0 || balance[i] > balance[winner])) winner = i;
            _nations[(NationId)winner].MatchDamage++;
            balance[winner]--;
        }
    }

    // The 20-second heartbeat remains a report and merit award, never a
    // second strike computed from the number of viewers or their default lane.
    private RoundSettlementResult FieldReport(List<StrongholdState> active)
    {
        var first = active[0];
        bool ready = FreshField();
        string title = first.StageOrder == 3 ? "三印台" : first.Name;
        string status = !ready ? $"【{title}】等待战场回报" :
            first.StageOrder == 2 ? $"【云津关】撞木已击 {first.RamHits} 次，城门耐久 {first.CurrentHp}" :
            string.Join(" · ", active.Select(h => h.AttackersPresent == 0
                ? $"{h.Name}待攻军抵达" : h.WaitingForContact
                ? $"{h.Name}守军正在赶赴渡口" : h.DefendersPresent > 0
                ? $"{h.Name}交锋 {h.AttackersPresent} 对 {h.DefendersPresent}" : $"{h.Name}攻军 {h.AttackersPresent} 人在营"));
        int push = _fieldProgress;
        _fieldProgress = 0;
        return new RoundSettlementResult
        {
            RoundNumber = RoundNumber, TargetStrongholdId = first.Id, TargetStrongholdName = title,
            FrontAttackers = active.Where(h => h.LaneIndex == 1).Sum(h => h.AttackersPresent),
            FrontDefenders = active.Where(h => h.LaneIndex == 1).Sum(h => h.DefendersPresent),
            FlankAttackers = active.Where(h => h.LaneIndex > 1).Sum(h => h.AttackersPresent),
            FlankDefenders = active.Where(h => h.LaneIndex > 1).Sum(h => h.DefendersPresent),
            PushAmount = push, RemainingHp = active.Sum(h => h.CurrentHp),
            Summary = push > 0 ? $"{status} · 累计推进 {push}" : status
        };
    }
}
