using System;
using System.Collections.Generic;
using Fenghuo.Game.Core;
using UnityEngine;

namespace Fenghuo.Game.Presentation
{
    /// <summary>
    /// 真实动态弓弦组件：每帧在 LateUpdate 用 3 个顶点的 LineRenderer 连接
    /// 上弓弰 -> 右手拉弦指骨 (或静止弦心 + 松手阻尼振动偏移) -> 下弓弰。
    /// </summary>
    [RequireComponent(typeof(LineRenderer))]
    public sealed class DynamicBowstring : MonoBehaviour
    {
        [InspectorName("弓身变换节点")] public Transform bowTransform;
        [InspectorName("右手拉弦指骨")] public Transform drawHandBone;
        [InspectorName("上弓弰局部坐标")] public Vector3 upperBowTip = new Vector3(0f, 0.62f, -0.08f);
        [InspectorName("下弓弰局部坐标")] public Vector3 lowerBowTip = new Vector3(0f, -0.62f, -0.08f);
        [InspectorName("拉弓权重 (0=松弦, 1=满弓)"), Range(0f, 1f)] public float drawWeight;
        [InspectorName("弓弦粗细 (米)"), Range(0.003f, 0.04f)] public float stringWidth = 0.011f;

        LineRenderer line;
        Material runtimeMat;
        float prevDrawWeight;
        float twangDisplacement;
        float twangVelocity;

        static readonly string[] FingerKeywords = { "RightHandIndex", "Index1", "Index", "Middle1", "RightHand" };

        void Awake()
        {
            EnsureInitialized();
        }

        public void EnsureInitialized()
        {
            if (line == null)
            {
                line = GetComponent<LineRenderer>();
                if (line == null) line = gameObject.AddComponent<LineRenderer>();
            }
            if (bowTransform == null) bowTransform = transform;

            line.positionCount = 3;
            line.useWorldSpace = true;
            line.startWidth = stringWidth;
            line.endWidth = stringWidth;
            line.numCapVertices = 2;
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            line.receiveShadows = false;

            if (line.sharedMaterial == null)
            {
                var shader = Shader.Find("Sprites/Default");
                if (shader == null) shader = Shader.Find("Unlit/Color");
                if (shader != null)
                {
                    runtimeMat = new Material(shader) { color = new Color(0.90f, 0.86f, 0.76f, 0.95f) };
                    line.sharedMaterial = runtimeMat;
                }
            }
        }

        public void Configure(Transform bowRoot, Animator archerAnimator, Vector3 upperTipLocal, Vector3 lowerTipLocal)
        {
            bowTransform = bowRoot != null ? bowRoot : transform;
            upperBowTip = upperTipLocal;
            lowerBowTip = lowerTipLocal;

            if (archerAnimator != null)
            {
                Transform finger = null;
                if (archerAnimator.isHuman)
                {
                    finger = archerAnimator.GetBoneTransform(HumanBodyBones.RightIndexProximal);
                    if (finger == null) finger = archerAnimator.GetBoneTransform(HumanBodyBones.RightMiddleProximal);
                    if (finger == null) finger = archerAnimator.GetBoneTransform(HumanBodyBones.RightHand);
                }
                if (finger == null)
                {
                    finger = HeroRigController.FindBoneFuzzy(archerAnimator.transform, FingerKeywords);
                }
                drawHandBone = finger;
            }
            EnsureInitialized();
            StepBowstring(0f);
        }

        public void TriggerReleaseImpulse(float strength = 0.14f)
        {
            twangDisplacement = -Mathf.Clamp(strength, 0.02f, 0.35f);
            twangVelocity = 2.8f;
        }

        void LateUpdate()
        {
            StepBowstring(Mathf.Min(Time.deltaTime, 0.05f));
        }

        public void StepBowstring(float dt)
        {
            EnsureInitialized();
            if (bowTransform == null) return;

            Vector3 pUpper = bowTransform.TransformPoint(upperBowTip);
            Vector3 pLower = bowTransform.TransformPoint(lowerBowTip);
            Vector3 restMid = (pUpper + pLower) * 0.5f;

            float clampedDraw = Mathf.Clamp01(drawWeight);
            if (prevDrawWeight > 0.35f && clampedDraw <= 0.05f)
            {
                TriggerReleaseImpulse(0.12f * prevDrawWeight);
            }
            prevDrawWeight = clampedDraw;

            if (dt > 0f)
            {
                // Under-damped harmonic bowstring vibration on release
                const float stiffness = 920f;
                const float damping = 16f;
                float accel = -stiffness * twangDisplacement - damping * twangVelocity;
                twangVelocity += accel * dt;
                twangDisplacement += twangVelocity * dt;
                if (Mathf.Abs(twangDisplacement) < 1e-4f && Mathf.Abs(twangVelocity) < 1e-3f)
                {
                    twangDisplacement = 0f;
                    twangVelocity = 0f;
                }
            }

            Vector3 recoilAxis = bowTransform.forward;
            if (recoilAxis.sqrMagnitude < 1e-4f) recoilAxis = Vector3.forward;
            Vector3 vibratedRest = restMid + recoilAxis.normalized * twangDisplacement;

            Vector3 nockPos = (drawHandBone != null && clampedDraw > 0.001f)
                ? Vector3.Lerp(vibratedRest, drawHandBone.position, clampedDraw)
                : vibratedRest;

            line.startWidth = stringWidth;
            line.endWidth = stringWidth;
            line.SetPosition(0, pUpper);
            line.SetPosition(1, nockPos);
            line.SetPosition(2, pLower);
        }

        void OnDestroy()
        {
            if (runtimeMat != null)
            {
                if (Application.isPlaying) Destroy(runtimeMat);
                else DestroyImmediate(runtimeMat);
            }
        }
    }
}
