using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Fenghuo.Game.Core;
using Fenghuo.Game.SceneBuilder;
using Fenghuo.Game.Battle;

/// <summary>Imports the four environment sets from the Blender export. Persistent scene owns lighting, units, sound and the connection.</summary>
public static class FourFieldInstaller
{
    const string Folder = "Assets/Maps";
    public static string[] ScenePaths => new[]{"Assets/Yunjin.unity"}.Concat(BattlefieldScenes.Names.Select(BattlefieldScenes.AssetPath)).ToArray();

    public static void Register()
    {
        EditorBuildSettings.scenes = ScenePaths.Select(path => new EditorBuildSettingsScene(path,true)).ToArray();
    }

    static T Store<T>(T created, string path) where T:UnityEngine.Object
    {
        var existing=AssetDatabase.LoadAssetAtPath<T>(path);
        if (!existing) { AssetDatabase.CreateAsset(created,path); return created; }
        EditorUtility.CopySerialized(created,existing);
        EditorUtility.SetDirty(existing);
        UnityEngine.Object.DestroyImmediate(created);
        return existing;
    }

    static int BakeGeometry(BinaryReader r,string name,string folder,Transform baseTransform,Shader shader,Texture2D grain,Texture2D earth)
    {
        int count=r.ReadInt32(),faces=0;
        for(int i=0;i<count;i++){
            int id=r.ReadInt32(),mode=r.ReadInt32();
            Color tint=new Color32(r.ReadByte(),r.ReadByte(),r.ReadByte(),255);
            var points=new Vector3[r.ReadInt32()];
            var triangles=new int[r.ReadInt32()*3];
            for(int j=0;j<points.Length;j++)points[j]=new Vector3(r.ReadSingle(),r.ReadSingle(),r.ReadSingle());
            for(int j=0;j<triangles.Length;j++)triangles[j]=r.ReadInt32();
            faces+=triangles.Length/3;
            string key=name+"_"+id.ToString("00");
            string path=folder+"/"+key;
            var mesh=new Mesh{name=key,indexFormat=points.Length>65534?IndexFormat.UInt32:IndexFormat.UInt16, vertices=points,triangles=triangles};
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            var mat=new Material(shader){name=key,color=tint};
            mat.SetTexture("_Grain",grain);
            if(mode==14||mode==16||mode==1||mode==7||mode==11)mat.SetTexture("_Loam",earth);
            mat.SetFloat("_Mode",mode);
            var part=new GameObject(key);
            if(name=="Wangqi"&&id>=100){
                int door=id/100-1;
                if((uint)door>=3)throw new InvalidDataException("王旗台殿门编号不符");
                string anchor=BattlefieldScenes.PortalName(door);
                Transform pivot=baseTransform.Find(anchor);
                if(!pivot){
                    pivot=new GameObject(anchor).transform;
                    pivot.SetParent(baseTransform,false);
                    pivot.localPosition=BattlefieldScenes.PortalHinge(door);
                }
                // The three screen doors were separated in Blender. Their
                // vertices stay in the original Wangqi scene coordinates.
                part.transform.SetParent(pivot,false);
                part.transform.localPosition=-pivot.localPosition;
            }else part.transform.SetParent(baseTransform,false);
            part.AddComponent<MeshFilter>().sharedMesh=Store(mesh,path+".asset");
            var renderer=part.AddComponent<MeshRenderer>();
            renderer.sharedMaterial=Store(mat,path+".mat");
            if(mode==8||mode==14||mode==12||mode==16||mode==10)renderer.shadowCastingMode=ShadowCastingMode.Off;
        }
        if (faces<=0 || r.BaseStream.Position!=r.BaseStream.Length)throw new InvalidDataException(name);
        return faces;
    }

    [MenuItem("Fenghuo/导入 Blender 四关战场")]
    public static void Bake()
    {
        // Fail before writing any scene if a Studio prop is still in review.
        foreach(var site in CampSite.All)CampInstallation.RequireSite(site);
        if(Application.isBatchMode)EditorSceneManager.OpenScene("Assets/Yunjin.unity");
        if(!AssetDatabase.IsValidFolder(Folder))AssetDatabase.CreateFolder("Assets","Maps");
        var shader=Shader.Find("Fenghuo/Frontier");
        var grain=Resources.Load<Texture2D>("Siege/Grain");
        if(!shader || !grain)throw new FileNotFoundException("战场材质丢失");
        var earth=FieldSurfaceBaker.Soil();
        foreach (var name in BattlefieldScenes.Names)
        {
            if(SceneManager.GetSceneByPath(BattlefieldScenes.AssetPath(name)).isLoaded)
                throw new InvalidOperationException("请先关闭待更新的地图 "+name);
            string source=name=="Wangqi"?"WangqiHall":name;
            using var r=new BinaryReader(File.OpenRead("../AssetsSource/Blender/Maps/"+source+".bin"));
            var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            try {
                string folder=Folder+"/"+name;
                if(!AssetDatabase.IsValidFolder(folder))AssetDatabase.CreateFolder(Folder,name);
                var root=new GameObject(name);
                SceneManager.MoveGameObjectToScene(root,scene);
                int faces=BakeGeometry(r,name,folder,root.transform,shader,grain,earth);
                if(name=="Sanyin")foreach(var camp in CampSite.Layout)
                    faces+=CampInstallation.Place(root.transform,camp);
                if (!EditorSceneManager.SaveScene(scene,BattlefieldScenes.AssetPath(name))) throw new IOException(name);
                Debug.Log($"[Battlefields] {name} triangles={faces}");
            } finally {EditorSceneManager.CloseScene(scene,true);}
        }
        using(var gear=new BinaryReader(File.OpenRead("../AssetsSource/Blender/Maps/FortGear.bin"))){
            int n=gear.ReadInt32();
            for(int j=0;j<n;j++){
                int id=gear.ReadInt32();
                gear.ReadInt32();
                gear.ReadBytes(3);
                var points=new Vector3[gear.ReadInt32()];
                var indices=new int[3*gear.ReadInt32()];
                for(int k=0;k<points.Length;k++)points[k]=new Vector3(gear.ReadSingle(),gear.ReadSingle(),gear.ReadSingle());
                for(int k=0;k<indices.Length;k++)indices[k]=gear.ReadInt32();
                string key="FortGear"+id;
                var mesh=new Mesh{name=key,vertices=points,triangles=indices};
                mesh.RecalculateNormals();
                mesh.RecalculateBounds();
                Store(mesh,"Assets/Resources/Siege/"+key+".asset");
            }
        }
        for(int k=0;k<2;k++){
            var door=Resources.Load<Material>("Doors"+k);
            if(!door)throw new FileNotFoundException("城门材质缺失");
            door.shader=shader;
            door.SetTexture("_Grain",grain);
            door.color=k==0?new Color32(97,61,42,255):new Color32(101,94,76,255);
            door.SetFloat("_Mode",k==0?3:13);
            EditorUtility.SetDirty(door);
        }
        Register();
        AssetDatabase.SaveAssets();
        CampInstallation.CheckSavedYard();
    }
}
