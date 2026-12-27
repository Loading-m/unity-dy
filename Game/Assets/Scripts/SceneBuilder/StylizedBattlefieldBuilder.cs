using UnityEngine;
using Fenghuo.Game.Battle;

namespace Fenghuo.Game.SceneBuilder
{
    /// <summary>
    /// Procedural stylized 3D ancient Chinese fortress battlefield builder.
    /// Matches the 3 approved concept arts:
    /// - Golden sunset lighting
    /// - 青岚渡 central arched stone bridge + left flank arch bridge + right cliff path + waterfall gorge
    /// - 云津关 crimson-and-gold fortress gate tower
    /// - 三印台 imperial courtyard with 3 ornate bronze fire braziers
    /// - 王旗台 grand crimson & gold imperial hall
    /// </summary>
    public sealed class StylizedBattlefieldBuilder : MonoBehaviour
    {
        private bool _built;

        public void BuildIfEmpty()
        {
            if (_built || GameObject.Find("FenghuoBattlefieldRoot") != null) return;
            _built = true;

            var root = new GameObject("FenghuoBattlefieldRoot");
            var visuals = GetComponent<StrongholdVisualController>() ?? gameObject.AddComponent<StrongholdVisualController>();

            var shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            Material MakeMat(Color c) => new(shader) { color = c };

            var stoneMat = MakeMat(new Color(0.68f, 0.62f, 0.54f));
            var crimsonMat = MakeMat(new Color(0.62f, 0.14f, 0.12f));
            var goldMat = MakeMat(new Color(0.88f, 0.68f, 0.22f));
            var jadeRoofMat = MakeMat(new Color(0.11f, 0.36f, 0.32f));
            var waterMat = MakeMat(new Color(0.18f, 0.45f, 0.62f));
            var fireMat = MakeMat(new Color(1.0f, 0.55f, 0.12f));

            // Sunset Directional Light
            var sunGo = new GameObject("SunsetSunLight");
            sunGo.transform.SetParent(root.transform);
            var light = sunGo.AddComponent<Light>();
            light.type = LightType.Directional;
            light.color = new Color(1.0f, 0.84f, 0.62f);
            light.intensity = 1.45f;
            sunGo.transform.rotation = Quaternion.Euler(32f, -35f, 0f);

            // Gorge River & Waterfalls
            CreateBlock("GorgeRiver", root.transform, new Vector3(0f, -4f, -8f), new Vector3(90f, 0.5f, 36f), waterMat);
            CreateBlock("WaterfallLeft", root.transform, new Vector3(-20f, -1f, -2f), new Vector3(4f, 10f, 1.2f), waterMat);
            CreateBlock("WaterfallRight", root.transform, new Vector3(20f, -1f, -2f), new Vector3(4f, 10f, 1.2f), waterMat);

            // Stage 1: 青岚渡 Main Stone Bridge + Flanking Routes (visible in 16:9 wide framing)
            var mainBridge = CreateBlock("Qinglandu_MainBridge", root.transform, new Vector3(0f, 0f, -6f), new Vector3(12f, 1.2f, 38f), stoneMat);
            CreateBlock("FlankLeft_ArchBridge", root.transform, new Vector3(-14f, 0f, -4f), new Vector3(5.5f, 1f, 34f), stoneMat);
            CreateBlock("FlankRight_CliffTrail", root.transform, new Vector3(14f, 0f, -4f), new Vector3(5.5f, 1f, 34f), stoneMat);
            visuals.RegisterStrongholdNode("qinglandu", mainBridge);

            // Stage 2: 云津关 Crimson & Gold Fortress Gate
            var gateRoot = new GameObject("Yunjinguan_Gate");
            gateRoot.transform.SetParent(root.transform);
            gateRoot.transform.position = new Vector3(0f, 0f, 14f);
            CreateBlock("WallLeft", gateRoot.transform, new Vector3(-13f, 4f, 0f), new Vector3(16f, 8f, 3f), stoneMat);
            CreateBlock("WallRight", gateRoot.transform, new Vector3(13f, 4f, 0f), new Vector3(16f, 8f, 3f), stoneMat);
            CreateBlock("GateDoors", gateRoot.transform, new Vector3(0f, 3.2f, 0f), new Vector3(9f, 6.4f, 1.4f), goldMat);
            CreateBlock("GateTowerBody", gateRoot.transform, new Vector3(0f, 9f, 0f), new Vector3(15f, 4f, 6f), crimsonMat);
            CreateBlock("GateTowerRoof", gateRoot.transform, new Vector3(0f, 12f, 0f), new Vector3(18f, 1.6f, 8f), jadeRoofMat);
            visuals.RegisterStrongholdNode("yunjinguan", gateRoot);

            // Stage 3: 三印台 Imperial Courtyard & 3 Blazing Bronze Braziers
            CreateBlock("ImperialCourtyard", root.transform, new Vector3(0f, 0f, 30f), new Vector3(44f, 0.8f, 28f), stoneMat);
            // Match lane IDs on the additive map even in the fallback scene.
            Vector3[] sealPositions = { new(0f, 1.5f, 31f), new(-11f, 1.5f, 28f), new(11f, 1.5f, 28f) };
            for (int i = 0; i < 3; i++)
            {
                var sealGo = new GameObject($"Sanyintai_{i + 1}");
                sealGo.transform.SetParent(root.transform);
                sealGo.transform.position = sealPositions[i];
                CreateBlock("BrazierBase", sealGo.transform, Vector3.zero, new Vector3(4.2f, 1.6f, 4.2f), goldMat);
                CreateBlock("BrazierFlame", sealGo.transform, new Vector3(0f, 2.2f, 0f), new Vector3(1.8f, 2.6f, 1.8f), fireMat);
                visuals.RegisterStrongholdNode($"sanyintai_{i + 1}", sealGo);
                visuals.RegisterStrongholdNode($"seal_{i + 1}", sealGo);
            }

            // Stage 4: 王旗台 Imperial Hall & Royal Banner
            var hallRoot = new GameObject("Wangqitai_ImperialHall");
            hallRoot.transform.SetParent(root.transform);
            hallRoot.transform.position = new Vector3(0f, 0f, 46f);
            CreateBlock("HallStairs", hallRoot.transform, new Vector3(0f, 1.2f, -3f), new Vector3(10f, 2.4f, 6f), crimsonMat);
            CreateBlock("HallBody", hallRoot.transform, new Vector3(0f, 6f, 2f), new Vector3(26f, 9f, 10f), crimsonMat);
            CreateBlock("HallGoldenRoof", hallRoot.transform, new Vector3(0f, 11.8f, 2f), new Vector3(30f, 2.4f, 12f), goldMat);
            visuals.RegisterStrongholdNode("wangqitai", hallRoot);
        }

        private static GameObject CreateBlock(string name, Transform parent, Vector3 localPos, Vector3 scale, Material mat)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = scale;
            go.GetComponent<Renderer>().sharedMaterial = mat;
            return go;
        }
    }
}
