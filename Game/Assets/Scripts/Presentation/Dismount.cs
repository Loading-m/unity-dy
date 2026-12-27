using UnityEngine;
using System.Collections.Generic;
using Settings=Fenghuo.Game.Core.BattleSettings;
using static UnityEngine.Mathf;

namespace Fenghuo.Game.Presentation
{
    // The commander never swaps to an infantry slot. The same face, cloak,
    // team, hit points, guard pool and weapon stay with the living combatant.
    public sealed partial class SiegeDirector
    {
        internal enum SeatState { Riding, StepOff, Falling, GettingUp, Infantry, Down, Stagger, Settling }
        internal sealed partial class Rider
        {
            public SeatState seat;
            public bool InSaddle=>seat==SeatState.Riding;
            public bool OnFoot=>seat==SeatState.Infantry;
            public bool Changing=>seat==SeatState.StepOff||seat==SeatState.Falling||seat==SeatState.GettingUp||
                seat==SeatState.Stagger||seat==SeatState.Settling;
            public float horseHp,maxHorseHp,horseHit,horseImmune,mountNotice;
            public bool thrown,footFall,startedStroke,landed,footContactLogged;
            internal float looseFade;
            internal MountedBodyRig.ReleasedReins releasedReins;
            // Preserve the outgoing stroke through a lethal recoil. The
            // actor stops dealing damage immediately, before the pose settles.
            public float lastDrive,lastPace,lastBrace;
            public float fallLoss,groundNotice,noContact,steppedAt,side,phaseTime,blockedFor;
            public int failedStrokes;
            public Vector2 dismountFrom,dismountTo;
            public Vector3 releasePoint;
            public Quaternion releaseAngle;
            public Matrix4x4 footFrame;
            public float stride,footSpeed,shortGrip,crouch,drop,off,groundSwing,nextThrust,contactTime,contactExtension;
            public bool stabbing;
            public Rider groundFoe;
        }
        // Once the mount is separated, it has no target and owns only the
        // horse renderer. Never keep that renderer under two death queues.
        readonly List<Rider> looseMounts=new(12);

        Rider fieldMarshal;
        float marshalAt=-10;
        int marshalStage;
        public float MarshalWeight{
            get{
                if(fieldMarshal==null || fieldMarshal.hp<=0 || marshalStage!=Area || Finished || Showing || Marching || AtGate)return 0;
                float elapsed=clock-marshalAt;
                float duration=fieldMarshal.seat==SeatState.Down?2.9f:
                    fieldMarshal.thrown?3.5f+Min(Settings.Current.getUpTime,1.77f):4.35f;
                return Ease(elapsed/.30f)*Ease((duration-elapsed)/.78f);
            }
        }
        public Vector3 MarshalPlace{
            get{
                var r=fieldMarshal;
                if(r==null)return Vector3.zero;
                // Let the frame include the opponent but never follow a fleeing target.
                Vector2 centre=r.OnFoot?r.pos:r.dismountFrom;
                Vector2 rival=centre+Forward(r.yaw)*2.65f;
                if(r.OnFoot&&r.groundFoe!=null&&!r.groundFoe.retired)rival=r.groundFoe.pos;
                var ground=HorseWorld(r.pos+Vector2.ClampMagnitude(rival-r.pos,3.3f)*.34f);
                // Keep the rider below the report banner while he is still high on the saddle.
                var body=r.saddleBody;
                float height=body&&body.head?Clamp(body.head.position.y-ground.y-.84f,.98f,2.76f):.98f;
                return ground+Vector3.up*height;
            }
        }
        void MarshalNews(Rider r,string title){
            if(!r.commander||r.preview||Finished||state==null||active.Count>=15)return;
            var nation=state.nations==null?null:System.Array.Find(state.nations,n=>Faction(n.id)==r.faction);
            if(nation==null)return;
            // Prefer a gift in progress. A field report never dispatches an
            // extra unit, deals damage or takes a gift's camera away.
            active.Add(new Cue{
                data=new Network.UnityVisualActionEvent{actionType="MarshalReport",nationId=nation.id},
                team=Settings.Current.Team(r.faction),faction=r.faction,nation=nation.shortName,
                title=title,detail=ShortName(r.title),span=2.3f,didHit=true,scale=.84f,x=r.pos.x,z=r.pos.y
            });
        }

