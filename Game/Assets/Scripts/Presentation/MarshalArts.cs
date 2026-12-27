using System.Collections.Generic;
using UnityEngine;
using Fenghuo.Game.Network;
using Settings=Fenghuo.Game.Core.BattleSettings;
using static UnityEngine.Mathf;

namespace Fenghuo.Game.Presentation
{
    public sealed partial class SiegeDirector
    {
        // The order stays with its nation, not one particular rider. A hit
        // spends exactly one charge; a fall during anticipation spends none.
        enum Form { Thrust, Sweep, Reverse }
        readonly struct Technique {
            public readonly string name,sound;
            public readonly float reach,cone,strike;
            public readonly int cap;
            public readonly Color ink;
            public Technique(string text,string clip,float length,float angle,float contact,int limit,Color tint){
                name=text;sound=clip;reach=length;cone=angle;strike=contact;cap=limit;ink=tint;
            }
        }
        static readonly Technique[] techniques={
            new("破阵龙枪","DragonThrust",7.6f,16,.60f,3,new Color(.23f,.96f,1)),
            new("横扫千军","Crescent",5.35f,93,.73f,5,new Color(1,.31f,.045f)),
            new("回马一枪","ReturnLance",6.3f,41,.85f,4,new Color(.74f,.47f,1))
        };
        sealed class StoredArts {
            // One queue node per gift group in rehearsals. A live client only
            // needs the oldest still funded donor and two cumulative numbers.
            sealed class Batch {
                public UnityVisualActionEvent source;
                public int count;
            }
            readonly Queue<Batch> samples=new();
            public long granted,used;
            public UnityVisualActionEvent first;
            public long Count=>granted-used;
            public float ready;
            public int previous=-1;
            public void Reset(){
                granted=used=0;first=null;samples.Clear();ready=0;previous=-1;
            }
            public void Read(UnityNationState n){
                if(n.marshalGranted<granted||n.marshalConsumed<0||
                   n.marshalConsumed>n.marshalGranted)return;
                granted=n.marshalGranted;
                used=System.Math.Max(used,n.marshalConsumed);
                var next=n.marshalNext;
                // Do not lend the next gift to the previous donor while
                // their last hit is awaiting a round trip to the service.
                first=next!=null&&next.nationId==n.id&&next.marshalGranted>used&&
                    next.marshalGranted<=granted?next:null;
            }
            public void AddSample(UnityVisualActionEvent e,int shares){
                samples.Enqueue(new Batch{source=e,count=shares});
                first??=e;granted+=shares;
            }
            public void Spend(){
                used++;
                if(samples.Count>0){
                    if(--samples.Peek().count==0)samples.Dequeue();
                    first=samples.Count==0?null:samples.Peek().source;
                }else if(first==null||used>=first.marshalGranted)first=null;
            }
        }
        sealed class Cast {
            public Rider actor;
            public Form form;
            public float yaw,heading,side,time,lastTry;
            public bool riding;
            public Rider opponent;
            public Vector3 contactPoint;
            public int hits;
            public Cue ribbon;
            public Technique Style=>techniques[(int)form];
            public float hit=>Style.strike;
            public float end=>hit+.72f;
            public float progress=>Clamp01(time/end);
        }
        readonly StoredArts[] reserveArts={new(),new(),new(),new()};
        Cast casting;
        int artTurn;
        float nextArtCheck;
        Cue skillTitle;
        internal long ArtCount(int nation)=>(uint)nation<4?reserveArts[nation].Count:0;
        internal long ArtUsed(string nation)=>reserveArts[Faction(nation)].used;
        internal bool ArtReceiptPending {get;set;}
        void ReadStock(UnityBattleSnapshot snapshot){
            if(!snapshot.marshalLedger||snapshot.exercise||snapshot.settled||snapshot.nations==null)return;
            foreach(var country in snapshot.nations){
                if(country?.id is "Qi" or "Chu" or "Yan" or "Zhao")
                    reserveArts[Faction(country.id)].Read(country);
            }
        }
        bool Performing(Rider r)=>casting!=null&&casting.actor==r;
        internal Vector3 ArtFocus=>casting==null?Vector3.zero:HorseWorld(casting.actor.pos)+
            V(0,casting.riding?1.68f:1.07f,0)+Quaternion.Euler(0,casting.heading,0)*Vector3.forward*1.27f;
        internal float ArtCamera=>casting==null?0:Ease(casting.time/.36f)*Ease((casting.end-casting.time)/.51f);
        void ClearSkills(){
            FinishCast();
            foreach(var list in reserveArts)list.Reset();
            ArtReceiptPending=false;
            nextArtCheck=0;artTurn=0;skillTitle=null;
        }
        bool FitOfficer(Rider r)=>r!=null&&r.commander&&!r.inside&&!r.sally&&r.hp>0&&
            !r.retired&&!r.Changing&&(r.OnFoot||r.InSaddle&&r.horseHp>0)&&r.saddleBody;
        void GiveArt(UnityVisualActionEvent gift){
            if(Finished||state?.nations==null||gift.giftCount<=0)return;
            var country=System.Array.Find(state.nations,n=>n!=null&&n.id==gift.nationId);
            if(country==null||country.side=="Neutral")return;
            int id=Faction(country.id);
            var list=reserveArts[id];
            int added=gift.giftCount;
            Play("Learn",.7f);
            if(!state.marshalLedger||state.exercise)list.AddSample(gift,added);
            bool onField=false;
            foreach(var r in cavalry)if(r.faction==id&&FitOfficer(r)){onField=true;break;}
            string text=(paused?"暂停蓄招":!fighting?"备战蓄招":onField?"主将蓄招":"待主将出战")+" · +"+added+" 招";
            EnqueueRibbon(new Cue{data=gift,nation=country.shortName,faction=id,team=Settings.Current.Team(id),title=text});
            Debug.Log($"[ArtStock] nation={gift.nationId} accepted={added} stored={list.Count}");
        }
        bool PickArt(int n,StoredArts stock){
            int best=int.MinValue;
            Rider opponent=null;
            Rider officer=null;
            Form style=Form.Thrust;
            float aim=0;
            // Search directions only when a gift is waiting. Reward an exposed
            // flank, a clustered front or a long file. Angles are world yaw.
            foreach(var r in cavalry){
                if(r.faction!=n||!FitOfficer(r)||r.age<.38f||r.retired||r.preview)continue;
                void Rate(Form f,float turn){
                    var k=techniques[(int)f];
                    float heading=r.yaw+turn;
                    int count=legion.MarshalTargets(r,k.reach,heading,k.cone,out Rider challenge);
                    if(count<1)return;
                    int score=(challenge!=null?0:100)+8*Min(count,k.cap)+(r.palaceOfficer?0:9)+(stock.previous==(int)f?-9:2);
                    if(f==Form.Reverse)score+=count>=2?7:3;
                    if(f==Form.Sweep)score+=count>=3?8:-2;
                    if(f==Form.Thrust)score+=count>1?4:2;
                    if(score<=best)return;
                    best=score;officer=r;aim=heading;style=f;opponent=challenge;
                }
                Rate(Form.Thrust,0);Rate(Form.Thrust,24);Rate(Form.Thrust,-24);
                Rate(Form.Sweep,0);Rate(Form.Sweep,31);Rate(Form.Sweep,-31);
                Rate(Form.Reverse,141);Rate(Form.Reverse,-141);
            }
            if(officer==null)return false;
            var g=stock.first;
            var move=techniques[(int)style];
            int team=officer.faction;
            float side=style==Form.Reverse?Sign(DeltaAngle(officer.yaw,aim)):1;
            casting=new Cast{actor=officer,form=style,yaw=officer.yaw,heading=aim,side=side,riding=officer.InSaddle,opponent=opponent};
            officer.stabbing=false;officer.spent=true;officer.tip=Vector3.zero;
            officer.shortGrip=0;officer.noContact=0;
            var title=new Cue{data=g,title=move.name,team=Settings.Current.Team(team),faction=team,
                nation=System.Array.Find(state.nations,k=>k.id==g.nationId)?.shortName,
                formIndex=(int)style+1,span=2.14f,hit=move.strike};
            if(!g.suppressGiftBanner){
                // Promote the actual cast in place of its queued "ready" card.
                // The snapshot decodes the ledger and recent events separately.
                // Match their server-assigned key, never a nickname or a gift label.
                bool ChargedBy(UnityVisualActionEvent e)=>e==g||e!=null&&g.sequence>0&&
                    e.sequence==g.sequence&&e.actionType==g.actionType&&e.nationId==g.nationId;
                if(ChargedBy(frontRibbon?.data)||frontRibbon?.Type=="GeneralEntrance"&&frontRibbon.faction==team&&frontRibbon.age>1.75f)
                    frontRibbon=null;
                ribbons.RemoveAll(q=>ChargedBy(q.data));
                casting.ribbon=skillTitle=title;
            }
            artTurn=(team+1)%4;
            Play(move.sound,1f);
            Debug.Log($"[MarshalArt] begin nation={g.nationId} serial={officer.serial} form={style} mounted={officer.InSaddle}");
            return true;
        }
        void FinishCast(){
            if(casting==null)return;
            var r=casting.actor;
            if(r.saddleBody)r.saddleBody.Kata=Vector4.zero;
            r.art=Vector4.zero;r.spent=true;r.tip=r.blade=Vector3.zero;
            if(r.hp>0&&!r.Changing){
                r.thrust=0;r.nextThrust=r.age+.38f;
                r.retargetAt=r.scoutAt=0;
            }
            if(casting.hits==0)reserveArts[r.faction].ready=clock+1.12f;
            casting=null;
        }
        void AdvanceArts(float dt){
            if(skillTitle!=null&&dt>0){
                skillTitle.age+=dt;
                if(skillTitle.age>=skillTitle.span)skillTitle=null;
            }
            if(casting!=null){
                var r=casting.actor;
                if(!FitOfficer(r)||casting.riding!=r.InSaddle||Finished||!cavalry.Contains(r)||Marching||Breaching){
                    if(casting.hits==0)skillTitle=null;
                    FinishCast();
                }
            }
            if(!legion||!fighting||Finished||paused||LinkStalled||dt<=0||Marching||Breaching)return;
            if(casting==null&&clock>=nextArtCheck){
                nextArtCheck=clock+.135f;
                for(int j=0;j<4;j++){
                    int k=(j+artTurn)%4;
                    var list=reserveArts[k];
                    if(list.Count>0&&list.first!=null&&clock>=list.ready&&PickArt(k,list))break;
                }
            }
            if(casting==null)return;
            var a=casting;
            a.time+=dt;
            if(a.time>a.end){
                nextArtCheck=clock+.51f;
                FinishCast();
                return;
            }
            PoseCast(a,dt);
        }
        void PoseCast(Cast c,float dt){
            var r=c.actor;
            float t=c.time,h=c.hit;
            float pull=Ease(t/(h-.26f)),send=Ease((t-h+.27f)/.285f),reset=Ease((t-h-.097f)/.51f);
            float force=send*(1-reset),load=pull*(1-send),pulse=Ease(t/.2f)*(1-reset);
            float wind=0,turn=DeltaAngle(c.yaw,c.heading),dip=0;
            r.age+=dt;r.hit=MoveTowards(r.hit,0,4*dt);
            r.crouch=0;r.lean=0;
            if(c.form==Form.Thrust){
                // Sink behind the butt of the spear, drive off the rear boot.
                wind=+19*load-6*force*(1-send);
                dip=.12f*load;
            }else if(c.form==Form.Sweep){
                float arc=Ease((t-h+.23f)/.46f);
                wind=Lerp(74,-81,arc)*pulse;
                dip=.052f*pulse;
                r.lean=Clamp(-wind*.087f,-6.6f,6.6f);
            }else{
                // The horse checks and bends; the rider turns farther in
                // the saddle. On foot the trailing foot steps around instead.
                float pivot=Ease((t-.12f)/(h-.19f));
                r.lean=-c.side*6.25f*pulse;
                turn=c.riding?turn*.29f:turn;
                wind=c.riding?c.side*100.1f*pivot*(1-reset):c.side*28*load;
                dip=.11f*load;
            }
            float pivotTime=c.form==Form.Reverse?h-.115f:h-.21f;
            float yawBody=c.yaw+turn*Ease(t/pivotTime);
            r.yaw=yawBody;
            float push=c.form==Form.Thrust?1.72f*Sin(PI*send):0;
            var desired=Forward(r.yaw)*(c.riding?.94f+push:push);
            Vector2 before=r.pos;
            r.velocity=Vector2.MoveTowards(r.velocity,desired,dt*(c.riding?16.7f:11.5f));
            r.pos=legion.HorsePosition(r.pos+r.velocity*dt,r.route);
            r.velocity=Vector2.ClampMagnitude((r.pos-before)/dt,Settings.Current.chargeSpeed);
            r.thrust=Clamp(force-.23f*load,-.25f,1);
            if(c.riding){
                r.run=MoveTowards(r.run,Clamp01(r.velocity.magnitude/3.8f),dt*5.6f);
                r.rear=MoveTowards(r.rear,(c.form==Form.Reverse?.21f:.1f)*load,dt*2.5f);
                // Additional shaft / shoulder rotation goes through the same
                // two-bone solution as the measured mounted grip.
                r.saddleBody.MountedArt(wind,(int)c.form,c.side,t);
                float pitch=Clamp((r.MountScale-1)*11,0,8)+5;
                r.art=new Vector4(wind+10*r.thrust,pitch*force+7*r.run*force-6*load,
                    Clamp(wind*.64f,-66,66)+10*r.thrust,.115f*load-dip*.22f);
            }else{
                float step=Vector2.Distance(before,r.pos);
                float pivotStep=c.form==Form.Reverse?1.18f*Sin(PI*Ease(t/pivotTime)):0;
                r.stride=Repeat(r.stride+2*PI*(step+dt*pivotStep)/Max(.2f,r.saddleBody.FootStride*r.MountScale),2*PI);
                r.footSpeed=Clamp01(step/dt*.39f+pivotStep*.52f);
                r.saddleBody.Kata=new Vector4(wind+3.4f*force,Clamp(wind*.64f,-56,56),load*.082f,force*.11f);
                r.footFrame=Matrix4x4.Translate(V(0,-dip,0))*Standing(r);
            }
        }
        void ResolveArt(Rider r,Vector3 from,Vector3 point){
            var c=casting;
            if(c==null||c.actor!=r)return;
            var style=c.Style;
            float t=c.time,delta=t-c.hit;
            if(!paused&&!LinkStalled&&c.hits==0&&delta>=0&&delta<.157f&&c.lastTry<t){
                c.lastTry=t;
                int hits=legion.MarshalSweep(r,from,point,style.reach,style.cone,style.cap,c.heading,c.opponent!=null,out float loss,out c.contactPoint);
                if(hits>0){
                    c.hits=hits;
                    var purse=reserveArts[r.faction];
                    purse.Spend();purse.ready=clock+6;purse.previous=(int)c.form;
                    if(state.marshalLedger&&!state.exercise)ArtReceiptPending=true;
                    shake=Max(shake,.084f);
                    if(c.ribbon!=null)c.ribbon.title=style.name+(loss>0?$" · 破将 −{loss:0.#}":" · 击退 "+hits+" 人");
                    Debug.Log($"[MarshalArt] hit nation={r.faction} serial={r.serial} form={c.form} count={hits} stored={purse.Count} time={clock:R} from={from} point={point} officerLoss={loss:R}");
                }
            }
            DrawTechnique(c,from,point);
        }
    }
}
