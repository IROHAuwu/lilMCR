using System;
using System.Collections.Generic;
using UnityEngine;

namespace lilMCR.BodyStudio
{
    public enum BodyStudioTab
    {
        Main = 0,
        Fine = 1,
        Presets = 2,
    }

    public enum BodyStudioViewSide
    {
        Both = 0,
        Front = 1,
        Side = 2,
    }

    public enum BodyStudioRegionId
    {
        None = 0,
        OverallHeight = 1,
        Head = 2,
        Neck = 3,
        Shoulders = 4,
        Chest = 5,
        TorsoWaist = 6,
        Hips = 7,
        UpperArm = 8,
        LowerArm = 9,
        Hand = 10,
        UpperLeg = 11,
        LowerLeg = 12,
        Foot = 13,
    }

    public enum BodyToggleMode
    {
        Binary = 0,
        MultiPreset = 1,
    }

    public enum BodyDoctorSeverity
    {
        Info = 0,
        Warning = 1,
        Error = 2,
    }

    /// <summary>
    /// Left/right paired float with an optional symmetry lock (syncLR defaults to true).
    /// </summary>
    [Serializable]
    public struct SymmetricFloat
    {
        public float left;
        public float right;
        public bool syncLR;

        public static SymmetricFloat Create(float value, bool syncLR = true)
        {
            return new SymmetricFloat
            {
                left = value,
                right = value,
                syncLR = syncLR,
            };
        }

        public float EffectiveLeft => left;
        public float EffectiveRight => syncLR ? left : right;

        public float Get(bool isLeft)
        {
            return isLeft ? EffectiveLeft : EffectiveRight;
        }

        public void Set(bool isLeft, float value)
        {
            if (syncLR)
            {
                left = value;
                right = value;
            }
            else if (isLeft)
            {
                left = value;
            }
            else
            {
                right = value;
            }
        }

        public void SetBoth(float value)
        {
            left = value;
            right = value;
        }

        public bool IsModified(float defaultValue, float eps = 1e-4f)
        {
            return Mathf.Abs(EffectiveLeft - defaultValue) > eps
                || Mathf.Abs(EffectiveRight - defaultValue) > eps;
        }

        public void Clamp(float min, float max)
        {
            float fallback = (min <= 0f && max >= 0f) ? 0f : 1f;
            left = (float.IsNaN(left) || float.IsInfinity(left)) ? fallback : Mathf.Clamp(left, min, max);
            right = (float.IsNaN(right) || float.IsInfinity(right)) ? fallback : Mathf.Clamp(right, min, max);
            if (syncLR) right = left;
        }

        public void ClampScale(float min, float max)
        {
            bool bothUninitialized = !syncLR
                && (float.IsNaN(left) || float.IsInfinity(left) || left <= 0f)
                && (float.IsNaN(right) || float.IsInfinity(right) || right <= 0f);
            left = (float.IsNaN(left) || float.IsInfinity(left) || left <= 0f) ? 1f : Mathf.Clamp(left, min, max);
            right = (float.IsNaN(right) || float.IsInfinity(right) || right <= 0f) ? 1f : Mathf.Clamp(right, min, max);
            if (bothUninitialized) syncLR = true;
            if (syncLR) right = left;
        }

        public static bool ApproximatelyEqual(SymmetricFloat a, SymmetricFloat b, float eps = 1e-4f)
        {
            return Mathf.Abs(a.EffectiveLeft - b.EffectiveLeft) <= eps
                && Mathf.Abs(a.EffectiveRight - b.EffectiveRight) <= eps;
        }
    }

    /// <summary>
    /// Tab A (Main Parts) body shape parameters.
    /// Scale multipliers default to 1.0; metric bone offsets are in world meters and default to 0.0.
    /// </summary>
    [Serializable]
    public struct BodyMainParams
    {
        // Global & Head/Neck
        public float overallHeight;
        public float headSize;
        public float neckLength;
        public float neckThickness;
        public float neckWidth;                 // X (left-right) thickness multiplier
        public float neckDepth;                 // Z (front-back) thickness multiplier

        // Shoulders & Chest/Breast
        public SymmetricFloat shoulderWidth;    // metric delta per side (meters)
        public SymmetricFloat breastSize;       // uniform scale multiplier
        public SymmetricFloat breastWidthScale; // horizontal X scale multiplier
        public SymmetricFloat breastHeightScale;// vertical Y scale multiplier
        public SymmetricFloat breastProjection; // forward Z scale multiplier
        public SymmetricFloat breastHeight;     // metric Y delta (meters)
        public SymmetricFloat breastSpacing;    // metric X delta per side (meters)

        // Torso / Waist & Pelvis / Hips
        public float torsoWaistWidth;           // X scale multiplier
        public float torsoWaistDepth;           // Z scale multiplier
        public float torsoLength;               // Y scale multiplier
        public float hipWidth;                  // X scale multiplier
        public float hipDepth;                  // Z scale multiplier

        // Limbs
        public SymmetricFloat armLength;        // length scale multiplier
        public SymmetricFloat armThickness;     // radial scale multiplier
        public SymmetricFloat armThicknessY;    // vertical (up-down) cross-section multiplier
        public SymmetricFloat armThicknessZ;    // forward-back cross-section multiplier
        public SymmetricFloat legLength;        // length scale multiplier
        public SymmetricFloat thighThickness;   // radial scale multiplier
        public SymmetricFloat calfThickness;    // radial scale multiplier
        public SymmetricFloat calfWidth;        // left-right (X) cross-section multiplier
        public SymmetricFloat calfDepth;        // front-back (Z) cross-section multiplier

        public static BodyMainParams Default()
        {
            return new BodyMainParams
            {
                overallHeight = 1f,
                headSize = 1f,
                neckLength = 1f,
                neckThickness = 1f,
                neckWidth = 1f,
                neckDepth = 1f,
                shoulderWidth = SymmetricFloat.Create(0f),
                breastSize = SymmetricFloat.Create(1f),
                breastWidthScale = SymmetricFloat.Create(1f),
                breastHeightScale = SymmetricFloat.Create(1f),
                breastProjection = SymmetricFloat.Create(1f),
                breastHeight = SymmetricFloat.Create(0f),
                breastSpacing = SymmetricFloat.Create(0f),
                torsoWaistWidth = 1f,
                torsoWaistDepth = 1f,
                torsoLength = 1f,
                hipWidth = 1f,
                hipDepth = 1f,
                armLength = SymmetricFloat.Create(1f),
                armThickness = SymmetricFloat.Create(1f),
                armThicknessY = SymmetricFloat.Create(1f),
                armThicknessZ = SymmetricFloat.Create(1f),
                legLength = SymmetricFloat.Create(1f),
                thighThickness = SymmetricFloat.Create(1f),
                calfThickness = SymmetricFloat.Create(1f),
                calfWidth = SymmetricFloat.Create(1f),
                calfDepth = SymmetricFloat.Create(1f),
            };
        }

        public void Clamp()
        {
            overallHeight = SanitizeScale(overallHeight, 0.5f, 1.8f);
            headSize = SanitizeScale(headSize, 0.5f, 1.8f);
            neckLength = SanitizeScale(neckLength, 0.5f, 1.8f);
            neckThickness = SanitizeScale(neckThickness, 0.5f, 1.8f);
            neckWidth = SanitizeScale(neckWidth, 0.5f, 1.8f);
            neckDepth = SanitizeScale(neckDepth, 0.5f, 1.8f);
            shoulderWidth.Clamp(-0.10f, 0.10f);
            breastSize.ClampScale(0.4f, 2.2f);
            breastWidthScale.ClampScale(0.4f, 2.2f);
            breastHeightScale.ClampScale(0.4f, 2.2f);
            breastProjection.ClampScale(0.4f, 2.2f);
            breastHeight.Clamp(-0.08f, 0.08f);
            breastSpacing.Clamp(-0.06f, 0.06f);
            torsoWaistWidth = SanitizeScale(torsoWaistWidth, 0.5f, 1.8f);
            torsoWaistDepth = SanitizeScale(torsoWaistDepth, 0.5f, 1.8f);
            torsoLength = SanitizeScale(torsoLength, 0.6f, 1.6f);
            hipWidth = SanitizeScale(hipWidth, 0.5f, 1.8f);
            hipDepth = SanitizeScale(hipDepth, 0.5f, 1.8f);
            armLength.ClampScale(0.5f, 1.6f);
            armThickness.ClampScale(0.5f, 1.8f);
            armThicknessY.ClampScale(0.5f, 1.8f);
            armThicknessZ.ClampScale(0.5f, 1.8f);
            legLength.ClampScale(0.5f, 1.6f);
            thighThickness.ClampScale(0.5f, 1.8f);
            calfThickness.ClampScale(0.5f, 1.8f);
            calfWidth.ClampScale(0.5f, 1.8f);
            calfDepth.ClampScale(0.5f, 1.8f);
        }

