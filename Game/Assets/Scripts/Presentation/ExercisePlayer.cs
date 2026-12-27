using System.Collections;
using UnityEngine;
using UnityEngine.Networking;
using Fenghuo.Game.Network;

namespace Fenghuo.Game.Presentation
{
    [DefaultExecutionOrder(-100)]
    public sealed partial class ExercisePlayer : MonoBehaviour
    {
        public System.Action<UnityBattleSnapshot> Apply;
        public string endpoint;
        public UnityBattleSnapshot latest;
        public bool Playing => timeline!=null||review!=null;
        public float Elapsed=>elapsed;
        internal int DisplaySeconds=>timeline!=null?Mathf.FloorToInt(elapsed+clearWait):-1;
        public bool CloseReel{get;private set;}
        public float Duration=>timeline!=null?(timeline.frames.Length-1)*.5f+FinaleSeconds+clearWait:review?.matchDurationSeconds??0;
        float clearWait;
        float lastStandElapsed,aloneSeconds,attackerWait;
        readonly int[] campCount=new int[3];
        Battle.LegionFormationSystem army;
        internal string StandNote { get;private set; }
        internal int AidCountdown=>timeline==null?0:checkpointAid>0&&director.Area==observedArea?checkpointAid:
            StandNote!=null&&attackerWait>0?Mathf.CeilToInt(45-attackerWait):0;
        bool armiesPresent,engaged;
        long priorContacts;
        // Do not infer a counterattack from an empty court or from hits at
        // another stronghold. The last scripted frame can arrive after contact.
        void WatchCourt(){
            if(engaged||director.Area!=4||director.Marching||index<1)return;
            var frame=timeline.frames[index-1];
            if(!frame.Campaign||frame.nations==null)return;
            if(!army)army=GetComponent<Battle.LegionFormationSystem>();
            if(!army)return;
            long contacts=0;
            bool attack=false,defence=false;
            foreach(var n in frame.nations){
                if(n==null||n.side is not ("Attacker" or "Defender"))continue;
                contacts+=army.ReadFieldPresence(n.id,campCount);
                army.GetArmyStatus(n.id,out var living,out _,out _);
                if(n.side=="Attacker")attack|=living>0;
                else defence|=living>0;
            }
            if(armiesPresent&&contacts>priorContacts)engaged=true;
            armiesPresent=attack&&defence;
            priorContacts=contacts;
        }

        // A recorded frame contains scripted objective HP, not a list of the
        // surviving bodies. Hold only its final verdict. Unity keeps running
        // contact, movement, staged arrivals and the configured palace entrances.
        bool AwaitLastStand(UnityBattleSnapshot verdict,float dt){
            if(!verdict.settled||!verdict.Campaign||director.Area!=4||
               verdict.nations==null||verdict.strongholds==null)return false;
            var throne=System.Array.Find(verdict.strongholds,h=>h.id=="wangqitai");
            if(throne==null)return false;
            if(!army)army=GetComponent<Battle.LegionFormationSystem>();
            if(!army)throw new System.InvalidOperationException("An exercise needs the army in its own scene");
            int attack=0,defence=0,waiting=0,inbound=0,onFlag=0;
            string claimant=null,holder=null;
            int strongest=0;
            foreach(var n in verdict.nations){
                if(n==null||n.side is not ("Attacker" or "Defender"))continue;
                army.GetArmyStatus(n.id,out int living,out _,out _);
                int k=n.id switch{"Chu"=>1,"Yan"=>2,"Zhao"=>3,_=>0};
                int pending=army.DrillPending(k)+director.PendingLeaders(n.id);
                if(n.side=="Defender"){
                    holder??=n.id;defence+=living;waiting+=pending;
                    continue;
                }
                attack+=living;inbound+=pending;
                army.ReadFieldPresence(n.id,campCount);
                onFlag+=campCount[0];
                if(campCount[0]>strongest){strongest=campCount[0];claimant=n.id;}
            }
            lastStandElapsed+=dt;
            attackerWait=engaged&&defence>0&&attack+inbound==0?attackerWait+dt:0;
            bool empty=defence+waiting==0&&director.GuardAtArms==0;
            aloneSeconds=empty&&attack>0&&onFlag>0?aloneSeconds+dt:0;
            bool claim=aloneSeconds>=7;
            if(!claim&&lastStandElapsed<105&&attackerWait<45){
                StandNote=attackerWait>0?BattleOverlay.ReliefClock(Mathf.CeilToInt(45-attackerWait)):
                    !empty?"王旗决战 · 守军尚余 "+(defence+waiting)+" 人":
                    onFlag==0?"守军已清 · 攻军进台":"攻方夺旗 · 还需 "+Mathf.CeilToInt(7-aloneSeconds)+" 秒";
                return true;
            }
            StandNote=null;
            string label=string.Join("、",System.Array.ConvertAll(System.Array.FindAll(verdict.nations,
                n=>n?.side==(claim?"Attacker":"Defender")),n=>n.name));
            throne.attackersPresent=onFlag;throne.defendersPresent=defence;
            throne.status=claim?"Breached":"Active";
            throne.occupationSeconds=claim?7:0;
            throne.ownerNation=claim?claimant:holder;
            throne.currentHp=claim?0:Mathf.Max(1,throne.currentHp);
            verdict.winnerSummary=claim?"进攻方【"+label+"】攻破王旗台，大获全胜！":
                attackerWait>=45?"攻方兵力耗尽，45 秒内没有援军，防守方【"+label+"】反击获胜！":
                "倒计时结束，王旗台屹立不倒！防守方【"+label+"】守土告捷！";
            if(!claim&&verdict.recentVisualEvents!=null)
                verdict.recentVisualEvents=System.Array.FindAll(verdict.recentVisualEvents,
                    e=>e.actionType!="StrongholdBreached"||e.targetStrongholdId!="wangqitai");
            Debug.Log($"[LastStand] outcome={(claim?"attack":"defence")} alive={attack} defence={defence} waiting={waiting} onFlag={onFlag} held={aloneSeconds:R} inbound={inbound} waitForAid={attackerWait:R} elapsed={lastStandElapsed:R} engaged={(engaged?1:0)}");
            return false;
        }
        SiegeDirector director;
        // The offline camera renders this recording at 15 fps for 30 fps playback.
        float FinaleSeconds{
            get{
                var last=timeline.frames[timeline.frames.Length-1];
                if(last.settled&&last.strongholds!=null)
                    foreach(var h in last.strongholds)
                        if(h.id=="wangqitai"&&h.status=="Breached")return recording ? 6+2*FlagRite.Duration
                            : (3+FlagRite.Duration)*Mathf.Max(1,Time.timeScale);
                // Allow the entire defensive victory fanfare and its room tail
                // to decay even when the offline footage is played at 2x.
                return recording ? 12.4f : 6;
            }
        }
        Drill timeline;
        UnityBattleSnapshot review;
        string reviewSource;
        int loadGeneration;
        float elapsed;
        int index;
        bool loading;
        string option,modeOverride;
        bool recording;
        int cycle=-1;
        static readonly string[] Modes={"DuelSiege","DualAlliance","ThreeSiegeOne","OneSiegeThree","FourSeals","DiplomacyWar"};
        public void All(){
            if(Playing||loading){Restore();return;}
            cycle=0;StartCoroutine(Load());
        }

