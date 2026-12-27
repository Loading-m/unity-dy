using System;
using UnityEngine;
using Fenghuo.Game.Core;
using Fenghuo.Game.Presentation;
using Entry=Fenghuo.Game.Core.ExternalModelCatalog.VatUnitEntry;

namespace Fenghuo.Game.Battle
{
    public sealed partial class LegionFormationSystem
    {
        // Shared across all fighters of this nation/role. No Resources lookup in
        // the drawing, swing, arrow or defensive contact paths.
        // Body = 0, uncalibrated weapon = 1, sword kit = 2, pike = 3.
        // Each bowman wears the quiver at a slightly different depth.
        public static int FieldKit(int role,int nation)=>role==2?4+nation:2+role;
        sealed class Uniform {
            public readonly NationalInfantry asset;
            public readonly Entry unit;
            public readonly Mesh[] rests;
            public readonly Material dropped;
            public readonly int gear;
            public Uniform(NationalInfantry profile,Entry vat,Mesh[] poses){
                asset=profile;unit=vat;rests=poses;
                dropped=new Material(vat.MaterialFor(1)){enableInstancing=true};
                gear=profile?FieldKit(profile.role,profile.nation):1;
                dropped.SetFloat("_UseVAT",0);
                dropped.SetFloat("_FieldGear",gear);
                dropped.SetTexture("_VatPos",null);dropped.SetTexture("_VatNorm",null);
            }
        }
        readonly Uniform[] uniforms=new Uniform[12];
        bool national;
        int loadedNations,warmingNations,reportedUniforms;
        readonly ResourceRequest[] warming=new ResourceRequest[12];
        internal Entry Infantry(int nation,int role)=>uniforms[nation*3+role]?.unit;
        internal FlagRite.Actor BannerBearer(int nation,int role){
            var kit=uniforms[nation*3+role];
            if(kit==null)return null;
            if(national)return kit.asset.standard;
            var old=Resources.Load<FlagRite>("Siege/CaptureRite");
            return old&&old.bearers?.Length==2?old.bearers[role]:null;
        }
        void InitInfantry(ExternalModelCatalog catalog){
            national=NationalInfantry.Published;
            if(national)return;
            // Accept an unconverted three-role project as a whole during migration.
            // A published army NEVER falls through to this path on a missing role.
            for(int r=0;r<3;r++){
                var vat=catalog?catalog.GetVatInfantry(r):null;
                if(vat==null)throw new InvalidOperationException("No published roster or installed army for role "+r);
                var meshes=new Mesh[3];
                for(int lod=0;lod<3;lod++){
                    var mesh=Resources.Load<Mesh>("Siege/RestPose"+r+"_"+lod);
                    if(mesh&&mesh.subMeshCount==vat.bakedBaseMesh.subMeshCount&&
                       mesh.name=="RestPose"+r+"_"+lod+"_"+vat.bakedBaseMesh.vertexCount)meshes[lod]=mesh;
                }
                for(int n=0;n<4;n++)uniforms[n*3+r]=new Uniform(null,vat,meshes);
                Debug.Log($"[FieldArmy] role={r} body={vat.label} verts={vat.bakedBaseMesh.vertexCount} frames={vat.attackClip.y}");
            }
            loadedNations=15;
        }
        void ReleaseInfantry(int mask){
            for(int i=0;i<uniforms.Length;i++){
                if((mask&(1<<(i/3)))==0||uniforms[i]==null)continue;
                if(uniforms[i].dropped){
                    if(Application.isPlaying)Destroy(uniforms[i].dropped);
                    else DestroyImmediate(uniforms[i].dropped);
                }
                uniforms[i]=null;
            }
            loadedNations&=~mask;
        }
        void WarmInfantry(){
            // Only while a real preparation screen has no actors. Load one profile
            // at a time so opening the dashboard does not synchronously deserialize
            // a four-army roster. In an immediate reconnect gameplay is authoritative.
            if(warmingNations==0)return;
            int next=warmingNations&~loadedNations;
            for(int i=0;i<12;i++){
                if((next&(1<<(i/3)))==0)continue;
                if(warming[i]==null){
                    warming[i]=Resources.LoadAsync<NationalInfantry>(
                        NationalInfantry.Resource+NationalInfantry.Key(i/3,i%3));
                    return;
                }
                if(!warming[i].isDone)return;
            }
            SelectInfantry(warmingNations);
        }
        int staleWarmups;
        void ReclaimDiscarded(AsyncOperation completed){
            if(--staleWarmups==0&&Application.isPlaying)Resources.UnloadUnusedAssets();
        }
        void FinishWarmups(int keep,bool reclaim){
            // A roster can change during preparation, even before any profile
            // is adopted. Clearing a ResourceRequest does not cancel its load.
            // Coalesce the cleanup after the last unwanted request completes.
            for(int i=0;i<warming.Length;i++){
                var request=warming[i];
                if(request==null)continue;
                warming[i]=null;
                if((keep&(1<<(i/3)))!=0)continue;
                if(request.isDone)reclaim=true;
                else{
                    staleWarmups++;
                    request.completed+=ReclaimDiscarded;
                }
            }
            if(reclaim&&staleWarmups==0&&Application.isPlaying)Resources.UnloadUnusedAssets();
        }
        void SelectInfantry(int mask){
            if(!national||mask==loadedNations&&warmingNations==0)return;
            warmingNations=0;
            if(mask==loadedNations){FinishWarmups(mask,false);return;}
            // Validate the entire incoming roster before retiring the previous one.
            // This is only reached on the first snapshot or on a change of countries.
            int next=mask&~loadedNations,retire=loadedNations&~mask;
            var start=Time.realtimeSinceStartupAsDouble;
            try{
                for(int i=0;i<12;i++)if((next&(1<<(i/3)))!=0){
                    NationalInfantry profile;
                    if(warming[i]!=null&&warming[i].isDone&&warming[i].asset is NationalInfantry ready){
                        ready.Require(i/3,i%3);profile=ready;
                    }else profile=NationalInfantry.Load(i/3,i%3);
                    uniforms[i]=new Uniform(profile,profile.unit,profile.rests);
                    Debug.Log($"[UniformSlot] nation={i/3} role={i%3} body={profile.batch} verts={profile.unit.bakedBaseMesh.vertexCount} frames={profile.unit.attackClip.y} source={profile.bodyHash}");
                }
            }catch{
                ReleaseInfantry(next);
                FinishWarmups(loadedNations,true);
                throw;
            }
            if(retire!=0)ReleaseInfantry(retire);
            FinishWarmups(mask,retire!=0);
            loadedNations=mask;
            Debug.Log($"[FieldArmy] nations={mask} entered={next} removed={retire} readyMs={(Time.realtimeSinceStartupAsDouble-start)*1000:F2}");
        }

#if UNITY_EDITOR
        public static void VerifyInfantryBindings(NationalInfantry[] input){
            if(Application.isPlaying)throw new InvalidOperationException("Run roster checks in the Editor before play.");
            var holder=new GameObject("Detached infantry audit"){hideFlags=HideFlags.HideAndDontSave};
            holder.SetActive(false);
            var army=holder.AddComponent<LegionFormationSystem>();
            var saved=BattleSettings.Current;
            try{
                BattleSettings.Current=Resources.Load<BattleSettings>("BattleSettings");
                army.national=true;
                int checks=0;
                foreach(var data in input){
                    int n=data.nation,r=data.role;
                    data.Require(n,r);
                    int index=n*3+r;
                    if(army.uniforms[index]!=null)throw new InvalidOperationException("Repeated infantry slot "+index);
                    army.uniforms[index]=new Uniform(data,data.unit,data.rests);
                    army.loadedNations|=1<<n;
                }
                foreach(var data in input){
                    int n=data.nation,r=data.role;
                    if(army.Infantry(n,r)!=data.unit||r<2&&army.BannerBearer(n,r)!=data.standard)
                        throw new InvalidOperationException("Unexpected uniform/flag bearer "+data.batch);
                    for(int f=0;f<=data.unit.FormCount;f++)for(int i=0;i<34;i++){
                        float u=i/33f;
                        var s=new Fighter{nation=n,role=r,pos=new Vector2(3.25f,27.12f),angle=-53.2f,seed=1.12f,
                            swing=new Swing{active=true,time=u,form=f}};
                        var rendered=Matrix4x4.TRS(World(s.pos,.625f),Quaternion.Euler(0,s.angle,0),Vector3.one*Scale(s));
                        for(int k=0;k<2;k++){
                            bool end=k==1;
                            var expected=rendered.MultiplyPoint3x4(data.unit.Contact(u,end,f));
                            var actual=r==2?army.NockAt(s,u,end):army.Edge(s,end);
                            if(!float.IsFinite(actual.x+actual.y+actual.z)||(expected-actual).sqrMagnitude>1e-9f)
                                throw new InvalidOperationException("World-space contact mismatch "+data.batch);
                            checks++;
                        }
                    }
                }
                if(input.Length==12){
                    foreach(int mask in new[]{9,6,5,10,12,3,15,15,0}){
                        army.SelectInfantry(mask);
                        foreach(var p in input){
                            var shown=army.Infantry(p.nation,p.role);
                            if(shown!=((mask&(1<<p.nation))!=0?p.unit:null))
                                throw new InvalidOperationException("Roster leaked into another round: "+p.batch);
                        }
                    }
                }
                Debug.Log($"[NationalArmy] PASS world contacts={checks}, loaded roles={input.Length}, full mask sequence={input.Length==12}");
            }finally{
                army.ReleaseInfantry(15);
                BattleSettings.Current=saved;
                DestroyImmediate(holder);
            }
        }
#endif
    }
}
