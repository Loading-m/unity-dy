using System.Collections.Generic;
using UnityEngine;
using Settings = Fenghuo.Game.Core.BattleSettings;
using static UnityEngine.Mathf;

namespace Fenghuo.Game.Presentation
{
    public sealed partial class SiegeDirector
    {
        // Riders have a life beyond the announcement. They keep fighting when the
        // camera returns to the overview, wheel around, and reform at the rear.
        internal sealed partial class Rider {
            public Vector2 velocity;
            // Store the role and the shortened viewer name separately from
            // the country. Changing the theme must never rewrite a nickname.
            public string title { get; private set; }
            string titleSuffix;
            public void Nameplate(string country,string suffix=null){
                if(suffix!=null)titleSuffix=suffix;
                if(titleSuffix!=null)title=country+titleSuffix;
            }
            public float hp,maxHP,guard,maxGuard,immune,hit;
            public bool retired,inside,sally,fireLance;
            internal RideEntry entry;
            internal bool WaitingEntry=>entry!=null&&entry.delay>0;
            public bool Searing=>fireLance&&hp>0&&!inside&&!retired&&(thrust>.28f||age<arrival&&run>.5f);
            public HoofTrack hooves;
            public Vector2 home,goal,pos;
            public Vector3 blade,tip;
            public float yaw,age,arrival,stay,thrust,run,rear,lean,route,dir;
            public int faction,index,stroke,mark=-1,serial,footThreats,mountedThreats;
            public Rider duel,paired,screen;
            public int pursuit=-1;
            public Rider rival;
            public Vector2 pursuitPoint,rangePoint;
            public float scoutAt,rangeAt,lastRange;
            public bool pursuing,covering,notClosing;
            public bool palaceOfficer,escort;
            // Set only in the Editor or an explicit exercise. Leave release
            // traffic free of visual diagnostics and identity fields.
            public string traceBody;
            public Vector4 art;
            public Matrix4x4 wardPose;
            public Vector2 passAxis;
            public float strikeAt=-10;
            public int exchanges;
            public float retargetAt,stalled,escapeUntil,postSide;
            public Vector2 escape;
            public bool commander,banner,preview,spent,parked,guarding;
            public MountedWarhorseRig horse;
            public MountedBodyRig saddleBody;
            public MarshalCloak cloak;
            public Mesh cloakBody;
            public float rigScale=1;
            public float MountScale=>Settings.Current.RiderStature*rigScale;
            public void ReleaseCloak(){
                cloak?.Dispose();
                cloak=null;cloakBody=null;
            }
            public void ReleaseRig(){
                ReleaseCloak();
                if(saddleBody)saddleBody.Release();
                saddleBody=null;
                if(horse)horse.Release();
                horse=null;
            }
        }
        readonly List<Rider> cavalry=new(42);
        int sortie;
        internal List<Rider> Riders=>cavalry;
        Transform mountedActors;
        void ClearRiders(){
            ClearSkills();ResetPalaceGuard();artHitNext=0;
            mounted?.ResetRigTrace();
            foreach(var r in cavalry){r.ReleaseCloak();ResetDuel(r);}
            cavalry.Clear();sortie=0;reserveLead=null;
            System.Array.Clear(entrySlots,0,entrySlots.Length);
            foreach(var horse in looseMounts)if(horse.horse)horse.horse.Release();
            looseMounts.Clear();
            // Disable all remaining skins before Unity defers destruction.
            if(!mountedActors)return;
            mountedActors.gameObject.SetActive(false);
            Destroy(mountedActors.gameObject);
            mountedActors=null;
        }
        bool mountError;
        bool BindHorse(Rider r){
            var catalog=mounted.ExternalCatalog;
            var body=r.commander?MarshalNations.Resolve(catalog,r.faction):MountedPikes.Resolve(r.faction);
            if(!catalog || !body || !catalog.warhorsePrefab ||
               !catalog.warhorsePrefab.TryGetComponent(out MountedWarhorseRig mount) ||
               !Settings.Current.marshalLance || !Settings.Current.marshalLanceMaterial){
                if(!mountError)Debug.LogError("[Warhorse] Missing calibrated rider, horse or lance. Check the selected MarshalNations or MountedPikes slot, ExternalModelCatalog and lance before building.");
                mountError=true;
                return false;
            }
            if(!mountedActors)mountedActors=new GameObject("MountedCommanders").transform;
            try{
                r.rigScale=Max(.2f,catalog.cavalryScale);
                r.saddleBody=Instantiate(body,mountedActors,false);
                r.horse=Instantiate(mount,mountedActors,false);
                var team=Settings.Current.Team(r.faction);
                r.saddleBody.Bind(team);
                r.horse.Bind(team,r.serial,r.commander ? (r.fireLance ? 2 : 1) : 0);
                r.horse.gameObject.SetActive(false);
                r.saddleBody.gameObject.SetActive(false);
                if(Application.isEditor||Exercising){
                    r.traceBody=body.name;
                    Debug.Log($"[MarshalBody] seated={body.name} faction={r.faction} serial={r.serial} horse={mount.name} commander={r.commander}");
                }
                return true;
            }catch(System.Exception error){
                r.ReleaseRig();
                Debug.LogError("[Warhorse] Failed to bind horse and rider. "+error.Message);
                return false;
            }
        }
        // Concurrent gifts may share the same order. Reserve separate assembly
        // positions, checking both waiting mounts and returning riders.
        Vector2 FreeStart(Vector2 origin,float limit,int id,bool projected=false,float route=0){
            float step=Max(Settings.Current.horseGap*1.24f,1.85f);
            Vector2 best=projected?legion.HorsePosition(origin,route):origin;
            float bestGap=-1;
            for(int i=0;i<52;i++){
                float side=(i+id)%2==0?1:-1;
                float x=origin.x+side*((i+1)/2)*step;
                if(Abs(x)>limit)continue;
                var candidate=new Vector2(x,origin.y);
                if(projected)candidate=legion.HorsePosition(candidate,route);
                float gap=float.PositiveInfinity;
                foreach(var peer in cavalry){
                    if(peer.hp<=0||peer.retired||peer.serial==id)continue;
                    gap=Min(gap,(candidate-peer.pos).sqrMagnitude);
                    if(!peer.parked)gap=Min(gap,(candidate-peer.home).sqrMagnitude);
                }
                if(gap>=step*step-.001f)return candidate;
                if(gap>bestGap){best=candidate;bestGap=gap;}
            }
            return best;
        }
        // Carry the same rider, horse, health and cloth through each landmark.
        // Change the route only. A rider on the bridge cannot reappear inside.
        void AdvanceCavalry(){
            foreach(var r in cavalry){
                if(r.hp<=0||r.retired)continue;
                ResetDuel(r);r.inside=false;r.mark=-1;
                r.rival=r.groundFoe=null;r.scoutAt=r.rangeAt=r.noContact=r.blockedFor=0;
                r.notClosing=false;r.failedStrokes=0;r.startedStroke=false;
                r.pursuit=-1;r.pursuing=r.covering=false;
                if(Area>=3&&r.entry==null)r.sally=false;
                r.goal=new Vector2(Clamp(r.route,-12,12),front-r.dir*2.3f);
                r.home=new Vector2(Clamp(r.route,-12,12),front-r.dir*9f);
                r.stalled=r.escapeUntil=r.retargetAt=0;
                r.arrival=r.age+Max(3,(r.goal-r.pos).magnitude/Max(2,Settings.Current.chargeSpeed));
                r.tip=Vector3.zero;r.parked=false;r.spent=false;
            }
        }
        static Vector2 Forward(float yaw)=>new(Sin(yaw*Deg2Rad),Cos(yaw*Deg2Rad));
        static float Yaw(Vector2 axis)=>Atan2(axis.x,axis.y)*Rad2Deg;
        static Vector3 HorseWorld(Vector2 pos)=>V(pos.x,.63f,pos.y);

