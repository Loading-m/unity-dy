using System;
using System.Collections.Generic;
using System.IO;
using Fenghuo.Game.Core;
using Fenghuo.Game.Presentation;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using UnityEngine.Rendering;

public static class FbxArmyImporter
{
    const string TargetRoot = "Assets/Resources/ExternalModels";
    const string CatalogPath = "Assets/Resources/Siege/ExternalModelCatalog.asset";
    const string DefaultMatPath = "Assets/Resources/Siege/ExternalFactionPBR.mat";
    const string BattleSettingsPath = "Assets/Resources/BattleSettings.asset";
    const int MaxVatRowWidth = 8192;

    public struct VatClipInput
    {
        public string name;
        public AnimationClip clip;
        public int sampleFps;
        public bool loop;
    }

    public struct VatBakeResult
    {
        public Mesh bakedBaseMesh;
        public Texture2D posTex;
        public Texture2D normTex;
        public Material vatMaterial;
        public Material[] subMaterials;
        public Vector4 idleClip;
        public Vector4 runClip;
        public Vector4 attackClip;
        public Vector4 deathClip;
        public Vector4 vatParams;
    }

    // Keep the legacy batch entry callable for old, standalone test projects.
    // A calibrated model can have no embedded animation. The generic importer
    // would otherwise replace its mounted rig or bake the bind pose into VAT.
    static bool UsesFittedModels(string sourceRoot)
    {
        if (NationalInfantry.Published) return true;
        var current = AssetDatabase.LoadAssetAtPath<ExternalModelCatalog>(CatalogPath);
        if (current)
        {
            if (current.marshalPrefab && current.marshalPrefab.GetComponent<MountedBodyRig>()) return true;
            if (current.warhorsePrefab && current.warhorsePrefab.GetComponent<MountedWarhorseRig>()) return true;
            if (current.units != null)
                foreach (var entry in current.units)
                    if (entry != null && entry.bakedBaseMesh &&
                        AssetDatabase.GetAssetPath(entry.bakedBaseMesh).StartsWith("Assets/Art/FieldArmy/", StringComparison.OrdinalIgnoreCase))
                        return true;
        }
        // Detect even a new checkout before the first install. A partial
        // delivery awaiting its next asset must not trigger static imports.
        foreach (var role in new[] { "Blade", "Pike", "Bow", "Marshal", "Warhorse" })
        {
            var parent = Path.Combine(sourceRoot, role == "Warhorse" ? "Warhorse" : "Characters");
            if (Directory.Exists(parent) && Directory.GetDirectories(parent, role + "_v*").Length > 0) return true;
        }
        return false;
    }

