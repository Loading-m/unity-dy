using UnityEngine;
using static UnityEngine.Mathf;
using System.IO;

namespace Fenghuo.Game.Presentation
{
    public sealed partial class SiegeDirector
    {
        static readonly Color ink=new(.052f,.037f,.054f,.94f);
        static readonly Color foil=new(1,.813f,.46f);
        GUIStyle textStyle;
        CameraRig.PortraitCameraRig liveRig;
        static void Box(float x,float y,float w,float h,Color color){
            var was=GUI.color;
            GUI.color=was*color;
            GUI.DrawTexture(new Rect(x,y,w,h),Texture2D.whiteTexture);
            GUI.color=was;
        }
        void Text(float x,float y,float w,float h,string value,int size,Color color){
            textStyle.fontSize=size;
            textStyle.normal.textColor=Color.black;
            GUI.Label(new Rect(x+1,y+1,w,h),value,textStyle);
            textStyle.normal.textColor=color;
            GUI.Label(new Rect(x,y,w,h),value,textStyle);
        }
        static void Diamond(float x,float y,float size,Color color){
            var m=GUI.matrix;
            GUI.matrix=m*Matrix4x4.TRS(new Vector3(x,y,0),Quaternion.Euler(0,0,45),Vector3.one);
            Box(-size*.5f,-size*.5f,size,size,color);
            GUI.matrix=m;
        }
        static void Stroke(Vector2 a,Vector2 b,float width,Color color)
        {
            var m=GUI.matrix;
            Vector2 d=b-a;
            GUI.matrix=m*Matrix4x4.TRS(a,Quaternion.Euler(0,0,Atan2(d.y,d.x)*Rad2Deg),Vector3.one);
            Box(0,-width*.5f,d.magnitude,width,color);
            GUI.matrix=m;
        }

        readonly System.Collections.Generic.List<Rect> labels=new(32);
        readonly System.Collections.Generic.List<(Rider rider,Vector2 pin)> riderPins=new(16);
        static readonly Color jadeLife=new(.29f,.85f,.74f),redLife=new(.92f,.215f,.145f);

        // Keep the tag next to its own helmet. Try a short stack, then the
        // flanking spaces. A temporary escort gauge never displaces a commander.
        bool PlaceLifeTag(Vector2 pin,float w,float top,float bottom,float bw,float bh,bool commander,out Rect tag)
        {
            tag=default;
            if(bottom-top<bh)return false;
            float x=pin.x-bw*.5f,y=pin.y-bh-5;
            for(int k=0;k<(commander?35:7);k++){
                int row=k/5,col=k%5;
                int up=(row+1)/2*(row%2==0?1:-1);
                float side=(col%2==0?1:-1)*(col==0?0:col<=2?bw*.5f+15:bw+5);
                tag=new Rect(Clamp(x+side,5,w-bw-5),Clamp(y+up*(bh+5),top,bottom-bh),bw,bh);
                bool occupied=false;
                foreach(var other in labels)if(tag.Overlaps(other)){occupied=true;break;}
                if(!occupied){
                    labels.Add(new Rect(tag.x-3,tag.y-3,bw+6,bh+6));
                    return true;
                }
            }
            return false;
        }

        static void LifeTrack(float x,float y,float width,float height,float value,float capacity,Color color,float hit)
        {
            Box(x,y,width,height,new Color(.23f,.17f,.14f));
            float filled=width*Clamp01(value/Max(.001f,capacity));
            if(filled<=0)return;
            Box(x,y,filled,height,Color.Lerp(color,Color.white,hit*.84f));
            Box(x,y,filled,Max(.75f,height*.22f),Color.Lerp(color,Color.white,.46f));
        }