        public bool FollowHorse(bool inCourtyard,out Vector3 p){
            Rider pick=null;
            foreach(var r in cavalry){
                if(r.inside||r.WaitingEntry||!r.InSaddle||r.hp<=0||r.retired||r.parked)continue;
                if((r.pos.y>16f)!=inCourtyard)continue;
                bool better=pick==null
                    || (r.commander && !pick.commander)
                    || (r.commander==pick.commander && r.index==0 && pick.index!=0);
                if(better)pick=r;
            }
            p=pick==null?Vector3.zero:HorseWorld(pick.pos)+Vector3.up*1.74f;
            if(pick?.duel!=null)
                p+=Vector3.ClampMagnitude((HorseWorld(pick.duel.pos)-HorseWorld(pick.pos))*.5f,1.84f);
            return pick!=null;
        }

        public Vector2 AvoidHorses(Vector2 at){
            Vector2 avoid=Vector2.zero;
            foreach(var r in cavalry){
                if(r.hp<=0||r.inside||r.WaitingEntry||r.retired)continue;
                Vector2 v=at-r.pos;
                if(v.sqrMagnitude>25)continue;
                var axis=Forward(r.yaw);
                float along=Vector2.Dot(axis,v);
                float scale=Clamp(r.MountScale,.72f,1.65f);
                float lead=Clamp(Vector2.Dot(r.velocity,axis)*.33f,0,2.45f);
                if(along>.7f*scale && along<.7f*scale+lead){
                    var side=new Vector2(axis.y,-axis.x);
                    float lateral=Vector2.Dot(side,v);
                    avoid+=side*(lateral<0?-1:1)*Max(0,1.13f*scale-Abs(lateral))*Min(2.8f,lead*2);
                }
                if(r.InSaddle)v-=axis*Clamp(along,-.51f*scale,.62f*scale);
                float d=v.magnitude;
                float width=(r.InSaddle?.53f:.29f)+.44f*scale;
                if(d<width)avoid+=(d>.01f?v/d:new Vector2(axis.y,-axis.x))*((width-d)*7);
            }
            return avoid;
        }

