using UnityEngine;
using System.Collections.Generic;
using Fenghuo.Game.Presentation;
using static UnityEngine.Mathf;
using Settings=Fenghuo.Game.Core.BattleSettings;
using Rider=Fenghuo.Game.Presentation.SiegeDirector.Rider;

namespace Fenghuo.Game.Battle
{
    public sealed partial class LegionFormationSystem
    {
        // Records live for the battlefield, independently of respawn slots.
        // Collision queries touch only neighbouring cells, even late in a long round.
        struct Fallen {
            public Vector2 pos,axis,origin;
            public float time,angle,size,seed,rise;
            public float startYaw,pace,interrupted;
            public Vector4 stride;
            public int faction,role,previous;
            public int area;
            public Rider rider;
            public bool withdrawnHorse;
        }
        readonly List<Fallen> fallen=new(256);
        readonly int[] bodyHeads=new int[GridW*GridH];
        readonly float[] density=new float[GridW*GridH];
        readonly Plane[] viewPlanes=new Plane[6];
        Camera fieldCamera;
        int downedMounts,horseContacts,departed;
        bool leavingField;
        float hiddenSince=-1,bodyExtent;
        void IndexFall(int i,Fallen f){
            if(f.rise>0||f.withdrawnHorse)return;
            int cell=Cell(f.pos);
            f.previous=bodyHeads[cell]-1;
            bodyHeads[cell]=i+1;
            fallen[i]=f;
            // Sample the torso, not just the feet, with a 2 m shoulder around it.
            int centre=Cell(f.rider==null?f.pos-f.axis*(.68f*f.size):f.pos);
            for(int z=-1;z<=1;z++)for(int x=-1;x<=1;x++){
                int d=x*x+z*z;
                density[centre+z*GridW+x]+=(d==0?1f:d==1?.36f:.18f)*(f.rider==null?1f:2.65f);
            }
            bodyExtent=Max(bodyExtent,f.size*(f.rider!=null?1.82f:1.74f));
        }
        void AddFall(Fallen f){
            f.area=stage;
            fallen.Add(f);
            IndexFall(fallen.Count-1,f);
        }
        void ClearField(bool onlyOldAreas=false){
            int left=0;
            for(int i=0;i<fallen.Count;i++){
                var f=fallen[i];
                if(onlyOldAreas&&f.area==stage)fallen[left++]=f;
                else f.rider?.ReleaseRig();
            }
            if(onlyOldAreas&&fallen.Count>left&&show!=null&&show.Capturing)
                Debug.Log($"[RetireField] stage={stage} removed={fallen.Count-left} retained={left}");
            if(onlyOldAreas)departed+=fallen.Count-left;
            else departed=0;
            fallen.RemoveRange(left,fallen.Count-left);
            System.Array.Clear(bodyHeads,0,bodyHeads.Length);
            System.Array.Clear(density,0,density.Length);
            leavingField=false;hiddenSince=-1;bodyExtent=0;
            for(int i=0;i<left;i++)IndexFall(i,fallen[i]);
        }
        bool InFrame(in Fallen f)=>!fieldCamera||InFallView(in f,viewPlanes);
        static bool InFallView(in Fallen f,Plane[] planes){
            // Culling and old-field cleanup must agree with the rendered height,
            // even when the camera sees a parapet but not the street below.
            var p=World(f.pos,1.2f+f.rise);
            float radius=Max(3.6f,3.4f*f.size);
            for(int i=0;i<6;i++)if(planes[i].GetDistanceToPoint(p)<-radius)return false;
            return true;
        }
#if UNITY_EDITOR
        static void VerifyFallenHeight(){
            foreach(float seconds in new[]{.85f*.69f,.72f}){
                float land=4+seconds;
                if(CrossedLanding(4,land-.002f,4,seconds)||!CrossedLanding(land-.002f,land,4,seconds)||
                   CrossedLanding(land,land,4,seconds)||CrossedLanding(land,land+.06f,4,seconds))
                    throw new System.Exception("Landing must cross exactly once, including a held frame");
            }
            var ground=new Fallen{size=1};
            var wall=new Fallen{size=1,rise=WallRise};
            var planes=new Plane[6];
            planes[0]=new Plane(Vector3.up,-6);
            if(InFallView(in ground,planes)||!InFallView(in wall,planes))
                throw new System.Exception("Rampart casualty missing from elevated view");
            planes[0]=new Plane(Vector3.down,4);
            if(!InFallView(in ground,planes)||InFallView(in wall,planes))
                throw new System.Exception("Ground and rampart culling disagree");
        }
#endif
        // The departing shot is kept by the camera throughout the dissolve.
        // The exterior remains a real part of the gate shot until the reverse pan finishes.
        bool FieldVisible(in Fallen f)=>true;
        void LeaveField(int previous){
            leavingField=fallen.Count!=0;
            hiddenSince=-1;
        }
        void UpdateFieldView(){
            if(fallen.Count==0)return;
            if(!fieldCamera)fieldCamera=Camera.main;
            if(!fieldCamera)return;
            GeometryUtility.CalculateFrustumPlanes(fieldCamera,viewPlanes);
            // Old bodies are still visible under the same camera during the march.
            // Keep their physical space until the column has arrived AND they have
            // left the shot. Zooming on the current front never retires anything.
            if(!leavingField||show.Breaching||show.Marching)return;
            foreach(var f in fallen)if(f.area!=stage&&InFrame(in f)){hiddenSince=-1;return;}
            if(hiddenSince<0)hiddenSince=clock;
            if(clock-hiddenSince>.94f)ClearField(true);
        }
        bool ClearGround(Vector2 p)=>stage<3?Abs(p.x)<BridgeLimit-.35f&&p.y>BridgeSouth+.7f&&p.y<10.56f:paths.Walkable(p);
        // Both sides read the same cost field. Two combatants can sidestep a
        // congested patch together while maintaining their weapon distance.
        Vector2 OpenGround(Vector2 p,bool sharedFerry){
            float here=density[Cell(p)];
            if(here<.82f)return default;
            Vector2 best=Vector2.zero;
            float gain=.12f;
            for(int i=0;i<16;i++){
                float dist=i<8?2.5f:4.8f;
                Vector2 dir=Dir((i%8)*PI*.25f);
                Vector2 candidate=p+dir*dist;
                if(sharedFerry&&candidate.y>BridgeAdvance||!ClearGround(candidate)||stage>=3&&!paths.Clear(p,candidate))continue;
                float value=here-Lerp(density[Cell(candidate)],density[Cell(p+dir*(dist*.52f))],.32f)-.12f*dist;
                if(value>gain){gain=value;best=dir;}
            }
            return best*Min(1.72f,gain*.95f);
        }
        float RoomForFall(Vector2 feet,Vector2 axis,float size){
            var mid=feet-axis*(.7f*size);
            var head=feet-axis*(1.44f*size);
            if(!ClearGround(feet)||!ClearGround(head)||stage>=3&&!paths.Clear(feet,head))return -1;
            float gap=1.16f;
            int c=Cell(mid);
            for(int z=-2;z<=2;z++)for(int x=-2;x<=2;x++)
            for(int j=bodyHeads[c+x+z*GridW]-1;j>=0;j=fallen[j].previous){
                var f=fallen[j];
                if((f.pos-mid).sqrMagnitude>16)continue;
                for(int k=0;k<=2;k++){
                    Vector2 d=(k==0?feet:k==1?mid:head)-f.pos;
                    float axial=Clamp(Vector2.Dot(d,f.axis),-1.44f*f.size,f.rider==null?0:f.size);
                    gap=Min(gap,(d-f.axis*axial).sqrMagnitude*(f.rider==null?1:.35f));
                    if(gap<.01f)return 0;
                }
            }
            return gap;
        }
        void RecordFall(in Fighter s,float yaw){
            float size=Scale(s);
            if(s.onWall){
                AddFall(new Fallen{pos=s.pos,origin=s.pos,axis=Dir(yaw*Deg2Rad),time=clock,angle=yaw,size=size,
                    seed=s.seed,faction=s.nation,role=s.role,rise=WallRise,startYaw=s.angle,pace=-1,interrupted=-1});
                return;
            }
            Vector2 feet=s.pos;float angle=yaw;
            float best=RoomForFall(feet,Dir(yaw*Deg2Rad),size);
            // A short, continuous recoil and a shoulder roll to the free side.
            // Never teleport an earlier body or slide a casualty after it lands.
            for(int k=1;k<=20&&best<.87f;k++){
                float turn=((k+1)/2%5)*19*(k%2==0?1:-1);
                var axis=Dir((yaw+turn)*Deg2Rad);
                var start=s.pos-axis*(k<10?.18f:.53f*size);
                float room=RoomForFall(start,axis,size)-.0008f*Abs(turn)-(k<10?.01f:.03f);
                if(room<=best)continue;
                best=room;feet=start;angle=yaw+turn;
            }
            AddFall(new Fallen{pos=feet,origin=s.pos,axis=Dir(angle*Deg2Rad),time=clock,angle=angle,size=size,seed=s.seed,
                faction=s.nation,role=s.role,startYaw=s.angle,pace=s.stride.Amount,
                interrupted=s.swing.interruptedPose,stride=s.stride.Blend});
        }
        internal void RecordDeadMount(Rider mount){
            downedMounts++;
            AddFall(new Fallen{withdrawnHorse=true,rider=new Rider{retired=true},pos=mount.pos,size=mount.MountScale,axis=Dir(mount.yaw*Deg2Rad),time=clock});
        }
        internal void RecordDeadCommander(Rider person){
            falls++;
            // Keep a lightweight position marker only. A settled actor's
            // former target graph and renderer are no longer needed.
            var trace=new Rider{retired=true,pos=person.pos,yaw=person.yaw,
                rigScale=person.rigScale,faction=person.faction,commander=person.commander};
            AddFall(new Fallen{rider=trace,pos=person.pos,size=person.MountScale,axis=Dir(person.yaw*Deg2Rad),time=clock});
        }
        internal bool LandingSite(Rider r,Vector2 face,bool forced,bool foot,out Vector2 place,out float side){
            Vector2 right=new Vector2(face.y,-face.x);
            float best=-100;
            place=r.pos;side=1;
            for(int k=0;k<(foot?1:14);k++){
                float sign=k%2==0?1:-1;
                float offset=k/2==0?0:(k/2+1)/2*(k/2%2==1?1:-1)*.34f;
                var travel=foot?-face*.26f:(right*sign*(forced?1.52f:1.19f)+face*offset+
                    Vector2.ClampMagnitude(r.velocity,.74f)*(forced?.73f:0));
                Vector2 desired=r.pos+travel*r.MountScale;
                Vector2 p=HorsePosition(desired,r.route);
                if(!forced&&(!ClearGround(p)||(p-desired).sqrMagnitude>.1f))continue;
                if(stage>=3&&r.pos.y>19.25f&&(!paths.Clear(r.pos,p)||!paths.Walkable(p)))continue;
                float room=Min(1.42f,RoomForFall(p,face,r.MountScale));
                for(int j=0;j<count;j++)if(troops[j].recover<=0&&!troops[j].onWall)
                    room=Min(room,(troops[j].pos-p).sqrMagnitude);
                foreach(var peer in show.Riders)if(peer!=r&&!peer.retired&&!peer.inside&&peer.hp>0)
                    room=Min(room,(peer.pos-p).sqrMagnitude*.59f);
                float score=room-.12f*Abs(offset)-(desired-p).sqrMagnitude+(sign>0?.08f:0);
                if(score>best){best=score;place=p;side=sign;}
            }
            return forced||best>=.30f;
        }
        internal Vector2 FootMarshalAvoid(Vector2 p,Vector2 axis,Vector2 target){
            Vector2 steer=AvoidFallen(p,axis,Min(1.25f,(target-p).magnitude),false);
            for(int i=0;i<count;i++){
                ref var s=ref troops[i];
                if(s.recover>0||s.onWall||(s.pos-target).sqrMagnitude<.04f)continue;
                var d=p-s.pos;
                if(d.sqrMagnitude<1.21f)steer+=d.normalized*((1.1f-d.magnitude)*4.5f);
            }
            return Vector2.ClampMagnitude(steer,2.6f);
        }
        internal bool WatchingRival(Rider self, Rider target) =>
            target != self && !target.retired && !target.inside && !target.preview && target.hp > 0 &&
            target.Changing && self.faction != target.faction && !allies[self.faction,target.faction] &&
            (target.pos-self.pos).sqrMagnitude<24;
        internal bool ValidMarshalTarget(Rider self,Rider target)=>RiderValid(self.faction,target);
        internal bool FootLance(Rider r,Vector3 h0,Vector3 t0,Vector3 h1,Vector3 t1){
            if(!combat||paused||settled||r.retired||r.hp<=0||!r.OnFoot||r.preview||
                sweepFrame==Time.frameCount&&struckThisFrame.Contains(r))return false;
            return Strike(r.faction,h0,t0,h1,t1,Ground(t1-h1).normalized,r.commander?1.05f:.84f,0,false,r.mark,r.groundFoe,1,r.Searing);
        }
        // Use the same battle clock as VAT and rig playback. A paused frame,
        // a change of zoom, or re-entering the view cannot replay an impact.
        static bool CrossedLanding(float previous,float now,float started,float delay){
            float impact=started+delay;
            return previous<impact&&now>=impact;
        }
        internal void DrawFallenRiders(MountedLegion mounted,int group){
            foreach(var f in fallen){
                var r=f.rider;
                if(r==null||f.withdrawnHorse||group!=r.faction+(r.commander?4:0)||
                    !FieldVisible(in f)||!InFrame(in f))continue;
                Graphics.DrawMesh(Settings.Current.marshalLance,MountedLegion.RestingLance(r),Settings.Current.marshalLanceMaterial,0);
            }
        }
        // Equipment leaves a soft footprint, so a crowded bridge is still passable.
        static void YieldTo(Vector2 offset,Vector2 axis,float lookAhead,float radius,float strength,ref Vector2 steer){
            float d2=offset.sqrMagnitude;
            if(d2>(lookAhead+radius)*(lookAhead+radius))return;
            if(d2<radius*radius){
                float d=Sqrt(d2);
                steer+=(d>.001f?offset/d:Vector2.right)*((1-d/radius)*strength);
            }
            float ahead=-Vector2.Dot(axis,offset);
            if(ahead<=0||ahead>=lookAhead)return;
            var right=new Vector2(axis.y,-axis.x);
            float side=Vector2.Dot(offset,right);
            if(Abs(side)>=radius)return;
            steer+=right*(Sign(side)*(1-Abs(side)/radius)*(1-ahead/lookAhead)*strength*.88f);
        }
        Vector2 AvoidFallen(Vector2 pos,Vector2 axis,float lookAhead,bool horse){
            float weight=Settings.Current.fallenAvoidance;
            if(fallen.Count==0||weight<=0)return default;
            Vector2 steer=default;
            float margin=horse?.68f:.36f;
            float strength=horse?6.2f:3.75f;
            float reach=lookAhead+margin+bodyExtent;
            int lo=Cell(pos-Vector2.one*reach),hi=Cell(pos+Vector2.one*reach);
            int minX=lo%GridW,maxX=hi%GridW;
            for(int y=lo/GridW;y<=hi/GridW;y++)
            for(int x=minX;x<=maxX;x++)
            for(int j=bodyHeads[y*GridW+x]-1;j>=0;j=fallen[j].previous){
                var f=fallen[j];
                var delta=pos-f.pos;
                if(Abs(delta.x)>lookAhead+margin+2.6f*f.size||Abs(delta.y)>lookAhead+margin+2.6f*f.size)continue;
                bool mounted=f.rider!=null&&f.rider.horse;
                float length=f.size*(mounted?1.1f:1.44f);
                float along=Clamp(Vector2.Dot(f.axis,delta),-length,mounted?length:0);
                var offset=delta-f.axis*along;
                YieldTo(offset,axis,lookAhead,margin+f.size*(mounted?.7f:.29f),strength,ref steer);
                if(mounted&&f.rider.saddleBody){
                    var right=new Vector2(f.axis.y,-f.axis.x);
                    YieldTo(delta+right*(1.12f*f.size),axis,lookAhead,margin+.54f*f.size,strength,ref steer);
                }
            }
            if(steer.sqrMagnitude>.01f){if(horse)horseAvoids++;else footAvoids++;}
            // In a carpet of fallen soldiers retain a forward component. This
            // prevents an attacker and the last defender stalling on opposite sides.
            steer=Vector2.ClampMagnitude(steer,horse?4.45f:2.45f)*weight;
            float drag=Vector2.Dot(steer,axis);
            return steer-axis*Min(0,drag+(horse?1.75f:.82f));
        }
        internal bool HorseAvoidance(Vector2 pos,Vector2 axis,Vector2 target,out Vector2 steering){
            float lookAhead=Min(3.55f,(pos-target).magnitude);
            steering=AvoidFallen(pos,axis,lookAhead,true);
            Vector2 traffic=default;
            for(int i=0;i<count;i++){
                ref var t=ref troops[i];
                if(t.recover>0||(pos-t.pos).sqrMagnitude>25)continue;
                // Leave the lance's intended opponent in reach. Bypass other fights.
                if((t.pos-target).sqrMagnitude<.04f)continue;
                YieldTo(pos-t.pos,axis,lookAhead,1.18f,2.85f,ref traffic);
            }
            steering+=Vector2.ClampMagnitude(traffic,2.85f);
            return steering.sqrMagnitude>.0001f;
        }

