using UnityEngine;
using Settings = Fenghuo.Game.Core.BattleSettings;
using static UnityEngine.Mathf;

namespace Fenghuo.Game.Presentation
{
    // One tracker per living mount. Remember contacts in hoof space but leave
    // each new puff in world space when the horse turns, stops or falls.
    internal struct HoofTrack
    {
        int supported;
        bool initialized;
        Vector3 previous;

        internal void Sample(MountedWarhorseRig horse,float dt,CombatFeedback fx){
            if(dt<=0||!horse||!horse.gameObject.activeInHierarchy)return;
            var pos=horse.transform.position;
            var travel=pos-previous;
            int mask=horse.SupportMask;
            int landed=initialized?mask&~supported:0;
            previous=pos;initialized=true;supported=mask;
            travel.y=0;
            float speed=travel.magnitude/dt;
            if(landed==0||speed<1.8f||travel.sqrMagnitude>3.24f)return;
            float force=SmoothStep(.36f,1.16f,InverseLerp(1.8f,7.6f,speed));
            var dir=travel.normalized;
            if((landed&1)!=0)fx.Hoof(horse.frontLeft.Contact,dir,-1,force*.74f);
            if((landed&2)!=0)fx.Hoof(horse.frontRight.Contact,dir,1,force*.74f);
            if((landed&4)!=0)fx.Hoof(horse.hindLeft.Contact,dir,-1,force);
            if((landed&8)!=0)fx.Hoof(horse.hindRight.Contact,dir,1,force);
        }
    }

    internal sealed partial class CombatFeedback
    {
        struct Plume {
            public Vector3 start,drift;
            public float time,span,size,seed,opacity;
        }
        struct Brand {
            public Vector3 start,axis;
            public float time,span,size,seed;
        }
        struct Wick {
            public Vector3 tip,axis;
            public float size,seed;
        }
        readonly Plume[] clouds=new Plume[168];
        readonly Brand[] fires=new Brand[48];
        readonly Wick[] wake=new Wick[96];
        int plumes,brands,windCount,cloudSlot,fireSlot,windFrame=-1;
        static readonly Color Red=new(1,.041f,.006f),Ochre=new(1,.86f,.61f);

        void Puff(Vector3 p,Vector3 drift,float radius,float power){
            int cap=level*56;
            int index=plumes<cap?plumes++:cloudSlot++%cap;
            clouds[index]=new Plume{start=p,drift=drift,time=now,span=Between(.64f,.98f),
                size=radius,seed=Unit(),opacity=power};
        }
        void Grit(Vector3 p,Vector3 axis,float force,int amount){
            var tangent=Across(axis);
            for(int i=0;i<amount;i++){
                var velocity=axis*Between(.65f,2.74f)+tangent*Between(-2,2)+Vector3.up*Between(1.1f,3.38f);
                Scatter(Part.Earth,p,velocity*force,p.y,Between(.29f,.53f),Between(.019f,.05f),.78f,16);
            }
        }
        internal void Hoof(Vector3 p,Vector3 axis,int side,float strength){
            float alpha=Settings.Current.hoofDust*SceneBuilder.BattlefieldScenes.DustYield(p);
            if(alpha<=0)return;
            p.y+=.077f;
            var outwards=Across(axis)*side;
            var fling=-axis+outwards*Between(.23f,.75f);
            // A dense kick close to the sole and a lighter, wind-sheared
            // billow above it have different speeds and dispersal times.
            Puff(p,(fling*Between(.71f,1.27f)+Vector3.up*.92f)*strength,1.17f*strength,alpha*.93f*strength);
            if(level>=2)Puff(p,(fling*.58f+Vector3.up*.34f)*strength,.67f*strength,alpha*1.03f*strength);
            if(level>=3&&strength>.65f)Puff(p,(fling*1.56f+Vector3.up*.67f)*strength,
                .95f*strength,alpha*.79f*strength);
            if(strength>.6f&&alpha>.33f)Grit(p,-axis,strength,level+1);
        }
        internal void Dislodge(Vector3 p,Vector3 axis,float strength){
            float amount=Settings.Current.hoofDust*SceneBuilder.BattlefieldScenes.DustYield(p);
            if(amount<=0)return;
            for(int i=0;i<2+level*2;i++){
                float sign=(i&1)==0?1:-1;
                var drift=axis*Between(-.56f,.83f)+Across(axis)*sign*Between(.57f,1.91f);
                drift.y=Between(.37f,.91f);
                Puff(p,drift*strength,Between(.62f,1.02f)*strength,.48f*amount);
            }
            if(amount>.33f)Grit(p,axis,strength,level*4);
        }
        void DrawPlumes(){
            for(int i=plumes-1;i>=0;i--){
                ref var s=ref clouds[i];
                float t=(now-s.time)/s.span;
                if(t>=1){clouds[i]=clouds[--plumes];continue;}
                float bloom=1-(1-t)*(1-t);
                var p=s.start+s.drift*(bloom*.78f);
                var r=s.size*(.28f+.85f*bloom);
                var x=right*r;
                var y=up*(r*(.47f+t*.25f));
                p+=Vector3.up*(r*.18f);
                float fade=(1-t)*(1-t*t)*(.64f+.36f*Min(1,t*12));
                var color=Color.Lerp(new Color(.42f,.266f,.16f),Ochre,.22f+s.seed*.42f+.43f*bloom);
                solid.Quad(p-x-y,p+x-y,p+x+y,p-x+y,Fade(color,s.opacity*fade),3,s.seed);
            }
        }

