using System.Text.Json;
using Fenghuo.Server.Hubs;
using Fenghuo.Server.Services;
using Fenghuo.Server.Storage;
using Fenghuo.Shared.Engine;
using Fenghuo.Shared.Models;
using Fenghuo.Shared.Protocol;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace Fenghuo.Tests;

[TestFixture]
public sealed class MarshalSkillTests
{
    private BattleEngine battle = null!;
    private int serial;
    private GiftRule Rule => battle.GiftRules.Single(x => x.Id == NationBuffRules.MarshalId);
    private VisualActionEvent Last => battle.GetSnapshot().RecentVisualEvents.Last(x => x.GiftCount > 0);

    [SetUp]
    public void Start() => battle = new();
    private void Join(string id = "齐") => Assert.That(battle.ProcessUnifiedEvent(new UnifiedEvent
    {
        User = new EventUser { Id = id }, Content = id
    },true).Accepted, Is.True);
    private EventIngestionDecision Charge(string id = "齐", int count = 1, string? combo = null,
        string name = GiftRuleNames.Carnival) => battle.ProcessUnifiedEvent(new UnifiedEvent
    {
        Type = "gift", EventId = $"charge-{++serial}", Timestamp = 1_920_000_000_000 + serial,
        User = new EventUser { Id = id, Nickname = "校验" },
        Gift = new GiftPayload { GiftName = name, GroupId = combo ?? string.Empty, RepeatCount = count, ComboCount = count }
    },true);

    [TestCase(GameModeType.DuelSiege)]
    [TestCase(GameModeType.DualAlliance)]
    [TestCase(GameModeType.ThreeSiegeOne)]
    [TestCase(GameModeType.OneSiegeThree)]
    [TestCase(GameModeType.FourSeals)]
    [TestCase(GameModeType.DiplomacyWar)]
    public void OneIndependentChargePerDeltaButNoSummonDamageOrPower(GameModeType mode)
    {
        battle.Config.ComboMultiplier = 4;
        battle.StartNewMatch(mode,skipPrep:true);
        Assert.That(Charge().Reason, Is.EqualTo("gift_requires_nation"));
        Assert.That(battle.GetAllPlayers(), Is.Empty);
        Join();
        Join("赵");
        var original = JsonSerializer.Serialize(battle.GetSnapshot().Strongholds);
        // Stale or malformed fields cannot turn this rule into a siege shortcut.
        Rule.DamageValue = 99999;
        Rule.ShieldOrHealValue = 99999;
        Rule.InstantClearOption = true;
        Rule.GateDefense = "Stone";
        Rule.TriggerBroadcast = false;
        Assert.That(Charge(combo:"same").Accepted, Is.True);
        Assert.That((Last.GiftName,Last.GiftDisplayName), Is.EqualTo(("嘉年华","嘉年华 · 主将绝技")));
        Assert.That((Last.GiftCount,Last.Amount), Is.EqualTo((1,1)));
        Assert.That(Charge(combo:"same").Accepted, Is.False);
        Assert.That(Charge(count:3,combo:"same").EffectiveGiftDelta, Is.EqualTo(2));
        Assert.That((Last.GiftCount,Last.Amount), Is.EqualTo((2,2)));
        Assert.That(Charge(count:14,combo:"same").EffectiveGiftDelta, Is.EqualTo(11));
        Assert.That((Last.GiftCount,Last.Amount,Last.MarshalGranted), Is.EqualTo((11,11,14L)));
        Assert.That(Charge("赵").Accepted, Is.True);
        Assert.That(Charge("赵").Accepted, Is.True);
        var orders = battle.GetSnapshot().RecentVisualEvents.Where(x => x.GiftCount > 0).ToArray();
        Assert.That(orders.Length, Is.EqualTo(5));
        Assert.That(orders.All(x=>x.ActionType=="MarshalSkill" && x.UnitType==UnitType.MarshalSkill &&
            x.InfantryCount == 0 && x.MoraleGain == 0 && x.SuppressGiftBanner &&
            x.BannerText == null && string.IsNullOrEmpty(x.TargetStrongholdId)));
        Assert.That(battle.GetSnapshot().Nations.All(n => n.MatchDefense == 0 && n.MatchDamage == 0 &&
            n.Morale == 0 && n.GuardSeconds == 0 && n.SealScore == 0 && n.WarDrumEnergy == 0));
        Assert.That(JsonSerializer.Serialize(battle.GetSnapshot().Strongholds), Is.EqualTo(original));
        Assert.That(battle.GetAllPlayers().Single(p=>p.Uid == "齐").MatchMerit, Is.EqualTo(10 + 14 * 400));
    }

