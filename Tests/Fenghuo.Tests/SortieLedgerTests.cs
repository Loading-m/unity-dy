using System.Text.Json;
using Fenghuo.Shared.Engine;
using Fenghuo.Shared.Models;
using Fenghuo.Shared.Protocol;
using NUnit.Framework;

namespace Fenghuo.Tests;

[TestFixture]
public sealed class SortieLedgerTests
{
    private sealed class Clock : TimeProvider
    {
        public long Ms = 1_850_000_000_000;
        public override long TimestampFrequency => 1000;
        public override long GetTimestamp() => Ms;
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.FromUnixTimeMilliseconds(Ms);
    }
    private BattleEngine game = null!;
    private Clock clock = null!;
    private NationState Qi => game.GetSnapshot().Nations.Single(n=>n.Id==NationId.Qi);
    private NationState Zhao => game.GetSnapshot().Nations.Single(n=>n.Id==NationId.Zhao);
    private StrongholdState Hold => game.GetSnapshot().Strongholds.First(h=>h.Status==StrongholdStatus.Active);

    [SetUp]
    public void Init()
    {
        game = new BattleEngine(false,copyNationSnapshots:true);
        clock = new Clock();
        game.EnableRuntimeFieldClock(clock);
    }
    private void Start(GameModeType mode=GameModeType.DuelSiege, bool prep=false)
    {
        game.StartNewMatch(mode,skipPrep:!prep);
        foreach(var user in new[]{"齐","赵"})
            Assert.That(game.ProcessUnifiedEvent(new UnifiedEvent
                { User=new EventUser{Id=user,Nickname=user},Content=user },true).Accepted);
    }
    private void Give(string id="g_beer",string user="齐",int count=1)
    {
        var rule = game.GiftRules.Single(x=>x.Id==id);
        var ev = new UnifiedEvent
        {
            Type="gift", User=new EventUser{Id=user,Nickname=user}, Timestamp=clock.Ms,
            Gift=new GiftPayload{GiftName=rule.GiftName,RepeatCount=count,ComboCount=count}
        };
        Assert.That(game.ProcessUnifiedEvent(ev,true).Accepted);
        Assert.That(game.ProcessUnifiedEvent(ev,true).Accepted, Is.False);
    }
    private bool Ack(long? qi=0,long? zhao=0,int? round=null,string? battle=null,long? when=null,
        int stage=1,bool legacy=false)
    {
        var field=Enum.GetValues<NationId>().ToDictionary(id=>id,id=>
            new FieldStrength(1,0,[1,0,0],0,0,legacy?null:id==NationId.Qi?qi:id==NationId.Zhao?zhao:0));
        game.ReceiveRuntimeField(battle??game.BattleId,round??game.RoundNumber,stage,
            when??++clock.Ms,field,out _,out bool delivered);
        return delivered;
    }