        static bool OutOfReach(float elapsed,int misses,float obstructed,float threshold)=>
            elapsed>=threshold && (misses>=2 || obstructed>=threshold*.69f || elapsed>=threshold*1.65f);

        void ConsiderDismount(Rider r,float dt){
            if(dt<=0||r.inside||r.sally||r.preview||r.hp<=0||r.horseHp<=0||!r.InSaddle)return;
            bool seeking=r.age>=r.arrival&&!AtGate&&!Marching&&!paused&&!Finished;
            Vector2 enemy=r.pos;
            bool has=false;
            if(seeking){
                if(r.duel!=null&&legion.EnemyMount(r.faction,r.duel)){
                    enemy=r.duel.pos;has=true;
                }else if(r.groundFoe!=null&&r.groundFoe.hp>0&&r.groundFoe.OnFoot){
                    enemy=r.groundFoe.pos;has=true;
                }else if(r.pursuing){
                    enemy=r.pursuitPoint;has=true;
                }else has=legion.MountedMark(r,out enemy);
            }
            float distance=has?(enemy-r.pos).magnitude:100;
            // A long ride is not a failed strike. A long blockage with an
            // actual enemy is, even before obtaining a close-combat slot.
            bool distant=distance>Max(6.8f,5.4f*r.MountScale);
            if(!has||!distant){
                r.rangeAt=0;r.notClosing=false;
            }else if(r.age>=r.rangeAt){
                // Ignore a turn or a detour. Repeatedly sidestepping in the
                // same patch of ground must not restart the dismount timer.
                r.notClosing=r.rangeAt>0&&(r.rangePoint-enemy).sqrMagnitude<16&&r.lastRange-distance<.4f;
                r.rangePoint=enemy;r.lastRange=distance;r.rangeAt=r.age+.85f;
            }
            bool hindered=r.notClosing||r.velocity.sqrMagnitude<.38f||distance<1.62f*r.MountScale;
            if(!has||distant&&!hindered){
                r.noContact=MoveTowards(r.noContact,0,dt*1.32f);
                r.blockedFor=MoveTowards(r.blockedFor,0,dt*2);
                if(r.noContact<=0){r.failedStrokes=0;r.startedStroke=false;}
                return;
            }
            if(r.spent&&r.thrust>.25f){
                r.noContact=0;r.startedStroke=false;r.blockedFor=0;r.failedStrokes=0;
                return;
            }
            r.noContact+=dt;
            if(r.thrust>.61f)r.startedStroke=true;
            if(r.startedStroke&&r.thrust<.28f){r.failedStrokes++;r.startedStroke=false;}
            r.blockedFor=hindered?r.blockedFor+dt:Max(0,r.blockedFor-dt*.55f);
            if(r.thrust>.25f || r.velocity.sqrMagnitude>7.4f ||
               !OutOfReach(r.noContact,r.failedStrokes,r.blockedFor,Settings.Current.dismountAfter))return;
            LeaveSaddle(r,false);
        }

