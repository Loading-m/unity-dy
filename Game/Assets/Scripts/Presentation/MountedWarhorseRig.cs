using System;
using UnityEngine;
using static UnityEngine.Mathf;

namespace Fenghuo.Game.Presentation
{
    // All imported joints retain their own rest orientations, even if the FBX
    // includes a scaled armature or rolls the four limb chains differently.
    // Local forward +Z, up +Y, ground 0. One unit is a metre.
    public sealed class MountedWarhorseRig : MonoBehaviour
    {
        [Serializable]
        public sealed class Leg
        {
            public Transform top,joint,lower,hoof;
            public Vector3 sole;
            [NonSerialized] Quaternion upperBind,midBind,lowerBind,hoofBind;
            [NonSerialized] Vector3 a,b,distal,heel,topRest,kneePlane,toe,ankle;
            [NonSerialized] Quaternion lowerRotation,toeRotation;
            [NonSerialized] bool support;
            [NonSerialized] Vector3 plantedAt,loaded,carry;
            [NonSerialized] float limbPhase,airStart,settle,lastSweep;
            [NonSerialized] Vector3 lastSole;
            [NonSerialized] Vector3 settleFrom;
            public float ShoulderTravel {get;private set;}
            [NonSerialized] float lengthA,lengthB;
            [NonSerialized] bool hind;
            public Vector3 Contact=>hoof?hoof.TransformPoint(heel):lower.TransformPoint(heel);
            public float PlantError {get;private set;}
            internal bool Planted=>support;

            internal void Init(Transform frame,bool rear)
            {
                hind=rear;
                if(!top||!joint||!lower||!joint.IsChildOf(top)||!lower.IsChildOf(joint) ||
                   (hoof&&!hoof.IsChildOf(lower)))throw new InvalidOperationException("Invalid horse limb order");
                var q=Quaternion.Inverse(frame.rotation);
                upperBind=q*top.rotation;
                midBind=q*joint.rotation;
                lowerBind=q*lower.rotation;
                if(hoof)hoofBind=q*hoof.rotation;
                topRest=frame.InverseTransformPoint(top.position);
                a=frame.InverseTransformVector(joint.position-top.position);
                b=frame.InverseTransformVector(lower.position-joint.position);
                lengthA=a.magnitude;lengthB=b.magnitude;
                if(lengthA<.045f||lengthB<.045f)throw new InvalidOperationException("Short horse joint "+joint.name);
                distal=sole-frame.InverseTransformPoint(lower.position);
                if(hoof)toe=sole-frame.InverseTransformPoint(hoof.position);
                heel=(hoof?hoof:lower).InverseTransformPoint(frame.TransformPoint(sole));
                var bend=Vector3.ProjectOnPlane(a,a+b);
                kneePlane=bend.sqrMagnitude>.002f?bend.normalized:Vector3.forward;
                // The carpus and stifle close toward the chest, the hock sits
                // behind the stifle. Avoid nearly straight joints inverting.
                kneePlane=Vector3.Lerp(Vector3.forward,kneePlane,.18f).normalized;
            }

            float Advance(Transform frame,in Pace gait,float contactPhase,bool reset)
            {
                float target=Repeat(gait.cycle-contactPhase,1);
                float previousPhase=limbPhase;
                // Never reverse a leg when crossing a gait threshold. Each limb
                // catches up with the new lead over several footfalls.
                if(reset||gait.amount<.004f)limbPhase=target;
                else if(gait.advance>0){
                    float predicted=Repeat(limbPhase+gait.advance,1);
                    float error=Repeat(target-predicted+.5f,1)-.5f;
                    limbPhase=Repeat(predicted+gait.advance*Clamp(error*3.4f,-.33f,.32f),1);
                }
                float t=limbPhase;
                // Commit to the current flight once the shoe leaves the track.
                // A deceleration lengthens the *next* contact window. It must not
                // snap a swinging hoof back into the previous one.
                if(reset||gait.amount<.004f||t<previousPhase){
                    airStart=0;
                    carry=Vector3.zero;
                }
                if(airStart==0&&t>=gait.stance)
                    airStart=reset||t<previousPhase?gait.stance:Max(gait.stance,previousPhase);
                if(airStart==0&&support&&!reset&&gait.advance>0){
                    var here=frame.InverseTransformPoint(plantedAt);
                    var reachXZ=here-topRest;
                    reachXZ.y=0;
                    float length=hind?.487f:.462f;
                    bool stretching=reachXZ.sqrMagnitude>length*length&&Vector3.Dot(reachXZ,here-loaded)>0;
                    bool crossing=here.x*Sign(sole.x)<.103f&&(here.x-loaded.x)*Sign(sole.x)<0;
                    if(stretching||crossing)airStart=Lerp(previousPhase,t,.46f);
                }
                float stance=airStart>0?airStart:gait.stance;
                return Clamp01((t-stance)/(1-stance));
            }

