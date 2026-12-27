using System;
using UnityEngine;
using static UnityEngine.Mathf;

namespace Fenghuo.Game.Presentation
{
    // A dressed, unarmed biped shared by the commander and escort riders.
    // All targets are in metres in the animated saddle frame, independent of
    // the FBX's centimetres, bone roll, root wrapper and A/T reference pose.
    public sealed class MountedBodyRig : MonoBehaviour
    {
        // A stable, non-personal identity survives prefab naming and cloning.
        // Used only for exercise logs and the editor's cross-country checks.
        [HideInInspector] public string outfitId;
        [Header("骑兵与主将 · 人体与鞍座")]
        public Transform pelvis, spine, chest, head, weaponClavicle;
        [Serializable]
        public class Side
        {
            public Transform shoulder, elbow, wrist, hip, knee, ankle;
            [InspectorName("握心相对手腕的偏移（绑定姿态，米）")] public Vector3 palm;
            [NonSerialized] internal Chain arm, leg;
            [NonSerialized] internal Quaternion gripBasis;
        }
        public Side left = new(), right = new();
        [InspectorName("鞍座偏移（米）")] public Vector3 seat;
        [InspectorName("马镫（横、高、前）")] public Vector3 stirrup = new(.446f,-.69f,.048f);
        [InspectorName("持缰手（横、高、前）")] public Vector3 reins = new(-.14f,.21f,.31f);
        [InspectorName("披风背部采样网格")] public Mesh cloakSurface;
        [InspectorName("领口高度微调（米）"),Range(-.1f,.1f)] public float collarLift;
        [InspectorName("靴底接地微调（米）"), Range(-.075f,.075f)] public float soleCorrection;
        [InspectorName("靴底俯仰微调（度）"), Range(-18f,18f)] public float bootPitchCorrection;
        [InspectorName("靴尖距离微调（米）"), Range(-.12f,.12f)] public float toeCorrection;
        [InspectorName("鞋跟距离微调（米）"), Range(-.05f,.11f)] public float heelCorrection;
        float BootPitch => -7.39f + bootPitchCorrection;
        public Vector3 PalmWorld => right.wrist.TransformPoint(wristSocket);
        public Vector3 ReinWorld => left.wrist.TransformPoint(reinSocket);
        public float GripError { get; private set; }
        public float ReachCorrection { get; private set; }
        public Matrix4x4 Torso { get; private set; }
        Quaternion spineRest, headRest, chestRest, clavicleRest;
        Vector3 chestPoint, wristSocket, reinSocket;
        Vector3 leftTarget,rightTarget;
        bool mounted;
        bool bound;
        SkinnedMeshRenderer[] withdrawalSkins;
        MaterialPropertyBlock withdrawalBlock;
        internal float Departure {get; private set;}
        internal void Withdraw(float amount){
            Departure=Clamp01(amount);
            if(withdrawalSkins==null)return;
            withdrawalBlock.SetFloat("_Withdraw",Departure);
            foreach(var skin in withdrawalSkins)if(skin)skin.SetPropertyBlock(withdrawalBlock);
        }

        internal sealed class Chain
        {
            public readonly Transform root, mid, end;
            readonly Vector3 a,b;
            readonly float l1,l2;
            internal float Length => l1 + l2;
            readonly Quaternion upper,lower;
            public readonly Quaternion Rest;
            public Chain(Transform frame, Transform top, Transform joint, Transform tip)
            {
                root=top; mid=joint; end=tip;
                a=frame.InverseTransformVector(mid.position-root.position);
                b=frame.InverseTransformVector(end.position-mid.position);
                l1=a.magnitude; l2=b.magnitude;
                if(l1<.065f || l1>.74f || l2<.065f || l2>.74f)
                    throw new InvalidOperationException($"[MarshalBody] Check {root.name} lengths {l1:F3}/{l2:F3} m");
                var inverse=Quaternion.Inverse(frame.rotation);
                upper=inverse*root.rotation; lower=inverse*mid.rotation; Rest=inverse*end.rotation;
            }
            // The lance pose fixes the centre of the fist. First find the
            // elbow for a virtual forearm reaching that centre, then aim the
            // palm towards that forearm. The wrist can close a little round
            // the shaft, but never by stretching a bone or moving the weapon.
            internal void FitHand(Transform frame,Vector3 grip,Vector3 pole,Quaternion oldFrame,
                Quaternion bind,float radius,float blend,float follow,bool drive=false,bool riding=false,float mountedGuide=0)
            {
                if(blend<=0 || radius<.0001f)return;
                var shoulder=frame.InverseTransformPoint(root.position);
                var line=grip-shoulder;
                float dist=line.magnitude;
                if(dist<.0001f)return;
                var axis=line/dist;
                float extended=l2+radius;
                var hinge=Vector3.ProjectOnPlane(pole,axis);
                if(hinge.sqrMagnitude<.000001f)
                    hinge=Vector3.Cross(axis,Abs(axis.x)<.9f?Vector3.right:Vector3.up);
                float along=(l1*l1-extended*extended+dist*dist)/(2*dist);
                float spread=Sqrt(Max(0,l1*l1-along*along));
                var elbow=axis*along+hinge.normalized*spread;
                var fore=(line-elbow).normalized;
                var shaft=oldFrame*Vector3.forward;
                if(drive)
                {
                    // A straight thrust can otherwise put the shaft through
                    // the middle of the bracer. Swing the elbow out, keeping
                    // the shoulder and fist fixed. Mounted rear-hand clearance
                    // also follows the pitch of a descending lance.
                    float alongStaff=Vector3.Dot(fore,shaft);
                    float angle=riding?mountedGuide:
                        Clamp(82f*alongStaff-42f*Vector3.Dot(Vector3.Cross(axis,hinge.normalized),shaft)-16f*shaft.y,0,93);
                    hinge=Quaternion.AngleAxis(angle,axis)*hinge;
                    elbow=axis*along+hinge.normalized*spread;
                    fore=(line-elbow).normalized;
                }
                var transverse=Vector3.ProjectOnPlane(fore,shaft);
                // The elbow guide keeps roll from flipping when the forearm
                // runs along the shaft and the projection loses its direction.
                var guide=Vector3.ProjectOnPlane(riding?-elbow:-pole,shaft).normalized;
                transverse+=guide*((drive&&riding ? .52f : .22f)*Clamp01(1-transverse.magnitude/.76f));
                if(transverse.sqrMagnitude<.000001f)transverse=oldFrame*Vector3.up;
                // Radians. The left hand can rest more loosely on the reins.
                float axial=Abs(Vector3.Dot(fore,shaft));
                float tilt=Min(.33f+.10f*Ramp(.78f,1,axial),.56f*Asin(Clamp01(axial)));
                if(riding&&!drive)tilt*=.49f;
                // The shortest grip has less natural clearance under the cuff.
                // Tip the wrist slightly across the shaft on close alignment.
                if(riding&&drive)tilt+=.216f*(1-Ramp(.073f,.087f,radius))*Ramp(.6f,.96f,axial);
                var palm=Vector3.RotateTowards(fore,transverse.normalized,tilt,0).normalized;
                var forward=Vector3.ProjectOnPlane(shaft,palm);
                if(forward.sqrMagnitude<.000001f)forward=Vector3.ProjectOnPlane(oldFrame*Vector3.up,palm);
                var solved=Quaternion.LookRotation(forward,palm);
                if(blend<1)solved=Quaternion.Slerp(oldFrame,solved,blend);
                palm=solved*Vector3.up;
                // The wrist must remain in the same reach envelope as Solve.
                // Clamp only its direction, preserving both grip and hand size.
                float far=Length-.003f, near=Abs(l1-l2)+.012f;
                float minCos=(dist*dist+radius*radius-far*far)/(2*dist*radius);
                float maxCos=(dist*dist+radius*radius-near*near)/(2*dist*radius);
                float cos=Vector3.Dot(axis,palm), allowed=Clamp(Clamp(cos,minCos,maxCos),-1,1);
                if(Abs(allowed-cos)>.000003f)
                {
                    var tangent=Vector3.ProjectOnPlane(palm,axis);
                    if(tangent.sqrMagnitude<.000001f)tangent=hinge;
                    var adjusted=axis*allowed+tangent.normalized*Sqrt(Max(0,1-allowed*allowed));
                    solved=Quaternion.FromToRotation(palm,adjusted)*solved;
                    palm=adjusted;
                }
                Solve(frame,grip-palm*radius,Vector3.Lerp(pole,elbow,blend),solved*bind,1,follow);
            }
            public void Solve(Transform frame,Vector3 target,Vector3 pole,Quaternion endRotation,float extension=1,float follow=0)
            {
                var line=target-frame.InverseTransformPoint(root.position);
                var axis=line.sqrMagnitude>1e-8f?line.normalized:Vector3.down;
                float d=Clamp(line.magnitude,Abs(l1-l2)+.012f,(l1+l2)*extension-.003f);
                float along=(l1*l1-l2*l2+d*d)/(2*d);
                var bend=Vector3.ProjectOnPlane(pole,axis);
                if(bend.sqrMagnitude<.00001f)bend=Vector3.Cross(axis,Vector3.right);
                var arc=axis*along+bend.normalized*Sqrt(Max(0,l1*l1-along*along));
                var q=frame.rotation;
                var turn=Quaternion.FromToRotation(a,arc);
                root.rotation=q*turn*upper;
                // During a vault the forearm can point exactly opposite the
                // bind axis. Transport its roll with the upper arm first.
                var delta=axis*d-arc;
                var swing=follow < 1 ? Quaternion.FromToRotation(b,delta) : Quaternion.identity;
                if(follow>0){
                    var carried=Quaternion.FromToRotation(turn*b,delta)*turn;
                    swing=follow>=1 ? carried : Quaternion.Slerp(swing,carried,follow);
                }
                mid.rotation=q*swing*lower;
                end.rotation=q*endRotation;
            }
        }

