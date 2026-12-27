using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Fenghuo.Game.Core;
using Fenghuo.Game.Presentation;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;
using static UnityEngine.Mathf;

public static partial class MarshalBody
{
    const string Nationals = "Assets/Art/MarshalNations/";
    const string NationAsset = "Assets/Resources/" + MarshalNations.ResourcePath + ".asset";
    const string ReportPath = "../Build/Verification/MarshalNations/";
    static readonly string[] Countries={"Qi","Chu","Yan","Zhao"};

    static string CountrySource(int index) => index==3?Source:"../AssetsSource/Models/Characters/Marshal_"+Countries[index]+"_v01/";
    static string CountryArt(int index) => index==3?Art:Nationals+Countries[index]+"/";
    static MountedBodyRig InstalledRig(int index) => Asset<GameObject>(CountryArt(index)+"MarshalSeat.prefab").GetComponent<MountedBodyRig>();

    static string Digest(string path)
    {
        using var stream=File.OpenRead(path);
        using var sha=SHA256.Create();
        return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-","").ToLowerInvariant();
    }

    [Serializable]
    sealed class Measure
    {
        public string country;
        public float shoulder, width, crown, headBase, minLeft, minRight, footHeight, palmL, palmR;
        public float nominalScale, effectiveShoulder, correctedPitch, soleDelta, bootToe, bootHeel;
        public float ankleError, mountedGripError, maxReachCorrection;
        public float bridleEndError, maxReinSpan, minReinSpan=100, seatedShoulder, seatedHeadBase;
        public float seatGapP10, seatGapP50, seatGapP90;
        public int triangles, bones, cloakSurfaceTriangles;
        public string meshSHA256, baseColorSHA256;
        [NonSerialized] public float pitchDelta;
        public float MinY => Min(minLeft,minRight);
    }

    // Evaluate the actual four bone weights, not the FBX bind pose or the
    // editor's stale renderer bounds. The floor is the lower of the two soles.
    static Measure Standing(MountedBodyRig template)
    {
        var body=Object.Instantiate(template);
        try
        {
            body.Bind(Color.white);
            body.FootGroundY=0;
            body.FootPose(Matrix4x4.Translate(Vector3.up*body.FootHeight),0,0,0,0,0,1,1,0);
            var feet=new[]{new List<Vector3>(),new List<Vector3>()};
            var ankles=new[]{body.left.ankle,body.right.ankle};
            float top=float.NegativeInfinity;
            int triangles=0,bones=0;
            foreach(var skin in body.GetComponentsInChildren<SkinnedMeshRenderer>())
            {
                var mesh=skin.sharedMesh;
                var points=mesh.vertices;
                var weights=mesh.boneWeights;
                var joints=skin.bones;
                var bind=mesh.bindposes;
                var matrices=joints.Select((bone,i)=>bone.localToWorldMatrix*bind[i]).ToArray();
                int Foot(Transform bone)=>Array.FindIndex(ankles,t=>bone==t||bone.IsChildOf(t));
                var side=joints.Select(Foot).ToArray();
                bones+=joints.Length;
                triangles+=mesh.triangles.Length/3;
                for(int i=0;i<points.Length;i++)
                {
                    var w=weights[i];
                    var p=points[i];
                    var v=matrices[w.boneIndex0].MultiplyPoint3x4(p)*w.weight0+
                          matrices[w.boneIndex1].MultiplyPoint3x4(p)*w.weight1+
                          matrices[w.boneIndex2].MultiplyPoint3x4(p)*w.weight2+
                          matrices[w.boneIndex3].MultiplyPoint3x4(p)*w.weight3;
                    Check(float.IsFinite(v.sqrMagnitude),"Invalid skinned point");
                    top=Max(top,v.y);
                    int j=side[w.boneIndex0];
                    if(j>=0)feet[j].Add(v);
                }
            }
            Check(feet.All(f=>f.Count>20),"Missing ankle skin weights");
            float a=feet[0].Min(p=>p.y), b=feet[1].Min(p=>p.y), floor=Min(a,b);
            var measure=new Measure {
                shoulder=.5f*(body.left.shoulder.position.y+body.right.shoulder.position.y)-floor,
                width=Length(body.left.shoulder,body.right.shoulder),
                headBase=body.head.position.y-floor,crown=top-floor,minLeft=a,minRight=b,
                footHeight=body.FootHeight,palmL=body.left.palm.magnitude,palmR=body.right.palm.magnitude,
                correctedPitch=-7.39f+body.bootPitchCorrection,soleDelta=body.soleCorrection,
                triangles=triangles,bones=bones,
                cloakSurfaceTriangles=body.cloakSurface?body.cloakSurface.triangles.Length/3:0
            };
            for(int i=0;i<2;i++)
            {
                var foot=feet[i];
                float lo=foot.Min(p=>p.z),hi=foot.Max(p=>p.z);
                Check(hi-lo>.12f&&hi-lo<.51f,"Invalid boot span");
                // A curved toe often rises at the tip. Measure contact under
                // the ball and heel instead of aligning the costume extremes.
                var rear=foot.Where(p=>p.z<Lerp(lo,hi,.29f)).OrderBy(p=>p.y).First();
                var front=foot.Where(p=>p.z>Lerp(lo,hi,.63f)).OrderBy(p=>p.y).First();
                measure.pitchDelta+=.5f*Atan2(front.y-rear.y,front.z-rear.z)*Rad2Deg;
                var patch=foot.Where(p=>p.y<floor+.034f).ToArray();
                if(patch.Length==0)patch=foot.ToArray();
                measure.bootHeel+=.5f*(ankles[i].position.z-patch.Min(p=>p.z));
                measure.bootToe+=.5f*(patch.Max(p=>p.z)-ankles[i].position.z);
            }
            return measure;
        }
        finally {Object.DestroyImmediate(body.gameObject);}
    }

