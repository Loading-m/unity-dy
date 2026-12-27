using UnityEngine;
using Settings = Fenghuo.Game.Core.BattleSettings;
using static UnityEngine.Mathf;

namespace Fenghuo.Game.Presentation
{
    // Particles share the two existing transparent batches. There are no
    // per-contact GameObjects, lights, rigidbodies, timers or audio sources.
    internal sealed partial class CombatFeedback
    {
        enum Part : byte { Glint, Spark, Flake, Coal, Earth }
        struct Speck {
            public Part kind;
            public Vector3 start,velocity;
            public float time,span,radius,seed,floor,gravity,bounce,opacity;
        }
        readonly Speck[] pieces=new Speck[1056];
        int count,replace;
        uint stream=0x8f486a5d;
        float now;
        int level=3;
        readonly FieldMesh solid,hot;
        Vector3 right,up,eye,sight;
        float pixelSlope;
        static readonly int ImpactClock=Shader.PropertyToID("_ImpactClock");
        static readonly Color Gold=new(1,.57f,.084f),Honey=new(1,.83f,.36f);
        static readonly Color Copper=new(.89f,.355f,.08f),Cream=new(1,.99f,.79f);

        internal CombatFeedback(FieldMesh alpha,FieldMesh additive){solid=alpha;hot=additive;}
        internal int Quality {
            set{
                level=Clamp(value,1,3);
                count=Min(count,352*level);
                plumes=Min(plumes,56*level);
                brands=Min(brands,16*level);
            }
        }
        internal int ActiveCount=>count+plumes+brands;
        internal void Clear(){
            count=replace=plumes=brands=windCount=cloudSlot=fireSlot=0;
            now=0;stream=0x8f486a5d;windFrame=-1;
        }

        // Separate, reproducible stream. Rendering can never change targets,
        // guard chance, projectile trajectory, the next swing or match outcome.
        float Unit(){
            stream^=stream<<13;stream^=stream>>17;stream^=stream<<5;
            return (stream>>8)*(1f/16777216f);
        }
        float Between(float a,float b)=>a+(b-a)*Unit();
        static Vector3 Flat(Vector3 d){
            d.y=0;
            return d.sqrMagnitude>.00001f?d.normalized:Vector3.forward;
        }
        static Vector3 Across(Vector3 d)=>new(d.z,0,-d.x);
        static Color Fade(Color color,float a){color.a=Clamp01(a);return color;}

        void Scatter(Part kind,Vector3 origin,Vector3 velocity,float floor,
            float span,float size,float alpha,float gravity){
            int limit=level*352;
            int slot=count<limit?count++:replace++%limit;
            // Solve the plane crossing analytically so a slow frame cannot skip
            // the sole bounce or leave a glint suspended below the bridge.
            float bounce=span+1;
            if(gravity>0){
                float dy=Max(0,origin.y-floor);
                bounce=(velocity.y+Sqrt(velocity.y*velocity.y+2*gravity*dy))/gravity;
            }
            pieces[slot]=new Speck{kind=kind,start=origin,velocity=velocity,time=now,
                span=span,seed=Unit(),floor=floor,radius=size,opacity=alpha,gravity=gravity,bounce=bounce};
        }