        // Cache a neutral frame once, never incrementally rotate an already posed arm.
        public void Bind(Color team)
        {
            if(bound)return;
            Quaternion inverse=Quaternion.Inverse(transform.rotation);
            spineRest=inverse*spine.rotation; chestRest=inverse*chest.rotation;
            if(weaponClavicle)clavicleRest=inverse*weaponClavicle.rotation;
            headRest=inverse*head.rotation;
            chestPoint=transform.InverseTransformPoint(chest.position);
            void Setup(Side s){
                s.arm=new Chain(transform,s.shoulder,s.elbow,s.wrist);
                s.leg=new Chain(transform,s.hip,s.knee,s.ankle);
                // The author's socket convention puts the grip axis along
                // character-forward projected perpendicular to the closed fist.
                s.gripBasis=Quaternion.Inverse(Quaternion.LookRotation(
                    Vector3.ProjectOnPlane(Vector3.forward,s.palm),s.palm))*s.arm.Rest;
            }
            Setup(left); Setup(right);
            float length = Min(left.leg.Length, right.leg.Length);
            float hip = Min(transform.InverseTransformPoint(left.hip.position).y,
                            transform.InverseTransformPoint(right.hip.position).y);
            soleHeight = length * .1514f + soleCorrection;
            FootHeight = length * .891f + soleHeight - hip - seat.y;
            FootStride = length * 1.28f;
            wristSocket=right.wrist.InverseTransformVector(transform.TransformVector(right.palm));
            reinSocket=left.wrist.InverseTransformVector(transform.TransformVector(left.palm));
            withdrawalSkins=GetComponentsInChildren<SkinnedMeshRenderer>(true);
            withdrawalBlock=new MaterialPropertyBlock();
            withdrawalBlock.SetColor("_Team",team);
            Withdraw(0f);
            bound=true;
        }

        // Transfer two anchor positions, never a reference to the departing
        // rider. The horse can turn and leave before the rider stands up.
        internal readonly struct ReleasedReins
        {
            readonly Vector3 grip,span;
            readonly float duration;
            internal bool Active=>duration>0;
            // The front pommel of the bound WarhorseSeat, in saddle space.
            static Vector3 Rest=>new(-.004f,.086f,.302f);
            internal ReleasedReins(MountedWarhorseRig horse,MountedBodyRig body,bool thrown)
            {
                duration=thrown?.22f:.34f;
                grip=Rest;
                span=Vector3.zero;
                if(!body||!body.gameObject.activeInHierarchy||horse.Saddle.m33<.99f)return;
                var point=horse.Saddle.inverse.MultiplyPoint3x4(body.ReinWorld);
                if(!((point-Rest).sqrMagnitude<.49f))return;
                grip=point;
                span=Quaternion.Inverse(horse.Saddle.rotation)*body.transform.right*.027f;
            }
            internal ReinCurve Trace(MountedWarhorseRig horse,int side,float age,float scale)
            {
                float slack=SmoothStep(0,1,Clamp01(age/duration));
                var anchor=Vector3.Lerp(grip+side*span,Rest,slack);
                return new ReinCurve(horse,side,horse.Saddle.MultiplyPoint3x4(anchor),scale,slack);
            }
        }

        // The same bridle curves drive the runtime leather traces and the
        // editor's socket checks. As the rider falls, both reins settle on the neck.
        public readonly struct ReinCurve
        {
            public readonly Vector3 bit,hand;
            readonly Vector3 control;
            public ReinCurve(MountedWarhorseRig horse,MountedBodyRig body,int side,float fall,float scale)
                : this(horse,side,Vector3.Lerp(body.ReinWorld,horse.Saddle.MultiplyPoint3x4(new Vector3(0,.01f,.22f)),
                    SmoothStep(0,1,InverseLerp(.06f,.43f,fall)))+body.transform.right*(side*.027f*scale),scale,0)
            {}
            internal ReinCurve(MountedWarhorseRig horse,int side,Vector3 end,float scale,float slack)
            {
                bit=side<0?horse.LeftBit:horse.RightBit;
                hand=end;
                var shoulder=horse.Saddle.MultiplyPoint3x4(new Vector3(side*(.32f-.066f*slack),.18f-.17f*slack,.49f+.10f*slack));
                var middle=Vector3.Lerp((bit+hand)*.5f,shoulder,.88f);
                middle.y=Max(middle.y,.5f*(bit.y+hand.y)-.068f*scale);
                control=middle*2-(bit+hand)*.5f;
            }
            public Vector3 At(float t)
            {
                float u=1-t;
                return u*u*bit+2*u*t*control+t*t*hand;
            }
        }

        public void Stirrups(Matrix4x4 saddle,Vector3 leftAnkle,Vector3 rightAnkle)
        {
            var inverse=saddle.inverse;
            leftTarget=inverse.MultiplyPoint3x4(leftAnkle);
            rightTarget=inverse.MultiplyPoint3x4(rightAnkle);
            mounted=true;
        }

        void Leg(Side side,float sign,float drop,float gait)
        {
            var target=stirrup; target.x*=sign;
            target.y+=.011f*sign*gait;
            if(mounted)target=sign<0?leftTarget:rightTarget;
            var fallen=new Vector3(sign*.25f,-.89f,.015f-.024f*sign);
            var pole=new Vector3(sign*(.56f+drop),0,1f-drop*.86f);
            side.leg.Solve(transform,Vector3.Lerp(target,fallen,drop),pole,
                Quaternion.Euler(-4f+drop*22f,sign*(12f+drop*22f),sign*(-7f+drop*24f))*side.leg.Rest);
        }

        // Carry the weapon around the resolved point. The rear end clears
        // the saddle without extending the tip or changing the strike timing.
        // Smooth the fast cross-body turn in the saddle frame. The hand
        // rolls back onto the plain shaft, away from the front metal collar.
        static readonly Vector3[] Lift={
            new(38,25,42),new(40,27,45),new(50,34,34),new(53,41,3),
            new(45,39,-14),new(44,44,-13),new(41,47,-16),
            new(40,54,-21),new(33,63,-24),new(30,72,-15),new(40,72,6),
            new(37,78,39),new(13,87,55),new(0,84,45),new(6,71,42),
            new(6,63,45),new(3,61,49),new(10,63,48),new(15,61,45)
        };
        static Vector3 OverPoll(float seconds)
        {
            float t=Clamp(seconds*15+1,1,Lift.Length-2.001f);
            int j=FloorToInt(t);
            float u=t-j,v=1-u;
            return (v*v*v*Lift[j-1]+(4-u*u*(6-3*u))*Lift[j]
                +(4-v*v*(6-3*v))*Lift[j+1]+u*u*u*Lift[j+2])*(.01f/6);
        }
        float backGrip;
        public Matrix4x4 MountedWeapon(Vector3 grip) =>
            Matrix4x4.TRS(grip+seatedShaft*Vector3.forward*backGrip,seatedShaft,Vector3.one);