        void Charge(Cue q){
            if(legion==null||q.fired||q.data.giftCount<=0)return;
            q.fired=true;
            bool general=q.Type=="GeneralEntrance",inside=q.z>16;
            int rows=q.x==0?1:0;
            if(Breaching){q.x=q.faction%2==0?-6.9f:6.9f;rows=0;}
            if(ramming&&Abs(q.x)<2){q.x=q.faction%2==0?-5.1f:5.1f;rows=0;}
            float z=q.z-q.dir*2.58f;
            bool royal=inside&&front>45;
            bool campaign=state?.Campaign==true;
            float start=campaign&&!q.preview?legion.Camp(q.faction).y:
                inside?(q.dir>0?Max(20.45f,z-16):Min(royal?94.3f:54.3f,z+16)):q.dir>0?z-16:10.1f;
            if(royal&&q.dir<0)z=92.7f;
            for(int i=0;i<=rows*2;i++){
                int row=(i+1)/2;
                float side=i%2==1?-1:1;
                int id=++sortie;
                float x=q.x+side*row*Max(Settings.Current.wedge,Settings.Current.horseGap);
                bool captain=general&&i==0;
                float flank=royal&&q.dir<0?Sign(x)*7.6f:0;
                var muster=new Vector2(x+flank,Clamp(start-q.dir*row*1.57f,inside?2:-71,inside?(royal?94.5f:54.5f):10.1f));
                if(campaign&&!q.preview){
                    muster.x=legion.Camp(q.faction).x+side*row*2.36f;
                    if(!inside&&q.dir<0)muster.y=10.18f;
                }
                var home=FreeStart(muster,inside?24.7f:14,id,true,q.x);
                var goal=legion.HorsePosition(new Vector2(x+(home.x-muster.x)*.76f,z-q.dir*row*1.08f),q.x);
                var r=new Rider {faction=q.faction,home=home,pos=home,goal=goal,dir=q.dir,route=q.x,
                    arrival=q.hit+row*.19f,stay=Settings.Current.mountedMelee+row*.14f,
                    serial=id,yaw=Yaw(goal-home),commander=captain,banner=captain,escort=general&&!captain,
                    preview=q.preview,index=i,stroke=-1,fireLance=captain&&q.data.giftName=="跑车"};
                // Once the outer line has fallen, new defending gifts muster behind the gate.
                if(!inside&&campaign&&r.dir<0&&!ramming&&!q.preview){
                    r.sally=true;
                    r.pos=new Vector2(home.x<0?-11:11,20.36f+row*2.5f+(i%2)*1.42f);
                    r.yaw=180;
                    r.arrival=Max(r.arrival,(r.goal-r.pos).magnitude/Max(2,Settings.Current.chargeSpeed)+1);
                }
                if(ramming&&r.dir<0){
                    r.inside=true;
                    r.pos=FreeStart(new Vector2(x,23.4f+row*1.37f),18,id);
                }
                float company=captain?(state?.marshalHealthScale??1):(state?.troopHealthScale??1);
                r.maxHP=r.hp=Network.UnityBattleSnapshot.Health(captain?Settings.Current.commanderHP:5.2f,company);
                r.maxHorseHp=r.horseHp=Network.UnityBattleSnapshot.Health(captain?Settings.Current.marshalHorseHP:Settings.Current.escortHorseHP,state?.horseHealthScale??1);
                r.maxGuard=r.guard=Network.UnityBattleSnapshot.Health(captain?Settings.Current.commanderGuard:1.2f,company);
                var nick=ShortName(q.data.nickname,5);
                r.Nameplate(q.nation,(state?.Campaign==true?(q.dir<0?"守":"攻"):"将")+" · "+nick);
                if(!BindHorse(r))return;
                if(campaign&&!q.preview&&!r.inside)
                    PrepareRide(r,q,q.routeLane,i);
                if(captain&&(Application.isEditor||Exercising))Debug.Log($"[Marshal] serial={r.serial} faction={r.faction} gift={(state?.exercise==true?q.data.giftName:"marshal")} hp={r.hp} guard={r.guard}");
                if(i==0)q.captain=r;
                for(int j=cavalry.Count-1;j>=0;j--){
                    var old=cavalry[j];
                    if(old.parked&&!old.commander&&(old.home-home).sqrMagnitude<1.2f){old.retired=true;old.ReleaseRig();cavalry.RemoveAt(j);}
                }
                cavalry.Add(r);
            }
        }

