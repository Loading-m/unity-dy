using System;
using System.Collections.Generic;
using Fenghuo.Game.Core;
using UnityEngine;

namespace Fenghuo.Game.Presentation
{
    /// <summary>
    /// 外部 FBX 骑将主将与真骨骼弓手运行时总控组件：
    /// 负责战马鞍座自动挂点、左右手独立兵器绑定、四国阵营换色、动态弓弦与披风发束物理飘动。
    /// </summary>
    public sealed class HeroRigController : MonoBehaviour
    {
        static readonly string[] SaddleKeywords = { "Saddle", "Mount", "RiderSocket", "Spine2", "Spine1", "Back", "Chest" };
        static readonly string[] RightHandKeywords = { "RightHand", "Hand_R", "R_Hand", "Bip001 R Hand" };
        static readonly string[] LeftHandKeywords = { "LeftHand", "Hand_L", "L_Hand", "Bip001 L Hand" };
        static readonly string[] TipKeywords = { "LanceTip", "WeaponTip", "BladeTip", "SpearTip" };
        static readonly string[] BaseKeywords = { "BladeBase", "WeaponBase", "LanceBase" };
        static readonly int Speed = Animator.StringToHash("Speed");
        static readonly int Rear = Animator.StringToHash("Rear");
        static readonly int Thrust = Animator.StringToHash("Thrust");

        [InspectorName("战马实例根节点")] public GameObject horseInstance;
        [InspectorName("骑将实例根节点")] public GameObject riderInstance;
        [InspectorName("右手主武器实例")] public GameObject rightWeaponInstance;
        [InspectorName("左手副武器/战弓实例")] public GameObject leftWeaponInstance;
        [InspectorName("战马动画器")] public Animator horseAnimator;
        [InspectorName("骑将动画器")] public Animator riderAnimator;
        [InspectorName("动态弓弦控制器")] public DynamicBowstring bowstring;

        readonly List<Renderer> allRenderers = new List<Renderer>(16);
        readonly List<SpringBoneChain> springChains = new List<SpringBoneChain>(8);
        MaterialPropertyBlock teamBlock;
        Vector3 lastWorldPos;
        Transform seat, hips, tipMarker, baseMarker;
        Vector3 seatOffset, weaponEnd, riderStart;
        Quaternion riderRotation;
        float thrust, run, rear;
        bool posed, falling;
        int horseParams, riderParams;

        public bool HasMountedWeapon => rightWeaponInstance != null && weaponEnd.sqrMagnitude > 0.001f;
        public float MountedReach { get; private set; } = 2.48f;
        public Vector3 WeaponBaseWorld => baseMarker ? baseMarker.position :
            rightWeaponInstance ? Vector3.Lerp(rightWeaponInstance.transform.position, WeaponTipWorld, 0.65f)
                                : transform.position;

        public Vector3 WeaponTipWorld => tipMarker ? tipMarker.position :
            rightWeaponInstance ? rightWeaponInstance.transform.TransformPoint(weaponEnd) : transform.position;

        // Prefer authored sockets. For an unmarked FBX, infer the long axis once
        // in grip space, including rotated child meshes and off-centre pivots.
        void MeasureWeapon(Transform grip)
        {
            tipMarker = FindBoneFuzzy(grip, TipKeywords);
            baseMarker = FindBoneFuzzy(grip, BaseKeywords);
            if (tipMarker) weaponEnd = grip.InverseTransformPoint(tipMarker.position);
            else
            {
                var bounds = new Bounds(Vector3.zero, Vector3.zero);
                foreach (var mesh in grip.GetComponentsInChildren<Renderer>(true))
                {
                    if (!(mesh is MeshRenderer || mesh is SkinnedMeshRenderer)) continue;
                    var matrix = grip.worldToLocalMatrix * mesh.localToWorldMatrix;
                    var b = mesh.localBounds;
                    for (int i = 0; i < 8; ++i)
                        bounds.Encapsulate(matrix.MultiplyPoint3x4(new Vector3(
                            (i & 1) == 0 ? b.min.x : b.max.x, (i & 2) == 0 ? b.min.y : b.max.y,
                            (i & 4) == 0 ? b.min.z : b.max.z)));
                }
                int axis = bounds.size.x > bounds.size.y ? 0 : 1;
                if (bounds.size.z > bounds.size[axis]) axis = 2;
                weaponEnd = bounds.center;
                weaponEnd[axis] = bounds.max[axis] >= -bounds.min[axis] ? bounds.max[axis] : bounds.min[axis];
            }
            float length = grip.TransformVector(weaponEnd).magnitude;
            MountedReach = Mathf.Clamp(0.3f + 0.84f * length, 1.1f, 4.8f);
        }

