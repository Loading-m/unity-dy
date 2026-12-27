using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Fenghuo.Game.Core;
using Fenghuo.Game.Presentation;
using Object=UnityEngine.Object;

// Targeted install for one reviewed, fully dressed, Mixamo-spec biped.
// Never runs the army importer or replaces any horse, animation or weapon.
public static partial class MarshalBody
{
    const string Source="../AssetsSource/Models/Characters/Marshal_v01/";
    const string Art="Assets/Art/MarshalV01/";
    const string Catalog="Assets/Resources/Siege/ExternalModelCatalog.asset";
    const string Seat=Art+"MarshalSeat.prefab";

    static void Check(bool ok,string message)
    {
        if(!ok)throw new InvalidOperationException("[MarshalBody] "+message);
    }
    static T Asset<T>(string path) where T:Object
    {
        var value=AssetDatabase.LoadAssetAtPath<T>(path);
        Check(value,"Missing "+path);
        return value;
    }
    static T Store<T>(T item,string path) where T:Object
    {
        var existing=AssetDatabase.LoadAssetAtPath<T>(path);
        if(!existing){AssetDatabase.CreateAsset(item,path);return item;}
        EditorUtility.CopySerialized(item,existing);
        Object.DestroyImmediate(item);
        EditorUtility.SetDirty(existing);
        return existing;
    }
    // Each import owns its paths. Do not change static globals or the user's
    // external model catalog while calibrating individual national outfits.
    sealed class BodyFiles
    {
        readonly string Source, Art;
        public BodyFiles(string source, string art){ Source=source; Art=art; }
        void Copy(string file)
        {
            File.Copy(Source+file,Art+file,true);
            AssetDatabase.ImportAsset(Art+file,ImportAssetOptions.ForceSynchronousImport|ImportAssetOptions.ForceUpdate);
        }
        Texture2D Texture(string file,bool color=false,bool normal=false,bool read=false)
        {
            Copy(file);
            var ti=(TextureImporter)AssetImporter.GetAtPath(Art+file);
            ti.textureType=normal?TextureImporterType.NormalMap:TextureImporterType.Default;
            ti.sRGBTexture=color;
            ti.isReadable=read;
            ti.alphaSource=TextureImporterAlphaSource.FromInput;
            ti.alphaIsTransparency=false;
            ti.mipmapEnabled=true;
            ti.maxTextureSize=color?4096:2048;
            ti.textureCompression=read?TextureImporterCompression.Uncompressed:TextureImporterCompression.CompressedHQ;
            ti.anisoLevel=4;
            ti.SaveAndReimport();
            return Asset<Texture2D>(Art+file);
        }
        Texture2D Pack()
        {
            if(File.Exists(Source+"MetallicGloss.png"))return Texture("MetallicGloss.png");
            bool metal=File.Exists(Source+"Metallic.png"), rough=File.Exists(Source+"Roughness.png");
            if(!metal&&!rough)return null;
            var m=metal?Texture("Metallic.png",read:true):null;
            var r=rough?Texture("Roughness.png",read:true):null;
            var source=m?m:r;
            int w=source.width,h=source.height;
            var tex=new Texture2D(w,h,TextureFormat.RGBA32,true,true){name="MarshalMetalGloss"};
            var packed=new Color32[w*h];
            for(int i=0;i<packed.Length;i++){
                float u=(i%w+.5f)/w,v=(i/w+.5f)/h;
                packed[i]=new Color(m?m.GetPixelBilinear(u,v).r:.23f,0,0,r?1-r.GetPixelBilinear(u,v).r:.43f);
            }
            tex.SetPixels32(packed);
            tex.Apply();
            EditorUtility.CompressTexture(tex,TextureFormat.DXT5,TextureCompressionQuality.Best);
            return Store(tex,Art+"MarshalMetalGloss.asset");
        }
        Material BodyMaterial(bool preserveArt)
        {
            var shader=Shader.Find("Fenghuo/FactionPBR");
            Check(shader,"Missing FactionPBR shader");
            var mat=new Material(shader){name="MarshalArmour"};
            mat.SetTexture("_MainTex",Texture("Albedo.png",true));
            if(File.Exists(Source+"Normal.png")){
                mat.SetTexture("_BumpMap",Texture("Normal.png",normal:true));
                mat.SetFloat("_BumpScale",.8f);
            }
            var gloss=Pack();
            mat.SetFloat("_FactionTintStrength",preserveArt?0:.64f);
            mat.SetFloat("_SilkRegion",preserveArt?0f:4f);
            mat.SetFloat("_Metallic",gloss?.49f:.19f);
            mat.SetFloat("_Glossiness",gloss?.64f:.39f);
            mat.SetFloat("_HasMetallicMap",gloss?1:0);
            if(gloss)mat.SetTexture("_MetallicGlossMap",gloss);
            return Store(mat,Art+"MarshalArmour.mat");
        }

