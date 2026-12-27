using UnityEngine;
using Settings=Fenghuo.Game.Core.BattleSettings;
using static UnityEngine.Mathf;

namespace Fenghuo.Game.Presentation
{
    public sealed partial class SiegeDirector
    {
        // Routes are shared with the foot column. A gate, a postern and a
        // command tent need different clearance and must never project an actor
        // from one side of a wall to the other in the first animation frame.
        internal sealed class RideEntry {
            internal Vector2 start,mouth,clear,horse,stand,from,turn,bend;
            internal float delay,elapsed,side,runTime,stirrup;
            internal int lane,area;
            internal bool walkingOut,passed;
            internal const int Posts=24;
            internal float[] arc;
        }
        readonly float[] entrySlots=new float[32];
        const float CurtainLead=.30f;
        void PrepareRide(Rider r,Cue cue,int lane,int file){
            if(!legion.TryMusterRoute(r.faction,lane,r.serial-file,out var start,out var mouth,out var clear))return;
            bool tent=Area==3&&r.dir<0;
            int door=mouth.x< -1?1:mouth.x>1?2:0;
            var e=new RideEntry{start=start,mouth=mouth,clear=clear,area=Area,walkingOut=tent,lane=door};
            int portal=(Area-1)*8+(r.dir<0?4:0)+door;
            float gap=tent?1.12f:.69f;
            // Reserve the opening even when two allied countries press the same order.
            e.delay=Max(0,entrySlots[portal]-clock);
            entrySlots[portal]=clock+e.delay+gap;
            r.entry=e;r.sally=true;r.rear=0;r.velocity=Vector2.zero;
            r.home=clear;
            float target=door==0?0:door==1?-15:15;
            if(Area==3){
                r.route=target;
                r.goal=legion.HorsePosition(new Vector2(target+(file==0?0:file==1?-2.35f:2.35f),34-r.dir*2.2f),target);
            }
            var axis=(mouth-start).normalized;
            r.yaw=Yaw(axis);
            r.pos=start;
            if(tent){
                // A saddled horse cannot fit under a low awning. Run out on
                // foot, plant beside the near stirrup, rise and swing a leg over.
                if(!court)court=GetComponent<SceneBuilder.BattlefieldScenes>();
                float k=r.MountScale;
                ReservePost(r,e,file,k);
                r.home=e.horse;r.pos=e.from;r.yaw=180;
                e.stirrup=CurtainLead+e.runTime;
                r.side=e.side;
                if(court&&e.delay<=.01f)court.HoldTent(door);
            }
            float transit=tent?e.stirrup+1.19f:(Vector2.Distance(start,mouth)+Vector2.Distance(mouth,clear))/5.02f+.32f;
            r.arrival=Max(r.arrival,e.delay+transit+Max(.55f,(clear-r.goal).magnitude/Max(2,Settings.Current.chargeSpeed)));
            if(file==0&&tent)cue.span=Max(cue.span,e.delay+transit+1.25f);
            Debug.Log($"[Sortie] area={Area} nation={r.faction} mounted={r.serial} lane={lane+1} side={(r.dir>0?"attack":"defend")} start={start} mouth={mouth} clear={clear} saddle={tent}");
        }

        // The rider exits under the awning. His mount approaches on a
        // separate arc along the flank, slowing at the stirrup. Reserve the
        // destination as well as the doorway, even for a delayed allied file.
        void ReservePost(Rider r,RideEntry e,int file,float k){
            float best=float.PositiveInfinity;
            int first=file==1?-1:1;
            for(int b=0;b<8;b++){
                int side=(b&1)==0?first:-first;
                float width=(b%4<2?1.66f:4.09f);
                float depth=b<4?.83f:3.63f;
                Vector2 raw=e.clear+new Vector2(side*width,-depth);
                Vector2 post=legion.HorsePosition(raw,e.mouth.x);
                float cost=b*.18f+12*(post-raw).sqrMagnitude;
                void Fit(Rider other,bool loose=false){
                    if(other==r||other.inside||(loose?(!other.horse||other.horse.Departure>.5f):(other.retired||other.hp<=0)))return;
                    var at=other.entry?.walkingOut==true?other.entry.horse:other.pos;
                    float clearance=loose||other.InSaddle?.93f*(k+other.MountScale):.72f*k+.55f;
                    var dist=post-at;
                    if(loose||other.InSaddle)dist.y*=.69f;
                    cost+=Max(0,clearance-dist.magnitude)*12;
                }
                foreach(var c in cavalry)Fit(c);
                foreach(var h in looseMounts)Fit(h,true);
                if(cost>=best)continue;
                best=cost;e.horse=post;e.side=side;
            }
            e.stand=e.horse+new Vector2(-e.side*1.01f*k,.11f*k);
            float road=e.lane==0?5.96f:5.12f;
            e.from=legion.HorsePosition(e.mouth+new Vector2(e.side*road,1.51f),e.mouth.x);
            e.turn=new Vector2(e.from.x,e.horse.y+.85f);
            e.bend=e.horse+Vector2.up*1.32f;
            // Equal increments of a cubic's parameter are not equal hoof
            // distances. Sample its length once, including obstacle clearance.
            e.arc=new float[RideEntry.Posts+1];
            var previous=e.from;
            for(int i=1;i<=RideEntry.Posts;i++){
                var point=legion.HorsePosition(EntryCurve(e,i/(float)RideEntry.Posts),e.mouth.x);
                e.arc[i]=e.arc[i-1]+Vector2.Distance(previous,point);
                previous=point;
            }
            float trip=e.arc[RideEntry.Posts];
            const float effective=.81f;
            e.runTime=Max(.86f,(e.stand-e.start).magnitude/3.72f,trip/(effective*5.1f)+.057f-CurtainLead);
        }
        static Vector2 EntryCurve(RideEntry e,float t){
            float a=1-t;
            return e.from*(a*a*a)+e.turn*(3*a*a*t)+e.bend*(3*a*t*t)+e.horse*(t*t*t);
        }
        static float EntryParameter(RideEntry e,float f){
            // Integrate a speed ramp so the horse starts moving with the
            // first hoof and settles before the rider puts weight on it.
            float unit=f<.16f?f*f/.32f:f<.78f?f-.08f:.81f-(1-f)*(1-f)/.44f;
            float distance=e.arc[RideEntry.Posts]*Clamp01(unit/.81f);
            int j=1;
            while(j<RideEntry.Posts&&e.arc[j]<distance)j++;
            return (j-1+InverseLerp(e.arc[j-1],e.arc[j],distance))/RideEntry.Posts;
        }
        void ApproachStirrup(Rider r,RideEntry e,float dt){
            float f=Clamp01(e.elapsed/(e.stirrup-.057f));
            float t=EntryParameter(e,f);
            float a=1-t;
            var next=EntryCurve(e,t);
            next=legion.HorsePosition(next,e.mouth.x);
            var v=next-r.pos;
            r.velocity=dt>0?v/dt:Vector2.zero;
            r.run=MoveTowards(r.run,Clamp01(r.velocity.magnitude/4.9f),dt*7.2f);
            var direction=(e.turn-e.from)*(a*a)+(e.bend-e.turn)*(2*a*t)+(e.horse-e.bend)*(t*t);
            r.yaw=MoveTowardsAngle(r.yaw,Yaw(direction),dt*216);
            r.pos=next;
        }