        void RiderTag(Rider r,Vector2 pin,Rect tag,float s,bool notice,Color team)
        {
            float x=tag.x,y=tag.y,bw=tag.width,bh=tag.height;
            bool captain=r.commander;
            Color edge=captain?Color.Lerp(foil,Color.white,r.hit):Color.Lerp(team,foil,.55f);
            var tether=new Vector2(Clamp(pin.x,x+3,tag.xMax-3),Clamp(pin.y,y,tag.yMax));
            if(captain){
                Stroke(tether,pin,1.2f,Alpha(edge,.85f));
                Diamond(pin.x,pin.y,3.6f,edge);
            }
            Box(x-1,y,bw+2,bh+2,new Color(0,0,0,.45f));
            Box(x,y,bw,bh,edge);
            Box(x+1,y+1,bw-2,bh-2,ink);
            if(captain){
                Box(x+1,y+1,bw-2,17*s,Color.Lerp(ink,team,.58f));
                FitLine(x+1,y-1.5f*s,bw-2,20*s,r.title??"主将",RoundToInt(13*s),Color.white);
                y+=18*s;
                Text(x,y-3*s,32*s,19*s,"体力",RoundToInt(12*s),new Color(1,.76f,.64f));
                LifeTrack(x+33*s,y+4*s,bw-38*s,6*s,r.hp,r.maxHP,redLife,r.hit);
                y+=14*s;
                if(r.maxGuard>0){
                    Text(x,y-3*s,32*s,19*s,"耐受",RoundToInt(12*s),foil);
                    LifeTrack(x+33*s,y+4*s,bw-38*s,5*s,r.guard,r.maxGuard,foil,0);
                    y+=14*s;
                }
            }
            if(notice){
                bool standing=r.seat==SeatState.GettingUp && r.phaseTime>=Core.BattleSettings.Current.getUpTime*.48f;
                string action=r.OnFoot?"步战":standing?"起身":r.thrown?"摔落":"下马";
                if(r.Changing&&!standing&&r.thrown&&r.fallLoss>0)
                    action+=" -"+r.fallLoss.ToString("0.##",System.Globalization.CultureInfo.InvariantCulture);
                Color accent=r.Changing&&!standing&&r.thrown?new Color(1,.55f,.34f):foil;
                Box(x+2,y+1,bw-4,14*s,Alpha(accent,.13f));
                Text(x,y-s,bw,18*s,action,RoundToInt(12*s),accent);
            }else if(r.InSaddle&&r.maxHorseHp>0){
                float margin=(captain?33:20)*s;
                Text(x,y-3*s,margin-s,19*s,captain?"战马":"马",RoundToInt(12*s),new Color(.69f,1,.93f));
                LifeTrack(x+margin,y+4*s,bw-margin-5*s,6*s,r.horseHp,r.maxHorseHp,jadeLife,r.horseHit);
            }
        }

