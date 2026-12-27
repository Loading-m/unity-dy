using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Fenghuo.Game.Core;
using Fenghuo.Game.Presentation;
using static UnityEngine.Mathf;
using Object=UnityEngine.Object;

// Dedicated one-horse import. Leaves the commander and infantry assets alone.
public static class WarhorseBody
{
    const string Source="../AssetsSource/Models/Warhorse/Warhorse_v01/";
    const string Art="Assets/Art/WarhorseV01/";
    const string Catalog="Assets/Resources/Siege/ExternalModelCatalog.asset";
    const string Prefab=Art+"WarhorseSeat.prefab";
    static void Check(bool value,string reason){
        if(!value)throw new InvalidOperationException("[Warhorse] "+reason);
    }
    static T Asset<T>(string path) where T:Object{
        var result=AssetDatabase.LoadAssetAtPath<T>(path);
        Check(result,"Missing "+path);return result;
    }
    static void Copy(string file){
        File.Copy(Source+file,Art+file,true);
        AssetDatabase.ImportAsset(Art+file,ImportAssetOptions.ForceUpdate|ImportAssetOptions.ForceSynchronousImport);
    }
    static Texture2D Map(string file,bool color=false,bool normal=false){
        Copy(file);
        var t=(TextureImporter)AssetImporter.GetAtPath(Art+file);
        t.textureType=normal?TextureImporterType.NormalMap:TextureImporterType.Default;
        t.sRGBTexture=color;t.isReadable=false;
        t.alphaSource=TextureImporterAlphaSource.FromInput;t.alphaIsTransparency=false;
        t.mipmapEnabled=true;t.maxTextureSize=color?4096:2048;
        t.textureCompression=TextureImporterCompression.CompressedHQ;t.anisoLevel=4;
        t.SaveAndReimport();
        return Asset<Texture2D>(Art+file);
    }
    static Material Armour(){
        var shader=Shader.Find("Fenghuo/FactionPBR");
        Check(shader,"Missing FactionPBR shader");
        string path=Art+"WarhorseArmour.mat";
        var mat=AssetDatabase.LoadAssetAtPath<Material>(path);
        if(!mat){mat=new Material(shader);AssetDatabase.CreateAsset(mat,path);}
        mat.shader=shader;
        mat.SetTexture("_MainTex",Map("Albedo.png",true));
        bool normal=File.Exists(Source+"Normal.png"),gloss=File.Exists(Source+"MetallicGloss.png");
        mat.SetTexture("_BumpMap",normal?Map("Normal.png",normal:true):null);
        mat.SetTexture("_MetallicGlossMap",gloss?Map("MetallicGloss.png"):null);
        mat.SetFloat("_BumpScale",.83f);
        mat.SetFloat("_HasMetallicMap",gloss?1:0);
        mat.SetFloat("_Metallic",gloss?.5f:.155f);
        mat.SetFloat("_Glossiness",gloss?.64f:.38f);
        mat.SetFloat("_FactionTintStrength",.38f);
        EditorUtility.SetDirty(mat);
        return mat;
    }
    static void ImportModel(){
        Check(File.Exists(Source+"Warhorse.fbx")&&File.Exists(Source+"Albedo.png"),
            "Need Warhorse.fbx and Albedo.png in "+Source);
        Directory.CreateDirectory(Art);
        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        Copy("Warhorse.fbx");
        var mi=(ModelImporter)AssetImporter.GetAtPath(Art+"Warhorse.fbx");
        mi.importAnimation=false;mi.optimizeGameObjects=false;mi.animationType=ModelImporterAnimationType.Generic;
        mi.isReadable=true;mi.importBlendShapes=false;mi.importCameras=false;mi.importLights=false;
        mi.materialImportMode=ModelImporterMaterialImportMode.None;
        mi.importTangents=ModelImporterTangents.CalculateMikk;
        mi.importNormals=ModelImporterNormals.Import;
        mi.meshCompression=ModelImporterMeshCompression.Off;
        mi.SaveAndReimport();
    }

