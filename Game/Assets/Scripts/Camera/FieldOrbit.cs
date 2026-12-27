using UnityEngine;
using Settings=Fenghuo.Game.Core.BattleSettings;
using static UnityEngine.Mathf;

namespace Fenghuo.Game.CameraRig
{
    public sealed partial class PortraitCameraRig
    {
        bool manual,dragging,fromRear,previousRear;
        float yaw,elevation,distance,fadeStart=-10;
        Vector3 mouse,travel,orbitFocus;
        public bool Manual=>manual;
        public void AutoView(){manual=dragging=false;shot=0;}
        public static Vector3 AdjustOrbit(Vector3 angles,Vector2 motion,float wheel,float height,Settings cfg){
            float scale=cfg.orbitSpeed*244/Max(1,height);
            return new Vector3(Repeat(angles.x+motion.x*scale,360),
                Clamp(angles.y-motion.y*scale,7,86),
                Clamp(angles.z*Exp(-wheel*.116f*cfg.wheelSpeed),3,44));
        }
        // Lift only as far as needed. The user's chosen yaw, distance and underlying
        // elevation remain intact, so an unobstructed arc returns to the original view.
        public static Vector3 ClearOrbit(Vector3 focus,Vector3 radial,bool open,bool carts=false){
            float radius=radial.magnitude;
            var direction=new Vector3(radial.x,0,radial.z).normalized;
            if(radius<.1f||direction.sqrMagnitude<.1f)return radial;
            float elevation=Asin(Clamp(radial.y/radius,-1,1))*Rad2Deg;
            int steps=CeilToInt(radius/.46f);
            for(float angle=elevation;angle<=90;angle+=2){
                Vector3 offset=angle==elevation?radial:radius*(direction*Cos(angle*Deg2Rad)+Vector3.up*Sin(angle*Deg2Rad));
                bool blocked=false;
                for(int i=steps;i>=1;i--){
                    float t=(float)i/steps;
                    if(t*radius<1.2f)break;
                    Vector3 p=focus+t*offset;
                    // Include flags and archers above the battlements.
                    if(PointInArchitecture(p,open,.16f+.44f*t,carts) ||
                       (p.z>11.6f&&p.z<18.9f&&Abs(p.x)>4.5f&&p.y<12.4f)){
                        blocked=true;break;
                    }
                }
                if(!blocked)return offset;
            }
            // A focus underneath the lintel has no clear overhead view.
            return new Vector3(0,0,focus.z<15?-1:1)*Min(radius,6.5f);
        }
        void Control(ref Vector3 eye,ref Vector3 aim,ref float blend){
            var cursor=Input.mousePosition;
            var feed=Portrait.pixelRect;
            bool inside=Application.isFocused&&feed.Contains(cursor);
            if(inside&&(Input.GetMouseButtonDown(0)||Input.GetMouseButtonDown(1))){
                float v=(cursor.y-feed.yMin)/Max(1,feed.height);
                dragging=Input.GetMouseButtonDown(1)||v>.17f&&v<.844f;
                mouse=cursor;
            }
            if(!inside||!Input.GetMouseButton(0)&&!Input.GetMouseButton(1))dragging=false;
            var move=dragging?cursor-mouse:Vector3.zero;
            mouse=cursor;
            float wheel=inside?Input.mouseScrollDelta.y:0;
            if(move.sqrMagnitude>.04f||Abs(wheel)>.001f){
                if(!manual){
                    manual=true;shot=0;
                    orbitFocus=currentAim;
                    Vector3 delta=Portrait.transform.position-currentAim;
                    distance=Clamp(delta.magnitude,3,44);
                    yaw=Atan2(delta.x,-delta.z)*Rad2Deg;
                    elevation=Asin(Clamp(delta.y/distance,-1,1))*Rad2Deg;
                }
                var next=AdjustOrbit(new Vector3(yaw,elevation,distance),move,wheel,feed.height,Settings.Current);
                yaw=next.x;elevation=next.y;distance=next.z;
            }
            if(Input.GetMouseButtonDown(2)||Input.GetKeyDown(KeyCode.R))AutoView();
            if(!manual)return;
            float z=escort&&legion?legion.ConvoyFront:roadMode&&!fixedHold&&legion?legion.BattleFocus:stage;
            var center=new Vector3(lane,1.99f,z);
            if(show&&show.AtGate)center=new Vector3(0,2.03f,show.Breaching?Lerp(9,22,Clamp01(show.Crossing/6)):9f);
            orbitFocus=Vector3.SmoothDamp(orbitFocus,center,ref travel,.33f,80,Time.unscaledDeltaTime);
            float h=distance*Cos(elevation*Deg2Rad);
            Vector3 radial=new Vector3(h*Sin(yaw*Deg2Rad),distance*Sin(elevation*Deg2Rad),-h*Cos(yaw*Deg2Rad));
            radial=ClearOrbit(orbitFocus,radial,show&&show.DoorOpen,escort);
            aim=orbitFocus;eye=aim+radial;
            blend=1-Exp(-Time.unscaledDeltaTime*21);
        }

