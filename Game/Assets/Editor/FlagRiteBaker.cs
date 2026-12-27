using System;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Fenghuo.Game.Presentation;
using Object=UnityEngine.Object;
using static UnityEngine.Mathf;
using static Fenghuo.Game.Presentation.FlagRite;

public sealed partial class FootPoseBaker
{
    Vector2 allowedLow,allowedHigh,poleGrip;
    bool measuringPole;
    // A shorter arm needs a different place on the same pole, not a longer
    // arm. Intersect the reachable intervals over the complete gripping phase.
    // Use one constant hand spacing for the whole take to avoid wrist jitter.
    internal void FitStandardGrip(bool planting){
        poleGrip=default;
        allowedLow=Vector2.one*-.08f;
        allowedHigh=Vector2.one*.08f;
        measuringPole=true;
        float peak=0;
        try{
            for(int frame=0;frame<=RoundToInt(Duration*FPS);frame++)
                peak=Max(peak,StandardPose((float)frame/FPS,planting,out _,out _));
        }finally{measuringPole=false;}
        // Preserve the accepted take if both hands already touch the pole.
        if(peak<=.004f)return;
        for(int i=0;i<2;i++){
            if(allowedLow[i]>allowedHigh[i])throw new InvalidOperationException("No common hand placement on standard");
            poleGrip[i]=Clamp(0,allowedLow[i],allowedHigh[i]);
        }
        float gap=.307f+(planting?1:-1)*(poleGrip.x-poleGrip.y);
        if(gap<.17f)throw new InvalidOperationException("Hands too close on standard");
        Debug.Log($"[Standard] arm-fit offset left={poleGrip.x:F5}m right={poleGrip.y:F5}m gap={gap:F5}m previous peak={peak:F5}m");
    }

    // Both actors are posed from the two actual prop trajectories. Transform
    // samples are local to the original FBX; no second body mesh is generated.
    internal float StandardPose(float t,bool planting,out Vector3 origin,out Quaternion turn){
        left.RestoreShoulder();right.RestoreShoulder();
        for(int i=0;i<joints.Length;i++)joints[i].localRotation=bind[i];
        float s=planting?1:-1;
        var staff=planting?NewStandard(t):OldStandard(Min(t,Release));
        float walkTime=Approach(t,planting);
        float step=Ramp(walkTime,0,.79f);
        float sweep=planting?Ramp(t,2.48f,3.09f)-Ramp(t,3.08f,3.59f):Ramp(t,1.25f,1.78f)-Ramp(t,1.91f,2.49f);
        float extend=planting?Ramp(t,3.48f,3.94f)-Ramp(t,3.995f,4.2f):Ramp(t,.82f,1.31f)-Ramp(t,1.34f,1.73f);
        float grab=planting?1-Ramp(t,4.38f,4.98f):Ramp(t,.32f,.75f)*(1-Ramp(t,Release,2.26f));
        float squat=planting?.092f*(Ramp(t,3.95f,4.2f)-Ramp(t,4.21f,4.76f)):
            .115f*(Ramp(t,.37f,.87f)-Ramp(t,.87f,1.25f));
        float call=Ramp(t,4.27f,4.76f)-.7f*Ramp(t,5.42f,6.62f);
        float watch=planting?Ramp(t,4.47f,5.06f):Ramp(t,1.61f,2.34f);
        float bodyAngle=planting?Lerp(-161,-111,Ramp(t,3.42f,3.97f))+27*sweep:-s*112+41*sweep;
        float yaw=Lerp(-s*65,bodyAngle,Ramp(walkTime,.04f,.6f))-s*watch*40;
        turn=Quaternion.Euler(0,yaw,0);
        Quaternion into=Quaternion.Inverse(turn);
        origin=Socket+new Vector3(s*Lerp(1.23f,.517f,step),Lerp(-.51f,-.208f,step),Lerp(-.75f,.13f,step));
        Vector3 goal=into*(staff.grip-origin);
        Vector3 axis=into*staff.Direction;
        float breath=.009f*Sin(5*t);
        float walk=Sin(PI*step);
        float lean=7+96*squat+4*sweep-9*extend-7*call;
        hips.position=new Vector3(.018f*s*walk,standY-.038f+breath-squat+.021f*extend+.033f*call,.044f*grab+.070f*extend+.045f*sweep);
        hips.rotation=Quaternion.Euler(lean*.32f,s*8*sweep,-s*3*sweep)*hips.rotation;
        spine.rotation=Quaternion.Euler(lean*.68f,-s*14*sweep,s*4*sweep)*spine.rotation;
        head.rotation=Quaternion.Euler(-lean*.61f-9*extend-17*call,-s*19*watch,0)*head.rotation;
        var feetFrame=origin;
        float maxError=0;
        void Hand(Side side){
            float sign=side.sign;
            bool inside=sign*s>0;
            float shift=planting?.179f*(Ramp(t,1.73f,2.62f)-Ramp(t,4.036f,4.32f)):
                .23f*(Ramp(t,.84f,1.24f)-Ramp(t,1.42f,1.94f));
            int hand=sign<0?0:1;
            float lower=(inside?-.157f:.15f)-shift+poleGrip[hand];
            float planted=Ramp(walkTime,inside?.04f:.335f,inside?.405f:.79f);
            var foot=Vector3.Lerp(new Vector3(s*(inside?1.092f:1.38f),.616f,inside?-.62f:-.864f),
                new Vector3(s*(inside?.325f:.722f),inside?1.154f:.789f,inside?.207f:-.084f),planted);
            foot.y+=Sin(planted*PI)*(inside?.154f:.21f);
            var ankle=into*(foot+new Vector3(0,0,Socket.z)-feetFrame)+Vector3.up*ankleY;
            side.leg.Solve(ankle,new Vector3(sign*.56f,.22f,1),Quaternion.Euler(9*Sin(planted*PI),10*sign,0));
            if(side.clavicle)side.clavicle.rotation=Quaternion.Euler(0,-sign*(17+7*grab),0)*side.clavicle.rotation;
            float salute=call*(sign>0?1:.04f);
            var free=new Vector3(sign*(.289f+.083f*sweep),1.05f+.706f*salute,.287f+.048f*sweep);
            if(!planting&&t>=Release)free+=new Vector3(sign*.23f,.26f,.093f)*sweep;
            var target=Vector3.Lerp(free,goal+axis*lower,grab);
            var normal=Vector3.Slerp(Vector3.up,axis,grab);
            var frame=Frame(normal,new Vector3(-.27f*sign,.04f,1));
            if(measuringPole&&grab>.999f){
                // The wrist target slides by grab*delta along the staff.
                var arm=target-side.Centre(frame);
                float axial=Vector3.Dot(arm,axis);
                float reach=side.arm.reach-.0001f;
                float slack=reach*reach-(arm-axial*axis).sqrMagnitude;
                float half=slack>=0?Sqrt(slack):-1;
                allowedLow[hand]=Max(allowedLow[hand],(-axial-half)/grab);
                allowedHigh[hand]=Min(allowedHigh[hand],(-axial+half)/grab);
            }
            var grip=side.Grip(frame,target,new Vector3(.54f*sign,-1,-.13f),true);
            if(grab>.999f)maxError=Max(maxError,(grip-target).magnitude);

        }
        Hand(left);Hand(right);
        return maxError;
    }
}