        public bool IsDefault(float eps = 1e-4f)
        {
            return Mathf.Abs(overallHeight - 1f) <= eps
                && Mathf.Abs(headSize - 1f) <= eps
                && Mathf.Abs(neckLength - 1f) <= eps
                && Mathf.Abs(neckThickness - 1f) <= eps
                && (neckWidth <= 0f || Mathf.Abs(neckWidth - 1f) <= eps)
                && (neckDepth <= 0f || Mathf.Abs(neckDepth - 1f) <= eps)
                && !shoulderWidth.IsModified(0f, eps)
                && !breastSize.IsModified(1f, eps)
                && !IsOptionalScaleModified(breastWidthScale, eps)
                && !IsOptionalScaleModified(breastHeightScale, eps)
                && !breastProjection.IsModified(1f, eps)
                && !breastHeight.IsModified(0f, eps)
                && !breastSpacing.IsModified(0f, eps)
                && Mathf.Abs(torsoWaistWidth - 1f) <= eps
                && Mathf.Abs(torsoWaistDepth - 1f) <= eps
                && Mathf.Abs(torsoLength - 1f) <= eps
                && Mathf.Abs(hipWidth - 1f) <= eps
                && Mathf.Abs(hipDepth - 1f) <= eps
                && !armLength.IsModified(1f, eps)
                && !armThickness.IsModified(1f, eps)
                && !IsOptionalScaleModified(armThicknessY, eps)
                && !IsOptionalScaleModified(armThicknessZ, eps)
                && !legLength.IsModified(1f, eps)
                && !thighThickness.IsModified(1f, eps)
                && !calfThickness.IsModified(1f, eps)
                && !IsOptionalScaleModified(calfWidth, eps)
                && !IsOptionalScaleModified(calfDepth, eps);
        }

        private static float SanitizeScale(float v, float min, float max)
        {
            if (float.IsNaN(v) || float.IsInfinity(v) || v <= 0f) return 1f;
            return Mathf.Clamp(v, min, max);
        }

        // Treats uninitialized legacy serialized SymmetricFloat (0,0,false) as neutral scale 1.0.
        internal static bool IsOptionalScaleModified(SymmetricFloat s, float eps = 1e-4f)
        {
            bool lMod = !float.IsNaN(s.EffectiveLeft) && !float.IsInfinity(s.EffectiveLeft) && s.EffectiveLeft > 0f
                && Mathf.Abs(s.EffectiveLeft - 1f) > eps;
            bool rMod = !float.IsNaN(s.EffectiveRight) && !float.IsInfinity(s.EffectiveRight) && s.EffectiveRight > 0f
                && Mathf.Abs(s.EffectiveRight - 1f) > eps;
            return lMod || rMod;
        }
    }

    /// <summary>
    /// Tab B (Fine Parts) detailed body shape parameters.
    /// Scale multipliers default to 1.0; metric bone offsets are in world meters and default to 0.0.
    /// </summary>
    [Serializable]
    public struct BodyFineParams
    {
        public const string HeadNonUniformWarningKey =
            "頭部非等比縮放可能會影響表情形態鍵、眼神追蹤或頭飾貼合效果。";

        // Head XYZ (non-uniform override)
        public Vector3 headScaleXYZ;

        // Collarbone / Shoulder / Neck / Posture
        public SymmetricFloat collarboneLength;   // length scale multiplier
        public SymmetricFloat shoulderHeight;     // metric Y delta (meters)
        public SymmetricFloat shoulderPosture;    // metric Z delta (meters)
        public float neckOffsetY;                 // metric Y delta (meters)
        public float neckOffsetZ;                 // metric Z delta (meters)
        public float torsoPostureZ;               // metric Z delta (meters)
        public float spineLength;                 // lower torso (spine) length multiplier
        public float chestLength;                 // upper torso (chest + upperChest) length multiplier

        // Independent Upper / Lower Arm
        public SymmetricFloat upperArmLength;     // length scale multiplier
        public SymmetricFloat upperArmThickness;  // radial scale multiplier
        public SymmetricFloat upperArmThicknessY; // vertical (up-down) cross-section multiplier
        public SymmetricFloat upperArmThicknessZ; // forward-back cross-section multiplier
        public SymmetricFloat lowerArmLength;     // length scale multiplier
        public SymmetricFloat lowerArmThickness;  // radial scale multiplier
        public SymmetricFloat lowerArmThicknessY; // vertical (up-down) cross-section multiplier
        public SymmetricFloat lowerArmThicknessZ; // forward-back cross-section multiplier

        // Hand & Fingers (axis-agnostic)
        public SymmetricFloat handSize;           // uniform scale multiplier
        public SymmetricFloat fingerLength;       // dynamic axis length multiplier
        public SymmetricFloat fingerThickness;    // dynamic axis radial multiplier
        public SymmetricFloat fingerThicknessY;   // vertical (up-down) cross-section multiplier
        public SymmetricFloat fingerThicknessZ;   // forward-back cross-section multiplier

        // Auxiliary Hip Meat L/R (applied when detected by BodyStudioBoneResolver)
        public SymmetricFloat hipMeatSize;        // uniform scale multiplier
        public SymmetricFloat hipMeatWidth;       // X scale multiplier
        public SymmetricFloat hipMeatDepth;       // Z scale multiplier
        public SymmetricFloat hipMeatHeight;      // metric Y delta (meters)

        // Detailed Legs & Feet
        public SymmetricFloat upperLegLength;     // thigh length multiplier
        public SymmetricFloat lowerLegLength;     // calf/shin length multiplier
        public SymmetricFloat thighGap;           // metric X delta per side (meters)
        public SymmetricFloat thighWidth;         // X (left-right) cross-section multiplier
        public SymmetricFloat thighDepth;         // Z scale multiplier
        public SymmetricFloat calfLengthRatio;    // calf/upper-leg length ratio multiplier
        public SymmetricFloat ankleThickness;     // distal calf/ankle radial multiplier
        public SymmetricFloat ankleWidth;         // X (left-right) cross-section multiplier
        public SymmetricFloat ankleDepth;         // Z (front-back) cross-section multiplier
        public SymmetricFloat footSize;           // uniform scale multiplier
        public SymmetricFloat footWidth;          // X (left-right) width multiplier
        public SymmetricFloat footHeight;         // Y (up-down) thickness multiplier
        public SymmetricFloat footLength;         // forward Z length multiplier

        public bool HasNonUniformHeadScale
        {
            get
            {
                return Mathf.Abs(headScaleXYZ.x - headScaleXYZ.y) > 1e-4f
                    || Mathf.Abs(headScaleXYZ.y - headScaleXYZ.z) > 1e-4f;
            }
        }

        public static BodyFineParams Default()
        {
            return new BodyFineParams
            {
                headScaleXYZ = Vector3.one,
                collarboneLength = SymmetricFloat.Create(1f),
                shoulderHeight = SymmetricFloat.Create(0f),
                shoulderPosture = SymmetricFloat.Create(0f),
                neckOffsetY = 0f,
                neckOffsetZ = 0f,
                torsoPostureZ = 0f,
                spineLength = 1f,
                chestLength = 1f,
                upperArmLength = SymmetricFloat.Create(1f),
                upperArmThickness = SymmetricFloat.Create(1f),
                upperArmThicknessY = SymmetricFloat.Create(1f),
                upperArmThicknessZ = SymmetricFloat.Create(1f),
                lowerArmLength = SymmetricFloat.Create(1f),
                lowerArmThickness = SymmetricFloat.Create(1f),
                lowerArmThicknessY = SymmetricFloat.Create(1f),
                lowerArmThicknessZ = SymmetricFloat.Create(1f),
                handSize = SymmetricFloat.Create(1f),
                fingerLength = SymmetricFloat.Create(1f),
                fingerThickness = SymmetricFloat.Create(1f),
                fingerThicknessY = SymmetricFloat.Create(1f),
                fingerThicknessZ = SymmetricFloat.Create(1f),
                hipMeatSize = SymmetricFloat.Create(1f),
                hipMeatWidth = SymmetricFloat.Create(1f),
                hipMeatDepth = SymmetricFloat.Create(1f),
                hipMeatHeight = SymmetricFloat.Create(0f),
                upperLegLength = SymmetricFloat.Create(1f),
                lowerLegLength = SymmetricFloat.Create(1f),
                thighGap = SymmetricFloat.Create(0f),
                thighWidth = SymmetricFloat.Create(1f),
                thighDepth = SymmetricFloat.Create(1f),
                calfLengthRatio = SymmetricFloat.Create(1f),
                ankleThickness = SymmetricFloat.Create(1f),
                ankleWidth = SymmetricFloat.Create(1f),
                ankleDepth = SymmetricFloat.Create(1f),
                footSize = SymmetricFloat.Create(1f),
                footWidth = SymmetricFloat.Create(1f),
                footHeight = SymmetricFloat.Create(1f),
                footLength = SymmetricFloat.Create(1f),
            };
        }