        // kind: blade/pike, arrow, lance, rampart load (the battle's Strike codes).
        internal void Contact(Vector3 p,Vector3 sweep,Vector3 incoming,float floor,bool block,int kind,bool fire){
            var cfg=Settings.Current;
            Vector3 axis=Flat(incoming);
            var face=Across(axis);
            bool arrow=kind==1,mounted=kind==2;
            float scale=mounted?1.23f:arrow?.75f:kind==3?1.13f:1;
            float flash=cfg.clashSparks;
            // Follow the incident edge on a parry. A thrust with no transverse
            // speed spits a fan either way along the rim of the defending shield.
            float side=Vector3.Dot(sweep.normalized,face);
            float lift=Clamp(sweep.normalized.y,-.72f,.87f);
            if(flash>.001f){
                float power=scale*(block?1:.7f);
                Scatter(Part.Glint,p,face+axis*side,floor,block?.133f:.089f,
                    (.57f+.12f*Unit())*power,Min(1,flash)*(block?1:.81f),0);
                int sparks=CeilToInt((block?6+3*level:2+level)*flash*scale);
                for(int i=0;i<sparks;i++){
                    float sign=(i%3==0?-1:1)*(side<0?-1:1);
                    float lateral=sign*Between(.8f,4.75f)+side*1.38f;
                    float rise=Between(-1.64f,4.58f)+lift*.84f;
                    var v=face*lateral+axis*Between(-2.9f,1.48f)+Vector3.up*rise;
                    float r=Between(.029f,.063f)*power;
                    Scatter(Part.Spark,p,v*power,floor+.014f,Between(.17f,.385f)*(.82f+.18f*power),
                        r,Min(1,flash),13.1f);
                }
            }
            if(!block&&cfg.armourChips>.001f){
                int flakes=CeilToInt((2+level)*cfg.armourChips*scale);
                for(int i=0;i<flakes;i++){
                    float s=i%2==0?-1:1;
                    var v=face*(s*Between(.72f,2.79f)+side*.56f)+axis*Between(-2.37f,.96f)
                        +Vector3.up*Between(.8f,3.31f);
                    Scatter(Part.Flake,p,v*scale,floor+.024f,Between(.68f,.94f),
                        Between(.042f,.088f)*scale,Min(1,cfg.armourChips),14.2f);
                }
            }
            if(fire)Ignite(p,axis,block?.75f:scale);
        }

        void Halo(Vector3 p,float radius,Color color){
            var x=right*radius;var y=up*radius;
            hot.Quad(p-x-y,p+x-y,p+x+y,p-x+y,color,1);
        }
        void Streak(FieldMesh layer,Vector3 head,Vector3 end,float width,Color color,float taper=.09f){
            var n=Vector3.Cross(end-head,sight);
            if(n.sqrMagnitude<1e-9f)return;
            n=n.normalized*(width*.5f);
            layer.Quad(head-n,head+n,end+n*taper,end-n*taper,color,5);
        }

        void DrawFlash(in Speck s,float t,float px){
            float fade=(1-t)*(1-t)*s.opacity;
            float r=Max(9*px,s.radius)*(.77f+.37f*t);
            var p=s.start-sight*.057f;
            Halo(p,r,Fade(Gold,fade*.88f));
            Halo(p,r*.46f,Fade(Cream,fade));
            Vector3 along=Vector3.ProjectOnPlane(s.velocity,sight).normalized;
            Vector3 cross=Vector3.Cross(along,sight);
            float angle=(s.seed-.5f)*.9f;
            along=along*Cos(angle)+cross*Sin(angle);
            cross=Vector3.Cross(along,sight);
            for(int j=0;j<4;j++){
                var ray=(j%2==0?along:cross)*(j<2?1:-1);
                Streak(hot,p,p+ray*(r*(j%2==0?1.07f:.49f)),Max(px*3,.072f),Fade(Honey,fade));
            }
        }

