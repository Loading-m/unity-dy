using System.Text.Json;
using Fenghuo.Server.Hubs;
using Fenghuo.Server.Services;
using Fenghuo.Server.Storage;
using Fenghuo.Shared.Engine;
using Fenghuo.Shared.Models;
using Fenghuo.Shared.Protocol;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace Fenghuo.Tests;

// No listener, provider, live account or existing database. Test each
// boundary on an injected clock, including leap February in UTC+08.
[TestFixture,NonParallelizable]
public sealed class MonthlyAccountingTests
{
    private sealed class Calendar:TimeProvider
    {
        public DateTimeOffset Now=new(2028,2,29,15,59,59,TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow()=>Now;
    }
    private Calendar clock=null!;
    private DirectoryInfo temp=null!;
    private FenghuoRepository repo=null!;
    private BattleRuntimeService desk=null!;
    private BattleEngine Engine=>desk.Engine;
    private string Dir=>temp.FullName;
    [SetUp] public void Init()
    {
        temp=Directory.CreateTempSubdirectory("fh-month-only-");
        clock=new();
        Open();
    }
    private void Open()
    {
        repo=new(Dir,clock);
        desk=new(repo,new BattleWebSocketHub(),NullLogger<BattleRuntimeService>.Instance);
        Engine.SelectLiveSource("dyhub",1,"2301");
    }
    [TearDown] public void Close()
    {
        desk.Dispose();
        temp.Delete(true);
    }
    private void Reopen() { desk.Dispose(); Open(); }
    private static UnifiedEvent View(string id,string text="齐",bool drill=false)=>new()
    {
        RoomId=drill?"local_room":"2301", Platform=drill?"mock":"douyin", AdapterId=drill?"mock":"dyhub",
        ConnectionEpoch=1,User=new(){Id=id,Nickname="仅用于单测"+id},Type="comment",Content=text
    };
    private void Join(string id="same") => Assert.That(Engine.ProcessUnifiedEvent(View(id)).Accepted,Is.True);
    private void Local() => Assert.That(Engine.ProcessLocalDrillEvent(Engine.BattleId,View("uid_888",drill:true)).Accepted,Is.True);
    private void Settle() => Assert.That(Engine.CompleteMatch("本局收尾",[NationId.Qi]),Is.True);

    [Test]
    public void ChinaMonthIsFixedAndStableInBothContracts()
    {
        var s=Engine.GetSnapshot();
        Assert.That(s.DataScope,Is.EqualTo("drill"));
        Assert.That(s.PeriodId,Is.EqualTo("2028-02"));
        Assert.That(s.PeriodLabel,Does.Contain("2月29日24时"));
        Assert.That(s.PeriodEndsAtMs,Is.EqualTo(clock.Now.AddSeconds(1).ToUnixTimeMilliseconds()));
        Assert.That(s.Leaderboards.PeriodLabel,Is.EqualTo(s.PeriodLabel));
        Assert.That(s.Leaderboards.PeriodId,Is.EqualTo(s.PeriodId));
        Assert.That(s.Leaderboards.DataScope,Is.EqualTo(s.DataScope));
        Assert.That(s.Leaderboards.PeriodEndsAtMs,Is.EqualTo(s.PeriodEndsAtMs));
        Assert.That(repo.DbPath,Does.EndWith("fenghuo-2028-02-drill.db"));
        var dec=AccountingPeriod.At(new DateTimeOffset(2027,12,31,16,0,0,TimeSpan.Zero));
        Assert.That(dec.Id,Is.EqualTo("2028-01"));
    }