        public void Clamp()
        {
            headScaleXYZ.x = SanitizeScale(headScaleXYZ.x, 0.5f, 1.8f);
            headScaleXYZ.y = SanitizeScale(headScaleXYZ.y, 0.5f, 1.8f);
            headScaleXYZ.z = SanitizeScale(headScaleXYZ.z, 0.5f, 1.8f);

            collarboneLength.ClampScale(0.5f, 1.8f);
            shoulderHeight.Clamp(-0.08f, 0.08f);
            shoulderPosture.Clamp(-0.08f, 0.08f);
            neckOffsetY = SanitizeOffset(neckOffsetY, -0.06f, 0.06f);
            neckOffsetZ = SanitizeOffset(neckOffsetZ, -0.06f, 0.06f);
            torsoPostureZ = SanitizeOffset(torsoPostureZ, -0.08f, 0.08f);
            spineLength = SanitizeScale(spineLength, 0.6f, 1.6f);
            chestLength = SanitizeScale(chestLength, 0.6f, 1.6f);

            upperArmLength.ClampScale(0.5f, 1.6f);
            upperArmThickness.ClampScale(0.5f, 1.8f);
            upperArmThicknessY.ClampScale(0.5f, 1.8f);
            upperArmThicknessZ.ClampScale(0.5f, 1.8f);
            lowerArmLength.ClampScale(0.5f, 1.6f);
            lowerArmThickness.ClampScale(0.5f, 1.8f);
            lowerArmThicknessY.ClampScale(0.5f, 1.8f);
            lowerArmThicknessZ.ClampScale(0.5f, 1.8f);

            handSize.ClampScale(0.5f, 1.8f);
            fingerLength.ClampScale(0.5f, 1.8f);
            fingerThickness.ClampScale(0.5f, 1.8f);
            fingerThicknessY.ClampScale(0.5f, 1.8f);
            fingerThicknessZ.ClampScale(0.5f, 1.8f);

            hipMeatSize.ClampScale(0.4f, 2.2f);
            hipMeatWidth.ClampScale(0.4f, 2.2f);
            hipMeatDepth.ClampScale(0.4f, 2.2f);
            hipMeatHeight.Clamp(-0.06f, 0.06f);

            upperLegLength.ClampScale(0.5f, 1.6f);
            lowerLegLength.ClampScale(0.5f, 1.6f);
            thighGap.Clamp(-0.06f, 0.08f);
            thighWidth.ClampScale(0.5f, 1.8f);
            thighDepth.ClampScale(0.5f, 1.8f);
            calfLengthRatio.ClampScale(0.6f, 1.5f);
            ankleThickness.ClampScale(0.5f, 1.8f);
            ankleWidth.ClampScale(0.5f, 1.8f);
            ankleDepth.ClampScale(0.5f, 1.8f);

            footSize.ClampScale(0.5f, 1.8f);
            footWidth.ClampScale(0.5f, 1.8f);
            footHeight.ClampScale(0.5f, 1.8f);
            footLength.ClampScale(0.5f, 1.8f);
        }

        public bool IsDefault(float eps = 1e-4f)
        {
            return (headScaleXYZ - Vector3.one).sqrMagnitude <= eps * eps
                && !collarboneLength.IsModified(1f, eps)
                && !shoulderHeight.IsModified(0f, eps)
                && !shoulderPosture.IsModified(0f, eps)
                && Mathf.Abs(neckOffsetY) <= eps
                && Mathf.Abs(neckOffsetZ) <= eps
                && Mathf.Abs(torsoPostureZ) <= eps
                && Mathf.Abs(spineLength - 1f) <= eps
                && Mathf.Abs(chestLength - 1f) <= eps
                && !upperArmLength.IsModified(1f, eps)
                && !upperArmThickness.IsModified(1f, eps)
                && !BodyMainParams.IsOptionalScaleModified(upperArmThicknessY, eps)
                && !BodyMainParams.IsOptionalScaleModified(upperArmThicknessZ, eps)
                && !lowerArmLength.IsModified(1f, eps)
                && !lowerArmThickness.IsModified(1f, eps)
                && !BodyMainParams.IsOptionalScaleModified(lowerArmThicknessY, eps)
                && !BodyMainParams.IsOptionalScaleModified(lowerArmThicknessZ, eps)
                && !handSize.IsModified(1f, eps)
                && !fingerLength.IsModified(1f, eps)
                && !fingerThickness.IsModified(1f, eps)
                && !BodyMainParams.IsOptionalScaleModified(fingerThicknessY, eps)
                && !BodyMainParams.IsOptionalScaleModified(fingerThicknessZ, eps)
                && !hipMeatSize.IsModified(1f, eps)
                && !hipMeatWidth.IsModified(1f, eps)
                && !hipMeatDepth.IsModified(1f, eps)
                && !hipMeatHeight.IsModified(0f, eps)
                && !upperLegLength.IsModified(1f, eps)
                && !lowerLegLength.IsModified(1f, eps)
                && !thighGap.IsModified(0f, eps)
                && !BodyMainParams.IsOptionalScaleModified(thighWidth, eps)
                && !thighDepth.IsModified(1f, eps)
                && !calfLengthRatio.IsModified(1f, eps)
                && !ankleThickness.IsModified(1f, eps)
                && !BodyMainParams.IsOptionalScaleModified(ankleWidth, eps)
                && !BodyMainParams.IsOptionalScaleModified(ankleDepth, eps)
                && !footSize.IsModified(1f, eps)
                && !BodyMainParams.IsOptionalScaleModified(footWidth, eps)
                && !BodyMainParams.IsOptionalScaleModified(footHeight, eps)
                && !footLength.IsModified(1f, eps);
        }

        private static float SanitizeScale(float v, float min, float max)
        {
            if (float.IsNaN(v) || float.IsInfinity(v) || v <= 0f) return 1f;
            return Mathf.Clamp(v, min, max);
        }

        private static float SanitizeOffset(float v, float min, float max)
        {
            if (float.IsNaN(v) || float.IsInfinity(v)) return 0f;
            return Mathf.Clamp(v, min, max);
        }
    }

    /// <summary>
    /// Manual rigid SubMesh or material lock entry for preserving rigid cloth accessories (buttons, buckles, zippers).
    /// </summary>
    [Serializable]
    public sealed class RigidSubMeshLock
    {
        public Renderer renderer;
        public int subMeshIndex = -1; // -1 applies to all submeshes matching material
        public Material material;
        public bool isRigid = true;
    }

    /// <summary>
    /// Layer 2 clothing anti-clipping solver configuration.
    /// </summary>
    [Serializable]
    public sealed class BodyClothSettings
    {
        public bool enabled = true;
        [Range(0f, 0.02f)] public float epsilonMin = 0.0015f;
        [Range(0.001f, 0.10f)] public float dCap = 0.025f;
        [Range(0.01f, 5.0f)] public float laplacianStiffness = 0.35f;
        [Range(0.5f, 100.0f)] public float contactWeight = 10.0f;
        [Range(0f, 89f)] public float creaseMinDeg = 20f;
        [Range(1f, 90f)] public float creaseMaxDeg = 40f;
        [Range(1.05f, 2.5f)] public float maxEdgeStrain = 1.35f;
        public bool multiLayerOrdering = true;
        public bool autoDetectRigidIslands = true;
        public bool respectActiveBlendShapes = true;
        public List<Renderer> excludedRenderers = new List<Renderer>();
        public List<Renderer> bodyReferenceRenderers = new List<Renderer>();
        public List<RigidSubMeshLock> rigidSubMeshLocks = new List<RigidSubMeshLock>();

        public static BodyClothSettings Default()
        {
            return new BodyClothSettings();
        }

        public bool IsRendererExcluded(Renderer r)
        {
            return r != null && excludedRenderers != null && excludedRenderers.Contains(r);
        }

