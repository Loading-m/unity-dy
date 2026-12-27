using UnityEngine;
using Fenghuo.Game.Network;
using Settings=Fenghuo.Game.Core.BattleSettings;
using static UnityEngine.Mathf;

namespace Fenghuo.Game.Battle
{
    public sealed partial class LegionFormationSystem
    {
        // Keep a stable row index per faction. Empty seats are inert, never a
        // soldier, a target, a casualty, a queued replacement, or a gate guard.
        readonly int[] enlisted=new int[4],fieldQuota=new int[4],wallQuota=new int[4];
        bool drill;
        // Siege rehearsals obey the same per-file allowance as a live army.
        bool LimitedMuster=>siege;
        // A replacement belongs to a stable roster index, never to the fallen
        // mesh or pooled Fighter. Reusing an array slot cannot refill its budget.
        readonly byte[] sent=new byte[Capacity];
        readonly bool[] issued=new bool[Capacity];
        readonly int[] lastEnrollment=new int[4],admissions=new int[4],doorFile=new int[4];
        int fieldAllowance;
        const byte ClosedFile=byte.MaxValue;
        bool KeepSurvivor(in Fighter s)=>!mustering&&InBattle(s.nation)&&(LimitedMuster?
            !s.absent&&HasArmy(s.nation)&&Occupied(in s):RoyalSurvivor(in s));

        // The last wall checkpoint in a recorded 1v3 pauses the scenario.
        // Borrow only unused regular seats backed by the recorded roster.
        // The separate player-reserve tail and every defence quota stay intact.
        int drillColumnFrom;
        static int DrillPlaces(int current,int viewers,int perViewer,int room,int maxRows){
            int wanted=OrdinaryPlaces(viewers,perViewer,1);
            return Max(0,Min(Min(16,room),Min(maxRows,wanted)-current));
        }

        void BeginMuster(bool reset,int previous){
            if(reset||stage!=previous)nextDrillRelief=0;
            if(!LimitedMuster)return;
            if(reset){
                System.Array.Clear(issued,0,Capacity);
                System.Array.Clear(lastEnrollment,0,4);
                System.Array.Clear(doorFile,0,4);
            }
            if(reset||stage!=previous)System.Array.Clear(sent,0,Capacity);
            fieldAllowance=Clamp(Settings.Current.replacementsPerField,0,4);
            if(!reset)CheckCompanies();
            for(int n=0;n<4;n++){
                float weight=defending[n]?defenderWeight:1;
                int unit=Settings.Current.perViewer;
                admissions[n]=Max(0,OrdinaryPlaces(enlisted[n],unit,weight)-
                                    OrdinaryPlaces(lastEnrollment[n],unit,weight));
                lastEnrollment[n]=enlisted[n];
            }
        }

        // A larger map or rendering budget is not an enlistment. In
        // particular a wiped country may not repopulate on a scenery change.
        bool AdmitFile(int i,int n,bool reset){
            if(!LimitedMuster)return true;
            bool newcomer=admissions[n]>0;
            if(newcomer)admissions[n]--;
            bool allow=reset||mustering||newcomer||!issued[i]&&liveCompany[n];
            issued[i]=true;
            return allow;
        }

        // Saturating at infinity lets tracking release the victim and keeps
        // a later order or a new arrival from restarting a dead timer.
        static bool TakeReserve(ref Fighter s,ref byte used,int limit,bool open,float dt){
            if(!open||s.onWall||s.arrival!=0||used>=limit){
                s.recover=float.PositiveInfinity;
                return false;
            }
            s.recover-=dt;
            if(s.recover>0)return false;
            // Charge before entering the exit queue, never on reschedule.
            used++;
            return true;
        }
        bool ReserveOpen(int i,int n)=>combat&&liveCompany[n]&&!(stage==2&&defending[n])&&
            FilledSeat(i,n,out _,out int wall)&&wall<0;

