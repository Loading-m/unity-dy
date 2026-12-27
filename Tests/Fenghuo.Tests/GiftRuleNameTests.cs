using System.Text.Json;
using Fenghuo.Shared.Engine;
using Fenghuo.Shared.Models;
using NUnit.Framework;

namespace Fenghuo.Tests;

// Configuration only. No live or synthetic audience events.
[TestFixture]
public sealed class GiftRuleNameTests
{
    [TestCase("g_heart", "小心心", "小心心", UnitType.Infantry)]
    [TestCase("g_beer", "啤酒", "大啤酒", UnitType.Infantry)]
    [TestCase("g_lollipop", "棒棒糖", "棒棒糖", UnitType.Archer)]
    [TestCase("g_slap", "大嘴巴", "加油鸭", UnitType.Archer)]
    [TestCase("g_parachute", "降落伞", "Thuglife", UnitType.Cavalry)]
    [TestCase("g_guard", "守护盾", "礼花筒", UnitType.ShieldGuard)]
    [TestCase("g_order", "将军令", "热气球", UnitType.General)]
    [TestCase("g_sportscar", "跑车", "跑车", UnitType.General)]
    public void CurrentAndPreviousNamesResolveToSameBuiltIn(string id, string previous, string current, UnitType unit)
    {
        var rules = BattleEngine.DefaultGiftRules();
        var rule = rules.Single(r => r.Id == id);
        Assert.That(rule.Enabled, Is.True);
        Assert.That(rule.GiftName, Is.EqualTo(current));
        Assert.That(rule.UnitType, Is.EqualTo(unit));
        Assert.That(GiftRuleNames.Find(rules, current.ToUpperInvariant()), Is.SameAs(rule));
        Assert.That(GiftRuleNames.Find(rules, previous), Is.SameAs(rule));
    }

    [Test]
    public void HydrationChangesOnlyBuiltInNamesAndIsIdempotent()
    {
        var rules = new List<GiftRule>
        {
            new() { Id = "g_beer", GiftName = "啤酒", Enabled = false, DamageValue = 17 },
            new() { Id = "g_slap", GiftName = "大嘴巴", GateAttack = "Aim", CooldownSeconds = 9 },
            new() { Id = "g_guard", GiftName = "专属护甲", ShieldOrHealValue = 148 }
        };
        var fields = JsonSerializer.SerializeToNode(rules)!.AsArray();
        fields[0]!["GiftName"] = "大啤酒";
        fields[1]!["GiftName"] = "加油鸭";
        var expected = fields.ToJsonString();
        var engine = new BattleEngine();
        engine.HydratePersistentState(new GameConfig(), rules, [], []);
        Assert.That(JsonSerializer.Serialize(engine.GiftRules.Take(3)), Is.EqualTo(expected));
        Assert.That(engine.GiftRules.Skip(3).Select(r => r.Id), Is.EqualTo(new[]{"g_rose", "g_heartstrike", "g_marshal_arts"}));
        Assert.That(engine.GiftRules[0].InfantryPerGift, Is.EqualTo(3));
        Assert.That(engine.GiftRules[1].GateDefense, Is.EqualTo("Timber"));
        Assert.That(GiftRuleNames.Find(engine.GiftRules, "守护盾"), Is.Null);
        engine.UpdateGiftRules(JsonSerializer.Deserialize<List<GiftRule>>(expected)!);
        Assert.That(JsonSerializer.Serialize(engine.GiftRules), Is.EqualTo(expected));
    }

    [Test]
    public void CustomNamesAndDisabledRulesTakePriorityEvenOnConflict()
    {
        var rules = new List<GiftRule>
        {
            new() { Id = "g_parachute", GiftName = "降落伞" },
            new() { Id = "mine", GiftName = "THUGLIFE", Enabled = false },
            new() { Id = "g_beer", GiftName = "大啤酒", InfantryPerGift = 5 },
            new() { Id = "custom", GiftName = "啤酒", Enabled = false }
        };
        var before = JsonSerializer.Serialize(rules);
        GiftRuleNames.UpgradeDefaults(rules);
        Assert.That(JsonSerializer.Serialize(rules), Is.EqualTo(before));
        Assert.That(GiftRuleNames.Find(rules, "Thuglife"), Is.SameAs(rules[1]));
        Assert.That(GiftRuleNames.Find(rules, "啤酒"), Is.SameAs(rules[3]));
        Assert.That(GiftRuleNames.Find(rules, "啤酒杯"), Is.Null);
    }

    [Test]
    public void OnlyLegacyBattleEffectsUseOldLabels()
    {
        var rules = BattleEngine.DefaultGiftRules();
        var beer = rules.Single(r => r.Id == "g_beer");
        var duck = rules.Single(r => r.Id == "g_slap");
        Assert.That(GiftRuleNames.ForBattleCue(beer, "大啤酒", "SpawnTroop"), Is.EqualTo("啤酒"));
        Assert.That(GiftRuleNames.ForBattleCue(duck, "加油鸭", "ArrowRain"), Is.EqualTo("大嘴巴"));
        Assert.That(GiftRuleNames.ForBattleCue(duck, "加油鸭", "GateVolley"), Is.EqualTo("加油鸭"));
        Assert.That(GiftRuleNames.ForBattleCue(beer, "鲜花", "SpawnTroop"), Is.EqualTo("鲜花"));
        Assert.That(duck.GiftName, Is.EqualTo("加油鸭"));
    }

    [TestCase("Thuglife", "CavalryCharge", "墨镜 · 骑兵冲阵")]
    [TestCase("THUGLIFE", "CavalryCharge", "墨镜 · 骑兵冲阵")]
    [TestCase("降落伞", "CavalryCharge", "墨镜 · 骑兵冲阵")]
    [TestCase("Thuglife", "GiftSalute", "墨镜")]
    [TestCase("Thuglife", "SpawnTroop", "墨镜")]
    [TestCase("Thuglife", null, "墨镜")]
    public void AudienceLabelPreservesPlatformNameAndCue(string name, string? action, string expected)
    {
        var rules = BattleEngine.DefaultGiftRules();
        var rule = GiftRuleNames.Find(rules, name)!;
        Assert.That(GiftRuleNames.ForAudience(rule, name, action), Is.EqualTo(expected));
        Assert.That(GiftRuleNames.ForBattleCue(rule, name, action ?? ""), Is.EqualTo(name));
        Assert.That(rule.GiftName, Is.EqualTo("Thuglife"));
        Assert.That(rule.UnitType, Is.EqualTo(UnitType.Cavalry));
        Assert.That(GiftRuleNames.Find(rules, "墨镜 · 骑兵冲阵"), Is.Null);
    }

    [Test]
    public void OtherCavalryLabelsKeepTheirNames()
    {
        var rules = BattleEngine.DefaultGiftRules();
        var (band, automatic) = new GiftBands().Resolve(rules, "未配置", 99);
        Assert.That(automatic, Is.True);
        Assert.That(GiftRuleNames.ForAudience(band!, "未配置", "CavalryCharge"), Is.EqualTo("未配置"));
        var custom = new GiftRule { Id = "custom", GiftName = "降落伞", UnitType = UnitType.Cavalry };
        Assert.That(GiftRuleNames.ForAudience(custom, "降落伞", "CavalryCharge"), Is.EqualTo("降落伞"));
    }
}
