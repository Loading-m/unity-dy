using System.Collections.Generic;
using UnityEngine;
using Fenghuo.Game.Core;
using Settings = Fenghuo.Game.Core.BattleSettings;
using static UnityEngine.Mathf;

namespace Fenghuo.Game.Presentation
{
    // Both the standard bearer and escort ride real skinned bodies. The only
    // shared instanced geometry here is the faction banner, also used by forts.
    sealed class MountedLegion
    {
        readonly Mesh pennon;
        readonly Material metal,flag;
        readonly MaterialPropertyBlock properties=new();
        readonly Matrix4x4[] banners=new Matrix4x4[128];
        readonly Dictionary<Mesh,MarshalClothSolver> bindings=new();
        readonly FieldMesh smoke,light;
        readonly ExternalModelCatalog catalog;
        int count;
        bool lanceLogged;

        public MountedLegion(FieldMesh smoke,FieldMesh light)
        {
            this.smoke=smoke;this.light=light;
            var cfg=Settings.Current;
            catalog=cfg.externalModels?cfg.externalModels:ExternalModelCatalog.LoadDefault();
            pennon=cfg.pennon?cfg.pennon:Resources.Load<Mesh>("Siege/Pennon");
            metal=cfg.armor?cfg.armor:Resources.Load<Material>("Siege/RiderMetal");
            flag=new Material(metal);
            flag.SetFloat("_Wind",1);
            flag.SetTexture("_Standards",historic);
        }

        // The four columns of Patina's existing flag texture follow stable
        // team IDs. Only names change; the mesh, cloth and colours do not.
        readonly Texture2D historic=Resources.Load<Texture2D>("Siege/Standards");
        readonly string[] pending=new string[4],printed={"齐","楚","燕","赵"};
        Font lettering;
        RenderTexture titles;

        public string StandardAt(int slot)=>printed[slot];
        public bool SetStandards(Network.UnityNationState[] nations){
            if(nations==null||nations.Length!=4)return false;
            int mask=0;
            foreach(var n in nations){
                int slot=n?.id switch{"Qi"=>0,"Chu"=>1,"Yan"=>2,"Zhao"=>3,_=>-1};
                if(slot<0||string.IsNullOrEmpty(n.shortName)||n.shortName.Length>2)return false;
                pending[slot]=n.shortName;
                mask|=1<<slot;
            }
            if(mask!=15)return false;
            bool changed=false;
            for(int i=0;i<4;i++)if(pending[i]!=printed[i])changed=true;
            if(!changed&&(!titles||titles.IsCreated()))return false;
            if(pending[0]=="齐"&&pending[1]=="楚"&&pending[2]=="燕"&&pending[3]=="赵")
                flag.SetTexture("_Standards",historic);
            else if(DrawTitles())flag.SetTexture("_Standards",titles);
            else{
                // A missing system font must not identify a different army.
                flag.SetTexture("_Standards",Texture2D.blackTexture);
                Debug.LogWarning("[Standards] 无法写入阵营文字，暂用纯色军旗");
            }
            pending.CopyTo(printed,0);
            return changed;
        }

