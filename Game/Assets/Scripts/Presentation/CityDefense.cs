using UnityEngine;
using Settings=Fenghuo.Game.Core.BattleSettings;
using static UnityEngine.Mathf;

namespace Fenghuo.Game.Presentation
{
    public sealed partial class SiegeDirector
    {
        // One release at a time. The target is committed while the load is
        // still visible above the wall. No homing and no contact damage per frame.
        public bool WallAlert {get;private set;}
        public bool RollingWood {get;private set;}
        public Vector2 ImpactZone {get;private set;}
        public string DefenseName=>RollingWood?"滚木":"礌石";
        readonly Mesh[] supplies=new Mesh[6];
        readonly Material[] rigging=new Material[6];
        int wallTurns,wallTeam,wallLanded,wallConnections;
        float nextDrop,loadAt=-100,warning,flight;
        Vector3 lastLoad,edge,ground;
        bool spent,landed,released;
        string wallMatch;
        public int Drops=>wallLanded;
        public int WallHits=>wallConnections;
        void LoadSupplies(){
            int[] kind={33,3,15,19,20,32};
            int[] surface={11,3,15,3,3,1};
            for(int i=0;i<supplies.Length;i++){
                supplies[i]=Resources.Load<Mesh>("Siege/FortGear"+kind[i]);
                rigging[i]=Resources.Load<Material>("Pass"+surface[i]);
            }
        }
        void ResetWall(){
            wallMatch=siegeId;wallTurns=wallLanded=wallConnections=0;
            ClearOrders();
        }
        // One call for each accepted defense order, never a timer-driven launch.
        void ArmDrop(Cue order,int station,Vector2 target){
            bool timber=order.Type=="GateTimber";
            RollingWood=timber;
            working=order;operatorId=station;
            float x=target.x;
            edge=V(x,timber?8.39f:8.55f,12.15f);
            float z=timber?Min(10.2f,target.y+2.26f):Max(4.44f,target.y);
            ground=V(x,timber?.98f:1.083f,z);
            ImpactZone=new Vector2(x,timber?z-1.67f:z);
            wallTeam=order.faction;loadAt=clock;
            warning=Clamp(Settings.Current.wallWarning,.72f,2.2f);
            flight=timber?.98f:1.085f;
            lastLoad=edge;
            landed=spent=released=false;
            wallTurns++;
            nextDrop=clock+Max(warning+flight+(timber?2.23f:1.26f),Settings.Current.wallInterval);
            AnnounceWall(order.nation+"军 · "+ShortName(order.data.nickname)+" 令放"+DefenseName,warning+flight);
        }
        void WarnDrop(float t){
            float a=Ease(t/.24f)*(.57f+.19f*Sin(t*12));
            float w=RollingWood?1.66f:.71f;
            Color c=Alpha(new Color(1,.337f,.037f),a);
            Vector3 p=V(ImpactZone.x,.665f,ImpactZone.y);
            smoke.Footprint(p,w,.86f,a);
            // Three short chevrons point along the trajectory. Never a rotating zone.
            int count=RollingWood?3:1;
            for(int k=0;k<count;k++){
                Vector3 centre=p+Vector3.forward*((k-(count-1)*.5f)*1.24f);
                for(int sign=-1;sign<=1;sign+=2)
                    light.Line(centre+V(sign*w,0,.39f),centre-Vector3.forward*.35f,.17f,c,.56f);
            }
            light.Glow(edge,1.22f,Alpha(ember,a*.62f));
        }
        void Rampart(float dt){
            if(wallMatch!=siegeId)ResetWall();
            var cfg=Settings.Current;
            if(!cfg.rampartDefense||!legion||Finished||Area!=2||doorOpen){
                ClearOrders();return;
            }
            if(!fighting&&!paused)return;
            if(supplies[0]==null)LoadSupplies();
            if(dt>0)ServiceOrders();
            float age=clock-loadAt;
            if(working!=null&&!released&&!legion.AtStation(operatorId)){
                working=null;operatorId=-1;loadAt=-100;WallAlert=false;
                nextDrop=clock+.5f;
                if(counterId>=0&&!legion.AtStation(counterId))counterId=-1;
                AnnounceWall("投手倒下 · "+DefenseName+"中断");
            }
            FrameWall(dt);
            WallAlert=false;
            if(working==null)return;
            // Commit exactly once. Losing the person who is still pushing
            // the load cancels it, even on the frame crossing the release time.
            if(age>=warning)released=true;
            float after=age-warning-flight;
            float tail=RollingWood?2.06f:1.23f;
            if(age<0||after>tail){working=null;operatorId=-1;return;}
            WallAlert=after<.055f;
            if(WallAlert)WarnDrop(age);
            float u=Clamp01((age-warning)/flight);
            // Lower from the inner ledge, tip forward over the crenellation, then fall.
            Vector3 pos=Vector3.Lerp(edge,ground,u);
            pos.z+=1.16f*(1-Ease(age/warning));
            pos.y+=4.89f*flight*flight*u*(1-u)+.145f*(1-Ease(age/warning));
            // Dust traces the stone against dark planks, with a short sunlit edge.
            if(u>0&&after<0){
                Vector3 tangent=(lastLoad-pos).normalized;
                for(int j=1;j<=4;j++)
                    smoke.Glow(pos+tangent*(j*.235f),.38f+.09f*j,Alpha(new Color(.98f,.77f,.54f),.33f-.052f*j));
                light.Glow(pos+V(-.165f,.28f,-.17f),.56f,Alpha(gold,.31f));
            }
            float roll=(pos.z-edge.z)*172;
            if(after>=0){
                if(!landed){
                    landed=true;wallLanded++;
                    shake=Max(shake,.038f);
                    Play(RollingWood?"Timber":"Boulder",.70f);
                }
                float decel=Clamp01(after/(RollingWood?1.54f:.62f));
                float track=(RollingWood?4.5f:1.02f)*(2*decel-decel*decel);
                pos.z-=track;
                pos.y+=Abs(Sin(after*11.3f))*(RollingWood?.168f:.38f)*Exp(-after*4.25f);
                pos.x+=Sign(pos.x)*track*(RollingWood?.034f:.22f);
                roll-=track*(RollingWood?168:133);
                for(int k=0;k<quality*4;k++){
                    float v=Clamp01(after*(1.23f+.34f*Rand(k+11)));
                    if(v>=1)continue;
                    float side=Rand(39+k)*2-1;
                    var dust=ground+V(side*(.49f+2.34f*v),v*1.54f-.24f,v*(Rand(k+68)*2.25f-1.65f));
                    smoke.Glow(dust,.65f+.86f*v,Alpha(new Color(.84f,.63f,.41f),.42f*(1-v)));
                }
                if(!RollingWood)Sparks(ground,after,.87f,7*quality);
            }
            // Stop after one contact or once the timber has lost momentum.
            if(!spent&&dt>0&&u>.31f&&after<(RollingWood?1.35f:.28f)&&legion.WallContact(wallTeam,lastLoad,pos,RollingWood)){
                spent=true;wallConnections++;
            }
            lastLoad=pos;
            float size=1-Ease((after-tail+.34f)/.34f);
            float wobble=RollingWood?0:age*207;
            var matrix=Matrix4x4.TRS(pos,Quaternion.Euler(roll,wobble*.41f,wobble),Vector3.one*size);
            for(int part=RollingWood?1:0;part<(RollingWood?5:1);part++)
                if(supplies[part])Graphics.DrawMesh(supplies[part],matrix,rigging[part],0);
            if(!RollingWood&&supplies[5])Graphics.DrawMesh(supplies[5],matrix,rigging[5],0);
            smoke.Footprint(V(pos.x,.648f,pos.z),RollingWood?1.82f:.64f,.53f,size*.61f);
        }
    }
}
