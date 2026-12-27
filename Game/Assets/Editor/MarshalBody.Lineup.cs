using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Fenghuo.Game.Battle;
using Fenghuo.Game.Core;
using Fenghuo.Game.Presentation;
using Object=UnityEngine.Object;

// Isolated turntable with the actual incident light, materials, meshes and weapons.
// All temporary renderers live in a preview scene. Never touches a match or its data.
public static partial class MarshalBody
{
    const string Gallery="../Build/Verification/Uniforms/";
    sealed class PortraitStage : IDisposable
    {
        const int Layer=30;
        readonly Scene scene;
        readonly Light sun;
        readonly string nation;
        public readonly BattleSettings kit;
        public readonly Color team;
        public PortraitStage(int index)
        {
            scene=EditorSceneManager.NewPreviewScene();
            kit=Asset<BattleSettings>("Assets/Resources/BattleSettings.asset");
            team=kit.Team(index);
            nation=NationalInfantry.Country(index);
            sun=Add(new GameObject("日光")).AddComponent<Light>();
            sun.type=LightType.Directional;
            sun.color=new Color(1f,.956f,.895f);
            sun.intensity=1.14f;
            sun.cullingMask=1<<Layer;
        }

        public GameObject Add(GameObject item)
        {
            SceneManager.MoveGameObjectToScene(item,scene);
            foreach(var t in item.GetComponentsInChildren<Transform>(true))t.gameObject.layer=Layer;
            return item;
        }

        public Transform Prop(string name,Mesh mesh,Material mat)
        {
            var item=Add(new GameObject(name));
            item.AddComponent<MeshFilter>().sharedMesh=mesh;
            var renderer=item.AddComponent<MeshRenderer>();
            renderer.sharedMaterial=mat;
            var block=new MaterialPropertyBlock();
            block.SetColor("_Team",team);
            renderer.SetPropertyBlock(block);
            return item.transform;
        }

        public void Take(string id,Vector3 centre,float yaw,float pitch,float span,Action<Camera> draw=null,float offset=0,float portrait=0)
        {
            var size=id.EndsWith("face",StringComparison.Ordinal)?756:1024;
            var go=Add(new GameObject("军容图"));
            var camera=go.AddComponent<Camera>();
            camera.enabled=false;
            camera.scene=scene;
            camera.orthographic=true;
            camera.aspect=1;
            camera.cullingMask=1<<Layer;
            camera.clearFlags=CameraClearFlags.SolidColor;
            camera.backgroundColor=Color.clear;
            camera.nearClipPlane=.1f;
            camera.farClipPlane=25;
            camera.allowHDR=false;
            camera.allowMSAA=true;
            camera.renderingPath=RenderingPath.Forward;
            var was=RenderTexture.active;
            var previous=RenderTexture.GetTemporary(size,size,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.Default,4);
            var image=new Texture2D(size,size,TextureFormat.RGBA32,false);
            var fixedMeshes=new List<Freeze>();
            try
            {
                camera.targetTexture=previous;
                var view=Quaternion.Euler(pitch,180+yaw,0);
                camera.transform.SetPositionAndRotation(centre+view*Vector3.right*offset-view*Vector3.forward*9f,view);
                camera.orthographicSize=span*.5f;
                sun.transform.rotation=Quaternion.Euler(31,154+yaw,0);
                foreach(var root in scene.GetRootGameObjects())
                    foreach(var skin in root.GetComponentsInChildren<SkinnedMeshRenderer>())
                        if(skin.enabled&&skin.gameObject.activeInHierarchy)fixedMeshes.Add(new Freeze(skin));
                draw?.Invoke(camera);
                camera.Render();
                RenderTexture.active=previous;
                image.ReadPixels(new Rect(0,0,size,size),0,0,false);
                var pixels=image.GetRawTextureData<Color32>();
                int y0=size,x0=size,y1=0,x1=0,visible=0;
                for(int i=0;i<pixels.Length;i++)
                {
                    var col=pixels[i];
                    if(col.a==0)continue;
                    // Resolve the edge coverage of the transparent MSAA target for PNG.
                    if(col.a<255)
                    {
                        float factor=QualitySettings.activeColorSpace==ColorSpace.Linear ?
                            Mathf.Pow(255f/col.a,.4545f) : 255f/col.a;
                        byte Straight(byte n)=>(byte)Mathf.Min(255,Mathf.RoundToInt(n*factor));
                        pixels[i]=new Color32(Straight(col.r),Straight(col.g),Straight(col.b),col.a);
                    }
                    if(col.a<96)continue;
                    int x=i%size,y=i/size;
                    y0=Math.Min(y0,y);x0=Math.Min(x0,x);
                    y1=Math.Max(y1,y);x1=Math.Max(x1,x);visible++;
                }
                Check(visible>size*size*.014f&&visible<size*size*.94f,"empty or opaque portrait "+id+" "+visible);
                // Frame different headpieces by their silhouette. Keep shoulder scale consistent
                // between armies and leave a narrow margin above the tallest visible plume.
                if(portrait>0)
                {
                    float lift=((y1+.5f)/size-.5f)*span-.434f*portrait;
                    Take(id,centre+view*Vector3.up*lift,yaw,pitch,portrait,draw,offset);
                    return;
                }
                int edge=Math.Min(Math.Min(x0,size-1-x1),Math.Min(size-1-y1,y0));
                Check(id.EndsWith("face",StringComparison.Ordinal)?size-1-y1>=16:edge>=14,"clipped portrait "+nation+" "+id+" "+edge);
                Debug.Log($"[RosterProof] {nation}-{id} size={size} pixels={visible} margins={x0},{size-1-y1},{size-1-x1},{y0}");
                Directory.CreateDirectory(Gallery);
                File.WriteAllBytes(Gallery+nation+"-"+id+".png",image.EncodeToPNG());
            }
            finally
            {
                foreach(var snapshot in fixedMeshes)snapshot.Dispose();
                camera.targetTexture=null;
                RenderTexture.active=was;
                RenderTexture.ReleaseTemporary(previous);
                Object.DestroyImmediate(image);
                Object.DestroyImmediate(go);
            }
        }

