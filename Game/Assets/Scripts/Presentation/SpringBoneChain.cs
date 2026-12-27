using System;
using System.Collections.Generic;
using Fenghuo.Game.Core;
using UnityEngine;

namespace Fenghuo.Game.Presentation
{
    /// <summary>
    /// 纯 C# 零第三方依赖 Verlet 弹簧骨骼链（含球形躯干防穿模碰撞 + 冲锋行进风场力）。
    /// 自动识别 Cape / Cloak / Hair / Ponytail / Ribbon 子骨骼链。
    /// </summary>
    public sealed class SpringBoneChain : MonoBehaviour
    {
        static readonly string[] DynamicChainKeywords =
        {
            "Cape", "Cloak", "Hair", "Ponytail", "Ribbon", "Mantle", "Tassel", "Plume"
        };

        [InspectorName("骨骼链节点")] public Transform[] joints;
        [InspectorName("躯干防穿模球心")] public Transform torsoCollider;
        [InspectorName("躯干防穿模半径 (米)"), Range(0.05f, 1.0f)] public float torsoRadius = 0.24f;
        [InspectorName("节点碰撞半径 (米)"), Range(0.01f, 0.2f)] public float nodeRadius = 0.03f;
        [InspectorName("回弹刚度"), Range(0.01f, 0.95f)] public float stiffness = 0.22f;
        [InspectorName("空气阻尼"), Range(0.01f, 0.6f)] public float drag = 0.12f;
        [InspectorName("重力加速度"), Range(0f, 20f)] public float gravity = 5.6f;

        public Vector3 ExternalWind { get; set; }

        Quaternion[] restLocalRotations;
        Vector3[] restLocalChildDirs;
        float[] boneLengths;
        Vector3[] currPos;
        Vector3[] prevPos;
        bool initialized;
        Vector3 lastRootWorldPos;

        public static int AttachAutoChains(Transform characterRoot, Transform torsoCenter = null, float colliderRadius = 0.24f)
        {
            if (characterRoot == null) return 0;
            if (torsoCenter == null)
            {
                torsoCenter = HeroRigController.FindBoneFuzzy(characterRoot, new[] { "Spine1", "Spine2", "Chest", "Spine" });
                if (torsoCenter == null) torsoCenter = characterRoot;
            }

            var visited = new HashSet<Transform>();
            var all = characterRoot.GetComponentsInChildren<Transform>(true);
            int created = 0;

            foreach (var t in all)
            {
                if (t == characterRoot || visited.Contains(t) || t.childCount == 0) continue;
                if (!MatchesDynamicKeyword(t.name)) continue;
                // Only start a chain at the highest matching ancestor
                if (t.parent != null && t.parent != characterRoot && MatchesDynamicKeyword(t.parent.name)) continue;

                var chainNodes = CollectLinearChain(t, visited);
                if (chainNodes.Count < 2) continue;

                var chain = t.GetComponent<SpringBoneChain>();
                if (chain == null) chain = t.gameObject.AddComponent<SpringBoneChain>();
                chain.ConfigureChain(chainNodes.ToArray(), torsoCenter, colliderRadius);
                created++;
            }
            return created;
        }

