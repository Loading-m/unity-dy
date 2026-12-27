using System.Text.Json;
using Fenghuo.Server.Hubs;
using Fenghuo.Server.Services;
using Fenghuo.Server.Storage;
using Fenghuo.Shared.Engine;
using Fenghuo.Shared.Models;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace Fenghuo.Tests;

// Only a temporary database and unstarted service objects. No player, event
// or network is required to upgrade and validate the local catalog.
[TestFixture]
public sealed class NationBuffRuleTests
{
    private static List<GiftRule> OriginalEight() =>
        BattleEngine.DefaultGiftRules().Where(r => !NationBuffRules.IsReserved(r)).ToList();
    private static GiftRule Rose(List<GiftRule> rules) => rules.Single(r => r.Id == "g_rose");
    private static GiftRule Heart(List<GiftRule> rules) => rules.Single(r => r.Id == "g_heartstrike");
    private static List<GiftRule> Copy(List<GiftRule> rules) =>
        JsonSerializer.Deserialize<List<GiftRule>>(JsonSerializer.Serialize(rules))!;

    [Test]
    public void OldDatabaseRetainsItsMappingsAcrossSaveRestartAndRestore()
    {
        var dir = Directory.CreateTempSubdirectory("fh-gift-catalog-");
        try
        {
            var repo = new FenghuoRepository(dir.FullName);
            BattleRuntimeService Open() => new(repo, new BattleWebSocketHub(), NullLogger<BattleRuntimeService>.Instance);
            var old = OriginalEight();
            Assert.That(old.Count, Is.EqualTo(8));
            old[1].Enabled = false;
            old[2].GiftName = "自选礼物";
            old[3].TriggerBroadcast = false;
            repo.SaveGiftRules(old);
            var backup = repo.CreateBackup("older");
            using (var runtime = Open())
            {
                var loaded = runtime.Engine.GiftRules;
                Assert.That(loaded.Count, Is.EqualTo(11));
                Assert.That(JsonSerializer.Serialize(loaded.Take(8)), Is.EqualTo(JsonSerializer.Serialize(old)));
                Assert.That(repo.LoadGiftRules().Count, Is.EqualTo(11));
                var draft = Copy(loaded);
                Rose(draft).Enabled = false;
                Heart(draft).GiftName = "改名强击";
                Assert.That(runtime.SaveGiftRules(draft), Is.EqualTo(((string?)null, true)));
                Assert.That(runtime.Engine.Config.AttackSpeedEnabled, Is.False);
                Assert.That(runtime.Engine.Config.HeavyStrikeEnabled, Is.True);
                // A stale configuration form cannot silently restore a switched-off rule.
                runtime.Engine.UpdateConfig(new GameConfig { AttackSpeedEnabled = true, HeavyStrikeEnabled = false });
                Assert.That(runtime.Engine.Config.AttackSpeedEnabled, Is.False);
                Assert.That(runtime.Engine.Config.HeavyStrikeEnabled, Is.True);
                var eightOnly = Copy(old);
                Assert.That(runtime.SaveGiftRules(eightOnly).Error, Is.Null);
                Assert.That(eightOnly.Count, Is.EqualTo(11));
                Assert.That(Rose(eightOnly).Enabled, Is.False);
                Assert.That(Heart(eightOnly).GiftName, Is.EqualTo("改名强击"));
            }
            using var reopened = Open();
            Assert.That(reopened.Engine.GiftRules.Count, Is.EqualTo(11));
            Assert.That(Rose(reopened.Engine.GiftRules).Enabled, Is.False);
            Assert.That(reopened.Engine.Config.AttackSpeedEnabled, Is.False);
            Assert.That(Heart(reopened.Engine.GiftRules).GiftName, Is.EqualTo("改名强击"));
            var result = reopened.RestoreWhenIdle(backup, reopened.Engine.BattleId);
            Assert.That(result.Ok, Is.True, result.Message);
            Assert.That(repo.LoadGiftRules().Count, Is.EqualTo(11));
            Assert.That(Heart(reopened.Engine.GiftRules).GiftName, Is.EqualTo("比心"));
            Assert.That(reopened.Engine.GiftRules[1].Enabled, Is.False);
            Assert.That(reopened.Engine.GiftRules[2].GiftName, Is.EqualTo("自选礼物"));
        }
        finally { dir.Delete(recursive:true); }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void CustomNamesKeepPriorityAndRequireAnExplicitDistinctMapping(bool enabled)
    {
        var rules = OriginalEight();
        var custom = rules[0];
        custom.Enabled = enabled;
        custom.GiftName = "玫瑰";
        var config = new GameConfig { HeavyStrikeEnabled = false };
        NationBuffRules.UpgradeSaved(rules, config);
        Assert.That(rules.Count, Is.EqualTo(11));
        Assert.That(GiftRuleNames.Find(rules, "玫瑰"), Is.SameAs(custom));
        Assert.That(custom.Enabled, Is.EqualTo(enabled));
        Assert.That(Rose(rules).Enabled, Is.False);
        Assert.That(Heart(rules).Enabled, Is.False);
        var before = JsonSerializer.Serialize(rules);
        NationBuffRules.UpgradeSaved(rules, new GameConfig());
        Assert.That(JsonSerializer.Serialize(rules), Is.EqualTo(before));
        var next = Copy(rules);
        Rose(next).Enabled = true;
        Assert.That(NationBuffRules.PrepareUpdate(next, rules), Is.Not.Null);
        Rose(next).GiftName = "云中花";
        Assert.That(NationBuffRules.PrepareUpdate(next, rules), Is.Null);
    }

    [TestCase("duplicate")]
    [TestCase("alias")]
    [TestCase("role")]
    [TestCase("other")]
    [TestCase("guard")]
    public void AmbiguousOrMixedEffectsFailValidation(string kind)
    {
        var original = BattleEngine.DefaultGiftRules();
        var draft = Copy(original);
        switch (kind)
        {
            case "duplicate": Rose(draft).GiftName = " 比心 "; break;
            case "alias": Heart(draft).GiftName = "墨镜"; break;
            case "role": Rose(draft).UnitType = UnitType.Cavalry; break;
            case "other": draft[0].UnitType = UnitType.HeavyStrike; break;
            case "guard": Heart(draft).Tier = GiftTier.Guard; break;
        }
        Assert.That(NationBuffRules.PrepareUpdate(draft, original), Is.Not.Null);
        Assert.That(JsonSerializer.Serialize(original), Is.EqualTo(JsonSerializer.Serialize(BattleEngine.DefaultGiftRules())));
    }

    [Test]
    public void TimedRulesCannotAcquireObjectivePointsOrWallCommands()
    {
        var rules = BattleEngine.DefaultGiftRules();
        foreach (var r in rules.Where(NationBuffRules.IsReserved))
        {
            r.DamageValue = 120;
            r.ShieldOrHealValue = 320;
            r.InstantClearOption = true;
            r.GateAttack = "Aim";
            r.GateDefense = "Timber";
        }
        Assert.That(NationBuffRules.PrepareUpdate(rules, []), Is.Null);
        foreach (var r in rules.Where(NationBuffRules.IsReserved))
        {
            Assert.That((r.DamageValue, r.ShieldOrHealValue, r.InstantClearOption), Is.EqualTo((0,0,false)));
            Assert.That((r.GateAttack, r.GateDefense), Is.EqualTo(("Standard","Standard")));
            Assert.That((r.Enabled, r.MeritValue, r.CooldownSeconds), Is.EqualTo(r.Id == NationBuffRules.MarshalId ? (true,400,0) : (true,5,5)));
        }
    }
}