            Vector3 Footing(Transform frame,in Pace gait,Vector3 goal,Vector2 track,
                            float rear,float drop,float paw,float sweep,float sign,bool reset)
            {
                if(drop>0){
                    support=false;
                    carry=Vector3.zero;
                    settle=lastSweep=0;
                    return goal;
                }
                float size=Max(.0001f,frame.localScale.x);
                float height=frame.position.y+goal.y*size;
                bool stanceNow=airStart==0&&rear<.001f&&gait.amount>.10f&&paw<.001f;
                if(reset){support=false;carry=Vector3.zero;settle=0;}
                // Shift each last planted hoof into its relaxed stance
                // over a small step rather than teleporting back at rest.
                if(support&&!stanceNow&&(airStart==0||gait.amount<.14f||rear>0)){
                    settleFrom=frame.InverseTransformPoint(plantedAt);
                    settle=1;
                    carry=Vector3.zero;
                }else settle=Max(0,settle-gait.elapsed*(hind?4.9f:5.55f));
                if(settle>0){
                    float weight=SmoothStep(0,1,settle);
                    goal=Vector3.Lerp(goal,settleFrom,weight);
                    if(rear<=0)height=Lerp(height,frame.position.y,weight)
                        +size*Min(.053f,(settleFrom-sole).magnitude*.17f)*4*weight*(1-weight);
                    stanceNow=false;
                }else if(!stanceNow){
                    if(support&&airStart>0){
                        // Evaluate the outgoing tangent from this shoe's
                        // anchor and add only the cubic flight increment.
                        var drift=new Vector3(track.x*.86f,0,track.y)*(gait.stride*(1-rear)*sweep);
                        carry=frame.InverseTransformPoint(plantedAt)-goal+drift;
                    }
                    if(gait.amount<.15f||rear>0)
                        carry=Vector3.MoveTowards(carry,Vector3.zero,gait.elapsed*2.25f);
                    goal+=carry*(1-sweep);
                }
                if(!stanceNow||!support){
                    // Forelegs and hindlegs need a clear track of their
                    // own during a turn, with a soft stop at the midline.
                    float depth=goal.x*sign-.067f;
                    goal.x=sign*(.067f+.5f*(depth+Sqrt(depth*depth+.000324f)));
                    var world=frame.TransformPoint(goal);
                    world.y=stanceNow?frame.position.y:height;
                    // Land from the actual last point in space. A reversal
                    // during descent cannot move the landing point faster
                    // than the remaining arc of this stride.
                    if(!reset&&lastSweep>.62f&&rear<=0&&settle==0){
                        float fraction=(sweep<lastSweep?1:sweep)-lastSweep;
                        float finish=Lerp(3.7f,.22f,SmoothStep(0,1,InverseLerp(.10f,.97f,gait.amount)));
                        float limit=size*(gait.stride*1.38f*fraction+gait.elapsed*finish);
                        lastSole.y=world.y;
                        world=Vector3.MoveTowards(lastSole,world,limit);
                    }
                    lastSole=world;
                    if(stanceNow)plantedAt=world;
                    else goal=frame.InverseTransformPoint(world);
                }
                if(stanceNow)goal=loaded=frame.InverseTransformPoint(plantedAt);
                lastSweep=sweep;
                support=stanceNow;
                return goal;
            }