        public void Foot(NationalInfantry profile)
        {
            var entry=profile.unit;
            int r=profile.role;
            var name=NationalInfantry.Profession(r);
            Matrix4x4 scale=Matrix4x4.Scale(Vector3.one*kit.soldierScale);
            void Render(Camera c,Vector4 motion,bool armed)
            {
                var block=new MaterialPropertyBlock();
                block.SetFloat("_UseVAT",1);
                block.SetColor("_Team",team);
                block.SetVectorArray("_Motion",new[]{motion});
                block.SetVectorArray("_Combat",new[]{Vector4.zero});
                block.SetVectorArray("_Stride",new[]{Vector4.zero});
                for(int i=0;i<(armed?2:1);i++)
                {
                    block.SetFloat("_FieldGear",entry.GearAt(i)?1:0);
                    Graphics.DrawMeshInstanced(entry.bakedBaseMesh,i,entry.MaterialFor(i),
                        new[]{scale},1,block,ShadowCastingMode.Off,false,Layer,c,LightProbeUsage.Off);
                }
                if(armed&&r==2&&motion.w==1&&motion.z>.065f&&motion.z<.67f)
                {
                    var bow=Resources.Load<ArcherEquipment>("Siege/ArcherEquipment");
                    var tail=entry.Contact(motion.z,false);
                    var axis=(entry.Contact(motion.z,true)-tail).normalized;
                    block.Clear();
                    block.SetFloat("_Gear",3);
                    var shaft=scale*Matrix4x4.TRS(tail,Quaternion.LookRotation(axis),Vector3.one);
                    Graphics.DrawMeshInstanced(bow.arrow,0,bow.material,new[]{shaft},1,block,ShadowCastingMode.Off,
                        false,Layer,c,LightProbeUsage.Off);
                }
            }
            var idle=new Vector4(.29f,0,0,-1);
            var fight=new Vector4(.29f,0,r==2?.633f:.51f,1);
            Take(name+"-front",new Vector3(0,r==1?1.085f:.844f,0),r==1?-14:10,5,r==1?2.55f:2.02f,c=>Render(c,idle,true));
            Take(name+"-face",new Vector3(0,r==1?1.366f:r==0?1.253f:1.295f,.04f),14,4,.716f,c=>Render(c,idle,false),portrait:.501f);
            Take(name+"-action",new Vector3(0,.843f,r==1?.73f:.26f),r==2?65:61,8,r==1?3.43f:2.36f,c=>Render(c,fight,true),r==0?.184f:r==1?.076f:-.04f);
        }
        public void Dispose(){EditorSceneManager.ClosePreviewScene(scene);}
    }