    public static void ImportAll()
    {
        string sourceRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "../../AssetsSource/Models"));
        if (UsesFittedModels(sourceRoot))
        {
            Debug.LogWarning("[FBXPipeline] 检测到已适配的角色或战马，已跳过旧版导入并保留全部现有模型和动作。新建分国军士请运行 NationalArmyInstaller.BakeAvailable，旧版三兵种和装备仅限未分国样本使用 FieldArmyInstaller.Install，骑将与战马依次运行 MarshalBody.Install、WarhorseBody.Install。");
            return;
        }
        EnsureFolder("Assets/Resources/Siege");
        var defaultPbrMat = EnsureDefaultFactionMaterial();
        var catalog = EnsureCatalogAsset(defaultPbrMat);
        BindCatalogToBattleSettings(catalog);

        var sourceFbxList = new List<string>();
        if (Directory.Exists(sourceRoot))
        {
            foreach (var file in Directory.GetFiles(sourceRoot, "*.*", SearchOption.AllDirectories))
            {
                if (file.EndsWith(".fbx", StringComparison.OrdinalIgnoreCase))
                    sourceFbxList.Add(file);
            }
        }

        if (sourceFbxList.Count == 0)
        {
            EditorUtility.SetDirty(catalog);
            AssetDatabase.SaveAssets();
            Debug.Log("[FBXPipeline] AssetsSource/Models/ 当前尚无外部 .fbx 文件；已创建空白就绪的 ExternalModelCatalog.asset 并绑定到 BattleSettings.asset。放入 FBX 后再次点击此菜单即可一键完成四国 PBR 换色与 VAT 烘焙。");
            return;
        }

        try
        {
            EditorUtility.DisplayProgressBar("四境烽火 FBX 管线", "正在同步外部 FBX 与 PBR 贴图...", 0.1f);
            SyncExternalFilesToProject(sourceRoot);
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

            EditorUtility.DisplayProgressBar("四境烽火 FBX 管线", "正在配置 Humanoid/Generic 骨骼与 PBR 材质...", 0.3f);
            ConfigureCharacterImporters();
            ConfigureWeaponImporters();
            ConfigureAnimationImporters();
            ConfigureWarhorseImporters();
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

            var charMaterials = BuildPbrMaterialsForFolder(TargetRoot + "/Characters", defaultPbrMat);
            var weaponMaterials = BuildPbrMaterialsForFolder(TargetRoot + "/Weapons", defaultPbrMat);
            var horseMaterials = BuildPbrMaterialsForFolder(TargetRoot + "/Warhorse", defaultPbrMat);

            // Bind weapon references
            catalog.saberPrefab = FindFbxPrefab(TargetRoot + "/Weapons", "Saber", "Sword", "BladeWeapon");
            catalog.shieldPrefab = FindFbxPrefab(TargetRoot + "/Weapons", "Shield", "Buckler");
            catalog.pikeWeaponPrefab = FindFbxPrefab(TargetRoot + "/Weapons", "PikeWeapon", "DragonPike", "Pike", "Spear");
            catalog.lancePrefab = FindFbxPrefab(TargetRoot + "/Weapons", "Lance", "PikeWeapon", "DragonPike", "Spear");
            catalog.bowWeaponPrefab = FindFbxPrefab(TargetRoot + "/Weapons", "BowWeapon", "RecurveBow", "Bow");

            if (catalog.bowWeaponPrefab != null)
            {
                EstimateBowTips(catalog.bowWeaponPrefab, out catalog.upperBowTip, out catalog.lowerBowTip);
            }

            // Collect animation clips
            var idleClip = FindAnimationClip(TargetRoot + "/Animations", "Idle");
            var runClip = FindAnimationClip(TargetRoot + "/Animations", "Run", "Walk", "Charge");
            var slashClip = FindAnimationClip(TargetRoot + "/Animations", "Slash", "Attack", "Sword");
            var thrustClip = FindAnimationClip(TargetRoot + "/Animations", "Thrust", "Spear", "Pike", "Attack");
            var shootClip = FindAnimationClip(TargetRoot + "/Animations", "Shoot", "Draw", "Bow", "Aim");
            var deathClip = FindAnimationClip(TargetRoot + "/Animations", "Death", "Die", "Fall");

            EditorUtility.DisplayProgressBar("四境烽火 FBX 管线", "正在生成骑将与战马动画控制器...", 0.5f);
            EnsureFolder(TargetRoot + "/Controllers");
            catalog.riderAnimator = BuildLocomotionController(
                TargetRoot + "/Controllers/RiderAnimator.controller",
                idleClip, runClip, thrustClip != null ? thrustClip : slashClip);

            catalog.warhorsePrefab = FindFbxPrefab(TargetRoot + "/Warhorse", "Warhorse", "Horse", "Mount", "Courser");
            if (catalog.warhorsePrefab != null)
            {
                string horsePath = AssetDatabase.GetAssetPath(catalog.warhorsePrefab);
                var horseIdle = FindClipInsideAsset(horsePath, "Idle", "Stand");
                var horseRun = FindClipInsideAsset(horsePath, "Gallop", "Run", "Canter", "Charge");
                var horseRear = FindClipInsideAsset(horsePath, "Rear", "Neigh", "Attack");
                if (horseIdle == null) horseIdle = horseRun ? horseRun : FirstValidClipAtPath(horsePath);
                catalog.horseAnimator = BuildLocomotionController(
                    TargetRoot + "/Controllers/WarhorseAnimator.controller",
                    horseIdle, horseRun != null ? horseRun : horseIdle, horseRear, "Rear");
            }

            var rawMarshal = FindFbxPrefab(TargetRoot + "/Characters", "Marshal", "General", "Commander", "Rider");
            // Preserve a reviewed seated rig when adding another infantry model.
            // Its calibrated grip and back mesh belong to MarshalBody.Install.
            bool seated = catalog.marshalPrefab && catalog.marshalPrefab.GetComponent<MountedBodyRig>();
            if (rawMarshal != null && !seated)
            {
                catalog.marshalPrefab = CreateConfiguredPrefabVariant(
                    rawMarshal,
                    TargetRoot + "/Characters/MarshalReady.prefab",
                    charMaterials,
                    catalog.riderAnimator);
            }

            // Bake VAT for the 3 infantry roles: 0=Blade, 1=Pike, 2=Bow
            EditorUtility.DisplayProgressBar("四境烽火 FBX 管线", "正在烘焙军团 GPU VAT 顶点骨骼动画...", 0.7f);
            EnsureFolder(TargetRoot + "/BakedVAT");

            var bladeFbx = FindFbxPrefab(TargetRoot + "/Characters", "Blade", "Infantry", "Swordsman");
            if (bladeFbx != null)
            {
                catalog.units[0] = BakeCharacterToVat(
                    "Blade", "刀盾步兵 (Blade)",
                    bladeFbx, catalog.saberPrefab, catalog.shieldPrefab,
                    idleClip, runClip, slashClip != null ? slashClip : thrustClip, deathClip,
                    ResolveMaterialForAsset(bladeFbx, charMaterials, defaultPbrMat),
                    weaponMaterials);
            }

            var pikeFbx = FindFbxPrefab(TargetRoot + "/Characters", "Pike", "Pikeman", "Spearman");
            if (pikeFbx != null)
            {
                catalog.units[1] = BakeCharacterToVat(
                    "Pike", "长枪步兵 (Pike)",
                    pikeFbx, catalog.pikeWeaponPrefab, null,
                    idleClip, runClip, thrustClip != null ? thrustClip : slashClip, deathClip,
                    ResolveMaterialForAsset(pikeFbx, charMaterials, defaultPbrMat),
                    weaponMaterials);
            }

            var bowFbx = FindFbxPrefab(TargetRoot + "/Characters", "Bow", "Archer");
            if (bowFbx != null)
            {
                catalog.units[2] = BakeCharacterToVat(
                    "Bow", "神射弓手 (Bow)",
                    bowFbx, null, catalog.bowWeaponPrefab,
                    idleClip, runClip, shootClip, deathClip,
                    ResolveMaterialForAsset(bowFbx, charMaterials, defaultPbrMat),
                    weaponMaterials);
            }

            // Also apply generated materials to warhorse prefab variant if present
            if (catalog.warhorsePrefab != null && horseMaterials.Count > 0)
            {
                catalog.warhorsePrefab = CreateConfiguredPrefabVariant(
                    catalog.warhorsePrefab,
                    TargetRoot + "/Warhorse/WarhorseReady.prefab",
                    horseMaterials,
                    catalog.horseAnimator);
            }

            BindCatalogToBattleSettings(catalog);
            EditorUtility.SetDirty(catalog);
            AssetDatabase.SaveAssets();

            Debug.Log($"[FBXPipeline] 导入与 GPU VAT 烘焙完成！步兵 VAT 就绪=[刀盾:{catalog.HasVatInfantry(0)}, 长枪:{catalog.HasVatInfantry(1)}, 弓手:{catalog.HasVatInfantry(2)}]，真骨骼铁骑统帅就绪={catalog.HasLiveCavalry}");
        }
        finally
        {
            EditorUtility.ClearProgressBar();
        }
    }

    public static ExternalModelCatalog.VatUnitEntry BakeCharacterToVat(
        string key,
        string displayLabel,
        GameObject characterPrefab,
        GameObject rightWeaponPrefab,
        GameObject leftWeaponPrefab,
        AnimationClip idleClip,
        AnimationClip runClip,
        AnimationClip attackClip,
        AnimationClip deathClip,
        Material characterBaseMat,
        Dictionary<string, Material> weaponMats = null)
    {
        ExternalModelCatalog.VatUnitEntry Skip(string reason)
        {
            Debug.LogWarning($"[FBXPipeline] {displayLabel} 暂用内置模型。{reason}");
            return new ExternalModelCatalog.VatUnitEntry { label = displayLabel };
        }
        if (!idleClip || !runClip || !attackClip || !deathClip)
            return Skip("需要 Idle、Run、对应攻击动作和 Death，避免用待机动画替代阵亡。");
        if (!rightWeaponPrefab && key!="Bow" || !leftWeaponPrefab && key!="Pike")
            return Skip("缺少该兵种需要的武器或盾。");
        var tempRoot = UnityEngine.Object.Instantiate(characterPrefab);
        tempRoot.name = "VATBake_" + key;
        tempRoot.hideFlags = HideFlags.HideAndDontSave;
        tempRoot.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
        tempRoot.transform.localScale = Vector3.one;

        try
        {
            var anim = tempRoot.GetComponentInChildren<Animator>();
            if (!anim || !anim.isHuman || !anim.avatar || !anim.avatar.isValid ||
                !tempRoot.GetComponentInChildren<SkinnedMeshRenderer>())
                return Skip("请检查 Humanoid 骨骼、Avatar 和蒙皮。");
            void AssignSurface(GameObject instance, Material mat)
            {
                if (!mat) return;
                foreach (var renderer in instance.GetComponentsInChildren<Renderer>(true))
                {
                    var slots = renderer.sharedMaterials;
                    for (int i=0; i<slots.Length; i++) slots[i]=mat;
                    renderer.sharedMaterials=slots;
                }
            }
            AssignSurface(tempRoot, characterBaseMat);
            Transform rightHand = anim != null && anim.isHuman ? anim.GetBoneTransform(HumanBodyBones.RightHand) : null;
            if (rightHand == null) rightHand = HeroRigController.FindBoneFuzzy(tempRoot.transform, new[] { "RightHand", "Hand_R", "R_Hand" });

            Transform leftHand = anim != null && anim.isHuman ? anim.GetBoneTransform(HumanBodyBones.LeftHand) : null;
            if (leftHand == null) leftHand = HeroRigController.FindBoneFuzzy(tempRoot.transform, new[] { "LeftHand", "Hand_L", "L_Hand" });

            if (rightWeaponPrefab && !rightHand || leftWeaponPrefab && !leftHand)
                return Skip("武器对应的手部骨骼未找到。");
            if (rightWeaponPrefab != null && rightHand != null)
            {
                var rw = UnityEngine.Object.Instantiate(rightWeaponPrefab, rightHand);
                AssignSurface(rw, ResolveMaterialForAsset(rightWeaponPrefab, weaponMats, characterBaseMat));
                rw.hideFlags = HideFlags.HideAndDontSave;
                rw.transform.localPosition = Vector3.zero;
                rw.transform.localRotation = Quaternion.identity;
            }
            if (leftWeaponPrefab != null && leftHand != null)
            {
                var lw = UnityEngine.Object.Instantiate(leftWeaponPrefab, leftHand);
                AssignSurface(lw, ResolveMaterialForAsset(leftWeaponPrefab, weaponMats, characterBaseMat));
                lw.hideFlags = HideFlags.HideAndDontSave;
                lw.transform.localPosition = Vector3.zero;
                lw.transform.localRotation = Quaternion.identity;
            }

            const int bakeFps = 24;
            var result = BakeSkinnedHierarchyToVat(
                tempRoot,
                new VatClipInput { name = "Idle", clip = idleClip, sampleFps = bakeFps, loop = true },
                new VatClipInput { name = "Run", clip = runClip != null ? runClip : idleClip, sampleFps = bakeFps, loop = true },
                new VatClipInput { name = "Attack", clip = attackClip != null ? attackClip : idleClip, sampleFps = bakeFps, loop = false },
                new VatClipInput { name = "Death", clip = deathClip != null ? deathClip : idleClip, sampleFps = bakeFps, loop = false },
                characterBaseMat);

            string folder = TargetRoot + "/BakedVAT";
            EnsureFolder(folder);

            StoreOrOverwriteAsset(result.bakedBaseMesh, $"{folder}/{key}_VATMesh.asset");
            StoreOrOverwriteAsset(result.posTex, $"{folder}/{key}_VATPos.asset");
            StoreOrOverwriteAsset(result.normTex, $"{folder}/{key}_VATNorm.asset");

            var savedMesh = AssetDatabase.LoadAssetAtPath<Mesh>($"{folder}/{key}_VATMesh.asset");
            var savedPos = AssetDatabase.LoadAssetAtPath<Texture2D>($"{folder}/{key}_VATPos.asset");
            var savedNorm = AssetDatabase.LoadAssetAtPath<Texture2D>($"{folder}/{key}_VATNorm.asset");

            var savedMaterials = new Material[result.subMaterials.Length];
            for (int i=0; i<savedMaterials.Length; i++)
            {
                var mat = result.subMaterials[i];
                mat.SetTexture("_VatPos", savedPos);
                mat.SetTexture("_VatNorm", savedNorm);
                var path = $"{folder}/{key}_VATMat" + (i==0 ? "" : "_"+i) + ".mat";
                StoreOrOverwriteAsset(mat,path);
                savedMaterials[i] = AssetDatabase.LoadAssetAtPath<Material>(path);
            }

            return new ExternalModelCatalog.VatUnitEntry
            {
                label = displayLabel,
                // AssignSurface unified all body surfaces before the independent
                // weapons were attached. Material zero is the skinned actor.
                bodySlots = characterBaseMat ? 1 : 0,
                bakedBaseMesh = savedMesh,
                posTex = savedPos,
                normTex = savedNorm,
                vatMaterial = savedMaterials[0],
                subMaterials = savedMaterials,
                idleClip = result.idleClip,
                runClip = result.runClip,
                attackClip = result.attackClip,
                deathClip = result.deathClip,
                scale = 1f,
                yOffset = 0f
            };
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(tempRoot);
        }
    }

    /// <summary>
    /// 核心内存骨骼+手部刚体武器合并 VAT 烘焙器：
    /// 逐帧采样骨骼动画（支持 Humanoid PlayableGraph 重定向与 Generic/程序化 SampleAnimation），
    /// 将所有 SkinnedMeshRenderer.BakeMesh 与手部刚体 MeshFilter 变换到根空间合并，
    /// 输出带 uv2 顶点索引的静态基准网格、RGBAHalf 位置与法线 VAT 贴图及配置好的 Fenghuo/FactionPBR 材质。
    /// </summary>
    public static VatBakeResult BakeSkinnedHierarchyToVat(
        GameObject rootInstance,
        VatClipInput idle,
        VatClipInput run,
        VatClipInput attack,
        VatClipInput death,
        Material basePbrMaterial = null)
    {
        if (rootInstance == null)
            throw new ArgumentNullException(nameof(rootInstance));

        var skinnedRenderers = rootInstance.GetComponentsInChildren<SkinnedMeshRenderer>(true);
        var staticFilters = new List<MeshFilter>();
        foreach (var mf in rootInstance.GetComponentsInChildren<MeshFilter>(true))
        {
            if (mf != null && mf.sharedMesh != null && mf.GetComponent<SkinnedMeshRenderer>() == null)
                staticFilters.Add(mf);
        }

        if (skinnedRenderers.Length == 0 && staticFilters.Count == 0)
            throw new InvalidOperationException($"No SkinnedMeshRenderer or MeshFilter found under {rootInstance.name}");

        var animator = rootInstance.GetComponentInChildren<Animator>();

        // Sample initial frame to collect static base topology (UVs, tangents, triangles)
        SamplePose(rootInstance, animator, idle.clip, 0f);

        var baseVertices = new List<Vector3>(4096);
        var baseNormals = new List<Vector3>(4096);
        var baseTangents = new List<Vector4>(4096);
        var baseUvs = new List<Vector2>(4096);
        // Merge only pieces sharing the same texture set. The weapon cannot sample body UVs.
        var surfaces = new List<Material>();
        var combinedTriangles = new List<List<int>>();

        var scratchMesh = new Mesh { hideFlags = HideFlags.HideAndDontSave };
        try
        {
            Matrix4x4 worldToRoot = rootInstance.transform.worldToLocalMatrix;

            for (int s = 0; s < skinnedRenderers.Length; s++)
            {
                var smr = skinnedRenderers[s];
                if (smr == null || smr.sharedMesh == null) continue;
                scratchMesh.Clear();
                smr.BakeMesh(scratchMesh, true);

                Matrix4x4 toRoot = worldToRoot * Matrix4x4.TRS(smr.transform.position, smr.transform.rotation, Vector3.one);
                AppendPartTopology(scratchMesh, toRoot, baseVertices, baseNormals, baseTangents, baseUvs, combinedTriangles, surfaces, smr.sharedMaterials, basePbrMaterial);
            }

            for (int m = 0; m < staticFilters.Count; m++)
            {
                var mf = staticFilters[m];
                Matrix4x4 toRoot = worldToRoot * mf.transform.localToWorldMatrix;
                AppendPartTopology(mf.sharedMesh, toRoot, baseVertices, baseNormals, baseTangents, baseUvs, combinedTriangles, surfaces, mf.GetComponent<MeshRenderer>()?.sharedMaterials, basePbrMaterial);
            }

            int vertexCount = baseVertices.Count;
            if (vertexCount == 0)
                throw new InvalidOperationException("Combined hierarchy has 0 vertices.");

            int texWidth = Mathf.Min(MaxVatRowWidth, vertexCount);
            int rowsPerFrame = Mathf.CeilToInt(vertexCount / (float)texWidth);

            var uv2 = new Vector2[vertexCount];
            for (int vid = 0; vid < vertexCount; vid++)
            {
                int col = vid % texWidth;
                int rowInFrame = vid / texWidth;
                uv2[vid] = new Vector2((col + 0.5f) / texWidth, rowInFrame);
            }

            var clips = new[] { idle, run, attack, death };
            var clipInfos = new Vector4[4];
            int totalFrames = 0;

            for (int c = 0; c < 4; c++)
            {
                int fps = Mathf.Clamp(clips[c].sampleFps > 0 ? clips[c].sampleFps : 24, 6, 60);
                float duration = clips[c].clip != null && clips[c].clip.length > 0.02f ? clips[c].clip.length : (1f / fps);
                int frames = clips[c].clip != null
                    ? Mathf.Clamp(Mathf.RoundToInt(duration * fps) + (clips[c].loop ? 0 : 1), 2, 180)
                    : 1;
                clipInfos[c] = new Vector4(totalFrames, frames, fps, duration);
                totalFrames += frames;
            }

            int texHeight = totalFrames * rowsPerFrame;
            if(texHeight>SystemInfo.maxTextureSize || texWidth>SystemInfo.maxTextureSize)
                throw new InvalidOperationException($"VAT size {texWidth}x{texHeight} exceeds the GPU texture limit. Reduce vertex count or clip length.");
            var posPixels = new Color[texWidth * texHeight];
            var normPixels = new Color[texWidth * texHeight];

            Vector3 boundsMin = new Vector3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);
            Vector3 boundsMax = new Vector3(float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity);

            var framePositions = new List<Vector3>(vertexCount);
            var frameNormals = new List<Vector3>(vertexCount);

            for (int c = 0; c < 4; c++)
            {
                int startFrame = (int)clipInfos[c].x;
                int frameCount = (int)clipInfos[c].y;
                float duration = clipInfos[c].w;
                bool loop = clips[c].loop;
                var clip = clips[c].clip;

                for (int f = 0; f < frameCount; f++)
                {
                    float normT = frameCount <= 1
                        ? 0f
                        : (loop ? (f / (float)frameCount) : (f / (float)(frameCount - 1)));
                    float sampleTime = normT * duration;

                    SamplePose(rootInstance, animator, clip, sampleTime);

                    framePositions.Clear();
                    frameNormals.Clear();
                    worldToRoot = rootInstance.transform.worldToLocalMatrix;

                    for (int s = 0; s < skinnedRenderers.Length; s++)
                    {
                        var smr = skinnedRenderers[s];
                        if (smr == null || smr.sharedMesh == null) continue;
                        scratchMesh.Clear();
                        smr.BakeMesh(scratchMesh, true);
                        Matrix4x4 toRoot = worldToRoot * Matrix4x4.TRS(smr.transform.position, smr.transform.rotation, Vector3.one);
                        AppendFrameVertices(scratchMesh, toRoot, framePositions, frameNormals);
                    }

                    for (int m = 0; m < staticFilters.Count; m++)
                    {
                        var mf = staticFilters[m];
                        Matrix4x4 toRoot = worldToRoot * mf.transform.localToWorldMatrix;
                        AppendFrameVertices(mf.sharedMesh, toRoot, framePositions, frameNormals);
                    }

                    int globalFrame = startFrame + f;
                    for (int vid = 0; vid < vertexCount; vid++)
                    {
                        Vector3 p = framePositions[vid];
                        Vector3 n = frameNormals[vid];

                        boundsMin = Vector3.Min(boundsMin, p);
                        boundsMax = Vector3.Max(boundsMax, p);

                        int col = vid % texWidth;
                        int row = globalFrame * rowsPerFrame + (vid / texWidth);
                        int pixelIdx = row * texWidth + col;

                        posPixels[pixelIdx] = new Color(p.x, p.y, p.z, 1f);
                        normPixels[pixelIdx] = new Color(n.x, n.y, n.z, 1f);
                    }
                }
            }

            var bakedMesh = new Mesh
            {
                name = rootInstance.name + "_VATMesh",
                indexFormat = vertexCount > 65534 ? IndexFormat.UInt32 : IndexFormat.UInt16
            };
            bakedMesh.SetVertices(baseVertices);
            bakedMesh.SetNormals(baseNormals);
            bakedMesh.SetTangents(baseTangents);
            bakedMesh.SetUVs(0, baseUvs);
            bakedMesh.SetUVs(1, uv2);
            bakedMesh.subMeshCount = combinedTriangles.Count;
            for (int slot=0; slot<combinedTriangles.Count; slot++)
                bakedMesh.SetTriangles(combinedTriangles[slot],slot,false);

            Vector3 center = (boundsMin + boundsMax) * 0.5f;
            Vector3 size = (boundsMax - boundsMin) + Vector3.one * 0.6f;
            bakedMesh.bounds = new Bounds(center, size);

            var posTex = new Texture2D(texWidth, texHeight, TextureFormat.RGBAHalf, false, true)
            {
                name = rootInstance.name + "_VATPos",
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
                anisoLevel = 0
            };
            posTex.SetPixels(posPixels);
            posTex.Apply(false, false);

            var normTex = new Texture2D(texWidth, texHeight, TextureFormat.RGBAHalf, false, true)
            {
                name = rootInstance.name + "_VATNorm",
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
                anisoLevel = 0
            };
            normTex.SetPixels(normPixels);
            normTex.Apply(false, false);

            var shader = Shader.Find("Fenghuo/FactionPBR");
            if (shader == null)
                throw new InvalidOperationException("Missing shader Fenghuo/FactionPBR");

            Vector4 vatParams = new Vector4(texWidth, texHeight, rowsPerFrame, totalFrames);
            var vatMaterials = new Material[surfaces.Count];
            for (int slot=0; slot<surfaces.Count; slot++)
            {
                var mat = surfaces[slot] ? new Material(surfaces[slot]) : new Material(shader);
                mat.shader = shader;
                mat.name = rootInstance.name + "_VATMat_" + slot;
                mat.enableInstancing = true;
                mat.SetFloat("_UseVAT", 1f);
                mat.SetTexture("_VatPos", posTex);
                mat.SetTexture("_VatNorm", normTex);
                mat.SetVector("_VatParams", vatParams);
                mat.SetVector("_VatIdle", clipInfos[0]);
                mat.SetVector("_VatRun", clipInfos[1]);
                mat.SetVector("_VatAttack", clipInfos[2]);
                mat.SetVector("_VatDeath", clipInfos[3]);
                vatMaterials[slot]=mat;
            }

            return new VatBakeResult
            {
                bakedBaseMesh = bakedMesh,
                posTex = posTex,
                normTex = normTex,
                vatMaterial = vatMaterials[0],
                subMaterials = vatMaterials,
                idleClip = clipInfos[0],
                runClip = clipInfos[1],
                attackClip = clipInfos[2],
                deathClip = clipInfos[3],
                vatParams = vatParams
            };
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(scratchMesh);
        }
    }

    static void SamplePose(GameObject rootInstance, Animator animator, AnimationClip clip, float timeSeconds)
    {
        if (clip == null) return;

        if (clip.isHumanMotion && animator != null && animator.avatar != null && animator.avatar.isValid && animator.avatar.isHuman)
        {
            var graph = PlayableGraph.Create("FenghuoVatBakeGraph");
            try
            {
                graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                var output = AnimationPlayableOutput.Create(graph, "Anim", animator);
                var playable = AnimationClipPlayable.Create(graph, clip);
                playable.SetApplyFootIK(false);
                output.SetSourcePlayable(playable);
                playable.SetTime(timeSeconds);
                graph.Play();
                graph.Evaluate(0f);
            }
            finally
            {
                if (graph.IsValid()) graph.Destroy();
            }
        }
        else
        {
            clip.SampleAnimation(rootInstance, timeSeconds);
        }
    }

    static void AppendPartTopology(
        Mesh part,
        Matrix4x4 toRoot,
        List<Vector3> outVerts,
        List<Vector3> outNorms,
        List<Vector4> outTangents,
        List<Vector2> outUvs,
        List<List<int>> outTris,
        List<Material> surfaces,
        Material[] slots,
        Material fallback)
    {
        int baseOffset = outVerts.Count;
        var verts = part.vertices;
        var norms = part.normals;
        var tans = part.tangents;
        var uvs = part.uv;
        int n = verts.Length;

        if (norms == null || norms.Length != n)
        {
            part.RecalculateNormals();
            norms = part.normals;
        }
        Matrix4x4 normalMat = toRoot.inverse.transpose;

        for (int i = 0; i < n; i++)
        {
            outVerts.Add(toRoot.MultiplyPoint3x4(verts[i]));
            Vector3 wn = normalMat.MultiplyVector(norms[i]);
            outNorms.Add(wn.sqrMagnitude > 1e-8f ? wn.normalized : Vector3.up);

            if (tans != null && tans.Length == n)
            {
                Vector3 wt = toRoot.MultiplyVector(new Vector3(tans[i].x, tans[i].y, tans[i].z));
                wt = wt.sqrMagnitude > 1e-8f ? wt.normalized : Vector3.right;
                outTangents.Add(new Vector4(wt.x, wt.y, wt.z, tans[i].w));
            }
            else
            {
                outTangents.Add(new Vector4(1f, 0f, 0f, 1f));
            }

            outUvs.Add(uvs != null && uvs.Length == n ? uvs[i] : Vector2.zero);
        }

        int subCount = part.subMeshCount;
        for (int sub = 0; sub < subCount; sub++)
        {
            var surface = slots!=null && sub<slots.Length && slots[sub] ? slots[sub] : fallback;
            int index = surfaces.IndexOf(surface);
            if (index<0)
            {
                index=surfaces.Count;
                surfaces.Add(surface);
                outTris.Add(new List<int>());
            }
            var tris = part.GetTriangles(sub);
            for (int t = 0; t < tris.Length; t++)
                outTris[index].Add(baseOffset + tris[t]);
        }
    }

    static void AppendFrameVertices(Mesh part, Matrix4x4 toRoot, List<Vector3> outVerts, List<Vector3> outNorms)
    {
        var verts = part.vertices;
        var norms = part.normals;
        int n = verts.Length;
        bool hasNorms = norms != null && norms.Length == n;
        Matrix4x4 normalMat = toRoot.inverse.transpose;

        for (int i = 0; i < n; i++)
        {
            outVerts.Add(toRoot.MultiplyPoint3x4(verts[i]));
            Vector3 wn = hasNorms ? normalMat.MultiplyVector(norms[i]) : Vector3.up;
            outNorms.Add(wn.sqrMagnitude > 1e-8f ? wn.normalized : Vector3.up);
        }
    }

    static Material EnsureDefaultFactionMaterial()
    {
        var shader = Shader.Find("Fenghuo/FactionPBR");
        if (shader == null)
            throw new InvalidOperationException("Cannot find shader Fenghuo/FactionPBR.");

        var mat = AssetDatabase.LoadAssetAtPath<Material>(DefaultMatPath);
        if (mat == null)
        {
            mat = new Material(shader)
            {
                name = "ExternalFactionPBR",
                enableInstancing = true
            };
            AssetDatabase.CreateAsset(mat, DefaultMatPath);
        }
        else
        {
            mat.shader = shader;
            mat.enableInstancing = true;
            EditorUtility.SetDirty(mat);
        }
        return mat;
    }

    static ExternalModelCatalog EnsureCatalogAsset(Material defaultMat)
    {
        var catalog = AssetDatabase.LoadAssetAtPath<ExternalModelCatalog>(CatalogPath);
        if (catalog == null)
        {
            catalog = ScriptableObject.CreateInstance<ExternalModelCatalog>();
            catalog.defaultPbrMaterial = defaultMat;
            AssetDatabase.CreateAsset(catalog, CatalogPath);
        }
        else
        {
            if (catalog.units == null || catalog.units.Length < 3)
            {
                var old = catalog.units;
                catalog.units = new ExternalModelCatalog.VatUnitEntry[3]
                {
                    old != null && old.Length > 0 && old[0] != null ? old[0] : new ExternalModelCatalog.VatUnitEntry { label = "刀盾步兵 (Blade)" },
                    old != null && old.Length > 1 && old[1] != null ? old[1] : new ExternalModelCatalog.VatUnitEntry { label = "长枪步兵 (Pike)" },
                    old != null && old.Length > 2 && old[2] != null ? old[2] : new ExternalModelCatalog.VatUnitEntry { label = "神射弓手 (Bow)" }
                };
            }
            catalog.defaultPbrMaterial = defaultMat;
            EditorUtility.SetDirty(catalog);
        }
        return catalog;
    }

    static void BindCatalogToBattleSettings(ExternalModelCatalog catalog)
    {
        var settings = AssetDatabase.LoadAssetAtPath<BattleSettings>(BattleSettingsPath);
        if (settings == null) return;

        var so = new SerializedObject(settings);
        var prop = so.FindProperty("externalModels");
        if (prop != null && prop.objectReferenceValue != catalog)
        {
            prop.objectReferenceValue = catalog;
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(settings);
        }
    }

    static void SyncExternalFilesToProject(string sourceRoot)
    {
        string[] categories = { "Characters", "Weapons", "Animations", "Warhorse" };
        string[] allowedExt = { ".fbx", ".png", ".jpg", ".jpeg", ".tga" };

        EnsureFolder(TargetRoot);
        foreach (var cat in categories)
        {
            string srcDir = Path.Combine(sourceRoot, cat);
            if (!Directory.Exists(srcDir)) continue;

            string dstAssetDir = $"{TargetRoot}/{cat}";
            EnsureFolder(dstAssetDir);
            string dstFullDir = Path.GetFullPath(Path.Combine(Application.dataPath, "../" + dstAssetDir));

            var sources = Directory.GetFiles(srcDir, "*.*", SearchOption.AllDirectories);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var srcFile in sources)
                if (Array.Exists(allowedExt, e=>e.Equals(Path.GetExtension(srcFile),StringComparison.OrdinalIgnoreCase))
                    && !seen.Add(Path.GetFileName(srcFile)))
                    throw new InvalidDataException($"重名文件将覆盖其他模型或贴图，请使用独立名称 {srcFile}");
            foreach (var srcFile in sources)
            {
                string ext = Path.GetExtension(srcFile);
                bool match = false;
                for (int i = 0; i < allowedExt.Length; i++)
                {
                    if (string.Equals(ext, allowedExt[i], StringComparison.OrdinalIgnoreCase))
                    {
                        match = true;
                        break;
                    }
                }
                if (!match) continue;

                string dstFile = Path.Combine(dstFullDir, Path.GetFileName(srcFile));
                bool needCopy = !File.Exists(dstFile) ||
                                new FileInfo(srcFile).Length != new FileInfo(dstFile).Length ||
                                File.GetLastWriteTimeUtc(srcFile) > File.GetLastWriteTimeUtc(dstFile);
                if (needCopy)
                {
                    File.Copy(srcFile, dstFile, true);
                }
            }
        }
    }

    static void ConfigureCharacterImporters()
    {
        foreach (var path in FindFbxAssetPaths(TargetRoot + "/Characters"))
        {
            var importer = AssetImporter.GetAtPath(path) as ModelImporter;
            if (importer == null) continue;

            ExtractEmbeddedTexturesIfNeeded(importer, path);

            bool dirty = false;
            if (importer.animationType != ModelImporterAnimationType.Human)
            {
                importer.animationType = ModelImporterAnimationType.Human;
                importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
                dirty = true;
            }
            if (!importer.isReadable) { importer.isReadable = true; dirty = true; }
            if (dirty) importer.SaveAndReimport();
        }
    }

    static void ConfigureWeaponImporters()
    {
        foreach (var path in FindFbxAssetPaths(TargetRoot + "/Weapons"))
        {
            var importer = AssetImporter.GetAtPath(path) as ModelImporter;
            if (importer == null) continue;

            ExtractEmbeddedTexturesIfNeeded(importer, path);

            bool dirty = false;
            if (importer.animationType != ModelImporterAnimationType.None)
            {
                importer.animationType = ModelImporterAnimationType.None;
                dirty = true;
            }
            if (!importer.isReadable) { importer.isReadable = true; dirty = true; }
            if (dirty) importer.SaveAndReimport();
        }
    }

    static void ConfigureAnimationImporters()
    {
        foreach (var path in FindFbxAssetPaths(TargetRoot + "/Animations"))
        {
            var importer = AssetImporter.GetAtPath(path) as ModelImporter;
            if (importer == null) continue;

            if (importer.animationType != ModelImporterAnimationType.Human || !importer.importAnimation)
            {
                importer.animationType = ModelImporterAnimationType.Human;
                importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
                importer.importAnimation = true;
                importer.SaveAndReimport();
            }

            string fileName = Path.GetFileNameWithoutExtension(path);
            bool shouldLoop = fileName.IndexOf("Idle", StringComparison.OrdinalIgnoreCase) >= 0 ||
                              fileName.IndexOf("Run", StringComparison.OrdinalIgnoreCase) >= 0 ||
                              fileName.IndexOf("Walk", StringComparison.OrdinalIgnoreCase) >= 0;

            var clips = importer.clipAnimations;
            if (clips == null || clips.Length == 0) clips = importer.defaultClipAnimations;
            if (clips != null && clips.Length > 0)
            {
                bool changed = false;
                for (int i = 0; i < clips.Length; i++)
                {
                    if (clips[i].loopTime != shouldLoop)
                    {
                        clips[i].loopTime = shouldLoop;
                        clips[i].loopPose = shouldLoop;
                        changed = true;
                    }
                }
                if (changed)
                {
                    importer.clipAnimations = clips;
                    importer.SaveAndReimport();
                }
            }
        }
    }

    static void ConfigureWarhorseImporters()
    {
        foreach (var path in FindFbxAssetPaths(TargetRoot + "/Warhorse"))
        {
            var importer = AssetImporter.GetAtPath(path) as ModelImporter;
            if (importer == null) continue;

            ExtractEmbeddedTexturesIfNeeded(importer, path);

            bool dirty = false;
            if (importer.animationType != ModelImporterAnimationType.Generic)
            {
                importer.animationType = ModelImporterAnimationType.Generic;
                dirty = true;
            }
            if (!importer.isReadable) { importer.isReadable = true; dirty = true; }
            if (dirty) importer.SaveAndReimport();

            var clips = importer.clipAnimations;
            if (clips == null || clips.Length == 0) clips = importer.defaultClipAnimations;
            if (clips != null && clips.Length > 0)
            {
                bool changed = false;
                for (int i = 0; i < clips.Length; i++)
                {
                    string cn = clips[i].name ?? "";
                    bool loop = cn.IndexOf("Death", StringComparison.OrdinalIgnoreCase) < 0 &&
                                cn.IndexOf("Die", StringComparison.OrdinalIgnoreCase) < 0;
                    if (clips[i].loopTime != loop)
                    {
                        clips[i].loopTime = loop;
                        clips[i].loopPose = loop;
                        changed = true;
                    }
                }
                if (changed)
                {
                    importer.clipAnimations = clips;
                    importer.SaveAndReimport();
                }
            }
        }
    }

    static void ExtractEmbeddedTexturesIfNeeded(ModelImporter importer, string fbxAssetPath)
    {
        string dir = Path.GetDirectoryName(fbxAssetPath)?.Replace('\\', '/') ?? TargetRoot;
        string texFolder = dir + "/Textures";
        EnsureFolder(texFolder);
        try
        {
            importer.ExtractTextures(texFolder);
        }
        catch
        {
            // Ignore if FBX has no embedded textures or textures were already extracted
        }
    }

    static Dictionary<string, Material> BuildPbrMaterialsForFolder(string folder, Material templateMat)
    {
        var map = new Dictionary<string, Material>(StringComparer.OrdinalIgnoreCase);
        if (!AssetDatabase.IsValidFolder(folder)) return map;

        string matFolder = folder + "/Materials";
        EnsureFolder(matFolder);

        var texGuids = AssetDatabase.FindAssets("t:Texture2D", new[] { folder });
        var allTextures = new List<Texture2D>();
        foreach (var g in texGuids)
        {
            string p = AssetDatabase.GUIDToAssetPath(g);
            if (p.IndexOf("Normal", StringComparison.OrdinalIgnoreCase) >= 0 ||
                p.IndexOf("_n.", StringComparison.OrdinalIgnoreCase) >= 0 ||
                p.IndexOf("_nrm", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                var ti = AssetImporter.GetAtPath(p) as TextureImporter;
                if (ti != null && ti.textureType != TextureImporterType.NormalMap)
                {
                    ti.textureType = TextureImporterType.NormalMap;
                    ti.SaveAndReimport();
                }
            }
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(p);
            if (tex != null) allTextures.Add(tex);
        }

        var modelPaths = FindFbxAssetPaths(folder);
        foreach (var fbxPath in modelPaths)
        {
            string stem = Path.GetFileNameWithoutExtension(fbxPath);
            var mat = new Material(templateMat)
            {
                name = stem + "_FactionPBR",
                enableInstancing = true
            };
            mat.SetFloat("_UseVAT", 0f);

            var relevant = modelPaths.Count==1 ? allTextures :
                allTextures.FindAll(t=>t.name.StartsWith(stem+"_",StringComparison.OrdinalIgnoreCase) ||
                    t.name.StartsWith(stem+"-",StringComparison.OrdinalIgnoreCase) ||
                    t.name.Equals(stem,StringComparison.OrdinalIgnoreCase));
            Texture2D albedo = MatchTexture(relevant, stem, new[] { "BaseColor", "Albedo", "Diffuse", "Color", "" }, new[] { "Normal", "_n.", "_nrm", "Bump", "Metallic", "Metal", "Mask", "Roughness", "ORM" });
            Texture2D normal = MatchTexture(relevant, stem, new[] { "Normal", "_n", "Nrm", "Bump" }, Array.Empty<string>());
            Texture2D metal = MatchTexture(relevant, stem, new[] { "Metallic", "Metal", "ORM", "Mask" }, Array.Empty<string>());

            // Also check embedded sub-asset textures inside the FBX itself
            foreach (var sub in AssetDatabase.LoadAllAssetsAtPath(fbxPath))
            {
                if (sub is Texture2D subTex)
                {
                    string sn = subTex.name;
                    if (normal == null && (sn.IndexOf("Normal", StringComparison.OrdinalIgnoreCase) >= 0 || sn.IndexOf("Bump", StringComparison.OrdinalIgnoreCase) >= 0))
                        normal = subTex;
                    else if (metal == null && (sn.IndexOf("Metal", StringComparison.OrdinalIgnoreCase) >= 0 || sn.IndexOf("ORM", StringComparison.OrdinalIgnoreCase) >= 0))
                        metal = subTex;
                    else if (albedo == null)
                        albedo = subTex;
                }
            }

            if (albedo != null) mat.SetTexture("_MainTex", albedo);
            if (normal != null) mat.SetTexture("_BumpMap", normal);
            if (metal != null)
            {
                mat.SetTexture("_MetallicGlossMap", metal);
                mat.SetFloat("_HasMetallicMap", 1f);
            }

            string matPath = $"{matFolder}/{stem}_FactionPBR.mat";
            StoreOrOverwriteAsset(mat, matPath);
            map[stem] = AssetDatabase.LoadAssetAtPath<Material>(matPath);
        }
        return map;
    }

    static Texture2D MatchTexture(List<Texture2D> pool, string stem, string[] includeKeys, string[] excludeKeys)
    {
        for (int pass = 0; pass < 2; pass++)
        {
            for (int k = 0; k < includeKeys.Length; k++)
            {
                string inc = includeKeys[k];
                foreach (var tex in pool)
                {
                    string n = tex.name;
                    if (pass == 0 && n.IndexOf(stem, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    if (!string.IsNullOrEmpty(inc) && n.IndexOf(inc, StringComparison.OrdinalIgnoreCase) < 0) continue;

                    bool excluded = false;
                    for (int e = 0; e < excludeKeys.Length; e++)
                    {
                        if (n.IndexOf(excludeKeys[e], StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            excluded = true;
                            break;
                        }
                    }
                    if (!excluded) return tex;
                }
            }
        }
        return null;
    }

    static Material ResolveMaterialForAsset(GameObject prefab, Dictionary<string, Material> map, Material fallback)
    {
        if (prefab != null && map != null && map.TryGetValue(prefab.name, out var m) && m != null)
            return m;
        return fallback;
    }

    static GameObject CreateConfiguredPrefabVariant(
        GameObject sourceFbx,
        string targetPrefabPath,
        Dictionary<string, Material> matMap,
        RuntimeAnimatorController controller)
    {
        var inst = UnityEngine.Object.Instantiate(sourceFbx);
        inst.name = Path.GetFileNameWithoutExtension(targetPrefabPath);
        try
        {
            var mat = ResolveMaterialForAsset(sourceFbx, matMap, null);
            if (mat != null)
            {
                foreach (var r in inst.GetComponentsInChildren<Renderer>(true))
                {
                    var shared = new Material[r.sharedMaterials.Length];
                    for (int i = 0; i < shared.Length; i++) shared[i] = mat;
                    r.sharedMaterials = shared;
                }
            }
            var anim = inst.GetComponentInChildren<Animator>();
            if (anim != null && controller != null)
                anim.runtimeAnimatorController = controller;

            SpringBoneChain.AttachAutoChains(inst.transform);
            return PrefabUtility.SaveAsPrefabAsset(inst, targetPrefabPath);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(inst);
        }
    }

    static AnimatorController BuildLocomotionController(
        string controllerPath,
        AnimationClip idle,
        AnimationClip run,
        AnimationClip attack,
        string attackParameter = "Thrust")
    {
        if (AssetDatabase.LoadAssetAtPath<AnimatorController>(controllerPath) != null)
            AssetDatabase.DeleteAsset(controllerPath);

        var controller = AnimatorController.CreateAnimatorControllerAtPath(controllerPath);
        controller.AddParameter("Speed", AnimatorControllerParameterType.Float);
        controller.AddParameter("Thrust", AnimatorControllerParameterType.Float);
        controller.AddParameter("Rear", AnimatorControllerParameterType.Float);

        var sm = controller.layers[0].stateMachine;
        AnimatorState blendState = controller.CreateBlendTreeInController("Locomotion", out var tree, 0);
        tree.blendType = BlendTreeType.Simple1D;
        tree.blendParameter = "Speed";
        if (idle != null) tree.AddChild(idle, 0f);
        if (run != null) tree.AddChild(run, 1f);
        else if (idle != null) tree.AddChild(idle, 1f);

        if (attack != null)
        {
            var atkState = sm.AddState(attackParameter);
            atkState.motion = attack;
            var toAtk = blendState.AddTransition(atkState);
            toAtk.AddCondition(AnimatorConditionMode.Greater, 0.45f, attackParameter);
            toAtk.hasExitTime = false;
            toAtk.duration = 0.1f;

            var toLoco = atkState.AddTransition(blendState);
            toLoco.hasExitTime = true;
            toLoco.exitTime = 0.88f;
            toLoco.duration = 0.12f;
        }

        EditorUtility.SetDirty(controller);
        return controller;
    }

    static void EstimateBowTips(GameObject bowPrefab, out Vector3 upperTip, out Vector3 lowerTip)
    {
        upperTip = new Vector3(0f, 0.62f, -0.08f);
        lowerTip = new Vector3(0f, -0.62f, -0.08f);
        var mf = bowPrefab.GetComponentInChildren<MeshFilter>();
        if (mf != null && mf.sharedMesh != null)
        {
            Bounds b = mf.sharedMesh.bounds;
            if (b.size.y > 0.25f)
            {
                upperTip = new Vector3(b.center.x, b.max.y * 0.94f, b.min.z * 0.85f);
                lowerTip = new Vector3(b.center.x, b.min.y * 0.94f, b.min.z * 0.85f);
            }
        }
    }

    static List<string> FindFbxAssetPaths(string folder)
    {
        var list = new List<string>();
        if (!AssetDatabase.IsValidFolder(folder)) return list;
        foreach (var guid in AssetDatabase.FindAssets("t:Model", new[] { folder }))
        {
            string p = AssetDatabase.GUIDToAssetPath(guid);
            if (p.EndsWith(".fbx", StringComparison.OrdinalIgnoreCase))
                list.Add(p);
        }
        return list;
    }

    static GameObject FindFbxPrefab(string folder, params string[] keywords)
    {
        var paths = FindFbxAssetPaths(folder);
        for (int k = 0; k < keywords.Length; k++)
        {
            foreach (var p in paths)
            {
                string name = Path.GetFileNameWithoutExtension(p);
                if (string.Equals(name, keywords[k], StringComparison.OrdinalIgnoreCase))
                    return AssetDatabase.LoadAssetAtPath<GameObject>(p);
            }
            foreach (var p in paths)
            {
                string name = Path.GetFileNameWithoutExtension(p);
                if (name.IndexOf(keywords[k], StringComparison.OrdinalIgnoreCase) >= 0)
                    return AssetDatabase.LoadAssetAtPath<GameObject>(p);
            }
        }
        return null;
    }

    static AnimationClip FindAnimationClip(string folder, params string[] keywords)
    {
        var paths = FindFbxAssetPaths(folder);
        for (int k = 0; k < keywords.Length; k++)
        {
            foreach (var p in paths)
            {
                string name = Path.GetFileNameWithoutExtension(p);
                if (name.IndexOf(keywords[k], StringComparison.OrdinalIgnoreCase) < 0) continue;
                var clip = FirstValidClipAtPath(p);
                if (clip != null) return clip;
            }
        }
        return null;
    }

    static AnimationClip FindClipInsideAsset(string assetPath, params string[] keywords)
    {
        var all = AssetDatabase.LoadAllAssetsAtPath(assetPath);
        for (int k = 0; k < keywords.Length; k++)
        {
            foreach (var obj in all)
            {
                if (obj is AnimationClip clip && !clip.name.StartsWith("__preview__", StringComparison.OrdinalIgnoreCase))
                {
                    if (clip.name.IndexOf(keywords[k], StringComparison.OrdinalIgnoreCase) >= 0)
                        return clip;
                }
            }
        }
        return null;
    }

    static AnimationClip FirstValidClipAtPath(string assetPath)
    {
        foreach (var obj in AssetDatabase.LoadAllAssetsAtPath(assetPath))
        {
            if (obj is AnimationClip clip && !clip.name.StartsWith("__preview__", StringComparison.OrdinalIgnoreCase))
                return clip;
        }
        return null;
    }

    static void StoreOrOverwriteAsset(UnityEngine.Object obj, string path)
    {
        var existing = AssetDatabase.LoadAssetAtPath(path, obj.GetType());
        if (existing != null)
        {
            string keepName = existing.name;
            EditorUtility.CopySerialized(obj, existing);
            existing.name = keepName;
            EditorUtility.SetDirty(existing);
            UnityEngine.Object.DestroyImmediate(obj);
        }
        else
        {
            AssetDatabase.CreateAsset(obj, path);
        }
    }

    static void EnsureFolder(string assetFolderPath)
    {
        string[] parts = assetFolderPath.Split('/');
        string cur = parts[0];
        for (int i = 1; i < parts.Length; i++)
        {
            string next = cur + "/" + parts[i];
            if (!AssetDatabase.IsValidFolder(next))
                AssetDatabase.CreateFolder(cur, parts[i]);
            cur = next;
        }
    }
}