        // The review has a disposable roster. Never borrow participants, recent
        // events, faction buffs, camera targets or mutable objectives from live.
        static UnityBattleSnapshot NewReview(UnityBattleSnapshot source,int seconds){
            bool duel=source.Duel;
            if(duel&&(source.NationAt(0)<0||source.NationAt(1)<0))return null;
            var countries=new UnityNationState[4];
            for(int i=0;i<4;i++){
                var n=source.nations[i];
                if(n==null||n.id is not ("Qi" or "Chu" or "Yan" or "Zhao"))return null;
                for(int j=0;j<i;j++)if(countries[j].id==n.id)return null;
                countries[i]=new UnityNationState{id=n.id,name=n.name,shortName=n.shortName,primaryColor=n.primaryColor,
                    side=duel?n.side:n.id is "Qi" or "Chu"?"Attacker":"Defender"};
            }
            // Both armies are already within bow range on this field. Reserve
            // infantry still enter via the open gate and riders via the camps.
            var points=new UnityStrongholdState[5];
            points[0]=new UnityStrongholdState{id="qinglandu",stageOrder=1,status="Breached",name="青岚渡",maxHp=1000};
            points[1]=new UnityStrongholdState{id="yunjinguan",stageOrder=2,status="Breached",name="云津关",maxHp=1000};
            for(int lane=1;lane<=3;lane++)points[lane+1]=new UnityStrongholdState{
                id="sanyintai_"+lane,name=SceneBuilder.BattlefieldScenes.CampName(lane),stageOrder=3,
                status="Active",laneIndex=lane,maxHp=800,currentHp=800,ownerNation=duel?countries[source.NationAt(1)].id:"Yan"};
            return new UnityBattleSnapshot{
                exercise=true,battleId="review-"+System.Guid.NewGuid().ToString("N"),phase="Fighting",
                mode=duel?"DuelSiege":"DualAlliance",defenderTroopMultiplier=source.defenderTroopMultiplier,roundNumber=1,remainingSeconds=seconds,matchDurationSeconds=seconds,
                camera=new UnityCameraControlState{qualityLevel=source.camera?.qualityLevel,vfxLevel=source.camera?.vfxLevel,
                    overviewZoom=source.camera?.overviewZoom??1},nations=countries,strongholds=points,
                recentVisualEvents=System.Array.Empty<UnityVisualActionEvent>()};
        }

