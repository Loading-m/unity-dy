using System;
using UnityEngine;
using Fenghuo.Game.Presentation;
using Entry=Fenghuo.Game.Core.ExternalModelCatalog.VatUnitEntry;

namespace Fenghuo.Game.Core
{
    // One immutable resource per (country, profession). Do not put an array of all models
    // on BattleSettings: Unity would deserialize four armies before learning who is playing.
    public sealed class NationalInfantry : ScriptableObject
    {
        public const string Resource="Siege/FieldArmy/";
        public const string Release="FourArmies-v1";
        public const int Countries=4, Roles=3;
        public static string Country(int n)=>n switch {
            0=>"Qi",1=>"Chu",2=>"Yan",3=>"Zhao",_=>throw new ArgumentOutOfRangeException(nameof(n))
        };
        public static string Profession(int r)=>r switch {
            0=>"Blade",1=>"Pike",2=>"Bow",_=>throw new ArgumentOutOfRangeException(nameof(r))
        };
        public static string Key(int n,int r)=>Country(n)+"_"+Profession(r);
        // These three body sources already passed Studio/FBX acceptance. The other nine
        // each have their own FBX, skin, texture and rig. Country IDs never depend on labels.
        public static string Batch(int n,int r)=>Profession(r)+
            ((n==1&&r==0||n==2&&r==1||n==0&&r==2)?"":"_"+Country(n))+"_v01";
        public static bool Published {
            get {
                var index=Resources.Load<TextAsset>(Resource+"Roster");
                if(!index)return false;
                if(index.text.Trim()!=Release)throw new InvalidOperationException("Unknown infantry roster version.");
                return true;
            }
        }
        [InspectorName("国家编号")] public int nation;
        [InspectorName("兵种编号")] public int role;
        [InspectorName("原件批次")] public string batch;
        [InspectorName("人体指纹")] public string bodyHash;
        [InspectorName("底色指纹")] public string albedoHash;
        [InspectorName("烘焙输入指纹")] public string revision;
        // Existing equal-page profiles predate this optional width field.
        public int normalColumns;
        public long PayloadBytes=>(8L*unit.posTex.width+2L*unit.normTex.width)*unit.posTex.height;
        [InspectorName("军士和兵器")] public Entry unit;
        [InspectorName("装备落地姿态")] public Mesh[] rests;
        [InspectorName("王旗台仪仗")] public FlagRite.Actor standard;
        public static NationalInfantry Load(int n,int r){
            var profile=Resources.Load<NationalInfantry>(Resource+Key(n,r));
            if(!profile)throw new InvalidOperationException("Missing national infantry "+Batch(n,r));
            profile.Require(n,r);
            return profile;
        }
        public void Require(int n,int r){
            if(nation!=n||role!=r||batch!=Batch(n,r)||string.IsNullOrEmpty(revision)||
               string.IsNullOrEmpty(bodyHash)||string.IsNullOrEmpty(albedoHash)||
               unit==null||!unit.IsValid||unit.bodySlots!=1||unit.bakedBaseMesh.subMeshCount!=2||
               unit.subMaterials==null||unit.subMaterials.Length!=2||unit.scale!=1||unit.yOffset!=0||
               unit.posTex.format!=TextureFormat.RGBAHalf||unit.normTex.format!=TextureFormat.RG16||
               unit.normTex.width!=(normalColumns==0?unit.posTex.width:normalColumns)||
               unit.vatMaterial.GetVector("_VatParams").x!=unit.posTex.width||unit.posTex.height!=unit.normTex.height||
               unit.bakedBaseMesh.GetVertexAttributeDimension(UnityEngine.Rendering.VertexAttribute.TexCoord1)!=4||
               unit.attackStart==null||unit.attackStart.Length!=34||unit.attackEnd?.Length!=34||
               unit.FormCount!=Battle.CombatMotion.ExtraForms(r)||
               unit.headTrace?.Length!=34*(unit.FormCount+1)||rests?.Length!=3||
               r<2&&(standard==null||!standard.model||standard.count!=Mathf.RoundToInt(FlagRite.Duration*FlagRite.FPS)+1||
                    standard.tracked==null||standard.tracked.Length<15||standard.bones?.Length!=standard.tracked.Length*standard.count||
                    standard.turns?.Length!=standard.count||standard.hipPositions?.Length!=standard.count||standard.origins?.Length!=standard.count))
                throw new InvalidOperationException("Incomplete national infantry "+Batch(n,r));
            if(unit.MaterialFor(0).GetFloat("_SilkRegion")!=0||!unit.MaterialFor(0).mainTexture)
                throw new InvalidOperationException("Not the original uniform texture in "+batch);
            foreach(var m in unit.subMaterials)
                if(!m||!m.enableInstancing||m.GetTexture("_VatPos")!=unit.posTex||
                   m.GetTexture("_VatNorm")!=unit.normTex||m.GetFloat("_VatOctNormals")!=2||
                   m.GetFloat("_UseVAT")!=1||m.GetFloat("_FactionTintStrength")!=0)
                    throw new InvalidOperationException("Invalid material in "+batch);
            for(int i=0;i<rests.Length;i++)
                if(!rests[i]||rests[i].subMeshCount!=2||rests[i].name!=Key(n,r)+"_Rest"+i+"_"+unit.bakedBaseMesh.vertexCount)
                    throw new InvalidOperationException("Mismatched equipment pose for "+batch);
        }
    }
}
