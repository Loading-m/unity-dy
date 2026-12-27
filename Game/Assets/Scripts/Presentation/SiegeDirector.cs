using UnityEngine;
using Settings = Fenghuo.Game.Core.BattleSettings;
using System.Collections.Generic;
using Fenghuo.Game.Network;
using static UnityEngine.Mathf;

namespace Fenghuo.Game.Presentation
{
    public sealed partial class SiegeDirector : MonoBehaviour
    {
        sealed class Cue
        {
            public UnityVisualActionEvent data;
            public Color team;
            public int faction,wardMask,arrivals,formIndex,routeLane;
            public bool infantry,held,released,recovered;
            public Rider captain;
            public string title,detail,nation;
            public float age,span,x,z,dir,hit,scale,eligibleAt;
            public bool didHit,preview,fired;
            public string Type=>data.actionType;
            public Cue RibbonCopy()=>(Cue)MemberwiseClone();

            public void Retitle(string next){
                if(string.IsNullOrEmpty(nation)||nation=="战"||nation==next)return;
                // Only replace text in country fields created here, never
                // replace arbitrary matches in a viewer name or gift label.
                var old=nation;
                nation=next;
                if(title!=null&&title.StartsWith(old+"军",System.StringComparison.Ordinal))
                    title=next+title.Substring(old.Length);
                if(string.IsNullOrEmpty(detail)||data==null)return;
                if((Type=="StrongholdBreached"||Type=="MarshalReport")&&detail.StartsWith(old,System.StringComparison.Ordinal))
                    detail=next+detail.Substring(old.Length);
                else if((Type=="DrumBeat"||Type=="WarDrumBurst"||detail.EndsWith(" / "+old+"军",System.StringComparison.Ordinal))&&
                    detail.EndsWith(old+"军",System.StringComparison.Ordinal))
                    detail=detail.Substring(0,detail.Length-old.Length-1)+next+"军";
            }
        }

        readonly List<Cue> active=new(16);
        Cue reserveLead;
        // An attack column needs several seconds to traverse the open gate.
        // Keep its camera cue independent of both the toast and the actual units.
        long crossingColumn;
        float columnSince, columnAge;
        public bool WatchingColumn=>crossingColumn!=0 && columnAge>0;
        void WatchArrivals(float dt){
            if(crossingColumn==0)return;
            if(clock-columnSince>21 || Area!=3 || Finished){
                crossingColumn=0;return;
            }
            if(!legion.ArrivalCenter(crossingColumn,out var centre) || centre.z<16.2f ||
               Breaching || Marching || Focus>.04f || MarshalWeight>.15f){
                if(columnAge>0)crossingColumn=0;
                return;
            }
            columnAge+=dt;
            const float duration=4.32f;
            if(columnAge>=duration){crossingColumn=0;return;}
            ReinforcementFocus=centre;
            ReinforcementWeight=Ease(columnAge/.85f)*Ease((duration-columnAge)/1.08f);
        }
        static int CueRank(Cue c)=>c.Type=="GeneralEntrance"?6:
            c.Type=="CavalryCharge"||c.Type=="StrongholdBreached"?5:c.data.giftCount>0?4:c.Type=="MarshalReport"?3:1;
        Cue Headline(bool forCamera=false){
            if(!forCamera&&skillTitle!=null&&!Finished)return skillTitle;
            Cue best=null;
            // Newest of the highest priority. Camera, glint, name and colors
            // must follow the same event, even across one burst of gifts.
            for(int i=active.Count-1;i>=0;i--){
                var q=active[i];
                if(q.recovered||q.age<0 || q.age>=q.span-.11f)continue;
                if(!forCamera&&q.data.giftCount>0&&
                   (q.data.suppressGiftBanner||!q.preview&&!Exercising&&!q.released))continue;
                if(best==null || CueRank(q)>CueRank(best))best=q;
            }
            if(!forCamera&&frontRibbon!=null&&best?.Type!="StrongholdBreached"&&best?.Type!="MarshalReport")
                return frontRibbon;
            return best;
        }
        void TrackCart(Cue q){
            if(state?.mode!="DragonEscort"||!legion||q.data.giftCount<=0)return;
            var cart=legion.Cart(q.faction);
            q.x=cart.x;q.z=cart.y;
            if(q.Type=="CavalryCharge"||q.Type=="GeneralEntrance"){
                q.x+=q.x>0?-2.4f:2.4f;
                q.z=Max(26,q.z);q.scale=.88f;
            }
        }
        readonly Dictionary<string,AudioClip> clips=new();
        readonly Dictionary<string,float> lastPlayed=new();
        AudioSource ambience,foley;
        float occupied,quietUntil;
        float SoundTime=>captureDir!=null&&frame>=0?frame/30f:Time.unscaledTime;
        FieldMesh smoke;
        new FieldMesh light;
        MountedLegion mounted;
        CombatFeedback feedback;
        Camera feedbackView;
        float feedbackDelta;
        string match;
        long lastSequence;

