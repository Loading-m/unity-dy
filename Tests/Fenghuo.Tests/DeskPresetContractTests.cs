using System.Text.Json;
using Fenghuo.Server.Services;
using Fenghuo.Shared.Engine;
using Fenghuo.Shared.Models;
using Fenghuo.Shared.Protocol;
using NUnit.Framework;

namespace Fenghuo.Tests;

[TestFixture]
public sealed class DeskPresetContractTests
{
    private static T? Read<T>(string json) where T:class
    {
        using var document = JsonDocument.Parse(json);
        return DeskPresets.Read<T>(document.RootElement);
    }

    private const string Normal = """
        {"matchDurationSeconds":1500,"prepDurationSeconds":60,"qinglanduHp":1000,"yunjinguanHp":1000,
        "sanyintaiEachHp":800,"wangqitaiHp":3000,"defenderTroopMultiplier":1.25}
        """;

    private static List<GiftBinding> Choices() => BattleEngine.DefaultGiftRules()
        .Select(x => new GiftBinding(x.Id,x.GiftName,x.Enabled)).ToList();

    private static string? Rename(string id, string name, out List<GiftRule> built)
    {
        var picks = Choices();
        var index = picks.FindIndex(x => x.Id == id);
        picks[index] = picks[index] with { GiftName = name };
        return DeskPresets.Bind(picks,BattleEngine.DefaultGiftRules(),out built);
    }

    [Test]
    public void EveryEditorFieldIsRequiredOnlyOnceWithItsExactType()
    {
        Assert.That(DeskPresets.Select(Read<DifficultySelection>(Normal)!), Is.Not.Null);
        foreach (var draft in new[] {
            Normal.Replace("\"prepDurationSeconds\":60,",""),
            Normal.Replace("60,","60,\"prepDurationSeconds\":0,"),
            Normal.Replace("60,","60,\"PrepDurationSeconds\":30,"),
            Normal.Replace("1500","\"1500\""),
            Normal.Replace("1500,","1500,\"comboMultiplier\":2,")
        }) Assert.That(Read<DifficultySelection>(draft), Is.Null, draft);

        Assert.That(Read<List<GiftBinding>>("""[{"id":"item","giftName":"测试","enabled":false}]""")![0].Enabled, Is.False);
        foreach (var draft in new[] {
            """[{"id":"item","giftName":"测试"}]""",
            """[{"id":"item","giftName":"测试","enabled":true,"enabled":false}]""",
            """[{"id":"item","giftName":"测试","Enabled":false}]""",
            """[{"id":"item","giftName":null,"enabled":true}]""",
            """[{"id":"item","giftName":"测试","enabled":true,"cooldownSeconds":3}]"""
        }) Assert.That(Read<List<GiftBinding>>(draft), Is.Null, draft);
    }

    [TestCase("\u200B")]
    [TestCase("\u3164")]
    [TestCase("\u2800")]
    [TestCase("\u200D\uFE0F")]
    [TestCase("水\u202e云")]
    [TestCase("换行\n")]
    [TestCase("盲\u200d盒")]
    [TestCase("墨镜")]
    [TestCase("降落伞")]
    [TestCase("啤酒")]
    [TestCase("大嘴巴")]
    public void InvisibleOrAmbiguousLabelsFailClosed(string label)
    {
        Assert.That(Rename("g_heart", label, out _), Is.Not.Null);
        var saved=BattleEngine.DefaultGiftRules();
        saved[0].GiftName=label;
        var migrated=DeskPresets.ActiveRules(saved);
        Assert.That(migrated[0].Enabled, Is.False);
        Assert.That(migrated.Select(r => r.GiftName).Distinct().Count(), Is.EqualTo(migrated.Count));
    }

    [TestCase("麦浪")]
    [TestCase("Café du matin")]
    [TestCase("العنقاء")]
    [TestCase("मोरपंख")]
    [TestCase("青空🌸")]
    [TestCase("🎖️👩‍🚀")]
    public void LabelChangesKeepTheInitialTroopCountInTheEditorAndMigration(string label)
    {
        Assert.That(Rename("g_beer",label,out var selected), Is.Null);
        var named = selected.Single(r => r.Id == "g_beer");
        Assert.That((named.GiftName,named.InfantryPerGift), Is.EqualTo((label,3)));
        named.InfantryPerGift = 6;
        named.DamageValue = 50000;
        var rebuilt = DeskPresets.ActiveRules(selected).Single(r => r.Id == "g_beer");
        Assert.That((rebuilt.GiftName,rebuilt.InfantryPerGift,rebuilt.DamageValue), Is.EqualTo((label,3,8)));
    }

    [TestCase("g_order","跑车","热气球","GeneralEntrance")]
    [TestCase("g_lollipop","大嘴巴","棒棒糖","ArrowRain")]
    [TestCase("g_lollipop","加油鸭","棒棒糖","ArrowRain")]
    public void TakingAnotherDisplayNameNeverTakesItsCombatVariant(
        string id, string name, string key, string action)
    {
        var rule = BattleEngine.DefaultGiftRules().Single(r => r.Id == id);
        rule.GiftName = name;
        Assert.That(GiftRuleNames.ForBattleCue(rule,name,action), Is.EqualTo(key));
        Assert.That(GiftRuleNames.ForAudience(rule,name,action), Is.EqualTo(name));
    }

    [TestCase("g_sportscar","飞霞","跑车","GeneralEntrance")]
    [TestCase("g_order","白驹","白驹","GeneralEntrance")]
    [TestCase("g_slap","火羽","大嘴巴","ArrowRain")]
    [TestCase("g_lollipop","雁翎","雁翎","ArrowRain")]
    public void IdentitySelectsTheBattleCueWhileTheViewerSeesTheEditedLabel(
        string id, string label, string cue, string action)
    {
        Assert.That(Rename(id,label,out var rules), Is.Null);
        var game = new BattleEngine();
        game.EnableRuntimeFieldClock();
        game.SelectLiveSource("dyhub",1,"603");
        game.UpdateGiftRules(rules);
        var person = new EventUser { Id="unit-test",Nickname="观众" };
        game.ProcessUnifiedEvent(new UnifiedEvent { AdapterId="dyhub", RoomId="603", User=person, Content="齐" });
        game.ForceStartFighting();
        var packet = new UnifiedEvent { AdapterId="dyhub", RoomId="603", Type="gift", User=person,
            Gift=new() { GiftName=label } };
        var decision = game.ProcessUnifiedEvent(packet);
        Assert.That(decision.Accepted && decision.CheerRecorded);
        var snapshot = game.GetSnapshot();
        var visual = snapshot.RecentVisualEvents.Single(x => x.GiftCount > 0);
        Assert.That((visual.GiftName,visual.GiftDisplayName,visual.ActionType),Is.EqualTo((cue,label,action)));
        Assert.That(packet.Gift.GiftName,Is.EqualTo(label));
        Assert.That(rules.Single(r=>r.Id==id).GiftName,Is.EqualTo(label));
        Assert.That(snapshot.RecentReports.Any(r => r.Message.Contains(label)), Is.True);
        var n = snapshot.Nations.Single(n=>n.Id==NationId.Qi);
        var pending = action=="GeneralEntrance"?n.PendingSorties:n.PendingCommands;
        Assert.That(pending.Single().GiftDisplayName, Is.EqualTo(label));
    }
}
