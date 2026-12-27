using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Fenghuo.Game.Core;
using Fenghuo.Game.Battle;
using Object=UnityEngine.Object;
using Entry=Fenghuo.Game.Core.ExternalModelCatalog.VatUnitEntry;

// The source remains wearable in Blender. Bake bodies and the independent props in
// the same pose, with different submeshes so they never share the wrong texture.
public static class FieldArmyInstaller {
    const string Folder="Assets/Art/FieldArmy/";
    const string Gear=Folder+"Vanguard/";
    static readonly string[] Names={"Blade","Pike","Bow"};
    static readonly string[] motions={"_VatIdle","_VatRun","_VatAttack","_VatDeath","_VatRam","_VatHold"};
    static T Store<T>(T obj,string path) where T:Object {
        var old=AssetDatabase.LoadAssetAtPath<T>(path);
        if(!old){AssetDatabase.CreateAsset(obj,path);return obj;}
        EditorUtility.CopySerialized(obj,old);EditorUtility.SetDirty(old);Object.DestroyImmediate(obj);
        // A split VAT may have new UV indices even if the topology is identical.
        // Do not keep the old Metal mesh resident when an editor rebake is previewed.
        if(old is Mesh&&path.StartsWith("Assets/Art/NationalArmy/",StringComparison.Ordinal)){
            AssetDatabase.SaveAssetIfDirty(old);
            Resources.UnloadAsset(old);
            return AssetDatabase.LoadAssetAtPath<T>(path);
        }
        return old;
    }
    static void Copy(string source,string target){
        Directory.CreateDirectory(Path.GetDirectoryName(target));
        if(!File.Exists(source))throw new FileNotFoundException(source);
        File.Copy(source,target,true);
    }
    static Texture2D Tex(string path,bool metal,bool atlas){
        var imp=(TextureImporter)AssetImporter.GetAtPath(path);
        imp.sRGBTexture=!metal;imp.alphaIsTransparency=false;
        imp.mipmapEnabled=!atlas;imp.maxTextureSize=2048;imp.wrapMode=TextureWrapMode.Clamp;
        imp.textureCompression=atlas?TextureImporterCompression.Uncompressed:TextureImporterCompression.CompressedHQ;
        imp.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }
    class Piece {
        public Vector3[] v,n;
        public Vector2[] uv;
        public int[] tris;
        public Func<FootPoseBaker.Pose,Matrix4x4> transform;
        public bool bend;
        public Piece(Mesh m,Func<FootPoseBaker.Pose,Matrix4x4> map=null,bool bow=false){
            v=m.vertices;n=m.normals;uv=m.uv;tris=m.triangles;transform=map;bend=bow;
        }
    }
    static Texture2D Frames(string file,Color[] pix,int w,int h){
        var tex=new Texture2D(w,h,TextureFormat.RGBAHalf,false,true){name=Path.GetFileNameWithoutExtension(file),
            filterMode=FilterMode.Point,wrapMode=TextureWrapMode.Clamp,anisoLevel=0};
        tex.SetPixels(pix);tex.Apply(false,true);return Store(tex,file);
    }
    // Append four recoil takes, the shield lift and four travel cycles.
    // Keep all original clip offsets, gear layout and attack contacts stable.
    const int HitFrames=12, HitTakes=4, GuardFrames=6, SaluteFrames=40;
    internal static Entry Bake(int role,GameObject human,string path,ArcherEquipment kit,Entry current=null,NationalInfantry national=null){
        string label=national?national.batch:Names[role];
        if(national&&current!=null)throw new InvalidOperationException("National recipes are always baked from their own rig.");
        var solver=new FootPoseBaker(human,role);
        var skin=human.GetComponentsInChildren<SkinnedMeshRenderer>(true).Single();
        Mesh src=skin.sharedMesh;
        var parts=new List<Piece>{new(src)};
        if(role==0){
            parts.Add(new(AssetDatabase.LoadAssetAtPath<Mesh>(Gear+"SaberMesh.asset"),p=>p.weapon));
            parts.Add(new(AssetDatabase.LoadAssetAtPath<Mesh>(Gear+"ShieldMesh.asset"),p=>p.shield));
        }else if(role==1)parts.Add(new(AssetDatabase.LoadAssetAtPath<Mesh>(Gear+"PikeMesh.asset"),p=>p.weapon));
        else{
            parts.Add(new(kit.bow,p=>p.bow,true));parts.Add(new(kit.quiver,p=>p.quiver));
            parts.Add(new(kit.stringSegment,p=>p.stringTop));parts.Add(new(kit.stringSegment,p=>p.stringBottom));
        }
        int size=parts.Sum(s=>s.v.Length),w=2048,rows=(size+w-1)/w;
        int[] frames={16,22,34,20,16,12};
        float[] durations={2.3f,.70f,1.13f,.85f,.76f,1.14f};
        int clips=role==0?6:4,hitStart=frames.Take(clips).Sum();
        int guardStart=hitStart+HitFrames*HitTakes,stepStart=guardStart+(role==0?GuardFrames:0);
        int forms=CombatMotion.ExtraForms(role),formStart=stepStart+4*InfantryGait.StepFrames;
        int saluteStart=formStart+forms*frames[2],total=saluteStart+SaluteFrames,h=total*rows;
        var salute=new Vector4(saluteStart,SaluteFrames,(SaluteFrames-1)/FootPoseBaker.SaluteSeconds,FootPoseBaker.SaluteSeconds);
        var arts=new Vector4(formStart,frames[2],forms,0);
        var handTrace=new Vector3[forms*frames[2]];
        var endTrace=new Vector3[forms*frames[2]];
        var headTrace=new Vector3[(forms+1)*frames[2]];
        var head=solver.Need("Head");
        Vector3 upright=default;
        void SetForms(Entry unit){
            unit.formStart=handTrace;unit.formEnd=endTrace;
            unit.headTrace=headTrace;unit.standingHead=upright;
        }
        var travel=new Vector4(stepStart,InfantryGait.StepFrames,4,0);
        var guard=role==0?new Vector4(guardStart,GuardFrames,0,0):Vector4.zero;
        var recoil=new Vector4(hitStart,HitFrames,HitTakes,1/2.87f);
        if(h>SystemInfo.maxTextureSize)throw new InvalidOperationException("Vertex atlas too tall");
        var pos=new Color[w*h];var norm=national?null:new Color[w*h];
        var packed=national?new byte[w*h*2]:null;
        Vector3[] baseV=new Vector3[size],baseN=new Vector3[size];
        Vector2[] uv=new Vector2[size],id=new Vector2[size];
        var t0=new List<int>();var t1=new List<int>();
        int offset=0;
        for(int p=0;p<parts.Count;p++){
            var piece=parts[p];
            for(int i=0;i<piece.v.Length;i++){
                int j=offset+i;
                uv[j]=piece.uv[i];id[j]=new Vector2((j%w+.5f)/w,j/w);
            }
            foreach(int j in piece.tris)(p==0?t0:t1).Add(offset+j);
            offset+=piece.v.Length;
        }
        var bones=skin.bones;var bind=src.bindposes;var weights=src.boneWeights;
        int repairs=!national||national.batch=="Blade_v01"?solver.RepairBladeHem(skin,weights):0;
        if(repairs>0)Debug.Log($"[FieldArmy] {label} corrected {repairs} hem vertices on the local bake only.");
        var pose=new Matrix4x4[bones.Length];var sections=new Vector4[clips];
        var origin=new Vector3[frames[2]];var tip=new Vector3[frames[2]];
        int frame=0;float hurt=0;
        var bounds=new Bounds(Vector3.up,Vector3.zero);
        int extra=clips+HitTakes+(role==0?1:0);
        // The last clip is visual only. It owns no attack trace, form or contact.
        int last=extra+4+forms;
        for(int c=0;c<=last;c++){
            bool cheer=c==last;
            int form=cheer?0:Mathf.Max(0,c-extra-3);
            bool step=c>=extra&&c<extra+4;
            bool hit=c>=clips&&c<extra;
            int count=cheer?SaluteFrames:form>0?frames[2]:step?InfantryGait.StepFrames:!hit?frames[c]:c==clips+HitTakes?GuardFrames:HitFrames;
            int take=cheer?-1:form>0?2:step?InfantryGait.WalkClip+c-extra:hit?6+c-clips:c;
            if(c<clips)sections[c]=new Vector4(frame,count,count/durations[c],durations[c]);
            for(int i=0;i<count;i++,frame++){
                float u=(float)i/(count-((take==2||take==3||hit||cheer)?1:0));
                var sample=cheer?solver.VictoryCrowd(u):solver.Sample(take,u,form);
                if(c==0&&i==0)upright=head.position;
                if(take==2){
                    headTrace[form*frames[2]+i]=head.position;
                    if(form>0){
                        int j=(form-1)*frames[2]+i;
                        handTrace[j]=sample.edgeBase;endTrace[j]=sample.edgeTip;
                    }
                }
                hurt=Mathf.Max(hurt,sample.gripError);
                if(c==2){origin[i]=sample.edgeBase;tip[i]=sample.edgeTip;}
                for(int j=0;j<bones.Length;j++)pose[j]=bones[j].localToWorldMatrix*bind[j];
                int b=0;
                foreach(var part in parts){
                    var matrix=part.transform?.Invoke(sample)??Matrix4x4.identity;
                    for(int j=0;j<part.v.Length;j++,b++){
                        var v=part.v[j];var n=part.n[j];Vector3 point=default,normal=default;
                        if(part.transform==null){
                            var a=weights[j];
                            void Skin(int k,float f){
                                if(f<=0)return;
                                point+=pose[k].MultiplyPoint3x4(v)*f;
                                normal+=pose[k].MultiplyVector(n)*f;
                            }
                            Skin(a.boneIndex0,a.weight0);Skin(a.boneIndex1,a.weight1);
                            Skin(a.boneIndex2,a.weight2);Skin(a.boneIndex3,a.weight3);
                        }else{
                            if(part.bend){
                                v.x+=v.y*(.125f/.68f);
                                float f=Mathf.Clamp01((Mathf.Abs(v.y)-.16f)/.52f);
                                v.z+=.095f*(1-sample.draw)*f*f;
                            }
                            point=matrix.MultiplyPoint3x4(v);normal=matrix.MultiplyVector(n);
                        }
                        normal.Normalize();bounds.Encapsulate(point);
                        if(frame==0){baseV[b]=point;baseN[b]=normal;}
                        int index=frame*rows*w+b;
                        pos[index]=new Color(point.x,point.y,point.z,1);
                        if(packed==null)norm[index]=new Color(normal.x,normal.y,normal.z,1);
                        else{
                            // Gate and wall work is empty-handed. Both prop matrices
                            // are zero in these two clips; no such surface is drawn.
                            bool emptyHands=(take==4||take==5)&&part.transform!=null;
                            ArmyNormals.Encode(emptyHands?Vector3.up:normal,packed,index*2);
                        }
                    }
                }
            }
        }
        if(frame!=total||!float.IsFinite(bounds.size.x)||bounds.size.magnitude>10||bounds.size.y<1.35f)
            throw new InvalidOperationException(label+" invalid animation bounds "+bounds);
        if(current!=null){
            // Rebuild from the installed FBX without importing sources, rewriting
            // textures/albedo settings, replacing materials or changing the catalog.
            var installed=current.bakedBaseMesh;
            if(!installed||installed.vertexCount!=size||current.subMaterials.Length!=2||
               !current.posTex||!current.normTex||current.posTex.width!=w||
               current.attackStart.Length!=origin.Length||
               tip.Length!=current.attackEnd.Length||origin.Where((v,i)=>(v-current.attackStart[i]).sqrMagnitude>1e-8f||
               (tip[i]-current.attackEnd[i]).sqrMagnitude>1e-8f).Any())
                throw new InvalidDataException(label+" rig has changed. Reinstall the complete army first.");
            var positions=Frames(path+"Positions.asset",pos,w,h);
            var normals=Frames(path+"Normals.asset",norm,w,h);
            if(current.posTex!=positions||current.normTex!=normals)
                throw new InvalidDataException("Wrong installed VAT location "+path);
            var oldBounds=installed.bounds;
            if(!oldBounds.Contains(bounds.min)||!oldBounds.Contains(bounds.max)){
                oldBounds.Encapsulate(bounds);installed.bounds=oldBounds;EditorUtility.SetDirty(installed);
            }
            SetForms(current);
            foreach(var mat in current.subMaterials){
                mat.SetVector("_VatArts",arts);
                mat.SetVector("_VatSalute",salute);
                mat.SetVector("_VatParams",new Vector4(w,h,rows,total));
                mat.SetVector("_VatImpact",recoil);
                mat.SetVector("_VatGuard",guard);
                mat.SetVector("_VatTravel",travel);
                EditorUtility.SetDirty(mat);
            }
            Debug.Log($"[FieldArmy] {label} installed forms={forms} head={upright:F3} recoil={recoil} atlas={w}x{h} grip={hurt:F5}m");
            return current;
        }
        if(national&&(!float.IsFinite(hurt)||hurt>.004f))
            throw new InvalidDataException(label+" weapon grip needs retargeting: "+hurt);
        var mesh=new Mesh{name=label+"Army",indexFormat=IndexFormat.UInt32,vertices=baseV,normals=baseN,uv=uv,uv2=id,subMeshCount=2};
        mesh.SetTriangles(t0,0);mesh.SetTriangles(t1,1);mesh.RecalculateTangents();bounds.Expand(.12f);mesh.bounds=bounds;
        int normalWidth=w;
        if(national){
            ArmyAtlas.Compact(mesh,total,ref w,ref rows,ref pos,ref packed,out normalWidth);
            h=total*rows;
        }
        var e=new Entry{label=label,bodySlots=1,scale=1,bakedBaseMesh=Store(mesh,path+"Combined.asset"),
            posTex=Frames(path+"Positions.asset",pos,w,h),normTex=national?Store(ArmyNormals.Atlas(packed,normalWidth,h),path+"Normals.asset"):Frames(path+"Normals.asset",norm,w,h),
            attackStart=origin,attackEnd=tip,idleClip=sections[0],runClip=sections[1],attackClip=sections[2],deathClip=sections[3]};
        SetForms(e);
        var shader=Shader.Find("Fenghuo/FactionPBR");
        if(!shader||ShaderUtil.ShaderHasError(shader))throw new InvalidOperationException("VAT shader error");
        var mats=new Material[2];
        for(int sub=0;sub<2;sub++){
            bool body=sub==0;
            var mat=new Material(shader){enableInstancing=true,name=label+(body?"Body":"Gear")};
            mat.SetVector("_VatArts",arts);
            mat.SetVector("_VatSalute",salute);
            mat.SetFloat("_SilkRegion",body&&!national?role+1:0);
            mat.SetFloat("_VatOctNormals",national?2:0);
            mat.SetFloat("_UseVAT",1);mat.SetFloat("_FactionTintStrength",body&&!national ? .88f:0);
            mat.SetTexture("_VatPos",e.posTex);mat.SetTexture("_VatNorm",e.normTex);
            mat.SetVector("_VatParams",new Vector4(w,h,rows,total));
            mat.SetVector("_VatImpact",recoil);
            mat.SetVector("_VatGuard",guard);
            mat.SetVector("_VatTravel",travel);
            for(int j=0;j<clips;j++)mat.SetVector(motions[j],sections[j]);
            mat.SetTexture("_MainTex",body?Tex(path+"Albedo.png",false,false):role==2?
                kit.material.GetTexture("_MainTex"):national?AssetDatabase.LoadAssetAtPath<Texture2D>(Gear+"Albedo.png"):Tex(Gear+"Albedo.png",false,true));
            mat.SetFloat("_Metallic",body?.14f:.48f);
            if(body&&national)NationalArmyInstaller.ConfigureSurface(mat,path);
            if(!body){
                mat.SetFloat("_HasMetallicMap",1);mat.SetTexture("_MetallicGlossMap",role==2?
                    kit.material.GetTexture("_MetallicGlossMap"):national?AssetDatabase.LoadAssetAtPath<Texture2D>(Gear+"Metallic.png"):Tex(Gear+"Metallic.png",true,true));
            }
            mats[sub]=Store(mat,path+(body?"Body":"Weapon")+".mat");
        }
        e.vatMaterial=mats[0];e.subMaterials=mats;
        Debug.Log($"[FieldArmy] {label} frames={total} body={t0.Count/3} weapons={t1.Count/3} bones={bones.Length} bounds={bounds} gripError={hurt:F5}m release={origin[22]:F3} atlas={w}x{h}");
        return e;
    }
    [MenuItem("Fenghuo/角色/装配三军与独立武器")]
    public static void Install(){
        if(NationalInfantry.Published)throw new InvalidOperationException("Use NationalArmyInstaller to update a four-country roster.");
        ArcherEquipmentInstaller.Install();
        foreach(var file in new[]{"Saber.fbx","Shield.fbx","Pike.fbx","Albedo.png","Metallic.png"})
            Copy("../AssetsSource/Weapons/Vanguard_v01/"+file,Gear+file);
        foreach(string name in Names)foreach(string file in new[]{name+".fbx","Albedo.png"})
            Copy("../AssetsSource/Models/Characters/"+name+"_v01/"+file,Folder+name+"/"+file);
        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        bool flip=false;
        foreach(var file in new[]{"Saber","Shield","Pike"})ArcherEquipmentInstaller.Bake(file,ref flip,Gear);
        var cat=ExternalModelCatalog.LoadDefault();
        var kit=Resources.Load<ArcherEquipment>("Siege/ArcherEquipment");
        var entries=new Entry[3];
        for(int i=0;i<3;i++){
            var dir=Folder+Names[i]+"/";var fbx=dir+Names[i]+".fbx";
            var model=(ModelImporter)AssetImporter.GetAtPath(fbx);
            model.animationType=ModelImporterAnimationType.Generic;model.isReadable=true;model.importAnimation=false;
            model.optimizeGameObjects=false;model.materialImportMode=ModelImporterMaterialImportMode.None;
            model.meshCompression=ModelImporterMeshCompression.Off;model.SaveAndReimport();
            var instance=Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(fbx));
            try{entries[i]=Bake(i,instance,dir,kit);}finally{Object.DestroyImmediate(instance);}
        }
        cat.units=entries;EditorUtility.SetDirty(cat);AssetDatabase.SaveAssets();Verify();
    }
    [MenuItem("Fenghuo/角色/从已装配三军重烘动作与受击")]
    public static void RebuildMotion(){
        if(NationalInfantry.Published){NationalArmyInstaller.RebuildAll();return;}
        var catalog=ExternalModelCatalog.LoadDefault();
        var kit=Resources.Load<ArcherEquipment>("Siege/ArcherEquipment");
        for(int role=0;role<Names.Length;role++){
            var dir=Folder+Names[role]+"/";
            var instance=Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(dir+Names[role]+".fbx"));
            try{Bake(role,instance,dir,kit,catalog.GetVatInfantry(role)??throw new InvalidDataException(dir));}
            finally{Object.DestroyImmediate(instance);}
        }
        EditorUtility.SetDirty(catalog);
        AssetDatabase.SaveAssets();Verify();
        // Static casualties must match the last death frame after a rig fix.
        RestPoseBaker.Bake();
    }
    public static void Verify(){
        if(NationalInfantry.Published){NationalArmyInstaller.VerifyAll();return;}
        var cat=ExternalModelCatalog.LoadDefault();
        for(int i=0;i<3;i++){
            VerifyEntry(cat.GetVatInfantry(i),i);
        }
        Debug.Log("[FieldArmy] PASS 3 bodies, 3 equipment sets, 19+15+13 motion clips including victory");
    }
    internal static void VerifyEntry(Entry unit,int i){
            if(unit==null||unit.attackStart==null||unit.attackStart.Length<30||unit.attackEnd.Length!=unit.attackStart.Length||
                unit.bodySlots!=1||unit.GearAt(0)||!unit.GearAt(1)||unit.bakedBaseMesh.subMeshCount!=2||unit.subMaterials.Length!=2||!unit.MaterialFor(1).enableInstancing||
                unit.deathClip.y<12||unit.runClip.y<12||unit.attackClip.y<24)
                throw new InvalidDataException("Missing validated armor/equipment: "+Names[i]);
            foreach(var m in unit.subMaterials){
                if(!m||ShaderUtil.ShaderHasError(m.shader))throw new InvalidDataException("Invalid VAT shader: "+Names[i]);
                var impact=m.GetVector("_VatImpact");var info=m.GetVector("_VatParams");
                var arts=m.GetVector("_VatArts");var salute=m.GetVector("_VatSalute");
                var guard=m.GetVector("_VatGuard");var travel=m.GetVector("_VatTravel");
                if(impact.y!=HitFrames||impact.z!=HitTakes||impact.x+impact.y*impact.z+guard.y!=travel.x||
                   (i==0&&(guard.y!=GuardFrames||guard.x!=travel.x-GuardFrames))||(i!=0&&guard.y!=0)||
                   travel.y!=InfantryGait.StepFrames||travel.z!=4||travel.x+travel.y*travel.z!=arts.x||
                   arts.x+arts.y*arts.z!=salute.x||arts.z!=CombatMotion.ExtraForms(i)||arts.z!=unit.FormCount||
                   salute.y!=SaluteFrames||salute.x+salute.y!=info.w||salute.w!=FootPoseBaker.SaluteSeconds||
                   unit.headTrace.Length!=(unit.FormCount+1)*unit.attackStart.Length||unit.standingHead.y<1||
                   arts.y!=unit.attackStart.Length||
                   info.w*info.z!=unit.posTex.height||unit.normTex.height!=unit.posTex.height||
                   m.GetTexture("_VatPos")!=unit.posTex||m.GetTexture("_VatNorm")!=unit.normTex)
                    throw new InvalidDataException("Invalid hit atlas on "+m.name+" of "+Names[i]);
            }
    }
}