        static Vector3 ConstrainAim(Vector3 candidate,Vector3 pivot,Vector3 centre,float radius,float span)
        {
            Vector3 axis=pivot-centre;
            float d=axis.magnitude;
            if(d<.0001f)return candidate;
            axis/=d;
            float limit=Clamp((d*d+span*span-radius*radius)/(2*d*span),-1,1);
            if(Vector3.Dot(candidate,axis)>=limit)return candidate;
            var arc=Vector3.ProjectOnPlane(candidate,axis);
            if(arc.sqrMagnitude<1e-10f)return axis;
            return axis*limit+arc.normalized*Sqrt(Max(0,1-limit*limit));
        }
        void Carry(ref Vector3 grip,ref Quaternion frame,float hold)
        {
            // Slide back down the plain shaft while clearing the horse's poll.
            // Keeping the same blade point also keeps the sweep reach fixed.
            backGrip=0;
            if(hold<=0)return;
            const float span=MountedLancePose.BladeTip;
            var shaft=seatedShaft*Vector3.forward;
            var pivot=grip+shaft*span;
            var shoulder=transform.InverseTransformPoint(right.shoulder.position);
            float reach=right.arm.Length+right.palm.magnitude;
            float cap=Max((grip-shoulder).magnitude+.00005f,reach-.032f);
            var shift=ShiftGrip(grip,shaft);
            var s=(pivot-grip-shift*hold).normalized;
            if(carry==Sweep)
            {
                float ease=hold*Ramp(0,.105f,phase)*(1-Ramp(.907f,1.066f,phase));
                var aim=Vector3.Lerp(s*span,pivot-OverPoll(phase),ease);
                s=aim.normalized;
                backGrip=Clamp(aim.magnitude-span,0,.374f*hold);
            }
            s=ConstrainAim(s,pivot,shoulder,cap,span+backGrip);
            var turn=Quaternion.FromToRotation(shaft,s);
            seatedShaft=turn*seatedShaft;
            frame=turn*frame;
            grip=pivot-seatedShaft*Vector3.forward*(span+backGrip);
        }
        // Carry the butt past the breastplate and the crest of the horse.
        // Keys are seconds from the start of each art, centimetres sideways
        // and up in the plane of the original grip. Preserve the original tip.
        sealed class Stroke
        {
            readonly (float t,Vector2 p,Vector2 d)[] keys;
            public Stroke(params (float t,float across,float up)[] input)
            {
                keys=new (float,Vector2,Vector2)[input.Length];
                for(int i=0;i<input.Length;i++)
                {
                    var k=input[i];
                    keys[i]=(k.t,new Vector2(k.across,k.up)*.01f,Vector2.zero);
                }
                static float Slope(float a,float b)=>a*b<=0?0:2*a*b/(a+b);
                for(int i=1;i+1<keys.Length;i++)
                {
                    var k=keys[i];var l=keys[i-1];var r=keys[i+1];
                    var a=(k.p-l.p)/(k.t-l.t);var b=(r.p-k.p)/(r.t-k.t);
                    keys[i].d=new Vector2(Slope(a.x,b.x),Slope(a.y,b.y));
                }
            }
            public Vector2 At(float t)
            {
                for(int i=1;i<keys.Length;i++)
                {
                    var r=keys[i];
                    if(t>r.t)continue;
                    var l=keys[i-1];
                    float dt=r.t-l.t;
                    float u=Clamp01((t-l.t)/dt),v=1-u;
                    return Vector2.Lerp(l.p,r.p,u*u*(3-2*u))+u*v*dt*(v*l.d-u*r.d);
                }
                return keys[keys.Length-1].p;
            }
        }
        static readonly Stroke Stab=new Stroke(
            (0.0000f,14.5f,0f),(0.1167f,15f,3f),(0.2667f,24f,16f),(0.3333f,27f,17f),
            (0.4000f,25f,12f),(0.5000f,21f,5f),(0.5833f,15f,1f),(0.7500f,16f,1f),
            (0.8667f,17f,0f),(1.0000f,14.5f,0f));
        static readonly Stroke Sweep=new Stroke(
            (0.0000f,14.5f,0f),(0.1000f,34f,7f),(0.2167f,46f,2f),(0.3333f,50f,7f),
            (0.4500f,52f,19f),(0.5167f,50f,35f),(0.5667f,39f,37f),(0.6667f,14f,40f),
            (0.7167f,-3f,47f),(0.7667f,-19f,50f),(0.8167f,-22f,47f),(0.9167f,-19f,38f),
            (1.0000f,-13f,37f),(1.1000f,-6f,38f),(1.1500f,0f,37f),(1.2333f,13f,22f),
            (1.3167f,15f,12f),(1.4000f,14.5f,0f));
        static readonly Stroke CounterLeft=new Stroke(
            (0.0000f,14.5f,0f),(0.2000f,9f,0f),(0.4000f,7f,0f),(0.5333f,9f,0f),
            (0.6500f,5f,10f),(0.7333f,-7f,16f),(0.8333f,-16f,21f),(0.9333f,-18f,21f),
            (1.0333f,-16f,31f),(1.1667f,-12f,36f),(1.2500f,-8f,39f),(1.3167f,5f,34f),
            (1.4000f,15f,18f),(1.5167f,14.5f,0f));
        static readonly Stroke CounterRight=new Stroke(
            (0.0000f,14.5f,0f),(0.1500f,14.5f,0f),(0.3000f,24f,10f),(0.4333f,38f,17f),
            (0.5333f,49f,24f),(0.6000f,53f,33f),(0.6833f,48f,37f),(0.8333f,51f,39f),
            (1.0000f,51f,37f),(1.1000f,45f,37f),(1.1667f,36f,41f),(1.2167f,32f,39f),
            (1.3000f,28f,26f),(1.4000f,20f,12f),(1.5167f,14.5f,0f));
        // Guide the elbow below the staff. Open the elbow on recovery
        // so the forearm clears both sides of the crossing shaft.
        float ArmGuide()
        {
            if(carry==null||carry==Stab)return -62;
            float t=phase;
            if(carry==Sweep)return -62-13*Ramp(0,.16f,t)-10*Ramp(.44f,.58f,t)
                +70*Ramp(.66f,.80f,t)-47*Ramp(1.13f,1.29f,t);
            if(carry==CounterLeft)return -62+83*Ramp(.25f,.48f,t)-8*Ramp(.94f,1.08f,t)-75*Ramp(1.215f,1.443f,t);
            return -62-8*Ramp(.32f,.49f,t)+70*Ramp(.45f,.8f,t)-62*Ramp(1.13f,1.405f,t);
        }
        Stroke carry;
        float phase;
        internal void MountedArt(float wind,int form,float side,float elapsed)
        {
            Kata=new Vector4(wind,wind*.64f,0,0);
            carry=form==0?Stab:form==1?Sweep:side<0?CounterLeft:CounterRight;
            phase=elapsed;
        }
        Vector3 ShiftGrip(Vector3 grip,Vector3 shaft)
        {
            if(carry==null)return .145f*Vector3.right;
            const float h=.037f;
            var v=(carry.At(phase-2*h)+4*carry.At(phase-h)+6*carry.At(phase)
                +4*carry.At(phase+h)+carry.At(phase+2*h))*.0625f;
            float release=carry==Sweep?1.435f:carry==Stab?1.3f:1.55f;
            v=Vector2.Lerp(new Vector2(.145f,0),v,Ramp(0,.095f,phase)*(1-Ramp(release-.09f,release,phase)));
            return seatedShaft*new Vector3(v.x,v.y,0);
        }

