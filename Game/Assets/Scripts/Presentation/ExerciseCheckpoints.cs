using System;
using UnityEngine;
using Fenghuo.Game.Network;

namespace Fenghuo.Game.Presentation
{
    public sealed partial class ExercisePlayer
    {
        // A scripted breach is the earliest possible crossing. Require actual
        // occupation as well. Each post keeps a separate uninterrupted hold.
        readonly float[] holds=new float[3];
        readonly int[] attackers=new int[3],guards=new int[3],leadingCount=new int[3];
        readonly string[] lead=new string[3];
        int observedArea;
        const int CheckpointBudget=120;
        float spent,waitLimit,stranded;
        double emptyRoad;
        int checkpointAid;
        long fieldContacts;
        bool bothPresent,fieldEngaged;
        void ResetCheckpoints(){
            observedArea=checkpointAid=0;spent=stranded=0;waitLimit=CheckpointBudget;
            emptyRoad=0;fieldContacts=0;bothPresent=fieldEngaged=false;
            Array.Clear(holds,0,3);
        }

        bool AwaitCheckpoint(float dt){
            var current=timeline.frames[index-1];
            if(!current.Campaign||current.settled||current.phase=="Preparing")return false;
            if(!army)army=GetComponent<Battle.LegionFormationSystem>();
            int area=director.Area;
            if(area!=observedArea){ResetCheckpoints();observedArea=area;}
            if(area==4&&!director.Marching)return false;
            bool field=area<4&&!director.Marching&&!director.Breaching;
            long hits=0;
            string reason=null;
            if(director.Marching){
                if(!director.ArrivalReady)reason="march";
            }else if(director.Clearing){
                if(!director.Cleared||army.GateLeader()<0||director.Outside!=0)reason="clear";
            }else if(area==2&&director.WaitingForCrew)reason="crew";
            else if(area is 1 or 3){
                Array.Clear(attackers,0,3);Array.Clear(guards,0,3);Array.Clear(leadingCount,0,3);
                foreach(var n in current.nations){
                    if(n.side is not ("Attacker" or "Defender"))continue;
                    hits+=army.ReadFieldPresence(n.id,campCount);
                    for(int i=0;i<3;i++){
                        if(n.side=="Defender"){guards[i]+=campCount[i];continue;}
                        if(campCount[i]>leadingCount[i]){lead[i]=n.id;leadingCount[i]=campCount[i];}
                        attackers[i]+=campCount[i];
                    }
                }
                for(int i=0;i<3;i++)
                    holds[i]=attackers[i]>0&&guards[i]==0&&!director.Breaching?holds[i]+dt:0;
                if(index*.5f<=elapsed&&HoldObjectives(current,timeline.frames[index],area))reason="occupation";
            }
            // Observe contact even while the script advances. Previous-scene
            // hits, a march, or an empty field cannot earn a counterattack.
            int live=0,inbound=0,defence=0;
            foreach(var n in current.nations){
                if(n.side is not ("Attacker" or "Defender"))continue;
                army.GetArmyStatus(n.id,out var count,out _,out _);
                if(field&&area==2&&!fieldEngaged)hits+=army.ReadFieldPresence(n.id,campCount);
                if(n.side=="Defender"){defence+=count;continue;}
                live+=count;
                inbound+=army.PendingStrength(n.id)+director.PendingLeaders(n.id);
            }
            if(!field)fieldEngaged=false;
            else if(bothPresent&&hits>fieldContacts)fieldEngaged=true;
            bothPresent=field&&live>0&&defence>0;
            fieldContacts=hits;
            bool routed=fieldEngaged&&defence>0&&live+inbound==0;
            int grace=current.Duel||area==4?45:90;
            // Allow approaching relief to enter and move. A corrupt queue
            // cannot keep this local episode alive forever. Once a genuine
            // relief clock starts it owns its entire 45/90 seconds.
            if(reason!=null)spent+=dt;
            if(inbound>0||(live>0&&emptyRoad>0))
                waitLimit=Mathf.Max(waitLimit,Mathf.Min(CheckpointBudget+grace+30,spent+15));
            emptyRoad=routed?emptyRoad+dt:0;
            // On a due, unblocked frame first let its same-scene orders arrive.
            bool counter=emptyRoad>=grace&&(reason!=null||index*.5f>elapsed);
            checkpointAid=routed&&!counter?Math.Max(1,(int)Math.Ceiling(grace-emptyRoad)):0;
            stranded=reason!=null&&!routed&&live+inbound==0?stranded+dt:0;
            if(!counter){
                if(reason==null)return false;
                if(routed||(spent<waitLimit&&stranded<45))return true;
            }

            // Expire only this local episode. Never accept a phantom arrival,
            // apply a later stage's gifts or retain its planned flag victory.
            var names=Array.ConvertAll(Array.FindAll(current.nations,n=>n.side=="Defender"),n=>n.name);
            string scene=area switch{1=>"青岚渡",2=>"云津关",3=>"三印台",_=>"王旗台"};
            current.settled=true;current.phase="Settlement";current.remainingSeconds=0;
            current.winnerSummary=counter
                ?$"攻方兵力耗尽，{grace} 秒内没有援军，防守方【{string.Join("、",names)}】反击获胜！"
                :(stranded>=45?"攻军未能继续推进":"演武限时已到")+"，防守方【"+string.Join("、",names)+"】守住"+scene+"！";
            current.recentVisualEvents=Array.Empty<UnityVisualActionEvent>();
            Array.Resize(ref timeline.frames,index);
            Apply(current);
            Debug.Log($"[ExerciseStop] stage={area} reason={reason??"counter"} alive={live} inbound={inbound} empty={Math.Max(emptyRoad,stranded):R} wait={spent:R} outcome=defence defence={defence} engaged={(fieldEngaged?1:0)} grace={grace} counter={(counter?1:0)} waitedForAid={emptyRoad:R}");
            Debug.Log("[Exercise] "+current.winnerSummary);
            return false;
        }

