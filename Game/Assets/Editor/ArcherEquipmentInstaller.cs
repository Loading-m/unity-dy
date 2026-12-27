using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
using UnityEditor;
using Fenghuo.Game.Battle;
using Object = UnityEngine.Object;

// Offline import, no modifications to the source characters or BattleSettings.
public static class ArcherEquipmentInstaller
{
    const string Dir="Assets/Art/ArcherV01/";
    const string PathToKit="Assets/Resources/Siege/ArcherEquipment.asset";
    const string ShaderName="Fenghuo/ArcherEquipment";

    static void Check(bool ok,string why){
        if(!ok)throw new InvalidOperationException("[ArcherKit] "+why);
    }
    static T Load<T>(string path) where T:Object {
        var result=AssetDatabase.LoadAssetAtPath<T>(path);
        Check(result,"Missing "+path);
        return result;
    }
    static T Save<T>(T obj,string path) where T:Object {
        var previous=AssetDatabase.LoadAssetAtPath<T>(path);
        if(!previous){AssetDatabase.CreateAsset(obj,path);return obj;}
        EditorUtility.CopySerialized(obj,previous);
        EditorUtility.SetDirty(previous);
        Object.DestroyImmediate(obj);
        return previous;
    }
    static Texture2D Atlas(string name,bool srgb){
        var p=Dir+name+".png";
        var ti=(TextureImporter)AssetImporter.GetAtPath(p);
        ti.sRGBTexture=srgb;
        ti.alphaSource=TextureImporterAlphaSource.FromInput;
        ti.alphaIsTransparency=false;
        ti.mipmapEnabled=false; // Each UV island reads a separate atlas swatch.
        ti.textureCompression=TextureImporterCompression.Uncompressed;
        ti.wrapMode=TextureWrapMode.Clamp;
        ti.SaveAndReimport();
        return Load<Texture2D>(p);
    }

    public static Mesh Bake(string name,ref bool invertForward,string target=Dir){
        string path=target+name+".fbx";
        var importer=(ModelImporter)AssetImporter.GetAtPath(path);
        importer.animationType=ModelImporterAnimationType.None;
        importer.importAnimation=false;
        importer.materialImportMode=ModelImporterMaterialImportMode.None;
        importer.isReadable=true;
        importer.meshCompression=ModelImporterMeshCompression.Off;
        importer.importNormals=ModelImporterNormals.Import;
        importer.SaveAndReimport();
        var mf=Load<GameObject>(path).GetComponentsInChildren<MeshFilter>(true).Single();
        var source=mf.sharedMesh;
        var matrix=Matrix4x4.Translate(-mf.transform.position)*mf.transform.localToWorldMatrix;
        var points=source.vertices;
        var normals=source.normals;
        var indices=source.triangles;
        Check(source.subMeshCount==1&&points.Length>0&&points.Length==normals.Length&&source.uv.Length==points.Length,
            name+" must have one mesh with UV0 and normals");
        // Blender -Y is forward. Check the longest axis of the arrow against the
        // actual engine import before applying a common correction to all three.
        if(name=="Arrow"||name=="Saber"||name=="Pike")invertForward=matrix.MultiplyPoint3x4(source.bounds.center).z<0;
        if(invertForward)matrix=Matrix4x4.Rotate(Quaternion.Euler(0,180,0))*matrix;
        var normalMatrix=matrix.inverse.transpose;
        for(int i=0;i<points.Length;i++){
            points[i]=matrix.MultiplyPoint3x4(points[i]);
            normals[i]=normalMatrix.MultiplyVector(normals[i]).normalized;
        }
        if(matrix.determinant<0)
            for(int i=0;i<indices.Length;i+=3)(indices[i],indices[i+1])=(indices[i+1],indices[i]);
        var mesh=new Mesh{name=name,indexFormat=source.indexFormat,vertices=points,normals=normals,uv=source.uv,triangles=indices};
        mesh.RecalculateBounds();
        mesh.RecalculateTangents();
        if(name=="Bow")mesh.bounds=new Bounds(Vector3.zero,new Vector3(.38f,1.5f,.46f));
        return Save(mesh,target+name+"Mesh.asset");
    }

    static Mesh StringSegment(){
        const int sides=6;
        var vs=new Vector3[sides*2];var ts=new int[sides*6];
        for(int i=0;i<sides;i++){
            float a=i*2*Mathf.PI/sides;
            vs[i]=new Vector3(Mathf.Cos(a)*.005f,Mathf.Sin(a)*.005f,0);
            vs[i+sides]=vs[i]+Vector3.forward;
            int k=(i+1)%sides;
            int[] strip={i,k,i+sides,k,k+sides,i+sides};
            strip.CopyTo(ts,6*i);
        }
        var m=new Mesh{name="Bowstring",vertices=vs,triangles=ts,uv=new Vector2[vs.Length]};
        m.RecalculateNormals();m.RecalculateBounds();
        return Save(m,Dir+"StringSegment.asset");
    }

    [MenuItem("Fenghuo/武器/安装角弓、冷箭与箭袋")]
    public static void Install(){
        Directory.CreateDirectory(Dir);
        foreach(string file in new[]{"Arrow.fbx","Bow.fbx","Quiver.fbx","Albedo.png","Metallic.png"})
            File.Copy("../AssetsSource/Weapons/Archer_v01/"+file,Dir+file,true);
        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        var shader=Shader.Find(ShaderName);
        Check(shader&&!ShaderUtil.ShaderHasError(shader),"Shader failed");
        var gear=AssetDatabase.LoadAssetAtPath<ArcherEquipment>(PathToKit);
        if(!gear){gear=ScriptableObject.CreateInstance<ArcherEquipment>();AssetDatabase.CreateAsset(gear,PathToKit);}
        bool invert=false;
        gear.arrow=Bake("Arrow",ref invert);
        gear.bow=Bake("Bow",ref invert);
        gear.quiver=Bake("Quiver",ref invert);
        gear.stringSegment=StringSegment();
        var material=new Material(shader){name="ArcherBronze",enableInstancing=true};
        material.SetTexture("_MainTex",Atlas("Albedo",true));
        material.SetTexture("_MetallicGlossMap",Atlas("Metallic",false));
        gear.material=Save(material,Dir+"ArcherBronze.mat");
        EditorUtility.SetDirty(gear);
        AssetDatabase.SaveAssets();
        Verify();
    }
    public static void Verify(){
        var gear=Load<ArcherEquipment>(PathToKit);
        Check(gear.Ready&&gear.material.shader.name==ShaderName&&!ShaderUtil.ShaderHasError(gear.material.shader),
            "Equipment/material missing");
        Check(Mathf.Abs(gear.arrow.bounds.max.z-.87f)<.002f&&Mathf.Abs(gear.arrow.bounds.min.z)<.002f,
            "Arrow does not meet collision sweep "+gear.arrow.bounds);
        Check(Mathf.Abs(gear.quiver.bounds.min.y)<.025f&&gear.quiver.bounds.max.y>.68f,
            "Quiver axis changed "+gear.quiver.bounds);
        for(int sign=-1;sign<=1;sign+=2){
            var notch=new Vector3(0,.68f*sign,-.15f);
            Check(gear.bow.vertices.Any(v=>(v-notch).sqrMagnitude<.018f*.018f),"Nock missing "+notch);
        }
        Debug.Log($"[ArcherKit] PASS bow={gear.bow.triangles.Length/3} arrow={gear.arrow.triangles.Length/3} quiver={gear.quiver.triangles.Length/3} shaft=.87m");
    }
}
