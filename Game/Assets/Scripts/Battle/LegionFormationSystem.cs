using UnityEngine;
using Fenghuo.Game.Core;
using Settings = Fenghuo.Game.Core.BattleSettings;
using UnityEngine.Rendering;
using Fenghuo.Game.Network;
using Fenghuo.Game.Presentation;
using static UnityEngine.Mathf;

namespace Fenghuo.Game.Battle
{
    // A local skirmish visualisation. The authoritative HP, scores and victory remain on the server.
    public sealed partial class LegionFormationSystem : MonoBehaviour
    {
        struct Fighter
        {
            public int nation,lane,role,target;
            public int campPost; // one-based idle objective; lane remains the original order
            public int raidCart; // one-based cart slot, zero while escorting
            public Vector2 pos,velocity,waypoint,terrainSteer,stepOrigin;
            public InfantryGait stride;
            public float replan,evade,lastThreat,lastAction,pursuitWait;
            public float musterAt,markShown;
            public int markFrame;
            public int gateSlot,gateMember;
            public bool queued,sortie,onWall,absent;
            public int towerSide,counterPost,counterShots,counterBatch;
            public float counterAt,counterEnd;
            public bool counterFire;
            public float angle,seed,stamina,recover,wind;
            public Swing swing;
            public SiegeDirector.Rider horse;
            public bool ready;
            // Non-zero only for finite reinforcement lives, never for the viewer-driven line.
            public MusterPath entrance;
            public long arrival;
            public float arrivedAt;
            public bool behindDoor;
        }
        const int Capacity=1000;
        // Three orders, each contributing up to twice the base screen and
        // twice the lane count. Keep their sum within a positive signed int.
        const int MaxOrderCount=int.MaxValue/12;
        float troopHealthScale=1;
        const int GridW=36,GridH=94;
        readonly Fighter[] troops=new Fighter[Capacity];
        readonly int[] heads=new int[GridW*GridH],next=new int[Capacity];
        readonly bool[,] allies=new bool[4,4];
        readonly bool[] defending=new bool[4];
        readonly int[,] weights=new int[4,3];
        readonly Vector2[] carts=new Vector2[4];
        readonly Vector2[] cartGoals=new Vector2[4];
        readonly float[] cartVelocity=new float[4];
        readonly float[] cartDistance=new float[4];
        readonly int[] raidLoad=new int[4*4];
        Mesh wagon,wheelPair;
        Material wagonMaterial;
        int cartMask,leadingCarts;
        const float ConvoyStart=26.3f;
        readonly Matrix4x4[] batch=new Matrix4x4[Capacity];
        readonly Matrix4x4[][] restBatches={new Matrix4x4[Capacity],new Matrix4x4[Capacity],new Matrix4x4[Capacity]};
        readonly int[] restCounts=new int[3];
        MaterialPropertyBlock restProps;
        readonly Vector4[] motion=new Vector4[Capacity],strides=new Vector4[Capacity];
        MaterialPropertyBlock props,vatProps;
        SiegeDirector show;
        string match;
        float clock,front=-2;
        int count,stage=1,tick,leader;
        public int OuterGuardCount {
            get{
                if(stage!=2)return 0;
                int left=0;
                for(int i=0;i<count;i++)if(defending[troops[i].nation]&&!troops[i].onWall&&(troops[i].recover<=0||troops[i].queued))left++;
                foreach(var r in show.Riders)if(!r.preview&&!r.retired&&r.hp>0&&r.dir<0&&!r.inside)left++;
                return left;
            }
        }
        readonly FieldNavigation paths=new();
        public Vector2 Cart(int index)=>carts[index];
        public bool HasCart(int n)=>escort && (cartMask&(1<<n))!=0;
        public float ConvoyFront=>cartMask!=0?carts[leader].y:ConvoyStart;
        public int Leader=>leader;
        bool siege=true,escort,combat,paused,settled;
        static int Id(string id)=>id switch{"Qi"=>0,"Chu"=>1,"Yan"=>2,"Zhao"=>3,_=>-1};
        static float Hash(int i){unchecked{uint h=(uint)(i+1234)*2654435769u;h=(h^(h>>13))*2246822519u;return (h&65535)/65535f;}}
        static int Cell(Vector2 p)=>Clamp(FloorToInt(p.y*.5f)+40,2,GridH-3)*GridW+Clamp(FloorToInt(p.x*.5f)+18,2,GridW-3);
        static Vector2 Dir(float a)=>new(Sin(a),Cos(a));
        static Vector3 World(Vector2 p,float y=.62f)=>new(p.x,y,p.y);

        void Awake(){
            // Native allocation is illegal inside a MonoBehaviour constructor in the Editor.
            restProps=new MaterialPropertyBlock();
            props=new MaterialPropertyBlock();
            vatProps=new MaterialPropertyBlock();
            show=GetComponent<SiegeDirector>();
            var cfg=Settings.Current;
            var ext=cfg.externalModels?cfg.externalModels:Resources.Load<ExternalModelCatalog>("Siege/ExternalModelCatalog");
            InitInfantry(ext);
            EquipWagon(cfg);
            EquipArchers();
        }
        void OnDestroy(){
            ClearField();
            if(wheelPair){Destroy(wheelPair);Destroy(wagon);}
            if(wagonMaterial)Destroy(wagonMaterial);
            ReleaseInfantry(15);
        }

        // The supplied Convoy mesh has a fixed bed and two identical axles.
        // Separate its rear pair once; preserve the authored skin and hubs.
        const float AxleY=.473f,AxleZ=.55f,WheelRadius=.433f;
        void EquipWagon(Settings cfg){
            var stock=Resources.Load<Mesh>("Siege/Convoy");
            wagon=cfg.convoy?cfg.convoy:stock;
            wagonMaterial=new Material(cfg.armor?cfg.armor:Resources.Load<Material>("Siege/RiderMetal")){enableInstancing=true};
            wagonMaterial.SetFloat("_Role",0);
            if(!stock||wagon!=stock||!stock.isReadable||stock.vertexCount!=2040)return;
            var points=stock.vertices;
            var indices=stock.triangles;
            var bed=new System.Collections.Generic.List<int>();
            var rear=new System.Collections.Generic.List<int>();
            foreach(int i in indices){
                Vector3 p=points[i];
                float y=p.y-AxleY,z=Abs(p.z)-AxleZ;
                if(Abs(p.x)<.71f||y*y+z*z>.45f*.45f)bed.Add(i);
                else if(p.z<0)rear.Add(i);
            }
            if(rear.Count!=432*3||bed.Count!=300*3||bed.Count+2*rear.Count!=indices.Length)return;
            wagon=Instantiate(stock);wagon.SetTriangles(bed,0);
            wheelPair=Instantiate(stock);wheelPair.SetTriangles(rear,0);
        }

