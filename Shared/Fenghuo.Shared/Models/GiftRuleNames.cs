namespace Fenghuo.Shared.Models;

/// <summary>Douyin labels for built-in rules. Rule IDs and combat settings stay stable.</summary>
public static class GiftRuleNames
{
    public const string Beer = "大啤酒";
    public const string Duck = "加油鸭";
    public const string Sunglasses = "Thuglife";
    public const string Balloon = "热气球";
    public const string Confetti = "礼花筒";
    public const string Rose = "玫瑰";
    public const string HeartStrike = "比心";
    public const string Carnival = "嘉年华";

    private static readonly (string Id, string Previous, string Current)[] Renames =
    [
        ("g_beer", "啤酒", Beer),
        ("g_slap", "大嘴巴", Duck),
        ("g_parachute", "降落伞", Sunglasses),
        ("g_order", "将军令", Balloon),
        ("g_guard", "守护盾", Confetti)
    ];

    private static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    // Work on the in-memory list only. Even a disabled custom rule owns its name.
    public static void UpgradeDefaults(List<GiftRule> rules)
    {
        foreach (var (id, previous, current) in Renames)
        {
            var rule = rules.Find(r => r.Id == id && Same(r.GiftName, previous));
            if (rule != null && !rules.Exists(r => Same(r.GiftName, current)))
                rule.GiftName = current;
        }
    }

    public static string? PreviousName(GiftRule rule)
    {
        foreach (var (id, previous, current) in Renames)
            if (rule.Id == id && Same(rule.GiftName, current)) return previous;
        return null;
    }

    // Only the viewer label is localized. A price-band match can use the
    // cavalry animation for a different gift, and a salute does not send cavalry.
    public static string ForAudience(GiftRule rule, string receivedName, string? action = null)
    {
        if (action == "AttackSpeed") return receivedName + " · 刀枪加速";
        if (action == "HeavyStrike") return receivedName + " · 全军强击";
        if (action == "MarshalSkill") return receivedName + " · 主将绝技";
        if (!Same(receivedName, Sunglasses) &&
            !(Same(rule.GiftName, Sunglasses) && Same(PreviousName(rule), receivedName)))
            return receivedName;
        return action == "CavalryCharge" ? "墨镜 · 骑兵冲阵" : "墨镜";
    }

    // Unity selects horse, sound and fire arrows by these legacy cue keys.
    // Editing a label must not change the purchased action in either direction.
    // The original sender label still travels separately in GiftDisplayName.
    public static string ForBattleCue(GiftRule rule, string name, string action) => (action, rule.Id) switch
    {
        ("GeneralEntrance", "g_sportscar") => "跑车",
        ("GeneralEntrance", "g_order") when name is "跑车" or Duck or "大嘴巴" => Balloon,
        ("ArrowRain", "g_slap") => "大嘴巴",
        ("ArrowRain", "g_lollipop") when name is Duck or "大嘴巴" or "跑车" => "棒棒糖",
        ("SpawnTroop", "g_beer") when name == Beer => PreviousName(rule) ?? name,
        _ => name
    };

    public static GiftRule? Find(List<GiftRule> rules, string name)
    {
        // Even disabled exact matches take precedence over old client aliases.
        var exact = rules.Find(r => Same(r.GiftName, name));
        if (exact != null || string.IsNullOrWhiteSpace(name)) return exact;
        return rules.Find(r => Same(PreviousName(r), name));
    }

    // Named rules only. Leave price-band resolution and the original provider
    // event (including its combo key) unchanged.
    internal static GiftRule? FindConfigured(List<GiftRule> rules, string name, out string battleName)
    {
        battleName = name.Trim();
        var configured = Find(rules, battleName);
        if (configured != null || battleName != "墨镜") return configured;

        var cavalry = rules.Find(r => r.Id == "g_parachute" && Same(r.GiftName, Sunglasses));
        if (cavalry != null) battleName = Sunglasses;
        return cavalry;
    }
}