    // Keep the horse, weapon length, game collision and common Inspector size
    // unchanged. Only move/scale the child and its measured grip offsets.
    static void FitCountry(MountedBodyRig body,Transform model)=>FitHeight(body,model,1.400f);

    static void FitHeight(MountedBodyRig body,Transform model,float goal)
    {
        var first=Standing(body);
        Debug.Log($"[MarshalNations] {body.name} before shoulder={first.shoulder:F4} boot={first.MinY:F4} pitchDelta={first.pitchDelta:F2}");
        Check(first.shoulder>1.11f&&first.shoulder<1.7f,"Review body proportions before calibration");
        for(int pass=0;pass<3;pass++)
        {
            var m=Standing(body);
            float factor=goal/m.shoulder;
            model.localScale*=factor;
            model.localPosition*=factor;
            body.left.palm*=factor;
            body.right.palm*=factor;
            body.collarLift=Clamp(.5f*(body.left.shoulder.position.y+body.right.shoulder.position.y)-.475f,-.1f,.1f);
            body.bootPitchCorrection=Clamp(body.bootPitchCorrection+m.pitchDelta,-18,18);
            body.soleCorrection=Clamp((body.soleCorrection-m.MinY)*factor,-.075f,.075f);
        }
        var result=Standing(body);
        body.toeCorrection=Clamp(result.bootToe-.213f,-.12f,.12f);
        body.heelCorrection=Clamp(result.bootHeel-.056f,-.05f,.11f);
        Debug.Log($"[MarshalNations] {body.name} fitted {JsonUtility.ToJson(result)}");
        Check(Abs(result.shoulder-goal)<.012f&&Abs(result.MinY)<.012f&&Max(result.minLeft,result.minRight)<.032f,
            "Boot contact or shoulder alignment needs manual review");
    }

