using System.Text.Json;
using Fenghuo.Server.Storage;
using Fenghuo.Shared.Engine;
using Fenghuo.Shared.Models;
using Fenghuo.Shared.Protocol;
using Microsoft.Data.Sqlite;
using NUnit.Framework;

namespace Fenghuo.Tests;

[TestFixture]
public sealed class OfficeConsistencyTests
{
    private static PlayerProfile Player(string uid, NationId nation = NationId.Qi) =>
        new() { Uid = uid, Nickname = uid, NationId = nation };
    private static BattleEngine Load(params PlayerProfile[] roster)
    {
        var b = new BattleEngine();
        b.HydratePersistentState(new GameConfig(), [], roster, []);
        return b;
    }

    [TestCase("大都督", true)]
    [TestCase("元帅", true)]
    [TestCase("大将军", false)]
    [TestCase("先锋校尉", false)]
    public void SeatsAreScopedToOneNationAndSerializeCompetingAppointments(string title, bool unique)
    {
        var b = Load(Player("one"), Player("two"), Player("chu", NationId.Chu));
        b.StartNewMatch(GameModeType.DualAlliance);
        string?[] reasons = new string?[2];
        var appointed = new BattleEngine.OfficeChange?[2];
        Parallel.For(0, 2, i =>
            appointed[i] = b.ChangeOffice(i == 0 ? "one" : "two", title, false, NationId.Qi, out reasons[i], "", false));
        Assert.That(appointed.Count(a => a?.Changed == true), Is.EqualTo(unique ? 1 : 2));
        Assert.That(reasons.Count(e => e == "office_occupied"), Is.EqualTo(unique ? 1 : 0));
        Assert.That(b.GetAllReports().Count(r => r.EventType == "office"), Is.EqualTo(unique ? 1 : 2));
        Assert.That(b.AppointOffice("chu", title, true), Is.True);
        b.StartNewMatch(GameModeType.DualAlliance);
        Assert.That(b.GetAllPlayers().Where(p => p.NationId == NationId.Qi).All(p => p.OfficeTitle == null), Is.True);
        Assert.That(b.AppointOffice("one", title, true), Is.True);
        Assert.That(b.GetAllPlayers().Single(p => p.Uid == "chu").OfficeTitle, Is.EqualTo(title));
    }

    [Test]
    public void OptimisticEditsProtectBothCurrentTitleAndTermAndAllowLegacyAliases()
    {
        var b = Load(Player("one"));
        Assert.That(b.ChangeOffice("one", " 国王 ", true, NationId.Qi, out var reason, "", false)!.OfficeTitle, Is.EqualTo("大都督"));
        Assert.That(reason, Is.Null);
        var cue = b.GetSnapshot().RecentVisualEvents.Single();
        Assert.That(cue.BannerText, Does.Contain("大都督").And.Not.Contain("国王"));
        Assert.That(b.ChangeOffice("one", "大都督", true, NationId.Qi, out _, "国王", true)!.Changed, Is.False);
        Assert.That(b.ChangeOffice("one", "元帅", false, NationId.Qi, out reason, ""), Is.Null);
        Assert.That(reason, Is.EqualTo("office_changed"));
        Assert.That(b.ChangeOffice("one", null, false, NationId.Qi, out reason, "大都督", true, "stale-match"), Is.Null);
        Assert.That(reason, Is.EqualTo("office_changed"));
        Assert.That(b.ChangeOffice("one", null, false, NationId.Qi, out reason, "大都督", false), Is.Null);
        Assert.That(reason, Is.EqualTo("office_changed"));
        Assert.That(b.ChangeOffice("one", null, false, NationId.Zhao, out reason, "大都督", true), Is.Null);
        Assert.That(reason, Is.EqualTo("office_nation_changed"));
        Assert.That(b.ChangeOffice("absent", null, true, null, out reason), Is.Null);
        Assert.That(reason, Is.EqualTo("office_target_missing"));
        Assert.That(b.ChangeOffice("one", "无效", true, null, out reason), Is.Null);
        Assert.That(reason, Is.EqualTo("office_invalid"));
        b.SetPlayerBlocked("one", true);
        Assert.That(b.ChangeOffice("one", "元帅", true, null, out reason), Is.Null);
        Assert.That(reason, Is.EqualTo("office_blocked"));
        Assert.That(b.GetSnapshot().RecentVisualEvents.Count, Is.EqualTo(1));
        Assert.That(b.ChangeOffice("one", null, false, NationId.Qi, out _, "大都督", true)!.Changed, Is.True);
    }

