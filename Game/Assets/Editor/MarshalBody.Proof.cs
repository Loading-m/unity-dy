using System;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEngine;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;
using Fenghuo.Game.Core;
using Fenghuo.Game.Presentation;
using Object=UnityEngine.Object;

// Isolated edit-mode turntable. No game loop, web socket or gameplay scene.
// Use the actual rig, lance, dynamic cloak geometry and horse, not a surrogate.
public static partial class MarshalBody
{
    sealed class CloakProof : IDisposable
    {
        readonly object target;
        readonly MarshalClothSolver solver;
        readonly MethodInfo refresh;
        public readonly Mesh mesh;
        public CloakProof(Mesh proxy)
        {
            // Exercise the production internal mesh builder without changing
            // gameplay visibility or binding a global BattleSettings singleton.
            var type=typeof(MountedBodyRig).Assembly.GetType("Fenghuo.Game.Presentation.MarshalCloak",true);
            const BindingFlags priv=BindingFlags.NonPublic|BindingFlags.Instance;
            var source=type.GetMethod("Bind",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{proxy});
            target=Activator.CreateInstance(type,priv,null,new[]{source},null);
            solver=(MarshalClothSolver)type.GetField("cloth",priv).GetValue(target);
            refresh=type.GetMethod("UpdateMesh",priv);
            mesh=(Mesh)type.GetField("mesh",priv).GetValue(target);
        }
        public void Settle(Matrix4x4 torso, BattleSettings gear, float speed)
        {
            solver.Reset(torso);
            for(int i=0;i<54;i++)solver.Step(1f/30,torso,gear.cloakWind,speed,0,false,gear.cloakIterations);
            Check(solver.Vertices.All(v=>float.IsFinite(v.sqrMagnitude))&&float.IsFinite(solver.PeakStretch()),"Invalid cloak");
            refresh.Invoke(target,null);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
        }
        public void Dispose(){if(mesh)Object.DestroyImmediate(mesh);}
    }

    // Camera.Render called repeatedly in a single editor tick can reuse the
    // previous pose. Freeze each explicit bone-space skin before taking a frame.
    sealed class Freeze : IDisposable
    {
        readonly SkinnedMeshRenderer source;
        readonly GameObject temp;
        readonly Mesh mesh;
        public Freeze(SkinnedMeshRenderer skin)
        {
            source=skin;
            mesh=Object.Instantiate(source.sharedMesh);
            var vertices=mesh.vertices;
            var normals=mesh.normals;
            var tangents=mesh.tangents;
            var weights=mesh.boneWeights;
            var bones=source.bones;
            var matrices=mesh.bindposes.Select((bind,i)=>bones[i].localToWorldMatrix*bind).ToArray();
            var rotate=matrices.Select(m=>m.inverse.transpose).ToArray();
            for(int i=0;i<vertices.Length;i++)
            {
                var w=weights[i];
                var v=vertices[i];var n=normals[i];
                Vector3 t=tangents.Length>i?(Vector3)tangents[i]:Vector3.zero;
                Vector3 p=Vector3.zero, normal=Vector3.zero, tangent=Vector3.zero;
                void Weight(int bone,float value)
                {
                    if(value<=0)return;
                    p+=matrices[bone].MultiplyPoint3x4(v)*value;
                    normal+=rotate[bone].MultiplyVector(n)*value;
                    tangent+=matrices[bone].MultiplyVector(t)*value;
                }
                Weight(w.boneIndex0,w.weight0);Weight(w.boneIndex1,w.weight1);
                Weight(w.boneIndex2,w.weight2);Weight(w.boneIndex3,w.weight3);
                vertices[i]=p; normals[i]=normal.normalized;
                if(tangents.Length>i)
                {
                    tangent=Vector3.ProjectOnPlane(tangent,normal).normalized;
                    tangents[i]=new Vector4(tangent.x,tangent.y,tangent.z,tangents[i].w);
                }
            }
            mesh.vertices=vertices;mesh.normals=normals;
            if(tangents.Length>0)mesh.tangents=tangents;
            mesh.RecalculateBounds();
            temp=new GameObject("Pose snapshot");
            SceneManager.MoveGameObjectToScene(temp,skin.gameObject.scene);
            temp.layer=skin.gameObject.layer;
            temp.AddComponent<MeshFilter>().sharedMesh=mesh;
            var renderer=temp.AddComponent<MeshRenderer>();
            renderer.sharedMaterials=source.sharedMaterials;
            var properties=new MaterialPropertyBlock();
            source.GetPropertyBlock(properties);
            renderer.SetPropertyBlock(properties);
            source.enabled=false;
        }
        public void Dispose()
        {
            source.enabled=true;
            Object.DestroyImmediate(temp);
            Object.DestroyImmediate(mesh);
        }
    }

