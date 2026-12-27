using Fenghuo.Server.Services;
using Fenghuo.Shared.Engine;
using Fenghuo.Shared.Models;
using Fenghuo.Shared.Protocol;
using NUnit.Framework;

namespace Fenghuo.Tests;

// Test planning and the fail-closed engine boundary only. Never invoke the
// runtime batch endpoint or any real room or delivery path.
[TestFixture]
public sealed class MockBurstPlanTests
{
    [Test]
    public void ConsecutiveBatchesDoNotRecycleUsersAndEachNationHasAllLanes()
    {
        var one = BattleRuntimeService.PlanMockBurst(12, false, []);
        var two = BattleRuntimeService.PlanMockBurst(12, false, []);
        Assert.That(one.Concat(two).Select(s => s.Uid).Distinct().Count(), Is.EqualTo(24));
        Assert.That(one.All(s => s.GiftName == null && s.Nickname.StartsWith("演练·")), Is.True);
        Assert.That(one.Select(s => s.Nation).Distinct(), Is.EquivalentTo(new[]{"齐", "楚", "燕", "赵"}));
        foreach (var nation in one.GroupBy(s => s.Nation))
            Assert.That(nation.Select(s => s.Lane), Is.EquivalentTo(new[]{"令1", "令2", "令3"}));
    }

    [Test]
    public void DrillNamesFitMountedLabelsAndContinueAcrossBatchesWithoutChangingIdentityOrOrders()
    {
        var match = new BattleEngine().GetSnapshot();
        var roster = new List<BattleRuntimeService.MockSeat>();
        foreach (int count in new[] { 40, 500, 500, 500, 100 })
        {
            var batch = BattleRuntimeService.PlanMockBurst(count, false, [], match);
            Assert.That(batch.Length, Is.EqualTo(count));
            Assert.That(batch[0].Lane, Is.EqualTo("令1"));
            Assert.That(batch[0].Nation, Is.EqualTo("齐"));
            roster.AddRange(batch);
            foreach (var nation in match.Nations.Where(n => n.Side != FactionSide.Neutral))
                nation.ActivePlayers += count / 2;
        }
        Assert.That(roster.Take(40).Select(s => s.Nickname[3]).Distinct().Count(), Is.EqualTo(40));
        Assert.That(roster.Take(40).Select(s => s.Nickname[4]).Distinct().Count(), Is.EqualTo(40));
        Assert.That(roster.Take(1600).Select(s => s.Nickname), Is.All.Match(@"^演练·[\u4E00-\u9FFF]{2}$"));
        Assert.That(roster.Select(s => s.Nickname).Distinct().Count(), Is.EqualTo(roster.Count));
        Assert.That(roster.Select(s => s.Uid), Is.All.Match(@"^mock_u_[0-9a-f]{32}_\d{1,3}$"));
        Assert.That(roster.Select(s => s.Uid).Distinct().Count(), Is.EqualTo(roster.Count));
    }

    [Test]
    public void UsesOnlyDistinctCurrentlyEnabledNamesAndRespectsSmallCaps()
    {
        var rules = BattleEngine.DefaultGiftRules();
        var all = BattleRuntimeService.PlanMockBurst(12, true, rules);
        Assert.That(all.Where(s => s.GiftName != null).Select(s => s.GiftName),
            Is.EquivalentTo(rules.Select(r => r.GiftName)));
        Assert.That(all.Count(s => s.GiftName != null), Is.EqualTo(11));
        foreach (var rule in rules) rule.Enabled = false;
        Assert.That(BattleRuntimeService.PlanMockBurst(12, true, rules).All(s => s.GiftName == null), Is.True);
        rules.Add(new GiftRule { GiftName = "花灯", Enabled = true });
        rules.Add(new GiftRule { GiftName = "花灯", Enabled = true });
        rules.Add(new GiftRule { GiftName = "  ", Enabled = true });
        rules.Add(new GiftRule { GiftName = "小心心", Enabled = true }); // earlier disabled rule owns that name
        var seats = BattleRuntimeService.PlanMockBurst(12, true, rules);
        Assert.That(seats.Where(s => s.GiftName != null).Select(s => s.GiftName), Is.EqualTo(new[]{"花灯"}));
        for (int i = 0; i < 25; i++) rules.Add(new GiftRule { GiftName = $"演练道具{i}", Enabled = true });
        seats = BattleRuntimeService.PlanMockBurst(9000, true, rules);
        Assert.That(seats.Length, Is.EqualTo(500));
        Assert.That(seats.Count(s => s.GiftName != null), Is.EqualTo(26));
        Assert.That(seats.TakeLast(26).Select(s => s.GiftName).Distinct().Count(), Is.EqualTo(26));
        Assert.That(BattleRuntimeService.PlanMockBurst(2, true, rules).Length, Is.EqualTo(2));
        Assert.That(BattleRuntimeService.PlanMockBurst(0, true, rules), Is.Empty);
    }

    [Test]
    public void RejectsStaleSettledOrLiveDrillStepsBeforeAnyRosterMutation()
    {
        var engine = new BattleEngine();
        var old = engine.BattleId;
        engine.StartNewMatch(GameModeType.DualAlliance);
        var command = new UnifiedEvent { Platform = "mock", User = new EventUser { Id = "local" }, Content = "齐" };
        Assert.That(engine.ProcessLocalDrillEvent(old, command).Reason, Is.EqualTo("battle_changed"));
        engine.UpdateAdapterHealth(new AdapterHealthReport { AdapterId = "dyhub", Connected = true, CommentChannelOk = true });
        Assert.That(engine.ProcessLocalDrillEvent(engine.BattleId, command).Reason, Is.EqualTo("live_match_active"));
        command.Platform = "douyin";
        Assert.That(engine.ProcessLocalDrillEvent(engine.BattleId, command).Reason, Is.EqualTo("invalid_drill_source"));
        command.Platform = "mock";
        engine.CompleteMatch("终场", []);
        Assert.That(engine.ProcessLocalDrillEvent(engine.BattleId, command).Reason, Is.EqualTo("match_settled"));
        Assert.That(engine.GetAllPlayers(), Is.Empty);
        Assert.That(engine.GetAllReports().Any(r => r.EventType == "join"), Is.False);
    }
}
