using UnityEngine;
using Settings = Fenghuo.Game.Core.BattleSettings;
using static UnityEngine.Mathf;

namespace Fenghuo.Game.Presentation
{
    public sealed partial class SiegeDirector
    {
        static void EndExchange(Rider r){
            r.exchanges=0;r.strikeAt=-10;r.guarding=false;
            r.escapeUntil=r.stalled=r.retargetAt=0;
            r.art=Vector4.zero;r.thrust=0;r.tip=Vector3.zero;
            r.spent=false;r.stroke=-1;
        }
        static void ResetDuel(Rider r){
            r.duel=r.paired=r.screen=null;r.mountedThreats=0;
            EndExchange(r);
        }
        static bool Combatant(Rider r)=>r.InSaddle&&r.horseHp>0&&r.hp>0&&!r.retired&&!r.preview&&!r.inside&&!r.sally;

        // Reserve mutual bouts first. An unpaired horse may flank an occupied
        // opponent once. Further riders cover its flank without hitting infantry.
        void PairRiders(){
            foreach(var r in cavalry){
                r.mountedThreats=0;r.paired=r.screen=null;
            }
            if(!ramming&&!(Clearing&&emptyTime>0)){
                foreach(var r in cavalry){
                    if(!Combatant(r)||r.paired!=null)continue;
                    var foe=r.duel;
                    if(foe==null||foe.duel!=r||!legion.EnemyMount(r.faction,foe))continue;
                    r.paired=foe;foe.paired=r;
                    r.mountedThreats=foe.mountedThreats=1;
                }
                for(int pass=0;pass<2;pass++){
                    foreach(var r in cavalry){
                        if(!Combatant(r)||r.paired!=null)continue;
                        Rider best=null,nearest=null;
                        float score=float.PositiveInfinity,near=float.PositiveInfinity;
                        foreach(var foe in cavalry){
                            if(foe==r||!legion.EnemyMount(r.faction,foe))continue;
                            float d=(foe.pos-r.pos).sqrMagnitude;
                            if(d<near){nearest=foe;near=d;}
                            if(foe.mountedThreats>=2||pass==0&&foe.paired!=null)continue;
                            float cost=d-(r.duel==foe?64:0)-(r.commander&&foe.commander?28:0);
                            if(cost>=score)continue;
                            score=cost;best=foe;
                        }
                        if(best!=null){
                            r.paired=best;best.mountedThreats++;
                            if(pass==0){best.paired=r;r.mountedThreats++;}
                        }else if(pass==1)r.screen=nearest;
                    }
                }
            }
            foreach(var r in cavalry){
                if(r.duel!=r.paired){
                    EndExchange(r);
                    r.duel=r.paired;
                }
                if(r.duel==null&&r.screen==null)continue;
                if(r.mark>=0)legion.ReleaseMark(r);
                r.parked=false;
                // Escorts finish their bout before returning to the rear.
                if(!r.commander)r.stay=Max(r.stay,r.age-r.arrival+1.6f);
            }
        }

        // Collisions use the rendered blade. Windup, sweep and recovery share
        // the same clock and clear the single-hit latch only on a new attack.
        static void DuelPose(Rider r,float elapsed,float error,float distance){
            float wind=Ease(elapsed/.16f)*(1-Ease((elapsed-.18f)/.17f));
            float punch=Ease((elapsed-.22f)/.20f)*(1-Ease((elapsed-.62f)/.25f));
            float guard=Ease((elapsed-.73f)/.18f)*(1-Ease((elapsed-1.17f)/.20f));
            float sweep=2*Ease((elapsed-.29f)/.39f)-1;
            int form=r.exchanges%3;
            float arc=form==1?1.5f:form==2?17:-12;
            // The grip is on the right and the standard rig already pitches
            // forward ~23 degrees at extension. Aim at the opposing breastplate.
            float offset=Atan2(.24f*r.MountScale,Max(1,distance))*Rad2Deg;
            float yaw=14-offset+Clamp(error,-26,26)+arc*sweep;
            float height=Atan2((r.MountScale-r.duel.MountScale)*1.9f,Max(1,distance))*Rad2Deg;
            float pitch=-18+Clamp(height,-17,18)+(form==0?4:form==2?-3:0);
            r.thrust=punch-.26f*wind;
            r.guarding=elapsed>=.87f&&elapsed<1.22f;
            r.art=new Vector4(yaw*punch-22*wind-43*guard,
                pitch*punch+6*guard-4*wind,
                (arc*sweep*.64f-12)*punch+21*wind+16*guard,
                (.028f+arc*sweep*.003f)*punch+.11f*guard+.04f*wind);
        }