        bool DrawTitles(){
            const int size=166, tile=256;
            if(!lettering)lettering=Font.CreateDynamicFontFromOSFont(
                new[]{"PingFang SC","Heiti SC","Microsoft YaHei","Noto Sans CJK SC"},size);
            if(!lettering||!lettering.material)return false;
            string all=string.Concat(pending);
            lettering.RequestCharactersInTexture(all,size,FontStyle.Bold);
            var glyphs=new CharacterInfo[all.Length];
            for(int i=0;i<all.Length;i++)
                if(!lettering.GetCharacterInfo(all[i],out glyphs[i],size,FontStyle.Bold))return false;
            if(!titles)titles=new RenderTexture(tile*4,tile,0,RenderTextureFormat.ARGB32,RenderTextureReadWrite.Linear){
                name="军旗阵营字",filterMode=FilterMode.Trilinear,wrapMode=TextureWrapMode.Clamp,
                useMipMap=true,autoGenerateMips=true,hideFlags=HideFlags.HideAndDontSave
            };
            if(!titles.IsCreated()&&!titles.Create())return false;
            var previous=RenderTexture.active;
            GL.PushMatrix();
            try{
                RenderTexture.active=titles;
                GL.Clear(false,true,Color.black);
                GL.LoadPixelMatrix(0,tile*4,0,tile);
                if(!lettering.material.SetPass(0))return false;
                GL.Begin(GL.QUADS);
                GL.Color(Color.white);
                int k=0;
                for(int i=0;i<4;i++){
                    bool pair=pending[i].Length==2;
                    for(int j=0;j<pending[i].Length;j++){
                        var g=glyphs[k++];
                        float centre=tile*(i+.5f)+(pair?(j==0?-58:58):0);
                        float half=pair?54:108;
                        float h=half*Clamp((float)g.glyphHeight/Max(1,g.glyphWidth),.8f,1.17f);
                        Vertex(g.uvBottomLeft,centre-half,128-h);
                        Vertex(g.uvBottomRight,centre+half,128-h);
                        Vertex(g.uvTopRight,centre+half,128+h);
                        Vertex(g.uvTopLeft,centre-half,128+h);
                    }
                }
                GL.End();
                return true;
            }finally{
                GL.PopMatrix();
                RenderTexture.active=previous;
            }
            static void Vertex(Vector2 uv,float x,float y){
                GL.TexCoord2(uv.x,uv.y);
                GL.Vertex3(x,y,0);
            }
        }

        public ExternalModelCatalog ExternalCatalog=>Settings.Current.externalModels?Settings.Current.externalModels:catalog;
        public Vector3 LanceBase {get;private set;}
        public Vector3 LanceTip {get;private set;}
        static Vector3 V(float right,float height,float forward)=>new(right,height,forward);
        static Matrix4x4 Bone(Vector3 offset,float pitch=0,float yaw=0,float roll=0)=>
            Matrix4x4.TRS(offset,Quaternion.Euler(pitch,yaw,roll),Vector3.one);

        void DrawCloak(SiegeDirector.Rider owner,float ground,float dt)
        {
            var body=owner.saddleBody.cloakSurface;
            if(!Settings.Current.marshalCloth||!body){owner.ReleaseCloak();return;}
            if(owner.cloak==null||owner.cloakBody!=body){
                owner.ReleaseCloak();
                if(!bindings.TryGetValue(body,out var source))
                    bindings.Add(body,source=MarshalCloak.Bind(body));
                owner.cloakBody=body;
                owner.cloak=new MarshalCloak(source);
            }
            owner.cloak.Draw(owner.saddleBody.Torso,dt,owner.velocity.magnitude,ground,owner.faction,metal,departure:owner.saddleBody.Departure);
        }

        void Reins(MountedWarhorseRig horse,MountedBodyRig body,float fall,float size)
        {
            for(int side=-1;side<=1;side+=2){
                var trace=new MountedBodyRig.ReinCurve(horse,body,side,fall,size);
                DrawRein(in trace,size,1);
            }
        }

        void DrawRein(in MountedBodyRig.ReinCurve trace,float size,float alpha)
        {
            var prev=trace.bit;
            var leather=new Color(.115f,.044f,.024f,alpha);
            var braid=new Color(.86f,.52f,.19f,alpha);
            for(int j=1;j<=10;j++){
                var p=trace.At(j*.1f);
                smoke.Line(prev,p,(j==1?.029f:.019f)*size,leather);
                if(j==1||j==8)smoke.Line(prev,Vector3.Lerp(prev,p,.28f),.031f*size,braid);
                prev=p;
            }
        }

        // Report only the first actual draw of each country/role/pose in a
        // battle. A skin bound to a hidden, queued rider has not arrived yet.
        uint reported;
        internal void ResetRigTrace()=>reported=0;
        void TraceRig(SiegeDirector.Rider r,bool riding)
        {
            if(r.traceBody==null||!r.saddleBody.gameObject.activeInHierarchy)return;
            int role=r.palaceOfficer?3:r.commander?2:r.escort?1:0;
            uint bit=1u<<(r.faction+4*role+(riding?16:0));
            if((reported&bit)!=0)return;
            var skin=r.saddleBody.GetComponentInChildren<SkinnedMeshRenderer>();
            if(!skin||!skin.enabled||!skin.sharedMesh)return;
            reported|=bit;
            var nation=r.faction switch {0=>"Qi",1=>"Chu",2=>"Yan",_=>"Zhao"};
            string roleName=role switch {0=>"cavalry",1=>"escort",2=>"marshal",_=>"palace"};
            string horse=r.horse?r.horse.name.Replace("(Clone)",""):"none";
            var outfit=string.IsNullOrEmpty(r.saddleBody.outfitId)?r.traceBody:r.saddleBody.outfitId;
            Debug.Log($"[RiderDraw] seated={r.traceBody} faction={r.faction} serial={r.serial} horse={horse} commander={r.commander} nation={nation} role={roleName} body={outfit} mesh={skin.sharedMesh.name} vertexCount={skin.sharedMesh.vertexCount} pose={(riding?"mounted":"foot")}");
        }