        void DrawWagon(Vector2 center,Color team){
            if(!wagon)return;
            props.SetColor("_Team",team);
            var origin=World(center,.625f-(wheelPair?AxleY-WheelRadius:wagon.bounds.min.y));
            batch[0]=Matrix4x4.Translate(origin);
            Graphics.DrawMeshInstanced(wagon,0,wagonMaterial,batch,1,props,ShadowCastingMode.On,true);
            if(!wheelPair)return;
            var axle=new Vector3(0,AxleY,-AxleZ);
            var turn=Quaternion.AngleAxis((center.y-ConvoyStart)*Rad2Deg/WheelRadius,Vector3.right);
            batch[0]=Matrix4x4.TRS(origin+axle,turn,Vector3.one)*Matrix4x4.Translate(-axle);
            batch[1]=Matrix4x4.Translate(Vector3.forward*(2*AxleZ))*batch[0];
            Graphics.DrawMeshInstanced(wheelPair,0,wagonMaterial,batch,2,props,ShadowCastingMode.On,true);
        }

        const float BridgeLimit=14.95f,BridgeAdvance=-25.7f;
        // Orders bias a rally point only. They never partition the walkable ground or targeting.
        float Center(int lane)=>lane==0?0:(lane==1?-1:1)*(stage<3?9.5f:stage==4?11.4f:15f);
        float Direction(int nation)=>defending[nation]?-1:1;
        float Spread=>stage<3?5.75f:9.4f;
        // Stable samples across the width, with some natural variation. A spectator
        // order biases the centre of effort, never the bounds of a fighter's path.
        static float Across(int i)=>Repeat((i/4)*.61803399f+(i%4)*.271f+Hash(i*319)*.074f,1);
        Vector2 Cover(int i,in Fighter s,float dir,Vector2 objective){
            float u=Across(i);
            float depth=Hash(i*179+11);
            if(s.campPost>0)return CampStation(stage,s.campPost-1,dir<0,false,u,depth);
            if(stage==2&&show.Clearing&&!defending[s.nation]){
                // Leave the gate mouth to the last duels. Reserves hold both
                // shoulders and the rear of the bridge without blocking cavalry.
                float side=s.lane==1?-1:s.lane==2?1:u<.5f?-1:1;
                return new Vector2(side*(3.7f+10.22f*Repeat(u*2,1)),
                    6.8f-18.9f*depth-(s.role==2?2.5f:0));
            }
            float depthRange=stage>=3?12.9f:10.6f;
            float lateral=(u-.5f)*Spread*1.92f;
            objective.x+=lateral+Sin(s.seed+clock*.24f)*.66f;
            objective.y+=dir*(2.25f-depth*depthRange+Sin(clock*.33f+s.seed)*.85f);
            if(s.role==2)objective.y-=dir*4.3f;
            if(stage==4&&dir<0)objective.y=84+10.4f*depth;
            return objective;
        }
        // Use the authoritative distances. The camera follows one front cart
        // while its smoothed world position catches up, but all ties are valid targets.
        static int LeadCartMask(int active,float[] distance,out int camera){
            camera=0;
            float front=float.NegativeInfinity;
            for(int k=0;k<4;k++)if((active&(1<<k))!=0&&distance[k]>front){
                front=distance[k];camera=k;
            }
            int mask=0;
            for(int k=0;k<4;k++)if((active&(1<<k))!=0&&front-distance[k]<=1e-8f)mask|=1<<k;
            return mask;
        }
        // Match the server's equal split across enemy leaders. Prefer the old
        // target on equal loads so casualties do not reshuffle an entire file.
        static int AllocateRaid(int nation,int leaders,int previous,int[] loads){
            int best=-1,least=int.MaxValue;
            for(int offset=1;offset<4;offset++){
                int target=(nation+offset)&3;
                if((leaders&(1<<target))==0)continue;
                int load=loads[nation*4+target];
                if(load<least||load==least&&target==previous){best=target;least=load;}
            }
            if(best>=0)loads[nation*4+best]++;
            return best;
        }
        // Initial musters and a lone leader's idle interceptors stay with their own escort.
        Vector2 Anchor(int nation,int lane)=>escort?carts[nation]:new Vector2(Center(lane),front);

#if UNITY_EDITOR
        public static void VerifyEscortRaids(){
            var distance=new[]{70f,95f,95f,999f};
            int top=LeadCartMask(7,distance,out int camera);
            var loads=new int[16];
            if(top!=6||camera!=1||LeadCartMask(0,distance,out _)!=0||
               AllocateRaid(1,2,-1,loads)!=-1||AllocateRaid(3,0,-1,loads)!=-1||
               AllocateRaid(1,top,-1,loads)!=2||AllocateRaid(2,top,-1,loads)!=1||
               AllocateRaid(0,top,2,loads)!=2)
                throw new System.Exception("Convoy target must be an active enemy leader");
            for(int leaders=0;leaders<16;leaders++){
                System.Array.Clear(loads,0,loads.Length);
                for(int n=0;n<4;n++){
                    int candidates=leaders&~(1<<n);
                    for(int i=0;i<17;i++){
                        int target=AllocateRaid(n,leaders,i%4,loads);
                        if(candidates==0?target!=-1:target<0||(candidates&(1<<target))==0)
                            throw new System.Exception("Convoy assigned self or a trailing cart");
                    }
                    if(candidates==0)continue;
                    int low=17,high=0;
                    for(int k=0;k<4;k++)if((candidates&(1<<k))!=0){
                        low=Min(low,loads[n*4+k]);high=Max(high,loads[n*4+k]);
                    }
                    if(high-low>1)throw new System.Exception("Unbalanced split across tied leaders");
                }
            }
        }
#endif
        // Each row has one regular slot per nation. Health rolls belong to
        // the row, tempo and search order to the individual. Reconnecting
        // to the same battle must recover the same formation and initiative.
        int formationKey,firstFile;
        static int MatchKey(string id){
            unchecked{
                int seed=17;
                if(id!=null)foreach(char c in id)seed=seed*31+c;
                return seed;
            }
        }
        int InitiativeSlot(int i)=>(i&~3)|((i+firstFile)&3);
        float FileSeed(int i)=>Hash(unchecked(formationKey+InitiativeSlot(i)*71))*6.28f;