        void LeaveSaddle(Rider r,bool forced){
            bool fromFoot=r.OnFoot;
            Vector2 face=Forward(r.yaw);
            float scale=r.MountScale;
            if(!legion.LandingSite(r,face,forced,fromFoot,out var place,out var side))return;
            r.footFall=fromFoot;
            if(fromFoot){
                r.lastDrive=r.thrust;r.lastPace=r.footSpeed;r.lastBrace=r.crouch;
                r.saddleBody.CatchStep(HorseWorld(place),r.yaw,scale);
            }
            r.thrown=forced&&!fromFoot;
            r.phaseTime=0;r.fallLoss=0;r.groundNotice=0;r.mountNotice=0;r.landed=false;
            r.dismountFrom=r.pos;r.dismountTo=place;r.side=side;
            var body=r.saddleBody.transform;
            r.releasePoint=body.position;
            r.releaseAngle=body.rotation;
            if((r.releasePoint-HorseWorld(r.pos)).sqrMagnitude>36 || !r.saddleBody.gameObject.activeSelf){
                r.releasePoint=HorseWorld(r.pos)+Vector3.up*scale*(fromFoot?r.saddleBody.FootHeight:1.75f);
                r.releaseAngle=Quaternion.Euler(0,r.yaw,0);
            }
            if(!fromFoot&&r.horse){
                var horse=new Rider{horse=r.horse,horseHp=r.horseHp,maxHorseHp=r.maxHorseHp,serial=r.serial,
                    dir=r.dir,home=r.home,pos=r.pos,yaw=r.yaw,run=r.run,lean=r.lean,velocity=r.velocity,
                    commander=r.commander,faction=r.faction,index=r.index,rigScale=r.rigScale,
                    side=side,retired=true,arrival=forced?.12f:1.13f,
                    releasedReins=new MountedBodyRig.ReleasedReins(r.horse,r.saddleBody,forced)};
                // A spent mount leaves the fighting line. Transfer its rig to
                // the retreat animation, never to a second battlefield renderer.
                if(horse.horseHp<=0)legion.RecordDeadMount(horse);
                looseMounts.Add(horse);
                r.horse=null;
            }
            if(r.mark>=0)legion.ReleaseMark(r);
            ResetDuel(r);
            r.groundFoe=null;r.velocity=Vector2.zero;r.parked=false;r.banner=false;r.sally=false;
            r.run=r.lean=r.footSpeed=r.thrust=r.rear=r.crouch=r.drop=0;
            r.off=fromFoot?1:0;r.stabbing=false;
            r.seat=fromFoot?SeatState.Stagger:forced?SeatState.Falling:SeatState.StepOff;
            if(r.commander&&!r.preview&&!Finished&&(fieldMarshal==null||clock-marshalAt>2.8f)){
                fieldMarshal=r;marshalAt=clock;marshalStage=Area;
            }
            if(!forced){MarshalNews(r,"主将下马接战");Play("Turn",.57f);}
            r.footFrame=Matrix4x4.TRS(r.releasePoint,r.releaseAngle,Vector3.one*scale);
            if(r.commander)Debug.Log($"[Dismount] serial={r.serial} cause={(fromFoot?"foot-defeat":!forced?"reach":r.hp<=0?"rider":"mount")} hp={r.hp:F2} mount={r.horseHp:F2} blocked={r.noContact:F2}s misses={r.failedStrokes}");
        }

        static float LandDamage(float hp,float maxHp,float fraction){
            // Quantise once for an honest, legible landing readout.
            return Min(Max(0,hp),Max(.1f,Round(maxHp*Clamp(fraction,.05f,.55f)*10)/10));
        }
        static bool ApplyLanding(Rider r,float fraction,bool resolved=false){
            if(r.landed)return false;
            r.landed=true;
            // The result already owns the final HP and roster. Close the
            // landing once, without a delayed wound, combat report or replay.
            if(resolved)return false;
            if(r.thrown&&r.hp>0){
                r.fallLoss=LandDamage(r.hp,r.maxHP,fraction);
                r.hp=Max(0,r.hp-r.fallLoss);
                r.hit=1;
            }
            return true;
        }

