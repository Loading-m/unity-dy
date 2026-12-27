using UnityEngine;
using UnityEngine.SceneManagement;
using Fenghuo.Game.Network;
using Fenghuo.Game.Battle;

namespace Fenghuo.Game.SceneBuilder
{
    /// <summary>Only scenery changes. Keep the battle, camera, unit IDs and live link in Yunjin.</summary>
    public sealed class BattlefieldScenes : MonoBehaviour
    {
        public static readonly string[] Names={"Qinglan","YunjinPass","Sanyin","Wangqi"};
        public static string AssetPath(string name)=>"Assets/Maps/"+name+".unity";
        readonly GameObject[] layers=new GameObject[4];
        // The persistent gate and cloth can render before their scenery
        // finishes streaming. Reveal the field only once the set is ready.
        public bool SceneryReady=>layers[0]&&layers[1]&&layers[2]&&layers[3];
        GameObject fortress;
        readonly Transform[] screens=new Transform[3];
        readonly float[] swings=new float[3];
        public const float PalaceBay=44.85f*.828f/11;
        public static string PortalName(int index)=>index switch {0=>"LeftScreen",1=>"HallScreen",_=>"RightScreen"};
        public static Vector3 PortalHinge(int index)=>new Vector3((index-1.5f)*PalaceBay,2.67f,103.962f);
        public void OpenScreen(int index,float phase){
            swings[index]=Mathf.Clamp01(phase);
            if(screens[index])screens[index].localRotation=Quaternion.AngleAxis(-87*swings[index],Vector3.up);
        }
        Renderer nameBoard;
        readonly Transform[] camps=new Transform[CampSite.Layout.Length];
        readonly GameObject[] tablets=new GameObject[3];
        readonly Renderer[][] canopies=new Renderer[CampSite.Layout.Length][];
        readonly float[] canopyFade=new float[CampSite.Layout.Length];
        static readonly int Occlusion=Shader.PropertyToID("_Cutaway");
        static readonly int Door=Shader.PropertyToID("_Door");
        // Shared only while a real doorway is active. Plain fields and
        // score-mode camps should never tint a fighter at the same position.
        static readonly int DoorShade=Shader.PropertyToID("_CampDoorShade");
        readonly Vector4[] shadowDoors=new Vector4[3];
        readonly float[] opening=new float[3],linger=new float[3];
        LegionFormationSystem army;
        bool stationary,campMuster;
        MaterialPropertyBlock properties;
        // The active tents face south. These are curtain positions, not
        // obstacle centres. Keep them aligned with the muster path in XZ.
        static Vector4 Threshold(int lane,float lift){
            float x=CampSite.All[lane].center.x+(lane==0?0:-.15f);
            float z=lane==0?43.67f:lane==1?42.10f:42.76f;
            return new Vector4(x,z,lane,lift);
        }

        // Called while a rider moves from the tent to the waiting horse.
        // Repeated requests extend the open interval without restarting it.
        public void HoldTent(int lane){
            // Bridge the short pause between consecutive files as well
            // as the time taken by a shield or quiver to clear the flap.
            if(campMuster&&(uint)lane<3)linger[lane]=.58f;
        }
        void ApplyCanvas(int i){
            var pieces=canopies[i];
            if(pieces==null||pieces.Length==0)return;
            float lift=i<3?Mathf.SmoothStep(0,1,opening[i]):0;
            properties??=new MaterialPropertyBlock();
            properties.SetFloat(Occlusion,canopyFade[i]);
            Vector4 mouth=lift>0?Threshold(i,lift):Vector4.zero;
            properties.SetVector(Door,mouth);
            if(i<3 && shadowDoors[i]!=mouth){
                shadowDoors[i]=mouth;
                Shader.SetGlobalVectorArray(DoorShade,shadowDoors);
            }
            foreach(var piece in pieces)piece.SetPropertyBlock(lift>0||canopyFade[i]>0?properties:null);
        }
        void LateUpdate(){
            if(!campMuster||stationary)return;
            if(!army)army=GetComponent<LegionFormationSystem>();
            float dt=Mathf.Min(.08f,Time.deltaTime);
            for(int i=0;i<3;i++){
                if(army&&army.TentExit(i)>0)HoldTent(i);
                bool occupied=linger[i]>0;
                linger[i]=Mathf.Max(0,linger[i]-dt);
                float phase=Mathf.MoveTowards(opening[i],occupied?1:0,dt*(occupied?4.24f:1.72f));
                if(opening[i]==phase)continue;
                opening[i]=phase;
                ApplyCanvas(i);
            }
        }
        CameraRig.PortraitCameraRig rig;
        bool usingCartRoad;
        Font tabletFont;
        Material tabletInk;
        Font TabletFont=>tabletFont?tabletFont:(tabletFont=Font.CreateDynamicFontFromOSFont(
            new[]{"Songti SC","STSong","PingFang SC","Microsoft YaHei"},96));
        // Font.material is the GUI shader, which ignores the scene depth buffer.
        // Share a separate depth-tested material only between the four tablets.
        Material TabletInk {
            get {
                if(tabletInk)return tabletInk;
                var shader=Resources.Load<Shader>("Siege/TabletLetter");
                if(!shader||!shader.isSupported)return TabletFont.material;
                tabletInk=new Material(shader){mainTexture=TabletFont.material.mainTexture,name="匾额金字"};
                Font.textureRebuilt+=RefreshInk;
                return tabletInk;
            }
        }
        void RefreshInk(Font font){
            if(tabletInk&&font==tabletFont)tabletInk.mainTexture=font.material.mainTexture;
        }
        // The order number is stable even when the camera looks back at the gate.
        public static string CampName(int lane)=>lane switch{1=>"中军大营",2=>"左营",3=>"右营",_=>"三印台"};

