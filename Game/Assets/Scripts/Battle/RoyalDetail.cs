using UnityEngine;
using static UnityEngine.Mathf;
using Settings=Fenghuo.Game.Core.BattleSettings;

namespace Fenghuo.Game.Battle
{
    public sealed partial class LegionFormationSystem
    {
        // Only the last court reserves a section of its ordinary replacement
        // budget. Its strength is committed while the outer camps still stand.
        readonly int[] palacePledge=new int[4];
        bool lastWatchCalled;
        public int LastWatch {get;private set;}
        static int RoyalStrength(bool guard,int viewers,int places,int wave,int limit){
            return guard&&viewers>0&&places>0&&limit>0?Min(places,Clamp(wave,1,8)):0;
        }
        void PrepareLastWatch(bool reset,int previous){
            if(reset){
                lastWatchCalled=false;
                LastWatch=0;
                System.Array.Clear(palacePledge,0,4);
            }
            if(!LimitedMuster||drill||settled||lastWatchCalled)return;
            if(stage==3){
                for(int n=0;n<4;n++)
                    palacePledge[n]=RoyalStrength(defending[n],enlisted[n],fieldQuota[n],
                        Settings.Current.perViewer,fieldAllowance);
                return;
            }
            // No reset, late connection or repeat snapshot can recreate a detail.
            if(reset||stage!=4||previous!=3)return;
            lastWatchCalled=true;
            for(int n=0;n<4;n++){
                int pledged=Min(palacePledge[n],RoyalStrength(defending[n],enlisted[n],fieldQuota[n],
                    Settings.Current.perViewer,fieldAllowance));
                if(pledged<=0)continue;
                int present=0;
                for(int i=n;i<regularCount;i+=4){
                    ref var soldier=ref troops[i];
                    if(!soldier.absent&&!soldier.onWall&&Occupied(in soldier))present++;
                }
                int needed=Max(0,pledged-present);
                if(needed==0)continue;
                int called=0;
                for(int i=n;i<regularCount;i+=4){
                    if(!RallySeat(i,n))continue;
                    ref var slot=ref troops[i];
                    // A wiped army can call this one detail, never every vacant
                    // file. It must issue another order if this watch falls.
                    if(present==0)sent[i]=ClosedFile;
                    if(called>=needed)continue;
                    sent[i]=ClosedFile;
                    slot.role=called switch{1=>1,2=>2,_=>0};
                    slot.gateSlot=called%3;
                    slot.stamina=0;
                    slot.towerSide=0;
                    QueueMarch(ref slot,false);
                    called++;
                }
                if(called<=0)continue;
                LastWatch+=called;
                Debug.Log($"[Muster] palace file {called} for {n}, already present {present}");
            }
        }

#if UNITY_EDITOR
        public static void VerifyLastWatch(){
            for(int seats=0;seats<40;seats++)for(int wave=1;wave<=8;wave++){
                if(RoyalStrength(false,8,seats,wave,1)!=0||RoyalStrength(true,0,seats,wave,1)!=0||
                   RoyalStrength(true,8,seats,wave,0)!=0||
                   RoyalStrength(true,8,seats,wave,1)!=Min(seats,wave))
                    throw new System.Exception("Incorrect palace roster");
            }
            Debug.Log("[LastWatch] PASS defenders with players and a finite field reserve only");
        }
#endif
    }
}