        public GameObject Build(string name,Action<MountedBodyRig,Transform> adapt=null)
        {
            Directory.CreateDirectory(Art);
            Copy("Marshal.fbx");
            var mi=(ModelImporter)AssetImporter.GetAtPath(Art+"Marshal.fbx");
            mi.importAnimation=false; mi.optimizeGameObjects=false;
            mi.animationType=ModelImporterAnimationType.Generic;
            mi.isReadable=true;mi.importBlendShapes=false;
            mi.materialImportMode=ModelImporterMaterialImportMode.None;
            mi.importTangents=ModelImporterTangents.CalculateMikk;
            mi.importNormals=ModelImporterNormals.Import;
            mi.meshCompression=ModelImporterMeshCompression.Off;
            mi.SaveAndReimport();
            var mat=BodyMaterial(adapt!=null);
            var root=new GameObject(name);
            try{
                var body=PrepareBody(root,Art+"Marshal.fbx",mat,adapt);
                var back=Back(body);
                body.cloakSurface=Store(back,Art+"MarshalSeatedBack.asset");
                Test(body);
                var prefab=PrefabUtility.SaveAsPrefabAsset(root,Art+"MarshalSeat.prefab");
                Check(prefab,"Failed to save rider prefab");
                return prefab;
            }finally{Object.DestroyImmediate(root);}
        }
    }

    static MountedBodyRig PrepareBody(GameObject root,string path,Material mat,Action<MountedBodyRig,Transform> adapt)
    {
        var model=Object.Instantiate(Asset<GameObject>(path),root.transform,false);
        model.name=Path.GetFileNameWithoutExtension(path);
        foreach(var animator in model.GetComponentsInChildren<Animator>(true))Object.DestroyImmediate(animator);
        var skins=model.GetComponentsInChildren<SkinnedMeshRenderer>(true);
        Check(skins.Length>0,"Missing skinned mesh");
        foreach(var skin in skins){
            var mesh=skin.sharedMesh;
            Check(mesh&&mesh.boneWeights.Length==mesh.vertexCount&&mesh.uv.Length==mesh.vertexCount&&
                mesh.normals.Length==mesh.vertexCount&&mesh.tangents.Length==mesh.vertexCount&&skin.bones.Length>0,
                "Skin, UV, normal or tangent data missing on "+skin.name);
            skin.sharedMaterials=Enumerable.Repeat(mat,mesh.subMeshCount).ToArray();
            skin.updateWhenOffscreen=true;
        }
        var body=root.AddComponent<MountedBodyRig>();
        Calibrate(body,model.transform,skins);
        adapt?.Invoke(body,model.transform);
        return body;
    }