        public void Horse(Vector3 at,float yaw,float clock,float run,float rear,float thrust,
                          bool standard,bool commander,int index,int quality,float fall,float lean=0,
                          SiegeDirector.Rider owner=null,float dt=0)
        {
            var gear=Settings.Current;
            float size=owner.MountScale;
            var horse=owner.horse;
            var model=owner.saddleBody;
            if(size<.0001f){
                horse.gameObject.SetActive(false);
                model.gameObject.SetActive(false);
                LanceBase=LanceTip=Vector3.zero;
                return;
            }
            bool live=owner.hp>0&&fall<=0;
            float speed=!live?0:owner.sally?Min(5.1f,gear.chargeSpeed)*run:owner.velocity.magnitude;
            horse.Pose(at,yaw,lean,size,clock,dt,speed,run,rear,fall,gear.horseHeave);
            float beat=horse.Beat;
            var rest=horse.Saddle;
            var rider=live?horse.SeatedPose(run,rear,thrust):rest;
            var footing=Matrix4x4.TRS(at,Quaternion.Euler(0,yaw,0),Vector3.one*size);
            if(fall>0)rider=footing*Bone(V(-1.12f*fall,horse.PelvisHeight*(1-fall)+.247f*fall,horse.SeatDepth),
                 -87*fall,-32*fall,19*fall);
            var art=live?owner.art:Vector4.zero;
            var pose=new MountedLancePose(index,live?run:0,live?thrust:0,live?horse.Breath:0,art);
            model.Stirrups(fall>0?footing*Bone(V(0,horse.PelvisHeight,horse.SeatDepth)):rider,
                fall>0?footing.MultiplyPoint3x4(horse.leftAnkle):horse.LeftAnkle,
                fall>0?footing.MultiplyPoint3x4(horse.rightAnkle):horse.RightAnkle);
            var grip=model.Pose(rider,in pose,beat*run,fall);
            owner.wardPose=model.Torso;
            TraceRig(owner,true);
            if(commander&&live)DrawCloak(owner,at.y,dt);
            Reins(horse,model,fall,size);
            var lance=rider*model.MountedWeapon(grip);
            if(fall>.58f)lance=footing*Bone(V(-1.64f,.052f,-.57f),0,-15);
            Graphics.DrawMesh(gear.marshalLance,lance,gear.marshalLanceMaterial,0);
            if(!lanceLogged){
                lanceLogged=true;
                Debug.Log($"[MarshalLance] draw={gear.marshalLance.name} shader={gear.marshalLanceMaterial.shader.name}");
            }
            LanceBase=lance.MultiplyPoint3x4(V(0,0,MountedLancePose.BladeRoot));
            LanceTip=lance.MultiplyPoint3x4(V(0,0,MountedLancePose.BladeTip));
            if(standard&&commander&&live){
                // Small high flag on a separate staff extension. The cloth clears
                // both the rider's head and the opponent's horizontal spear arc.
                var pole=rest*Bone(V(-.27f,.04f,-.36f),-8f-5f*run,-34,6);
                var raised=pole*Bone(V(0,.74f,0));
                smoke.Line(pole.GetColumn(3),raised.GetColumn(3),.034f*size,new Color(.21f,.1f,.038f,1));
                Add(raised*Matrix4x4.Scale(Vector3.one*.40f));
            }
            if(commander&&live&&(!owner.Searing||gear.skillFlame<=0)){
                light.Glow(LanceTip,.95f,new Color(1,.64f,.18f,.83f));
                light.Glow(LanceTip,.31f,new Color(1,1,.72f,.92f));
            }
            smoke.Footprint(at+Vector3.up*.018f,.88f*size,1.64f*size,.78f);
        }