    [Test]
    public async Task SourcesUseIndependentProfilesAndBackupsEvenForSameIdentifier()
    {
        Local();
        Assert.That(Engine.AppointOffice("uid_888","元帅",true),Is.True);
        Settle();
        await desk.PersistNowAsync(true);
        var local=repo.ListBackups().Single();
        var drillSnapshot=Engine.GetSnapshot();
        Assert.That(drillSnapshot.Leaderboards.SeasonTop.Single().Merit,Is.EqualTo(10));
        Assert.That(Engine.GetAllReports().Last().UserUid,Is.Null);
        Engine.StartNewMatch(GameModeType.DuelSiege);
        Join("uid_888");
        Assert.That(Engine.GetSnapshot().DataScope,Is.EqualTo("live"));
        Assert.That(Path.GetFileName(repo.DbPath),Does.StartWith("fenghuo-2028-02-live-"));
        Assert.That(Engine.GetAllPlayers().Single().OfficeTitle,Is.Null);
        Assert.That(Engine.GetSnapshot().Leaderboards.SeasonTop,Is.Empty);
        Assert.That(repo.ListBackups(),Is.Empty);
        Assert.That(repo.RestoreBackup(local),Is.False);
        Assert.That(repo.PersistBattleState(drillSnapshot,Engine.GetAllPlayers(),[]),Is.False);
        Settle();
        await desk.PersistNowAsync(true);
        Assert.That(Engine.GetSnapshot().Leaderboards.SeasonTop.Single().Merit,Is.EqualTo(10));
        string actual=repo.ListBackups().Single();
        Assert.That(actual,Is.Not.EqualTo(local));
        Engine.StartNewMatch(GameModeType.DuelSiege);
        Assert.That(Engine.GetSnapshot().DataScope,Is.EqualTo("drill"));
        Assert.That(Engine.GetAllPlayers().Single().OfficeTitle,Is.EqualTo("元帅"));
        Assert.That(repo.ListBackups(),Is.EquivalentTo(new[]{local}));
        string renamed=actual.Replace("-live-","-drill-");
        File.Copy(Path.Combine(repo.BackupDir,actual),Path.Combine(repo.BackupDir,renamed));
        Assert.That(repo.ListBackups(),Does.Not.Contain(renamed));
        Assert.That(repo.RestoreBackup(renamed),Is.False);
        Assert.That(desk.ExportCsvReport(),Does.Not.Contain("uid_888").And.Not.Contain("仅用于单测"));
    }

    [Test]
    public async Task ExpiryClearsManagedStoresAndDoesNotAcceptRelabelledOldBackups()
    {
        Join();
        Engine.AppointOffice("same","元帅",true);
        Settle();
        await desk.PersistNowAsync(true);
        string source=repo.DbPath;
        var backup=repo.ListBackups().Single();
        var bytes=File.ReadAllBytes(Path.Combine(repo.BackupDir,backup));
        string unowned=Path.Combine(repo.BackupDir,"operator-file.db");
        File.WriteAllText(unowned,"operator");
        clock.Now=clock.Now.AddSeconds(1);
        var s=Engine.GetSnapshot();
        Assert.That(s.PeriodId,Is.EqualTo("2028-03"));
        Assert.That(s.PeriodTransition,Is.False);
        Assert.That(s.Leaderboards.SeasonTop,Is.Empty);
        Assert.That(s.Nations.Sum(n=>n.HistoricalMerit),Is.Zero);
        Assert.That(Engine.GetAllPlayers(),Is.Empty);
        Assert.That(repo.ListBackups(),Is.Empty);
        Assert.That(File.Exists(source),Is.False);
        Assert.That(File.Exists(Path.Combine(repo.BackupDir,backup)),Is.False);
        Assert.That(File.ReadAllText(unowned),Is.EqualTo("operator"));
        var disguised=backup.Replace("2028-02","2028-03");
        File.WriteAllBytes(Path.Combine(repo.BackupDir,disguised),bytes);
        Assert.That(repo.RestoreBackup(disguised),Is.False);
        Assert.That(desk.RestoreWhenIdle(disguised,Engine.BattleId).Ok,Is.False);
        Assert.That(repo.ListBackups(),Is.Empty);
        Reopen();
        Join();
        Assert.That(Engine.GetAllPlayers().Single().PermanentMerit,Is.Zero);
        Assert.That(Engine.GetAllPlayers().Single().OfficeTitle,Is.Null);
    }

