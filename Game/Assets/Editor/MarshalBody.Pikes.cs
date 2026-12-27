using System;
using System.IO;
using System.Linq;
using Fenghuo.Game.Presentation;
using UnityEditor;
using UnityEngine;
using Object=UnityEngine.Object;

public static partial class MarshalBody
{
    const string PikeAsset="Assets/Resources/"+MountedPikes.ResourcePath+".asset";
    const float TrooperShoulder=1.4f/1.03f;
    static string PikeModel(int index)=>"Assets/Art/NationalArmy/"+Countries[index]+"_Pike/";
    static string RiderOrigin(int index)=>index==2?"Pike_v01":"Pike_"+Countries[index]+"_v01";
    static string RiderArt(int index)=>"Assets/Art/MountedPikes/"+Countries[index]+"/";
    static MountedBodyRig RiderRig(int index)=>Asset<GameObject>(RiderArt(index)+"Rider.prefab").GetComponent<MountedBodyRig>();

    static Material PikeMaterial(int index)
    {
        string source=PikeModel(index);
        var shader=Shader.Find("Fenghuo/FactionPBR");
        Check(shader,"Missing FactionPBR");
        var material=new Material(shader){name="MountedPike_"+Countries[index]};
        material.SetTexture("_MainTex",Asset<Texture2D>(source+"Albedo.png"));
        material.SetFloat("_Metallic",.14f);
        material.SetFloat("_Glossiness",.48f);
        material.SetFloat("_UseVAT",0);
        material.SetFloat("_SilkRegion",0);
        material.SetFloat("_FactionTintStrength",0);
        if(File.Exists(source+"Normal.png"))
        {
            Check(((TextureImporter)AssetImporter.GetAtPath(source+"Normal.png")).textureType==TextureImporterType.NormalMap,
                "Expected tangent-space normal");
            material.SetTexture("_BumpMap",Asset<Texture2D>(source+"Normal.png"));
            material.SetFloat("_BumpScale",.64f);
        }
        if(File.Exists(source+"MetallicGloss.png"))
        {
            material.SetTexture("_MetallicGlossMap",Asset<Texture2D>(source+"MetallicGloss.png"));
            material.SetFloat("_HasMetallicMap",1);
            material.SetFloat("_Metallic",.36f);
            material.SetFloat("_Glossiness",.51f);
        }
        return Store(material,RiderArt(index)+"Rider.mat");
    }

    static void CheckPike(int index,MountedBodyRig body)
    {
        string source=PikeModel(index), name=Countries[index];
        var skin=body.GetComponentInChildren<SkinnedMeshRenderer>(true);
        Check(skin&&!body.cloakSurface&&body.outfitId==RiderOrigin(index)&&AssetDatabase.GetAssetPath(skin.sharedMesh)==source+"Pike.fbx",
            "Light cavalry requires its own army's skinned pike body");
        var material=skin.sharedMaterial;
        Check(material&&AssetDatabase.GetAssetPath(material)==RiderArt(index)+"Rider.mat"&&
            AssetDatabase.GetAssetPath(material.mainTexture)==source+"Albedo.png"&&
            material.GetFloat("_UseVAT")==0&&material.GetFloat("_FactionTintStrength")==0,
            "Unexpected VAT, team recolouring or source map on "+name);
        var d=Standing(body);
        d.country=name;
        d.meshSHA256=Digest(source+"Pike.fbx");
        d.baseColorSHA256=Digest(source+"Albedo.png");
        Check(d.triangles>0&&d.triangles<=22000&&Mathf.Abs(d.shoulder-TrooperShoulder)<.012f&&Mathf.Abs(d.MinY)<.012f,
            "Pike stance needs review "+JsonUtility.ToJson(d));
        Test(body,.87f,true);
        var probe=Object.Instantiate(body);
        try {probe.Bind(Color.white);probe.VerifyFootMotion();}
        finally {Object.DestroyImmediate(probe.gameObject);}
        CheckMounted(body,d,index,true);
        Directory.CreateDirectory(ReportPath);
        File.WriteAllText(ReportPath+name+"-rider.json",JsonUtility.ToJson(d,true)+"\n");
        Debug.Log("[MountedPikes] PASS "+JsonUtility.ToJson(d));
    }

    static void InstallPike(int index)
    {
        string name=Countries[index], path=PikeModel(index)+"Pike.fbx",dest=RiderArt(index);
        var imported=Asset<GameObject>(path);
        var model=(ModelImporter)AssetImporter.GetAtPath(path);
        Check(model.isReadable&&!model.optimizeGameObjects&&imported.GetComponentInChildren<SkinnedMeshRenderer>(true),
            "Expected an existing readable, full-bone national pike FBX");
        Directory.CreateDirectory(dest);
        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        var mat=PikeMaterial(index);
        var root=new GameObject("MountedPike_"+name);
        try
        {
            var body=PrepareBody(root,path,mat,(rig,child)=>{
                rig.outfitId=RiderOrigin(index);
                FitHeight(rig,child,TrooperShoulder);
            });
            Check(body&&!body.cloakSurface,"Cloak on a regular rider");
            Test(body,1.32f,true);
            var prefab=PrefabUtility.SaveAsPrefabAsset(root,dest+"Rider.prefab");
            Check(prefab,"Could not save "+dest);
            AssetDatabase.SaveAssets();
            CheckPike(index,prefab.GetComponent<MountedBodyRig>());
        }
        finally {Object.DestroyImmediate(root);}
    }
    public static void InstallRiderQi()=>InstallPike(0);
    public static void InstallRiderChu()=>InstallPike(1);
    public static void InstallRiderYan()=>InstallPike(2);
    public static void InstallRiderZhao()=>InstallPike(3);

