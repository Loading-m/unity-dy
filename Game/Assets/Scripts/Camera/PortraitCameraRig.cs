using UnityEngine;
using Settings = Fenghuo.Game.Core.BattleSettings;
using Fenghuo.Game.Network;
using Fenghuo.Game.Presentation;
using static UnityEngine.Mathf;

namespace Fenghuo.Game.CameraRig
{
    /// <summary>One full-height phone broadcast (3:4) with 3D architecture & unit occlusion avoidance.</summary>
    public sealed partial class PortraitCameraRig : MonoBehaviour
    {
        public Camera Portrait { get; private set; }
        SiegeDirector show;
        string preset="overview";
        float stage=-2, lane;
        float cutAt;
        Vector3 currentAim;
        public Vector3 SightPoint=>currentAim;
        float wallArrival,lobbyBlend,wallWing;
        bool resultVisible;
        Material dawn;
        int width,height,viewRevision=-1,cartFocus=-1;
        int oldSamples,oldCascades;
        ShadowResolution oldResolution;
        ShadowQuality oldShadows;
        float oldRange;
        string graphics;

        void ApplyGraphics(string requested){
            string level=requested=="medium"||requested=="low"?requested:"high";
            if(graphics==level)return;
            if(graphics==null){
                oldResolution=QualitySettings.shadowResolution;
                oldSamples=QualitySettings.antiAliasing;
                oldRange=QualitySettings.shadowDistance;
                oldCascades=QualitySettings.shadowCascades;
                oldShadows=QualitySettings.shadows;
            }
            graphics=level;
            bool low=level=="low",high=level=="high";
            QualitySettings.shadowResolution=low?ShadowResolution.Low:high?ShadowResolution.High:ShadowResolution.Medium;
            QualitySettings.shadowDistance=low?32:high?74:52;
            QualitySettings.shadowCascades=low?0:2;
            QualitySettings.shadows=low?ShadowQuality.HardOnly:ShadowQuality.All;
            QualitySettings.antiAliasing=low?0:high?4:2;
        }

        void RestoreGraphics(){
            if(graphics==null)return;
            QualitySettings.shadowResolution=oldResolution;
            QualitySettings.shadowDistance=oldRange;
            QualitySettings.shadowCascades=oldCascades;
            QualitySettings.shadows=oldShadows;
            QualitySettings.antiAliasing=oldSamples;
            graphics=null;
        }
        float overviewZoom;
        bool initialized,escort,roadMode,fixedHold;
        Battle.LegionFormationSystem legion;
        ExercisePlayer exercise;
        int shot,previousShot,actor=-1;
        Vector3 ringAim;
        float ringWeight,lastRing;
        int ringArea;
        bool followingUnit;
        float ferryShoulder;
        int seenGroup;
        Vector3 lastSubject;
        public int Shot=>shot;
        public void CycleShot(){ChooseShot((shot+1)%4);}
        public void ChooseShot(int index){manual=false;shot=index;}

        void Awake()
        {
            Portrait=Camera.main;
            if(!Portrait){
                var cameraObject=new GameObject("直播镜头 3×4"){tag="MainCamera"};
                Portrait=cameraObject.AddComponent<Camera>();
            }
            RenderSettings.fogColor=new Color(.731f,.665f,.589f);
            RenderSettings.fogStartDistance=32;
            RenderSettings.fogEndDistance=96;
            var sky=Resources.Load<Shader>("Siege/RiverDawn");
            if(sky&&sky.isSupported){
                dawn=new Material(sky);
                dawn.SetColor("_Mist",RenderSettings.fogColor);
                var layer=Portrait.GetComponent<Skybox>();
                if(!layer)layer=Portrait.gameObject.AddComponent<Skybox>();
                layer.material=dawn;
            }
            Portrait.clearFlags=dawn?CameraClearFlags.Skybox:CameraClearFlags.SolidColor;
            Portrait.backgroundColor=RenderSettings.fogColor;
            Portrait.nearClipPlane=.24f;
            Portrait.farClipPlane=175;
            Portrait.fieldOfView=Settings.Current.fov;
        }