    static string Key(string name)
    {
        var s=new string(name.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());
        if(s.StartsWith("mixamorig"))s=s.Substring("mixamorig".Length).TrimStart('0','1','2','3');
        return s;
    }
    static float Length(Transform a,Transform b)=>Vector3.Distance(a.position,b.position);
    static Vector3 HandCentre(Transform wrist,Transform elbow,Transform socket,SkinnedMeshRenderer[] skins)
    {
        var offset=socket?socket.position-wrist.position:Vector3.zero;
        bool Valid(Vector3 d)=>d.magnitude>.034f&&d.magnitude<.172f;
        var fingers=wrist.GetComponentsInChildren<Transform>();
        Transform Joint(string digit)=>fingers.FirstOrDefault(t=>Key(t.name).EndsWith("hand"+digit,StringComparison.Ordinal));
        var index=Joint("index1");var pinky=Joint("pinky1");var tip=Joint("middle4");var curl=Joint("middle3");
        if(index&&pinky&&tip&&curl){
            // Auto-sockets built from wrist-only weights can sit on the bracer.
            // Reject them when they miss a closed fist's proximal knuckles.
            var basePoint=(index.position+pinky.position)*.5f;
            var centre=(basePoint*.5f+tip.position*.32f+curl.position*.18f)-wrist.position;
            if(Valid(centre)&&Length(tip,curl)<.065f&&(basePoint-tip.position).magnitude<.104f&&
                (centre-offset).magnitude>.045f){
                Debug.Log($"[MarshalBody] {wrist.name} aligning grip to curled fingers {offset.magnitude:F3} -> {centre.magnitude:F3} m");
                if(socket&&socket.IsChildOf(wrist))socket.position=wrist.position+centre;
                return centre;
            }
        }
        if(Valid(offset))return offset;
        // In an A-pose the fist is clear of the torso. Prefer the closed
        // glove's weighted centre to an arbitrary bone tip or finger.
        var sum=Vector3.zero;
        float count=0;
        foreach(var skin in skins){
            var map=skin.bones.Select(b=>b&&(b==wrist||b.IsChildOf(wrist))).ToArray();
            var mesh=skin.sharedMesh;
            var points=mesh.vertices;
            var weights=mesh.boneWeights;
            var bind=skin.bones.Select((b,i)=>b?b.localToWorldMatrix*mesh.bindposes[i]:Matrix4x4.identity).ToArray();
            for(int i=0;i<weights.Length;i++){
                var w=weights[i];
                int bone=w.boneIndex0;
                if(!map[bone]||w.weight0<.33f)continue;
                var d=bind[bone].MultiplyPoint3x4(points[i])-wrist.position;
                if(d.magnitude>.18f||Vector3.Dot(d,wrist.position-elbow.position)<0)continue;
                sum+=d*w.weight0; count+=w.weight0;
            }
        }
        if(count>0&&Valid(sum/count))return sum/count;
        Debug.LogWarning("[MarshalBody] Missing hand socket and glove centre on "+wrist.name+", using forearm axis");
        return (wrist.position-elbow.position).normalized*.084f;
    }