        void FollowPassage(Rider r,float dt){
            var e=r.entry;
            if(e.delay>0){
                e.delay=Max(0,e.delay-dt);
                if(e.walkingOut&&court&&e.delay<CurtainLead)court.HoldTent(e.lane);
                return;
            }
            e.elapsed+=dt;
            if(e.walkingOut){
                if(court&&e.elapsed<e.stirrup)court.HoldTent(e.lane);
                ApproachStirrup(r,e,dt);
                if(e.elapsed<e.stirrup+1.16f)return;
                r.velocity=Vector2.zero;r.footSpeed=0;r.off=r.crouch=r.shortGrip=0;
            }else{
                Vector2 next=e.passed?e.clear:e.mouth;
                Vector2 to=next-r.pos;
                float gait=Min(5.1f,Settings.Current.chargeSpeed);
                float speed=gait*Ease(e.elapsed/.38f);
                r.run=speed/Max(.01f,gait);
                if(to.sqrMagnitude>.00002f)r.yaw=MoveTowardsAngle(r.yaw,Yaw(to),dt*225);
                r.velocity=to.normalized*speed;
                r.pos=Vector2.MoveTowards(r.pos,next,speed*dt);
                if((r.pos-next).sqrMagnitude>.00001f)return;
                if(!e.passed){e.passed=true;return;}
            }
            r.sally=false;r.entry=null;r.tip=r.blade=Vector3.zero;
            Debug.Log($"[Sortie] clear mounted={r.serial} position={r.pos} after={e.elapsed:F2}");
        }

        void JoinMount(Rider r,float dt){
            var e=r.entry;
            mounted.BareHorse(r,clock,dt,0);
            if(e.elapsed<CurtainLead)return;
            float k=r.MountScale;
            float steps=Clamp01((e.elapsed-CurtainLead)/e.runTime);
            float climb=Clamp01((e.elapsed-e.stirrup)/1.16f);
            Vector2 corner=e.mouth+Vector2.down*.68f;
            float outDist=Vector2.Distance(e.start,corner),endDist=Vector2.Distance(corner,e.stand);
            float distance=(outDist+endDist)*steps;
            Vector2 at=distance<outDist?Vector2.MoveTowards(e.start,corner,distance):
                Vector2.MoveTowards(corner,e.stand,distance-outDist);
            r.footSpeed=.93f*(1-Ease((steps-.82f)/.18f));
            r.stride=Repeat(2*PI*distance/Max(.3f,k*r.saddleBody.FootStride),2*PI);
            float t=1-climb;
            r.off=t;
            r.crouch=Max(.85f*(1-Ease((distance-.8f)/.83f)),.85f*Ease(climb/.17f)*(1-Ease((climb-.17f)/.15f)));
            Vector2 move=(e.stand-corner).normalized;
            float pivotYaw=LerpAngle(180,Yaw(move),Ease((distance-outDist+.31f)/.59f));
            pivotYaw=LerpAngle(pivotYaw,180-42*e.side,Ease((steps-.68f)/.32f));
            float h=k*(r.saddleBody.FootHeight-.23f*r.crouch);
            var root=HorseWorld(at)+Vector3.up*h;
            var rot=Quaternion.Euler(0,pivotYaw,0);
            if(climb>0){
                var saddle=r.horse.SeatedPose(0,0,0);
                Vector3 end=saddle.GetColumn(3);
                root=Vector3.Lerp(root,end,Ease((climb-.16f)/.61f));
                root.y=Lerp(.63f+h,end.y+.136f*k*Sin(PI*Clamp01(t/.78f)),Ease((climb-.17f)/.31f));
                rot=Quaternion.Slerp(rot,saddle.rotation,Ease(climb/.88f))*
                    Quaternion.Euler(16*Sin(PI*t),-12*e.side*Sin(PI*t),-7*e.side*Sin(PI*t));
            }
            r.footFrame=Matrix4x4.TRS(root,rot,Vector3.one*k);
            mounted.FootActor(r,dt);
        }
    }
}