        static bool MatchesDynamicKeyword(string boneName)
        {
            if (string.IsNullOrEmpty(boneName)) return false;
            for (int i = 0; i < DynamicChainKeywords.Length; i++)
            {
                if (boneName.IndexOf(DynamicChainKeywords[i], StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            }
            return false;
        }

        static List<Transform> CollectLinearChain(Transform head, HashSet<Transform> visited)
        {
            var list = new List<Transform>(8);
            var cur = head;
            while (cur != null && list.Count < 16)
            {
                list.Add(cur);
                visited.Add(cur);
                cur = cur.childCount > 0 ? cur.GetChild(0) : null;
            }
            return list;
        }

        public void ConfigureChain(Transform[] chainJoints, Transform colliderCenter, float colliderRadius = 0.24f)
        {
            joints = chainJoints;
            torsoCollider = colliderCenter;
            torsoRadius = colliderRadius;
            initialized = false;
            InitializeState();
        }

        public void InitializeState()
        {
            if (joints == null || joints.Length < 2) return;
            int n = joints.Length;
            restLocalRotations = new Quaternion[n];
            restLocalChildDirs = new Vector3[n];
            boneLengths = new float[n];
            currPos = new Vector3[n];
            prevPos = new Vector3[n];

            for (int i = 0; i < n; i++)
            {
                var j = joints[i];
                if (j == null) return;
                restLocalRotations[i] = j.localRotation;
                currPos[i] = prevPos[i] = j.position;
                if (i + 1 < n && joints[i + 1] != null)
                {
                    Vector3 localChild = joints[i + 1].localPosition;
                    restLocalChildDirs[i] = localChild.sqrMagnitude > 1e-6f ? localChild.normalized : Vector3.down;
                    boneLengths[i + 1] = Mathf.Max(0.02f, Vector3.Distance(j.position, joints[i + 1].position));
                }
            }
            lastRootWorldPos = joints[0].position;
            initialized = true;
        }

        void LateUpdate()
        {
            if (!initialized) InitializeState();
            if (!initialized) return;

            float dt = Mathf.Clamp(Time.deltaTime, 0.001f, 0.04f);
            Vector3 rootVel = (joints[0].position - lastRootWorldPos) / dt;
            lastRootWorldPos = joints[0].position;

            float t = Time.time;
            Vector3 turbulence = new Vector3(
                Mathf.Sin(t * 5.3f + joints[0].position.x) * 0.45f,
                Mathf.Cos(t * 4.1f) * 0.18f,
                Mathf.Cos(t * 6.1f + joints[0].position.z) * 0.45f);
            Vector3 slipstreamWind = -rootVel * 1.45f + turbulence + ExternalWind;
            StepPhysics(dt, slipstreamWind);
        }

        public void StepPhysics(float dt, Vector3 worldWindForce)
        {
            if (!initialized) InitializeState();
            if (!initialized || joints == null || joints.Length < 2) return;
            dt = Mathf.Clamp(dt, 0.0005f, 0.05f);

            int n = joints.Length;
            // Restore bind local rotations so parent pose drives rest target
            for (int i = 0; i < n - 1; i++)
            {
                if (joints[i] != null)
                    joints[i].localRotation = restLocalRotations[i];
            }

            currPos[0] = prevPos[0] = joints[0].position;
            float dtSq = dt * dt;
            Vector3 gravityVec = Vector3.down * gravity;

            for (int i = 1; i < n; i++)
            {
                var parent = joints[i - 1];
                Vector3 animatedRestWorld = parent.TransformPoint(restLocalChildDirs[i - 1] * boneLengths[i]);
                Vector3 inertia = (currPos[i] - prevPos[i]) * (1f - Mathf.Clamp01(drag));
                prevPos[i] = currPos[i];

                Vector3 next = currPos[i] + inertia + (gravityVec + worldWindForce) * dtSq;
                next = Vector3.Lerp(next, animatedRestWorld, Mathf.Clamp01(stiffness));

                // Spherical torso anti-penetration collision
                if (torsoCollider != null)
                {
                    float minDist = torsoRadius + nodeRadius;
                    Vector3 offset = next - torsoCollider.position;
                    float dist = offset.magnitude;
                    if (dist < minDist)
                    {
                        Vector3 pushDir = dist > 1e-4f ? (offset / dist) : parent.forward;
                        if (pushDir.sqrMagnitude < 1e-4f) pushDir = Vector3.back;
                        next = torsoCollider.position + pushDir.normalized * minDist;
                    }
                }

                // Enforce inextensible segment length from parent joint
                Vector3 seg = next - currPos[i - 1];
                float segLen = seg.magnitude;
                Vector3 dir = segLen > 1e-5f ? (seg / segLen) : (animatedRestWorld - currPos[i - 1]).normalized;
                if (dir.sqrMagnitude < 1e-5f) dir = Vector3.down;
                currPos[i] = currPos[i - 1] + dir * boneLengths[i];

                // Rotate parent joint to aim towards simulated child position
                Vector3 restWorldDir = parent.TransformDirection(restLocalChildDirs[i - 1]);
                if (restWorldDir.sqrMagnitude > 1e-5f)
                {
                    Quaternion aim = Quaternion.FromToRotation(restWorldDir.normalized, dir);
                    parent.rotation = aim * parent.rotation;
                }
            }
        }
    }
}