        public bool IsSubMeshLockedRigid(Renderer r, int subMeshIndex, Material mat)
        {
            if (rigidSubMeshLocks == null) return false;
            for (int i = 0; i < rigidSubMeshLocks.Count; i++)
            {
                RigidSubMeshLock entry = rigidSubMeshLocks[i];
                if (entry == null || !entry.isRigid) continue;
                // A SubMesh number means nothing once its renderer is deleted.
                if (entry.renderer == null && entry.material == null) continue;
                bool rendererMatch = entry.renderer == null || entry.renderer == r;
                if (!rendererMatch) continue;
                bool subMeshMatch = entry.subMeshIndex < 0 || entry.subMeshIndex == subMeshIndex;
                bool matMatch = entry.material == null || entry.material == mat;
                if (entry.subMeshIndex >= 0 && subMeshMatch && (entry.material == null || matMatch)) return true;
                if (entry.subMeshIndex < 0 && entry.material != null && matMatch) return true;
                if (entry.subMeshIndex < 0 && entry.material == null) return true;
            }
            return false;
        }

        public void Clamp()
        {
            epsilonMin = SanitizeRange(epsilonMin, 0.0015f, 0f, 0.02f);
            dCap = SanitizeRange(dCap, 0.025f, Mathf.Max(0.001f, epsilonMin), 0.10f);
            laplacianStiffness = SanitizeRange(laplacianStiffness, 0.35f, 0.01f, 5.0f);
            contactWeight = SanitizeRange(contactWeight, 10.0f, 0.5f, 100.0f);
            creaseMinDeg = SanitizeRange(creaseMinDeg, 20f, 0f, 89f);
            creaseMaxDeg = SanitizeRange(creaseMaxDeg, 40f, Mathf.Max(1f, creaseMinDeg + 1f), 90f);
            maxEdgeStrain = SanitizeRange(maxEdgeStrain, 1.35f, 1.05f, 2.5f);
            if (excludedRenderers == null) excludedRenderers = new List<Renderer>();
            if (bodyReferenceRenderers == null) bodyReferenceRenderers = new List<Renderer>();
            if (rigidSubMeshLocks == null) rigidSubMeshLocks = new List<RigidSubMeshLock>();
        }

        private static float SanitizeRange(float v, float fallback, float min, float max)
        {
            float candidate = (float.IsNaN(v) || float.IsInfinity(v)) ? fallback : v;
            return Mathf.Clamp(candidate, min, max);
        }
    }

    /// <summary>
    /// Layer 1 avatar compatibility and safety guards (floor protection defaults ON).
    /// </summary>
    [Serializable]
    public sealed class BodyProtectionSettings
    {
        public bool floorProtection = true;
        public float floorOffsetY = 0f;
        public bool syncViewPosition = true;
        public Vector3 viewPositionOffset = Vector3.zero;
        public bool syncPhysBones = true;
        public bool compensateBoneProxies = true;
        public bool handleDirectBoneParentedAccessories = true;
        public bool syncConstraintsAndContacts = false;
        public bool syncSpsContactRadius = false;
        public bool enableObliqueBoneScale = false;

        public void Clamp()
        {
            floorOffsetY = (float.IsNaN(floorOffsetY) || float.IsInfinity(floorOffsetY)) ? 0f : Mathf.Clamp(floorOffsetY, -0.30f, 0.30f);
            viewPositionOffset.x = (float.IsNaN(viewPositionOffset.x) || float.IsInfinity(viewPositionOffset.x)) ? 0f : Mathf.Clamp(viewPositionOffset.x, -0.30f, 0.30f);
            viewPositionOffset.y = (float.IsNaN(viewPositionOffset.y) || float.IsInfinity(viewPositionOffset.y)) ? 0f : Mathf.Clamp(viewPositionOffset.y, -0.30f, 0.30f);
            viewPositionOffset.z = (float.IsNaN(viewPositionOffset.z) || float.IsInfinity(viewPositionOffset.z)) ? 0f : Mathf.Clamp(viewPositionOffset.z, -0.30f, 0.30f);
        }

        public static BodyProtectionSettings Default()
        {
            return new BodyProtectionSettings();
        }
    }

    /// <summary>
    /// Single preset entry used by Layer 3 in-game multi-preset switching.
    /// </summary>
    [Serializable]
    public sealed class BodyTogglePresetEntry
    {
        public string name = "Preset";
        public BodyMainParams main = BodyMainParams.Default();
        public BodyFineParams fine = BodyFineParams.Default();

        public BodyTogglePresetEntry Clone()
        {
            return new BodyTogglePresetEntry
            {
                name = name,
                main = main,
                fine = fine,
            };
        }
    }

    /// <summary>
    /// Opt-in Layer 3 in-game body toggle settings (defaults to enabled = false, 0 synced bits).
    /// </summary>
    [Serializable]
    public sealed class BodyToggleSettings
    {
        public const int MaxPresets = 8;

        public bool enabled = false;
        public BodyToggleMode mode = BodyToggleMode.Binary;
        public string parameterPrefix = MacaronBodyStudio.ParameterPrefix;
        public bool saved = true;
        public bool defaultToCustom = false;
        public int defaultPresetIndex = 0;
        public string menuDisplayName = "Body Studio";
        public List<BodyTogglePresetEntry> presets = new List<BodyTogglePresetEntry>();

        public static BodyToggleSettings Default()
        {
            return new BodyToggleSettings();
        }

        public void Clamp()
        {
            if (string.IsNullOrWhiteSpace(parameterPrefix)) parameterPrefix = MacaronBodyStudio.ParameterPrefix;
            if (string.IsNullOrWhiteSpace(menuDisplayName)) menuDisplayName = "Body Studio";
            if (presets == null) presets = new List<BodyTogglePresetEntry>();
            if (presets.Count > MaxPresets) presets.RemoveRange(MaxPresets, presets.Count - MaxPresets);
            for (int i = 0; i < presets.Count; i++)
            {
                if (presets[i] == null) presets[i] = new BodyTogglePresetEntry();
                presets[i].main.Clamp();
                presets[i].fine.Clamp();
            }
            defaultPresetIndex = presets.Count > 0 ? Mathf.Clamp(defaultPresetIndex, 0, presets.Count - 1) : 0;
        }
    }

    /// <summary>
    /// Resolved Humanoid + auxiliary bone map for an avatar.
    /// </summary>
    public sealed class BodyBoneMap
    {
        public GameObject AvatarRoot;
        public Animator Animator;
        public bool IsHumanoid;

        public Transform Hips;
        public Transform Spine;
        public Transform Chest;
        public Transform UpperChest;
        public Transform Neck;
        public Transform Head;

        public Transform LeftShoulder;
        public Transform LeftUpperArm;
        public Transform LeftLowerArm;
        public Transform LeftHand;

        public Transform RightShoulder;
        public Transform RightUpperArm;
        public Transform RightLowerArm;
        public Transform RightHand;

        public Transform LeftUpperLeg;
        public Transform LeftLowerLeg;
        public Transform LeftFoot;
        public Transform LeftToes;

        public Transform RightUpperLeg;
        public Transform RightLowerLeg;
        public Transform RightFoot;
        public Transform RightToes;

        public readonly List<Transform> LeftFingers = new List<Transform>();
        public readonly List<Transform> RightFingers = new List<Transform>();
        public readonly List<Transform> LeftBreastChain = new List<Transform>();
        public readonly List<Transform> RightBreastChain = new List<Transform>();
        public readonly List<Transform> LeftHipAuxBones = new List<Transform>();
        public readonly List<Transform> RightHipAuxBones = new List<Transform>();

        public bool HasBreastBones => LeftBreastChain.Count > 0 || RightBreastChain.Count > 0;
        public bool HasHipAuxBones => LeftHipAuxBones.Count > 0 || RightHipAuxBones.Count > 0;
    }

    /// <summary>
    /// Per-bone computed transform delta consumed by BodyStudioBonePass and preview filters.
    /// </summary>
    public struct BodyBoneTransformTarget
    {
        public Transform Bone;
        public Vector3 ScaleMultiplier;
        public Vector3 LocalPositionDelta;
        public bool IsIsolatedScale;
        public bool IsFingerBone;
        public int FingerLengthAxis;
        public bool HasPropagatedScale;
        public Vector3 PropagatedScaleMultiplier;
        public bool HasObliqueScaleRotation;
        public Quaternion ObliqueScaleRotation;

