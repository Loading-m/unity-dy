using UnityEngine;
using Fenghuo.Game.Network;
using Settings = Fenghuo.Game.Core.BattleSettings;
using static UnityEngine.Mathf;

namespace Fenghuo.Game.Battle
{
    public sealed partial class LegionFormationSystem
    {
        // [0,regularCount) is the viewer-driven line. A short, non-respawning tail
        // uses the very same targeting, weapons, navigation, death and VAT passes.
        int regularCount,reserveLimit;
        readonly float[] exitFree=new float[12];

        // One ground-level exit per faction. Reserve and replacement files share
        // the same gate, but a long replacement queue cannot swallow a new squad.
        static bool Occupied(in Fighter s)=>s.recover<=0||s.queued||s.behindDoor;
        void QueueMarch(ref Fighter s,bool reserve,bool crossing=false,bool replacement=false){
            int line=s.nation+(reserve?4:replacement?8:0);
            s.gateMember=0;s.sortie=false;s.entrance=default;
            s.queued=true;s.behindDoor=false;s.recover=float.PositiveInfinity;
            s.target=-1;s.horse=null;s.ready=false;
            float earliest=clock+(reserve&&siege&&stage==3&&defending[s.nation]?.33f:.06f);
            if(stage==3&&show.Breaching)
                earliest+=Max(0,(defending[s.nation]?1.6f:5.63f)-show.Crossing);
            s.musterAt=Max(earliest,exitFree[line]);
            float gap=Clamp(Settings.Current.marchInterval,.18f,.75f);
            // Limit the automatic flow, never player-requested troops. A dense
            // field gets a longer interval so old and new duels have room to move.
            if(replacement){
                float density=Clamp01(fallen.Count/(stage<3?228f:360f));
                float cadence=Settings.Current.replacementInterval*Lerp(1,3.15f,density);
                exitFree[line]=s.musterAt+(show.Clearing?Min(cadence,2.5f):cadence);
            }else exitFree[line]=s.musterAt+(reserve?gap:gap*.84f);
        }

