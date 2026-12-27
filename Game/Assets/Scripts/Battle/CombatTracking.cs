using Settings = Fenghuo.Game.Core.BattleSettings;
using UnityEngine;
using static UnityEngine.Mathf;

namespace Fenghuo.Game.Battle
{
    public sealed partial class LegionFormationSystem
    {
        Vector2 watchAxis;
        float blockedFor,idleFor;

        bool TrackedOpponent(ref Fighter unit,out Vector2 opponent){
            if(RiderValid(unit.nation,unit.horse)){
                opponent=unit.horse.pos;
                return true;
            }
            if(unit.target>=0&&unit.target<count&&troops[unit.target].recover<=0){
                opponent=troops[unit.target].pos;
                return true;
            }
            opponent=default;
            return false;
        }
        float SightScore(int i,Vector2 axis){
            float score=0;
            Vector2 origin=troops[i].pos;
            for(int j=0;j<count;j++){
                if(i==j||troops[j].recover>0)continue;
                Vector2 d=troops[j].pos-origin;
                float along=Vector2.Dot(d,axis);
                if(along<0||along>2.6f)continue;
                float sideways=Abs(d.x*axis.y-d.y*axis.x);
                score-=Max(0,1.15f-sideways)*(3.1f-along);
            }
            // Strongly penalize sightlines blocked by nearby warhorses, capes or banners
            if(show!=null){
                foreach(var r in show.Riders){
                    if(!OnStrength(r))continue;
                    Vector2 d=r.pos-origin;
                    float along=Vector2.Dot(d,axis);
                    if(along<-.4f||along>4.8f)continue;
                    float sideways=Abs(d.x*axis.y-d.y*axis.x);
                    if(sideways<1.85f)score-=(1.9f-sideways)*6.5f;
                }
            }
            // Penalize camera positions that push into walls, gate towers, fire bowls or canyon trees
            Vector2 cam2D=origin+axis*3.8f;
            if(stage<3){
                if(cam2D.y>9.8f)score-=24f;
                if(Abs(cam2D.x)>17.8f)score-=18f;
            }else{
                if(cam2D.y<21.2f||cam2D.y>53.1f)score-=24f;
                if(Abs(cam2D.x)>24.4f)score-=18f;
                foreach(var fire in FieldNavigation.Fires){
                    float df=(cam2D-fire).magnitude;
                    if(df<3.1f)score-=(3.2f-df)*9f;
                }
            }
            return score;
        }
        // Follow real participants at the exposed edge of the line. Keep the same
        // fighter between strikes unless the sightline becomes heavily occluded.
        public bool Track(bool bow,ref int actor,out Vector3 focus,out Vector3 offset){
            focus=offset=default;
            bool prior=actor>=0&&actor<count&&(troops[actor].role==2)==bow;
            // Give a passing horse time to leave the frame. ResolveClearEye can
            // lift the camera during a short obstruction without switching fighters.
            blockedFor=prior&&SightScore(actor,watchAxis)<-9.5f?blockedFor+Time.deltaTime:0;
            float down=prior?troops[actor].recover:0;
            bool lost=down>0&&(float.IsInfinity(down)||down<Settings.Current.downTime-.79f);
            idleFor=prior&&combat&&down<=0&&!TrackedOpponent(ref troops[actor],out _)?idleFor+Time.deltaTime:0;
            if(!prior||blockedFor>.20f||lost||idleFor>.8f){
                float best=float.NegativeInfinity;
                int previous=actor;
                var oldAxis=watchAxis;
                blockedFor=idleFor=0;
                actor=-1;
                for(int i=0;i<count;i++){
                    ref Fighter s=ref troops[i];
                    if((s.role==2)!=bow||s.recover>0)continue;
                    bool fighting=TrackedOpponent(ref s,out var enemy);
                    Vector2 delta=fighting?enemy-s.pos:Vector2.zero;
                    float range=delta.magnitude;
                    var dir=range>.01f?delta/range:Dir(s.angle*Deg2Rad);
                    var perpendicular=new Vector2(dir.y,-dir.x);
                    float continuity=0;
                    if(prior){
                        ref var old=ref troops[previous];
                        continuity-=Min(10,(old.pos-s.pos).magnitude*1.35f);
                        if(old.nation==s.nation)continuity+=1;
                    }
                    for(int k=-1;k<=1;k+=2){
                        var axis=(perpendicular*k+dir*.20f).normalized;
                        float score=SightScore(i,axis)*2+(s.swing.active?1:0)+(s.ready?2:0);
                        score+=continuity;
                        if(prior)score+=Vector2.Dot(oldAxis,axis)*2;
                        // Keep a living subject in frame between enemy acquisitions.
                        if(!fighting)score-=32;
                        else if(bow&&range<2.6f)score-=7;
                        if(Abs(s.pos.x)>21&&stage>=3)score-=10;
                        if(!bow)score-=range;
                        if(stage<3&&Abs(s.pos.x)>BridgeLimit-1.1f)score-=3;
                        if(bow&&k==1)score+=1.67f;
                        if(score>best){best=score;actor=i;watchAxis=axis;}
                    }
                }
            }
            if(actor<0)return false;
            ref var unit=ref troops[actor];

            focus=World(unit.pos,1.58f);
            if(TrackedOpponent(ref unit,out var target)){
                var delta=target-unit.pos;
                focus+=World(Vector2.ClampMagnitude(delta*.42f,bow?.40f:.68f),0);
            }
            if(bow){
                Vector2 right=Dir(unit.angle*Deg2Rad+PI*.5f);
                if(Vector2.Dot(watchAxis,right)<0)right=-right;
                watchAxis=Vector2.Lerp(watchAxis,right,Min(.12f,Time.deltaTime*2.1f)).normalized;
            }
            offset=World(watchAxis*(bow?3.15f:4.15f),bow?2.28f:3.42f);
            return true;
        }
    }
}