        public Vector3 Pose(Matrix4x4 saddle, in MountedLancePose pose,float gait,float drop)
        {
            if(!bound)throw new InvalidOperationException("[MarshalBody] Bind before Pose");
            float scale=saddle.GetColumn(0).magnitude;
            if(scale<.0001f){gameObject.SetActive(false);return pose.Grip;}
            if(!gameObject.activeSelf)gameObject.SetActive(true);
            transform.SetPositionAndRotation(saddle.GetColumn(3),saddle.rotation);
            transform.localScale=Vector3.one*scale;
            pelvis.position=transform.TransformPoint(seat);
            float drive=Clamp01(pose.Motion.z);
            var waist=pose.Waist*Quaternion.Euler(2f+9f*pose.Motion.z+1.75f*gait+4f*drop,0,-4f*pose.Motion.z);
            spine.rotation=transform.rotation*waist*spineRest;
            // The fitted arm is shorter than the original rider's. Lead with
            // the shoulder on a thrust and leave the elbow bent while waiting.
            if(weaponClavicle)weaponClavicle.rotation=transform.rotation*waist*
                Quaternion.Euler(0,-(13f+21f*drive)*(1-drop),-4f*drive)*clavicleRest;
            head.rotation=transform.rotation*Quaternion.Slerp(Quaternion.identity,waist,.42f+.48f*Clamp01(Abs(Kata.y)/36))*
                Quaternion.Euler(-3f+drop*14f,6f*pose.Shaft.y+19f*drop,13f*drop)*headRest;
            UpdateTorso(saddle);
            seatedShaft = pose.Shaft;
            takeoff = true;
            captured = false;
            Leg(left,-1,drop,gait); Leg(right,1,drop,gait);
            var loose=new Vector3(-.48f,-.19f,-.02f);
            // Carry the bridle arm clear of the butt as it crosses the left
            // side on a rightward turn. Both traces follow the same socket.
            float guide=Ramp(0,64,Kata.x);
            var lh=Vector3.Lerp(reins+new Vector3(.016f*gait,.024f*gait,0)+guide*new Vector3(-.165f,.27f,.04f),loose,drop);
            var leftFrame=Quaternion.LookRotation(Vector3.left,new Vector3(.12f,-.16f,1));
            left.arm.Solve(transform,lh-leftFrame*Vector3.up*left.palm.magnitude,
                new Vector3(-1,-1,-.32f),leftFrame*left.gripBasis);
            var rh=Vector3.Lerp(pose.Grip,new Vector3(.54f,-.095f,.018f),SmoothStep(0,1,InverseLerp(.43f,1,drop)));
            var frame=pose.Shaft*Quaternion.AngleAxis(-6f+12f*drive,Vector3.forward);
            right.arm.Solve(transform,rh-frame*Vector3.up*right.palm.magnitude,
                pose.Waist*new Vector3(.85f,-1,-.4f),frame*right.gripBasis,Lerp(.90f,1f,Max(drive,drop)));
            // Use the posed wrist plus the calibrated physical grip offset,
            // then independently check the transformed hand socket in world space.
            var grip=transform.InverseTransformPoint(right.wrist.position)+
                frame*Vector3.up*right.palm.magnitude;
            var hold=1-Ramp(.1f,.74f,drop);
            Carry(ref grip,ref frame,hold);
            var rein=transform.InverseTransformPoint(ReinWorld);
            right.arm.FitHand(transform,grip,pose.Waist*new Vector3(.85f,-1,-.4f),frame,right.gripBasis,right.palm.magnitude,hold,0,drive:true,riding:true,mountedGuide:ArmGuide());
            var pole=Quaternion.AngleAxis(-55*guide,rein-transform.InverseTransformPoint(left.shoulder.position))*new Vector3(-1,-1,-.32f);
            left.arm.FitHand(transform,rein,pole,leftFrame,left.gripBasis,left.palm.magnitude,hold,0,riding:true);
            ReachCorrection=Vector3.Distance(grip,rh);
            GripError=Vector3.Distance(saddle.MultiplyPoint3x4(grip),PalmWorld);
            return grip;
        }

        void UpdateTorso(Matrix4x4 saddle)
        {
            var twist=Quaternion.Inverse(transform.rotation)*chest.rotation*Quaternion.Inverse(chestRest);
            var shift=transform.InverseTransformPoint(chest.position)-twist*chestPoint+Vector3.up*collarLift;
            Torso=saddle*Matrix4x4.TRS(shift,twist,Vector3.one);
        }

        // One distance cycle, in the same unit-scale frame as the mounted rig.
        // The owner moves the root and applies the 23 cm landing compression.
        public float FootHeight { get; private set; }
        public float FootStride { get; private set; }
        public float FrontGripError { get; private set; }
        public float FrontGripDistance { get; private set; }
        // World Y of the walkable surface, supplied by the navigation owner.
        // With no terrain sample, a level floor follows the nominal stance.
        public float FootGroundY { get; set; } = float.NaN;
        internal bool PalaceSteps { get; set; }
        float soleHeight, groundGap;
        // Captured once at the last true foot contact. Both targets are in
        // world space so the planted ankle does not ride the retreating root.
        internal float StaggerStep { get; set; }
        internal float RestWeight { get; set; }
        Vector3 leftAtHit,rightAtHit,leftPlant,rightPlant;
        internal void CatchStep(Vector3 landing,float yaw,float scale)
        {
            leftAtHit=left.ankle.position;rightAtHit=right.ankle.position;
            var facing=Quaternion.Euler(0,yaw,0);
            leftPlant=landing+facing*new Vector3(-.181f,soleHeight,.139f)*scale;
            rightPlant=landing+facing*new Vector3(.181f,soleHeight,-.139f)*scale;
        }
        Vector3 groundUp;
        Quaternion level;
        bool takeoff, captured;
        Quaternion seatedShaft, seatedSpine, seatedHead, seatedClavicle;
        JointSample leftBoot, rightBoot, leftGlove, rightGlove;

        // Read the actual last seated pose once. A second Pose() when remounting
        // invalidates this sample. No accumulating offsets or per-frame searches.
        readonly struct JointSample
        {
            internal readonly Vector3 point, pole;
            internal readonly Quaternion rotation;
            internal JointSample(Transform basis, Chain chain)
            {
                point = basis.InverseTransformPoint(chain.end.position);
                pole = basis.InverseTransformVector(chain.mid.position - chain.root.position).normalized;
                rotation = Quaternion.Inverse(basis.rotation) * chain.end.rotation;
            }
        }

        void ReadSeat()
        {
            var inv = Quaternion.Inverse(transform.rotation);
            seatedSpine = inv * spine.rotation * Quaternion.Inverse(spineRest);
            seatedHead = inv * head.rotation * Quaternion.Inverse(headRest);
            if (weaponClavicle)
                seatedClavicle = inv * weaponClavicle.rotation * Quaternion.Inverse(clavicleRest);
            leftBoot = new JointSample(transform, left.leg);
            rightBoot = new JointSample(transform, right.leg);
            leftGlove = new JointSample(transform, left.arm);
            rightGlove = new JointSample(transform, right.arm);
            captured = true;
            takeoff = false;
        }

        static float Ramp(float a, float b, float t) => SmoothStep(0, 1, InverseLerp(a, b, t));

