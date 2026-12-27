using System;
using Fenghuo.Game.Network;
using static UnityEngine.Mathf;

namespace Fenghuo.Game.Battle
{
    public sealed partial class LegionFormationSystem
    {
        // Reserve only the two countries selected for this match. Their wire slots and
        // faction colours remain fixed even if the attacker is after the defender.
        int belligerents=15;
        float defenderWeight=1f;
        bool mustering,duelSiege;
        // Start outside the ferry objective. Defenders march out from the
        // city, attackers approach from their own southern barracks.
        bool SouthernFile(int n)=>duelSiege&&stage==1&&!drill&&!defending[n];
        static float SouthPost(int i,int role)=>FerryLine-(role==2?25:18+5.35f*Hash(i*29));
        bool InBattle(int n)=>(uint)n<4&&(belligerents&(1<<n))!=0;
        static int PlayingMask(UnityBattleSnapshot s){
            if(!s.Duel)return 15;
            int mask=0;
            for(int pos=0;pos<s.ActiveSides;pos++){
                int index=s.NationAt(pos);
                if(!s.Playing(index))continue;
                int n=Id(s.nations[index].id);
                if(n>=0)mask|=1<<n;
            }
            return mask;
        }

        // Older snapshots omit the field. Do not derive the bonus from morale, team
        // colour, number of gifts or any local clock. Scoring modes stay at 1:1.
        static float GuardRatio(bool campaign,float configured)=>!campaign?1f:
            !float.IsFinite(configured)||configured<=0?1.25f:Clamp(configured,1,2);

        static int OrdinaryPlaces(int members,int perViewer,float weight,int extras=0){
            // Round once for the whole country, not once per spectator. Clamp before
            // multiplying: a large audience must never wrap the integer count.
            int basic=Clamp(members,0,Capacity)*Clamp(perViewer,1,8)+Clamp(extras,0,Capacity);
            return FloorToInt(basic*weight+.5f);
        }

        // Weighted fair queues, with one slot guaranteed per non-empty file first.
        // Award the next seat to the smallest (seats + 1/2) / weight. If a small
        // country reaches its entitlement, the others share the remaining room.
        // Unit identities stay n+4*rank, so the same snapshot cannot reissue lives.
        static int Apportion(Span<int> seats,ReadOnlySpan<int> goal,ReadOnlySpan<bool> guard,
            float ratio,int room,int maxRows){
            seats.Clear();
            int height=0,attackRows=maxRows;
            // At very high Inspector limits the fixed four-column formation
            // runs out of rows before the overall budget. Do not then fill
            // attackers to parity against a saturated defending column.
            if(ratio>1&&maxRows>0)
                for(int n=0;n<4;n++)if(guard[n]&&goal[n]>=maxRows){
                    attackRows=Max(1,FloorToInt(maxRows/ratio+.5f));break;
                }
            for(int n=0;n<4&&room>0;n++){
                if(goal[n]<=0||maxRows<1)continue;
                seats[n]=1;room--;height=1;
            }
            while(room-->0){
                int winner=-1;
                float price=0;
                for(int n=0;n<4;n++){
                    if(seats[n]>=goal[n]||seats[n]>=(guard[n]?maxRows:attackRows))continue;
                    float score=(seats[n]+.5f)/(guard[n]?ratio:1);
                    if(winner>=0&&score>=price)continue;
                    winner=n;price=score;
                }
                if(winner<0)break;
                height=Max(height,++seats[winner]);
            }
            return height;
        }

