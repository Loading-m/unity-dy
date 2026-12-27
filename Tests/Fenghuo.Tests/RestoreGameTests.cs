using Fenghuo.Server.Hubs;
using Fenghuo.Server.Services;
using Fenghuo.Server.Storage;
using Fenghuo.Shared.Models;
using Fenghuo.Shared.Protocol;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace Fenghuo.Tests;

[TestFixture]
public sealed class RestoreGameTests
{
    private DirectoryInfo _root = null!;
    private BattleRuntimeService _runtime = null!;
    private string _backup = "";

    [SetUp]
    public void SetUp()
    {
        _root = Directory.CreateTempSubdirectory("fenghuo-idle-restore-");
        _runtime = new BattleRuntimeService(new FenghuoRepository(_root.FullName),
            new BattleWebSocketHub(), NullLogger<BattleRuntimeService>.Instance);
        _runtime.Repository.SaveConfig(new GameConfig { MatchDurationSeconds = 5400 });
        _backup = _runtime.Repository.CreateBackup("safe");
        _runtime.Repository.SaveConfig(new GameConfig { MatchDurationSeconds = 600 });
    }

    [TearDown]
    public void TearDown()
    {
        _runtime.Dispose();
        _root.Delete(true);
    }

    private void Join()
    {
        var b = _runtime.Engine;
        var e = new UnifiedEvent { Type="comment", Content="齐", User=new EventUser { Id="uid_888", Nickname="练习" },
            Platform="mock", AdapterId="mock", RoomId="local_room" };
        Assert.That(b.ProcessLocalDrillEvent(b.BattleId,e).Accepted,Is.True);
    }

    [TestCase("missing")]
    [TestCase("stale")]
    [TestCase("joined")]
    [TestCase("fighting")]
    [TestCase("paused")]
    [TestCase("bad-file")]
    public void FailedRestoresLeaveBothDbAndCurrentMatchUntouched(string failure)
    {
        var b = _runtime.Engine;
        string id = b.BattleId;
        if (failure=="joined") Join();
        if (failure=="missing") _backup="missing.db";
        if (failure=="fighting" || failure=="paused") b.ForceStartFighting();
        if (failure=="paused") b.PauseMatch();
        if (failure=="bad-file") {
            _backup="unreadable.db";
            File.WriteAllText(Path.Combine(_runtime.Repository.BackupDir,_backup),"missing backup");
        }
        var phase = b.Phase;
        var outcome = _runtime.RestoreWhenIdle(_backup,failure=="stale"?"old":id);
        Assert.That(outcome.Ok,Is.False);
        Assert.That(b.BattleId,Is.EqualTo(id));
        Assert.That(b.Phase,Is.EqualTo(phase));
        Assert.That(_runtime.Repository.LoadConfig().MatchDurationSeconds,Is.EqualTo(600));
    }

    [Test]
    public void SavedSkipPrepCannotImmediatelyLaunchARestoredGame()
    {
        var engine = _runtime.Engine;
        _runtime.Repository.SaveConfig(new GameConfig { PrepDurationSeconds = 0 });
        var file = _runtime.Repository.CreateBackup("instant");
        Assert.That(_runtime.RestoreWhenIdle(file,engine.BattleId).Ok,Is.True);
        Assert.That(engine.Config.PrepDurationSeconds,Is.Zero);
        Assert.That(engine.Phase,Is.EqualTo(BattlePhase.Preparing));
        engine.TickOneSecond();
        Assert.That(engine.RemainingSeconds,Is.EqualTo(60));
        engine.StartNewMatch(engine.Mode);
        Assert.That(engine.Phase,Is.EqualTo(BattlePhase.Fighting));
    }

    [Test]
    public async Task EmptyLobbyMayRestoreWithoutRetainingPlayersOrTheOldDuration()
    {
        var b = _runtime.Engine;
        Join();
        b.StartNewMatch(GameModeType.ThreeSiegeOne,threeSiegeDefender:NationId.Chu);
        await _runtime.PersistNowAsync();
        Assert.That(b.GetAllPlayers(),Is.Not.Empty);
        string id = b.BattleId;
        var outcome = _runtime.RestoreWhenIdle(_backup,id);
        Assert.That(outcome.Ok,Is.True,outcome.Message);
        Assert.That(_runtime.Repository.ListBackups().Any(x=>x.Contains("before_restore")),Is.True);
        Assert.That(b.GetAllPlayers(),Is.Empty);
        Assert.That(b.BattleId,Is.Not.EqualTo(id));
        Assert.That(b.Phase,Is.EqualTo(BattlePhase.Preparing));
        var s = b.GetSnapshot();
        Assert.That(s.Nations.Single(n=>n.Side==FactionSide.Defender).Id,Is.EqualTo(NationId.Chu));
        Assert.That(s.MatchDurationSeconds,Is.EqualTo(5400));
        Assert.That(s.Strongholds.First().MaxHp,Is.EqualTo(3600));
        await _runtime.PersistNowAsync();
        Assert.That(_runtime.Repository.LoadAllPlayers(),Is.Empty);
    }
}
