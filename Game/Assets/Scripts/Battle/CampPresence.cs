using UnityEngine;
using static UnityEngine.Mathf;
using System;
using Settings=Fenghuo.Game.Core.BattleSettings;
using Rider=Fenghuo.Game.Presentation.SiegeDirector.Rider;

namespace Fenghuo.Game.Battle
{
    public sealed partial class LegionFormationSystem
    {
        readonly int[] confirmedHits=new int[4];
        readonly bool[] liveCompany=new bool[4];
        readonly float[] nextRally=new float[4];
        int openCamps;

        // World metres, in the same X/Z frame used by the three bronze markers.
        // An actor can physically contest one stronghold at a time.
        static int CampAt(Vector2 pos,int area){
            switch(area){
                case 1:return Abs(pos.x)<=15 && Abs(pos.y-FerryLine)<=11.4f?0:-1;
                case 2:return Abs(pos.x)<=15 && pos.y>=-9.3f && pos.y<=10.8f?0:-1;
                case 3:
                    int lane=pos.x< -7.5f?1:pos.x>7.5f?2:0;
                    float centre=lane==0?0:lane==1?-15:15;
                    return Abs(pos.x-centre)<=7.48f && Abs(pos.y-InnerLine)<=8.75f?lane:-1;
                case 4:return Abs(pos.x)<=16 && pos.y>=77.8f && pos.y<96.5f?0:-1;
                default:return -1;
            }
        }

        static bool Standing(in Fighter s)=>s.stamina>0&&s.recover<=0&&!s.queued&&!s.absent&&
            !s.sortie&&!s.behindDoor&&!s.onWall;

        static bool IdleForPost(in Fighter s)=>Standing(in s)&&s.target<0&&s.horse==null&&!s.swing.active;

        static bool CanContest(Rider r)=>OnStrength(r)&&!r.sally&&!r.Changing;

        static bool IdleForPost(Rider r)=>CanContest(r)&&
            !r.parked&&r.age>=r.arrival&&r.duel==null&&r.screen==null&&r.groundFoe==null&&
            r.mark<0&&!r.stabbing&&Abs(r.thrust)<=.04f&&(r.commander||r.OnFoot||r.age<r.arrival+r.stay);

        // Highest voted open objective first, then cover another until each
        // remaining camp has a vanguard. Tied wings split between allies.
        static int PriorityCamp(int available,int nation,int middle,int left,int right){
            int best=-1,score=-1;
            for(int j=0;j<3;j++){
                int i=j==0?0:(nation&1)==0?j:3-j;
                if((available&(1<<i))==0)continue;
                int votes=i==0?middle:i==1?left:right;
                if(votes>score){best=i;score=votes;}
            }
            return best;
        }

        // Idle posts must lie inside the same footprint used for telemetry.
        // Stay off the braziers near the outer south corners of the two wings.
        static Vector2 CampStation(int area,int lane,bool guard,bool bow,float across,float depth){
            float direction=guard?1:-1;
            float centre=lane==0?0:(lane==1?-1:1)*(area==3?15:area==4?10:9);
            float lateral=(across*2-1)*(area==3?4.05f:4.35f);
            float line=area==1?FerryLine:area==3?InnerLine:RoyalLine;
            float back=bow?(area==3?5.3f:area==4?4.35f:7.6f)+depth*.8f:(depth-.5f)*6.6f;
            return new Vector2(centre+lateral,line+direction*back);
        }