        // Wall shots are all taken from the outside. Never mix an interior
        // gate pose with the parapet pose: the midpoint is inside solid timber.
        // Skip a reverse angle if a volley overlaps it and resume on the next
        // complete beat. The final breach always has its own interior view.
        bool holdExterior;
        float parapetUntil=-10;
        void GateLens(ref Vector3 eye,ref Vector3 aim,ref float blend){
            if(!show.InsideGate)holdExterior=false;
            if(show.WallShow)parapetUntil=Time.unscaledTime+.78f;
            if(show.InsideGate&&Time.unscaledTime<parapetUntil)holdExterior=true;
            fromRear=show.Breaching||show.InsideGate&&!holdExterior&&!show.RamWaiting;
            float t=show.Crossing;
            if(!fromRear){
                float w=SmoothStep(0,1,Clamp01(show.AssaultTime/2.75f));
                eye=Vector3.Lerp(new Vector3(3.2f,11,-11),new Vector3(2.85f,9.40f,-2.52f),w);
                aim=new Vector3(0,1.97f,8.66f);
            }else{
                // Look over the defenders' shoulders, then swing round the vanguard
                // on the courtyard side of the gate as it pushes in.
                // Swing sideways only after the back rank reaches the inner
                // threshold. A wide orbit here clips the postern below the eye.
                float turn=show.Breaching?SmoothStep(0,1,Clamp01((t-4.30f)/3.89f)):0;
                float rise=show.Breaching?SmoothStep(0,1,Clamp01((t-1.3f)/5f)):0;
                float pursuit=show.Breaching?SmoothStep(0,1,Clamp01((t-1.62f)/4.76f)):0;
                aim=new Vector3(0,1.85f,Lerp(13.86f,19.63f,pursuit));
                // Stay on the courtyard side of the lintel and trace the rear
                // guard into the first duel rather than orbiting the empty seal.
                eye=new Vector3(Lerp(-1.44f,11.48f,turn)+1.05f*Sin(PI*turn),
                    Lerp(6.16f,11.62f,rise),Lerp(25.94f,23.12f,turn));
            }
            if(fromRear!=previousRear){
                // Dissolve on the reverse angle instead of passing through a solid gate.
                StartCoroutine(Dissolve());initialized=false;
            }
            previousRear=fromRear;
            blend=1-Exp(-Time.deltaTime*7);
        }

        RenderTexture prior,gateAngle;
        FieldViewCapture capture;
        bool waiting,crossFade;
        float nextSave,fadeDuration,lastCover;
        int fadeVersion;
        void Start(){
            if(!Portrait.TryGetComponent(out capture))capture=Portrait.gameObject.AddComponent<FieldViewCapture>();
            capture.owner=this;
        }
        void ReleaseGateAngle(){
            crossFade=false;
            if(!gateAngle)return;
            RenderTexture.ReleaseTemporary(gateAngle);
            gateAngle=null;
        }
        void ReleaseView(){
            ReleaseGateAngle();
            if(!prior)return;
            prior.Release();
            Destroy(prior);
            prior=null;
        }
        // Capture the 3D view on the GPU before the roster, timers, orders
        // and tribute banners are drawn. A transition never stores old text.
        internal void SaveAngle(RenderTexture source){
            if(!show||!source||source.width<2||source.height<2)return;
            if(waiting){
                // A wall shot can interrupt a reverse while it is still fading.
                // Keep only that short-lived second angle, without any HUD.
                if(show.AtGate&&!crossFade&&prior){
                    if(!gateAngle)gateAngle=RenderTexture.GetTemporary(prior.descriptor);
                    Graphics.Blit(source,gateAngle);
                }
                return;
            }
            if(Time.unscaledTime<nextSave)return;
            nextSave=Time.unscaledTime+(show.AtGate?.04f:.16f);
            if(!prior||prior.width!=source.width||prior.height!=source.height){
                ReleaseView();
                prior=new RenderTexture(source.width,source.height,0){name="战场转场",wrapMode=TextureWrapMode.Clamp};
            }
            Graphics.Blit(source,prior);
        }
        System.Collections.IEnumerator Dissolve(float duration=.50f){
            if(!prior)yield break;
            if(waiting){
                if(crossFade||!gateAngle||!gateAngle.IsCreated()||!show||!show.AtGate)yield break;
                // Start the new shot immediately, including during a breach.
                // A short fade leaves the wall crew's wind-up visible.
                crossFade=true;
                duration=.26f;
            }
            int version=++fadeVersion;
            waiting=true;fadeStart=Time.unscaledTime;fadeDuration=duration;
            yield return new WaitForSecondsRealtime(duration);
            if(version!=fadeVersion)yield break;
            waiting=false;
            ReleaseGateAngle();
        }
        // Called before the live overlay in the same IMGUI pass. Stay inside
        // the camera viewport when the window has letterbox margins.
        internal void DrawTransition(){
            if(!waiting||!prior||!prior.IsCreated()||!Portrait||Event.current.type!=EventType.Repaint)return;
            var old=GUI.color;
            float cover=1-SmoothStep(0,1,(Time.unscaledTime-fadeStart)/fadeDuration);
            var viewport=Portrait.pixelRect;
            viewport.y=Screen.height-viewport.yMax;
            if(crossFade&&gateAngle){
                // Reconstruct the exact last blend before fading it over the
                // new angle. Account for the top layer attenuating the lower.
                float top=lastCover*cover;
                GUI.color=new Color(1,1,1,(cover-top)/Max(.0001f,1-top));
                GUI.DrawTexture(viewport,gateAngle);
                cover=top;
            }else lastCover=cover;
            GUI.color=new Color(1,1,1,cover);
            GUI.DrawTexture(viewport,prior);
            GUI.color=old;
        }
        void OnDestroy(){
            RestoreGraphics();
            if(capture&&capture.owner==this)Destroy(capture);
            if(dawn)Destroy(dawn);
            ReleaseView();
        }
    }
}
