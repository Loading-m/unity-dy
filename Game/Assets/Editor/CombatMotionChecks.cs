using System;
using UnityEditor;
using UnityEngine;
using Fenghuo.Game.Battle;
using Fenghuo.Game.Core;
using Fenghuo.Game.Presentation;
using static UnityEngine.Mathf;
using Object=UnityEngine.Object;

// Offline only: no bootstrap, players, adapters, commands or network traffic.
public static class CombatMotionChecks
{
    static void Require(bool test,string note){
        if(!test)throw new InvalidOperationException("[Motion] "+note);
    }

    [MenuItem("Fenghuo/角色/验证步态、受击与马蹄")]
    public static void Verify(){
        var catalog=ExternalModelCatalog.LoadDefault();
        foreach(var shader in new[]{Shader.Find("Fenghuo/FactionPBR"),Resources.Load<Shader>("Siege/Radiance")})
            Require(shader&&!ShaderUtil.ShaderHasError(shader),"Missing or invalid combat shader");
        if(NationalInfantry.Published)NationalArmyInstaller.CheckMotion();
        else for(int role=0;role<3;role++)CheckFoot(role);
        CheckCadence();
        for(int test=0;test<10;test++)Horse(catalog,test);
        foreach(int hz in new[]{24,30,120})Horse(catalog,2,hz);
        CheckMountedStop(catalog);
        foreach(float amplitude in new[]{.5f,1.35f}){
            Horse(catalog,3,60,amplitude);
            Horse(catalog,6,60,amplitude);
        }
    }

    static void CheckCadence(){
        // Full cycles per second at steady pace, independent of frame rate.
        foreach(float fps in new[]{24f,30f,60f,120f}){
            foreach(var velocity in new[]{Vector2.up*1.3f,Vector2.up*3.2f,Vector2.down,Vector2.left,Vector2.right}){
                float dt=1/fps;
                var step=new InfantryGait(.42f);
                for(int i=0;i<fps*2;i++)step.Advance(velocity*dt,0,1,4,dt);
                float cycles=0;
                for(int i=0;i<fps;i++){
                    float old=step.Phase;
                    step.Advance(velocity*dt,0,1,4,dt);
                    cycles+=Repeat(step.Phase-old,1);
                }
                float length=velocity.x!=0?InfantryGait.Side:velocity.y<0?InfantryGait.Retreat:
                    velocity.y>2?InfantryGait.Run:InfantryGait.Walk;
                // At low speed the planted foot covers only the weighted
                // stride because the idle reference contributes no travel.
                float distance=cycles*length*step.Amount;
                Require(Abs(distance-velocity.magnitude)<.009f,$"Stride mismatch {fps}Hz {velocity}: {distance}m");
                if(velocity.x!=0)Require(step.Blend.y*velocity.x>.98f,"Wrong lateral take");
                if(velocity.y<0)Require(step.Blend.z>.98f,"Wrong backstep");
                var paused=step.Blend;
                step.Advance(Vector2.one,177,1,4,0);
                Require(paused==step.Blend,"Paused pose moved");
                for(int i=0;i<fps;i++)step.Advance(Vector2.zero,0,1,4,dt);
                Require(step.Amount==0,"Stopped unit still jogging");
            }
        }
        Debug.Log("[Motion] PASS 5 directions/speeds at 24/30/60/120 Hz, pause and stop");
    }