        /// <summary>Length part of the scale and its direction in the bone. 0 when the length does not change.</summary>
        public float LengthScale;
        public Vector3 LengthDirection;
        /// <summary>The limb bone whose stretch this bone shows: itself, or the limb of a twist / helper bone.</summary>
        public Transform StretchedLimb;
        /// <summary>Preview only: the avatar bone that Modular Avatar will put this bone under, and how the build moves it there,
        /// in the space of that bone.</summary>
        public Transform AttachedTo;
        public Matrix4x4 AttachedOffset;
    }

    /// <summary>
    /// Read-only real-time body measurement estimates displayed in the UI bottom card.
    /// </summary>
    public struct BodyEstimatedMetrics
    {
        public float OriginalHeightMeters;
        public float DeformedHeightMeters;
        public float OriginalHeadRatio;
        public float DeformedHeadRatio;
        public float OriginalLegRatio;
        public float DeformedLegRatio;
        public float ShoulderWidthDeltaMeters;
        public bool IsValid;
    }

    /// <summary>
    /// Measured anthropometric baseline dimensions of an untouched avatar (height, head/limb lengths,
    /// shoulder span, and trimmed mesh widths at waist, hip, and thigh bands).
    /// </summary>
    public struct BodyBaselineProfile
    {
        public bool IsValid;
        public float HeightMeters;
        public float HeadHeightMeters;
        public float HeadRatio;
        public float LegLengthMeters;
        public float LegRatio;
        public float TorsoLengthMeters;
        public float TorsoRatio;
        public float ArmLengthMeters;
        public float ShoulderSpanMeters;
        public float ShoulderToHeightRatio;
        public float WaistWidthMeters;
        public float WaistToHeightRatio;
        public float HipWidthMeters;
        public float HipToHeightRatio;
        public float ThighWidthMeters;
        public float ThighToHeightRatio;
        public bool HasMeasuredBodyWidths;
    }

    /// <summary>
    /// Target anthropometric specification carried by adaptive Head-Ratio and Anime Archetype presets.
    /// </summary>
    [Serializable]
    public struct BodyTargetProfile
    {
        public bool useAdaptiveTargets;
        public float targetHeightMeters;
        public float targetHeadRatio;
        public float targetLegRatio;
        public float targetShoulderToHeight;
        public float targetWaistToHeight;
        public float targetHipToHeight;
        public float targetThighToHeight;
    }

    /// <summary>
    /// Doctor check diagnostic item displayed in the UI warning banner.
    /// </summary>
    public struct BodyDoctorWarning
    {
        public BodyDoctorSeverity Level;
        public string Code;
        public string MessageKey;
        public UnityEngine.Object Context;
    }

    /// <summary>
    /// Output from Pass 1 skeleton deformation consumed by Pass 2 cloth solver and toggle baker.
    /// </summary>
    public sealed class BodyBonePassResult
    {
        public BodyBoneMap BoneMap;
        public readonly Dictionary<Transform, Matrix4x4> PreWorldMatrices = new Dictionary<Transform, Matrix4x4>();
        public readonly Dictionary<Transform, Matrix4x4> PostWorldMatrices = new Dictionary<Transform, Matrix4x4>();
        public readonly Dictionary<Transform, Vector3> AppliedScaleMultipliers = new Dictionary<Transform, Vector3>();
        public readonly Dictionary<Transform, Vector3> IsolatedBoneScales = new Dictionary<Transform, Vector3>();
        public readonly Dictionary<Transform, Quaternion> ObliqueScaleRotations = new Dictionary<Transform, Quaternion>();
        public readonly Dictionary<Transform, Matrix4x4> PropWorldNoFloor = new Dictionary<Transform, Matrix4x4>();
        public readonly Dictionary<Transform, Transform> MergedTargetByDup = new Dictionary<Transform, Transform>();
        public object SyncedConstraintState;
        public bool PostFloorConstraintsSynced;
        public float FloorDeltaY;
        public float DeformedFootY;
        public bool FloorAdjusted;
    }

    /// <summary>
    /// Classification info for a single candidate clothing renderer.
    /// </summary>
    public sealed class BodyClothingTarget
    {
        public Renderer Renderer;
        public int VertexCount;
        public float MeanOriginalClearance;
        public bool IsExcludedByUser;
        public bool IsDirectBoneParented;
        public string Reason;
    }

    /// <summary>
    /// Avatar renderer classification output from BodyStudioClothingDetector.
    /// </summary>
    public sealed class BodyClothingClassification
    {
        public readonly List<Renderer> BodyRenderers = new List<Renderer>();
        public readonly List<BodyClothingTarget> ClothingTargets = new List<BodyClothingTarget>();
        public readonly List<Renderer> ExcludedRenderers = new List<Renderer>();
    }

    /// <summary>
    /// Baked cloth anti-clipping BlendShape output for Layer 3 in-game toggle integration.
    /// </summary>
    public sealed class ClothFitBlendShapeResult
    {
        public SkinnedMeshRenderer TargetRenderer;
        public string BlendShapeName;
        public int PresetIndex;
        public int ModifiedVertexCount;
        public bool UsedFallback;
    }

    /// <summary>
    /// Editable draft snapshot of Body Studio parameters and settings used by the window
    /// before explicitly committing to the scene MacaronBodyStudio component via Apply.
    /// </summary>
    [Serializable]
    public sealed class BodyStudioDraft
    {
        public BodyMainParams main = BodyMainParams.Default();
        public BodyFineParams fine = BodyFineParams.Default();
        public BodyClothSettings cloth = BodyClothSettings.Default();
        public BodyProtectionSettings protection = BodyProtectionSettings.Default();
        public BodyToggleSettings toggle = BodyToggleSettings.Default();
        public string activePresetName = "";

        public static BodyStudioDraft Default()
        {
            var d = new BodyStudioDraft();
            d.Clamp();
            return d;
        }

        public static BodyStudioDraft FromComponent(MacaronBodyStudio studio)
        {
            if (studio == null) return Default();
            var d = new BodyStudioDraft
            {
                main = studio.main,
                fine = studio.fine,
                cloth = CloneCloth(studio.cloth),
                protection = CloneProtection(studio.protection),
                toggle = CloneToggle(studio.toggle),
                activePresetName = studio.activePresetName ?? "",
            };
            d.Clamp();
            return d;
        }

        public BodyStudioDraft Clone()
        {
            var c = new BodyStudioDraft
            {
                main = main,
                fine = fine,
                cloth = CloneCloth(cloth),
                protection = CloneProtection(protection),
                toggle = CloneToggle(toggle),
                activePresetName = activePresetName ?? "",
            };
            c.Clamp();
            return c;
        }

        public void CopyTo(MacaronBodyStudio studio)
        {
            if (studio == null) return;
            Clamp();
            studio.main = main;
            studio.fine = fine;
            studio.cloth = CloneCloth(cloth);
            studio.protection = CloneProtection(protection);
            studio.toggle = CloneToggle(toggle);
            studio.activePresetName = activePresetName ?? "";
        }

        public void Clamp()
        {
            main.Clamp();
            fine.Clamp();
            if (cloth == null) cloth = BodyClothSettings.Default();
            cloth.Clamp();
            if (protection == null) protection = BodyProtectionSettings.Default();
            protection.Clamp();
            if (toggle == null) toggle = BodyToggleSettings.Default();
            toggle.Clamp();
            if (activePresetName == null) activePresetName = "";
        }

        public void ResetAll()
        {
            main = BodyMainParams.Default();
            fine = BodyFineParams.Default();
            activePresetName = "";
        }

        public void ResetRegion(BodyStudioRegionId region)
        {
            ResetRegionParams(region, ref main, ref fine);
        }

        public bool IsDefault(float eps = 1e-4f)
        {
            return main.IsDefault(eps) && fine.IsDefault(eps);
        }

        public bool IsRegionModified(BodyStudioRegionId region, BodyStudioTab tab, float eps = 1e-4f)
        {
            return IsRegionModifiedParams(region, tab, in main, in fine, eps);
        }

        public string ComputePreviewHash()
        {
            return ComputePreviewHashValues(in main, in fine, cloth, protection);
        }

        // Viewpoint nudges affect placement and saved settings, not the skinned mesh.
        public string ComputeGeometryHash()
        {
            return ComputePreviewHashValues(in main, in fine, cloth, protection, includeViewOffset: false);
        }

        public bool ContentEquals(BodyStudioDraft other)
        {
            if (other == null) return false;
            Clamp();
            other.Clamp();
            return string.Equals(
                JsonUtility.ToJson(this, false),
                JsonUtility.ToJson(other, false),
                StringComparison.Ordinal);
        }

