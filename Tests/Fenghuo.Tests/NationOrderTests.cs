using Fenghuo.Shared.Engine;
using Fenghuo.Shared.Models;
using Fenghuo.Shared.Protocol;
using NUnit.Framework;

namespace Fenghuo.Tests;

[TestFixture]
public sealed class NationOrderTests
{
    private static readonly string[] BaseNames = ["齐国", "楚国", "燕国", "赵国"];
    private static readonly string[] Kingdoms = ["魏国", "蜀国", "吴国", "群雄"];
    private static readonly string[] Guardians = ["青龙军", "朱雀军", "玄武军", "白虎军"];
    private static Dictionary<NationId, string> Theme(string[] names) =>
        Enum.GetValues<NationId>().ToDictionary(id => id, id => names[(int)id]);

    [Test]
    public void DeskPresetsAreExactCompleteAndBoundToTheirNation()
    {
        foreach (var labels in new[] { BaseNames, Kingdoms, Guardians })
        {
            var original = Theme(labels);
            Assert.That(BattleEngine.IsNationPreset(original), Is.True);
            foreach (var id in original.Keys)
            {
                var copy = Theme(labels);
                copy.Remove(id);
                Assert.That(BattleEngine.IsNationPreset(copy), Is.False);
                copy[(NationId)99] = original[id];
                Assert.That(BattleEngine.IsNationPreset(copy), Is.False);
                copy = Theme(labels);
                copy[id] = original[id] + " ";
                Assert.That(BattleEngine.IsNationPreset(copy), Is.False);
            }
        }
        Assert.That(BattleEngine.IsNationPreset(Theme(["齐国", "楚国", "吴国", "赵国"])), Is.False);
        Assert.That(BattleEngine.IsNationPreset(Theme(["楚国", "齐国", "燕国", "赵国"])), Is.False);
    }
    private static Dictionary<NationId, FactionSide> Exchange(NationId guard) => new()
    {
        [NationId.Qi] = FactionSide.Defender, [guard] = FactionSide.Attacker
    };
    private static EventIngestionDecision Command(BattleEngine b, string uid, string text) =>
        b.ProcessUnifiedEvent(new UnifiedEvent { User = new EventUser { Id = uid, Nickname = uid }, Content = text },
            bypassAdapterCheck: true);

    [TestCase(GameModeType.DualAlliance, NationId.Yan)]
    [TestCase(GameModeType.ThreeSiegeOne, NationId.Zhao)]
    public void DeployedViewersCanSwapSidesInPreparationWithoutMovingCountries(GameModeType mode, NationId previousGuard)
    {
        var b = new BattleEngine();
        b.EnableFieldAuthority();
        b.StartNewMatch(mode);
        Command(b, "one", "齐");
        Command(b, "two", BaseNames[(int)previousGuard]);
        var sides = Exchange(previousGuard);
        Assert.That(b.TrySetNationSides(sides, Theme(Guardians), out var receipt, out var reason, b.BattleId), Is.True);
        Assert.That(reason, Is.Null);
        Assert.That(receipt!.Summary, Does.Contain("阵营"));
        var s = b.GetSnapshot();
        Assert.That(s.Nations.Count(n => n.Side == FactionSide.Defender), Is.EqualTo(mode == GameModeType.DualAlliance ? 2 : 1));
        Assert.That(s.Nations.Single(n => n.Id == NationId.Qi).Side, Is.EqualTo(FactionSide.Defender));
        Assert.That(s.Nations.Single(n => n.Id == previousGuard).Side, Is.EqualTo(FactionSide.Attacker));
        Assert.That(s.Strongholds.All(h => h.OwnerNation == NationId.Qi), Is.True);
        Assert.That(s.Nations.Sum(n => n.ActivePlayers), Is.EqualTo(2));
        Assert.That(b.GetAllPlayers().All(p => p.JoinedCurrentMatch && p.MatchMerit == 10), Is.True);
        b.ForceStartFighting();
        Assert.That(b.TrySetNationSides(sides, Theme(Guardians), out receipt, out _), Is.True);
        Assert.That(receipt!.Summary, Is.Null);
        Assert.That(b.TrySetNationSides(sides, Theme(Kingdoms), out receipt, out _), Is.True);
        Assert.That(receipt!.Summary, Is.EqualTo("四国名号已更改"));

        var units = Enum.GetValues<NationId>().ToDictionary(id => id, id => new FieldStrength(0, 0, [0,0,0]));
        units[previousGuard] = new FieldStrength(1, 0, [1,0,0]);
        Assert.That(b.ObserveField(b.BattleId, 0, 1, 1, units), Is.True);
        b.TickOneSecond();
        var h = b.GetSnapshot().Strongholds.First();
        int expected = mode == GameModeType.DualAlliance ? 11 : (int)(11 / (1 + b.Config.ThreeSiegeOneDefenderBonus));
        Assert.That(h.MaxHp - h.CurrentHp, Is.EqualTo(expected));
        Assert.That(b.GetSnapshot().Nations.Single(n => n.Id == previousGuard).MatchDamage, Is.EqualTo(expected));

        var revert = new Dictionary<NationId, FactionSide> { [NationId.Qi] = FactionSide.Attacker, [previousGuard] = FactionSide.Defender };
        Assert.That(b.TrySetNationSides(revert, Theme(BaseNames), out receipt, out reason), Is.False);
        Assert.That(reason, Is.EqualTo("sides_prepare_only"));
        Assert.That(receipt, Is.Null);
        Assert.That(b.GetSnapshot().Nations.Single(n => n.Id == NationId.Qi).Name, Is.EqualTo("魏国"));
        Assert.That(b.GetSnapshot().FieldReady, Is.True);
        b.PauseMatch();
        Assert.That(b.TrySetNationSides(revert, null, out _, out reason), Is.False);
        Assert.That(reason, Is.EqualTo("sides_prepare_only"));
    }