    static void CheckMounted(MountedBodyRig template, Measure data, int nation,bool light=false)
    {
        var catalog=Asset<ExternalModelCatalog>(Catalog);
        var gear=Asset<BattleSettings>("Assets/Resources/BattleSettings.asset");
        var horse=Object.Instantiate(catalog.warhorsePrefab.GetComponent<MountedWarhorseRig>());
        var rider=Object.Instantiate(template);
        try
        {
            var team=gear.Team(nation);
            horse.Bind(team,1,light?0:1); rider.Bind(team);
            float scale=gear.RiderStature*catalog.cavalryScale;
            Check(gear.marshalLance&&gear.marshalLanceMaterial&&scale>0,"Missing lance or invalid rider scale");
            data.nominalScale=scale;
            data.effectiveShoulder=scale*data.shoulder;
            for(int i=0;i<120;i++)
            {
                float t=i/30f,run=Clamp01(i/45f),rear=Clamp01(1-Abs(i-88)/12f),thrust=Sin(t*4);
                horse.Pose(new Vector3(0,0,3.2f*t),i*.43f,0,scale,t,1f/30,3.2f,run,rear,0,gear.horseHeave);
                var frame=horse.SeatedPose(run,rear,thrust);
                rider.Stirrups(frame,horse.LeftAnkle,horse.RightAnkle);
                var pose=new MountedLancePose(0,run,thrust,horse.Breath,Vector4.zero);
                var grip=rider.Pose(frame,in pose,horse.Beat*run,0);
                var weapon=frame*rider.MountedWeapon(grip);
                Check(float.IsFinite(weapon.MultiplyPoint3x4(Vector3.forward*MountedLancePose.BladeTip).sqrMagnitude)
                    &&float.IsFinite(horse.LeftBit.sqrMagnitude)&&float.IsFinite(horse.RightBit.sqrMagnitude)
                    &&float.IsFinite(rider.ReinWorld.sqrMagnitude),"Invalid weapon or reins");
                if(i==0)
                {
                    var local=horse.barrel.worldToLocalMatrix;
                    data.seatedShoulder=local.MultiplyPoint3x4(.5f*(rider.left.shoulder.position+rider.right.shoulder.position)).y;
                    data.seatedHeadBase=local.MultiplyPoint3x4(rider.head.position).y;
                    MeasureSaddle(horse,rider,data);
                }
                for(int s=-1;s<=1;s+=2)
                {
                    var trace=new MountedBodyRig.ReinCurve(horse,rider,s,0,scale);
                    data.bridleEndError=Max(data.bridleEndError,Vector3.Distance(trace.At(0),s<0?horse.LeftBit:horse.RightBit),
                        Vector3.Distance(trace.At(1),rider.ReinWorld+rider.transform.right*s*.027f*scale));
                    float span=0;
                    for(int j=1;j<=10;j++)span+=Vector3.Distance(trace.At((j-1)*.1f),trace.At(j*.1f));
                    Check(float.IsFinite(span)&&span>.18f*scale&&span<2.2f*scale,"Invalid bridle span");
                    data.minReinSpan=Min(data.minReinSpan,span/scale);
                    data.maxReinSpan=Max(data.maxReinSpan,span/scale);
                }
                data.ankleError=Max(data.ankleError,Vector3.Distance(rider.left.ankle.position,horse.LeftAnkle),
                    Vector3.Distance(rider.right.ankle.position,horse.RightAnkle));
                data.mountedGripError=Max(data.mountedGripError,Vector3.Distance(weapon.MultiplyPoint3x4(Vector3.zero),rider.PalmWorld));
                data.maxReachCorrection=Max(data.maxReachCorrection,rider.ReachCorrection);
            }
            Check(data.bridleEndError<.001f&&data.ankleError<.18f*scale&&data.mountedGripError<.001f&&data.maxReachCorrection<.22f,
                $"Stirrups={data.ankleError:F4} grip={data.mountedGripError:G4} reach={data.maxReachCorrection:F4}");
        }
        finally {Object.DestroyImmediate(horse.gameObject); Object.DestroyImmediate(rider.gameObject);}
    }

    static void CheckCountry(int index, MountedBodyRig body)
    {
        var name=Countries[index];
        Check(body,"No body for "+name);
        if(index!=3)Check(body.outfitId=="Marshal_"+name+"_v01","Unexpected named general: "+name);
        var d=Standing(body);
        d.country=name;
        d.meshSHA256=Digest(CountryArt(index)+"Marshal.fbx");
        d.baseColorSHA256=Digest(CountryArt(index)+"Albedo.png");
        Check(d.triangles>0&&d.triangles<=22000&&Abs(d.shoulder-1.4f)<.012f&&Abs(d.MinY)<.012f,
              name+" stance review "+JsonUtility.ToJson(d));
        Test(body,.87f);
        var probe=Object.Instantiate(body);
        try { probe.Bind(Color.white); probe.VerifyFootMotion(); probe.VerifyArtReach(); }
        finally {Object.DestroyImmediate(probe.gameObject);}
        CheckMounted(body,d,index);
        Directory.CreateDirectory(ReportPath);
        File.WriteAllText(ReportPath+name+".json",JsonUtility.ToJson(d,true)+"\n");
        Debug.Log("[MarshalNations] PASS "+JsonUtility.ToJson(d));
    }

    static void ImportCountry(int index)
    {
        Check(index>=0&&index<3,"Do not overwrite the original Zhao body");
        string folder=CountrySource(index),art=CountryArt(index);
        Check(File.Exists(folder+"provenance.json"),"Run the offline Blender pipeline first");
        var manifest=File.ReadAllText(folder+"provenance.json");
        foreach(var file in new[]{"Marshal_Source.glb","Marshal_PBR.glb","Marshal.fbx","Albedo.png","Normal.png","MetallicGloss.png"})
        {
            string hash=Digest(folder+file);
            Check(manifest.Contains("\""+file+"\": \""+hash+"\""),"Stale or missing source evidence: "+file);
            Check(hash!=Digest(Source+file),"Original Zhao model or texture cannot stand in for "+Countries[index]);
        }
        var cooked=new BodyFiles(folder,art).Build("MarshalSeat_"+Countries[index],(body,model)=>
        {
            body.outfitId="Marshal_"+Countries[index]+"_v01";
            FitCountry(body,model);
        });
        AssetDatabase.SaveAssets();
        CheckCountry(index,cooked.GetComponent<MountedBodyRig>());
    }