        // The final exercise is resolved by the actual survivors. Real
        // arrivals keep their queue, but a fallen extra has no second life.
        internal int DrillPending(int n){
            if(!drill||settled||!InBattle(n))return 0;
            int total=0;
            for(int i=0;i<count;i++){
                ref readonly var s=ref troops[i];
                if(s.nation!=n||s.absent||OnStrength(in s))continue;
                if(s.queued||s.behindDoor||stage<4&&i<regularCount&&s.recover>0&&float.IsFinite(s.recover)&&
                   !s.onWall&&s.arrival==0&&sent[i]<fieldAllowance&&ReserveOpen(i,n))total++;
            }
            return total;
        }
        void RecoverFile(int i,ref Fighter s,float dt){
            int n=s.nation;
            if(s.absent||i>=regularCount||s.queued||s.behindDoor||settled)return;
            if(drill&&stage==4){s.recover=float.PositiveInfinity;return;}
            if(LimitedMuster){
                if(!TakeReserve(ref s,ref sent[i],fieldAllowance,ReserveOpen(i,n),dt))return;
            }else{
                if(stage==2&&defending[n]||stage==4&&!FilledSeat(i,n,out _,out _))return;
                s.recover-=dt;
                if(s.recover>0)return;
            }
            s.gateSlot=(i/4+tick)%3;
            if(s.gateMember>0&&FilledSeat(i,n,out int row,out _))
                s.role=(row%4) switch {1=>1,2=>2,_=>0};
            QueueMarch(ref s,false,replacement:true);
        }
        int royalCapacity;
        readonly float[] nextRoyalFile=new float[4];
        bool RoyalSurvivor(in Fighter s)=>stage==4&&!s.absent&&!s.queued&&!s.behindDoor&&s.recover<=0&&s.stamina>0;
        int RoyalRoom(System.Span<int> deployed){
            deployed.Clear();
            int free=royalCapacity;
            for(int i=0;i<regularCount;i++){
                ref readonly var s=ref troops[i];
                if(!RoyalSurvivor(in s))continue;
                deployed[s.nation]++;
                free--;
            }
            return Max(0,free);
        }
        // The palace target is smaller than the column that can march in.
        // Keep every survivor, but never let them strand another country's
        // first ordinary squad. This permits departure of existing files only.
        static bool RoyalAdmission(int room,int deployed,int quota,int perViewer,bool campaign)=>
            room>0||campaign&&deployed<Min(quota,Clamp(perViewer,1,8));
        const int WallRows=3;
        int firstWallRow=-1;
        internal bool HasArmy(int n)=>InBattle(n)&&(drill||enlisted[n]>0);
        internal int GateIndex(int slot,int faction)=>(slot+(firstWallRow>=0&&slot>=firstWallRow?WallRows:0))*4+faction;
        // These guards are the people already bracing the crossbar. Never
        // inflate their file to the larger courtyard capacity after the breach.
        internal int GateCrew(int n)=>!HasArmy(n)?0:LimitedMuster?doorFile[n]:Min(8,fieldQuota[n]);
        int SizeRoster(UnityBattleSnapshot snapshot, int budget,int fieldLimit,bool reset,int previous){
            var cfg=Settings.Current;
            drill=snapshot.exercise;
            // An empty F8 / Shift review still needs archers with targets.
            // Respect every positive Inspector value and never invent viewers.
            int drillBase=cfg.baseSoldiers;
            if(drill&&drillBase==0&&TryGetComponent<Presentation.ExercisePlayer>(out var player)&&
               player.Reviewing(snapshot))drillBase=48;
            BeginMuster(reset,previous);
            if(reset){firstWallRow=-1;System.Array.Clear(wallQuota,0,4);System.Array.Clear(nextRoyalFile,0,4);}
            if(!siege||stage==1)firstWallRow=-1;
            System.Array.Clear(fieldQuota,0,4);
            int available=Min(budget,fieldLimit);
            royalCapacity=available;
            int reserve=0;
            // Work parties are mobilised only by participating defenders.
            // Their slots never count towards the exterior clearance.
            if(siege&&stage==2){
                for(int n=0;n<4;n++){
                    if(!defending[n]||!HasArmy(n)||!cfg.rampartDefense){wallQuota[n]=0;continue;}
                    wallQuota[n]=drill?WallRows:Min(WallRows,Max(1,enlisted[n]));
                }
            }
            if(siege&&stage>=2)for(int n=0;n<4;n++)reserve+=wallQuota[n];
            available=Max(0,Min(available,budget-reserve));
            int maxRows=(Capacity-reserveLimit)/4-WallRows;
            int height=OrdinaryRows(snapshot,drillBase,available,maxRows);
            drillColumnFrom=int.MaxValue;
            if(drill&&stage==2&&snapshot.mode=="OneSiegeThree"){
                for(int n=0;n<4;n++)if(!defending[n]&&fieldQuota[n]>0){
                    int extra=DrillPlaces(fieldQuota[n],enlisted[n],cfg.perViewer,budget-available-reserve,maxRows);
                    if(extra>0){
                        drillColumnFrom=fieldQuota[n];
                        fieldQuota[n]+=extra;
                        height=Max(height,fieldQuota[n]);
                    }
                    break;
                }
            }
            if(siege&&stage==2&&firstWallRow<0)firstWallRow=Max(height,regularCount/4);
            if(LimitedMuster&&stage==2)for(int n=0;n<4;n++)
                doorFile[n]=defending[n]?Min(8,fieldQuota[n]):0;
            // Hold the original indices through the crossing. A lower palace
            // budget limits new files; it must not erase a living rear column.
            int span=firstWallRow<0||height==0?height*4:(Max(firstWallRow,height)+WallRows)*4;
            if(!reset&&(stage==4||LimitedMuster))for(int i=regularCount-1;i>=span;i--)
                if(KeepSurvivor(in troops[i]))return Min(regularCount,(i/4+1)*4);
            return span;
        }
        bool FilledSeat(int i,int n,out int rank,out int wall){
            rank=i/4;wall=-1;
            if(firstWallRow>=0&&rank>=firstWallRow){
                if(rank<firstWallRow+WallRows){
                    wall=rank-firstWallRow;
                    return HasArmy(n)&&wall<wallQuota[n];
                }
                rank-=WallRows;
            }
            return rank<fieldQuota[n];
        }
        static void ClearSeat(ref Fighter s,int n){
            if(s.absent)return;
            s=new Fighter{nation=n,absent=true,recover=float.PositiveInfinity,target=-1};
        }
        internal int ArmySize(int n){
            if(!InBattle(n))return 0;
            int alive=0;
            for(int i=n;i<regularCount;i+=4)if(troops[i].recover<=0)alive++;
            return alive;
        }
    }
}