        // Predict the nearest pass before two mounts overlap. Head-on pairs
        // each bear right. For a parallel pass keep the existing lateral order.
        Vector2 HorseTraffic(Rider r,Vector2 velocity){
            Vector2 result=Vector2.zero;
            Vector2 heading=Forward(r.yaw);
            Vector2 right=new Vector2(heading.y,-heading.x);
            foreach(var other in cavalry){
                if(other==r||other.hp<=0||other.inside||other.retired||other.Changing)continue;
                Vector2 delta=other.pos-r.pos;
                if(delta.sqrMagnitude>100)continue;
                Vector2 relative=velocity-other.velocity;
                float gap=Settings.Current.horseGap*Clamp((r.MountScale+other.MountScale)*.5f,.8f,1.55f);
                float distance=delta.magnitude;
                float across=Vector2.Dot(delta,right);
                float side=Abs(across)>.12f?-Sign(across):1;
                if(distance<gap){
                    Vector2 away=distance>.01f?-delta/distance:right*(r.serial<other.serial?1:-1);
                    result+=away*((gap-distance)*6f);
                }
                if(other==r.duel)continue; // The pass already has a chosen side.
                if(Vector2.Dot(delta,heading)<0 || relative.sqrMagnitude<.05f)continue;
                float eta=Vector2.Dot(delta,relative)/relative.sqrMagnitude;
                if(eta<=0||eta>.68f)continue;
                Vector2 miss=delta-relative*eta;
                if(miss.sqrMagnitude>gap*gap)continue;
                float urgency=1-Clamp01(miss.magnitude/gap);
                result+=right*(side*urgency*(1.9f+3.8f*(.68f-eta)));
                if(distance<gap+1.5f)
                    result-=heading*(Max(0,Vector2.Dot(velocity,heading))*urgency*.72f);
            }
            return Vector2.ClampMagnitude(result,5.4f);
        }