        void Spawn(int i,bool first){
            ref Fighter s=ref troops[i];
            int n=s.nation;
            float facing=Direction(n);
            var a=Anchor(n,s.lane);
            float depth=(first&&combat?1:4)+Hash(i*73+11)*(stage<3?7:5);
            if(escort)s.pos=carts[n]+Dir(i*2.4f)*(1+Hash(i+9)*3.9f);
            else if(!siege)s.pos=a+Dir(n*PI*.5f+Hash(i)-.5f)*depth;
            else {
                s.pos=a+new Vector2((Across(i)-.5f)*Spread*1.93f,-facing*depth);
                if(stage==4&&facing<0)s.pos.y=86+8.4f*Hash(i*73+11);
                if(stage==2&&show.Clearing&&facing>0){
                    s.pos.x=(Across(i)-.5f)*28.5f;
                    s.pos.y=-9-Hash(i*317+3)*12;
                }
            }
            if(s.role==2){
                s.pos=RearPost(i,in s,a);
            }
            if(SouthernFile(n))s.pos.y=SouthPost(i,s.role);
            s.horse=null;s.target=-1;s.replan=0;s.angle=facing<0?180:0;
            int row=s.arrival>0?i:i/4;
            float life=Hash(unchecked(formationKey+row*17));
            s.velocity=Vector2.zero;s.stamina=(3.57f+life*1.73f)*Settings.Current.endurance*troopHealthScale;s.recover=0;
            s.counterShots=s.counterPost=0;
            s.evade=1;s.pursuitWait=0;s.lastAction=s.lastThreat=clock;s.terrainSteer=default;
            s.stride=new InfantryGait(s.seed/(2*PI));
            s.wind=Hash(unchecked(formationKey+InitiativeSlot(i)*829+tick))*.54f;
            s.swing=default;s.ready=false;
            Bound(ref s);
        }

