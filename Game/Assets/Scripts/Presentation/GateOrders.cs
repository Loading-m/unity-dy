using UnityEngine;
using System.Collections.Generic;
using Settings=Fenghuo.Game.Core.BattleSettings;
using static UnityEngine.Mathf;

namespace Fenghuo.Game.Presentation
{
    public sealed partial class SiegeDirector
    {
        // The only producer is Dispatch, after server deduplication and phase checks.
        // No autonomous fire, no random roll, no preview or replay can add orders.
        readonly Queue<Cue> defOrders=new(8),atkOrders=new(8);
        static bool Defensive(string kind)=>kind=="GateStone"||kind=="GateTimber";
        static bool WallCommand(string kind)=>Defensive(kind)||kind=="GateAim"||kind=="GateVolley";
        readonly long[] lastWallSequence=new long[4];
        int operatorId=-1,counterId=-1;
        float counterTime=-100,noticeUntil=-100,nextShoot;
        string wallNotice;
        Cue working;
        Vector2 counterPoint;
        public float WallCameraWeight {get;private set;}
        public Vector2 WallCameraTarget {get;private set;}
        public float WallCameraHeight {get;private set;}
        public bool WallShow=>Area==2&&(WallCameraWeight>.001f||WallAlert);
        public string WallMessage=>Area==2&&clock<noticeUntil?wallNotice:null;
        internal float CrewMotion(int index){
            if(index!=operatorId||working==null)return 0;
            float age=clock-loadAt;
            return Ease(age/Max(.25f,warning))*Ease((warning+.66f-age)/.52f);
        }
        void AnnounceWall(string text,float duration=1.8f){
            wallNotice=text;noticeUntil=clock+duration;
        }
        void ClearOrders(){
            defOrders.Clear();atkOrders.Clear();
            working=null;System.Array.Clear(lastWallSequence,0,4);operatorId=counterId=-1;
            counterTime=loadAt=noticeUntil=-100;nextShoot=nextDrop=clock;
            wallNotice=null;WallCameraWeight=0;WallAlert=false;
        }
        void ReceiveOrder(Cue q){
            var e=q.data;
            if(wallMatch!=siegeId)ResetWall();
            if(e.sequence<=lastWallSequence[q.faction]||e.sequence<=0||e.giftCount<=0||
                string.IsNullOrEmpty(e.giftName)||e.targetStrongholdId!="yunjinguan"||e.unitType!="Archer"||
                q.preview||state==null||state.exercise||state.battleId!=wallMatch||Area!=2||
                !fighting||Finished||paused||doorOpen||!legion)return;
            lastWallSequence[q.faction]=e.sequence;
            var side=System.Array.Find(state.nations,n=>n.id==e.nationId)?.side;
            bool protect=Defensive(q.Type);
            if(side!=(protect?"Defender":"Attacker")||!legion.HasArmy(q.faction))return;
            if(!Settings.Current.rampartDefense){q.title="城防器械已关闭";return;}
            var queue=protect?defOrders:atkOrders;
            if(queue.Count>=8){q.title="军令已满 · 本次不出动";return;}
            // If the last archer has fallen, the paid attacking order can
            // muster one replacement from the same ground-level camp.
            if(!protect&&!legion.HasBowCompany(q.faction)&&legion.StationCount>0){
                int post=legion.PickStation(q.faction,q.data.lane,false,-1,out _);
                if(post>=0)legion.Reinforce(q.faction,q.data.lane-1,1,q.data.sequence,state,out _,2);
            }
            queue.Enqueue(q);
            if(Marching)q.title+=" · 随军待发";
            else if(queue.Count>1||protect&&clock<nextDrop)q.title+=" · 待发";
        }

        internal void CounterReleased(int station){
            if(!legion.AtStation(station))return;
            counterId=station;
            counterTime=clock;
        }
        void ServiceOrders(){
            if(Marching||paused||doorOpen||!fighting)return;
            if(defOrders.Count>0&&clock>=nextDrop){
                var q=defOrders.Dequeue();
                int post=legion.PickStation(q.faction,q.data.lane,true,-1,out var groundPoint);
                if(post<0){
                    q.title=q.nation+"军 · 无可用投手";
                    AnnounceWall(q.title);
                }else ArmDrop(q,post,groundPoint);
            }
            if(atkOrders.Count==0||clock<nextShoot)return;
            var order=atkOrders.Peek();
            int target=legion.PickStation(order.faction,order.data.lane,false,WallAlert?operatorId:-1,out var aim);
            if(target<0){
                atkOrders.Dequeue();
                order.title="投手已尽 · 城头肃清";
                AnnounceWall(order.title);
                return;
            }
            bool volley=order.Type=="GateVolley";
            if(legion.OrderCounterfire(order.faction,target,volley)<=0){
                // A paid request may wait for the existing formation to come within
                // range. It never invents a shooter or deals instant damage.
                if(order.eligibleAt<=0)order.eligibleAt=clock;
                if(clock-order.eligibleAt>=8){
                    atkOrders.Dequeue();
                    AnnounceWall(order.nation+"军 · 弓手未能就位");
                }
                nextShoot=clock+.18f;
                return;
            }
            atkOrders.Dequeue();
            nextShoot=clock+.78f;
            counterPoint=aim;counterTime=clock;counterId=target;
            AnnounceWall(order.nation+(volley?"军齐射城楼":"军点射投手"));
        }

        void FrameWall(float dt){
            bool counter=counterId>=0&&clock-counterTime<2.75f;
            if(counter&&!legion.AtStation(counterId)){
                AnnounceWall("城头投手倒下");
                counterId=-1;counter=false;
            }
            float age=clock-loadAt;
            float contact=age-warning-flight;
            bool dropping=working!=null&&contact<.87f;
            WallCameraWeight=MoveTowards(WallCameraWeight,(counter||dropping)&&!Marching?1:0,dt*2.34f);
            if(dropping){
                float follow=Ease((age-warning+.07f)/(flight+.12f));
                WallCameraTarget=Vector2.Lerp(new Vector2(edge.x,12.49f),ImpactZone,follow);
                WallCameraHeight=Lerp(7.56f,2.3f,follow);
            }else if(counter){
                WallCameraTarget=new Vector2(counterPoint.x,12.49f);
                WallCameraHeight=7.56f;
            }
        }

        void CrewLabels(float w,float h,float width){
            if(!legion||Area!=2||Finished||!Settings.Current.rampartDefense)return;
            if(!liveRig)liveRig=GetComponent<CameraRig.PortraitCameraRig>();
            if(!liveRig||!liveRig.Portrait)return;
            for(int a=0;a<legion.StationCount;a++){
                if(!legion.StationInfo(a,out int station,out int team,out var head,out float life))continue;
                Vector3 pt=liveRig.Portrait.WorldToViewportPoint(head);
                float x=w*.5f+width*(pt.x-.5f),y=h*(1-pt.y);
                if(pt.z<=0||x<29||x>w-29||y<HeaderBottom+23||y>575)continue;
                bool active=station==operatorId&&WallAlert;
                bool aimed=station==counterId&&clock-counterTime<2.75f;
                Color border=aimed?new Color(1,.36f,.12f):active?foil:Settings.Current.Team(team);
                string name=state.nations[team].shortName;
                string job=active?(RollingWood?"滚木":"投石"):aimed?"受击":"投手";
                Box(x-26,y-23,52,22,border);
                Box(x-25,y-22,50,20,ink);
                Text(x-24,y-23,48,19,name+"·"+job,12,active?foil:Color.white);
                Box(x-24,y-6,48*life,3,aimed?ember:foil);
            }
        }
    }
}