        void CompactLife(Rider r,Vector2 pin,float width,float top,float bottom,Color team){
            // Keep a commander's tracks even when a full nameplate will not
            // fit beside the helmet. Never move the card above the dispatch.
            bool guard=r.maxGuard>0, horse=r.InSaddle&&r.maxHorseHp>0;
            float bar=51,bh=10+(guard?5:0)+(horse?5:0);
            if(!PlaceLifeTag(pin,width,top,bottom,bar,bh,true,out var tag))return;
            var near=new Vector2(Clamp(pin.x,tag.x+3,tag.xMax-3),Clamp(pin.y,tag.y,tag.yMax));
            Stroke(near,pin,1,Alpha(foil,.79f));
            Box(tag.x-1,tag.y-1,bar+2,bh+2,Color.Lerp(foil,team,.6f));
            Box(tag.x,tag.y,bar,bh,ink);
            Box(tag.x+1,tag.y+1,4,bh-2,team);
            float y=tag.y+2;
            LifeTrack(tag.x+7,y,bar-9,6,r.hp,r.maxHP,redLife,r.hit);
            y+=7;
            if(guard){LifeTrack(tag.x+7,y,bar-9,4,r.guard,r.maxGuard,foil,0);y+=5;}
            if(horse)LifeTrack(tag.x+7,y,bar-9,4,r.horseHp,r.maxHorseHp,jadeLife,r.horseHit);
        }
        void CommanderBars(float w,float h,float width,bool banner){
            labels.Clear();
            if(Event.current.type!=EventType.Repaint||cavalry.Count==0||Finished)return;
            if(!liveRig)liveRig=GetComponent<CameraRig.PortraitCameraRig>();
            if(!liveRig||!liveRig.Portrait||InsideGate&&!liveRig.Manual&&(!Breaching||Crossing<3.8f))return;
            var cfg=Core.BattleSettings.Current;
            float top=LabelFloor(banner)+2;
            float bottom=state?.phase=="Preparing"?533:WallMessage!=null?536:585;
            riderPins.Clear();
            if(banner&&WallCommand(Headline()?.Type))labels.Add(new Rect(w*.5f-229,389,430,96));
            foreach(var r in cavalry){
                if(r.hp<=0||r.retired||r.inside||r.WaitingEntry||r.entry?.walkingOut==true&&r.entry.elapsed<CurtainLead||!r.saddleBody||!r.saddleBody.gameObject.activeInHierarchy)continue;
                if(AtGate&&!liveRig.Manual&&r.pos.y<2)continue;
                // Track the animated head even as the rider separates from the
                // horse. Once on foot the abandoned saddle is no longer relevant.
                float body=r.MountScale*Ease(r.age/.25f);
                var head=r.saddleBody.head;
                var pos=head?head.position+Vector3.up*(.31f*body+.075f):
                    HorseWorld(r.pos)+Vector3.up*((r.InSaddle?3.08f+r.rear*.54f:1.9f)*body+.13f);
                var pt=liveRig.Portrait.WorldToViewportPoint(pos);
                var pin=new Vector2(w*.5f+width*(pt.x-.5f),h*(1-pt.y));
                if(pt.z<=0||pin.x<0||pin.x>w||pin.y<top-(r.commander?24:0)||pin.y>=630)continue;
                labels.Add(new Rect(pin.x-11,pin.y-1,22,25));
                if(r.commander||r.Changing||r.groundNotice>0||r.InSaddle&&r.mountNotice>0)
                    riderPins.Add((r,pin));
            }
            for(int pass=0;pass<2;pass++)foreach(var (r,pin) in riderPins){
                if(r.commander!=(pass==0))continue;
                bool notice=r.Changing||r.OnFoot&&r.groundNotice>0;
                bool riding=r.InSaddle&&r.maxHorseHp>0;
                if(!r.commander&&!notice&&!riding)continue;
                float s=r.commander?cfg.barScale:Clamp(cfg.barScale,.88f,1.1f);
                float bw=(r.commander?(r.title?.Length>8?121:109):notice?82:55)*s;
                float bh=((r.commander?(r.maxGuard>0?46:32):0)+(riding||notice?17:2))*s;
                if(pin.y<top||!PlaceLifeTag(pin,w,top,bottom,bw,bh,r.commander,out var tag)){
                    if(r.commander)CompactLife(r,new Vector2(pin.x,Max(top,pin.y)),w,top,bottom,cfg.Team(r.faction));
                    continue;
                }
                var alpha=GUI.color;
                if(!r.commander&&!r.Changing)
                    GUI.color=Alpha(alpha,Ease((notice?r.groundNotice:r.mountNotice)/.24f));
                RiderTag(r,pin,tag,s,notice,cfg.Team(r.faction));
                GUI.color=alpha;
            }
        }

        // These markers follow the same world positions that the VAT batches render.
        // They disappear with the actor or after the identification window.
        void ArrivalLabels(float w,float h,float width,bool banner)
        {
            if(!legion||Finished)return;
            if(!liveRig)liveRig=GetComponent<CameraRig.PortraitCameraRig>();
            if(!liveRig||!liveRig.Portrait)return;
            float top=LabelFloor(banner);
            var old=GUI.color;
            for(int i=0;i<legion.MarkerSlots;i++){
                if(!legion.ArrivalPoint(i,out var head,out int side,out float fade))continue;
                var view=liveRig.Portrait.WorldToViewportPoint(head);
                float x=w*.5f+width*(view.x-.5f),y=h*(1-view.y);
                if(view.z<=0||x<17||x>w-17||y<top+30||y>610)continue;
                if(Event.current.type==EventType.Repaint)legion.MarkVisible(i);
                GUI.color=Alpha(old,fade);
                var tint=Core.BattleSettings.Current.Team(side);
                var pin=new Vector2(x,y);
                Stroke(pin+new Vector2(-7,-8),pin,3,foil);
                Stroke(pin+new Vector2(7,-8),pin,3,foil);
                Box(x-12,y-31,24,22,foil);Box(x-11,y-30,22,20,ink);
                Box(x-10,y-29,20,18,Alpha(tint,.7f));
                Text(x-11,y-31,22,22,"援",15,Color.white);
            }
            GUI.color=old;
        }