        // Keep a clear aisle for the ram. Riders disperse in several files,
        // instead of stacking at a single point next to its crew.
        Vector2 RamPost(Rider r){
            if(r.postSide==0)r.postSide=Abs(r.pos.x)>.35f?Sign(r.pos.x):r.serial%2==0?1:-1;
            int rank=0;
            foreach(var other in cavalry){
                if(other==r)break;
                if(other.dir>0&&other.hp>0&&other.postSide==r.postSide)rank++;
            }
            return new Vector2(r.postSide*(5.2f+2.51f*(rank%4)),Max(-27,-3.6f-3.35f*(rank/4)));
        }

        void Ride(Rider r,float dt){
            if(dt<=0)return;
            var cfg=Settings.Current;
            r.hit=MoveTowards(r.hit,0,dt*3.85f);
            r.age+=dt;
            r.pursuing=r.covering=false;
            if(r.entry!=null){FollowPassage(r,dt);return;}
            if(r.sally){
                r.run=MoveTowards(r.run,1,dt*3);
                r.pos.y-=dt*Min(5.1f,cfg.chargeSpeed)*r.run;
                if(r.pos.y<=10.19f)r.sally=false;
                return;
            }
            float t=r.age-r.arrival;
            if(r.duel!=null||r.screen!=null){
                RideDuel(r,dt);
                return;
            }
            int stroke=0;
            float thrust=0;
            Vector2 start=r.pos;
            bool yielding=(ramming||Clearing&&emptyTime>0)&&r.dir>0;
            bool melee=Marching||t<r.stay||(r.commander||Clearing&&r.dir<0)&&!r.preview;
            bool charging=t<0&&!yielding;
            bool returning=!melee&&!yielding;
            float begin=r.commander?1.01f:.16f;
            r.rear=r.commander&&charging?Sin(PI*Clamp01(r.age/1.14f))*.94f:0;
            if(!yielding)r.postSide=0;
            if(!returning)r.parked=false;

            // Target reservations are shared with foot soldiers. Refresh the
            // target position each frame but do not spin towards a different
            // opponent in the middle of a thrust.
            bool target=false;
            Vector2 enemy=default;
            r.groundFoe=null;
            if(!yielding&&t>=-.65f&&r.age>=r.escapeUntil&&(!returning||!r.preview)){
                bool acquire=r.age>=r.retargetAt&&(r.thrust<.52f||r.mark<0);
                float scan=returning?4.24f:r.commander?11f:6.45f;
                target=legion.MountedContact(r,scan,acquire,out enemy);
                if(acquire)r.retargetAt=r.age+cfg.mountedRetarget*(.91f+.17f*Rand(r.serial));
                if(returning&&target&&(start-enemy).sqrMagnitude>18){
                    legion.ReleaseMark(r);target=false;
                }
                if(!target&&!r.preview){
                    r.groundFoe=legion.NearMarshal(r,returning?4.24f:12,false);
                    if(r.groundFoe!=null){target=true;enemy=r.groundFoe.pos;}
                }
                // Escorts keep their timed withdrawal. Defend an interception
                // on the way back or at camp, without chasing across the map.
                if(returning&&target){
                    r.stay=t+1.6f;melee=true;returning=false;r.parked=false;
                }
            }else if(r.mark>=0)legion.ReleaseMark(r);
            Vector2 goal;
            if(yielding){
                goal=RamPost(r);
                if(start.y>-5&&Abs(start.x)<4.3f)
                    goal=new Vector2(r.postSide*5.2f,start.y);
            }
            else if(returning)goal=r.home;
            else if(charging)goal=r.goal;
            else if(target)goal=enemy;
            else if(!r.preview&&!Marching&&!AtGate&&legion.Pursue(r,out goal)){
                r.pursuitPoint=goal;
                r.pursuing=!r.covering;
            }
            else goal=r.preview?r.goal:legion.MountedPost(r);
            // A route can bend around the gate or a tent. Approach the first
            // waypoint at travelling pace; it is not the end of the charge.
            Vector2 destination=goal;
            bool fightingHere=target&&!charging;
            if(!fightingHere)goal=legion.HorseReturn(start,goal);
            Vector2 delta=goal-start;
            float distance=delta.magnitude;
            Vector2 axis=distance>.01f?delta/distance:Forward(r.yaw);
            Vector2 desired=Vector2.zero;
            float reach=2.48f*r.MountScale;
            if(charging){
                float remaining=distance+(destination-goal).magnitude;
                float speed=Min(cfg.chargeSpeed,remaining/Max(.32f,-t-.31f));
                desired=axis*(speed*Ease((r.age-begin)/.42f));
                if(target||r.preview)thrust=Ease((t+.78f)/.74f);
            }else if(fightingHere){
                float advance=Clamp((distance-reach)*1.93f,-1.02f,2.91f);
                float orbit=Sin(t*2.21f+r.serial)*.46f;
                desired=axis*advance+new Vector2(axis.y,-axis.x)*orbit;
            }else{
                if(returning&&(r.home-start).sqrMagnitude<.23f)r.parked=true;
                float speed=yielding?5.6f:returning?4.76f:
                    r.pursuing||Marching?Min(cfg.chargeSpeed,4.96f):2.52f;
                float remaining=r.pursuing&&(destination-goal).sqrMagnitude<.04f?
                    Max(0,distance-Min(reach,3.2f)):distance;
                if(!r.parked&&remaining>.28f)desired=axis*Min(speed,remaining*2.6f);
            }

            // The same steering pass runs while charging, fighting, yielding
            // or returning. Replacing a world-space lerp keeps detours intact.
            Vector2 travel=desired.sqrMagnitude>.04f?desired.normalized:axis;
            Vector2 steer=HorseTraffic(r,desired);
            if(legion.HorseAvoidance(start,travel,goal,out var avoidance))steer+=avoidance;
            bool escaping=r.age<r.escapeUntil;
            if(escaping)desired=2.8f*r.escape;
            Vector2 velocity=desired+Vector2.ClampMagnitude(steer,4.8f);
            if(charging&&r.age<begin)velocity=Vector2.zero;
            bool facingEnemy=fightingHere&&!escaping&&distance<reach+1.6f;
            float heading=facingEnemy?Yaw(axis):velocity.sqrMagnitude>.15f?Yaw(velocity):
                r.parked||yielding||!target&&!charging&&distance<.52f?(r.dir>0?0:180):r.yaw;
            float turn=DeltaAngle(r.yaw,heading);
            r.yaw=MoveTowardsAngle(r.yaw,heading,dt*(charging?104:yielding?164:128));
            if(!facingEnemy){
                // A turn has a radius. Brake and pivot before running back.
                float alignment=Clamp01(Vector2.Dot(Forward(r.yaw),velocity.normalized));
                velocity=Forward(r.yaw)*(Min(velocity.magnitude,cfg.chargeSpeed)*alignment);
            }else velocity=Vector2.ClampMagnitude(velocity,3.15f);
            velocity=Vector2.MoveTowards(r.velocity,velocity,dt*19);
            r.pos=legion.HorsePosition(start+velocity*dt,r.route);
            r.velocity=Vector2.ClampMagnitude((r.pos-start)/dt,cfg.chargeSpeed);

            // After a sustained blockage back out on a diagonal, then replan.
            if(!escaping&&!facingEnemy&&desired.sqrMagnitude>1&&Abs(turn)<70&&Vector2.Dot(r.velocity,travel)<.32f){
                r.stalled+=dt;
                if(r.stalled>.64f){
                    Vector2 side=new Vector2(travel.y,-travel.x)*(r.serial%2==0?1:-1);
                    if((legion.HorsePosition(start+side*2,r.route)-start).sqrMagnitude<2)side=-side;
                    r.escape=(side-.22f*travel).normalized;
                    r.escapeUntil=r.age+1.04f;r.stalled=0;
                    if(r.mark>=0)legion.ReleaseMark(r);
                }
            }else r.stalled=0;

            if(t>=0&&melee&&!yielding&&!escaping){
                float beat=1.58f+.08f*r.index;
                stroke=FloorToInt((t+.86f)/beat);
                float phase=Repeat(t+.86f,beat);
                if((target&&Abs(DeltaAngle(r.yaw,Yaw(axis)))<38&&distance<reach+1.2f)||r.preview&&t<.45f){
                    float windup=Ease((phase-.10f)/.22f)*(1f-Ease((phase-.34f)/.12f));
                    float punch=Ease((phase-.34f)/.24f)*(1f-Ease((phase-.82f)/.32f));
                    thrust=punch-.28f*windup;
                }
            }
            float run=Clamp01(r.velocity.magnitude/3.8f);
            r.lean=MoveTowards(r.lean,Clamp(-turn*.14f,-9,9)*run,dt*28f);
            r.run=MoveTowards(r.run,run,dt*5.5f);
            r.thrust=MoveTowards(r.thrust,thrust,dt*7.5f);
            float extension=Clamp01(r.thrust);
            r.art=new Vector4(8*extension,Clamp((r.MountScale-1)*9-1,-3,3)*extension,
                -9*r.thrust,.025f*extension);
            if(r.stroke!=stroke){r.stroke=stroke;r.spent=false;}
        }

