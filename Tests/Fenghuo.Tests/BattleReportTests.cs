using Fenghuo.Shared.Engine;
using Fenghuo.Shared.Models;
using Fenghuo.Shared.Protocol;
using NUnit.Framework;

namespace Fenghuo.Tests;

[TestFixture]
public sealed class BattleReportTests
{
    private static readonly string[] Camps = ["中军大营", "左营", "右营"];
    private static readonly string[] FieldOrders = ["正面", "左翼", "右翼"];
    private BattleEngine engine = null!;

    [SetUp]
    public void Reset() => engine = new BattleEngine();

    private void Command(string text, string uid = "q") =>
        Assert.That(engine.ProcessUnifiedEvent(new UnifiedEvent {
            User = new EventUser { Id = uid, Nickname = uid }, Content = text
        }, bypassAdapterCheck: true).Accepted, Is.True);

    private void Order(int lane, string label)
    {
        Command($"令{lane}");
        var cue = engine.GetSnapshot().RecentVisualEvents.Last();
        Assert.That(cue.ActionType, Is.EqualTo("MoveLane"));
        Assert.That(cue.Lane, Is.EqualTo(lane));
        Assert.That(cue.BannerText, Does.Contain(label).And.Contain($"令{lane}"));
        Assert.That(engine.GetAllReports().Last().Message, Does.Contain(label));
    }

    private void CampIds(string prefix)
    {
        for (int i = 1; i <= 3; i++)
        {
            var h = engine.GetSnapshot().Strongholds.Single(s => s.Id == prefix + i);
            Assert.That(h.LaneIndex, Is.EqualTo(i));
            Assert.That(h.Name, Is.EqualTo(Camps[i - 1]));
        }
    }

    private RoundSettlementResult Report()
    {
        var round = engine.SettleCombatRound();
        Assert.That(round.RoundNumber, Is.EqualTo(engine.RoundNumber));
        var cue = engine.GetSnapshot().RecentVisualEvents.Last(c => c.ActionType == "RoundSettlement");
        var report = engine.GetAllReports().Last(r => r.EventType == "round_settlement");
        Assert.That(cue.BannerText, Is.EqualTo(round.Summary));
        Assert.That(report.Message, Is.EqualTo(round.Summary));
        Assert.That(round.Summary, Does.Not.Contain("轮").And.Not.Contain("结算").And.Not.Contain("号印"));
        return round;
    }

    [TestCase(GameModeType.DualAlliance)]
    [TestCase(GameModeType.DuelSiege)]
    [TestCase(GameModeType.OneSiegeThree)]
    [TestCase(GameModeType.ThreeSiegeOne)]
    public void CampaignUsesCampNamesOnlyDuringTheThirdStage(GameModeType mode)
    {
        engine.StartNewMatch(mode, skipPrep: true);
        Command("齐");
        CampIds("sanyintai_");
        for (int lane = 1; lane <= 3; lane++) Order(lane, FieldOrders[lane - 1]);
        Assert.That(Report().Summary, Does.Contain("青岚渡"));
        engine.AdjustStrongholdHp("qinglandu", 0);
        Assert.That(engine.ConfirmMarchArrival(engine.BattleId, 2), Is.True);
        Order(2, "左翼");
        Assert.That(engine.ConfirmOuterClear(engine.BattleId, 0), Is.True);
        for (int hit = 1; hit <= 4; hit++)
        {
            for (int k = 0; k < 3; k++) engine.TickOneSecond();
            Assert.That(engine.ConfirmRamImpact(engine.BattleId, hit), Is.True);
        }
        Assert.That(engine.ConfirmMarchArrival(engine.BattleId, 3), Is.True);
        for (int lane = 1; lane <= 3; lane++)
        {
            string name = Camps[lane - 1];
            Order(lane, name);
            string id = "sanyintai_" + lane;
            engine.AdjustStrongholdHp(id, 1);
            var report = Report();
            Assert.That(report.Summary, Does.Contain(name));
            Assert.That(engine.GetSnapshot().RecentVisualEvents.Last(e =>
                e.TargetStrongholdId == id && e.ActionType == "StrongholdBreached").BannerText, Does.Contain(name));
        }
        Assert.That(engine.ConfirmMarchArrival(engine.BattleId, 4), Is.True);
        for (int lane = 1; lane <= 3; lane++) Order(lane, FieldOrders[lane - 1]);
        Assert.That(Report().Summary, Does.Contain("王旗台"));
        engine.AdjustStrongholdHp("wangqitai", 0);
        Assert.That(engine.GetAllReports().Count(r => r.Message.Contains("结算")), Is.EqualTo(1));
        Assert.That(engine.GetAllReports().Last(r => r.EventType == "settlement").Message, Does.Contain("战局结算"));
    }

    [TestCase(GameModeType.FourSeals)]
    [TestCase(GameModeType.DiplomacyWar)]
    public void OpenSealsAndAllianceShareCampNamesWithoutRenumbering(GameModeType mode)
    {
        engine.StartNewMatch(mode, skipPrep: true);
        Command("齐");
        CampIds("seal_");
        if (mode == GameModeType.DiplomacyWar)
        {
            Command("楚", "c");
            Command("盟楚");
            Command("盟齐", "c");
            Assert.That(engine.GetAllReports().Last().Message, Does.Contain("三印台"));
        }
        for (int lane = 1; lane <= 3; lane++) Order(lane, Camps[lane - 1]);
        var report = Report();
        Assert.That(report.TargetStrongholdName, Is.EqualTo("三印台"));
        foreach (string name in Camps) Assert.That(report.Summary, Does.Contain(name));
    }

    [Test]
    public void JointDefenceKeepsTheSameMarchOrdersAndCampaignReport()
    {
        engine.StartNewMatch(GameModeType.OneSiegeThree, skipPrep: true);
        Command("齐");
        Order(1, "正面");
        Order(2, "左翼");
        Order(3, "右翼");
        Assert.That(Report().Summary, Does.Contain("青岚渡"));
    }
}
