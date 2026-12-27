using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Fenghuo.Shared.Engine;
using Fenghuo.Shared.Models;

namespace Fenghuo.Server.Services;

// Deserialize the menu choices, never a serialized battle object. The same
// whitelist applies to the local desk, old webviews and backup migration.
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record DifficultySelection(int MatchDurationSeconds, int PrepDurationSeconds,
    int QinglanduHp, int YunjinguanHp, int SanyintaiEachHp, int WangqitaiHp, double DefenderTroopMultiplier);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record GiftBinding(string Id, string GiftName, bool Enabled);

public static class DeskPresets
{
    // Only the two preset editors use this contract. Other JSON clients
    // (including Unity) can keep their existing serializer settings.
    private static readonly JsonSerializerOptions Strict = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    public static T? Read<T>(JsonElement data) where T : class
    {
        try { return data.Deserialize<T>(Strict); }
        catch (JsonException) { return null; }
    }

    private static bool Timed(int value) => value is 600 or 900 or 1500 or 2700 or 5400;
    private static bool Waiting(int value) => value is 0 or 30 or 45 or 60 or 120;
    private static bool Difficulty(int ferry,int gate,int camp,int flag,double guard)
        => (ferry,gate,camp,flag,guard) is (500,500,400,1500,1.10) or
            (1000,1000,800,3000,1.25) or (3000,3000,2400,9000,1.50);

    public static GameConfig? Select(DifficultySelection p)
    {
        if (!Timed(p.MatchDurationSeconds) || !Waiting(p.PrepDurationSeconds) ||
            !Difficulty(p.QinglanduHp,p.YunjinguanHp,p.SanyintaiEachHp,p.WangqitaiHp,p.DefenderTroopMultiplier)) return null;
        return new GameConfig {
            MatchDurationSeconds = p.MatchDurationSeconds,
            PrepDurationSeconds = p.PrepDurationSeconds,
            QinglanduHp = p.QinglanduHp, YunjinguanHp = p.YunjinguanHp, SanyintaiEachHp = p.SanyintaiEachHp,
            WangqitaiHp = p.WangqitaiHp, DefenderTroopMultiplier = p.DefenderTroopMultiplier
        };
    }

    public static GameConfig ActiveConfig(GameConfig config)
    {
        int seconds=Timed(config.MatchDurationSeconds)?config.MatchDurationSeconds:1500;
        int prep=Waiting(config.PrepDurationSeconds)?config.PrepDurationSeconds:60;
        var result=Select(new(seconds,prep,config.QinglanduHp,config.YunjinguanHp,
            config.SanyintaiEachHp,config.WangqitaiHp,config.DefenderTroopMultiplier))
            ?? new GameConfig { MatchDurationSeconds=seconds, PrepDurationSeconds=prep };
        result.AttackSpeedEnabled=config.AttackSpeedEnabled;
        result.HeavyStrikeEnabled=config.HeavyStrikeEnabled;
        return result;
    }

    // Require visible glyphs without limiting the alphabet. Preserve proper
    // joiners and accents in the actual name, including emoji sequences. Check
    // reserved words again without whitespace, joiners and decorative marks.
    private static bool Label(string? name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 48) return false;
        var visible = new StringBuilder(name.Length);
        foreach (var c in name.EnumerateRunes())
        {
            if (c == Rune.ReplacementChar || c.Value is '<' or '>' or 0x115F or 0x1160 or
                0x17B4 or 0x17B5 or 0x2800 or 0x3164 or 0xFFA0) return false;
            if (c.Value is 0x200C or 0x200D) continue;
            switch (Rune.GetUnicodeCategory(c))
            {
                case UnicodeCategory.Control:
                case UnicodeCategory.Format:
                case UnicodeCategory.ParagraphSeparator:
                case UnicodeCategory.LineSeparator:
                case UnicodeCategory.OtherNotAssigned:
                    return false;
                case UnicodeCategory.EnclosingMark:
                case UnicodeCategory.NonSpacingMark:
                case UnicodeCategory.SpacingCombiningMark:
                case UnicodeCategory.SpaceSeparator:
                    continue;
            }
            visible.Append(c.ToString());
        }
        string key = visible.ToString();
        return key.Length > 0 && !key.Contains("抽奖") && !key.Contains("盲盒") && !key.Contains("礼盒");
    }

    private static void Rename(GiftRule rule, string name)
    {
        // Older saves derived headcount from the label. Freeze the trusted
        // default before changing text, including during preference migration.
        int perItem = rule.InfantryPerGift;
        rule.GiftName = name.Trim();
        rule.InfantryPerGift = perItem;
    }

    private static bool ShadowsAlias(List<GiftRule> rules, GiftRule candidate) =>
        rules.Exists(other => other != candidate &&
            (string.Equals(GiftRuleNames.PreviousName(other),candidate.GiftName,StringComparison.OrdinalIgnoreCase) ||
             other.Id == "g_parachute" && candidate.GiftName == "墨镜" &&
             string.Equals(other.GiftName,GiftRuleNames.Sunglasses,StringComparison.OrdinalIgnoreCase)));

    // Use the built-in server rules for all quantities, prices, groups,
    // activation conditions and buffs. Retain genuine label aliases and switches.
    public static List<GiftRule> ActiveRules(List<GiftRule> rules)
    {
        var active=BattleEngine.DefaultGiftRules();
        if (rules.Count==0) return active;
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Disable(GiftRule rule)
        {
            int ordinal=names.Count+1;
            string replacement;
            do { replacement="待核对名称 "+ordinal++; } while(!names.Add(replacement));
            Rename(rule,replacement);
            rule.Enabled=false;
        }
        foreach(var rule in active)
        {
            var source=rules.Find(x=>x?.Id==rule.Id);
            string name=source?.GiftName ?? rule.GiftName;
            if (!Label(name) || !names.Add(name.Trim().Normalize()))
            {
                Disable(rule);
                continue;
            }
            Rename(rule,name);
            if (source!=null) rule.Enabled=source.Enabled;
        }
        GiftRuleNames.UpgradeDefaults(active);
        foreach (var rule in active)
            if (ShadowsAlias(active,rule)) Disable(rule);
        return active;
    }

    public static string? Bind(List<GiftBinding> choices, List<GiftRule> existing, out List<GiftRule> rules)
    {
        rules=BattleEngine.DefaultGiftRules();
        if (choices.Count!=rules.Count || choices.Any(c=>c==null || string.IsNullOrWhiteSpace(c.Id) || !Label(c.GiftName)) ||
            choices.Select(c=>c.Id).Distinct(StringComparer.Ordinal).Count()!=rules.Count)
            return "请为每项效果保留一个有效的礼物原名。";
        foreach(var rule in rules)
        {
            var item=choices.Find(c=>c.Id==rule.Id);
            if(item==null)return "礼物清单已改变，请刷新后核对。";
            Rename(rule,item.GiftName);
            rule.Enabled=item.Enabled;
        }
        if (rules.Select(r=>r.GiftName.Normalize()).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=rules.Count)
            return "礼物名称重复，请合并后再保存。";
        var problem=NationBuffRules.PrepareUpdate(rules,existing);
        if (problem!=null) return problem;
        foreach (var rule in rules)
            if (ShadowsAlias(rules,rule)) return "礼物原名和另一项效果的别名重复，请核对。";
        return null;
    }
}