        internal static void ResetRegionParams(BodyStudioRegionId region, ref BodyMainParams main, ref BodyFineParams fine)
        {
            BodyMainParams dm = BodyMainParams.Default();
            BodyFineParams df = BodyFineParams.Default();

            switch (region)
            {
                case BodyStudioRegionId.OverallHeight:
                    main.overallHeight = dm.overallHeight;
                    break;
                case BodyStudioRegionId.Head:
                    main.headSize = dm.headSize;
                    fine.headScaleXYZ = df.headScaleXYZ;
                    break;
                case BodyStudioRegionId.Neck:
                    main.neckLength = dm.neckLength;
                    main.neckThickness = dm.neckThickness;
                    main.neckWidth = dm.neckWidth;
                    main.neckDepth = dm.neckDepth;
                    fine.neckOffsetY = df.neckOffsetY;
                    fine.neckOffsetZ = df.neckOffsetZ;
                    break;
                case BodyStudioRegionId.Shoulders:
                    main.shoulderWidth = dm.shoulderWidth;
                    fine.collarboneLength = df.collarboneLength;
                    fine.shoulderHeight = df.shoulderHeight;
                    fine.shoulderPosture = df.shoulderPosture;
                    break;
                case BodyStudioRegionId.Chest:
                    main.breastSize = dm.breastSize;
                    main.breastWidthScale = dm.breastWidthScale;
                    main.breastHeightScale = dm.breastHeightScale;
                    main.breastProjection = dm.breastProjection;
                    main.breastHeight = dm.breastHeight;
                    main.breastSpacing = dm.breastSpacing;
                    break;
                case BodyStudioRegionId.TorsoWaist:
                    main.torsoWaistWidth = dm.torsoWaistWidth;
                    main.torsoWaistDepth = dm.torsoWaistDepth;
                    main.torsoLength = dm.torsoLength;
                    fine.torsoPostureZ = df.torsoPostureZ;
                    fine.spineLength = df.spineLength;
                    fine.chestLength = df.chestLength;
                    break;
                case BodyStudioRegionId.Hips:
                    main.hipWidth = dm.hipWidth;
                    main.hipDepth = dm.hipDepth;
                    fine.hipMeatSize = df.hipMeatSize;
                    fine.hipMeatWidth = df.hipMeatWidth;
                    fine.hipMeatDepth = df.hipMeatDepth;
                    fine.hipMeatHeight = df.hipMeatHeight;
                    break;
                case BodyStudioRegionId.UpperArm:
                    main.armLength = dm.armLength;
                    main.armThickness = dm.armThickness;
                    main.armThicknessY = dm.armThicknessY;
                    main.armThicknessZ = dm.armThicknessZ;
                    fine.upperArmLength = df.upperArmLength;
                    fine.upperArmThickness = df.upperArmThickness;
                    fine.upperArmThicknessY = df.upperArmThicknessY;
                    fine.upperArmThicknessZ = df.upperArmThicknessZ;
                    break;
                case BodyStudioRegionId.LowerArm:
                    main.armLength = dm.armLength;
                    main.armThickness = dm.armThickness;
                    main.armThicknessY = dm.armThicknessY;
                    main.armThicknessZ = dm.armThicknessZ;
                    fine.lowerArmLength = df.lowerArmLength;
                    fine.lowerArmThickness = df.lowerArmThickness;
                    fine.lowerArmThicknessY = df.lowerArmThicknessY;
                    fine.lowerArmThicknessZ = df.lowerArmThicknessZ;
                    break;
                case BodyStudioRegionId.Hand:
                    fine.handSize = df.handSize;
                    fine.fingerLength = df.fingerLength;
                    fine.fingerThickness = df.fingerThickness;
                    fine.fingerThicknessY = df.fingerThicknessY;
                    fine.fingerThicknessZ = df.fingerThicknessZ;
                    break;
                case BodyStudioRegionId.UpperLeg:
                    main.legLength = dm.legLength;
                    main.thighThickness = dm.thighThickness;
                    fine.upperLegLength = df.upperLegLength;
                    fine.thighGap = df.thighGap;
                    fine.thighWidth = df.thighWidth;
                    fine.thighDepth = df.thighDepth;
                    break;
                case BodyStudioRegionId.LowerLeg:
                    main.calfThickness = dm.calfThickness;
                    main.calfWidth = dm.calfWidth;
                    main.calfDepth = dm.calfDepth;
                    fine.lowerLegLength = df.lowerLegLength;
                    fine.calfLengthRatio = df.calfLengthRatio;
                    fine.ankleThickness = df.ankleThickness;
                    fine.ankleWidth = df.ankleWidth;
                    fine.ankleDepth = df.ankleDepth;
                    break;
                case BodyStudioRegionId.Foot:
                    fine.footSize = df.footSize;
                    fine.footWidth = df.footWidth;
                    fine.footHeight = df.footHeight;
                    fine.footLength = df.footLength;
                    break;
            }
        }