        void RideDuel(Rider r,float dt){
            var cfg=Settings.Current;
            var enemy=r.duel??r.screen;
            bool cover=r.duel==null;
            var delta=enemy.pos-r.pos;
            float distance=delta.magnitude;
            var line=distance>.001f?delta/distance:Forward(r.yaw);
            var lateral=new Vector2(line.y,-line.x);
            float begin=r.commander?1.01f:.16f;
            float launch=Ease((r.age-begin)/.38f);
            r.rear=r.commander?Sin(PI*Clamp01(r.age/1.14f))*.94f:0;
            float reach=2.73f*r.MountScale;
            float elapsed=r.age-r.strikeAt;
            float error=DeltaAngle(r.yaw,Yaw(line));
            var target=enemy.pos;
            if(cover){
                // Hold one of several positions behind and beside the duel.
                float flank=(r.serial%2==0?1:-1)*(5.9f+r.serial%4);
                target+=new Vector2(flank,-r.dir*(4.2f+r.serial%3));
                target=legion.HorsePosition(target,r.route);
            }
            var waypoint=legion.HorseReturn(r.pos,target);
            bool clear=(waypoint-target).sqrMagnitude<.04f;
            bool passing=r.exchanges>0&&r.exchanges%2==0&&elapsed>=.76f&&elapsed<1.64f;
            bool escaping=r.age<r.escapeUntil;
            float closing=Clamp(Vector2.Dot(r.velocity-enemy.velocity,line),0,6);
            // Let the second rider receive the first thrust, then counter
            // during the other rider's recovery instead of mirroring every pose.
            float incoming=enemy.age-enemy.strikeAt;
            bool receive=!cover&&enemy.duel==r&&r.exchanges==0&&enemy.exchanges==1&&incoming<.62f;
            if(!cover&&!receive&&!escaping&&!passing&&clear&&launch>.4f&&enemy.age>.28f&&
               elapsed>=1.44f+.09f*(r.serial%3)&&Abs(error)<31&&
               distance<=reach+.72f+.22f*closing){
                r.exchanges++;r.strikeAt=r.age;elapsed=0;r.spent=false;
                // Both horses pass on their left, keeping the other rider
                // on the weapon side. Save the heading before crossing.
                r.passAxis=(line-.48f*lateral).normalized;
            }
            Vector2 travel=waypoint-r.pos;
            bool close=!cover&&!passing&&!escaping&&clear&&distance<reach+1.9f;
            Vector2 desired;
            if(escaping)desired=r.escape*3;
            else if(passing)desired=r.passAxis*5.2f;
            else if(close){
                float approach=Clamp((distance-reach)*3.3f,-1.95f,3.9f);
                float step=elapsed<.73f?-.74f:1.14f;
                desired=line*approach+lateral*step;
            }else{
                float speed=cover?Min(4,travel.magnitude*1.1f):Min(cfg.chargeSpeed,3.1f+travel.magnitude*.44f);
                desired=travel.normalized*speed;
            }
            var path=desired.sqrMagnitude>.01f?desired.normalized:line;
            var steer=HorseTraffic(r,desired);
            if(legion.HorseAvoidance(r.pos,path,waypoint,out var avoid))steer+=avoid*(close?.33f:1);
            var wish=desired+Vector2.ClampMagnitude(steer,close?1.7f:3.6f);
            float facing=close||wish.sqrMagnitude<.06f?Yaw(line):Yaw(wish);
            float turn=DeltaAngle(r.yaw,facing);
            r.yaw=MoveTowardsAngle(r.yaw,facing,dt*(close?162:141));
            var forward=Forward(r.yaw);
            var velocity=close?Vector2.ClampMagnitude(wish,3.8f):
                forward*Clamp(Vector2.Dot(wish,forward),0,cfg.chargeSpeed);
            velocity=Vector2.MoveTowards(r.velocity,velocity*launch,dt*21);
            var start=r.pos;
            r.pos=legion.HorsePosition(start+velocity*dt,r.route);
            r.velocity=Vector2.ClampMagnitude((r.pos-start)/dt,cfg.chargeSpeed);
            if(!cover&&!close&&!passing&&!escaping&&launch>.95f&&Abs(turn)<70&&
               Vector2.Dot(r.velocity,path)<.32f){
                r.stalled+=dt;
                if(r.stalled>.63f){
                    var side=lateral*(r.serial%2==0?1:-1);
                    if((legion.HorsePosition(start+side*2,r.route)-start).sqrMagnitude<2)side=-side;
                    r.escape=side;r.escapeUntil=r.age+.98f;r.stalled=0;
                }
            }else r.stalled=0;
            r.run=MoveTowards(r.run,Clamp01(r.velocity.magnitude/3.8f),dt*5.5f);
            if(receive){
                float block=Ease(incoming/.19f)*(1-Ease((incoming-.49f)/.13f));
                r.guarding=block>.72f&&Abs(error)<45;
                r.thrust=0;
                r.art=new Vector4(-42*block,14*block,16*block,.065f*block);
            }else if(!cover&&elapsed<1.4f){
                var aim=enemy.pos-r.pos;
                DuelPose(r,elapsed,DeltaAngle(r.yaw,Yaw(aim)),aim.magnitude);
            }else{
                r.guarding=false;r.thrust=0;
                r.art=Vector4.Lerp(r.art,Vector4.zero,Clamp01(dt*9));
            }
            r.lean=MoveTowards(r.lean,Clamp(-turn*.14f,-9,9)*r.run+4.5f*r.thrust,dt*33f);
        }
    }
}
