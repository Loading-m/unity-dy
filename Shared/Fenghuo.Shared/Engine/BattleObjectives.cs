using Fenghuo.Shared.Models;

namespace Fenghuo.Shared.Engine;

public sealed partial class BattleEngine
{
    private const int FieldGuardSeconds = 12;
    private const int MaxGuardPercent = 12;
    private bool IsSealContest => Mode is GameModeType.FourSeals or GameModeType.DiplomacyWar;
    private readonly Dictionary<(NationId Country, int Lane), int> _sealSupport = new();

    // Only campaign defenders can add HP to a stronghold. A field ward protects
    // the sender's units for a fixed duration and never changes objective HP.
    private (string? TargetId, int Amount, string Message)? GrantGuard(
        PlayerProfile player, NationState nation, GiftRule rule, int count)
    {
        long requested = (long)rule.ShieldOrHealValue * count;
        double fraction = Math.Clamp(rule.MaxHpPercentCap, 0, 1);
        if (requested <= 0 || !(fraction > 0)) return null;

        if (nation.Side == FactionSide.Defender && IsSiege(Mode))
        {
            var target = FindAttackTarget(nation.Id, player.CurrentLane);
            if (target?.OwnerNation is not { } owner || _nations[owner].Side != FactionSide.Defender)
                return null;
            int room = Math.Max(0, target.MaxHp - target.Shield);
            int award = (int)Math.Min(requested, Math.Round(target.MaxHp * fraction));
            int gain = Math.Min(award, room);
            target.Shield += gain;
            nation.MatchDefense += gain;
            player.MatchDefense += gain;
            string result = gain > 0 ? $"城防护盾 +{gain}" : "城防护盾已满";
            return (target.Id, gain, $"{player.Nickname} 援防【{target.Name}】，{result}");
        }

        // Ten shield points correspond to one percent on a 1,000-point scale.
        // Multiple players refresh the same timer, never add or multiply reductions.
        int percentCap = Math.Min(MaxGuardPercent, (int)Math.Floor(100 * fraction));
        if (percentCap <= 0) return null;
        int percent = (int)Math.Clamp(requested / 10, 1, percentCap);
        int previous = nation.GuardSeconds > 0
            ? Math.Clamp((int)Math.Round(100 * nation.GuardReduction), 0, MaxGuardPercent)
            : 0;
        percent = Math.Max(previous, percent);
        nation.GuardSeconds = FieldGuardSeconds;
        nation.GuardReduction = percent / 100.0;
        int gainEquivalent = 10 * (percent - previous);
        nation.MatchDefense += gainEquivalent;
        player.MatchDefense += gainEquivalent;
        return (null, percent, $"{player.Nickname} 为{nation.Name}护阵，兵将减伤 {percent}%，持续 {FieldGuardSeconds} 秒");
    }

    // Every seal stays contestable. Up to one quarter of a normal participant
    // augments this nation's deployed force in the next evaluation of that lane.
    private int AddSealSupport(StrongholdState seal, NationId nation, int requested)
    {
        var key = (nation, seal.LaneIndex);
        int current = _sealSupport.GetValueOrDefault(key);
        int limit = Math.Max(1, seal.MaxHp / 4);
        int applied = Math.Clamp(requested, 0, Math.Max(0, limit - current));
        _sealSupport[key] = current + applied;
        return applied;
    }

    private double SealSupport(StrongholdState seal, NationId nation) =>
        Math.Min(.25, _sealSupport.GetValueOrDefault((nation, seal.LaneIndex)) / (double)Math.Max(1, seal.MaxHp));

    private void FinishOpenCompetition()
    {
        var active = _nations.Values.Where(n => n.ActivePlayers > 0).ToArray();
        int high = active.Select(n => n.SealScore).DefaultIfEmpty().Max();
        if (high <= 0)
        {
            string reason = active.Length == 0 ? "本局暂无军队参战" : "三印台未分高下";
            CompleteMatch($"{reason}，本局无胜方。", Array.Empty<NationId>());
            return;
        }

        var winners = active.Where(n => n.SealScore == high).ToArray();
        string names = string.Join("、", winners.Select(n => n.Name));
        string rank = winners.Length > 1 ? "并列第一" : "夺魁";
        string summary = $"三印台争夺结束！【{names}】以 {high} 霸业分{rank}！";
        CompleteMatch(summary, winners.Select(n => n.Id));
    }
}
