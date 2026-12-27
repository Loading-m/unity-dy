using System;
using UnityEngine;
using static UnityEngine.Mathf;
using Rider=Fenghuo.Game.Presentation.SiegeDirector.Rider;
using Settings=Fenghuo.Game.Core.BattleSettings;

namespace Fenghuo.Game.Battle
{
    public sealed partial class LegionFormationSystem
    {
        // This is a formation order, not an area attack. Every seat still
        // needs a living unit, a route, a wind-up and a swept weapon contact.
        const int Seats=8;
        readonly int[] ringSeat=new int[Capacity], ringOwner=new int[Seats]; // one-based
        Rider encircled;
        int ringWave,ringParts,ringLanded,ringPeak,ringWaves,ringHits,ringBest;
        float seekRing,ringWait,ringNext;
        bool ringStrike;

        // A reservation alone is not enough to move the broadcast camera.
        internal bool TryRingFocus(out Vector3 target){
            target=default;
            if(!show||!combat||settled||paused||show.LinkStalled||!ReachableRider(encircled)||
               !show.Riders.Contains(encircled))return false;
            int close=0;
            foreach(int seat in ringOwner){
                if(seat<=0||seat>count)continue;
                ref readonly var s=ref troops[seat-1];
                if(s.horse!=encircled||s.role==2||!Standing(in s)||!RiderValid(s.nation,encircled))continue;
                float near=Min(3.1f,RingReach(in s)+.94f);
                if((s.pos-encircled.pos).sqrMagnitude>near*near||stage>=3&&!paths.Clear(s.pos,encircled.pos))continue;
                if(++close<3)continue;
                target=World(encircled.pos,.63f+(encircled.InSaddle?1.63f:.97f)*encircled.MountScale);
                return true;
            }
            return false;
        }

        void Disband(){
            if(encircled==null)return;
            Array.Clear(ringSeat,0,ringSeat.Length);
            Array.Clear(ringOwner,0,Seats);
            encircled=null;ringStrike=false;
            ringNext=ringWait=seekRing=0;
            ringWave++; // no immunity sharing across a new attack or a different officer
        }

        // The allegiance test belongs to each attacker, so allied defenders
        // and moving players of a third hostile country both block the order.
        int Isolated(Rider r,ReadOnlySpan<int> strength){
            if(!r.commander||!ReachableRider(r)||!InBattle(r.faction)||strength[r.faction]!=1)return 0;
            int mask=0;
            for(int n=0;n<4;n++){
                if(allies[n,r.faction]||strength[n]<=0)continue;
                int enemies=0;
                for(int j=0;j<4;j++)if(!allies[n,j])enemies+=strength[j];
                if(enemies==1)mask|=1<<n;
            }
            return mask;
        }

        void AssignRing(){
            if(!show||!combat||paused||settled||show.LinkStalled||show.Riders.Count==0||
               stage==2&&!show.Clearing||encircled==null&&clock<seekRing){Disband();return;}
            Span<int> strength=stackalloc int[4];
            for(int n=0;n<4;n++)strength[n]=show.PendingLeaders(n switch{0=>"Qi",1=>"Chu",2=>"Yan",_=>"Zhao"});
            foreach(var r in show.Riders)
                if(OnStrength(r)&&InBattle(r.faction))strength[r.faction]++;
            for(int i=0;i<count;i++){
                ref readonly var s=ref troops[i];
                if(s.absent)continue;
                // Stairs, marching replacements, held gate guards, and already
                // committed reserve timers all count. Unused rally orders do not.
                if(OnStrength(in s)||s.queued||s.behindDoor||
                   i<regularCount&&s.recover>0&&float.IsFinite(s.recover)&&!s.onWall&&
                   (LimitedMuster?sent[i]<fieldAllowance&&ReserveOpen(i,s.nation):
                      !(drill&&stage==4)&&!(stage==2&&defending[s.nation])))strength[s.nation]++;
            }
            if(encircled!=null&&(!show.Riders.Contains(encircled)||Isolated(encircled,strength)==0))Disband();
            if(encircled==null){
                foreach(var r in show.Riders)if(Isolated(r,strength)!=0){encircled=r;break;}
                if(encircled==null){seekRing=clock+.18f;return;}
                ringWave++;
            }
            int eligible=Isolated(encircled,strength),used=0,limit=Seats-Clamp(encircled.mountedThreats,0,2);
            for(int lane=0;lane<Seats;lane++){
                int i=ringOwner[lane]-1;
                if(i<0)continue;
                if(used<limit&&CanEnlist(i,eligible)&&OpenSeat(lane,in troops[i])){used++;continue;}
                ringSeat[i]=ringOwner[lane]=0;
            }
            if(used<limit&&clock>=seekRing){
                seekRing=clock+.24f;
                // The nearest blades take their own bearing first. Keep it
                // until that place becomes obstructed, even as the man turns.
                for(int j=used;j<limit;j++){
                    int pick=-1,seat=-1;
                    float score=float.PositiveInfinity;
                    for(int i=0;i<count;i++){
                        if(ringSeat[i]!=0||!CanEnlist(i,eligible))continue;
                        ref readonly var s=ref troops[i];
                        var radial=s.pos-encircled.pos;
                        float cost=radial.sqrMagnitude-(s.horse==encircled?7:0);
                        if(cost>=score)continue;
                        var dir=radial.normalized;
                        for(int lane=0;lane<Seats;lane++){
                            if(ringOwner[lane]!=0)continue;
                            float v=cost+(1-Vector2.Dot(dir,SeatAxis(lane)))*13f;
                            if(v>=score||!OpenSeat(lane,in s))continue;
                            pick=i;seat=lane;score=v;
                        }
                    }
                    if(pick<0)break;
                    ringSeat[pick]=seat+1;ringOwner[seat]=pick+1;used++;
                }
            }
            if(used<4){Disband();seekRing=clock+.18f;return;}
            ringPeak=Max(ringPeak,used);
        }
        bool CanEnlist(int i,int mask){
            if(i>=count)return false;
            ref readonly var s=ref troops[i];
            if((mask&(1<<s.nation))==0||(uint)s.role>1||!Standing(in s)||Travelling(in s)||Retreating(in s)||
               s.horse!=null&&s.horse!=encircled&&RiderValid(s.nation,s.horse)||
               s.target>=0&&s.target<count&&Standing(in troops[s.target])||
               s.swing.active&&s.horse!=encircled)return false;
            return (s.pos-encircled.pos).sqrMagnitude<18*18&&(stage<3||paths.Clear(s.pos,encircled.pos));
        }