        void ReadyOnFoot(Rider r){
            r.seat=SeatState.Infantry;r.groundNotice=2.25f;
            r.age=Max(r.age,r.arrival);r.nextThrust=r.age+.31f;
            r.crouch=r.hit=r.drop=0;r.off=1;r.thrust=0;r.footSpeed=0;
            r.pos=r.dismountTo;r.stride=0;r.tip=Vector3.zero;r.retargetAt=r.scoutAt=0;
            r.pursuing=r.covering=false;r.rival=null;r.pursuit=-1;
            r.footFrame=Standing(r);
            if(r.commander)Debug.Log($"[Dismount] serial={r.serial} fighting on foot hp={r.hp:F2}/{r.maxHP:F2} guard={r.guard:F2}");
        }
        static Matrix4x4 Standing(Rider r){
            float scale=r.MountScale;
            Vector3 pivot=HorseWorld(r.pos)+Vector3.up*((r.saddleBody.FootHeight-.23f*r.crouch)*scale);
            return Matrix4x4.TRS(pivot,Quaternion.Euler(0,r.yaw,0),Vector3.one*scale);
        }
        // Keep the far boot loaded until the closer one has caught the
        // short backward step selected by navigation. The knees give way
        // before the hips accelerate down, never by translating a rigid body.
        const float StaggerTime=.50f,SettleTime=.52f;
        static void Stagger(Rider r,float t,Vector3 end,float height,float scale,Quaternion yaw){
            float recoil=Ease(t/.23f)*(1-Ease((t-.23f)/.44f));
            float fold=Ease((t-.27f)/.73f);
            float weight=Ease((t-.035f)/.795f);
            r.pos=Vector2.Lerp(r.dismountFrom,r.dismountTo,weight);
            r.hit=recoil;
            r.crouch=Lerp(r.lastBrace,1,fold);
            r.footSpeed=r.lastPace*(1-Ease(t/.38f));
            r.thrust=Lerp(r.lastDrive,0,Ease(t/.53f));
            r.saddleBody.StaggerStep=t;
            var pivot=Vector3.Lerp(r.releasePoint,end,weight);
            pivot.y=Lerp(r.releasePoint.y,end.y+scale*(height-.23f),fold)-.032f*scale*recoil;
            var twist=Quaternion.Slerp(r.releaseAngle,yaw,weight)*
                Quaternion.Euler(-5.8f*recoil,7*r.side*recoil,r.side*(7*recoil-8*Sin(PI*fold)));
            r.footFrame=Matrix4x4.TRS(pivot,twist,Vector3.one*scale);
            if(t<1)return;
            r.releasePoint=pivot;r.releaseAngle=yaw;
            r.seat=SeatState.Falling;r.phaseTime=0;
        }
        void Settle(Rider r,float t,Vector3 end,float scale,Quaternion yaw){
            // The unit withdraws from a braced stance, leaving only the lance.
            // The occupancy record lives until this scene is safely out of view.
            r.drop=0;r.crouch=1;r.off=1;
            r.saddleBody.Withdraw(Ease((t-.05f)/.94f));
            var pivot=end+Vector3.up*((r.saddleBody.FootHeight-.23f)*scale);
            var bow=yaw*Quaternion.Euler(11+5*Ease(t),0,-r.side*4);
            r.footFrame=Matrix4x4.TRS(pivot,bow,Vector3.one*scale);
            if(t<1)return;
            r.seat=SeatState.Down;r.retired=true;
            legion.RecordDeadCommander(r);
            r.ReleaseRig();
            if(r.commander&&Capturing)
                Debug.Log($"[MarshalFall] serial={r.serial} hp={r.hp:R} guard={r.guard:R} loss={r.fallLoss:R} after={r.age:F2}s");
        }