    // Derive stable bind-space surface samples independently of Animator state.
    static Vector3[] Surface(SkinnedMeshRenderer[] skins){
        var result=new List<Vector3>();
        foreach(var skin in skins){
            Mesh mesh=skin.sharedMesh;
            var weights=mesh.boneWeights;
            var binds=mesh.bindposes;
            var matrices=skin.bones.Select((bone,i)=>bone.localToWorldMatrix*binds[i]).ToArray();
            var points=mesh.vertices;
            for(int i=0;i<points.Length;i++){
                var w=weights[i];var p=points[i];
                var v=matrices[w.boneIndex0].MultiplyPoint3x4(p)*w.weight0+
                      matrices[w.boneIndex1].MultiplyPoint3x4(p)*w.weight1+
                      matrices[w.boneIndex2].MultiplyPoint3x4(p)*w.weight2+
                      matrices[w.boneIndex3].MultiplyPoint3x4(p)*w.weight3;
                result.Add(v);
            }
        }
        return result.ToArray();
    }
    static Bounds BoundsOf(Vector3[] p){
        var b=new Bounds(p[0],Vector3.zero);
        foreach(var v in p)b.Encapsulate(v);
        return b;
    }
    static string Key(Transform t)=>new string(t.name.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());

    static void Calibrate(MountedWarhorseRig rig,Transform model,SkinnedMeshRenderer[] skins){
        var nodes=model.GetComponentsInChildren<Transform>(true);
        var bones=skins.SelectMany(s=>s.bones).Where(t=>t).Distinct().ToArray();
        Transform Marker(string name)=>nodes.FirstOrDefault(t=>Key(t)==name);
        Transform Named(string name)=>bones.FirstOrDefault(t=>Key(t)==name)??
            bones.FirstOrDefault(t=>Key(t).EndsWith(name,StringComparison.Ordinal));
        var saddle=Marker("saddle");
        var lbit=Marker("bitl");var rbit=Marker("bitr");
        var lfoot=Marker("stirrupl");var rfoot=Marker("stirrupr");
        var head=Named("head2")??Named("head");var neck=Named("head0")??Named("neck");var tail=Named("bone38")??Named("tail");
        var bounds=BoundsOf(Surface(skins));
        Vector3 nose=lbit&&rbit?(lbit.position+rbit.position)*.5f:
            head?head.position:bones.OrderByDescending(t=>t.position.y).First().position;
        Vector3 facing=nose-bounds.center;
        facing=Abs(facing.x)>Abs(facing.z)?Vector3.right*Sign(facing.x):Vector3.forward*Sign(facing.z);
        model.rotation=Quaternion.Inverse(Quaternion.LookRotation(facing,Vector3.up))*model.rotation;
        float scale=saddle?1.612f/(saddle.position.y-bounds.min.y):2.31f/bounds.size.y;
        Check(scale>0&&float.IsFinite(scale),"Invalid horse scale");
        model.localScale*=scale;
        bounds=BoundsOf(Surface(skins));
        model.position-=new Vector3(bounds.center.x,bounds.min.y,bounds.center.z);
        Check(bones.Length>=15,"Need four independent limb chains");
        var tips=bones.Where(t=>t.position.y<.39f && Abs(t.position.x)>.048f &&
            !Key(t).Contains("tail")&&!Key(t).Contains("root")).ToArray();
        Check(tips.Length>=4,"No distinct hoof bones. Verify up and forward axes.");
        float centre=(tips.Min(t=>t.position.z)+tips.Max(t=>t.position.z))*.5f;
        var feet=new Transform[4];
        for(int i=0;i<4;i++){
            float side=(i%2)*2-1; bool rear=i>=2;
            feet[i]=tips.Where(t=>t.position.x*side>0&&(rear?t.position.z<centre:t.position.z>centre))
                .OrderBy(t=>t.position.y).FirstOrDefault();
            Check(feet[i],"Could not separate all four legs");
        }
        model.position-=new Vector3(feet.Average(t=>t.position.x),0,feet.Average(t=>t.position.z));
        var surface=Surface(skins);
        Vector3 Mean(Vector3[] points)=>points.Aggregate(Vector3.zero,(v,p)=>v+p)/points.Length;
        void Chain(MountedWarhorseRig.Leg leg,int index){
            var end=feet[index];
            bool rear=index>=2;
            var p=end.position;
            var path=new List<Transform>();
            for(var t=end;t&&t!=model;t=t.parent){
                if(feet.Any(f=>f!=end&&f.IsChildOf(t)))break;
                if(Abs(t.position.x)<.035f||t.position.y>1.6f)break;
                if(path.Count==0||Vector3.Distance(path[path.Count-1].position,t.position)>.045f)path.Add(t);
            }
            path.Reverse();
            Debug.Log("[Warhorse] leg"+index+" "+string.Join(" > ",path.Select(t=>$"{t.name}{t.position:F2}")));
            Check(path.Count>=3,"Short chain at "+end.name);
            int legTop=0;
            if(!rear&&path.Count>=5&&path[1].position.y>.83f)legTop=1;
            int lower=Enumerable.Range(legTop+2,path.Count-legTop-2)
                .OrderBy(i=>Abs(path[i].position.y-(rear?.52f:.16f))).First();
            int joint=Enumerable.Range(legTop+1,lower-legTop-1)
                .OrderBy(i=>Abs(path[i].position.y-(rear?.97f:.65f))).First();
            leg.top=path[legTop];leg.joint=path[joint];leg.lower=path[lower];
            leg.hoof=lower==path.Count-1?null:path[path.Count-1];
            var floor=surface.Where(v=>v.y<.085f&&Sign(v.x)==Sign(p.x)&&Abs(v.z-p.z)<.29f).ToArray();
            var sole=floor.Length>=3?Mean(floor):p;
            leg.sole=new Vector3(sole.x,0,sole.z);
        }
        Chain(rig.frontLeft,0); Chain(rig.frontRight,1); Chain(rig.hindLeft,2); Chain(rig.hindRight,3);
        rig.head=head?head:bones.OrderBy(t=>(t.position-new Vector3(0,1.97f,1.04f)).sqrMagnitude).First();
        rig.neck=neck&&rig.head.IsChildOf(neck)?neck:rig.head.parent;
        rig.tail=tail?tail:bones.Where(t=>Key(t).Contains("tail")).OrderByDescending(t=>t.position.y).FirstOrDefault();
        var back=surface.Where(v=>Abs(v.x)<.11f&&Abs(v.z+.075f)<.135f).ToArray();
        var seat=saddle?saddle.position:new Vector3(0,back.Length>0?back.Max(v=>v.y):1.602f,-.075f);
        rig.saddle=new Vector3(0,seat.y,seat.z);
        Vector3 Jaw(int side){
            var marker=side<0?lbit:rbit;
            if(marker)return marker.position;
            var mouth=surface.Where(p=>p.x*side>.05f&&p.z>rig.head.position.z&&p.y<rig.head.position.y).ToArray();
            if(mouth.Length==0)return rig.head.position+new Vector3(.124f*side,-.28f,.16f);
            var low=mouth.OrderBy(p=>p.y).Take(16).ToArray();
            var centrePoint=Mean(low);
            return centrePoint+new Vector3(.035f*side,.09f,-.035f);
        }
        Vector3 Ankle(int side){
            Transform marker=side<0?lfoot:rfoot;
            var pos=marker?marker.position+new Vector3(0,.112f,-.057f):
                rig.saddle+new Vector3(.446f*side,-.551f,.062f);
            return pos;
        }
        rig.leftBit=Jaw(-1);rig.rightBit=Jaw(1);
        rig.leftAnkle=Ankle(-1);rig.rightAnkle=Ankle(1);
        if(rig.leftBit.x>rig.rightBit.x)(rig.leftBit,rig.rightBit)=(rig.rightBit,rig.leftBit);
        if(rig.leftAnkle.x>rig.rightAnkle.x)(rig.leftAnkle,rig.rightAnkle)=(rig.rightAnkle,rig.leftAnkle);
        Debug.Log($"[Warhorse] scale={scale:F3} head={rig.head.name} neck={rig.neck.name} tail={rig.tail?.name} seat={rig.saddle:F3} bits={rig.leftBit:F3}/{rig.rightBit:F3} ankles={rig.leftAnkle:F3}/{rig.rightAnkle:F3} markers={new[]{saddle,lbit,rbit,lfoot,rfoot}.Count(t=>t)}");
    }

