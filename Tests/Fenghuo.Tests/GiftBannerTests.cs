using System.Text.Json;
using Fenghuo.Shared.Engine;
using Fenghuo.Shared.Models;
using Fenghuo.Shared.Protocol;
using NUnit.Framework;

namespace Fenghuo.Tests;

// Compare the two settings on independent in-memory engines, never a room or a running game.
[TestFixture]
public sealed class GiftBannerTests
{
    [Test]
    public void NewRulesStartVisibleAndStoredChoicesAndOldCuesSurvive()
    {
        var saved = BattleEngine.DefaultGiftRules();
        Assert.That(saved.All(r => r.TriggerBroadcast), Is.True);
        Assert.That(new GiftRule().TriggerBroadcast, Is.True);
        saved.Single(r => r.Id == "g_beer").TriggerBroadcast = false;
        var engine = new BattleEngine();
        engine.HydratePersistentState(new GameConfig(),
            JsonSerializer.Deserialize<List<GiftRule>>(JsonSerializer.Serialize(saved))!, [], []);
        Assert.That(engine.GiftRules.Where(r => !r.TriggerBroadcast).Select(r => r.Id), Is.EqualTo(new[]{"g_beer"}));
        Assert.That(JsonSerializer.Deserialize<VisualActionEvent>("{}")!.SuppressGiftBanner, Is.False);
    }

    [TestCase("preparation", "g_beer", "GiftSalute", "gift_prep")]
    [TestCase("cooldown", "g_order", "GiftSalute", "gift_attack")]
    [TestCase("guard", "g_guard", "ShieldDome", "gift_guard")]
    [TestCase("joint", "g_beer", "SpawnTroop", "gift_defense")]
    [TestCase("seal", "g_lollipop", "ArrowRain", "seal_support")]
    [TestCase("without_field", "g_beer", "SpawnTroop", null)]
    [TestCase("gate_attack", "g_lollipop", "GateAim", null)]
    [TestCase("gate_defense", "g_lollipop", "GateStone", "gift_defense")]
    [TestCase("general", "g_order", "GeneralEntrance", "gift_attack")]
    [TestCase("infantry", "g_beer", "SpawnTroop", "gift_attack")]
    public void SwitchOnlyChangesBanner(string scenario, string id, string action, string? report)
    {
        var mode = scenario switch
        {
            "seal" => GameModeType.FourSeals, "joint" => GameModeType.OneSiegeThree,
            _ => GameModeType.DualAlliance
        };
        VisualActionEvent Resolve(bool visible)
        {
            var engine = new BattleEngine();
            if (scenario == "without_field") engine.EnableFieldAuthority();
            engine.StartNewMatch(mode, skipPrep: scenario != "preparation");
            var user = new EventUser { Id = "fixture", Nickname = "观测" };
            var rule = engine.GiftRules.Single(r => r.Id == id);
            rule.TriggerBroadcast = visible;
            var nation = scenario is "gate_defense" or "joint" ? "赵" : "齐";
            Assert.That(engine.ProcessUnifiedEvent(new UnifiedEvent { User = user, Content = nation }, true).Accepted, Is.True);
            if (scenario.StartsWith("gate_")) engine.AdjustStrongholdHp("qinglandu", 0);
            for (int i = 0; i < (scenario == "cooldown" ? 2 : 1); i++)
                Assert.That(engine.ProcessUnifiedEvent(new UnifiedEvent
                {
                    User = user, Type = "gift", Timestamp = 1_900_000_000_000L + i,
                    Gift = new GiftPayload { GiftName = rule.GiftName, RepeatCount = 1 }
                }, true).Accepted, Is.True);
            var s = engine.GetSnapshot();
            var cue = s.RecentVisualEvents.Last(a => a.GiftCount > 0);
            Assert.That(cue.ActionType, Is.EqualTo(action));
            Assert.That(cue.SuppressGiftBanner, Is.EqualTo(!visible));
            if (!visible) Assert.That(cue.BannerText, Is.Null);
            if (report != null) Assert.That(s.RecentReports.Any(r => r.EventType == report), Is.True);
            Assert.That(JsonSerializer.SerializeToElement(cue, new JsonSerializerOptions(JsonSerializerDefaults.Web))
                .GetProperty("suppressGiftBanner").GetBoolean(), Is.EqualTo(!visible));
            return cue;
        }
        var a = Resolve(true);
        var b = Resolve(false);
        Assert.That((a.GiftName, a.GiftDisplayName, a.UserUid, a.NationId, a.ActionType, a.TargetStrongholdId),
            Is.EqualTo((b.GiftName, b.GiftDisplayName, b.UserUid, b.NationId, b.ActionType, b.TargetStrongholdId)));
        Assert.That((a.GiftCount, a.InfantryCount, a.Amount, a.MoraleGain, a.UnitType, a.Lane),
            Is.EqualTo((b.GiftCount, b.InfantryCount, b.Amount, b.MoraleGain, b.UnitType, b.Lane)));
        if (scenario == "infantry") Assert.That(b.InfantryCount, Is.EqualTo(3));
        if (scenario == "general") Assert.That(b.MoraleGain, Is.EqualTo(30));
    }
}
