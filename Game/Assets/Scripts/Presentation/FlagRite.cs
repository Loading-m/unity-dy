using UnityEngine;
using static UnityEngine.Mathf;

namespace Fenghuo.Game.Presentation
{
    // One deposing infantryman, one central bearer and up to two allied bearers.
    // All grips come from the same two baked campaign poses. No combatants spawn.
    public sealed class FlagRite : ScriptableObject
    {
        public const float Release=1.73f, Impact=2.58f, Plant=4.19f, Cry=4.45f, Duration=6.90f;
        public const int FPS=40;
        // The second bearer waits on the lower step until the socket is free.
        public static float Approach(float t,bool planting)=>planting?(t-1.31f)*.79f/1.04f:t;
        public const float Scale=2.82f;
        public static readonly Vector3 Socket=new(0,1.12f,SceneBuilder.BattlefieldScenes.Flag);
        public static readonly Quaternion Set=Quaternion.Euler(0,-75,3);
        public static float Ramp(float t,float a,float b)=>SmoothStep(0,1,InverseLerp(a,b,t));
        public readonly struct Shaft
        {
            public readonly Quaternion orientation;
            public readonly Vector3 origin,grip;
            public Vector3 Direction=>orientation*Vector3.up;
            public Matrix4x4 Matrix=>Matrix4x4.TRS(origin,orientation,Vector3.one*Scale);
            public Shaft(Vector3 centre,Quaternion rotation,float slide){
                grip=centre;orientation=rotation;origin=centre-rotation*Vector3.up*slide;
            }
        }
        public static Shaft OldStandard(float t){
            if(t<=Release){
                float brace=Ramp(t,.36f,.84f),heave=Ramp(t,.85f,1.32f);
                float sweep=Ramp(t,1.26f,1.97f);
                float slide=1-.195f*brace;
                var grip=Socket+Set*Vector3.up*slide+
                    new Vector3(-.04f*heave-.5f*sweep,.68f*heave-.19f*sweep,-.09f*heave-.39f*sweep);
                var rot=Quaternion.Euler(-6*heave,0,38*sweep-4*Sin(PI*heave))*Set;
                return new Shaft(grip,rot,slide);
            }
            // Integrate the released pole about its centre of mass. The ferrule
            // touches first; the free end follows and loses energy in the dust.
            var launch=OldStandard(Release);
            const float pivot=2.82f;
            var a=launch.origin+launch.Direction*pivot;
            Vector3 end=new(-4.64f,.707f,94.98f);
            float flight=Impact-Release;
            float u=Clamp01((t-Release)/flight);
            float settle=Max(0,t-Impact);
            var mass=Vector3.Lerp(a,end,u)+Vector3.up*(.5f*9.81f*flight*flight*u*(1-u));
            float bump=Abs(Sin(16*settle))*Exp(-8*settle);
            mass+=new Vector3(-.2f*Ramp(settle,0,.37f),.137f*bump,-.05f*Ramp(settle,0,.4f));
            var rotation=Quaternion.Slerp(launch.orientation,Quaternion.Euler(0,0,90),u);
            rotation=Quaternion.AngleAxis(1.54f*bump,Vector3.forward)*rotation;
            var shaft=rotation*Vector3.up;
            float clearance=.7f+Max(shaft.y*(pivot+.62f),-shaft.y*(7.7f-pivot));
            mass.y=Max(mass.y,clearance);
            return new Shaft(mass,rotation,pivot);
        }
        public static Shaft NewStandard(float t){
            float step=Ramp(Approach(t,true),0,.79f),ready=Ramp(t,1.8f,2.48f);
            float sweep=Ramp(t,2.48f,3.09f),returning=Ramp(t,3.08f,3.59f);
            float align=Ramp(t,3.53f,3.985f),plant=Ramp(t,3.975f,Plant);
            float recoil=Max(0,t-Plant);
            float lean=-17-8*ready+44*sweep-34*returning+15*align;
            lean+=Sin(recoil*17)*Exp(-6.3f*recoil)*1.9f;
            var rot=Quaternion.Euler(-4*(1-align),0,lean)*Set;
            float slide=.775f+.225f*plant;
            Vector3 lifted=Socket+Set*Vector3.up*.775f+Vector3.up*.674f;
            var grip=Socket+new Vector3(.94f-.56f*step-.23f*sweep+.31f*returning,
                .91f+.25f*step+.173f*ready+.069f*sweep-.025f*returning,
                -1+.68f*step-.038f*sweep);
            grip=Vector3.Lerp(grip,lifted,align);
            grip=Vector3.Lerp(grip,Socket+Set*Vector3.up,plant);
            return new Shaft(grip,rot,slide);
        }
        // Identical transforms for hands and staff. The two allies approach from
        // behind the dais, beyond the limit of live troops and fallen soldiers.
        // Their pennons pivot about the shaft, never through the bearer's hands.
        public readonly struct Place
        {
            readonly int wing;
            public Place(int side){wing=side;}
            public float Frame(float t){
                // Offset the preparation and the sweep. Come together on the blow.
                float phase=Ramp(t,1.23f,2.54f)*(1-Ramp(t,2.95f,3.89f));
                return t+wing*.072f*phase;
            }
            public Vector3 Shift(float t){
                if(wing==0)return Vector3.zero;
                // First tread starts at z=97.245. The upper foot rests on the
                // second tread. The wooden balustrades begin at x=+/-4.4.
                return new Vector3(wing<0?-3.15f:2.79f+.35f*Ramp(t,1.58f,2.34f),.01f+.016f*Ramp(t,1.48f,2.31f),2.134f);
            }
            public Shaft Standard(float t) {
                var main=NewStandard(Frame(t));
                if(wing==0)return main;
                return new Shaft(main.grip+Shift(t),main.orientation*Quaternion.Euler(0,wing<0?-175:-25,0),
                    Vector3.Dot(main.grip-main.origin,main.Direction));
            }
            public float Size=>wing==0?Scale:1.68f;
            public Matrix4x4 Matrix(float t,bool flanked) {
                var staff=Standard(t);
                var turn=staff.orientation;
                if(wing==0&&flanked)turn*=Quaternion.Euler(0,-39*Ramp(t,2.68f,3.94f),0);
                return Matrix4x4.TRS(staff.origin,turn,Vector3.one*Size);
            }
        }
        [System.Serializable]
        public class Actor
        {
            public GameObject model;
            public Mesh repaired;
            public Vector3 bindOffset,scale;
            public Quaternion bind;
            public int hip,count;
            public int[] tracked;
            public Vector3[] hipPositions,origins;
            public Quaternion[] bones,turns;
        }
        public Actor[] bearers;
        public sealed class Player
        {
            readonly Transform frame;
            readonly Transform[] transforms;
            readonly Actor take;
            readonly Material material;
            readonly MountedBodyRig.Chain lowerFoot,upperFoot;
            float ankleHeight;
            public readonly Place place;
            public Player(Actor track,Material original,Color team,int wing=0){
                take=track;place=new Place(wing);
                frame=new GameObject("夺旗手").transform;
                var root=Instantiate(take.model,frame,false);
                var anim=root.GetComponent<Animator>();
                if(anim)anim.enabled=false;
                transforms=root.GetComponentsInChildren<Transform>(true);
                root.transform.localScale=take.scale;
                root.transform.localPosition=take.bindOffset;
                root.transform.localRotation=take.bind;
                var skin=root.GetComponentInChildren<SkinnedMeshRenderer>(true);
                if(take.repaired)skin.sharedMesh=take.repaired;
                skin.updateWhenOffscreen=true;
                material=new Material(original){enableInstancing=false,hideFlags=HideFlags.DontSave};
                material.SetFloat("_UseVAT",0);
                material.SetColor("_Team",team);
                skin.sharedMaterial=material;
                if(wing!=0){
                    MountedBodyRig.Chain Leg(string suffix){
                        var tip=System.Array.Find(transforms,b=>b.name.EndsWith(suffix,System.StringComparison.Ordinal));
                        if(!tip||!tip.parent||!tip.parent.parent)return null;
                        return new MountedBodyRig.Chain(frame,tip.parent.parent,tip.parent,tip);
                    }
                    lowerFoot=Leg("LeftFoot");upperFoot=Leg("RightFoot");
                }
                Pose(0);
            }
            public void Pose(float time){
                float cursor=Clamp(place.Frame(time)*FPS,0,take.count-1);
                int a=FloorToInt(cursor),b=Min(a+1,take.count-1);
                float u=cursor-a;
                frame.SetPositionAndRotation(place.Shift(time)+Vector3.Lerp(take.origins[a],take.origins[b],u),
                    Quaternion.Slerp(take.turns[a],take.turns[b],u));
                transforms[take.hip].localPosition=Vector3.Lerp(take.hipPositions[a],take.hipPositions[b],u);
                int n=take.tracked.Length;
                for(int i=0;i<n;i++)transforms[take.tracked[i]].localRotation=
                    Quaternion.Slerp(take.bones[n*a+i],take.bones[n*b+i],u);
                if(lowerFoot==null||upperFoot==null)return;
                if(time==0)ankleHeight=Clamp(upperFoot.end.position.y-.626f,.06f,.19f);
                // The baked stride climbs the central plinth, whose top two
                // landings differ from the palace stairs. Adapt only the legs.
                float step=Approach(place.Frame(time),true);
                Tread(lowerFoot,Ramp(step,.335f,.79f),false,time);
                Tread(upperFoot,Ramp(step,.04f,.405f),true,time);
            }
            void Tread(MountedBodyRig.Chain leg,float planted,bool upper,float t){
                var foot=leg.end.position;
                var shift=place.Shift(t);
                if(shift.x>0)foot.x+=Lerp(2.79f,3.14f,planted)-shift.x;
                var landing=upper?1.083f:.853f;
                var original=upper?1.154f:.789f;
                foot.y+=planted*(landing-original-shift.y);
                foot.y=Lerp(foot.y,landing+ankleHeight,Ramp(planted,.86f,1));
                var pole=frame.InverseTransformDirection(leg.mid.position-leg.root.position);
                leg.Solve(frame,frame.InverseTransformPoint(foot),pole,Quaternion.Inverse(frame.rotation)*leg.end.rotation);
            }
            public void Release(){
                if(frame){frame.gameObject.SetActive(false);Destroy(frame.gameObject);}
                if(material)Destroy(material);
            }
        }
    }
}
