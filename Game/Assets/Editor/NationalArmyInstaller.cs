using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Security.Cryptography;
using UnityEngine;
using UnityEditor;
using Fenghuo.Game.Core;
using Fenghuo.Game.Battle;
using Object=UnityEngine.Object;
using N=Fenghuo.Game.Core.NationalInfantry;

// Offline rig fitting. No generation, camera, database, bootstrap or service dependency.
// Build profiles first, publish only a complete audited set. Each role has one authority
// for mesh, equipment, locomotion, hit traces, banner rig and settled gear.
public static class NationalArmyInstaller
{
    const string Profiles="Assets/Resources/"+N.Resource;
    const string Art="Assets/Art/NationalArmy/";
    const string Characters="../AssetsSource/Models/Characters/";
    static readonly string[] Surfaces={"Normal.png","Metallic.png"};
    static string DirectoryFor(int n,int r)=>Art+N.Key(n,r)+"/";
    static string Source(int n,int r)=>Characters+N.Batch(n,r)+"/";
    static string PathFor(int n,int r)=>Profiles+N.Key(n,r)+".asset";
    static string Model(int n,int r)=>DirectoryFor(n,r)+N.Profession(r)+".fbx";
    static void Need(bool pass,string why){if(!pass)throw new InvalidDataException("[NationalArmy] "+why);}
    static string Digest(string file){
        using var src=File.OpenRead(file);
        using var hash=SHA256.Create();
        return BitConverter.ToString(hash.ComputeHash(src)).Replace("-","").ToLowerInvariant();
    }
    // FBX timestamps, names and material edits must not count as a new body.
    // Compare sorted object-space points after removing translation and units.
    internal static string Shape(int n,int r){
        var fb=AssetDatabase.LoadAssetAtPath<GameObject>(Model(n,r));
        Need(fb,"Missing original body "+N.Batch(n,r));
        var mesh=fb.GetComponentsInChildren<SkinnedMeshRenderer>(true).Single().sharedMesh;
        var bounds=mesh.bounds;
        Need(bounds.size.magnitude>.00001f,"Invalid body dimensions "+N.Batch(n,r));
        int Pack(float x)=>Mathf.Clamp(Mathf.RoundToInt(x*65535)+32768,0,65535);
        var points=mesh.vertices;
        var keys=new long[points.Length];
        for(int i=0;i<keys.Length;i++){
            var v=(points[i]-bounds.center)/bounds.size.magnitude;
            keys[i]=((long)Pack(v.x)<<32)|((long)Pack(v.y)<<16)|(uint)Pack(v.z);
        }
        Array.Sort(keys);
        var bytes=new byte[keys.Length*sizeof(long)];
        Buffer.BlockCopy(keys,0,bytes,0,bytes.Length);
        using var hash=SHA256.Create();
        return BitConverter.ToString(hash.ComputeHash(bytes));
    }
    static string SourceStamp(int n,int r){
        var src=Source(n,r);
        string stamp="arms-v6-"+Digest(src+N.Profession(r)+".fbx")+Digest(src+"Albedo.png");
        foreach(var name in Surfaces)stamp+=File.Exists(src+name)?Digest(src+name):"-";
        return stamp;
    }
    static void Folder(string dir){
        var folder=dir.TrimEnd('/');
        if(AssetDatabase.IsValidFolder(folder))return;
        string parent=Path.GetDirectoryName(folder);
        Folder(parent);
        if(string.IsNullOrEmpty(AssetDatabase.CreateFolder(parent,Path.GetFileName(folder))))
            throw new IOException("Unable to create "+folder);
    }
    static void Put(string src,string target){
        if(!File.Exists(target)||Digest(src)!=Digest(target))File.Copy(src,target,true);
        AssetDatabase.ImportAsset(target,ImportAssetOptions.ForceSynchronousImport);
    }
    static GameObject Import(int n,int r){
        string src=Source(n,r),dest=DirectoryFor(n,r),fbx=Model(n,r);
        Folder(dest);
        Put(src+N.Profession(r)+".fbx",fbx);
        Put(src+"Albedo.png",dest+"Albedo.png");
        foreach(string map in Surfaces){
            if(File.Exists(src+map))Put(src+map,dest+map);
            else if(File.Exists(dest+map))AssetDatabase.DeleteAsset(dest+map);
        }
        var importer=(ModelImporter)AssetImporter.GetAtPath(fbx);
        importer.animationType=ModelImporterAnimationType.Generic;importer.importAnimation=false;
        importer.isReadable=true;importer.optimizeGameObjects=false;
        importer.meshCompression=ModelImporterMeshCompression.Off;importer.materialImportMode=ModelImporterMaterialImportMode.None;
        importer.importLights=importer.importCameras=false;
        importer.SaveAndReimport();
        var fb=AssetDatabase.LoadAssetAtPath<GameObject>(fbx);
        Need(fb,fbx+" failed to import");
        var skin=fb.GetComponentsInChildren<SkinnedMeshRenderer>(true).Single();
        Mesh mesh=skin.sharedMesh;
        Need(mesh&&mesh.isReadable&&mesh.subMeshCount==1&&mesh.vertexCount>1000&&
             mesh.vertexCount==mesh.uv.Length&&mesh.vertexCount==mesh.normals.Length&&
             mesh.vertexCount==mesh.boneWeights.Length&&skin.bones.Length>=22&&
             mesh.bindposes.Length==skin.bones.Length&&skin.bones.All(b=>b),fbx+" requires one complete skinned body");
        Need(fb.GetComponentsInChildren<MeshRenderer>(true).Length==0,fbx+" contains a loose object");
        return fb;
    }
    // Optional maps use the existing project convention: tangent normal (+Y),
    // metallic R and smoothness A. Never infer a mask from red, green or skin hue.
    internal static void ConfigureSurface(Material m,string dir){
        foreach(var name in Surfaces){
            if(!File.Exists(dir+name))continue;
            bool normal=name=="Normal.png";
            var tex=(TextureImporter)AssetImporter.GetAtPath(dir+name);
            tex.textureType=normal?TextureImporterType.NormalMap:TextureImporterType.Default;
            tex.sRGBTexture=false;tex.alphaIsTransparency=false;tex.maxTextureSize=2048;
            tex.mipmapEnabled=true;tex.wrapMode=TextureWrapMode.Clamp;
            tex.textureCompression=TextureImporterCompression.CompressedHQ;
            tex.SaveAndReimport();
            m.SetTexture(normal?"_BumpMap":"_MetallicGlossMap",AssetDatabase.LoadAssetAtPath<Texture2D>(dir+name));
            if(!normal){m.SetFloat("_HasMetallicMap",1);m.SetFloat("_Metallic",.5f);m.SetFloat("_Glossiness",.667f);}
        }
    }
    static void One(int n,int r,bool force){
        var folder=DirectoryFor(n,r);
        var old=AssetDatabase.LoadAssetAtPath<N>(PathFor(n,r));
        string revision=SourceStamp(n,r);
        if(!force&&old&&old.revision==revision){
            Check(old,n,r);
            Debug.Log($"[NationalArmy] {old.batch} unchanged");return;
        }
        GameObject fb=Import(n,r);
        CombatMotionChecks.CheckFoot(r,fb,N.Batch(n,r));
        var kit=Resources.Load<ArcherEquipment>("Siege/ArcherEquipment");
        Need(kit&&kit.Ready,"Missing independent archer set");
        var body=Object.Instantiate(fb);
        var profile=ScriptableObject.CreateInstance<N>();
        try{
            profile.nation=n;profile.role=r;profile.batch=N.Batch(n,r);
            profile.bodyHash=Digest(Model(n,r));profile.albedoHash=Digest(folder+"Albedo.png");
            profile.revision=revision;
            profile.unit=FieldArmyInstaller.Bake(r,body,folder,kit,null,profile);
            profile.normalColumns=profile.unit.normTex.width;
            profile.rests=RestPoseBaker.BakeEntry(profile.unit,folder,N.Key(n,r)+"_Rest");
            if(r<2)profile.standard=FlagRiteBaker.BuildActor(fb,r,profile.batch,folder);
            Check(profile,n,r);
            if(old){EditorUtility.CopySerialized(profile,old);EditorUtility.SetDirty(old);}
            else{AssetDatabase.CreateAsset(profile,PathFor(n,r));profile=null;}
            AssetDatabase.SaveAssets();
        }finally{
            Object.DestroyImmediate(body);
            if(profile)Object.DestroyImmediate(profile);
        }
    }
    static void Check(N profile,int n,int r){
        string title=N.Batch(n,r);
        Need(profile,"Missing "+title);
        profile.Require(n,r);
        var unit=profile.unit;
        FieldArmyInstaller.VerifyEntry(unit,r);
        var body=unit.MaterialFor(0);
        var mesh=unit.bakedBaseMesh;
        var main=body.mainTexture;
        Need(AssetDatabase.GetAssetPath(mesh)==DirectoryFor(n,r)+"Combined.asset"&&
             AssetDatabase.GetAssetPath(main)==DirectoryFor(n,r)+"Albedo.png"&&
             body.GetFloat("_SilkRegion")==0&&main&&main.width>=2048&&main.height>=2048,
             title+" incorrect mesh or shirt");
        Need(unit.normTex.format==TextureFormat.RG16&&unit.posTex.format==TextureFormat.RGBAHalf&&
             !unit.normTex.isReadable&&!unit.posTex.isReadable&&unit.normTex.filterMode==FilterMode.Point&&
             unit.posTex.filterMode==FilterMode.Point&&unit.posTex.mipmapCount==1&&unit.normTex.mipmapCount==1,
             title+" incorrect VAT texture settings");
        Need(unit.MaterialFor(1).mainTexture&&unit.MaterialFor(1).GetTexture("_MetallicGlossMap")&&
             unit.MaterialFor(1).GetFloat("_HasMetallicMap")==1,title+" missing independent equipment maps");
        Need(profile.bodyHash==Digest(Model(n,r))&&profile.albedoHash==Digest(DirectoryFor(n,r)+"Albedo.png"),
             title+" FBX or albedo changed; rebuild this role");
        if(r<2)Need(AssetDatabase.GetAssetPath(profile.standard.model)==Model(n,r),title+" wrong banner actor");
        foreach(var meshLOD in profile.rests)
            Need(meshLOD.vertexCount>120&&meshLOD.bounds.size.y<1.25f&&meshLOD.GetIndexCount(1)>0,title+" invalid equipment LOD");
        var frame=body.GetVector("_VatParams");
        double memory=profile.PayloadBytes/1048576.0;
        Debug.Log($"[NationalArmy] PASS {title} role={r} nation={n} verts={mesh.vertexCount} frames={frame.w} VAT={memory:F2}MiB original=true");
    }
    static bool Available(int n,int r)=>File.Exists(Source(n,r)+N.Profession(r)+".fbx")&&File.Exists(Source(n,r)+"Albedo.png");
    static void CheckSources(){
        for(int n=0;n<4;n++)for(int r=0;r<3;r++)
            Need(Available(n,r),"Required "+N.Batch(n,r)+" missing FBX/albedo; current roster untouched");
    }
    static void Install(bool force){
        ArmyNormals.Verify();
        if(force||N.Published)CheckSources();
        int total=0;
        Folder(Profiles);
        for(int n=0;n<4;n++)for(int r=0;r<3;r++){
            if(!Available(n,r))continue;
            One(n,r,force);
            total++;
            // Release this unit's temporary full-resolution buffers before the next rig.
            EditorUtility.UnloadUnusedAssetsImmediate();
        }
        Need(total>0,"No installed body sources.");
        Debug.Log($"[NationalArmy] Prepared {total}/12, published={N.Published}. Partial batches are never used for matches.");
    }
    // Independent fitting of one approved source, even while another country
    // is awaiting a correction. No arbitrary paths or activation from the CLI.
    public static void FitBatch(){
        Need(!N.Published,"FitBatch is for an unpublished workspace.");
        var args=Environment.GetCommandLineArgs();
        int arg=Array.IndexOf(args,"-armyBatch");
        Need(arg>=0&&arg+1<args.Length,"Specify -armyBatch <batch>");
        for(int n=0;n<4;n++)for(int r=0;r<3;r++)if(N.Batch(n,r)==args[arg+1]){
            Need(Available(n,r),"Missing approved source for "+N.Batch(n,r));
            ArmyNormals.Verify();Folder(Profiles);One(n,r,false);return;
        }
        throw new InvalidDataException("Unknown infantry source batch.");
    }
    [MenuItem("Fenghuo/角色/分国军士/只烘已到件")]
    public static void BakeAvailable()=>Install(false);
    [MenuItem("Fenghuo/角色/分国军士/重烘十二款")]
    public static void RebuildAll(){Install(true);VerifyAll();}
    public static void CheckMotion(){
        for(int n=0;n<4;n++)for(int r=0;r<3;r++){
            var fbx=AssetDatabase.LoadAssetAtPath<GameObject>(Model(n,r));
            Need(fbx,"Missing fitted rig "+N.Batch(n,r));
            CombatMotionChecks.CheckFoot(r,fbx,N.Batch(n,r));
        }
    }
    [MenuItem("Fenghuo/角色/分国军士/核对十二款")]
    public static void VerifyAll(){
        var bodies=new HashSet<string>();
        var pigments=new HashSet<string>();
        var shapes=new HashSet<string>();
        var approved=new List<N>();
        var prefabs=new HashSet<GameObject>();
        long size=0;
        for(int n=0;n<4;n++)for(int r=0;r<3;r++){
            var profile=N.Load(n,r);
            Check(profile,n,r);
            Need(bodies.Add(profile.bodyHash)&&pigments.Add(profile.albedoHash),"Repeated FBX or albedo in "+profile.batch);
            Need(shapes.Add(Shape(n,r)),"Repeated body geometry in "+profile.batch);
            approved.Add(profile);
            if(r<2)Need(prefabs.Add(profile.standard.model),"Repeated flag bearer in "+profile.batch);
            size+=profile.PayloadBytes;
        }
        LegionFormationSystem.VerifyInfantryBindings(approved.ToArray());
        Debug.Log($"[NationalArmy] PASS 4 countries, 12 distinct bodies, 8 flag actors. VAT={size/1048576.0:F2}MiB.");
    }
    [MenuItem("Fenghuo/角色/分国军士/完整核对后启用")]
    public static void Publish(){
        CheckSources();
        for(int n=0;n<4;n++)for(int r=0;r<3;r++)
            Need(N.Load(n,r).revision==SourceStamp(n,r),"Source revision changed "+N.Batch(n,r));
        VerifyAll();
        CheckMotion();
        var catalog=ExternalModelCatalog.LoadDefault();
        Need(catalog,"No mounted catalog.");
        // Detach only the three single-role references after the complete twelve
        // have passed. All mounted, hero, warhorse and prop fields remain intact.
        File.WriteAllText(Profiles+"Roster.txt",N.Release+"\n");
        AssetDatabase.ImportAsset(Profiles+"Roster.txt",ImportAssetOptions.ForceSynchronousImport);
        Need(N.Published,"Missing roster activation marker");
        catalog.units=Array.Empty<ExternalModelCatalog.VatUnitEntry>();
        EditorUtility.SetDirty(catalog);AssetDatabase.SaveAssets();
        Debug.Log("[NationalArmy] Enabled the four-country roster.");
    }
}