    static void Proof(int index,bool shoes=false,int N=520,bool light=false,bool seat=false)
    {
        var gear=Asset<BattleSettings>("Assets/Resources/BattleSettings.asset");
        var catalog=Asset<ExternalModelCatalog>(Catalog);
        var original=light?RiderRig(index):InstalledRig(index);
        var scene=EditorSceneManager.NewPreviewScene();
        var was=RenderTexture.active;
        Texture2D sheet=null;
        RenderTexture buffer=null;
        Material leather=null;
        try
        {
            GameObject Add(GameObject item)
            {
                SceneManager.MoveGameObjectToScene(item,scene);
                foreach(var t in item.GetComponentsInChildren<Transform>(true))t.gameObject.layer=31;
                return item;
            }
            var camera=Add(new GameObject("Studio")).AddComponent<Camera>();
            camera.enabled=false; camera.scene=scene;
            camera.clearFlags=CameraClearFlags.SolidColor;
            camera.backgroundColor=new Color(.145f,.171f,.20f);
            camera.nearClipPlane=.04f; camera.farClipPlane=20;
            camera.allowHDR=false; camera.orthographic=true; camera.aspect=1;
            camera.cullingMask=1<<31;
            var key=Add(new GameObject("Daylight")).AddComponent<Light>();
            key.type=LightType.Directional;
            key.cullingMask=camera.cullingMask;
            key.color=new Color(1,.957f,.899f);
            key.intensity=1.24f;
            buffer=RenderTexture.GetTemporary(N,N,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.Default,4);
            sheet=new Texture2D(N*3,N*2,TextureFormat.RGB24,false,false);
            camera.targetTexture=buffer;
            var horse=Add(Object.Instantiate(catalog.warhorsePrefab)).GetComponent<MountedWarhorseRig>();
            var body=Add(Object.Instantiate(original.gameObject)).GetComponent<MountedBodyRig>();
            var team=gear.Team(index);
            horse.Bind(team,1,light?0:1);
            horse.gameObject.SetActive(false);
            body.Bind(team);
            body.FootGroundY=0;
            float scale=gear.RiderStature*catalog.cavalryScale;
            Transform Gear(string name,Mesh mesh,Material material)
            {
                var obj=Add(new GameObject(name));
                obj.AddComponent<MeshFilter>().sharedMesh=mesh;
                var renderer=obj.AddComponent<MeshRenderer>();
                renderer.sharedMaterial=material;
                var props=new MaterialPropertyBlock();
                props.SetColor("_Team",team);
                renderer.SetPropertyBlock(props);
                return obj.transform;
            }
            using var cape=light?null:new CloakProof(body.cloakSurface);
            var cloak=light?null:Gear("披风",cape.mesh,gear.armor?gear.armor:Resources.Load<Material>("Siege/RiderMetal"));
            var spear=Gear("紫霄",gear.marshalLance,gear.marshalLanceMaterial);
            void Pose(Matrix4x4 weapon,float speed)
            {
                void Place(Transform obj,Matrix4x4 m)
                {
                    obj.SetPositionAndRotation(m.GetColumn(3),m.rotation);
                    obj.localScale=m.lossyScale;
                }
                Place(spear,weapon);
                if(!light)
                {
                    Place(cloak,body.Torso);
                    cape.Settle(body.Torso,gear,speed);
                }
            }
            void Photo(int panel,Vector3 centre,float yaw,float pitch,float span)
            {
                var view=Quaternion.Euler(pitch,yaw+180,0);
                camera.transform.SetPositionAndRotation(centre-view*Vector3.forward*7f,view);
                camera.orthographicSize=span*.5f;
                key.transform.rotation=Quaternion.Euler(36,yaw+145,0);
                var fixedMeshes=new[]{body.gameObject,horse.gameObject}
                    .SelectMany(go=>go.GetComponentsInChildren<SkinnedMeshRenderer>())
                    .Where(s=>s.enabled&&s.gameObject.activeInHierarchy)
                    .Select(s=>new Freeze(s)).ToArray();
                try{camera.Render();}finally{foreach(var baked in fixedMeshes)baked.Dispose();}
                RenderTexture.active=buffer;
                sheet.ReadPixels(new Rect(0,0,N,N),N*(panel%3),N*(1-panel/3),false);
            }
            var root=Matrix4x4.TRS(Vector3.up*(body.FootHeight*scale),Quaternion.identity,Vector3.one*scale);
            Pose(body.FootPose(root,0,0,0,0,0,1,1,0),0);
            Photo(0,new Vector3(0,.865f,.10f),11,6,1.98f);
            spear.gameObject.SetActive(false);
            Photo(1,body.head.position+new Vector3(0,.055f,0),12,4,.63f);
            spear.gameObject.SetActive(true);
            Photo(2,new Vector3(0,.86f,0),159,8,1.94f);
            Pose(body.FootPose(root,1.4f,1,.91f,0,0,1,1,0),1.1f);
            Photo(3,new Vector3(0,.86f,.55f),60,9,3.36f);
            horse.gameObject.SetActive(true);
            for(int k=0;k<42;k++)
            {
                horse.Pose(new Vector3(0,0,2.5f*(k-41)/30f),0,0,scale,k/30f,1/30f,2.5f,.77f,0,0,gear.horseHeave);
                var frame=horse.SeatedPose(.77f,0,.22f);
                body.Stirrups(frame,horse.LeftAnkle,horse.RightAnkle);
                var pose=new MountedLancePose(0,.77f,.22f,horse.Breath,Vector4.zero);
                var grip=body.Pose(frame,in pose,horse.Beat*.77f,0);
                if(k==41)Pose(frame*body.MountedWeapon(grip),2.5f);
            }
            // Sample the production traces. The editor replaces the scene's
            // stroke renderer with two temporary lines, without gameplay VFX.
            leather=new Material(Shader.Find("Sprites/Default"));
            for(int side=-1;side<=1;side+=2)
            {
                var trace=new MountedBodyRig.ReinCurve(horse,body,side,0,scale);
                var line=Add(new GameObject("Rein trace")).AddComponent<LineRenderer>();
                line.sharedMaterial=leather;
                line.positionCount=11;
                line.startColor=line.endColor=new Color(.115f,.044f,.024f,1);
                line.widthMultiplier=.019f*scale;
                line.useWorldSpace=true;
                for(int j=0;j<=10;j++)line.SetPosition(j,trace.At(j*.1f));
            }
            Photo(4,new Vector3(0,1.22f,.40f),58,9,3.27f);
            Photo(5,new Vector3(0,1.33f,.20f),-132,18,3.14f);
            if(shoes){
                for(int side=0;side<2;side++){
                    var ankle=side==0?horse.RightAnkle:horse.LeftAnkle;
                    var sign=1-2*side;
                    Photo(side*3,ankle,sign*90,0,.77f);
                    Photo(side*3+1,ankle,sign*123,-8,.75f);
                    Photo(side*3+2,ankle,sign*48,-14,.69f);
                }
            }
            if(seat)
            {
                var centre=horse.barrel.TransformPoint(horse.saddle+Vector3.up*.102f);
                for(int side=0;side<2;side++)
                {
                    int sign=1-2*side;
                    Photo(side*3,centre,sign*90,5,.99f);
                    Photo(side*3+1,centre,sign*143,21,1.04f);
                    Photo(side*3+2,centre,sign*41,24,1.06f);
                }
            }
            camera.targetTexture=null;
            sheet.Apply(false);
            Directory.CreateDirectory(ReportPath);
            File.WriteAllBytes(ReportPath+Countries[index]+(light?"-rider":"")+(seat?"-seat":N<520?"-thumb":shoes?"-shoes":"")+"-poses.png",sheet.EncodeToPNG());
            Debug.Log("[MarshalNations] preview "+Countries[index]+" (Editor, 6 panels)");
        }
        finally
        {
            EditorSceneManager.ClosePreviewScene(scene);
            RenderTexture.active=was;
            if(leather)Object.DestroyImmediate(leather);
            if(sheet)Object.DestroyImmediate(sheet);
            if(buffer)RenderTexture.ReleaseTemporary(buffer);
        }
    }
    public static void ShoesZhao()=>Proof(3,true);
    public static void ShoesQi()=>Proof(0,true);
    public static void ShoesChu()=>Proof(1,true);
    public static void ShoesYan()=>Proof(2,true);
    public static void ProofZhao()=>Proof(3);
    public static void ProofQi()=>Proof(0);
    public static void ProofChu()=>Proof(1);
    public static void ProofYan()=>Proof(2);
    static void Review(int index){Proof(index);Proof(index,true);Proof(index,false,300);}
    public static void ReviewQi()=>Review(0);
    public static void ReviewChu()=>Review(1);
    public static void ReviewYan()=>Review(2);
    public static void ReviewZhao()=>Review(3);
    static void ReviewRider(int index)
    {
        CheckPike(index,RiderRig(index));
        Proof(index,false,520,true);
        Proof(index,true,520,true);
        Proof(index,false,300,true);
        Proof(index,false,360,true,true);
    }
    public static void ReviewRiderYan()=>ReviewRider(2);
    public static void ReviewRiderQi()=>ReviewRider(0);
    public static void ReviewRiderChu()=>ReviewRider(1);
    public static void ReviewRiderZhao()=>ReviewRider(3);
    public static void CheckSeats()
    {
        for(int i=0;i<4;i++)
        {
            if(File.Exists(CountryArt(i)+"MarshalSeat.prefab"))Proof(i,false,350,false,true);
            if(File.Exists(RiderArt(i)+"Rider.prefab"))Proof(i,false,350,true,true);
        }
    }
    public static void ProofAll(){for(int i=0;i<4;i++)Proof(i);}
}