        void AdvanceRiders(float dt){
            // Pausing stops even a pending seat change or an escort timeout.
            // Keep drawing held gear and standards every frame in DrawRiders.
            if(dt<=0||paused)return;
            // Commanders fight until HP reaches zero. Only escorts and preview actors withdraw.
            for(int i=cavalry.Count-1;i>=0;i--){
                Rider r=cavalry[i];
                r.groundNotice=Max(0,r.groundNotice-dt);
                r.mountNotice=Max(0,r.mountNotice-dt);
                r.horseHit=MoveTowards(r.horseHit,0,dt*4);
                if(!r.preview&&!r.Changing&&!r.retired && (r.hp<=0||r.InSaddle&&r.horseHp<=0)){
                    LeaveSaddle(r,true);
                }
                if(r.Changing||r.OnFoot)continue;
                if(Finished&&!r.preview&&r.hp>0)continue;
                if(r.hp<=0||(!r.inside&&!r.sally&&!Marching&&r.duel==null&&r.screen==null&&!(Clearing&&r.dir<0)&&(!r.commander||r.preview)&&((r.parked&&r.age>r.arrival+r.stay+8.5f)||r.age>r.arrival+r.stay+17))){
                    ResetDuel(r);
                    if(r.hp>0)r.ReleaseRig(); // Dead riders belong to the casualty queue.
                    else r.ReleaseCloak();
                    r.retired=true;
                    cavalry.RemoveAt(i);continue;
                }
            }
            if(!Finished)PairRiders();
            for(int i=cavalry.Count-1;i>=0;i--){
                Rider r=cavalry[i];
                // Let a committed step-off, fall or recovery finish visually
                // behind the result. Never start another engagement or march.
                if(Finished&&!r.preview&&!r.Changing)continue;
                if(r.inside){r.age+=dt;continue;}
                if(Performing(r)&&!r.Changing)continue;
                if(r.Changing){
                    TickSeparation(r,dt);
                    if(r.retired)cavalry.RemoveAt(i);
                }else if(r.OnFoot)MarchOnFoot(r,dt);
                else{
                    Ride(r,dt);
                    ConsiderDismount(r,dt);
                }
            }
        }