        void DrawChip(in Speck s,Vector3 p,float age,float t,float px,float alpha){
            // Fold the small lozenge down its spine. The edge catches sunlight
            // independently of its dull steel / bronze back as it tumbles.
            float spin=Min(age,s.bounce+.095f)*(11+s.seed*15)+s.seed*21;
            float r=Max(s.radius,px*1.95f)*(1-.36f*t);
            var a=FieldMesh.Radial(s.seed*34);
            var b=Across(a);
            var u=(a*Cos(spin)+Vector3.up*Sin(spin))*r;
            var v=(b*Cos(spin*.71f)+Vector3.Cross(u/r,b)*Sin(spin*.71f))*r;
            var n=Vector3.Cross(u,v).normalized;
            float sheen=Abs(Vector3.Dot(n,new Vector3(-.51f,.77f,-.38f)));
            float glint=Pow(Abs(Vector3.Dot(n,(new Vector3(-.43f,.8f,-.35f)-sight).normalized)),14);
            bool bronze=s.seed<.55f;
            Color face=Color.Lerp(bronze?new Color(.29f,.14f,.044f):new Color(.112f,.15f,.205f),
                bronze?new Color(.92f,.66f,.29f):new Color(.76f,.79f,.82f),sheen);
            var head=p+u*.91f;
            var tail=p-u*.93f-v*.09f;
            var l=p+v*.54f+u*.26f;
            var rr=p-v*.65f-u*.12f;
            float opacity=alpha*s.opacity;
            solid.Facet(head,tail,l,Fade(Color.Lerp(face,Cream,glint),opacity));
            solid.Facet(head,rr,tail,Fade(face*.47f,opacity));
            solid.Facet(head,l,Vector3.Lerp(p,l,.45f),Fade(bronze?Honey:Cream,opacity));
            if(glint>.28f||t<.16f)Halo(head,r*2.14f,Fade(Honey,opacity*Max(glint,.81f-t*5)));
        }

        void DrawPieces(){
            for(int i=count-1;i>=0;i--){
                ref var s=ref pieces[i];
                float age=now-s.time,t=age/s.span;
                if(t>=1){pieces[i]=pieces[--count];continue;}
                // Keep the initial glint sharp: the particles are staggered
                // across the first shutter interval instead of all blooming at p.
                if(s.kind==Part.Spark||s.kind==Part.Coal)age+=.009f+s.seed*.018f;
                float flight=Min(age,s.bounce);
                var p=s.start+s.velocity*flight-Vector3.up*(.5f*s.gravity*flight*flight);
                var v=s.velocity-Vector3.up*(s.gravity*flight);
                if(age>s.bounce){
                    float after=age-s.bounce;
                    float rise=-v.y*.22f;
                    float dt=Min(after,2*rise/s.gravity);
                    v=new Vector3(v.x*.36f,rise,v.z*.36f);
                    p+=v*dt-Vector3.up*(.5f*s.gravity*dt*dt);
                    v.y-=s.gravity*dt;
                    p.y=Max(s.floor,p.y);
                }
                float d=Vector3.Dot(p-eye,sight);
                if(d<=0)continue;
                float px=Min(.048f,pixelSlope*d);
                float fade=1-SmoothStep(0,1,InverseLerp(.57f,1,t));
                if(s.kind==Part.Glint){DrawFlash(in s,t,px);continue;}
                if(s.kind==Part.Flake){DrawChip(in s,p,age,t,px,fade);continue;}
                if(s.kind==Part.Earth){
                    var tip=p+v.normalized*s.radius;
                    solid.Facet(p-right*s.radius*.48f,tip,p+right*s.radius*.63f,Fade(new Color(.33f,.177f,.076f),s.opacity*fade));
                    continue;
                }
                bool coal=s.kind==Part.Coal;
                float a=fade*s.opacity*SmoothStep(.12f,1,Clamp01(age*21));
                float size=Max(s.radius,px*(coal?1.9f:1.62f))*(1-.47f*t);
                var tail=p-v*Min(.026f+(.061f-.035f*t)*s.seed,age*.95f);
                var c=Color.Lerp(coal?Copper:Gold,coal?Gold:Cream,1-t);
                Streak(hot,p,tail,size*1.89f,Fade(c,a));
                Halo(p,size*1.12f,Fade(c,a*.83f));
                if(level>=2)Halo(p,size*2.65f,Fade(coal?Copper:Gold,a*.38f));
            }
        }

        internal void Render(Camera camera,float dt){
            if(!camera){Clear();return;}
            var tr=camera.transform;
            right=tr.right;up=tr.up;eye=tr.position;sight=tr.forward;
            pixelSlope=2*Tan(camera.fieldOfView*Deg2Rad*.5f)/Max(360,camera.pixelHeight);
            Shader.SetGlobalFloat(ImpactClock,now);
            DrawPlumes();
            DrawPieces();
            DrawFire(dt);
            now+=dt;
        }
    }
}