        bool HoldObjectives(UnityBattleSnapshot current,UnityBattleSnapshot next,int area){
            bool crossing=Array.Exists(next.strongholds,h=>h.stageOrder>area&&h.status=="Active");
            bool wait=false,changed=false;
            foreach(var post in current.strongholds){
                if(post.stageOrder!=area)continue;
                var planned=Array.Find(next.strongholds,h=>h.id==post.id);
                if(planned?.status!="Breached")continue;
                int i=area==1?0:post.laneIndex-1;
                if(post.status=="Breached"){planned.ownerNation=post.ownerNation;continue;}
                if(holds[i]>=4){
                    post.status="Breached";post.currentHp=post.shield=0;
                    planned.ownerNation=post.ownerNation=lead[i];changed=true;
                    Debug.Log($"[ExerciseHold] stage={area} lane={i+1} held={holds[i]:R} attack={attackers[i]} defence={guards[i]} owner={lead[i]}");
                }else{
                    // Same-field orders and arrivals can still enter the fight.
                    // Only the first frame of the next scene must wait.
                    post.currentHp=1;post.shield=0;wait=true;
                    if(!crossing){planned.status="Active";planned.currentHp=1;planned.ownerNation=post.ownerNation;}
                }
                if(next.recentVisualEvents==null)continue;
                foreach(var e in next.recentVisualEvents)
                    if(e.actionType=="StrongholdBreached"&&e.targetStrongholdId==post.id&&post.status=="Breached")
                        e.nationId=lead[i];
                if(!crossing&&post.status!="Breached")
                    next.recentVisualEvents=Array.FindAll(next.recentVisualEvents,
                        e=>e.actionType!="StrongholdBreached"||e.targetStrongholdId!=post.id);
            }
            if(crossing&&wait&&changed)Apply(current);
            return crossing&&wait;
        }
    }
}