        // Behind the column the royal road crosses two lines of pitched
        // tents. Use its open avenues, never the centre of a canvas shelter.
        public const float RoyalAvenue=39.25f;
        public static Vector2 RoyalMusterPoint(int nation,float depth){
            float lane=nation<2?4.1f:8.35f;
            float offset=depth>=RoyalAvenue?8:lane*1.48f;
            return new Vector2((nation&1)==0?-offset:offset,depth);
        }
        internal Vector2 Camp(int nation){
            if(escort)return new Vector2((nation-1.5f)*4.8f,19.65f);
            if(!siege)return nation switch {
                0=>new Vector2(-6,54.6f),1=>new Vector2(25.4f,35.2f),
                2=>new Vector2(6,19.65f),_=>new Vector2(-25.4f,35.2f)
            };
            float x=nation switch {0=>-4.1f,1=>4.1f,2=>-8.35f,_=>8.35f};
            if(stage<3){
                if(defending[nation])return new Vector2(Postern(x),20.72f);
                return new Vector2(x,stage==1?-65.9f:Min(-18.9f,RoadHead-16));
            }
            if(stage==4){
                if(defending[nation])return new Vector2(x*1.48f,94.15f);
                return RoyalMusterPoint(nation,Clamp(RoadHead-16-(nation>=2?1.65f:0),21.45f,58.4f-(nation>=2?1.65f:0)));
            }
            return defending[nation]?new Vector2(Clamp(x,-7.3f,7.3f),54.75f):new Vector2(x*.33f,4.6f);
        }
        // A paused demonstration timeline cannot reach its next support cue
        // until the last outside guard falls. Muster only scheduled replacements
        // in small files, with the same HP, recovery, gate and physical contact.
        float nextDrillRelief;
        bool DrillGate=>drill&&siege&&stage==2&&show.Clearing;
        void DrillRelief(){
            if(!combat||clock<nextDrillRelief)return;
            nextDrillRelief=clock+.5f;
            int opposition=OuterGuardCount;
            if(opposition<=0)return;
            int present=0,waiting=0;
            for(int i=0;i<count;i++){
                ref readonly var f=ref troops[i];
                if(f.absent||defending[f.nation]||f.onWall||f.behindDoor)continue;
                if(f.queued&&i<regularCount)waiting++;
                else if(OnStrength(in f))present++;
            }
            if(waiting==0||(waiting<4&&present>=2)||present>=Max(9,opposition*2))return;
            int size=Min(waiting,Clamp(opposition*2-present,4,16));
            float gap=Clamp(Settings.Current.marchInterval,.18f,.75f)*(opposition>present*2?.54f:1);
            // Bring the oldest files forward. Never postpone an earlier
            // departure or spend the separate seats for player reinforcements.
            for(int k=0;k<size;k++){
                float slot=clock+(k+1)*gap;
                int pick=-1;
                for(int i=0;i<regularCount;i++){
                    ref readonly var f=ref troops[i];
                    if(!f.queued||f.absent||defending[f.nation]||f.musterAt<=slot)continue;
                    if(pick<0||f.musterAt<troops[pick].musterAt)pick=i;
                }
                if(pick<0)break;
                troops[pick].musterAt=slot;
            }
            nextDrillRelief=clock+size*gap+.44f;
        }
        void ReleaseMarch(){
            if(settled)return;
            if(DrillGate)DrillRelief();
            int room=-1;
            System.Span<int> deployed=stackalloc int[4];
            for(int i=0;i<count;i++){
                ref Fighter s=ref troops[i];
                if(!s.queued)continue;
                if(s.gateMember!=0){ReleaseBreach(i,ref s);continue;}
                if(s.musterAt>clock||!FreePassage(in s,out var entrance))continue;
                // Only the regular line shares the palace soft cap. Dedicated
                // reinforcements already have their own reserved capacity.
                if(stage==4&&i<regularCount){
                    int n=s.nation;
                    if(clock<nextRoyalFile[n])continue;
                    if(room<0)room=RoyalRoom(deployed);
                    // Existing exercise files, like live files, need one
                    // usable exit if an oversized enemy column carried over.
                    // This never queues replacements or creates new slots.
                    if(!RoyalAdmission(room,deployed[n],fieldQuota[n],Settings.Current.perViewer,siege))continue;
                    deployed[n]++;
                    if(room>0)room--;
                    nextRoyalFile[n]=clock+Clamp(Settings.Current.marchInterval,.18f,.75f)*.84f;
                }
                float life=s.stamina;
                s.queued=false;
                Spawn(i,true);
                if(life>0)s.stamina=life;
                s.arrivedAt=clock;
                s.sortie=siege&&stage<3&&defending[s.nation];
                if(siege&&stage==3&&!defending[s.nation])s.gateMember=-(i+1);
                if(entrance.area!=0){Enter(ref s,in entrance);continue;}
                var goal=Anchor(s.nation,s.lane);
                var camp=s.towerSide!=0?new Vector2(s.towerSide*17.6f,21.7f):Camp(s.nation);
                s.towerSide=0;
                Vector2 forward=siege?new Vector2(0,Direction(s.nation)):escort?Vector2.up:(new Vector2(0,35)-camp).normalized;
                var right=new Vector2(forward.y,-forward.x);
                float bestGap=-1;
                float spacing=siege&&stage==4&&!defending[s.nation]&&camp.y>=RoyalAvenue?.50f:1.1f;
                Vector2 best=camp;
                // Search a narrow strip along the threshold, never the contact line.
                // If the entrance itself is under attack, emerge there and be vulnerable.
                for(int k=0;k<9;k++){
                    int column=(k+s.gateSlot)%3-1;
                    float inset=k/3*.52f;
                    s.pos=camp+right*(column*spacing)+forward*inset;
                    Bound(ref s);
                    float gap=1.92f;
                    for(int j=0;j<count;j++){
                        if(i==j||troops[j].recover>0)continue;
                        gap=Min(gap,(s.pos-troops[j].pos).sqrMagnitude);
                    }
                    foreach(var r in show.Riders)if(OnStrength(r))
                        gap=Min(gap,(s.pos-r.pos).sqrMagnitude*.35f);
                    foreach(var body in fallen)if(FieldVisible(in body))gap=Min(gap,(s.pos-body.pos).sqrMagnitude*(body.rider==null?.66f:.3f));
                    if(gap>bestGap){bestGap=gap;best=s.pos;}
                    if(gap>=1.72f)break;
                }
                if(!combat&&s.sortie){
                    // Even a crowded waiting garrison must have room behind its gate.
                    PositionGarrison(ref s,i);
                    best=s.pos;
                }
                s.pos=best;
                s.stepOrigin=best;
                s.angle=Bearing(goal-best);
                s.velocity=(goal-best).normalized*1.2f;
            }
        }

        void SetRegularCount(ref int desired)
        {
            // Never trade away living arrivals for another viewer on a later snapshot.
            while(count>regularCount && !Occupied(in troops[count-1]))count--;
            int tail=count-regularCount;
            desired=Clamp(desired,0,Capacity-tail);
            if(desired==regularCount)return;

            // Move only the short tail. No actor may keep a reference to a different
            // fighter that happened to inherit its former target's array index.
            int changing=Min(desired,regularCount);
            if(tail!=0 || desired<regularCount){
                for(int i=0;i<count;i++)
                    if(troops[i].target>=changing)troops[i].target=-1;
                foreach(var rider in show.Riders)if(rider.mark>=changing)rider.mark=-1;
            }
            if(tail>0)System.Array.Copy(troops,regularCount,troops,desired,tail);
            regularCount=desired;
            count=desired+tail;
        }