public static class FlagRiteBaker
{
    const string Folder="Assets/Resources/Siege/";
    static T Store<T>(T obj,string name,string folder=Folder) where T:Object{
        var path=folder+name+".asset";
        var old=AssetDatabase.LoadAssetAtPath<T>(path);
        obj.name=name;
        if(!old){AssetDatabase.CreateAsset(obj,path);return obj;}
        EditorUtility.CopySerialized(obj,old);
        EditorUtility.SetDirty(old);Object.DestroyImmediate(obj);
        return old;
    }
    [MenuItem("Fenghuo/军旗/重烘夺旗双人动作")]
    public static void Bake(){
        if(Fenghuo.Game.Core.NationalInfantry.Published){NationalArmyInstaller.RebuildAll();return;}
        var take=ScriptableObject.CreateInstance<FlagRite>();
        take.bearers=new Actor[2];
        for(int k=0;k<2;k++){
            string name=k==0?"Blade":"Pike";
            var fb=AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Art/FieldArmy/"+name+"/"+name+".fbx");
            take.bearers[k]=BuildActor(fb,k,name,Folder);
        }
        Store(take,"CaptureRite");
        AssetDatabase.SaveAssets();
    }
    internal static Actor BuildActor(GameObject fb,int k,string name,string folder){
            var model=Object.Instantiate(fb);
            try{
                var solver=new FootPoseBaker(model,k);
                solver.FitStandardGrip(k!=0);
                var skin=model.GetComponentInChildren<SkinnedMeshRenderer>(true);
                Mesh corrected=null;
                var weights=skin.sharedMesh.boneWeights;
                if((name=="Blade"||name=="Blade_v01")&&solver.RepairBladeHem(skin,weights)>0){
                    var cloth=Object.Instantiate(skin.sharedMesh);
                    cloth.boneWeights=weights;
                    corrected=Store(cloth,"Standard"+name+"Cloth",folder);
                }
                var joints=model.GetComponentsInChildren<Transform>(true);
                var hip=solver.Need("Hips");
                var root=model.transform;
                int frames=RoundToInt(Duration*FPS)+1;
                var track=new Actor{
                    model=fb,repaired=corrected,bindOffset=root.localPosition,scale=root.localScale,bind=root.localRotation,
                    hip=Array.IndexOf(joints,hip),count=frames,origins=new Vector3[frames],
                    turns=new Quaternion[frames],hipPositions=new Vector3[frames]
                };
                Quaternion[,] poses=new Quaternion[frames,joints.Length];
                float peak=0,worst=0;
                for(int j=0;j<frames;j++){
                    float t=(float)j/FPS;
                    float error=solver.StandardPose(t,k!=0,out track.origins[j],out track.turns[j]);
                    if(error>peak){peak=error;worst=t;}
                    track.hipPositions[j]=hip.localPosition;
                    for(int i=0;i<joints.Length;i++)poses[j,i]=joints[i].localRotation;
                }
                track.tracked=Enumerable.Range(1,joints.Length-1).Where(i=>Enumerable.Range(1,frames-1)
                    .Any(j=>Abs(Quaternion.Dot(poses[j,i],poses[0,i]))<.9999999f)).ToArray();
                track.bones=new Quaternion[frames*track.tracked.Length];
                for(int j=0;j<frames;j++)for(int i=0;i<track.tracked.Length;i++)
                    track.bones[j*track.tracked.Length+i]=poses[j,track.tracked[i]];
                Debug.Log($"[Standard] {name} {frames} poses, {track.tracked.Length} bones; max grip deviation {peak:F5} m at {worst:F3}");
                if(!float.IsFinite(peak)||peak>.004f||track.hip<1||track.tracked.Length<15)throw new Exception("Invalid bearer data");
                return track;
            }finally{Object.DestroyImmediate(model);}
    }
}