        public bool ResultsOnly { get; private set; }
        public void SyncFromSnapshot(UnityBattleSnapshot snapshot)
        {
            if(snapshot?.nations==null||snapshot.nations.Length<4)return;
            bool reset=match!=snapshot.battleId;
            if(reset)reportedUniforms=0;
            fieldedFrame=-1;
            if(reset||!snapshot.settled)ResultsOnly=reset&&snapshot.settled;
            if(reset){
                ResetFight();
                formationKey=MatchKey(snapshot.battleId);
                firstFile=Min(3,(int)(Hash(formationKey^0x173cd1)*4));
                troopHealthScale=liveScale(snapshot.troopHealthScale);
                static float liveScale(float value)=>value>0&&float.IsFinite(value)?Clamp(value,.5f,2f):1;
                regularCount=count=0;
            }
            if(!reset&&snapshot.settled&&!settled&&snapshot.exercise)Report();
            match=snapshot.battleId;
            siege=snapshot.Campaign;
            belligerents=PlayingMask(snapshot);
            duelSiege=snapshot.Duel;
            mustering=siege&&!snapshot.exercise&&snapshot.phase=="Preparing"&&!snapshot.settled;
            defenderWeight=GuardRatio(siege,snapshot.defenderTroopMultiplier);
            escort=snapshot.mode=="DragonEscort";
            int previous=stage;
            stage=SceneBuilder.BattlefieldScenes.Resolve(snapshot,reset?1:stage);
            front=SceneBuilder.BattlefieldScenes.Front(stage);
            StartRoad(reset,previous);
            if(!reset&&stage!=previous)LeaveField(previous);
            bool crossing=!reset&&previous<3&&stage>=3;
            if(previous!=stage){Disband();System.Array.Clear(arrows,0,arrows.Length);}
            if(reset||previous!=stage)System.Array.Clear(exitFree,0,exitFree.Length);
            // A desk may swap sides after viewers have already mustered. Also
            // handle the case where the next snapshot is the opening bell.
            bool forming=!reset&&siege&&!snapshot.exercise&&stage==1&&
                (snapshot.phase=="Preparing"||!combat&&!settled);
            int reform=0;
            combat=snapshot.phase=="Fighting"||snapshot.phase=="FinalBattle";
            paused=snapshot.phase=="Paused";settled=snapshot.settled;
            System.Array.Clear(enlisted,0,4);
            int previousCarts=cartMask;
            cartMask=0;
            foreach(var n in snapshot.nations){
                int k=Id(n?.id);if(k<0)continue;
                if(!InBattle(k)){
                    defending[k]=false;
                    armyMorale[k]=armyGuard[k]=haste[k]=power[k]=0;
                    weights[k,0]=weights[k,1]=weights[k,2]=0;
                    continue;
                }
                enlisted[k]=Clamp(n.activePlayers,0,MaxOrderCount);
                var energy=float.IsFinite(n.morale)?Clamp(n.morale,0,100):0;
                if(energy>armyMorale[k]+.01f&&snapshot.exercise)
                    Debug.Log($"[Morale] nation={n.id} before={armyMorale[k]:F1} now={energy:F1} recovery={1+Settings.Current.moraleRecovery*energy*.01f:F3}");
                armyMorale[k]=energy;
                SyncBuff(k,n);
                armyGuard[k]=FieldGuard(n.guardSeconds,n.guardReduction);
                bool nextSide=n.side=="Defender";
                if(forming&&defending[k]!=nextSide){
                    reform|=1<<k;
                    exitFree[k]=clock;
                }
                defending[k]=nextSide;
                // Most new arrivals default to order 1. Keep a screen on both
                // flanks so a default input cannot pin the whole army at x=0.
                // At the standard, even a four-person file must visibly react
                // to all three orders. One base share per sector, two per vote.
                // A convoy only sends interceptors when someone actually chose order 2.
                int screen=escort?0:stage==4?Max(1,enlisted[k]):Max(4,enlisted[k]*2);
                weights[k,0]=screen+Clamp(n.lane1Players,0,MaxOrderCount)*2;
                weights[k,1]=screen+Clamp(n.lane2Players,0,MaxOrderCount)*2;
                weights[k,2]=screen+Clamp(n.lane3Players,0,MaxOrderCount)*2;
                cartDistance[k]=n.convoyProgress;
                cartGoals[k]=new Vector2((k-1.5f)*4.8f,ConvoyStart+Clamp01(n.convoyProgress/1000f)*13.7f);
                if(escort&&enlisted[k]>0)cartMask|=1<<k;
                if(reset||(previousCarts&(1<<k))==0){
                    carts[k]=cartGoals[k];
                    cartVelocity[k]=0;
                }
            }
            // A first connection to an ended battle carries no unit history.
            // Viewer counts cannot reconstruct survivors or their positions.
            if(ResultsOnly){
                SelectInfantry(0);
                if(reset)PrepareLastWatch(true,previous);
                count=regularCount=cartMask=leadingCarts=0;
                return;
            }
            leadingCarts=LeadCartMask(cartMask,cartDistance,out leader);
            paths.Configure(stage==4,escort?carts:null,Settings.Current.obstaclePadding,cartMask);
            for(int a=0;a<4;a++)for(int b=0;b<4;b++)
                allies[a,b]=a==b||!InBattle(a)||!InBattle(b)||(siege&&defending[a]==defending[b]);
            if(!snapshot.Duel&&snapshot.diplomacy?.activeAlliances!=null)foreach(var pact in snapshot.diplomacy.activeAlliances){
                int a=Id(pact.nationA),b=Id(pact.nationB);
                if(pact.active&&a>=0&&b>=0)allies[a,b]=allies[b,a]=true;
            }
            // Graphics options belong to the renderer. Changing them cannot recruit, retire or revive units.
            var cfg=Settings.Current;
            int liveLimit=escort?108:stage<3?88:stage==4?94:Capacity;
            int budget=Clamp(cfg.maxSoldiers,1,Capacity);
            reserveLimit=Min(Clamp(cfg.reinforcementLimit,6,48),Max(0,budget-Min(64,cfg.baseSoldiers)));
            int regularLimit=budget-reserveLimit;
            int desired=SizeRoster(snapshot,regularLimit,liveLimit,reset,previous);
            if(national&&!snapshot.exercise&&snapshot.phase=="Preparing"&&desired==0&&count==0&&!settled)
                warmingNations=belligerents;
            else SelectInfantry(belligerents);
            int previousCount=regularCount;
            SetRegularCount(ref desired);

            openCamps=0;
            if(stage==3&&siege&&snapshot.strongholds!=null)
                foreach(var h in snapshot.strongholds)
                    if(h.stageOrder==3&&h.status=="Active"&&h.laneIndex>=1&&h.laneIndex<=3)
                        openCamps|=1<<(h.laneIndex-1);
            for(int i=0;i<desired;i++){
                ref Fighter s=ref troops[i];
                int n=i%4;
                bool fresh=reset||i>=previousCount||s.absent;
                if(!FilledSeat(i,n,out int rank,out int wall)&&(fresh||!KeepSurvivor(in s))){
                    ClearSeat(ref s,n);
                    continue;
                }
                if(fresh)s=default;
                int middle=weights[n,0],left=weights[n,1],right=weights[n,2];
                if(openCamps!=0){
                    if((openCamps&1)==0)middle=0;
                    if((openCamps&2)==0)left=0;
                    if((openCamps&4)==0)right=0;
                }
                float order=Repeat((i/4)*.41421356f+n*.172f+Hash(i*317)*.09f,1)*(middle+left+right);
                int lane=order<middle?0:order<middle+left?1:2;
                // Preserve the march files through the gate. Once inside, living
                // vanguards receive separate posts without rewriting these orders.
                if(openCamps!=0&&rank>=0&&rank<3&&wall<0){
                    int slot=0;
                    for(int camp=0;camp<3;camp++)
                        if((openCamps&(1<<camp))!=0&&slot++==rank){lane=camp;break;}
                }
                bool swap=s.lane!=lane;
                s.nation=n;s.lane=lane;s.seed=FileSeed(i);
                if(stage!=3)s.gateMember=0;
                if(fresh)s.role=(rank%4) switch {1=>1,2=>2,_=>0};
                if(wall>=0&&LimitedMuster){
                    // The dedicated tower ranks stay one-life ranks even once
                    // a surviving worker has descended into the courtyard.
                    if(fresh){
                        if(stage==2&&!issued[i]){issued[i]=true;WallPost(ref s,i,wall);}
                        else ClearSeat(ref s,n);
                        continue;
                    }
                    if(stage==2||s.onWall||!Occupied(in s))continue;
                }else if(stage==2&&wall>=0){
                    if(fresh)WallPost(ref s,i,wall);
                    continue;
                }
                if(s.onWall){
                    if(s.recover<=0)continue;
                    if(stage==2)continue;
                    s.onWall=false;
                }
                bool entry=!fresh||AdmitFile(i,n,reset);
                if(stage==2&&defending[n]&&!show.Clearing){
                    // A genuinely new file waits inside, along with any wounded
                    // survivor. A dead exterior slot is not such a file.
                    s.behindDoor=LimitedMuster&&(fresh?entry:Occupied(in s));
                    s.queued=false;s.sortie=false;s.recover=float.PositiveInfinity;s.target=-1;s.horse=null;continue;
                }
                if(LimitedMuster&&!reset&&wall<0){
                    bool gateHand=crossing&&show.Breaching&&n==show.GateGuard&&rank<GateCrew(n);
                    if(gateHand&&(!Occupied(in s)||fresh||s.stamina<=0)&&StartBreach(i,ref s))continue;
                    if(!entry){
                        s.recover=float.PositiveInfinity;s.target=-1;continue;
                    }
                    if(previous!=stage&&!fresh&&!Occupied(in s))
                        s.recover=Settings.Current.downTime;
                }
                if(reset&&!defending[n]&&rank>=drillColumnFrom){
                    s.gateSlot=rank%3;
                    QueueMarch(ref s,false);
                }else if(reset){
                    Spawn(i,true);
                    if(siege&&stage==1&&defending[n])PositionGarrison(ref s,i);
                    if(siege&&stage==2&&show.Marching){
                        if(defending[n])PositionGarrison(ref s,i);
                        else s.pos.y=FerryLine-Hash(i)*9;
                    }
                }else if(crossing&&!LimitedMuster&&StartBreach(i,ref s))continue;
                else if(fresh||crossing&&defending[n]&&(!LimitedMuster||s.behindDoor)||(reform&(1<<n))!=0){
                    // Re-enter from the correct barracks at normal cadence.
                    // QueueMarch preserves stamina and clears the old sortie.
                    s.gateSlot=i/4%3;
                    s.sortie=false;
                    QueueMarch(ref s,false,crossing);
                }else if(swap||previous!=stage){
                    s.horse=null;s.target=-1;s.replan=0;
                    if(previous!=stage){
                        s.swing=default;s.ready=false;
                        if(s.queued)QueueMarch(ref s,false);
                        if(crossing&&!defending[n]&&s.recover<=0)s.gateMember=-(i+1);
                    }
                }
            }
            PrepareLastWatch(reset,previous);
            SyncReinforcements(previous,snapshot);
            AssignCampPosts();
        }

