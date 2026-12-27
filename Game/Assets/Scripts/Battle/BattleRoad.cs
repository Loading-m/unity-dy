using UnityEngine;
using Settings=Fenghuo.Game.Core.BattleSettings;
using static UnityEngine.Mathf;

namespace Fenghuo.Game.Battle
{
    public sealed partial class LegionFormationSystem
    {
        // One world Z axis, south to north. A march ends on an observed arrival,
        // not on an animation timeout, camera cut or scheduled sequence.
        const float BridgeSouth=-72.1f, FerryLine=-45f, InnerLine=34, RoyalLine=88;
        public float RoadHead {get;private set;}=FerryLine;
        public float BattleFocus {get;private set;}=FerryLine;
        public float FrontX {get;private set;}
        public bool Arrived {get;private set;}
        float arrivalStart=-1, advanceOrigin;
        float Destination=>stage switch {2=>-4.5f,3=>26.5f,4=>78f,_=>FerryLine};
        public float Progress { get;private set; }
        void StartRoad(bool reset,int previous){
            if(!reset && stage==previous)return;
            Arrived=false;Progress=0;arrivalStart=-1;
            advanceOrigin=stage switch{2=>FerryLine,3=>10,4=>InnerLine,_=>FerryLine};
            RoadHead=show.Marching?advanceOrigin:front;
            groupReady=false;nextGroup=-1;holdGroup=clock;
            if(reset){FrontX=0;BattleFocus=RoadHead;}
        }