            // A support hoof has zero ground velocity. During swing the cubic
            // adds one stride and returns to zero velocity at both endpoints.
            internal void Place(Transform frame,Transform trunk,in Pace gait,float contactPhase,
                                float rear,float drop,float idle,bool reset)
            {
                float swing=Advance(frame,in gait,contactPhase,reset);
                float arc=Sin(PI*swing);
                float lift=arc*arc*(1+.20f*Sin(2*PI*swing));
                float sweep=SmoothStep(0,1,swing);
                float push=gait.stance*.5f-limbPhase+sweep;
                float ground=gait.amount*(1-rear)*(1-drop);
                float sign=Sign(sole.x);
                float travel=push*gait.stride*(1-rear);
                // Each corner of the barrel traces a different arc during a
                // pivot. Feed the angular component into the foot's own track.
                var track=Vector2.ClampMagnitude(gait.axis+new Vector2(topRest.z,-topRest.x)*gait.turning,1.08f);
                var goal=sole;
                // The source horse stands with the hind pair offset. Centre
                // the track on each hip when moving, preserve the pose at rest.
                goal.z+=ground*(topRest.z-sole.z)*.84f+track.y*travel;
                goal.x+=track.x*travel*.86f+sign*lift*.041f*ground;
                goal.y+=lift*ground*(hind?gait.hindLift:gait.foreLift);
                float paw=Max(0,idle)*(1-SmoothStep(0,1,Clamp01(gait.amount*5)))*(1-rear);
                paw=paw*paw;
                goal.y+=hind?.016f*paw:.075f*paw+.89f*rear;
                goal.z+=hind?.045f*rear:.046f*paw+.16f*rear;
                goal=Footing(frame,in gait,goal,track,rear,drop,paw,sweep,sign,reset);
                goal=Vector3.Lerp(goal,new Vector3(sole.x*.6f,.23f+.12f*sign,
                    sole.z+(hind?.23f:.26f)+.18f*sign),drop);

                // The scapula slides a little along the trunk. Move the pivot
                // locally, never compress the whole horse to satisfy one ankle.
                var pivot=frame.InverseTransformPoint(trunk.TransformPoint(topRest));
                var glide=(goal-pivot).z*ground*(hind?.042f:.14f);
                pivot.z+=glide;
                var delta=goal-pivot;
                var rest=sole-topRest;
                float normal=Atan2(-delta.z,-delta.y);
                float bindAxis=Atan2(-rest.z,-rest.y);
                float align=Atan2(-distal.z,-distal.y);
                float reach=normal-Lerp(bindAxis,align,hind?.78f*ground:.27f*ground);
                float fold=hind?-11:31;
                float pitch=Clamp(reach*Rad2Deg,-47,48)+ground*lift*fold
                    +rear*(hind?-5:38)+drop*(hind?-32:41);
                lowerRotation=Quaternion.Euler(pitch,0,track.x*ground*push*42);
                toeRotation=Quaternion.Euler((hind?29:45)*ground*lift+(hind?0:36)*rear+32*drop,0,0);
                ankle=goal-lowerRotation*distal;
                if(hoof)ankle+=lowerRotation*toe-toeRotation*toe;
                float span=lengthA+lengthB;
                var line=ankle-pivot;
                float need=line.magnitude-(span-.011f);
                float release=.5f*(need+Sqrt(need*need+.000256f));
                ShoulderTravel=Min(hind?.064f:.096f,release)*((1-rear)*(1-drop));
                pivot+=line.normalized*ShoulderTravel;
                top.position=frame.TransformPoint(pivot);
                Solve(frame);
            }

            internal void Solve(Transform frame)
            {
                var pivot=frame.InverseTransformPoint(top.position);
                var line=ankle-pivot;
                float distance=Clamp(line.magnitude,Abs(lengthA-lengthB)+.002f,lengthA+lengthB-.0003f);
                var axis=line.sqrMagnitude>1e-8f?line.normalized:Vector3.down;
                var pole=Vector3.ProjectOnPlane(kneePlane,axis);
                if(pole.sqrMagnitude<.0001f)pole=Vector3.ProjectOnPlane(Vector3.up,axis);
                float along=(lengthA*lengthA-lengthB*lengthB+distance*distance)/(2*distance);
                var elbow=axis*along+pole.normalized*Sqrt(Max(0,lengthA*lengthA-along*along));
                var basis=frame.rotation;
                top.rotation=basis*Quaternion.FromToRotation(a,elbow)*upperBind;
                joint.rotation=basis*Quaternion.FromToRotation(b,axis*distance-elbow)*midBind;
                lower.rotation=basis*lowerRotation*lowerBind;
                if(hoof)hoof.rotation=basis*toeRotation*hoofBind;
                PlantError=support?Abs(Contact.y-frame.position.y)/Max(.0001f,frame.localScale.x):0;
            }
        }

