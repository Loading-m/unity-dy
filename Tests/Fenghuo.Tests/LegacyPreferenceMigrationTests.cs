using System.Text.Json;
using Fenghuo.Server.Hubs;
using Fenghuo.Server.Services;
using Fenghuo.Server.Storage;
using Fenghuo.Shared.Engine;
using Fenghuo.Shared.Models;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace Fenghuo.Tests;

// The "legacy" input is created in the test. No hosted service, adapter or
// user database. Reopening a second time also checks preference publication.
[TestFixture,NonParallelizable]
public sealed class LegacyPreferenceMigrationTests
{
    private DirectoryInfo _dir=null!;
    private string Input=>Path.Combine(_dir.FullName,"fenghuo.db");
    private string? _selected;

    [SetUp] public void SetUp()
    {
        _dir=Directory.CreateTempSubdirectory("fh-legacy-prefs-");
        _selected=Environment.GetEnvironmentVariable("FENGHUO_ROOM_ID");
        Environment.SetEnvironmentVariable("FENGHUO_ROOM_ID",null);
    }
    [TearDown] public void Finish()
    {
        Environment.SetEnvironmentVariable("FENGHUO_ROOM_ID",_selected);
        _dir.Delete(recursive:true);
    }

    private void Seed(string? json=null,params string[] items)
    {
        using var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=Input,Pooling=false}.ToString());
        db.Open();
        using var q=db.CreateCommand();
        q.CommandText="""
            CREATE TABLE configs(key TEXT PRIMARY KEY,value_json TEXT);
            CREATE TABLE gift_rules(id TEXT PRIMARY KEY,json_data TEXT);
            CREATE TABLE battles(mode TEXT);
            INSERT INTO battles VALUES('DragonEscort');
            CREATE TABLE users(uid TEXT,permanent_merit INTEGER);
            INSERT INTO users VALUES('historical-only',9000);
            """;
        q.ExecuteNonQuery();
        if (json!=null)
        {
            q.CommandText="INSERT INTO configs VALUES('game_config',$data)";
            q.Parameters.AddWithValue("$data",json);
            q.ExecuteNonQuery();
        }
        foreach (var entry in items)
        {
            using var doc=JsonDocument.Parse(entry);
            q.CommandText="INSERT INTO gift_rules VALUES($id,$data)";
            q.Parameters.Clear();
            q.Parameters.AddWithValue("$id",doc.RootElement.GetProperty("Id").GetString());
            q.Parameters.AddWithValue("$data",entry);
            q.ExecuteNonQuery();
        }
    }

    private void VerifyTwice(Action<BattleEngine> verify)
    {
        byte[]? original=File.Exists(Input)?File.ReadAllBytes(Input):null;
        for (int i=0;i<2;i++)
        {
            var repo=new FenghuoRepository(_dir.FullName);
            using var app=new BattleRuntimeService(repo,new BattleWebSocketHub(),NullLogger<BattleRuntimeService>.Instance);
            var snapshot=app.Engine.GetSnapshot();
            Assert.That(snapshot.Mode,Is.EqualTo(GameModeType.DuelSiege));
            Assert.That(snapshot.DataScope,Is.EqualTo("drill"));
            Assert.That(snapshot.LiveLocked || snapshot.ConnectionRequested || snapshot.LiveServiceConnected,Is.False);
            Assert.That(snapshot.Leaderboards.SeasonTop,Is.Empty);
            Assert.That(repo.LoadAllPlayers(),Is.Empty);
            verify(app.Engine);
            if (original!=null) Assert.That(File.ReadAllBytes(Input),Is.EqualTo(original));
            else Assert.That(File.Exists(Input),Is.False);
        }
    }

    [TestCase(500,500,400,1500,1.10)]
    [TestCase(1000,1000,800,3000,1.25)]
    [TestCase(3000,3000,2400,9000,1.50)]
    public void FourExistingValuesInferOnlyTheCorrespondingPreset(int ferry,int gate,int camp,int flag,double multiplier)
    {
        Seed(JsonSerializer.Serialize(new { MatchDurationSeconds=900,PrepDurationSeconds=45,
            QinglanduHp=ferry,YunjinguanHp=gate,SanyintaiEachHp=camp,WangqitaiHp=flag,GeneralMoraleGain=9999 }));
        VerifyTwice(e=>{
            var state=e.GetSnapshot();
            Assert.That((state.MatchDurationSeconds,state.RemainingSeconds,state.DefenderTroopMultiplier),
                Is.EqualTo((900,45,multiplier)));
            Assert.That(state.Strongholds.Single(s=>s.StageOrder==4).MaxHp,Is.EqualTo(flag*3/5));
            Assert.That(e.Config.GeneralMoraleGain,Is.EqualTo(new GameConfig().GeneralMoraleGain));
        });
    }

    [TestCase("""{"QinglanduHp":500,"YunjinguanHp":500,"SanyintaiEachHp":400,"WangqitaiHp":1500,"DefenderTroopMultiplier":1.25}""")]
    [TestCase("""{"QinglanduHp":500,"YunjinguanHp":500,"SanyintaiEachHp":400,"WangqitaiHp":1500,"defenderTroopMultiplier":1.80}""")]
    [TestCase("""{"QinglanduHp":3000,"SanyintaiEachHp":2400,"WangqitaiHp":9000}""")]
    [TestCase("""{"QinglanduHp":3000,"YunjinguanHp":3000,"SanyintaiEachHp":2400,"WangqitaiHp":9001}""")]
    public void ExplicitGuardPartialOrMismatchedDurabilityNeverGuessAnotherTier(string json)
    {
        Seed(json);
        VerifyTwice(e=>Assert.That((e.Config.DefenderTroopMultiplier,e.Config.QinglanduHp),Is.EqualTo((1.25,1000))));
    }

    [TestCase("fresh"),TestCase("empty"),TestCase("obsolete")]
    public void NoSavedCatalogDoesNotMeanAllOriginalChoicesWereDeleted(string scenario)
    {
        if (scenario=="empty") Seed();
        if (scenario=="obsolete") Seed(null,"""{"Id":"retired","GiftName":"旧项","UnitType":"RemovedType"}""",
            """{"Id":"g_1","GiftName":"过时项"}""");
        VerifyTwice(e=>Assert.That(e.GiftRules.Select(r=>(r.Id,r.Enabled,r.GiftName)),
            Is.EqualTo(BattleEngine.DefaultGiftRules().Select(r=>(r.Id,r.Enabled,r.GiftName)))));
    }

    [Test]
    public void OriginalEightKeepNamesAndSwitchesButNotCustomQuantities()
    {
        var eight=BattleEngine.DefaultGiftRules().Where(r=>!NationBuffRules.IsReserved(r)).ToArray();
        eight[0].GiftName="天马";eight[1].Enabled=false;eight[1].DamageValue=9999;eight[1].InfantryPerGift=6;
        Seed(null,eight.Select(r=>JsonSerializer.Serialize(r)).ToArray());
        VerifyTwice(e=>{
            Assert.That(e.GiftRules.Count,Is.EqualTo(11));
            Assert.That(e.GiftRules.Single(r=>r.Id=="g_heart").GiftName,Is.EqualTo("天马"));
            var beer=e.GiftRules.Single(r=>r.Id=="g_beer");
            Assert.That((beer.Enabled,beer.DamageValue,beer.InfantryPerGift),Is.EqualTo((false,8,3)));
            Assert.That(e.GiftRules.Where(NationBuffRules.IsReserved).All(r=>r.Enabled));
        });
    }

    [Test]
    public void RemovedEffectsStayOffAndDoNotReclaimAnotherRulesName()
    {
        Seed(null,"""{"Id":"g_beer","GiftName":"小心心","Enabled":true,"DamageValue":9999}""",
            """{"Id":"g_order","GiftName":"原将令","Enabled":false}""");
        VerifyTwice(e=>{
            Assert.That(e.GiftRules.Where(r=>!NationBuffRules.IsReserved(r) && r.Enabled).Select(r=>r.Id),
                Is.EqualTo(new[]{"g_beer"}));
            Assert.That(GiftRuleNames.Find(e.GiftRules,"小心心")!.Id,Is.EqualTo("g_beer"));
            Assert.That(e.GiftRules.Where(NationBuffRules.IsReserved).All(r=>r.Enabled));
            Assert.That(e.GiftRules.Single(r=>r.Id=="g_order").GiftName,Is.EqualTo("原将令"));
        });
    }

    [TestCase(true),TestCase(false)]
    public void RetiredCustomRowsReserveTheirOwnLabelsAndCannotReactivateAliases(bool enabled)
    {
        Seed(null,"""{"Id":"g_parachute","GiftName":"Thuglife"}""",
            """{"Id":"g_guard","GiftName":"玫瑰"}""",
            JsonSerializer.Serialize(new{Id="g_1700000000001",GiftName="嘉年华",UnitType="UnknownType",Enabled=enabled}),
            """{"Id":"g_1700000000002","GiftName":"墨镜","Enabled":false}""");
        VerifyTwice(e=>{
            Assert.That(e.GiftRules.Single(r=>r.Id=="g_guard").Enabled);
            Assert.That(e.GiftRules.Single(r=>r.Id=="g_parachute").Enabled,Is.False);
            Assert.That(e.GiftRules.Single(r=>r.Id==NationBuffRules.SpeedId).Enabled,Is.False);
            Assert.That(e.GiftRules.Single(r=>r.Id==NationBuffRules.MarshalId).Enabled,Is.False);
            Assert.That(e.GiftRules.Single(r=>r.Id==NationBuffRules.StrikeId).Enabled);
            Assert.That(e.GiftRules.Count,Is.EqualTo(11));
            Assert.That(e.GiftRules.Any(r=>r.Id.StartsWith("g_17")),Is.False);
        });
    }

    [Test]
    public void AStoredSkillSwitchIsNotAnOldEightItemCatalog()
    {
        Seed(null,"""{"Id":"g_rose","GiftName":"独立加速","UnitType":"AttackSpeed","Enabled":false}""");
        VerifyTwice(e=>{
            Assert.That(e.GiftRules.Single(r=>r.Id==NationBuffRules.SpeedId).GiftName,Is.EqualTo("独立加速"));
            Assert.That(e.GiftRules.Single(r=>r.Id==NationBuffRules.SpeedId).Enabled,Is.False);
            Assert.That(e.GiftRules.Count(r=>r.Enabled),Is.EqualTo(10));
        });
    }

    [Test]
    public void ExplicitOffSwitchesForNewSkillsSurviveTheOldCatalogUpgrade()
    {
        Seed("""{"AttackSpeedEnabled":false,"HeavyStrikeEnabled":false}""",
            """{"Id":"g_heart","GiftName":"小心心"}""");
        VerifyTwice(e=>{
            Assert.That(e.GiftRules.Where(r=>r.Enabled).Select(r=>r.Id),Is.EquivalentTo(new[]{"g_heart",NationBuffRules.MarshalId}));
            Assert.That(e.Config.AttackSpeedEnabled || e.Config.HeavyStrikeEnabled,Is.False);
        });
    }

    [Test]
    public void CustomOnlyCatalogDoesNotRestoreTheEightDeletedEffects()
    {
        Seed(null,"""{"Id":"g_1700000000999","GiftName":"比心","Enabled":true}""");
        VerifyTwice(e=>{
            Assert.That(e.GiftRules.Count(r=>r.Enabled && !NationBuffRules.IsReserved(r)),Is.Zero);
            Assert.That(e.GiftRules.Count(r=>r.Enabled && NationBuffRules.IsReserved(r)),Is.EqualTo(2));
            Assert.That(e.GiftRules.Single(r=>r.Id==NationBuffRules.StrikeId).Enabled,Is.False);
        });
    }
}