        static bool ReachableRider(Rider r)=>r!=null&&r.hp>0&&!r.preview&&!r.retired&&!r.inside&&!r.sally&&
            !r.Changing&&(r.InSaddle?r.horseHp>0:r.OnFoot);
        bool RiderValid(int nation,Rider r)=>ReachableRider(r)&&(uint)nation<4&&(uint)r.faction<4&&
            nation!=r.faction&&!allies[nation,r.faction];
        Rider FindRider(int nation,Vector2 point,float reach,bool bow){
            Rider best=null;
            float nearest=reach*reach;
            foreach(var r in show.Riders){
                if(!RiderValid(nation,r))continue;
                if(!bow&&(r==encircled||r.footThreats>=ContactLimit(r)))continue;
                float d=(r.pos-point).sqrMagnitude;
                if(d>=nearest||stage>=3&&!paths.Clear(point,r.pos))continue;
                nearest=d;best=r;
            }
            return best;
        }

        enum MountPart:byte { None, Shaft, Horse, Person }

        // A projectile is one continuous flight segment. A moving blade is a
        // series of finite edges. Compare time first, then entry along the
        // edge, so a single strike never crosses the mount to hit both pools.
        struct MountSweep {
            readonly Vector3 h0,t0,h1,t1;
            readonly float lo,hi;
            readonly int steps;
            public MountPart part;
            public Vector3 point;
            public float order;
            public MountSweep(Vector3 a,Vector3 b,Vector3 c,Vector3 d,bool projectile){
                h0=a;t0=b;h1=c;t1=d;
                lo=Min(Min(a.y,b.y),Min(c.y,d.y));
                hi=Max(Max(a.y,b.y),Max(c.y,d.y));
                steps=projectile?0:Clamp(CeilToInt(Max((a-c).magnitude,(b-d).magnitude)/.10f),1,64);
                order=float.PositiveInfinity;part=MountPart.None;point=default;
            }
            public void Test(MountPart zone,Vector3 a,Vector3 b,float radius){
                if(lo>Max(a.y,b.y)+radius||hi<Min(a.y,b.y)-radius)return;
                float r2=radius*radius;
                for(int j=0;j<=steps&&j<order;j++){
                    float u=steps==0?0:j/(float)steps;
                    var root=steps==0?h0:Vector3.Lerp(h0,h1,u);
                    var tip=steps==0?t1:Vector3.Lerp(t0,t1,u);
                    if(CombatMotion.DistanceSquared(root,tip,a,b,out var closest)>r2)continue;
                    // Closest lies inside the capsule. Find the first surface
                    // from the root rather than showing a spark deep inside it.
                    var edge=tip-root;
                    float left=0,right=edge.sqrMagnitude<1e-8f?0:Clamp01(Vector3.Dot(closest-root,edge)/edge.sqrMagnitude);
                    if(CombatMotion.DistanceSquared(root,root,a,b,out _)<=r2)right=0;
                    else for(int k=0;k<8;k++){
                        float mid=(left+right)*.5f;
                        var sample=root+edge*mid;
                        if(CombatMotion.DistanceSquared(sample,sample,a,b,out _)<=r2)right=mid;else left=mid;
                    }
                    float entry=j+right*.5f;
                    if(entry<order){order=entry;part=zone;point=root+edge*right;}
                    return;
                }
            }
        }