        void FieldTotals(){
            if(!legion||Finished||state?.nations==null)return;
            int total=0,pending=0;
            for(int i=0;i<4;i++){
                if(!state.Playing(i))continue;
                total+=legion.ReinforcementCount(i);
                pending+=legion.QueueCount(i);
            }
            if(total+pending==0)return;
            Box(27,689,486,32,ink);
            Text(31,690,104,30,pending>0?"已到 / 在途":"在场援兵",17,foil);
            int stride=state.Duel?184:92;
            for(int slot=0;slot<state.ActiveSides;slot++){
                int i=state.NationAt(slot);
                if(!state.Playing(i))continue;
                var name=state.nations[i].shortName;
                int n=legion.ReinforcementCount(i);
                float left=137+stride*slot;
                Box(left,698,4,15,Core.BattleSettings.Current.Team(i));
                int waiting=legion.QueueCount(i);
                string counts=pending>0?n+"/"+waiting:n.ToString();
                Text(left+5,690,stride-15,30,name+" "+counts,counts.Length>4?14:17,n+waiting==0?Color.gray:Color.white);
            }
        }

        // A restored settlement and the capture ceremony bypass Overlay.
        // Initialise the shared lettering from the current OnGUI event.
        public void PrepareLettering(Font font){
            textStyle??=new GUIStyle(GUI.skin.label){
                alignment=TextAnchor.MiddleCenter,richText=false,clipping=TextClipping.Clip,
                padding=new RectOffset(),wordWrap=false
            };
            if(font&&textStyle.font!=font)textStyle.font=font;
        }
        public void Overlay(float w,float h,float width,Font font)
        {
            PrepareLettering(font);
            float m=w*.5f;
            BuffStrip();
            Cue top=Headline();
            foreach(var q in active){
                if(q.age<0)continue;
                bool general=q.Type=="GeneralEntrance";
                if(general&&q.data==top?.data&&!Finished){
                    float strength=Ease(q.age/.22f)*Ease((q.span-q.age)/.43f);
                    for(int i=0;i<9;i++){
                        float d=(9-i)*.009f*width;
                        Color a=Alpha(gold,strength*.021f);
                        Box(m-width*.5f,0,d,h,a); Box(m+width*.5f-d,0,d,h,a);
                    }
                    float flash=Max(0,1-Abs(q.age-q.hit)*5);
                    if(flash>0){
                        Box(m-width*.5f,0,width*.046f,h,Alpha(foil,flash*.19f));
                        Box(m+width*.454f,0,width*.046f,h,Alpha(foil,flash*.19f));
                    }
                }
                if(q.recovered||q.released||WallCommand(q.Type)||q.infantry||q.data.amount<=0||q.age<q.hit||q.age>q.hit+1.3f||q.Type=="GiftSalute")continue;
                if(q.data.giftCount==0&&q.Type!="RoundSettlement")continue;
                var cam=Camera.main;
                if(cam==null||!cam.enabled)cam=GetComponent<CameraRig.PortraitCameraRig>().Portrait;
                Vector3 world=cam.WorldToViewportPoint(V(q.x,3.5f,q.z));
                if(world.z<=0)continue;
                float t=(q.age-q.hit)/1.3f;
                bool support=state?.mode is "FourSeals" or "DiplomacyWar";
                bool convoy=state?.mode=="DragonEscort";
                bool positive=q.dir<0||q.Type=="ShieldDome"||convoy||support;
                var old=GUI.color;GUI.color=Alpha(Color.white,1-t*t);
                float px=Clamp(m+(world.x-.5f)*width,m-width/2+62,m+width*.36f-62);
                string impact=support?"助战 +"+q.data.amount:positive?
                    (convoy?"+"+q.data.amount+"里":"援防 +"+q.data.amount):SupportText(q.data);
                float half=impact.Length>10?113:78;
                px=Clamp(px,m-width*.5f+half+6,m+width*.39f-half);
                FitLine(px-half,Clamp((1-world.y)*h-64*t,HeaderBottom+10,h*.71f),2*half,44,
                    impact,RoundToInt((impact.Length>10?19:22)-5*t),positive?ice:foil,true);
                GUI.color=old;
            }
            if(top!=null&&!Finished){
                var old=GUI.color;
                GUI.color=Alpha(Color.white,Ease(top.age/.21f)*Ease((top.span-top.age)/.38f));
                Crest(m-14,WallCommand(top.Type)?437:RibbonCentre,top,CueRank(top)>=5);
                GUI.color=old;
            }
            CrewLabels(w,h,width);
            ArrivalLabels(w,h,width,top!=null&&!Finished);
            FieldTotals();
            CommanderBars(w,h,width,top!=null&&!Finished);
            DrawWounds(w,h,top!=null&&!Finished);
            OfficeNotice(m-14,top!=null&&!Finished);
            if(reel>=0 || top?.preview==true){
                Box(28,324,111,31,ink);
                Text(28,324,111,31,"演武预览",18,foil);
            }
        }