        internal void BareHorse(SiegeDirector.Rider r,float clock,float dt,float fall){
            if(!r.horse)return;
            float k=r.MountScale;
            var at=V(r.pos.x,.63f,r.pos.y);
            r.horse.Pose(at,r.yaw,fall>0?0:r.lean,k,clock,dt,fall>0?0:r.velocity.magnitude,
                fall>0?0:r.run,0,fall,Settings.Current.horseHeave);
            if(r.releasedReins.Active&&r.horse.Departure<1){
                for(int side=-1;side<=1;side+=2){
                    var trace=r.releasedReins.Trace(r.horse,side,r.age,k);
                    DrawRein(in trace,k,1-r.horse.Departure);
                }
            }
            smoke.Footprint(at+Vector3.up*.017f,.84f*k,1.44f*k,.65f*(1-r.horse.Departure));
        }
        internal static Matrix4x4 RestingLance(SiegeDirector.Rider r){
            var at=V(r.pos.x,.63f+.068f*r.MountScale,r.pos.y);
            return Matrix4x4.TRS(at,Quaternion.Euler(0,r.yaw+60,0),Vector3.one*r.MountScale);
        }
        internal void FootActor(SiegeDirector.Rider r,float dt,float grade=.63f,bool onSteps=false){
            if(!r.saddleBody)return;
            var settings=Settings.Current;
            var model=r.saddleBody;
            model.FootGroundY=grade;
            model.PalaceSteps=onSteps;
            var grip=model.FootCombatPose(r.footFrame,r.stride,r.footSpeed,r.thrust,r.crouch,r.drop,r.off,r.side,r.hit,r.shortGrip);
            // Render and sweep exactly the same blade, even with both hands forward.
            var lance=model.PlaceSpear(grip,r.shortGrip);
            if(r.seat==SiegeDirector.SeatState.Settling){
                var rest=RestingLance(r);
                float drop=model.Departure;
                lance=Matrix4x4.TRS(Vector3.Lerp(lance.GetColumn(3),rest.GetColumn(3),drop),
                    Quaternion.Slerp(lance.rotation,rest.rotation,drop),Vector3.one*r.MountScale);
            }
            r.wardPose=model.Torso;
            TraceRig(r,false);
            if(r.commander&&(r.hp>0||r.Changing)&&r.drop<.35f)DrawCloak(r,grade,dt);
            Graphics.DrawMesh(settings.marshalLance,lance,settings.marshalLanceMaterial,0);
            LanceBase=lance.MultiplyPoint3x4(V(0,0,MountedLancePose.BladeRoot));
            LanceTip=lance.MultiplyPoint3x4(V(0,0,MountedLancePose.BladeTip));
            if(r.commander&&r.OnFoot&&r.hp>0&&(!r.Searing||settings.skillFlame<=0))
                light.Glow(LanceTip,.33f,new Color(1,.72f,.18f,.72f));
            var at=r.footFrame.GetColumn(3);
            smoke.Footprint(V(at.x,grade+.015f,at.z),.43f*r.MountScale,(.56f+.41f*r.drop)*r.MountScale,.68f);
        }
        void Add(Matrix4x4 matrix){
            if(count==banners.Length)Flush();
            banners[count++]=matrix;
        }
        public void Standard(Matrix4x4 pose,int faction,float grounded){
            SetGroup(faction);
            properties.SetFloat("_Grounded",grounded);
            Add(pose);Flush();
            properties.SetFloat("_Grounded",0);
        }
        public void Standard(Vector3 p,float yaw,float scale)=>
            Add(Matrix4x4.TRS(p,Quaternion.Euler(0,yaw,3),Vector3.one*scale));
        public void SetGroup(int faction,bool white=false){
            properties.SetColor("_Team",Settings.Current.Team(faction));
            properties.SetFloat("_Faction",faction);
            properties.SetFloat("_PairedTitle",printed[faction].Length==2?1f:0f);
        }
        void Flush(){
            if(count>0)Graphics.DrawMeshInstanced(pennon,0,flag,banners,count,properties);
            count=0;
        }
        public void Draw(int faction,bool white=false){SetGroup(faction,white);Flush();}
        public void Dispose(){
            bindings.Clear();Object.Destroy(flag);
            if(titles){titles.Release();Object.Destroy(titles);}
            if(lettering)Object.Destroy(lettering);
        }
    }
}