    [MenuItem("Fenghuo/安装四足战马与鞍具")]
    public static void Install(){
        var catalog=Asset<ExternalModelCatalog>(Catalog);
        ImportModel();
        var material=Armour();
        var root=new GameObject("WarhorseSeat");
        try{
            var rig=root.AddComponent<MountedWarhorseRig>();
            rig.barrel=new GameObject("Barrel").transform;
            rig.barrel.SetParent(root.transform,false);
            var model=Object.Instantiate(Asset<GameObject>(Art+"Warhorse.fbx"),rig.barrel,false);
            model.name="Warhorse";
            foreach(var animator in model.GetComponentsInChildren<Animator>(true))Object.DestroyImmediate(animator);
            var skins=model.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            Check(skins.Length>0,"Missing skinned horse");
            foreach(var skin in skins){
                var m=skin.sharedMesh;
                Check(m&&m.boneWeights.Length==m.vertexCount&&m.uv.Length==m.vertexCount&&
                    m.normals.Length==m.vertexCount&&m.tangents.Length==m.vertexCount&&skin.bones.Length>0,
                    "Missing UV, tangent or skin data "+skin.name);
                skin.sharedMaterials=Enumerable.Repeat(material,m.subMeshCount).ToArray();
                skin.updateWhenOffscreen=true;
            }
            Calibrate(rig,model.transform,skins);
            Test(rig,catalog);
            catalog.warhorsePrefab=PrefabUtility.SaveAsPrefabAsset(root,Prefab);
            Check(catalog.warhorsePrefab,"Could not save WarhorseSeat");
            EditorUtility.SetDirty(catalog);
            AssetDatabase.SaveAssets();
            Verify();
        }finally{Object.DestroyImmediate(root);}
    }