    [TestCase(GameModeType.DualAlliance, "sides_require_2v2")]
    [TestCase(GameModeType.ThreeSiegeOne, "sides_require_3v1")]
    public void BadBalanceOrStaleRequestLeavesBothNamesAndOwnersUntouched(GameModeType mode, string code)
    {
        var b = new BattleEngine();
        b.StartNewMatch(mode);
        var before = b.GetSnapshot().Strongholds.First().OwnerNation;
        foreach (var side in new[]{FactionSide.Attacker, FactionSide.Defender, FactionSide.Independent, (FactionSide)99})
        {
            var all = Enum.GetValues<NationId>().ToDictionary(id => id, _ => side);
            Assert.That(b.TrySetNationSides(all, Theme(Kingdoms), out var receipt, out var reason), Is.False);
            Assert.That(receipt, Is.Null);
            Assert.That(reason, Is.EqualTo(code));
        }
        Assert.That(b.TrySetNationSides(null, Theme(Kingdoms), out _, out var error, "old"), Is.False);
        Assert.That(error, Is.EqualTo("battle_changed"));
        Assert.That(b.TrySetNationSides(Exchange(before!.Value), new Dictionary<NationId,string> { [NationId.Yan] = " " },
            out _, out error), Is.False);
        Assert.That(error, Is.EqualTo("invalid_nation_name"));
        Assert.That(b.TrySetNationSides(Exchange((NationId)99), Theme(Kingdoms), out _, out error), Is.False);
        Assert.That(error, Is.EqualTo("invalid_nation"));
        Assert.That(b.GetSnapshot().Strongholds.All(h => h.OwnerNation == before), Is.True);
        Assert.That(b.GetSnapshot().Nations.Select(n => n.Name), Is.EqualTo(BaseNames));
        Assert.That(b.GetSnapshot().Nations.First().Side, Is.EqualTo(FactionSide.Attacker));
    }

    [TestCase(GameModeType.FourSeals)]
    [TestCase(GameModeType.DiplomacyWar)]
    public void OpenModesKeepTheirIndependentTeamsAndAllowThemeChanges(GameModeType mode)
    {
        var b = new BattleEngine();
        b.StartNewMatch(mode);
        Assert.That(b.TrySetNationSides(Exchange(NationId.Yan), Theme(Kingdoms), out _, out var error), Is.False);
        Assert.That(error, Is.EqualTo("sides_mode_unsupported"));
        var unchanged = Enum.GetValues<NationId>().ToDictionary(id => id, _ => FactionSide.Independent);
        Assert.That(b.TrySetNationSides(unchanged, Theme(Guardians), out _, out _), Is.True);
        Assert.That(b.GetSnapshot().Nations.All(n => n.Side == FactionSide.Independent), Is.True);
    }

    [TestCase(GameModeType.DuelSiege)]
    [TestCase(GameModeType.DualAlliance)]
    [TestCase(GameModeType.ThreeSiegeOne)]
    [TestCase(GameModeType.OneSiegeThree)]
    [TestCase(GameModeType.FourSeals)]
    [TestCase(GameModeType.DiplomacyWar)]
    public void ResultKeepsItsCountryNamesUntilTheNextMatch(GameModeType mode)
    {
        var battle = new BattleEngine();
        battle.StartNewMatch(mode);
        Assert.That(battle.TrySetNationSides(null, Theme(Kingdoms), out _, out _), Is.True);
        var id = battle.BattleId;
        Assert.That(battle.CompleteMatch("群雄获胜", [NationId.Zhao]), Is.True);
        Assert.That(battle.TrySetNationSides(null, Theme(Guardians), out var receipt, out var reason, id), Is.False);
        Assert.That(reason, Is.EqualTo("match_settled"));
        Assert.That(receipt, Is.Null);
        var final = battle.GetSnapshot();
        Assert.That(final.WinnerSummary, Is.EqualTo("群雄获胜"));
        Assert.That(final.Nations.Single(n => n.Id == NationId.Zhao).Name, Is.EqualTo("群雄"));
        Assert.That(battle.TrySetNationSides(null, Theme(Kingdoms), out receipt, out _, id), Is.True);
        Assert.That(receipt!.Summary, Is.Null);
        // A queued update from the old battle must not affect a newly selected pair.
        battle.StartNewMatch(GameModeType.DuelSiege, skipPrep: true, duelAttacker: NationId.Yan, duelDefender: NationId.Chu);
        Assert.That(battle.TrySetNationSides(null, Theme(Guardians), out _, out reason, id), Is.False);
        Assert.That(reason, Is.EqualTo("battle_changed"));
        Assert.That(battle.TrySetNationSides(null, Theme(Guardians), out _, out _, battle.BattleId), Is.True);
        var next = battle.GetSnapshot();
        Assert.That(next.Nations.Single(n => n.Side == FactionSide.Attacker).ShortName, Is.EqualTo("玄武"));
        Assert.That(next.Nations.Single(n => n.Side == FactionSide.Defender).ShortName, Is.EqualTo("朱雀"));
    }

