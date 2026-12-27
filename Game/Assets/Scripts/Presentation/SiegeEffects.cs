using UnityEngine;
using Settings = Fenghuo.Game.Core.BattleSettings;
using static UnityEngine.Mathf;

namespace Fenghuo.Game.Presentation
{
    public sealed partial class SiegeDirector
    {
        Battle.LegionFormationSystem legion;
        int impactVariation;
        public void Footfall(bool horse){
            if(!fighting||Finished||paused||LinkStalled)return;
            Play(horse?"MountDown":((impactVariation++&1)==0?"Body":"Foot"),horse?.56f:.32f);
        }
        internal void Contact(Vector3 p,Vector3 sweep,Vector3 incoming,float floor,bool block,int kind,bool fire){
            if(paused||Finished)return;
            feedback.Contact(p,sweep,incoming,floor,block,kind,fire);
            if(block&&SoundTime>=combatUntil&&SoundTime>=quietUntil){
                bool longRing=(steelVariant++&1)==0;
                Play(longRing?"Clash":"Clash2",longRing?.28f:.52f);
            }else if(!block&&kind!=2&&SoundTime>=combatUntil&&SoundTime>=quietUntil)Play("Impact",.27f);
        }
        internal void FireImpact(Vector3 p,Vector3 axis,float size){
            if(!paused&&!Finished)feedback.Ignite(p,axis,size);
        }
        readonly Vector3[] artHits=new Vector3[20];
        readonly float[] artStrikeAt=new float[20];
        readonly Color[] strikeTints=new Color[20];
        int artHitNext;
        internal void ArcImpact(Vector3 world,int team){
            if(paused||Finished||!fighting)return;
            int i=artHitNext++%artHits.Length;
            artHits[i]=world;artStrikeAt[i]=clock;
            strikeTints[i]=Color.Lerp(gold,Settings.Current.Team(team),.29f);
        }
        void DrawArtHits(){
            for(int j=0;j<Min(artHitNext,artHits.Length);j++){
                float t=clock-artStrikeAt[j];
                if(t<0||t>.56f)continue;
                float a=1-t/.56f;
                var p=artHits[j];
                light.Glow(p,.71f*a,Alpha(strikeTints[j],a*.65f));
                Sparks(p,t,.73f,quality*3);
                var ray=V(.39f,.94f,.12f)*(.38f+a*.51f);
                light.Line(p-ray*.33f,p+ray,.104f*a,Alpha(white,a*.83f),.011f);
                ImpactDust(t,V(p.x,.665f,p.z),1.2f);
            }
        }
        public void ReleaseArrow(bool special){
            if(special)Play("Volley",.69f);else Play("ArrowLoose",.43f);
        }
        public void ArrowModel(Vector3 tail,Vector3 axis,int kind,bool flying,bool meshDrawn=false,float phase=0){
            var tip=tail+axis*.87f;
            var color=kind==2?ember:gold;
            if(!meshDrawn){
                smoke.Line(tail,tip,.033f,new Color(.27f,.13f,.07f));
                light.Line(tip-axis*.159f,tip,.075f,Alpha(white,.92f),.02f);
                smoke.Line(tail,tail+axis*.16f,.071f,new Color(.85f,.74f,.5f),.24f);
            }
            if(!flying)return;
            if(kind==2&&Settings.Current.skillFlame>0){
                feedback.Trail(tip,axis,.87f,phase);
                return;
            }
            light.Line(meshDrawn?tail:tip,tail-axis*(kind>0?1.24f:.38f),kind>0?.074f:.022f,Alpha(color,kind>0?.85f:.42f),.016f);
            if(kind>0)light.Glow(tip,.43f,Alpha(color,.87f));
        }
        void Field(bool live)
        {
            if(live)DrawArtHits();
            // Only the wrecked supply carts still smoulder. Leave the fighting
            // lanes and the gatehouse dark enough to read actual unit effects.
            var wrecks=Battle.FieldNavigation.Fires;
            var cameraRight=feedbackView?feedbackView.transform.right:Vector3.right;
            for(int j=0;j<8;j++){
                var site=wrecks[j%4];
                var fire=V(site.x,1.84f,site.y+(j>=4?40:0));
                if(Abs(fire.z-front)>55)continue;
                float intensity=.48f+.46f*Rand(j+48);
                light.Glow(fire,.98f,Alpha(ember,.48f*intensity));
                for(int i=0;i<quality*3;i++){
                    float seed=Rand(j*67+i+164);
                    float a=Repeat(clock*(.162f+.037f*seed)+Rand(j*37+i),1);
                    float r=.42f+a*1.64f;
                    var centre=fire+V(a*(1.27f+seed)+.37f*Sin(6*a+14*seed),a*4.37f,.58f*seed-.32f);
                    var u=cameraRight*r;var v=Vector3.up*r;
                    smoke.Quad(centre-u-v,centre+u-v,centre+u+v,centre-u+v,
                        new Color(.144f,.135f,.121f,.15f*intensity*Sin(PI*Sqrt(a))),3,seed);
                    float t=Repeat(clock*(.5f+seed*.49f)+Rand(i+j*11),1);
                    light.Glow(fire+V(Rand(i)-.52f+t*.47f,.97f*t,Rand(23+i)-.5f),.097f*(1-t)+.032f,Alpha(ember,1-t));
                }
            }
            if(!legion)legion=GetComponent<Battle.LegionFormationSystem>();
            if(front<20){
                // The garrison flies its allies' standards even in a 1 v 3.
                System.Span<int> guards=stackalloc int[4];
                int nations=0;
                if(state?.nations!=null)foreach(var n in state.nations)
                    if(n!=null&&n.side=="Defender"&&nations<4)guards[nations++]=Faction(n.id);
                if(nations==0)guards[nations++]=Owner("yunjinguan",2);
                for(int i=0;i<nations;i++){
                    for(int k=i;k<8;k+=nations){
                        int side=(k&1)==0?-1:1;
                        mounted.Standard(V(side*(6.37f+4.9f*(k/2)),7.74f,15.43f),-74*side,1.62f);
                    }
                    mounted.Draw(guards[i]);
                }
            }else if(state?.mode=="DragonEscort" && legion){
                for(int n=0;n<4;n++){
                    if(!legion.HasCart(n))continue;
                    var cart=legion.Cart(n);
                    Vector3 center=V(cart.x,.66f,cart.y);
                    mounted.Standard(center+V(-.61f,1.32f,-.58f),-71,1.39f);
                    mounted.Draw(n);
                }
            }else if(front>35&&SeizureTime>=0){
                DrawRite();
            }else if(front>35){
                mounted.Standard(V(0,1.12f,95.56f),-75,2.82f);
                mounted.Draw(Owner("wangqitai",2));
            }
        }