        internal bool BeginReview(SiegeDirector owner,int seconds){
            if(loading||timeline!=null||latest?.AllowsPreview!=true||latest.nations.Length!=4||
               latest.exercise||owner.LinkStalled||Apply==null)return false;
            var local=NewReview(latest,seconds);
            if(local==null)return false;
            director=owner;
            reviewSource=latest.battleId;
            review=local;
            elapsed=0;
            Apply(local);
            return true;
        }
        internal bool Reviewing(UnityBattleSnapshot snapshot)=>review!=null&&snapshot==review;
        internal void EndReview(){if(review!=null)Restore();}

        IEnumerator Start(){
            var args=System.Environment.GetCommandLineArgs();
            int i=System.Array.IndexOf(args,"-exercise");
            if(i<0)yield break;
            int m=System.Array.IndexOf(args,"-drill-mode");
            if(m>=0&&m+1<args.Length&&System.Array.IndexOf(Modes,args[m+1])>=0)modeOverride=args[m+1];
            recording=System.Array.IndexOf(args,"-siege-reel")>=0;
            CloseReel=recording&&System.Array.IndexOf(args,"-combat-detail")>=0;
            option=i+1<args.Length && int.TryParse(args[i+1],out var seed)?"&seed="+seed:"";
            while(Time.time<3.8f || latest==null)yield return null;
            yield return Load();
        }

        IEnumerator Load(){
            if(loading||review!=null)yield break;
            if(latest?.AllowsPreview!=true){cycle=-1;yield break;}
            int token=++loadGeneration;
            reviewSource=latest.battleId;
            loading=true;
            string mode=cycle>=0?Modes[cycle]:(modeOverride??latest?.mode??"DuelSiege");
            director=GetComponent<SiegeDirector>();
            bool full=cycle<0&&!recording;
            using var req=UnityWebRequest.Get(endpoint+"/api/exercise?mode="+mode+option+"&full="+(full?"true":"false"));
            req.timeout=10;
            yield return req.SendWebRequest();
            // Cancelling an in-flight preview must not clear a newer request's
            // loading flag, much less replace a new battle with old footage.
            if(token!=loadGeneration)yield break;
            loading=false;
            if(latest?.AllowsPreview!=true||reviewSource!=latest.battleId){Restore();yield break;}
            if(req.result!=UnityWebRequest.Result.Success){Debug.LogWarning(req.error);Restore();yield break;}
            var drill=JsonUtility.FromJson<Drill>(req.downloadHandler.text);
            if(drill?.frames==null||drill.frames.Length<2){Restore();yield break;}
            lastStandElapsed=aloneSeconds=attackerWait=0;StandNote=null;
            priorContacts=0;armiesPresent=engaged=false;
            timeline=drill;elapsed=clearWait=0;index=0;ResetCheckpoints();
            if(!recording)Time.timeScale=cycle>=0?2:Core.BattleSettings.Current.demoSpeed;
            Debug.Log($"[Exercise] mode={mode} seed={timeline.seed} gifts={timeline.gifts} seconds={Duration}");
        }

        void Restore(){
            loadGeneration++;
            loading=false;
            if(timeline!=null)Time.timeScale=1;
            StandNote=null;timeline=null;review=null;reviewSource=null;cycle=-1;
            if(director==null)director=GetComponent<SiegeDirector>();
            if(director!=null)director.ResetToLive();
            if(latest!=null)Apply(latest);
        }

        // Leave rehearsal before applying the first real roster or a new room.
        public bool ReturnForLiveSnapshot(){
            if((!Playing&&!loading)||latest?.AllowsPreview==true&&latest.battleId==reviewSource)return false;
            Restore();return true;
        }

        public void Toggle(){if(Playing||loading)Restore();else StartCoroutine(Load());}
        void Update(){
            if(!recording && Input.GetKeyDown(KeyCode.F6)){All();return;}
            if(!recording && Input.GetKeyDown(KeyCode.F7)){Toggle();return;}
            if(timeline==null||loading)return;
            float dt=Mathf.Min(.08f,Time.deltaTime);
            if(index>0&&index<timeline.frames.Length&&AwaitCheckpoint(dt)){clearWait+=dt;return;}
            WatchCourt();
            while(index<timeline.frames.Length && index*.5f<=elapsed){
                var snapshot=timeline.frames[index];
                if(AwaitLastStand(snapshot,dt)){clearWait+=dt;return;}
                index++;
                snapshot.exercise=true;
                Apply(snapshot);
                if(director.Marching||director.Clearing)break;
                if(snapshot.settled)Debug.Log("[Exercise] "+snapshot.winnerSummary);
            }
            elapsed+=Mathf.Min(.08f,Time.deltaTime);
            if(elapsed>Duration-clearWait+.2f && !recording && !director.ChangingFlag){
                if(cycle>=0&&cycle+1<Modes.Length){cycle++;StartCoroutine(Load());}
                else Restore();
            }
        }
    }
}