        // A short-lived, local burst on an existing incendiary projectile hit.
        // No area query, new damage, team tint or simulated light source.
        internal void Ignite(Vector3 p,Vector3 incoming,float size){
            float gain=Settings.Current.skillFlame;
            if(gain<=0)return;
            int cap=level*16;
            int slot=brands<cap?brands++:fireSlot++%cap;
            var dir=Flat(incoming);
            fires[slot]=new Brand{start=p,axis=dir,time=now,span=Between(.51f,.79f),size=size,seed=Unit()};
            for(int i=0;i<3+level*3;i++){
                var v=FieldMesh.Radial(Unit()*2*PI)*Between(.24f,1.74f)-dir*.56f;
                v.y=Between(1.14f,4.1f);
                Scatter(Part.Coal,p,v*size,p.y,Between(.24f,.66f),Between(.022f,.061f)*size,gain,3.81f);
            }
        }

        // Collect shafts during Update; all billboards use the camera that will
        // actually render this frame, including a manually rotated overhead view.
        internal void Trail(Vector3 tip,Vector3 axis,float size,float seed){
            if(Settings.Current.skillFlame<=0||axis.sqrMagnitude<1e-6f)return;
            if(windFrame!=Time.frameCount){windFrame=Time.frameCount;windCount=0;}
            if(windCount>=wake.Length)return;
            wake[windCount++]=new Wick{tip=tip,axis=axis.normalized,size=size,seed=seed};
        }
        void Tongue(Vector3 basePoint,Vector3 tip,float width,float seed,float opacity){
            var n=Vector3.Cross(tip-basePoint,sight);
            if(n.sqrMagnitude<.0001f)n=right;
            n=n.normalized*width;
            // Alpha blended vermilion shell stays red even on pale paving.
            solid.Quad(basePoint-n,basePoint+n,tip+n,tip-n,Fade(Color.white,opacity),4,seed);
            Streak(hot,Vector3.Lerp(basePoint,tip,.14f),Vector3.Lerp(basePoint,tip,.68f),
                width*.47f,Fade(Gold,opacity*.67f));
        }

        void DrawFire(float dt){
            float gain=Settings.Current.skillFlame;
            if(dt>0&&windFrame!=Time.frameCount)windCount=0;
            for(int i=0;i<windCount&&gain>0;i++){
                ref var w=ref wake[i];
                var a=w.tip+w.axis*(.054f*w.size);
                float scale=w.size*(.91f+.075f*Sin(now*31+w.seed*18)+.09f*gain);
                var tail=a-w.axis*(1.52f*scale)+Vector3.up*(.165f*scale);
                var cross=Vector3.Cross(w.axis,sight).normalized;
                Tongue(a,tail,.236f*scale,w.seed,gain*.94f);
                for(int j=1;j<level;j++){
                    float sign=j==1?1:-1;
                    var b=tail+cross*(sign*.184f*scale);
                    Tongue(a-w.axis*.21f*scale,b,.14f*scale,w.seed+j,gain*.82f);
                }
                Halo(w.tip,.49f*scale,Fade(Red,gain*.66f));
                Halo(w.tip,.137f*scale,Fade(Cream,gain*.86f));
                var end=tail-w.axis*scale*.51f;
                Streak(hot,a,end,.13f*scale,Fade(Red,gain*.87f));
                for(int j=0;j<level*2;j++){
                    float t=Repeat(now*2.9f+w.seed+.618034f*j,1);
                    var p=Vector3.Lerp(a,end,t)+cross*(t*.26f*scale*Sin(j*12.98f+w.seed*42));
                    Streak(hot,p,p-w.axis*.126f*scale,.047f*scale,Fade(Honey,(1-t)*gain));
                }
            }
            for(int i=brands-1;i>=0;i--){
                ref var f=ref fires[i];
                float t=(now-f.time)/f.span;
                if(t>=1||gain<=0){fires[i]=fires[--brands];continue;}
                float fade=1-SmoothStep(0,1,InverseLerp(.17f,1,t));
                float size=f.size*(.71f+.34f*Sin(PI*t)+.22f*fade);
                var basePoint=f.start-f.axis*(.078f+.127f*t);
                Halo(basePoint+Vector3.up*.29f*size,1.22f*size,Fade(Red,fade*gain*.64f));
                for(int j=level*2;j>=0;j--){
                    float a=j*2.39996f+f.seed*34;
                    var radial=FieldMesh.Radial(a);
                    float range=j==0?0:size*(.19f+.23f*t);
                    var p=basePoint+radial*range+Vector3.up*(.086f*size*Sin(a+now*5));
                    float height=size*(j==0?1.67f:1.10f+.34f*Sin(a+now*18))*(.36f+.64f*fade);
                    var tip=p+(Vector3.up+.29f*radial-.19f*f.axis)*height;
                    if(Abs(Vector3.Dot(sight,Vector3.up))>.88f)tip+=up*(.38f*height);
                    Tongue(p,tip,size*(j==0?.52f:.35f),f.seed+j*.317f,fade*gain*(j==0?.87f:.68f));
                }
                var root=basePoint+Vector3.up*(.117f*size);
                var span=right*(.71f*size);var rise=up*(.34f*size);
                solid.Quad(root-span-rise,root+span-rise,root+span+rise,root-span+rise,Fade(Red,.81f*fade*gain),1);
                Halo(root,.45f*size,Fade(Gold,fade*gain*.68f));
            }
        }
    }
}