        void Step(Side limb, in JointSample origin, float sign, float stride, float moving,
                  float brace, float drop, float exit, float side)
        {
            // The support interval moves backwards exactly as far as the root
            // travels. Hermite recovery has matching velocity at lift and strike.
            const float contact = .54f;
            float phase = Repeat(stride / (2 * PI) + contact * .5f + (sign > 0 ? .5f : 0), 1);
            float flight = InverseLerp(contact, 1, phase);
            float wave = Sin(PI * flight);
            float travel = (contact * .5f - phase + SmoothStep(0, 1, flight)) * FootStride;
            float roll = moving * 15f * Sin(2 * PI * flight);
            // Base boot pitch plus the stance measured for this outfit.
            // Roll over the toe or heel without cutting either through the floor.
            float rock = roll * Deg2Rad;
            float lift = soleHeight * Cos(rock) + Max((.213f + toeCorrection) * Sin(rock), -(.056f + heelCorrection) * Sin(rock))
                         + moving * .119f * wave * wave;
            var ankle = new Vector3(sign * Lerp(.181f, .148f, moving),
                -FootHeight + .23f * brace + lift, Lerp(-sign * .139f, travel, moving));
            var ankleRot = Quaternion.Euler(BootPitch + roll, sign * (4f - 3f * moving), 0) * limb.leg.Rest;
            var pole = new Vector3(sign * (.25f + .13f * brace), 0, 1);
            float aligned = (drop > 0 ? exit : Ramp(.61f, .81f, exit)) * (1 - Ramp(.22f, .91f, drop));
            ankle = Vector3.Lerp(ankle, level * ankle, aligned);
            ankleRot = Quaternion.Slerp(ankleRot, level * ankleRot, aligned);
            if (exit < 1 && drop > 0)
            {
                // When thrown the feet slip free of the irons. Skipping the
                // deliberate saddle-clearance arc keeps the knees from snapping
                // straight as the rider rolls sideways.
                ankle = Vector3.Lerp(origin.point, ankle, exit)
                      + new Vector3(sign * .113f, .025f, .057f) * Sin(PI * exit);
                ankleRot = Quaternion.Slerp(origin.rotation, ankleRot, exit);
                pole = Vector3.Lerp(origin.pole, pole, exit);
            }
            else if (exit < 1)
            {
                bool across = sign * side < 0;
                float liftOff = Ramp(.015f, .34f, exit);
                float cross = Ramp(.29f, .59f, exit);
                float land = Ramp(across ? .526f : .28f, across ? .82f : .78f, exit);
                // Release the outside stirrup, sweep the far boot behind
                // the saddle, then lower both boots on the same side.
                var high = across
                    ? new Vector3(sign * (.46f - .61f * cross), .075f - .31f * cross * cross, -.657f + .085f * cross)
                    : new Vector3(sign * .54f, -.59f, .186f);
                var flare = new Vector3(sign * 1.24f, across ? .51f : .08f, across ? .27f : 1);
                var boot = Quaternion.Euler(across ? 36 : 8, sign * (across ? 52 : 16), -sign * 13) * limb.leg.Rest;
                ankle = Vector3.Lerp(Vector3.Lerp(origin.point, high, liftOff), ankle, land);
                pole = Vector3.Lerp(Vector3.Lerp(origin.pole, flare, liftOff), pole, land);
                ankleRot = Quaternion.Slerp(Quaternion.Slerp(origin.rotation, boot, liftOff), ankleRot, land);
            }
            if (StaggerStep>0 && StaggerStep<1)
            {
                bool trailing=sign>0;
                float step=trailing ? Ramp(.03f,.49f,StaggerStep) : Ramp(.43f,.88f,StaggerStep);
                var boot=Vector3.Lerp(trailing?rightAtHit:leftAtHit,trailing?rightPlant:leftPlant,step);
                ankle=transform.InverseTransformPoint(boot)+groundUp*((trailing?.088f:.052f)*Sin(PI*step));
            }
            if (drop > 0)
            {
                // Facing up after a backward fall. Keep a soft, asymmetric knee
                // and let the heels settle rather than leaving the boots in stirrups.
                ankle = Vector3.Lerp(ankle, new Vector3(sign * .237f, -.866f - .029f * sign, -.075f), drop);
                pole = Vector3.Lerp(pole, new Vector3(.79f * sign, 0, .71f), drop);
                ankleRot = Quaternion.Slerp(ankleRot, Quaternion.Euler(6, 19 * sign, 6 * sign) * limb.leg.Rest, drop);
            }
            // Heel, ball and rear of the boot measured on Marshal.fbx. In the
            // seated phase of recovery the torso is still low, so bend the knees
            // toward the sky and plant the soles ahead before taking weight.
            var bootUp = Quaternion.Euler(BootPitch, 0, 0) * (limb.leg.Rest * (Quaternion.Inverse(ankleRot) * groundUp));
            float bottom = Max(soleHeight * bootUp.y + Max(-(.212f + toeCorrection) * bootUp.z, (.053f + heelCorrection) * bootUp.z)
                               + .06f * Abs(bootUp.x), .069f * bootUp.y + .083f * bootUp.z + .05f * Abs(bootUp.x));
            bottom += .014f * Ramp(.34f, .74f, drop);
            float seated = 1 - Ramp(.38f, .737f, groundGap);
            if (seated > 0)
            {
                float supine = Ramp(.27f, .93f, drop);
                float z = Lerp(.425f - sign * .135f, .817f + sign * (.028f + RestWeight * .039f), supine);
                var planted = level * new Vector3(sign * (.197f + .036f * supine), bottom - groundGap, z);
                ankle = Vector3.Lerp(ankle, planted, seated);
                pole = Vector3.Lerp(pole, level * new Vector3(.43f * sign, 1, .39f), seated);
            }
            if (StaggerStep >= 1 && drop > 0)
            {
                // The planted heels slide forward as the hips fold. Letting
                // the root rotation swing the shins instead causes a kick.
                float slide = drop * (.68f + .32f * drop);
                float z = Lerp(-sign * .139f, .817f + sign * (.028f + RestWeight * .039f), slide);
                ankle = level * new Vector3(sign * Lerp(.181f, .233f, slide), bottom - groundGap, z);
            }
            float gap=groundGap;
            if(PalaceSteps){
                // Height at this support boot, independently of the other leg.
                // A lifted toe clears the next nosing before the sole plants.
                Vector3 boot=transform.TransformPoint(ankle);
                float scale=Max(.01f,transform.lossyScale.y);
                float sill=SiegeDirector.StairTread(boot.z+.038f);
                float delta=(sill-FootGroundY)/scale;
                gap-=delta;
                ankle+=groundUp*(delta+.082f*wave*wave);
            }
            ankle += groundUp * Max(0, bottom - gap - Vector3.Dot(groundUp, ankle));
            limb.leg.Solve(transform, ankle, pole, ankleRot);
        }

        const float SpearTail = 1.18f; // Zixiao, grip to ferrule in the same units as MountedLancePose.BladeTip.

        // Keep the front hand behind the blade collar and the extended
        // ferrule off the ground. Only a shift towards the butt is allowed:
        // choking up the grip cannot increase weapon reach.
        internal Matrix4x4 PlaceSpear(Matrix4x4 grip, float shift)
        {
            if (shift <= 0) return grip;
            shift = Min(shift, MountedLancePose.BladeRoot - FrontGripDistance - .12f);
            float rise = grip.m12;
            if (rise > .0001f) shift = Min(shift, (grip.m13 - FootGroundY - .065f) / rise - SpearTail);
            return shift > 0 ? grip * Matrix4x4.Translate(Vector3.back * shift) : grip;
        }