        int OpenLane(int lane,UnityBattleSnapshot snapshot)
        {
            if(stage!=3 || !siege || snapshot.strongholds==null)return lane;
            int backup=-1;
            foreach(var h in snapshot.strongholds){
                if(h.stageOrder!=3 || h.status!="Active")continue;
                int current=Clamp(h.laneIndex-1,0,2);
                if(backup<0)backup=current;
                if(current==lane)return lane;
            }
            return Max(0,backup);
        }

        void SyncReinforcements(int previous,UnityBattleSnapshot snapshot)
        {
            for(int i=regularCount;i<count;i++){
                ref Fighter s=ref troops[i];
                if(!InBattle(s.nation)){ClearSeat(ref s,s.nation);continue;}
                if(!Occupied(in s))continue;
                int lane=OpenLane(s.lane,snapshot);
                if(s.lane!=lane||stage!=previous){s.target=-1;s.horse=null;s.replan=0;}
                s.lane=lane;
                if(stage>=3&&s.behindDoor||stage!=previous&&s.queued){
                    // The city transition changes coordinates, not the health of survivors.
                    QueueMarch(ref s,true,true);
                }else if(previous<3&&stage>=3&&s.recover<=0&&!defending[s.nation])s.gateMember=-(i+1);
            }
        }

        // Only called once for an accepted sequence, after the baseline is synchronized.
        internal int Reinforce(int nation,int lane,int requested,long sequence,UnityBattleSnapshot snapshot,out bool behindDoor,int role=0)
        {
            behindDoor=false;
            if(!InBattle(nation))return 0;
            behindDoor=stage==2 && !show.Clearing && defending[nation];
            if(!combat||settled||sequence<=0||requested<1)return 0;
            int alive=0;
            for(int i=regularCount;i<count;i++)
                if(Occupied(in troops[i]))alive++;
            int wanted=Min(requested,Max(0,reserveLimit-alive));
            int added=0;
            for(int i=regularCount;i<Capacity&&added<wanted;i++){
                if(i<count && Occupied(in troops[i]))continue;
                if(i<count){
                    for(int j=0;j<count;j++)if(troops[j].target==i)troops[j].target=-1;
                    foreach(var r in show.Riders)if(r.mark==i)r.mark=-1;
                }else count++;
                troops[i]=new Fighter{
                    nation=nation,role=role,lane=OpenLane(Clamp(lane,0,2),snapshot),
                    seed=Hash(i*71+tick+1)*6.28f,arrival=sequence,behindDoor=behindDoor,
                    recover=float.PositiveInfinity,target=-1,gateSlot=added%3
                };
                if(!behindDoor)QueueMarch(ref troops[i],true);
                added++;
            }
            return added;
        }

        internal int QueueCount(int nation){
            int pending=0;
            for(int i=regularCount;i<count;i++){
                ref var s=ref troops[i];
                if(s.nation==nation&&(s.queued||s.behindDoor))pending++;
            }
            return pending;
        }

        // Rebuild screen-space indicators from living bodies, never from gift totals.
        internal int ReinforcementCount(int nation)
        {
            int total=0;
            for(int i=regularCount;i<count;i++)
                if(troops[i].nation==nation&&troops[i].recover<=0)total++;
            return total;
        }
        internal int MarkerSlots=>count-regularCount;
        internal bool ArrivalPoint(int index,out Vector3 head,out int nation,out float fade)
        {
            ref var s=ref troops[regularCount+index];
            head=World(s.pos,.625f+2.16f*Scale(s));
            nation=s.nation;
            // Only count time actually visible on the broadcast, e.g. an
            // inner-city reinforcement is still marked when it reaches the bridge.
            float age=s.markShown;
            fade=Clamp01((Settings.Current.reinforcementMarkTime-age)*2);
            return s.recover<=0 && !settled && fade>0;
        }
        internal void MarkVisible(int index){
            ref var s=ref troops[regularCount+index];
            if(s.markFrame==Time.frameCount||paused||settled)return;
            s.markFrame=Time.frameCount;
            s.markShown+=Min(Time.deltaTime,.08f);
        }
        internal bool ArrivalCenter(long sequence,out Vector3 point)
        {
            Vector2 sum=Vector2.zero;
            int live=0;
            for(int i=regularCount;i<count;i++){
                ref var s=ref troops[i];
                if(s.arrival!=sequence||s.recover>0)continue;
                sum+=s.pos;live++;
            }
            point=live==0?default:World(sum/live,1.7f);
            return live!=0;
        }
    }
}