    [Test]
    public void ExpirationCleansEveryUnconfirmedDeploymentWithoutLosingTheTroops()
    {
        Engine.ForceStartFighting();
        var beer=Engine.GiftRules.Single(r=>r.Id=="g_beer").GiftName;
        for(int i=0;i<9;i++)
        {
            string uid="test-author-"+i;
            Join(uid);
            var e=View(uid);e.Type="gift";
            e.Gift=new GiftPayload {GiftName=beer,RepeatCount=1,ComboCount=1};
            Assert.That(Engine.ProcessUnifiedEvent(e).Accepted,Is.True);
        }
        NationState Qi()=>Engine.GetSnapshot().Nations.Single(n=>n.Id==NationId.Qi);
        Assert.That(Qi().PendingSorties,Has.Length.EqualTo(6));
        clock.Now=clock.Now.AddSeconds(1);
        var page=Qi().PendingSorties;
        var field=Enum.GetValues<NationId>().ToDictionary(id=>id,id=>
            new FieldStrength(1,0,[1,0,0],0,0,id==NationId.Qi?page[^1].Sequence:0));
        Engine.ReceiveRuntimeField(Engine.BattleId,Engine.RoundNumber,1,
            DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),field,out _,out bool delivered);
        Assert.That(delivered,Is.True);
        var tail=Qi().PendingSorties;
        Assert.That(tail,Has.Length.EqualTo(3));
        foreach(var e in page.Concat(tail))
        {
            Assert.That(e.UserUid,Is.Null);
            Assert.That(e.Nickname,Is.EqualTo("本局将士"));
            Assert.That(e.OfficeTitle,Is.Null);
            Assert.That(e.BannerText,Is.Null);
            Assert.That(e.InfantryCount,Is.Positive);
        }
    }

    [TestCase(false),TestCase(true)]
    public async Task InFlightMatchRetainsTacticsOnlyUntilExplicitNewBattle(bool paused)
    {
        Join();
        Engine.AppointOffice("same","元帅",true);
        Engine.ForceStartFighting();
        if (paused) Engine.PauseMatch();
        await desk.PersistNowAsync();
        var before=Engine.GetSnapshot();
        clock.Now=clock.Now.AddSeconds(1);
        var after=Engine.GetSnapshot();
        Assert.That(after.PeriodTransition,Is.True);
        Assert.That(after.Leaderboards.PeriodTransition,Is.True);
        Assert.That(after.DataScope,Is.EqualTo("live"));
        Assert.That(after.BattleId,Is.EqualTo(before.BattleId));
        Assert.That(after.Phase,Is.EqualTo(before.Phase));
        Assert.That(after.RemainingSeconds,Is.EqualTo(before.RemainingSeconds));
        Assert.That(after.Nations.Sum(n=>n.ActivePlayers),Is.EqualTo(1));
        Assert.That(after.Leaderboards.CurrentMatchTop,Is.Empty);
        Assert.That(Engine.GetAllPlayers(),Is.Empty);
        Assert.That(Engine.GetAllReports(),Is.Empty);
        Assert.That(Engine.AppointOffice("same","元帅",true),Is.False);
        if(paused)Engine.ResumeMatch();
        Settle();
        await desk.PersistNowAsync(true);
        Assert.That(repo.LoadAllPlayers(),Is.Empty);
        Assert.That(repo.ListBackups(),Is.Empty);
        Engine.StartNewMatch(GameModeType.DuelSiege);
        Assert.That(Engine.GetSnapshot().PeriodTransition,Is.False);
        Join();
        Assert.That(Engine.GetAllPlayers().Single().OfficeTitle,Is.Null);
        Assert.That(Engine.GetAllPlayers().Single().SeasonMerit,Is.Zero);
        Assert.That(Engine.GetSnapshot().Leaderboards.NationContributions.Sum(n=>n.TotalMerit),Is.Zero);
    }

    [Test]
    public void AllRankedFreeInputsRemainEligibleWithoutCrownOrFirstPlaceBonus()
    {
        Join("a"); Join("b"); Join("c");
        var ev=View("a");ev.Type="like";ev.Content=null;ev.LikeCount=30;
        Assert.That(Engine.ProcessUnifiedEvent(ev).Accepted,Is.True);
        Assert.That(Engine.ProcessUnifiedEvent(View("b","令2")).Accepted,Is.True);
        var before=Engine.GetSnapshot().Leaderboards.CurrentMatchTop;
        Assert.That(before.Select(p=>p.Merit),Is.EqualTo(new long[]{16,14,10}));
        Settle();
        var s=Engine.GetSnapshot();
        Assert.That(s.Leaderboards.SeasonTop.Select(e=>e.Merit),Is.EqualTo(before.Select(e=>e.Merit)));
        Assert.That(s.Leaderboards.SeasonTop.Any(e=>e.HasCrown),Is.False);
        Assert.That(s.RecentReports[0].Message,Does.Not.Contain("MVP").And.Not.Contain("仅用于单测"));
        Assert.That(s.RecentVisualEvents.Last().Nickname,Is.Null);
        Assert.That(Engine.GetAllPlayers().Any(x=>x.OfficeTitle!=null),Is.False);
    }