    // Run only the imports that exist on disk. This never mounts a staged
    // table, makes a missing slot appear successful or mutates a game asset.
    public static void CheckInstalledRiders()
    {
        int leaders=0,riders=0;
        for(int i=0;i<4;i++)
        {
            bool command=File.Exists(CountryArt(i)+"MarshalSeat.prefab");
            bool mounted=File.Exists(RiderArt(i)+"Rider.prefab");
            if(command){CheckCountry(i,InstalledRig(i));leaders++;}
            if(mounted){CheckPike(i,RiderRig(i));riders++;}
            if(!command||!mounted)continue;
            var a=InstalledRig(i);
            var b=RiderRig(i);
            var coat=a.GetComponentInChildren<SkinnedMeshRenderer>(true);
            var tunic=b.GetComponentInChildren<SkinnedMeshRenderer>(true);
            float ratio=Standing(a).shoulder/Standing(b).shoulder;
            Check(a!=b&&coat.sharedMesh!=tunic.sharedMesh&&coat.sharedMaterial.mainTexture!=tunic.sharedMaterial.mainTexture&&
                a.cloakSurface&&!b.cloakSurface&&Mathf.Abs(ratio-1.03f)<.012f,
                "General/light cavalry differentiation failed: "+Countries[i]);
        }
        Check(leaders>0&&riders>0,"Expect at least one real example per role");
        Debug.Log($"[MountedPikes] staged bodies checked: marshal={leaders}/4 rider={riders}/4. Existing routes unchanged.");
    }

    static MountedBodyRig[] VerifiedPikes()
    {
        var bodies=Enumerable.Range(0,4).Select(RiderRig).ToArray();
        Check(bodies.All(b=>b)&&bodies.Distinct().Count()==4,"Missing distinct mounted pikes");
        foreach(string name in new[]{"Pike.fbx","Albedo.png"})
            Check(Enumerable.Range(0,4).Select(i=>Digest(PikeModel(i)+name)).Distinct().Count()==4,
                "Duplicate cavalry source: "+name);
        var generals=Enumerable.Range(0,4).Select(InstalledRig).ToArray();
        var skins=generals.Concat(bodies).Select(body=>body.GetComponentInChildren<SkinnedMeshRenderer>(true)).ToArray();
        Check(skins.All(s=>s&&s.sharedMesh&&s.sharedMaterial&&s.sharedMaterial.mainTexture)&&
            skins.Select(s=>s.sharedMesh).Distinct().Count()==8&&
            skins.Select(s=>s.sharedMaterial.mainTexture).Distinct().Count()==8,
            "Generals and cavalry must use eight distinct national bodies and base maps");
        for(int i=0;i<4;i++)
        {
            Check(generals[i].cloakSurface&&!bodies[i].cloakSurface&&
                Mathf.Abs(Standing(generals[i]).shoulder/Standing(bodies[i]).shoulder-1.03f)<.012f,
                "General/rider outfit or stature mismatch for "+Countries[i]);
            CheckPike(i,bodies[i]);
        }
        return bodies;
    }

    static void VerifyPikeRouting(MountedBodyRig[] bodies)
    {
        var table=Asset<MountedPikes>(PikeAsset);
        for(int i=0;i<4;i++)
            Check(table.Choose(i)==bodies[i]&&MountedPikes.Resolve(i)==bodies[i],"Wrong light cavalry for "+Countries[i]);
        Check(!MountedPikes.Resolve(-1)&&!MountedPikes.Resolve(4),"Out-of-range cavalry slot");
        Debug.Log("[MountedPikes] verified Qi / Chu / Yan / Zhao");
    }

    [MenuItem("Fenghuo/分国主将/校验并启用四国轻骑")]
    public static void PublishPikes()
    {
        var bodies=VerifiedPikes();
        var table=ScriptableObject.CreateInstance<MountedPikes>();
        table.qi=bodies[0];table.chu=bodies[1];table.yan=bodies[2];table.zhao=bodies[3];
        Store(table,PikeAsset);
        AssetDatabase.SaveAssets();
        VerifyPikeRouting(bodies);
    }
    [MenuItem("Fenghuo/分国主将/复核轻骑与护骑")]
    public static void VerifyPikes()=>VerifyPikeRouting(VerifiedPikes());
}