        void InscribeCamps(Transform court)
        {
            // The wood inset in battlefields.py is at .638 m. Lay the letters
            // just above the wood, within the gilt rim. No raised colliders.
            for(int lane=1;lane<=3;lane++){
                string name=CampName(lane);
                var tablet=tablets[lane-1]=new GameObject(name);
                tablet.transform.SetParent(court,false);
                // Compensate for the downward offset of CJK glyphs within the em box.
                tablet.transform.localPosition=new Vector3(lane==2?-15:lane==3?15:0,.649f,Seals+.19f);
                tablet.transform.localRotation=Quaternion.Euler(90,0,0);
                tablet.transform.localScale=new Vector3(1,lane==1?1.34f:1.09f,1);
                var letters=tablet.AddComponent<TextMesh>();
                letters.font=TabletFont;
                letters.GetComponent<MeshRenderer>().sharedMaterial=TabletInk;
                letters.fontStyle=FontStyle.Bold;
                letters.characterSize=lane==1?.073f:.092f;
                letters.fontSize=96;
                letters.anchor=TextAnchor.MiddleCenter;
                letters.alignment=TextAlignment.Center;
                letters.color=new Color32(239,207,142,255);
                letters.text=lane==1?name:name.Insert(1," ");
            }
        }
        void FaceTablet(Camera view){
            if(!view.CompareTag("MainCamera"))return;
            if(nameBoard)nameBoard.enabled=view.transform.position.z<10.98f;
            if(usingCartRoad)return;
            if(!rig)rig=GetComponent<CameraRig.PortraitCameraRig>();
            if(!rig)return;
            Vector3 eye=view.transform.position,aim=rig.SightPoint;
            Vector2 origin=new(eye.x,eye.z),line=new(aim.x-eye.x,aim.z-eye.z);
            for(int i=0;i<camps.Length;i++){
                if(!camps[i]||canopies[i]==null)continue;
                var site=CampSite.Layout[i];
                float t=Mathf.Clamp01(Vector2.Dot(site.center-origin,line)/Mathf.Max(.0001f,line.sqrMagnitude));
                // Cut back the canvas only when it would actually hide the
                // tracked unit. The contact edge and cast shadows remain visible.
                bool blocked=t<.96f&&site.Contains(origin+line*t,-.69f*site.scale)
                    &&Mathf.Lerp(eye.y,aim.y,t)<site.ceiling;
                float faded=Mathf.MoveTowards(canopyFade[i],blocked?.9f:0,Time.unscaledDeltaTime*4.25f);
                if(faded==canopyFade[i])continue;
                canopyFade[i]=faded;
                ApplyCanvas(i);
            }
        }
        string id;
        int current=1;
        public static int Resolve(UnityBattleSnapshot snap,int previous){
            if(!snap.Campaign)return 3;
            if(snap.strongholds!=null)foreach(var h in snap.strongholds){
                if(h.status=="Active")return Mathf.Clamp(h.stageOrder,1,4);
                if(snap.settled&&h.id=="wangqitai"&&h.status=="Breached")return 4;
            }
            return previous;
        }
        // Stationing is absolute. All four Blender scenes share the same level road alignment.
        public const float Ferry=-45, Gate=5, Seals=34, Royal=88, Flag=95.56f;
        // Keep these bounds in sync with battlefields.py. Each actual hoof
        // samples its own contact point; the camera/active scene can be elsewhere.
        public static float DustYield(Vector3 p){
            float x=Mathf.Abs(p.x),z=p.z;
            if(p.y>1.05f||p.y<.34f||z<=-31||z>=95.8f)return 0;
            if(z<11.5f)return x>15.55f?0:Mathf.SmoothStep(0,.82f,Mathf.Min(z+31,11.5f-z)*1.5f);
            if(z<=19||x>26.5f)return 0;
            float seal=Mathf.Max(Mathf.Abs(z-Seals),Mathf.Min(x,Mathf.Abs(x-15)))-3;
            float stone=Mathf.Max(Mathf.Abs(z-Flag)-.74f,x-.89f);
            return Mathf.SmoothStep(0,z>57.86f?.72f:1,Mathf.Min(Mathf.Min(seal,stone),z-19)*1.86f);
        }
        public static float Front(int order)=>order switch{1=>Ferry,2=>Gate,3=>Seals,_=>Royal};
        void Awake(){
            fortress=GameObject.Find("Pass");
            // Do not flash the old parade square while the four sections stream in.
            if(fortress&&Application.CanStreamedLevelBeLoaded(AssetPath(Names[1])))fortress.SetActive(false);
            SceneManager.sceneLoaded+=OnLoaded;
            Camera.onPreCull+=FaceTablet;
            foreach(string name in Names){
                string path=AssetPath(name);
                var opened=SceneManager.GetSceneByPath(path);
                if(opened.isLoaded)OnLoaded(opened,LoadSceneMode.Additive);
                else if(Application.CanStreamedLevelBeLoaded(path))SceneManager.LoadSceneAsync(path,LoadSceneMode.Additive);
                else Debug.LogError("[Field] Missing from build "+path);
            }
        }
        void OnDestroy(){
            System.Array.Clear(shadowDoors,0,3);
            Shader.SetGlobalVectorArray(DoorShade,shadowDoors);
            SceneManager.sceneLoaded-=OnLoaded;
            Camera.onPreCull-=FaceTablet;
            Font.textureRebuilt-=RefreshInk;
            if(tabletInk)Destroy(tabletInk);
            if(tabletFont)Destroy(tabletFont);
        }
        void OnLoaded(Scene scene, LoadSceneMode mode){
            int index=System.Array.IndexOf(Names,scene.name);
            if(index<0)return;
            foreach(var root in scene.GetRootGameObjects())if(root.name==scene.name){
                layers[index]=root;
                if(index==3){
                    for(int k=0;k<screens.Length;k++){
                        screens[k]=root.transform.Find(PortalName(k));
                        if(!screens[k])Debug.LogError("[Field] Missing palace screen "+k);
                        OpenScreen(k,swings[k]);
                    }
                }else if(index==1){
                    var plaque=new GameObject("关隘题字");
                    plaque.transform.SetParent(root.transform,false);
                    plaque.transform.localPosition=new Vector3(0,7.35f,11.02f);
                    var letters=plaque.AddComponent<TextMesh>();
                    var face=TabletFont;
                    letters.font=face;
                    nameBoard=letters.GetComponent<MeshRenderer>();
                    nameBoard.sharedMaterial=TabletInk;
                    letters.characterSize=.098f;
                    letters.fontSize=80;
                    letters.anchor=TextAnchor.MiddleCenter;
                    letters.alignment=TextAlignment.Center;
                    letters.color=new Color32(224,204,163,255);
                    letters.text="云 津 关";
                }else if(index==2){
                    InscribeCamps(root.transform);
                    for(int i=0;i<camps.Length;i++){
                        camps[i]=root.transform.Find(CampSite.Layout[i].node);
                        var shell=camps[i]?camps[i].Find("Canopy"):null;
                        if(shell){
                            canopies[i]=shell.GetComponentsInChildren<Renderer>(true);
                            ApplyCanvas(i);
                        }
                        else Debug.LogError("[Field] Missing tent "+CampSite.Layout[i].node);
                    }
                }
                Select();
                return;
            }
            Debug.LogError("[Field] Missing environment "+scene.name);
        }
        void Select(){
            // A single uninterrupted route. The additive layers contain only
            // geography and never unload when a stronghold changes hands.
            for(int j=0;j<layers.Length;j++)if(layers[j]&&!layers[j].activeSelf)layers[j].SetActive(true);
            foreach(var tablet in tablets)if(tablet&&tablet.activeSelf==usingCartRoad)
                tablet.SetActive(!usingCartRoad);
            foreach(var camp in camps)if(camp&&camp.gameObject.activeSelf==usingCartRoad)
                camp.gameObject.SetActive(!usingCartRoad);
            if(fortress&&layers[1])fortress.SetActive(false);
        }
        public void Apply(UnityBattleSnapshot snap){
            stationary=snap.settled || snap.phase=="Paused" || !snap.exercise&&snap.waitingForField;
            int next=Resolve(snap,id!=snap.battleId?1:current);
            bool muster=snap.Campaign&&next>=3;
            if(id!=snap.battleId||muster!=campMuster){
                campMuster=muster;
                for(int i=0;i<opening.Length;i++){
                    opening[i]=linger[i]=0;
                    ApplyCanvas(i);
                }
            }
            bool convoy=snap.mode=="DragonEscort";
            if(next==current&&id==snap.battleId&&convoy==usingCartRoad)return;
            usingCartRoad=convoy;
            id=snap.battleId;current=next;
            Select();
            Debug.Log($"[Field] area={next} name={Names[next-1]}");
        }
    }
}