        static int ConfigureAnimator(Animator animator, RuntimeAnimatorController controller, int action)
        {
            if (!animator) return 0;
            if (controller) animator.runtimeAnimatorController = controller;
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            if (!animator.runtimeAnimatorController) return 0;
            int mask = 0;
            foreach (var parameter in animator.parameters)
            {
                if (parameter.type != AnimatorControllerParameterType.Float) continue;
                if (parameter.nameHash == Speed) mask |= 1;
                if (parameter.nameHash == action) mask |= 2;
            }
            return mask;
        }

        public static Transform FindBoneFuzzy(Transform root, string[] keywords)
        {
            if (root == null || keywords == null) return null;
            var transforms = root.GetComponentsInChildren<Transform>(true);
            for (int k = 0; k < keywords.Length; k++)
            {
                string key = keywords[k];
                for (int i = 0; i < transforms.Length; i++)
                {
                    var t = transforms[i];
                    if (t != null && t.name.IndexOf(key, StringComparison.OrdinalIgnoreCase) >= 0)
                        return t;
                }
            }
            return null;
        }

        public static HeroRigController SpawnMountedHero(
            ExternalModelCatalog catalog,
            Color teamColor,
            bool useBow = false,
            Transform parent = null)
        {
            if (catalog == null || !catalog.HasLiveCavalry) return null;
            var rootGo = new GameObject("ExternalMountedHero");
            if (parent != null) rootGo.transform.SetParent(parent, false);
            var controller = rootGo.AddComponent<HeroRigController>();
            controller.AssembleMountedRig(catalog, teamColor, useBow);
            return controller;
        }

        public void AssembleMountedRig(ExternalModelCatalog catalog, Color teamColor, bool useBow = false)
        {
            if (catalog == null) return;

            if (catalog.warhorsePrefab != null)
            {
                horseInstance = Instantiate(catalog.warhorsePrefab, transform);
                horseInstance.name = "Warhorse";
                horseInstance.transform.localPosition = Vector3.zero;
                horseInstance.transform.localRotation = Quaternion.identity;
                horseAnimator = horseInstance.GetComponentInChildren<Animator>();
                horseParams = ConfigureAnimator(horseAnimator, catalog.horseAnimator, Rear);
                SpringBoneChain.AttachAutoChains(horseInstance.transform, horseInstance.transform, 0.36f);
            }

            Transform mountParent = transform;
            Vector3 mountLocalOffset = catalog.saddleFallbackOffset;
            if (horseInstance != null)
            {
                var saddleBone = FindBoneFuzzy(horseInstance.transform, SaddleKeywords);
                if (saddleBone != null && saddleBone != horseInstance.transform)
                {
                    mountParent = saddleBone;
                    mountLocalOffset = saddleBone.name.IndexOf("Saddle", StringComparison.OrdinalIgnoreCase) >= 0
                        ? Vector3.zero
                        : new Vector3(0f, 0.22f, -0.04f);
                }
            }

            if (catalog.marshalPrefab != null)
            {
                seat = mountParent;
                seatOffset = mountLocalOffset;
                riderInstance = Instantiate(catalog.marshalPrefab, transform);
                riderInstance.name = "MarshalRider";
                riderInstance.transform.position = seat.TransformPoint(seatOffset);
                // Bone axes and unit scales differ between horse and humanoid FBXs.
                riderInstance.transform.SetParent(seat, true);
                riderAnimator = riderInstance.GetComponentInChildren<Animator>();
                riderParams = ConfigureAnimator(riderAnimator, catalog.riderAnimator, Thrust);
                hips = riderAnimator && riderAnimator.isHuman ? riderAnimator.GetBoneTransform(HumanBodyBones.Hips) :
                    FindBoneFuzzy(riderInstance.transform, new[] { "Hips", "Pelvis" });
                if (hips) riderInstance.transform.position += seat.TransformPoint(seatOffset) - hips.position;

                AttachWeapons(
                    useBow ? null : (catalog.lancePrefab ? catalog.lancePrefab :
                        catalog.pikeWeaponPrefab ? catalog.pikeWeaponPrefab : catalog.saberPrefab),
                    useBow ? catalog.bowWeaponPrefab : catalog.shieldPrefab,
                    useBow,
                    catalog.upperBowTip,
                    catalog.lowerBowTip);

                SpringBoneChain.AttachAutoChains(riderInstance.transform);
            }

            transform.localScale = Vector3.one * Mathf.Max(0.2f, catalog.cavalryScale);
            CacheRenderersAndChains();
            SetTeamColor(teamColor);
            lastWorldPos = transform.position;
        }