        void Breakthrough(Cue q)
        {
            if(q.data.targetStrongholdId=="yunjinguan"||q.age<0)return;
            float t=q.age;
            for(int i=0;i<quality*13;i++){
                float side=i%2==0?-1:1;
                Vector3 pos=V(q.x+side*(Rand(i)*3.36f+.3f+t*1.9f),1+4.64f*Rand(i+19)+t*4.1f-7*t*t,q.z-t*Rand(i+321)*4);
                if(pos.y>.6f){
                    Vector3 axis=V(Sin(t*8+i),Cos(t*8+i),.14f);
                    smoke.Line(pos,pos+axis*(.38f+Rand(i)*1.13f),.18f,new Color(.36f,.173f,.084f),.62f);
                    light.Glow(pos,.31f,Alpha(ember,.5f));
                }
                smoke.Glow(V(pos.x,.96f+1.4f*t,q.z-t),.71f+t*1.75f,Alpha(new Color(.78f,.614f,.446f),.46f*(1-t*.54f)));
            }
        }

        void Rally(Cue q)
        {
            float t=q.age;
            float a=Ease(t/.59f)*Ease((q.span-t)/.42f);
            Vector3 basePoint=V(q.x,.63f,q.z-q.dir*Lerp(q.dir>0?9.6f:6.2f,1.6f,Ease(t/2.17f)));
            basePoint.z=q.z>16?Clamp(basePoint.z,19.6f,95):Min(10.8f,basePoint.z);
            // A single national flag marks regular enlistment / non-interactive preview.
            mounted.Standard(basePoint,-72*q.dir,1.55f*a);
            light.Glow(basePoint+Vector3.up*4.57f*a,1.26f,Alpha(gold,.47f*a));
            mounted.Draw(q.faction);
            for(int i=0;i<quality*9;i++){
                float u=Repeat(t*.68f+Rand(i),1);
                Vector3 p=basePoint+V((Rand(i+13)-.5f)*6*q.scale,2.07f*u+.82f,u*3*q.dir);
                light.Line(p,p+Vector3.up*(.64f+.69f*Rand(i)),.089f,Alpha(i%2==0?q.team:gold,a*Sin(PI*u)),.1f);
                light.Glow(p,.39f,Alpha(q.team,a*.48f));
            }
        }

        void Sparks(Vector3 origin,float t,float scale,int count)
        {
            if(t<0||t>.65f)return;
            if(t<.24f)light.Glow(origin,scale*1.64f,Alpha(gold,1-t*4));
            for(int i=0;i<count;i++){
                Vector3 vel=V(Rand(i+5)*6-3,1.45f+Rand(i+12)*5,Rand(i)*6-3);
                Vector3 p=origin+scale*(vel*t-Vector3.up*8*t*t);
                light.Line(p,p+scale*.076f*(vel-Vector3.up*16*t),.051f*scale,Alpha(i%3==0?white:gold,1-t*1.55f),.05f);
            }
        }