        void TickSeparation(Rider r,float dt){
            if(dt<=0)return;
            r.age+=dt;r.phaseTime+=dt;r.hit=Max(0,r.hit-2*dt);
            r.shortGrip=MoveTowards(r.shortGrip,0,dt*3.6f);
            float u=r.phaseTime,scale=r.MountScale;
            var baseRot=Quaternion.Euler(0,r.yaw,0);
            float height=r.saddleBody.FootHeight;
            var end=HorseWorld(r.dismountTo);
            if(r.seat==SeatState.Stagger){
                Stagger(r,Clamp01(u/StaggerTime),end,height,scale,baseRot);
                return;
            }
            if(r.seat==SeatState.Settling){
                Settle(r,Clamp01(u/SettleTime),end,scale,baseRot);
                return;
            }
            if(r.seat==SeatState.StepOff){
                float t=Clamp01(u/1.32f);
                r.off=t;
                r.crouch=.86f*Ease((t-.69f)/.14f)*(1-Ease((t-.83f)/.17f));
                float travel=Ease((t-.22f)/.61f);
                Vector3 pivot=Vector3.Lerp(r.releasePoint,end,travel);
                float lift=.132f*Sin(PI*Clamp01(t/.78f));
                pivot.y=Lerp(r.releasePoint.y+scale*lift,end.y+scale*(height-.23f*r.crouch),Ease((t-.53f)/.30f));
                r.pos=Vector2.Lerp(r.dismountFrom,r.dismountTo,travel);
                Quaternion body=Quaternion.Slerp(r.releaseAngle,baseRot,Ease(t/.54f))*
                    Quaternion.Euler(16*Sin(PI*t),-12*r.side*Sin(PI*t),-7*r.side*Sin(PI*t));
                r.footFrame=Matrix4x4.TRS(pivot,body,Vector3.one*scale);
                if(t>=1)ReadyOnFoot(r);
                return;
            }
            if(r.seat==SeatState.Falling){
                // A forced dismount costs the same amount, once, at contact.
                // Keep the rider upright as the boot finds the ground, then
                // compress at the knees. No prone body or impact close-up.
                float duration=r.footFall?.12f:.72f;
                float t=Clamp01(u/duration);
                float travel=Ease(t);
                r.pos=Vector2.Lerp(r.dismountFrom,r.dismountTo,travel);
                float brace=r.footFall?1:Ease((t-.46f)/.53f);
                r.crouch=brace;r.off=r.footFall?1:Ease(t/.61f);r.drop=0;
                var pivot=Vector3.Lerp(r.releasePoint,end,travel);
                float heightAtKnee=end.y+scale*(height-.23f*brace);
                float arc=r.footFall?0:scale*.14f*Sin(PI*t);
                pivot.y=Lerp(r.releasePoint.y,heightAtKnee,Ease((t-.22f)/.78f))+arc;
                var angle=Quaternion.Slerp(r.releaseAngle,baseRot,travel)*
                    Quaternion.Euler(11*brace,6*r.side*Sin(PI*t),-r.side*(8*Sin(PI*t)+4*brace));
                r.footFrame=Matrix4x4.TRS(pivot,angle,Vector3.one*scale);
                if(t<1)return;
                bool firstLanding=!r.landed;
                bool applied=ApplyLanding(r,Settings.Current.fallDamageFraction,Finished);
                if(firstLanding&&r.commander)Debug.Log($"[Dismount] serial={r.serial} landed loss={r.fallLoss:F2} hp={r.hp:F2}");
                if(applied){
                    if(r.hp<=0)Play(r.commander?"MarshalDown":"Body",r.commander?.99f:.36f);
                    else if(r.thrown)Play("MountDown",.52f);
                    if(r.thrown)feedback.Dislodge(end,V(-r.side,0,.18f),.58f);
                    if(r.hp<=0)MarshalNews(r,"主将力竭 · 退场");
                    else if(r.fallLoss>0)MarshalNews(r,$"下马再战 · 体力 −{r.fallLoss:0.#}");
                }
                r.phaseTime=0;r.pos=r.dismountTo;r.thrust=r.footSpeed=0;
                r.seat=r.hp<=0?SeatState.Settling:SeatState.GettingUp;
                return;
            }
            float progress=Clamp01(u/Max(.7f,Settings.Current.getUpTime));
            r.crouch=1-Ease((progress-.12f)/.84f);
            r.drop=0;
            var twist=baseRot*Quaternion.Euler(11*r.crouch,4*r.side*Sin(PI*progress),-4*r.side*r.crouch);
            r.footFrame=Matrix4x4.TRS(end+Vector3.up*((height-.23f*r.crouch)*scale),twist,Vector3.one*scale);
            if(progress>=1)ReadyOnFoot(r);
        }