        bool firstSnapshot;
        readonly Queue<UnityVisualActionEvent> offices=new();
        // One short acknowledgement per command, independent of the gift
        // queue, war reports, camera cuts and sound mix.
        readonly string[] orderLabels=new string[3];
        readonly int[] orderCountry=new int[3];
        readonly float[] orderUntil=new float[3];
        public string OrderLabel(int index)=>index>=0&&index<3&&Time.unscaledTime<orderUntil[index]?orderLabels[index]:null;
        float officeAge;
        public Vector3 ReinforcementFocus {get;private set;}
        public float ReinforcementWeight {get;private set;}
        UnityBattleSnapshot state;
        float clock,front=-2,shake;
        public int Area {get;private set;}=1;
        int quality=3;
        bool fighting,paused,muted;
        float reel=-1;
        int nextDemo,oneShot=-1;
        ExercisePlayer reviewPlayer;
        public float LaneOpen { get; private set; }
        public float SideWeight { get; private set; }
        public float OpenX { get; private set; }
        public float Focus { get; private set; }
        public float Shake=>shake;
        public bool Finished=>state?.settled==true;
        public bool Exercising=>state?.exercise==true;
        public float ReelSeconds=>Showing?Max(0,state.matchDurationSeconds-reel):0;
        public Vector3 FocusPoint { get; private set; }
        public float Facing { get; private set; }
        public bool IsMarshal { get; private set; }
        public bool Muted=>muted;
        public static readonly string[] Names={"小心心","大啤酒","棒棒糖","加油鸭","Thuglife","礼花筒","热气球","跑车","玫瑰","比心","嘉年华"};
        static readonly string[] Actions={"SpawnTroop","SpawnTroop","ArrowRain","ArrowRain","CavalryCharge","ShieldDome","GeneralEntrance","GeneralEntrance","AttackSpeed","HeavyStrike","MarshalSkill"};
        static readonly string[] DemoIds={"Qi","Chu","Yan","Zhao","Yan","Qi","Qi","Zhao","Chu","Yan","Zhao"};
        static readonly float[] ShowTimes={.6f,2.95f,5.45f,8.24f,11.24f,16,20,25.3f,30,33,35.2f};
        static readonly Color gold=new(1,.626f,.122f);
        static readonly Color ice=new(.15f,.91f,1);
        static readonly Color ember=new(1,.223f,.057f);
        static readonly Color white=new(1,.93f,.57f);
        static Vector3 V(float x,float y,float z)=>new(x,y,z);
        static Color Alpha(Color c,float a){c.a=Clamp01(a);return c;}
        static float Rand(int seed)=>Repeat(Sin(13.281f*seed+2.28f)*16284.317f,1);
        static float Ease(float value)=>SmoothStep(0,1,Clamp01(value));

        void Awake()
        {
            smoke=new FieldMesh(false); light=new FieldMesh(true);
            feedback=new CombatFeedback(smoke,light);
            mounted=new MountedLegion(smoke,light);
            if(!FindObjectOfType<AudioListener>())gameObject.AddComponent<AudioListener>();
            ambience=gameObject.AddComponent<AudioSource>();
            var signal=new GameObject("军令与战斗声");
            signal.transform.SetParent(transform,false);
            foley=signal.AddComponent<AudioSource>();
            audioEdge=signal.AddComponent<ForegroundRelease>();
            foreach(string key in new[]{"Battle","Gallop","Marshal","Volley","Ward","Clash","Banner","Whinny","Breach","Ram","Seize","DragonThrust","Crescent","ReturnLance"})
                clips[key]=Resources.Load<AudioClip>("Audio/"+key);
            var cfg=Settings.Current;
            void Use(string id,AudioClip clip){if(clip)clips[id]=clip;}
            Use("Battle",cfg.battle);Use("Gallop",cfg.gallop);Use("Whinny",cfg.whinny);
            Use("Banner",cfg.banner);Use("Clash",cfg.clash);Use("Volley",cfg.volley);
            Use("Ward",cfg.ward);Use("Marshal",cfg.marshal);Use("Breach",cfg.breach);Use("Ram",cfg.ram);Use("Seize",cfg.seize);
            LoadScore(cfg);
            ambience.playOnAwake=foley.playOnAwake=false;
            // Render-only exports keep their cue sheets, never play two hours
            // of offline capture on the host's speakers or edit player preferences.
            SetMute(PlayerPrefs.GetInt("SiegeMuted")==1 ||
                System.Array.IndexOf(System.Environment.GetCommandLineArgs(),"-siege-reel")>=0);
            InitGate();
            BeginCaptureIfRequested();
        }

