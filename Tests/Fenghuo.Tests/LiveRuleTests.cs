using Fenghuo.Shared.Engine;
using Fenghuo.Shared.Models;
using NUnit.Framework;

namespace Fenghuo.Tests;

// Scalar policy checks and configuration only. No viewer event construction or delivery.
[TestFixture]
public sealed class LiveRuleTests
{
    [TestCase(true)]
    [TestCase(false)]
    public void RoomSelectionNeedsNoMembershipOrHostBinding(bool enableGiftBands)
    {
        var engine = new BattleEngine(enableGiftBands);
        engine.SelectLiveSource("dyhub", 2, "10");
        engine.SelectLiveSource("dyhub", 3, "11");
        Assert.That(engine.GiftBandsEnabled, Is.EqualTo(enableGiftBands));
        Assert.That(engine.Deduplicator.ActiveConnectionEpoch, Is.EqualTo(3));
        for (int i = 0; i < 180; i++) engine.TickOneSecond();
        Assert.That(engine.GetAllPlayers(), Is.Empty);
        Assert.That(engine.Phase, Is.EqualTo(BattlePhase.Preparing));
        Assert.That(engine.RemainingSeconds, Is.EqualTo(60));
        Assert.That(engine.GetSnapshot().Nations.Sum(n => n.ActivePlayers), Is.Zero);
    }

    [Test]
    public void PriceTableIsContinuousAndUsesOnlyOriginalBalance()
    {
        var names = new[] { "g_heart", "g_beer", "g_lollipop", "g_slap", "g_parachute", "g_guard", "g_order", "g_sportscar" };
        var rules = BattleEngine.DefaultGiftRules();
        var bands = new GiftBands();
        Assert.That(GiftBands.All.Select(x => x.RuleId), Is.EqualTo(names));
        Assert.That(GiftBands.All.Select(x => x.MinDiamonds), Is.EqualTo(new[] { 0, 2, 9, 15, 99, 199, 520, 1200 }));
        for (var i = 0; i < GiftBands.All.Count; ++i)
        {
            var band = GiftBands.All[i];
            var last = i == names.Length - 1 ? int.MaxValue : GiftBands.All[i + 1].MinDiamonds - 1;
            Assert.That(band.MaxDiamonds ?? int.MaxValue, Is.EqualTo(last));
            var original = rules.Single(r => r.Id == band.RuleId);
            foreach (var price in new[] { band.MinDiamonds, last })
            {
                var (rule, automatic) = bands.Resolve(rules, "未配置", price);
                Assert.That(automatic, Is.True);
                Assert.That(rule!.Id, Is.EqualTo(band.RuleId));
                Assert.That(rule.UnitType, Is.EqualTo(original.UnitType));
                Assert.That(rule.InfantryPerGift, Is.EqualTo(original.InfantryPerGift));
                Assert.That(rule.DamageValue, Is.EqualTo(original.DamageValue));
                Assert.That(rule.MeritValue, Is.EqualTo(original.MeritValue));
                Assert.That(rule.CooldownSeconds, Is.EqualTo(original.CooldownSeconds));
                Assert.That(rule.InstantClearOption, Is.False);
                Assert.That(rule.GateDefense, Is.EqualTo("Standard"));
                Assert.That(rule.GateAttack, Is.EqualTo("Standard"));
            }
        }
    }

    [Test]
    public void ExactAliasesAndDisabledRulesTakePriorityWithoutLeakingOverrides()
    {
        var rules = BattleEngine.DefaultGiftRules();
        var bands = new GiftBands();
        var beer = rules.Single(r => r.Id == "g_beer");
        beer.InfantryPerGift = 6;
        Assert.That(bands.Resolve(rules, "大啤酒", 1200), Is.EqualTo((beer, false)));
        Assert.That(bands.Resolve(rules, "啤酒", 0), Is.EqualTo((beer, false)));
        Assert.That(bands.Resolve(rules, "未配置", 2).Rule!.InfantryPerGift, Is.EqualTo(3));
        beer.Enabled = false;
        Assert.That(bands.Resolve(rules, "大啤酒", 1200).Rule, Is.Null);
        Assert.That(bands.Resolve(rules, "啤酒", 0).Rule, Is.Null);
        Assert.That(bands.Resolve(rules, "未配置", -1).Rule, Is.Null);
        rules.ForEach(r => r.Enabled = false);
        Assert.That(bands.Resolve(rules, "未配置", 1200).Rule, Is.Null);
    }
}