        // A dead, queued or busy slot can never reserve a country's last order.
        // Only idle movement changes. Targets, recoil, march and mounted combat
        // keep their own steering and the report still reads physical positions.
        void AssignCampPosts(){
            for(int i=0;i<count;i++)troops[i].campPost=0;
            if(!siege||!combat||paused||settled||stage==2||!show||show.Marching||show.Breaching)return;
            int open=stage==3?openCamps:1;
            if(open==0)return;
            Span<int> available=stackalloc int[4];
            for(int n=0;n<4;n++)available[n]=HasArmy(n)?open:0;
            // Lead with free melee troops, followed by safe rear bowmen. A
            // reinforcement can take the post when the regular file has fallen.
            for(int pass=0;pass<2;pass++)for(int i=0;i<count;i++){
                ref var s=ref troops[i];
                int n=s.nation;
                if(available[n]==0||(s.role==2)!=(pass==1)||!IdleForPost(in s)||Retreating(in s))continue;
                int lane=PriorityCamp(available[n],n,weights[n,0],weights[n,1],weights[n,2]);
                s.campPost=1+(stage==3?lane:s.lane);
                available[n]&=~(1<<lane);
            }
            if(stage!=3)return;
            // A marshal on horseback and the same marshal fighting on foot
            // both use goal as their idle destination. Keep the charge,
            // weapon stroke, dismount and escort withdrawal untouched.
            foreach(var r in show.Riders){
                if(!IdleForPost(r)||!HasArmy(r.faction))continue;
                int n=r.faction;
                int previous=CampAt(r.goal,3);
                if(available[n]==0&&previous>=0&&(open&(1<<previous))!=0)continue;
                int lane=PriorityCamp(available[n]!=0?available[n]:open,n,weights[n,0],weights[n,1],weights[n,2]);
                r.goal=CampStation(3,lane,defending[n],false,Hash(r.serial+7),Hash(r.serial+17));
                available[n]&=~(1<<lane);
            }
        }

        public int ReadFieldPresence(string nation,int[] camps){
            Array.Clear(camps,0,3);
            int k=Id(nation);
            if(!InBattle(k)||!siege)return 0;
            for(int i=0;i<count;i++){
                ref var s=ref troops[i];
                if(s.nation!=k||!Standing(in s))continue;
                int spot=CampAt(s.pos,stage);
                if(spot>=0)camps[spot]++;
            }
            foreach(var r in show.Riders){
                if(r.faction!=k||!CanContest(r))continue;
                int spot=CampAt(r.pos,stage);
                if(spot>=0)camps[spot]++;
            }
            return confirmedHits[k];
        }

        // A live front-line unit must be on the gate apron. Do not enlist the
        // ram extras, people still at their portal, players or fallen actors.
        internal int GateLeader(int preferred=-1){
            int leader=-1;
            const float apron=-16;
            float z=apron;
            for(int i=0;i<count;i++){
                ref readonly var s=ref troops[i];
                if(s.absent||s.recover>0||s.stamina<=0||s.onWall||s.queued||s.sortie||s.behindDoor||
                    defending[s.nation]||!HasArmy(s.nation)||s.pos.y<apron)continue;
                // The ram keeps its current crew while any of its soldiers
                // still qualifies, even if an ally walks half a step ahead.
                if(s.nation==preferred)return preferred;
                if(s.pos.y<z)continue;
                leader=s.nation;z=s.pos.y;
            }
            foreach(var r in show.Riders){
                if(!CanContest(r)||r.parked||
                    defending[r.faction]||!HasArmy(r.faction)||r.pos.y<apron)continue;
                if(r.faction==preferred)return preferred;
                if(r.pos.y<z)continue;
                leader=r.faction;z=r.pos.y;
            }
            return leader;
        }

