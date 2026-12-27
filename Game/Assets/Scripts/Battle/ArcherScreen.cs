using UnityEngine;
using Settings=Fenghuo.Game.Core.BattleSettings;
using static UnityEngine.Mathf;

namespace Fenghuo.Game.Battle
{
    public sealed partial class LegionFormationSystem
    {
        int bowEvades,drawAborts;
        float closestRelease,releaseSum,closestThreat;
        float SafeShot=>Settings.Current.bowSafety;
        float StandOff=>Max(SafeShot+1.4f,Settings.Current.bowRange);

        Vector2 RearPost(int i,in Fighter s,Vector2 anchor){
            // Actual firing slots are recomputed after the whole roster
            // has left its barracks. This is only the initial muster position.
            var right=RankRight(RankFront(s.nation));
            return RankOrigin(s.nation,0)+right*((Across(i)-.5f)*(escort?7.6f:10.5f));
        }

        // Check other attackers too, not just the intended target. Distances for
        // cavalry start at the outside of the horse's body.
        float NearestThreat(in Fighter s,out Vector2 away){
            float best=10000;
            away=Vector2.zero;
            for(int j=0;j<count;j++){
                ref var t=ref troops[j];
                if(t.recover>0||t.onWall||allies[s.nation,t.nation])continue;
                var delta=s.pos-t.pos;
                if(delta.sqrMagnitude>=best)continue;
                best=delta.sqrMagnitude;away=delta;
            }
            best=Sqrt(best);
            foreach(var r in show.Riders){
                if(!RiderValid(s.nation,r))continue;
                var delta=s.pos-r.pos;
                float d=Max(0,delta.magnitude-.84f*r.MountScale);
                if(d>=best)continue;
                best=d;away=delta;
            }
            away=away.normalized;
            return best;
        }

        void ArcherMovement(int i,float dt,ref Fighter s,Vector2 rear,Vector2 target,bool aimed,
            ref Vector2 look,ref Vector2 walk,ref bool ready){
            float separation=NearestThreat(in s,out var away);
            float safety=SafeShot;
            var home=rear-s.pos;
            if(separation<safety+1.15f){
                if(away.sqrMagnitude<.01f)away=Dir(s.seed);
                var tangent=new Vector2(-away.y,away.x);
                float side=Vector2.Dot(tangent,home);
                if(Abs(side)<.35f)side=Sin(s.seed);
                // At parapets and corners break sideways; never back through a wall.
                var test=s.pos+away*1.6f;
                bool blocked=stage<3?Abs(test.x)>BridgeLimit||test.y>10.91f||test.y<BridgeSouth:
                    !paths.Walkable(test)||!paths.Clear(s.pos,test);
                if(blocked){
                    var edge=new Vector2(0,stage<3?front-5:front);
                    side=Vector2.Dot(edge-s.pos,tangent);
                }
                // A short sidestep can buy a shot. Repeated retreats cost breath.
                // Breath is independent of HP and never gives invulnerability.
                s.evade=Max(0,s.evade-dt/Max(.4f,Settings.Current.bowDodgeSeconds));
                float pace=Lerp(.66f,2.44f,SmoothStep(0,1,Clamp01(s.evade*2.45f)));
                if(separation<1.8f)pace*=.71f;
                walk=(away*(blocked?.23f:1f)+tangent*((side<0?-1:1)*(blocked?1f:.34f))).normalized*pace;
                look=-away;
                ready=false;bowEvades++;
                return;
            }
            if(separation>safety+1.9f)s.evade=Min(1,s.evade+dt*.31f);
            var dest=rear;
            ready=false;
            if(inLine[i]){
                dest=firingPost[i];
                float distance=(s.pos-dest).sqrMagnitude;
                if(aimed){
                    Vector2 delta=target-s.pos;
                    look=delta;
                    float reach=s.swing.volley>0?Max(21,BowReach):BowReach;
                    // Marching, sidestepping and drawing are exclusive. A man
                    // forced out of line must regain his place for the next draw.
                    ready=distance<.72f*.72f && s.velocity.sqrMagnitude<1.12f &&
                        delta.sqrMagnitude>=safety*safety && delta.sqrMagnitude<=reach*reach &&
                        Abs(DeltaAngle(s.angle,Bearing(delta)))<24 && (stage<3||paths.Clear(s.pos,target));
                    if(ready||s.swing.active){walk=Vector2.zero;return;}
                }else{
                    look=distance>1?dest-s.pos:RankFront(s.nation);
                    // A lone survivor can take an undefended post, including
                    // the last wing. No shooting while away from the line.
                    if(s.campPost>0&&separation>BowReach&&siege&&stage==3&&
                       CampAt(dest,stage)!=s.campPost-1){
                        dest=CampStation(stage,s.campPost-1,defending[s.nation],true,Across(i),.5f);
                        look=dest-s.pos;
                    }
                }
            }
            if(stage>=3){
                dest=paths.Project(dest);
                if(!paths.Clear(s.pos,dest)){
                    if(clock>=s.replan||!paths.Clear(s.pos,s.waypoint)){
                        s.waypoint=paths.Next(s.pos,dest);
                        s.replan=clock+Settings.Current.routeInterval;
                    }
                    dest=s.waypoint;
                }
            }
            walk=Vector2.ClampMagnitude((dest-s.pos)*2.75f,2.79f);
        }
    }
}
