using System;
using System.Collections.Generic;
using UnityEngine;
using Rider=Fenghuo.Game.Presentation.SiegeDirector.Rider;
using static UnityEngine.Mathf;

namespace Fenghuo.Game.Battle
{
    public sealed partial class LegionFormationSystem
    {
        // The presentation owns the order, wind-up and single impact cue. This
        // resolver spends no stock. Ordinary troops come first, then a single enemy officer.
        const float LongestArc=7.6f, WidestArc=93;
        int sweepFrame=-1,sweepKills;
        readonly HashSet<Rider> struckThisFrame=new();
        struct ArcHit {
            internal int index;
            internal Vector2 direction;
            internal Vector3 point;
            internal float distance;
        }
        bool CanSweep(Rider r)=>combat&&!paused&&!settled&&show&&!show.LinkStalled&&
            ReachableRider(r)&&r.commander&&InBattle(r.faction)&&show.Riders.Contains(r);
        static bool FinitePoint(Vector3 v)=>float.IsFinite(v.x)&&float.IsFinite(v.y)&&float.IsFinite(v.z);
        static bool ArcLimits(float reach,float heading,float halfAngle,out Vector2 forward,out float minCos){
            forward=default;minCos=1;
            if(!float.IsFinite(reach)||reach<=0||!float.IsFinite(heading)||
                !float.IsFinite(halfAngle)||halfAngle<=0)return false;
            forward=Dir(heading*Deg2Rad);
            minCos=Cos(Min(halfAngle,WidestArc)*Deg2Rad);
            return true;
        }
        static bool InArc(Vector2 delta,Vector2 forward,float minCos,float reach){
            float d2=delta.sqrMagnitude;
            return d2>.0001f&&d2<=reach*reach&&Vector2.Dot(delta,forward)+.00001f>=minCos*Sqrt(d2);
        }
        bool ArcCandidate(Rider r,in Fighter s,Vector2 forward,float minCos,float reach){
            if(!Standing(in s)||(uint)s.role>2||!InBattle(s.nation)||allies[r.faction,s.nation]||
                !InArc(s.pos-r.pos,forward,minCos,reach))return false;
            // The palace stair and sally passages aren't part of the fighting
            // floor. Inside the city this also tests gate jambs and all tents.
            return ArcLane(r.pos,s.pos);
        }
        bool ArcLane(Vector2 a,Vector2 b){
            if(stage<3)return Max(a.y,b.y)<=10.92f;
            if(stage==4&&Max(a.y,b.y)>95.32f)return false;
            return paths.Clear(a,b);
        }
        bool CanChallenge(Rider r,Rider target,Vector2 forward,float minCos,float reach){
            return target!=null&&target!=r&&target.commander&&RiderValid(r.faction,target)&&
                InArc(target.pos-r.pos,forward,minCos,reach)&&ArcLane(r.pos,target.pos);
        }

        internal int MarshalTargets(Rider r,float reach,float heading,float halfAngle,out Rider opponent){
            opponent=null;
            if(!CanSweep(r)||!ArcLimits(reach,heading,halfAngle,out var forward,out float minCos))return 0;
            int total=0;
            reach=Min(reach,LongestArc);
            for(int i=0;i<count;i++)
                if(ArcCandidate(r,in troops[i],forward,minCos,reach))total++;
            if(total!=0)return total;
            float nearest=float.PositiveInfinity;
            foreach(var target in show.Riders){
                if(!CanChallenge(r,target,forward,minCos,reach))continue;
                float d=(target.pos-r.pos).sqrMagnitude;
                if(d<nearest){nearest=d;opponent=target;}
            }
            return opponent==null?0:1;
        }