        void CheckCompanies(){
            Array.Clear(liveCompany,0,4);
            for(int i=0;i<count;i++){
                ref var s=ref troops[i];
                if(!s.absent&&!s.onWall&&!s.behindDoor&&(s.queued||s.stamina>0&&s.recover<=0))liveCompany[s.nation]=true;
            }
            foreach(var r in show.Riders)if(!r.retired&&!r.preview&&!r.inside&&r.hp>0)liveCompany[r.faction]=true;
        }
        // An empty nation can return on a free tactical order. No timer
        // fabricates a new army, and old bodies remain in the casualty list.
        public bool CanRally(int faction){
            if((uint)faction>=4||!siege||drill||!combat||settled||paused||enlisted[faction]<=0||
                clock<nextRally[faction]||stage==2&&defending[faction])return false;
            // An officer still on the stairs is committed, not an automatic
            // replacement. Suppress only the wipe notice and the free rally.
            if(stage==4&&defending[faction]&&show&&
               show.PendingLeaders(faction switch{0=>"Qi",1=>"Chu",2=>"Yan",_=>"Zhao"})>0)return false;
            CheckCompanies();
            if(liveCompany[faction])return false;
            for(int i=faction;i<regularCount;i+=4)if(RallySeat(i,faction))return true;
            return false;
        }
        bool RallySeat(int i,int faction){
            ref var slot=ref troops[i];
            return !slot.absent&&!slot.onWall&&!Occupied(in slot)&&FilledSeat(i,faction,out _,out int wall)&&wall<0;
        }
        internal bool CallReserves(int faction){
            if(!CanRally(faction))return false;
            int limit=Clamp(Settings.Current.perViewer,1,8),added=0;
            for(int i=faction;i<regularCount;i+=4){
                ref var s=ref troops[i];
                if(!RallySeat(i,faction))continue;
                // The free order is a single company. It cannot kick-start
                // every expired timer, or revive the gate detail as gate guards.
                sent[i]=ClosedFile;
                if(added>=limit)continue;
                FilledSeat(i,faction,out int row,out _);
                s.role=(row%4) switch {1=>1,2=>2,_=>0};
                s.gateSlot=added%3;
                s.stamina=0;
                QueueMarch(ref s,false);
                added++;
            }
            if(added>0){
                nextRally[faction]=clock+12;
                Debug.Log($"[Muster] free order rallied {added} for {faction}");
            }
            return added>0;
        }
#if UNITY_EDITOR
        // The same scheduler used by the live army, no renderer or service.
        static void VerifyLimitedMuster(){
            for(int limit=0;limit<=4;limit++){
                byte used=0;
                for(int cycle=0;cycle<=limit;cycle++){
                    var dead=new Fighter{recover=1};
                    if(TakeReserve(ref dead,ref used,limit,true,.4f))
                        throw new Exception("Camp released a file before its delay");
                    bool issued=TakeReserve(ref dead,ref used,limit,true,.61f);
                    if(issued!=(cycle<limit)||used!=Min(cycle+1,limit))
                        throw new Exception("Wrong finite reserve quota");
                }
                var empty=new Fighter{recover=1};
                used=0;
                for(int i=0;i<300;i++)
                    if(TakeReserve(ref empty,ref used,limit,false,1))
                        throw new Exception("Empty army formed without a free order");
                if(TakeReserve(ref empty,ref used,limit,true,1))
                    throw new Exception("Free order restarted dormant timers");
                empty.recover=1;
                if(TakeReserve(ref empty,ref used,limit,true,1)!=(limit>0))
                    throw new Exception("New field did not unlock the budget");
                used=ClosedFile;
                empty.recover=1;
                if(TakeReserve(ref empty,ref used,limit,true,1))
                    throw new Exception("Free company started an automatic wave");
            }
            var crew=new Fighter{recover=1,onWall=true};
            byte sent=0;
            if(TakeReserve(ref crew,ref sent,1,true,2))
                throw new Exception("Tower casualty became a regular");
            crew=new Fighter{recover=1,arrival=1};
            if(TakeReserve(ref crew,ref sent,1,true,2))
                throw new Exception("Finite reinforcement respawned");
            // 107 survivors over a 94-person target still leave a route from
            // every occupied barracks. The exception ends after one squad.
            for(int size=1;size<=8;size++){
                int[] live={37,35,35,0};
                int room=Max(0,94-live[0]-live[1]-live[2]);
                for(int i=0;i<12;i++)
                    for(int n=0;n<4;n++)
                        if(RoyalAdmission(room,live[n],23,size,true))live[n]++;
                if(live[0]!=37||live[1]!=35||live[2]!=35||live[3]!=size||
                   RoyalAdmission(0,0,0,size,true)||RoyalAdmission(0,0,23,size,false)||
                   RoyalAdmission(0,1,1,size,true)||!RoyalAdmission(1,35,23,size,true))
                    throw new Exception("Royal camp overflow starved a squad or bypassed its roster");
            }
            Debug.Log("[Reserves] PASS per-field limits 0..4, wipe, regroup, tower and reinforcement");
        }