        void MarchOnFoot(Rider r,float dt){
            if(dt<=0||r.hp<=0)return;
            r.age+=dt;r.hit=MoveTowards(r.hit,0,dt*4.9f);
            bool standAside=AtGate&&r.dir>0&&!Breaching;
            bool has=false;
            Vector2 enemy=r.pos;
            if(!standAside){
                if(!r.stabbing && r.age>=r.retargetAt){
                    has=legion.MountedContact(r,Clearing?52:17,true,out enemy);
                    r.groundFoe=legion.NearMarshal(r,has?Min(5.9f,(r.pos-enemy).magnitude):19,true);
                    if(r.groundFoe!=null){legion.ReleaseMark(r);has=true;}
                    r.retargetAt=r.age+.35f+.13f*Rand(r.serial);
                }
                if(r.groundFoe!=null && legion.ValidMarshalTarget(r,r.groundFoe)){
                    has=true;enemy=r.groundFoe.pos;
                }else{
                    r.groundFoe=null;
                    has=legion.MountedContact(r,0,false,out enemy);
                }
            }else if(r.mark>=0)legion.ReleaseMark(r);
            // Track a fallen foe while they get back up. They cannot be
            // targeted until standing, so keep the spear braced, not swinging.
            bool watch=false;
            if(!has&&!standAside&&!Marching)foreach(var peer in cavalry){
                if(!legion.WatchingRival(r,peer))continue;
                enemy=peer.pos;watch=true;break;
            }
            r.covering=false;
            Vector2 goal;
            if(has||watch)goal=enemy;
            else if(standAside)goal=RamPost(r);
            else if(r.preview||Marching||AtGate||!legion.Pursue(r,out goal))
                goal=r.preview?r.goal:legion.MountedPost(r);
            float gap=(enemy-r.pos).magnitude;
            bool fighting=has&&gap>.02f&&gap<4.38f*r.MountScale&&legion.RiderSight(r,enemy);
            Vector2 to=(fighting?goal:legion.HorseReturn(r.pos,goal))-r.pos;
            float d=to.magnitude;
            var along=d>.025f?to/d:Forward(r.yaw);
            float facing=!has&&!watch&&d<.34f?(r.dir>0?0:180):Yaw(fighting?(enemy-r.pos).normalized:along);
            float error=DeltaAngle(r.yaw,facing);
            r.yaw=MoveTowardsAngle(r.yaw,facing,dt*(r.stabbing?98:264));
            float spear=2.29f*r.MountScale;
            // Slide the shaft back through the hands before the thrust when
            // an opponent on foot steps inside the normal reach.
            if(!r.stabbing||r.groundSwing<.18f||r.groundSwing>.63f&&r.thrust<.25f){
                float close=fighting&&(r.mark>=0||r.groundFoe?.OnFoot==true)?Clamp((1.92f-gap/r.MountScale)*1.32f,0,1.08f):0;
                r.shortGrip=MoveTowards(r.shortGrip,close,dt*3.6f);
            }
            if(fighting&&gap<2.99f*r.MountScale&&Abs(error)<24&&!r.stabbing&&r.age>=r.nextThrust&&r.hit<.29f){
                r.stabbing=true;r.groundSwing=0;r.contactTime=-1;r.spent=false;r.tip=Vector3.zero;
            }
            float desired=0;
            if(r.stabbing){
                r.groundSwing+=dt;
                float beat=r.groundSwing;
                // Draw back, extend, pause for contact and recover before stepping.
                r.thrust=Ease((beat-.22f)/.226f)*(1-Ease((beat-.595f)/.31f))
                    -.25f*Ease(beat/.16f)*(1-Ease((beat-.16f)/.115f));
                if(r.spent&&r.contactTime>=0)
                    r.thrust=r.contactExtension*(1-Ease((beat-r.contactTime-.045f)/.34f));
                if(beat>=.96f||r.hit>.72f){
                    r.stabbing=false;r.thrust=0;r.nextThrust=r.age+.37f+Rand(r.serial)*.18f;
                }else if(!r.spent&&beat>.22f&&beat<.485f&&gap>spear)desired=.95f;
            }else if(fighting){
                desired=Clamp((gap-spear)*2.06f,-1.79f,Settings.Current.marshalFootSpeed);
            }else if(!watch&&d>.34f)desired=Min(d*2,Settings.Current.marshalFootSpeed);
            desired*=Clamp01((113-Abs(error))/60);
            var walk=along*desired;
            Vector2 steer=legion.FootMarshalAvoid(r.pos,along,goal);
            // The giving way of a thrust only softens steering around props.
            // A second general's shoulders remain solid, even on a backswing.
            static float ShoulderSpace(Rider a,Rider b)=>Clamp((a.MountScale+b.MountScale)*.44f,.81f,1.54f);
            bool nearby=false;
            Vector2 shoulders=default;
            foreach(var peer in cavalry){
                if(peer==r||peer.retired||peer.inside||peer.hp<=0||peer.WaitingEntry)continue;
                Vector2 v=r.pos-peer.pos;
                float dist=v.magnitude;
                if(peer.OnFoot){
                    float edge=ShoulderSpace(r,peer)+.42f;
                    if(dist<edge){
                        nearby=true;
                        if(dist>.0001f)shoulders+=v*((edge-dist)*5f/dist);
                    }
                    continue;
                }
                float spacing=peer.InSaddle?1.37f:.91f;
                if(dist<spacing&&dist>.0001f)steer+=v*((spacing-dist)*4.5f/dist);
            }
            float slow=r.hit>.15f?.35f:1;
            Vector2 next=Vector2.ClampMagnitude(walk+steer*(r.stabbing?.38f:1)+shoulders,Settings.Current.marshalFootSpeed)*slow;
            var before=r.pos;
            r.velocity=Vector2.MoveTowards(r.velocity,next,dt*13.7f);
            if(nearby)foreach(var peer in cavalry){
                if(peer==r||peer.retired||peer.inside||peer.hp<=0||peer.WaitingEntry||!peer.OnFoot)continue;
                Vector2 v=r.pos-peer.pos;
                float dist=v.magnitude;
                float space=ShoulderSpace(r,peer);
                if(dist>space+.42f)continue;
                // Clip only the inward velocity. Keep the tangent step, gaze and
                // weapon timing. Ease existing overlap apart instead of teleporting.
                var normal=dist>.0001f?v/dist:(peer.serial<r.serial?Vector2.right:Vector2.left);
                float floor=Min(.72f,(space-dist)/dt);
                r.velocity+=normal*Max(0,floor-Vector2.Dot(r.velocity,normal));
            }
            r.pos=legion.HorsePosition(r.pos+r.velocity*dt,r.route);
            var offset=r.pos-before;
            r.velocity=Vector2.ClampMagnitude(offset/dt,Settings.Current.marshalFootSpeed);
            float step=Sign(Vector2.Dot(offset,Forward(r.yaw)))*Min(offset.magnitude,dt*Settings.Current.marshalFootSpeed);
            r.stride=Repeat(r.stride+2*PI*step/Max(.3f,r.saddleBody.FootStride*r.MountScale),2*PI);
            r.footSpeed=MoveTowards(r.footSpeed,Clamp(step/(dt*Settings.Current.marshalFootSpeed),-1,1),dt*7);
            r.footFrame=Standing(r);
        }
        void ResolveFootStrike(Rider r,Vector3 h,Vector3 tip){
            if(Finished||paused)return;
            if(r.Searing)feedback.Trail(tip,tip-h,.86f+.25f*r.thrust,Repeat(r.serial*.618f,1));
            if(r.stabbing&&r.thrust>.35f&&!r.spent&&r.tip!=Vector3.zero&&(r.tip-tip).sqrMagnitude<4){
                r.spent=legion.FootLance(r,r.blade,r.tip,h,tip);
                if(r.spent){
                    r.contactTime=r.groundSwing;r.contactExtension=r.thrust;
                    shake=Max(shake,.034f);
                    if(!r.footContactLogged){
                        r.footContactLogged=true;
                        Debug.Log($"[{(r.commander?"Dismount":"EscortFoot")}] serial={r.serial} first foot contact hp={r.hp:F2}");
                    }
                }
            }
            r.blade=h;r.tip=tip;
        }
        // Only the separate, riderless record enters this path. A blocked
        // return or a wide shot over the rally point must not keep it forever.
        // Once the fade has begun, a pan back or a new area cannot reverse it.
        const float LooseFadeSeconds=.68f;
        static float LooseDeparture(Rider r,float dt,float distanceSquared,bool outOfFrame){
            if(dt>0){
                float travel=r.age-r.arrival;
                if(travel>.52f&&r.velocity.sqrMagnitude<.18f*.18f)r.stalled+=dt;
                else r.stalled=0;
                if(r.looseFade>0||travel>=8.2f||r.stalled>=1.92f||
                    travel>.68f&&distanceSquared<=1.15f*1.15f||r.age>3.6f&&outOfFrame)
                    r.looseFade=Min(LooseFadeSeconds,r.looseFade+dt);
            }
            return Ease(r.looseFade/LooseFadeSeconds);
        }
        void ReturnHorses(float dt){
            for(int i=looseMounts.Count-1;i>=0;i--){
                var r=looseMounts[i];
                if(!r.horse){looseMounts.RemoveAt(i);continue;}
                if(dt<=0){
                    mounted.BareHorse(r,clock,0,0);
                    continue;
                }
                r.age+=dt;
                var heading=Forward(r.yaw);
                Vector2 side=new Vector2(heading.y,-heading.x);
                var goal=r.home;
                if(Area>=3&&r.pos.y<19.4f)goal=new Vector2(0,21);
                else if(Area>=3)goal=new Vector2(Sign(r.pos.x)*16,r.dir>0?23:Area==4?94:54);
                else goal=new Vector2(Sign(r.pos.x)*12.75f,r.dir>0?-71:10);
                Vector2 to=legion.HorseReturn(r.pos,goal)-r.pos;
                float pace=Ease((r.age-r.arrival)/.64f);
                Vector2 flight=to.sqrMagnitude>.01f?to.normalized:heading;
                if(r.age<r.arrival+1)flight=Vector2.Lerp(heading-side*(r.side*.45f),flight,Ease((r.age-r.arrival)/1.2f)).normalized;
                if(legion.HorseAvoidance(r.pos,flight,goal,out var avoid))
                    flight=(flight+Vector2.ClampMagnitude(avoid,.62f)).normalized;
                if(pace>0)r.yaw=MoveTowardsAngle(r.yaw,Yaw(flight),dt*132);
                float speed=pace*Min(5.25f,to.magnitude*1.87f)*Max(0,Vector2.Dot(Forward(r.yaw),flight));
                var old=r.pos;
                r.velocity=Vector2.MoveTowards(r.velocity,Forward(r.yaw)*speed,dt*10);
                r.pos=legion.HorsePosition(r.pos+dt*r.velocity,0);
                r.velocity=(r.pos-old)/dt;
                r.run=MoveTowards(r.run,Clamp01(r.velocity.magnitude/4),dt*3.9f);
                bool outOfFrame=false;
                if(r.age>3.6f&&feedbackView){
                    var screen=feedbackView.WorldToViewportPoint(HorseWorld(r.pos)+Vector3.up);
                    outOfFrame=screen.z<=0||screen.x<-.18f||screen.x>1.18f||screen.y<-.18f||screen.y>1.18f;
                }
                float departure=LooseDeparture(r,dt,(goal-r.pos).sqrMagnitude,outOfFrame);
                if(departure>=1){
                    r.horse.Release();r.horse=null;looseMounts.RemoveAt(i);
                    continue;
                }
                r.horse.Withdraw(departure);
                mounted.BareHorse(r,clock,dt,0);
                if(departure<.5f)r.hooves.Sample(r.horse,dt,feedback);
            }
        }

#if UNITY_EDITOR
        public static void CheckDismount(){
            if(OutOfReach(1,4,1,5)||OutOfReach(5,1,1,5)||!OutOfReach(5,2,0,5)||!OutOfReach(5,0,4,5))
                throw new System.Exception("Invalid dismount timing");
            var r=new Rider{hp=11,maxHP=16,guard=3,horseHp=0,thrown=true};
            if(!ApplyLanding(r,.18f)||ApplyLanding(r,.18f)||Abs(r.hp-8.1f)>.001f||r.guard!=3)
                throw new System.Exception("Fall must damage the rider once, without consuming guard");
            r=new Rider{hp=1.5f,maxHP=16,thrown=true};
            ApplyLanding(r,.18f);
            if(r.hp!=0||r.fallLoss!=1.5f)throw new System.Exception("Fall must be lethal to a wounded commander");
            r=new Rider{hp=9,maxHP=16,horseHp=4};
            ApplyLanding(r,.18f);
            if(r.hp!=9||r.horseHp!=4||r.fallLoss!=0)throw new System.Exception("Voluntary dismount was charged fall damage");
            r=new Rider{hp=1.5f,maxHP=16,guard=2,thrown=true};
            if(ApplyLanding(r,.18f,true)||!r.landed||ApplyLanding(r,.18f)||r.hp!=1.5f||r.guard!=2||r.fallLoss!=0)
                throw new System.Exception("A closing fall changed the settled roster");
            foreach(float dt in new[]{1f/60,.08f}){
                foreach(float delay in new[]{.12f,1.13f})for(int test=0;test<4;test++){
                    var loose=new Rider{retired=true,arrival=delay,velocity=test==1?Vector2.zero:Vector2.up*4};
                    float fade=0;bool partial=false;
                    while(loose.age<delay+9.1f&&fade<1){
                        loose.age+=dt;
                        // Leave the camera or reach camp for just one update, then pan back.
                        float next=LooseDeparture(loose,dt,test==0&&fade==0?0:400,test==2&&fade==0);
                        if(next<fade||next>0&&loose.age<=delay+.68f||
                           LooseDeparture(loose,0,0,true)!=next)
                            throw new System.Exception("Loose horse departure replayed, paused incorrectly or began before separation");
                        partial|=next>0&&next<1;fade=next;
                    }
                    if(!partial||fade<1||test==0&&loose.age>delay+1.6f||
                       test==1&&loose.age>delay+3.4f||test==2&&loose.age>4.5f||
                       test==3&&loose.age<delay+8.2f)
                        throw new System.Exception("Loose horse did not fade at camp, when blocked, off camera or at its time limit");
                }
            }
            Debug.Log("[Dismount] PASS fall cost, survival, voluntary exit and bounded riderless return including held and wide shots");
        }
#endif
    }
}
