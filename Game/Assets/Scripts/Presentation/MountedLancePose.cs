using UnityEngine;
using static UnityEngine.Mathf;

namespace Fenghuo.Game.Presentation
{
    // Bind points from Blender/court.py and anatomy.py in the seated rider's frame.
    // Solve once per rider. The weapon mesh, contact segment and skinned fingers all
    // use the same grip and rotation, independent of rendering and simulation clocks.
    public readonly struct MountedLancePose
    {
        static readonly Vector3 Shoulder=new(.272f,.475f,.005f), Elbow=new(.385f,.205f,.055f);
        static readonly Vector3 Hand=new(.252f,.281f,.423f);
        static readonly Vector3 Wrist=Hand-(Hand-Elbow).normalized*.076f;
        static readonly float UpperLength=(Elbow-Shoulder).magnitude, ForeLength=(Wrist-Elbow).magnitude;
        public const float BladeRoot=1.72f, BladeTip=2.66f;
        public readonly Quaternion Shaft,Waist;
        public readonly Vector3 Grip,Shift;
        internal readonly Vector4 Motion,Contact,Upper,Fore,Palm;

        static Quaternion Pitch(float degrees){
            float a=degrees*(Deg2Rad*.5f);
            return new Quaternion(Sin(a),0,0,Cos(a));
        }
        static Quaternion Yaw(float degrees){
            float a=degrees*(Deg2Rad*.5f);
            return new Quaternion(0,Sin(a),0,Cos(a));
        }
        static Vector4 Pack(Quaternion q)=>new(q.x,q.y,q.z,q.w);
        static Vector4 Align(Vector3 bind,Vector3 bent){
            Vector3 v=Vector3.Cross(bind,bent);
            float w=Sqrt(bind.sqrMagnitude*bent.sqrMagnitude)+Vector3.Dot(bind,bent);
            if(w<.0000001f){
                Vector3 axis=Vector3.Cross(bind,Vector3.right).normalized;
                return new Vector4(axis.x,axis.y,axis.z,0);
            }
            return new Vector4(v.x,v.y,v.z,w).normalized;
        }

        public MountedLancePose(int index,float run,float thrust,float breath,Vector4 art){
            // Art is additional shaft yaw, down pitch, chest yaw (degrees) and lift
            // (metres). The torso carries the shoulder, never a second shaft rotation.
            Shaft=Yaw(-10*thrust+art.x)*Pitch(-26+38*thrust-7*run+2*breath+art.y);
            var palm=Shaft*Pitch(26);
            Waist=Yaw(-11*thrust+art.z);
            Shift=new Vector3(0,0,.045f*thrust);
            var shoulder=Waist*Shoulder+Shift;
            var desired=Hand+new Vector3(-.035f*thrust+.095f*Sin(art.x*Deg2Rad),
                -.02f*thrust+art.w,.22f*thrust);
            var toWrist=palm*(Wrist-Hand);
            var line=desired+toWrist-shoulder;
            float length=line.magnitude;
            var axis=length>.00001f?line/length:Vector3.forward;
            // Preserve a slight elbow bend even at full extension. If the target is
            // out of reach, the weapon follows the hand rather than stretching the arm.
            float reach=Clamp(length,.16f,UpperLength+ForeLength-.004f);
            var wrist=shoulder+axis*reach;
            Grip=wrist-toWrist;
            var pole=Waist*(Elbow-Shoulder);
            pole-=axis*Vector3.Dot(axis,pole);
            if(pole.sqrMagnitude<.000001f)pole=Vector3.Cross(axis,Vector3.forward);
            float along=(UpperLength*UpperLength-ForeLength*ForeLength+reach*reach)/(2*reach);
            var elbow=shoulder+axis*along+pole.normalized*Sqrt(Max(0,UpperLength*UpperLength-along*along));
            Upper=Align(Elbow-Shoulder,elbow-shoulder);
            Fore=Align(Wrist-Elbow,wrist-elbow);
            Palm=Pack(palm);
            // Patina's mounted branch receives sin/cos from the same quaternion
            // used by the physical cloak collar, plus the solved grip and joint arcs.
            Motion=new Vector4(index,run,thrust,2*Waist.y*Waist.w);
            Contact=new Vector4(Grip.x,Grip.y,Grip.z,1-2*Waist.y*Waist.y);
        }

        // Independent mirror of Patina's quaternion, shoulder and wrist transforms.
        // No graphics device, scene or native physics calls required for this test.
        static Vector3 Skin(Vector4 q,Vector3 p){
            Vector3 v=new(q.x,q.y,q.z);
            return p+2*Vector3.Cross(v,Vector3.Cross(v,p)+p*q.w);
        }
        public static float Verify(){
            float error=0;
            for(int i=-4;i<=12;i++)for(int j=-4;j<=4;j++)for(int k=0;k<=2;k++){
                float t=i/12f;
                var art=new Vector4(j*12,j*5,-j*7,.06f*j);
                var p=new MountedLancePose(i,.5f*k,t,Sin(i+j),art);
                var a=p.Motion;var b=p.Contact;
                var shoulder=new Vector3(Shoulder.x*b.w+Shoulder.z*a.w,Shoulder.y,
                    Shoulder.z*b.w-Shoulder.x*a.w+.045f*a.z);
                Vector3 grip=new(b.x,b.y,b.z);
                var wrist=grip+Skin(p.Palm,Wrist-Hand);
                var elbow=shoulder+Skin(p.Upper,Elbow-Shoulder);
                var opposite=wrist+Skin(p.Fore,Elbow-Wrist);
                error=Max(error,(elbow-opposite).magnitude);
                error=Max(error,(grip-p.Grip).magnitude);
                var direction=Skin(p.Palm,new Vector3(0,.43837115f,.89879405f));
                var shaft=p.Shaft*Vector3.forward;
                error=Max(error,((direction-shaft)*BladeTip).magnitude);
                error=Max(error,Abs((elbow-shoulder).magnitude-UpperLength));
                error=Max(error,Abs((wrist-elbow).magnitude-ForeLength));
                if(float.IsNaN(error)||error>.0001f)
                    throw new System.InvalidOperationException($"Mounted grip mismatch at {i}/{j}/{k}: {error} m");
            }
            return error;
        }
    }
}