        void Bound(ref Fighter s)
        {
            if(s.onWall||s.sortie&&s.entrance.area!=0)return;
            if(s.sortie&&stage<3){GarrisonBounds(ref s);return;}
            if(stage<3){
                s.pos.x=Clamp(s.pos.x,-BridgeLimit,BridgeLimit);
                s.pos.y=Clamp(s.pos.y,BridgeSouth,stage==1&&!defending[s.nation]?BridgeAdvance:10.91f);
                // A passage for the eight-man ram crew, with room for the handles.
                if(stage==2&&!show.Clearing&&s.pos.y>-6f){
                    float clear=SmoothStep(0,1,Clamp01((s.pos.y+6f)/3))*2.75f;
                    if(Abs(s.pos.x)<clear)s.pos.x=Sign(s.pos.x)*clear;
                }
            }else{
                // Once the doors open, the retreat and its pursuers have a
                // real corridor through the gatehouse to the courtyard.
                if(siege&&s.pos.y<19.1f)s.pos=GateBound(s.pos);
                else s.pos=paths.Project(s.pos);
            }
        }
        // Soft steering chooses a route. Enforce a minimum physical distance as well
        // so compression from the back ranks cannot stack bodies on one tile.
        void SeparateBodies(){
            float gap=Clamp(1.12f*Settings.Current.soldierScale,.6f,1.13f);
            for(int pass=0;pass<3;pass++){
                System.Array.Fill(heads,-1);
                for(int i=0;i<count;i++){
                    ref Fighter s=ref troops[i];
                    if(s.recover>0||s.onWall||s.sortie&&s.entrance.area!=0)continue;
                    int c=Cell(s.pos);
                    for(int y=-1;y<=1;y++)for(int x=-1;x<=1;x++)
                        for(int j=heads[c+y*GridW+x];j>=0;j=next[j]){
                            ref var t=ref troops[j];
                            var v=s.pos-t.pos;
                            if(v.sqrMagnitude>=gap*gap)continue;
                            if(v.sqrMagnitude<.000001f)v=Dir(i*2.4f)*.01f;
                            var delta=v.normalized*((gap-v.magnitude)*.5f);
                            t.pos-=delta;s.pos+=delta;
                            Bound(ref t);
                        }
                    Bound(ref s);c=Cell(s.pos);next[i]=heads[c];heads[c]=i;
                }
            }
        }

        // Capture-only spot checks separate physical crowding from the number
        // of valid melee targets. Count live feet in a 3 m circle, including self.
        void LogFieldSpread(){
            float left=float.PositiveInfinity,right=float.NegativeInfinity;
            int live=0,peak=0,centre=0;
            for(int i=0;i<count;i++){
                ref var s=ref troops[i];
                if(s.recover>0)continue;
                live++;
                if(Abs(s.pos.x)<5)centre++;
                left=Min(left,s.pos.x);right=Max(right,s.pos.x);
                int neighbours=0;
                for(int j=0;j<count;j++)if(troops[j].recover<=0&&(troops[j].pos-s.pos).sqrMagnitude<=9)neighbours++;
                peak=Max(peak,neighbours);
            }
            if(live>0)Debug.Log($"[FieldSpread] stage={stage} tick={tick} active={live} centre10={centre} width={right-left:F1} peak3m={peak} defenders={OuterGuardCount}");
        }

        // Keep phase and direction continuous after separation and avoidance.
        // These poses are never fed back into movement or damage resolution.
        void Footwork(float dt){
            float limit=Settings.Current.speed;
            for(int i=0;i<count;i++){
                ref var s=ref troops[i];
                if(s.recover>0||(s.onWall&&stage==2)||s.role>2)continue;
                s.stride.Advance(s.pos-s.stepOrigin,s.angle,Scale(s),limit,dt);
            }
        }