        public void ApplyCameraControl(UnityCameraControlState control,UnityStrongholdState[] holds,string mode,int area)
        {
            float oldStage=stage;
            if(control!=null)ApplyGraphics(control.qualityLevel);
            escort=mode=="DragonEscort";
            roadMode=UnityBattleSnapshot.IsCampaign(mode);
            preset=control?.cameraPreset??"overview";
            overviewZoom=control?.overviewZoom??0f;
            if(control!=null && control.viewRevision!=viewRevision){
                if(viewRevision!=-1)AutoView();
                viewRevision=control.viewRevision;
            }
            var chosen=string.IsNullOrEmpty(control?.focusStrongholdId)?null:
                System.Array.Find(holds??System.Array.Empty<UnityStrongholdState>(),s=>s.id==control.focusStrongholdId);
            // A saved focus on an already captured objective must never take
            // the camera back to an unloaded field, including at settlement.
            if(chosen!=null&&(chosen.status!="Active"||roadMode&&area!=chosen.stageOrder||chosen.awaitingMarch))chosen=null;
            cartFocus=escort?chosen?.ownerNation switch{"Qi"=>0,"Chu"=>1,"Yan"=>2,"Zhao"=>3,_=>-1}:-1;
            fixedHold=chosen!=null;
            stage=SceneBuilder.BattlefieldScenes.Front(area);
            if(oldStage!=stage){
                cutAt=Time.time;
                // No location cuts on the campaign. Only reset when starting
                // over, switching modes, or reopening at an unrelated snapshot.
                if(oldStage>stage||!roadMode||!(show&&(show.Marching||show.Breaching))){
                    if(initialized)StartCoroutine(Dissolve(.65f));
                    initialized=false;
                    if(manual){orbitFocus=new Vector3(0,2,stage);travel=Vector3.zero;}
                }
            }
            lane=chosen?.id switch {"sanyintai_2" or "seal_2"=>-15,"sanyintai_3" or "seal_3"=>15,_=>0};
            if(chosen==null)lane=0;
        }

        // Exact analytical 3D volume test against Yunjin gatehouse, double-eave towers,
        // rampart walls, royal palace, bronze fire bowls, bridge lantern pillars & canyon pines.
        static bool PointInArchitecture(Vector3 p, bool doorOpen, float pad,bool carts=false)
        {
            float ax=Abs(p.x), y=p.y, z=p.z;
            if(y<.95f)return true;
            // Canyon cliffs & outer pine trees
            if(ax>(z>20?27.45f:18.6f)-pad && y<13.5f)return true;
            if(z<-74.1f+pad)return true;
            // Central Gatehouse lintel & double-eave roof overhang (tower(0,14,7.9,17))
            if(ax<9.6f+pad && z>10.3f-pad && z<19.9f+pad && y>5.9f-pad && y<16.6f+pad)return true;
            // Rammed earth and gate posts flanking the 9m gateway
            if(ax>4.25f-pad && z>10.9f-pad && z<19.3f+pad && y<9.1f+pad)return true;
            // Closed gate doors
            if(!doorOpen && ax<4.4f+pad && z>12.2f-pad && z<13.7f+pad && y<6.4f+pad)return true;
            // Side gate towers (tower(±18,16,7,9))
            if(ax>14.6f-pad && ax<24.2f+pad && z>13.4f-pad && z<18.6f+pad && y<14.2f+pad)return true;
            // Guard the view against the *cloth* as well as the pole.
            if(p.x>-.8f-pad&&p.x<5.8f+pad&&y>3.1f-pad&&y<9.1f+pad&&Abs(z-95.56f+.266f*p.x)<.84f+pad)return true;
            if(ax<24.5f+pad&&z>96.6f-pad&&y<23.4f+pad)return true;
            if(ax>15.55f-pad&&Abs(z-56.8f)<2.5f+pad&&y<9.8f+pad)return true;
            // Charred wagons and the smoke rising over their beds
            if(z>20.5f && y<5.6f+pad){
                foreach(var f in Battle.FieldNavigation.Fires){
                    float dx=p.x-f.x, dz=z-f.y-(z>56?40:0);
                    if(dx*dx+dz*dz<(2.35f+pad)*(2.35f+pad))return true;
                }
            }
            if(!carts&&z>=36-pad&&z<=62+pad&&y<5.35f+pad)
                foreach(var site in Battle.CampSite.Layout)
                    if(y<site.ceiling+pad&&site.Contains(new Vector2(p.x,z),pad))return true;
            // Bridge rails, outer barricades and their braces.
            if(z<-30.7f&&y<2.25f+pad&&Abs(ax-15.72f)<.42f+pad)return true;
            if(z>=-30.7f&&z<10.5f&&y<2.61f+pad&&Abs(ax-15.66f)<.88f+pad)return true;
            return false;
        }

