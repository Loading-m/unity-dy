using Fenghuo.Shared.Models;

namespace Fenghuo.Shared.Engine;

public sealed partial class BattleEngine
{
    // Coalition allies have longer to relieve a routed front. The royal
    // courtyard and every stage of a duel retain the short last stand.
    private int CounterattackGrace => Mode == GameModeType.DuelSiege || Phase == BattlePhase.FinalBattle ? 45 : 90;
    private readonly Occupation _rout = new();
    private bool _engagedField;
    // A pause invalidates elapsed control, but it cannot undo a confirmed
    // exchange in this battle's courtyard. Clear it on every new battle.
    private string? _engagedCourt;
    private int _counterattackSeconds;
    private long? _assaultOrderAfter, _defenceOrderAfter;

    private void ResetCounterattack(bool clearEngagement = false)
    {
        if (clearEngagement) _engagedField = false;
        _rout.ResetHold();
        _counterattackSeconds = 0;
    }

    // A pre-order sample cannot resolve the battle while the Unity client
    // receives and queues the new unit. Only actual deployments interrupt;
    // chat, salutes, arrow volleys and an unused rally allowance do not.
    private void ReinforcementOrdered(FactionSide side)
    {
        if (!FieldSiege || Phase is not (BattlePhase.Fighting or BattlePhase.FinalBattle)) return;
        if (side == FactionSide.Attacker)
        {
            ResetCounterattack();
            if (_runtimeFieldClock) _assaultOrderAfter = _fieldClock!.GetUtcNow().ToUnixTimeMilliseconds();
        }
        else if (side == FactionSide.Defender && Phase == BattlePhase.FinalBattle)
        {
            _occupation[0].ResetHold();
            if (_runtimeFieldClock) _defenceOrderAfter = _fieldClock!.GetUtcNow().ToUnixTimeMilliseconds();
            foreach (var h in _strongholds)
                if (h.StageOrder == 4) h.OccupationSeconds = 0;
        }
    }

    // Both armies must have fought *in this scene*. A cumulative hit from a
    // previous scene, an empty lobby and a lone freshly spawned army prove nothing.
    private void ObserveCounterattack(FieldStrength[]? previous, bool afterOrders, long? sampleMs)
    {
        bool court = Phase == BattlePhase.FinalBattle;
        if (previous == null || _field == null || _field.Any(f => !f.Pending.HasValue))
        {
            ResetCounterattack(clearEngagement: true);
            return;
        }

        // Every allied army counts, including a reserve in a different
        // country. A real palace general needs no fabricated viewer.
        bool enrolledAttack=false, blocked=false, guard=false;
        bool hadAttack=false, hadDefence=false, hit=false;
        foreach (var n in _nations.Values)
        {
            if (n.Side == FactionSide.Neutral) continue;
            bool offence = n.Side == FactionSide.Attacker;
            if (n.ActivePlayers <= 0 && (offence || !court)) continue;
            int id = (int)n.Id;
            var seen = previous[id];
            var now = _field[id];
            if (offence)
            {
                enrolledAttack = true;
                blocked |= now.Alive > 0 || now.Pending != 0;
                hadAttack |= seen.Alive > 0;
            }
            else
            {
                guard |= now.Alive > 0;
                hadDefence |= seen.Alive > 0;
            }
            hit |= seen.Alive > 0 && now.Hits > seen.Hits;
        }

        if (hadAttack && hadDefence && hit && previous.All(f => f.Pending.HasValue))
        {
            if (court) _engagedCourt = BattleId;
            else _engagedField = true;
        }
        bool exchanged = court ? _engagedCourt == BattleId : _engagedField;
        if (!afterOrders || !exchanged || !enrolledAttack || blocked || !guard)
        {
            ResetCounterattack();
            return;
        }
        if (_rout.AloneSince != null) return;
        _rout.AloneSince = _fieldTimestamp;
        _rout.FlagSampleMs = sampleMs;
        _counterattackSeconds = CounterattackGrace;
    }

    private bool AdvanceCounterattack()
    {
        if (_counterattackSeconds <= 0 || RemainingSeconds <= 0) return false;
        // The three limits are independent. Time must be spent on the battle
        // clock, the monotonic host clock and distinct fresh Unity samples.
        _counterattackSeconds = Math.Max(_counterattackSeconds - 1,
            CounterattackGrace - HeldSeconds(_rout, CounterattackGrace));
        if (_counterattackSeconds != 0) return false;
        if (_runtimeFieldClock)
        {
            _counterattackSeconds = 1;
            ArmConfirmation(_rout);
            return false;
        }
        return ConfirmCounterattack();
    }

    private bool ConfirmCounterattack()
    {
        var defenders = _nations.Values.Where(n => n.Side == FactionSide.Defender && n.ActivePlayers > 0)
            .Select(n => n.Id).ToArray();
        string lead = $"攻方兵力耗尽，{CounterattackGrace} 秒内未等到援军，";
        if (defenders.Length == 0)
        {
            // Credit the attacker's loss without inventing a winner on an
            // empty country leaderboard. CompleteMatch skips empty rosters.
            if (Phase != BattlePhase.FinalBattle || _field == null) return false;
            var holding = _nations.Values.Where(n => n.Side == FactionSide.Defender &&
                _field[(int)n.Id].Alive > 0).Select(n => n.Id).ToArray();
            return holding.Length > 0 && CompleteMatch(lead + "殿前守将反击获胜，王旗台守住了！", holding);
        }
        var names = string.Join("、", defenders.Select(NationLabel));
        return CompleteMatch(lead + $"防守方【{names}】反击获胜！", defenders);
    }
}
