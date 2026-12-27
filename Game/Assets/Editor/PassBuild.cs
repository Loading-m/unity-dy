using System.IO;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using Fenghuo.Game.Core;
using Fenghuo.Game.Battle;

public static class PassBuild {
 static GameObject Import(string name,bool meshOnly=false) {
  var root=new GameObject(name);
  using var r=new BinaryReader(File.OpenRead("../AssetsSource/Blender/"+name+".bin"));
  int count=r.ReadInt32();
  for(int i=0;i<count;i++){
   Color color=new Color32(r.ReadByte(),r.ReadByte(),r.ReadByte(),255);
   var points=new Vector3[r.ReadInt32()];
   var indices=new int[r.ReadInt32()*3];
   for(int j=0;j<points.Length;j++) points[j]=new Vector3(r.ReadSingle(),r.ReadSingle(),r.ReadSingle());
   for(int j=0;j<indices.Length;j++)indices[j]=r.ReadInt32();
   var mesh=new Mesh{indexFormat=IndexFormat.UInt32,vertices=points,triangles=indices};
   if(points.Length>0)mesh.RecalculateNormals();
   string key=name+i;
   if(meshOnly){
    var target=AssetDatabase.LoadAssetAtPath<Mesh>("Assets/Resources/"+key+".asset");
    mesh.name=target.name;
    EditorUtility.CopySerialized(mesh,target);
    EditorUtility.SetDirty(target);
    Object.DestroyImmediate(mesh);
    continue;
   }
   AssetDatabase.CreateAsset(mesh,"Assets/Resources/"+key+".asset");
   int mode=name=="Pass"?i:(i==0?3:5);
   var mat=KitImporter.Surface(color,mode);
   AssetDatabase.CreateAsset(mat,"Assets/Resources/"+key+".mat");
   var part=new GameObject(key);
   part.transform.parent=root.transform;
   part.AddComponent<MeshFilter>().sharedMesh=mesh;
   part.AddComponent<MeshRenderer>().sharedMaterial=mat;
  }
  return root;
 }
    const string folder="Assets/Resources/Siege/";
    static void Store(Mesh mesh,string name){
        mesh.name=name;
        var path=folder+name+".asset";
        var saved=AssetDatabase.LoadAssetAtPath<Mesh>(path);
        if(saved){
            EditorUtility.CopySerialized(mesh,saved);EditorUtility.SetDirty(saved);
            Object.DestroyImmediate(mesh);
        }else AssetDatabase.CreateAsset(mesh,path);
    }
    [MenuItem("Fenghuo/从城门网格重建左右门扇")]
    public static void SplitDoors(){
        // The door panels, rivets and lions must follow their own hinge.
        for(int i=0;i<2;i++){
            var source=Resources.Load<Mesh>("Doors"+i);
            var tri=source.triangles;var v=source.vertices;
            for(int side=-1;side<=1;side+=2){
                var pts=new List<Vector3>();var ids=new List<int>();
                for(int j=0;j<tri.Length;j+=3){
                    if(v[tri[j]].x*side<0)continue;
                    for(int k=0;k<3;k++){
                        ids.Add(pts.Count);
                        pts.Add(v[tri[j+k]]-new Vector3(side*4.45f,0,13));
                    }
                }
                var leaf=new Mesh();leaf.SetVertices(pts);leaf.SetTriangles(ids,0);leaf.RecalculateNormals();
                Store(leaf,(side<0?"West":"East")+i);
            }
        }
        AssetDatabase.SaveAssets();
    }
 [MenuItem("Fenghuo/Rebuild generated scene")]
 public static void Generate(){
  var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene);
  KitImporter.Import();
  Import("Pass");Import("Doors");SplitDoors();
  var sun=new GameObject("Sun").AddComponent<Light>();
  sun.type=LightType.Directional;sun.shadows=LightShadows.Soft;
  sun.color=new Color(1,.79f,.55f);sun.intensity=1.18f;
  sun.transform.rotation=Quaternion.Euler(33,-60,0);
  RenderSettings.ambientMode=AmbientMode.Flat;
  RenderSettings.ambientLight=new Color(.62f,.66f,.76f);
  RenderSettings.fog=true;RenderSettings.fogMode=FogMode.Linear;
  RenderSettings.fogStartDistance=35;RenderSettings.fogEndDistance=107;
  RenderSettings.fogColor=new Color(.86f,.715f,.61f);
  var root=new GameObject("Fenghuo").AddComponent<FenghuoBootstrap>();
  root.settings=Settings();
  Selection.activeGameObject=root.gameObject;
  EditorSceneManager.SaveScene(scene,"Assets/Yunjin.unity");
  FourFieldInstaller.Register();
  PlayerSettings.productName="Fenghuo";PlayerSettings.companyName="Sijing";
  ApplyWindow(root.settings);
  AssetDatabase.SaveAssets();
 }
 static BattleSettings Settings(){
  const string path="Assets/Resources/BattleSettings.asset";
  var s=AssetDatabase.LoadAssetAtPath<BattleSettings>(path);
  if(s)return s;
  s=ScriptableObject.CreateInstance<BattleSettings>();
  foreach(var field in typeof(BattleSettings).GetFields()){
   if(field.IsStatic)continue;
   string key=char.ToUpperInvariant(field.Name[0])+field.Name.Substring(1);
   if(field.FieldType==typeof(AudioClip))field.SetValue(s,Resources.Load<AudioClip>("Audio/"+key));
  }
  s.externalModels=ExternalModelCatalog.LoadDefault();
  s.ramMesh=Resources.Load<Mesh>("Siege/GreatRam");
  s.convoy=Resources.Load<Mesh>("Siege/Convoy");
  s.pennon=Resources.Load<Mesh>("Siege/Pennon");
  s.marshalLance=AssetDatabase.LoadAssetAtPath<Mesh>("Assets/Art/MarshalV01/Zixiao.asset");
  s.marshalLanceMaterial=AssetDatabase.LoadAssetAtPath<Material>("Assets/Art/MarshalV01/Zixiao.mat");
  s.armor=Resources.Load<Material>("Siege/RiderMetal");
  AssetDatabase.CreateAsset(s,path);
  return s;
 }
 static void ApplyWindow(BattleSettings s){
  // Keep scene rebuilds and normal player builds identical. Only set the
  // launch defaults here. Unity owns user resizing and command-line overrides.
  PlayerSettings.fullScreenMode=FullScreenMode.Windowed;
  PlayerSettings.defaultIsNativeResolution=false;
  PlayerSettings.resizableWindow=true;
  PlayerSettings.allowFullscreenSwitch=false;
  PlayerSettings.defaultScreenWidth=s.Width;
  PlayerSettings.defaultScreenHeight=s.Height;
 }
 [MenuItem("Fenghuo/打开云津关与战场参数")]
 public static void OpenShot(){
  if(!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())return;
  EditorSceneManager.OpenScene("Assets/Yunjin.unity");
  Selection.activeGameObject=GameObject.Find("Fenghuo");
  EditorApplication.ExecuteMenuItem("Window/General/Inspector");
 }
 public static void Prepare(){
  var scene=EditorSceneManager.OpenScene("Assets/Yunjin.unity");
  var root=GameObject.Find("Fenghuo").GetComponent<FenghuoBootstrap>();
  if(!root.settings){root.settings=Settings();EditorSceneManager.MarkSceneDirty(scene);EditorSceneManager.SaveScene(scene);}
  ApplyWindow(root.settings);
  KitImporter.BindEquipmentTextures();
  AssetDatabase.SaveAssets();
 }
 [MenuItem("Fenghuo/重载云津关地形网格")]
 public static void RefreshTerrain(){
  Object.DestroyImmediate(Import("Pass",true));
  AssetDatabase.SaveAssets();
 }
 public static void SetupWideBridge(){
  RefreshTerrain();
  MarshalLance.Install();
  FieldChecks.Verify();
 }
 public static void UpdateField(){
  Object.DestroyImmediate(Import("Pass",true));
  EditorUtility.SetDirty(Settings());
  AssetDatabase.SaveAssets();
  FieldChecks.Verify();
  Mac();
 }
 public static void Mac(){
  Prepare();
  var destination=System.Environment.GetEnvironmentVariable("FENGHUO_MAC_BUILD") ?? "../Build/Fenghuo.app";
  var report=BuildPipeline.BuildPlayer(FourFieldInstaller.ScenePaths,destination,BuildTarget.StandaloneOSX,BuildOptions.None);
  if(report.summary.result!=UnityEditor.Build.Reporting.BuildResult.Succeeded)throw new System.Exception("Build failed");
 }
}