        [Header("战马 · 骨骼和四蹄")]
        public Transform barrel,neck,head,tail;
        public Leg frontLeft=new(),frontRight=new(),hindLeft=new(),hindRight=new();
        [Header("战马 · 鞍座、嚼子、脚镫 · 米")]
        public Vector3 saddle;
        [InspectorName("鞍面到骨盆高度"),Range(.04f,.25f)]public float seatRise=.137f;
        public Vector3 leftBit,rightBit,leftAnkle,rightAnkle;
        [Header("跑动与转身")]
        [InspectorName("疾驰步幅"),Range(2.3f,4.55f)]public float gallopStride=3.40f;
        [InspectorName("慢行步幅"),Range(.7f,2.25f)]public float walkingStride=1.37f;
        [InspectorName("扬蹄抬身角度"),Range(12f,35f)]public float rearPitch=23;
        [InspectorName("侧转摆头角度"),Range(0,22)]public float turnDegrees=13;
        [InspectorName("侧倒后离地高度"),Range(.24f,.66f)]public float sideHeight=.415f;

        public Matrix4x4 Saddle {get;private set;}
        public Vector3 LeftBit=>head.TransformPoint(bitL);
        public Vector3 RightBit=>head.TransformPoint(bitR);
        public Vector3 LeftAnkle=>barrel.TransformPoint(leftAnkle);
        public Vector3 RightAnkle=>barrel.TransformPoint(rightAnkle);
        public float PelvisHeight=>saddle.y+seatRise;
        public float SeatDepth=>saddle.z;
        public float Beat {get;private set;}
        public float Breath {get;private set;}
        public float MaxFootError=>Max(Max(frontLeft.PlantError,frontRight.PlantError),Max(hindLeft.PlantError,hindRight.PlantError));

        internal struct Pace {
            public float cycle,advance,amount,stride,stance,foreLift,hindLift,turning,elapsed;
            public Vector2 axis;
        }
        float filteredSpeed,acceleration,stepBlend,stepVelocity,softLean,leanRate;
        float load,loadRate,turning,bodySpeed,bodyAcceleration,heave;
        Vector2 axis=Vector2.up;
        public float Suspension {get;private set;}
        public float Collection {get;private set;}
        public float StridePhase=>cycle;
        public int SupportMask=>(frontLeft.Planted?1:0)|(frontRight.Planted?2:0)|
            (hindLeft.Planted?4:0)|(hindRight.Planted?8:0);
        Vector3 bitL,bitR,previous;
        Quaternion neckBase,headBase,tailBase;
        float cycle,offset,previousYaw,turn;
        bool ready,active;

        // Tripo V01 has one skinned surface and one atlas for the horse, leather
        // and armour. Copy the neutral coordinates once so that a coat boundary
        // follows the skin through rearing, galloping, and falling.
        static Mesh coatSource,coatMesh;
        static Material originalArmour,coatArmour;
        static int coatUsers;
        bool usesCoat;
        SkinnedMeshRenderer[] skins;
        MaterialPropertyBlock coatBlock;
        internal float Departure {get; private set;}

        // Each mount owns its block. Never fade a shared coat or lose its
        // colour and faction when the reins pass to the withdrawal animation.
        internal void Withdraw(float amount)
        {
            amount=Clamp01(amount);
            if(amount<=Departure||!ready)return;
            Departure=amount;
            coatBlock.SetFloat("_Withdraw",amount);
            foreach(var skin in skins)if(skin)skin.SetPropertyBlock(coatBlock);
        }