    static void Calibrate(MountedBodyRig rig,Transform model,SkinnedMeshRenderer[] skins)
    {
        var nodes=model.GetComponentsInChildren<Transform>(true);
        Transform Find(string name)=>nodes.FirstOrDefault(t=>Key(t.name)==Key(name));
        Transform Bone(string name){
            var part=Find(name); Check(part,"Missing Mixamo bone "+name);return part;
        }
        void Side(MountedBodyRig.Side s,string side){
            s.shoulder=Bone(side+"Arm");s.elbow=Bone(side+"ForeArm");s.wrist=Bone(side+"Hand");
            s.hip=Bone(side+"UpLeg");s.knee=Bone(side+"Leg");s.ankle=Bone(side+"Foot");
            Check(s.elbow.IsChildOf(s.shoulder)&&s.wrist.IsChildOf(s.elbow)&&
                s.knee.IsChildOf(s.hip)&&s.ankle.IsChildOf(s.knee),"Broken "+side+" bone chain");
        }
        rig.pelvis=Bone("Hips");rig.spine=Bone("Spine");rig.head=Bone("Head");
        rig.chest=Find("Spine2")??Find("Spine1")??rig.spine;
        rig.weaponClavicle=Find("RightShoulder");
        Side(rig.left,"Left");Side(rig.right,"Right");
        var l=rig.left;var r=rig.right;
        var axis=(r.shoulder.position-l.shoulder.position).normalized;
        var up=Vector3.ProjectOnPlane((l.shoulder.position+r.shoulder.position)*.5f-rig.pelvis.position,axis).normalized;
        float span=.5f*(Length(l.hip,l.knee)+Length(l.knee,l.ankle)+Length(r.hip,r.knee)+Length(r.knee,r.ankle));
        var forward=Vector3.Cross(axis,up);
        Check(span>.00001f && forward.sqrMagnitude>.9f,"Invalid skeleton dimensions");
        model.rotation=Quaternion.Inverse(Quaternion.LookRotation(forward,up))*model.rotation;
        model.localScale*=.89f/span;
        model.position-=rig.pelvis.position;
        var toe=Find("RightToeBase");
        if(toe)Check((toe.position-r.ankle.position).z>0,"Mirrored FBX axes or left/right bone names. Check Blender export.");
        l.palm=HandCentre(l.wrist,l.elbow,Find("socket_hand_L"),skins);
        r.palm=HandCentre(r.wrist,r.elbow,Find("socket_hand_R"),skins);
        rig.collarLift=Mathf.Clamp(.5f*(l.shoulder.position.y+r.shoulder.position.y)-.475f,-.1f,.1f);
        Debug.Log($"[MarshalBody] leg={span:F4}m scale={model.localScale} rightGrip={r.palm:F4} leftGrip={l.palm:F4} shoulder={r.shoulder.position:F4}");
    }

    // Store only the seated torso in solver coordinates. No lance, horse,
    // hands or displaced legs are allowed to inflate the cloak's backstop.
    static Mesh Back(MountedBodyRig body)
    {
        var sample=Object.Instantiate(body);
        try{
            sample.Bind(Color.white);
            var neutral=new MountedLancePose(0,0,0,0,Vector4.zero);
            sample.Pose(Matrix4x4.identity,in neutral,0,0);
            var verts=new List<Vector3>();var tris=new List<int>();
            foreach(var skin in sample.GetComponentsInChildren<SkinnedMeshRenderer>()){
                // Skin explicitly in this pose. BakeMesh in batch mode can return
                // the original bind vertices until the next renderer update.
                var mesh=skin.sharedMesh;
                var frame=sample.Torso.inverse;
                var binds=mesh.bindposes;
                var matrices=skin.bones.Select((bone,j)=>frame*bone.localToWorldMatrix*binds[j]).ToArray();
                var weights=mesh.boneWeights;
                var v=mesh.vertices;
                for(int i=0;i<v.Length;i++){
                    var w=weights[i];
                    var p=v[i];
                    v[i]=matrices[w.boneIndex0].MultiplyPoint3x4(p)*w.weight0+
                         matrices[w.boneIndex1].MultiplyPoint3x4(p)*w.weight1+
                         matrices[w.boneIndex2].MultiplyPoint3x4(p)*w.weight2+
                         matrices[w.boneIndex3].MultiplyPoint3x4(p)*w.weight3;
                }
                var ids=mesh.triangles;
                for(int i=0;i<ids.Length;i+=3){
                    var a=v[ids[i]];var b=v[ids[i+1]];var c=v[ids[i+2]];
                    var p=(a+b+c)/3;
                    if(p.y<-.12f||p.y>.57f||p.z>.035f||Mathf.Abs(p.x)>(p.y>.32f?.36f:.245f))continue;
                    int j=verts.Count;
                    verts.Add(a);verts.Add(b);verts.Add(c);
                    tris.Add(j);tris.Add(j+1);tris.Add(j+2);
                }
            }
            Check(verts.Count>300,"Torso sampling failed. Check bind matrices.");
            var proxy=new Mesh{name="MarshalSeatedBack",indexFormat=UnityEngine.Rendering.IndexFormat.UInt32};
            proxy.SetVertices(verts);proxy.SetTriangles(tris,0);
            return proxy;
        }finally{Object.DestroyImmediate(sample.gameObject);}
    }