    static void CheckFoot(int role){
        string id=new[]{"Blade","Pike","Bow"}[role];
        var asset=AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/Art/FieldArmy/{id}/{id}.fbx");
        CheckFoot(role,asset,id);
    }
    internal static void CheckFoot(int role,GameObject asset,string id){
        var root=Object.Instantiate(asset);
        try{
            var solver=new FootPoseBaker(root,role);
            var left=solver.Need("LeftFoot");var right=solver.Need("RightFoot");var head=solver.Need("Head");
            var knee=solver.Need("LeftLeg");var hip=solver.Need("LeftUpLeg");
            float largest=0,shieldGap=0,gripError=0;
            foreach(int clip in new[]{1,InfantryGait.WalkClip,InfantryGait.RetreatClip,InfantryGait.LeftClip,InfantryGait.RightClip}){
                var first=solver.Sample(clip,0);
                var heel=left.position;
                float minHeight=100,maxHeight=-100,previous=0;
                for(int i=0;i<=120;i++){
                    var pose=solver.Sample(clip,i/120f);
                    float angle=Vector3.Angle(hip.position-knee.position,left.position-knee.position);
                    if(i>0)largest=Max(largest,Abs(angle-previous));
                    previous=angle;
                    Require(angle>39&&angle<170.8f,$"{id} knee lock clip {clip} frame {i}: {angle}");
                    minHeight=Min(minHeight,left.position.y);maxHeight=Max(maxHeight,left.position.y);
                    gripError=Max(gripError,pose.gripError);
                    if(i==120)Require((heel-left.position).magnitude<.0005f&&(pose.rightGrip-first.rightGrip).magnitude<.0005f,
                        $"{id} loop seam {clip}");
                }
                Require(maxHeight-minHeight>.067f,$"{id} shuffling in clip {clip}");
            }
            Require(largest<7&&gripError<.002f,id+" knee or grip discontinuity");
            var directions=new[]{Vector3.back,Vector3.forward,Vector3.left,Vector3.right};
            for(int i=0;i<4;i++){
                solver.Sample(0,0);
                var l=left.position;var r=right.position;var h=head.position;
                solver.Sample(6+i,.25f);
                Require(Vector3.Dot(head.position-h,directions[i])>.14f,id+" wrong flinch");
                Require(Max(left.position.y-l.y,right.position.y-r.y)>.053f,id+" missing recovery step");
                Require(Min((left.position-l).magnitude,(right.position-r).magnitude)<.003f,id+" planted shoe moved");
                solver.Sample(6+i,1);
                Require((h-head.position).sqrMagnitude<1e-8f,id+" failed recovery");
            }
            if(role==0)for(int i=41;i<=100;i++){
                float g=i*.01f;
                var hub=solver.Sample(10,g).shield.MultiplyPoint3x4(Vector3.forward*.087f);
                shieldGap=Max(shieldGap,(hub-CombatMotion.GuardCentre(g)).magnitude);
                Require(shieldGap<.003f,"Deflection not on shield");
            }
            Debug.Log($"[Motion] PASS {id} 5 cycles, 4 impacts, peak knee delta at 1/120 cycle={largest:F3}deg grip={gripError:F6}m guard={shieldGap:F6}m");
        }finally{Object.DestroyImmediate(root);}
    }

    static void CheckMountedStop(ExternalModelCatalog catalog){
        var horse=Object.Instantiate(catalog.warhorsePrefab).GetComponent<MountedWarhorseRig>();
        try{
            horse.Bind(Color.white,2);
            const float dt=1/60f;
            var pos=Vector3.zero;
            for(int i=0;i<210;i++){
                float t=i*dt;
                float size=Max(.005f,SmoothStep(0,1,Clamp01(t*4)));
                float speed=t<1?5.1f:0;
                pos.z+=speed*dt;
                horse.Pose(pos,0,0,size,t,dt,speed,Clamp01(speed/3.8f),0,0);
                if(i>160)Require(Abs(horse.Saddle.m13-horse.PelvisHeight)<.013f&&Abs(horse.Suspension)<.001f,
                    "horse still running at rest after initial size change");
            }
            horse.Pose(pos,0,0,1,4,0,0,0,0,1);
            var down=horse.Saddle;
            horse.Pose(pos,0,0,1,5,0,0,0,0,1);
            Require(horse.SupportMask==0&&(down.GetColumn(3)-horse.Saddle.GetColumn(3)).sqrMagnitude<1e-8f,
                "fallen horse moved");
            Debug.Log("[Motion] PASS horse scale-in, stop, stationary and fallen pose");
        }finally{Object.DestroyImmediate(horse.gameObject);}
    }