        // In this frame +Z runs along the spear. Solve the rear hand first.
        // Intersect the shaft line with the guiding arm's wrist reach sphere
        // so a shorter left arm slides on the shaft rather than stretching.
        Vector4 kata;
        internal Vector4 Kata {get=>kata;set{kata=value;carry=null;}}
        Matrix4x4 FootSpear(Matrix4x4 root, float pulse, float thrust, float brace, float drop,
                            float exit, float side, float hit, float shortAim)
        {
            float free = Ramp(.025f, .83f, exit);
            var shaft = Quaternion.Euler(-12f + 15f * thrust - 8 * hit + 1.8f * pulse - 8 * brace + 17 * shortAim,
                -19 + 15.6f * thrust + side * hit * 12f, 0);
            var hand = new Vector3(.209f - .062f * thrust, .139f + .074f * thrust + .025f * pulse - .075f * shortAim,
                .018f + .279f * thrust - .065f * hit);
            if(Kata.sqrMagnitude>0){
                shaft=Quaternion.AngleAxis(Kata.x,Vector3.up)*shaft;
                hand.x+=.132f*Sin(Kata.x*Deg2Rad);
                hand.y+=Kata.z;hand.z+=Kata.w;
            }
            if (exit < 1)
            {
                float heave = Sin(PI * exit);
                hand.y += .064f * heave;
                shaft = Quaternion.Slerp(seatedShaft, Quaternion.Euler(-12f * heave, 0, 0) * shaft, free);
            }
            if (drop > 0)
            {
                shaft = Quaternion.Slerp(shaft, level * Quaternion.Euler(-.8f, 21, 0), drop);
                hand = Vector3.Lerp(hand, new Vector3(.442f, .084f, -.089f), drop);
                if(RestWeight>0){
                    hand+=new Vector3(.056f,-.085f,0)*RestWeight;
                    hand+=groundUp*((.082f-groundGap-Vector3.Dot(hand,groundUp))*RestWeight);
                    shaft=Quaternion.Slerp(shaft,level*Quaternion.Euler(0,14,0),RestWeight);
                }
                // Pivot the spear about the low supporting hand before solving
                // either wrist. Blend into the floor limit as the torso curls up.
                var direction = shaft * Vector3.forward;
                float rise = Vector3.Dot(direction, groundUp);
                float limit = (groundGap + Vector3.Dot(hand, groundUp) - .075f) / SpearTail;
                float excess = rise - limit;
                const float soft = .08f;
                if (excess > -soft)
                {
                    float correction = excess > soft ? excess : (excess + soft) * (excess + soft) / (4 * soft);
                    float y = Clamp(rise - correction, 0, 1);
                    var horizontal = (direction - groundUp * rise).normalized;
                    var clear = horizontal * Sqrt(Max(0, 1 - y * y)) + groundUp * y;
                    shaft = Quaternion.FromToRotation(direction, clear) * shaft;
                }
            }
            var gripFrame = shaft * Quaternion.AngleAxis(55 - 19 * thrust + 18 * drop, Vector3.forward);
            var elbow = new Vector3(.83f, -1, -.48f + 1.21f * drop);
            if (exit < 1)
            {
                var begin = rightGlove.rotation * Quaternion.Inverse(right.gripBasis);
                hand = Vector3.Lerp(rightGlove.point + begin * Vector3.up * right.palm.magnitude, hand, free);
                gripFrame = Quaternion.Slerp(begin, gripFrame, free);
                elbow = Vector3.Lerp(rightGlove.pole, elbow, free);
            }
            var rearOffset = gripFrame * Vector3.up * right.palm.magnitude;
            var aim = shaft * Vector3.forward;
            var frontFrame = shaft * Quaternion.AngleAxis(-98f - 8f * thrust, Vector3.forward);
            var frontOffset = frontFrame * Vector3.up * left.palm.magnitude;
            var guideShoulder = transform.InverseTransformPoint(left.shoulder.position);
            float reach = left.arm.Length - .009f;
            // In a short thrust a broad-shouldered rider may otherwise pull the
            // guide hand too close to the butt. Bring the shaft towards the
            // guiding shoulder before solving the rear hand. Never extend the
            // strike or scale a bone. Both hands still have their own limits.
            float contact = Ramp(.72f, .93f, exit) * (1 - Ramp(.02f, .25f, drop));
            if (contact > 0)
            {
                var centre = guideShoulder + frontOffset - aim * .205f;
                var lineToGrip = hand - centre;
                if (lineToGrip.sqrMagnitude > reach * reach)
                {
                    var pull = lineToGrip.normalized * reach - lineToGrip;
                    hand += (pull - aim * Max(0, Vector3.Dot(pull, aim))) * contact;
                }
            }
            right.arm.Solve(transform, hand - rearOffset, elbow, gripFrame * right.gripBasis, follow: Ramp(0, .24f, exit));
            var grip = transform.InverseTransformPoint(right.wrist.position) + rearOffset;
            ReachCorrection = Vector3.Distance(grip, hand);
            float hold=Ramp(0,.31f,exit)*(1-Ramp(.06f,.75f,drop));
            right.arm.FitHand(transform,grip,elbow,gripFrame,right.gripBasis,right.palm.magnitude,hold,Ramp(0,.24f,exit),drive:true);
            GripError = Vector3.Distance(root.MultiplyPoint3x4(grip), PalmWorld);

            var start = grip - frontOffset;
            var line = start - guideShoulder;
            float along = Vector3.Dot(line, aim);
            float max = -along + Sqrt(Max(0, reach * reach - line.sqrMagnitude + along * along));
            float span = Clamp(max, .12f, Lerp(.47f, .367f, thrust));
            var front = start + aim * span;
            var forwardElbow = new Vector3(-.78f, -1, -.16f);
            // A foot soldier already starts to free the supporting arm
            // when stumbling. Leave ordinary recoveries and attacks intact.
            float loosen = .77f * Ramp(.22f, 1, StaggerStep);
            float release = Lerp(loosen, 1, Ramp(.054f, .66f, drop));
            if (release > 0)
            {
                // The free hand braces against the ground beside the rib cage
                // as the root rolls back, and takes weight before rising.
                var opened = Quaternion.LookRotation(Vector3.forward, new Vector3(-.91f, -.49f, -.32f));
                var plant = new Vector3(-.531f-.075f*RestWeight, .131f-.158f*RestWeight, -.175f);
                float support = 1 - Ramp(.27f, .51f, groundGap);
                plant += groundUp * ((.059f - groundGap - Vector3.Dot(plant, groundUp)) * support);
                front = Vector3.Lerp(front, plant - opened * Vector3.up * left.palm.magnitude, release)
                      + new Vector3(-.038f, -.10f, .077f) * Sin(PI * release);
                frontFrame = Quaternion.Slerp(frontFrame, opened, release);
                forwardElbow = Vector3.Lerp(forwardElbow, new Vector3(-1, -.58f, .91f), release);
                forwardElbow.x -= 1.14f * Sin(PI * release);
            }
            float join = Ramp(.18f, .93f, exit);
            if (join < 1)
            {
                front = Vector3.Lerp(leftGlove.point, front, join);
                frontFrame = Quaternion.Slerp(leftGlove.rotation * Quaternion.Inverse(left.gripBasis), frontFrame, join);
                forwardElbow = Vector3.Lerp(leftGlove.pole, forwardElbow, join);
            }
            left.arm.Solve(transform, front, forwardElbow, frontFrame * left.gripBasis, follow: Ramp(0, .24f, exit));
            var frontGrip=transform.InverseTransformPoint(ReinWorld);
            left.arm.FitHand(transform,frontGrip,forwardElbow,frontFrame,left.gripBasis,left.palm.magnitude,hold*(1-release),Ramp(0,.24f,exit));
            FrontGripDistance = join >= 1 && release <= 0 ? span : 0;
            FrontGripError = FrontGripDistance > 0 ?
                Vector3.Distance(root.MultiplyPoint3x4(grip + aim * span), ReinWorld) : 0;
            return root * Matrix4x4.TRS(grip+aim*(backGrip*(1-free)), shaft, Vector3.one);
        }

        public Matrix4x4 FootPose(Matrix4x4 pelvisFrame, float stride, float speed, float thrust, float brace,
                                  float drop, float dismount, float side, float hit) =>
            FootCombatPose(pelvisFrame, stride, speed, thrust, brace, drop, dismount, side, hit, 0);