        // A broad bridge can host two fights with empty space between them.
        // Pick a live cluster near the current frame and ease to it. Keep the
        // march line, gate scripts and player orbit independent of this choice.
        struct ActorPoint { public Vector2 point; public float interest; }
        readonly ActorPoint[] viewPoints=new ActorPoint[Capacity+96];
        Vector2 viewGroup;
        float nextGroup,holdGroup;
        public int GroupRevision {get;private set;}
        bool groupReady;
        static bool WatchCluster(ActorPoint[] points,int n,Vector2 previous,bool sticky,out Vector2 focus){
            focus=previous;
            float top=-1;
            for(int i=0;i<n;i++){
                var pin=points[i].point;
                Vector2 sum=Vector2.zero;
                float score=0;
                for(int j=0;j<n;j++){
                    Vector2 d=points[j].point-pin;
                    float u=d.x*d.x*.0118f+d.y*d.y*.0105f;
                    if(u>1)continue;
                    float weight=points[j].interest*(1-.79f*u);
                    sum+=points[j].point*weight;
                    score+=weight;
                }
                if(score<=0)continue;
                var center=sum/score;
                float gap=(center-previous).sqrMagnitude;
                float continuity=1+(sticky?.49f:.16f)*Clamp01(1-gap/192f);
                if(score*continuity>top){top=score*continuity;focus=center;}
            }
            if(top<=0)return false;
            // An arch of riders or a pair of separated archery ranks can
            // have a mathematically central point with nobody near it.
            float gap2=float.MaxValue;
            var nearest=focus;
            for(int i=0;i<n;i++){
                float d=(points[i].point-focus).sqrMagnitude;
                if(d<gap2){gap2=d;nearest=points[i].point;}
            }
            if(gap2>3.2f*3.2f)focus=Vector2.MoveTowards(nearest,focus,1.8f);
            return true;
        }
        void FindGroup(){
            if(clock<nextGroup&&groupReady)return;
            nextGroup=clock+.23f;
            int n=0;
            float near=stage switch {1=>-69,2=>-23,3=>19, _=>56};
            // A duel may spill onto the sand well before a ferry is taken.
            // Keep the gate itself outside the frame selection until the march.
            float far=stage switch {1 or 2=>10.8f,3=>54, _=>95};
            for(int i=0;i<count;i++){
                ref var s=ref troops[i];
                if(!Standing(in s)||s.pos.y<near||s.pos.y>far)continue;
                float value=s.role==2?.55f:1;
                bool close=false;
                if(s.target>=0&&s.target<count&&Standing(in troops[s.target])){
                    close=(s.pos-troops[s.target].pos).sqrMagnitude<13;
                    value+=close?4.4f:.78f;
                }
                if(s.horse!=null&&s.horse.hp>0&&!s.horse.retired){
                    close|=(s.horse.pos-s.pos).sqrMagnitude<24;
                    value+=close?4.1f:1;
                }
                if(stage==1&&s.pos.y>-22&&!close)value*=.15f;
                viewPoints[n++]=new ActorPoint{point=s.pos,interest=value};
            }
            foreach(var r in show.Riders){
                if(n>=viewPoints.Length)break;
                if(r.hp<=0||r.inside||r.WaitingEntry||r.sally||r.retired||r.preview||r.parked||r.pos.y<near||r.pos.y>far)continue;
                bool close=r.duel!=null&&r.duel.hp>0&&(r.duel.pos-r.pos).sqrMagnitude<81 ||
                    r.mark>=0&&r.mark<count&&Standing(in troops[r.mark])&&(troops[r.mark].pos-r.pos).sqrMagnitude<36;
                float value=(r.commander?2.7f:1.27f)+(close?4.35f:0);
                if(stage==1&&r.pos.y>-22&&!close)value*=.18f;
                viewPoints[n++]=new ActorPoint{point=r.pos,interest=value};
            }
            Vector2 previous=groupReady?viewGroup:new Vector2(FrontX,BattleFocus);
            if(!WatchCluster(viewPoints,n,previous,groupReady,out var next)){
                groupReady=false;
                return;
            }
            // When distant duels alternate in intensity, finish the current
            // shot before cutting across the square. Do not hold an empty flank.
            bool jump=(next-previous).sqrMagnitude>11.8f*11.8f;
            if(groupReady&&jump&&clock<holdGroup){
                Vector2 local=Vector2.zero;
                float nearby=0;
                for(int i=0;i<n;i++){
                    var entry=viewPoints[i];
                    float weight=entry.interest*Clamp01(1-(entry.point-previous).sqrMagnitude/64f);
                    nearby+=weight;local+=entry.point*weight;
                }
                if(nearby>.23f){viewGroup=local/nearby;return;}
            }
            if(jump||!groupReady)holdGroup=clock+4.15f;
            if(jump&&combat&&clock>1.5f){
                GroupRevision++;
                FrontX=next.x;BattleFocus=next.y;
            }
            groupReady=true;viewGroup=next;
        }
#if UNITY_EDITOR
        public static void VerifyFraming(){
            ActorPoint Soldier(float x,float z,float weight=1)=>new(){point=new Vector2(x,z),interest=weight};
            var points=new[]{Soldier(-11,-38),Soldier(10,-39),Soldier(11,-38),Soldier(-10,-39)};
            if(!WatchCluster(points,4,new Vector2(11,-39),true,out var focus)||focus.x<9)
                throw new System.Exception("Camera moved from an active group to empty decking");
            points[0]=Soldier(-12,-38,6);
            if(!WatchCluster(points,4,focus,true,out focus)||focus.x>-9)
                throw new System.Exception("A duel must eventually outweigh a quiet flank");
            if(WatchCluster(points,0,focus,false,out _))throw new System.Exception("Empty cluster");
            var wide=new[]{Soldier(-4.3f,-32),Soldier(4.3f,-32)};
            for(int i=0;i<wide.Length;i++)wide[i].interest=1;
            var circle=new ActorPoint[13];
            circle[0]=Soldier(0,-32,.02f);
            for(int i=1;i<circle.Length;i++)
                circle[i]=Soldier(5.2f*Cos(i*PI/6),-32+5.2f*Sin(i*PI/6),1);
            if(!WatchCluster(wide,wide.Length,Vector2.zero,false,out focus)||Abs(focus.x)<1)
                throw new System.Exception("Split ranks lost their subjects");
            if(!WatchCluster(circle,circle.Length,Vector2.zero,false,out _))
                throw new System.Exception("A moving ring must have a shot");
            var man=new Fighter{stamina=1};
            if(!Standing(in man))throw new System.Exception("Unobstructed road");
            man.absent=true;
            if(Standing(in man))throw new System.Exception("Absent marcher");
            man.absent=false;man.queued=true;
            if(Standing(in man))throw new System.Exception("In-transit marcher");
            man.queued=false;man.behindDoor=true;
            if(Standing(in man))throw new System.Exception("Interior marcher");
            Debug.Log("[Broadcast] PASS two separated groups, active duel, no viewers, verified marching bodies");
        }
#endif
        bool coveringAdvance;
        void MeasureRoad(float dt){
            if(!siege)return;
            float a=-99,b=-99,c=-99,d=-99;
            float x=0,z=0,total=0;
            int arrived=0,melee=0;
            if(show.Marching){
                for(int i=0;i<count;i++){
                    ref readonly var soldier=ref troops[i];
                    if(!defending[soldier.nation]&&soldier.role!=2&&Standing(in soldier))melee++;
                }
            }
            coveringAdvance=show.Marching&&melee==0;
            for(int i=0;i<count;i++){
                ref var s=ref troops[i];
                if(!Standing(in s))continue;
                if(!defending[s.nation]&&(s.role!=2||coveringAdvance)){
                    float y=s.pos.y;
                    if(y>=Destination)arrived++;
                    if(y>a){d=c;c=b;b=a;a=y;}
                    else if(y>b){d=c;c=b;b=y;}
                    else if(y>c){d=c;c=y;}
                    else if(y>d)d=y;
                }
                float w=s.target>=0?2.1f:s.role==2?.24f:.73f;
                if(s.target>=0&&(troops[s.target].pos-s.pos).sqrMagnitude<7.3f)w+=2.85f;
                x+=s.pos.x*w;z+=s.pos.y*w;total+=w;
            }
            if(show.Marching)foreach(var r in show.Riders){
                if(!CanContest(r)||r.parked||defending[r.faction])continue;
                if(r.pos.y>=Destination)arrived++;
                if(coveringAdvance)a=Max(a,r.pos.y);
            }
            float line=d>-96?(b+c+d)/3:a;
            if(line>-96){
                float desired=Clamp(line,advanceOrigin-5,front+5);
                // Losing a scout does not pull the whole camera back down the road.
                float speed=show.Marching&&desired<RoadHead?.72f:6.7f;
                RoadHead=MoveTowards(RoadHead,desired,dt*speed);
            }
            float sight=total>0?z/total:front;
            if(show.Marching){
                // Follow the main body even while skirmishers are still holding the rear.
                sight=Clamp(RoadHead-1.4f,advanceOrigin,front);
                Progress=Max(Progress,Min(.99f,InverseLerp(advanceOrigin,Destination,RoadHead)));
                if(arrived>0 && arrivalStart<0)arrivalStart=clock;
                if(arrived==0){arrivalStart=-1;Arrived=false;}
                if(!Arrived&&arrivalStart>=0&&clock-arrivalStart>=(arrived>=3?.46f:2.1f)){
                    Arrived=true;Progress=1;
                    Debug.Log($"[Advance] Arrived stage={stage} forward={a:F2} crossing={arrived} time={clock:F2}");
                }
            }else{
                float lo=stage switch{1=>-52,2=>-6,3=>23,_=>68};
                float hi=stage switch{1=>-40,2=>6,3=>42,_=>89};
                sight=Clamp(sight,lo,hi);
            }
            float lateral=total>0?Clamp(x/total,-7.4f,7.4f):0;
            if(show.Marching||show.AtGate)groupReady=false;
            else{
                FindGroup();
                if(groupReady){
                    float sideLimit=stage<3?12.85f:19f;
                    lateral=Clamp(viewGroup.x,-sideLimit,sideLimit);
                    sight=Clamp(viewGroup.y,stage switch {1=>-67,2=>-19,3=>23,_=>61},stage switch {1 or 2=>7,3=>49,_=>91.5f});
                }
            }
            float catchup=groupReady?SmoothStep(0,1,InverseLerp(3.1f,9.8f,Max(Abs(FrontX-lateral),Abs(BattleFocus-sight)))):0;
            BattleFocus=MoveTowards(BattleFocus,sight,dt*(show.Marching?6.2f:groupReady?6.55f+7*catchup:4.3f));
            FrontX=MoveTowards(FrontX,lateral,dt*(groupReady?4.65f+8.2f*catchup:1.7f));
        }

