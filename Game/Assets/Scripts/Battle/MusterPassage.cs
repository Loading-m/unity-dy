using UnityEngine;
using static UnityEngine.Mathf;
using Settings=Fenghuo.Game.Core.BattleSettings;

namespace Fenghuo.Game.Battle
{
    public sealed partial class LegionFormationSystem
    {
        // World X/Z. A file leaves its muster point, crosses the threshold,
        // then joins ordinary navigation. Never project the first two points
        // out of an entrance before the marching feet have crossed it.
        internal bool TryMusterRoute(int nation,int lane,int file,
            out Vector2 origin,out Vector2 mouth,out Vector2 clear)
        {
            origin=mouth=clear=default;
            if(!siege||!InBattle(nation))return false;
            lane=Clamp(lane,0,2);
            bool guard=defending[nation];
            float side=lane==1?-1:lane==2?1:((nation+file)&1)==0?-1:1;
            if(stage<3){
                if(guard){
                    if(stage==2&&!show.Clearing)return false;
                    float x=11*side;
                    origin=new Vector2(x,20.72f);
                    mouth=new Vector2(x,14.1f);
                    clear=new Vector2(x,9.17f);
                }else if(stage==1){
                    // March from the earth bank between the two mantlets. The
                    // planking starts at -74, behind the normal combat bound.
                    float x=lane==0?0:side*6.05f;
                    origin=new Vector2(x,-77.35f);
                    mouth=new Vector2(x,-74);
                    clear=new Vector2(x,BridgeSouth+.32f);
                }else{
                    float x=lane==0?Camp(nation).x:side*8.35f;
                    origin=new Vector2(x,-38.25f);
                    mouth=new Vector2(x,-31.5f);
                    clear=new Vector2(x,-26.4f);
                }
                return true;
            }
            if(stage==3){
                if(openCamps==0)return false;
                if((openCamps&(1<<lane))==0)
                    lane=PriorityCamp(openCamps,nation,weights[nation,0],weights[nation,1],weights[nation,2]);
                if(guard){
                    // The three Tripo meshes have distinct doorways, all facing south.
                    var site=CampSite.All[lane];
                    float x=site.center.x+(lane==0?0:-.15f);
                    mouth=new Vector2(x,lane==0?43.67f:lane==1?42.10f:42.76f);
                    origin=mouth+Vector2.up*.83f;
                    clear=new Vector2(x,site.center.y-site.radius-Settings.Current.obstaclePadding-.38f);
                }else{
                    float x=lane==0?0:lane==1?-1.96f:1.96f;
                    origin=new Vector2(x,4.6f);
                    mouth=new Vector2(x,12.2f);
                    clear=new Vector2(x,20.62f);
                }
                return true;
            }
            if(stage!=4)return false;
            if(guard){
                origin=new Vector2(23.66f*side,99.65f);
                mouth=new Vector2(23.66f*side,95.76f);
                clear=new Vector2(20.15f*side,93.50f);
            }else{
                origin=new Vector2(8*side,58.4f);
                mouth=new Vector2(8*side,62.5f);
                clear=new Vector2(8*side,66.9f);
            }
            return true;
        }

        // Ask for the slit just before the next file steps through. An order
        // changing camps mid-stride cannot move the physical opening with it.
        internal float TentExit(int lane)
        {
            if(!siege||stage<3||(uint)lane>=3)return 0;
            float x=CampSite.All[lane].center.x;
            for(int i=regularCount;i<count;i++){
                ref readonly var s=ref troops[i];
                if(s.absent||s.arrival<=0||!defending[s.nation])continue;
                if(s.queued&&stage==3&&s.lane==lane&&(openCamps&(1<<lane))!=0&&s.musterAt<=clock+.33f)return 1;
                if(s.entrance.area==3&&s.sortie&&s.recover<=0&&
                    Abs(s.entrance.mouth.x-x)<.3f&&s.pos.y>s.entrance.mouth.y-1.18f)return 1;
            }
            return 0;
        }

        struct MusterPath
        {
            public int area;
            public Vector2 origin,mouth,clear;
        }

        // Use these paths for reinforcements and the exercise relief column.
        // Ordinary live replacements, gate crews, wall stairs and score-mode
        // camps keep their existing rules.
        bool FreePassage(in Fighter file,out MusterPath path)
        {
            path=default;
            if(!siege||file.towerSide!=0||file.arrival<=0&&(!DrillGate||defending[file.nation]))return true;
            if(!TryMusterRoute(file.nation,file.lane,file.gateSlot,
                out path.origin,out path.mouth,out path.clear))return false;
            path.area=stage;
            // Countries may share one tent or postern. The previous file must
            // have walked out of the first metre; a queued man still counts.
            for(int i=DrillGate?0:regularCount;i<count;i++){
                ref readonly var other=ref troops[i];
                if(other.entrance.area==stage&&other.recover<=0&&
                    (path.origin-other.pos).sqrMagnitude<1.24f*1.24f)return false;
            }
            return true;
        }

        void Enter(ref Fighter s,in MusterPath path)
        {
            s.entrance=path;
            s.sortie=defending[s.nation]||path.area==1;
            s.pos=s.stepOrigin=path.origin;
            var forward=(path.mouth-path.origin).normalized;
            s.angle=Bearing(forward);
            s.velocity=forward*1.2f;
        }

        // An open attacking column can be intercepted. The gate and tent
        // interiors are restricted to their own path until the feet emerge.
        bool CrossingMouth(ref Fighter s,float dt)
        {
            if(s.entrance.area==0)return false;
            if(!s.sortie){
                if(stage!=s.entrance.area||s.pos.y>=s.entrance.clear.y-.46f)s.entrance=default;
                return false;
            }
            if(!combat||settled){s.velocity=Vector2.zero;return true;}
            float directionZ=Sign(s.entrance.clear.y-s.entrance.origin.y);
            Vector2 target=(s.entrance.mouth.y-s.pos.y)*directionZ>.03f?s.entrance.mouth:s.entrance.clear;
            float pace=Min(Settings.Current.speed,Settings.Current.marchSpeed);
            float speed=MoveTowards(s.velocity.magnitude,pace,dt*7.4f);
            var direction=target-s.pos;
            s.angle=MoveTowardsAngle(s.angle,Bearing(direction),dt*325f);
            s.pos=Vector2.MoveTowards(s.pos,target,speed*dt);
            s.velocity=direction.normalized*speed;
            if((s.entrance.clear-s.pos).sqrMagnitude<.07f*.07f){
                s.entrance=default;
                s.sortie=false;
                s.replan=0;
            }
            return true;
        }

        static float ExitLean(in Fighter s)
        {
            if(!s.sortie||s.entrance.area!=3)return 0;
            // Duck through the south-facing opening, then straighten over
            // one running stride. Footwork still uses the actual displacement.
            float z=s.entrance.mouth.y-s.pos.y;
            return 9.5f*(1-SmoothStep(0,1,InverseLerp(.08f,1.30f,z)));
        }

    }
}