        static void TestHorseLeg(ref MountSweep hit,MountedWarhorseRig.Leg leg,float scale){
            if(leg==null||!leg.top||!leg.joint||!leg.lower)return;
            hit.Test(MountPart.Horse,leg.top.position,leg.joint.position,.139f*scale);
            hit.Test(MountPart.Horse,leg.joint.position,leg.Contact,.092f*scale);
        }

        // Rig local coordinates are metres. Fall back to the calibrated saddle
        // and bridle positions until the first pose has been evaluated.
        static void TestRiderBody(ref MountSweep hit,Vector3 feet,float yaw,float scale,bool mounted,Rider actor,bool personOnly=false){
            if(!(scale>0))return;
            var up=Vector3.up*scale;
            if(!mounted){
                // On foot the model is 1.90 m high. There is no horse proxy.
                hit.Test(MountPart.Person,feet+up*.40f,feet+up*1.65f,.25f*scale);
                return;
            }
            var horse=actor?.horse;
            bool posed=horse&&horse.barrel&&horse.gameObject.activeInHierarchy;
            var frame=posed?horse.barrel.localToWorldMatrix:Matrix4x4.TRS(feet,Quaternion.Euler(0,yaw,0),Vector3.one*scale);
            if(!personOnly){
                var back=frame.MultiplyPoint3x4(new Vector3(0,1.19f,-.65f));
                var front=frame.MultiplyPoint3x4(new Vector3(0,1.23f,.56f));
                var poll=frame.MultiplyPoint3x4(new Vector3(0,1.99f,.98f));
                var bit=posed&&horse.head?(horse.LeftBit+horse.RightBit)*.5f:
                    frame.MultiplyPoint3x4(new Vector3(0,1.805f,1.29f));
                hit.Test(MountPart.Horse,back,front,.405f*scale);
                hit.Test(MountPart.Horse,front,poll,.241f*scale);
                hit.Test(MountPart.Horse,poll,bit,.194f*scale);
                if(posed){
                    TestHorseLeg(ref hit,horse.frontLeft,scale);
                    TestHorseLeg(ref hit,horse.frontRight,scale);
                    TestHorseLeg(ref hit,horse.hindLeft,scale);
                    TestHorseLeg(ref hit,horse.hindRight,scale);
                }
            }
            var model=actor?.saddleBody;
            bool seated=model&&model.pelvis&&model.head&&model.gameObject.activeInHierarchy;
            var hip=seated?model.pelvis.position:frame.MultiplyPoint3x4(new Vector3(0,1.749f,.075f));
            var head=seated?model.head.position:hip+up*.665f;
            hit.Test(MountPart.Person,hip+up*.13f,head,.228f*scale);
            hit.Test(MountPart.Person,head,head+up*.10f,.173f*scale);
        }

