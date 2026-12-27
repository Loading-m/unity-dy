using System.Text.Json;
using Fenghuo.Shared.Engine;
using Fenghuo.Shared.Models;
using Fenghuo.Shared.Protocol;
using NUnit.Framework;
using static Fenghuo.Shared.Models.GameModeType;
using static Fenghuo.Shared.Models.NationId;

namespace Fenghuo.Tests;

[TestFixture]
public sealed class CommandLedgerTests
{
    private sealed class Clock : TimeProvider
    {
        public long Ms = 1_850_000_000_000;
        public override long TimestampFrequency => 1000;
        public override long GetTimestamp() => Ms;
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.FromUnixTimeMilliseconds(Ms);
    }
    private Clock clock = null!;
    private BattleEngine game = null!;
    private BattleSnapshot State => game.GetSnapshot();
    private NationState Country(NationId id) => State.Nations.Single(n => n.Id == id);

    [SetUp]
    public void Init()
    {
        game = new BattleEngine(false, copyNationSnapshots:true);
        clock = new Clock();
        game.EnableRuntimeFieldClock(clock);
    }

    private void Start(GameModeType mode = DuelSiege, bool prep = false)
    {
        game.StartNewMatch(mode, skipPrep:!prep, threeSiegeDefender:Zhao);
        foreach (string n in new[]{"齐","赵"})
            Assert.That(game.ProcessUnifiedEvent(new UnifiedEvent
                { User = new EventUser{Id=n,Nickname=n}, Content=n }, true).Accepted);
    }

    private VisualActionEvent Command(string id = "g_slap", string n = "齐")
    {
        var e = new UnifiedEvent
        {
            User = new EventUser{Id=n,Nickname=n}, Type="gift", Timestamp=clock.Ms,
            Gift = new GiftPayload{GiftName=game.GiftRules.Single(r=>r.Id==id).GiftName,RepeatCount=1}
        };
        Assert.That(game.ProcessUnifiedEvent(e,true).Accepted);
        Assert.That(game.ProcessUnifiedEvent(e,true).Accepted,Is.False);
        return State.RecentVisualEvents.Last();
    }

    private bool Sample(int stage, long? qi=0, long? zhao=0, bool legacy=false,
        string? battle=null, int? round=null, long? at=null)
    {
        var roster = Enum.GetValues<NationId>().ToDictionary(n=>n,n=>new FieldStrength(
            n==Qi?3:0,0,n==Qi?(stage==3?[1,1,1]:[3,0,0]):[0,0,0],0,0,0,
            legacy?null:n==Qi?qi:n==Zhao?zhao:0));
        game.ReceiveRuntimeField(battle??game.BattleId,round??game.RoundNumber,stage,
            at??++clock.Ms,roster,out _,out _,out bool advanced);
        return advanced;
    }

    private void Seconds(int count,int stage)
    {
        for (int i=0;i<count;i++)
        {
            clock.Ms+=999;
            Sample(stage);
            game.TickIfFieldPresent();
        }
    }

