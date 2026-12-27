using UnityEngine;
using Settings=Fenghuo.Game.Core.BattleSettings;
using static UnityEngine.Mathf;

namespace Fenghuo.Game.Battle
{
    public sealed partial class LegionFormationSystem
    {
        // Every occupied rack belongs to a living soldier of a particular nation.
        // The work party has no autonomous ranged attack or shield.
        const float WallRise=7.17f;
        static float Lift(in Fighter s)=>s.onWall?WallRise:0;
        float WallLife=>3.12f*Settings.Current.endurance*troopHealthScale;
        void WallPost(ref Fighter s,int i,int row){
            s.role=0;s.queued=s.sortie=false;
            Spawn(i,true);
            s.onWall=true;s.stamina=WallLife;
            // Each allied nation works beneath its own standard. In a
            // three-against-one siege the same country covers both wings.
            int wing=0,teams=0;
            for(int n=0;n<4;n++)if(defending[n]){teams++;if(n<s.nation)wing++;}
            s.pos=new Vector2(WallPostX(teams,wing,row),14.88f);
            s.angle=180;s.stepOrigin=s.pos;
        }
        // Alternate all nine places across both walls in 1v3. The old
        // wing parity would put the first and third country on the same rack.
        static float WallPostX(int teams,int wing,int row){
            if(teams>=3){
                int slot=teams*row+wing;
                return ((slot&1)==0?-1:1)*(7.42f+1.8f*(slot/2));
            }
            return (((teams>1?wing:row)&1)==0?-1:1)*(7.42f+3.12f*row);
        }

        internal bool AtStation(int i)=>stage==2&&i>=0&&i<regularCount&&troops[i].onWall&&troops[i].recover<=0;
        internal int StationCount=>firstWallRow>=0&&stage==2&&wallQuota[0]+wallQuota[1]+wallQuota[2]+wallQuota[3]>0?WallRows*4:0;
        internal bool StationInfo(int ordinal,out int id,out int nation,out Vector3 top,out float health){
            nation=-1;top=default;health=0;
            id=firstWallRow*4+ordinal;
            if(!AtStation(id))return false;
            ref var s=ref troops[id];
            top=World(s.pos,.625f+WallRise+2.07f*Scale(s));
            nation=s.nation;health=Clamp01(s.stamina/WallLife);return true;
        }
        void Watch(int i,ref Fighter s,float dt){
            s.stepOrigin=s.pos;s.target=-1;s.horse=null;s.ready=false;
            s.velocity=default;
            if(settled||!combat)return;
            if(stage!=2){
                // Leave along the rampart, then walk down the covered stairway.
                s.velocity=new Vector2(Sign(s.pos.x)*2.97f,0);
                s.angle=MoveTowardsAngle(s.angle,Sign(s.pos.x)*90,dt*322);
                s.pos+=s.velocity*dt;
                if(Abs(s.pos.x)>17.48f){
                    s.onWall=false;
                    QueueMarch(ref s,false);
                    s.towerSide=s.pos.x<0?-1:1;
                    s.musterAt=Max(s.musterAt,clock+1.78f);
                }
                return;
            }
            float wish=14.04f-.32f*show.CrewMotion(i);
            s.pos.y=MoveTowards(s.pos.y,wish,1.36f*dt);
            s.velocity.y=(s.pos.y-s.stepOrigin.y)/Max(.0001f,dt);
            s.angle=MoveTowardsAngle(s.angle,180,dt*290);
        }
        // All positions are committed at the start of the wind-up. The ordnance
        // cannot jump from one rack to another or track a soldier after release.
        internal int PickStation(int nation,int lane,bool defend,int working,out Vector2 target){
            target=default;
            int chosen=-1;
            float best=float.PositiveInfinity;
            for(int slot=0;slot<StationCount;slot++){
                int i=firstWallRow*4+slot;
                if(!AtStation(i))continue;
                ref var crew=ref troops[i];
                if(defend?crew.nation!=nation:allies[nation,crew.nation])continue;
                float x=crew.pos.x;
                float penalty=lane==2&&x>0||lane==3&&x<0?4:0;
                float distance=11;
                float z=6.42f;
                if(defend){
                    for(int j=0;j<count;j++){
                        ref var foe=ref troops[j];
                        if(foe.recover>0||defending[foe.nation]||foe.sortie)continue;
                        var forecast=foe.pos+Vector2.ClampMagnitude(foe.velocity*.33f,1.06f);
                        if(forecast.y< -2.85f||forecast.y>10.83f)continue;
                        float diff=Abs(forecast.x-x)*1.57f+Abs(forecast.y-6.9f)*.43f;
                        if(diff>=distance)continue;
                        distance=diff;z=forecast.y;
                    }
                }else distance=(i==working?-100:0)+crew.stamina;
                float cost=distance+penalty+Abs(x)*.008f;
                if(cost>=best)continue;
                best=cost;chosen=i;target=new Vector2(x,Clamp(z,2.8f,9.6f));
            }
            return chosen;
        }