        bool StrikeRider(int nation,Vector3 h0,Vector3 t0,Vector3 h1,Vector3 t1,Vector2 dir,
                         float damage,int kind,bool harmless,float first,Rider mark,bool fiery,int source){
            if(show.Riders.Count==0)return false;
            var sweep=new MountSweep(h0,t0,h1,t1,kind==1);
            var centre=(h0+t0+h1+t1)*.25f;
            float extent=Sqrt(Max(Max((h0-centre).sqrMagnitude,(t0-centre).sqrMagnitude),
                                  Max((h1-centre).sqrMagnitude,(t1-centre).sqrMagnitude)));
            Rider victim=null;
            var best=sweep;
            foreach(var r in show.Riders){
                if(!RiderValid(nation,r))continue;
                if(kind==0 && (r.mountedThreats>=ContactLimit(r) || r!=mark&&(r==encircled||r.footThreats>=ContactLimit(r))))continue;
                float scale=r.MountScale;
                float radius=extent+(r.InSaddle?1.95f:.45f)*scale;
                if((r.pos-Ground(centre)).sqrMagnitude>radius*radius||
                   stage>=3&&!paths.Clear(Ground(h0),r.pos))continue;
                var hit=sweep;
                TestRiderBody(ref hit,World(r.pos,.63f),r.yaw,scale,r.InSaddle,r);
                if(hit.part==MountPart.None||hit.order>=best.order||
                   Vector2.Dot(Ground(hit.point-h0),dir)>first)continue;
                best=hit;victim=r;
            }
            if(victim==null)return false;
            if(!harmless&&combat&&!paused&&!settled)
                DamageRider(nation,victim,in best,damage,kind,t1-t0,World(dir,0),fiery,source);
            return true;
        }