        void Impact(Vector3 origin,float t,float radius,Color tint)
        {
            if(t<0||t>1.34f)return;
            Sparks(origin+Vector3.up*.73f,t,1.62f,quality*14);
            float k=1-Pow(1-Clamp01(t*.89f),3);
            float r=.14f+k*radius;
            var p=origin+Vector3.up*.089f;
            for(int j=0;j<6*quality;j++){
                float a=j*2.4f;
                var v=FieldMesh.Radial(a);
                Vector3 trail=p+v*r*(.35f+Rand(j+7)*.56f);
                light.Line(trail,trail+v*(1-k)*1.3f+Vector3.up*(.24f+Rand(j)*1.97f)*(1-k),.107f,Alpha(j%2==0?gold:tint,1-k),.016f);
            }
            light.Glow(p,4,Alpha(white,1-2.9f*t));
            for(int i=0;i<quality*8;i++){
                var a=p+FieldMesh.Radial(i*2.40f)*r;
                light.Line(a,a+V(0,(1+Rand(i)*3)*(1-k),0),.125f,Alpha(gold,1-k),.05f);
            }
        }

        void Volley(Cue q)
        {
            if(q.fired||legion==null)return;
            q.fired=true;
            if(q.preview)return;
            int ready=legion.Volley(q.faction,FireVolley(q.data.giftName));
            if(ready==0)q.title="助阵 · 暂无可用弓手";
            if(ready<0)q.title="助阵 · 弓手连射中";
        }

        // Field protection belongs to the sender. Only a defended objective
        // includes its co-defenders in the brief armour flash.
        int WardMask(Fenghuo.Game.Network.UnityVisualActionEvent data)
        {
            int sender=1<<Faction(data.nationId);
            if(string.IsNullOrEmpty(data.targetStrongholdId)||state?.strongholds==null)return sender;
            foreach(var h in state.strongholds){
                if(h.id!=data.targetStrongholdId)continue;
                if(h.status!="Active")return 0;
                if(string.IsNullOrEmpty(h.ownerNation))return sender;
                int mask=1<<Faction(h.ownerNation);
                if(state.Campaign&&state.nations!=null){
                    string side=null,source=null;
                    foreach(var n in state.nations){
                        if(n.id==h.ownerNation)side=n.side;
                        if(n.id==data.nationId)source=n.side;
                    }
                    if(source!=side)return sender;
                    if(side=="Defender"||side=="Attacker")
                        foreach(var n in state.nations)if(n.side==side)mask|=1<<Faction(n.id);
                }
                return mask;
            }
            return 0;
        }

        // A staggered, single sweep along the two pauldrons and overlapping
        // lamellae. Front and rear relief use the same world depth test as sparks.
        internal bool ArmourFlash(in Matrix4x4 pose,float seed,float age,bool gift,bool rider)
        {
            float t=(age-.34f*Repeat(seed*.763f,1f))/(gift?1.37f:.82f);
            if(t<=0||t>=1||pose.GetColumn(0).sqrMagnitude<.0001f)return false;
            float strength=Ease(t/.19f)*Ease((1-t)/.65f)*(gift?.72f:.43f);
            float y=(rider?.46f:1.32f)+.095f*t;
            float width=pose.GetColumn(0).magnitude;
            var ink=Alpha(gold,strength);
            var highlight=Alpha(white,.78f*strength);
            for(int side=-1;side<=1;side+=2){
                var outer=pose.MultiplyPoint3x4(V(.355f*side,y-.025f,0));
                var cap=pose.MultiplyPoint3x4(V(.26f*side,y+.091f,.006f));
                var collar=pose.MultiplyPoint3x4(V(.135f*side,y+.066f,.03f));
                light.Line(outer,cap,.064f*width,ink,.6f);
                light.Line(cap,collar,.044f*width,highlight,.18f);
                light.Glow(cap,.215f*width,Alpha(gold,strength*.62f));
                for(int face=-1;face<=1;face+=2){
                    var a=pose.MultiplyPoint3x4(V(.21f*side,y-.03f,face*.145f));
                    var b=pose.MultiplyPoint3x4(V(.042f*side,y-.147f,face*.218f));
                    light.Line(a,b,.041f*width,ink,.33f);
                    if(quality>1){
                        var down=pose.MultiplyVector(Vector3.down*.091f);
                        light.Line(a+down,b+down,.031f*width,Alpha(gold,strength*.66f),.26f);
                    }
                }
            }
            return true;
        }

        void DrawWards()
        {
            int used=0;
            for(int i=active.Count-1;i>=0;i--){
                var q=active[i];
                if(q.Type!="ShieldDome"||q.age>1.72f||(!q.preview&&Finished))continue;
                int mask=q.wardMask & ~used;
                if(mask==0)continue;
                used|=mask;
                bool gift=q.data.giftCount>0;
                int foot=legion&&legion.isActiveAndEnabled?legion.DrawWard(mask,q.age,gift):0;
                int horses=0;
                foreach(var r in cavalry){
                    if(r.retired||r.hp<=0||r.age<=0||(mask & (1<<r.faction))==0)continue;
                    var pose=r.wardPose;
                    if(ArmourFlash(pose,r.serial,q.age,gift,true))horses++;
                }
                if(!q.fired&&q.age>=.48f){
                    q.fired=true;
                    if(Capturing||q.preview)Debug.Log($"[ArmourWard] target={q.data.targetStrongholdId} mask={mask} soldiers={foot} riders={horses} gift={gift} frame={Max(-1,frame-1)}");
                }
            }
        }
    }
}