        // One paid order assigns a finite number of releases to real archers.
        // A delayed shot still needs draw time, a clear lane and the same target.
        internal bool HasBowCompany(int nation){
            for(int i=0;i<count;i++){
                ref var s=ref troops[i];
                if(s.nation==nation&&s.role==2&&!s.onWall&&Occupied(in s))return true;
            }
            return false;
        }
        int counterSerial;
        internal int OrderCounterfire(int nation,int station,bool volley){
            if(!AtStation(station)||defending[nation])return 0;
            int remaining=volley?5:3;
            int n=0,serial=++counterSerial;
            for(int pass=0;pass<5&&remaining>0;pass++){
                for(int j=0;j<count&&remaining>0;j++){
                    ref var s=ref troops[j];
                    if(s.recover>0||s.role!=2||s.nation!=nation||s.onWall||s.sortie)continue;
                    if((s.pos-troops[station].pos).sqrMagnitude>33*33)continue;
                    if(pass==0){
                        if(s.counterShots>0||s.swing.active&&!s.swing.spent)continue;
                        s.counterPost=station+1;s.counterFire=volley;s.counterBatch=serial;s.counterShots=0;
                        s.counterAt=clock+n*.184f;
                        s.counterEnd=clock+10.4f;
                        s.target=-1;s.horse=null;
                        s.wind=Max(0,s.counterAt-clock);
                        n++;
                    }else if(s.counterBatch!=serial)continue;
                    s.counterShots++;remaining--;
                }
            }
            return n;
        }
        bool Countering(ref Fighter s){
            if(s.counterShots<=0)return false;
            int mark=s.counterPost-1;
            if(clock>=s.counterEnd||!AtStation(mark)||allies[s.nation,troops[mark].nation]){
                s.counterPost=s.counterShots=0;s.target=-1;s.swing=default;
                return false;
            }
            if(clock<s.counterAt)return false;
            s.target=mark;s.horse=null;
            return true;
        }
        internal bool WallContact(int nation,Vector3 from,Vector3 to,bool timber){
            Vector3 half=Vector3.right*(timber?1.49f:.37f);
            Vector3 depth=Vector3.forward*.22f;
            float damage=(timber?1.04f:1.28f)*Settings.Current.wallPower;
            return Strike(nation,from-half,from+half,to-half-depth,to+half-depth,Vector2.down,damage,3,false);
        }
        internal Vector2 EvadeWall(Vector2 pos){
            if(stage!=2||!show.WallAlert)return default;
            var zone=show.ImpactZone;
            float dx=pos.x-zone.x;
            bool timber=show.RollingWood;
            if(Abs(dx)>(timber?2.23f:1.58f)||Abs(pos.y-zone.y)>(timber?3.24f:1.86f))return default;
            float side=Abs(pos.x)>13.1f?-Sign(pos.x):dx>=0?1:-1;
            return Vector2.right*(side*(timber?1.94f:1.47f));
        }
    }
}
