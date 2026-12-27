using System;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Fenghuo.Game.Battle;

// Tripo Studio Nexus, then a single fitted Blender FBX per site. These are
// static props, not a runtime procedural mesh or an army catalogue fallback.
internal static class CampInstallation
{
    const string Folder=CampModelImport.Folder;
    const string Surface="Fenghuo/CampPBR";
    static readonly string[] Suffix={"_Albedo.png","_Normal.png","_MetallicSmoothness.png"};
    static readonly string[] Map={"_MainTex","_BumpMap","_MetallicGlossMap"};
    static T Required<T>(string path) where T:UnityEngine.Object {
        var value=AssetDatabase.LoadAssetAtPath<T>(path);
        if(!value)throw new FileNotFoundException("缺少已精修的战地军帐资产",path);
        return value;
    }
    internal static void RequireSite(CampSite site){
        string path=Folder+site.file;
        var source=Required<GameObject>(path+".fbx");
        var model=(ModelImporter)AssetImporter.GetAtPath(path+".fbx");
        if(!model.isReadable||model.meshCompression!=ModelImporterMeshCompression.Off||
           model.importNormals!=ModelImporterNormals.Import||!model.bakeAxisConversion||
           model.importTangents!=ModelImporterTangents.CalculateMikk||model.globalScale!=1||!model.useFileScale||
           model.weldVertices||model.importAnimation||model.optimizeMeshPolygons||model.optimizeMeshVertices||
           model.materialImportMode!=ModelImporterMaterialImportMode.None||source.GetComponentsInChildren<MeshFilter>(true).Length==0)
            throw new InvalidDataException("请按军帐规范重新导入 "+path);
        for(int i=0;i<Map.Length;i++){
            var file=path+Suffix[i];var tex=Required<Texture2D>(file);
            var importer=(TextureImporter)AssetImporter.GetAtPath(file);
            importer.GetSourceTextureWidthAndHeight(out var w,out var h);
            if(tex.mipmapCount>1&&w==4096&&h==4096&&tex.width==w&&tex.height==h&&importer.sRGBTexture==(i==0)&&
               (importer.textureType==TextureImporterType.NormalMap)==(i==1)&&!importer.flipGreenChannel&&
               !importer.alphaIsTransparency&&(i!=2||importer.alphaSource==TextureImporterAlphaSource.FromInput&&importer.DoesSourceTextureHaveAlpha()))continue;
            throw new InvalidDataException("军帐贴图尺寸、色域或法线方向不符 "+file);
        }
        var shader=Shader.Find(Surface);
        if(!shader||!shader.isSupported||ShaderUtil.ShaderHasError(shader))throw new InvalidDataException(Surface);
    }
    internal static int Place(Transform yard,CampSite site){
        string path=Folder+site.file;
        var pavilion=new GameObject(site.node).transform;
        pavilion.SetParent(yard,false);
        pavilion.localPosition=new Vector3(site.center.x,.60f,site.center.y);
        pavilion.localRotation=Quaternion.Euler(0,site.yaw,0);
        pavilion.localScale=Vector3.one*site.scale;
        var canopy=new GameObject("Canopy").transform;
        canopy.SetParent(pavilion,false);
        // Blender's +Y entrance arrives on +Z after FBX conversion. Rotate
        // the whole reference, never mirror its tangent basis or painted UVs.
        canopy.localRotation=Quaternion.Euler(0,180,0);
        var source=Required<GameObject>(path+".fbx");
        var obj=(GameObject)PrefabUtility.InstantiatePrefab(source,canopy);
        var mat=AssetDatabase.LoadAssetAtPath<Material>(path+".mat");
        if(!mat){
            mat=new Material(Shader.Find(Surface)){name=site.file};
            AssetDatabase.CreateAsset(mat,path+".mat");
        }
        mat.shader=Shader.Find(Surface);
        mat.SetFloat("_Cutaway",0);
        for(int i=0;i<Map.Length;i++)mat.SetTexture(Map[i],Required<Texture2D>(path+Suffix[i]));
        EditorUtility.SetDirty(mat);
        foreach(var renderer in obj.GetComponentsInChildren<MeshRenderer>(true)){
            renderer.sharedMaterials=Enumerable.Repeat(mat,renderer.GetComponent<MeshFilter>().sharedMesh.subMeshCount).ToArray();
            renderer.shadowCastingMode=ShadowCastingMode.TwoSided;
            renderer.receiveShadows=true;
            PrefabUtility.RecordPrefabInstancePropertyModifications(renderer);
        }
        return Check(yard,site);
    }
    internal static int Check(Transform yard,CampSite site){
        var pavilion=yard.Find(site.node);
        var canopy=pavilion?pavilion.Find("Canopy"):null;
        if(!canopy||!pavilion.gameObject.activeSelf||!canopy.gameObject.activeSelf||canopy.childCount!=1||
           Vector3.Dot(canopy.forward,-pavilion.forward)<.99f||
           Quaternion.Angle(pavilion.rotation,Quaternion.Euler(0,site.yaw,0))>.1f)
            throw new InvalidDataException("缺少独立军帐或可退隐帐面 "+site.file);
        var expected=new Vector3(site.center.x,.6f,site.center.y);
        if((pavilion.position-expected).sqrMagnitude>1e-6f)throw new InvalidDataException("军帐锚点偏移 "+site.file);
        var obj=canopy.GetChild(0);
        var path=Folder+site.file;
        var source=Required<GameObject>(path+".fbx");
        var parts=obj.GetComponentsInChildren<MeshFilter>(true);
        var originals=source.GetComponentsInChildren<MeshFilter>(true);
        if(!obj.gameObject.activeSelf||parts.Length==0||parts.Length!=originals.Length||
           PrefabUtility.GetCorrespondingObjectFromSource(obj.gameObject)!=source)
           throw new InvalidDataException("军帐必须直接引用原始 FBX "+site.file);
        int faces=0,points=0;
        var bounds=new Bounds();float radius=0;
        for(int k=0;k<parts.Length;k++){
            var m=parts[k].sharedMesh;
            var renderer=parts[k].GetComponent<MeshRenderer>();
            if(!m||m!=originals[k].sharedMesh||!m.isReadable||!renderer||!renderer.enabled||!renderer.gameObject.activeInHierarchy||
               !renderer.receiveShadows||renderer.shadowCastingMode==ShadowCastingMode.Off||
               renderer.sharedMaterials.Length!=m.subMeshCount||m.normals.Length!=m.vertexCount||
               m.tangents.Length!=m.vertexCount||m.uv.Length!=m.vertexCount||
               (parts[k].transform.lossyScale-Vector3.one*site.scale).sqrMagnitude>1e-5f)
                throw new InvalidDataException("军帐网格、比例或切线异常 "+site.file);
            foreach(var mat in renderer.sharedMaterials){
                if(!mat||mat.shader.name!=Surface||!mat.HasProperty("_Cutaway")||mat.GetFloat("_Cutaway")!=0)
                    throw new InvalidDataException("军帐材质异常 "+site.file);
                for(int i=0;i<Map.Length;i++)if(AssetDatabase.GetAssetPath(mat.GetTexture(Map[i]))!=path+Suffix[i])
                    throw new InvalidDataException("军帐材质通道异常 "+site.file+Map[i]);
            }
            var matrix=parts[k].transform.localToWorldMatrix;
            var original=canopy.localToWorldMatrix*originals[k].transform.localToWorldMatrix;
            for(int column=0;column<4;column++)if((matrix.GetColumn(column)-original.GetColumn(column)).sqrMagnitude>1e-6f)
                throw new InvalidDataException("原始 FBX 的局部位姿已改变 "+site.file);
            foreach(var v in m.vertices){
                var p=matrix.MultiplyPoint3x4(v);var point=new Vector2(p.x,p.z);
                if(!float.IsFinite(p.y)||!site.Contains(point,.003f))
                    throw new InvalidDataException($"军帐网格越出避障半径 {site.file} {p}");
                radius=Mathf.Max(radius,Vector2.Distance(point,site.center));
                if(points++==0)bounds=new Bounds(p,Vector3.zero);else bounds.Encapsulate(p);
            }
            for(int j=0;j<m.subMeshCount;j++)faces+=(int)m.GetIndexCount(j)/3;
        }
        if(bounds.max.y>site.ceiling||bounds.max.y<site.ceiling-.12f||bounds.min.y>.608f||bounds.min.y<.42f||faces==0)
            throw new InvalidDataException($"军帐未贴地或屋顶缺失 {site.file} {bounds}");
        Debug.Log($"[Camp] {site.node} model={site.file} vertices={points} tris={faces} radius={radius:F4}/{site.radius:F2} ground={bounds.min.y:F4} top={bounds.max.y:F4} origin={pavilion.position:F3}");
        return faces;
    }
    // Open the saved level independently of the editor's current selection.
    // FBX positions are local; all footprint tests must run after placement.
    internal static void CheckSavedYard(){
        string path=Fenghuo.Game.SceneBuilder.BattlefieldScenes.AssetPath("Sanyin");
        var scene=SceneManager.GetSceneByPath(path);
        bool opened=!scene.isLoaded;
        if(opened)scene=EditorSceneManager.OpenScene(path,OpenSceneMode.Additive);
        try{
            var yard=scene.GetRootGameObjects().Single(o=>o.name=="Sanyin").transform;
            if(!yard.gameObject.activeSelf||CampSite.All.Length!=3||
               yard.Cast<Transform>().Count(t=>t.name.StartsWith("Camp",StringComparison.Ordinal))!=CampSite.Layout.Length)
                throw new InvalidDataException("三印台的三顶主帐与六顶侧帐不完整");
            foreach(var site in CampSite.All)RequireSite(site);
            foreach(var site in CampSite.Layout)Check(yard,site);
        }finally{if(opened)EditorSceneManager.CloseScene(scene,true);}
    }
}