        public static void VerifyCampPresence(){
            VerifyLimitedMuster();
            if(CampAt(new Vector2(-4,-66),1)!=-1||CampAt(new Vector2(13,-45),1)!=0||
               CampAt(new Vector2(0,18),2)!=-1||CampAt(new Vector2(2,7),2)!=0||
               CampAt(new Vector2(-15,34),3)!=1||CampAt(new Vector2(0,34),3)!=0||
               CampAt(new Vector2(15,34),3)!=2||CampAt(new Vector2(16,21),3)!=-1||
               CampAt(new Vector2(0,69),4)!=-1||CampAt(new Vector2(0,93),4)!=0)
               throw new Exception("Invalid occupancy geometry");
            if(PriorityCamp(7,0,4,6,4)!=1||PriorityCamp(5,0,4,6,4)!=0||
               PriorityCamp(4,0,4,6,4)!=2||PriorityCamp(7,2,4,4,6)!=2)
                throw new Exception("Lone survivor ignored order or selected a captured camp");
            for(int n=0;n<4;n++)for(int mask=1;mask<8;mask++){
                int available=mask;
                for(int i=0;i<3&&available!=0;i++){
                    int choice=PriorityCamp(available,n,100,4,4);
                    if(choice<0||(available&(1<<choice))==0)throw new Exception("Invalid vanguard allocation");
                    available&=~(1<<choice);
                }
                if(available!=0||PriorityCamp(0,n,4,4,4)!=-1)throw new Exception("A camp was silently skipped");
            }
            var archer=new Fighter{stamina=1,target=-1,role=2};
            if(!IdleForPost(in archer)||IdleForPost(new Fighter{stamina=0,target=-1})||
               IdleForPost(new Fighter{stamina=1,target=-1,queued=true})||
               IdleForPost(new Fighter{stamina=1,target=1})||
               IdleForPost(new Fighter{stamina=1,target=-1,recover=1}))
                throw new Exception("Only live, deployed, idle troops may reserve a camp");
            var horseman=new Rider{hp=1,horseHp=1,commander=true};
            if(!IdleForPost(horseman))throw new Exception("The last mounted marshal cannot take the objective");
            horseman.seat=Presentation.SiegeDirector.SeatState.Falling;
            if(IdleForPost(horseman))throw new Exception("A falling rider cannot claim a post");
            horseman.seat=Presentation.SiegeDirector.SeatState.Infantry;
            if(!IdleForPost(horseman))throw new Exception("A dismounted marshal must keep fighting");
            horseman.stabbing=true;
            if(IdleForPost(horseman))throw new Exception("Cannot interrupt a spear thrust");
            var nav=new FieldNavigation();
            foreach(int area in new[]{1,3,4}){
                nav.Configure(area==4,null,.76f);
                for(int lane=0;lane<3;lane++)for(int pose=0;pose<4;pose++)
                for(int x=0;x<=10;x++)for(int z=0;z<=10;z++){
                    Vector2 p=CampStation(area,lane,(pose&1)!=0,(pose&2)!=0,x*.1f,z*.1f);
                    if(CampAt(p,area)!=(area==3?lane:0)||area>=3&&!nav.Walkable(p))
                        throw new Exception("Unreachable post or wrong camp "+p);
                }
            }
            Debug.Log("[Occupation] PASS single survivors, lane orders, charge, dismount and walkable camp posts");
        }
#endif
    }
}