        static Vector2 SeatAxis(int lane)=>Dir((lane+.5f)*PI*.25f);
        float RingReach(in Fighter s)=>Max(1.22f,(s.role==1?Settings.Current.pikeRange:Settings.Current.bladeRange)
            *Scale(s)/.89f)+(encircled.InSaddle?.24f:0);
        bool OpenSeat(int lane,in Fighter s){
            var post=encircled.pos+SeatAxis(lane)*RingReach(in s);
            if(stage>=3)return paths.Walkable(post)&&paths.Clear(encircled.pos,post);
            return Abs(post.x)<BridgeLimit&&post.y>BridgeSouth&&post.y<(stage==1&&!defending[s.nation]?BridgeAdvance:10.91f);
        }

        void Circle(int i,in Fighter s,ref Vector2 look,ref Vector2 walk,ref bool ready){
            var radial=s.pos-encircled.pos;
            float d=radial.magnitude;
            var dir=d>.01f?radial/d:SeatAxis(ringSeat[i]-1);
            var axis=SeatAxis(ringSeat[i]-1);
            float face=Vector2.Dot(dir,axis),reach=RingReach(in s);
            var tangent=new Vector2(dir.y,-dir.x);
            // Step around the near shoulder rather than cutting through the
            // centre. The normal acceleration, spacing and collision code runs.
            float turn=Vector2.Dot(tangent,axis);
            float slide=face<.5f?2.4f*Sign(turn):Clamp(turn*4.85f,-2.42f,2.42f);
            float gap=reach+(face<.5f?.54f:0)-d;
            look=-radial;
            walk=dir*Clamp(gap*3.8f,-2.72f,1.9f)+tangent*slide+Vector2.ClampMagnitude(encircled.velocity,1.1f);
            if(s.swing.active)walk*=.5f;
            ready=face>.87f&&d<reach+.20f&&(stage<3||paths.Clear(s.pos,encircled.pos));
        }

        void MakeThrust(){
            ringStrike=false;
            if(encircled==null||clock<ringNext)return;
            int ready=0,claimed=0;
            foreach(int seat in ringOwner){
                if(seat==0)continue;
                ref readonly var s=ref troops[seat-1];
                claimed++;
                if(s.ready&&s.wind<=0&&!s.swing.active&&s.swing.stagger<.29f&&s.swing.brace<.24f&&
                   Abs(DeltaAngle(s.angle,Bearing(encircled.pos-s.pos)))<29)ready++;
            }
            if(ready==0){ringWait=0;return;}
            if(ringWait==0)ringWait=clock;
            // Do not freeze a partial ring while the rear file turns a corner.
            if(ready<Min(6,claimed)&&clock-ringWait<(ready>=3?.84f:1.34f))return;
            ringStrike=true;ringWave++;ringWaves++;ringLanded=ringParts=0;
            ringWait=0;ringNext=clock+Max(.5f,Settings.Current.swingSeconds*.94f);
        }

        bool InWave(int i,Rider victim)=>i>=0&&victim==encircled&&ringSeat[i]!=0&&
            troops[i].swing.wave==ringWave&&ringLanded<4;
    }
}