        internal Matrix4x4 FootCombatPose(Matrix4x4 pelvisFrame, float stride, float speed, float thrust, float brace,
                                        float drop, float dismount, float side, float hit, float shortGrip)
        {
            if (!bound) throw new InvalidOperationException("[MarshalBody] Bind before FootPose");
            float scale = pelvisFrame.GetColumn(0).magnitude;
            if (scale < .0001f) { gameObject.SetActive(false); return pelvisFrame; }
            if (!gameObject.activeSelf) gameObject.SetActive(true);
            dismount = Clamp01(dismount);
            if (!captured && dismount < 1 && !takeoff)
            {
                var idle = new MountedLancePose(0, 0, 0, 0, Vector4.zero);
                Pose(pelvisFrame, in idle, 0, 0);
            }
            if (takeoff) ReadSeat();
            side = side < 0 ? -1 : 1;
            brace = Clamp01(brace);
            drop = Clamp01(drop);
            hit = Clamp01(hit) * (1 - drop);
            // The caller uses the negative quarter-stroke to wind up.
            thrust = Clamp(thrust, -.25f, 1) * (1 - drop) * (1 - brace);
            float moving = Ramp(0, .42f, Abs(speed)) * (1 - drop) * (1 - brace);
            float pulse = Sin(stride) * moving;
            float sway = Cos(stride) * moving;
            float hop = Sin(dismount * PI);
            float free = Ramp(0, .81f, dismount);
            transform.SetPositionAndRotation(pelvisFrame.GetColumn(3), pelvisFrame.rotation);
            transform.localScale = Vector3.one * scale;
            groundGap = float.IsFinite(FootGroundY) ? (transform.position.y - FootGroundY) / scale :
                Lerp(FootHeight - .23f * brace + .768f * (1 - dismount), .215f, drop);
            groundUp = Quaternion.Inverse(transform.rotation) * Vector3.up;
            level = Quaternion.FromToRotation(Vector3.up, groundUp);
            pelvis.position = transform.TransformPoint(seat + new Vector3(-.024f * sway + side * .046f * hop,
                -.021f * pulse * pulse - .022f * thrust - .014f * hit, .047f * thrust - .025f * hit) * free);
            var waist = Quaternion.Euler(7 + 10 * thrust + 19 * brace + 18 * hop - 14 * hit + 3 * Abs(pulse),
                16 - 20 * thrust + 5 * pulse + side * (10 * hit + 13 * hop), 3 * sway - side * (9 * hop + 10 * hit));
            waist = Quaternion.Slerp(waist, Quaternion.Euler(2, -6 * side, 3 * side), drop);
            var face = Quaternion.Euler(-3 - 3 * thrust + 6 * brace + 8 * hop - 9 * hit + 12 * drop,
                2 + side * (7 * hit + 22 * drop), -side * (8 * drop + 5 * hit));
            if (RestWeight>0)
                face*=Quaternion.Euler(-7*RestWeight,side*19*RestWeight,-side*7*RestWeight);
            if(Kata.sqrMagnitude>0){
                waist=Quaternion.AngleAxis(Kata.y,Vector3.up)*waist;
                face=Quaternion.AngleAxis(Kata.y*.67f,Vector3.up)*face;
            }
            var shoulder = waist * Quaternion.Euler(0, -12 - 11 * thrust, -4 * thrust);
            if (free < 1)
            {
                waist = Quaternion.Slerp(seatedSpine, waist, free);
                face = Quaternion.Slerp(seatedHead, face, free);
                if (weaponClavicle) shoulder = Quaternion.Slerp(seatedClavicle, shoulder, free);
            }
            var q = transform.rotation;
            spine.rotation = q * waist * spineRest;
            head.rotation = q * face * headRest;
            if (weaponClavicle) weaponClavicle.rotation = q * shoulder * clavicleRest;
            UpdateTorso(pelvisFrame);
            Step(left, in leftBoot, -1, stride, moving, brace, drop, dismount, side);
            Step(right, in rightBoot, 1, stride, moving, brace, drop, dismount, side);
            float shortAim = Clamp01(shortGrip) * Max(0, thrust) * Clamp01((scale - .91f) * 2.4f);
            return FootSpear(pelvisFrame, pulse, thrust, brace, drop, dismount, side, hit, shortAim);
        }

#if UNITY_EDITOR
        // Isolated editor entry point. No battle director, service or live inputs.
        public static void CheckFootMotion()
        {
            var catalog = Resources.Load<Fenghuo.Game.Core.ExternalModelCatalog>("Siege/ExternalModelCatalog");
            if (!catalog || !catalog.marshalPrefab)
                throw new InvalidOperationException("[MarshalFoot] Missing marshal prefab");
            var body = UnityEngine.Object.Instantiate(catalog.marshalPrefab.GetComponent<MountedBodyRig>());
            try
            {
                body.Bind(Color.white);
                body.VerifyFootMotion();
            }
            finally { UnityEngine.Object.DestroyImmediate(body.gameObject); }
        }

        // Compare the forearm with the four proximal finger joints. Socket
        // direction alone includes fist curl and can misdiagnose a good grip.
        readonly struct WristMeasure
        {
            readonly Side hand;
            readonly Vector3 local;
            internal WristMeasure(Side side)
            {
                hand=side;
                Vector3 centre=Vector3.zero;
                int count=0;
                foreach(var joint in side.wrist.GetComponentsInChildren<Transform>())
                {
                    var id=joint.name;
                    if(!id.EndsWith("HandIndex1",StringComparison.OrdinalIgnoreCase)&&
                       !id.EndsWith("HandMiddle1",StringComparison.OrdinalIgnoreCase)&&
                       !id.EndsWith("HandRing1",StringComparison.OrdinalIgnoreCase)&&
                       !id.EndsWith("HandPinky1",StringComparison.OrdinalIgnoreCase))continue;
                    centre+=joint.position;
                    count++;
                }
                if(count!=4)throw new InvalidOperationException("[MarshalWrist] Expected four proximal finger joints on "+side.wrist.name);
                local=side.wrist.InverseTransformPoint(centre*.25f);
                if(local.sqrMagnitude<1e-10f)throw new InvalidOperationException("[MarshalWrist] Invalid hand axis");
            }
            internal float Degrees=>Vector3.Angle(hand.wrist.position-hand.elbow.position,hand.wrist.TransformVector(local));
        }

        // Isolated reach envelopes for the three techniques in MarshalArts.
        // No simulated gift, instance of the battle director or game tick.
        public void VerifyArtReach()
        {
            static float Ease(float t) => SmoothStep(0, 1, Clamp01(t));
            float minSpacing=float.PositiveInfinity, maxFront=0, maxPalm=0, maxRear=0,maxWrist=0;
            var rearHand=new WristMeasure(right);
            var guideHand=new WristMeasure(left);
            int count=0;
            FootGroundY=0;
            try
            {
                foreach (float size in new[]{.87f, 1.32f})
                foreach (int side in new[]{-1,1})
                for(int form=0;form<3;form++)
                for(int k=0;k<=90;k++)
                {
                    float hit=form==0?.60f:form==1?.73f:.85f;
                    float t=k*(hit+.72f)/90f, send=Ease((t-hit+.27f)/.285f);
                    float rest=1-Ease((t-hit-.097f)/.51f),pulse=Ease(t/.2f)*rest;
                    float load=Ease(t/(hit-.26f))*(1-send), force=send*rest;
                    float thrust=Clamp(force-.23f*load,-.25f,1);
                    float sweep=Lerp(74,-81,Ease((t-hit+.23f)/.46f))*pulse;
                    float wind=form==0?19*load-6*force*(1-send):form==1?sweep:side*28*load;
                    float spin=form!=2?wind:side*100.1f*Ease((t-.12f)/(hit-.19f))*rest;
                    float dip=form==0?.12f*load:form==1?.052f*pulse:.11f*load;
                    var q=Quaternion.Euler(0,side*124,0);
                    var saddle=Matrix4x4.TRS(new Vector3(2,1.75f*size,6),q,Vector3.one*size);
                    MountedArt(spin,form,side,t);
                    var art=new Vector4(spin+10*thrust,(Clamp((size-1)*11,0,8)+5)*force-6*load,
                        Clamp(spin*.64f,-66,66)+10*thrust,.115f*load-dip*.22f);
                    var pose=new MountedLancePose(0,0,thrust,0,art);
                    var grip=Pose(saddle,in pose,0,0);
                    maxPalm=Max(maxPalm,Vector3.Distance(saddle.MultiplyPoint3x4(grip),PalmWorld));
                    maxRear=Max(maxRear,ReachCorrection);
                    maxWrist=Max(maxWrist,Max(rearHand.Degrees,guideHand.Degrees));
                    Kata=new Vector4(wind+3.4f*force,Clamp(wind*.64f,-56,56),.082f*load,.11f*force);
                    var ground=Matrix4x4.TRS(new Vector3(2,FootHeight*size-dip,6),q,Vector3.one*size);
                    var weapon=FootPose(ground,2*PI*t,form==2?.61f:form==0?.4f:0,thrust,0,0,1,side,0);
                    minSpacing=Min(minSpacing,FrontGripDistance);
                    maxFront=Max(maxFront,FrontGripError);
                    maxWrist=Max(maxWrist,Max(rearHand.Degrees,guideHand.Degrees));
                    maxPalm=Max(maxPalm,Vector3.Distance(weapon.MultiplyPoint3x4(Vector3.zero),PalmWorld));
                    count++;
                }
            }
            finally { Kata=Vector4.zero; }
            var bodyId=string.IsNullOrEmpty(outfitId)?name.Replace("(Clone)",""):outfitId;
            var info=$"body={bodyId} paired={count} spacing={minSpacing:F4}m fore={maxFront:G5}m palm={maxPalm:G5}m seatAdjust={maxRear:F4}m wrist={maxWrist:F1}deg";
            if(!(minSpacing>.18f&&maxFront<.001f&&maxPalm<.001f&&float.IsFinite(maxRear)&&maxWrist<60))
                throw new InvalidOperationException("[MarshalArts] "+info);
            Debug.Log("[MarshalArts] PASS "+info);
        }

