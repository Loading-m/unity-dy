using UnityEngine;
using Settings=Fenghuo.Game.Core.BattleSettings;
using static UnityEngine.Mathf;

namespace Fenghuo.Game.Presentation
{
    public sealed partial class SiegeDirector
    {
        // One looping ambience/score and one foreground cue for the entire
        // game. No per-unit AudioSources, PlayOneShot or overlapping beds.
        string bedKey,activeSound;
        float bedAt,changeAt=-1,duckEnd=-10,combatUntil,restGain=1;
        int priority,steelVariant;
        ForegroundRelease audioEdge;
        AudioClip incoming;
        float incomingLevel,startedAt;
        double releaseBy;
        void StopForeground(){
            incoming=null;
            foley.Stop();
            audioEdge.ResetGain();
        }
        void PlaySource(AudioClip clip,float gain){
            StopForeground();
            foley.clip=clip;foley.volume=gain;foley.Play();
        }
        void SwapEffect(AudioClip clip,string key,float gain){
            if(!foley.mute&&!Capturing&&foley.isPlaying){
                // One reserved onset. A higher priority order can replace it,
                // but cannot keep resetting the ramp or create another voice.
                if(!incoming){
                    audioEdge.Begin(GeneralCall(activeSound));
                    releaseBy=Time.realtimeSinceStartupAsDouble+.052;
                }
                incoming=clip;incomingLevel=gain;
            }else PlaySource(clip,gain);
            LogSound(key,gain);
        }
        void FinishRelease(){
            if(!incoming)return;
            // Muted, suspended and virtualized sources may have no DSP callbacks.
            if(!audioEdge.Done&&foley.isPlaying&&!foley.mute&&Time.realtimeSinceStartupAsDouble<releaseBy)return;
            PlaySource(incoming,incomingLevel);
        }
        bool frozenBed,orderedMarch,heardResult;
        readonly string[] waitingSound=new string[2];
        readonly float[] waitingUntil=new float[2],waitingGain=new float[2];
        static readonly string[] motifs={
            "WaitingCamp","RiverMarch","SiegeDrums","LastBanner","March","Muster","RedMarshal","WhiteMarshal",
            "CourtArmy","Entry","Order","Streak","Power","Learn","Body","Foot","MountDown","MarshalDown",
            "Turn","Clash2","ArrowLoose","Impact","Boulder","Timber","HoldTaken","BridgeTaken","Call",
            "StandFast","WardDrop","ChargeHorn"};
        static int Weight(string key)=>key switch {
            "StandFast" or "Seize"=>12,
            "Breach"=>11,
            "RedMarshal" or "WhiteMarshal" or "CourtArmy" or "MarshalDown"=>10,
            "Ram" or "DragonThrust" or "Crescent" or "ReturnLance"=>9,
            "March" or "HoldTaken" or "BridgeTaken"=>8,
            "Boulder" or "Timber" or "ChargeHorn" or "MountDown" or "Muster"=>7,
            "Banner" or "Learn" or "Power" or "Streak" or "Ward" or "Volley" or "Call"=>5,
            "Body" or "Foot" or "ArrowLoose" or "Clash" or "Clash2" or "Turn" or "Impact" or "Entry" or "WardDrop"=>1,
            _=>3
        };
        static bool GeneralCall(string name)=>name is "RedMarshal" or "WhiteMarshal" or "CourtArmy";
        static float Cooldown(string key,float duration)=>key switch{
            "Clash" or "Clash2"=>Settings.Current.clashGap,
            "Impact"=>2.6f,"ArrowLoose"=>3.1f,"Turn"=>3.65f,"Entry"=>3.55f,"Volley"=>3.4f,
            "Body" or "Foot"=>1.95f,"MountDown"=>1.6f,"MarshalDown"=>1.45f,
            "Ram"=>1.04f,"Breach"=>1.9f,"HoldTaken"=>.93f,"Order"=>2.75f,
            "DragonThrust" or "Crescent" or "ReturnLance"=>.89f,
            "RedMarshal" or "WhiteMarshal"=>1.21f,
            _=>Max(.85f,duration*.93f)
        };
        void LoadScore(Settings cfg){
            foreach(string id in motifs)clips[id]=Resources.Load<AudioClip>("Audio/"+id);
            void Use(string id,AudioClip clip){if(clip)clips[id]=clip;}
            Use("WaitingCamp",cfg.campAmbience);Use("RiverMarch",cfg.riverMusic);Use("SiegeDrums",cfg.siegeMusic);Use("LastBanner",cfg.palaceMusic);
            Use("RedMarshal",cfg.redRide);Use("WhiteMarshal",cfg.whiteRide);Use("MarshalDown",cfg.marshalDown);
            Use("StandFast",cfg.standFast);Use("CourtArmy",cfg.courtArmy);
            ambience.spatialBlend=foley.spatialBlend=0;
            ambience.loop=true;foley.loop=false;
        }

