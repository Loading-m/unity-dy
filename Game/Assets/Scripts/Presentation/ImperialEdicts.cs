using System.Collections.Generic;
using UnityEngine;
using static UnityEngine.Mathf;

namespace Fenghuo.Game.Presentation
{
    public sealed partial class SiegeDirector
    {
        // Three original transparent atlases. All names, amounts, faction badges
        // and durations remain live text. Never stretch a creature to reveal it.
        enum Emblem { Dragon, Horse, Tiger, Signet, Volley, Helmet, Lancet, Phoenix, Return }
        static readonly Vector4[] panels={
            new(195,2,362,0),new(519,363,686,0),new(840,692,1018,0),
            new(194,1,341,1),new(519,342,651,1),new(841,652,1017,1),
            new(198,0,351,2),new(516,352,658,2),new(838,659,1021,2)
        };
        public bool LinkStalled {get;set;}
        Material sunlight;
        Texture2D metal,seal,arts;
        Font inscription;
        readonly RenderTexture[] metalPass=new RenderTexture[3];
        readonly List<Cue> ribbons=new(16);
        Cue frontRibbon;
        float endSlateStart;


        void PrepareInsignia(){
            if(sunlight)return;
            var shader=Resources.Load<Shader>("Siege/EdictLight");
            metal=Resources.Load<Texture2D>("Siege/CampaignMetal");
            seal=Resources.Load<Texture2D>("Siege/CampaignSeal");
            arts=Resources.Load<Texture2D>("Siege/MarshalArts");
            if(shader&&shader.isSupported&&metal&&seal)
                sunlight=new Material(shader){hideFlags=HideFlags.HideAndDontSave};
            if(!inscription)inscription=Font.CreateDynamicFontFromOSFont(new[]{
                "Songti SC","STSong","PingFang SC","Microsoft YaHei","Arial Unicode MS"},32);
        }
        void DisposeInsignia(){
            if(sunlight)Destroy(sunlight);
            if(inscription)Destroy(inscription);
            foreach(var layer in metalPass)if(layer){layer.Release();Destroy(layer);}
        }
        void Enamel(int slot,Emblem symbol,Color team,Color flare,float t,float left,float force){
            if(Event.current.type!=EventType.Repaint)return;
            PrepareInsignia();
            if(!sunlight){Brocade(Min(1,slot),team,flare,t,force);return;}
            int upscale=quality==1?1:2;
            var sheet=metalPass[slot];
            if(!sheet||sheet.width!=568*upscale){
                if(sheet){sheet.Release();Destroy(sheet);}
                sheet=metalPass[slot]=new RenderTexture(568*upscale,180*upscale,0,RenderTextureFormat.ARGB32){
                    name="金漆军报",filterMode=FilterMode.Bilinear,wrapMode=TextureWrapMode.Clamp};
            }
            var layer=panels[(int)symbol];
            sunlight.SetVector("_Row",layer);
            sunlight.SetVector("_Action",new Vector4(t,left,force,Core.BattleSettings.Current.shine));
            sunlight.SetColor("_Hue",flare);
            sunlight.SetColor("_Nation",team);
            var before=RenderTexture.active;
            Graphics.Blit(layer.w>1&&arts?arts:layer.w>0?seal:metal,sheet,sunlight);
            RenderTexture.active=before;
            GUI.DrawTexture(new Rect(-284,-90,568,180),sheet,ScaleMode.StretchToFill,true);
        }

        static Emblem Insignia(Cue q)=>q.formIndex>0?(Emblem)((int)Emblem.Lancet+q.formIndex-1):q.Type switch {
            "MarshalSkill"=>Emblem.Signet,
            "GeneralEntrance" or "StrongholdBreached"=>Emblem.Dragon,
            "CavalryCharge"=>Emblem.Horse,
            "ArrowRain" or "GateVolley" or "GateAim"=>Emblem.Volley,
            "GateStone" or "GateTimber" or "ShieldDome"=>Emblem.Helmet,
            "DiplomacyFormed" or "MarshalReport" or "GiftSalute" or "AttackSpeed"=>Emblem.Signet,
            "HeavyStrike"=>Emblem.Tiger,
            _=>Emblem.Tiger
        };
        void Gilt(float x,float y,float w,float h,string value,int size,Color tint){
            if(textStyle==null)PrepareLettering(null);
            var prior=textStyle.font;
            if(inscription)textStyle.font=inscription;
            FitLine(x,y,w,h,value,size,tint,true);
            textStyle.font=prior;
        }

        // Small cut-stone lozenge. Separate real faction silk from the motif
        // colour so that a red streamer never makes a cavalry unit change sides.
        void NationSeal(float x,float y,Color team,string name){
            if(string.IsNullOrEmpty(name))return;
            var ivory=new Color(1,.93f,.71f);
            float span=name.Length>1?57:34;
            Box(x-span*.5f,y-12.5f,span,25,Alpha(foil,.91f));
            Box(x-span*.5f+1,y-11.5f,span-2,23,Color.Lerp(ink,team,.72f));
            Box(x-span*.5f+1,y-11.5f,span-2,4,Alpha(Color.white,.09f));
            Diamond(x-span*.5f,y,3.7f,ivory);
            Diamond(x+span*.5f,y,3.7f,ivory);
            FitLine(x-span*.5f,y-18.1f,span,32,name,18,ivory,true);
        }