        void DrawRiders(float dt){
            if(legion==null)return;
            AdvanceArts(dt);
            AdvanceRiders(dt);
            // Riderless mounts have no combat role. A verdict stops combat,
            // not a retreat already in progress. A pause holds the whole shot.
            ReturnHorses(paused?0:dt);
            for(int group=0;group<8;group++){
                mounted.SetGroup(group%4,group>=4);
                legion.DrawFallenRiders(mounted,group);
                foreach(var r in cavalry){
                    if(r.inside||r.retired||group!=r.faction+(r.commander?4:0))continue;
                    var p=HorseWorld(r.pos);
                    float cloakDt=Finished&&!r.preview&&!r.Changing?0:dt;
                    if(r.WaitingEntry)continue;
                    if(r.entry!=null&&r.entry.walkingOut){
                        JoinMount(r,cloakDt);
                        continue;
                    }
                    if(!r.InSaddle){
                        mounted.FootActor(r,cloakDt);
                        if(Performing(r))ResolveArt(r,mounted.LanceBase,mounted.LanceTip);
                        else if(r.OnFoot&&r.hp>0)ResolveFootStrike(r,mounted.LanceBase,mounted.LanceTip);
                        continue;
                    }
                    mounted.Horse(p,r.yaw,clock,r.run,r.rear+.15f*Max(r.hit,r.horseHit),r.thrust,
                        r.banner,r.commander,r.index,quality,0,r.lean,r,cloakDt);
                    if(dt>0&&!r.inside&&r.horse&&r.horse.gameObject.activeInHierarchy&&!Finished){
                        r.hooves.Sample(r.horse,cloakDt,feedback);
                        if(r.Searing)feedback.Trail(mounted.LanceTip,mounted.LanceTip-mounted.LanceBase,
                            .99f+.28f*r.thrust,Repeat(r.serial*.618034f,1));
                    }
                    if(Performing(r))ResolveArt(r,mounted.LanceBase,mounted.LanceTip);
                    else if(dt>0)ResolveLance(r,mounted.LanceBase,mounted.LanceTip);
                }
                mounted.Draw(group%4,group>=4);
            }
        }

