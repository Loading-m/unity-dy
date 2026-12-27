using System;
using UnityEngine;

namespace Fenghuo.Game.Core
{
    [CreateAssetMenu(menuName = "四境烽火/外部 FBX 角色与战马库", fileName = "ExternalModelCatalog")]
    public sealed class ExternalModelCatalog : ScriptableObject
    {
        public const string ResourcePath = "Siege/ExternalModelCatalog";

        public static ExternalModelCatalog LoadDefault() => Resources.Load<ExternalModelCatalog>(ResourcePath);

        [Serializable]
        public sealed class VatUnitEntry
        {
            [InspectorName("兵种标识")] public string label = "步兵";
            [Tooltip("从第一个子网格起连续的人物材质数。只有其后独立的武器会留在原处，0 表示尚未分离，整组离场。")]
            [InspectorName("人物材质数量"),Min(0)] public int bodySlots;
            public bool GearAt(int sub)=>bodySlots>0&&sub>=bodySlots;
            [InspectorName("合并静态基准网格 (角色+武器)")] public Mesh bakedBaseMesh;
            [InspectorName("VAT 顶点位置贴图 (RGBAHalf)")] public Texture2D posTex;
            [InspectorName("VAT 顶点法线贴图 (RGBAHalf)")] public Texture2D normTex;
            [InspectorName("军团 VAT PBR 材质")] public Material vatMaterial;
            [InspectorName("按子网格排列的人物与武器材质")] public Material[] subMaterials;
            public Material MaterialFor(int sub) =>
                subMaterials != null && sub < subMaterials.Length && subMaterials[sub] ? subMaterials[sub] : vatMaterial;
            [InspectorName("待机片段 (起始帧,帧数,FPS,时长秒)")] public Vector4 idleClip;
            [InspectorName("奔跑片段 (起始帧,帧数,FPS,时长秒)")] public Vector4 runClip;
            [InspectorName("攻击片段 (起始帧,帧数,FPS,时长秒)")] public Vector4 attackClip;
            [InspectorName("阵亡片段 (起始帧,帧数,FPS,时长秒)")] public Vector4 deathClip;
            [InspectorName("模型缩放倍率"), Range(0.2f, 3f)] public float scale = 1f;
            [InspectorName("脚底高度偏移 (米)"), Range(-1.5f, 1.5f)] public float yOffset = 0f;

            [HideInInspector] public Vector3[] attackStart, attackEnd;
            [HideInInspector] public Vector3[] formStart,formEnd,headTrace;
            [HideInInspector] public Vector3 standingHead;
            public int FormCount=>attackStart!=null&&attackStart.Length>0&&formStart!=null&&formEnd!=null?
                Mathf.Min(formStart.Length,formEnd.Length)/attackStart.Length:0;

            static Vector3 Trace(Vector3[] nodes,int offset,int count,float u) {
                if(nodes==null||count<1||offset<0||count+offset>nodes.Length)return default;
                float p=Mathf.Clamp01(u)*(count-1);
                int i=(int)p;
                return Vector3.Lerp(nodes[offset+i],nodes[offset+Mathf.Min(i+1,count-1)],p-i);
            }
            public Vector3 Contact(float u,bool tip,int form=0) {
                if(form>0&&form<=FormCount)
                    return Trace(tip?formEnd:formStart,(form-1)*attackStart.Length,attackStart.Length,u);
                var nodes=tip?attackEnd:attackStart;
                return Trace(nodes,0,nodes?.Length??0,u);
            }
            // These are actual transforms of the neck/head junction, sampled
            // after IK. A crouching or leaning target moves its own weak point.
            public Vector3 Head(float u,int form) {
                if(form<0||form>FormCount||headTrace==null||attackStart==null)
                    return standingHead;
                return Trace(headTrace,form*attackStart.Length,attackStart.Length,u);
            }
            public bool IsValid => bakedBaseMesh != null && posTex != null && normTex != null && vatMaterial != null;
        }

        [Header("千人军团 GPU VAT 烘焙资产  ·  0:刀盾  1:长枪  2:弓手")]
        [InspectorName("三兵种 VAT 烘焙条目")]
        public VatUnitEntry[] units = new VatUnitEntry[]
        {
            new VatUnitEntry { label = "刀盾步兵 (Blade)" },
            new VatUnitEntry { label = "长枪步兵 (Pike)" },
            new VatUnitEntry { label = "神射弓手 (Bow)" }
        };

        [Header("主将与铁骑真骨骼预制体资产  ·  礼物召唤特写")]
        [InspectorName("四足战马预制体 (Generic)")] public GameObject warhorsePrefab;
        [InspectorName("骑将统帅预制体 (Humanoid)")] public GameObject marshalPrefab;
        [InspectorName("骑兵马枪预制体")] public GameObject lancePrefab;
        [InspectorName("反曲战弓预制体 (无弦)")] public GameObject bowWeaponPrefab;
        [InspectorName("雁翎战刀预制体")] public GameObject saberPrefab;
        [InspectorName("兽面圆盾预制体")] public GameObject shieldPrefab;
        [InspectorName("红缨长枪预制体")] public GameObject pikeWeaponPrefab;
        [InspectorName("骑手动画控制器")] public RuntimeAnimatorController riderAnimator;
        [InspectorName("战马动画控制器")] public RuntimeAnimatorController horseAnimator;

        [Header("挂点、弓弦与物理微调")]
        [InspectorName("上弓弰局部坐标偏移")] public Vector3 upperBowTip = new Vector3(0f, 0.62f, -0.08f);
        [InspectorName("下弓弰局部坐标偏移")] public Vector3 lowerBowTip = new Vector3(0f, -0.62f, -0.08f);
        [InspectorName("战马鞍座兜底偏移")] public Vector3 saddleFallbackOffset = new Vector3(0f, 1.38f, -0.08f);
        [Tooltip("仅校正外来坐骑与骑手模型的单位，现用资源为 1。日常体型微调在战场参数中。")]
        [InspectorName("骑乘模型导入单位"), Range(0.2f, 3f)] public float cavalryScale = 1f;
        [InspectorName("默认四国 PBR 模板材质")] public Material defaultPbrMaterial;

        public bool HasVatInfantry(int role) =>
            units != null && role >= 0 && role < units.Length && units[role] != null && units[role].IsValid;

        public VatUnitEntry GetVatInfantry(int role) =>
            HasVatInfantry(role) ? units[role] : null;

        public bool HasLiveCavalry => warhorsePrefab != null && marshalPrefab != null;
    }
}