    [TestCase("大都督")]
    [TestCase("元帅")]
    [TestCase("大将军")]
    [TestCase("先锋校尉")]
    public void TransferRequiresReleaseIncludingFreshJoinAfterRestart(string title)
    {
        var officer = Player("one");
        officer.OfficeTitle = title;
        officer.OfficePermanent = true;
        var b = Load(officer);
        b.StartNewMatch(GameModeType.DualAlliance);
        EventIngestionDecision Join(string nation) => b.ProcessUnifiedEvent(new UnifiedEvent
        {
            User = new EventUser { Id = "one", Nickname = "one" }, Content = nation
        }, bypassAdapterCheck: true);

        Assert.That(b.ChangePlayerNation("one", NationId.Qi, out _), Is.True);
        Assert.That(b.ChangePlayerNation("one", (NationId)99, out var reason), Is.False);
        Assert.That(reason, Is.EqualTo("invalid_nation"));
        Assert.That(b.ChangePlayerNation("one", NationId.Yan, out reason), Is.False);
        Assert.That(reason, Is.EqualTo("office_transfer_requires_release"));
        Assert.That(Join("燕").Reason, Is.EqualTo("office_transfer_requires_release"));
        Assert.That(officer.JoinedCurrentMatch, Is.False);
        Assert.That(officer.MatchMerit, Is.Zero);
        Assert.That(Join("齐").Accepted, Is.True);
        Assert.That(Join("齐").Reason, Is.EqualTo("already_joined"));
        Assert.That(Join("楚").Reason, Is.EqualTo("office_transfer_requires_release"));
        b.Config.AllowMidMatchNationSwitch = true;
        b.ForceStartFighting();
        Assert.That(Join("燕").Reason, Is.EqualTo("office_transfer_requires_release"));
        Assert.That(officer.OfficeTitle, Is.EqualTo(title));
        Assert.That(officer.NationId, Is.EqualTo(NationId.Qi));
        Assert.That(officer.MatchMerit, Is.EqualTo(10));
        Assert.That(b.AppointOffice("one", null, false), Is.True);
        Assert.That(Join("燕").Accepted, Is.True);
        Assert.That(officer.NationId, Is.EqualTo(NationId.Yan));
        Assert.That(officer.MatchMerit, Is.EqualTo(10));
        Assert.That(b.ChangePlayerNation("one", NationId.Chu), Is.True);
    }

    [Test]
    public void LegacyRowsLoadWithoutRewritingOrSilentlyRemovingEitherIncumbent()
    {
        var dir = Directory.CreateTempSubdirectory("fenghuo-office-legacy-");
        try
        {
            var db = new FenghuoRepository(dir.FullName);
            using var conn = new SqliteConnection($"Data Source={db.DbPath};Pooling=False");
            conn.Open();
            using var sql = conn.CreateCommand();
            sql.CommandText = """
                INSERT INTO users(uid,nickname,nation_id,office_title,office_permanent,registered_at_ms,last_active_at_ms)
                VALUES ('one','甲','Qi','国王',1,1,1), ('two','乙','Qi','国王',1,2,2), ('temp','丙','Qi','国王',0,3,3);
                """;
            sql.ExecuteNonQuery();
            var config = JsonSerializer.Deserialize<GameConfig>("""
                {"RankThresholds":[{"Title":"国王","MinMerit":50000}]}
                """)!;
            var veteran = Player("veteran");
            veteran.PermanentMerit = 51000;
            var b = new BattleEngine();
            b.HydratePersistentState(config, [], db.LoadAllPlayers().Append(veteran), []);
            Assert.That(veteran.RankTitle, Is.EqualTo("大都督"));
            Assert.That(veteran.OfficeTitle, Is.Null);
            Assert.That(config.RankThresholds.Single().Title, Is.EqualTo("大都督"));
            Assert.That(b.GetAllPlayers().Count(p => p.OfficeTitle == "大都督"), Is.EqualTo(2));
            Assert.That(b.GetAllPlayers().Single(p => p.Uid == "temp").OfficeTitle, Is.Null);
            Assert.That(b.AppointOffice("veteran", "国王", true), Is.False);
            Assert.That(b.AppointOffice("one", null, false), Is.True);
            Assert.That(b.ChangeOffice("veteran", "大都督", true, NationId.Qi, out var reason), Is.Null);
            Assert.That(reason, Is.EqualTo("office_occupied"));
            Assert.That(b.AppointOffice("two", null, false), Is.True);
            Assert.That(b.AppointOffice("veteran", "国王", true), Is.True);
            sql.CommandText = "SELECT COUNT(*) FROM users WHERE office_title='国王'";
            Assert.That(sql.ExecuteScalar(), Is.EqualTo(3L));
        }
        finally { dir.Delete(true); }
    }
}
