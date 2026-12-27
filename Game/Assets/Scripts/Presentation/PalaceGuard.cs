using UnityEngine;
using Fenghuo.Game.Network;
using Fenghuo.Game.SceneBuilder;
using Settings=Fenghuo.Game.Core.BattleSettings;
using static UnityEngine.Mathf;

namespace Fenghuo.Game.Presentation
{
    public sealed partial class SiegeDirector
    {
        // A slot belongs to a particular screen, not to the current roster size.
        // Once released its actual actor owns the health and casualty lifecycle.
        // This makes repeated snapshots, gifts and changing strength idempotent.
        sealed class CourtOfficer {
            internal int nation,door;
            internal float delay;
            internal bool fielded,reportedMissing;
            internal Rider actor;
        }
        readonly CourtOfficer[] officers=new CourtOfficer[3];
        BattlefieldScenes court;
        float courtTime=-1;
        bool courtCalled;
        const string PalaceTitle="殿前主将";
        bool courtSignal;
        const float Descent=3.97f;
        const float EntryZ=105.39f,BottomZ=94.32f;
        internal int ArrivingGuards {
            get {
                int count=0;
                foreach(var o in officers)if(o!=null&&!o.fielded)count++;
                return count;
            }
        }
        internal int GuardAtArms {
            get {
                int count=0;
                foreach(var o in officers)if(o!=null&&(!o.fielded||o.actor!=null&&o.actor.hp>0&&!o.actor.retired))count++;
                return count;
            }
        }
        internal int PendingLeaders(string id){
            int k=Faction(id),n=0;
            // A living rider changing seat or moving through the side gate is
            // already in ArmyStatus. Only those held behind a door remain here.
            foreach(var r in cavalry)if(r.faction==k&&(r.inside||r.WaitingEntry)&&!r.retired&&!r.preview&&r.hp>0)n++;
            foreach(var o in officers)if(o!=null&&o.nation==k&&!o.fielded)n++;
            return n;
        }
        void ResetPalaceGuard(){
            for(int i=0;i<officers.Length;i++){
                var o=officers[i];
                if(o!=null&&!o.fielded)o.actor?.ReleaseRig();
                officers[i]=null;
                if(court)court.OpenScreen(i,0);
            }
            courtTime=-1;courtCalled=courtSignal=false;
        }
        static int GuardTeams(UnityBattleSnapshot snap,System.Span<int> teams){
            if(!snap.Campaign||snap.nations==null||snap.settled)return 0;
            int count=0;
            for(int i=0;i<snap.nations.Length&&i<4;i++){
                var n=snap.nations[i];
                if(n?.side!="Defender"||n.id is not ("Qi" or "Chu" or "Yan" or "Zhao"))continue;
                int country=Faction(n.id);
                bool seen=false;
                for(int k=0;k<count;k++)seen|=teams[k]==country;
                if(!seen&&count<3)teams[count++]=country;
            }
            return count;
        }
        // One defender uses the centre. A pair enters abreast through the
        // side bays. With three nations, open the centre and then both wings.
        static int GuardDoor(int n,int i)=>n==2?2*i:i==0?1:i==1?0:2;
        void MusterPalaceGuard(UnityBattleSnapshot snap){
            if(courtCalled||Area!=4||snap.phase is not ("Fighting" or "FinalBattle"))return;
            System.Span<int> teams=stackalloc int[4];
            int n=GuardTeams(snap,teams);
            if(n==0)return;
            if(!court)court=GetComponent<BattlefieldScenes>();
            float interval=Clamp(Settings.Current.palaceInterval,.28f,2.4f);
            for(int i=0;i<n;i++){
                int door=GuardDoor(n,i);
                officers[door]=new CourtOfficer {nation=teams[i],door=door,delay=.42f+interval*i};
            }
            courtCalled=true;
            Debug.Log($"[Palace] committed left={officers[0]?.nation??-1} centre={officers[1]?.nation??-1} right={officers[2]?.nation??-1} teams={n}");
        }
        // Same treads as the existing hall, 9 courses at 0.529 m intervals.
        // Use the individual step top for boots, a continuous track for hips.
        internal static float StairTread(float z){
            float d=(z-97.232f)/.529f;
            int level=Clamp(FloorToInt(d)+1,0,9);
            return level==0?.63f:level==9?2.693f:.853f+(level-1)*.23f;
        }
        static float StairTrack(float z)=>Lerp(.63f,2.693f,InverseLerp(96.962f,101.723f,z));
        static Vector2 PathOfOfficer(int door,float u){
            float z=Lerp(EntryZ,BottomZ,u);
            // Pass between the existing railings. At the foot, the wings
            // split wide and the middle officer passes east of the plinth.
            float shoulder=SmoothStep(0,1,InverseLerp(104.1f,102.27f,z));
            float part=SmoothStep(0,1,InverseLerp(98.46f,94.43f,z));
            int sign=door-1;
            float x=sign*Lerp(BattlefieldScenes.PalaceBay,2.34f,shoulder);
            return new Vector2(Lerp(x,sign==0?1.88f:sign*5.72f,part),z);
        }
        Rider DrawOfficer(CourtOfficer o){
            var catalog=mounted.ExternalCatalog;
            var body=MarshalNations.Resolve(catalog,o.nation);
            if(!body)
                return null;
            var cfg=Settings.Current;
            float scale=state.marshalHealthScale;
            float hp=UnityBattleSnapshot.Health(cfg.palaceGeneralHP,scale);
            float guard=UnityBattleSnapshot.Health(cfg.palaceResolve,scale);
            var team=System.Array.Find(state.nations,n=>n!=null&&Faction(n.id)==o.nation);
            var r=new Rider{faction=o.nation,serial=++sortie,index=o.door,commander=true,palaceOfficer=true,seat=SeatState.Infantry,
                dir=-1,side=o.door==0?-1:1,
                home=PathOfOfficer(o.door,1),pos=PathOfOfficer(o.door,0),goal=new Vector2((o.door-1)*7,87.9f),
                yaw=180,off=1,age=1,hp=hp,maxHP=hp,guard=guard,maxGuard=guard,stroke=-1,
                rigScale=Max(.2f,catalog.cavalryScale)};
            r.Nameplate(team.shortName," · "+PalaceTitle);
            if(!mountedActors)mountedActors=new GameObject("MountedCommanders").transform;
            r.saddleBody=Instantiate(body,mountedActors,false);
            r.saddleBody.Bind(cfg.Team(o.nation));
            if(Application.isEditor||Exercising)r.traceBody=body.name;
            r.saddleBody.name=PalaceTitle;
            if(!courtSignal){courtSignal=true;Play("CourtArmy",.93f);}
            if(Application.isEditor||Exercising)Debug.Log($"[Palace] screen={o.door} serial={r.serial} {r.title} hp={r.hp:F1} guard={r.guard:F1}");
            return r;
        }
        internal float PalaceLens=>courtTime<0||Finished||Area!=4?0:
            SmoothStep(0,1,InverseLerp(0,1.28f,courtTime))*(1-SmoothStep(0,1,InverseLerp(5.26f,7.48f,courtTime)));
        internal float CourtShotProgress=>SmoothStep(0,1,InverseLerp(1.48f,6.22f,courtTime));
        void AdvancePalaceGuard(float dt){
            if(!courtCalled||Area!=4)return;
            if(courtTime<0){
                // Reserve all configured nations before the march, but trigger
                // only on a physical arrival, never on a camera or timer cue.
                if(!fighting||paused||Finished||!legion||
                   !(ArrivalReady||legion.RoyalContact()))return;
                Debug.Log("[Palace] attacking vanguard reached the courtyard");
                courtTime=0;
            }
            if(!fighting||paused||Finished)dt=0;
            courtTime+=dt;
            foreach(var o in officers){
                if(o==null||o.fielded)continue;
                float local=courtTime-o.delay;
                if(local<0)continue;
                if(court)court.OpenScreen(o.door,SmoothStep(0,1,InverseLerp(0,.75f,local)));
                if(local<.69f)continue;
                var r=o.actor??=DrawOfficer(o);
                if(r==null){
                    // A failed bind is not an arrival or a casualty. Keep the
                    // reservation and never start an undefended capture timer.
                    if(!o.reportedMissing)Debug.LogError($"[Palace] missing approved marshal rig for country {o.nation}");
                    o.reportedMissing=true;
                    continue;
                }
                float u=Clamp01((local-.69f)/Descent);
                Vector2 p=PathOfOfficer(o.door,u);
                Vector2 next=PathOfOfficer(o.door,Min(1,u+.014f));
                Vector2 prev=PathOfOfficer(o.door,Max(0,u-.014f));
                float scale=r.MountScale;
                float travel=Vector2.Distance(p,r.pos);
                r.stride=Repeat(r.stride+2*PI*travel/Max(.3f,scale*r.saddleBody.FootStride),2*PI);
                r.footSpeed=SmoothStep(0,.9f,InverseLerp(0,.07f,u));
                r.yaw=Yaw((next-prev).normalized);
                r.velocity=(next-prev).normalized*(EntryZ-BottomZ)/Descent;
                r.pos=p;
                if(u>=1){
                    // The same rig enters the field. It can immediately be
                    // targeted by blades, arrows and riders and can die normally.
                    o.fielded=true;
                    r.nextThrust=r.age+.23f;
                    r.footFrame=Standing(r);
                    cavalry.Add(r);
                    Debug.Log($"[Palace] fielded door={o.door} serial={r.serial} at={r.pos}");
                    continue;
                }
                float grade=StairTrack(p.y);
                float step=SmoothStep(0,1,InverseLerp(102.47f,101.18f,p.y))*SmoothStep(0,1,InverseLerp(96.28f,97.5f,p.y));
                r.footFrame=Matrix4x4.TRS(V(p.x,grade+scale*r.saddleBody.FootHeight-.133f*step,p.y),
                    Quaternion.Euler(0,r.yaw,0),Vector3.one*scale);
                mounted.SetGroup(r.faction,true);
                mounted.FootActor(r,dt,grade,true);
            }
        }
#if UNITY_EDITOR
        public static void VerifyPalace(){
            void Check(bool valid,string reason){if(!valid)throw new System.Exception("[Palace] "+reason);}
            var snap=new UnityBattleSnapshot{mode="OneSiegeThree",nations=new UnityNationState[4]};
            System.Span<int> teams=stackalloc int[4];
            string[] ids={"Zhao","Yan","Qi","Chu"};
            for(int n=0;n<4;n++)snap.nations[n]=new UnityNationState{id=ids[n],side="Attacker"};
            Check(GuardTeams(snap,teams)==0,"no defending role");
            for(int count=1;count<=3;count++){
                snap.nations[count].side="Defender";
                Check(GuardTeams(snap,teams)==count,"one officer per configured country");
                int doors=0;
                for(int k=0;k<count;k++){
                    Check(teams[k]==Faction(ids[k+1]),"stable country id");
                    doors|=1<<GuardDoor(count,k);
                }
                Check(doors==(count==1?2:count==2?5:7),"door selection");
                snap.nations[count].activePlayers=25;
                Check(GuardTeams(snap,teams)==count,"viewers do not multiply the default guard");
            }
            snap.nations[3].id=ids[1];
            Check(GuardTeams(snap,teams)==2,"duplicate guard rejected");
            snap.settled=true;
            Check(GuardTeams(snap,teams)==0,"settled");
            for(int j=0;j<=240;j++){
                var a=PathOfOfficer(0,j/240f);var b=PathOfOfficer(1,j/240f);var c=PathOfOfficer(2,j/240f);
                Check(b.x>a.x+1.4f&&c.x>b.x+1.4f,"screen conflict");
                Check((b-new Vector2(0,95.56f)).sqrMagnitude>1.44f,"royal plinth");
                if(b.y>97.33f&&b.y<101.94f)Check(c.x<3.83f,"handrail");
                Check(Abs(StairTread(b.y)-StairTrack(b.y))<.128f,"step alignment");
            }
            Debug.Log("[Palace] 1/2/3 configured defenders, matching doors, 9 treads and duplicate guard rejection verified");
        }
#endif
    }
}