        // Soldiers leave the inner barracks through two small side passages. The
        // central leaves remain barred until the ram breaks them.
        static float Postern(float x)=>x<0?-11:11;
        void PositionGarrison(ref Fighter s,int slot){
            float side=((slot/4+slot%4)&1)==0?-1:1;
            s.sortie=true;
            s.pos=new Vector2(side*(11+(slot/4%3-1)*1.04f),20.68f+(slot/12*2+slot%4/2)*1.41f+Hash(slot*41)*.16f);
            s.angle=180;s.velocity=Vector2.down;
        }
        void GarrisonBounds(ref Fighter s){
            float exit=Postern(s.pos.x);
            s.pos.x=Clamp(s.pos.x,exit-1.28f,exit+1.28f);
            if(s.pos.y<=10.58f)s.sortie=false;
        }
        // Preserve the actual position when a door opens. A man outside it
        // walks into the open passage first, then reconnects to the court graph.
        static Vector2 GateBound(Vector2 p,float margin=0){
            if(p.y>10.82f&&p.y<13.15f&&Abs(p.x)>3.56f-margin)p.y=10.82f;
            float half=p.y<=10.82f ? BridgeLimit : 3.56f;
            p.x=Clamp(p.x,-half+margin,half-margin);
            p.y=Max(BridgeSouth,p.y);
            return p;
        }
        static Vector2 GateWaypoint(Vector2 p,float file){
            if(p.y<10.82f&&Abs(p.x)>3.38f)return new Vector2(Sign(p.x)*2.69f,9.8f);
            return new Vector2(Clamp(file,-3.09f,3.09f),20.62f);
        }
        bool InPassage(in Fighter s)=>siege&&stage>=3&&s.pos.y<19.12f;
        bool Travelling(in Fighter s){
            if(!siege)return false;
            if(s.sortie||s.entrance.area!=0)return true;
            if(stage==1)return s.pos.y>FerryLine+16.8f;
            if(InPassage(in s))return true;
            if(show.Marching&&!defending[s.nation]&&(s.role!=2||coveringAdvance)&&s.pos.y<Destination+1.1f)return true;
            if(stage==2&&s.pos.y< -11.2f)return true;
            if(stage==4&&s.pos.y<72)return true;
            return false;
        }
        // The retreat and column use the same bounded velocity, collision and
        // leg cadence as ordinary fighters. Nearby enemies can still intercept.
        void MarchRoute(int i,ref Fighter s,ref Vector2 look,ref Vector2 walk){
            bool guard=defending[s.nation];
            float file=Across(i)*2-1;
            float speed=Min(Settings.Current.speed,Settings.Current.marchSpeed)*(.91f+.089f*Hash(i*183));
            Vector2 to;
            if(s.entrance.area!=0){
                to=s.pos.y<s.entrance.mouth.y-.14f?s.entrance.mouth:s.entrance.clear;
            }else if(s.sortie){
                to=new Vector2(Postern(s.pos.x)+file*.88f,9.17f);
                if(!combat)speed=Min(2.22f,speed);
            }else if(stage==1){
                to=new Vector2(Center(s.lane)+file*4.1f,FerryLine+(s.role==2?10:5.2f));
            }else if(InPassage(in s)){
                to=GateWaypoint(s.pos,file*3.05f);
            }else if(stage==2){
                float station=guard?7.5f:s.role==2?(coveringAdvance?-2.6f:-5):4.9f;
                to=new Vector2(file*13.2f,station);
            }else if(stage==3){
                // The escort walks past the gateway before settling on its
                // commanded seal. Cover slots can lie behind the arrival line.
                to=paths.Project(new Vector2(Center(s.lane)+file*3.7f,30.7f+Hash(i)*2.1f));
                if(!paths.Clear(s.pos,to))to=paths.Next(s.pos,to);
            }else if(stage==4){
                // Leave room for the cavalry through the open imperial avenue.
                // The three orders share one standard. Bias the approach across
                // the avenue, then let normal opponent selection take over.
                float width=s.pos.y<62?13.6f:19.6f;
                float x=width*(s.lane==0?file*.56f:(s.lane==1?-.57f:.57f)+file*.43f);
                float destination=guard?(s.role==2?92:87):s.role==2?(coveringAdvance?80:77):85;
                to=paths.Project(new Vector2(x,destination));
                if(!paths.Clear(s.pos,to)){
                    if(clock>=s.replan||!paths.Clear(s.pos,s.waypoint)||(s.waypoint-s.pos).sqrMagnitude<.37f){
                        s.waypoint=paths.Next(s.pos,to);s.replan=clock+.37f;
                    }
                    to=s.waypoint;
                }
            }else return;
            look=to-s.pos;
            walk=look.normalized*Min(look.magnitude*2,speed);
        }
    }
}
