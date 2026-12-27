using Fenghuo.Game.Network;
using UnityEngine;

namespace Fenghuo.Game.Presentation
{
    public sealed partial class SiegeDirector
    {
        // The 40 recent cards are a broadcast feed. Pending deployments are a
        // separate ordered stream per country and share no clock with that feed.
        readonly long[] deployedThrough=new long[4],commandThrough=new long[4];
        readonly float[] entryAfter=new float[4];
        internal bool DeliveryReceiptPending {get;set;}
        internal long Commanded(string id)=>commandThrough[Faction(id)];
        internal long Delivered(string id)=>deployedThrough[Faction(id)];
        void ClearDeliveries(){
            System.Array.Clear(deployedThrough,0,4);
            System.Array.Clear(commandThrough,0,4);
            System.Array.Clear(entryAfter,0,4);
            DeliveryReceiptPending=false;
        }
        static bool IsSortie(UnityVisualActionEvent e)=>e!=null&&e.giftCount>0&&
            (e.actionType is "GeneralEntrance" or "CavalryCharge"||
             e.actionType=="SpawnTroop"&&e.infantryCount>0);

        static string SupportText(UnityVisualActionEvent e){
            if(!e.supportBreakdown)return "支援 "+e.amount;
            if(e.coverSpent<=0)return "耐久 −"+e.durabilityLost;
            return "援防 −"+e.coverSpent+(e.durabilityLost>0?" 耐久 −"+e.durabilityLost:"");
        }

        static bool IsCommand(UnityVisualActionEvent e)=>e!=null&&e.giftCount>0&&
            (e.actionType=="ArrowRain"||WallCommand(e.actionType));

        // A staff order is valid for seven battle seconds in this field only.
        // The service advances that clock. Old and repeated audience cards
        // have no power to fire another volley here or on the following map.
        void ReceiveCommands(UnityBattleSnapshot snap){
            if(snap.settled||snap.nations==null)return;
            foreach(var n in snap.nations){
                if(n?.id is not ("Qi" or "Chu" or "Yan" or "Zhao"))continue;
                int k=Faction(n.id);
                commandThrough[k]=System.Math.Max(commandThrough[k],n.commandThrough);
                if(!fighting||paused||Marching||snap.waitingForField||n.pendingCommands==null||
                   snap.Duel&&!snap.Playing(k))continue;
                foreach(var e in n.pendingCommands){
                    if(!IsCommand(e)||e.commandStage!=Area||e.nationId!=n.id||e.sequence<=0)break;
                    if(e.sequence<=commandThrough[k])continue;
                    if(WallCommand(e.actionType)&&(Area!=2||doorOpen))break;
                    if(!Launch(e,false))break;
                    commandThrough[k]=e.sequence;
                    DeliveryReceiptPending=true;
                }
            }
        }

        void ReceiveSorties(UnityBattleSnapshot snap){
            if(snap.settled||snap.nations==null)return;
            long now=System.DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            foreach(var n in snap.nations){
                if(n?.id is not ("Qi" or "Chu" or "Yan" or "Zhao"))continue;
                int k=Faction(n.id);
                deployedThrough[k]=System.Math.Max(deployedThrough[k],n.sortieThrough);
                if(!fighting||paused||snap.waitingForField||snap.Duel&&!snap.Playing(k)||
                    n.pendingSorties==null||clock<entryAfter[k])continue;
                foreach(var e in n.pendingSorties){
                    // Stop at a malformed or unavailable head. A later event must
                    // never implicitly acknowledge an earlier unprocessed one.
                    if(!IsSortie(e)||e.nationId!=n.id||e.sequence<=0)break;
                    if(e.sequence<=deployedThrough[k])continue;
                    bool late=now-e.timestampMs>6500;
                    if(!Launch(e,false,late))break;
                    deployedThrough[k]=e.sequence;
                    DeliveryReceiptPending=true;
                    // The march queue paces foot soldiers. Leave the mounted
                    // doorway clear before the next troop rides out of it.
                    if(e.actionType!="SpawnTroop"){
                        entryAfter[k]=clock+(Area==3&&n.side=="Defender"?1.6f:.72f);
                        break;
                    }
                }
            }
        }
    }
}
