using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Profiling;
using Fenghuo.Game.Core;
using Fenghuo.Game.Battle;
using Object=UnityEngine.Object;
using Entry=Fenghuo.Game.Core.ExternalModelCatalog.VatUnitEntry;
using N=Fenghuo.Game.Core.NationalInfantry;
using static UnityEngine.Mathf;

// All measurements are on the installed, reloaded FBX/VAT. No play mode, no live
// server. Partial checks never masquerade as a complete national roster.
public static class NationalArmyChecks
{
    static void Need(bool ok,string why){if(!ok)throw new InvalidDataException("[NationalArmy] "+why);}
    // The wrist refit changes only vertices with a contribution from an arm
    // or clavicle. Preserve the original, full-frame precision gate for every
    // other vertex, including the entire independently modelled weapon set.
    static bool[] ArmWeights(N profile){
        var file=Path.GetDirectoryName(AssetDatabase.GetAssetPath(profile.unit.bakedBaseMesh))+"/"+N.Profession(profile.role)+".fbx";
        var actor=Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(file));
        try{
            var rig=new FootPoseBaker(actor,profile.role);
            var skin=actor.GetComponentInChildren<SkinnedMeshRenderer>(true);
            var left=rig.Need("LeftShoulder");
            var right=rig.Need("RightShoulder");
            var affected=Array.ConvertAll(skin.bones,b=>b.IsChildOf(left)||b.IsChildOf(right));
            var weights=skin.sharedMesh.boneWeights;
            if(profile.batch=="Blade_v01")rig.RepairBladeHem(skin,weights);
            bool Active(int bone,float weight)=>weight>0&&affected[bone];
            return Array.ConvertAll(weights,w=>Active(w.boneIndex0,w.weight0)||Active(w.boneIndex1,w.weight1)||
                Active(w.boneIndex2,w.weight2)||Active(w.boneIndex3,w.weight3));
        }finally{Object.DestroyImmediate(actor);}
    }
    static void Compare(Entry before,N profile){
        var after=profile.unit;
        var refit=ArmWeights(profile);
        var info=before.vatMaterial.GetVector("_VatParams");
        var dense=after.vatMaterial.GetVector("_VatParams");
        Need(info.w==dense.w,after.label+" changed frame count");
        int nextRows=(int)dense.z,step=nextRows*(int)dense.x;
        ArmyAtlas.Indices(after.bakedBaseMesh,(int)dense.x,nextRows,out var positionAt,out var normalAt,after.normTex.width);
        int rows=(int)info.z,verts=before.bakedBaseMesh.vertexCount,frames=(int)info.w;
        Need(verts==after.bakedBaseMesh.vertexCount,after.label+" changed vertex count");
        float posErr=0,normalErr=0;
        long measured=0,refitted=0;
        for(int frame=0;frame<frames;frame+=6){
            int take=Min(6,frames-frame);
            var a=RestPoseBaker.ReadPose(before.posTex,frame*rows,take*rows);
            var b=RestPoseBaker.ReadPose(after.posTex,frame*nextRows,take*nextRows);
            var c=RestPoseBaker.ReadPose(before.normTex,frame*rows,take*rows);
            var d=RestPoseBaker.ReadPose(after.normTex,frame*nextRows,take*nextRows);
            for(int j=0;j<take;j++)for(int k=0;k<verts;k++){
                if(k<refit.Length&&refit[k]){refitted++;continue;}
                int i=j*rows*(int)info.x+k;
                int ni=j*nextRows*after.normTex.width+normalAt[k];
                var p=a[i]-b[j*step+positionAt[k]];
                posErr=Max(posErr,p.r*p.r+p.g*p.g+p.b*p.b);
                var n=new Vector3(c[i].r,c[i].g,c[i].b);
                if(n.sqrMagnitude<.1f)continue; // collapsed gear during carry/brace
                float delta=Vector3.Angle(n,ArmyNormals.Decode(d[ni].r,d[ni].g));
                normalErr=Max(normalErr,delta);
                measured++;
            }
        }
        float traceErr=0;
        for(int form=0;form<=after.FormCount;form++)for(int i=0;i<34;i++){
            float t=i/33f;
            traceErr=Max(traceErr,(before.Head(t,form)-after.Head(t,form)).magnitude,
                (before.Contact(t,false,form)-after.Contact(t,false,form)).magnitude,
                (before.Contact(t,true,form)-after.Contact(t,true,form)).magnitude);
        }
        Debug.Log($"[NationalArmy] atlas check {after.label}: frames={frames} fixedPositions={verts*frames-refitted} refitSamples={refitted} normals={measured} peakPosition={Sqrt(posErr):F7}m normal={normalErr:F4}deg trace={traceErr:F7}m");
        Need(refitted>0&&refitted<refit.Length*frames*.55f,"Unexpected arm coverage "+after.label);
        Need(Sqrt(posErr)<.0001f&&traceErr<.00001f&&normalErr<1.1f,after.label+" mismatch with approved rig");
    }
    // Full-sized GPU instanced draw, with the same property arrays and submeshes as
    // FlushBatch. Change only the team color to detect accidental re-tint of skin.
    static Color32[] Render(Entry unit,int role,Color team,Vector4 motion,bool side,string file,int surfaces=3,Vector3? wrist=null,int nation=0){
        const int layer=30,w=808,h=928;
        var stage=new GameObject("Uniform proof"){hideFlags=HideFlags.HideAndDontSave};
        var light=new GameObject("Uniform key"){hideFlags=HideFlags.HideAndDontSave};
        var cam=stage.AddComponent<Camera>();
        cam.enabled=false;cam.cullingMask=1<<layer;
        cam.clearFlags=CameraClearFlags.SolidColor;cam.backgroundColor=new Color(.17f,.175f,.18f,0);
        cam.orthographic=true;cam.orthographicSize=side?(role==1?1.95f:1.29f):(role==1?1.49f:1.17f);cam.nearClipPlane=.1f;cam.farClipPlane=16;
        cam.allowHDR=false;cam.allowMSAA=false;cam.renderingPath=RenderingPath.Forward;
        var aim=new Vector3(0,!side&&role==1?1.27f:.99f,side?(role==1?.98f:.37f):0);
        cam.transform.position=aim+(side?new Vector3(5f,.5f,2):new Vector3(role==1?-1.63f:0,.4f,5));
        if(wrist.HasValue){
            aim=wrist.Value;
            cam.transform.position=aim+new Vector3(side?3.65f:-3.1f,1.2f,3.65f);
            cam.orthographicSize=.665f;
        }
        cam.transform.LookAt(aim);
        var sun=light.AddComponent<Light>();
        sun.type=LightType.Directional;sun.color=new Color(1,.96f,.9f);sun.intensity=1.2f;
        sun.cullingMask=cam.cullingMask;
        light.transform.rotation=Quaternion.LookRotation(new Vector3(.3f,-.78f,-1f));
        var prior=RenderTexture.active;
        var target=RenderTexture.GetTemporary(w,h,24,RenderTextureFormat.ARGB32);
        var screenshot=new Texture2D(w,h,TextureFormat.RGBA32,false);
        try{
            cam.targetTexture=target;
            var props=new MaterialPropertyBlock();
            props.SetFloat("_UseVAT",1);props.SetColor("_Team",team);
            props.SetVectorArray("_Motion",new[]{motion});
            props.SetVectorArray("_Combat",new[]{Vector4.zero});
            props.SetVectorArray("_Stride",new[]{Vector4.zero});
            for(int sub=0;sub<2;sub++){
                if((surfaces&(1<<sub))==0)continue;
                props.SetFloat("_FieldGear",unit.GearAt(sub)?LegionFormationSystem.FieldKit(role,nation):0);
                Graphics.DrawMeshInstanced(unit.bakedBaseMesh,sub,unit.MaterialFor(sub),
                    new[]{Matrix4x4.identity},1,props,ShadowCastingMode.Off,false,layer,cam,LightProbeUsage.Off);
            }
            if(role==2&&motion.w==1&&motion.z>.065f&&motion.z<.67f){
                var kit=Resources.Load<ArcherEquipment>("Siege/ArcherEquipment");
                Vector3 tail=unit.Contact(motion.z,false);
                var axis=(unit.Contact(motion.z,true)-tail).normalized;
                props.Clear();props.SetFloat("_Gear",3);
                var shaft=Matrix4x4.TRS(tail,Quaternion.LookRotation(axis),Vector3.one);
                Graphics.DrawMeshInstanced(kit.arrow,0,kit.material,new[]{shaft},1,props,ShadowCastingMode.Off,
                    true,layer,cam,LightProbeUsage.Off);
            }
            cam.Render();
            RenderTexture.active=target;
            screenshot.ReadPixels(new Rect(0,0,w,h),0,0,false);
            var pixels=screenshot.GetPixels32();
            if(file!=null){
                for(int i=0;i<pixels.Length;i++)pixels[i].a=255;
                screenshot.SetPixels32(pixels);
                File.WriteAllBytes(file,screenshot.EncodeToPNG());
            }
            return pixels;
        }finally{
            RenderTexture.active=prior;
            cam.targetTexture=null;
            Object.DestroyImmediate(screenshot);
            Object.DestroyImmediate(light);Object.DestroyImmediate(stage);
            RenderTexture.ReleaseTemporary(target);
        }
    }
    // Inspect the skinned hand vertices in the compiled VAT rather than just the
    // IK targets. A solver may report a perfect shaft orientation even when an
    // auto-generated wrist socket does not sit inside the palm.
    static void SpearHands(N profile,FootPoseBaker fit,GameObject instance,string output){
        var entry=profile.unit;
        var skin=instance.GetComponentInChildren<SkinnedMeshRenderer>(true);
        var bones=skin.bones;
        var weights=skin.sharedMesh.boneWeights;
        var dims=entry.vatMaterial.GetVector("_VatParams");
        int width=(int)dims.x,rows=(int)dims.z;
        ArmyAtlas.Indices(entry.bakedBaseMesh,width,rows,out var where,out _,entry.normTex.width);
        var hands=new[]{fit.Need("LeftHand"),fit.Need("RightHand")};
        var vertices=new[]{new System.Collections.Generic.List<int>(),new System.Collections.Generic.List<int>()};
        for(int j=0;j<2;j++)for(int k=0;k<weights.Length;k++){
            var w=weights[k];
            float Own(int id,float factor)=>factor>0&&bones[id].IsChildOf(hands[j])?factor:0;
            float total=Own(w.boneIndex0,w.weight0)+Own(w.boneIndex1,w.weight1)+Own(w.boneIndex2,w.weight2)+Own(w.boneIndex3,w.weight3);
            if(total>=.4f)vertices[j].Add(k);
        }
        Need(vertices[0].Count>0&&vertices[1].Count>0,profile.batch+" has no weighted hands");
        var arts=entry.vatMaterial.GetVector("_VatArts");
        var closestWorst=new float[2];
        var worstSupport=new[]{int.MaxValue,int.MaxValue};
        for(int form=0;form<=entry.FormCount;form++){
            int first=form==0?(int)entry.attackClip.x:(int)arts.x+(form-1)*(int)arts.y;
            for(int frame=0;frame<34;frame+=6){
                int count=Min(6,34-frame);
                var data=RestPoseBaker.ReadPose(entry.posTex,(first+frame)*rows,count*rows);
                for(int k=0;k<count;k++){
                    var pose=fit.Sample(2,(frame+k)/33f,form);
                    var axis=(pose.leftGrip-pose.rightGrip).normalized;
                    for(int hand=0;hand<2;hand++){
                        var centre=hand==0?pose.leftGrip:pose.rightGrip;
                        float nearest=float.PositiveInfinity;
                        int near=0;
                        foreach(int point in vertices[hand]){
                            var c=data[where[point]+k*width*rows];
                            var offset=new Vector3(c.r,c.g,c.b)-centre;
                            float along=Vector3.Dot(offset,axis);
                            if(Abs(along)>.082f)continue;
                            var radial=(offset-axis*along).magnitude;
                            nearest=Min(nearest,radial);if(radial<.041f)near++;
                        }
                        closestWorst[hand]=Max(closestWorst[hand],nearest);
                        worstSupport[hand]=Min(worstSupport[hand],near);
                    }
                }
            }
            float t=form==0?.53f:form==1?.47f:.38f;
            var hold=fit.Sample(2,t,form);
            var focus=(hold.leftGrip+hold.rightGrip)*.5f+new Vector3(0,.096f,-.06f);
            Render(entry,1,Color.white,new Vector4(0,0,t,1+form*.1f),form!=1,output+"/"+profile.batch+"-hands"+form+".png",3,focus);
        }
        Debug.Log($"[NationalArmy] hands {profile.batch} verts={vertices[0].Count}/{vertices[1].Count} worstNearestAxis={closestWorst[0]:F5}/{closestWorst[1]:F5}m minNear41mm={worstSupport[0]}/{worstSupport[1]}");
        Need(closestWorst[0]<.05f&&closestWorst[1]<.05f,profile.batch+" loose pole grip; check skinned palms");
    }
    // A pole can intersect both hand sockets while the wrist folds backwards.
    // Independently test the direction from wrist to knuckles on each skeleton.
    static void WristCheck(N profile,FootPoseBaker fit){
        float peak=0,knuckles=0,contact=0;
        void Check(string side,Vector3? goal){
            var wrist=fit.Need(side+"Hand").position;
            var forearm=wrist-fit.Need(side+"ForeArm").position;
            var palm=fit.Need(side=="Left"?"socket_hand_L":"socket_hand_R").position;
            var bones=(fit.Need(side+"HandIndex1").position+fit.Need(side+"HandMiddle1").position+
                fit.Need(side+"HandRing1").position+fit.Need(side+"HandPinky1").position)*.25f;
            peak=Max(peak,Vector3.Angle(forearm,palm-wrist));
            knuckles=Max(knuckles,Vector3.Angle(forearm,bones-wrist));
            if(goal.HasValue)contact=Max(contact,(palm-goal.Value).magnitude);
        }
        for(int clip=0;clip<=InfantryGait.RightClip+1;clip++){
            if(profile.role!=0&&(clip==4||clip==5||clip==10))continue;
            int forms=clip==2?profile.unit.FormCount:0;
            int frames=clip==2?34:40;
            for(int form=0;form<=forms;form++)for(int i=0;i<frames;i++){
                float u=(float)i/(frames-1);
                var p=clip>InfantryGait.RightClip?fit.VictoryCrowd(u):fit.Sample(clip,u,form);
                Check("Left",p.leftGrip);Check("Right",p.rightGrip);
            }
        }
        if(profile.role<2){
            fit.FitStandardGrip(profile.role==1);
            for(int j=0;j<profile.standard.count;j++){
                fit.StandardPose((float)j/Fenghuo.Game.Presentation.FlagRite.FPS,profile.role==1,out _,out _);
                Check("Left",null);Check("Right",null);
            }
        }
        Debug.Log($"[NationalArmy] wrist {profile.batch} palm={peak:F2} knuckles={knuckles:F2} contact={contact:F7}m");
        Need(peak<85&&knuckles<85&&contact<.0002f,"Wrist refit failed "+profile.batch);
    }
    static void Inspect(N profile,string output,bool draw){
        var unit=profile.unit;
        var fb=AssetDatabase.LoadAssetAtPath<GameObject>(
            Path.GetDirectoryName(AssetDatabase.GetAssetPath(unit.bakedBaseMesh))+"/"+N.Profession(profile.role)+".fbx");
        var actor=Object.Instantiate(fb);
        try{
            var fit=new FootPoseBaker(actor,profile.role);
            fit.Sample(0,0);
            var left=fit.Need("LeftArm").position;
            var right=fit.Need("RightArm").position;
            var head=fit.Need("Head").position;
            Debug.Log($"[NationalArmy] {profile.batch} shoulder={.5f*(left.y+right.y):F4}m head={head.y:F4}m spacing={Vector3.Distance(left,right):F4}m");
            float contactError=0,grip=0;
            for(int f=0;f<=unit.FormCount;f++)for(int j=0;j<34;j++){
                float u=j/33f;
                var pose=fit.Sample(2,u,f);
                grip=Max(grip,pose.gripError);
                contactError=Max(contactError,Vector3.Distance(pose.edgeBase,unit.Contact(u,false,f)),
                    Vector3.Distance(pose.edgeTip,unit.Contact(u,true,f)),
                    Vector3.Distance(fit.Need("Head").position,unit.Head(u,f)));
            }
            Need(contactError<.00001f&&grip<.004f,"Attack/contact drift "+profile.batch);
            WristCheck(profile,fit);
            if(profile.role==1&&draw)SpearHands(profile,fit,actor,output);
            var kit=Resources.Load<ArcherEquipment>("Siege/ArcherEquipment");
            if(profile.role==2)Need(Abs((unit.Contact(.67f,true)-unit.Contact(.67f,false)).magnitude-
                kit.arrow.bounds.size.z)<.003f,profile.batch+" arrow length differs at release");
            Debug.Log($"[NationalArmy] {profile.batch} attacks={34*(unit.FormCount+1)} contact={contactError:F6}m grip={grip:F6}m");
        }finally{Object.DestroyImmediate(actor);}
        if(profile.role<2){
            // The live capture is a real armature, not the packed army mesh.
            var track=profile.standard;
            var carrier=Object.Instantiate(track.model);
            try{
                var rig=new FootPoseBaker(carrier,profile.role);
                rig.FitStandardGrip(profile.role==1);
                var bones=carrier.GetComponentsInChildren<Transform>(true);
                float angle=0,position=0,grip=0;
                for(int i=0;i<track.count;i++){
                    float t=(float)i/Fenghuo.Game.Presentation.FlagRite.FPS;
                    float error=rig.StandardPose(t,profile.role==1,out var at,out var turn);
                    grip=Max(grip,error);
                    angle=Max(angle,Quaternion.Angle(turn,track.turns[i]));
                    position=Max(position,(at-track.origins[i]).magnitude,
                        (rig.Need("Hips").localPosition-track.hipPositions[i]).magnitude);
                    for(int k=0;k<track.tracked.Length;k++)
                        angle=Max(angle,Quaternion.Angle(bones[track.tracked[k]].localRotation,track.bones[i*track.tracked.Length+k]));
                }
                Need(position<.0001f&&angle<.15f&&grip<.0041f,profile.batch+" incorrect standard animation");
                Debug.Log($"[NationalArmy] standard {profile.batch} frames={track.count} pos={position:F6}m rot={angle:F4}deg grip={grip:F6}m");
            }finally{Object.DestroyImmediate(carrier);}
        }
        if(!draw)return;
        var idle=new Vector4(.29f,0,0,-1);
        var a=Render(unit,profile.role,Color.red,idle,false,output+"/"+profile.batch+".png");
        var b=Render(unit,profile.role,Color.green,idle,false,null);
        int max=0,painted=0;
        for(int i=0;i<a.Length;i++){
            max=Max(max,Max(Abs(a[i].r-b[i].r),Max(Abs(a[i].g-b[i].g),Abs(a[i].b-b[i].b))));
            if(b[i].a>127)painted++;
        }
        Need(painted>15000&&painted<a.Length*.84f,profile.batch+" no visible portrait: "+painted);
        Need(max<=1,profile.batch+" team color altered the skin, difference="+max);
        Render(unit,profile.role,Color.blue,new Vector4(.29f,0,profile.role==2?.66f:.53f,1),true,output+"/"+profile.batch+"-weapon.png");
        int Visible(Color32[] view){
            int pixels=0;
            for(int i=0;i<view.Length;i++)if(view[i].a>127)pixels++;
            return pixels;
        }
        var end=new Vector4(.29f,0,1,2);
        int body=Visible(Render(unit,profile.role,Color.green,end,false,null,1));
        int gear=Visible(Render(unit,profile.role,Color.green,end,false,null,2,nation:profile.nation));
        Need(body==0&&gear>25,profile.batch+" withdrawal retained a body or lost the weapon");
        Need(Visible(Render(unit,profile.role,Color.green,new Vector4(.29f,0,.64f,2),false,null,1))==0,
             profile.batch+" armed body still visible after departure");
        if(profile.role==0){
            var crew=new Vector4(.29f,-1,.18f,2);
            Need(Visible(Render(unit,0,Color.white,crew,false,null,1))>1000&&
                 Visible(Render(unit,0,Color.white,crew,false,null,2))==0,
                 profile.batch+" gear appeared on an empty-handed retreat");
            for(int mode=3;mode<=5;mode++){
                var motion=new Vector4(.2f,.57f,0,mode);
                Need(Visible(Render(unit,0,Color.white,motion,false,null,1))>15000,profile.batch+" no crew in mode "+mode);
                Need(Visible(Render(unit,0,Color.white,motion,false,null,2))==0,profile.batch+" carried gear on gate duty");
            }
        }
        Debug.Log($"[NationalArmy] rendered {profile.batch} visible={painted} max RGB delta from red to green={max} withdrawn body={body} gear={gear}");
    }
    [MenuItem("Fenghuo/角色/分国军士/离线检查已到件与棚拍")]
    public static void CheckAvailable(){
        var observed=new System.Collections.Generic.List<N>();
        var shapes=new System.Collections.Generic.HashSet<string>();
        ArmyNormals.Verify();
        var original=ExternalModelCatalog.LoadDefault();
        var oldTime=Shader.GetGlobalFloat("_BattleTime");
        long bytes=0,payload=0;
        const string output="Logs/NationalArmy";
        Directory.CreateDirectory(output);
        try{
            Shader.SetGlobalFloat("_BattleTime",.1f);
            for(int n=0;n<4;n++)for(int r=0;r<3;r++){
                if(!Resources.Load<N>(N.Resource+N.Key(n,r)))continue;
                var profile=N.Load(n,r);
                payload+=profile.PayloadBytes;
                bytes+=Profiler.GetRuntimeMemorySizeLong(profile.unit.posTex)+Profiler.GetRuntimeMemorySizeLong(profile.unit.normTex);
                Need(shapes.Add(NationalArmyInstaller.Shape(n,r)),profile.batch+" repeats a body");
                bool rejected=false;
                try{profile.Require((n+1)%4,r);}catch(InvalidOperationException){rejected=true;}
                Need(rejected,"Wrong nation accepted "+profile.batch);
                if(original&&original.HasVatInfantry(r)&&profile.batch==N.Profession(r)+"_v01")
                    Compare(original.GetVatInfantry(r),profile);
                Inspect(profile,output,true);
                observed.Add(profile);
            }
            Need(observed.Count>0,"No profile loaded");
            LegionFormationSystem.VerifyInfantryBindings(observed.ToArray());
            Debug.Log($"[NationalArmy] Checked {observed.Count}/12 real units using {SystemInfo.graphicsDeviceType}; texture data={payload/1048576.0:F2}MiB, editor-reported VAT={bytes/1048576.0:F2}MiB.");
        }finally{Shader.SetGlobalFloat("_BattleTime",oldTime);}
    }
}