        void SetMute(bool value)
        {
            muted=ambience.mute=foley.mute=value;
        }
        public void ToggleMute(){
            SetMute(!muted);
            PlayerPrefs.SetInt("SiegeMuted",muted?1:0);
        }
        string beforeDrill;
        long liveSequence;
        public void ResetToLive(){
            reel=-1;reviewPlayer=null;ResetRibbons();ClearRite();
            active.Clear();ClearRiders();ResetMix();feedback.Clear();
            Focus=0;LaneOpen=0;SideWeight=0;
            match=null;siegeId=null;lastSequence=0;emptyTime=0;crossingColumn=0;
        }
        void RefreshStandards(){
            // Existing riders stay alive across a mid-match renaming, even
            // when dismounted or waiting behind the gate. Keep formation,
            // camera and cue age intact. Prefer the same stable slot as flags.
            foreach(var r in cavalry)r.Nameplate(mounted.StandardAt(r.faction));
            foreach(var seat in officers)
                if(seat?.actor!=null)seat.actor.Nameplate(mounted.StandardAt(seat.actor.faction));
            void Label(Cue q){
                if(q!=null&&q.faction>=0&&q.faction<4)q.Retitle(mounted.StandardAt(q.faction));
            }
            foreach(var q in active)Label(q);
            foreach(var q in ribbons)Label(q);
            foreach(var q in defOrders)Label(q);
            foreach(var q in atkOrders)Label(q);
            Label(frontRibbon);Label(working);Label(skillTitle);Label(reserveLead);
            for(int i=0;i<orderLabels.Length;i++){
                if(string.IsNullOrEmpty(orderLabels[i])||Time.unscaledTime>=orderUntil[i])continue;
                orderLabels[i]=mounted.StandardAt(orderCountry[i])+"·令"+(i+1)+
                    (orderLabels[i].EndsWith("援",System.StringComparison.Ordinal)?"援":"");
            }
        }

#if UNITY_EDITOR
        public static void VerifyStandards(){
            void Check(bool ok){if(!ok)throw new System.Exception("阵营名牌更新失败");}
            var r=new Rider{commander=true,faction=1,hp=4,horseHp=0,serial=731};
            r.Nameplate("朱雀","攻 · 朱雀公子");r.Nameplate("蜀");
            Check(r.title=="蜀攻 · 朱雀公子"&&r.serial==731&&r.hp==4&&r.horseHp==0);
            r.Nameplate("吴"," · "+PalaceTitle);r.Nameplate("玄武");
            Check(r.title=="玄武 · "+PalaceTitle);
            var q=new Cue{nation="朱雀",title="朱雀军减伤 20%",data=new UnityVisualActionEvent{actionType="DrumBeat"},
                detail="朱雀公子 · 朱雀军",age=1.3f};
            q.Retitle("蜀");q.Retitle("蜀");
            Check(q.title=="蜀军减伤 20%"&&q.detail=="朱雀公子 · 蜀军"&&q.age==1.3f);
            q.data.actionType="MarshalReport";q.detail="蜀攻 · 朱雀公子";q.Retitle("楚");
            Check(q.detail=="楚攻 · 朱雀公子");
            Debug.Log("[Standards] PASS active, dismounted, palace and queued labels");
        }
#endif

        public void Sync(UnityBattleSnapshot snapshot)
        {
            // Preserve the live cursor while a detached roster owns the field.
            // At takeover only new events, including the first join, may replay.
            if(snapshot.exercise&&state?.exercise!=true){
                beforeDrill=match;liveSequence=lastSequence;
            }
            firstSnapshot=state==null;
            if(snapshot.battleId!=match||snapshot.settled&&state?.settled!=true)ResetRibbons();
            bool matchChanged=snapshot.battleId!=match;
            bool endedNow=snapshot.settled&&state!=null&&!state.settled&&!matchChanged;
            bool claim=endedNow&&Area==4;
            int oldOwner=claim?Owner("wangqitai",2):2;
            if(matchChanged)ClearRite();
            if(matchChanged||snapshot.settled)ClearSkills();
            if(matchChanged){
                ClearDeliveries();
                offices.Clear();officeAge=0;ReinforcementWeight=0;fieldMarshal=null;marshalAt=-10;
                ResetMix();ClearRiders();match=snapshot.battleId;emptyTime=0;
                lastSequence=!snapshot.exercise&&match==beforeDrill?liveSequence:0;
                if(!snapshot.exercise)beforeDrill=null;
                active.Clear();
            }
            if(matchChanged||snapshot.settled||snapshot.phase=="Paused")ClearWounds();
            state=snapshot;
            if(mounted.SetStandards(snapshot.nations))RefreshStandards();
            TrackGate(snapshot);
            if(matchChanged)ResetWall();
            paused=snapshot.phase=="Paused";
            fighting=snapshot.phase=="Fighting"||snapshot.phase=="FinalBattle";
            quality=snapshot.camera?.vfxLevel switch{"low"=>1,"medium"=>2,_=>3};
            feedback.Quality=quality;
            float previousFront=front;
            Area=SceneBuilder.BattlefieldScenes.Resolve(snapshot,matchChanged?1:Area);
            MusterPalaceGuard(snapshot);
            if(claim)ClaimStandard(oldOwner);
            if(endedNow&&!ChangingFlag)SetResult();
            front=SceneBuilder.BattlefieldScenes.Front(Area);
            if(previousFront!=front&&!matchChanged){FinishCast();skillTitle=null;AdvanceCavalry();}
            if(matchChanged||previousFront!=front||snapshot.settled)System.Array.Clear(orderUntil,0,3);
            if(Area!=2||snapshot.settled)ClearOrders();
            if(matchChanged||previousFront!=front||snapshot.settled){feedback.Clear();crossingColumn=0;}
            if(previousFront!=front || snapshot.settled){
                ClearWounds();
                active.Clear();Focus=0;LaneOpen=0;
                if(!matchChanged&&!snapshot.settled && Area>=3 && reserveLead!=null){
                    var r=reserveLead.captain;
                    if(r!=null&&r.hp>0&&!r.inside&&!r.retired){
                        reserveLead.released=true;reserveLead.held=false;
                        reserveLead.age=-1.9f;reserveLead.span=3.36f;
                        reserveLead.title=r.commander?"守将出战":"守骑出战";
                        reserveLead.x=r.pos.x;reserveLead.z=r.pos.y;
                        active.Add(reserveLead);
                    }
                }
                reserveLead=null;
            }
        }