    [MenuItem("Fenghuo/安装紫金骑将（沿用战马与紫霄枪）")]
    public static void Install()
    {
        Check(File.Exists(Source+"Marshal.fbx")&&File.Exists(Source+"Albedo.png"),"Require Marshal.fbx and Albedo.png in "+Source);
        var catalog=Asset<ExternalModelCatalog>(Catalog);
        Check(!catalog.marshalPrefab||AssetDatabase.GetAssetPath(catalog.marshalPrefab)==Seat,
            "Existing custom marshal in catalog. Preserve that prefab before installing.");
        catalog.marshalPrefab=new BodyFiles(Source,Art).Build("MarshalSeat");
        EditorUtility.SetDirty(catalog);
        AssetDatabase.SaveAssets();
        Verify();
    }

    static void Test(MountedBodyRig template,float size=1.32f,bool light=false)
    {
        var rig=Object.Instantiate(template);
        try{
            rig.Bind(Color.red);
            var skins=rig.GetComponentsInChildren<SkinnedMeshRenderer>();
            Check(skins.Length>0&&skins.All(s=>s.sharedMaterial&&s.sharedMaterial.mainTexture),"Missing skinned PBR material");
            var proxy=rig.cloakSurface;
            int torsoCells=0;
            if(light)Check(!proxy,"Light cavalry must not carry a marshal cloak");
            else{
                Check(proxy&&proxy.isReadable,"Missing cloak proxy");
                var cloth=new MarshalClothSolver(10,14,.94f,1.34f,new Vector3(0,.51f,-.165f),proxy.vertices,proxy.triangles);
                torsoCells=cloth.SampledCells;
                Check(torsoCells>=24,"Torso mesh does not cover the collar");
            }
            float error=0,reach=0;
            for(int i=0;i<=60;i++){
                float phase=i*Mathf.PI/30;
                float drop=Mathf.Clamp01((i-50)*.1f);
                var saddle=Matrix4x4.TRS(new Vector3(4,1.76f,13),Quaternion.Euler(8,6*i,3),Vector3.one*size);
                var pose=new MountedLancePose(0,.74f,Mathf.Sin(phase)*.65f+.35f,.3f,
                    new Vector4(61*Mathf.Sin(phase),14*Mathf.Cos(phase),20*Mathf.Sin(phase),.06f*Mathf.Cos(phase)));
                var grip=rig.Pose(saddle,in pose,Mathf.Sin(phase),drop);
                var tip=saddle.MultiplyPoint3x4(rig.MountedWeapon(grip).MultiplyPoint3x4(Vector3.forward*MountedLancePose.BladeTip));
                Check(float.IsFinite(tip.sqrMagnitude)&&float.IsFinite(rig.Torso.determinant),"Non-finite pose");
                error=Mathf.Max(error,rig.GripError);
                if(drop==0)reach=Mathf.Max(reach,rig.ReachCorrection);
                var neck=rig.transform.InverseTransformPoint(rig.head.position);
                var lf=rig.transform.InverseTransformPoint(rig.left.ankle.position);
                var rf=rig.transform.InverseTransformPoint(rig.right.ankle.position);
                Check(neck.y>.32f&&lf.x<-.18f&&rf.x>.18f&&lf.y<-.4f&&rf.y<-.4f,"Failed seated leg/head alignment");
            }
            Check(error<.001f&&reach<.22f,$"Broken grip {error:F4}m or reach correction {reach:F4}m");
            Debug.Log($"[MarshalBody] PASS poses=61 triangles={skins.Sum(s=>s.sharedMesh.triangles.Length/3)} torsoCells={torsoCells} maxPalmError={error:G4}m maxReachCorrection={reach:F4}m");
        }finally{Object.DestroyImmediate(rig.gameObject);}
    }

    public static void Verify()
    {
        var catalog=Asset<ExternalModelCatalog>(Catalog);
        Check(catalog.marshalPrefab&&catalog.marshalPrefab.GetComponent<MountedBodyRig>(),"Missing assigned rider");
        Test(catalog.marshalPrefab.GetComponent<MountedBodyRig>());
    }
}
