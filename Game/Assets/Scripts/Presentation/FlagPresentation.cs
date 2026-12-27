using UnityEngine;
using Fenghuo.Game.Core;
using static UnityEngine.Mathf;

namespace Fenghuo.Game.Presentation
{
    public sealed partial class SiegeDirector
    {
        // Party[0] pulls down the old flag. The remaining actors each own a
        // separate winning standard. Freeze their order at the settlement edge.
        readonly FlagRite.Player[] standardParty = new FlagRite.Player[4];
        readonly int[] standards = new int[3];
        public int StandardCount {get; private set;}
        int deposed, victor, cheeringMask;
        string victorLabel;
        public float SeizureTime { get; private set; }=-1;
        public bool ChangingFlag=>SeizureTime>=0 && SeizureTime<FlagRite.Duration;
        public float SaluteTime=>SeizureTime-FlagRite.Plant;
        public bool Cheering(int nation)=>(cheeringMask & (1<<nation))!=0;

        void ClearRite(){
            SeizureTime=-1;cheeringMask=0;StandardCount=0;victorLabel=null;
            for(int i=0;i<standardParty.Length;i++){
                standardParty[i]?.Release();
                standardParty[i]=null;
            }
        }
        // Only the observed breach edge can start the ceremony. The authority,
        // roster and match clock have already settled. Restoring a final
        // snapshot must never spawn combatants or repeat the audio.
        void ClaimStandard(int oldOwner){
            if(Area!=4||!state.Campaign||
                state.strongholds==null||state.nations==null||SeizureTime>=0)return;
            var hold=System.Array.Find(state.strongholds,h=>h.id=="wangqitai");
            if(hold==null||hold.status!="Breached"||string.IsNullOrEmpty(hold.ownerNation))return;
            var bearer=System.Array.Find(state.nations,n=>n?.id==hold.ownerNation&&n.side=="Attacker");
            if(bearer==null)return;
            if(bearer.activePlayers<=0){
                var participating=System.Array.Find(state.nations,n=>n?.side=="Attacker"&&n.activePlayers>0);
                if(participating!=null)bearer=participating;
                else if(!state.exercise)return;
            }
            if(!legion)return;
            victor=Faction(bearer.id);
            var defender=System.Array.Find(state.nations,n=>n?.side=="Defender"&&Faction(n.id)==oldOwner)
                ?? System.Array.Find(state.nations,n=>n?.side=="Defender");
            if(defender==null)return;
            deposed=Faction(defender.id);
            void Raise(Network.UnityNationState nation){
                int team=Faction(nation.id);
                if(Cheering(team)||StandardCount>=standards.Length)return;
                string word=string.IsNullOrEmpty(nation.shortName)?nation.name:nation.shortName;
                victorLabel=StandardCount==0?word:victorLabel+"、"+word;
                cheeringMask|=1<<team;
                standards[StandardCount++]=team;
            }
            Raise(bearer);
            foreach(var n in state.nations)if(n?.side=="Attacker"&&n.activePlayers>0)Raise(n);
            victorLabel+=StandardCount==1?"军夺下王旗":"共夺王旗";
            // A bearer and his material are sampled from the same national FBX.
            // The officer deposing the old flag belongs to the winning army.
            for(int i=0;i<=StandardCount;i++){
                int nation=i==0?victor:standards[i-1];
                int role=i==0?0:1;
                var actor=legion.BannerBearer(nation,role);
                var kit=legion.Infantry(nation,role);
                if(actor==null||!actor.model||kit==null){
                    Debug.LogError($"[Standard] Missing bearer nation={nation}, role={role}");
                    ClearRite();
                    return;
                }
                standardParty[i]=new FlagRite.Player(actor,kit.MaterialFor(0),
                    BattleSettings.Current.Team(nation),i<=1?0:i==2?-1:1);
            }
            SeizureTime=0;
            ResetMix();
            if(clips.TryGetValue("Seize",out var sound)&&sound){
                foley.clip=sound;foley.volume=Clamp01(BattleSettings.Current.volume*.89f);
                foley.loop=false;foley.Play();LogSound("Seize",foley.volume);
            }
            Debug.Log($"[Standard] seized {deposed} -> {victor}, present {cheeringMask}");
        }
        void AdvanceFlag(){
            if(!ChangingFlag)return;
            float step=Capturing&&exerciseCapture?1f/30f:Min(.08f,Time.unscaledDeltaTime);
            SeizureTime=Min(FlagRite.Duration,SeizureTime+step);
            for(int i=0;i<=StandardCount;i++)standardParty[i].Pose(SeizureTime);
            if(!ChangingFlag){
                endSlateStart=Time.unscaledTime;
                Debug.Log("[Standard] planted, salute complete");
            }
        }
        void DrawRite(){
            float t=SeizureTime;
            mounted.Standard(FlagRite.OldStandard(t).Matrix,deposed,
                FlagRite.Ramp(t,FlagRite.Release,FlagRite.Impact));
            for(int i=0;i<StandardCount;i++){
                var place=standardParty[i+1].place;
                mounted.Standard(place.Matrix(t,StandardCount>1),standards[i],0);
                if(i!=0&&ChangingFlag){
                    var spot=FlagRite.Socket+place.Shift(t);
                    spot.y=.865f; // first palace tread, below the central dais
                    float vfx=t-FlagRite.Plant;
                    ImpactDust(vfx,spot,.46f);
                    if(vfx>=0&&vfx<.56f){
                        float life=1-vfx/.56f;
                        light.Glow(spot,.62f*life,new Color(1,.68f,.19f,.60f*life));
                    }
                }
            }
            if(!ChangingFlag)return;
            ImpactDust(t-FlagRite.Impact,V(-5.12f,.73f,94.93f),2.55f);
            ImpactDust(t-FlagRite.Plant,FlagRite.Socket,.65f);
            float v=t-FlagRite.Plant;
            if(v>=0&&v<.67f){
                float e=1-v/.67f;
                light.Glow(FlagRite.Socket,.91f*e,new Color(1,.68f,.19f,.75f*e));
                for(int i=1;i<=21;i++){
                    float a=i*2.4f,b=v*(.55f+Rand(i)*1.72f);
                    var p=FlagRite.Socket+V(b*Cos(a),(.8f+Rand(i+20)*3.24f)*v-v*v*4,b*Sin(a));
                    light.Glow(p,.076f*e,new Color(1,.76f,.31f,e*.94f));
                }
            }
        }
        void ImpactDust(float t,Vector3 p,float width){
            if(t<0||t>1.24f)return;
            for(int i=0;i<10;i++){
                float seed=Rand(i+529);
                float u=Clamp01(t-seed*.2f);
                float r=(.075f+.4f*u)*(.66f+seed);
                var center=p+V((Rand(i+4)-.5f)*(width*1.8f+u),.24f*u,(Rand(i+87)-.5f)*u);
                var a=(feedbackView?feedbackView.transform.right:Vector3.right)*r;var b=Vector3.up*(r*.62f);
                smoke.Quad(center-a-b,center+a-b,center+a+b,center-a+b,
                    new Color(.58f,.46f,.31f,.29f*Sin(PI*Sqrt(u))),3,seed);
            }
        }
        public void StandardTitle(){
            if(Event.current.type!=EventType.Repaint||SeizureTime<FlagRite.Plant)return;
            float t=SeizureTime-FlagRite.Plant;
            var old=GUI.matrix;
            float s=.85f+.15f*FlagRite.Ramp(t,0,.15f)+.066f*Exp(-5*t)*Sin(t*19);
            GUI.matrix=old*Matrix4x4.TRS(new Vector3(306,698,0),Quaternion.identity,new Vector3(s,s,1));
            Enamel(2,Emblem.Dragon,BattleSettings.Current.Team(victor),foil,t+.07f,1,1.19f);
            Feathers(t,713,foil,.83f);
            Gilt(-119,-25,310,50,victorLabel,30,new Color(1,.88f,.61f));
            GUI.matrix=old;
        }
    }
}
