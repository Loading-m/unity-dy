using UnityEngine;
using static UnityEngine.Mathf;

namespace Fenghuo.Game.Battle
{
    // Distances are for one complete L-R cycle, in the baker's local metres.
    // Run, walk, backstep and the two lateral takes have matching contact phases.
    public struct InfantryGait
    {
        public const float Walk=1.18f,Run=2.31f,Retreat=1.01f,Side=.76f;
        public const int WalkClip=11,RetreatClip=12,LeftClip=13,RightClip=14;
        public const int StepFrames=22;
        Vector2 velocity;
        float phase,move,jog,lateral,back;
        public float Phase=>phase;
        public float Amount=>move;
        public Vector4 Blend=>new(jog,lateral,back,phase);

        public InfantryGait(float phaseOffset){
            this=default;
            phase=Repeat(phaseOffset,1);
        }

        // Sample displacement after avoidance, collision response and bounds.
        // Never run a cycle backwards: toe-first retreat has its own pose.
        public void Advance(Vector2 delta,float yaw,float size,float limit,float dt){
            if(dt<=.00001f)return;
            float scale=Max(.05f,size);
            var v=Vector2.ClampMagnitude(delta/dt,limit)/scale;
            var fore=new Vector2(Sin(yaw*Deg2Rad),Cos(yaw*Deg2Rad));
            var local=new Vector2(fore.y*v.x-fore.x*v.y,Vector2.Dot(fore,v));
            velocity=Vector2.Lerp(velocity,local,1-Exp(-dt*17));
            float speed=velocity.magnitude;
            float weight=SmoothStep(0,1,InverseLerp(.027f,.245f,speed))*
                         Lerp(.38f,1,InverseLerp(.17f,1.19f,speed));
            move=Lerp(move,weight,1-Exp(-dt*(weight>move?21:16)));
            if(move<.002f)move=0;
            if(speed<.024f)return;
            // For diagonal movement weight each take by distance / full
            // stride, so the support foot travels along the actual path.
            float runTarget=SmoothStep(0,1,InverseLerp(1.46f,2.91f,speed));
            jog=Lerp(jog,runTarget,1-Exp(-dt*13));
            float front=Max(0,velocity.y)/Lerp(Walk,Run,jog);
            float rear=Max(0,-velocity.y)/Retreat;
            float side=velocity.x/Side;
            if(Abs(velocity.x)<speed*.088f)side=0;
            float total=Max(.00001f,front+rear+Abs(side));
            float response=1-Exp(-dt*21);
            lateral=Lerp(lateral,side/total,response);
            back=Lerp(back,rear/total,response);
            float stride=new Vector2(Side*lateral,Lerp(Walk,Run,jog)*Max(0,1-Abs(lateral)-back)-Retreat*back).magnitude;
            float pace=Lerp(speed,v.magnitude,.73f);
            float cycles=Clamp(pace/(Max(.58f,stride)*Max(move,.38f)),0,1.86f);
            // Let the trailing boot finish its arc when stopping; tiny
            // switches of the separation vector cannot reverse an ankle.
            phase=Repeat(phase+cycles*dt,1);
        }
    }
}