    [Test]
    public void LoneDefenderSuppliesTheStandardUntilItLeaves()
    {
        var b = new BattleEngine();
        b.StartNewMatch(GameModeType.DualAlliance);
        Assert.That(Command(b, "z", "赵").Accepted, Is.True);
        Assert.That(b.GetSnapshot().Strongholds.All(h => h.OwnerNation == NationId.Zhao), Is.True);
        Command(b, "y", "燕");
        Assert.That(b.GetSnapshot().Strongholds.All(h => h.OwnerNation == NationId.Zhao), Is.True);
        Command(b, "z", "齐");
        Assert.That(b.GetSnapshot().Strongholds.All(h => h.OwnerNation == NationId.Yan), Is.True);
        b.StartNewMatch(GameModeType.FourSeals);
        Command(b, "z", "赵");
        Assert.That(b.GetSnapshot().Strongholds.All(h => h.OwnerNation == null), Is.True);
    }

    [Test]
    public void NextMatchStillUsesItsSelectedOrRotatedLineup()
    {
        var b = new BattleEngine();
        b.SetNationSides(Exchange(NationId.Yan));
        b.StartNewMatch(GameModeType.DualAlliance, rotateDualAllianceSides: true);
        Assert.That(b.GetSnapshot().Nations.Where(n => n.Side == FactionSide.Defender).Select(n => n.Id),
            Is.EquivalentTo(new[] { NationId.Qi, NationId.Chu }));
        b.StartNewMatch(GameModeType.ThreeSiegeOne, threeSiegeDefender: NationId.Yan);
        Assert.That(b.GetSnapshot().Strongholds.All(h => h.OwnerNation == NationId.Yan), Is.True);
        b.StartNewMatch(GameModeType.DualAlliance);
        Assert.That(b.GetSnapshot().Nations.Where(n => n.Side == FactionSide.Defender).Select(n => n.Id),
            Is.EquivalentTo(new[] { NationId.Yan, NationId.Zhao }));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void PresetAndOriginalNamesRoundTripWithoutTreatingChatAsOrders(bool guardian)
    {
        var original = new BattleEngine();
        string[] full = guardian ? Guardians : Kingdoms;
        string[] shortNames = guardian ? ["青龙","朱雀","玄武","白虎"] : ["魏","蜀","吴","群雄"];
        original.UpdateNationNames(Theme(full));
        var b = new BattleEngine();
        b.HydratePersistentState(new GameConfig(), [], [], original.GetSnapshot().Nations);
        b.StartNewMatch(GameModeType.DiplomacyWar, skipPrep: true);
        Assert.That(b.GetSnapshot().Nations.Select(n => n.ShortName), Is.EqualTo(shortNames));
        Assert.That(b.GetSnapshot().Nations.Select(n => n.BannerEmblem), Is.EqualTo(shortNames));
        foreach (var text in new[]{"青", "群", "龙", "盟朱", "盟群", "魏国好", "青龙军最强", "加入 吴国吧",
                                    "我想加入白虎", "盟加入蜀", guardian ? "蜀" : "玄武"})
            Command(b, "idle", text);
        Assert.That(b.GetAllPlayers(), Is.Empty);

        for (int i = 0; i < 4; i++)
        {
            Command(b, $"short{i}", shortNames[i]);
            Command(b, $"full{i}", "加入 " + full[i]);
            Command(b, $"classic{i}", BaseNames[i][..1]);
            Assert.That(b.GetSnapshot().Nations.Single(n => n.Id == (NationId)i).ActivePlayers, Is.EqualTo(3));
            Assert.That(b.GetAllReports().Last().Message, Does.Contain(full[i]));
        }
        Command(b, "short3", "盟" + full[0]);
        Assert.That(b.GetAllReports().Last().Message, Does.Contain("盟" + shortNames[3]));
        Command(b, "short0", "盟 " + shortNames[3]);
        Assert.That(b.GetAllReports().Last().Message, Does.Contain(full[0]).And.Contain(full[3]));
        b.UpdateNationNames(Theme(BaseNames));
        Command(b, "dropped", shortNames[2]);
        b.UpdateNationNames(new Dictionary<NationId,string> { [NationId.Yan] = "大家好" });
        Command(b, "dropped", "大家好");
        Assert.That(b.GetAllPlayers().Any(p => p.Uid == "dropped"), Is.False);
    }
}