        void Step(float dt)
        {
            tick++;
            fieldedFrame=-1;
            ReleaseMarch();
            if(siege&&tick%15==0)AssignCampPosts();
            if(escort)System.Array.Clear(raidLoad,0,raidLoad.Length);
            for(int k=0;k<4;k++)if(HasCart(k)&&dt>0)
                carts[k].y=SmoothDamp(carts[k].y,cartGoals[k].y,ref cartVelocity[k],.53f,2.5f,dt);
            if(stage>=3){
                paths.Configure(stage==4,escort?carts:null,Settings.Current.obstaclePadding,cartMask);
                for(int i=0;i<count;i++)Bound(ref troops[i]);
            }
            if(siege)CheckCompanies();
            CountEngagements();
            FormBows();
            System.Array.Fill(heads,-1);
            for(int i=0;i<count;i++){
                int cell=Cell(troops[i].pos);next[i]=heads[cell];heads[cell]=i;
            }
            for(int i=0;i<count;i++){
                ref Fighter s=ref troops[i];
                if(s.recover>0){
                    RecoverFile(i,ref s,dt);
                    continue;
                }
                if(s.onWall){Watch(i,ref s,dt);continue;}
                if(!combat&&!settled&&s.sortie){
                    // The garrison gathers inside the city until the round begins.
                    s.stepOrigin=s.pos;s.velocity=Vector2.zero;s.target=-1;s.ready=false;
                    continue;
                }
                s.stepOrigin=s.pos;
                if(CrossingMouth(ref s,dt))continue;
                int c=Cell(s.pos);
                Vector2 repel=PersonalSpace(i,ref s,c);
                int n=s.nation;
                var objective=Anchor(n,s.campPost>0?s.campPost-1:s.lane);
                float dir=Direction(n);
                var goal=objective;
                if(escort){
                    int raid=s.lane==1&&weights[n,1]>0&&HasCart(n)?
                        AllocateRaid(n,leadingCarts,s.raidCart-1,raidLoad):-1;
                    if(s.raidCart!=raid+1){s.raidCart=raid+1;s.replan=0;}
                    if(raid>=0)objective=goal=carts[raid];
                    float angle=raid>=0?s.seed:(s.lane==2?PI:0)+Sin(s.seed+clock*.22f)*1.44f;
                    goal+=Dir(angle)*(2.58f+Hash(i)*1.55f);
                }
                else if(!siege)goal+=Dir(s.seed+clock*.037f)*(2.6f+Hash(i)*6.8f);
                else{
                    // Unmatched fighters cover staggered positions instead of collapsing onto the last duel.
                    goal=Cover(i,in s,dir,objective);
                    if(!combat)goal.y=front-dir*(3.43f+Hash(i*29)*6.93f);
                }
                bool marching=s.arrivedAt>0&&clock-s.arrivedAt<6.4f;
                if(marching){
                    // Move up from the arrival lane, then let normal contact slots and cover take over.
                    float offset=(Across(i)-.5f)*Min(9,Spread*1.2f);
                    goal=Vector2.Lerp(objective+Vector2.right*offset,s.pos,.25f);
                }
                if(!RiderValid(s.nation,s.horse))s.horse=null;
                bool counter=combat&&s.role==2&&Countering(ref s);
                if((!combat&&s.swing.volley==0)||settled||s.role==2&&!inLine[i]&&!counter){s.target=-1;s.horse=null;}
                else if(!counter&&!s.swing.active&&(InitiativeSlot(i)+tick)%9==0)FindOpponent(i,ref s,objective);
                if(!counter&&s.target>=0&&s.target<count&&troops[s.target].onWall)s.target=-1;
                int foe=s.target;
                if(foe>=count || foe>=0 && (troops[foe].recover>0||allies[n,troops[foe].nation]))foe=s.target=-1;
                if(stage>=3)goal=paths.Project(goal);
                Vector2 look=goal-s.pos;
                Vector2 walk=look.normalized*Min(look.magnitude,marching?2.88f:2.2f);
                bool attacking=false;
                Vector2 focus=s.horse!=null?s.horse.pos:foe<0?goal:troops[foe].pos;
                bool pursuing=s.role!=2&&foe>=0&&troops[foe].role==2;
                if(s.role==2){
                    ArcherMovement(i,dt,ref s,RearPost(i,in s,objective),focus,foe>=0||s.horse!=null,ref look,ref walk,ref attacking);
                }else if(ringSeat[i]!=0&&s.horse!=null){
                    Circle(i,in s,ref look,ref walk,ref attacking);
                }else if(foe>=0||s.horse!=null){
                    look=focus-s.pos;
                    float range=s.role==1?Settings.Current.pikeRange:Settings.Current.bladeRange;
                    range*=Scale(s)/.89f;
                    if(s.horse!=null&&s.horse.InSaddle)range+=.27f;
                    float gap=look.magnitude-range;
                    var axis=look.normalized;
                    float orbit=Sin(clock*1.47f+s.seed)*.43f;
                    if(s.horse!=null&&!s.swing.active)
                        orbit+=FlankOrbit(i,s.horse,axis,look.magnitude);
                    if(s.role!=2&&foe>=0&&meleeLoad[foe]==2&&gap<1.6f)
                        orbit+=Sign(Sin(s.seed))*Clamp01(gap+.6f)*.75f;
                    float pace=pursuing?Settings.Current.pursuitSpeed:2.23f;
                    // Match a fleeing target's outward speed through the wind-up.
                    // Damage still requires the actual swept weapon edge to connect.
                    float running=pursuing?Clamp(Vector2.Dot(troops[foe].velocity,axis),0,pace*.7f):0;
                    walk=axis*Clamp(gap*(pursuing?3.8f:2.1f)+running,-1.92f,pace)
                         +new Vector2(axis.y,-axis.x)*orbit*(pursuing?.46f:1f);
                    attacking=gap<.31f && (stage<3||paths.Clear(s.pos,focus));
                    if(s.swing.active)walk*=pursuing?.78f:.37f;
                }
                if(marching&&s.role!=2&&!attacking&&look.sqrMagnitude>15)walk=walk.normalized*Max(walk.magnitude,2.88f);
                s.ready=attacking;
                // Only a real chase at close quarters or on an obstructed
                // route can trigger the recovery. Do not count line marches.
                bool dueling=s.role!=2&&s.horse!=null&&s.horse.commander&&s.horse.OnFoot&&ringSeat[i]==0;
                s.pursuitWait=s.role!=2&&(foe>=0||dueling)&&combat&&!attacking&&!s.swing.active&&
                    !marching&&((focus-s.pos).sqrMagnitude<100f||stage>=3&&s.replan>0)
                    ?Min(6f,s.pursuitWait+dt):0;
                if(s.role!=2&&stage>=3&&!attacking&&!settled){
                    var dest=focus;
                    if(!paths.Clear(s.pos,dest)){
                        if(clock>=s.replan||(s.waypoint-s.pos).sqrMagnitude<.13f||!paths.Clear(s.pos,s.waypoint)){
                            s.waypoint=paths.Next(s.pos,dest);
                            s.replan=clock+Settings.Current.routeInterval*(.85f+.05f*s.seed);
                        }
                        look=s.waypoint-s.pos;
                        if(s.pursuitWait>3f&&s.pos.y>20f){
                            // At a convex corner a following unit can overshoot and
                            // reacquire the previous node on every turn. Slide a short
                            // visible step along its edge if this advances on the foe.
                            var direct=(dest-s.pos).normalized;
                            var probe=s.pos+direct*.84f;
                            var push=paths.Project(probe)-probe;
                            if(push.sqrMagnitude>.001f){
                                var normal=push.normalized;
                                var tangent=new Vector2(normal.y,-normal.x);
                                float way=Vector2.Dot(tangent,direct);
                                if(Abs(way)<.12f)way=Vector2.Dot(tangent,look);
                                var slide=tangent*(Sign(way)*.84f)+normal*.20f;
                                if(paths.Walkable(s.pos+slide)&&paths.Clear(s.pos,s.pos+slide))look=slide;
                            }
                        }
                        walk=look.normalized*Min(pursuing?Settings.Current.pursuitSpeed:2.38f,look.magnitude*4);
                    }else s.replan=0;
                }
                bool transit=Travelling(in s)&&!settled;
                if(foe<0&&s.horse==null&&!s.swing.active){
                    if(s.gateMember>0)GateRoute(ref s,ref look,ref walk);
                    else if(transit)MarchRoute(i,ref s,ref look,ref walk);
                }
                if(counter&&NearestThreat(in s,out _)>=SafeShot+1.15f){
                    // A paid shot can interrupt a waiting position, never an ambush.
                    look=focus-s.pos;
                    walk=Vector2.zero;
                    attacking=s.ready=Abs(DeltaAngle(s.angle,Bearing(look)))<16;
                }else if(stage==2&&!show.Clearing&&!counter&&s.role!=2&&s.entrance.area==0){
                    // Hold the nearest edge instead of trying to cross the ram lane.
                    var post=new Vector2(Sign(s.pos.x)*(3.25f+10.62f*Hash(i)),9.5f-Hash(i+99)*20);
                    walk=Vector2.ClampMagnitude(post-s.pos,2.6f);look=Vector2.up;
                }
                if(mustering&&SouthernFile(n)){
                    // Queued reinforcements and the bow rank must not walk
                    // onto the objective before the opening bell either.
                    var south=new Vector2(s.role==2&&inLine[i]?firingPost[i].x:goal.x,SouthPost(i,s.role));
                    walk=Vector2.ClampMagnitude(south-s.pos,2.4f);
                    look=Vector2.up;
                }
                if(!combat)walk*=settled?0:transit?.66f:.46f;
                if(s.swing.stagger>0)walk*=(1-s.swing.stagger);
                if(show && show.LaneOpen>0){
                    float dx=s.pos.x-show.OpenX;
                    if(dir==show.Facing && Abs(dx)<3.16f)
                        walk.x+=Sign(dx)*show.LaneOpen*(3.16f-Abs(dx))*3.3f;
                }
                if(show)repel+=show.AvoidHorses(s.pos);
                if(stage==2&&!defending[s.nation]&&!settled)repel+=EvadeWall(s.pos);
                if(!settled){
                    bool engaged=(foe>=0||ringSeat[i]!=0||dueling)&&(focus-s.pos).sqrMagnitude<8;
                    if((tick+i)%7==0){
                        var centre=engaged?(focus+s.pos)*.5f:s.pos;
                        // Never steer a duel to open space beyond the attacker's
                        // side of the ferry. A pike would wind up and then be
                        // pushed out of range before its blade made contact.
                        s.terrainSteer=OpenGround(centre,engaged&&stage==1);
                    }
                    var avoid=AvoidFallen(s.pos,walk.normalized,1.25f,false);
                    var ground=avoid*(engaged?.48f:1)+s.terrainSteer*Settings.Current.fallenAvoidance;
                    if(dueling&&s.pursuitWait>2.5f){
                        // An assigned blade cannot close on a stationary general
                        // if fallen bodies continually turn it out of reach.
                        float limit=Lerp(4.8f,.20f*walk.magnitude,(s.pursuitWait-2.5f)/2f);
                        ground=Vector2.ClampMagnitude(ground,limit);
                    }else if(stage>=3&&s.replan>0&&s.pursuitWait>3f){
                        // Outside a tent the same casualty may keep pushing a pursuer
                        // across the last A* corner. Ease that bias only after several
                        // seconds of failed approach. Walls and live spacing stay hard.
                        float limit=Lerp(4.8f,.46f*walk.magnitude,(s.pursuitWait-3f)/2f);
                        ground=Vector2.ClampMagnitude(ground,limit);
                    }
                    repel+=ground;
                }
                s.velocity=Vector2.Lerp(s.velocity,Vector2.ClampMagnitude(walk+repel,Settings.Current.speed),Clamp01(dt*(s.swing.stagger>.4f?3:9)));
                var before=s.pos;
                s.pos+=s.velocity*dt;Bound(ref s);
                if(dt>.0001f)s.velocity=(s.pos-before)/dt;
                if(!s.swing.active&&!attacking&&s.velocity.sqrMagnitude>1.2f){
                    // Face the route on long moves. Retreating bowmen turn their
                    // shoulders to the threat again once free to take a shot.
                    if(s.role==2||foe<0||look.sqrMagnitude>9)look=s.velocity;
                }else if(!combat&&siege&&!transit&&s.swing.volley==0)look=Vector2.up*dir;
                if(look.sqrMagnitude>.013f)s.angle=MoveTowardsAngle(s.angle,Atan2(look.x,look.y)*Rad2Deg,dt*357);
            }
            SeparateBodies();
            Footwork(dt);
            MeasureRoad(dt);
            if(combat&&tick%15==0)SampleEngagements();
            if(combat&&show.Capturing&&(tick%60==0||stage==2&&tick%15==0&&OuterGuardCount<=2))LogFieldSpread();
            MoveArrows(dt);
            DrawTogether();
            PlanGuards();
            MakeThrust();
            for(int i=0;i<count;i++){
                ref var s=ref troops[i];
                if(s.recover>0)continue;
                if(s.target>=0&&troops[s.target].recover>0)s.target=-1;
                if(!RiderValid(s.nation,s.horse))s.horse=null;
                Prepare(ref s,i,s.ready,dt);
            }
            ResolveStrokes();
        }