    static void Test(MountedWarhorseRig source,ExternalModelCatalog catalog){
        Check(catalog.marshalPrefab&&catalog.marshalPrefab.GetComponent<MountedBodyRig>(),"Install MarshalBody first");
        var horse=Object.Instantiate(source);
        var rider=Object.Instantiate(catalog.marshalPrefab.GetComponent<MountedBodyRig>());
        try{
            horse.Bind(Color.red,1);rider.Bind(Color.red);
            Check(horse.PelvisHeight>1.45f&&horse.PelvisHeight<2.05f,"Check saddle height");
            float plant=0,grip=0,ankle=0;
            for(int i=0;i<120;i++){
                float t=i/30f,run=Clamp01(i/45f),rear=Clamp01(1-Abs(i-88)/12f),drop=Clamp01((i-100)/19f);
                var pos=new Vector3(0,0,3.2f*t);
                horse.Pose(pos,i*.43f,0,1,t,1f/30,3.2f,run,rear,drop);
                rider.Stirrups(horse.Saddle,horse.LeftAnkle,horse.RightAnkle);
                var pose=new MountedLancePose(0,run,Sin(t*4),0,Vector4.zero);
                rider.Pose(horse.Saddle,in pose,horse.Beat,drop);
                plant=Max(plant,horse.MaxFootError);grip=Max(grip,rider.GripError);
                if(i<100)ankle=Max(ankle,Vector3.Distance(rider.left.ankle.position,horse.LeftAnkle),Vector3.Distance(rider.right.ankle.position,horse.RightAnkle));
                Check(float.IsFinite(horse.LeftBit.sqrMagnitude)&&float.IsFinite(horse.RightBit.sqrMagnitude)&&
                    float.IsFinite(rider.ReinWorld.sqrMagnitude)&&float.IsFinite(plant),"Invalid gait");
            }
            Check(ankle<.18f&&grip<.002f,$"Bad stirrup or grip {ankle:F3} {grip:F6}");
            Debug.Log($"[Warhorse] PASS poses=120 triangles={horse.GetComponentsInChildren<SkinnedMeshRenderer>().Sum(r=>r.sharedMesh.triangles.Length/3)} seatY={horse.PelvisHeight:F3} maxPlantError={plant:F4} maxAnkleError={ankle:F4} maxGripError={grip:G4}");
        }finally{Object.DestroyImmediate(horse.gameObject);Object.DestroyImmediate(rider.gameObject);}
    }
    public static void Verify(){
        var catalog=Asset<ExternalModelCatalog>(Catalog);
        Check(catalog.warhorsePrefab&&catalog.warhorsePrefab.GetComponent<MountedWarhorseRig>(),"WarhorseSeat missing from catalog");
        Test(catalog.warhorsePrefab.GetComponent<MountedWarhorseRig>(),catalog);
    }
}
