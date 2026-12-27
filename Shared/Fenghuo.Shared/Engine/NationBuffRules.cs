using Fenghuo.Shared.Models;

namespace Fenghuo.Shared.Engine;

// Each dedicated ability owns exactly one rule. Its visible name is editable, while
// the stable ID, unit and absence of spawn/objective properties are invariant.
public static class NationBuffRules
{
    public const string SpeedId = "g_rose", StrikeId = "g_heartstrike";
    public const string MarshalId = "g_marshal_arts";
    private const string Pending = "（待改名）";

    public static GiftRule[] Defaults() =>
    [
        new() { Id = SpeedId, GiftName = GiftRuleNames.Rose, UnitType = UnitType.AttackSpeed,
            MeritValue = 5, CooldownSeconds = 5, MaxHpPercentCap = 0 },
        new() { Id = StrikeId, GiftName = GiftRuleNames.HeartStrike, UnitType = UnitType.HeavyStrike,
            MeritValue = 5, CooldownSeconds = 5, MaxHpPercentCap = 0 },
        new() { Id = MarshalId, GiftName = GiftRuleNames.Carnival, UnitType = UnitType.MarshalSkill,
            Tier = GiftTier.Ultimate, MeritValue = 400, CooldownSeconds = 0, MaxHpPercentCap = 0 }
    ];

    public static bool IsReserved(GiftRule rule) => rule.Id is SpeedId or StrikeId or MarshalId ||
        rule.UnitType is UnitType.AttackSpeed or UnitType.HeavyStrike or UnitType.MarshalSkill;

    private static bool Matches(GiftRule r) => (r.Id, r.UnitType) is
        (SpeedId, UnitType.AttackSpeed) or (StrikeId, UnitType.HeavyStrike) or (MarshalId, UnitType.MarshalSkill);

    private static void ClearCombatFields(GiftRule rule)
    {
        rule.DamageValue = rule.ShieldOrHealValue = 0;
        rule.MaxHpPercentCap = 0;
        rule.InstantClearOption = false;
        rule.GateAttack = rule.GateDefense = "Standard";
        // The game serialises casts. A donor cooldown would discard separately
        // paid charges as well as legitimate increments of the same combo.
        if (rule.Id == MarshalId)
        {
            rule.CooldownSeconds = 0;
            rule.Tier = GiftTier.Ultimate;
        }
    }

    private static bool Conflicts(List<GiftRule> rules, GiftRule rule)
    {
        var others = rules.Where(r => r != rule).ToList();
        return others.Any(r => string.Equals(r.GiftName?.Trim(), rule.GiftName.Trim(), StringComparison.OrdinalIgnoreCase))
            || GiftRuleNames.FindConfigured(others, rule.GiftName, out _) != null;
    }

    // Loading an existing list is not the same as seeding a new game. Preserve
    // custom names, all eight old choices and explicit off switches. A name
    // already owned by a custom rule remains its own, even if it is disabled.
    public static void UpgradeSaved(List<GiftRule> rules, GameConfig config)
    {
        foreach (var template in Defaults())
        {
            var rule = rules.Find(r => r.Id == template.Id);
            if (rule == null)
            {
                rule = template;
                rule.Enabled = rule.Id switch
                {
                    SpeedId => config.AttackSpeedEnabled,
                    StrikeId => config.HeavyStrikeEnabled,
                    _ => true
                };
                rules.Add(rule);
            }
            if (!Matches(rule) || rule.Tier == GiftTier.Guard)
            {
                rule.Enabled = false;
                rule.UnitType = template.UnitType;
                rule.Tier = GiftTier.Small;
            }
            if (Conflicts(rules, rule))
            {
                rule.Enabled = false;
                string replacement = template.GiftName + Pending;
                rule.GiftName = replacement;
                for (int i = 2; Conflicts(rules, rule); i++)
                    rule.GiftName = replacement + i;
            }
            ClearCombatFields(rule);
        }
    }

    // Older desks may only send their eight known rules. Keep any omitted
    // timed rule, including its disabled flag and its custom display name.
    public static string? PrepareUpdate(List<GiftRule> rules, List<GiftRule> existing)
    {
        if (rules.Count < 1 || rules.Any(r => r == null || string.IsNullOrWhiteSpace(r.Id) ||
                                               string.IsNullOrWhiteSpace(r.GiftName)))
            return "请保留至少一条有名称的礼物规则，暂停使用可以关闭启用开关。";
        foreach (var rule in rules)
        {
            rule.Id = rule.Id.Trim();
            rule.GiftName = rule.GiftName.Trim();
        }
        foreach (var old in existing.Where(Matches))
            if (rules.All(r => r.Id != old.Id))
                rules.Add(old);
        if (rules.Select(r => r.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count() != rules.Count ||
            rules.Select(r => r.GiftName).Distinct(StringComparer.OrdinalIgnoreCase).Count() != rules.Count)
            return "礼物名称或编号重复，请合并后再保存。";
        GiftRuleNames.UpgradeDefaults(rules);
        foreach (var rule in rules.Where(IsReserved))
        {
            if (!Matches(rule) || rule.Tier == GiftTier.Guard)
                return "刀枪加速、全军强击和主将绝技各用一条独立规则，不能兼作出兵、护阵或城楼军令。";
            if (Conflicts(rules, rule) || rule.Enabled && rule.GiftName.Contains(Pending, StringComparison.Ordinal))
                return "增益礼物名称与已有规则或别名冲突，请改用独立礼物名再启用。";
            ClearCombatFields(rule);
        }
        return null;
    }
}