        int OrdinaryRows(UnityBattleSnapshot snapshot,int drillBase,int available,int maxRows){
            Span<int> wanted=stackalloc int[4];
            wanted.Clear();
            for(int n=0;n<4;n++){
                if(!InBattle(n))continue;
                // Use both selected countries for the opening exercise, even when
                // neither is in wire slots 0 and 1. Preserve the original four-way split.
                int rank=snapshot.Duel?(defending[n]?1:0):n;
                int sides=snapshot.ActiveSides;
                int extras=drill?(Clamp(drillBase,0,Capacity)+sides-1-rank)/sides:0;
                wanted[n]=OrdinaryPlaces(enlisted[n],Core.BattleSettings.Current.perViewer,
                    defending[n]?defenderWeight:1,extras);
            }
            return Apportion(fieldQuota,wanted,defending,defenderWeight,available,maxRows);
        }

#if UNITY_EDITOR
        public static void VerifyDuelMuster(){
            VerifyMarshalContact();
            if(DrillPlaces(19,35,4,40,100)!=16||DrillPlaces(19,5,4,40,100)!=1||
               DrillPlaces(19,0,4,40,100)!=0||DrillPlaces(19,int.MaxValue,4,0,100)!=0||
               DrillPlaces(19,35,4,8,100)!=8||DrillPlaces(19,35,4,40,21)!=2)
                throw new Exception("Exercise relief exceeded an enrolment or seat limit");
            var names=new[]{"Qi","Chu","Yan","Zhao"};
            var snap=new UnityBattleSnapshot{mode="DuelSiege",nations=new UnityNationState[4]};
            var goal=new int[4];var seats=new int[4];var guards=new bool[4];
            for(int attack=0;attack<4;attack++)for(int defend=0;defend<4;defend++){
                if(attack==defend)continue;
                for(int n=0;n<4;n++){
                    snap.nations[n]=new UnityNationState{id=names[n],side=n==attack?"Attacker":n==defend?"Defender":"Neutral",activePlayers=1};
                    guards[n]=n==defend;
                }
                int mask=PlayingMask(snap);
                if(mask!=((1<<attack)|(1<<defend))||!snap.Campaign)
                    throw new Exception("Duel front must select one attacker and one defender");
                foreach(int viewers in new[]{0,1,2,31,2000,int.MaxValue}){
                    for(int n=0;n<4;n++)goal[n]=(mask&(1<<n))==0?0:OrdinaryPlaces(viewers,4,guards[n]?1.25f:1);
                    foreach(int cap in new[]{88,94,144}){
                        int rows=Apportion(seats,goal,guards,1.25f,cap,241);
                        int a=seats[attack],d=seats[defend];
                        if(a+d!=Min(cap,goal[attack]+goal[defend])||Abs(a*1.25f-d)>1.125f||
                            rows!=Max(a,d)||viewers==1&&(a!=4||d!=5)||viewers>=31&&cap==88&&(a!=39||d!=49))
                            throw new Exception("Duel proportion lost under cap "+cap);
                        for(int n=0;n<4;n++)if((mask&(1<<n))==0&&seats[n]!=0)
                            throw new Exception("Neutral country received seats");
                    }
                }
                foreach(float ratio in new[]{1,1.25f,1.5f,2}){
                    goal[attack]=goal[defend]=1000;
                    Apportion(seats,goal,guards,ratio,976,241);
                    if(seats[defend]!=241||Abs(seats[attack]*ratio-seats[defend])>1)
                        throw new Exception("Country row cap cancelled the defending bonus");
                }
                goal[attack]=4;goal[defend]=100;
                Apportion(seats,goal,guards,1.25f,88,241);
                if(seats[attack]!=4||seats[defend]!=84)throw new Exception("Small contingent was crowded out");
                goal[attack]=100;goal[defend]=0;
                Apportion(seats,goal,guards,1.25f,88,241);
                if(seats[attack]!=88||seats[defend]!=0)throw new Exception("Empty country received troops");
            }
            if(GuardRatio(false,2)!=1||GuardRatio(true,0)!=1.25f||GuardRatio(true,float.NaN)!=1.25f||
                GuardRatio(true,.8f)!=1||GuardRatio(true,4)!=2||OrdinaryPlaces(3,2,1.25f)!=8)
                throw new Exception("Invalid guard weight or team rounding");
            var full=new[]{220,220,220,220};
            foreach(var mode in new[]{"DualAlliance","ThreeSiegeOne","OneSiegeThree","FourSeals","DiplomacyWar"}){
                snap.mode=mode;
                if(PlayingMask(snap)!=15)throw new Exception("Legacy mode lost a participant");
                int attacking=mode switch {"OneSiegeThree"=>1,"DualAlliance"=>2,"ThreeSiegeOne"=>3,_=>4};
                if(snap.Campaign!=(attacking<4))throw new Exception("Campaign dispatch mismatch: "+mode);
                for(int n=0;n<4;n++)guards[n]=n>=attacking;
                Apportion(seats,full,guards,GuardRatio(snap.Campaign,1.25f),88,241);
                if(!snap.Campaign&&Array.Exists(seats,x=>x!=22)||snap.Campaign&&seats[3]<=seats[0])
                    throw new Exception("Guard weighting leaked or did not apply: "+mode);
            }
            for(int a=0;a<9;a++)for(int b=0;b<a;b++)
                if(Abs(WallPostX(3,a%3,a/3)-WallPostX(3,b%3,b/3))<1.7f)
                    throw new Exception("Allied wall stations overlap");
            UnityEngine.Debug.Log("[DuelMuster] PASS 12 pairs, 4:5 and 39:49, capped, empty, six modes, nine stations");
        }
#endif
    }
}