        static bool SpendVitality(Rider victim,MountPart part,float damage,float now,float fullGuard=.5f,bool shared=false){
            if(victim==null||victim.hp<=0||!(damage>0))return false;
            if(part==MountPart.Horse){
                if(victim.horseHp<=0||!shared&&victim.horseImmune>now)return false;
                victim.horseImmune=now+.43f;victim.horseHit=1;victim.mountNotice=2f;
                victim.horseHp=Max(0,victim.horseHp-damage);
                return true;
            }
            if(part!=MountPart.Person||!shared&&victim.immune>now)return false;
            victim.immune=now+.43f;victim.hit=1;
            // Guard is resistance, never a second HP bar. An unblocked
            // strike always wounds, even when the general is at full guard.
            float protection=victim.maxGuard<=0?0:Clamp01(victim.guard/victim.maxGuard)*Clamp(fullGuard,0,.75f);
            float wound=damage-Min(Max(0,victim.guard),damage*protection);
            victim.guard=Max(0,victim.guard-damage);
            victim.hp=Max(0,victim.hp-wound);
            return true;
        }

        bool DamageRider(int attacker,Rider victim,in MountSweep contact,float damage,int kind,Vector3 sweep,Vector3 incoming,bool fiery,int source=-1){
            // Morale and faction protection modify the hit once. Personal armour
            // applies only to the rider. Life-cycle transitions run after combat.
            if(!RiderValid(attacker,victim)||contact.part==MountPart.Horse&&!victim.InSaddle)return false;
            bool horsePart=contact.part==MountPart.Horse;
            float before=horsePart?victim.horseHp:victim.hp;
            damage=ArmyDamage(attacker,victim.faction,BoostedStrike(attacker,damage,contact.point,kind));
            // Only separate physical weapons in this same volley can share
            // recoil immunity. An earlier wound (or the horse) cannot open it.
            bool together=kind==0&&InWave(source,victim);
            int part=horsePart?1:2;
            if(!SpendVitality(victim,contact.part,damage,clock,Settings.Current.guardReduction,
                              together&&(ringParts&part)!=0))return false;
            if(together){ringParts|=part;ringHits++;ringBest=Max(ringBest,++ringLanded);}
            MarkHit(attacker,contact.point,before-(horsePart?victim.horseHp:victim.hp),kind,false);
            confirmedHits[attacker]++;
            show.Contact(contact.point,sweep,incoming,.625f,false,kind,fiery);
            horseContacts++;
            if(kind==2)mountedHits++;
            return true;
        }