        void ResolveLance(Rider r,Vector3 h,Vector3 tip){
            if(!r.inside&&r.hp>0&&r.thrust>.61f&&!r.spent&&r.tip!=Vector3.zero&&!Finished&&!paused){
                if(r.duel!=null){
                    if(legion.EnemyMount(r.faction,r.duel))
                        r.spent=legion.LanceDuel(r,r.duel,r.blade,r.tip,h,tip);
                }else if(r.screen==null&&(r.mark>=0||r.groundFoe!=null))
                    r.spent=legion.Lance(r.faction,r.blade,r.tip,h,tip,r.preview,r.mark,r.Searing,r.groundFoe);
                if(r.spent){
                    r.noContact=r.blockedFor=0;r.startedStroke=false;r.failedStrokes=0;
                    shake=Max(shake,.067f);
                    // Only a moving mount kicks up dirt, never the remote lance tip.
                    float speed=r.velocity.magnitude;
                    if(speed>2.18f&&r.horse&&!r.preview){
                        var origin=HorseWorld(r.pos);
                        var axis=r.velocity/speed;
                        feedback.Dislodge(origin,V(axis.x,0,axis.y),SmoothStep(.42f,1.13f,InverseLerp(2.18f,7.3f,speed)));
                    }
                }
            }
            r.blade=h;r.tip=tip;
        }
        void Cavalry(Cue q){
            if(q.captain==null||q.captain.inside||q.captain.hp<=0){Focus=0;return;}
            var r=q.captain;
            if(r.WaitingEntry){Focus=0;return;}
            Focus=Ease(q.age/.53f)*Ease((q.span-q.age)/.93f);
            Facing=q.dir;IsMarshal=r.commander;
            var p=HorseWorld(r.pos);
            Vector2 axis=Forward(r.yaw);
            Vector3 trail=V(-axis.x,0,-axis.y);
            FocusPoint=p+Vector3.up*(r.InSaddle?1.81f:1.12f)+trail*(r.commander?.13f:.86f);
            if(r.entry!=null&&r.entry.walkingOut){
                // Before the actor is under the lintel his foot matrix has
                // not been posed. Never chase the world origin for one frame.
                var e=r.entry;
                Vector3 body=e.elapsed<=CurtainLead||r.footFrame.m33==0?
                    HorseWorld(e.mouth)+Vector3.up*1.29f:(Vector3)r.footFrame.GetColumn(3)+Vector3.up*.35f;
                var saddle=HorseWorld(e.horse)+Vector3.up*1.62f;
                FocusPoint=Vector3.Lerp(saddle,body,.68f-.41f*Ease((e.elapsed-e.stirrup)/1.16f));
                Facing=-1;
                return;
            }
            if(r.sally&&r.pos.y>10&&r.pos.y<19.7f){Focus=0;return;}
            var color=q.data.giftName=="跑车"?ember:gold;
            if(r.commander){
                if(q.age<1.36f)Impact(p,q.age,2.91f,color);
                for(int i=0;i<14;i++){
                    var a=p+FieldMesh.Radial(i*PI/7+clock)*1.54f;
                    light.Line(a,a+Vector3.up*(.22f+Rand(i)*.5f)+trail*(1+r.run*3),.075f,Alpha(color,Focus*.9f),0);
                }
            }
        }
    }
}