        // Reuse the same body capsules and saddle pose as physical weapons. The
        // skill's glowing edge reaches a little above the blade, never the mount.
        static MountSweep OfficerContact(Vector2 origin,float reach,float low,float high,Vector2 target,
            float yaw,float scale,bool mounted,Rider actor){
            var feet=World(target,.63f);
            var aim=feet+Vector3.up*((mounted?2.14f:1.11f)*scale);
            var model=actor?.saddleBody;
            if(mounted&&model&&model.pelvis&&model.head&&model.gameObject.activeInHierarchy)
                aim=(model.pelvis.position+model.head.position)*.5f;
            // A rising edge follows the seated torso. A floor-level cast
            // still misses, including when the target is only pony-height.
            float y=Clamp(aim.y,low,high+(mounted?.70f*scale:.32f));
            var dir=(Ground(aim)-origin).normalized;
            var a=World(origin,y);var b=World(origin+dir*reach,y);
            var hit=new MountSweep(a,b,a,b,true);
            TestRiderBody(ref hit,feet,yaw,scale,mounted,actor,personOnly:true);
            return hit;
        }
        float Challenge(Rider r,Vector2 forward,float minCos,float reach,float low,float high,Vector3 edge,out Vector3 point){
            point=default;
            Rider victim=null;
            MountSweep contact=default;
            float nearest=float.PositiveInfinity;
            foreach(var enemy in show.Riders){
                if(!CanChallenge(r,enemy,forward,minCos,reach)||enemy.immune>clock)continue;
                float distance=(enemy.pos-r.pos).sqrMagnitude;
                if(distance>=nearest)continue;
                var hit=OfficerContact(r.pos,reach,low,high,enemy.pos,enemy.yaw,enemy.MountScale,enemy.InSaddle,enemy);
                if(hit.part!=MountPart.Person)continue;
                nearest=distance;contact=hit;victim=enemy;
            }
            if(victim==null)return 0;
            float before=victim.hp;
            if(!DamageRider(r.faction,victim,in contact,3.5f,2,edge,World((victim.pos-r.pos).normalized,0),r.Searing))return 0;
            point=contact.point;
            Debug.Log($"[OfficerContact] serial={r.serial} victim={victim.serial} faction={victim.faction} riding={victim.InSaddle} before={before:R} after={victim.hp:R} y={point.y:R}");
            show.ArcImpact(point,r.faction);
            return Max(0,before-victim.hp);
        }

        // The luminous edge descends up to 0.63 m below the moving point.
        // A level mounted thrust at 2.7 m can clip a helmet. A skyward
        // flourish or a blade under the floor cannot hit the ground line.
        static bool ArcContact(Vector2 origin,Vector2 direction,float reach,float low,float high,
            Vector2 position,float scale,out Vector3 contact){
            var feet=World(position,.625f);
            float y=Clamp(feet.y+scale,low,high);
            float radius=.302f*scale+.067f;
            return CombatMotion.DistanceSquared(World(origin,y),World(origin+direction*reach,y),
                feet+Vector3.up*(.44f*scale),feet+Vector3.up*(1.43f*scale),out contact)<=radius*radius;
        }

