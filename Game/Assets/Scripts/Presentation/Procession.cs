using UnityEngine;
using static UnityEngine.Mathf;
using Settings=Fenghuo.Game.Core.BattleSettings;

namespace Fenghuo.Game.Presentation
{
    public sealed partial class SiegeDirector
    {
        // Render the brocade and gold in one pass per visible announcement. Keep
        // the lettering in the native CJK font, not a pre-rendered title sprite.
        Material tribute;
        readonly RenderTexture[] lacquer=new RenderTexture[2];
        float HeaderBottom=>StatusEdge+(HotOrders()?24:0);
        float RibbonCentre=>Max(HeaderBottom+60,Settings.Current.titleY+28);
        float NoticeCentre(bool banner)=>banner?RibbonCentre+93:HeaderBottom+54;
        float LabelFloor(bool banner){
            if(offices.Count>0)return NoticeCentre(banner)+39;
            return banner?RibbonCentre+53:HeaderBottom+6;
        }
        void ReleaseTribute(){
            DisposeInsignia();
            if(tribute)Destroy(tribute);
            foreach(var rt in lacquer)if(rt){rt.Release();Destroy(rt);}
        }
        void Brocade(int index,Color tint,Color hot,float t,float energy){
            if(Event.current.type!=EventType.Repaint)return;
            if(!tribute)tribute=new Material(Resources.Load<Shader>("Siege/Tribute"));
            int supersample=quality==1?1:2;
            var sheet=lacquer[index];
            if(!sheet||sheet.width!=568*supersample){
                if(sheet){sheet.Release();Destroy(sheet);}
                sheet=lacquer[index]=new RenderTexture(568*supersample,198*supersample,0,RenderTextureFormat.ARGB32)
                    {name="军令织金",filterMode=FilterMode.Bilinear,wrapMode=TextureWrapMode.Clamp};
            }
            tribute.SetColor("_Faction",tint);
            tribute.SetColor("_Flame",hot);
            tribute.SetVector("_Play",new Vector4(t,energy,Ease(t/.51f),Settings.Current.shine));
            var previous=RenderTexture.active;
            Graphics.Blit(Texture2D.whiteTexture,sheet,tribute);
            RenderTexture.active=previous;
            GUI.DrawTexture(new Rect(-284,-99,568,198),sheet,ScaleMode.StretchToFill,true);
        }
        public void Gathering(float m){
            if(!legion||state?.nations==null)return;
            Box(m-230,539,460,85,ink);
            Box(m-230,539,460,2,foil);
            string hint=state.ExtraGuardPercent>0?"  ·  守方常备兵多 "+state.ExtraGuardPercent+"%":"";
            FitLine(m-228,542,456,34,"发下方国名选阵营"+hint,18,foil,true);
            int stride=state.Duel?224:112;
            for(int slot=0;slot<state.ActiveSides;slot++){
                int i=state.NationAt(slot);
                if(!state.Playing(i))continue;
                var n=state.nations[i];
                int team=Faction(n.id);
                float x=m-223+slot*stride;
                Box(x,579,stride-4,38,Color.Lerp(ink,Settings.Current.Team(team),.6f));
                string role=n.side=="Attacker"?"攻 · ":n.side=="Defender"?"守 · ":"";
                FitLine(x+1,580,stride-6,34,role+n.shortName+"  "+legion.ArmySize(team)+" 兵",20,Color.white,true);
            }
        }
        public void InviteToBattle(float x){
            var matrix=GUI.matrix;
            float t=Time.unscaledTime;
            GUI.matrix=matrix*Matrix4x4.Translate(new Vector3(x,563+Sin(t*.95f)*1.4f,0));
            Enamel(0,Emblem.Tiger,new Color(.047f,.405f,.35f),foil,t+1.4f,5,.41f);
            Gilt(-127,-35,307,37,"发 国 名  加 入 战 场",24,foil);
            FitLine(-127,-3,307,33,"发下方任一国名，即可开始备战",18,Color.white);
            GUI.matrix=matrix;
            for(int slot=0;slot<state.ActiveSides;slot++){
                int i=state.NationAt(slot);
                if(!state.Playing(i))continue;
                var n=state.nations[i];
                float left=x-204+slot*(state.Duel?206:103);
                var c=Settings.Current.Team(Faction(n.id));
                if(state.Duel){
                    Box(left,619,200,45,foil);
                    Box(left+1,620,198,43,ink);
                    Box(left+4,623,192,37,Color.Lerp(ink,c,.64f));
                    FitLine(left+5,622,81,39,n.shortName,25,Color.white,true);
                    Box(left+87,629,1,25,Alpha(foil,.6f));
                    FitLine(left+89,622,107,39,slot==0?"攻城":"守城",19,foil,true);
                    continue;
                }
                Box(left,619,97,45,foil);
                Box(left+1,620,95,43,ink);
                Box(left+4,623,89,37,Color.Lerp(ink,c,.61f));
                bool side=n.side=="Attacker"||n.side=="Defender";
                bool wide=n.shortName?.Length==2;
                FitLine(left+6,622,side?(wide?52:42):85,39,n.shortName,24,Color.white,true);
                if(side)FitLine(left+(wide?58:44),622,wide?31:44,39,n.side=="Defender"?"守":"攻",16,foil);
            }
        }
        readonly GUIContent announcement=new();
        void FitLine(float x,float y,float w,float h,string value,int size,Color tint,bool bold=false){
            textStyle.fontStyle=bold?FontStyle.Bold:FontStyle.Normal;
            announcement.text=value;
            textStyle.fontSize=size;
            while(size>12&&textStyle.CalcSize(announcement).x>w-2)textStyle.fontSize=--size;
            if(textStyle.CalcSize(announcement).x>w-2){
                var chars=new System.Globalization.StringInfo(value);
                int n=chars.LengthInTextElements;
                while(n>1&&textStyle.CalcSize(announcement).x>w-2)
                    announcement.text=chars.SubstringByTextElements(0,--n)+"…";
            }
            Text(x,y,w,h,announcement.text,size,tint);
            textStyle.fontStyle=FontStyle.Normal;
        }
        void Feathers(float time,int seed,Color tint,float energy){
            int total=RoundToInt((8+11*energy)*quality);
            float scale=Settings.Current.shine;
            if(scale<.02f)return;
            var original=GUI.color;
            for(int j=0;j<total;j++){
                int i=j+seed;
                float u=Clamp01((time-.083f-.26f*Rand(i+1))/(.42f+.82f*Rand(i+19)));
                if(u<=0||u>=1)continue;
                float side=j%2==0?1:-1;
                float reach=1-(1-u)*(1-u);
                float speed=Rand(i+105),heat=Sin(u*PI);
                var tail=new Vector2(side*(114+Rand(i+74)*45+reach*(43+78*speed)),
                    17-36*Rand(i+8)-reach*(36+Rand(i+20)*59)+u*u*(31+Rand(i+187)*87));
                var colour=Color.Lerp(tint,Color.white,speed);
                float length=(5+19*speed)*(1-u);
                Stroke(tail,tail+new Vector2(side*length,length*(u-.69f)),.69f+.91f*speed,Alpha(colour,heat*.84f*scale));
                Diamond(tail.x,tail.y,1+2.08f*speed,Alpha(foil,heat*scale));
            }
            GUI.color=original;
        }
        void Crest(float m,float y,Cue q,bool major){
            var old=GUI.matrix;
            var shade=GUI.color;
            float t=Max(0,q.age);
            bool gift=q.data.giftCount>0;
            bool hero=q.Type=="GeneralEntrance";
            bool ward=q.Type=="ShieldDome";
            var cfg=Settings.Current;
            float energy=hero?1.35f:major?1f:gift?.76f:.35f;
            float grow=Ease(t/.25f);
            float decay=Ease((q.span-t)/.38f);
            float hitBurst=Max(0,t-q.hit);
            float kick=(t>=q.hit&&gift)?Sin(hitBurst*19)*Exp(-hitBurst*7)*.037f:0;
            float beat=.11f*Exp(-5*t)*Sin(18*t)+kick;
            if(!liveRig)liveRig=GetComponent<CameraRig.PortraitCameraRig>();
            float detail=(AtGate||liveRig&&liveRig.Shot>0)?.875f:1;
            float size=Min(1.02f,cfg.titleScale*detail*(hero?.99f:major?.966f:.934f));
            float scale=size*(1+beat);
            bool speed=q.Type=="AttackSpeed",strike=q.Type=="HeavyStrike";
            var hot=q.formIndex>0?techniques[q.formIndex-1].ink:speed?new Color(.38f,1,.839f):strike?new Color(1,.48f,.19f):
                ward?new Color(.49f,.966f,1):q.data.giftName=="跑车"||FireVolley(q.data.giftName)?
                new Color(1,.42f,.12f):q.Type=="ArrowRain"?new Color(.66f,.82f,1):foil;
            float opening=.69f+.31f*grow;
            GUI.matrix=old*Matrix4x4.TRS(new Vector3(m,y+8*(1-grow)-16*(1-decay),0),
                Quaternion.identity,new Vector3(scale*opening,scale*(.87f+.13f*grow),1));
            Enamel(0,Insignia(q),q.team,hot,t,q.span-t,energy);
            Feathers(t,(int)(q.data.sequence%411),hot,energy);
            if(t>q.hit&&gift)Feathers(t-q.hit,257,hot,energy*.68f);
            bool rally=hero&&!q.released&&q.data.moraleGain>0;
            string headline=rally?$"{q.title} · 士气+{q.data.moraleGain:0.#}":q.title;
            if(speed||strike){
                float bonus=speed?q.data.attackSpeedBonus:q.data.heavyStrikeBonus;
                int seconds=speed?q.data.attackSpeedSeconds:q.data.heavyStrikeSeconds;
                if(seconds>0&&bonus>0)
                    headline=(speed?"刀枪攻速":"全军强击")+" +"+(bonus*100).ToString("0.##")+"% · "+seconds+"秒";
                // Jade comet trails vs a pair of crossing copper sparks, confined
                // to the gilded end cap. No wash over the characters below.
                float pulse=t>.91f?t-1.19f:t;
                if(pulse>0&&pulse<.86f&&Event.current.type==EventType.Repaint){
                    float u=Ease(pulse/.86f);
                    float a=Sin(u*PI);
                    for(int j=0;j<(speed?3:2);j++){
                        var tip=speed?new Vector2(-218+92*u-6*j,27-12*j-28*u):
                            new Vector2(-211+68*u,(j*2-1)*(u*76-38));
                        var tail=tip-(speed?new Vector2(46,-14):new Vector2(28,31*(j*2-1)))*a;
                        Stroke(tail,tip,3,Alpha(hot,.23f*a));
                        Stroke(tail,tip,1,Alpha(hot,.94f*a));
                        Diamond(tip.x,tip.y,3.2f*a,Alpha(Color.white,a));
                    }
                }
            }
            float intro=Ease((t-.13f)/.18f);
            GUI.color=Alpha(shade,shade.a*intro);
            float left=q.formIndex>0?-80:Insignia(q)==Emblem.Volley?-85:Insignia(q)==Emblem.Dragon?-114:-121;
            float line=187-left;
            if(gift){
                float emblem=q.nation?.Length==2?56:34;
                NationSeal(left+emblem*.5f,-15,q.team,q.nation);
                string what=AudienceGift(q.data)+(q.formIndex>0?" · 施招":" ×"+q.data.giftCount);
                announcement.text=what;textStyle.fontStyle=FontStyle.Normal;textStyle.fontSize=17;
                float badge=Clamp(textStyle.CalcSize(announcement).x+9,69,117);
                FitLine(left+emblem+3,-33+2*(1-intro),line-badge-emblem-4,34,ShortName(q.data.nickname),20,Color.white,true);
                FitLine(187-badge,-33,badge,34,what,17,Color.Lerp(foil,hot,.29f));
            }else{
                bool tag=q.Type!="DiplomacyFormed"&&!string.IsNullOrEmpty(q.nation)&&q.nation!="战";
                float emblem=tag?(q.nation.Length==2?60:41):0;
                if(tag)NationSeal(left+emblem*.5f,-15,q.team,q.nation);
                FitLine(left+emblem,-32,line-emblem,33,q.detail,18,Color.white);
            }
            Color letters=Color.Lerp(new Color(1,.861f,.529f),hot,.23f);
            Gilt(left,-5.5f+4*(1-intro),line,35,headline,hero?25:q.infantry?22:23,letters);
            GUI.color=shade;
            GUI.matrix=old;
        }