        public bool Waiting=>state?.phase=="Preparing"&&!state.exercise&&!Showing&&
            state.nations!=null&&!System.Array.Exists(state.nations,n=>n.activePlayers>0);
        public void Dispatch(UnityBattleSnapshot snapshot,Battle.LegionFormationSystem army)
        {
            legion=army;
            ReadStock(snapshot);
            bool orders=snapshot.deliveryLedger&&!snapshot.exercise;
            if(orders)ReceiveSorties(snapshot);
            bool commands=snapshot.commandLedger&&!snapshot.exercise;
            if(commands)ReceiveCommands(snapshot);
            if(snapshot.recentVisualEvents==null)return;
            long now=System.DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            foreach(var e in snapshot.recentVisualEvents){
                if(e.sequence<=lastSequence)continue;
                lastSequence=e.sequence;
                if(snapshot.settled||orders&&IsSortie(e)||commands&&IsCommand(e))continue;
                if(snapshot.Duel&&!string.IsNullOrEmpty(e.nationId)&&!snapshot.Playing(Faction(e.nationId)))continue;
                if(snapshot.exercise && e.actionType=="SpawnTroop" && e.giftCount==0)continue;
                // New defensive units must be applied before any clearance acknowledgement.
                bool criticalSortie=!snapshot.exercise && e.giftCount>0 &&
                    (e.actionType=="CavalryCharge"||e.actionType=="GeneralEntrance"||e.actionType=="SpawnTroop"&&e.infantryCount>0) &&
                    Clearing && now-e.timestampMs<=90000;
                if(!snapshot.exercise && !criticalSortie && ((firstSnapshot && now-e.timestampMs>1400)||now-e.timestampMs>6500))continue;
                if(e.actionType=="MoveLane"){
                    if(!paused&&!snapshot.settled&&e.lane>=1&&e.lane<=3&&snapshot.nations!=null&&
                       (snapshot.exercise||now-e.timestampMs<=1900)){
                        foreach(var country in snapshot.nations)if(country.id==e.nationId){
                            bool rally=army.CallReserves(Faction(country.id));
                            if(rally)Play("Entry",.46f);
                            orderCountry[e.lane-1]=Faction(country.id);
                            orderLabels[e.lane-1]=country.shortName+"·令"+e.lane+(rally?"援":"");
                            orderUntil[e.lane-1]=Time.unscaledTime+1.85f;
                            break;
                        }
                    }
                    continue;
                }
                if(e.actionType=="OfficeAppointed"||e.actionType=="OfficeDismissed"){
                    if(offices.Count>=8){offices.Dequeue();officeAge=0;}
                    offices.Enqueue(e);Play("Call",.62f);
                    continue;
                }
                if(reel<0 || e.giftCount>0 || e.infantryCount>0 || WallCommand(e.actionType))Launch(e,false);
            }
        }

        static int Faction(string id)=>id switch{"Chu"=>1,"Yan"=>2,"Zhao"=>3,_=>0};
        int Owner(string hold,int fallback){
            if(state?.strongholds!=null)foreach(var h in state.strongholds)
                if(h.id==hold&&!string.IsNullOrEmpty(h.ownerNation)){
                    int nation=Faction(h.ownerNation);
                    if(!state.Duel||state.Playing(nation))return nation;
                }
            if(state?.Duel==true&&state.NationAt(1)>=0)return Faction(state.nations[state.NationAt(1)].id);
            return fallback;
        }
        public static string ShortName(string name, int limit=10)
        {
            if(string.IsNullOrWhiteSpace(name))return "三军";
            name=name.Replace("\n","").Replace("\r","").Replace("<","〈").Replace(">","〉");
            var str=new System.Globalization.StringInfo(name);
            limit=Max(1,limit);
            return str.LengthInTextElements>limit?str.SubstringByTextElements(0,limit)+(limit==10?"…":""):name;
        }

