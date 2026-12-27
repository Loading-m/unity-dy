using UnityEngine;
using Fenghuo.Game.Network;
using Fenghuo.Game.Core;
using Settings = Fenghuo.Game.Core.BattleSettings;
using static UnityEngine.Mathf;

namespace Fenghuo.Game.Presentation
{
    public sealed partial class SiegeDirector
    {
        readonly Mesh[,] leaves=new Mesh[2,2];
        readonly Material[] doorMat=new Material[2];
        MaterialPropertyBlock gateProps;
        readonly Matrix4x4[] ranks=new Matrix4x4[24];
        readonly Vector4[] walking=new Vector4[24];
        readonly int[] braceSlots=new int[8];
        int braceFrame=-1;
        float braceRecoil,braceGive;
        Material timber;
        Mesh block;
        float gateAge,brokenAt=-100,impactAt=-100,gateHealth=1,ramZ,ramOnBreak;
        bool ramming,doorOpen,lastBlow;
        int guard=-1,invader=-1;
        string siegeId;
        public float Crossing=>clock-brokenAt;
        public bool Breaching=>Crossing<6.45f;
        public bool Clearing {get;private set;}
        public bool Marching {get;private set;}
        public float ColumnProgress=>legion?legion.Progress:0;
        public bool ArrivalReady=>legion&&legion.Arrived;
        float nextArrival;
        bool arrivalPending;
        System.Collections.IEnumerator ReportArrival(){
            arrivalPending=true;
            string url=GetComponent<ExercisePlayer>().endpoint+"/api/match/arrive?battleId="+
                UnityEngine.Networking.UnityWebRequest.EscapeURL(state.battleId)+"&stage="+Area;
            using var req=new UnityEngine.Networking.UnityWebRequest(url,"POST");
            req.timeout=3;
            yield return req.SendWebRequest();
            arrivalPending=false;
        }
        public int Outside=>legion?legion.OuterGuardCount:-1;
        public bool Cleared=>Clearing && emptyTime>=1.15f;
        float emptyTime,nextReport;
        bool reporting,impactPending;
        float lastGateSnapshot;
        bool GateSynced=>Exercising||state?.fieldReady==true&&Time.unscaledTime-lastGateSnapshot<2.5f;
        public bool RamWaiting=>ramming&&(invader<0||!GateSynced);
        internal bool WaitingForCrew=>ramming&&(!legion||legion.GateLeader(invader)<0);
        int receivedHits;
        public int RamHits=>receivedHits;
        internal int GateGuard=>guard;
        internal int GateAttacker=>invader;
        System.Collections.IEnumerator ReportImpact(){
            impactPending=true;
            string url=GetComponent<ExercisePlayer>().endpoint+"/api/match/ram-impact?battleId="+
                UnityEngine.Networking.UnityWebRequest.EscapeURL(state.battleId)+"&ordinal="+(receivedHits+1);
            using var req=new UnityEngine.Networking.UnityWebRequest(url,"POST");
            req.timeout=2;
            yield return req.SendWebRequest();
            impactPending=false;
        }
        void CheckOuter(float dt){
            if(!fighting||paused||!legion)return;
            if(Marching){
                emptyTime=0;
                if(ArrivalReady&&!Exercising&&!arrivalPending&&Time.unscaledTime>=nextArrival){
                    nextArrival=Time.unscaledTime+.72f;
                    StartCoroutine(ReportArrival());
                }
                return;
            }
            if(!Clearing)return;
            int left=Outside;
            float before=emptyTime;
            emptyTime=left==0&&GateSynced&&legion.GateLeader()>=0?emptyTime+dt:0;
            if(before==0&&emptyTime>0)Debug.Log($"[Gate] Last outside defender down, remaining={left} time={clock:F1}");
            if(!Cleared||Exercising||reporting||Time.unscaledTime<nextReport)return;
            nextReport=Time.unscaledTime+.8f;
            StartCoroutine(ReportCleared());
        }
        System.Collections.IEnumerator ReportCleared(){
            reporting=true;
            string url=GetComponent<ExercisePlayer>().endpoint+"/api/match/outer-clear?battleId="+UnityEngine.Networking.UnityWebRequest.EscapeURL(state.battleId)+"&sequence="+lastSequence;
            using var req=new UnityEngine.Networking.UnityWebRequest(url,"POST");
            req.timeout=4;
            yield return req.SendWebRequest();
            reporting=false;
        }
        public bool DoorOpen=>doorOpen;
        public bool AtGate=>ramming||Breaching;
        // Return outside between impacts, even when the gate is nearly broken.
        // Save the reverse angle for the last stroke and the falling crossbar.
        public bool InsideGate=>AtGate&&(Breaching ||
            gateAge>=4.55f && Repeat(gateAge-4.55f,10.65f)<3.65f);
        public float AssaultTime=>gateAge;