        float SightPenalty(Vector3 eye, Vector3 aim, bool checkHorses)
        {
            bool doorOpen=show && show.DoorOpen;
            float penalty=0;
            // Ensure camera stays on the same side of the gatehouse as its subject
            if((aim.z>16f)!=(eye.z>16f))penalty+=180f;
            if(aim.z>16f && (eye.z<20.4f || eye.z>95.1f))penalty+=95f;
            if(aim.z<=16f && eye.z>10.25f)penalty+=95f;
            float edge=aim.z>16f?26.7f:17.8f;
            if(Abs(eye.x)>edge)penalty+=(Abs(eye.x)-edge)*28f;

            // Lens neighbourhood & ray samples from eye to 88% toward aim
            if(PointInArchitecture(eye,doorOpen,.72f,escort))penalty+=140f;
            for(int s=1;s<=7;s++){
                float t=s*.125f;
                Vector3 sample=Vector3.Lerp(eye,aim,t);
                float pad=Lerp(.55f,.18f,t);
                if(PointInArchitecture(sample,doorOpen,pad,escort))penalty+=75f*(1.15f-t);
            }
            // Check nearby warhorse bodies/capes blocking close-up infantry/archer camera
            if(checkHorses && show!=null){
                Vector3 ray=aim-eye;
                float len=ray.magnitude;
                if(len>.2f){
                    Vector3 dir=ray/len;
                    foreach(var r in show.Riders){
                        if(r.hp<=0||r.retired||r.inside)continue;
                        Vector3 hp=new Vector3(r.pos.x,1.65f,r.pos.y);
                        if((hp-aim).sqrMagnitude<.65f)continue;
                        float along=Vector3.Dot(hp-eye,dir);
                        if(along<-.35f||along>len-.45f)continue;
                        float distSq=(eye+dir*along-hp).sqrMagnitude;
                        float rad=1.18f*r.MountScale;
                        if(distSq<rad*rad)penalty+=48f*(1.2f-along/Max(1f,len));
                    }
                }
            }
            return penalty;
        }

        Vector3 ResolveClearEye(Vector3 aim, Vector3 preferredOffset, bool checkHorses)
        {
            Vector3 firstEye=aim+preferredOffset;
            float bestScore=SightPenalty(firstEye,aim,checkHorses);
            if(bestScore<=.01f)return firstEye;

            Vector3 bestEye=firstEye;
            float horiz=new Vector2(preferredOffset.x,preferredOffset.z).magnitude;
            float baseYaw=Atan2(preferredOffset.x,preferredOffset.z)*Rad2Deg;
            // Candidate angles & elevations: mirror flank first, then sweep clear azimuths & lifted vantage points
            float[] yawOffsets={0,-32,32,-62,62,-95,95,-135,135,180};
            float[] lifts={0,2.2f,4.6f};
            foreach(float lift in lifts){
                // Also test exact mirrored X offset directly
                Vector3 mirror=aim+new Vector3(-preferredOffset.x,preferredOffset.y+lift,preferredOffset.z);
                float mScore=SightPenalty(mirror,aim,checkHorses)+1.2f+lift*.35f;
                if(mScore<bestScore){bestScore=mScore;bestEye=mirror;}

                float r=Max(2.8f,horiz-lift*.18f);
                foreach(float dy in yawOffsets){
                    if(lift==0 && dy==0)continue;
                    float rad=(baseYaw+dy)*Deg2Rad;
                    Vector3 cand=aim+new Vector3(Sin(rad)*r,preferredOffset.y+lift,Cos(rad)*r);
                    float score=SightPenalty(cand,aim,checkHorses)+Abs(dy)*.018f+lift*.38f;
                    if(score<bestScore){bestScore=score;bestEye=cand;}
                }
                if(bestScore<2.5f)break;
            }
            return bestEye;
        }

        // Interpolate around the subject. Interpolating two world-space cameras
        // and targets independently can put both over the gap between bridges.
        void FollowUnit(Vector3 eye,Vector3 aim,float blend)
        {
            var arm=eye-aim;
            float span=Tan(Portrait.fieldOfView*.5f*Deg2Rad)*Portrait.aspect;
            float jump=Clamp(arm.magnitude*span*1.8f,2.3f,4.5f);
            if((aim-lastSubject).sqrMagnitude>jump*jump){
                // Distant handoff: cut on the new subject in the same framing.
                currentAim=aim;
                Portrait.transform.position=eye;
                return;
            }
            var oldArm=Portrait.transform.position-currentAim;
            var nextArm=Vector3.Slerp(oldArm,arm,blend);
            // Allow a little camera lag, with enough room for the bow and
            // shoulders even on the tightest 3:4 shot.
            var lag=Vector3.ClampMagnitude((currentAim-aim)*(1-blend),.36f*nextArm.magnitude*span);
            currentAim=aim+lag;
            Vector3 nextEye=currentAim+nextArm;
            if(stage>20){
                nextEye.z=Clamp(nextEye.z,20.4f,95.2f);
                nextEye.x=Clamp(nextEye.x,-26.6f,26.6f);
            }
            if(PointInArchitecture(nextEye,show&&show.DoorOpen,.32f,escort)){
                currentAim=aim;
                nextEye=eye;
            }
            Portrait.transform.position=nextEye;
        }