        // Keep the routing key intact. Older local servers can still send
        // the English alias in both fields.
        static string AudienceGift(UnityVisualActionEvent e){
            var name=string.IsNullOrWhiteSpace(e.giftDisplayName)?e.giftName:e.giftDisplayName;
            if(e.actionType=="CavalryCharge"&&name?.Trim()=="墨镜 · 骑兵冲阵")return "墨镜";
            if(e.actionType is "AttackSpeed" or "HeavyStrike" or "MarshalSkill"){
                string suffix=e.actionType switch{"AttackSpeed"=>" · 刀枪加速","MarshalSkill"=>" · 主将绝技",_=>" · 全军强击"};
                if(name!=null&&name.EndsWith(suffix,System.StringComparison.Ordinal))
                    name=name.Substring(0,name.Length-suffix.Length);
            }
            return string.Equals(name?.Trim(),"Thuglife",System.StringComparison.OrdinalIgnoreCase)?"墨镜":ShortName(name);
        }
        static bool FireVolley(string name)=>name=="加油鸭"||name=="大嘴巴";
        bool Launch(UnityVisualActionEvent e,bool preview,bool recovered=false)
        {
            string action=e.actionType;
            bool gift=e.giftCount>0;
            if(action=="MarshalSkill"){GiveArt(e);return false;}
            // Timed buffs come from the nation snapshot. A notice must never
            // reserve a lane, move the camera or dispatch a field or gate unit.
            if(action is "AttackSpeed" or "HeavyStrike"){
                if(!gift||state?.nations==null)return false;
                var country=System.Array.Find(state.nations,n=>n.id==e.nationId);
                if(country==null)return false;
                int teamId=Faction(country.id);
                Play(action=="AttackSpeed"?"Streak":"Power",.77f);
                EnqueueRibbon(new Cue{data=e,preview=preview,nation=country.shortName,
                    title=action=="AttackSpeed"?"刀枪加速":"全军强击",faction=teamId,team=Settings.Current.Team(teamId)});
                return false;
            }
            bool wall=WallCommand(action);
            if(wall&&(!gift||preview||state==null||state.exercise||Area!=2||e.targetStrongholdId!="yunjinguan"))return false;
            if(!gift && (action=="GeneralEntrance"||action=="CavalryCharge"))return false;
            bool alternate=action=="ArrowRain"?FireVolley(e.giftName):e.giftName=="跑车";
            string title=action switch {
                "GateStone"=>"城头投石","GateTimber"=>"城头滚木",
                "GateAim"=>"点射投手","GateVolley"=>"齐射城楼",
                "DiplomacyFormed"=>"缔结盟约",
                "SpawnTroop"=>gift?"步兵增援":"入国集结",
                "ArrowRain"=>alternate?"火箭齐射":"弓手齐射",
                "CavalryCharge"=>"骑兵冲阵", "GeneralEntrance"=>alternate?"赤马主将":"白马主将",
                "ShieldDome"=>gift?"玄甲护阵":"列甲固守", "WarDrumBurst"=>"战鼓已满 · 100/100",
                "DrumBeat"=>"战鼓 +"+e.amount,
                "StrongholdBreached"=>"破关夺隘","GiftSalute"=>state?.phase=="Paused"?"暂停致谢 · 暂不出兵":
                    state?.phase=="Preparing"?"备战致谢 · 暂不增援":"本局助威 · 暂未发动",
                _=>null};
            if(title==null)return false;
            int lane=Clamp(e.lane,1,3);
            // The final capture can arrive with a snapshot already on the next front.
            string point=e.targetStrongholdId;
            if(point?.StartsWith("sanyintai_")==true||point?.StartsWith("seal_")==true){
                int order=point[point.Length-1]-'0';
                if(order>=1&&order<=3)lane=order;
            }
            bool major=action=="GeneralEntrance"||action=="CavalryCharge";
            // The three orders are sectors of a single uninterrupted bridge.
            float x=lane==2?-9.6f:lane==3?9.6f:0;
            if(front==34){
                x=lane==1?0:lane==2?-15:15;
            }
            if(Area==4)x=!major?0:lane==2?-9:lane==3?9:(e.sequence%2==0?-3.8f:3.8f);
            // Ward flashes follow the recipient, not the lane of the sender.
            int wardMask=action=="ShieldDome"?WardMask(e):0;
            // Spawn before coalescing visual effects. Never merge identities, suppress
            // an accepted arrival, or turn a normal join or F8 into a live combatant.
            bool infantry=action=="SpawnTroop"&&gift&&!preview&&e.infantryCount>0;
            bool held=false;
            int added=infantry?legion.Reinforce(Faction(e.nationId),lane-1,e.infantryCount,e.sequence,state,out held):0;
            if(added>0&&Clearing)emptyTime=0;
            // Collapse repeated non-unit effects only.
            for(int i=active.Count-1;i>=0;i--){
                var old=active[i];
                if(!gift&&!wall&&!infantry&&!old.infantry&&old.data.giftCount==0&&old.data.nationId==e.nationId&&old.Type==action && (action=="ShieldDome"?old.wardMask==wardMask:old.x==x) && !major){
                    if(!preview && old.age<(major?1.45f:.46f) && (old.data.giftCount>0||!gift))return false;
                    active.RemoveAt(i);
                }
            }
            int faction=Faction(e.nationId);
            Color team=Settings.Current.Team(faction);
            var nation=state?.nations==null?null:System.Array.Find(state.nations,n=>n.id==e.nationId);
            float dir=nation?.side=="Defender"?-1:1;
            float z=front;
            if(e.targetStrongholdId=="yunjinguan"&&action=="StrongholdBreached"){x=0;z=12;}
            // A delayed cavalry event belongs to the current battlefield.
            if(!major){
                if(e.targetStrongholdId=="qinglandu")z=SceneBuilder.BattlefieldScenes.Ferry;
                if(e.targetStrongholdId?.StartsWith("sanyintai_")==true)z=34;
                if(e.targetStrongholdId=="wangqitai")z=SceneBuilder.BattlefieldScenes.Royal;
            }
            string target=Area==3?SceneBuilder.BattlefieldScenes.CampName(lane):
                lane==1?"中军":lane==2?"左翼":"右翼";
            string detail=ShortName(e.nickname)+(gift?"  ·  "+AudienceGift(e)+" ×"+e.giftCount:"")+"  /  "+target;
            if(action=="DrumBeat"||action=="WarDrumBurst")
                detail=ShortName(e.nickname)+" · "+(nation?.shortName??"本")+"军";
            if(action=="StrongholdBreached")detail=(nation?.shortName??"前锋")+"军破阵  ·  "+(e.targetStrongholdId switch {
                "qinglandu"=>"进军云津关","yunjinguan"=>"分兵夺三营","wangqitai"=>"王旗易主",_=>SceneBuilder.BattlefieldScenes.CampName(lane)+"已夺"});
            var q=new Cue{data=e,faction=faction,wardMask=wardMask,routeLane=lane-1,title=title,detail=detail,team=team,nation=nation?.shortName??"战",dir=dir,
                x=x,z=z,scale=major||x==0?1:.86f,preview=preview,
                span=action switch{"GeneralEntrance"=>5.45f,"CavalryCharge"=>4.55f,"ArrowRain"=>3.06f,"ShieldDome"=>gift?2.36f:1.39f,"GiftSalute"=>1.6f,_=>2.56f},
                hit=action switch{"GeneralEntrance"=>3.85f,"CavalryCharge"=>3.26f,"ArrowRain"=>1.47f,"ShieldDome"=>.67f,_=>.53f}};
            if(wall){
                q.span=2.68f;
                q.detail=ShortName(e.nickname)+" · "+AudienceGift(e)+" ×"+e.giftCount+" / "+q.nation+"军";
                ReceiveOrder(q);
            }
            if(infantry){
                q.infantry=true;q.arrivals=added;q.held=held;q.span=4.1f+Min(3,Max(0,added-1)*Settings.Current.marchInterval);
                if(added>0&&!held&&dir>0&&Area==3&&state.Campaign){
                    // A burst of gifts never restarts a shot that has already
                    // acquired the front file. Later files continue behind it.
                    if(crossingColumn==0||clock-columnSince>14){
                        crossingColumn=e.sequence;columnSince=clock;columnAge=0;
                    }
                }
                string unit=added==0?"援军已满":held?"城内待命 +"+added:"刀盾兵 +"+added;
                string effect=state.mode is "FourSeals" or "DiplomacyWar"?"助战 +"+e.amount:dir<0?"援防 +"+e.amount:SupportText(e);
                q.title=unit+(!recovered&&e.amount>0?" · "+effect:"");
            }
            if(action=="ShieldDome"&&gift&&!preview){
                if(!string.IsNullOrEmpty(e.targetStrongholdId))
                    q.title=e.amount>0?"城防护盾 +"+e.amount:"城防护盾已满";
                else if(nation!=null&&nation.guardSeconds>0)
                    q.title=q.nation+"军减伤 "+RoundToInt(100*nation.guardReduction)+"% · "+nation.guardSeconds+"秒";
            }
            if(action=="DiplomacyFormed")q.detail="两军共进 · 共享夺营收益";
            if(major){
                q.span=action=="GeneralEntrance"?Settings.Current.marshalTime:Settings.Current.chargeTime;
                q.hit=q.span*.716f;
            }
            if(action=="StrongholdBreached"&&e.targetStrongholdId=="yunjinguan"){q.hit=1.035f;q.age=-1.035f;q.span=2.41f;}
            if(action=="StrongholdBreached")q.title=e.targetStrongholdId switch{"qinglandu"=>"青岚渡 · 夺桥","yunjinguan"=>"云津关 · 破门","wangqitai"=>"王旗台 · 大捷",_=>"三印台 · 夺营"};
            if(!preview && major && dir<0 && !ramming)emptyTime=0;
            // Commit entities on the resolved live roster, before limiting ribbons.
            // Neither the 13th cue nor a gate transition may cancel an accepted sortie.
            if(major){
                TrackCart(q);
                Charge(q);
                if(q.captain==null)return false;
                if(q.captain.inside){
                    q.held=true;
                    q.title=q.captain.commander?"守将城内待命":"守骑城内待命";
                    if(!q.preview&&(reserveLead==null||CueRank(q)>=CueRank(reserveLead)))reserveLead=q;
                }
            }
            // A visual ribbon is expendable. A real volley command is not.
            if(action=="ArrowRain")Volley(q);
            // A courtesy card belongs to the independent ribbon clock. It
            // cannot wake paused actors, take over the camera or evict a charge.
            if(action!="GiftSalute"){
                if(active.Count>=12){
                    int drop=0;
                    for(int i=1;i<active.Count;i++)if(CueRank(active[i])<CueRank(active[drop]))drop=i;
                    active.RemoveAt(drop);
                }
                active.Add(q);
            }
            // Restore the missed bodies at a real entrance. Old snapshots must
            // not claim a fresh morale bonus, duplicate damage or replay a fanfare.
            q.recovered=recovered;
            if(!recovered)EnqueueRibbon(q);
            if(gift) Debug.Log($"[Siege] {(preview?"Preview":Exercising?"Exercise":"Live")} #{e.sequence} {action} lane={lane} count={e.giftCount} amount={e.amount}");
            if(!recovered)switch(action){
                case "GeneralEntrance":
                case "CavalryCharge":
                    if(q.held)Play("Order",.77f);
                    else EntryCall(q);
                    break;
                case "WarDrumBurst":Play("Muster",.89f);break;
                case "ShieldDome":Play("Ward",.62f);break;
                case "DiplomacyFormed":Play("Call",.67f);break;
                case "StrongholdBreached":
                    if(e.targetStrongholdId=="qinglandu")Play("BridgeTaken",.78f);
                    else if(e.targetStrongholdId?.StartsWith("sanyintai_")==true)Play("HoldTaken",.8f);
                    break;
                case "GiftSalute":Play("Entry",.48f);break;
                case "SpawnTroop":
                    if(gift)Play("Banner",.72f);
                    else if(!Exercising)Play("Entry",.46f);
                    break;
            }
            return true;
        }

