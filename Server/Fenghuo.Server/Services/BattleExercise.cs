using Fenghuo.Shared.Engine;
using Fenghuo.Shared.Models;
using Fenghuo.Shared.Protocol;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Fenghuo.Server.Services;

// Isolated rehearsal. No writes to the broadcaster's engine, provider, or SQLite.
public static class BattleExercise
{
    public static object Create(int seed, GameModeType mode, bool full=false, BattleSnapshot? current = null)
    {
        if (!BattleEngine.IsPlayable(mode)) throw new ArgumentOutOfRangeException(nameof(mode));
        var sameMode = current != null && current.Mode == mode;
        var rng=new Random(seed);
        var engine=new BattleEngine(false, scriptedExercise:true);
        engine.UpdateConfig(new GameConfig {
            PrepDurationSeconds=6, MatchDurationSeconds=BattleEngine.IsSiege(mode) ? 115 : 84, RoundIntervalSeconds=4,
            QinglanduHp=660, YunjinguanHp=760, SanyintaiEachHp=420, WangqitaiHp=1250
        });
        if(full){
            bool three=mode==GameModeType.ThreeSiegeOne;
            // The full offline script has fixed 15-minute objective targets.
            // Convert those targets to the same 25-minute base as the dashboard.
            const int duration=900;
            int BaseHp(int target) => BattleEngine.IsSiege(mode)
                ? (int)Math.Round(target*1500d/duration) : target;
            engine.UpdateConfig(new GameConfig {
                PrepDurationSeconds=6, MatchDurationSeconds=duration, RoundIntervalSeconds=16,
                QinglanduHp=BaseHp(three?2900:1350), YunjinguanHp=BaseHp(three?3500:1600),
                SanyintaiEachHp=BaseHp(three?1720:810), WangqitaiHp=BaseHp(three?5200:2460)
            });
        }
        // Copy only the selected roster and locked strength. The exercise never
        // imports members, alerts, objectives or standings from the live game.
        if (sameMode) engine.Config.DefenderTroopMultiplier = current!.DefenderTroopMultiplier;
        engine.StartNewMatch(mode);
        if (sameMode)
            engine.TrySetNationSides(current!.Nations.ToDictionary(n => n.Id, n => n.Side),
                current.Nations.ToDictionary(n => n.Id, n => n.Name), out _, out _);
        var names=new[]{"破军","玄策","长歌","霜落","临风","金戈","剑影","青衫","飞羽","定北","夜雨","千骑","归鸿","小满","听雪","问鼎","行舟","云梦","逐鹿","沧海","天策","长安","星河","九歌"};
        var users=Enumerable.Range(0,56).Select(i=>new EventUser {Id=$"drill_{i}", Nickname=names[i%names.Length]+(i<names.Length?"":$"{i+1}")}).ToArray();
        int serial=0, gifts=0;
        long now=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        void Send(int i,string text="",string? gift=null,int likes=0)
        {
            var ev=new UnifiedEvent {EventId="drill_"+(++serial), AdapterId="mock", Platform="mock",
                Timestamp=now,User=users[i],Content=text,Type=gift!=null?"gift":likes>0?"like":"comment",LikeCount=likes};
            if(gift!=null){
                int count=gift is "小心心" or GiftRuleNames.Beer ? rng.Next(2,15) : 1;
                ev.Gift=new GiftPayload{GiftName=gift,RepeatCount=count,ComboCount=count,GroupId=ev.EventId,RepeatEnd=true};
                gifts++;
            }
            engine.ProcessUnifiedEvent(ev,true);
        }

