using Fenghuo.Shared.Engine;
using Fenghuo.Shared.Models;
using Fenghuo.Shared.Protocol;
using NUnit.Framework;

namespace Fenghuo.Tests;

// Engine fixtures only. No network, live room, or persistent viewer state.
[TestFixture]
public sealed class GiftDispatchTests
{
    private readonly EventUser user = new() { Id = "local_rule", Nickname = "云骑" };
    private BattleEngine engine = null!;

    [SetUp]
    public void Reset() => engine = new BattleEngine();

    private EventIngestionDecision Dispatch(string? name, long time = 1_800_000_000_000)
    {
        var ev = new UnifiedEvent
        {
            Type = "gift", User = user, Timestamp = time,
            Gift = name is null ? null : new GiftPayload { GiftName = name, RepeatCount = 1 }
        };
        var result = engine.ProcessUnifiedEvent(ev, bypassAdapterCheck: true);
        Assert.That(ev.Gift?.GiftName, Is.EqualTo(name), "Do not mutate the source combo key");
        return result;
    }

    private VisualActionEvent Last => engine.GetSnapshot().RecentVisualEvents.Last();

    [TestCase(null, "invalid_gift")]
    [TestCase("  ", "invalid_gift")]
    [TestCase("未列名", "gift_unmapped")]
    [TestCase("墨镜 · 骑兵冲阵", "gift_unmapped")]
    [TestCase("热气球", "gift_disabled")]
    [TestCase("将军令", "gift_disabled")]
    [TestCase("墨镜", "gift_disabled")]
    public void RejectedGiftsNeverRecruitAViewerOrTriggerAFallback(string? name, string reason)
    {
        foreach (var rule in engine.GiftRules.Where(r => r.Id is "g_order" or "g_parachute"))
            rule.Enabled = false;
        var decision = Dispatch(name);
        Assert.That(decision.Accepted, Is.False);
        Assert.That(decision.Reason, Is.EqualTo(reason));
        Assert.That(decision.EffectiveGiftDelta, Is.Zero);
        engine.TickOneSecond();
        Assert.That(engine.RemainingSeconds, Is.EqualTo(engine.Config.PrepDurationSeconds));
        Assert.That(engine.GetAllPlayers(), Is.Empty);
        Assert.That(engine.GetSnapshot().RecentVisualEvents, Is.Empty);
    }

    [Test]
    public void ChineseAliasUsesTheBuiltInCavalryCueAndSharesItsCooldown()
    {
        engine.ForceStartFighting();
        Assert.That(Dispatch(" 墨镜 ").Accepted, Is.True);
        Assert.That(Last.ActionType, Is.EqualTo("CavalryCharge"));
        Assert.That(Last.GiftName, Is.EqualTo("Thuglife"));
        Assert.That(Last.GiftDisplayName, Is.EqualTo("墨镜 · 骑兵冲阵"));
        Assert.That(Dispatch("Thuglife").Accepted, Is.True);
        Assert.That(Last.ActionType, Is.EqualTo("GiftSalute"));
        Assert.That(Last.GiftDisplayName, Is.EqualTo("墨镜"));
        Assert.That(engine.GiftRules.Single(r => r.Id == "g_parachute").GiftName, Is.EqualTo("Thuglife"));
    }

    [Test]
    public void ExplicitRenameAndDisabledExactRuleTakePriorityOverTheAlias()
    {
        engine.ForceStartFighting();
        var cavalry = engine.GiftRules.Single(r => r.Id == "g_parachute");
        cavalry.GiftName = "云中骑";
        Assert.That(Dispatch("墨镜").Reason, Is.EqualTo("gift_unmapped"));
        Assert.That(Dispatch("Thuglife").Reason, Is.EqualTo("gift_unmapped"));
        Assert.That(Dispatch("降落伞").Reason, Is.EqualTo("gift_unmapped"));
        Assert.That(Dispatch("云中骑").Accepted, Is.True);
        Assert.That(Last.ActionType, Is.EqualTo("CavalryCharge"));
        cavalry.GiftName = "Thuglife";
        var custom = engine.GiftRules.Single(r => r.Id == "g_lollipop");
        custom.GiftName = "墨镜";
        custom.Enabled = false;
        Assert.That(Dispatch("墨镜").Reason, Is.EqualTo("gift_disabled"));
        custom.Enabled = true;
        Assert.That(Dispatch("墨镜").Accepted, Is.True);
        Assert.That(Last.ActionType, Is.EqualTo("ArrowRain"));
        Assert.That(Last.GiftName, Is.EqualTo("墨镜"));
    }

    [TestCase("热气球", "GeneralEntrance")]
    [TestCase("跑车", "GeneralEntrance")]
    [TestCase("墨镜", "CavalryCharge")]
    [TestCase("礼花筒", "ShieldDome")]
    public void SalutingDuringPrepOrPauseDoesNotConsumeTheFirstCombatAction(string name, string action)
    {
        Assert.That(Dispatch(name).Accepted, Is.True);
        Assert.That(Last.ActionType, Is.EqualTo("GiftSalute"));
        engine.ForceStartFighting();
        engine.PauseMatch();
        Assert.That(Dispatch(name).Accepted, Is.True);
        Assert.That(Last.ActionType, Is.EqualTo("GiftSalute"));
        engine.ResumeMatch();
        Assert.That(Dispatch(name).Accepted, Is.True);
        Assert.That(Last.ActionType, Is.EqualTo(action));
        Assert.That(Last.MoraleGain, Is.EqualTo(action == "GeneralEntrance" ? 30 : 0));
        Assert.That(Dispatch(name).Accepted, Is.True);
        Assert.That(Last.ActionType, Is.EqualTo("GiftSalute"));
        Assert.That(Last.MoraleGain, Is.Zero);
    }
}