        void InitGate(){
            gateProps=new MaterialPropertyBlock();
            var old=GameObject.Find("Doors");
            if(old)foreach(var part in old.GetComponentsInChildren<MeshRenderer>())part.enabled=false;
            for(int i=0;i<2;i++){
                leaves[0,i]=Resources.Load<Mesh>("Siege/West"+i);
                leaves[1,i]=Resources.Load<Mesh>("Siege/East"+i);
                doorMat[i]=Resources.Load<Material>("Doors"+i);
            }
            timber=new Material(doorMat[0]){color=new Color(.43f,.228f,.099f)};
            block=Resources.GetBuiltinResource<Mesh>("Cube.fbx");
        }
        // A late ally joins the garrison without replacing the soldiers
        // already on the crossbar. Exercises can also have zero spectators.
        int GateFile(UnityBattleSnapshot snap,string side,int current){
            int first=-1,staffed=-1;
            bool present=false;
            foreach(var n in snap.nations){
                if(n==null||n.side!=side||!snap.exercise&&n.activePlayers<=0)continue;
                int k=Faction(n.id);
                if(first<0)first=k;
                if(k==current)present=true;
                // TrackGate precedes this snapshot's roster update, so the
                // previous roster can break a tie only on the same ram detail.
                if(current>=0&&side=="Defender"&&legion&&legion.GateCrew(k)>0){
                    if(k==current)return k;
                    if(staffed<0)staffed=k;
                }
            }
            return staffed>=0?staffed:present?current:first;
        }
        void TrackGate(UnityBattleSnapshot snap){
            lastGateSnapshot=Time.unscaledTime;
            if(siegeId!=snap.battleId){
                braceFrame=-1;
                guard=invader=-1;
                siegeId=snap.battleId;Clearing=false;emptyTime=0;gateAge=0;brokenAt=impactAt=-100;ramming=doorOpen=lastBlow=false;
            }
            Marching=false;
            if(snap.strongholds!=null&&!snap.settled)
                foreach(var h in snap.strongholds)if(h.status=="Active"&&h.awaitingMarch){Marching=true;break;}
            if(snap.exercise&&snap.settled){Clearing=ramming=false;return;}
            if(!snap.Campaign)return;
            if(snap.strongholds==null)return;
            foreach(var h in snap.strongholds){
                if(h.id!="yunjinguan")continue;
                bool justHit=h.ramHits>receivedHits && clock-impactAt<.75f;
                receivedHits=h.ramHits;
                Clearing=h.status=="Active"&&h.awaitingClearance;
                if(Clearing){
                    guard=invader=-1;
                    ramming=false;doorOpen=false;gateAge=0;brokenAt=-100;
                    return;
                }
                if(h.status=="Active"){
                    if(!ramming){Debug.Log($"[Gate] Ram deployed, remaining={Outside} time={clock:F1}");gateAge=0;ramZ=2.65f;brokenAt=-100;Play("Muster",.81f);}
                    guard=GateFile(snap,"Defender",ramming?guard:-1);
                    if(snap.exercise)invader=legion?legion.GateLeader(invader):-1;
                    ramming=true;doorOpen=false;
                    gateHealth=Clamp01((float)h.currentHp/Max(h.maxHp,1));

                }else if(h.status=="Breached"){
                    if(ramming){
                        // When the ram itself broke the gate, begin the break at
                        // contact instead of winding up again for a phantom fifth hit.
                        brokenAt=clock-(justHit?1.035f:0);ramOnBreak=ramZ;lastBlow=justHit;
                        if(justHit){shake=Max(shake,.195f);Play("Breach",.5f);}
                        Debug.Log("[Gate] Final stroke, release the crossbar");
                        if(justHit&&Exercising)
                            Debug.Log($"[Gate] Crossbar split t={gateAge:0.00} HP={Clamp01((float)h.currentHp/Max(h.maxHp,1)):0.00} shared=true");
                    }
                    ramming=false;doorOpen=true;
                }else{ramming=false;doorOpen=false;brokenAt=-100;}
                return;
            }
        }
        void StrikeGate(bool final){
            if(!final&&Exercising){
                int present=legion?legion.GateLeader(invader):-1;
                Debug.Log($"[RamTeam] crew={invader} present={present} outside={Outside}");
            }
            impactAt=clock;
            shake=Max(shake,final?.195f:.086f);
            Play(final?"Breach":"Ram",final?.98f:1.08f);
            if(Exercising)Debug.Log($"[Gate] {(final?"Crossbar split":"Ram hit")} t={gateAge:0.00} HP={gateHealth:0.00}");
        }
        void GateWood(Vector3 p,float roll,Vector3 size){
            Graphics.DrawMesh(block,Matrix4x4.TRS(p,Quaternion.Euler(0,0,roll),size),timber,0);
        }
        void DrawRank(int mode,int n,int nation,float stride){
            if(!legion||n==0||nation<0||nation>=4)return;
            var gateUnit=legion.Infantry(nation,0);
            if(gateUnit==null)return;
            var carriers=gateUnit.MaterialFor(0);
            var mesh=gateUnit.bakedBaseMesh;
            var adjust=Matrix4x4.TRS(Vector3.up*gateUnit.yOffset,Quaternion.identity,
                Vector3.one*Max(.05f,gateUnit.scale));
            for(int j=0;j<n;j++){
                ranks[j]=ranks[j]*adjust;
                // Releasing a neighbouring slot must not rewind this man's pose.
                walking[j]=new Vector4((mode==4?braceSlots[j]:j)*.73f,stride,0,mode);
            }
            gateProps.Clear();
            gateProps.SetColor("_Team",Settings.Current.Team(nation));
            gateProps.SetVectorArray("_Motion",walking);
            Graphics.DrawMeshInstanced(mesh,0,carriers,ranks,n,gateProps);
            // The crossbar and ram teams work empty-handed. Once free, the
            // normal army renderer animates their equipment and weapons.
        }
        // Both the army and the director update before this LateUpdate draw.
        // A released guard is already in the ordinary weapon batch, regardless
        // of which Update ran first. Only unclaimed crossbar slots remain here.
        void DrawBracingGuards(){
            if(braceFrame!=Time.frameCount)return;
            braceFrame=-1;
            if(!AtGate||guard<0||!legion)return;
            int hands=Min(braceSlots.Length,legion.GateCrew(guard)),b=0;
            for(int i=0;i<hands;i++){
                if(!ramming&&!legion.GuardStillBracing(i))continue;
                float x=legion.BraceX(i,guard);
                float back=14.31f+.126f*braceRecoil+.049f*Sin(clock*4+i)+.085f*(i%2);
                float size=legion.GuardSize(i,guard);
                braceSlots[b]=i;
                ranks[b++]=Matrix4x4.TRS(V(x,.62f,back),Quaternion.Euler(
                    9+3*(i%2)-9*braceRecoil,180,0),Vector3.one*size);
            }
            DrawRank(4,b,guard,braceGive);
        }
        void Gate(float dt){
            braceFrame=-1;
            if(!timber||Area==4)return;
            Rampart(dt);
            var cfg=Settings.Current;
            float t=Crossing;
            float speed=0;
            if(ramming){
                int leader=legion?legion.GateLeader(invader):-1;
                if(leader<0&&!Exercising){gateAge=0;ramZ=2.65f;}
                invader=leader;
            }
            if(ramming&&invader>=0&&GateSynced){
                float old=gateAge;
                gateAge+=dt;
                float period=cfg.ramPeriod;
                float phase=Repeat(gateAge-2.85f,period)/period;
                float wind=Ease((phase-.12f)/.42f)-Ease((phase-.68f)/.32f);
                float z=gateAge<2.85f?Lerp(2.64f,9.37f,Ease(gateAge/2.85f)):9.37f-1.85f*wind;
                speed=Clamp01(Abs(z-ramZ)/Max(.001f,dt)*.36f);
                ramZ=z;
                if(gateAge>=2.85f&&FloorToInt((old-2.85f)/period)<FloorToInt((gateAge-2.85f)/period)){
                    StrikeGate(false);
                    if(!Exercising&&fighting&&!paused&&!impactPending)StartCoroutine(ReportImpact());
                }
            }else if(Breaching){
                float z=t<.55f?Lerp(ramOnBreak,7.35f,Ease(t/.55f)):Lerp(7.35f,10.46f,Ease((t-.55f)/.81f));
                ramZ=z-1.6f*Ease((t-1.36f)/1.12f);speed=Clamp01(1.3f-t);
                if(!lastBlow&&t>=1.035f){lastBlow=true;StrikeGate(true);}
            }
            float hit=clock-impactAt;
            float recoil=hit>.88f?0:Exp(-4.1f*hit)*Sin(16*hit);
            float opening=doorOpen?Ease((t-1.035f)/1.48f):0;
            for(int i=0;i<2;i++){
                float side=i*2-1;
                float angle=side*(opening*(83+3*i)+recoil*2.13f);
                var pose=Matrix4x4.TRS(V(side*4.45f,0,13),Quaternion.Euler(0,angle,0),Vector3.one);
                if(AtGate){
                    void Piece(float x,float y,float z,float roll,float w,float height,float depth,Material m){
                        var local=Matrix4x4.TRS(V(-side*x,y,z),Quaternion.Euler(0,0,roll),V(w,height,depth));
                        Graphics.DrawMesh(block,pose*local,m,0);
                    }
                    for(int k=0;k<8;k++)Piece(.29f+k*.551f,3.49f,.269f,0,.52f,5.77f,.055f,k%2==0?timber:doorMat[0]);
                    foreach(float y in new[]{.96f,3.09f,5.86f}){
                        Piece(2.21f,y,.337f,0,4.31f,.224f,.16f,timber);
                        for(int j=0;j<5;j++)Piece(.47f+j*.85f,y,.439f,0,.104f,.104f,.074f,doorMat[1]);
                    }
                    Piece(2.19f,4.46f,.342f,-side*34,4.56f,.225f,.143f,timber);
                    Piece(4.1f,3.46f,.343f,0,.168f,5.75f,.19f,timber);
                    Piece(.96f,1.86f,.421f,0,.23f,.57f,.29f,doorMat[1]);
                    Piece(.96f,1.755f,.555f,0,.23f,.166f,.45f,doorMat[1]);
                }
                for(int mat=0;mat<2;mat++)if(leaves[i,mat])Graphics.DrawMesh(leaves[i,mat],pose,doorMat[mat],0);
            }
            if(!AtGate||!legion)return;
            float give=ramming?0:Ease((t-1.05f)/.95f);
            float swing=ramming?0:Ease((t-1.02f)/.68f);
            float drop=ramming?0:Ease((t-1.03f)/1.32f);
            float tremor=.126f*recoil;
            for(int s=-1;s<=1;s+=2){
                var pos=V(s*(1.928f+.97f*give),1.97f-1.21f*give+.58f*Sin(PI*give),13.49f+tremor+1.65f*give);
                GateWood(pos,s*36*Sin(PI*swing),V(3.88f,.296f,.326f));
            }
            // If all attackers withdraw the bar and its guards stay in place.
            braceFrame=Time.frameCount;
            braceRecoil=recoil;
            braceGive=ramming?.08f:give;
            if(invader<0||!legion.HasArmy(invader))return;
            int b=0;
            for(int i=0;i<8;i++){
                float side=i%2==0?-1:1;
                float y=i/2*1.5f-2.26f;
                float z=ramZ+y-.54f;
                ranks[b++]=Matrix4x4.TRS(V(side*(.81f+1.48f*drop),.618f,z),
                    Quaternion.Euler(speed*2.8f,side*29*drop,0),Vector3.one);
            }
            DrawRank(3,b,invader,Max(speed,Sin(PI*drop)));
            if(cfg.ramMesh){
                gateProps.Clear();
                gateProps.SetColor("_Team",cfg.Team(invader));
                Graphics.DrawMesh(cfg.ramMesh,Matrix4x4.TRS(V(0,1.805f-.854f*drop+tremor*.23f,ramZ),
                    Quaternion.Euler(-recoil,0,0),Vector3.one),cfg.armor,0,null,0,gateProps);
            }
            if(hit<1.19f){
                for(int i=0;i<28;i++){
                    float x=(Rand(i+6)-.5f)*(1.2f+6*hit);
                    var p=V(x,1.96f+hit*(Rand(i)*5.3f+1)-5*hit*hit,13+(i%2==0?1:-1)*(.54f+hit*3*Rand(i+31)));
                    if(p.y<.64f)continue;
                    smoke.Line(p,p+V(.19f*Sin(i+hit*15),.144f*Cos(i+hit*15),.04f),.058f,new Color(.42f,.218f,.086f),.44f);
                    if(i%3==0)smoke.Glow(p,1.51f+hit*.74f,Alpha(new Color(.73f,.59f,.44f),.52f*(1-hit)));
                }
            }
        }
    }
}