    [Test]
    public void PreparationAndPauseBankChargesUntilTheGeneralCanFight()
    {
        Join();
        Assert.That(Charge().Accepted);
        Assert.That((Last.ActionType, Last.GiftDisplayName, Last.Amount), Is.EqualTo(("MarshalSkill","嘉年华 · 主将绝技",1)));
        Assert.That(battle.GetAllReports().Last().Message, Does.Contain("存入1招"));
        battle.ForceStartFighting();
        battle.PauseMatch();
        Assert.That(Charge().Accepted);
        Assert.That(Last.MarshalGranted, Is.EqualTo(2L));
        battle.ResumeMatch();
        Assert.That(Charge().Accepted);
        Assert.That(Last.ActionType, Is.EqualTo("MarshalSkill"));
        Assert.That(Last.MarshalGranted, Is.EqualTo(3L));
        battle.StartNewMatch(GameModeType.DuelSiege,skipPrep:true);
        Assert.That(Charge().Reason, Is.EqualTo("gift_requires_nation"));
        Assert.That(battle.GetSnapshot().RecentVisualEvents, Is.Empty);
        Assert.That(battle.GetSnapshot().Nations.All(n => n.MarshalGranted == 0 && n.MarshalNext == null));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void RenamingAndDisablingCannotFallThroughToAutomaticPriceBands(bool useBands)
    {
        battle = new BattleEngine(enableGiftBands:useBands);
        Rule.GiftName = "自定绝技";
        Join(); battle.ForceStartFighting();
        Assert.That(Charge().Accepted, Is.False);
        Assert.That(Charge(name:"自定绝技").Accepted);
        Assert.That(Last.GiftDisplayName, Is.EqualTo("自定绝技 · 主将绝技"));
        Rule.Enabled = false;
        Assert.That(Charge(name:"自定绝技").Reason, Is.EqualTo("gift_disabled"));
        Assert.That(battle.GetSnapshot().RecentVisualEvents.Count(e => e.GiftCount > 0), Is.EqualTo(1));
    }

    [TestCase("墨镜")]
    [TestCase("Thuglife")]
    [TestCase("小心心")]
    [TestCase("将军令")]
    [TestCase("大嘴巴")]
    [TestCase("玫瑰")]
    public void NeverSharesOtherRulesOrTheirAliases(string name)
    {
        Rule.GiftName = name;
        Assert.That(NationBuffRules.PrepareUpdate(battle.GiftRules, []), Is.Not.Null);
    }

    [Test]
    public void DedicatedRouteCannotBeClonedRepurposedOrGivenADonorCooldown()
    {
        var other = battle.GiftRules[0];
        other.UnitType = UnitType.MarshalSkill;
        Assert.That(NationBuffRules.PrepareUpdate(battle.GiftRules, []), Is.Not.Null);
        other.UnitType = UnitType.Infantry;
        Rule.UnitType = UnitType.General;
        Assert.That(NationBuffRules.PrepareUpdate(battle.GiftRules, []), Is.Not.Null);
        Rule.UnitType = UnitType.MarshalSkill;
        Rule.CooldownSeconds = 9999;
        Rule.Tier = GiftTier.Small;
        Assert.That(NationBuffRules.PrepareUpdate(battle.GiftRules, []), Is.Null);
        Assert.That((Rule.CooldownSeconds,Rule.Tier), Is.EqualTo((0,GiftTier.Ultimate)));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void TenRuleArchiveKeepsCustomCarnivalAndRespectfullyDisablesNewCollision(bool active)
    {
        var root = Directory.CreateTempSubdirectory("marshal-skill-");
        try
        {
            var repo = new FenghuoRepository(root.FullName);
            var saved = BattleEngine.DefaultGiftRules().Take(10).ToList();
            saved[0].GiftName = GiftRuleNames.Carnival;
            saved[0].Enabled = active;
            repo.SaveGiftRules(saved);
            BattleRuntimeService Open() => new(repo, new BattleWebSocketHub(),NullLogger<BattleRuntimeService>.Instance);
            using(var app = Open())
            {
                var draft = app.ReadGiftRules().Rules;
                Assert.That(draft.Count, Is.EqualTo(11));
                Assert.That(JsonSerializer.Serialize(draft.Take(10)), Is.EqualTo(JsonSerializer.Serialize(saved)));
                Assert.That((draft[10].Enabled, draft[10].GiftName), Is.EqualTo((false,"嘉年华（待改名）")));
                draft[10].Enabled = true;
                Assert.That(app.SaveGiftRules(draft).Error, Is.Not.Null);
                draft[10].GiftName = "蓄力专用";
                draft[10].MeritValue = 79;
                draft[10].Enabled = false;
                Assert.That(app.SaveGiftRules(draft).Error, Is.Null);
                Assert.That(app.SaveGiftRules(saved).Error, Is.Null);
            }
            using var reopened = Open();
            var skill = reopened.Engine.GiftRules.Single(r=>r.UnitType==UnitType.MarshalSkill);
            Assert.That((skill.GiftName,skill.MeritValue,skill.Enabled), Is.EqualTo(("蓄力专用",79,false)));
            Assert.That(GiftRuleNames.Find(reopened.Engine.GiftRules, "嘉年华")!.Id, Is.EqualTo("g_heart"));
        }
        finally { root.Delete(true); }
    }
}