    public static void InstallQi()=>ImportCountry(0);
    public static void InstallChu()=>ImportCountry(1);
    public static void InstallYan()=>ImportCountry(2);

    public static void SmokeNation()
    {
        Verify();
        var catalog=Asset<ExternalModelCatalog>(Catalog);
        var original=InstalledRig(3);
        Check(catalog.marshalPrefab==original.gameObject,"Unexpected Zhao catalog");
        CheckCountry(3,original);
        // In-memory only. No temporary costume may be serialized into a nation slot.
        var sample=Object.Instantiate(original);
        try
        {
            FitCountry(sample,sample.pelvis.root.GetChild(0));
            Test(sample,.87f);
            var trial=Standing(sample);
            CheckMounted(sample,trial,3);
            Debug.Log("[MarshalNations] smoke only "+JsonUtility.ToJson(trial));
        }
        finally {Object.DestroyImmediate(sample.gameObject);}
    }

    // Optional end-to-end importer smoke check on the reviewed stock source.
    // A fresh GUID-scoped temporary folder is always removed. It cannot become
    // a country slot or overwrite an imported model in the project.
    public static void SmokeImport()
    {
        SmokeNation();
        string scratch=AssetDatabase.GUIDToAssetPath(AssetDatabase.CreateFolder("Assets","MarshalTrial_"+Guid.NewGuid().ToString("N")));
        Check(scratch.StartsWith("Assets/MarshalTrial_",StringComparison.Ordinal)&&AssetDatabase.IsValidFolder(scratch),
            "Could not create disposable smoke directory");
        try
        {
            var sample=new BodyFiles(Source,scratch+"/").Build("TrialOnly",FitCountry).GetComponent<MountedBodyRig>();
            Test(sample,.87f);
            var clone=Object.Instantiate(sample);
            try{clone.Bind(Color.white);clone.VerifyFootMotion();}
            finally{Object.DestroyImmediate(clone.gameObject);}
            var result=Standing(sample);
            CheckMounted(sample,result,3);
            Check(sample.GetComponentInChildren<SkinnedMeshRenderer>().sharedMaterial.GetFloat("_FactionTintStrength")==0,
                "Unexpected duplicate colour grading");
            Debug.Log("[MarshalNations] disposable importer PASS, no region references changed");
        }
        finally {Check(AssetDatabase.DeleteAsset(scratch),"Remove own disposable import: "+scratch);}
        Proof(3);
    }

    static MountedBodyRig[] VerifiedRoster()
    {
        var members=Enumerable.Range(0,4).Select(InstalledRig).ToArray();
        var catalog=Asset<ExternalModelCatalog>(Catalog);
        Check(catalog.marshalPrefab==members[3].gameObject,"Zhao catalog entry was overridden");
        Check(members.All(m=>m)&&members.Distinct().Count()==4&&members.Select(m=>m.cloakSurface).Distinct().Count()==4,
            "Every country needs a different calibrated rig and cloak surface");
        foreach(string name in new[]{"Marshal.fbx","Albedo.png","Normal.png","MetallicGloss.png"})
        {
            var hashes=Enumerable.Range(0,4).Select(i=>Digest(CountryArt(i)+name)).ToArray();
            Check(hashes.Distinct().Count()==4,"Duplicate costume, geometry or PBR: "+name);
            for(int i=0;i<4;i++)Check(hashes[i]==Digest(CountrySource(i)+name),"Source/Unity mismatch: "+name);
        }
        for(int i=0;i<4;i++)CheckCountry(i,members[i]);
        return members;
    }

    [MenuItem("Fenghuo/分国主将/校验并启用四国主将")]
    public static void PublishNations()
    {
        var members=VerifiedRoster();
        var table=ScriptableObject.CreateInstance<MarshalNations>();
        table.qi=members[0]; table.chu=members[1]; table.yan=members[2];
        Store(table,NationAsset);
        AssetDatabase.SaveAssets();
        VerifyRouting(members);
    }

    static void VerifyRouting(MountedBodyRig[] members)
    {
        var catalog=Asset<ExternalModelCatalog>(Catalog);
        var roster=Asset<MarshalNations>(NationAsset);
        for(int i=0;i<4;i++)
        {
            Check(roster.Choose(i,members[3])==members[i]&&MarshalNations.Resolve(catalog,i)==members[i],
                "Incorrect nation routing: "+Countries[i]);
        }
        Check(!MarshalNations.Resolve(catalog,-1)&&!MarshalNations.Resolve(catalog,4),"Invalid country accepted");
        Debug.Log("[MarshalNations] verified Qi / Chu / Yan / Zhao");
    }

    [MenuItem("Fenghuo/分国主将/复核骑步转换与分国引用")]
    public static void VerifyNations()=>VerifyRouting(VerifiedRoster());
}