        public void AttachWeapons(
            GameObject rightHandPrefab,
            GameObject leftHandPrefab,
            bool enableDynamicBowstring = false,
            Vector3 upperTip = default,
            Vector3 lowerTip = default)
        {
            Transform targetRoot = riderInstance != null ? riderInstance.transform : transform;
            Animator anim = riderAnimator != null ? riderAnimator : targetRoot.GetComponentInChildren<Animator>();

            Transform rightHand = anim != null && anim.isHuman ? anim.GetBoneTransform(HumanBodyBones.RightHand) : null;
            if (rightHand == null) rightHand = FindBoneFuzzy(targetRoot, RightHandKeywords);

            Transform leftHand = anim != null && anim.isHuman ? anim.GetBoneTransform(HumanBodyBones.LeftHand) : null;
            if (leftHand == null) leftHand = FindBoneFuzzy(targetRoot, LeftHandKeywords);

            if (rightHandPrefab != null && rightHand != null)
            {
                rightWeaponInstance = Instantiate(rightHandPrefab, transform);
                rightWeaponInstance.transform.SetParent(rightHand, true);
                rightWeaponInstance.name = rightHandPrefab.name;
                rightWeaponInstance.transform.localPosition = Vector3.zero;
                rightWeaponInstance.transform.localRotation = Quaternion.identity;
                MeasureWeapon(rightWeaponInstance.transform);
            }

            if (leftHandPrefab != null && leftHand != null)
            {
                leftWeaponInstance = Instantiate(leftHandPrefab, transform);
                leftWeaponInstance.transform.SetParent(leftHand, true);
                leftWeaponInstance.name = leftHandPrefab.name;
                leftWeaponInstance.transform.localPosition = Vector3.zero;
                leftWeaponInstance.transform.localRotation = Quaternion.identity;

                if (enableDynamicBowstring)
                {
                    bowstring = leftWeaponInstance.GetComponent<DynamicBowstring>();
                    if (bowstring == null) bowstring = leftWeaponInstance.AddComponent<DynamicBowstring>();
                    Vector3 up = upperTip.sqrMagnitude > 1e-5f ? upperTip : new Vector3(0f, 0.62f, -0.08f);
                    Vector3 low = lowerTip.sqrMagnitude > 1e-5f ? lowerTip : new Vector3(0f, -0.62f, -0.08f);
                    bowstring.Configure(leftWeaponInstance.transform, anim, up, low);
                }
            }

            CacheRenderersAndChains();
        }

        void CacheRenderersAndChains()
        {
            allRenderers.Clear();
            GetComponentsInChildren(true, allRenderers);
            springChains.Clear();
            GetComponentsInChildren(true, springChains);
        }

        public void SetTeamColor(Color teamColor)
        {
            if (teamBlock == null) teamBlock = new MaterialPropertyBlock();
            if (allRenderers.Count == 0) CacheRenderersAndChains();

            for (int i = 0; i < allRenderers.Count; i++)
            {
                var r = allRenderers[i];
                if (r == null || r is LineRenderer) continue;
                r.GetPropertyBlock(teamBlock);
                teamBlock.SetColor("_Team", teamColor);
                r.SetPropertyBlock(teamBlock);
            }
        }