        internal static bool IsRegionModifiedParams(
            BodyStudioRegionId region,
            BodyStudioTab tab,
            in BodyMainParams main,
            in BodyFineParams fine,
            float eps = 1e-4f)
        {
            if (tab == BodyStudioTab.Presets)
            {
                return IsRegionModifiedParams(region, BodyStudioTab.Main, in main, in fine, eps)
                    || IsRegionModifiedParams(region, BodyStudioTab.Fine, in main, in fine, eps);
            }

            if (tab == BodyStudioTab.Main)
            {
                switch (region)
                {
                    case BodyStudioRegionId.OverallHeight: return Mathf.Abs(main.overallHeight - 1f) > eps;
                    case BodyStudioRegionId.Head: return Mathf.Abs(main.headSize - 1f) > eps;
                    case BodyStudioRegionId.Neck:
                        return Mathf.Abs(main.neckLength - 1f) > eps
                            || Mathf.Abs(main.neckThickness - 1f) > eps
                            || (main.neckWidth > 0f && Mathf.Abs(main.neckWidth - 1f) > eps)
                            || (main.neckDepth > 0f && Mathf.Abs(main.neckDepth - 1f) > eps);
                    case BodyStudioRegionId.Shoulders: return main.shoulderWidth.IsModified(0f, eps);
                    case BodyStudioRegionId.Chest:
                        return main.breastSize.IsModified(1f, eps)
                            || BodyMainParams.IsOptionalScaleModified(main.breastWidthScale, eps)
                            || BodyMainParams.IsOptionalScaleModified(main.breastHeightScale, eps)
                            || main.breastProjection.IsModified(1f, eps)
                            || main.breastHeight.IsModified(0f, eps)
                            || main.breastSpacing.IsModified(0f, eps);
                    case BodyStudioRegionId.TorsoWaist:
                        return Mathf.Abs(main.torsoWaistWidth - 1f) > eps
                            || Mathf.Abs(main.torsoWaistDepth - 1f) > eps
                            || Mathf.Abs(main.torsoLength - 1f) > eps;
                    case BodyStudioRegionId.Hips:
                        return Mathf.Abs(main.hipWidth - 1f) > eps || Mathf.Abs(main.hipDepth - 1f) > eps;
                    case BodyStudioRegionId.UpperArm:
                    case BodyStudioRegionId.LowerArm:
                        return main.armLength.IsModified(1f, eps)
                            || main.armThickness.IsModified(1f, eps)
                            || BodyMainParams.IsOptionalScaleModified(main.armThicknessY, eps)
                            || BodyMainParams.IsOptionalScaleModified(main.armThicknessZ, eps);
                    case BodyStudioRegionId.UpperLeg:
                        return main.legLength.IsModified(1f, eps)
                            || main.thighThickness.IsModified(1f, eps)
                            || BodyMainParams.IsOptionalScaleModified(fine.thighWidth, eps)
                            || fine.thighDepth.IsModified(1f, eps);
                    case BodyStudioRegionId.LowerLeg:
                        return main.calfThickness.IsModified(1f, eps)
                            || BodyMainParams.IsOptionalScaleModified(main.calfWidth, eps)
                            || BodyMainParams.IsOptionalScaleModified(main.calfDepth, eps);
                    default:
                        return false;
                }
            }

            switch (region)
            {
                case BodyStudioRegionId.Head: return (fine.headScaleXYZ - Vector3.one).sqrMagnitude > eps * eps;
                case BodyStudioRegionId.Neck: return Mathf.Abs(fine.neckOffsetY) > eps || Mathf.Abs(fine.neckOffsetZ) > eps;
                case BodyStudioRegionId.Shoulders:
                    return fine.collarboneLength.IsModified(1f, eps)
                        || fine.shoulderHeight.IsModified(0f, eps)
                        || fine.shoulderPosture.IsModified(0f, eps);
                case BodyStudioRegionId.TorsoWaist:
                    return Mathf.Abs(fine.torsoPostureZ) > eps
                        || Mathf.Abs(fine.spineLength - 1f) > eps
                        || Mathf.Abs(fine.chestLength - 1f) > eps;
                case BodyStudioRegionId.Hips:
                    return fine.hipMeatSize.IsModified(1f, eps)
                        || fine.hipMeatWidth.IsModified(1f, eps)
                        || fine.hipMeatDepth.IsModified(1f, eps)
                        || fine.hipMeatHeight.IsModified(0f, eps);
                case BodyStudioRegionId.UpperArm:
                    return fine.upperArmLength.IsModified(1f, eps)
                        || fine.upperArmThickness.IsModified(1f, eps)
                        || BodyMainParams.IsOptionalScaleModified(fine.upperArmThicknessY, eps)
                        || BodyMainParams.IsOptionalScaleModified(fine.upperArmThicknessZ, eps);
                case BodyStudioRegionId.LowerArm:
                    return fine.lowerArmLength.IsModified(1f, eps)
                        || fine.lowerArmThickness.IsModified(1f, eps)
                        || BodyMainParams.IsOptionalScaleModified(fine.lowerArmThicknessY, eps)
                        || BodyMainParams.IsOptionalScaleModified(fine.lowerArmThicknessZ, eps);
                case BodyStudioRegionId.Hand:
                    return fine.handSize.IsModified(1f, eps)
                        || fine.fingerLength.IsModified(1f, eps)
                        || fine.fingerThickness.IsModified(1f, eps)
                        || BodyMainParams.IsOptionalScaleModified(fine.fingerThicknessY, eps)
                        || BodyMainParams.IsOptionalScaleModified(fine.fingerThicknessZ, eps);
                case BodyStudioRegionId.UpperLeg:
                    return fine.upperLegLength.IsModified(1f, eps)
                        || fine.thighGap.IsModified(0f, eps)
                        || BodyMainParams.IsOptionalScaleModified(fine.thighWidth, eps)
                        || fine.thighDepth.IsModified(1f, eps);
                case BodyStudioRegionId.LowerLeg:
                    return fine.lowerLegLength.IsModified(1f, eps)
                        || fine.calfLengthRatio.IsModified(1f, eps)
                        || fine.ankleThickness.IsModified(1f, eps)
                        || BodyMainParams.IsOptionalScaleModified(fine.ankleWidth, eps)
                        || BodyMainParams.IsOptionalScaleModified(fine.ankleDepth, eps);
                case BodyStudioRegionId.Foot:
                    return fine.footSize.IsModified(1f, eps)
                        || BodyMainParams.IsOptionalScaleModified(fine.footWidth, eps)
                        || BodyMainParams.IsOptionalScaleModified(fine.footHeight, eps)
                        || fine.footLength.IsModified(1f, eps);
                default:
                    return false;
            }
        }

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Explicit)]
        private struct FloatBits
        {
            [System.Runtime.InteropServices.FieldOffset(0)] public float Number;
            [System.Runtime.InteropServices.FieldOffset(0)] public int Bits;
        }

        // FNV-1a over fixed-width values. List counts preserve boundaries between renderer sets.
        private struct PreviewHash
        {
            public ulong Value;
            public void Add(float number) => Add(number == 0f ? 0 : new FloatBits { Number = number }.Bits);
            public void Add(int value)
            {
                unchecked
                {
                    for (int i = 0; i < 32; i += 8)
                    {
                        Value ^= (byte)(value >> i);
                        Value *= 1099511628211UL;
                    }
                }
            }
        }

        internal static string ComputePreviewHashValues(
            in BodyMainParams main,
            in BodyFineParams fine,
            BodyClothSettings cloth,
            BodyProtectionSettings protection,
            bool includeViewOffset = true)
        {
            var hash = new PreviewHash { Value = 14695981039346656037UL };
            hash.Add(main.overallHeight);
            hash.Add(main.headSize);
            hash.Add(main.neckLength);
            hash.Add(main.neckThickness);
            hash.Add(main.neckWidth);
            hash.Add(main.neckDepth);
            AppendSym(ref hash, main.shoulderWidth);
            AppendSym(ref hash, main.breastSize);
            AppendSym(ref hash, main.breastWidthScale);
            AppendSym(ref hash, main.breastHeightScale);
            AppendSym(ref hash, main.breastProjection);
            AppendSym(ref hash, main.breastHeight);
            AppendSym(ref hash, main.breastSpacing);
            hash.Add(main.torsoWaistWidth);
            hash.Add(main.torsoWaistDepth);
            hash.Add(main.torsoLength);
            hash.Add(main.hipWidth);
            hash.Add(main.hipDepth);
            AppendSym(ref hash, main.armLength);
            AppendSym(ref hash, main.armThickness);
            AppendSym(ref hash, main.armThicknessY);
            AppendSym(ref hash, main.armThicknessZ);
            AppendSym(ref hash, main.legLength);
            AppendSym(ref hash, main.thighThickness);
            AppendSym(ref hash, main.calfThickness);
            AppendSym(ref hash, main.calfWidth);
            AppendSym(ref hash, main.calfDepth);

            hash.Add(fine.headScaleXYZ.x);
            hash.Add(fine.headScaleXYZ.y);
            hash.Add(fine.headScaleXYZ.z);
            AppendSym(ref hash, fine.collarboneLength);
            AppendSym(ref hash, fine.shoulderHeight);
            AppendSym(ref hash, fine.shoulderPosture);
            hash.Add(fine.neckOffsetY);
            hash.Add(fine.neckOffsetZ);
            hash.Add(fine.torsoPostureZ);
            hash.Add(fine.spineLength);
            hash.Add(fine.chestLength);
            AppendSym(ref hash, fine.upperArmLength);
            AppendSym(ref hash, fine.upperArmThickness);
            AppendSym(ref hash, fine.upperArmThicknessY);
            AppendSym(ref hash, fine.upperArmThicknessZ);
            AppendSym(ref hash, fine.lowerArmLength);
            AppendSym(ref hash, fine.lowerArmThickness);
            AppendSym(ref hash, fine.lowerArmThicknessY);
            AppendSym(ref hash, fine.lowerArmThicknessZ);
            AppendSym(ref hash, fine.handSize);
            AppendSym(ref hash, fine.fingerLength);
            AppendSym(ref hash, fine.fingerThickness);
            AppendSym(ref hash, fine.fingerThicknessY);
            AppendSym(ref hash, fine.fingerThicknessZ);
            AppendSym(ref hash, fine.hipMeatSize);
            AppendSym(ref hash, fine.hipMeatWidth);
            AppendSym(ref hash, fine.hipMeatDepth);
            AppendSym(ref hash, fine.hipMeatHeight);
            AppendSym(ref hash, fine.upperLegLength);
            AppendSym(ref hash, fine.lowerLegLength);
            AppendSym(ref hash, fine.thighGap);
            AppendSym(ref hash, fine.thighWidth);
            AppendSym(ref hash, fine.thighDepth);
            AppendSym(ref hash, fine.calfLengthRatio);
            AppendSym(ref hash, fine.ankleThickness);
            AppendSym(ref hash, fine.ankleWidth);
            AppendSym(ref hash, fine.ankleDepth);
            AppendSym(ref hash, fine.footSize);
            AppendSym(ref hash, fine.footWidth);
            AppendSym(ref hash, fine.footHeight);
            AppendSym(ref hash, fine.footLength);

            hash.Add(protection != null ? 1 : 0);
            if (protection != null)
            {
                hash.Add(protection.floorProtection ? 1 : 0);
                hash.Add(protection.floorOffsetY);
                hash.Add(protection.syncViewPosition ? 1 : 0);
                if (includeViewOffset)
                {
                    hash.Add(protection.viewPositionOffset.x);
                    hash.Add(protection.viewPositionOffset.y);
                    hash.Add(protection.viewPositionOffset.z);
                }
                hash.Add(protection.syncPhysBones ? 1 : 0);
                hash.Add(protection.compensateBoneProxies ? 1 : 0);
                hash.Add(protection.handleDirectBoneParentedAccessories ? 1 : 0);
                hash.Add(protection.syncConstraintsAndContacts ? 1 : 0);
                hash.Add(protection.syncSpsContactRadius ? 1 : 0);
                hash.Add(protection.enableObliqueBoneScale ? 1 : 0);
            }

            hash.Add(cloth != null ? 1 : 0);
            if (cloth != null)
            {
                hash.Add(cloth.enabled ? 1 : 0);
                hash.Add(cloth.epsilonMin);
                hash.Add(cloth.dCap);
                hash.Add(cloth.laplacianStiffness);
                hash.Add(cloth.contactWeight);
                hash.Add(cloth.creaseMinDeg);
                hash.Add(cloth.creaseMaxDeg);
                hash.Add(cloth.maxEdgeStrain);
                hash.Add(cloth.multiLayerOrdering ? 1 : 0);
                hash.Add(cloth.autoDetectRigidIslands ? 1 : 0);
                hash.Add(cloth.respectActiveBlendShapes ? 1 : 0);
                hash.Add(cloth.excludedRenderers?.Count ?? 0);
                if (cloth.excludedRenderers != null)
                    foreach (var r in cloth.excludedRenderers) hash.Add(r ? r.GetInstanceID() : 0);
                hash.Add(cloth.bodyReferenceRenderers?.Count ?? 0);
                if (cloth.bodyReferenceRenderers != null)
                    foreach (var r in cloth.bodyReferenceRenderers) hash.Add(r ? r.GetInstanceID() : 0);
                hash.Add(cloth.rigidSubMeshLocks?.Count ?? 0);
                if (cloth.rigidSubMeshLocks != null)
                    foreach (var l in cloth.rigidSubMeshLocks)
                    {
                        hash.Add(l?.renderer ? l.renderer.GetInstanceID() : 0);
                        hash.Add(l?.subMeshIndex ?? -1);
                        hash.Add(l?.material ? l.material.GetInstanceID() : 0);
                        hash.Add(l != null && l.isRigid ? 1 : 0);
                    }
            }
            return hash.Value.ToString("x16");
        }

        private static void AppendSym(ref PreviewHash hash, SymmetricFloat s)
        {
            hash.Add(s.EffectiveLeft);
            hash.Add(s.EffectiveRight);
        }

        private static BodyClothSettings CloneCloth(BodyClothSettings src)
        {
            if (src == null) return BodyClothSettings.Default();
            var c = new BodyClothSettings
            {
                enabled = src.enabled,
                epsilonMin = src.epsilonMin,
                dCap = src.dCap,
                laplacianStiffness = src.laplacianStiffness,
                contactWeight = src.contactWeight,
                creaseMinDeg = src.creaseMinDeg,
                creaseMaxDeg = src.creaseMaxDeg,
                maxEdgeStrain = src.maxEdgeStrain,
                multiLayerOrdering = src.multiLayerOrdering,
                autoDetectRigidIslands = src.autoDetectRigidIslands,
                respectActiveBlendShapes = src.respectActiveBlendShapes,
                excludedRenderers = src.excludedRenderers != null ? new List<Renderer>(src.excludedRenderers) : new List<Renderer>(),
                bodyReferenceRenderers = src.bodyReferenceRenderers != null ? new List<Renderer>(src.bodyReferenceRenderers) : new List<Renderer>(),
                rigidSubMeshLocks = new List<RigidSubMeshLock>(src.rigidSubMeshLocks != null ? src.rigidSubMeshLocks.Count : 0),
            };
            if (src.rigidSubMeshLocks != null)
            {
                for (int i = 0; i < src.rigidSubMeshLocks.Count; i++)
                {
                    RigidSubMeshLock item = src.rigidSubMeshLocks[i];
                    if (item == null) continue;
                    c.rigidSubMeshLocks.Add(new RigidSubMeshLock
                    {
                        renderer = item.renderer,
                        subMeshIndex = item.subMeshIndex,
                        material = item.material,
                        isRigid = item.isRigid,
                    });
                }
            }
            c.Clamp();
            return c;
        }

        private static BodyProtectionSettings CloneProtection(BodyProtectionSettings src)
        {
            if (src == null) return BodyProtectionSettings.Default();
            var p = new BodyProtectionSettings
            {
                floorProtection = src.floorProtection,
                floorOffsetY = src.floorOffsetY,
                syncViewPosition = src.syncViewPosition,
                viewPositionOffset = src.viewPositionOffset,
                syncPhysBones = src.syncPhysBones,
                compensateBoneProxies = src.compensateBoneProxies,
                handleDirectBoneParentedAccessories = src.handleDirectBoneParentedAccessories,
                syncConstraintsAndContacts = src.syncConstraintsAndContacts,
                syncSpsContactRadius = src.syncSpsContactRadius,
                enableObliqueBoneScale = src.enableObliqueBoneScale,
            };
            p.Clamp();
            return p;
        }

        private static BodyToggleSettings CloneToggle(BodyToggleSettings src)
        {
            if (src == null) return BodyToggleSettings.Default();
            var t = new BodyToggleSettings
            {
                enabled = src.enabled,
                mode = src.mode,
                parameterPrefix = src.parameterPrefix,
                saved = src.saved,
                defaultToCustom = src.defaultToCustom,
                defaultPresetIndex = src.defaultPresetIndex,
                menuDisplayName = src.menuDisplayName,
                presets = new List<BodyTogglePresetEntry>(src.presets != null ? src.presets.Count : 0),
            };
            if (src.presets != null)
            {
                for (int i = 0; i < src.presets.Count; i++)
                {
                    if (src.presets[i] != null) t.presets.Add(src.presets[i].Clone());
                }
            }
            t.Clamp();
            return t;
        }
    }