        // Keep the exact transforms submitted for living soldiers. The two renderers
        // have different foot heights and scales. No dead poses or carts enter this list.
        struct WardPose { public int nation; public Matrix4x4 matrix; public float phase; }
        readonly WardPose[] wardPoses=new WardPose[Capacity];
        int wardCount;
        void RecordWard(in Fighter fighter,in Matrix4x4 pose){
            wardPoses[wardCount++]=new WardPose{nation=fighter.nation,matrix=pose,phase=fighter.seed};
        }
        internal int DrawWard(int mask,float age,bool gift){
            int lit=0;
            for(int i=0;i<wardCount;i++){
                ref var w=ref wardPoses[i];
                if((mask & (1<<w.nation))!=0 && show.ArmourFlash(w.matrix,w.phase,age,gift,false)) lit++;
            }
            return lit;
        }

        void FlushBatch(Uniform kit,Color team,ref int length){
            if(length<=0)return;
            var vat=kit.unit;
            vatProps.Clear();
            vatProps.SetFloat("_UseVAT",1);
            vatProps.SetColor("_Team",team);
            vatProps.SetVectorArray("_Motion",motion);
            vatProps.SetVectorArray("_Combat",combatPose);
            vatProps.SetVectorArray("_Stride",strides);
            int subs=Max(1,vat.bakedBaseMesh.subMeshCount);
            for(int sub=0;sub<subs;sub++){
                vatProps.SetFloat("_FieldGear",vat.GearAt(sub)?kit.gear:0);
                var material=vat.MaterialFor(sub);
                if(!material.enableInstancing)material.enableInstancing=true;
                Graphics.DrawMeshInstanced(vat.bakedBaseMesh,sub,material,batch,length,vatProps,ShadowCastingMode.On,true);
            }
            length=0;
        }