    static void CaptureLeader(int n,bool escort)
    {
        using var stage=new PortraitStage(n);
        var source=escort ? RiderRig(n) : InstalledRig(n);
        var gear=stage.kit;
        var catalog=Asset<ExternalModelCatalog>(Catalog);
        var actor=stage.Add(Object.Instantiate(source.gameObject)).GetComponent<MountedBodyRig>();
        var mount=stage.Add(Object.Instantiate(catalog.warhorsePrefab)).GetComponent<MountedWarhorseRig>();
        mount.Bind(stage.team,1,escort?0:1);
        mount.gameObject.SetActive(false);
        actor.Bind(stage.team);
        actor.FootGroundY=0;
        float scale=gear.RiderStature*catalog.cavalryScale;
        using var cloth=escort?null:new CloakProof(actor.cloakSurface);
        var cape=escort?null:stage.Prop("大氅",cloth.mesh,gear.armor?gear.armor:Resources.Load<Material>("Siege/RiderMetal"));
        var shaft=stage.Prop("马枪",gear.marshalLance,gear.marshalLanceMaterial);
        void Pose(Matrix4x4 weapon,float speed)
        {
            void Place(Transform obj,Matrix4x4 m)
            {
                obj.SetPositionAndRotation(m.GetColumn(3),m.rotation);
                obj.localScale=m.lossyScale;
            }
            Place(shaft,weapon);
            if(!escort)
            {
                Place(cape,actor.Torso);
                cloth.Settle(actor.Torso,gear,speed);
            }
        }
        var root=Matrix4x4.TRS(Vector3.up*(actor.FootHeight*scale),Quaternion.identity,Vector3.one*scale);
        Pose(actor.FootPose(root,0,0,0,0,0,1,1,0),0);
        if(!escort)
        {
            stage.Take("Marshal-front",new Vector3(0,.865f,.10f),11,6,2.08f);
            shaft.gameObject.SetActive(false);
            stage.Take("Marshal-face",actor.head.position+new Vector3(0,.02f,0),14,4,.80f,portrait:.569f);
            shaft.gameObject.SetActive(true);
            Pose(actor.FootPose(root,1.4f,1,.91f,0,0,1,1,0),1.1f);
            stage.Take("Marshal-action",new Vector3(0,.75f,.55f),60,9,4.15f,offset:.289f);
        }
        mount.gameObject.SetActive(true);
        for(int i=0;i<42;i++)
        {
            mount.Pose(new Vector3(0,0,2.5f*(i-41)/30f),0,0,scale,i/30f,1/30f,2.5f,.77f,0,0,gear.horseHeave);
            var frame=mount.SeatedPose(.77f,0,.22f);
            actor.Stirrups(frame,mount.LeftAnkle,mount.RightAnkle);
            var pose=new MountedLancePose(0,.77f,.22f,mount.Breath,Vector4.zero);
            var grip=actor.Pose(frame,in pose,mount.Beat*.77f,0);
            if(i==41)Pose(frame*Matrix4x4.TRS(grip,pose.Shaft,Vector3.one),2.5f);
        }
        var reins=new Material(Shader.Find("Sprites/Default"));
        try
        {
            for(int side=-1;side<=1;side+=2)
            {
                var curve=new MountedBodyRig.ReinCurve(mount,actor,side,0,scale);
                var line=stage.Add(new GameObject("马缰")).AddComponent<LineRenderer>();
                line.sharedMaterial=reins;
                line.startColor=line.endColor=new Color(.11f,.057f,.031f,1);
                line.positionCount=13;
                line.widthMultiplier=.019f*scale;
                line.useWorldSpace=true;
                for(int j=0;j<=12;j++)line.SetPosition(j,curve.At(j/12f));
            }
            var role=escort?"Cavalry":"Leader";
            stage.Take(role+"-front",new Vector3(0,1.09f,.29f),31,8,2.982f,offset:escort?.205f:.08f);
            stage.Take(role+"-action",new Vector3(0,1.115f,.40f),66,9,3.98f,offset:escort?.41f:.35f);
            shaft.gameObject.SetActive(false);
            stage.Take(role+"-face",actor.head.position+new Vector3(0,.018f,0),18,4,.80f,portrait:.576f);
        }
        finally{Object.DestroyImmediate(reins);}
    }

    static void GenerateUniforms(bool requireComplete)
    {
        int bodies=0,horses=0;
        for(int n=0;n<4;n++)
        {
            CaptureLeader(n,false);
            bodies++;
            if(requireComplete||File.Exists(RiderArt(n)+"Rider.prefab"))
            {
                CaptureLeader(n,true);
                horses++;
            }
            for(int r=0;r<3;r++)
            {
                var profile=Resources.Load<NationalInfantry>(NationalInfantry.Resource+NationalInfantry.Key(n,r));
                if(!requireComplete&&!profile)continue;
                Check(profile,"Missing "+NationalInfantry.Key(n,r));
                profile.Require(n,r);
                using var stage=new PortraitStage(n);
                stage.Foot(profile);
                bodies++;
            }
        }
        Debug.Log($"[RosterProof] bodies={bodies} cavalry={horses}");
    }

    [MenuItem("Fenghuo/角色/导出四国军容对照")]
    public static void ExportUniforms()=>GenerateUniforms(true);
    public static void PreviewUniforms()=>GenerateUniforms(false);
}
