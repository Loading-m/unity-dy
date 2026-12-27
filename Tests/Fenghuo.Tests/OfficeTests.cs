using Fenghuo.Server.Storage;
using Fenghuo.Shared.Engine;
using Fenghuo.Shared.Models;
using NUnit.Framework;

namespace Fenghuo.Tests;

// Direct roster seeding only. No live players and no event ingestion.
[TestFixture]
public sealed class OfficeTests
{
    private const string Uid = "office-fixture";
    private static BattleEngine Fresh(params PlayerProfile[] players)
    {
        var battle = new BattleEngine();
        battle.HydratePersistentState(new GameConfig(), [], players, []);
        battle.StartNewMatch(GameModeType.DualAlliance, skipPrep: true);
        return battle;
    }

    private static PlayerProfile Officer() => new() { Uid = Uid, Nickname = "任免样本", NationId = NationId.Yan };

    [TestCase("大都督")]
    [TestCase("元帅")]
    [TestCase("大将军")]
    [TestCase("先锋校尉")]
    public void AppointThenDismissWithNoSortie(string title)
    {
        var battle = Fresh(Officer());
        var result = battle.ChangeOffice(Uid, title, true, NationId.Yan);
        Assert.That(result, Is.EqualTo(new BattleEngine.OfficeChange(Uid, title, true, true)));
        Assert.That(battle.ChangeOffice(Uid, title, true)!.Changed, Is.False);
        var announcement = battle.GetSnapshot().RecentVisualEvents.Single(e => e.ActionType == "OfficeAppointed");
        Assert.Multiple(() =>
        {
            Assert.That(announcement.NationId, Is.EqualTo(NationId.Yan));
            Assert.That(announcement.OfficeTitle, Is.EqualTo(title));
            Assert.That(announcement.OfficePermanent, Is.True);
            Assert.That(announcement.BannerText, Does.Contain("任免样本").And.Contain(title));
            Assert.That(battle.GetAllPlayers().Single().OfficeTitle, Is.EqualTo(title));
        });
        Assert.That(battle.AppointOffice(Uid, null, true), Is.True);
        var snapshot = battle.GetSnapshot();
        var dismissal = snapshot.RecentVisualEvents.Single(e => e.ActionType == "OfficeDismissed");
        Assert.Multiple(() =>
        {
            Assert.That(dismissal.OfficeTitle, Is.EqualTo(title));
            Assert.That(dismissal.OfficePermanent, Is.False);
            Assert.That(snapshot.RecentVisualEvents.Any(e => e.ActionType == "GeneralEntrance"), Is.False);
            Assert.That(snapshot.Nations.All(n => n.Morale == 0), Is.True);
            Assert.That(battle.GetAllPlayers().Single().OfficeTitle, Is.Null);
            Assert.That(battle.GetAllPlayers().Single().OfficePermanent, Is.False);
        });
    }

    [Test]
    public void InvalidTargetOrTitleDoesNotAnnounce()
    {
        var p = Officer();
        var battle = Fresh(p);
        Assert.That(battle.ChangeOffice("absent", "元帅", true), Is.Null);
        Assert.That(battle.ChangeOffice(Uid, "元帅", true, NationId.Qi), Is.Null);
        Assert.That(battle.ChangeOffice(Uid, "未定义", true), Is.Null);
        p.IsBlocked = true;
        Assert.That(battle.ChangeOffice(Uid, "国王", true), Is.Null);
        Assert.That(p.OfficeTitle, Is.Null);
        Assert.That(battle.GetSnapshot().RecentVisualEvents.Any(e => e.ActionType.StartsWith("Office")), Is.False);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void TermSurvivesOnlyIfPermanent(bool permanent)
    {
        var dir = Directory.CreateTempSubdirectory("fenghuo-office-");
        try
        {
            var battle = Fresh(Officer());
            var db = new FenghuoRepository(dir.FullName);
            battle.AppointOffice(Uid, "元帅", !permanent);
            battle.AppointOffice(Uid, "先锋校尉", permanent);
            db.PersistBattleState(battle.GetSnapshot(), battle.GetAllPlayers(), battle.GetAllReports());
            var row = db.LoadAllPlayers().Single();
            Assert.That(row.OfficeTitle, Is.EqualTo("先锋校尉"));
            Assert.That(row.OfficePermanent, Is.EqualTo(permanent));
            var restored = new BattleEngine();
            restored.HydratePersistentState(new GameConfig(), [], [row], []);
            battle.StartNewMatch(GameModeType.OneSiegeThree);
            foreach (var next in new[]{restored, battle})
                Assert.That(next.GetAllPlayers().Single().OfficeTitle, Is.EqualTo(permanent ? "先锋校尉" : null));
        }
        finally { dir.Delete(true); }
    }
}