        void PrepareCoat(SkinnedMeshRenderer skin)
        {
            var source=skin.sharedMesh;
            var armour=skin.sharedMaterial;
            if(usesCoat||!source||!source.isReadable||!armour||
               skin.name!="WarhorseSkin"||armour.name!="WarhorseArmour")return;
            if(!coatMesh){
                var shader=Resources.Load<Shader>("Siege/WarhorseCoat");
                if(!shader||!shader.isSupported){
                    Debug.LogWarning("[Warhorse] Coat shader unavailable. Keeping original tack and coat.");
                    return;
                }
                var intoRig=transform.worldToLocalMatrix*skin.transform.localToWorldMatrix;
                var rest=source.vertices;
                for(int i=0;i<rest.Length;i++)rest[i]=intoRig.MultiplyPoint3x4(rest[i]);
                coatSource=source;
                originalArmour=armour;
                coatMesh=Instantiate(source);
                coatMesh.name="Warhorse · rest coordinates";
                coatMesh.SetUVs(2,rest);
                coatArmour=new Material(shader){name="Warhorse · commander"};
                coatArmour.CopyPropertiesFromMaterial(armour);
            }
            if(source!=coatSource||armour!=originalArmour)return;
            skin.sharedMesh=coatMesh;
            skin.sharedMaterial=coatArmour;
            usesCoat=true;
            coatUsers++;
        }

        void OnDestroy()
        {
            if(!usesCoat||--coatUsers>0)return;
            Destroy(coatArmour);
            Destroy(coatMesh);
            coatArmour=originalArmour=null;
            coatMesh=coatSource=null;
        }

        // 0: imported coat. 1: frost grey. 2: dark bay.
        public void Bind(Color team,int serial,int coat=0)
        {
            if(ready)return;
            if(!barrel||!head||!neck)throw new InvalidOperationException("Missing horse trunk or head");
            frontLeft.Init(transform,false);frontRight.Init(transform,false);
            hindLeft.Init(transform,true);hindRight.Init(transform,true);
            neckBase=Quaternion.Inverse(barrel.rotation)*neck.rotation;
            headBase=Quaternion.Inverse(barrel.rotation)*head.rotation;
            if(tail)tailBase=Quaternion.Inverse(barrel.rotation)*tail.rotation;
            bitL=head.InverseTransformPoint(transform.TransformPoint(leftBit));
            bitR=head.InverseTransformPoint(transform.TransformPoint(rightBit));
            offset=serial*1.183f;
            cycle=Repeat(serial*.213f,1);
            coatBlock=new MaterialPropertyBlock();
            coatBlock.SetColor("_Team",team);
            coatBlock.SetFloat("_Withdraw",0);
            if(coat==1||coat==2)coatBlock.SetFloat("_Coat",coat);
            skins=GetComponentsInChildren<SkinnedMeshRenderer>(true);
            foreach(var skin in skins){
                if(coat==1||coat==2)PrepareCoat(skin);
                skin.SetPropertyBlock(coatBlock);
            }
            ready=true;
        }