        [System.Diagnostics.Conditional("DEVELOPMENT_BUILD")]
        [System.Diagnostics.Conditional("UNITY_EDITOR")]
        void Denied(string key,string why){
            if(Weight(key)>1)Debug.Log($"[SoundHold] {SoundTime:F3} {key} {why}");
        }
        // A short expiry only for a herald or death interrupted by an equally
        // important cue. Never replay a late body impact, drum or order.
        bool QueueSignal(string name,float volume,float now){
            if(!GeneralCall(name)&&name!="MarshalDown")return false;
            int j=name=="MarshalDown"?1:0;
            waitingSound[j]=name;waitingGain[j]=volume;waitingUntil[j]=now+1.62f;
            return true;
        }
        void Play(string name,float volume){
            if(!foley||paused||Finished&&name!="StandFast"||ChangingFlag)return;
            if(!clips.TryGetValue(name,out var clip)||!clip){Denied(name,"unassigned");return;}
            float now=SoundTime;
            int weight=Weight(name);
            float gap=Cooldown(name,clip.length);
            if(lastPlayed.TryGetValue(name,out float before)&&now-before<gap){Denied(name,"cooldown");return;}
            if(weight==1&&(now<quietUntil||now<combatUntil)){Denied(name,"detail");return;}
            if(now<occupied){
                // Preserve the attack of a current signal. A general can
                // interrupt routine clashes, incoming troops and buff chimes.
                bool shortHold=GeneralCall(activeSound)&&now-startedAt<1.19f;
                bool protect=priority>weight||priority==weight||shortHold;
                if(weight==9&&name!="Ram"&&GeneralCall(activeSound)&&!shortHold)protect=false;
                if(weight>=11||name=="Ram"&&!shortHold&&priority<11)protect=false;
                if(protect){
                    if(QueueSignal(name,volume,now))Denied(name,"reserved");else Denied(name,"busy");
                    return;
                }
            }
            var cfg=Settings.Current;
            volume*=cfg.volume*cfg.ActionLevel(name);
            if(volume<.001f)return;
            SwapEffect(clip,name,Clamp01(volume));startedAt=now;
            priority=weight;activeSound=name;occupied=now+clip.length;
            lastPlayed[name]=now;
            if(weight>1){quietUntil=occupied+.21f;duckEnd=occupied;}
            else combatUntil=now+Max(clip.length,1.12f);
            if(GeneralCall(name))waitingSound[0]=null;
            if(name=="MarshalDown")waitingSound[1]=null;
        }
        void WakeSignals(float now){
            if(now<occupied)return;
            for(int i=0;i<waitingSound.Length;i++){
                var key=waitingSound[i];
                waitingSound[i]=null;
                if(key==null||now>waitingUntil[i])continue;
                Play(key,waitingGain[i]);
                if(now<occupied)break;
            }
        }
        void EndBed(){
            if(ambience)ambience.Stop();
            if(bedKey!=null&&frame>0)LogSound("BedStop",0);
            bedKey=null;changeAt=-1;frozenBed=false;
        }
        void ResetMix(){
            StopForeground();EndBed();
            lastPlayed.Clear();occupied=quietUntil=combatUntil=0;priority=0;duckEnd=-10;
            waitingSound[0]=waitingSound[1]=activeSound=null;
            heardResult=orderedMarch=false;
        }
        void SetResult(){
            if(heardResult)return;
            heardResult=true;
            EndBed();occupied=quietUntil=combatUntil=0;
            waitingSound[0]=waitingSound[1]=null;
            Play("StandFast",.88f);
        }
        string ScoreNow(bool live){
            // No phantom battle in an empty camp. Capture timelines start
            // on the river; their frame zero is the first exercise snapshot.
            if(!live&&!Exercising&&!Capturing)return "WaitingCamp";
            if(state.Campaign)return Area>=4?"LastBanner":Area>=2?"SiegeDrums":"RiverMarch";
            if(!live)return "RiverMarch";
            return state.phase=="FinalBattle"||state.remainingSeconds<=Max(17,state.matchDurationSeconds/4)
                ?"LastBanner":"SiegeDrums";
        }
        void MixBed(bool live){
            if(!ambience||state==null||Finished)return;
            if(paused||LinkStalled&&!Exercising){
                if(!frozenBed){
                    frozenBed=true;ambience.Pause();StopForeground();occupied=quietUntil=combatUntil=0;
                    waitingSound[0]=waitingSound[1]=null;
                }
                return;
            }
            float now=SoundTime;
            if(frozenBed){ambience.UnPause();frozenBed=false;duckEnd=-10;}
            if(!live&&state.phase!="Preparing"){EndBed();return;}
            if(live&&!orderedMarch){
                orderedMarch=true;Play("March",.67f);
            }
            WakeSignals(now);
            string key=ScoreNow(live);
            var cfg=Settings.Current;
            if(cfg.bed<.001f){if(bedKey!=null)EndBed();return;}
            if(bedKey!=null&&bedKey!=key){
                if(changeAt<0)changeAt=now;
                if(now-changeAt>=.33f)EndBed();
            }else changeAt=-1;
            float rest=Waiting?.57f:1;
            if(bedKey==null){
                restGain=rest;
                if(!clips.TryGetValue(key,out var clip)||!clip)clip=cfg.battle;
                if(!clip)return;
                ambience.clip=clip;ambience.volume=0;ambience.loop=true;
                ambience.Play();bedKey=key;bedAt=now;changeAt=-1;
                LogSound(key,cfg.bed);
            }
            float swell=Clamp01((now-bedAt)/.50f)*(changeAt<0?1:Clamp01(1-(now-changeAt)/.33f));
            float duck=Lerp(.707946f,1,Clamp01((now-duckEnd)/.30f));
            // A quiet camp when nobody has joined. Marching starts only
            // after a battle actually begins. A single loop spans camera cuts.
            // Admission to a quiet waiting camp should not step up by 4.9 dB
            // in one audio buffer, nor should a late frame skip the ramp.
            restGain=MoveTowards(restGain,rest,Min(Time.unscaledDeltaTime,.06f)*(.43f/.36f));
            ambience.volume=Clamp01(cfg.bed*duck*swell*restGain);
        }
        void EntryCall(Cue q){
            if(q.held||q.captain==null||q.captain.hp<=0)return;
            if(q.Type=="GeneralEntrance"){
                Play(q.data.giftName=="跑车"?"RedMarshal":"WhiteMarshal",.97f);
            }else Play("ChargeHorn",.84f);
        }
    }
}
