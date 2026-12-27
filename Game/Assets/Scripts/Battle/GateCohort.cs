using UnityEngine;
using static UnityEngine.Mathf;

namespace Fenghuo.Game.Battle
{
    public sealed partial class LegionFormationSystem
    {
        // The eight hands on the crossbar become eight normal, damageable soldiers.
        // Positive numbers are gate guards, negative numbers are the attacking file.
        // These are army slots, not a second set of men animated on top of them.
        bool StartBreach(int index,ref Fighter s){
            if(!show.Breaching||stage!=3||s.onWall)return false;
            int slot=index/4;
            if(firstWallRow>=0 && slot>=firstWallRow){
                if(slot<firstWallRow+WallRows)return false;
                slot-=WallRows;
            }
            if(slot>=GateCrew(s.nation))return false;
            if(s.nation!=show.GateGuard)return false;
            s.gateMember=slot+1;
            s.stamina=0; // Fresh interior guard, never an exterior casualty.
            s.sortie=false;s.role=0;s.queued=true;s.behindDoor=false;
            s.recover=s.musterAt=float.PositiveInfinity;
            s.horse=null;s.target=-1;s.ready=false;s.swing=default;
            return true;
        }

        internal bool GuardStillBracing(int slot){
            int nation=show.GateGuard;
            if((uint)nation>=4||(uint)slot>=8)return false;
            int i=GateIndex(slot,nation);
            if(i>=regularCount)return false;
            ref readonly var s=ref troops[i];
            return !s.absent&&s.nation==nation&&s.gateMember==slot+1&&s.queued&&s.recover>0;
        }
        internal float BraceX(int slot,int nation)=>(slot-(GateCrew(nation)-1)*.5f)*.912f;
        internal float GuardSize(int slot,int nation){
            int index=GateIndex(slot,nation);
            return index<regularCount?Scale(troops[index]):Core.BattleSettings.Current.soldierScale;
        }

        void ReleaseBreach(int index,ref Fighter s){
            int slot=Abs(s.gateMember)-1;
            if(show.Crossing<1.06f+.072f*(slot%3))return;
            Spawn(index,true);
            s.queued=false;s.arrivedAt=clock;
            float x=BraceX(slot,s.nation);
            s.pos=new Vector2(x,14.31f+.085f*(slot%2));
            s.angle=180+Sign(x)*4f;
            s.velocity=new Vector2(Sign(x)*.14f,.92f);
            s.stepOrigin=s.pos;
        }
        static bool HoldRear(int member)=>member==3||member==5||member==6;
        bool Retreating(in Fighter s)=>s.gateMember>0&&clock-s.arrivedAt<(HoldRear(s.gateMember)?1.62f:4.8f);
        void GateRoute(ref Fighter s,ref Vector2 look,ref Vector2 walk){
            int slot=Abs(s.gateMember)-1;
            float age=clock-s.arrivedAt;
            if(s.gateMember>0){
                bool rear=HoldRear(s.gateMember);
                if(!Retreating(in s)&&s.pos.y>=19.1f)return;
                float side=Sign(BraceX(slot,s.nation));
                var exit=new Vector2(BraceX(slot,s.nation),19.95f);
                if(s.pos.y>18.62f)exit=new Vector2(side*(4.7f+slot*.98f),28.7f+slot%3);
                look=exit-s.pos;
                float pace=rear?1.74f:3.72f;
                walk=look.normalized*pace*Lerp(.33f,1,Clamp01(age/.28f));
            }
        }
    }
}