        void FlushRest(Uniform kit,Color team,int level){
            int length=restCounts[level];if(length==0)return;
            var mesh=kit.rests[level];
            restProps.SetColor("_Team",team);
            // The importer explicitly tags the body section. Untagged assets leave nothing behind.
            for(int sub=1;sub<mesh.subMeshCount;sub++){
                if(!kit.unit.GearAt(sub))continue;
                Graphics.DrawMeshInstanced(mesh,sub,kit.dropped,restBatches[level],length,restProps,
                    level==1?ShadowCastingMode.Off:ShadowCastingMode.On,true);
            }
            restCounts[level]=0;
        }
        void Update(){
            WarmInfantry();
            wardCount=0;
            float beforeStep=clock;
            if(!paused&&(!show||!show.LinkStalled)){
                float dt=Min(Time.deltaTime,.064f);
                arrowCount=0;
                clock+=dt;Step(dt);
            }
            UpdateFieldView();
            Shader.SetGlobalFloat("_BattleTime",clock);
            var cfg=Settings.Current;
            for(int n=0;n<4;n++){
                Color team=cfg.Team(n);
                if(HasCart(n))DrawWagon(carts[n],team);
                for(int role=0;role<3;role++){
                    var kit=uniforms[n*3+role];
                    if(kit!=null){
                        var vat=kit.unit;
                        int k=0;
                        float y=.625f+vat.yOffset,mul=Max(.05f,vat.scale);
                        // Reinforcements have explicit ownership, not round-robin indices.
                        for(int i=0;i<count;i++){
                            ref Fighter s=ref troops[i];if(s.nation!=n||s.role!=role||s.recover>0)continue;
                            float scale=Scale(s)*mul;
                            var pos=World(s.pos,y+Lift(s));
                            batch[k]=Matrix4x4.TRS(pos,Quaternion.Euler(ExitLean(in s),s.angle,0),Vector3.one*scale);
                            RecordWard(s,batch[k]);
                            float move=s.stride.Amount;
                            strides[k]=s.stride.Blend;
                            // The same four floats drive both body and held gear.
                            // Clear reused slots explicitly, including gate operators.
                            combatPose[k]=Vector4.zero;
                            if(!s.swing.active&&!s.onWall){
                                if(s.swing.stagger>0)
                                    combatPose[k]=new Vector4(cfg.flinchWeight*s.swing.flinch,1-s.swing.stagger,s.swing.recoilClip,s.swing.interruptedPose);
                                else if(s.role==0&&s.swing.brace>0){
                                    float give=.19f*Sin(PI*s.swing.guardKick)*cfg.flinchWeight;
                                    combatPose[k]=new Vector4(-s.swing.brace*(1-give),0,0,0);
                                }
                            }
                            if(s.onWall&&stage==2)motion[k++]=new Vector4(s.seed,show.CrewMotion(i),s.swing.stagger,5);
                            else if(show&&show.SaluteTime>=0&&show.Cheering(n)&&s.stamina>0&&
                                !s.onWall&&!s.absent&&!s.queued&&!s.behindDoor){
                                float lag=.26f*Hash(i+113);
                                combatPose[k]=strides[k]=Vector4.zero;
                                motion[k++]=new Vector4(s.seed,0,Clamp01((show.SaluteTime-lag)/(2.6f-lag)),6f);
                            }
                            else motion[k++]=s.swing.active
                                ? new Vector4(s.seed,move,Clamp01(s.swing.time),1f+.1f*s.swing.form)
                                : new Vector4(s.seed,move,s.stride.Phase,-1f);
                        }
                        int uniformBit=1<<(n*3+role);
                        if(k>0&&kit.asset&&(reportedUniforms&uniformBit)==0&&(Application.isEditor||show&&show.Exercising)){
                            reportedUniforms|=uniformBit;
                            Debug.Log($"[InfantryDraw] nation={n} role={role} body={kit.asset.batch} actors={k}");
                        }
                        float deathSpan=vat.deathClip.w>.05f?vat.deathClip.w:.61f;
                        Vector3 eye=fieldCamera?fieldCamera.transform.position:Vector3.zero;
                        float basis=fieldCamera?Tan(fieldCamera.fieldOfView*.5f*Deg2Rad)/.51f:0;
                        foreach(var f in fallen){
                            if(f.rider!=null||f.faction!=n||f.role!=role||!FieldVisible(in f)||!InFrame(in f))continue;
                            float age=clock-f.time;
                            bool crew=f.rise>0;
                            // Wall crews operated bare-handed. Never leave a sword or
                            // shield on the parapet or play a loose metal impact there.
                            if(crew&&age>=deathSpan)continue;
                            if(!crew&&show&&CrossedLanding(beforeStep,clock,f.time,.69f*deathSpan))show.Footfall(false);
                            float u=Clamp01(age/deathSpan);
                            float travel=SmoothStep(0,1,Clamp01(u*1.52f));
                            // Maps share a 0.600 m deck. The 25 mm sole clearance
                            // belongs to the live rig, not the grounded weapons.
                            float seat=!crew&&kit.asset?SmoothStep(0,1,InverseLerp(.47f,.72f,u)):0;
                            var pos=World(Vector2.Lerp(f.origin,f.pos,travel),y+f.rise-.023f*seat);
                            if(seat>0&&f.pos.y< -30.0f){
                                // Limit the item's reach, not the fighter's position.
                                float edge=15.65f-f.size*mul*(role==1?1.98f:role==2?1.62f:1.31f);
                                pos.x=Lerp(pos.x,Clamp(pos.x,-edge,edge),seat);
                            }
                            var angle=LerpAngle(f.startYaw,f.angle,travel);
                            var matrix=Matrix4x4.TRS(pos,Quaternion.Euler(0,angle,0),Vector3.one*(f.size*mul));
                            float span2=(pos-eye).sqrMagnitude*basis*basis/(f.size*f.size);
                            // All distances use the same final pose. A zoom never puts
                            // a settled casualty back into the animated, standing batch.
                            int lod=span2<12*12?2:span2>23*23?1:0;
                            if(!kit.rests[lod])lod=2;
                            if(age>=deathSpan&&kit.rests[lod]){
                                if(restCounts[lod]==Capacity)FlushRest(kit,team,lod);
                                restBatches[lod][restCounts[lod]++]=matrix;
                                continue;
                            }
                            if(k==Capacity)FlushBatch(kit,team,ref k);
                            batch[k]=matrix;
                            combatPose[k]=new Vector4(1,0,0,f.interrupted);
                            strides[k]=f.stride;
                            motion[k++]=new Vector4(f.seed,f.pace,SmoothStep(0,1,u),2f);
                        }
                        FlushBatch(kit,team,ref k);
                        FlushRest(kit,team,0);
                        FlushRest(kit,team,1);
                        FlushRest(kit,team,2);
                        continue;
                    }
                }
            }
            FlushArrows();
        }
    }
}