        internal int MarshalSweep(Rider r,Vector3 from,Vector3 tip,float reach,float halfAngle,int maxKills,
            float heading,bool duel,out float loss,out Vector3 contactPoint){
            loss=0;contactPoint=default;
            if(!CanSweep(r)||maxKills<=0||!FinitePoint(from)||!FinitePoint(tip)||
               (tip-from).sqrMagnitude<.0001f||Max(from.y,tip.y)<.75f||
               (Ground(from)-r.pos).sqrMagnitude>64||(Ground(tip)-r.pos).sqrMagnitude>64||
               !ArcLimits(reach,heading,halfAngle,out var forward,out float minCos))return 0;
            int frame=Time.frameCount;
            if(sweepFrame!=frame){sweepFrame=frame;struckThisFrame.Clear();}
            if(!struckThisFrame.Add(r))return 0;
            r.spent=true;
            reach=Min(reach,LongestArc);
            int used=0,limit=Min(5,maxKills);
            float low=Min(from.y,tip.y)-.63f,high=Max(from.y,tip.y);
            Span<ArcHit> order=stackalloc ArcHit[5];
            for(int i=0;i<count;i++){
                ref readonly var s=ref troops[i];
                if(!ArcCandidate(r,in s,forward,minCos,reach))continue;
                Vector2 delta=s.pos-r.pos;
                float distance=delta.sqrMagnitude;
                if(used==limit&&distance>=order[limit-1].distance)continue;
                Vector2 direction=delta.normalized;
                if(!ArcContact(r.pos,direction,reach,low,high,s.pos,Scale(s),out var point))continue;
                int at=Min(used,limit-1);
                while(at>0&&order[at-1].distance>distance){order[at]=order[at-1];at--;}
                order[at]=new ArcHit{index=i,distance=distance,point=point,direction=direction};
                if(used<limit)used++;
            }
            for(int i=0;i<used;i++){
                ref readonly var hit=ref order[i];
                ApplyContact(hit.index,r.faction,hit.direction,troops[hit.index].stamina,2,1,r.Searing,
                    hit.point,tip-from,true,false,false,marshal:true);
                show.ArcImpact(hit.point,r.faction);
            }
            if(used==0&&duel){
                loss=Challenge(r,forward,minCos,reach,low,high,tip-from,out contactPoint);
                if(loss>0)used=1;
            }
            if(used>0)fieldedFrame=-1;
            return used;
        }

#if UNITY_EDITOR
        static void VerifyMarshalContact(){
            var lead=new Rider{commander=true};var escort=new Rider();
            if(ContactLimit(lead)!=3||ContactLimit(escort)!=2)
                throw new Exception("Incorrect number of melee slots");
            foreach(var shape in new[]{(7.6f,0f,16f),(5.35f,0f,93f),(6.3f,180f,41f)}){
                var (reach,heading,angle)=shape;
                if(!ArcLimits(reach,heading,angle,out var axis,out float cos)||
                   !InArc(axis*(reach-.01f),axis,cos,reach)||
                   !InArc(Dir((heading-angle+.01f)*Deg2Rad)*3,axis,cos,reach)||
                   InArc(Dir((heading+angle+.5f)*Deg2Rad)*3,axis,cos,reach)||
                   InArc(axis*(reach+.01f),axis,cos,reach)||InArc(-axis*2,axis,cos,reach))
                    throw new Exception("Invalid marshal weapon sector");
                foreach(float y in new[]{.98f,1.54f,2.7f,4.1f})
                    if(ArcContact(default,axis,reach,y-.63f,y,axis*3,.83f,out _)!= (y<3))
                        throw new Exception("The glowing blade must intersect the infantry capsule");
            }
            if(ArcLimits(3,float.NaN,16,out _,out _)||ArcLimits(0,0,16,out _,out _))
                throw new Exception("Invalid marshal direction accepted");
            foreach(bool riding in new[]{false,true}){
                var pos=Vector2.up*2.9f;
                foreach(float k in new[]{.61f,.83f,.87f,.91f,1f,1.17f}){
                    float mid=.63f+(riding?2.14f:1.11f)*k;
                    if(OfficerContact(default,4,mid-.5f,mid,pos,0,k,riding,null).part!=MountPart.Person||
                       OfficerContact(default,4,4.5f,5,pos,0,k,riding,null).part!=MountPart.None||
                       OfficerContact(default,1.2f,mid-.5f,mid,pos,0,k,riding,null).part!=MountPart.None||
                       riding&&OfficerContact(default,4,.9f,1.13f,pos,0,k,true,null).part!=MountPart.None||
                       riding&&OfficerContact(default,4,mid-.98f*k,mid-.69f*k,pos,0,k,true,null).part!=MountPart.Person)
                        throw new Exception("Officer skill must respect human contact, reach and mount immunity");
                }
            }
            Debug.Log("[MarshalArc] PASS three sectors, height limits, melee slots, foot & saddle targets without horse damage");
        }
#endif
    }
}