        var frames=new List<JsonElement>();
        var json=new JsonSerializerOptions(JsonSerializerDefaults.Web);
        json.Converters.Add(new JsonStringEnumConverter());
        int joined=0;
        var bag=new Queue<string>();
        long seen=0;
        var sides=engine.GetSnapshot().Nations;
        var defenders=sides.Where(n=>n.Side==FactionSide.Defender).Select(n=>(int)n.Id).ToArray();
        var attackers=sides.Where(n=>n.Side==FactionSide.Attacker).Select(n=>(int)n.Id).ToArray();
        bool siege=defenders.Length>0 && attackers.Length>0;
        var casting=new Random(seed ^ 5287);
        // Use real joined seats for both sides. A single attacking country
        // can have many viewers. Keep a full roster under a larger garrison
        // without granting the attacking side damage or free captures.
        var countries = Enumerable.Range(0, users.Length).Select(i => i % 4).ToArray();
        if (siege && attackers.Length == 1)
        {
            double weight = engine.Config.DefenderTroopMultiplier;
            int assaultSeats = (int)Math.Ceiling(users.Length * weight / (1 + weight)) + (full ? 0 : 3);
            int guard = 0;
            for (int i = 0; i < countries.Length; ++i)
                countries[i] = i * assaultSeats / countries.Length < (i + 1) * assaultSeats / countries.Length
                    ? attackers[0] : defenders[guard++ % defenders.Length];
        }
        int[] Seats(int[] side) => Enumerable.Range(0, users.Length).Where(i => side.Contains(countries[i])).ToArray();
        var attackSeats = Seats(attackers);
        var defenceSeats = Seats(defenders);
        int Pick(int[] side)
        {
            if (attackers.Length != 1) return casting.Next(14)*4+side[casting.Next(side.Length)];
            var seats = side == attackers ? attackSeats : defenceSeats;
            return seats[casting.Next(seats.Length)];
        }
        int nextBlow=-1;
        int nextGift=siege?32:16;
        var rehearsed = new HashSet<int>();
        var charges = new List<(int Step, int Seat)>();
        for(int step=0;step<(full?1820:260);step++){
            now+=500;
            if(step>0&&step%2==0)engine.TickOneSecond(now);
            if(!engine.GetSnapshot().Settled){
                if(step<12){
                    for(int j=0;j<5&&joined<users.Length;j++,joined++){
                        Send(joined,"齐楚燕赵"[countries[joined]].ToString());
                        if(rng.NextDouble()<.39)Send(joined,rng.Next(2)==0?"令2":"令3");
                    }
                }else{
                    int player=rng.Next(users.Length);
                    if(step%3==0)Send(player,"令"+rng.Next(1,4));
                    if(step%2==0)Send(rng.Next(users.Length),likes:rng.Next(2,14));
                    if(mode==GameModeType.DiplomacyWar&&step==17){Send(0,"盟楚");Send(1,"盟齐");}
                    // Exercise both sides through the same gift processor as live events.
                    if(siege && step is 14 or 22){
                        int guest=Pick(step==14?attackers:defenders);
                        Send(guest,"令1");
                        Send(guest,gift:step==14?GiftRuleNames.Balloon:"跑车");
                    }
                    foreach (var charge in charges)
                        if (charge.Step == step) Send(charge.Seat,gift:GiftRuleNames.Carnival);
                    if(step>=nextGift){
                        // Draw current names in the original rule order. BattleEngine translates animation cues.
                        if(bag.Count==0)foreach(var g in BattleEngine.DefaultGiftRules()
                            .Where(r=>r.UnitType!=UnitType.MarshalSkill).OrderBy(_=>rng.Next()))
                            bag.Enqueue(g.GiftName);
                        string gift=bag.Dequeue();
                        int sender=rng.Next(14)*4+(gift==GiftRuleNames.Confetti?2:0)+rng.Next(2);
                        if (siege && (attackers.Length == 1 || !attackers.Contains(countries[sender]))) sender=Pick(attackers);
                        if(siege && gift==GiftRuleNames.Confetti)sender=Pick(defenders);
                        bool mounted = gift is GiftRuleNames.Sunglasses or GiftRuleNames.Balloon or "跑车";
                        if(siege && mounted)
                            sender=Pick(casting.Next(3)==0?defenders:attackers);
                        if(mounted)Send(sender,"令1");
                        Send(sender,gift:gift);
                        nextGift=step+(full?rng.Next(18,34):mounted?11:rng.Next(5,8));
                    }
                }
            }
            var s=engine.GetSnapshot();
            var actions=s.RecentVisualEvents.Where(a=>a.Sequence>seen).ToArray();
            if(actions.Length>0)seen=actions[^1].Sequence;
            // Give each side's first actual commander (each country's in
            // the open contests) three attempts seven seconds apart. Do not
            // summon extra commanders or route an ally's charge to the wrong army.
            foreach (var cue in actions)
            {
                if (cue.ActionType != "GeneralEntrance" || cue.NationId is not { } nation) continue;
                int seat = Array.FindIndex(users,u=>u.Id==cue.UserUid);
                int key = siege ? (int)s.Nations.Single(n=>n.Id==nation).Side : (int)nation;
                if (seat < 0 || !rehearsed.Add(key)) continue;
                for (int i=0; i<3; i++) charges.Add((step + 2 + i*14,seat));
            }
            // Freeze each step now. The engine reuses nation and stronghold objects.
            frames.Add(JsonSerializer.SerializeToElement(new {
                s.BattleId,s.Phase,s.Mode,s.RemainingSeconds,s.RoundNumber,s.SecondsUntilNextRound,s.MarshalLedger,s.DeliveryLedger,s.CommandLedger,
                s.MatchDurationSeconds,s.TroopHealthScale,s.MarshalHealthScale,s.HorseHealthScale,s.DefenderTroopMultiplier,
                s.Nations,s.Strongholds,s.Diplomacy,s.WinnerSummary,s.Settled,s.Camera,
                recentVisualEvents=actions, leaders=s.Leaderboards.CurrentMatchTop.Take(3)
            },json));
            // The replay cursor pauses at this checkpoint until the rendered battle
            // has no live outside defenders. Subsequent frames form its continuation.
            var road=s.Strongholds.FirstOrDefault(h=>h.AwaitingMarch);
            if(road!=null)engine.ConfirmMarchArrival(s.BattleId,road.StageOrder);
            else if(s.Strongholds.Any(h=>h.AwaitingClearance)){
                if(engine.ConfirmOuterClear(s.BattleId,seen))nextBlow=step+6;
            }else if(nextBlow>0 && step>=nextBlow){
                var gate=s.Strongholds.FirstOrDefault(h=>h.Id=="yunjinguan" && h.Status==StrongholdStatus.Active);
                if(gate!=null)engine.ConfirmRamImpact(s.BattleId,gate.RamHits+1);
                nextBlow=gate==null?-1:step+5;
            }
            if(s.Settled)break;
        }
        return new {seed,gifts,frames};
    }
}