    [TestCase(GameModeType.DuelSiege)]
    [TestCase(GameModeType.DualAlliance)]
    [TestCase(GameModeType.OneSiegeThree)]
    [TestCase(GameModeType.ThreeSiegeOne)]
    [TestCase(GameModeType.FourSeals)]
    [TestCase(GameModeType.DiplomacyWar)]
    public void NewClientReceivesOnlyUnconfirmedPrefixesAcrossAreasAndEviction(GameModeType mode)
    {
        Start(mode);
        game.GiftRules.Single(x=>x.Id=="g_beer").TriggerBroadcast=false;
        Give("g_order");
        Give("g_parachute");
        Give(user:"赵");
        var original=Qi;
        var other=Zhao.PendingSorties.Single().Sequence;
        Assert.That(original.PendingSorties.Select(x=>x.ActionType), Is.EqualTo(new[]{"GeneralEntrance","CavalryCharge"}));
        for(int i=0;i<53;i++) Give(count:30);
        var state=game.GetSnapshot();
        Assert.That(state.DeliveryLedger);
        Assert.That(state.RecentVisualEvents.Any(e=>e.Sequence==original.PendingSorties[0].Sequence),Is.False);
        var wire=JsonSerializer.SerializeToElement(state,new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.That(wire.GetProperty("deliveryLedger").GetBoolean());
        var country=wire.GetProperty("nations").EnumerateArray().Single(n=>n.GetProperty("id").GetString()=="Qi");
        Assert.That(country.GetProperty("pendingSorties").GetArrayLength(),Is.EqualTo(6));
        var head=Qi.PendingSorties;
        Assert.That(head.Skip(2).All(e=>e.InfantryCount==12 && e.SuppressGiftBanner));
        Assert.That(Ack(other),Is.False); // an interleaved foreign sequence
        Assert.That(Ack(state.RecentVisualEvents.Last().Sequence),Is.False); // not offered yet
        Assert.That(Ack(head[0].Sequence,zhao:null),Is.False); // incomplete receipt schema
        Assert.That(Ack(head[0].Sequence,round:state.RoundNumber+1),Is.False);
        Assert.That(Ack(head[0].Sequence,battle:"unrelated"),Is.False);
        Assert.That(Ack(head[0].Sequence,when:clock.Ms-2500),Is.False);
        Assert.That(Ack(head[0].Sequence,other));
        Assert.That((Qi.SortieThrough, Zhao.SortieThrough),Is.EqualTo((head[0].Sequence,other)));
        Assert.That(Zhao.PendingSorties,Is.Empty);
        Assert.That(original.PendingSorties.Length,Is.EqualTo(2)); // snapshot not mutated
        game.DisconnectRuntimeField();
        Assert.That(Ack(0),Is.False);
        Assert.That(Ack(head[0].Sequence),Is.False);
        Assert.That(Qi.PendingSorties[0].Sequence,Is.EqualTo(head[1].Sequence));
        int n=1;
        long merit=game.GetAllPlayers().Single(p=>p.Uid=="齐").MatchMerit;
        long damage=Qi.MatchDamage;
        double morale=Qi.Morale;
        while (Qi.PendingSorties.Length>0)
        {
            var page=Qi.PendingSorties;
            Assert.That(page.Length, Is.InRange(1,6));
            Assert.That(page.Select(e=>e.Sequence), Is.Ordered.Ascending);
            n+=page.Length;
            Assert.That(Ack(page[^1].Sequence,stage:3));
        }
        Assert.That(n,Is.EqualTo(55));
        Assert.That((Qi.MatchDamage,Qi.Morale),Is.EqualTo((damage,morale)));
        Assert.That(game.GetAllPlayers().Single(p=>p.Uid=="齐").MatchMerit,Is.EqualTo(merit));
        Assert.That(game.CompleteMatch("收兵",[NationId.Qi]));
        Assert.That(Qi.SortieThrough,Is.Zero);
        Start(mode);
        Give();
        Assert.That(Ack(head[0].Sequence,battle:state.BattleId),Is.False);
        Assert.That(Qi.PendingSorties.Length,Is.EqualTo(1));
    }

    [Test]
    public void ExpiredReporterCanBeReplacedWithoutCleanSocketClose()
    {
        Start();
        Ack();
        Give();
        var sequence = Qi.PendingSorties.Single().Sequence;
        Assert.That(Ack(legacy:true),Is.False);
        Assert.That(game.GetSnapshot().DeliveryLedger);
        clock.Ms += 2600;
        Ack();
        Assert.That(Qi.PendingSorties.Single().Sequence,Is.EqualTo(sequence));
        clock.Ms += 2600;
        Assert.That(Ack(legacy:true));
        Assert.That(game.GetSnapshot().DeliveryLedger,Is.False);
        Assert.That(Qi.PendingSorties,Is.Empty);
    }

    [Test]
    public void LegacyPeerCannotStrandOrdersAndExerciseNeverUsesThisQueue()
    {
        Start();
        Give();
        Assert.That(Qi.PendingSorties.Length,Is.EqualTo(1));
        Ack(legacy:true);
        Assert.That(game.GetSnapshot().DeliveryLedger,Is.False);
        Assert.That(Qi.PendingSorties,Is.Empty);
        Give();
        Assert.That(Qi.PendingSorties,Is.Empty);
        game.DisconnectRuntimeField();
        Give();
        Assert.That(game.GetSnapshot().DeliveryLedger);
        Assert.That(Qi.PendingSorties.Length,Is.EqualTo(1));
        game=new BattleEngine(false,scriptedExercise:true);
        Start();
        Give();
        Assert.That(game.GetSnapshot().DeliveryLedger,Is.False);
        Assert.That(Qi.PendingSorties,Is.Empty);
    }

    [Test]
    public void NoTicketsForRegistrationCoolDownWallOrdersTemporaryEffectsOrSalutes()
    {
        Start(prep:true);
        Give();
        Assert.That(Qi.PendingSorties,Is.Empty);
        game.ForceStartFighting();
        foreach(var id in new[]{"g_lollipop","g_slap","g_guard","g_rose","g_heartstrike","g_marshal_arts"}) Give(id);
        game.PauseMatch();
        Give("g_order");
        game.ResumeMatch();
        Assert.That(Qi.PendingSorties,Is.Empty);
        Give("g_order"); Give("g_order");
        Assert.That(Qi.PendingSorties.Length,Is.EqualTo(1));
        Assert.That(game.GetAllReports().Last().EventType,Is.EqualTo("gift_cooldown"));
        Assert.That(game.GetSnapshot().RecentVisualEvents.Last().ActionType,Is.EqualTo("GiftSalute"));
    }

    [TestCase(200,150,0)]
    [TestCase(65,65,85)]
    [TestCase(0,0,150)]
    public void SupportUsesActualCoverAndDurabilityLossWithNoOverflow(int shield,int spent,int hp)
    {
        Start();
        game.AdjustStrongholdHp(Hold.Id,1000,1000,shield);
        Ack();
        game.Config.ComboMultiplier=4;
        Give("g_sportscar",count:int.MaxValue);
        var cue=Qi.PendingSorties.Single();
        Assert.That((cue.SupportBreakdown,cue.Amount,cue.CoverSpent,cue.DurabilityLost),
            Is.EqualTo((true,150,spent,hp)));
        Assert.That((Hold.Shield,Hold.CurrentHp),Is.EqualTo((shield-spent,1000-hp)));
        var report=game.GetAllReports().Last();
        Assert.That((report.SupportBreakdown,report.Value,report.CoverSpent,report.DurabilityLost),
            Is.EqualTo((true,150L,spent,hp)));
        Assert.That(report.Message,Does.Not.Contain("推进"));
        Assert.That(report.Message.Contains("耐久"),Is.EqualTo(hp>0));
        Assert.That(report.Message.Contains("抵消援防"),Is.EqualTo(spent>0));
        Give("g_sportscar",count:int.MaxValue);
        Assert.That(game.GetAllReports().Last().Value,Is.EqualTo(400L*int.MaxValue));
        Assert.That(game.GetAllPlayers().Single(p=>p.Uid=="齐").MatchMerit,Is.EqualTo(10+800L*int.MaxValue));
        Assert.That(Qi.PendingSorties.Length,Is.EqualTo(1));
    }

    [Test]
    public void NoAttackersMeansTicketAndOrderOnlyAndNoFictionalProgress()
    {
        Start();
        var before=Hold.CurrentHp;
        Give();
        var cue=Qi.PendingSorties.Single();
        Assert.That((cue.SupportBreakdown,cue.Amount,cue.CoverSpent,cue.DurabilityLost),
            Is.EqualTo((true,0,0,0)));
        Assert.That(Hold.CurrentHp,Is.EqualTo(before));
        Assert.That(game.GetAllReports().Last().Message, Does.Contain("下令")
            .And.Not.Contain("推进").And.Not.Contain("耐久").And.Not.Contain("抵消"));
        Give(user:"赵");
        var guard=Zhao.PendingSorties.Single();
        Assert.That((guard.SupportBreakdown,guard.Amount,Hold.Shield),Is.EqualTo((false,8,8)));
    }
}