#if UNITY_EDITOR
    /// <summary>
    /// Shared editor preview coordination state between BodyStudioWindow and NDMF BodyStudioPreviewFilter.
    /// Supports non-destructive unapplied draft overrides for immediate Scene View preview.
    /// </summary>
    public static class BodyStudioPreviewState
    {
        public static event Action StateChanged;

        private static bool s_livePreviewEnabled = true;
        private static bool s_clothPreviewEnabled = false;
        private static bool s_posePreviewActive = false;
        private static bool s_interactiveDrag = false;
        private static int s_activeComponentId;
        private static int s_revision;
        private static int s_topologyRevision;
        private static GameObject s_draftAvatarRoot;
        private static BodyStudioDraft s_draftOverride;

        public static bool LivePreviewEnabled => s_livePreviewEnabled;
        public static bool ClothPreviewEnabled => s_livePreviewEnabled && s_clothPreviewEnabled;
        public static bool IsPosePreviewActive => s_posePreviewActive;
        public static bool IsInteractiveDrag => s_interactiveDrag;
        public static int ActiveComponentId => s_activeComponentId;
        public static int Revision => s_revision;
        public static int TopologyRevision => s_topologyRevision;
        public static GameObject DraftAvatarRoot => s_draftAvatarRoot;
        public static BodyStudioDraft DraftOverride => s_draftOverride;

        public static void NotifyTopologyChanged()
        {
            s_topologyRevision++;
            Notify();
        }

        public static void SetPosePreviewActive(bool active)
        {
            if (s_posePreviewActive == active) return;
            s_posePreviewActive = active;
            Notify();
        }

        public static void SetInteractiveDrag(bool active, bool notify = true)
        {
            if (s_interactiveDrag == active) return;
            s_interactiveDrag = active;
            if (!active && notify) Notify();
        }

        public static void SetActiveStudio(MacaronBodyStudio studio)
        {
            int nextId = studio != null ? studio.GetInstanceID() : 0;
            if (s_activeComponentId == nextId) return;
            s_activeComponentId = nextId;
            Notify();
        }

        public static void SetDraftOverride(GameObject avatarRoot, BodyStudioDraft draft)
        {
            if (avatarRoot == null || draft == null)
            {
                ClearDraftOverride();
                return;
            }
            s_draftAvatarRoot = avatarRoot;
            s_draftOverride = draft;
            Notify();
        }

        public static void ClearDraftOverride()
        {
            if (s_draftAvatarRoot == null && s_draftOverride == null) return;
            s_draftAvatarRoot = null;
            s_draftOverride = null;
            Notify();
        }

        public static BodyStudioDraft GetDraftOverrideFor(GameObject avatarRoot)
        {
            if (avatarRoot == null || s_draftAvatarRoot == null || s_draftOverride == null) return null;
            return avatarRoot == s_draftAvatarRoot ? s_draftOverride : null;
        }

        public static void SetLivePreviewEnabled(bool enabled)
        {
            if (s_livePreviewEnabled == enabled) return;
            s_livePreviewEnabled = enabled;
            Notify();
        }

        public static void SetClothPreviewEnabled(bool enabled)
        {
            if (s_clothPreviewEnabled == enabled) return;
            s_clothPreviewEnabled = enabled;
            Notify();
        }

        public static void RequestRefresh()
        {
            Notify();
        }

        private static void Notify()
        {
            s_revision++;
            StateChanged?.Invoke();
        }
    }
#endif
}