        public void DrivePose(Vector3 worldPos, float yawDegrees, float scale, float run01,
            float thrust01, float rear01, float bowPull01 = 0f, float lean = 0f, bool paused = false)
        {
            if (falling) return;
            var delta = worldPos - lastWorldPos;
            bool teleport = !posed || delta.sqrMagnitude > 9f;
            lastWorldPos = worldPos;
            posed = true;
            transform.SetPositionAndRotation(worldPos, Quaternion.Euler(0f, yawDegrees, lean));
            transform.localScale = Vector3.one * Mathf.Max(0.01f, scale);

            run = Mathf.Clamp01(run01);
            thrust = Mathf.Clamp(thrust01, -0.28f, 1f);
            rear = Mathf.Clamp01(rear01);
            DriveAnimator(horseAnimator, horseParams, Rear, rear, paused);
            DriveAnimator(riderAnimator, riderParams, Thrust, Mathf.Max(0f, thrust), paused);

            if (bowstring) bowstring.drawWeight = Mathf.Clamp01(bowPull01);
            Vector3 wind = teleport ? Vector3.zero :
                Vector3.ClampMagnitude(-delta * (0.65f / Mathf.Max(Time.deltaTime, 0.001f)), 12f);
            foreach (var chain in springChains)
            {
                if (!chain) continue;
                chain.enabled = !paused;
                if (teleport) chain.InitializeState();
                chain.ExternalWind = wind;
            }
        }

        void DriveAnimator(Animator animator, int mask, int action, float value, bool paused)
        {
            if (!animator || !animator.runtimeAnimatorController) return;
            animator.speed = paused ? 0f : 1f;
            if ((mask & 1) != 0) animator.SetFloat(Speed, run);
            if ((mask & 2) != 0) animator.SetFloat(action, value);
        }

        public Vector4 MountedArt { get; set; }
        public void FinishPose()
        {
            if (falling) return;
            // Keep the animated pelvis, not the foot-level FBX pivot, on the saddle.
            if (hips) riderInstance.transform.position += seat.TransformPoint(seatOffset) - hips.position;
            if (!HasMountedWeapon) return;
            var grip = rightWeaponInstance.transform;
            // Follow the animated hand. Lower the point from carry to chest height
            // during the same thrust window that controls combat damage.
            var direction = transform.rotation *
                Quaternion.Euler(-25f + 39f * thrust - 6f * run - 17f * rear + MountedArt.y,
                    -6f * thrust + MountedArt.x, 0f) * Vector3.forward;
            grip.rotation = Quaternion.FromToRotation(WeaponTipWorld - grip.position, direction) * grip.rotation;
        }

        // A slain commander keeps the last pose, detached from the saddle.
        // Resolve absolute transforms each frame so paused or repeated draws do not drift.
        public void DriveFall(Vector3 feet, float yaw, float scale, float progress)
        {
            if (!falling)
            {
                falling = true;
                if (horseAnimator) horseAnimator.enabled = false;
                if (riderAnimator) riderAnimator.enabled = false;
                foreach (var chain in springChains) if (chain) chain.enabled = false;
                if (bowstring) bowstring.enabled = false;
                riderInstance.transform.SetParent(transform, true);
                riderStart = riderInstance.transform.localPosition;
                riderRotation = riderInstance.transform.localRotation;
            }
            float t = Mathf.Clamp01(progress);
            var heading = Quaternion.Euler(0f, yaw, 0f);
            var roll = heading * Quaternion.Euler(0f, 0f, 89f * t);
            var pivot = Vector3.up * (1.28f - 0.86f * t) - roll * (Vector3.up * 1.28f);
            transform.SetPositionAndRotation(feet + pivot * scale, roll);
            transform.localScale = Vector3.one * scale;
            var slide = Vector3.Lerp(riderStart, new Vector3(-1.12f, 0.27f, -0.13f), t);
            var tilt = Quaternion.Slerp(riderRotation, Quaternion.Euler(-87f, -32f, 19f), t);
            riderInstance.transform.SetPositionAndRotation(feet + heading * slide * scale, heading * tilt);
        }

        public void Release()
        {
            gameObject.SetActive(false);
            if (Application.isPlaying) Destroy(gameObject);
            else DestroyImmediate(gameObject);
        }
    }
}