        // Administrative notices use a quieter version of the same silk and seal.
        // They never enqueue an army action, play a gift sound or move the camera.
        void OfficeNotice(float m,bool banner){
            if(offices.Count==0||Finished)return;
            var notice=offices.Peek();
            var old=GUI.matrix;var shade=GUI.color;
            float f=Ease(officeAge/.24f)*Ease((3.25f-officeAge)/.39f);
            var nation=state?.nations==null?null:System.Array.Find(state.nations,n=>n.id==notice.nationId);
            bool remove=notice.actionType=="OfficeDismissed";
            float size=banner?.76f:.89f;
            GUI.color=Alpha(shade,f);
            GUI.matrix=old*Matrix4x4.TRS(new Vector3(m,NoticeCentre(banner)-9*(1-f),0),Quaternion.identity,new Vector3(size,size,1));
            var team=Settings.Current.Team(Faction(notice.nationId));
            Enamel(1,Emblem.Signet,team,foil,officeAge,3.25f-officeAge,.67f);
            NationSeal(-96,-15,team,nation?.shortName??"令");
            FitLine(-64,-33,240,34,ShortName(notice.nickname),21,Color.white,true);
            string order=remove?"卸任 · "+notice.officeTitle:
                "册封"+notice.officeTitle+" · "+(notice.officePermanent?"跨局保留":"仅本局");
            Gilt(-124,-4,308,35,order,23,foil);
            GUI.matrix=old;
            GUI.color=shade;
        }
    }
}