        public void Demo(int index){
            if(index>=0&&index<Names.Length)StartReview(index);
        }
        public void ToggleReel(){
            if(Showing)reviewPlayer.EndReview();
            else StartReview(-1);
        }
        void StartReview(int sample){
            var player=GetComponent<ExercisePlayer>();
            int seconds=sample switch{-1=>54,2 or 3=>7,5=>13,_=>12};
            if(!player||!player.BeginReview(this,seconds))return;
            if(Capturing&&sample<0)framesTotal=seconds*30;
            reviewPlayer=player;
            Focus=LaneOpen=SideWeight=0;nextDemo=0;oneShot=sample;reel=0;
        }
        void ReviewCue(int i){
            // Execute only against the disposable exercise army. The one-off
            // sequence also identifies the arriving file for its tracking shot.
            if(!reviewPlayer.Reviewing(state)||!Exercising||!legion)return;
            var nation=state.Duel?state.nations[state.NationAt(DemoIds[i] is "Qi" or "Chu"?0:1)]:
                System.Array.Find(state.nations,n=>n.id==DemoIds[i]);
            var e=new UnityVisualActionEvent{sequence=i+1,giftName=Names[i],actionType=Actions[i],nationId=nation.id,
                nickname="演武场",lane=1,giftCount=i==10?3:1,amount=i==10?3:0,infantryCount=i==0?1:i==1?3:0};
            switch(e.actionType){
                case "ShieldDome":nation.guardReduction=.12f;nation.guardSeconds=12;break;
                case "GeneralEntrance":e.moraleGain=nation.morale=30;break;
                case "AttackSpeed":
                    e.attackSpeedBonus=nation.attackSpeedBonus=.12f;
                    e.attackSpeedSeconds=nation.attackSpeedSeconds=10;
                    break;
                case "HeavyStrike":
                    e.heavyStrikeBonus=nation.heavyStrikeBonus=.08f;
                    e.heavyStrikeSeconds=nation.heavyStrikeSeconds=8;
                    break;
            }
            if(i>=5)legion.SyncFromSnapshot(state);
            Launch(e,false);
        }
        void AdvanceReview(float dt){
            if(!reviewPlayer||!reviewPlayer.Reviewing(state)){
                reel=-1;
                return;
            }
            reel+=dt;
            if(ReelSeconds<=0){reviewPlayer.EndReview();return;}
            int left=CeilToInt(ReelSeconds);
            if(state.remainingSeconds!=left){
                state.remainingSeconds=left;
                bool expired=false;
                foreach(var n in state.nations){
                    if(n.guardSeconds>0&&--n.guardSeconds==0){n.guardReduction=0;expired=true;}
                    if(n.attackSpeedSeconds>0&&--n.attackSpeedSeconds==0){n.attackSpeedBonus=0;expired=true;}
                    if(n.heavyStrikeSeconds>0&&--n.heavyStrikeSeconds==0){n.heavyStrikeBonus=0;expired=true;}
                }
                if(expired)legion.SyncFromSnapshot(state);
            }
            // Let the old field dissolve before showing a single selected action.
            if(oneShot>=0){
                if(nextDemo==0&&reel>=1){ReviewCue(oneShot);nextDemo++;}
            }else if(nextDemo<ShowTimes.Length&&reel>=ShowTimes[nextDemo])ReviewCue(nextDemo++);
        }
        public bool Showing=>reel>=0;
        void Update()
        {
            if(!Capturing){
                if(Input.GetKeyDown(KeyCode.M)) ToggleMute();
                if((!Exercising||Showing)&&Input.GetKeyDown(KeyCode.F8))ToggleReel();
                if(Input.GetKey(KeyCode.LeftShift)||Input.GetKey(KeyCode.RightShift))
                    for(int i=0;i<Min(10,Names.Length);i++)
                        if(Input.GetKeyDown((KeyCode)((int)KeyCode.Alpha0+(i+1)%10))){Demo(i);break;}
            }
            CaptureTick();
            bool stalled=LinkStalled&&!Exercising;
            if(stalled)paused=true;
            AdvanceRibbons(stalled?0:Min(.08f,Time.unscaledDeltaTime));
            if(offices.Count>0){
                officeAge+=Time.unscaledDeltaTime;
                if(officeAge>=3.25f){offices.Dequeue();officeAge=0;}
            }
            float dt=paused?0:Min(.08f,Time.deltaTime);
            if(Showing)AdvanceReview(dt);
            bool live=fighting || reel>=0;
            MixBed(live);
            FinishRelease();
            AdvanceFlag();
            // Closing a review can restore a paused snapshot during this frame.
            if(paused)dt=0;
            clock+=dt;
            shake=MoveTowards(shake,0,dt*.58f);
            Gate(dt);
            feedbackDelta=paused?0:dt;
            Field(live);
            float open=0;
            Cue lead=null,rally=null;
            ReinforcementWeight=0;
            for(int i=active.Count-1;i>=0;i--){
                var q=active[i];
                TrackCart(q);
                q.age+=dt;
                if(q.age>q.span){active.RemoveAt(i);continue;}
                switch(q.Type){
                    case "SpawnTroop":
                        if(!q.infantry){Rally(q);break;}
                        if(q.arrivals>0&&!q.held&&legion.ArrivalCenter(q.data.sequence,out var centre)){
                            q.x=centre.x;q.z=centre.z;
                            if(rally==null&&q.data.sequence!=crossingColumn){
                                rally=q;
                                ReinforcementFocus=centre;
                                ReinforcementWeight=Ease(q.age/1.01f)*Ease((q.span-q.age)/1.05f);
                            }
                        }
                        break;
                    case "StrongholdBreached": Breakthrough(q);break;
                    case "ArrowRain": Volley(q);break;
                    case "CavalryCharge":case "GeneralEntrance":
                        Charge(q);
                        if(q.held||q.age<0)break;
                        if(q.released&&q.age-dt<0)EntryCall(q);
                        break;
                }
                if(q.age>=q.hit && !q.didHit){
                    q.didHit=true;
                    if(q.Type=="StrongholdBreached")shake=.096f;
                }
                // Enlistment already has a colour-matched flag and particles.
                // The former white blast hid the first few soldiers completely.
                if(q.didHit&&(q.Type=="StrongholdBreached"||q.Type=="WarDrumBurst"))
                    Impact(V(q.x,1.12f,q.z),q.age-q.hit,q.Type=="StrongholdBreached"?5:2.6f,q.team);
            }
            var headline=Headline(true);
            if(headline?.captain!=null && !headline.held && headline.captain.hp>0 && !headline.captain.retired)lead=headline;
            AdvancePalaceGuard(dt);
            DrawRiders(dt);
            WatchArrivals(dt);
            CheckOuter(dt);
            SideWeight=0;
            if(lead==null)for(int i=active.Count-1;i>=0;i--){
                var cue=active[i];
                if(cue.age<0||cue.captain!=null||cue.held||cue.infantry||WallCommand(cue.Type)||cue.x==0||cue.data.giftCount==0)continue;
                SideWeight=Ease(cue.age/.44f)*Ease((cue.span-cue.age)/.45f);OpenX=cue.x;break;
            }
            if(lead!=null){
                open=Ease(lead.age/.44f)*Ease((lead.span-lead.age)/.57f);
                OpenX=lead.captain!=null?lead.captain.pos.x:lead.x;
                Cavalry(lead);

            }else{
                Focus=MoveTowards(Focus,0,dt*2);

            }
            LaneOpen=MoveTowards(LaneOpen,open,dt*3.6f);
        }

        void LateUpdate(){
            DrawBracingGuards();
            DrawWards();
            if(!feedbackView)feedbackView=Camera.main;
            feedback.Render(feedbackView,feedbackDelta);
            smoke.Draw();light.Draw();
        }

        void OnDestroy(){
            ClearRite();
            ReleaseTribute();
            ClearRiders();
            if(timber)Destroy(timber);
            smoke?.Dispose();light?.Dispose();mounted?.Dispose();
            EndCapture();
        }
    }
}