        public void Pose(Vector3 position,float yaw,float lean,float size,float clock,float dt,
                         float speed,float run,float rear,float fall,float heaveScale=1f)
        {
            if(!ready||size<1e-5f)throw new InvalidOperationException("Warhorse not bound or invalid size");
            if(!gameObject.activeSelf)gameObject.SetActive(true);
            var delta=(position-previous)/size;
            float move=delta.magnitude;
            float yawDelta=active?DeltaAngle(previousYaw,yaw):0;
            bool reset=!active||move>=2.5f;
            float desired=Clamp(heaveScale,.5f,1.35f);
            heave=reset?desired:Lerp(heave,desired,1-Exp(-dt*9));
            var yawOnly=Quaternion.Euler(0,yaw,0);
            float angle=yawDelta*Deg2Rad;
            // A turn on the spot still travels around the four foot tracks.
            float travel=Sqrt(move*move+.32f*angle*angle);
            if(reset){
                // A rider appears at a small visual scale. Do not interpret
                // that reveal as hundreds of metres per second of travel.
                bodySpeed=filteredSpeed=Min(12f,Abs(speed)/Max(size,.5f));
                bodyAcceleration=0;
                turn=turning=acceleration=stepVelocity=leanRate=0;
                softLean=lean;
                axis=Vector2.up;
                stepBlend=run;
            }else if(dt>0&&fall<=0){
                var observed=Min(12f,travel/dt);
                filteredSpeed=SmoothDamp(filteredSpeed,observed,ref acceleration,.155f,15f,dt);
                bodySpeed=SmoothDamp(bodySpeed,filteredSpeed,ref bodyAcceleration,.116f,15f,dt);
                stepBlend=SmoothDamp(stepBlend,run,ref stepVelocity,.092f,8f,dt);
                softLean=SmoothDamp(softLean,lean,ref leanRate,.11f,95f,dt);
                turn=Lerp(turn,Clamp(yawDelta/(dt*124f),-1,1),1-Exp(-dt*7));
                if(travel>.0001f){
                    var local=Quaternion.Inverse(yawOnly)*delta;
                    float follow=(1-Exp(-dt*12))*InverseLerp(.025f,.87f,travel/dt);
                    axis=Vector2.Lerp(axis,new Vector2(local.x,local.z)/travel,follow);
                    turning=Lerp(turning,angle/travel,follow);
                }
            }
            float standing=1-fall;
            float gait=SmoothStep(0,1,InverseLerp(.035f,1.17f,filteredSpeed))*standing;
            float trot=SmoothStep(0,1,InverseLerp(1.35f,2.97f,filteredSpeed));
            float canter=SmoothStep(0,1,InverseLerp(3.4f,5.48f,filteredSpeed));
            float gallop=SmoothStep(0,1,InverseLerp(5.48f,8.2f,filteredSpeed));
            float stride=Lerp(walkingStride,gallopStride*.657f,trot);
            stride=Lerp(stride,gallopStride*(.914f+.32f*gallop),canter);
            float pivotStep=Clamp01(Abs(turning)*.565f+Abs(axis.x));
            stride*=Lerp(.43f,1,gait)*(1-.365f*pivotStep*pivotStep);
            float increment=0;
            if(!reset&&dt>0&&fall<=0){
                float advance=Lerp(filteredSpeed*dt,travel,.685f);
                increment=Min(2.19f*dt,advance/Max(.52f,stride));
                cycle=Repeat(cycle+increment,1);
            }
            previous=position;previousYaw=yaw;active=true;
            rear=Clamp01(rear)*standing;
            float c=cycle,phi=2*PI*c;
            float walk=1-SmoothStep(0,1,InverseLerp(1.35f,2.97f,bodySpeed));
            float bodyCanter=SmoothStep(0,1,InverseLerp(3.4f,5.48f,bodySpeed));
            float moving=gait*(1-rear);
            float trotLoad=(1-walk)*(1-bodyCanter);
            float rollBeat=Cos(phi+.61f);
            float lift=walk*.0115f*Sin(2*phi+.61f)-trotLoad*.016f*Cos(2*phi-2.16f)+bodyCanter*.024f*Cos(phi+.58f);
            Beat=Lerp(Sin(2*phi-.61f),Sin(phi+.31f),bodyCanter)*standing;
            Breath=Sin(clock*2.54f+offset)*standing;
            Collection=Lerp(Sin(2*phi-1.45f),Sin(phi-.61f),bodyCanter)*moving;
            // The rider takes part of the rise through the stirrups rather
            // than doubling the horse's oscillation with a second bounce.
            Suspension=(-walk*.009f*Sin(2*phi+.96f)+trotLoad*.016f*Cos(2*phi-1.65f)
                -bodyCanter*.016f*Cos(phi+.92f))*moving*heave;
            float bank=turn*standing;
            float running=stepBlend*standing;
            var roll=Quaternion.Euler(0,yaw,softLean*.53f*standing+89*fall);
            var axisPoint=new Vector3(0,1.20f,0);
            var shift=(axisPoint-roll*axisPoint)*fall+Vector3.up*((sideHeight-axisPoint.y)*fall);
            transform.SetPositionAndRotation(position+shift*size,roll);
            bool resetFeet=reset||Abs(size-transform.localScale.x)>.045f*size;
            transform.localScale=Vector3.one*size;
            var pivot=Vector3.Lerp(new Vector3(0,saddle.y*.73f,saddle.z),
                new Vector3(0,1.16f,(hindLeft.sole.z+hindRight.sole.z)*.5f),rear);
            float rock=(walk*.9f*Sin(2*phi)+trotLoad*.7f*Cos(2*phi)+bodyCanter*1.68f*Sin(phi-.87f))*moving*Lerp(1,heave,.5f);
            // The rib cage takes weight gradually, independently of the
            // lead foot. Avoid a second vertical bounce when changing gaits.
            float targetLoad=gait*(.057f+.016f*trot);
            if(reset){load=targetLoad;loadRate=0;}
            else if(dt>0)load=SmoothDamp(load,targetLoad,ref loadRate,.155f,1f,dt);
            float bounce=.006f*Breath*(1-.72f*gait)+moving*lift*heave-load*(1-rear)*standing;
            float sway=rollBeat*moving*(.015f+.005f*walk);
            barrel.localRotation=Quaternion.Euler(-rearPitch*rear+rock+.59f*Breath,
                1.3f*moving*Sin(phi),1.41f*moving*rollBeat-2.8f*bank);
            barrel.localPosition=pivot-barrel.localRotation*pivot+new Vector3(sway,bounce,-.019f*Collection);
            float nod=(walk*3.75f*Sin(2*phi-.89f)+trotLoad*2.15f*Sin(2*phi-.86f)+bodyCanter*4.28f*Sin(phi-.48f))*moving*Lerp(1,heave,.5f);
            neck.rotation=barrel.rotation*Quaternion.Euler(nod-10*rear+1.4f*Breath+13*fall,
                bank*turnDegrees*.65f-2.2f*rollBeat*moving,-rollBeat*moving)*neckBase;
            head.rotation=barrel.rotation*Quaternion.Euler(.55f*nod+1.68f*Collection-8*rear+1.85f*Breath+18*fall,
                bank*turnDegrees-1.7f*moving*Sin(phi-.35f),-1.14f*rollBeat*moving)*headBase;
            if(tail)tail.rotation=barrel.rotation*Quaternion.Euler(12f*running+4.4f*Collection+2.6f*Breath,
                -bank*11.4f,5.4f*running*Sin(phi-.89f))*tailBase;
            float idle=Sin(clock*3.35f+offset)*standing;
            var pace=new Pace{
                cycle=c,advance=increment,amount=gait,axis=axis,turning=turning,elapsed=dt,
                stride=stride*gait,
                stance=Min(Lerp(.616f,.385f,trot),.865f/Max(.5f,stride)),
                foreLift=.147f+.135f*trot+.106f*canter,
                hindLift=.119f+.119f*trot+.098f*canter
            };
            // Walk is four beats. Trot pairs diagonals, canter separates the
            // leading foreleg, gallop separates all four with a suspension.
            float lh=Lerp(.50f,.285f-.12f*gallop,canter);
            float rf=Lerp(Lerp(.25f,.50f,trot),.285f+.126f*gallop,canter);
            float lf=Lerp(Lerp(.75f,1,trot),.56f+.02f*gallop,canter);
            hindRight.Place(transform,barrel,in pace,0,rear,fall,idle,resetFeet);
            hindLeft.Place(transform,barrel,in pace,lh,rear,fall,-idle,resetFeet);
            frontRight.Place(transform,barrel,in pace,rf,rear,fall,-idle,resetFeet);
            frontLeft.Place(transform,barrel,in pace,lf,rear,fall,idle,resetFeet);
            Saddle=barrel.localToWorldMatrix*Matrix4x4.Translate(saddle+Vector3.up*seatRise);
        }

        // Shared with the equipment check. Pelvis and stirrups counter the
        // saddle's rise, the torso follows it, then the grip IK runs last.
        public Matrix4x4 SeatedPose(float run,float rear,float thrust)
        {
            var offset=new Vector3(.009f*Collection,.021f*run+.42f*Suspension,
                .02f*Max(0,thrust)-.018f*Collection);
            var angle=Quaternion.Euler(7f*run+7f*thrust+12f*rear-2.46f*Collection,
                -4f*thrust+1.09f*Collection,-2.5f*thrust);
            return Saddle*Matrix4x4.TRS(offset,angle,Vector3.one);
        }

        public void Release()
        {
            gameObject.SetActive(false);
            Destroy(gameObject);
        }
    }
}