    [TestCase(DuelSiege,1)]
    [TestCase(DualAlliance,1)]
    [TestCase(ThreeSiegeOne,1)]
    [TestCase(OneSiegeThree,1)]
    [TestCase(FourSeals,3)]
    [TestCase(DiplomacyWar,3)]
    public void CommandsCanOutliveTheBannerButDoNotBecomeSorties(GameModeType mode,int stage)
    {
        Start(mode);
        var a = Command();
        var b = Command(n:"赵");
        var before = Country(Qi);
        for(int i=0;i<45;i++) Command();
        Assert.That(State.CommandLedger);
        Assert.That(State.RecentVisualEvents.All(e=>e.Sequence>b.Sequence));
        Assert.That((a.ActionType,a.CommandStage),Is.EqualTo(("ArrowRain",stage)));
        Assert.That(Country(Qi).PendingSorties,Is.Empty);
        var page = Country(Qi).PendingCommands;
        Assert.That(page.Length,Is.EqualTo(6));
        var json=JsonSerializer.SerializeToElement(State,new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.That(json.GetProperty("commandLedger").GetBoolean());
        var qi = json.GetProperty("nations").EnumerateArray().Single(n=>n.GetProperty("id").GetString()=="Qi");
        Assert.That(qi.GetProperty("pendingCommands")[0].GetProperty("commandStage").GetInt32(),Is.EqualTo(stage));
        Assert.That(qi.GetProperty("commandThrough").GetInt64(),Is.Zero);
        Assert.That(Sample(stage,b.Sequence),Is.False);
        Assert.That(Sample(stage,State.RecentVisualEvents.Last().Sequence),Is.False);
        Assert.That(Sample(stage,a.Sequence,null),Is.False);
        Assert.That(Sample(stage,a.Sequence,round:game.RoundNumber+1),Is.False);
        Assert.That(Sample(stage,a.Sequence,battle:"old"),Is.False);
        Assert.That(Sample(stage,a.Sequence,at:clock.Ms-2500),Is.False);
        Assert.That(Sample(stage==1?2:1,a.Sequence),Is.False);
        Assert.That(Sample(stage,a.Sequence,b.Sequence));
        Assert.That(before.PendingCommands.Single().Sequence,Is.EqualTo(a.Sequence));
        Assert.That(Country(Qi).PendingCommands.First().Sequence,Is.EqualTo(page[1].Sequence));
        Assert.That(Country(Zhao).PendingCommands,Is.Empty);
        game.DisconnectRuntimeField();
        clock.Ms+=90000;
        Assert.That(Sample(stage,a.Sequence),Is.False);
        Assert.That(Country(Qi).CommandThrough,Is.EqualTo(a.Sequence));
        Seconds(6,stage);
        Assert.That(Country(Qi).PendingCommands.Length,Is.EqualTo(6));
        Seconds(1,stage);
        Assert.That(Country(Qi).PendingCommands,Is.Empty);
        Assert.That(State.RecentReports.Single(r=>r.EventType=="command_expired").Value,Is.EqualTo(45));
        Assert.That(Sample(stage,page[5].Sequence),Is.False);
        Assert.That(Country(Qi).CommandThrough,Is.EqualTo(a.Sequence));
    }

    [Test]
    public void PauseLostLinkAndWrongAreaNeverConsumeCommandTime()
    {
        Start(prep:true);
        Command();
        Assert.That(Country(Qi).PendingCommands,Is.Empty);
        game.ForceStartFighting();
        var earliest=Command();
        Seconds(4,1);
        var later=Command();
        game.PauseMatch();
        Command();
        Seconds(12,1);
        Assert.That(Sample(1,later.Sequence),Is.False);
        game.ResumeMatch();
        game.DisconnectRuntimeField();
        clock.Ms+=65000;
        Assert.That(game.TickIfFieldPresent(),Is.False);
        Seconds(9,3);
        Seconds(2,1);
        Assert.That(Country(Qi).PendingCommands.Select(e=>e.Sequence),Is.EqualTo(new[]{earliest.Sequence,later.Sequence}));
        Seconds(1,1);
        Assert.That(Country(Qi).PendingCommands.Single().Sequence,Is.EqualTo(later.Sequence));
        Assert.That(Sample(1,later.Sequence));
        Assert.That(Country(Qi).PendingCommands,Is.Empty);
    }

    [Test]
    public void WallOrdersWaitForArrivalAndExpireOnBreachWithoutBlockingTheGate()
    {
        Start();
        var old = Command();
        game.AdjustStrongholdHp("qinglandu",1);
        Sample(1);
        Seconds(4,1);
        Assert.That(Country(Qi).PendingCommands,Is.Empty);
        var aim=Command("g_lollipop");
        var volley=Command();
        var log=Command(n:"赵");
        var stone=Command("g_lollipop","赵");
        Assert.That(aim.Amount,Is.Zero);
        Assert.That(State.Nations.All(n=>n.PendingCommands.Length==0));
        Seconds(11,2);
        Assert.That(Sample(2,aim.Sequence,stone.Sequence),Is.False);
        Assert.That(game.ConfirmMarchArrival(game.BattleId,2));
        Assert.That(Country(Qi).PendingCommands.Select(e=>e.ActionType),Is.EqualTo(new[]{"GateAim","GateVolley"}));
        Assert.That(Country(Zhao).PendingCommands.Select(e=>e.ActionType),Is.EqualTo(new[]{"GateTimber","GateStone"}));
        Assert.That(State.Nations.SelectMany(n=>n.PendingCommands).All(e=>e.CommandStage==2));
        Assert.That(Sample(2,old.Sequence),Is.False);
        Assert.That(Sample(2,aim.Sequence,log.Sequence));
        Assert.That(game.ConfirmOuterClear(game.BattleId,stone.Sequence));
        for(int i=1;i<=4;i++)
        {
            Seconds(2,2);
            if(i==4)
            {
                Assert.That(Country(Zhao).PendingCommands,Is.Empty);
                Command(n:"赵");
            }
            Assert.That(game.ConfirmRamImpact(game.BattleId,i));
        }
        // Defender support absorbed some of the first four impacts.
        Assert.That(Country(Zhao).PendingCommands.Single().ActionType,Is.EqualTo("GateTimber"));
        Seconds(2,2);
        Assert.That(game.ConfirmRamImpact(game.BattleId,5));
        Assert.That(Country(Zhao).PendingCommands,Is.Empty);
        Assert.That(State.RecentReports.Any(r=>r.EventType=="command_expired"&&r.Message.Contains("城门已破")));
        var afterGate=Command();
        Assert.That((afterGate.ActionType,afterGate.CommandStage),Is.EqualTo(("ArrowRain",3)));
        Assert.That(game.ConfirmMarchArrival(game.BattleId,3));
        Assert.That(Sample(3,volley.Sequence),Is.False);
        foreach(string id in new[]{"sanyintai_1","sanyintai_2","sanyintai_3"}) game.AdjustStrongholdHp(id,1);
        Seconds(4,3);
        Assert.That(Country(Qi).PendingCommands,Is.Empty);
        var final=Command();
        Assert.That(game.ConfirmMarchArrival(game.BattleId,4));
        Assert.That(Country(Qi).PendingCommands.Single().CommandStage,Is.EqualTo(4));
        Assert.That(game.CompleteMatch("收兵",[Qi]));
        Assert.That(State.Nations.All(n=>n.PendingCommands.Length==0 && n.CommandThrough==0));
        Start();
        Assert.That(Sample(1,final.Sequence),Is.False);
    }

    [Test]
    public void LegacyFallbackDoesNotCancelIndependentDeliveryReceipts()
    {
        Start();
        Command();
        var army = Command("g_beer");
        Assert.That(Sample(1,legacy:true));
        Assert.That(State.CommandLedger,Is.False);
        Assert.That(Country(Qi).PendingCommands,Is.Empty);
        Assert.That(Country(Qi).PendingSorties.Single().Sequence,Is.EqualTo(army.Sequence));
        Assert.That(State.DeliveryLedger);
        Assert.That(Sample(1));
        var current=Command();
        Assert.That(Sample(1,legacy:true),Is.False);
        Assert.That(Country(Qi).PendingCommands.Single().Sequence,Is.EqualTo(current.Sequence));
        clock.Ms+=2700;
        Assert.That(Sample(1,legacy:true));
        Assert.That(State.CommandLedger,Is.False);
    }
}