        void LateUpdate()
        {
            if(!show)show=GetComponent<SiegeDirector>();
            if(!legion)legion=GetComponent<Battle.LegionFormationSystem>();
            if(!exercise)exercise=GetComponent<ExercisePlayer>();
            bool results=show && show.Finished;
            // Release an extreme manual close-up once, then allow the operator
            // to resume orbiting even while the result board is visible.
            if(results&&!resultVisible)AutoView();
            resultVisible=results;
            if((!show||!show.Capturing) && Input.GetKeyDown(KeyCode.F5))CycleShot();
            if(exercise&&exercise.CloseReel){
                float t=exercise.Elapsed;
                shot=t<7.95f?0:t<12.8f?1:t<18?2:t<30.5f?3:0;
            }
            if(width!=Screen.width||height!=Screen.height){
                var frame=new Core.BroadcastViewport(Screen.width,Screen.height);
                if(frame.Scale<=0)return; // A minimized window may have no drawable surface.
                width=Screen.width;height=Screen.height;
                dragging=false;
                Portrait.rect=frame.Normalized;
                Portrait.aspect=Core.BroadcastViewport.Aspect;
                Debug.Log($"[Portrait] Frame {width}x{height}");
            }
            var cfg=Settings.Current;Portrait.fieldOfView=cfg.fov;
            float sway=cfg.sway*Sin(Time.time*.19f);
            Vector3 aim=new(lane,2.53f,stage);
            Vector3 eye=new Vector3(lane+sway,0,stage)+(stage<0?cfg.ferryView:cfg.bridgeView);
            if(stage>20){
                // Keep the camera above the courtyard and clear of the gateway roof.
                eye=new Vector3(lane+sway,0,stage)+cfg.courtView;
                aim.z=stage-1;
                if(stage>44){
                    aim=new Vector3(0,2.12f,87.5f);
                    eye=new Vector3(sway,0,aim.z)+cfg.royalView;
                }
                if(escort){
                    if(!legion)legion=GetComponent<Battle.LegionFormationSystem>();
                    bool followCart=cartFocus>=0&&legion&&legion.HasCart(cartFocus);
                    Vector2 center=followCart?legion.Cart(cartFocus):new Vector2(0,legion?legion.ConvoyFront:23);
                    eye=new Vector3(center.x+sway*.45f,followCart?17:26,Max(20.6f,center.y-10.7f));
                    aim=new Vector3(center.x,2.2f,center.y+.5f);
                }
            }
            bool waiting=show&&show.Waiting&&!manual&&shot==0&&!fixedHold&&preset=="overview";
            lobbyBlend=initialized?MoveTowards(lobbyBlend,waiting?1:0,Time.unscaledDeltaTime*.54f):waiting?1:0;
            bool reachedWall=show&&show.Area==2&&show.Clearing&&!show.AtGate&&
                (!show.Marching||legion&&legion.RoadHead>=-9.36f);
            if(!reachedWall){wallArrival=0;wallWing=0;}
            else if(!manual&&legion){
                // Pick a staffed side once. The first rack is just behind the
                // eaves when viewed straight down the road.
                if(wallWing==0)for(int slot=0;slot<legion.StationCount;slot++){
                    if(!legion.StationInfo(slot,out _,out _,out var head,out _))continue;
                    wallWing=Sign(head.x);break;
                }
                if(wallWing!=0)wallArrival+=Min(.08f,Time.deltaTime);
            }
            if(roadMode&&legion&&show&&!fixedHold){
                // Keep the road, not a fixed future landmark, in the centre of
                // the broadcast. The lead soldiers move this pivot in metres.
                float z=legion.BattleFocus;
                float x=legion.FrontX*(show.Marching?.18f:.972f);
                float u=SmoothStep(0,1,InverseLerp(-38,-12,z));
                Vector3 arm=Vector3.Lerp(cfg.ferryView,cfg.bridgeView,u);
                if(stage>20){
                    float threshold=show.Area==3&&show.Marching?Lerp(19.63f,20.5f,SmoothStep(0,1,InverseLerp(6.45f,9.14f,show.Crossing))):20.5f;
                    z=Max(threshold,z);
                    float turn=SmoothStep(0,1,InverseLerp(22,33,z));
                    arm=Vector3.Lerp(new Vector3(12.25f,12.3f,-1.25f),cfg.courtView,turn);
                    if(show.Area==3&&show.Crossing<8.9f){
                        float pivot=SmoothStep(0,1,InverseLerp(6.45f,8.9f,show.Crossing));
                        arm=Vector3.Lerp(new Vector3(8.45f,12.8f,5.12f),arm,pivot);
                    }
                    float inner=SmoothStep(0,1,InverseLerp(37,72,z));
                    arm=Vector3.Lerp(arm,cfg.royalView,inner);
                }
                // On the outer wing look across the fight instead of over the far rail.
                if(stage<20){
                    arm.x=Lerp(arm.x,Clamp(arm.x,-5.7f,5.7f)-x*.81f,SmoothStep(0,1,InverseLerp(4,12,Abs(x))));
                    arm.z=Max(arm.z,-73.15f-z);
                }
                float sightHeight=1.84f;
                if(reachedWall&&shot==0&&!manual&&wallWing!=0&&legion.StationCount>0){
                    // Ease along the parapet and keep the operators clear of
                    // the scoreboard. This is a look at the crew, not a launch.
                    float lift=SmoothStep(0,1,InverseLerp(0,2.23f,wallArrival))*
                               (1-SmoothStep(0,1,InverseLerp(4.42f,7.44f,wallArrival)));
                    float sweep=SmoothStep(0,1,InverseLerp(1.6f,5.8f,wallArrival));
                    z=Lerp(z,13.42f,lift);
                    x=Lerp(x,wallWing*Lerp(9.25f,10.96f,sweep),lift);
                    arm=Vector3.Lerp(arm,new Vector3(wallWing*3.88f-sway,11.96f,-13.85f),lift);
                    sightHeight=Lerp(sightHeight,7.98f,lift);
                }
                aim=new Vector3(x,sightHeight,z);
                eye=new Vector3(x+sway,0,z)+arm;
            }
            // The crest and the soldiers need the clear strip between the
            // scoreboard and the command bar. Ease forward with the arrivals.
            if(show&&show.Area==3&&!show.Finished&&!escort&&!manual&&shot==0&&preset=="overview"){
                float progress=roadMode&&!fixedHold?SmoothStep(0,1,InverseLerp(27.5f,34,aim.z)):1;
                float zoom=Clamp(overviewZoom>0?overviewZoom:cfg.broadcastZoom,.9f,1.45f);
                float look=Clamp(cfg.campLead,0,6)*Min(1,1.18f/zoom);
                float z=roadMode&&!fixedHold?aim.z:34;
                Vector3 center=new(aim.x,1.84f,Min(z+look,Max(z,34+look)));
                Vector3 offset=cfg.campView;
                if(offset.sqrMagnitude<1)offset=cfg.courtView;
                eye=Vector3.Lerp(eye,new Vector3(center.x+sway*.52f,0,center.z)+offset,progress);
                aim=Vector3.Lerp(aim,center,progress);
            }
            if(lobbyBlend>0&&roadMode&&!manual){
                float lobby=SmoothStep(0,1,lobbyBlend);
                // Establish the bridge, river and gate, then follow the first arrivals.
                eye=Vector3.Lerp(eye,new Vector3(12.1f+1.45f*Sin(.117f*Time.unscaledTime),12.7f,-70.6f),lobby);
                aim=Vector3.Lerp(aim,new Vector3(0,4.43f,-27.65f),lobby);
            }
            // A consistent apparent size from the first frame through combat.
            // Manual orbit, gate shots and the director's close-ups keep their own lenses.
            eye=aim+(eye-aim)/Clamp(overviewZoom>0?overviewZoom:cfg.broadcastZoom,.9f,1.45f);
            switch(show&&show.Marching?"overview":preset){
                case "stronghold":
                case "closeup":
                    if(stage>0&&stage<20)aim=new Vector3(lane,4,10);
                    eye=aim+new Vector3(1.7f+sway,stage<20?7:16,preset=="closeup"?-14:-22);
                    break;
                case "follow":
                    aim.y=2;eye=aim+new Vector3(2.8f+sway,7,-21);break;
            }
            float blend=1-Exp(-Time.deltaTime*3);
            bool ferryAuto=roadMode&&show&&show.Area==1&&preset=="overview"&&!manual&&shot==0&&!fixedHold&&
                !show.Waiting&&!show.Marching&&!show.AtGate&&!show.Finished&&!show.WallShow&&!(exercise&&exercise.CloseReel)&&
                show.ArtCamera<.001f&&ringWeight<.001f&&show.MarshalWeight<.001f&&cfg.zoom>0;
            float shoulder=0;
            if(show && (show.Focus>.001f || ferryAuto&&show.IsMarshal&&show.Focus>0) &&
               (stage>20)==(show.FocusPoint.z>16) && !show.Finished){
                var p=show.FocusPoint;
                float sign=show.Facing;
                var offset=show.IsMarshal?cfg.heroView:cfg.chargeView;
                // Frame cleanly inside narrow 3:4 portrait aspect without pushing subject to screen edge
                offset.x*=show.IsMarshal?.56f:.78f;
                offset.z*=sign;
                if(p.x>4.5f)offset.x=-Abs(offset.x);
                else if(p.x<-4.5f)offset.x=Abs(offset.x);

                // Keep a mounted general's face clear of the two-line gift ribbon.
                Vector3 heroAim=p+new Vector3(0,show.IsMarshal?.56f:.22f,show.IsMarshal?sign*.42f:0);
                // The two bridge entrances are nearly 90 m apart. Push in
                // around the visible marshal, not through the empty midspan.
                if(ferryAuto&&show.IsMarshal&&p.z<=10.25f&&(ferryShoulder!=0||(heroAim-aim).sqrMagnitude>64)){
                    // Keep the chosen shoulder through lane changes. Narrow
                    // the lateral arm at the rail instead of flipping it.
                    shoulder=ferryShoulder!=0&&(heroAim-currentAim).sqrMagnitude<=64?ferryShoulder:Sign(offset.x);
                    offset*=1+.25f*(1-Clamp01(cfg.zoom))+.16f*(1-Clamp01(show.Focus));
                    offset.x=Clamp(Abs(offset.x)*shoulder,-17.5f-p.x,17.5f-p.x);
                    aim=heroAim;
                    // A horse starts on the bank south of the camera limit.
                    // Clip the visibility test there, never the subject or eye.
                    var sight=aim;
                    sight.z=Max(sight.z,-73.1f);
                    eye=ResolveClearEye(sight,offset+(aim-sight),false);
                }else{
                    Vector3 targetEye=ResolveClearEye(heroAim,offset,false);
                    float focusWeight=Clamp01(show.Focus*cfg.zoom);
                    float aimWeight=Clamp01(show.Focus*Max(cfg.zoom,.95f));
                    eye=Vector3.Lerp(eye,targetEye,focusWeight);
                    aim=Vector3.Lerp(aim,heroAim,aimWeight);
                }
                blend=1-Exp(-Time.deltaTime*14);
            }else if(show && !manual && shot==0 && !show.AtGate && !show.Finished &&
                     show.ReinforcementWeight>0 && (stage>20)==(show.ReinforcementFocus.z>16)){
                // Ease toward the moving squad rather than hard-cutting to a flag.
                var point=show.ReinforcementFocus;
                float distance=Vector3.Distance(point,aim);
                // The full width of a column must fit between the crest and
                // the orders. A partial pan leaves the gift off-screen.
                if(distance<39 || show.WatchingColumn || (stage<0&&point.z<-28)){
                    point.y=1.84f;
                    float weight=show.ReinforcementWeight;
                    var offset=new Vector3(point.x>0?-3.6f:3.6f,8.1f,-10.85f);
                    if(stage<20&&point.z<-10)offset=new Vector3(offset.x,8.92f,Max(-11.6f,-73.1f-point.z));
                    if(stage>20&&point.z<34)offset=new Vector3(offset.x,10.62f,Max(-8.9f,20.8f-point.z));
                    if(show.WatchingColumn){
                        // Look back through the tunnel from inside the court.
                        // Stay low until the column has cleared the lintel.
                        float emerge=SmoothStep(0,1,InverseLerp(16.8f,28.8f,point.z));
                        offset=Vector3.Lerp(new Vector3(1.43f,4.12f,9.15f),new Vector3(7.3f,9.55f,5.15f),emerge);
                    }
                    var columnEye=show.WatchingColumn?point+offset:ResolveClearEye(point,offset,false);
                    eye=Vector3.Lerp(eye,columnEye,weight);
                    aim=Vector3.Lerp(aim,point,weight);
                    blend=1-Exp(-Time.deltaTime*7.5f);
                }
            }else if(show && !manual && shot==0 && !show.Finished && !show.WallShow && show.MarshalWeight>.001f && ringWeight<.001f &&
                     (stage>20)==(show.MarshalPlace.z>16)){
                Vector3 point=show.MarshalPlace;
                float separation=Vector3.Distance(point,aim);
                if(separation<17){
                    float weight=show.MarshalWeight*(1-SmoothStep(0,1,InverseLerp(13,17,separation)));
                    var offset=new Vector3(-5.4f,7.45f,-10.1f);
                    if(stage>20)offset.z=Max(offset.z,20.85f-point.z);
                    if(stage<0)offset.z=Max(offset.z,-72.3f-point.z);
                    eye=Vector3.Lerp(eye,ResolveClearEye(point,offset,false),weight*weight);
                    aim=Vector3.Lerp(aim,point,weight*(2-weight));
                    blend=1-Exp(-Time.deltaTime*8.2f);
                }
            }else if(show && show.SideWeight>0){
                float offset=show.OpenX*show.SideWeight*(escort?.16f:stage<20?.43f:.69f);
                eye.x+=offset*.88f;
                aim.x+=offset;
            }
            if(show&&show.AtGate&&!manual&&shot==0)GateLens(ref eye,ref aim,ref blend);
            else if(!show||!show.AtGate||shot!=3||manual){
                previousRear=fromRear=holdExterior=false;
                if(!show||!show.AtGate)parapetUntil=-10;
            }
            if(show&&show.WallShow&&!fromRear&&!manual&&shot==0&&!show.Finished&&show.Focus<.1f){
                float u=show.WallCameraWeight;
                Vector2 target=show.WallCameraTarget;
                var centre=new Vector3(target.x,show.WallCameraHeight,target.y);
                float rail=SmoothStep(0,1,InverseLerp(2.3f,7.56f,centre.y));
                var arm=new Vector3(Sign(target.x)*Lerp(2.1f,3.55f,rail),Lerp(7.5f,4.14f,rail),Lerp(-16.9f,-11.35f,rail));
                aim=Vector3.Lerp(aim,centre,u);
                eye=Vector3.Lerp(eye,centre+arm,u);
                blend=1-Exp(-Time.deltaTime*5.3f);
            }
            if(show&&!manual&&shot==0&&!fixedHold&&show.PalaceLens>.001f&&show.Focus<.05f){
                float t=show.CourtShotProgress,w=show.PalaceLens;
                float reach=Clamp(.50f/Tan(Portrait.fieldOfView*.5f*Deg2Rad),.9f,1.30f);
                // Stay west of the planted standard. A head-on approach
                // puts both the east and centre officer behind the cloth.
                var doors=new Vector3(-.31f+.72f*t,3.71f-1.53f*t,102.71f-7.88f*t);
                aim=Vector3.Lerp(aim,doors,w);
                eye=Vector3.Lerp(eye,doors+new Vector3((-12.19f+2.83f*t)*reach,5.92f+4.72f*t,
                    -(12.69f+5.13f*t)*reach),w);
                blend=1-Exp(-Time.deltaTime*4.23f);
            }
            bool actionView=show&&legion&&!manual&&shot==0&&!fixedHold&&show.PalaceLens<.05f&&
                !show.WallShow&&!show.Marching&&!show.AtGate&&!show.Finished&&!show.Breaching;
            if(!actionView||ringArea!=show.Area){ringWeight=0;lastRing=-10;}
            if(actionView){
                ringArea=show.Area;
                float dt=Min(.08f,Time.deltaTime);
                bool here=legion.TryRingFocus(out var target);
                if(here&&(stage>20)==(target.z>16)){
                    if(ringWeight<.01f)ringAim=target;
                    else ringAim=Vector3.Lerp(ringAim,target,1-Exp(-dt*6.3f));
                    lastRing=Time.time;
                }
                // Let the attack finish before easing back to the wide shot.
                bool holding=Time.time-lastRing<.86f;
                ringWeight=MoveTowards(ringWeight,holding?1:0,dt*(holding?1.55f:1.08f));
                float art=show.ArtCamera;
                float ring=SmoothStep(0,1,ringWeight)*(1-Clamp01(show.Focus));
                if(ring>0&&ringWeight<.99f&&show.MarshalWeight>.01f&&initialized){
                    aim=currentAim;eye=Portrait.transform.position;
                }
                if(art>.001f||ring>.001f){
                    Vector3 spot=art>0?Vector3.Lerp(ringWeight>.001f?ringAim:show.ArtFocus,show.ArtFocus,art):ringAim;
                    // Stay on the same side of the gate. An oblique angle
                    // keeps the general's nameplate clear of the spear arc.
                    if((stage>20)==(spot.z>16)){
                        float separation=(spot-aim).magnitude;
                        float w=Max(ring,art*(1-SmoothStep(0,1,InverseLerp(20,34,separation))));
                        float flank=spot.x>0?-1:1;
                        if(Abs(spot.x)<2)flank=eye.x>aim.x?1:-1;
                        var arm=new Vector3(flank*4.44f,7.47f,-10.44f);
                        if(stage>20)arm.z=Max(arm.z,20.9f-spot.z);
                        if(stage<0)arm.z=Max(arm.z,-73.1f-spot.z);
                        if(arm.z>-5){arm.y+=2;arm.x*=1.54f;}
                        var near=ResolveClearEye(spot,arm,false);
                        eye=Vector3.Lerp(eye,near,w);
                        aim=Vector3.Lerp(aim,spot,w);
                        blend=1-Exp(-Time.deltaTime*(art>0?9.6f:5.4f));
                    }
                }
            }
            if(previousShot!=shot){
                actor=-1;
                followingUnit=false;
                if(exercise&&exercise.CloseReel)initialized=false;
                previousShot=shot;
            }
            bool tracked=false;
            if(shot>0 && show && !show.Finished){
                Vector3 point=Vector3.zero,offset=Vector3.zero;
                bool found=false;
                bool checkHorses=shot<3;
                if(shot==3){
                    found=show.FollowHorse(stage>20,out point);
                    if(found){
                        float sideX=point.x>4.5f?-5.65f:5.65f;
                        float dz=stage>20?(point.z>38f?-6.2f:6.2f):-6.4f;
                        offset=new Vector3(sideX,4.85f,dz);
                    }else if(show.AtGate&&!manual){
                        GateLens(ref eye,ref aim,ref blend);
                    }else if(legion){
                        found=legion.Track(false,ref actor,out point,out offset);
                        checkHorses=true;
                    }
                }else if(legion){
                    found=legion.Track(shot==2,ref actor,out point,out offset);
                }
                if(found){
                    tracked=true;
                    aim=point;
                    eye=ResolveClearEye(aim,offset,checkHorses);
                    blend=1-Exp(-Time.deltaTime*6.7f);
                }
            }
            if(stage>20){
                eye.z=Clamp(eye.z,20.4f,95.2f);
                eye.x=Clamp(eye.x,-26.6f,26.6f);
            }
            if(results&&!manual){
                // Keep the final field visible around the vertical scroll.
                // Stay on this side of the gate even on a timed-out assault.
                if(stage>20){
                    aim.x=Clamp(aim.x,-16.5f,16.5f);
                    aim.z=Clamp(aim.z,25.8f,89.5f);
                    aim.y=1.8f;
                    eye=aim+new Vector3(aim.x>0?-6.35f:6.35f,16.8f,Max(20.8f-aim.z,-15.8f));
                }else if(stage<0||!show.AtGate){
                    aim.x=Clamp(aim.x,-9,9);
                    aim.z=Clamp(aim.z,-64,8);
                    aim.y=1.85f;
                    eye=aim+new Vector3(aim.x>0?-5f:5f,12.9f,Max(-73-aim.z,-13.4f));
                }
                blend=1-Exp(-Time.unscaledDeltaTime*2.85f);
            }
            if(results&&show.ChangingFlag&&!manual){
                float seconds=show.SeizureTime;
                // Start on the ferrule and hands. Pull out with the throw,
                // then pan across the waved silk to leave space on its fly side.
                float open=FlagRite.Ramp(seconds,.88f,1.84f);
                float throwLeft=FlagRite.Ramp(seconds,1.24f,2.20f);
                float fly=FlagRite.Ramp(seconds,2.18f,3.47f);
                float home=FlagRite.Ramp(seconds,4.6f,6.82f);
                float reach=Min(1.32f,Max(.86f,.51f/Tan(Portrait.fieldOfView*.5f*Deg2Rad)));
                aim=new Vector3(-.20f-1.10f*throwLeft+2.49f*fly,
                    1.981f+2.24f*open,95.49f);
                eye=new Vector3(-1.18f+3.05f*fly,2.96f+2.47f*open+3.47f*home,
                    95.5f-reach*(4.21f+10.78f*open+2.86f*home));
                if(show.StandardCount>1){
                    float widen=FlagRite.Ramp(seconds,1.6f,2.68f);
                    float three=show.StandardCount==3?1:0;
                    aim.x-=(.98f+.19f*(1-three))*fly;
                    eye.x-=1.34f*fly;
                    eye.z-=reach*(2.58f+.39f*three)*widen;
                }
                blend=1-Exp(-Time.unscaledDeltaTime*6.71f);
                tracked=false;
            }
            // Offline captures follow the selected shot even when the operator is using the mouse.
            if(!show||!show.Capturing)Control(ref eye,ref aim,ref blend);
            // Control may have taken over this frame. Cut only distant automatic
            // handoffs (including the return), behind the existing HUD-free fade.
            if(ferryAuto&&!manual&&!dragging&&initialized&&(shoulder!=0||ferryShoulder!=0)&&
               (aim-currentAim).sqrMagnitude>64&&prior&&prior.IsCreated()){
                if(!this.waiting)StartCoroutine(Dissolve(.20f));
                initialized=false;
            }
            ferryShoulder=manual?0:shoulder;
            // A change of manual focus, a follow target on a different side
            // or a crossing from the march also must not move through the gate.
            if(legion && seenGroup!=legion.GroupRevision){
                seenGroup=legion.GroupRevision;
                if(initialized && !manual && shot==0 && !fixedHold && roadMode && show &&
                   !show.AtGate && !show.Marching && !show.Capturing && !show.Finished && show.PalaceLens<.01f &&
                   show.ReinforcementWeight<.01f && show.Focus<.01f && show.MarshalWeight<.01f &&
                   show.ArtCamera<.001f && ringWeight<.001f &&
                   !this.waiting && (aim-currentAim).sqrMagnitude>100){
                    StartCoroutine(Dissolve(.43f));
                    initialized=false;
                }
            }
            if(initialized&&show&&show.Area>=2){
                var previous=Portrait.transform.position;
                bool crosses=previous.z<10.3f&&eye.z>19.9f||previous.z>19.9f&&eye.z<10.3f;
                if(crosses){
                    StartCoroutine(Dissolve(.34f));
                    initialized=false;
                }
            }
            if(!initialized){blend=1;initialized=true;}
            if(tracked&&followingUnit&&!manual){
                FollowUnit(eye,aim,blend);
            }else{
                currentAim=Vector3.Lerp(currentAim,aim,blend);
                Portrait.transform.position=Vector3.Lerp(Portrait.transform.position,eye,blend);
            }
            followingUnit=tracked&&!manual;
            lastSubject=aim;
            var wobble=show&&!manual?cfg.shake*show.Shake*new Vector3(Cos(Time.time*67),Sin(Time.time*83),0):Vector3.zero;
            Portrait.transform.LookAt(currentAim+wobble);
        }
    }
}
