using Fenghuo.Shared.Models;

namespace Fenghuo.Shared.Engine;

public sealed partial class BattleEngine
{
    // A buff must never recruit a new viewer: the client would automatically
    // create a regular squad when ActivePlayers increases.
    private static bool GrantsSpeed(GiftRule rule) =>
        rule is { Id: NationBuffRules.SpeedId, Enabled: true, UnitType: UnitType.AttackSpeed, Tier: not GiftTier.Guard };

    private static bool GrantsHeavyStrike(GiftRule rule) =>
        rule is { Id: NationBuffRules.StrikeId, Enabled: true, UnitType: UnitType.HeavyStrike, Tier: not GiftTier.Guard };

    private string? BuffRejection(GiftRule rule, bool automatic, PlayerProfile? player)
    {
        if (!NationBuffRules.IsReserved(rule)) return null;
        bool charge = rule is { Id: NationBuffRules.MarshalId, Enabled: true,
            UnitType: UnitType.MarshalSkill, Tier: not GiftTier.Guard };
        if (automatic || !(charge || GrantsSpeed(rule) && Config.AttackSpeedBonus > 0 && Config.AttackSpeedSeconds > 0 ||
                           GrantsHeavyStrike(rule) && Config.HeavyStrikeBonus > 0 && Config.HeavyStrikeSeconds > 0))
            return "gift_disabled";
        if (player?.JoinedCurrentMatch != true || !_nations.TryGetValue(player.NationId, out var n) ||
            n.ActivePlayers <= 0) return "gift_requires_nation";
        return null;
    }

    // Called once per accepted boost under _sync. A combo refreshes one
    // timer. Never multiply objective HP, seal points, guard or mileage here.
    private void ApplyNationBuff(GiftRule rule, VisualActionEvent cue)
    {
        var n = _nations[cue.NationId!.Value];
        var speed = GrantsSpeed(rule);
        if (speed)
        {
            cue.AttackSpeedBonus = n.AttackSpeedBonus = Config.AttackSpeedBonus;
            cue.AttackSpeedSeconds = n.AttackSpeedSeconds = Config.AttackSpeedSeconds;
        }
        else
        {
            cue.HeavyStrikeBonus = n.HeavyStrikeBonus = Config.HeavyStrikeBonus;
            cue.HeavyStrikeSeconds = n.HeavyStrikeSeconds = Config.HeavyStrikeSeconds;
        }
        int seconds = speed ? n.AttackSpeedSeconds : n.HeavyStrikeSeconds;
        double bonus = speed ? n.AttackSpeedBonus : n.HeavyStrikeBonus;
        var effect = speed ? "刀枪步兵攻速" : "普通兵器及箭矢命中伤害";
        cue.BannerText = $"{cue.Nickname} 为{n.Name}提升{effect} {bonus * 100:0.##}%，持续 {seconds} 秒";
        AddReport(speed ? "gift_speed" : "gift_strike", n.Id, cue.UserUid, cue.Nickname, seconds, cue.BannerText);
    }

    // A live configuration change can shorten or stop an existing effect.
    // Increasing it requires the next valid deployment, including after re-enabling.
    private void ReconcileNationBuffs()
    {
        Config.AttackSpeedEnabled = GiftRules.Any(GrantsSpeed);
        Config.HeavyStrikeEnabled = GiftRules.Any(GrantsHeavyStrike);
        bool speed = Config.AttackSpeedEnabled && Config.AttackSpeedBonus > 0;
        bool strike = Config.HeavyStrikeEnabled && Config.HeavyStrikeBonus > 0;
        foreach (var n in _nations.Values)
        {
            n.AttackSpeedSeconds = speed ? Math.Min(n.AttackSpeedSeconds, Config.AttackSpeedSeconds) : 0;
            n.AttackSpeedBonus = n.AttackSpeedSeconds > 0 ? Math.Min(n.AttackSpeedBonus, Config.AttackSpeedBonus) : 0;
            n.HeavyStrikeSeconds = strike ? Math.Min(n.HeavyStrikeSeconds, Config.HeavyStrikeSeconds) : 0;
            n.HeavyStrikeBonus = n.HeavyStrikeSeconds > 0 ? Math.Min(n.HeavyStrikeBonus, Config.HeavyStrikeBonus) : 0;
        }
    }

    private static void TickNationBuffs(NationState n)
    {
        if (n.AttackSpeedSeconds > 0 && --n.AttackSpeedSeconds == 0) n.AttackSpeedBonus = 0;
        if (n.HeavyStrikeSeconds > 0 && --n.HeavyStrikeSeconds == 0) n.HeavyStrikeBonus = 0;
    }

    private static void ClearNationBuffs(NationState n)
    {
        n.AttackSpeedBonus = n.HeavyStrikeBonus = 0;
        n.AttackSpeedSeconds = n.HeavyStrikeSeconds = 0;
    }
}