        public void VerifyFootMotion()
        {
            static void Check(bool ok, string info)
            {
                if (!ok) throw new InvalidOperationException("[MarshalFoot] " + info);
            }
            Check(FootHeight > .84f && FootHeight < 1.14f && FootStride > .9f, "leg calibration");
            FootGroundY = .63f;
            float error = 0, slide = 0, maxWrist=0;
            var rearHand=new WristMeasure(right);
            var guideHand=new WristMeasure(left);
            int samples = 0;
            foreach (int side in new[] { -1, 1 })
            {
                float size = side < 0 ? .87f : 1.32f;
                var yaw = Quaternion.Euler(0, side * 131, 0);
                var centre = new Vector3(7, FootGroundY, -19);
                Matrix4x4 Root(float y, float pitch, float z = 0) =>
                    Matrix4x4.TRS(centre + yaw * new Vector3(0, y, z) * size, yaw * Quaternion.Euler(pitch, 0, 0), Vector3.one * size);
                void Grip(Matrix4x4 spear, bool both)
                {
                    samples++;
                    error = Max(error, Vector3.Distance(PalmWorld, spear.MultiplyPoint3x4(Vector3.zero)));
                    if (both)
                    {
                        maxWrist=Max(maxWrist,Max(rearHand.Degrees,guideHand.Degrees));
                        Check(FrontGripDistance > .18f, $"guide hand spacing {FrontGripDistance:F4}m at sample {samples} on {outfitId}");
                        error = Max(error, Vector3.Distance(ReinWorld, spear.MultiplyPoint3x4(Vector3.forward * FrontGripDistance)));
                    }
                    Check(float.IsFinite(Torso.m13) && error < .001f, "hand alignment or cloak frame");
                }
                var mountedFrame = Root(1.75f, 0);
                var rider = new MountedLancePose(0, .3f, .13f, 0, Vector4.zero);
                Pose(mountedFrame, in rider, 0, 0);
                maxWrist=Max(maxWrist,Max(rearHand.Degrees,guideHand.Degrees));
                Vector3 seatHand = PalmWorld, seatBoot = left.ankle.position;
                var elbow = left.elbow.rotation;
                for (int k = 0; k <= 72; k++)
                {
                    float t = k / 72f;
                    var root = Root(Lerp(1.75f, FootHeight, Ramp(.53f, .83f, t)), 16 * Sin(PI * t));
                    Grip(FootPose(root, 0, 0, 0, 0, 0, t, side, 0), t >= .94f);
                    if (k == 0) Check(Vector3.Distance(PalmWorld, seatHand) < .001f &&
                                      Vector3.Distance(left.ankle.position, seatBoot) < .001f, "jump on leaving saddle");
                    Check(Quaternion.Angle(elbow, left.elbow.rotation) < 60, "forearm roll discontinuity");
                    elbow = left.elbow.rotation;
                }
                var anchor = left.ankle.position;
                for (int k = 0; k <= 120; k++)
                {
                    float t = k / 120f;
                    var frame = Root(FootHeight, 0, side * FootStride * t);
                    var weapon = FootPose(frame, side * t * 2 * PI, side, Lerp(-.25f, 1, t), 0, 0, 1, side, Sin(PI * t));
                    Grip(weapon, true);
                    if (k == 0) anchor = left.ankle.position;
                    if (t <= .25f) slide = Max(slide, Vector3.Distance(left.ankle.position, anchor));
                    if (k == 120)
                    {
                        var tip = frame.inverse.MultiplyPoint3x4(weapon.MultiplyPoint3x4(Vector3.forward * MountedLancePose.BladeTip));
                        Check(Abs(tip.x) < .13f && tip.z > 2.7f, "off-axis thrust");
                    }
                }
                Check(slide < .002f, "support foot drift");
                for (int k = 0; k <= 48; ++k)
                {
                    float t = k / 48f;
                    float shift = 1.08f * Clamp01(t * 4);
                    var pose = FootCombatPose(Root(FootHeight, 0), 0, 0, Lerp(-.25f, 1, t),
                        0, 0, 1, side, Sin(PI * t), shift);
                    Grip(pose, true);
                    var pike = PlaceSpear(pose, shift);
                    var rear = pike.inverse.MultiplyPoint3x4(PalmWorld);
                    var fore = pike.inverse.MultiplyPoint3x4(ReinWorld);
                    Check(rear.z >= -.001f && rear.z <= shift + .001f && fore.z > rear.z &&
                        fore.z < MountedLancePose.BladeRoot - .119f, "hands outside the shaft");
                    Check(pike.MultiplyPoint3x4(Vector3.back * SpearTail).y >= FootGroundY + .059f &&
                        pike.MultiplyPoint3x4(Vector3.forward * MountedLancePose.BladeTip).y > FootGroundY,
                        "short grip touches ground");
                }
                var down = Root(.215f, -88);
                var fallen = FootPose(down, 0, 0, 0, 0, 1, 1, side, 0);
                Grip(fallen, false);
                Check(ReinWorld.y > FootGroundY && ReinWorld.y < FootGroundY + .095f * size, "bracing palm height");
                Check(fallen.MultiplyPoint3x4(Vector3.forward * MountedLancePose.BladeTip).y >= FootGroundY,
                    "buried spear");
                var boot = right.ankle.position;
                FootPose(down, 3, 0, 0, 0, 1, 1, side, 1);
                Check(Vector3.Distance(boot, right.ankle.position) < .001f, "fallen pose moved");
                for (int k = 0; k <= 60; k++)
                {
                    float t = k / 60f, sit = Ramp(.19f, .61f, t), fold = Ramp(.45f, .81f, t);
                    float brace = fold * (1 - Ramp(.77f, 1, t));
                    float drop = 1 - .79f * sit - .21f * fold;
                    float height = Lerp(.215f, FootHeight, fold) - .23f * brace + .062f * sit * (1 - fold);
                    var twist = yaw * Quaternion.Euler(-88 * drop + 17 * brace, 9 * side * Sin(PI * t), -12 * side * Sin(PI * t));
                    var root = Matrix4x4.TRS(centre + Vector3.up * (height * size), twist, Vector3.one * size);
                    var lifted = FootPose(root, 0, 0, 0, brace, drop, 1, side, 0);
                    Grip(lifted, drop < .05f);
                    Check(lifted.MultiplyPoint3x4(Vector3.back * SpearTail).y > FootGroundY + .022f * size &&
                          lifted.MultiplyPoint3x4(Vector3.forward * MountedLancePose.BladeTip).y > FootGroundY,
                          "buried spear on recovery: " + t);
                    Check(left.ankle.position.y > FootGroundY && right.ankle.position.y > FootGroundY, "buried foot");
                }

                // Lethal stumble is one-way, with no attack or recovery loop.
                CatchStep(centre, side * 131, size);
                anchor = left.ankle.position;
                for (int k = 1; k <= 30; k++)
                {
                    float t = StaggerStep = k / 30f;
                    float crouch = Ramp(.27f, 1, t);
                    Grip(FootPose(Root(FootHeight - .23f * crouch, 0), 0, 0, 0, crouch, 0, 1, side, 0), t <= .2f);
                    if (t < .43f) Check(Vector3.Distance(anchor, left.ankle.position) < .002f, "stumble support lost");
                }
                for (int k = 1; k <= 48; k++)
                {
                    float t = Min(1, k / 24f);
                    float fold = SmoothStep(0, 1, t);
                    RestWeight = Ramp(24, 48, k);
                    var frame = Root(Lerp(FootHeight - .23f, .215f, t * t) - .009f * RestWeight, -88 * fold);
                    var weapon = FootPose(frame, 0, 0, 0, 1 - fold, fold, 1, side, 0);
                    Grip(weapon, false);
                    Check(weapon.MultiplyPoint3x4(Vector3.back * SpearTail).y > FootGroundY &&
                          weapon.MultiplyPoint3x4(Vector3.forward * MountedLancePose.BladeTip).y > FootGroundY,
                          "fallen spear below ground");
                }
                var settled = Root(.206f, -88);
                var palm = PalmWorld;
                boot = right.ankle.position;
                var crown = head.position;
                FootPose(settled, 3, 0, 0, 0, 1, 1, side, 0);
                Check(Vector3.Distance(boot, right.ankle.position) < .001f && Vector3.Distance(palm, PalmWorld) < .001f &&
                      Vector3.Distance(crown, head.position) < .001f, "settled pose drift");
                StaggerStep = RestWeight = 0;
            }
            Check(maxWrist<60,$"excessive wrist bend {maxWrist:F1}deg");
            Debug.Log($"[MarshalFoot] PASS samples={samples} height={FootHeight:F4}m stride={FootStride:F4}m maxGripError={error:G4}m slide={slide:G4}m wrist={maxWrist:F1}deg");
        }
#endif

        public void Release()
        {
            gameObject.SetActive(false);
            Destroy(gameObject);
        }
    }
}