    // Directly pose the catalog rig in isolation. Distances are in metres.
    static void Horse(ExternalModelCatalog catalog,int scenario,int hz=60,float heave=1){
        var horse=Object.Instantiate(catalog.warhorsePrefab).GetComponent<MountedWarhorseRig>();
        MountedBodyRig rider=null;
        try{
            horse.Bind(Color.white,3);
            if(heave!=1){
                rider=Object.Instantiate(catalog.marshalPrefab).GetComponent<MountedBodyRig>();
                rider.Bind(Color.white);
            }
            var feet=new[]{horse.frontLeft,horse.frontRight,horse.hindLeft,horse.hindRight};
            var last=new Vector3[4];
            Vector3 position=Vector3.zero;
            float y=0,peak=0,plant=0,slip=0,low=10,high=0,across=10,edge=0,brake=0;
            float lastRise=0,riseChange=0,grip=0,stirrup=0;
            int mask=0,bits=0;
            float dt=1f/hz;
            for(int i=0;i<10*hz;i++){
                float t=i*dt;
                float speed=scenario switch{
                    0=>1.37f,1=>3.2f,2=>5.1f,3=>7.9f,
                    4=>2.9f+2.12f*Sin(t*5.19f)+.45f*Sin(t*47),
                    5=>7.4f*Clamp01(1-Abs(t-5)*.277f),
                    6=>3.5f+3.5f*Cos(t*3),
                    7=>3.45f*Cos(t*3),
                    8=>7.9f*(1-SmoothStep(0,1,Clamp01((t-1)*2.4f))),
                    _=>0};
                float yaw=scenario switch{
                    5=>75*Sin(t*1.35f),6=>80*Sin(2*t),7=>90*Sin(1.3f*t),9=>122*t,_=>0};
                float lean=scenario==6?-8*Cos(2*t):scenario==7?-8*Cos(1.3f*t):0;
                float run=Clamp01(Abs(speed)/3.8f);
                var facing=Quaternion.Euler(0,yaw,0);
                position+=facing*Vector3.forward*(speed*dt);
                horse.Pose(position,yaw,lean,1,t,dt,Abs(speed),run,0,0,heave);
                float height=horse.Saddle.m13;
                low=Min(low,height);high=Max(high,height);
                if(i>0)peak=Max(peak,Abs(height-y));
                if(i>1)riseChange=Max(riseChange,Abs(height-y-lastRise));
                lastRise=height-y;
                y=height;
                int active=horse.SupportMask;
                bits|=active;
                plant=Max(plant,horse.MaxFootError);
                for(int leg=0;leg<4;leg++){
                    var sole=feet[leg].Contact;
                    float dx=(sole-last[leg]).magnitude;
                    if((mask&active&(1<<leg))!=0)slip=Max(slip,dx);
                    if(i>0&&((mask^active)&(1<<leg))!=0)edge=Max(edge,dx);
                    if(scenario==8&&t>1.66f)brake=Max(brake,dx);
                    if((leg&1)!=0)across=Min(across,Vector3.Dot(sole-last[leg-1],facing*Vector3.right));
                    last[leg]=sole;
                }
                mask=active;
                if(i%41==0){
                    horse.Pose(position,yaw,lean,1,t,0,Abs(speed),run,0,0,heave);
                    Require(Abs(horse.Saddle.m13-height)<.00001f&&mask==horse.SupportMask,"horse changed while paused");
                    for(int leg=0;leg<4;leg++)Require(Vector3.Distance(last[leg],feet[leg].Contact)<.00005f,
                        $"horse {scenario} at {i}: hoof moved while paused");
                }
                if(rider){
                    float thrust=.55f+.45f*Sin(4*t);
                    var seat=horse.SeatedPose(run,0,thrust);
                    var pose=new MountedLancePose(0,run,thrust,horse.Breath,Vector4.zero);
                    rider.Stirrups(seat,horse.LeftAnkle,horse.RightAnkle);
                    rider.Pose(seat,in pose,horse.Beat*run,0);
                    grip=Max(grip,rider.GripError);
                    stirrup=Max(stirrup,Vector3.Distance(rider.left.ankle.position,horse.LeftAnkle),
                        Vector3.Distance(rider.right.ankle.position,horse.RightAnkle));
                }
            }
            Require(bits==15&&plant<.002f&&slip<.002f,$"horse {scenario}: lost contact {bits}/{plant}/{slip}");
            Require(across>.085f&&edge<.070f*Max(1,Pow(dt*60,2))&&brake<.085f,
                $"horse {scenario}: crossed legs, impact or stop {across}/{edge}/{brake}");
            Require(peak<(scenario<4?.35f:.58f)*Max(1,heave)*dt,$"horse {scenario}: saddle jump {peak}");
            if(scenario<4)Require(high-low>.018f*heave&&high-low<.062f*heave&&riseChange<7*dt*dt*heave,
                $"horse {scenario}: heave discontinuity {high-low}/{riseChange}");
            if(rider)Require(grip<.002f&&stirrup<.12f,$"horse {scenario}: grip or stirrup {grip}/{stirrup}");
            Debug.Log($"[Motion] PASS horse scenario={scenario} hz={hz} samples={hz*10} heave={heave} "+
                $"peak saddle Y step={peak:F6}m spread={high-low:F6}m plant={plant:F6}m peak stance travel={slip:F6}m "+
                $"track min={across:F4}m transition={edge:F4}m"+(rider?$" grip={grip:F6}m stirrup={stirrup:F6}m":""));
        }finally{
            if(rider)Object.DestroyImmediate(rider.gameObject);
            Object.DestroyImmediate(horse.gameObject);
        }
    }
}