        // A real parry intercepts the strike only when the guarded shaft is
        // reached before the horse or the rider. Never redirect a missed thrust.
        internal bool LanceDuel(Rider r,Rider enemy,Vector3 h0,Vector3 t0,Vector3 h1,Vector3 t1){
            if(!combat||settled||paused||!ReachableRider(r)||enemy!=r.duel||
               !RiderValid(r.faction,enemy)||!EnemyMount(r.faction,enemy))return false;
            if(stage>=3&&!paths.Clear(r.pos,enemy.pos))return false;
            if((t0-t1).sqrMagnitude>36 || (r.pos-enemy.pos).sqrMagnitude>81)return false;
            float scale=enemy.MountScale;
            var hit=new MountSweep(h0,t0,h1,t1,false);
            if(enemy.guarding&&enemy.guard>0&&enemy.duel==r&&enemy.tip!=Vector3.zero){
                var haft=enemy.blade+(enemy.blade-enemy.tip)*1.65f;
                hit.Test(MountPart.Shaft,haft,enemy.tip,.115f*scale);
            }
            TestRiderBody(ref hit,World(enemy.pos,.63f),enemy.yaw,scale,enemy.InSaddle,enemy);
            if(hit.part==MountPart.None)return false;
            if(hit.part==MountPart.Shaft){
                show.Contact(hit.point,t1-t0,t1-h1,.625f,true,2,r.Searing);
                blocks++;duelParries++;
                r.hit=Max(r.hit,.46f);
                return true;
            }
            if(DamageRider(r.faction,enemy,in hit,1.04f,2,t1-t0,t1-h1,r.Searing)){
                duelHits++;
                if(show.Capturing)Debug.Log($"[MountedHit] tick={tick} from={r.serial} to={enemy.serial} gap={(r.pos-enemy.pos).magnitude:F2} part={hit.part} hp={enemy.hp:F2} guard={enemy.guard:F2} horse={enemy.horseHp:F2}");
            }
            return true;
        }

#if UNITY_EDITOR
        public static void VerifyMountContact(){
            static void Check(bool ok,string name){
                if(!ok)throw new System.Exception("Mounted contact: "+name);
            }
            static MountPart Arrow(Vector3 start,Vector3 end,bool mounted=true,float scale=1){
                var hit=new MountSweep(start,start,end,end,true);
                TestRiderBody(ref hit,Vector3.zero,0,scale,mounted,null);
                return hit.part;
            }
            static MountPart Lance(float height,float shaft){
                var hit=new MountSweep(new Vector3(0,height,-3),new Vector3(0,height,-2),
                    new Vector3(0,height,.1f),new Vector3(0,height,1),false);
                hit.Test(MountPart.Shaft,new Vector3(-1,height,shaft),new Vector3(1,height,shaft),.115f);
                TestRiderBody(ref hit,Vector3.zero,0,1,true,null);
                return hit.part;
            }
            static MountPart Across(float height,bool mounted=true,float scale=1)=>
                Arrow(new Vector3(-4,height,0),new Vector3(4,height,0),mounted,scale);
            Check(Across(1.2f)==MountPart.Horse&&Across(2.12f)==MountPart.Person,"arrow height");
            Check(Across(1.75f*1.25f,true,1.25f)==MountPart.Person,"scaled saddle");
            Check(Across(1.2f,false)==MountPart.Person&&Across(2.1f,false)==MountPart.None,"dismounted height");
            Check(Across(3.4f)==MountPart.None&&Arrow(new Vector3(1,1.2f,0),new Vector3(2,1.2f,0))==MountPart.None,"miss");
            Check(Arrow(Vector3.up*3,Vector3.up*.2f)==MountPart.Person&&
                  Arrow(Vector3.up*.2f,Vector3.up*3)==MountPart.Horse,"first surface wins in either direction");
            Check(Lance(2.2f,-1.3f)==MountPart.Shaft&&Lance(2.2f,.8f)==MountPart.Person&&
                  Lance(1.18f,.8f)==MountPart.Horse,"shaft, torso and barrel contact order");
            var target=new Rider{hp=5,horseHp=4,guard=2,maxGuard=2};
            Check(!SpendVitality(target,MountPart.Shaft,9,1)&&target.guard==2&&target.hp==5&&target.horseHp==4,"parry");
            Check(SpendVitality(target,MountPart.Horse,1,1)&&target.horseHp==3&&
                  target.horseHit==1&&target.hp==5&&target.guard==2&&target.hit==0,"mount only");
            Check(!SpendVitality(target,MountPart.Horse,1,1.2f)&&target.horseHp==3,"mount immunity");
            Check(SpendVitality(target,MountPart.Person,1,1.2f)&&target.guard==1&&
                  target.hp==4.5f&&target.horseHp==3,"full resistance: both bars move");
            Check(!SpendVitality(target,MountPart.Person,5,1.3f)&&target.guard==1&&target.hp==4.5f,"rider immunity");
            Check(SpendVitality(target,MountPart.Person,1,2)&&target.hp==3.75f&&target.guard==0,"half resistance");
            Check(SpendVitality(target,MountPart.Person,1,2.5f)&&target.hp==2.75f&&target.guard==0,"no resistance");
            Check(SpendVitality(target,MountPart.Horse,20,2.6f)&&target.horseHp==0&&target.hp==2.75f,"mount falls first");
            Check(Network.UnityBattleSnapshot.Health(4.8f,1.1666667f)==5.6f&&
                  Network.UnityBattleSnapshot.Health(16,1.25f)==20&&
                  Network.UnityBattleSnapshot.Health(6,0)==6,"duration and legacy defaults");
            Check(!ReachableRider(target),"zero-HP mount awaits dismount");
            target.seat=SiegeDirector.SeatState.GettingUp;
            Check(!ReachableRider(target),"transition immunity");
            target.seat=SiegeDirector.SeatState.Infantry;
            Check(ReachableRider(target),"live dismounted commander");
            Check(SpendVitality(target,MountPart.Person,8,3)&&target.hp==0,"zero floor");
            Check(!ReachableRider(null)&&!ReachableRider(target)&&
                  !ReachableRider(new Rider{hp=2,horseHp=2,retired=true})&&
                  !ReachableRider(new Rider{hp=2,horseHp=2,preview=true})&&
                  !ReachableRider(new Rider{hp=2,horseHp=2,inside=true}),"invalid target");
        }
#endif
    }
}
