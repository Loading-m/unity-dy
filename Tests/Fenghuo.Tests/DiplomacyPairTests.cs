using Fenghuo.Shared.Engine;
using Fenghuo.Shared.Models;
using Fenghuo.Shared.Protocol;
using NUnit.Framework;
using static Fenghuo.Shared.Models.NationId;

namespace Fenghuo.Tests;

[TestFixture]
public sealed class DiplomacyPairTests
{
    [Test]
    public void ANewPactClearsOnlyAffectedProposalsAndTheOtherPairCanStillForm()
    {
        var system = new DiplomacySystem();
        var config = new GameConfig();
        system.Reset(config, openImmediately: true);
        string? Vote(NationId from, NationId to) => system.CastVote(from.ToString(), from, to, config, 1_000).Reason;
        Assert.That(Vote(Yan, Zhao), Is.EqualTo("vote_recorded"));
        Assert.That(Vote(Yan, Chu), Is.EqualTo("vote_recorded"));
        Assert.That(Vote(Qi, Zhao), Is.EqualTo("vote_recorded"));
        Assert.That(Vote(Qi, Chu), Is.EqualTo("vote_recorded"));
        Assert.That(Vote(Chu, Qi), Is.EqualTo("alliance_formed"));
        Assert.That(Vote(Qi, Chu), Is.EqualTo("already_allied"));
        Assert.That(Vote(Chu, Yan), Is.EqualTo("alliance_occupied"));
        Assert.That(Vote(Yan, Chu), Is.EqualTo("alliance_occupied"));
        Assert.That(Vote(Zhao, Qi), Is.EqualTo("alliance_occupied"));
        Assert.That(system.GetSnapshot(1_000).PendingVotes, Is.EqualTo(new Dictionary<string, int> { ["Yan->Zhao"] = 1 }));
        Assert.That(Vote(Zhao, Yan), Is.EqualTo("alliance_formed"));
        var current = system.GetSnapshot(1_000);
        Assert.That(current.PendingVotes, Is.Empty);
        Assert.That(current.ActiveAlliances.Count, Is.EqualTo(2));
        Assert.That(system.GetAllies(Qi, 1_000), Is.EquivalentTo(new[] { Qi, Chu }));
        Assert.That(system.GetAllies(Zhao, 1_000), Is.EquivalentTo(new[] { Zhao, Yan }));
        Assert.That(Vote(Chu, Zhao), Is.EqualTo("alliance_occupied"));
    }

    [Test]
    public void ExpiryReleasesOnlyThatPairAndRequiresFreshVotes()
    {
        var system = new DiplomacySystem();
        var config = new GameConfig { DiplomacyDurationSeconds = 12 };
        system.Reset(config, openImmediately: true);
        string? Vote(NationId from, NationId to, long now) =>
            system.CastVote(from.ToString(), from, to, config, now).Reason;
        Vote(Yan, Chu, 0);
        Vote(Qi, Chu, 0);
        Vote(Chu, Qi, 0);
        Vote(Yan, Zhao, 2_000);
        Vote(Zhao, Yan, 2_000);
        Assert.That(system.Tick(12, config, 12_000).Count, Is.EqualTo(1));
        Assert.That(system.GetAllies(Chu, 12_000), Is.EqualTo(new[]{Chu}));
        Assert.That(Vote(Chu, Yan, 12_000), Is.EqualTo("alliance_occupied"));
        Assert.That(system.Tick(2, config, 14_000).Count, Is.EqualTo(1));
        Assert.That(Vote(Chu, Yan, 14_000), Is.EqualTo("vote_recorded"));
        Assert.That(system.GetSnapshot(14_000).ActiveAlliances, Is.Empty);
        Assert.That(Vote(Yan, Chu, 14_000), Is.EqualTo("alliance_formed"));
        system.Reset(config, openImmediately: true);
        Assert.That(system.GetSnapshot(14_000).ActiveAlliances, Is.Empty);
        Assert.That(Vote(Yan, Qi, 14_000), Is.EqualTo("vote_recorded"));
    }

    [TestCase("齐", "楚", "燕", "赵")]
    [TestCase("燕", "齐", "赵", "楚")]
    [TestCase("赵", "燕", "楚", "齐")]
    public void NoOverlapNoMeritForRefusedVoteAndNoEnumerationBias(string first, string shared, string third, string fourth)
    {
        var engine = new BattleEngine();
        engine.StartNewMatch(GameModeType.DiplomacyWar, skipPrep: true);
        EventIngestionDecision Input(string country, string? proposal = null) => engine.ProcessUnifiedEvent(new UnifiedEvent
        {
            User = new EventUser { Id = country, Nickname = country },
            Content = proposal == null ? country : "盟" + proposal
        }, bypassAdapterCheck: true);
        foreach (var side in new[] { first, shared, third, fourth })
            Assert.That(Input(side).Accepted, Is.True);
        Assert.That(Input(first, shared).Accepted && Input(shared, first).Accepted, Is.True);
        var before = engine.GetAllPlayers().Sum(p => p.MatchMerit);
        int reports = engine.GetAllReports().Count;
        Assert.That(Input(shared, third).Reason, Is.EqualTo("alliance_occupied"));
        Assert.That(Input(third, shared).Reason, Is.EqualTo("alliance_occupied"));
        Assert.That(engine.GetAllPlayers().Sum(p => p.MatchMerit), Is.EqualTo(before));
        Assert.That(engine.GetAllReports().Count, Is.EqualTo(reports));
        engine.SettleCombatRound();
        foreach (var nation in engine.GetSnapshot().Nations)
            Assert.That(nation.SealScore, Is.EqualTo(nation.ShortName == first || nation.ShortName == shared ? 25 : 0));
        Assert.That(Input(third, fourth).Accepted && Input(fourth, third).Accepted, Is.True);
        engine.SettleCombatRound();
        var snapshot = engine.GetSnapshot();
        Assert.That(snapshot.Diplomacy.ActiveAlliances.Count, Is.EqualTo(2));
        Assert.That(snapshot.Nations.Sum(n => n.SealScore), Is.EqualTo(50));
        Assert.That(snapshot.Strongholds.Single(h => h.LaneIndex == 1).OwnerNation, Is.Null);
    }
}