        // The visual queue is separate from contact, sound and spawns. A burst
        // of gifts can shorten a card, never replay an order or extend a buff.
        void ResetRibbons(){
            frontRibbon=null;ribbons.Clear();
            endSlateStart=Time.unscaledTime;

        }
        void EnqueueRibbon(Cue source){
            bool timed=source.Type is "AttackSpeed" or "HeavyStrike" or "MarshalSkill";
            // A timed cue has no world effect and no active body. Its preview,
            // like its live counterpart, needs this single ribbon to be seen.
            if((!timed&&(source.preview||Exercising||Showing))||source.data.suppressGiftBanner||source.data.giftCount<=0)return;
            var q=source.RibbonCopy();
            q.age=0;q.eligibleAt=Time.unscaledTime;
            q.span=q.Type switch{"GeneralEntrance"=>3.60f,"CavalryCharge"=>3.05f,"GiftSalute"=>1.97f,_=>2.68f};
            q.hit=q.span*.60f;
            if(ribbons.Count>=12)ribbons.RemoveAt(0);
            ribbons.Add(q);
            if(frontRibbon==null)AdvanceRibbons(0);
        }
        void AdvanceRibbons(float dt){
            if(frontRibbon!=null){
                // A breach or commander dispatch wins the screen, but does not
                // spend the donor's display time. Combat and buffs stay on their
                // original clocks, and the world-side action never runs twice.
                if(dt>0&&Headline()!=frontRibbon)return;
                frontRibbon.age+=dt;
                if(ribbons.Count>0){
                    float limit=ribbons.Count>=4?1.37f:ribbons.Count>=2?1.64f:2.1f;
                    frontRibbon.span=Min(frontRibbon.span,Max(frontRibbon.age+.29f,limit));
                    frontRibbon.hit=Min(frontRibbon.hit,frontRibbon.span*.61f);
                }
                if(frontRibbon.age>=frontRibbon.span)frontRibbon=null;
            }
            while(frontRibbon==null&&ribbons.Count>0){
                int best=0;
                if(Time.unscaledTime-ribbons[0].eligibleAt<2.8f)
                    for(int i=1;i<ribbons.Count;i++)if(CueRank(ribbons[i])>CueRank(ribbons[best]))best=i;
                var item=ribbons[best];ribbons.RemoveAt(best);
                if(Time.unscaledTime-item.eligibleAt>12)continue;
                frontRibbon=item;
            }
        }
        bool HotOrders(){
            if(state?.nations==null||state.settled||LinkStalled)return false;
            foreach(var n in state.nations)if(n.attackSpeedSeconds>0||n.heavyStrikeSeconds>0||ArtCount(Faction(n.id))>0)return true;
            return false;
        }
        float StatusEdge=>Area==3&&(state?.Campaign==true)?193:159;
        public void FinalSeal(float x,float y){
            if(Event.current.type!=EventType.Repaint)return;
            var old=GUI.matrix;
            float t=Time.unscaledTime-endSlateStart;
            float s=1+.078f*Exp(-6*t)*Sin(t*19);
            GUI.matrix=old*Matrix4x4.TRS(new Vector3(x,y,0),Quaternion.identity,new Vector3(s,s,1));
            Enamel(2,Emblem.Dragon,new Color(.52f,.085f,.036f),foil,t+.07f,1,1.39f);
            Feathers(t,1871,foil,.91f);
            Gilt(-119,-25,310,50,"战 局 终 了",31,new Color(1,.88f,.61f));
            GUI.matrix=old;
        }

        void BuffStrip(){
            if(!HotOrders())return;
            // One slot per country, always aligned with the scoreboard. The
            // whole strip vanishes when every effect ends.
            // Only cover the cells with an active order.
            int stride=state.Duel?246:123;
            for(int slot=0;slot<state.ActiveSides;slot++){
                int i=state.NationAt(slot);
                if(!state.Playing(i))continue;
                var n=state.nations[i];
                bool quick=n.attackSpeedSeconds>0,power=n.heavyStrikeSeconds>0;
                long stock=ArtCount(Faction(n.id));
                if(!quick&&!power&&stock==0)continue;
                float x=27+slot*stride;
                Color team=Core.BattleSettings.Current.Team(Faction(n.id));
                Box(x+1,StatusEdge+1,stride-2,23,ink);
                Box(x+2,StatusEdge+2,stride-4,21,Color.Lerp(ink,team,.41f));
                Box(x+2,StatusEdge+22,stride-4,1,Alpha(foil,.63f));
                string value=quick&&power?"攻速"+n.attackSpeedSeconds+"秒  强击"+n.heavyStrikeSeconds+"秒":
                    quick?"攻速+"+RoundToInt(n.attackSpeedBonus*100)+"% "+n.attackSpeedSeconds+"秒":
                           "强击+"+RoundToInt(n.heavyStrikeBonus*100)+"% "+n.heavyStrikeSeconds+"秒";
                if(stock>0){
                    string quantity=stock>=100000000?(stock/100000000d).ToString("0.#")+"亿":
                        stock>=10000?(stock/10000d).ToString("0.#")+"万":stock.ToString();
                    string art="绝技×"+quantity;
                    if(!quick&&!power){
                        bool ready=false;
                        foreach(var officer in cavalry)
                            if(officer.faction==Faction(n.id)&&FitOfficer(officer)){ready=true;break;}
                        value=ready?art+" 待战":art+" 待主将";
                    }else if(state.Duel)value=art+"  "+value;
                    else value="技"+quantity+(quick?" 速"+n.attackSpeedSeconds+"秒":"")+(power?" 强"+n.heavyStrikeSeconds+"秒":"");
                }
                FitLine(x+2,StatusEdge+.5f,stride-4,23,value,16,quick&&!power?new Color(.67f,1,.909f):new Color(1,.914f,.642f),true);
            }
        }
    }
}
