using System;
using System.Collections.Generic;
using Unity.Collections;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace lilMCR.BodyStudio
{
    public enum BodyCircumferenceKind
    {
        Bust = 0,
        Underbust = 1,
        Waist = 2,
        Hip = 3,
        Thigh = 4,
    }

    public struct BodyCircumferenceSlice
    {
        public BodyCircumferenceKind Kind;
        public bool IsValid;
        public float PerimeterCm;
        public float WidthCm;
        public float DepthCm;
        public Vector3 PlaneOrigin;
        public Vector3 PlaneNormal;
        public Vector3 AxisU;
        public Vector3 AxisV;
        public Vector3[] HullWorldPoints;
        public int IntersectionPointCount;
    }

    public struct BodyCircumferenceReport
    {
        public bool IsValid;
        public int BodyRendererCount;
        public BodyCircumferenceSlice Bust;
        public BodyCircumferenceSlice Underbust;
        public BodyCircumferenceSlice Waist;
        public BodyCircumferenceSlice Hip;
        public BodyCircumferenceSlice Thigh;

        public BodyCircumferenceSlice Get(BodyCircumferenceKind measureKind)
        {
            switch (measureKind)
            {
                case BodyCircumferenceKind.Bust: return Bust;
                case BodyCircumferenceKind.Underbust: return Underbust;
                case BodyCircumferenceKind.Waist: return Waist;
                case BodyCircumferenceKind.Hip: return Hip;
                case BodyCircumferenceKind.Thigh: return Thigh;
                default: return default;
            }
        }

        public void Set(BodyCircumferenceKind measureKind, in BodyCircumferenceSlice slice)
        {
            switch (measureKind)
            {
                case BodyCircumferenceKind.Bust: Bust = slice; break;
                case BodyCircumferenceKind.Underbust: Underbust = slice; break;
                case BodyCircumferenceKind.Waist: Waist = slice; break;
                case BodyCircumferenceKind.Hip: Hip = slice; break;
                case BodyCircumferenceKind.Thigh: Thigh = slice; break;
            }
        }
    }

    public struct BodyCircumferenceSolveResult
    {
        public bool Succeeded;
        public bool WasClamped;
        public int Iterations;
        public float TargetCm;
        public float AchievedCm;
        public float AppliedScaleMultiplier;
    }

    /// <summary>
    /// Real anatomical tape-measure circumference evaluator (cm) and 1-DOF aspect-ratio-locked
    /// inverse solver operating strictly on detected BodyRenderers.
    /// Excludes arm-subtree bone weights before torso slicing, isolates the connected cross-section
    /// loop enclosing the anatomical bone axis, and computes exact 2D convex hull perimeters.
    /// </summary>
    public static class BodyStudioCircumference
    {
        private const float ArmDominanceThreshold = 0.50f;
        private const float AuxExcludeDominanceThreshold = 0.50f;
        private const float OppositeLegDominanceThreshold = 0.50f;
        private const int MaxSolverIterations = 16;
        private const float SolverToleranceCm = 0.015f;

        private static readonly string[] TailWingHairTokens =
        {
            "tail", "shippo", "wing", "hane", "hair", "kami", "ahoge", "ribbon", "skirt", "cape",
            "\u5c3b\u5c3e", "\u3057\u3063\u307d", "\u7fbd", "\u7ffc", "\u9aea"
        };

        private readonly struct PosKey2D : IEquatable<PosKey2D>
        {
            private readonly int _x;
            private readonly int _y;

            public PosKey2D(int x, int y)
            {
                _x = x;
                _y = y;
            }

            public bool Equals(PosKey2D other) => _x == other._x && _y == other._y;
            public override bool Equals(object obj) => obj is PosKey2D o && Equals(o);
            public override int GetHashCode()
            {
                unchecked { return (_x * 397) ^ _y; }
            }
        }

        private readonly struct PosKey3D : IEquatable<PosKey3D>
        {
            private readonly int _x;
            private readonly int _y;
            private readonly int _z;

            public PosKey3D(Vector3 v, float scale)
            {
                _x = Mathf.RoundToInt(v.x * scale);
                _y = Mathf.RoundToInt(v.y * scale);
                _z = Mathf.RoundToInt(v.z * scale);
            }

            public bool Equals(PosKey3D other) => _x == other._x && _y == other._y && _z == other._z;
            public override bool Equals(object obj) => obj is PosKey3D o && Equals(o);
            public override int GetHashCode()
            {
                unchecked
                {
                    return (((_x * 397) ^ _y) * 397) ^ _z;
                }
            }
        }

        private sealed class PreparedBodyMesh
        {
            public Renderer Renderer;
            public Mesh SourceMesh;
            public Transform[] Bones;
            public Matrix4x4[] Bindposes;
            public Vector3[] RestPos;
            public byte[] BoneCounts;
            public BoneWeight1[] AllWeights;
            public int[] WeightOffsets;
            public BoneWeight[] FallbackWeights4;
            public bool HasVarWeights;

            public int[] ActiveVertices;
            public Vector3[] SkinnedWorldPos;
            public int[] TorsoCandidateTris;
            public int[] ThighCandidateTris;
            public float[] BreastRatios;
            public float[] ArmRatios;
        }

        private struct SpineChainAnchor
        {
            public int LowerIndex;
            public int UpperIndex;
            public float T;
            public float FallbackHeight;
        }

        private sealed class AvatarCircumferenceCache
        {
            public GameObject AvatarRoot;
            public int RendererSignature;
            public int BlendShapeSignature;
            public int ClothBodyRefSignature;
            public int TopologyRevision;

            public BodyBoneMap BoneMap;
            public readonly List<PreparedBodyMesh> Meshes = new List<PreparedBodyMesh>();
            public Transform[] TorsoChainBones;
            public bool UseLeftThigh;
            public bool HasSkinnedBreastWeights;
            public float AvatarScale = 1f;
            public float RestAvatarHeight = 1.5f;

            public SpineChainAnchor BustAnchor;
            public SpineChainAnchor UnderbustAnchor;
            public SpineChainAnchor WaistAnchor;
            public float HipPelvisLerpT;
            public float HipHipsOffsetRatio;
            public bool HipUsesUpperLegSegment;
            public float ThighLerpT = 0.42f;
        }

        private struct SliceSegment
        {
            public int EdgeA;
            public int EdgeB;
            public Vector2 PointA;
            public Vector2 PointB;
        }

        private static readonly Dictionary<int, AvatarCircumferenceCache> s_cache =
            new Dictionary<int, AvatarCircumferenceCache>();

        public static void InvalidateCache(GameObject avatarRoot = null)
        {
            if (avatarRoot == null)
            {
                s_cache.Clear();
                return;
            }
            s_cache.Remove(avatarRoot.GetInstanceID());
        }

        public static string GetDisplayLabel(BodyCircumferenceKind measureKind)
        {
            switch (measureKind)
            {
                case BodyCircumferenceKind.Bust: return BodyStudioLocalization.T("胸圍 (Bust)");
                case BodyCircumferenceKind.Underbust: return BodyStudioLocalization.T("下胸圍 (Underbust)");
                case BodyCircumferenceKind.Waist: return BodyStudioLocalization.T("腰圍 (Waist)");
                case BodyCircumferenceKind.Hip: return BodyStudioLocalization.T("臀圍 (Hip)");
                case BodyCircumferenceKind.Thigh: return BodyStudioLocalization.T("大腿圍 (Thigh)");
                default: return measureKind.ToString();
            }
        }

        public static BodyCircumferenceReport MeasureBaseline(
            GameObject avatarRoot,
            BodyBoneMap boneMap = null,
            BodyClothSettings clothSettings = null)
        {
            BodyMainParams defMain = BodyMainParams.Default();
            BodyFineParams defFine = BodyFineParams.Default();
            BodyProtectionSettings defProt = new BodyProtectionSettings { floorProtection = false };
            return Measure(avatarRoot, boneMap, in defMain, in defFine, in defProt, clothSettings);
        }

        public static BodyCircumferenceReport Measure(
            GameObject avatarRoot,
            BodyBoneMap boneMap,
            BodyStudioDraft draft)
        {
            if (draft == null)
                return MeasureBaseline(avatarRoot, boneMap, null);

            BodyProtectionSettings prot = draft.protection ?? BodyProtectionSettings.Default();
            return Measure(avatarRoot, boneMap, in draft.main, in draft.fine, in prot, draft.cloth);
        }

        public static BodyCircumferenceReport Measure(
            GameObject avatarRoot,
            BodyBoneMap boneMap,
            MacaronBodyStudio studio)
        {
            if (studio == null)
                return MeasureBaseline(avatarRoot, boneMap, null);

            BodyProtectionSettings prot = studio.protection ?? BodyProtectionSettings.Default();
            return Measure(avatarRoot, boneMap, in studio.main, in studio.fine, in prot, studio.cloth);
        }

        public static BodyCircumferenceReport Measure(
            GameObject avatarRoot,
            BodyBoneMap boneMap,
            in BodyMainParams main,
            in BodyFineParams fine,
            in BodyProtectionSettings protection,
            BodyClothSettings clothSettings = null)
        {
            var report = new BodyCircumferenceReport { IsValid = false };
            if (avatarRoot == null) return report;

            AvatarCircumferenceCache cache = GetOrBuildCache(avatarRoot, boneMap, clothSettings);
            if (cache == null || cache.Meshes.Count == 0 || cache.BoneMap == null || !cache.BoneMap.IsHumanoid)
                return report;

            BodyStudioBoneResolver.ComputePrePostBoneMatrices(
                avatarRoot,
                cache.BoneMap,
                in main,
                in fine,
                in protection,
                out _,
                out Dictionary<Transform, Matrix4x4> postWorld);

            SkinPreparedMeshes(cache, postWorld);

            GetAvatarBasis(avatarRoot.transform, out Vector3 right, out Vector3 up, out Vector3 forward);

            report.BodyRendererCount = cache.Meshes.Count;
            report.Bust = EvaluateKindFromSkinned(cache, BodyCircumferenceKind.Bust, in main, postWorld, right, up, forward);
            report.Underbust = EvaluateKindFromSkinned(cache, BodyCircumferenceKind.Underbust, in main, postWorld, right, up, forward);
            report.Waist = EvaluateKindFromSkinned(cache, BodyCircumferenceKind.Waist, in main, postWorld, right, up, forward);
            report.Hip = EvaluateKindFromSkinned(cache, BodyCircumferenceKind.Hip, in main, postWorld, right, up, forward);
            report.Thigh = EvaluateKindFromSkinned(cache, BodyCircumferenceKind.Thigh, in main, postWorld, right, up, forward);
            report.IsValid = report.Bust.IsValid
                || report.Underbust.IsValid
                || report.Waist.IsValid
                || report.Hip.IsValid
                || report.Thigh.IsValid;
            return report;
        }

        /// <summary>
        /// Solves 1-DOF aspect-ratio-locked parameters on a MacaronBodyStudio component with Undo support.
        /// </summary>
        public static BodyCircumferenceSolveResult SolveTargetCircumference(
            GameObject avatarRoot,
            MacaronBodyStudio studio,
            BodyCircumferenceKind measureKind,
            float targetCm,
            string undoLabel = "Solve Body Studio Circumference")
        {
            if (avatarRoot == null || studio == null)
                return default;

            var draft = BodyStudioDraft.FromComponent(studio);
            BodyCircumferenceSolveResult res = SolveTargetCircumference(avatarRoot, null, draft, measureKind, targetCm);
            if (res.Succeeded)
            {
                Undo.RecordObject(studio, undoLabel);
                draft.CopyTo(studio);
                EditorUtility.SetDirty(studio);
                if (PrefabUtility.IsPartOfPrefabInstance(studio))
                    PrefabUtility.RecordPrefabInstancePropertyModifications(studio);
            }
            return res;
        }

        /// <summary>
        /// Runs 5-8 safeguarded 1D secant / bracketed bisection iterations against the real deformed slice
        /// convex-hull perimeter while locking the current width/depth aspect ratio (s_x / s_z = const).
        /// </summary>
        public static BodyCircumferenceSolveResult SolveTargetCircumference(
            GameObject avatarRoot,
            BodyBoneMap boneMap,
            BodyStudioDraft draft,
            BodyCircumferenceKind measureKind,
            float targetCm)
        {
            var result = new BodyCircumferenceSolveResult
            {
                Succeeded = false,
                TargetCm = targetCm,
            };

            if (avatarRoot == null || draft == null) return result;
            if (float.IsNaN(targetCm) || float.IsInfinity(targetCm) || targetCm <= 2f) return result;

            float clampedTarget = Mathf.Clamp(targetCm, 5f, 400f);
            result.TargetCm = clampedTarget;

            AvatarCircumferenceCache cache = GetOrBuildCache(avatarRoot, boneMap, draft.cloth);
            if (cache == null || cache.Meshes.Count == 0 || cache.BoneMap == null || !cache.BoneMap.IsHumanoid)
                return result;

            draft.Clamp();
            BodyMainParams baseMain = draft.main;
            BodyFineParams baseFine = draft.fine;
            BodyProtectionSettings prot = draft.protection ?? BodyProtectionSettings.Default();

            bool useBreastParams = measureKind == BodyCircumferenceKind.Bust
                && cache.BoneMap != null
                && cache.BoneMap.HasBreastBones
                && cache.HasSkinnedBreastWeights;

            BodyCircumferenceSolveResult attempt = SolveTargetInternal(
                avatarRoot, cache, measureKind, useBreastParams,
                in baseMain, in baseFine, in prot, clampedTarget, draft);

            if (!attempt.Succeeded && measureKind == BodyCircumferenceKind.Bust && useBreastParams)
            {
                // Fallback to ribcage/torso width+depth if breast bones had negligible perimeter sensitivity.
                attempt = SolveTargetInternal(
                    avatarRoot, cache, measureKind, false,
                    in baseMain, in baseFine, in prot, clampedTarget, draft);
            }

            return attempt;
        }

        private static BodyCircumferenceSolveResult SolveTargetInternal(
            GameObject avatarRoot,
            AvatarCircumferenceCache cache,
            BodyCircumferenceKind measureKind,
            bool useBreastParams,
            in BodyMainParams baseMain,
            in BodyFineParams baseFine,
            in BodyProtectionSettings prot,
            float clampedTarget,
            BodyStudioDraft draft)
        {
            var result = new BodyCircumferenceSolveResult
            {
                Succeeded = false,
                TargetCm = clampedTarget,
            };

            BodyMainParams localBaseMain = baseMain;
            BodyFineParams localBaseFine = baseFine;
            BodyProtectionSettings localProt = prot;

            GetScaleBoundsForKind(cache, measureKind, useBreastParams, in localBaseMain, in localBaseFine, out float kMin, out float kMax);
            GetAvatarBasis(avatarRoot.transform, out Vector3 right, out Vector3 up, out Vector3 forward);

            float EvaluateAtK(float k, out bool sliceValid)
            {
                BodyMainParams testMain = localBaseMain;
                BodyFineParams testFine = localBaseFine;
                ApplyScaleFactorForKind(measureKind, useBreastParams, k, ref testMain, ref testFine);

                BodyStudioBoneResolver.ComputePrePostBoneMatrices(
                    avatarRoot,
                    cache.BoneMap,
                    in testMain,
                    in testFine,
                    in localProt,
                    out _,
                    out Dictionary<Transform, Matrix4x4> postWorld);

                SkinPreparedMeshes(cache, postWorld);
                BodyCircumferenceSlice slice = EvaluateKindFromSkinned(
                    cache, measureKind, in testMain, postWorld, right, up, forward);
                sliceValid = slice.IsValid;
                return slice.PerimeterCm;
            }

            float curCm = EvaluateAtK(1f, out bool curValid);
            if (!curValid || curCm <= 0.1f)
                return result;

            float errCur = curCm - clampedTarget;
            if (Mathf.Abs(errCur) <= SolverToleranceCm)
            {
                result.Succeeded = true;
                result.Iterations = 1;
                result.AchievedCm = curCm;
                result.AppliedScaleMultiplier = 1f;
                return result;
            }

            float loK;
            float hiK;
            float fLo;
            float fHi;
            int evalCount = 1;

            if (errCur < 0f)
            {
                // Need larger circumference: search [1, kMax]
                if (kMax <= 1f + 1e-5f)
                {
                    result.Succeeded = true;
                    result.WasClamped = true;
                    result.Iterations = evalCount;
                    result.AchievedCm = curCm;
                    result.AppliedScaleMultiplier = 1f;
                    return result;
                }

                float maxCm = EvaluateAtK(kMax, out bool maxValid);
                evalCount++;
                if (!maxValid || maxCm <= curCm + 0.02f)
                {
                    result.Succeeded = false;
                    result.AchievedCm = curCm;
                    result.AppliedScaleMultiplier = 1f;
                    return result;
                }

                if (maxCm <= clampedTarget + SolverToleranceCm)
                {
                    ApplyScaleFactorForKind(measureKind, useBreastParams, kMax, ref draft.main, ref draft.fine);
                    draft.Clamp();
                    result.Succeeded = true;
                    result.WasClamped = maxCm < clampedTarget - SolverToleranceCm;
                    result.Iterations = evalCount;
                    result.AchievedCm = maxCm;
                    result.AppliedScaleMultiplier = kMax;
                    return result;
                }

                loK = 1f;
                fLo = errCur;
                hiK = kMax;
                fHi = maxCm - clampedTarget;
            }
            else
            {
                // Need smaller circumference: search [kMin, 1]
                if (kMin >= 1f - 1e-5f)
                {
                    result.Succeeded = true;
                    result.WasClamped = true;
                    result.Iterations = evalCount;
                    result.AchievedCm = curCm;
                    result.AppliedScaleMultiplier = 1f;
                    return result;
                }

                float minCm = EvaluateAtK(kMin, out bool minValid);
                evalCount++;
                if (!minValid || minCm >= curCm - 0.02f)
                {
                    result.Succeeded = false;
                    result.AchievedCm = curCm;
                    result.AppliedScaleMultiplier = 1f;
                    return result;
                }

                if (minCm >= clampedTarget - SolverToleranceCm)
                {
                    ApplyScaleFactorForKind(measureKind, useBreastParams, kMin, ref draft.main, ref draft.fine);
                    draft.Clamp();
                    result.Succeeded = true;
                    result.WasClamped = minCm > clampedTarget + SolverToleranceCm;
                    result.Iterations = evalCount;
                    result.AchievedCm = minCm;
                    result.AppliedScaleMultiplier = kMin;
                    return result;
                }

                loK = kMin;
                fLo = minCm - clampedTarget;
                hiK = 1f;
                fHi = errCur;
            }

            // Safeguarded Illinois bracketed secant + bisection fallback on [loK, hiK] where fLo < 0 < fHi.
            float bestK = Mathf.Abs(fLo) < Mathf.Abs(fHi) ? loK : hiK;
            float bestCm = (Mathf.Abs(fLo) < Mathf.Abs(fHi) ? fLo : fHi) + clampedTarget;
            float bestAbsErr = Mathf.Min(Mathf.Abs(fLo), Mathf.Abs(fHi));

            float ilLo = fLo;
            float ilHi = fHi;
            int lastUpdatedSide = 0; // -1 = lo updated, +1 = hi updated
            float refSpan = hiK - loK;

            for (int iter = 0; iter < MaxSolverIterations - 1; iter++)
            {
                float span = hiK - loK;
                if (span <= 1e-5f) break;

                float candidate;
                float denom = ilHi - ilLo;
                float margin = 1e-3f * span;
                bool forceBisect = ((iter == 2 || iter == 4) && span > 0.5f * refSpan);

                if (!forceBisect && denom > 1e-6f)
                {
                    float sec = (loK * ilHi - hiK * ilLo) / denom;
                    candidate = (sec > loK + margin && sec < hiK - margin)
                        ? sec
                        : 0.5f * (loK + hiK);
                }
                else
                {
                    candidate = 0.5f * (loK + hiK);
                }

                if (iter == 2 || iter == 4) refSpan = span;

                float candCm = EvaluateAtK(candidate, out bool candValid);
                evalCount++;
                if (!candValid)
                {
                    candidate = 0.5f * (loK + hiK);
                    candCm = EvaluateAtK(candidate, out candValid);
                    evalCount++;
                    if (!candValid) break;
                }

                float fCand = candCm - clampedTarget;
                float absErr = Mathf.Abs(fCand);
                if (absErr < bestAbsErr)
                {
                    bestAbsErr = absErr;
                    bestK = candidate;
                    bestCm = candCm;
                }

                if (absErr <= SolverToleranceCm)
                {
                    bestK = candidate;
                    bestCm = candCm;
                    break;
                }

                if (fCand < 0f)
                {
                    loK = candidate;
                    fLo = fCand;
                    ilLo = fCand;
                    if (lastUpdatedSide == -1) ilHi *= 0.5f;
                    lastUpdatedSide = -1;
                }
                else
                {
                    hiK = candidate;
                    fHi = fCand;
                    ilHi = fCand;
                    if (lastUpdatedSide == 1) ilLo *= 0.5f;
                    lastUpdatedSide = 1;
                }
            }

            bool converged = bestAbsErr <= SolverToleranceCm;
            if (converged)
            {
                ApplyScaleFactorForKind(measureKind, useBreastParams, bestK, ref draft.main, ref draft.fine);
                draft.Clamp();
            }

            result.Succeeded = converged;
            result.WasClamped = false;
            result.Iterations = evalCount;
            result.AchievedCm = converged ? bestCm : curCm;
            result.AppliedScaleMultiplier = converged ? bestK : 1f;
            return result;
        }

        //------------------------------------------------------------------------------------------
        // Aspect-Ratio-Locked Parameter Mapping

        private static void GetScaleBoundsForKind(
            AvatarCircumferenceCache cache,
            BodyCircumferenceKind measureKind,
            bool useBreastParams,
            in BodyMainParams main,
            in BodyFineParams fine,
            out float kMin,
            out float kMax)
        {
            switch (measureKind)
            {
                case BodyCircumferenceKind.Bust:
                {
                    if (useBreastParams)
                    {
                        ComputeSymmetricPairBounds(
                            SanitizeSymmetricScale(main.breastWidthScale),
                            SanitizeSymmetricScale(main.breastProjection),
                            0.4f, 2.2f,
                            out kMin, out kMax);
                    }
                    else
                    {
                        ComputeScalarPairBounds(
                            SanitizePositive(main.torsoWaistWidth),
                            SanitizePositive(main.torsoWaistDepth),
                            0.5f, 1.8f,
                            out kMin, out kMax);
                    }
                    return;
                }

                case BodyCircumferenceKind.Underbust:
                case BodyCircumferenceKind.Waist:
                {
                    ComputeScalarPairBounds(
                        SanitizePositive(main.torsoWaistWidth),
                        SanitizePositive(main.torsoWaistDepth),
                        0.5f, 1.8f,
                        out kMin, out kMax);
                    return;
                }

                case BodyCircumferenceKind.Hip:
                {
                    ComputeScalarPairBounds(
                        SanitizePositive(main.hipWidth),
                        SanitizePositive(main.hipDepth),
                        0.5f, 1.8f,
                        out kMin, out kMax);
                    return;
                }

                case BodyCircumferenceKind.Thigh:
                {
                    // Lock fine.thighWidth / fine.thighDepth ratio while scaling main.thighThickness radially.
                    SymmetricFloat t = SanitizeSymmetricScale(main.thighThickness);
                    float l = t.EffectiveLeft;
                    float r = t.EffectiveRight;
                    kMin = Mathf.Max(0.5f / l, 0.5f / r);
                    kMax = Mathf.Min(1.8f / l, 1.8f / r);
                    if (kMin > kMax) { kMin = 1f; kMax = 1f; }
                    return;
                }

                default:
                    kMin = 1f;
                    kMax = 1f;
                    return;
            }
        }

        private static void ApplyScaleFactorForKind(
            BodyCircumferenceKind measureKind,
            bool useBreastParams,
            float k,
            ref BodyMainParams main,
            ref BodyFineParams fine)
        {
            switch (measureKind)
            {
                case BodyCircumferenceKind.Bust:
                {
                    if (useBreastParams)
                    {
                        main.breastWidthScale = ScaleSymmetric(SanitizeSymmetricScale(main.breastWidthScale), k, 0.4f, 2.2f);
                        main.breastProjection = ScaleSymmetric(SanitizeSymmetricScale(main.breastProjection), k, 0.4f, 2.2f);
                    }
                    else
                    {
                        main.torsoWaistWidth = Mathf.Clamp(SanitizePositive(main.torsoWaistWidth) * k, 0.5f, 1.8f);
                        main.torsoWaistDepth = Mathf.Clamp(SanitizePositive(main.torsoWaistDepth) * k, 0.5f, 1.8f);
                    }
                    break;
                }

                case BodyCircumferenceKind.Underbust:
                case BodyCircumferenceKind.Waist:
                {
                    main.torsoWaistWidth = Mathf.Clamp(SanitizePositive(main.torsoWaistWidth) * k, 0.5f, 1.8f);
                    main.torsoWaistDepth = Mathf.Clamp(SanitizePositive(main.torsoWaistDepth) * k, 0.5f, 1.8f);
                    break;
                }

                case BodyCircumferenceKind.Hip:
                {
                    main.hipWidth = Mathf.Clamp(SanitizePositive(main.hipWidth) * k, 0.5f, 1.8f);
                    main.hipDepth = Mathf.Clamp(SanitizePositive(main.hipDepth) * k, 0.5f, 1.8f);
                    break;
                }

                case BodyCircumferenceKind.Thigh:
                {
                    main.thighThickness = ScaleSymmetric(SanitizeSymmetricScale(main.thighThickness), k, 0.5f, 1.8f);
                    break;
                }
            }
        }

        private static float SanitizePositive(float v)
        {
            return (float.IsNaN(v) || float.IsInfinity(v) || v <= 0f) ? 1f : v;
        }

        private static SymmetricFloat SanitizeSymmetricScale(SymmetricFloat s)
        {
            SymmetricFloat c = s;
            if (float.IsNaN(c.left) || float.IsInfinity(c.left) || c.left <= 0f) c.left = 1f;
            if (float.IsNaN(c.right) || float.IsInfinity(c.right) || c.right <= 0f) c.right = 1f;
            if (c.syncLR) c.right = c.left;
            return c;
        }

        private static SymmetricFloat ScaleSymmetric(SymmetricFloat s, float k, float min, float max)
        {
            SymmetricFloat c = s;
            c.left = Mathf.Clamp(c.left * k, min, max);
            c.right = c.syncLR ? c.left : Mathf.Clamp(c.right * k, min, max);
            return c;
        }

        private static void ComputeScalarPairBounds(float sx, float sz, float min, float max, out float kMin, out float kMax)
        {
            kMin = Mathf.Max(min / sx, min / sz);
            kMax = Mathf.Min(max / sx, max / sz);
            if (kMin > kMax) { kMin = 1f; kMax = 1f; }
        }

        private static void ComputeSymmetricPairBounds(
            SymmetricFloat sx,
            SymmetricFloat sz,
            float min,
            float max,
            out float kMin,
            out float kMax)
        {
            float xl = sx.EffectiveLeft, xr = sx.EffectiveRight;
            float zl = sz.EffectiveLeft, zr = sz.EffectiveRight;
            kMin = Mathf.Max(Mathf.Max(min / xl, min / xr), Mathf.Max(min / zl, min / zr));
            kMax = Mathf.Min(Mathf.Min(max / xl, max / xr), Mathf.Min(max / zl, max / zr));
            if (kMin > kMax) { kMin = 1f; kMax = 1f; }
        }

        //------------------------------------------------------------------------------------------
        // Cache Construction & Landmark Calibration

        private static AvatarCircumferenceCache GetOrBuildCache(
            GameObject avatarRoot,
            BodyBoneMap boneMap,
            BodyClothSettings clothSettings)
        {
            if (avatarRoot == null) return null;
            if (boneMap == null || boneMap.AvatarRoot != avatarRoot)
                boneMap = BodyStudioBoneResolver.Resolve(avatarRoot);
            if (boneMap == null || !boneMap.IsHumanoid)
                return null;

            int avatarId = avatarRoot.GetInstanceID();
            int topoRev = BodyStudioPreviewState.TopologyRevision;
            int clothRefSig = ComputeClothBodyRefSignature(clothSettings);

            if (s_cache.TryGetValue(avatarId, out AvatarCircumferenceCache existing)
                && existing.AvatarRoot == avatarRoot
                && existing.TopologyRevision == topoRev
                && existing.ClothBodyRefSignature == clothRefSig
                && IsMeshListAlive(existing.Meshes))
            {
                int curRendSig = ComputeBodyRendererListSignature(existing.Meshes);
                int curBsSig = ComputeBodyBlendShapeSignature(existing.Meshes);
                if (existing.RendererSignature == curRendSig && existing.BlendShapeSignature == curBsSig)
                    return existing;
            }

            // Detect ONLY BodyRenderers; strictly exclude clothing, hair, and accessory renderers.
            BodyClothingClassification cls = BodyStudioClothingDetector.Detect(
                avatarRoot, clothSettings, estimateClearance: false);
            if (cls.BodyRenderers == null || cls.BodyRenderers.Count == 0)
                return null;

            var cache = new AvatarCircumferenceCache
            {
                AvatarRoot = avatarRoot,
                BoneMap = boneMap,
                TopologyRevision = topoRev,
                ClothBodyRefSignature = clothRefSig,
                UseLeftThigh = boneMap.LeftUpperLeg != null && boneMap.LeftLowerLeg != null,
            };

            if (!cache.UseLeftThigh && (boneMap.RightUpperLeg == null || boneMap.RightLowerLeg == null))
            {
                // Still allow torso measurements even if lower legs are missing, using LeftUpperLeg if present.
                cache.UseLeftThigh = boneMap.LeftUpperLeg != null;
            }

            BuildBoneExclusionSets(
                avatarRoot,
                boneMap,
                out HashSet<Transform> armSubtree,
                out HashSet<Transform> headAndTailSubtree,
                out HashSet<Transform> leftLegSubtree,
                out HashSet<Transform> rightLegSubtree,
                out HashSet<Transform> lowerLegFootSubtree,
                out HashSet<Transform> breastSet);

            int totalBreastWeightedVerts = 0;
            for (int i = 0; i < cls.BodyRenderers.Count; i++)
            {
                Renderer br = cls.BodyRenderers[i];
                if (br == null) continue;
                Mesh mesh = BodyStudioClothingDetector.GetSharedMesh(br);
                if (mesh == null || mesh.vertexCount == 0) continue;

                PreparedBodyMesh prep = PrepareSingleBodyMesh(
                    br,
                    mesh,
                    cache.UseLeftThigh,
                    armSubtree,
                    headAndTailSubtree,
                    leftLegSubtree,
                    rightLegSubtree,
                    lowerLegFootSubtree,
                    breastSet,
                    ref totalBreastWeightedVerts);
                if (prep != null)
                    cache.Meshes.Add(prep);
            }

            if (cache.Meshes.Count == 0)
                return null;

            cache.HasSkinnedBreastWeights = totalBreastWeightedVerts >= 8;
            cache.RendererSignature = ComputeBodyRendererListSignature(cache.Meshes);
            cache.BlendShapeSignature = ComputeBodyBlendShapeSignature(cache.Meshes);

            CalibrateRestLandmarks(cache);

            if (s_cache.Count > 16) s_cache.Clear();
            s_cache[avatarId] = cache;
            return cache;
        }

        private static bool IsMeshListAlive(List<PreparedBodyMesh> list)
        {
            if (list == null || list.Count == 0) return false;
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i].Renderer == null || list[i].SourceMesh == null)
                    return false;
            }
            return true;
        }

        private static int ComputeClothBodyRefSignature(BodyClothSettings cloth)
        {
            if (cloth == null || cloth.bodyReferenceRenderers == null || cloth.bodyReferenceRenderers.Count == 0)
                return 0;
            unchecked
            {
                int h = 17;
                for (int i = 0; i < cloth.bodyReferenceRenderers.Count; i++)
                {
                    Renderer r = cloth.bodyReferenceRenderers[i];
                    h = h * 31 + (r != null ? r.GetInstanceID() : 0);
                }
                return h;
            }
        }

        private static int ComputeBodyRendererListSignature(List<PreparedBodyMesh> list)
        {
            unchecked
            {
                int h = 17;
                for (int i = 0; i < list.Count; i++)
                {
                    Renderer r = list[i].Renderer;
                    Mesh m = r != null ? BodyStudioClothingDetector.GetSharedMesh(r) : null;
                    h = h * 31 + (r != null ? r.GetInstanceID() : 0);
                    h = h * 31 + (m != null ? m.GetInstanceID() : 0);
                    h = h * 31 + (m != null ? m.vertexCount : 0);
                }
                return h;
            }
        }

        private static int ComputeBodyBlendShapeSignature(List<PreparedBodyMesh> list)
        {
            unchecked
            {
                int h = 17;
                for (int i = 0; i < list.Count; i++)
                {
                    Renderer r = list[i].Renderer;
                    Mesh m = list[i].SourceMesh;
                    h = h * 31 + BodyStudioMeshEval.ComputeActiveBlendShapeHash(r, m);
                }
                return h;
            }
        }

        private static void BuildBoneExclusionSets(
            GameObject avatarRoot,
            BodyBoneMap map,
            out HashSet<Transform> armSubtree,
            out HashSet<Transform> headAndTailSubtree,
            out HashSet<Transform> leftLegSubtree,
            out HashSet<Transform> rightLegSubtree,
            out HashSet<Transform> lowerLegFootSubtree,
            out HashSet<Transform> breastSet)
        {
            breastSet = new HashSet<Transform>();
            for (int i = 0; i < map.LeftBreastChain.Count; i++)
                if (map.LeftBreastChain[i] != null) breastSet.Add(map.LeftBreastChain[i]);
            for (int i = 0; i < map.RightBreastChain.Count; i++)
                if (map.RightBreastChain[i] != null) breastSet.Add(map.RightBreastChain[i]);

            armSubtree = new HashSet<Transform>();
            AddSubtree(map.LeftShoulder, armSubtree, breastSet);
            AddSubtree(map.RightShoulder, armSubtree, breastSet);
            AddSubtree(map.LeftUpperArm, armSubtree, breastSet);
            AddSubtree(map.RightUpperArm, armSubtree, breastSet);
            AddSubtree(map.LeftLowerArm, armSubtree, breastSet);
            AddSubtree(map.RightLowerArm, armSubtree, breastSet);
            AddSubtree(map.LeftHand, armSubtree, breastSet);
            AddSubtree(map.RightHand, armSubtree, breastSet);
            for (int i = 0; i < map.LeftFingers.Count; i++)
                AddSubtree(map.LeftFingers[i], armSubtree, breastSet);
            for (int i = 0; i < map.RightFingers.Count; i++)
                AddSubtree(map.RightFingers[i], armSubtree, breastSet);

            headAndTailSubtree = new HashSet<Transform>();
            AddSubtree(map.Head, headAndTailSubtree, breastSet);

            leftLegSubtree = new HashSet<Transform>();
            AddSubtree(map.LeftUpperLeg, leftLegSubtree, null);
            AddSubtree(map.LeftLowerLeg, leftLegSubtree, null);
            AddSubtree(map.LeftFoot, leftLegSubtree, null);
            AddSubtree(map.LeftToes, leftLegSubtree, null);

            rightLegSubtree = new HashSet<Transform>();
            AddSubtree(map.RightUpperLeg, rightLegSubtree, null);
            AddSubtree(map.RightLowerLeg, rightLegSubtree, null);
            AddSubtree(map.RightFoot, rightLegSubtree, null);
            AddSubtree(map.RightToes, rightLegSubtree, null);

            lowerLegFootSubtree = new HashSet<Transform>();
            AddSubtree(map.LeftLowerLeg, lowerLegFootSubtree, null);
            AddSubtree(map.LeftFoot, lowerLegFootSubtree, null);
            AddSubtree(map.LeftToes, lowerLegFootSubtree, null);
            AddSubtree(map.RightLowerLeg, lowerLegFootSubtree, null);
            AddSubtree(map.RightFoot, lowerLegFootSubtree, null);
            AddSubtree(map.RightToes, lowerLegFootSubtree, null);

            // Detect non-humanoid tail/wing/hair chains attached to Hips/Spine on unified meshes.
            var humanoidKeep = new HashSet<Transform>();
            Transform[] core =
            {
                map.Hips, map.Spine, map.Chest, map.UpperChest, map.Neck, map.Head,
                map.LeftShoulder, map.LeftUpperArm, map.RightShoulder, map.RightUpperArm,
                map.LeftUpperLeg, map.RightUpperLeg,
            };
            for (int i = 0; i < core.Length; i++)
                if (core[i] != null) humanoidKeep.Add(core[i]);
            foreach (Transform b in breastSet) humanoidKeep.Add(b);
            for (int i = 0; i < map.LeftHipAuxBones.Count; i++)
                if (map.LeftHipAuxBones[i] != null) humanoidKeep.Add(map.LeftHipAuxBones[i]);
            for (int i = 0; i < map.RightHipAuxBones.Count; i++)
                if (map.RightHipAuxBones[i] != null) humanoidKeep.Add(map.RightHipAuxBones[i]);

            CollectTailWingSubtrees(map.Hips, humanoidKeep, leftLegSubtree, rightLegSubtree, armSubtree, headAndTailSubtree);

            // Propagate exclusions across Modular Avatar MergeArmature duplicate bone mappings if present.
            Dictionary<Transform, Transform> preMa = BodyStudioBoneResolver.CapturePreMaSkinBoneMap(avatarRoot, map);
            if (preMa != null && preMa.Count > 0)
            {
                foreach (var kv in preMa)
                {
                    if (kv.Key == null || kv.Value == null) continue;
                    if (armSubtree.Contains(kv.Value)) AddSubtree(kv.Key, armSubtree, breastSet);
                    if (headAndTailSubtree.Contains(kv.Value)) AddSubtree(kv.Key, headAndTailSubtree, breastSet);
                    if (leftLegSubtree.Contains(kv.Value)) AddSubtree(kv.Key, leftLegSubtree, null);
                    if (rightLegSubtree.Contains(kv.Value)) AddSubtree(kv.Key, rightLegSubtree, null);
                    if (lowerLegFootSubtree.Contains(kv.Value)) AddSubtree(kv.Key, lowerLegFootSubtree, null);
                    if (breastSet.Contains(kv.Value)) breastSet.Add(kv.Key);
                }
            }
        }

        private static void AddSubtree(Transform root, HashSet<Transform> dst, HashSet<Transform> stopSet)
        {
            if (root == null) return;
            if (stopSet != null && stopSet.Contains(root)) return;
            if (!dst.Add(root)) return;
            for (int i = 0; i < root.childCount; i++)
                AddSubtree(root.GetChild(i), dst, stopSet);
        }

        private static void CollectTailWingSubtrees(
            Transform cur,
            HashSet<Transform> humanoidKeep,
            HashSet<Transform> leftLeg,
            HashSet<Transform> rightLeg,
            HashSet<Transform> armSet,
            HashSet<Transform> outExcluded)
        {
            if (cur == null) return;
            for (int i = 0; i < cur.childCount; i++)
            {
                Transform c = cur.GetChild(i);
                if (c == null || leftLeg.Contains(c) || rightLeg.Contains(c) || armSet.Contains(c) || outExcluded.Contains(c))
                    continue;
                if (!humanoidKeep.Contains(c) && MatchesAnyToken(c.name, TailWingHairTokens))
                {
                    AddSubtree(c, outExcluded, humanoidKeep);
                    continue;
                }
                CollectTailWingSubtrees(c, humanoidKeep, leftLeg, rightLeg, armSet, outExcluded);
            }
        }

        private static bool MatchesAnyToken(string name, string[] tokens)
        {
            if (string.IsNullOrEmpty(name)) return false;
            string low = name.ToLowerInvariant();
            for (int i = 0; i < tokens.Length; i++)
            {
                if (low.Contains(tokens[i]) || name.Contains(tokens[i]))
                    return true;
            }
            return false;
        }

        private static PreparedBodyMesh PrepareSingleBodyMesh(
            Renderer r,
            Mesh mesh,
            bool useLeftThigh,
            HashSet<Transform> armSubtree,
            HashSet<Transform> headAndTailSubtree,
            HashSet<Transform> leftLegSubtree,
            HashSet<Transform> rightLegSubtree,
            HashSet<Transform> lowerLegFootSubtree,
            HashSet<Transform> breastSet,
            ref int totalBreastWeightedVerts)
        {
            Vector3[] restPos = null;
            try
            {
                BodyStudioMeshEval.ReadRestMeshWithBlendShapes(r, mesh, true, out restPos, out _);
            }
            catch
            {
                restPos = null;
            }

            if ((restPos == null || restPos.Length == 0) && r is SkinnedMeshRenderer fallbackSmr)
            {
                var tempBaked = new Mesh();
                try
                {
                    fallbackSmr.BakeMesh(tempBaked, false);
                    restPos = tempBaked.vertices;
                }
                finally
                {
                    Object.DestroyImmediate(tempBaked);
                }
            }

            if (restPos == null || restPos.Length == 0)
                return null;

            int vc = restPos.Length;
            int[] nonCollapsedTris = BodySurfaceBvh.FilterNonCollapsedTriangles(r, mesh, restPos, true);
            if (nonCollapsedTris == null || nonCollapsedTris.Length < 3)
                return null;

            Transform[] bones = (r is SkinnedMeshRenderer smr) ? smr.bones : null;
            int boneLen = bones != null ? bones.Length : 0;

            var armRatios = new float[vc];
            var headTailRatios = new float[vc];
            var oppLegRatios = new float[vc];
            var lowerLegRatios = new float[vc];
            var breastRatios = new float[vc];

            byte[] boneCounts = null;
            BoneWeight1[] allWeights = null;
            int[] weightOffsets = null;
            BoneWeight[] fallback4 = null;
            bool hasVarWeights = false;

            if (boneLen > 0)
            {
                var isArmBone = new bool[boneLen];
                var isHeadTailBone = new bool[boneLen];
                var isOppLegBone = new bool[boneLen];
                var isLowerLegBone = new bool[boneLen];
                var isBreastBone = new bool[boneLen];

                HashSet<Transform> oppLegSet = useLeftThigh ? rightLegSubtree : leftLegSubtree;

                for (int b = 0; b < boneLen; b++)
                {
                    Transform rawBone = bones[b];
                    if (rawBone == null) continue;
                    Transform unwrapped = BodyStudioBoneResolver.UnwrapVirtualScaleBone(rawBone);
                    if (armSubtree.Contains(rawBone) || (unwrapped != null && armSubtree.Contains(unwrapped)))
                        isArmBone[b] = true;
                    if (headAndTailSubtree.Contains(rawBone) || (unwrapped != null && headAndTailSubtree.Contains(unwrapped)))
                        isHeadTailBone[b] = true;
                    if (oppLegSet.Contains(rawBone) || (unwrapped != null && oppLegSet.Contains(unwrapped)))
                        isOppLegBone[b] = true;
                    if (lowerLegFootSubtree.Contains(rawBone) || (unwrapped != null && lowerLegFootSubtree.Contains(unwrapped)))
                        isLowerLegBone[b] = true;
                    if (breastSet.Contains(rawBone) || (unwrapped != null && breastSet.Contains(unwrapped)))
                        isBreastBone[b] = true;
                }

                NativeArray<byte> counts = mesh.GetBonesPerVertex();
                NativeArray<BoneWeight1> weights = mesh.GetAllBoneWeights();
                // Mesh owns these views; retained data is copied into managed arrays.
                if (counts.IsCreated && counts.Length == vc && weights.IsCreated && weights.Length > 0)
                {
                    hasVarWeights = true;
                    boneCounts = counts.ToArray();
                    allWeights = weights.ToArray();
                    weightOffsets = new int[vc];
                    int cursor = 0;
                    for (int v = 0; v < vc; v++)
                    {
                        weightOffsets[v] = cursor;
                        int c = boneCounts[v];
                        float wTotal = 0f, wArm = 0f, wHT = 0f, wOpp = 0f, wLow = 0f, wBr = 0f;
                        for (int k = 0; k < c && cursor + k < allWeights.Length; k++)
                        {
                            BoneWeight1 bw = allWeights[cursor + k];
                            if (bw.weight <= 0f || (uint)bw.boneIndex >= (uint)boneLen) continue;
                            wTotal += bw.weight;
                            if (isArmBone[bw.boneIndex]) wArm += bw.weight;
                            if (isHeadTailBone[bw.boneIndex]) wHT += bw.weight;
                            if (isOppLegBone[bw.boneIndex]) wOpp += bw.weight;
                            if (isLowerLegBone[bw.boneIndex]) wLow += bw.weight;
                            if (isBreastBone[bw.boneIndex]) wBr += bw.weight;
                        }
                        cursor += c;
                        if (wTotal > 1e-5f)
                        {
                            float inv = 1f / wTotal;
                            armRatios[v] = wArm * inv;
                            headTailRatios[v] = wHT * inv;
                            oppLegRatios[v] = wOpp * inv;
                            lowerLegRatios[v] = wLow * inv;
                            breastRatios[v] = wBr * inv;
                            if (breastRatios[v] >= 0.12f && armRatios[v] < ArmDominanceThreshold)
                                totalBreastWeightedVerts++;
                        }
                    }
                }

                if (!hasVarWeights)
                {
                    fallback4 = mesh.boneWeights;
                    if (fallback4 != null && fallback4.Length == vc)
                    {
                        for (int v = 0; v < vc; v++)
                        {
                            BoneWeight bw = fallback4[v];
                            float wTotal = 0f, wArm = 0f, wHT = 0f, wOpp = 0f, wLow = 0f, wBr = 0f;
                            AccumulateWeight4(bw.boneIndex0, bw.weight0, boneLen, isArmBone, isHeadTailBone, isOppLegBone, isLowerLegBone, isBreastBone,
                                ref wTotal, ref wArm, ref wHT, ref wOpp, ref wLow, ref wBr);
                            AccumulateWeight4(bw.boneIndex1, bw.weight1, boneLen, isArmBone, isHeadTailBone, isOppLegBone, isLowerLegBone, isBreastBone,
                                ref wTotal, ref wArm, ref wHT, ref wOpp, ref wLow, ref wBr);
                            AccumulateWeight4(bw.boneIndex2, bw.weight2, boneLen, isArmBone, isHeadTailBone, isOppLegBone, isLowerLegBone, isBreastBone,
                                ref wTotal, ref wArm, ref wHT, ref wOpp, ref wLow, ref wBr);
                            AccumulateWeight4(bw.boneIndex3, bw.weight3, boneLen, isArmBone, isHeadTailBone, isOppLegBone, isLowerLegBone, isBreastBone,
                                ref wTotal, ref wArm, ref wHT, ref wOpp, ref wLow, ref wBr);

                            if (wTotal > 1e-5f)
                            {
                                float inv = 1f / wTotal;
                                armRatios[v] = wArm * inv;
                                headTailRatios[v] = wHT * inv;
                                oppLegRatios[v] = wOpp * inv;
                                lowerLegRatios[v] = wLow * inv;
                                breastRatios[v] = wBr * inv;
                                if (breastRatios[v] >= 0.12f && armRatios[v] < ArmDominanceThreshold)
                                    totalBreastWeightedVerts++;
                            }
                        }
                    }
                }
            }
            else
            {
                // Non-skinned MeshRenderer fallback: exclude entire mesh if attached under an arm/head bone.
                if (armSubtree.Contains(r.transform) || headAndTailSubtree.Contains(r.transform))
                    return null;
            }

            var torsoTris = new List<int>(nonCollapsedTris.Length);
            var thighTris = new List<int>(nonCollapsedTris.Length / 2);
            var vertUsed = new bool[vc];

            for (int t = 0; t + 2 < nonCollapsedTris.Length; t += 3)
            {
                int a = nonCollapsedTris[t];
                int b = nonCollapsedTris[t + 1];
                int c = nonCollapsedTris[t + 2];
                if ((uint)a >= (uint)vc || (uint)b >= (uint)vc || (uint)c >= (uint)vc) continue;

                // Strictly exclude any triangle with an arm-subtree-dominated or head/tail-dominated vertex.
                bool armOrHeadDom = armRatios[a] >= ArmDominanceThreshold
                    || armRatios[b] >= ArmDominanceThreshold
                    || armRatios[c] >= ArmDominanceThreshold
                    || headTailRatios[a] >= AuxExcludeDominanceThreshold
                    || headTailRatios[b] >= AuxExcludeDominanceThreshold
                    || headTailRatios[c] >= AuxExcludeDominanceThreshold;
                if (armOrHeadDom) continue;

                bool lowerLegOnly = lowerLegRatios[a] >= 0.85f
                    && lowerLegRatios[b] >= 0.85f
                    && lowerLegRatios[c] >= 0.85f;
                if (!lowerLegOnly)
                {
                    torsoTris.Add(a);
                    torsoTris.Add(b);
                    torsoTris.Add(c);
                    vertUsed[a] = true;
                    vertUsed[b] = true;
                    vertUsed[c] = true;
                }

                bool oppLegDom = oppLegRatios[a] >= OppositeLegDominanceThreshold
                    || oppLegRatios[b] >= OppositeLegDominanceThreshold
                    || oppLegRatios[c] >= OppositeLegDominanceThreshold;
                if (!oppLegDom)
                {
                    thighTris.Add(a);
                    thighTris.Add(b);
                    thighTris.Add(c);
                    vertUsed[a] = true;
                    vertUsed[b] = true;
                    vertUsed[c] = true;
                }
            }

            if (torsoTris.Count == 0 && thighTris.Count == 0)
                return null;

            var activeVerts = new List<int>(vc / 2);
            for (int v = 0; v < vc; v++)
            {
                if (vertUsed[v] || breastRatios[v] >= 0.10f)
                    activeVerts.Add(v);
            }

            return new PreparedBodyMesh
            {
                Renderer = r,
                SourceMesh = mesh,
                Bones = bones,
                Bindposes = mesh.bindposes,
                RestPos = restPos,
                BoneCounts = boneCounts,
                AllWeights = allWeights,
                WeightOffsets = weightOffsets,
                FallbackWeights4 = fallback4,
                HasVarWeights = hasVarWeights,
                ActiveVertices = activeVerts.ToArray(),
                SkinnedWorldPos = new Vector3[vc],
                TorsoCandidateTris = torsoTris.ToArray(),
                ThighCandidateTris = thighTris.ToArray(),
                BreastRatios = breastRatios,
                ArmRatios = armRatios,
            };
        }

        private static void AccumulateWeight4(
            int idx,
            float w,
            int boneLen,
            bool[] isArm,
            bool[] isHT,
            bool[] isOpp,
            bool[] isLow,
            bool[] isBr,
            ref float wTotal,
            ref float wArm,
            ref float wHT,
            ref float wOpp,
            ref float wLow,
            ref float wBr)
        {
            if (w <= 0f || (uint)idx >= (uint)boneLen) return;
            wTotal += w;
            if (isArm[idx]) wArm += w;
            if (isHT[idx]) wHT += w;
            if (isOpp[idx]) wOpp += w;
            if (isLow[idx]) wLow += w;
            if (isBr[idx]) wBr += w;
        }

        private static void CalibrateRestLandmarks(AvatarCircumferenceCache cache)
        {
            GameObject avatarRoot = cache.AvatarRoot;
            BodyBoneMap map = cache.BoneMap;
            BodyMainParams defMain = BodyMainParams.Default();
            BodyFineParams defFine = BodyFineParams.Default();
            var noFloor = new BodyProtectionSettings { floorProtection = false };

            BodyStudioBoneResolver.ComputePrePostBoneMatricesInternal(
                avatarRoot,
                map,
                in defMain,
                in defFine,
                in noFloor,
                out Dictionary<Transform, Matrix4x4> preWorld,
                out _,
                out float footYPre,
                out _);

            SkinPreparedMeshes(cache, preWorld);

            GetAvatarBasis(avatarRoot.transform, out Vector3 right, out Vector3 up, out Vector3 forward);
            Vector3 rootPos = avatarRoot.transform.position;

            var chain = new List<Transform>(5);
            if (map.Hips != null) chain.Add(map.Hips);
            if (map.Spine != null) chain.Add(map.Spine);
            if (map.Chest != null) chain.Add(map.Chest);
            if (map.UpperChest != null) chain.Add(map.UpperChest);
            if (map.Neck != null) chain.Add(map.Neck);
            else if (map.Head != null) chain.Add(map.Head);
            cache.TorsoChainBones = chain.ToArray();

            var chainHeights = new float[cache.TorsoChainBones.Length];
            for (int i = 0; i < cache.TorsoChainBones.Length; i++)
                chainHeights[i] = DotUp(GetBonePos(preWorld, cache.TorsoChainBones[i]) - rootPos, up);

            float hHips = map.Hips != null ? DotUp(GetBonePos(preWorld, map.Hips) - rootPos, up) : 0.85f;
            float hNeck = map.Neck != null
                ? DotUp(GetBonePos(preWorld, map.Neck) - rootPos, up)
                : (map.Head != null ? DotUp(GetBonePos(preWorld, map.Head) - rootPos, up) - 0.06f : hHips + 0.42f);
            float hFoot = Mathf.Abs(up.y) > 0.99f
                ? (footYPre - avatarRoot.transform.position.y)
                : (map.LeftFoot != null
                    ? DotUp(GetBonePos(preWorld, map.LeftFoot) - rootPos, up)
                    : (map.RightFoot != null ? DotUp(GetBonePos(preWorld, map.RightFoot) - rootPos, up) : 0f));
            float avatarHeight = Mathf.Max(0.35f, (hNeck + 0.18f) - hFoot);
            float torsoSpan = Mathf.Max(0.12f, hNeck - hHips);

            cache.RestAvatarHeight = avatarHeight;
            cache.AvatarScale = Mathf.Clamp(avatarHeight / 1.55f, 0.25f, 4.0f);

            // 1. Calibrate Bust & Underbust heights from breast-weighted vertices (when present) or chest landmarks.
            float hBust = Mathf.Lerp(hHips, hNeck, 0.68f);
            float hUnderbust = Mathf.Lerp(hHips, hNeck, 0.52f);

            if (cache.HasSkinnedBreastWeights)
            {
                Vector3 chestRef = GetSpinePointAtHeight(cache.TorsoChainBones, preWorld, rootPos, up, hBust);
                var breastSamples = new List<(float fwd, float h)>(512);
                for (int mIdx = 0; mIdx < cache.Meshes.Count; mIdx++)
                {
                    PreparedBodyMesh pm = cache.Meshes[mIdx];
                    int[] active = pm.ActiveVertices;
                    for (int i = 0; i < active.Length; i++)
                    {
                        int v = active[i];
                        if (pm.BreastRatios[v] < 0.12f || pm.ArmRatios[v] >= ArmDominanceThreshold) continue;
                        Vector3 wp = pm.SkinnedWorldPos[v];
                        float h = DotUp(wp - rootPos, up);
                        float fwd = Vector3.Dot(wp - chestRef, forward);
                        breastSamples.Add((fwd, h));
                    }
                }

                if (breastSamples.Count >= 8)
                {
                    breastSamples.Sort((a, b) => b.fwd.CompareTo(a.fwd));
                    int apexCount = Mathf.Clamp(breastSamples.Count / 12, 6, 48);
                    apexCount = Mathf.Min(apexCount, breastSamples.Count);
                    var apexHs = new List<float>(apexCount);
                    for (int i = 0; i < apexCount; i++) apexHs.Add(breastSamples[i].h);
                    apexHs.Sort();
                    float medianApexH = apexHs[apexHs.Count / 2];
                    hBust = Mathf.Clamp(medianApexH, Mathf.Lerp(hHips, hNeck, 0.46f), Mathf.Lerp(hHips, hNeck, 0.82f));

                    var allBreastHs = new List<float>(breastSamples.Count);
                    for (int i = 0; i < breastSamples.Count; i++) allBreastHs.Add(breastSamples[i].h);
                    allBreastHs.Sort();
                    int lowIdx = Mathf.Clamp(Mathf.FloorToInt(allBreastHs.Count * 0.06f), 0, allBreastHs.Count - 1);
                    float rawUnder = allBreastHs[lowIdx];
                    hUnderbust = Mathf.Clamp(
                        rawUnder,
                        Mathf.Lerp(hHips, hNeck, 0.38f),
                        hBust - 0.035f * torsoSpan);
                }
            }

            cache.BustAnchor = EncodeSpineAnchor(chainHeights, hBust);
            cache.UnderbustAnchor = EncodeSpineAnchor(chainHeights, hUnderbust);

            // 2. Calibrate natural Waist (minimum perimeter in anatomical lower-ribcage-to-iliac band).
            float waistLow = Mathf.Lerp(hHips, hNeck, 0.18f);
            float waistHigh = Mathf.Min(Mathf.Lerp(hHips, hNeck, 0.44f), hUnderbust - 0.04f * torsoSpan);
            float bestWaistH = Mathf.Lerp(hHips, hNeck, 0.30f);
            if (waistHigh > waistLow + 0.01f)
            {
                float bestPerim = float.PositiveInfinity;
                const int waistSteps = 9;
                for (int s = 0; s < waistSteps; s++)
                {
                    float candH = Mathf.Lerp(waistLow, waistHigh, s / (float)(waistSteps - 1));
                    Vector3 origin = GetSpinePointAtHeight(cache.TorsoChainBones, preWorld, rootPos, up, candH);
                    BodyCircumferenceSlice slice = SliceBodyMeshes(
                        cache, BodyCircumferenceKind.Waist, origin, up, right, forward,
                        isThighSlice: false, requireSingleClosedLoop: false);
                    if (slice.IsValid && slice.PerimeterCm < bestPerim)
                    {
                        bestPerim = slice.PerimeterCm;
                        bestWaistH = candH;
                    }
                }
            }
            cache.WaistAnchor = EncodeSpineAnchor(chainHeights, bestWaistH);

            // 3. Calibrate Hip (fullest unified pelvis/glute circumference above the crotch split).
            float hUpperLeg = hHips - 0.04f * avatarHeight;
            bool hasUpperLeg = false;
            if (map.LeftUpperLeg != null && map.RightUpperLeg != null)
            {
                hUpperLeg = 0.5f * (
                    DotUp(GetBonePos(preWorld, map.LeftUpperLeg) - rootPos, up) +
                    DotUp(GetBonePos(preWorld, map.RightUpperLeg) - rootPos, up));
                hasUpperLeg = true;
            }
            else if (map.LeftUpperLeg != null || map.RightUpperLeg != null)
            {
                Transform ul = map.LeftUpperLeg ?? map.RightUpperLeg;
                hUpperLeg = DotUp(GetBonePos(preWorld, ul) - rootPos, up);
                hasUpperLeg = true;
            }

            float hipLow = Mathf.Min(hUpperLeg, hHips) - 0.015f * avatarHeight;
            float hipHigh = Mathf.Min(
                Mathf.Max(hHips + 0.03f * avatarHeight, hUpperLeg + 0.08f * avatarHeight),
                bestWaistH - 0.04f * avatarHeight);
            float bestHipH = Mathf.Lerp(hUpperLeg, hHips, 0.45f);
            float bestHipWidthCm = 0f;
            if (hipHigh > hipLow + 0.005f)
            {
                float bestHipPerim = -1f;
                const int hipSteps = 9;
                for (int s = 0; s < hipSteps; s++)
                {
                    float candH = Mathf.Lerp(hipLow, hipHigh, s / (float)(hipSteps - 1));
                    Vector3 origin = GetPelvisPointAtHeight(map, preWorld, rootPos, up, candH);
                    BodyCircumferenceSlice slice = SliceBodyMeshes(
                        cache, BodyCircumferenceKind.Hip, origin, up, right, forward,
                        isThighSlice: false, requireSingleClosedLoop: true);
                    if (slice.IsValid && slice.PerimeterCm > bestHipPerim)
                    {
                        bestHipPerim = slice.PerimeterCm;
                        bestHipH = candH;
                        bestHipWidthCm = slice.WidthCm;
                    }
                }
            }

            if (hasUpperLeg && Mathf.Abs(hHips - hUpperLeg) > 0.015f)
            {
                cache.HipUsesUpperLegSegment = true;
                cache.HipPelvisLerpT = Mathf.Clamp((bestHipH - hUpperLeg) / (hHips - hUpperLeg), -0.5f, 1.5f);
            }
            else
            {
                cache.HipUsesUpperLegSegment = false;
                cache.HipHipsOffsetRatio = (bestHipH - hHips) / Mathf.Max(0.2f, avatarHeight);
            }

            // 4. Calibrate Thigh fraction along UpperLeg -> LowerLeg (cleanly below groin merge).
            Transform thighUpper = cache.UseLeftThigh ? map.LeftUpperLeg : map.RightUpperLeg;
            Transform thighLower = cache.UseLeftThigh ? map.LeftLowerLeg : map.RightLowerLeg;
            cache.ThighLerpT = 0.42f;
            if (thighUpper != null && thighLower != null)
            {
                Vector3 pU = GetBonePos(preWorld, thighUpper);
                Vector3 pL = GetBonePos(preWorld, thighLower);
                Vector3 legVec = pL - pU;
                float legLen = legVec.magnitude;
                if (legLen > 0.04f)
                {
                    Vector3 legAxis = legVec / legLen;
                    BuildThighPlaneAxes(legAxis, right, forward, out Vector3 tU, out Vector3 tV);
                    float maxSingleThighWidthCm = bestHipWidthCm > 10f
                        ? (0.72f * bestHipWidthCm)
                        : (32f * cache.AvatarScale);
                    float[] candidates = { 0.34f, 0.38f, 0.42f, 0.46f, 0.50f };
                    for (int i = 0; i < candidates.Length; i++)
                    {
                        float t = candidates[i];
                        Vector3 origin = Vector3.Lerp(pU, pL, t);
                        BodyCircumferenceSlice slice = SliceBodyMeshes(
                            cache, BodyCircumferenceKind.Thigh, origin, legAxis, tU, tV,
                            isThighSlice: true, requireSingleClosedLoop: true);
                        if (slice.IsValid && slice.WidthCm <= maxSingleThighWidthCm)
                        {
                            cache.ThighLerpT = t;
                            break;
                        }
                    }
                }
            }
        }

        private static SpineChainAnchor EncodeSpineAnchor(float[] chainHeights, float targetH)
        {
            if (chainHeights == null || chainHeights.Length == 0)
            {
                return new SpineChainAnchor { LowerIndex = -1, UpperIndex = -1, FallbackHeight = targetH };
            }
            if (chainHeights.Length == 1)
            {
                return new SpineChainAnchor
                {
                    LowerIndex = 0,
                    UpperIndex = 0,
                    T = targetH - chainHeights[0],
                    FallbackHeight = targetH,
                };
            }

            for (int i = 0; i < chainHeights.Length - 1; i++)
            {
                float h0 = chainHeights[i];
                float h1 = chainHeights[i + 1];
                bool isLast = i == chainHeights.Length - 2;
                if (targetH <= h1 || isLast)
                {
                    float span = h1 - h0;
                    float t = Mathf.Abs(span) > 1e-4f ? (targetH - h0) / span : 0f;
                    return new SpineChainAnchor
                    {
                        LowerIndex = i,
                        UpperIndex = i + 1,
                        T = Mathf.Clamp(t, -1.5f, 2.5f),
                        FallbackHeight = targetH,
                    };
                }
            }

            return new SpineChainAnchor { LowerIndex = 0, UpperIndex = 0, T = 0f, FallbackHeight = targetH };
        }

        private static float EvaluateSpineAnchorHeight(
            AvatarCircumferenceCache cache,
            in SpineChainAnchor anchor,
            Dictionary<Transform, Matrix4x4> postWorld,
            Vector3 rootPos,
            Vector3 up)
        {
            Transform[] chain = cache.TorsoChainBones;
            if (chain == null || chain.Length == 0 || anchor.LowerIndex < 0)
                return anchor.FallbackHeight;

            if (chain.Length == 1 || anchor.LowerIndex == anchor.UpperIndex)
            {
                float h0 = DotUp(GetBonePos(postWorld, chain[anchor.LowerIndex]) - rootPos, up);
                return h0 + anchor.T;
            }

            float ha = DotUp(GetBonePos(postWorld, chain[anchor.LowerIndex]) - rootPos, up);
            float hb = DotUp(GetBonePos(postWorld, chain[anchor.UpperIndex]) - rootPos, up);
            return ha + (hb - ha) * anchor.T;
        }

        //------------------------------------------------------------------------------------------
        // Skinning & Slice Evaluation

        private static void SkinPreparedMeshes(
            AvatarCircumferenceCache cache,
            Dictionary<Transform, Matrix4x4> boneWorldMatrices)
        {
            for (int mIdx = 0; mIdx < cache.Meshes.Count; mIdx++)
            {
                PreparedBodyMesh pm = cache.Meshes[mIdx];
                Vector3[] restPos = pm.RestPos;
                Vector3[] outPos = pm.SkinnedWorldPos;
                int[] active = pm.ActiveVertices;

                BodyStudioMeshEval.ResolveBoneWorldMatrix(pm.Renderer.transform, boneWorldMatrices, out Matrix4x4 fallbackWorld);

                if (pm.Bones == null || pm.Bones.Length == 0)
                {
                    for (int i = 0; i < active.Length; i++)
                    {
                        int v = active[i];
                        outPos[v] = fallbackWorld.MultiplyPoint3x4(restPos[v]);
                    }
                    continue;
                }

                int boneCount = pm.Bones.Length;
                if (skinMats.Length < boneCount) skinMats = new Matrix4x4[boneCount];
                Matrix4x4[] binds = pm.Bindposes;
                for (int b = 0; b < boneCount; b++)
                {
                    Transform bone = pm.Bones[b];
                    Matrix4x4 bind = (binds != null && b < binds.Length) ? binds[b] : Matrix4x4.identity;
                    if (bone != null && BodyStudioMeshEval.ResolveBoneWorldMatrix(bone, boneWorldMatrices, out Matrix4x4 bwMat))
                        skinMats[b] = bwMat * bind;
                    else
                        skinMats[b] = fallbackWorld * bind;
                }

                if (pm.HasVarWeights)
                {
                    byte[] counts = pm.BoneCounts;
                    BoneWeight1[] weights = pm.AllWeights;
                    int[] offsets = pm.WeightOffsets;

                    for (int i = 0; i < active.Length; i++)
                    {
                        int v = active[i];
                        int c = counts[v];
                        int cursor = offsets[v];
                        Vector3 p = restPos[v];
                        Vector3 wp = Vector3.zero;
                        float wSum = 0f;

                        for (int k = 0; k < c; k++)
                        {
                            BoneWeight1 bw = weights[cursor + k];
                            if (bw.weight <= 0f || (uint)bw.boneIndex >= (uint)boneCount) continue;
                            wp += skinMats[bw.boneIndex].MultiplyPoint3x4(p) * bw.weight;
                            wSum += bw.weight;
                        }

                        outPos[v] = wSum >= 1e-4f
                            ? (Mathf.Abs(wSum - 1f) > 1e-4f ? wp * (1f / wSum) : wp)
                            : fallbackWorld.MultiplyPoint3x4(p);
                    }
                }
                else if (pm.FallbackWeights4 != null && pm.FallbackWeights4.Length == restPos.Length)
                {
                    BoneWeight[] bw4 = pm.FallbackWeights4;
                    for (int i = 0; i < active.Length; i++)
                    {
                        int v = active[i];
                        BoneWeight bw = bw4[v];
                        Vector3 p = restPos[v];
                        Vector3 wp = Vector3.zero;
                        float wSum = 0f;

                        if (bw.weight0 > 0f && (uint)bw.boneIndex0 < (uint)boneCount)
                        {
                            wp += skinMats[bw.boneIndex0].MultiplyPoint3x4(p) * bw.weight0;
                            wSum += bw.weight0;
                        }
                        if (bw.weight1 > 0f && (uint)bw.boneIndex1 < (uint)boneCount)
                        {
                            wp += skinMats[bw.boneIndex1].MultiplyPoint3x4(p) * bw.weight1;
                            wSum += bw.weight1;
                        }
                        if (bw.weight2 > 0f && (uint)bw.boneIndex2 < (uint)boneCount)
                        {
                            wp += skinMats[bw.boneIndex2].MultiplyPoint3x4(p) * bw.weight2;
                            wSum += bw.weight2;
                        }
                        if (bw.weight3 > 0f && (uint)bw.boneIndex3 < (uint)boneCount)
                        {
                            wp += skinMats[bw.boneIndex3].MultiplyPoint3x4(p) * bw.weight3;
                            wSum += bw.weight3;
                        }

                        outPos[v] = wSum >= 1e-4f
                            ? (Mathf.Abs(wSum - 1f) > 1e-4f ? wp * (1f / wSum) : wp)
                            : fallbackWorld.MultiplyPoint3x4(p);
                    }
                }
                else
                {
                    for (int i = 0; i < active.Length; i++)
                    {
                        int v = active[i];
                        outPos[v] = fallbackWorld.MultiplyPoint3x4(restPos[v]);
                    }
                }
            }
        }

        private static BodyCircumferenceSlice EvaluateKindFromSkinned(
            AvatarCircumferenceCache cache,
            BodyCircumferenceKind measureKind,
            in BodyMainParams main,
            Dictionary<Transform, Matrix4x4> postWorld,
            Vector3 right,
            Vector3 up,
            Vector3 forward)
        {
            BodyBoneMap map = cache.BoneMap;
            Vector3 rootPos = cache.AvatarRoot.transform.position;

            switch (measureKind)
            {
                case BodyCircumferenceKind.Bust:
                {
                    float h = EvaluateSpineAnchorHeight(cache, in cache.BustAnchor, postWorld, rootPos, up);
                    if (map.HasBreastBones && cache.HasSkinnedBreastWeights)
                    {
                        float hScale = SanitizePositive(main.overallHeight);
                        float bOffset = 0.5f * (main.breastHeight.EffectiveLeft + main.breastHeight.EffectiveRight) * hScale;
                        h += bOffset;
                    }
                    Vector3 origin = GetSpinePointAtHeight(cache.TorsoChainBones, postWorld, rootPos, up, h);
                    return SliceBodyMeshes(cache, measureKind, origin, up, right, forward,
                        isThighSlice: false, requireSingleClosedLoop: false);
                }

                case BodyCircumferenceKind.Underbust:
                {
                    float h = EvaluateSpineAnchorHeight(cache, in cache.UnderbustAnchor, postWorld, rootPos, up);
                    Vector3 origin = GetSpinePointAtHeight(cache.TorsoChainBones, postWorld, rootPos, up, h);
                    return SliceBodyMeshes(cache, measureKind, origin, up, right, forward,
                        isThighSlice: false, requireSingleClosedLoop: false);
                }

                case BodyCircumferenceKind.Waist:
                {
                    float h = EvaluateSpineAnchorHeight(cache, in cache.WaistAnchor, postWorld, rootPos, up);
                    Vector3 origin = GetSpinePointAtHeight(cache.TorsoChainBones, postWorld, rootPos, up, h);
                    return SliceBodyMeshes(cache, measureKind, origin, up, right, forward,
                        isThighSlice: false, requireSingleClosedLoop: false);
                }

                case BodyCircumferenceKind.Hip:
                {
                    float hHips = map.Hips != null ? DotUp(GetBonePos(postWorld, map.Hips) - rootPos, up) : 0.85f;
                    float hHip;
                    if (cache.HipUsesUpperLegSegment && (map.LeftUpperLeg != null || map.RightUpperLeg != null))
                    {
                        float hUl = (map.LeftUpperLeg != null && map.RightUpperLeg != null)
                            ? 0.5f * (
                                DotUp(GetBonePos(postWorld, map.LeftUpperLeg) - rootPos, up) +
                                DotUp(GetBonePos(postWorld, map.RightUpperLeg) - rootPos, up))
                            : DotUp(GetBonePos(postWorld, map.LeftUpperLeg ?? map.RightUpperLeg) - rootPos, up);
                        hHip = hUl + (hHips - hUl) * cache.HipPelvisLerpT;
                    }
                    else
                    {
                        float scaleH = cache.RestAvatarHeight * SanitizePositive(main.overallHeight);
                        hHip = hHips + cache.HipHipsOffsetRatio * scaleH;
                    }
                    Vector3 origin = GetPelvisPointAtHeight(map, postWorld, rootPos, up, hHip);
                    return SliceBodyMeshes(cache, measureKind, origin, up, right, forward,
                        isThighSlice: false, requireSingleClosedLoop: false);
                }

                case BodyCircumferenceKind.Thigh:
                {
                    Transform thighUpper = cache.UseLeftThigh ? map.LeftUpperLeg : map.RightUpperLeg;
                    Transform thighLower = cache.UseLeftThigh ? map.LeftLowerLeg : map.RightLowerLeg;
                    if (thighUpper == null || thighLower == null)
                        return new BodyCircumferenceSlice { Kind = measureKind, IsValid = false };

                    Vector3 pU = GetBonePos(postWorld, thighUpper);
                    Vector3 pL = GetBonePos(postWorld, thighLower);
                    Vector3 legVec = pL - pU;
                    float legLen = legVec.magnitude;
                    if (legLen <= 1e-3f)
                        return new BodyCircumferenceSlice { Kind = measureKind, IsValid = false };

                    Vector3 legAxis = legVec / legLen;
                    BuildThighPlaneAxes(legAxis, right, forward, out Vector3 tU, out Vector3 tV);
                    Vector3 origin = Vector3.Lerp(pU, pL, cache.ThighLerpT);
                    return SliceBodyMeshes(cache, measureKind, origin, legAxis, tU, tV,
                        isThighSlice: true, requireSingleClosedLoop: false);
                }

                default:
                    return default;
            }
        }

        // Main-thread scratch. Weld keys span all meshes in one slice, vertex indices do not.
        private static readonly Dictionary<PosKey3D, int> weldKeys = new Dictionary<PosKey3D, int>(512);
        private static readonly List<Vector3> weldPositions = new List<Vector3>(512);
        private static readonly List<float> weldDistances = new List<float>(512);
        private static int[] weldStamp = Array.Empty<int>(), weldIds = Array.Empty<int>();
        private static int weldGeneration;
        private static Matrix4x4[] skinMats = Array.Empty<Matrix4x4>();

        private static BodyCircumferenceSlice SliceBodyMeshes(
            AvatarCircumferenceCache cache,
            BodyCircumferenceKind measureKind,
            Vector3 planeOrigin,
            Vector3 planeNormal,
            Vector3 axisU,
            Vector3 axisV,
            bool isThighSlice,
            bool requireSingleClosedLoop)
        {
            var slice = new BodyCircumferenceSlice
            {
                Kind = measureKind,
                IsValid = false,
                PlaneOrigin = planeOrigin,
                PlaneNormal = planeNormal,
                AxisU = axisU,
                AxisV = axisV,
            };

            float weldScale = 10000f / Mathf.Max(0.20f, cache.AvatarScale);
            var posToWeld = weldKeys;
            posToWeld.Clear();
            var weldWorldPos = weldPositions;
            weldWorldPos.Clear();
            var weldDist = weldDistances;
            weldDist.Clear();

            var edgeLookup = new Dictionary<ulong, int>(256);
            var edgePoints2D = new List<Vector2>(256);
            var segments = new List<SliceSegment>(256);

            for (int mIdx = 0; mIdx < cache.Meshes.Count; mIdx++)
            {
                PreparedBodyMesh pm = cache.Meshes[mIdx];
                int[] tris = isThighSlice ? pm.ThighCandidateTris : pm.TorsoCandidateTris;
                if (tris == null || tris.Length < 3) continue;

                Vector3[] worldPos = pm.SkinnedWorldPos;
                int vc = worldPos.Length;
                if (weldStamp.Length < vc)
                {
                    weldStamp = new int[vc];
                    weldIds = new int[vc];
                }
                if (++weldGeneration == int.MaxValue)
                {
                    Array.Clear(weldStamp, 0, weldStamp.Length);
                    weldGeneration = 1;
                }
                int generation = weldGeneration;
                int GetWeld(int vIdx)
                {
                    if (weldStamp[vIdx] == generation) return weldIds[vIdx];
                    int w;
                    Vector3 wp = worldPos[vIdx];
                    var key = new PosKey3D(wp, weldScale);
                    if (!posToWeld.TryGetValue(key, out w))
                    {
                        w = weldWorldPos.Count;
                        posToWeld.Add(key, w);
                        weldWorldPos.Add(wp);
                        float d = Vector3.Dot(wp - planeOrigin, planeNormal);
                        if (Mathf.Abs(d) < 1e-7f) d = 1e-7f;
                        weldDist.Add(d);
                    }
                    weldStamp[vIdx] = generation;
                    weldIds[vIdx] = w;
                    return w;
                }

                for (int t = 0; t + 2 < tris.Length; t += 3)
                {
                    int ia = tris[t];
                    int ib = tris[t + 1];
                    int ic = tris[t + 2];

                    Vector3 pa = worldPos[ia];
                    Vector3 pb = worldPos[ib];
                    Vector3 pc = worldPos[ic];

                    // Quick float sign check before welding non-intersecting triangles.
                    float rawDa = Vector3.Dot(pa - planeOrigin, planeNormal);
                    float rawDb = Vector3.Dot(pb - planeOrigin, planeNormal);
                    float rawDc = Vector3.Dot(pc - planeOrigin, planeNormal);
                    if ((rawDa > 1e-6f && rawDb > 1e-6f && rawDc > 1e-6f)
                        || (rawDa < -1e-6f && rawDb < -1e-6f && rawDc < -1e-6f))
                    {
                        continue;
                    }

                    int wa = GetWeld(ia);
                    int wb = GetWeld(ib);
                    int wc = GetWeld(ic);
                    if (wa == wb || wb == wc || wc == wa) continue;

                    float da = weldDist[wa];
                    float db = weldDist[wb];
                    float dc = weldDist[wc];

                    bool sa = da > 0f;
                    bool sb = db > 0f;
                    bool sc = dc > 0f;
                    if (sa == sb && sb == sc) continue;

                    int wSolo, w1, w2;
                    if (sa != sb && sa != sc) { wSolo = wa; w1 = wb; w2 = wc; }
                    else if (sb != sa && sb != sc) { wSolo = wb; w1 = wc; w2 = wa; }
                    else { wSolo = wc; w1 = wa; w2 = wb; }

                    int e0 = GetOrCreateCrossedEdge(
                        wSolo, w1, weldWorldPos, weldDist, planeOrigin, axisU, axisV, edgeLookup, edgePoints2D);
                    int e1 = GetOrCreateCrossedEdge(
                        wSolo, w2, weldWorldPos, weldDist, planeOrigin, axisU, axisV, edgeLookup, edgePoints2D);
                    if (e0 == e1) continue;

                    Vector2 p0 = edgePoints2D[e0];
                    Vector2 p1 = edgePoints2D[e1];
                    Vector3 triNrm = Vector3.Cross(pb - pa, pc - pa);
                    Vector3 segWorld = axisU * (p1.x - p0.x) + axisV * (p1.y - p0.y);
                    // Orient segment counter-clockwise around interior when viewed down -planeNormal.
                    if (Vector3.Dot(Vector3.Cross(planeNormal, segWorld), triNrm) < 0f)
                    {
                        segments.Add(new SliceSegment { EdgeA = e1, EdgeB = e0, PointA = p1, PointB = p0 });
                    }
                    else
                    {
                        segments.Add(new SliceSegment { EdgeA = e0, EdgeB = e1, PointA = p0, PointB = p1 });
                    }
                }
            }

            int edgeCount = edgePoints2D.Count;
            if (edgeCount < 3 || segments.Count < 3)
                return slice;

            List<Vector2> isolatedPoints = IsolateTargetCrossSectionPoints(
                edgePoints2D,
                segments,
                cache.AvatarScale,
                isThighSlice,
                requireSingleClosedLoop);

            if (isolatedPoints == null || isolatedPoints.Count < 3)
                return slice;

            List<Vector2> hull2D = ComputeConvexHull2D(isolatedPoints);
            if (hull2D.Count < 3)
                return slice;

            double perimMeters = 0.0;
            double area2 = 0.0;
            float uMin = hull2D[0].x, uMax = hull2D[0].x;
            float vMin = hull2D[0].y, vMax = hull2D[0].y;
            var hull3D = new Vector3[hull2D.Count];

            for (int i = 0; i < hull2D.Count; i++)
            {
                Vector2 cur = hull2D[i];
                Vector2 nxt = hull2D[(i + 1) % hull2D.Count];
                double dx = (double)nxt.x - cur.x;
                double dy = (double)nxt.y - cur.y;
                perimMeters += Math.Sqrt(dx * dx + dy * dy);
                area2 += (double)cur.x * nxt.y - (double)nxt.x * cur.y;

                if (cur.x < uMin) uMin = cur.x; else if (cur.x > uMax) uMax = cur.x;
                if (cur.y < vMin) vMin = cur.y; else if (cur.y > vMax) vMax = cur.y;

                hull3D[i] = planeOrigin + axisU * cur.x + axisV * cur.y;
            }

            float perimCm = (float)(perimMeters * 100.0);
            if (Math.Abs(area2) <= 1e-6 || perimCm < 2.0f || perimCm > 500.0f)
                return slice;

            slice.IsValid = true;
            slice.PerimeterCm = perimCm;
            slice.WidthCm = (uMax - uMin) * 100f;
            slice.DepthCm = (vMax - vMin) * 100f;
            slice.HullWorldPoints = hull3D;
            slice.IntersectionPointCount = isolatedPoints.Count;
            return slice;
        }

        private static int GetOrCreateCrossedEdge(
            int wA,
            int wB,
            List<Vector3> weldWorldPos,
            List<float> weldDist,
            Vector3 planeOrigin,
            Vector3 axisU,
            Vector3 axisV,
            Dictionary<ulong, int> edgeLookup,
            List<Vector2> edgePoints2D)
        {
            int lo = wA < wB ? wA : wB;
            int hi = wA < wB ? wB : wA;
            ulong key = ((ulong)(uint)lo << 32) | (uint)hi;
            if (edgeLookup.TryGetValue(key, out int idx))
                return idx;

            float dLo = weldDist[lo];
            float dHi = weldDist[hi];
            float denom = dLo - dHi;
            float t = Mathf.Abs(denom) > 1e-12f ? Mathf.Clamp01(dLo / denom) : 0.5f;
            Vector3 p = Vector3.Lerp(weldWorldPos[lo], weldWorldPos[hi], t);
            Vector3 rel = p - planeOrigin;
            var p2 = new Vector2(Vector3.Dot(rel, axisU), Vector3.Dot(rel, axisV));

            idx = edgePoints2D.Count;
            edgePoints2D.Add(p2);
            edgeLookup.Add(key, idx);
            return idx;
        }

        private sealed class ComponentInfo
        {
            public readonly List<int> Nodes = new List<int>(64);
            public double WindingSum;
            public float UMin = float.PositiveInfinity;
            public float UMax = float.NegativeInfinity;
            public float VMin = float.PositiveInfinity;
            public float VMax = float.NegativeInfinity;
            public float MinDistSqToOrigin = float.PositiveInfinity;
            public bool IsClosedLoop = true;

            public bool StraddlesOrigin(float pad)
            {
                return UMin <= pad && UMax >= -pad && VMin <= pad && VMax >= -pad;
            }
        }

        /// <summary>
        /// Isolates the connected cross-section loop enclosing the anatomical reference axis (0, 0),
        /// rejecting disconnected exterior loops (opposite leg, stray tail, hair strands, or detached props)
        /// while gracefully handling armpit-split open torso arcs and modular breast submeshes.
        /// </summary>
        private static List<Vector2> IsolateTargetCrossSectionPoints(
            List<Vector2> edgePoints2D,
            List<SliceSegment> segments,
            float avatarScale,
            bool isThighSlice,
            bool requireSingleClosedLoop)
        {
            int n = edgePoints2D.Count;
            var parent = new int[n];
            var degree = new int[n];
            for (int i = 0; i < n; i++) parent[i] = i;

            int Find(int x)
            {
                while (parent[x] != x)
                {
                    parent[x] = parent[parent[x]];
                    x = parent[x];
                }
                return x;
            }

            void Union(int a, int b)
            {
                int ra = Find(a);
                int rb = Find(b);
                if (ra != rb) parent[rb] = ra;
            }

            for (int i = 0; i < segments.Count; i++)
            {
                SliceSegment seg = segments[i];
                Union(seg.EdgeA, seg.EdgeB);
                degree[seg.EdgeA]++;
                degree[seg.EdgeB]++;
            }

            var compByRoot = new Dictionary<int, ComponentInfo>(8);
            var comps = new List<ComponentInfo>(8);

            for (int i = 0; i < n; i++)
            {
                int r = Find(i);
                if (!compByRoot.TryGetValue(r, out ComponentInfo info))
                {
                    info = new ComponentInfo();
                    compByRoot.Add(r, info);
                    comps.Add(info);
                }
                info.Nodes.Add(i);
                if (degree[i] < 2) info.IsClosedLoop = false;

                Vector2 p = edgePoints2D[i];
                if (p.x < info.UMin) info.UMin = p.x;
                if (p.x > info.UMax) info.UMax = p.x;
                if (p.y < info.VMin) info.VMin = p.y;
                if (p.y > info.VMax) info.VMax = p.y;
                float dSq = p.sqrMagnitude;
                if (dSq < info.MinDistSqToOrigin) info.MinDistSqToOrigin = dSq;
            }

            for (int i = 0; i < segments.Count; i++)
            {
                SliceSegment seg = segments[i];
                ComponentInfo info = compByRoot[Find(seg.EdgeA)];
                Vector2 a = seg.PointA;
                Vector2 b = seg.PointB;
                double cross = (double)a.x * b.y - (double)a.y * b.x;
                double dot = (double)a.x * b.x + (double)a.y * b.y;
                if (Math.Abs(cross) > 1e-14 || Math.Abs(dot) > 1e-14)
                    info.WindingSum += Math.Atan2(cross, dot);
            }

            float originPad = 0.025f * avatarScale;
            float enclosureWinding = isThighSlice ? 2.4f : 3.6f;

            // Search for primary connected loop enclosing the bone axis (0, 0).
            ComponentInfo primary = null;
            float bestScore = float.NegativeInfinity;
            for (int i = 0; i < comps.Count; i++)
            {
                ComponentInfo c = comps[i];
                if (c.Nodes.Count < 3) continue;
                double absW = Math.Abs(c.WindingSum);
                if (absW >= enclosureWinding && c.StraddlesOrigin(originPad))
                {
                    float score = (float)absW * 10f - Mathf.Sqrt(c.MinDistSqToOrigin);
                    if (score > bestScore)
                    {
                        bestScore = score;
                        primary = c;
                    }
                }
            }

            if (requireSingleClosedLoop && primary == null)
                return null;

            var output = new List<Vector2>(n);
            float touchDistSq = (0.010f * avatarScale) * (0.010f * avatarScale);

            if (primary != null)
            {
                var accepted = new HashSet<ComponentInfo> { primary };
                AddComponentPoints(primary, edgePoints2D, output);

                // For torso (especially modular bodies with separate breast shell meshes), include only
                // secondary components that physically touch/overlap the accepted torso shell,
                // while rejecting any detached exterior loop (tail, hair strand, opposite limb).
                if (!isThighSlice && comps.Count > 1)
                    AppendTouchingSecondaryComponents(comps, accepted, edgePoints2D, output, touchDistSq);

                return output;
            }

            // Fallback when armpit or UV-seam gaps split the enclosing loop into open arcs around (0, 0):
            // 1. Collect valid open/enclosing torso arcs around (0, 0), rejecting closed non-enclosing
            //    exterior tubes (tails, hair strands, opposite limbs) and distant outliers in pass 1.
            float maxRadius = (isThighSlice ? 0.22f : 0.36f) * avatarScale;
            float maxRadiusSq = maxRadius * maxRadius;
            double totalWinding = 0.0;
            var acceptedFallback = new HashSet<ComponentInfo>();

            for (int i = 0; i < comps.Count; i++)
            {
                ComponentInfo c = comps[i];
                if (c.Nodes.Count < 3) continue;
                if (c.MinDistSqToOrigin > maxRadiusSq) continue;
                // A closed loop with ~0 winding around (0, 0) is an exterior loop unless it touches the torso shell below.
                if (c.IsClosedLoop && Math.Abs(c.WindingSum) < 1.5) continue;

                acceptedFallback.Add(c);
                AddComponentPoints(c, edgePoints2D, output);
                totalWinding += c.WindingSum;
            }

            if (output.Count < 3 || (isThighSlice && Math.Abs(totalWinding) < 1.2))
                return null;

            // 2. For torso slices (Bust/Underbust/Waist/Hip), include secondary components
            //    (such as closed modular breast shell loops anterior to the spine) that physically
            //    touch/overlap the accepted open torso arcs within touchDistSq.
            if (!isThighSlice && comps.Count > acceptedFallback.Count)
                AppendTouchingSecondaryComponents(comps, acceptedFallback, edgePoints2D, output, touchDistSq);

            return output;
        }

        private static void AddComponentPoints(ComponentInfo comp, List<Vector2> src, List<Vector2> dst)
        {
            for (int i = 0; i < comp.Nodes.Count; i++)
                dst.Add(src[comp.Nodes[i]]);
        }

        private static void AppendTouchingSecondaryComponents(
            List<ComponentInfo> comps,
            HashSet<ComponentInfo> accepted,
            List<Vector2> pts,
            List<Vector2> output,
            float maxDistSq)
        {
            if (output.Count == 0) return;

            float pad = Mathf.Max(1e-5f, Mathf.Sqrt(maxDistSq));
            float invCell = 1f / pad;
            var grid = new Dictionary<PosKey2D, List<Vector2>>(output.Count + 32);

            float uMin = float.PositiveInfinity, uMax = float.NegativeInfinity;
            float vMin = float.PositiveInfinity, vMax = float.NegativeInfinity;

            void IndexPoint(Vector2 p)
            {
                if (p.x < uMin) uMin = p.x;
                if (p.x > uMax) uMax = p.x;
                if (p.y < vMin) vMin = p.y;
                if (p.y > vMax) vMax = p.y;

                var key = new PosKey2D(Mathf.FloorToInt(p.x * invCell), Mathf.FloorToInt(p.y * invCell));
                if (!grid.TryGetValue(key, out List<Vector2> bucket))
                {
                    bucket = new List<Vector2>(4);
                    grid.Add(key, bucket);
                }
                bucket.Add(p);
            }

            for (int i = 0; i < output.Count; i++)
                IndexPoint(output[i]);

            for (int pass = 0; pass < 3; pass++)
            {
                bool addedAny = false;
                for (int i = 0; i < comps.Count; i++)
                {
                    ComponentInfo other = comps[i];
                    if (accepted.Contains(other) || other.Nodes.Count < 3)
                        continue;

                    if (other.UMax < uMin - pad || other.UMin > uMax + pad
                        || other.VMax < vMin - pad || other.VMin > vMax + pad)
                    {
                        continue;
                    }

                    bool touches = false;
                    for (int nIdx = 0; nIdx < other.Nodes.Count && !touches; nIdx++)
                    {
                        Vector2 a = pts[other.Nodes[nIdx]];
                        int cx = Mathf.FloorToInt(a.x * invCell);
                        int cy = Mathf.FloorToInt(a.y * invCell);
                        for (int dx = -1; dx <= 1 && !touches; dx++)
                        {
                            for (int dy = -1; dy <= 1; dy++)
                            {
                                if (grid.TryGetValue(new PosKey2D(cx + dx, cy + dy), out List<Vector2> bucket))
                                {
                                    for (int k = 0; k < bucket.Count; k++)
                                    {
                                        if ((a - bucket[k]).sqrMagnitude <= maxDistSq)
                                        {
                                            touches = true;
                                            break;
                                        }
                                    }
                                }
                            }
                        }
                    }

                    if (touches)
                    {
                        accepted.Add(other);
                        for (int nIdx = 0; nIdx < other.Nodes.Count; nIdx++)
                        {
                            Vector2 p = pts[other.Nodes[nIdx]];
                            output.Add(p);
                            IndexPoint(p);
                        }
                        addedAny = true;
                    }
                }

                if (!addedAny) break;
            }
        }

        //------------------------------------------------------------------------------------------
        // Andrew's Monotone Chain 2D Convex Hull (O(N log N), double-precision orientation test)

        public static List<Vector2> ComputeConvexHull2D(IReadOnlyList<Vector2> points)
        {
            var hull = new List<Vector2>();
            if (points == null || points.Count == 0) return hull;

            var sorted = new List<Vector2>(points.Count);
            for (int i = 0; i < points.Count; i++)
            {
                Vector2 p = points[i];
                if (float.IsNaN(p.x) || float.IsNaN(p.y) || float.IsInfinity(p.x) || float.IsInfinity(p.y))
                    continue;
                sorted.Add(p);
            }

            if (sorted.Count < 3) return sorted;

            sorted.Sort((a, b) =>
            {
                int cx = a.x.CompareTo(b.x);
                return cx != 0 ? cx : a.y.CompareTo(b.y);
            });

            // Deduplicate near-coincident points
            var unique = new List<Vector2>(sorted.Count) { sorted[0] };
            for (int i = 1; i < sorted.Count; i++)
            {
                if ((sorted[i] - unique[unique.Count - 1]).sqrMagnitude > 1e-12f)
                    unique.Add(sorted[i]);
            }

            int m = unique.Count;
            if (m < 3) return unique;

            var work = new Vector2[m * 2];
            int k = 0;

            // Lower hull
            for (int i = 0; i < m; i++)
            {
                while (k >= 2 && Cross2D(work[k - 2], work[k - 1], unique[i]) <= 0.0)
                    k--;
                work[k++] = unique[i];
            }

            // Upper hull
            int lowerLimit = k + 1;
            for (int i = m - 2; i >= 0; i--)
            {
                while (k >= lowerLimit && Cross2D(work[k - 2], work[k - 1], unique[i]) <= 0.0)
                    k--;
                work[k++] = unique[i];
            }

            int finalCount = k - 1;
            hull.Capacity = finalCount;
            for (int i = 0; i < finalCount; i++)
                hull.Add(work[i]);

            return hull;
        }

        private static double Cross2D(Vector2 o, Vector2 a, Vector2 b)
        {
            return ((double)a.x - o.x) * ((double)b.y - o.y)
                 - ((double)a.y - o.y) * ((double)b.x - o.x);
        }

        //------------------------------------------------------------------------------------------
        // Coordinate Frame Helpers

        private static void GetAvatarBasis(Transform rootTf, out Vector3 right, out Vector3 up, out Vector3 forward)
        {
            up = rootTf != null && rootTf.up.sqrMagnitude > 1e-6f ? rootTf.up.normalized : Vector3.up;
            Vector3 rawFwd = rootTf != null ? Vector3.ProjectOnPlane(rootTf.forward, up) : Vector3.forward;
            if (rawFwd.sqrMagnitude < 1e-6f)
            {
                rawFwd = Vector3.ProjectOnPlane(Vector3.forward, up);
                if (rawFwd.sqrMagnitude < 1e-6f)
                    rawFwd = Vector3.ProjectOnPlane(Vector3.right, up);
            }
            forward = rawFwd.normalized;
            right = Vector3.Cross(up, forward).normalized;
        }

        private static void BuildThighPlaneAxes(
            Vector3 legAxis,
            Vector3 avatarRight,
            Vector3 avatarForward,
            out Vector3 axisU,
            out Vector3 axisV)
        {
            Vector3 projRight = Vector3.ProjectOnPlane(avatarRight, legAxis);
            if (projRight.sqrMagnitude < 1e-6f)
                projRight = Vector3.ProjectOnPlane(avatarForward, legAxis);
            if (projRight.sqrMagnitude < 1e-6f)
                projRight = Vector3.Cross(legAxis, Vector3.up);
            axisU = projRight.normalized;
            axisV = Vector3.Cross(legAxis, axisU).normalized;
        }

        private static float DotUp(Vector3 offset, Vector3 up)
        {
            return Vector3.Dot(offset, up);
        }

        private static Vector3 GetBonePos(Dictionary<Transform, Matrix4x4> worldMats, Transform t)
        {
            if (t == null) return Vector3.zero;
            if (worldMats != null && worldMats.TryGetValue(t, out Matrix4x4 m))
                return new Vector3(m.m03, m.m13, m.m23);
            return t.position;
        }

        private static Vector3 GetSpinePointAtHeight(
            Transform[] chain,
            Dictionary<Transform, Matrix4x4> worldMats,
            Vector3 rootPos,
            Vector3 up,
            float targetH)
        {
            if (chain == null || chain.Length == 0)
                return rootPos + up * targetH;

            if (chain.Length == 1)
            {
                Vector3 p0 = GetBonePos(worldMats, chain[0]);
                float h0 = DotUp(p0 - rootPos, up);
                return p0 + up * (targetH - h0);
            }

            for (int i = 0; i < chain.Length - 1; i++)
            {
                Vector3 p0 = GetBonePos(worldMats, chain[i]);
                Vector3 p1 = GetBonePos(worldMats, chain[i + 1]);
                float h0 = DotUp(p0 - rootPos, up);
                float h1 = DotUp(p1 - rootPos, up);
                bool isLast = i == chain.Length - 2;
                if (targetH <= h1 || isLast)
                {
                    float span = h1 - h0;
                    if (Mathf.Abs(span) > 1e-4f)
                    {
                        float t = Mathf.Clamp((targetH - h0) / span, -0.5f, 1.5f);
                        Vector3 lerped = Vector3.LerpUnclamped(p0, p1, t);
                        float hLerped = DotUp(lerped - rootPos, up);
                        return lerped + up * (targetH - hLerped);
                    }
                    return p0 + up * (targetH - h0);
                }
            }

            Vector3 fallback = GetBonePos(worldMats, chain[0]);
            return fallback + up * (targetH - DotUp(fallback - rootPos, up));
        }

        private static Vector3 GetPelvisPointAtHeight(
            BodyBoneMap map,
            Dictionary<Transform, Matrix4x4> worldMats,
            Vector3 rootPos,
            Vector3 up,
            float targetH)
        {
            Vector3 center = map.Hips != null ? GetBonePos(worldMats, map.Hips) : rootPos;
            if (map.LeftUpperLeg != null && map.RightUpperLeg != null)
            {
                Vector3 midLeg = 0.5f * (GetBonePos(worldMats, map.LeftUpperLeg) + GetBonePos(worldMats, map.RightUpperLeg));
                center = 0.5f * (center + midLeg);
            }
            float curH = DotUp(center - rootPos, up);
            return center + up * (targetH - curH);
        }
    }
}