    [Test]
    public void OldDatabaseOnlyContributesPermittedPreferences()
    {
        desk.Dispose();
        var root=Path.Combine(Dir,"historical");
        Directory.CreateDirectory(root);
        string path=Path.Combine(root,"fenghuo.db");
        using (var old=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=path,Pooling=false}.ToString()))
        {
            old.Open();
            using var cmd=old.CreateCommand();
            cmd.CommandText="""
            CREATE TABLE users(uid TEXT,nickname TEXT,permanent_merit INTEGER);
            INSERT INTO users VALUES('previous','历史身份测试',12000);
            CREATE TABLE configs(key TEXT PRIMARY KEY,value_json TEXT);
            INSERT INTO configs VALUES('game_config','{"MatchDurationSeconds":900,"DefenderTroopMultiplier":1.97}');
            CREATE TABLE gift_rules(id TEXT PRIMARY KEY,json_data TEXT);
            INSERT INTO gift_rules VALUES('g_heart','{"Id":"g_heart","GiftName":"专属别名","Enabled":false,"DamageValue":9000}');
            """;
            cmd.ExecuteNonQuery();
        }
        var pristine=File.ReadAllBytes(path);
        for(int i=0;i<2;i++)
        {
            var migrated=new FenghuoRepository(root,clock);
            using var app=new BattleRuntimeService(migrated,new BattleWebSocketHub(),NullLogger<BattleRuntimeService>.Instance);
            Assert.That(migrated.DbPath,Is.Not.EqualTo(path));
            Assert.That(migrated.LoadAllPlayers(),Is.Empty);
            Assert.That(app.Engine.GetSnapshot().Leaderboards.PermanentTop,Is.Empty);
            Assert.That(app.Engine.Config.MatchDurationSeconds,Is.EqualTo(900));
            Assert.That(app.Engine.Config.DefenderTroopMultiplier,Is.EqualTo(1.25));
            var r=app.Engine.GiftRules.Single(g=>g.Id=="g_heart");
            Assert.That(r.GiftName,Is.EqualTo("专属别名"));
            Assert.That(r.Enabled,Is.False);
            Assert.That(r.DamageValue,Is.EqualTo(2));
            Assert.That(File.ReadAllBytes(path),Is.EqualTo(pristine));
            Assert.That(File.ReadAllText(Path.Combine(root,"fenghuo-preferences.json")),Does.Not.Contain("历史身份测试"));
        }
    }

    [Test]
    public void ADeskPreferenceSaveCanBeTheFirstRequestOfTheNextMonth()
    {
        Local();
        var settings=desk.ReadGiftRules();
        var row=settings.Rules.Single(r=>r.Id=="g_heart");
        row.GiftName="新月试用名";
        row.Enabled=false;
        var old=repo.DbPath;
        clock.Now=clock.Now.AddSeconds(1);
        // Do not tick, request a snapshot or query health first.
        var result=desk.SaveGiftRules(settings.Rules,settings.Revision);
        Assert.That(result.Error,Is.Null);
        Assert.That(result.Changed,Is.True);
        Assert.That(File.Exists(old),Is.False);
        Assert.That(Engine.PeriodTransition,Is.True);
        Assert.That(repo.LoadAllPlayers(),Is.Empty);
        Reopen();
        var reopened=desk.ReadGiftRules().Rules.Single(r=>r.Id=="g_heart");
        Assert.That(reopened.GiftName,Is.EqualTo(row.GiftName));
        Assert.That(reopened.Enabled,Is.False);
        Assert.That(Engine.GetAllPlayers(),Is.Empty);
    }

    [Test]
    public void SourceFlagsCoverSpectatorsWithoutConvertingThemToParticipants()
    {
        void Check(bool live,bool drill)
        {
            var state=Engine.GetSnapshot();
            var wire=JsonSerializer.SerializeToElement(state,new JsonSerializerOptions(JsonSerializerDefaults.Web));
            Assert.That(wire.GetProperty("liveLocked").GetBoolean(),Is.EqualTo(live));
            Assert.That(wire.GetProperty("drillLocked").GetBoolean(),Is.EqualTo(drill));
            Assert.That(state.LiveParticipation,Is.False);
            Assert.That(state.LiveServiceConnected,Is.False);
            Assert.That(state.Nations.All(n=>n.ActivePlayers==0),Is.True);
        }
        Check(false,false);
        var chatter=View("spectator","只是路过看看");
        Assert.That(Engine.ProcessUnifiedEvent(chatter).CheerRecorded,Is.True);
        Check(true,false);
        var local=View("uid_888","这个阵容好",drill:true);
        Assert.That(Engine.ProcessLocalDrillEvent(Engine.BattleId,local).Accepted,Is.False);
        Check(true,false);
        Engine.StartNewMatch(GameModeType.DuelSiege);
        Check(false,false);
        Assert.That(Engine.ProcessLocalDrillEvent(Engine.BattleId,local).CheerRecorded,Is.True);
        Check(false,true);
        Assert.That(Engine.ProcessUnifiedEvent(chatter).Accepted,Is.False);
        Check(false,true);
        Engine.StartNewMatch(GameModeType.DuelSiege);
        Check(false,false);
    }

    [Test]
    public void RuntimeNeverEnablesAutomaticGiftBands()
    {
        Assert.That(Engine.GiftBandsEnabled,Is.False);
    }

    [Test]
    public async Task RoomAndEpochAreSeparateBoundariesAndFilenamesDoNotGrantAccess()
    {
        Join("identity");
        Engine.AppointOffice("identity","元帅",true);
        Settle();
        await desk.PersistNowAsync(true);
        var a=Engine.GetSnapshot();
        var backupA=repo.ListBackups().Single();
        Assert.That(a.DataPartition,Does.StartWith("live-"));
        Assert.That(a.DataPartition,Is.Not.EqualTo("live-2301"));
        Assert.That(Engine.BeginRoomChange("2302"),Is.Not.Null);
        Engine.StartNewMatch(GameModeType.DuelSiege);
        Assert.That(Engine.BeginRoomChange("2302"),Is.Null);
        Engine.SelectLiveSource("dyhub",2,"2302");
        Engine.EndRoomChange();
        var b=View("identity","赵"); b.RoomId="2302";b.ConnectionEpoch=2;
        Assert.That(Engine.ProcessUnifiedEvent(b).Accepted,Is.True);
        var stateB=Engine.GetSnapshot();
        Assert.That(stateB.DataScope,Is.EqualTo("live"));
        Assert.That(stateB.DataPartition,Is.Not.EqualTo(a.DataPartition));
        Assert.That(stateB.Leaderboards.SeasonTop,Is.Empty);
        Assert.That(Engine.GetAllPlayers().Single().OfficeTitle,Is.Null);
        Assert.That(repo.ListBackups(),Is.Empty);
        string forged=backupA.Replace(a.DataPartition,stateB.DataPartition);
        File.Copy(Path.Combine(repo.BackupDir,backupA),Path.Combine(repo.BackupDir,forged));
        Assert.That(repo.ListBackups(),Does.Not.Contain(forged));
        Assert.That(repo.RestoreBackup(forged),Is.False);
        Assert.That(repo.PersistBattleState(a,[],[]),Is.False);
        Settle(); await desk.PersistNowAsync(true);
        Assert.That(desk.RestoreWhenIdle(forged,Engine.BattleId).Ok,Is.False);
        Assert.That(repo.ListBackups(),Has.Count.EqualTo(1));
        Engine.StartNewMatch(GameModeType.DuelSiege);
        Engine.SelectLiveSource("dyhub",3,"2301");
        var again=View("identity");again.ConnectionEpoch=3;
        Assert.That(Engine.ProcessUnifiedEvent(again).Accepted,Is.True);
        Assert.That(Engine.GetSnapshot().DataPartition,Is.EqualTo(a.DataPartition));
        Assert.That(Engine.GetAllPlayers().Single().OfficeTitle,Is.EqualTo("元帅"));
        Assert.That(Engine.GetAllPlayers().Single().PermanentMerit,Is.EqualTo(10));
        Assert.That(repo.ListBackups(),Is.EquivalentTo(new[]{backupA}));
    }

    [Test]
    public async Task ClockRollbackOrStaleHandleCannotReviveAnExpiredMonth()
    {
        Local(); Settle(); await desk.PersistNowAsync(true);
        var original=repo.DbPath;
        var stale=new FenghuoRepository(Dir,clock);
        var earlier=clock.Now;
        clock.Now=earlier.AddSeconds(2);
        var state=Engine.GetSnapshot();
        Assert.That(state.PeriodId,Is.EqualTo("2028-03"));
        Assert.That(stale.LoadAllPlayers(),Is.Empty);
        Assert.That(stale.ListBackups(),Is.Empty);
        Assert.Throws<InvalidOperationException>(()=>stale.SaveConfig(new GameConfig()));
        Assert.That(File.Exists(original),Is.False);
        clock.Now=earlier;
        Assert.Throws<InvalidOperationException>(()=>Engine.GetSnapshot());
        Assert.Throws<InvalidOperationException>(()=>new FenghuoRepository(Dir,clock));
        Assert.That(File.Exists(original),Is.False);
        clock.Now=earlier.AddSeconds(3);
        Assert.That(Engine.GetSnapshot().Leaderboards.SeasonTop,Is.Empty);
    }

    [Test]
    public async Task ConcurrentSnapshotSaveAndSwitchNeverMixAccounts()
    {
        var engine=Engine;
        var save=Task.Run(async()=>{
            for(int i=0;i<24;i++)await desk.PersistNowAsync();
        });
        var read=Task.Run(()=>{
            for(int i=0;i<150;i++)
            {
                var snapshot=engine.GetSnapshot();
                Assert.That(snapshot.DataScope,Is.EqualTo(snapshot.Leaderboards.DataScope));
                Assert.That(snapshot.DataPartition,Is.EqualTo(snapshot.Leaderboards.DataPartition));
                Assert.That(snapshot.Leaderboards.SeasonTop.All(e=>snapshot.DataScope=="live" ? e.Uid=="real" : e.Uid=="uid_888"),Is.True);
            }
        });
        var rotate=Task.Run(()=>{
            for(int i=0;i<4;i++)
            {
                Local();Settle();engine.StartNewMatch(GameModeType.DuelSiege);
                Join("real");Settle();engine.StartNewMatch(GameModeType.DuelSiege);
            }
        });
        await Task.WhenAll(save,read,rotate).WaitAsync(TimeSpan.FromSeconds(12));
        await desk.PersistNowAsync();
        Reopen();
        Assert.That(Engine.GetAllPlayers().Single().Uid,Is.EqualTo("uid_888"));
        Assert.That(Engine.GetAllPlayers().Single().SeasonMerit,Is.EqualTo(40));
        Join("real");
        Assert.That(Engine.GetAllPlayers().Single().Uid,Is.EqualTo("real"));
        Assert.That(Engine.GetAllPlayers().Single().SeasonMerit,Is.EqualTo(40));
    }

    [Test]
    public async Task SavedConfigIsSharedButProfilesAreNotAndExpiryAlsoRunsOnColdStart()
    {
        var rules=desk.ReadGiftRules();
        rules.Rules[0].GiftName="本房自定";
        Assert.That(desk.SaveGiftRules(rules.Rules,rules.Revision).Error,Is.Null);
        repo.SaveConfig(new GameConfig{MatchDurationSeconds=2700});
        Join();Settle();await desk.PersistNowAsync(true);
        var oldFiles=Directory.GetFiles(Dir,"*.db",SearchOption.AllDirectories);
        Assert.That(oldFiles.Length,Is.GreaterThanOrEqualTo(3));
        clock.Now=clock.Now.AddMonths(3);
        Reopen();
        Assert.That(oldFiles.Any(File.Exists),Is.False);
        Assert.That(Engine.GetAllPlayers(),Is.Empty);
        Assert.That(Engine.GetSnapshot().MatchDurationSeconds,Is.EqualTo(2700));
        Assert.That(desk.ReadGiftRules().Rules[0].GiftName,Is.EqualTo("本房自定"));
        Join();
        Assert.That(Engine.GetAllPlayers().Single().SeasonMerit,Is.Zero);
        Assert.That(repo.ListBackups(),Is.Empty);
    }
}
