using UnityEngine;
using static UnityEngine.Mathf;
using Rider=Fenghuo.Game.Presentation.SiegeDirector.Rider;

namespace Fenghuo.Game.Battle
{
    public sealed partial class LegionFormationSystem
    {
        // A place to ride towards is not a reservation to hit. Share the
        // ordinary two fighting slots only after closing the distance.
        bool FieldEnemy(Rider r,int j)=>j>=0&&j<count&&Standing(in troops[j])&&!allies[r.faction,troops[j].nation];

        internal bool RiderSight(Rider r,Vector2 enemy)=>stage<3||paths.Clear(r.pos,enemy);

        internal bool MountedContact(Rider r,float reach,bool acquire,out Vector2 enemy){
            bool found=acquire?MountedTarget(r.faction,r.pos,reach,out enemy,r):MountedMark(r,out enemy);
            if(!found)return false;
            if(FieldEnemy(r,r.mark)&&RiderSight(r,enemy))return true;
            ReleaseMark(r);
            return false;
        }

        // Scan once per decision, not once per frame. A bowman walking back
        // past the local contact radius can still be chased around scenery.
        void LookAhead(Rider r){
            int last=r.pursuit;
            r.pursuit=-1;r.rival=null;
            float best=float.PositiveInfinity;
            for(int i=0;i<count;i++){
                if(!FieldEnemy(r,i))continue;
                ref var s=ref troops[i];
                float distance=(s.pos-r.pos).sqrMagnitude;
                float cost=distance+(meleeLoad[i]>=2?16000:meleeLoad[i]*42)
                    -(last==i?32:0)-(s.horse==r?96:0);
                if(cost>=best)continue;
                best=cost;r.pursuit=i;
            }
            foreach(var peer in show.Riders){
                if(!RiderValid(r.faction,peer)||r.InSaddle&&!peer.OnFoot)continue;
                float cost=(peer.pos-r.pos).sqrMagnitude;
                if(cost>=best)continue;
                best=cost;r.pursuit=-1;r.rival=peer;
            }
        }

        internal bool Pursue(Rider r,out Vector2 destination){
            destination=r.goal;
            if(r.age>=r.scoutAt){
                LookAhead(r);
                r.scoutAt=r.age+.31f+.12f*Hash(r.serial);
            }
            if(RiderValid(r.faction,r.rival)){
                destination=r.rival.pos;
                return true;
            }
            if(!FieldEnemy(r,r.pursuit))return false;
            destination=troops[r.pursuit].pos;
            if(meleeLoad[r.pursuit]<2)return true;
            // Do not crowd a full bout. Hold a shoulder until a real place
            // opens. Keep distant reserves on the objective instead of sending
            // the whole formation after a single occupied opponent.
            if((r.pos-destination).sqrMagnitude>144)return false;
            r.covering=true;
            float side=r.pos.x>destination.x?1:-1;
            destination+=new Vector2(side*(4.6f+Hash(r.serial)*2),-r.dir*3.1f);
            destination=HorsePosition(destination,r.route);
            return true;
        }

        internal Vector2 MountedPost(Rider r){
            if(escort&&(cartMask&(1<<r.faction))!=0)
                return carts[r.faction]+new Vector2((r.serial%2==0?1:-1)*2.32f,2.23f);
            if(!siege||show.Marching||show.Breaching)return r.goal;
            // Follow the open camp assignment (including its depth). A stale
            // lane must never pull a rider back to a captured camp.
            if(stage==3&&openCamps!=0){
                int lane=CampAt(r.goal,3);
                if(lane>=0&&(openCamps&(1<<lane))!=0)return r.goal;
                int n=r.faction;
                lane=PriorityCamp(openCamps,n,weights[n,0],weights[n,1],weights[n,2]);
                return CampStation(3,lane,defending[n],false,Hash(r.serial+7),Hash(r.serial+17));
            }
            if(stage!=4)return r.goal;
            // Form a stable guard below the royal standard, inside the same
            // physical capture zone used by ReadFieldPresence.
            float across=Clamp(r.goal.x,-10,10)+(r.serial%2==0?-1:1)*(1.4f+Hash(r.serial));
            return new Vector2(across,90.4f+Hash(r.serial+19)*1.85f);
        }
    }
}

