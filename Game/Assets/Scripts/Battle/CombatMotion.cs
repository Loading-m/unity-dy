using UnityEngine;
using static UnityEngine.Mathf;

namespace Fenghuo.Game.Battle
{
    // World-space collision proxies for the instanced meshes. All points are in metres.
    public static class CombatMotion
    {
        static float Ease(float t,float start,float end) => SmoothStep(0,1,InverseLerp(start,end,t));

        // Form zero is the original diagonal cut / level thrust. These
        // counts are also the contract for the FBX baker and VAT shader.
        public static int ExtraForms(int role)=>role==0?3:role==1?2:0;

        // The recovery travels on a separate arc, so it cannot play the cut backwards.
        // Both channels have zero velocity at either end of the existing attack period.
        public static float StrikePose(int role,float t,out float recovery)
        {
            bool cut=role==0;
            recovery=Ease(t,.535f,.746f)*(1-Ease(t,.746f,.995f));
            // Chamber the shaft at the rear hip and level it *before* advancing.
            // Otherwise the spearhead can already be beyond an opponent at guard range.
            if(!cut)recovery-=Ease(t,.035f,.304f)*(1-Ease(t,.373f,.522f));
            float coil=cut?.46f:.34f;
            return -coil*Ease(t,0,cut?.267f:.284f)
                +(1+coil)*Ease(t,cut?.247f:.259f,cut?.561f:.535f)
                -.18f*Ease(t,.555f,.705f)-.82f*Ease(t,.674f,.988f);
        }

        public static Vector3 Weapon(int role, bool tip, float strike, float recovery=0)
        {
            // Court's saber and pike pivot around their actual right-hand grips.
            // Same X rotation followed by Y rotation as the Patina vertex pass.
            bool cut=role==0;
            Vector3 p=cut ?
                (tip ? new Vector3(.305f,1.913f,.97f) : new Vector3(.29f,1.202f,.47f)) :
                (tip ? new Vector3(-.075f,2.255f,2.091f) : new Vector3(.025f,1.956f,1.681f));
            Vector3 pivot=cut?new Vector3(.29f,1.032f,.388f):new Vector3(.3072f,.96f,.315816f);
            float chamber=Max(-recovery,0);
            recovery=Max(0,recovery);
            float back=Max(-strike,0);
            float pitch=(cut?1.26f:.59f)*strike+(cut?.29f:.095f)*recovery+.408f*chamber;
            float yaw=(cut?-.29f:.042f)*strike+(cut?.40f:-.094f)*recovery;
            Vector3 shift=cut
                ? new Vector3(-.166f*strike+.097f*recovery,.39f*back-.057f*strike-.087f*recovery,.173f*strike-.078f*recovery)
                : new Vector3(-.051f*strike+.059f*chamber,.072f*strike+.044f*recovery+.071f*chamber,
                    .185f*strike-.106f*recovery-.292f*chamber);
            var q=p-pivot;
            float z=q.z*Cos(pitch)+q.y*Sin(pitch);
            return pivot+shift+new Vector3(q.x*Cos(yaw)+z*Sin(yaw),
                q.y*Cos(pitch)-q.z*Sin(pitch),z*Cos(yaw)-q.x*Sin(yaw));
        }

        // The shield's swept central axis is 94 mm high. Use the same
        // midpoint for the rig, the contact effect and the defensive volume.
        public const float GuardHalfHeight=.047f;
        public static Vector3 GuardAxisBase(float reach)=>
            new(-.291f+.234f*reach,.98f+.173f*reach,.5f+.093f*reach);
        public static Vector3 GuardCentre(float reach)=>GuardAxisBase(reach)+Vector3.up*GuardHalfHeight;

        // Closest points of two finite segments, including a point or parallel edges.
        public static float DistanceSquared(Vector3 a,Vector3 b,Vector3 c,Vector3 d,out Vector3 contact)
        {
            const float epsilon=.000001f;
            Vector3 u=b-a,v=d-c,w=a-c;
            float uu=u.sqrMagnitude,vv=v.sqrMagnitude;
            float uv=Vector3.Dot(u,v),uw=Vector3.Dot(u,w),vw=Vector3.Dot(v,w);
            float det=uu*vv-uv*uv;
            float s=det>epsilon?Clamp01((uv*vw-uw*vv)/det):0;
            float t=vv>epsilon?Clamp01((uv*s+vw)/vv):0;
            if(uu>epsilon)s=Clamp01((uv*t-uw)/uu);
            contact=a+s*u;
            return (contact-c-t*v).sqrMagnitude;
        }

        // For a high attack a single fat torso capsule would turn every
        // near miss into a hit. Sweep the sharpened length against the joint
        // below the helmet, then test ordinary armour around and below it.
        // Check the earliest region touched, even on a long simulation step.
        public static bool HighContact(Vector3 h0,Vector3 t0,Vector3 h1,Vector3 t1,
            Vector3 feet,Vector3 head,float scale,float weakRadius,out Vector3 point,out bool decisive) =>
            HighContact(h0,t0,h1,t1,feet,head,scale,weakRadius,out point,out decisive,out _);

        internal static bool HighContact(Vector3 h0,Vector3 t0,Vector3 h1,Vector3 t1,
            Vector3 feet,Vector3 head,float scale,float weakRadius,out Vector3 point,out bool decisive,out float fraction)
        {
            fraction=0;
            Vector3 crown=head+.185f*scale*Vector3.up,throat=head-.064f*scale*Vector3.up;
            Vector3 chest=Vector3.Lerp(head,feet,.218f), hip=feet+.435f*scale*Vector3.up;
            int steps=Clamp(CeilToInt(Max((h1-h0).magnitude,(t1-t0).magnitude)/.047f),1,40);
            float r=Clamp(weakRadius,0,.115f)*scale;
            decisive=false;
            for(int j=0;j<=steps;j++){
                float k=fraction=j/(float)steps;
                var blade=Vector3.Lerp(h0,h1,k);
                var pointEnd=Vector3.Lerp(t0,t1,k);
                var sharp=Vector3.Lerp(blade,pointEnd,.14f);
                if(r>0&&DistanceSquared(sharp,pointEnd,throat,head+.012f*scale*Vector3.up,out point)<=r*r){
                    decisive=true;return true;
                }
                if(DistanceSquared(blade,pointEnd,hip,chest,out point)<=.08066f*scale*scale||
                   DistanceSquared(blade,pointEnd,head+.109f*scale*Vector3.up,crown,out point)<=.01563f*scale*scale)
                    return true;
            }
            point=default;return false;
        }

        public static bool Swept(Vector3 h0,Vector3 t0,Vector3 h1,Vector3 t1,
                                 Vector3 a,Vector3 b,float radius,out Vector3 point) =>
            Swept(h0,t0,h1,t1,a,b,radius,out point,out _);

        internal static bool Swept(Vector3 h0,Vector3 t0,Vector3 h1,Vector3 t1,
                                   Vector3 a,Vector3 b,float radius,out Vector3 point,out float fraction)
        {
            fraction=0;
            // Intermediate edges also catch blades that move farther than a torso in one frame.
            int steps=Clamp(CeilToInt(Max((h1-h0).magnitude,(t1-t0).magnitude)/.115f),1,16);
            for(int j=0;j<=steps;j++){
                float k=fraction=j/(float)steps;
                if(DistanceSquared(Vector3.Lerp(h0,h1,k),Vector3.Lerp(t0,t1,k),a,b,out point)<=radius*radius)return true;
            }
            point=default;return false;
        }
    }
}
