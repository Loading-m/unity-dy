using Fenghuo.Shared.Models;

namespace Fenghuo.Shared.Engine;

public sealed record GiftBand(int MinDiamonds, int? MaxDiamonds, string RuleId, string Action);

/// <summary>Local game balance, not a price list. The unit price selects a band exactly once.</summary>
public sealed class GiftBands
{
    public static IReadOnlyList<GiftBand> All { get; } = Array.AsReadOnly<GiftBand>(
    [
        new(0, 1, "g_heart", "步兵 1 人"),
        new(2, 8, "g_beer", "步兵 3 人"),
        new(9, 14, "g_lollipop", "弓兵箭雨"),
        new(15, 98, "g_slap", "强化箭雨"),
        new(99, 198, "g_parachute", "骑兵冲阵"),
        new(199, 519, "g_guard", "盾阵援防"),
        new(520, 1199, "g_order", "主将登场"),
        new(1200, null, "g_sportscar", "强化主将")
    ]);

    // A custom mapping may change the ability, enable instant clear or issue
    // a wall order. Never copy those overrides to unrelated gifts. Sharing
    // the original ID preserves cooldowns across names in the same band.
    private readonly Dictionary<string, GiftRule> _templates =
        BattleEngine.DefaultGiftRules().ToDictionary(r => r.Id);

    public GiftBands()
    {
        foreach (var rule in _templates.Values)
        {
            rule.GateDefense = "Standard";
            rule.GateAttack = "Standard";
        }
    }

    public static GiftBand ForUnitPrice(int diamonds)
        => All.Last(b => b.MinDiamonds <= Math.Max(0, diamonds));

    public (GiftRule? Rule, bool Automatic) Resolve(List<GiftRule> rules, string name, int unitPrice)
    {
        if (string.IsNullOrWhiteSpace(name) || unitPrice < 0) return (null, false);
        name = name.Trim();
        var named = GiftRuleNames.Find(rules, name);
        if (named != null) return (named.Enabled ? named : null, false);
        // A retired boost name must not become a troop summon in the local
        // price-band experiment, even when it was renamed by the operator.
        if (name is GiftRuleNames.Rose or GiftRuleNames.HeartStrike or GiftRuleNames.Carnival ||
            !rules.Any(r => r.Enabled && !NationBuffRules.IsReserved(r))) return (null, false);
        return (_templates[ForUnitPrice(unitPrice).RuleId], true);
    }
}