        // Optional deterministic frame export. Ordinary play performs no file I/O here.
        public bool Capturing => captureDir != null;
        string captureDir;
        StreamWriter cueSheet;
        int frame=-1,framesTotal=930;
        bool exerciseCapture;
        void BeginCaptureIfRequested(){
            if(!Application.isEditor && System.Array.IndexOf(System.Environment.GetCommandLineArgs(),"-siege-reel")>=0){
                exerciseCapture=System.Array.IndexOf(System.Environment.GetCommandLineArgs(),"-exercise")>=0;
                captureDir=Path.Combine(Application.temporaryCachePath,"Siege-"+System.DateTime.Now.ToString("yyyyMMdd-HHmmss"));
                Directory.CreateDirectory(captureDir);
                Debug.Log("[Reel] "+captureDir);
                cueSheet=File.CreateText(Path.Combine(captureDir,"cues.tsv"));
                cueSheet.AutoFlush=true;
            }
        }
        void CaptureTick(){
            if(captureDir==null||Time.time<4 && !exerciseCapture)return;
            if(frame<0){
                if(exerciseCapture){
                    var exercise=GetComponent<ExercisePlayer>();
                    if(!exercise ||!exercise.Playing)return;
                    framesTotal=exercise.CloseReel?30*32:RoundToInt(exercise.Duration*15);
                }else ToggleReel();
                frame=0;Time.captureFramerate=exerciseCapture&&!GetComponent<ExercisePlayer>().CloseReel?15:30;
                ResetMix();
            }
            if(exerciseCapture){
                var playback=GetComponent<ExercisePlayer>();
                if(!playback.CloseReel)framesTotal=RoundToInt(playback.Duration*15);
            }
            if(frame<framesTotal)StartCoroutine(WriteFrame(frame++));
            else if(frame++>framesTotal+8){
                EndCapture(); Application.Quit();
            }
        }
        System.Collections.IEnumerator WriteFrame(int num){
            yield return new WaitForEndOfFrame();
            var tex=ScreenCapture.CaptureScreenshotAsTexture();
            File.WriteAllBytes(Path.Combine(captureDir,$"{num:D4}.jpg"),tex.EncodeToJPG(95));
            Destroy(tex);
        }
        void LogSound(string key,float gain){
            if(frame>=0&&frame<=framesTotal)cueSheet?.WriteLine(System.FormattableString.Invariant($"{Max(0,frame-1)}\t{key}\t{gain}"));
        }
        void EndCapture(){
            if(captureDir==null)return;
            cueSheet?.Dispose();cueSheet=null;captureDir=null;Time.captureFramerate=0;
        }
    }
}
