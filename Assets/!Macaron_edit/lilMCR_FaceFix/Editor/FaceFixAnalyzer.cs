using System;
using System.Collections.Generic;
using liltoon_MCR;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace lilMCR.FaceFix
{
    internal enum TargetConfidence
    {
        None = 0,
        Borderline = 1,
        High = 2,
        Forced = 3,
    }

    [Flags]
    internal enum TargetSide
    {
        None = 0,
        Left = 1,
        Right = 2,
        Both = Left | Right,
        Mouth = 4,
    }

    internal sealed class ShapeEntryInfo
    {
        public int index;
        public string name;
        public float sceneWeight;
        public bool isModifierCandidate;
        public bool autoEyeModifier;
        public bool autoMouthModifier;
        public bool effectiveModifier;
        public bool modifierForced;
        public bool modifierExcluded;
        public bool hasAnimZeroConflict;
        public bool hasAnimActive;
        public bool isOverdriven;

        public TargetConfidence eyeConfidence;
        public TargetConfidence mouthConfidence;
        public TargetSide side;
        public float cosL, rhoL, apertureRedL;
        public float cosR, rhoR, apertureRedR;
        public float mouthEnergyRatio;
        public float retractRatio;
        public bool isNativeFtShape;
        public FtStandardRole ftRole;
        public bool isStandardFtShape;
        public bool isFtProtectedFromAutoTarget;
        public VrcMmdRole vrcMmdRole;
        public bool isVrcStandardShape;
        public bool isMmdStandardShape;
        public bool isMmdWorldConflict;
        public bool isHideOrRetract;
        public bool isRigidWholeEye;
        public bool isRigidWholeMouth;
        public bool managedByTriturbo;
        public bool triturboNonFtOnly;
        public bool autoTarget;
        public bool effectiveTarget;
        public bool targetForced;
        public bool targetExcluded;
    }

    internal sealed class ShapeStaticInfo
    {
        public int index;
        public string name;
        public bool isAnchorOrViseme;
        public bool isNativeFtShape;
        public FtStandardRole ftRole;
        public bool isStandardFtShape;
        public bool isFtProtectedFromAutoTarget;
        public VrcMmdRole vrcMmdRole;
        public bool isVrcStandardShape;
        public bool isMmdStandardShape;
        public bool isMmdWorldConflict;
        public bool isHideOrRetract;
        public bool isRigidWholeEye;
        public bool isRigidWholeMouth;
        public bool managedByTriturbo;
        public bool hasAnimZeroConflict;
        public bool hasAnimActive;
        public float animHeldWeight = float.NaN;   // the one value every clip that uses the key holds it at; NaN: they differ or move it
        public float eyeUnitPeak;
        public float coreEyeUnitPeak;
        public float eyeSocketEnergyRatio;
        public float mouthUnitPeak;
        public float skinMouthUnitPeak;
        public float coreSkinMouthUnitPeak;
        public float mouthMaskEnergyRatio;
        public float lastFrameWeight = 100f;
        public TargetConfidence eyeConfidence;
        public TargetConfidence mouthConfidence;
        public TargetSide side;
        public float cosL, rhoL, apertureRedL;
        public float cosR, rhoR, apertureRedR;
        public float mouthEnergyRatio;
        public float retractRatio;
    }

    internal sealed class FaceFixMeshCache
    {
        public string cacheKey;
        public Mesh mesh;
        public Vector3[] restVerts;
        public int vertexCount;
        public int shapeCount;
        public int weldedCount;
        public int[] vertexToWeld;
        public List<int>[] weldToVertices;
        public List<int>[] weldNeighbors;
        public int[] triangles;
        public float[] restTriAreas;
        public int[] weldComponentId;
        public int faceSkinComponent = -1;
        public int[] faceSkinTriangles;
        public bool[] faceSkinTriFlip;
        public int[] faceOverlayVerts;
        public int[] faceOverlayTriangles;

        public Vector3 headUp = Vector3.up;
        public Vector3 headForward = Vector3.forward;
        public Vector3 headRight = Vector3.right;
        public float localUnitsPerMeter = 1f;

        public bool[] isEyeball;
        public int eyeballVertexCount;
        public bool hasEyeCenters;
        public Vector3 leftEyeCenter, rightEyeCenter;
        public Vector3 rawLeftEyeCenter, rawRightEyeCenter;
        public float leftEyeRadius, rightEyeRadius;

        public int blinkAnchorIndex = -1;
        public int secondaryBlinkAnchorIndex = -1;
        public string blinkAnchorName = "";
        public float[] eyelidMask;
        public float[] leftEyeMask;
        public float[] rightEyeMask;
        public float[] mouthMask;
        public float maxBlinkMag;
        public float maxVisemeMag;
        public float eyeThreshold;
        public float mouthThreshold;
        public bool hasVrcNativeFt;
        public bool smrInVrcNativeFt;
        public bool hasFermataFt;
        public bool hasFermataNdmfMeshPatch;
        public bool hasTriturboFt;
        public FtStandardMask detectedFtStandards;
        public int standardFtShapeCount;
        public bool hasJawOpenFt;
        public bool hasOtherFtPlugin;
        public bool hasFtFxParameters;
        public bool hasVrcStandardShapes;
        public bool hasMmdStandardShapes;
        public bool HasAnyFtSystem => hasVrcNativeFt || hasFermataFt || hasTriturboFt || hasOtherFtPlugin || hasFtFxParameters || standardFtShapeCount >= 8;
        public readonly HashSet<int> visemeIndices = new HashSet<int>();
        public readonly HashSet<int> nativeFtIndices = new HashSet<int>();
        public readonly HashSet<int> eyeLookNonClosureIndices = new HashSet<int>();
        public readonly HashSet<string> triturboManagedModifiers = new HashSet<string>(StringComparer.Ordinal);
        public readonly HashSet<AnimationClip> triturboResetClips = new HashSet<AnimationClip>();
        public ShapeStaticInfo[] staticShapes = Array.Empty<ShapeStaticInfo>();
    }

    internal sealed class FaceFixAnalysis
    {
        public FaceFixMeshCache cache;
        public Mesh mesh => cache.mesh;
        public Vector3[] restVerts => cache.restVerts;
        public int vertexCount => cache.vertexCount;
        public int weldedCount => cache.weldedCount;
        public int[] vertexToWeld => cache.vertexToWeld;
        public List<int>[] weldToVertices => cache.weldToVertices;
        public List<int>[] weldNeighbors => cache.weldNeighbors;
        public int[] triangles => cache.triangles;
        public float[] restTriAreas => cache.restTriAreas;
        public int[] weldComponentId => cache.weldComponentId;
        public int faceSkinComponent => cache.faceSkinComponent;
        public int[] faceSkinTriangles => cache.faceSkinTriangles;
        public bool[] faceSkinTriFlip => cache.faceSkinTriFlip;
        public int[] faceOverlayVerts => cache.faceOverlayVerts;
        public int[] faceOverlayTriangles => cache.faceOverlayTriangles;

        public Vector3 headUp => cache.headUp;
        public Vector3 headForward => cache.headForward;
        public Vector3 headRight => cache.headRight;
        public float localUnitsPerMeter => cache.localUnitsPerMeter;

        public bool[] isEyeball => cache.isEyeball;
        public int eyeballVertexCount => cache.eyeballVertexCount;
        public bool hasEyeCenters => cache.hasEyeCenters;
        public Vector3 leftEyeCenter => cache.leftEyeCenter;
        public Vector3 rightEyeCenter => cache.rightEyeCenter;
        public float leftEyeRadius => cache.leftEyeRadius;
        public float rightEyeRadius => cache.rightEyeRadius;

        public int blinkAnchorIndex => cache.blinkAnchorIndex;
        public string blinkAnchorName => cache.blinkAnchorName;
        public float blinkAnchorSceneWeight;
        public bool hasBlinkAnchorWarning;

        public float[] eyelidMask => cache.eyelidMask;
        public float[] leftEyeMask => cache.leftEyeMask;
        public float[] rightEyeMask => cache.rightEyeMask;
        public float[] mouthMask => cache.mouthMask;
        public float maxBlinkMag => cache.maxBlinkMag;
        public float maxVisemeMag => cache.maxVisemeMag;

        public readonly List<ShapeEntryInfo> shapes = new List<ShapeEntryInfo>();
        public readonly List<ShapeEntryInfo> modifiers = new List<ShapeEntryInfo>();
        public readonly List<ShapeEntryInfo> targets = new List<ShapeEntryInfo>();
        public int selectedModifierCount;
        public int selectedTargetCount;
        public int conflictModifierCount;
        public int animUsedModifierCount;      // of those: also used (non-zero) by expression animations
        public int overdrivenModifierCount;    // of those: weight outside 0-100
        public int mmdConflictModifierCount;
        public bool anyBakeConflict;
        public bool hasTriturboBakeConflict;
    }

    /// <summary>
    /// Preset-free geometric, topological, and animation-graph BlendShape analyzer
    /// with coordinate-axis/scale invariance and two-tier static mesh caching.
    /// </summary>
    internal static class FaceFixAnalyzer
    {
        const int MaxCacheEntries = 4;
        static readonly List<FaceFixMeshCache> s_cacheLru = new List<FaceFixMeshCache>(MaxCacheEntries);

        static FaceFixAnalyzer()
        {
            AssemblyReloadEvents.beforeAssemblyReload += InvalidateCache;
            // No hierarchyChanged flush: any scene edit would rebuild the mesh analysis (~0.3 s on a large face).
            // The Inspector rescans when it opens, after Undo, and with the Rescan button.
            MacaronUndoHelper.Subscribe(InvalidateCache);
        }

        public static void InvalidateCache()
        {
            s_cacheLru.Clear();
        }

        struct QuantizedPos : IEquatable<QuantizedPos>
        {
            public readonly int x, y, z;
            public QuantizedPos(Vector3 p, float scale)
            {
                x = Mathf.RoundToInt(p.x * scale);
                y = Mathf.RoundToInt(p.y * scale);
                z = Mathf.RoundToInt(p.z * scale);
            }
            public bool Equals(QuantizedPos o) => x == o.x && y == o.y && z == o.z;
            public override bool Equals(object obj) => obj is QuantizedPos o && Equals(o);
            public override int GetHashCode() { unchecked { return ((x * 73856093) ^ (y * 19349663) ^ (z * 83492791)); } }
        }

        public static FaceFixAnalysis Analyze(GameObject avatarRoot, MacaronFaceFix comp, SkinnedMeshRenderer smr, Mesh meshOverride = null, bool bypassCache = false,
            HashSet<string> rememberedKeys = null, HashSet<AnimationClip> rememberedResetClips = null, float[] weightOverrides = null)
        {
            if (smr == null) return new FaceFixAnalysis { cache = new FaceFixMeshCache() };
            Mesh mesh = meshOverride != null ? meshOverride : smr.sharedMesh;
            if (mesh == null) return new FaceFixAnalysis { cache = new FaceFixMeshCache() };

            string anchorOverride = comp != null ? (comp.blinkAnchorOverride ?? "") : "";
            string key = string.Concat(
                mesh.GetInstanceID(), "|",
                mesh.vertexCount, "|",
                mesh.blendShapeCount, "|",
                smr.GetInstanceID(), "|",
                avatarRoot ? avatarRoot.GetInstanceID() : 0, "|",
                anchorOverride);

            if (rememberedKeys != null || rememberedResetClips != null) bypassCache = true; // Build state must never enter the preview cache.
            FaceFixMeshCache cache = bypassCache ? null : TryGetCache(key);
            if (cache == null)
            {
                cache = BuildMeshCache(key, avatarRoot, smr, mesh, anchorOverride, rememberedKeys, rememberedResetClips);
                if (!bypassCache) PutCache(cache);
            }

            return EvaluateWeights(cache, comp, smr, weightOverrides);
        }

        static FaceFixMeshCache TryGetCache(string key)
        {
            for (int i = 0; i < s_cacheLru.Count; i++)
            {
                if (string.Equals(s_cacheLru[i].cacheKey, key, StringComparison.Ordinal))
                {
                    var hit = s_cacheLru[i];
                    if (hit.mesh == null) { s_cacheLru.RemoveAt(i); return null; }
                    if (i != s_cacheLru.Count - 1) { s_cacheLru.RemoveAt(i); s_cacheLru.Add(hit); }
                    return hit;
                }
            }
            return null;
        }

        static void PutCache(FaceFixMeshCache cache)
        {
            if (s_cacheLru.Count >= MaxCacheEntries) s_cacheLru.RemoveAt(0);
            s_cacheLru.Add(cache);
        }

        // Keep the key in sync with every component input read here (currently only blinkAnchorOverride).
        static FaceFixMeshCache BuildMeshCache(string key, GameObject avatarRoot, SkinnedMeshRenderer smr, Mesh mesh, string anchorOverride,
            HashSet<string> rememberedKeys, HashSet<AnimationClip> rememberedResetClips)
        {
            var c = new FaceFixMeshCache
            {
                cacheKey = key,
                mesh = mesh,
                vertexCount = mesh.vertexCount,
                shapeCount = mesh.blendShapeCount,
            };
            if (c.vertexCount == 0) return c;

            Matrix4x4 worldToMesh = ComputeMeshBasis(avatarRoot, smr, c, out bool hasWorldToMesh);
            c.restVerts = mesh.vertices;
            BuildTopology(mesh, c.restVerts, c);
            DetectEyeballs(avatarRoot, smr, c.restVerts, worldToMesh, hasWorldToMesh, c);
            BuildFaceSkinAndOverlayCache(mesh, c);

            int vCount = c.vertexCount;
            int shapeCount = c.shapeCount;
            if (shapeCount == 0) return c;

            var deltaV = new Vector3[vCount];

            int descriptorBlinkIdx;
            HashSet<int> descriptorVisemes = CollectDescriptorBindings(avatarRoot, smr, c, out descriptorBlinkIdx);
            FaceFixStandardFt.AnalyzeMeshFtSignature(mesh, out c.detectedFtStandards, out c.standardFtShapeCount, out c.hasJawOpenFt, out int ftLeftBlink, out int ftRightBlink, out FtStandardRole[] ftRoles);
            FaceFixStandardFt.AnalyzeMeshVrcMmdSignature(mesh, out c.hasVrcStandardShapes, out c.hasMmdStandardShapes, out int vrcMmdLeftBlink, out int vrcMmdRightBlink, out VrcMmdRole[] vrcMmdRoles);
            DetectThirdPartyFtSystems(avatarRoot, smr, c);
            if (rememberedKeys != null)
            {
                c.hasTriturboFt = true;
                c.triturboManagedModifiers.UnionWith(rememberedKeys);
            }
            if (rememberedResetClips != null)
            {
                c.triturboResetClips.UnionWith(rememberedResetClips);
            }

            int fallbackLeftBlink = ftLeftBlink >= 0 && ftRightBlink >= 0 ? ftLeftBlink : vrcMmdLeftBlink;
            int fallbackRightBlink = ftLeftBlink >= 0 && ftRightBlink >= 0 ? ftRightBlink : vrcMmdRightBlink;

            c.blinkAnchorIndex = ResolveBlinkAnchor(anchorOverride, mesh, c.restVerts, descriptorBlinkIdx,
                fallbackLeftBlink, fallbackRightBlink, descriptorVisemes, ftRoles, vrcMmdRoles, c, deltaV);
            if (c.blinkAnchorIndex < 0 && fallbackLeftBlink >= 0 && fallbackRightBlink >= 0)
            {
                c.blinkAnchorIndex = fallbackLeftBlink;
                c.secondaryBlinkAnchorIndex = fallbackRightBlink;
                c.blinkAnchorName = mesh.GetBlendShapeName(fallbackLeftBlink) + " + " + mesh.GetBlendShapeName(fallbackRightBlink);
            }
            else if (c.blinkAnchorIndex >= 0)
            {
                c.blinkAnchorName = mesh.GetBlendShapeName(c.blinkAnchorIndex);
            }

            Vector3[] blinkDelta = new Vector3[vCount];
            bool[] isUpperL = new bool[vCount], isLowerL = new bool[vCount];
            bool[] isUpperR = new bool[vCount], isLowerR = new bool[vCount];
            float restGapL = 0f, restGapR = 0f;

            c.eyelidMask = new float[vCount];
            c.leftEyeMask = new float[vCount];
            c.rightEyeMask = new float[vCount];
            c.mouthMask = new float[vCount];

            if (c.blinkAnchorIndex >= 0)
            {
                ReadLastFrameDelta(mesh, c.blinkAnchorIndex, blinkDelta);
                if (c.secondaryBlinkAnchorIndex >= 0)
                {
                    ReadLastFrameDelta(mesh, c.secondaryBlinkAnchorIndex, deltaV);
                    for (int i = 0; i < vCount; i++) blinkDelta[i] += deltaV[i];
                }
                float maxMag = 0f;
                for (int i = 0; i < vCount; i++)
                {
                    if (c.isEyeball[i]) continue;
                    float m = blinkDelta[i].magnitude;
                    if (m > maxMag) maxMag = m;
                }
                c.maxBlinkMag = maxMag;
                float thresh = Mathf.Max(1e-5f * c.localUnitsPerMeter, 0.05f * maxMag);

                float eyeCenterRight = c.hasEyeCenters ? Vector3.Dot(0.5f * (c.leftEyeCenter + c.rightEyeCenter), c.headRight) : 0f;
                float sumUpL = 0f, sumWL = 0f, sumUpR = 0f, sumWR = 0f;

                for (int i = 0; i < vCount; i++)
                {
                    if (c.isEyeball[i]) continue;
                    float m = blinkDelta[i].magnitude;
                    if (m <= thresh) continue;
                    float w = Mathf.Clamp01((m - thresh) / Mathf.Max(1e-5f * c.localUnitsPerMeter, 0.2f * maxMag));
                    c.eyelidMask[i] = w;

                    bool isLeft = c.hasEyeCenters
                        ? Vector3.SqrMagnitude(c.restVerts[i] - c.leftEyeCenter) <= Vector3.SqrMagnitude(c.restVerts[i] - c.rightEyeCenter)
                        : Vector3.Dot(c.restVerts[i], c.headRight) <= eyeCenterRight;

                    float projUp = Vector3.Dot(c.restVerts[i], c.headUp);
                    if (isLeft)
                    {
                        c.leftEyeMask[i] = w;
                        sumUpL += projUp * w;
                        sumWL += w;
                    }
                    else
                    {
                        c.rightEyeMask[i] = w;
                        sumUpR += projUp * w;
                        sumWR += w;
                    }
                }

                float midUpL = sumWL > 0f ? sumUpL / sumWL : 0f;
                float midUpR = sumWR > 0f ? sumUpR / sumWR : 0f;
                ComputeLidHalves(c.restVerts, blinkDelta, c.leftEyeMask, c.headUp, midUpL, isUpperL, isLowerL, out restGapL);
                ComputeLidHalves(c.restVerts, blinkDelta, c.rightEyeMask, c.headUp, midUpR, isUpperR, isLowerR, out restGapR);
            }

            foreach (int vi in descriptorVisemes) c.visemeIndices.Add(vi);
            var protectedVisemes = new HashSet<int>(descriptorVisemes);
            bool hadDescriptorVisemes = c.visemeIndices.Count > 0;
            for (int i = 0; i < shapeCount; i++)
            {
                VrcMmdRole vm = vrcMmdRoles != null && i < vrcMmdRoles.Length ? vrcMmdRoles[i] : VrcMmdRole.None;
                if (vm == VrcMmdRole.VrcViseme)
                {
                    c.visemeIndices.Add(i);
                    protectedVisemes.Add(i);
                }
                else if (c.hasMmdStandardShapes && vm == VrcMmdRole.MmdLipVowel)
                {
                    c.visemeIndices.Add(i);
                }
                else if (!hadDescriptorVisemes)
                {
                    string ln = mesh.GetBlendShapeName(i).ToLowerInvariant();
                    if (ln.StartsWith("vrc.v_", StringComparison.Ordinal))
                    {
                        c.visemeIndices.Add(i);
                        protectedVisemes.Add(i);
                    }
                    else if (ln == "あ" || ln == "い" || ln == "う" || ln == "え" || ln == "お")
                    {
                        c.visemeIndices.Add(i);
                    }
                }
                if (vm == VrcMmdRole.VrcEyeLookNonClosure) c.eyeLookNonClosureIndices.Add(i);
            }
            if (c.visemeIndices.Count > 0)
            {
                var mouthPeak = new float[vCount];
                float globalMouthMax = 0f;
                foreach (int vi in c.visemeIndices)
                {
                    string ln = mesh.GetBlendShapeName(vi).ToLowerInvariant();
                    if (ln == "vrc.v_sil" || ln == "sil") continue;
                    ReadLastFrameDelta(mesh, vi, deltaV);
                    for (int i = 0; i < vCount; i++)
                    {
                        if (c.isEyeball[i]) continue;
                        float m = deltaV[i].magnitude;
                        if (m > mouthPeak[i]) mouthPeak[i] = m;
                        if (m > globalMouthMax) globalMouthMax = m;
                    }
                }
                c.maxVisemeMag = globalMouthMax;
                float mThresh = Mathf.Max(1e-5f * c.localUnitsPerMeter, 0.05f * globalMouthMax);
                for (int i = 0; i < vCount; i++)
                {
                    if (mouthPeak[i] <= mThresh) continue;
                    if (c.eyelidMask[i] > 0.25f) continue;
                    c.mouthMask[i] = Mathf.Clamp01((mouthPeak[i] - mThresh) / Mathf.Max(1e-5f * c.localUnitsPerMeter, 0.2f * globalMouthMax));
                }
            }

            var animZero = new HashSet<string>(StringComparer.Ordinal);
            var animActive = new HashSet<string>(StringComparer.Ordinal);
            var animHeld = new Dictionary<string, float>(StringComparer.Ordinal);
            ScanAvatarAnimations(avatarRoot, smr, animZero, animActive, animHeld);

            float blinkE2L = DotMasked(blinkDelta, blinkDelta, c.leftEyeMask);
            float blinkE2R = DotMasked(blinkDelta, blinkDelta, c.rightEyeMask);
            c.eyeThreshold = Mathf.Max(1e-4f * c.localUnitsPerMeter, 0.02f * c.maxBlinkMag);
            c.mouthThreshold = Mathf.Max(1e-4f * c.localUnitsPerMeter, 0.02f * c.maxVisemeMag);

            c.staticShapes = new ShapeStaticInfo[shapeCount];
            bool hasFtSystem = c.HasAnyFtSystem;
            for (int i = 0; i < shapeCount; i++)
            {
                string name = mesh.GetBlendShapeName(i);
                int fc = mesh.GetBlendShapeFrameCount(i);
                float lastFrameW = fc > 0 ? mesh.GetBlendShapeFrameWeight(i, fc - 1) : 100f;
                ReadLastFrameDelta(mesh, i, deltaV);
                FtStandardRole role = ftRoles != null && i < ftRoles.Length ? ftRoles[i] : FtStandardRole.None;
                VrcMmdRole vmRole = vrcMmdRoles != null && i < vrcMmdRoles.Length ? vrcMmdRoles[i] : VrcMmdRole.None;
                bool isStandardFt = hasFtSystem && role != FtStandardRole.None;
                bool isVrcCore = vmRole == VrcMmdRole.VrcBlink || vmRole == VrcMmdRole.VrcEyeLookNonClosure || vmRole == VrcMmdRole.VrcViseme;
                bool isEyeLookNonClosure = c.eyeLookNonClosureIndices.Contains(i);
                bool isMmdNonClosureEffect = c.hasMmdStandardShapes && vmRole == VrcMmdRole.MmdExpressionOrEffect
                    && FaceFixStandardFt.IsMmdNonClosureEffectOrBrow(name);
                bool isFtMarker = role == FtStandardRole.MarkerOrBase
                    || string.Equals(name, "-----FT-----", StringComparison.Ordinal)
                    || string.Equals(name, "MouthTrackingBase*", StringComparison.Ordinal);
                bool isNativeFt = c.nativeFtIndices.Contains(i);
                bool isFtHardAnchor = isFtMarker || isNativeFt
                    || (hasFtSystem && (role == FtStandardRole.EyeClosureTarget || role == FtStandardRole.JawOpenFt));
                bool isAnchorOrViseme = (i == c.blinkAnchorIndex) || (i == c.secondaryBlinkAnchorIndex)
                    || protectedVisemes.Contains(i) || isFtHardAnchor
                    || isVrcCore || isEyeLookNonClosure;
                bool isFtProtectedTarget = (hasFtSystem && (
                    role == FtStandardRole.NonClosureUpperOrTongueFt
                    || role == FtStandardRole.CorrectiveOrComboFt
                    || role == FtStandardRole.MarkerOrBase
                    || role == FtStandardRole.MouthAdditiveFt
                    || (role == FtStandardRole.MouthClosureCorrectiveFt && c.hasJawOpenFt)))
                    || isEyeLookNonClosure || isMmdNonClosureEffect;

                ComputeEyeSocketStats(deltaV, c, out float coreEyeUnitPeak, out float eyeSocketEnergyRatio);
                ComputeMouthRegionStats(deltaV, c, out float skinMouthUnitPeak, out float coreSkinMouthUnitPeak, out float mouthMaskEnergyRatio, out bool isRigidWholeMouth);

                var st = new ShapeStaticInfo
                {
                    index = i,
                    name = name,
                    isAnchorOrViseme = isAnchorOrViseme,
                    isNativeFtShape = isNativeFt,
                    ftRole = role,
                    isStandardFtShape = isStandardFt,
                    isFtProtectedFromAutoTarget = isFtProtectedTarget,
                    vrcMmdRole = vmRole,
                    isVrcStandardShape = isVrcCore || isEyeLookNonClosure,
                    isMmdStandardShape = c.hasMmdStandardShapes && (vmRole == VrcMmdRole.MmdEyeClosure || vmRole == VrcMmdRole.MmdLipVowel || vmRole == VrcMmdRole.MmdExpressionOrEffect),
                    isMmdWorldConflict = c.hasMmdStandardShapes
                        && (vmRole == VrcMmdRole.MmdEyeClosure || vmRole == VrcMmdRole.MmdLipVowel || vmRole == VrcMmdRole.MmdExpressionOrEffect),
                    isHideOrRetract = !isAnchorOrViseme && ClassifyHideOrRetract(c.restVerts, deltaV, c),
                    isRigidWholeEye = !isAnchorOrViseme && ClassifyRigidWholeEye(c.restVerts, deltaV, c),
                    isRigidWholeMouth = !isAnchorOrViseme && isRigidWholeMouth,
                    managedByTriturbo = c.triturboManagedModifiers.Contains(name),
                    hasAnimZeroConflict = animZero.Contains(name),
                    hasAnimActive = animActive.Contains(name),
                    animHeldWeight = animHeld.TryGetValue(name, out float held) ? held : float.NaN,
                    eyeUnitPeak = MaxMaskedMag(deltaV, c.eyelidMask),
                    coreEyeUnitPeak = coreEyeUnitPeak,
                    eyeSocketEnergyRatio = eyeSocketEnergyRatio,
                    mouthUnitPeak = MaxMaskedMag(deltaV, c.mouthMask),
                    skinMouthUnitPeak = skinMouthUnitPeak,
                    coreSkinMouthUnitPeak = coreSkinMouthUnitPeak,
                    mouthMaskEnergyRatio = mouthMaskEnergyRatio,
                    mouthEnergyRatio = mouthMaskEnergyRatio,
                    lastFrameWeight = lastFrameW,
                };

                if (c.blinkAnchorIndex >= 0)
                {
                    ClassifyEyeTarget(c.restVerts, blinkDelta, deltaV, c, isUpperL, isLowerL, restGapL, isUpperR, isLowerR, restGapR, blinkE2L, blinkE2R, st);
                }
                if (c.maxVisemeMag > 0f)
                {
                    ClassifyMouthTarget(deltaV, c, st);
                }

                c.staticShapes[i] = st;
            }

            return c;
        }

        static float GetSceneWeight(SkinnedMeshRenderer smr, Mesh smrMesh, FaceFixMeshCache c, Dictionary<string, int> smrShapeMap, int cacheIdx, float[] weightOverrides)
        {
            if (weightOverrides != null)
                return cacheIdx >= 0 && cacheIdx < weightOverrides.Length ? weightOverrides[cacheIdx] : 0f;
            if (smr == null || smrMesh == null || cacheIdx < 0) return 0f;
            if (smrMesh == c.mesh)
                return cacheIdx < smrMesh.blendShapeCount ? smr.GetBlendShapeWeight(cacheIdx) : 0f;
            if (smrShapeMap == null || cacheIdx >= c.staticShapes.Length) return 0f;
            return smrShapeMap.TryGetValue(c.staticShapes[cacheIdx].name, out int smrIdx)
                ? smr.GetBlendShapeWeight(smrIdx)
                : 0f;
        }

        static FaceFixAnalysis EvaluateWeights(FaceFixMeshCache c, MacaronFaceFix comp, SkinnedMeshRenderer smr, float[] weightOverrides = null)
        {
            var a = new FaceFixAnalysis { cache = c };
            if (c.vertexCount == 0 || c.shapeCount == 0) return a;

            Mesh smrMesh = smr.sharedMesh;
            Dictionary<string, int> smrShapeMap = null;
            if (weightOverrides == null && smrMesh != null && smrMesh != c.mesh)
            {
                int sc = smrMesh.blendShapeCount;
                smrShapeMap = new Dictionary<string, int>(sc, StringComparer.Ordinal);
                for (int s = 0; s < sc; s++)
                {
                    string sn = smrMesh.GetBlendShapeName(s);
                    if (!smrShapeMap.ContainsKey(sn)) smrShapeMap[sn] = s;
                }
            }

            if (c.blinkAnchorIndex >= 0)
            {
                float w1 = GetSceneWeight(smr, smrMesh, c, smrShapeMap, c.blinkAnchorIndex, weightOverrides);
                float w2 = c.secondaryBlinkAnchorIndex >= 0 ? GetSceneWeight(smr, smrMesh, c, smrShapeMap, c.secondaryBlinkAnchorIndex, weightOverrides) : 0f;
                a.blinkAnchorSceneWeight = Mathf.Abs(w2) > Mathf.Abs(w1) ? w2 : w1;
                if (Mathf.Abs(a.blinkAnchorSceneWeight) > 0.5f) a.hasBlinkAnchorWarning = true;
            }

            var forcedModSet = ToSet(comp != null ? comp.forcedModifiers : null);
            var excludedModSet = ToSet(comp != null ? comp.excludedModifiers : null);
            var forcedTgtSet = ToSet(comp != null ? comp.forcedTargets : null);
            var excludedTgtSet = ToSet(comp != null ? comp.excludedTargets : null);

            bool fixEyes = comp == null || comp.fixEyes;
            bool fixMouth = comp != null && comp.fixMouth;
            bool includeLow = comp != null && comp.includeLowConfidenceTargets;
            bool excludeTriturbo = comp == null || comp.excludeTriturboManagedShapes;

            for (int i = 0; i < c.staticShapes.Length; i++)
            {
                ShapeStaticInfo st = c.staticShapes[i];
                float w = GetSceneWeight(smr, smrMesh, c, smrShapeMap, i, weightOverrides);
                bool hasWeight = Mathf.Abs(w) > 0.01f;

                var info = new ShapeEntryInfo
                {
                    index = st.index,
                    name = st.name,
                    sceneWeight = w,
                    isModifierCandidate = hasWeight && !st.isAnchorOrViseme,
                    isNativeFtShape = st.isNativeFtShape,
                    ftRole = st.ftRole,
                    isStandardFtShape = st.isStandardFtShape,
                    isFtProtectedFromAutoTarget = st.isFtProtectedFromAutoTarget,
                    vrcMmdRole = st.vrcMmdRole,
                    isVrcStandardShape = st.isVrcStandardShape,
                    isMmdStandardShape = st.isMmdStandardShape,
                    isMmdWorldConflict = st.isMmdWorldConflict,
                    isHideOrRetract = st.isHideOrRetract,
                    isRigidWholeEye = st.isRigidWholeEye,
                    isRigidWholeMouth = st.isRigidWholeMouth,
                    managedByTriturbo = st.managedByTriturbo,
                    hasAnimZeroConflict = st.hasAnimZeroConflict,
                    // Clips that hold the key at the edit's own weight show the very face the repair is made for.
                    hasAnimActive = st.hasAnimActive && !(Mathf.Abs(st.animHeldWeight - w) <= 0.01f),
                    isOverdriven = w < -0.01f || w > 100.01f,
                    modifierForced = forcedModSet.Contains(st.name),
                    modifierExcluded = excludedModSet.Contains(st.name),
                    targetForced = forcedTgtSet.Contains(st.name),
                    targetExcluded = excludedTgtSet.Contains(st.name),
                    eyeConfidence = st.eyeConfidence,
                    mouthConfidence = st.mouthConfidence,
                    side = st.side,
                    cosL = st.cosL,
                    rhoL = st.rhoL,
                    apertureRedL = st.apertureRedL,
                    cosR = st.cosR,
                    rhoR = st.rhoR,
                    apertureRedR = st.apertureRedR,
                    mouthEnergyRatio = st.mouthEnergyRatio,
                    retractRatio = st.retractRatio,
                };

                if (hasWeight)
                {
                    float refWeight = Mathf.Abs(st.lastFrameWeight) > 1e-4f ? Mathf.Abs(st.lastFrameWeight) : 100f;
                    float absScale = Mathf.Abs(w) / refWeight;
                    bool isGlobalNonEyeFringe = c.hasEyeCenters && st.eyeSocketEnergyRatio < 0.08f
                        && (st.coreEyeUnitPeak * absScale) < 0.0010f * c.localUnitsPerMeter;
                    info.autoEyeModifier = !st.isAnchorOrViseme && !st.isHideOrRetract && !st.isRigidWholeEye && !isGlobalNonEyeFringe
                        && fixEyes && (st.eyeUnitPeak * absScale) > c.eyeThreshold;
                    bool isGlobalNonMouthFringe = c.maxVisemeMag > 0f && st.mouthMaskEnergyRatio < 0.25f;
                    bool hasCoreLipSkinMotion = c.faceSkinComponent < 0
                        ? (st.mouthUnitPeak * absScale) > c.mouthThreshold
                        : (st.coreSkinMouthUnitPeak * absScale) > c.mouthThreshold;
                    info.autoMouthModifier = !st.isAnchorOrViseme && !st.isHideOrRetract && !st.isRigidWholeMouth
                        && !isGlobalNonMouthFringe && hasCoreLipSkinMotion
                        && fixMouth && (st.mouthUnitPeak * absScale) > c.mouthThreshold;
                }

                if (info.modifierForced)
                {
                    info.effectiveModifier = !st.isAnchorOrViseme && hasWeight;
                    info.triturboNonFtOnly = false;
                }
                else if (info.modifierExcluded)
                {
                    info.effectiveModifier = false;
                    info.triturboNonFtOnly = false;
                }
                else if (excludeTriturbo && st.managedByTriturbo)
                {
                    bool autoHit = info.autoEyeModifier || info.autoMouthModifier;
                    info.effectiveModifier = autoHit;
                    info.triturboNonFtOnly = autoHit;
                }
                else
                {
                    info.effectiveModifier = info.autoEyeModifier || info.autoMouthModifier;
                    info.triturboNonFtOnly = false;
                }

                if (info.isModifierCandidate || info.modifierForced)
                {
                    a.modifiers.Add(info);
                    if (info.effectiveModifier)
                    {
                        a.selectedModifierCount++;
                        // Resets to 0 are handled at build (FaceFixAnimPatch); only an expression that really uses the key conflicts.
                        bool animConflict = info.hasAnimActive;
                        if (animConflict || info.isOverdriven) a.conflictModifierCount++;
                        if (animConflict) a.animUsedModifierCount++;
                        if (info.isOverdriven) a.overdrivenModifierCount++;
                        if (info.isMmdWorldConflict) a.mmdConflictModifierCount++;
                    }
                }

                bool eyeAuto = !st.isFtProtectedFromAutoTarget && fixEyes && (info.eyeConfidence == TargetConfidence.High || (includeLow && info.eyeConfidence == TargetConfidence.Borderline));
                bool mouthAuto = !st.isFtProtectedFromAutoTarget && fixMouth && (info.mouthConfidence == TargetConfidence.High || (includeLow && info.mouthConfidence == TargetConfidence.Borderline));
                info.autoTarget = eyeAuto || mouthAuto;

                if (info.targetForced) info.effectiveTarget = !info.effectiveModifier;
                else if (info.targetExcluded) info.effectiveTarget = false;
                else info.effectiveTarget = !info.effectiveModifier && info.autoTarget;

                if (info.effectiveTarget
                    || (fixEyes && info.eyeConfidence >= TargetConfidence.Borderline)
                    || (fixMouth && info.mouthConfidence >= TargetConfidence.Borderline)
                    || info.targetForced || info.targetExcluded)
                {
                    a.targets.Add(info);
                    if (info.effectiveTarget) a.selectedTargetCount++;
                }

                a.shapes.Add(info);
            }

            a.anyBakeConflict = a.conflictModifierCount > 0;
            a.hasTriturboBakeConflict = c.hasTriturboFt && comp != null
                && comp.applyMode == MacaronFaceFix.ApplyMode.BakeBase && a.selectedModifierCount > 0;
            return a;
        }

        static Animator FindHumanAnimator(GameObject avatarRoot)
        {
            if (avatarRoot == null) return null;
            Animator rootAnim = avatarRoot.GetComponent<Animator>();
            if (rootAnim != null && rootAnim.isHuman) return rootAnim;
            foreach (Animator cand in avatarRoot.GetComponentsInChildren<Animator>(true))
            {
                if (cand != null && cand.isHuman) return cand;
            }
            return null;
        }

        static int FindPrimaryHeadBoneIndex(GameObject avatarRoot, SkinnedMeshRenderer smr, Mesh mesh)
        {
            Transform[] bones = smr != null ? smr.bones : null;
            if (bones == null || bones.Length == 0) return -1;

            Animator anim = FindHumanAnimator(avatarRoot);
            if (anim != null)
            {
                Transform headTf = anim.GetBoneTransform(HumanBodyBones.Head);
                if (headTf != null)
                {
                    for (int b = 0; b < bones.Length; b++)
                    {
                        if (bones[b] == headTf) return b;
                    }
                }
            }

            BoneWeight[] weights = mesh != null ? mesh.boneWeights : null;
            float[] boneWeightSums = new float[bones.Length];
            if (weights != null)
            {
                for (int i = 0; i < weights.Length; i++)
                {
                    BoneWeight bw = weights[i];
                    if (bw.weight0 > 0f && bw.boneIndex0 >= 0 && bw.boneIndex0 < bones.Length) boneWeightSums[bw.boneIndex0] += bw.weight0;
                    if (bw.weight1 > 0f && bw.boneIndex1 >= 0 && bw.boneIndex1 < bones.Length) boneWeightSums[bw.boneIndex1] += bw.weight1;
                    if (bw.weight2 > 0f && bw.boneIndex2 >= 0 && bw.boneIndex2 < bones.Length) boneWeightSums[bw.boneIndex2] += bw.weight2;
                    if (bw.weight3 > 0f && bw.boneIndex3 >= 0 && bw.boneIndex3 < bones.Length) boneWeightSums[bw.boneIndex3] += bw.weight3;
                }
            }

            int bestNamed = -1;
            float bestNamedW = 0f;
            int bestAny = -1;
            float bestAnyW = 0f;
            for (int b = 0; b < bones.Length; b++)
            {
                Transform bt = bones[b];
                if (bt == null) continue;
                float ws = boneWeightSums[b];
                if (ws > bestAnyW) { bestAnyW = ws; bestAny = b; }
                string bn = bt.name.ToLowerInvariant();
                if (ws > 0f && bn.Contains("head") && !bn.Contains("headband") && !bn.Contains("headphones") && ws > bestNamedW)
                {
                    bestNamedW = ws;
                    bestNamed = b;
                }
            }
            return bestNamed >= 0 ? bestNamed : bestAny;
        }

        static Matrix4x4 ComputeMeshBasis(GameObject avatarRoot, SkinnedMeshRenderer smr, FaceFixMeshCache c, out bool hasWorldToMesh)
        {
            Transform refTf = avatarRoot != null ? avatarRoot.transform : smr.transform;
            Vector3 worldUp = refTf.up;
            Vector3 worldFwd = refTf.forward;

            Vector3 up = Vector3.zero;
            Vector3 fwd = Vector3.zero;
            Matrix4x4 worldToMesh = Matrix4x4.identity;
            hasWorldToMesh = false;

            Transform[] bones = smr.bones;
            Matrix4x4[] bindposes = c.mesh != null ? c.mesh.bindposes : null;
            int headIdx = FindPrimaryHeadBoneIndex(avatarRoot, smr, c.mesh);
            if (headIdx >= 0 && bones != null && bindposes != null && headIdx < bones.Length && headIdx < bindposes.Length && bones[headIdx] != null)
            {
                Matrix4x4 m2w = bones[headIdx].localToWorldMatrix * bindposes[headIdx];
                if (Mathf.Abs(m2w.determinant) > 1e-12f)
                {
                    Matrix4x4 w2m = m2w.inverse;
                    Vector3 mUp = w2m.MultiplyVector(worldUp);
                    Vector3 mFwd = w2m.MultiplyVector(worldFwd);
                    Vector3 col0 = new Vector3(m2w.m00, m2w.m10, m2w.m20);
                    Vector3 col1 = new Vector3(m2w.m01, m2w.m11, m2w.m21);
                    Vector3 col2 = new Vector3(m2w.m02, m2w.m12, m2w.m22);
                    float avgScale = (col0.magnitude + col1.magnitude + col2.magnitude) / 3f;
                    if (avgScale > 1e-5f && mUp.sqrMagnitude > 1e-8f && !float.IsNaN(avgScale) && !float.IsInfinity(avgScale))
                    {
                        worldToMesh = w2m;
                        hasWorldToMesh = true;
                        up = mUp;
                        fwd = mFwd;
                        c.localUnitsPerMeter = 1f / avgScale;
                    }
                }
            }

            if (!hasWorldToMesh)
            {
                up = smr.transform.InverseTransformDirection(worldUp);
                fwd = smr.transform.InverseTransformDirection(worldFwd);
                Vector3 ls = smr.transform.lossyScale;
                float avgScale = (Mathf.Abs(ls.x) + Mathf.Abs(ls.y) + Mathf.Abs(ls.z)) / 3f;
                c.localUnitsPerMeter = avgScale > 1e-5f ? (1f / avgScale) : 1f;
            }

            if (up.sqrMagnitude < 1e-6f) up = Vector3.up;
            up.Normalize();

            fwd -= Vector3.Dot(fwd, up) * up;
            if (fwd.sqrMagnitude < 1e-6f)
            {
                fwd = Mathf.Abs(Vector3.Dot(up, Vector3.forward)) < 0.9f ? Vector3.forward : Vector3.up;
                fwd = (fwd - Vector3.Dot(fwd, up) * up).normalized;
            }
            else
            {
                fwd.Normalize();
            }

            c.headUp = up;
            c.headForward = fwd;
            c.headRight = Vector3.Cross(up, fwd).normalized;
            return worldToMesh;
        }

        static void BuildTopology(Mesh mesh, Vector3[] verts, FaceFixMeshCache c)
        {
            int n = verts.Length;
            c.vertexToWeld = new int[n];
            // 0.01 mm world resolution for meter, cm and x100-armature (0.01 local units per meter) FBX scales
            float quantScale = Mathf.Max(100f, 100000f / Mathf.Max(1e-4f, c.localUnitsPerMeter));
            var map = new Dictionary<QuantizedPos, int>(n);
            var wList = new List<List<int>>(n);

            for (int i = 0; i < n; i++)
            {
                var q = new QuantizedPos(verts[i], quantScale);
                if (!map.TryGetValue(q, out int wid))
                {
                    wid = wList.Count;
                    map.Add(q, wid);
                    wList.Add(new List<int>(2));
                }
                c.vertexToWeld[i] = wid;
                wList[wid].Add(i);
            }

            int wn = wList.Count;
            c.weldedCount = wn;
            c.weldToVertices = wList.ToArray();
            var adj = new HashSet<int>[wn];
            for (int i = 0; i < wn; i++) adj[i] = new HashSet<int>();

            int subCount = mesh.subMeshCount;
            var triAll = new List<int>(n * 3);
            for (int s = 0; s < subCount; s++)
            {
                int[] tris = mesh.GetTriangles(s);
                for (int i = 0; i + 2 < tris.Length; i += 3)
                {
                    int i0 = tris[i];
                    int i1 = tris[i + 1];
                    int i2 = tris[i + 2];
                    triAll.Add(i0);
                    triAll.Add(i1);
                    triAll.Add(i2);
                    int w0 = c.vertexToWeld[i0];
                    int w1 = c.vertexToWeld[i1];
                    int w2 = c.vertexToWeld[i2];
                    if (w0 != w1) { adj[w0].Add(w1); adj[w1].Add(w0); }
                    if (w1 != w2) { adj[w1].Add(w2); adj[w2].Add(w1); }
                    if (w2 != w0) { adj[w2].Add(w0); adj[w0].Add(w2); }
                }
            }

            c.triangles = triAll.ToArray();
            int triCount = c.triangles.Length / 3;
            c.restTriAreas = new float[triCount];
            for (int t = 0; t < triCount; t++)
            {
                int baseIdx = t * 3;
                Vector3 p0 = verts[c.triangles[baseIdx]];
                Vector3 p1 = verts[c.triangles[baseIdx + 1]];
                Vector3 p2 = verts[c.triangles[baseIdx + 2]];
                c.restTriAreas[t] = 0.5f * Vector3.Cross(p1 - p0, p2 - p0).magnitude;
            }

            c.weldNeighbors = new List<int>[wn];
            for (int i = 0; i < wn; i++) c.weldNeighbors[i] = new List<int>(adj[i]);
        }

        static readonly char[] BoneTokenSeparators = { '_', '.', '-', ' ', '(', ')' };

        static bool TryClassifyEyeBoneName(string boneName, out bool isLeft, out bool isRight)
        {
            isLeft = false;
            isRight = false;
            if (string.IsNullOrEmpty(boneName)) return false;
            string bn = boneName.ToLowerInvariant();
            if (bn.Contains("eyelid") || bn.Contains("lid") || bn.Contains("brow")
                || bn.Contains("lash") || bn.Contains("shadow") || bn.Contains("line")
                || bn.Contains("tear") || bn.Contains("socket") || bn.Contains("crease")
                || bn.Contains("bag") || bn.Contains("cheek") || bn.Contains("wink"))
                return false;

            if (bn.Contains("左目")) { isLeft = true; return true; }
            if (bn.Contains("右目")) { isRight = true; return true; }
            if (!bn.Contains("eye") && !bn.Contains("目")) return false;

            string[] tokens = bn.Split(BoneTokenSeparators, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < tokens.Length; i++)
            {
                string tk = tokens[i];
                if (tk == "l" || tk == "left" || tk == "eyel" || tk == "leye" || tk == "lefteye" || tk == "eyeleft" || tk == "目l")
                    isLeft = true;
                else if (tk == "r" || tk == "right" || tk == "eyer" || tk == "reye" || tk == "righteye" || tk == "eyeright" || tk == "目r")
                    isRight = true;
            }
            return isLeft ^ isRight;
        }

        static float AccumulateSideWeight(BoneWeight bw, HashSet<int> sideIds)
        {
            float sum = 0f;
            if (bw.weight0 > 0f && sideIds.Contains(bw.boneIndex0)) sum += bw.weight0;
            if (bw.weight1 > 0f && sideIds.Contains(bw.boneIndex1)) sum += bw.weight1;
            if (bw.weight2 > 0f && sideIds.Contains(bw.boneIndex2)) sum += bw.weight2;
            if (bw.weight3 > 0f && sideIds.Contains(bw.boneIndex3)) sum += bw.weight3;
            return sum;
        }

        static int FindHeaviestBoneInSet(BoneWeight[] weights, HashSet<int> boneIds, Matrix4x4[] bindposes, int fallbackBone)
        {
            if (weights == null || boneIds == null || boneIds.Count == 0) return fallbackBone;
            var totals = new Dictionary<int, float>(boneIds.Count);
            for (int i = 0; i < weights.Length; i++)
            {
                BoneWeight bw = weights[i];
                if (bw.weight0 > 0f && boneIds.Contains(bw.boneIndex0))
                {
                    totals.TryGetValue(bw.boneIndex0, out float cur);
                    totals[bw.boneIndex0] = cur + bw.weight0;
                }
                if (bw.weight1 > 0f && boneIds.Contains(bw.boneIndex1))
                {
                    totals.TryGetValue(bw.boneIndex1, out float cur);
                    totals[bw.boneIndex1] = cur + bw.weight1;
                }
                if (bw.weight2 > 0f && boneIds.Contains(bw.boneIndex2))
                {
                    totals.TryGetValue(bw.boneIndex2, out float cur);
                    totals[bw.boneIndex2] = cur + bw.weight2;
                }
                if (bw.weight3 > 0f && boneIds.Contains(bw.boneIndex3))
                {
                    totals.TryGetValue(bw.boneIndex3, out float cur);
                    totals[bw.boneIndex3] = cur + bw.weight3;
                }
            }
            int best = -1;
            float bestW = 0f;
            foreach (var kv in totals)
            {
                if (kv.Value > bestW && TryGetBindposePivot(bindposes, kv.Key, out _))
                {
                    bestW = kv.Value;
                    best = kv.Key;
                }
            }
            return best >= 0 ? best : fallbackBone;
        }

        static void DetectEyeballs(GameObject avatarRoot, SkinnedMeshRenderer smr, Vector3[] verts,
            Matrix4x4 worldToMesh, bool hasWorldToMesh, FaceFixMeshCache c)
        {
            int n = verts.Length;
            c.isEyeball = new bool[n];

            Transform leftEyeTf = null, rightEyeTf = null;
            Animator anim = FindHumanAnimator(avatarRoot);
            if (anim != null)
            {
                leftEyeTf = anim.GetBoneTransform(HumanBodyBones.LeftEye);
                rightEyeTf = anim.GetBoneTransform(HumanBodyBones.RightEye);
            }

            Transform[] bones = smr.bones;
            var leftBoneIds = new HashSet<int>();
            var rightBoneIds = new HashSet<int>();
            var nameLeftBoneIds = new HashSet<int>();
            var nameRightBoneIds = new HashSet<int>();
            int primaryLeftBone = -1, primaryRightBone = -1;
            int namePrimaryLeft = -1, namePrimaryRight = -1;

            if (bones != null)
            {
                for (int b = 0; b < bones.Length; b++)
                {
                    Transform bt = bones[b];
                    if (bt == null) continue;
                    bool isL = leftEyeTf != null && (bt == leftEyeTf || bt.IsChildOf(leftEyeTf));
                    bool isR = rightEyeTf != null && (bt == rightEyeTf || bt.IsChildOf(rightEyeTf));
                    if (isL) { leftBoneIds.Add(b); if (bt == leftEyeTf || primaryLeftBone < 0) primaryLeftBone = b; }
                    if (isR) { rightBoneIds.Add(b); if (bt == rightEyeTf || primaryRightBone < 0) primaryRightBone = b; }

                    if (TryClassifyEyeBoneName(bt.name, out bool isNameL, out bool isNameR))
                    {
                        if (isNameL) { nameLeftBoneIds.Add(b); if (namePrimaryLeft < 0) namePrimaryLeft = b; }
                        if (isNameR) { nameRightBoneIds.Add(b); if (namePrimaryRight < 0) namePrimaryRight = b; }
                    }
                }
            }

            BoneWeight[] weights = c.mesh.boneWeights;
            Matrix4x4[] bindposes = c.mesh.bindposes;
            var eyeWeightPerVert = new float[n];
            Vector3 sumL = Vector3.zero, sumR = Vector3.zero;
            int cntL = 0, cntR = 0;

            if (weights != null && weights.Length == n && (leftBoneIds.Count > 0 || rightBoneIds.Count > 0 || nameLeftBoneIds.Count > 0 || nameRightBoneIds.Count > 0))
            {
                var eyeWeightL = new float[n];
                var eyeWeightR = new float[n];
                float maxL = 0f, maxR = 0f;

                if (leftBoneIds.Count > 0)
                {
                    for (int i = 0; i < n; i++)
                    {
                        float wL = AccumulateSideWeight(weights[i], leftBoneIds);
                        eyeWeightL[i] = wL;
                        if (wL > maxL) maxL = wL;
                    }
                }
                if (maxL < 0.05f && nameLeftBoneIds.Count > 0)
                {
                    maxL = 0f;
                    leftBoneIds.UnionWith(nameLeftBoneIds);
                    for (int i = 0; i < n; i++)
                    {
                        float wL = AccumulateSideWeight(weights[i], nameLeftBoneIds);
                        eyeWeightL[i] = wL;
                        if (wL > maxL) maxL = wL;
                    }
                    if (maxL >= 0.05f)
                        primaryLeftBone = FindHeaviestBoneInSet(weights, nameLeftBoneIds, bindposes, namePrimaryLeft);
                }

                if (rightBoneIds.Count > 0)
                {
                    for (int i = 0; i < n; i++)
                    {
                        float wR = AccumulateSideWeight(weights[i], rightBoneIds);
                        eyeWeightR[i] = wR;
                        if (wR > maxR) maxR = wR;
                    }
                }
                if (maxR < 0.05f && nameRightBoneIds.Count > 0)
                {
                    maxR = 0f;
                    rightBoneIds.UnionWith(nameRightBoneIds);
                    for (int i = 0; i < n; i++)
                    {
                        float wR = AccumulateSideWeight(weights[i], nameRightBoneIds);
                        eyeWeightR[i] = wR;
                        if (wR > maxR) maxR = wR;
                    }
                    if (maxR >= 0.05f)
                        primaryRightBone = FindHeaviestBoneInSet(weights, nameRightBoneIds, bindposes, namePrimaryRight);
                }

                if (primaryLeftBone < 0 || !TryGetBindposePivot(bindposes, primaryLeftBone, out _))
                    primaryLeftBone = FindHeaviestBoneInSet(weights, leftBoneIds, bindposes, primaryLeftBone);
                if (primaryRightBone < 0 || !TryGetBindposePivot(bindposes, primaryRightBone, out _))
                    primaryRightBone = FindHeaviestBoneInSet(weights, rightBoneIds, bindposes, primaryRightBone);

                float maxEyeWeight = 0f;
                for (int i = 0; i < n; i++)
                {
                    float wEye = eyeWeightL[i] + eyeWeightR[i];
                    eyeWeightPerVert[i] = wEye;
                    if (wEye > maxEyeWeight) maxEyeWeight = wEye;
                }

                if (maxEyeWeight >= 0.05f)
                {
                    float vertThresh = Mathf.Min(0.50f, maxEyeWeight * 0.65f);
                    float compThresh = Mathf.Min(0.35f, maxEyeWeight * 0.50f);
                    float sideThresh = vertThresh * 0.5f;
                    for (int i = 0; i < n; i++)
                    {
                        if (eyeWeightPerVert[i] > vertThresh)
                        {
                            c.isEyeball[i] = true;
                            c.eyeballVertexCount++;
                            float wL = eyeWeightL[i];
                            float wR = eyeWeightR[i];
                            if (wL >= wR && wL >= sideThresh) { sumL += verts[i]; cntL++; }
                            else if (wR > wL && wR >= sideThresh) { sumR += verts[i]; cntR++; }
                        }
                    }

                    ExcludeSmallEyeComponents(eyeWeightPerVert, compThresh, c);
                }
            }

            // Prefer exact bind-pose bone rotation pivot (unaffected by flat iris disc centroids)
            bool hasBindL = TryGetBindposePivot(bindposes, primaryLeftBone, out Vector3 bindCenterL);
            bool hasBindR = TryGetBindposePivot(bindposes, primaryRightBone, out Vector3 bindCenterR);

            if (hasBindL) c.leftEyeCenter = bindCenterL;
            else if (leftEyeTf != null) c.leftEyeCenter = hasWorldToMesh ? worldToMesh.MultiplyPoint3x4(leftEyeTf.position) : smr.transform.InverseTransformPoint(leftEyeTf.position);
            else if (cntL > 0) c.leftEyeCenter = (sumL / cntL) - c.headForward * (0.012f * c.localUnitsPerMeter);

            if (hasBindR) c.rightEyeCenter = bindCenterR;
            else if (rightEyeTf != null) c.rightEyeCenter = hasWorldToMesh ? worldToMesh.MultiplyPoint3x4(rightEyeTf.position) : smr.transform.InverseTransformPoint(rightEyeTf.position);
            else if (cntR > 0) c.rightEyeCenter = (sumR / cntR) - c.headForward * (0.012f * c.localUnitsPerMeter);

            c.rawLeftEyeCenter = c.leftEyeCenter;
            c.rawRightEyeCenter = c.rightEyeCenter;
            c.hasEyeCenters = (hasBindL || leftEyeTf != null || cntL > 0) && (hasBindR || rightEyeTf != null || cntR > 0);

            if (c.hasEyeCenters && c.eyeballVertexCount > 0)
            {
                FitEyeSpheres(verts, null, c.rawLeftEyeCenter, c.rawRightEyeCenter, c.isEyeball,
                    c.headRight, c.headUp, c.headForward, c.localUnitsPerMeter,
                    out c.leftEyeCenter, out c.leftEyeRadius, out c.rightEyeCenter, out c.rightEyeRadius);
            }
            else
            {
                float defaultR = 0.014f * c.localUnitsPerMeter;
                c.leftEyeRadius = defaultR;
                c.rightEyeRadius = defaultR;
            }
        }

        internal static void FitEyeSpheres(Vector3[] restVerts, Vector3[] eyeDisp,
            Vector3 rawCenterL, Vector3 rawCenterR, bool[] isEyeball,
            Vector3 headRight, Vector3 headUp, Vector3 headForward, float localUnitsPerMeter,
            out Vector3 outCenterL, out float outRadL, out Vector3 outCenterR, out float outRadR)
        {
            float defaultR = 0.014f * localUnitsPerMeter;
            outCenterL = rawCenterL;
            outCenterR = rawCenterR;
            outRadL = defaultR;
            outRadR = defaultR;
            if (restVerts == null || isEyeball == null || restVerts.Length != isEyeball.Length) return;

            var sideL = new List<int>();
            var sideR = new List<int>();

            for (int i = 0; i < restVerts.Length; i++)
            {
                if (!isEyeball[i]) continue;
                bool isLeft = Vector3.SqrMagnitude(restVerts[i] - rawCenterL) <= Vector3.SqrMagnitude(restVerts[i] - rawCenterR);
                if (isLeft) sideL.Add(i);
                else sideR.Add(i);
            }

            ComputeSideFrontStats(restVerts, eyeDisp, sideL, headRight, headUp, headForward, localUnitsPerMeter,
                out var capL, out float frontFwdL, out Vector3 meanShiftL, out Vector3 frontCentroidL,
                out float minRL, out float maxRL, out float minUL, out float maxUL, out float capHalfL);
            ComputeSideFrontStats(restVerts, eyeDisp, sideR, headRight, headUp, headForward, localUnitsPerMeter,
                out var capR, out float frontFwdR, out Vector3 meanShiftR, out Vector3 frontCentroidR,
                out float minRR, out float maxRR, out float minUR, out float maxUR, out float capHalfR);

            float interEyeDist = Vector3.Distance(rawCenterL + meanShiftL, rawCenterR + meanShiftR);
            if (capL.Count > 0 && capR.Count > 0)
            {
                Vector3 fcL = headRight * (0.5f * (minRL + maxRL)) + headUp * (0.5f * (minUL + maxUL)) + headForward * frontFwdL;
                Vector3 fcR = headRight * (0.5f * (minRR + maxRR)) + headUp * (0.5f * (minUR + maxUR)) + headForward * frontFwdR;
                float frontDist = Vector3.Distance(fcL, fcR);
                if (frontDist > 1e-4f * localUnitsPerMeter) interEyeDist = frontDist;
            }

            float minRadius = 0.004f * localUnitsPerMeter;
            float maxAllowedR = interEyeDist > 1e-4f * localUnitsPerMeter
                ? Mathf.Min(0.028f * localUnitsPerMeter, 0.33f * interEyeDist)
                : (0.028f * localUnitsPerMeter);

            FinalizeSideSphere(restVerts, eyeDisp, rawCenterL, capL, frontFwdL, meanShiftL, frontCentroidL,
                minRL, maxRL, minUL, maxUL, capHalfL, headRight, headUp, headForward, localUnitsPerMeter,
                minRadius, maxAllowedR, defaultR, out outCenterL, out outRadL);
            FinalizeSideSphere(restVerts, eyeDisp, rawCenterR, capR, frontFwdR, meanShiftR, frontCentroidR,
                minRR, maxRR, minUR, maxUR, capHalfR, headRight, headUp, headForward, localUnitsPerMeter,
                minRadius, maxAllowedR, defaultR, out outCenterR, out outRadR);
        }

        static float SortedQuantile(List<float> sorted, float q)
        {
            if (sorted.Count == 0) return 0f;
            float pos = Mathf.Clamp01(q) * (sorted.Count - 1);
            int lo = Mathf.FloorToInt(pos);
            int hi = Mathf.Min(sorted.Count - 1, lo + 1);
            return Mathf.Lerp(sorted[lo], sorted[hi], pos - lo);
        }

        static void ComputeSideFrontStats(Vector3[] restVerts, Vector3[] eyeDisp, List<int> indices,
            Vector3 headRight, Vector3 headUp, Vector3 headForward, float localUnitsPerMeter,
            out List<int> cap, out float frontFwd, out Vector3 meanShift, out Vector3 frontCentroid,
            out float minR, out float maxR, out float minU, out float maxU, out float capHalfExtent)
        {
            cap = new List<int>();
            frontFwd = 0f;
            meanShift = Vector3.zero;
            frontCentroid = Vector3.zero;
            minR = maxR = minU = maxU = capHalfExtent = 0f;
            if (indices.Count == 0) return;

            var valid = new List<int>(indices.Count);
            var fwds = new List<float>(indices.Count);
            Vector3[] curDisp = eyeDisp;
            float movedEpsSq = (1e-4f * localUnitsPerMeter) * (1e-4f * localUnitsPerMeter);
            float maxHighlightOverhang = 0.0003f * localUnitsPerMeter;

            for (int pass = 0; pass < 2; pass++)
            {
                valid.Clear();
                fwds.Clear();
                cap.Clear();

                if (curDisp != null)
                {
                    // Compute consensus median shift across all eyeball vertices first, then filter retracted/outlier sub-parts.
                    var dx = new List<float>(indices.Count);
                    var dy = new List<float>(indices.Count);
                    var dz = new List<float>(indices.Count);
                    for (int i = 0; i < indices.Count; i++)
                    {
                        Vector3 d = curDisp[indices[i]];
                        dx.Add(d.x); dy.Add(d.y); dz.Add(d.z);
                    }
                    dx.Sort(); dy.Sort(); dz.Sort();
                    meanShift = new Vector3(SortedQuantile(dx, 0.5f), SortedQuantile(dy, 0.5f), SortedQuantile(dz, 0.5f));

                    float relRetract = -0.005f * localUnitsPerMeter;
                    float outlierDistSq = (0.015f * localUnitsPerMeter) * (0.015f * localUnitsPerMeter);
                    for (int i = 0; i < indices.Count; i++)
                    {
                        int v = indices[i];
                        Vector3 rel = curDisp[v] - meanShift;
                        if (Vector3.Dot(rel, headForward) < relRetract || rel.sqrMagnitude > outlierDistSq) continue;
                        valid.Add(v);
                    }
                    if (valid.Count == 0) valid.AddRange(indices);
                }
                else
                {
                    meanShift = Vector3.zero;
                    valid.AddRange(indices);
                }

                for (int i = 0; i < valid.Count; i++)
                {
                    int v = valid[i];
                    Vector3 p = restVerts[v] + (curDisp != null ? curDisp[v] : Vector3.zero);
                    fwds.Add(Vector3.Dot(p, headForward));
                }
                fwds.Sort();
                frontFwd = SortedQuantile(fwds, 0.95f);

                float capDepth = 0.012f * localUnitsPerMeter;
                for (int i = 0; i < valid.Count; i++)
                {
                    int v = valid[i];
                    Vector3 p = restVerts[v] + (curDisp != null ? curDisp[v] : Vector3.zero);
                    if (Vector3.Dot(p, headForward) >= frontFwd - capDepth) cap.Add(v);
                }
                if (cap.Count == 0) cap.AddRange(valid);

                bool rejectHighlightDrift = false;
                if (curDisp != null && cap.Count > 0)
                {
                    int movedInCap = 0;
                    int unmovedInCap = 0;
                    float maxMovedFwd = float.MinValue;
                    float maxUnmovedFwd = float.MinValue;
                    for (int i = 0; i < cap.Count; i++)
                    {
                        int v = cap[i];
                        Vector3 d = curDisp[v];
                        if (d.sqrMagnitude > movedEpsSq)
                        {
                            movedInCap++;
                            float f = Vector3.Dot(restVerts[v] + d, headForward);
                            if (f > maxMovedFwd) maxMovedFwd = f;
                        }
                        else
                        {
                            unmovedInCap++;
                            float uf = Vector3.Dot(restVerts[v], headForward);
                            if (uf > maxUnmovedFwd) maxUnmovedFwd = uf;
                        }
                    }

                    if (movedInCap > 0 && movedInCap * 100 < cap.Count * 35 && unmovedInCap >= 8)
                    {
                        if (maxMovedFwd <= maxUnmovedFwd + maxHighlightOverhang)
                        {
                            curDisp = null;
                            rejectHighlightDrift = true;
                        }
                    }
                }
                if (!rejectHighlightDrift) break;
            }

            var rProjs = new List<float>(cap.Count);
            var uProjs = new List<float>(cap.Count);
            for (int i = 0; i < cap.Count; i++)
            {
                int v = cap[i];
                Vector3 p = restVerts[v] + (curDisp != null ? curDisp[v] : Vector3.zero);
                frontCentroid += p;
                rProjs.Add(Vector3.Dot(p, headRight));
                uProjs.Add(Vector3.Dot(p, headUp));
            }
            frontCentroid /= cap.Count;
            rProjs.Sort();
            uProjs.Sort();
            minR = SortedQuantile(rProjs, 0.05f);
            maxR = SortedQuantile(rProjs, 0.95f);
            minU = SortedQuantile(uProjs, 0.05f);
            maxU = SortedQuantile(uProjs, 0.95f);
            capHalfExtent = Mathf.Max(0.5f * (maxR - minR), 0.5f * (maxU - minU));
        }

        static void BuildFaceSkinAndOverlayCache(Mesh mesh, FaceFixMeshCache c)
        {
            int wn = c.weldedCount;
            int vCount = c.vertexCount;
            if (wn == 0 || vCount == 0 || c.triangles == null || c.triangles.Length < 3) return;

            var weldComp = new int[wn];
            for (int i = 0; i < wn; i++) weldComp[i] = -1;
            var compWeldCounts = new List<int>();
            var q = new Queue<int>();
            for (int i = 0; i < wn; i++)
            {
                if (weldComp[i] >= 0) continue;
                int cid = compWeldCounts.Count;
                int cnt = 0;
                weldComp[i] = cid;
                q.Enqueue(i);
                while (q.Count > 0)
                {
                    int cur = q.Dequeue();
                    cnt++;
                    var nb = c.weldNeighbors[cur];
                    for (int k = 0; k < nb.Count; k++)
                    {
                        int nx = nb[k];
                        if (weldComp[nx] < 0)
                        {
                            weldComp[nx] = cid;
                            q.Enqueue(nx);
                        }
                    }
                }
                compWeldCounts.Add(cnt);
            }
            c.weldComponentId = weldComp;

            int compCount = compWeldCounts.Count;
            if (compCount == 0) return;

            var compVertCounts = new int[compCount];
            var compEyeballCounts = new int[compCount];
            var compEyeSocketCounts = new int[compCount];
            float lpm = c.localUnitsPerMeter;
            float maxEyeR = c.hasEyeCenters
                ? Mathf.Max(0.008f * lpm, Mathf.Max(c.leftEyeRadius, c.rightEyeRadius))
                : 0f;
            float socketRadSq = (3.5f * maxEyeR) * (3.5f * maxEyeR);
            float socketMinFwd = -1.5f * maxEyeR;

            for (int v = 0; v < vCount; v++)
            {
                int cid = weldComp[c.vertexToWeld[v]];
                compVertCounts[cid]++;
                if (c.isEyeball != null && c.isEyeball[v])
                {
                    compEyeballCounts[cid]++;
                    continue;
                }
                if (c.hasEyeCenters)
                {
                    Vector3 relL = c.restVerts[v] - c.leftEyeCenter;
                    Vector3 relR = c.restVerts[v] - c.rightEyeCenter;
                    bool nearL = relL.sqrMagnitude <= socketRadSq && Vector3.Dot(relL, c.headForward) > socketMinFwd;
                    bool nearR = relR.sqrMagnitude <= socketRadSq && Vector3.Dot(relR, c.headForward) > socketMinFwd;
                    if (nearL || nearR) compEyeSocketCounts[cid]++;
                }
            }

            int bestSkin = -1;
            int bestSocketScore = -1;
            int largestNonEyeball = -1;
            int largestWeldCount = -1;
            for (int cid = 0; cid < compCount; cid++)
            {
                if (compWeldCounts[cid] < 20) continue;
                if (compEyeballCounts[cid] * 2 > compVertCounts[cid]) continue;
                if (compWeldCounts[cid] > largestWeldCount)
                {
                    largestWeldCount = compWeldCounts[cid];
                    largestNonEyeball = cid;
                }
                if (c.hasEyeCenters && compWeldCounts[cid] >= 60)
                {
                    int score = compEyeSocketCounts[cid];
                    if (score > bestSocketScore || (score == bestSocketScore && compWeldCounts[cid] > (bestSkin >= 0 ? compWeldCounts[bestSkin] : -1)))
                    {
                        bestSocketScore = score;
                        bestSkin = cid;
                    }
                }
            }
            if (bestSkin < 0) bestSkin = largestNonEyeball;
            if (bestSkin < 0) return;
            c.faceSkinComponent = bestSkin;

            float minR = float.MinValue, maxR = float.MaxValue;
            float minU = float.MinValue, maxU = float.MaxValue;
            float minF = float.MinValue;
            if (c.hasEyeCenters)
            {
                Vector3 mid = 0.5f * (c.leftEyeCenter + c.rightEyeCenter);
                float midR = Vector3.Dot(mid, c.headRight);
                float midU = Vector3.Dot(mid, c.headUp);
                float midF = Vector3.Dot(mid, c.headForward);
                float halfSpan = 0.5f * Vector3.Distance(c.leftEyeCenter, c.rightEyeCenter);
                minR = midR - (halfSpan + 4.5f * maxEyeR);
                maxR = midR + (halfSpan + 4.5f * maxEyeR);
                minU = midU - 6.5f * maxEyeR;
                maxU = midU + 4.5f * maxEyeR;
                minF = midF - 2.5f * maxEyeR;
            }

            Vector3[] meshNormals = mesh.normals;
            bool hasMeshNormals = meshNormals != null && meshNormals.Length == vCount;
            var skinTris = new List<int>(c.triangles.Length / 2);
            var skinFlip = new List<bool>(c.triangles.Length / 6);
            var overlayTris = new List<int>(1024);
            var inOverlayVert = new bool[vCount];

            for (int t = 0; t + 2 < c.triangles.Length; t += 3)
            {
                int i0 = c.triangles[t];
                int i1 = c.triangles[t + 1];
                int i2 = c.triangles[t + 2];
                if (c.hasEyeCenters)
                {
                    Vector3 cent = (c.restVerts[i0] + c.restVerts[i1] + c.restVerts[i2]) / 3f;
                    float cr = Vector3.Dot(cent, c.headRight);
                    if (cr < minR || cr > maxR) continue;
                    float cu = Vector3.Dot(cent, c.headUp);
                    if (cu < minU || cu > maxU) continue;
                    float cf = Vector3.Dot(cent, c.headForward);
                    if (cf < minF) continue;
                }

                int c0 = weldComp[c.vertexToWeld[i0]];
                int c1 = weldComp[c.vertexToWeld[i1]];
                int c2 = weldComp[c.vertexToWeld[i2]];
                if (c0 == bestSkin && c1 == bestSkin && c2 == bestSkin)
                {
                    skinTris.Add(i0);
                    skinTris.Add(i1);
                    skinTris.Add(i2);
                    bool flip = false;
                    if (hasMeshNormals)
                    {
                        Vector3 geoN = Vector3.Cross(c.restVerts[i1] - c.restVerts[i0], c.restVerts[i2] - c.restVerts[i0]);
                        Vector3 avgN = meshNormals[i0] + meshNormals[i1] + meshNormals[i2];
                        if (geoN.sqrMagnitude > 1e-14f * lpm * lpm * lpm * lpm && avgN.sqrMagnitude > 1e-12f)
                            flip = Vector3.Dot(geoN, avgN) < 0f;
                    }
                    skinFlip.Add(flip);
                }
                else if (c0 != bestSkin && c1 != bestSkin && c2 != bestSkin
                    && !(c.isEyeball != null && (c.isEyeball[i0] || c.isEyeball[i1] || c.isEyeball[i2])))
                {
                    overlayTris.Add(i0);
                    overlayTris.Add(i1);
                    overlayTris.Add(i2);
                    inOverlayVert[i0] = true;
                    inOverlayVert[i1] = true;
                    inOverlayVert[i2] = true;
                }
            }

            c.faceSkinTriangles = skinTris.ToArray();
            c.faceSkinTriFlip = skinFlip.ToArray();
            c.faceOverlayTriangles = overlayTris.ToArray();
            var ovVerts = new List<int>(overlayTris.Count);
            for (int v = 0; v < vCount; v++)
            {
                if (inOverlayVert[v] && !(c.isEyeball != null && c.isEyeball[v]))
                    ovVerts.Add(v);
            }
            c.faceOverlayVerts = ovVerts.ToArray();
        }

        static void FinalizeSideSphere(Vector3[] restVerts, Vector3[] eyeDisp, Vector3 rawCenter, List<int> cap,
            float frontFwd, Vector3 meanShift, Vector3 frontCentroid,
            float minR, float maxR, float minU, float maxU, float capHalfExtent,
            Vector3 headRight, Vector3 headUp, Vector3 headForward, float localUnitsPerMeter,
            float minRadius, float maxAllowedR, float defaultR, out Vector3 outCenter, out float outRad)
        {
            Vector3 shiftedPivot = rawCenter + meanShift;
            if (cap.Count == 0)
            {
                outCenter = shiftedPivot;
                outRad = Mathf.Clamp(defaultR, minRadius, maxAllowedR);
                return;
            }

            var dists = new List<float>(cap.Count);
            for (int i = 0; i < cap.Count; i++)
            {
                int v = cap[i];
                Vector3 p = restVerts[v] + (eyeDisp != null ? eyeDisp[v] : Vector3.zero);
                dists.Add(Vector3.Distance(p, shiftedPivot));
            }
            dists.Sort();
            float pivotR = SortedQuantile(dists, 0.85f);
            float flatThresh = 0.002f * localUnitsPerMeter;
            float maxPivotToCap = capHalfExtent * 1.45f;

            if (pivotR <= maxAllowedR
                && (capHalfExtent <= 1e-4f * localUnitsPerMeter || pivotR <= maxPivotToCap)
                && Vector3.Dot(frontCentroid - shiftedPivot, headForward) >= flatThresh)
            {
                outCenter = shiftedPivot;
                outRad = Mathf.Clamp(pivotR, minRadius, maxAllowedR);
            }
            else
            {
                float fitR = Mathf.Clamp(capHalfExtent > minRadius ? capHalfExtent : defaultR, minRadius, maxAllowedR);
                outCenter = headRight * (0.5f * (minR + maxR))
                    + headUp * (0.5f * (minU + maxU))
                    + headForward * (frontFwd - fitR);
                outRad = fitR;
            }
        }

        static bool ClassifyHideOrRetract(Vector3[] restVerts, Vector3[] deltaV, FaceFixMeshCache c)
        {
            float moveThresh = 5e-4f * c.localUnitsPerMeter;
            float maxMag = 0f;
            for (int i = 0; i < deltaV.Length; i++)
            {
                float m = deltaV[i].magnitude;
                if (m > maxMag) maxMag = m;
            }
            if (maxMag <= moveThresh) return false;

            float toggleThresh = 0.0045f * c.localUnitsPerMeter;
            int movedCount = 0;
            int retractCount = 0;
            int protrudeCount = 0;
            float sumFwd = 0f;
            Bounds restBounds = new Bounds();
            Bounds defBounds = new Bounds();
            bool initBounds = false;
            var movedVert = new bool[deltaV.Length];

            for (int i = 0; i < deltaV.Length; i++)
            {
                if (deltaV[i].magnitude <= moveThresh) continue;
                movedVert[i] = true;
                movedCount++;
                float fwd = Vector3.Dot(deltaV[i], c.headForward);
                sumFwd += fwd;
                if (fwd < -toggleThresh) retractCount++;
                else if (fwd > toggleThresh) protrudeCount++;
                Vector3 rp = restVerts[i];
                Vector3 dp = rp + deltaV[i];
                if (!initBounds)
                {
                    restBounds = new Bounds(rp, Vector3.zero);
                    defBounds = new Bounds(dp, Vector3.zero);
                    initBounds = true;
                }
                else
                {
                    restBounds.Encapsulate(rp);
                    defBounds.Encapsulate(dp);
                }
            }

            if (movedCount < 3 || movedCount > restVerts.Length * 0.25f) return false;
            int dominantCount = Mathf.Max(retractCount, protrudeCount);
            if ((float)dominantCount / movedCount >= 0.80f
                && Mathf.Abs(sumFwd / movedCount) >= 0.006f * c.localUnitsPerMeter)
                return true;
            float restDiag = restBounds.size.magnitude;
            float defDiag = defBounds.size.magnitude;
            float maxDiag = Mathf.Max(restDiag, defDiag);
            float minDiag = Mathf.Min(restDiag, defDiag);
            if (movedCount >= 4 && maxDiag > 0.002f * c.localUnitsPerMeter
                && minDiag <= 0.15f * maxDiag)
                return true;

            // Triangle-area collapse detects both bilateral 0D point-collapse and 1D line-collapse.
            if (c.triangles != null && c.restTriAreas != null)
            {
                int triCount = c.restTriAreas.Length;
                int tri2 = 0, tri1 = 0;
                float restA2 = 0f, defA2 = 0f;
                float restA1 = 0f, defA1 = 0f;
                for (int t = 0; t < triCount; t++)
                {
                    int b = t * 3;
                    int i0 = c.triangles[b];
                    int i1 = c.triangles[b + 1];
                    int i2 = c.triangles[b + 2];
                    int mv = (movedVert[i0] ? 1 : 0) + (movedVert[i1] ? 1 : 0) + (movedVert[i2] ? 1 : 0);
                    if (mv == 0) continue;
                    Vector3 q0 = restVerts[i0] + deltaV[i0];
                    Vector3 q1 = restVerts[i1] + deltaV[i1];
                    Vector3 q2 = restVerts[i2] + deltaV[i2];
                    float dA = 0.5f * Vector3.Cross(q1 - q0, q2 - q0).magnitude;
                    float rA = c.restTriAreas[t];
                    if (mv >= 2)
                    {
                        tri2++;
                        restA2 += rA;
                        defA2 += dA;
                    }
                    tri1++;
                    restA1 += rA;
                    defA1 += dA;
                }

                int usedTris = tri2 > 0 ? tri2 : tri1;
                float sumR = tri2 > 0 ? restA2 : restA1;
                float sumD = tri2 > 0 ? defA2 : defA1;
                float maxA = Mathf.Max(sumR, sumD);
                float minA = Mathf.Min(sumR, sumD);
                if (usedTris >= 2 && maxA > 1e-8f * c.localUnitsPerMeter * c.localUnitsPerMeter && minA <= 0.05f * maxA)
                    return true;
            }

            // Per-island welded-component bounding-box collapse (handles bilateral point clouds / zero-area rest tris).
            if (c.weldedCount > 0 && c.vertexToWeld != null && c.weldNeighbors != null)
            {
                int wn = c.weldedCount;
                var movedWeld = new bool[wn];
                for (int i = 0; i < deltaV.Length; i++)
                {
                    if (movedVert[i]) movedWeld[c.vertexToWeld[i]] = true;
                }
                var visited = new bool[wn];
                var queue = new Queue<int>();
                int collapsedIslandVerts = 0;
                float minIslandSpan = 0.002f * c.localUnitsPerMeter;
                for (int seed = 0; seed < wn; seed++)
                {
                    if (!movedWeld[seed] || visited[seed]) continue;
                    visited[seed] = true;
                    queue.Enqueue(seed);
                    Bounds iRest = new Bounds();
                    Bounds iDef = new Bounds();
                    bool iInit = false;
                    int iVerts = 0;
                    while (queue.Count > 0)
                    {
                        int cur = queue.Dequeue();
                        var vList = c.weldToVertices[cur];
                        for (int j = 0; j < vList.Count; j++)
                        {
                            int vi = vList[j];
                            if (!movedVert[vi]) continue;
                            iVerts++;
                            Vector3 rp = restVerts[vi];
                            Vector3 dp = rp + deltaV[vi];
                            if (!iInit) { iRest = new Bounds(rp, Vector3.zero); iDef = new Bounds(dp, Vector3.zero); iInit = true; }
                            else { iRest.Encapsulate(rp); iDef.Encapsulate(dp); }
                        }
                        var nbrs = c.weldNeighbors[cur];
                        for (int k = 0; k < nbrs.Count; k++)
                        {
                            int nb = nbrs[k];
                            if (movedWeld[nb] && !visited[nb]) { visited[nb] = true; queue.Enqueue(nb); }
                        }
                    }
                    if (iVerts < 3) continue;
                    float ir = iRest.size.magnitude;
                    float id = iDef.size.magnitude;
                    float iMax = Mathf.Max(ir, id);
                    float iMin = Mathf.Min(ir, id);
                    if (iMax > minIslandSpan && iMin <= 0.15f * iMax) collapsedIslandVerts += iVerts;
                }
                if (collapsedIslandVerts >= 4 && collapsedIslandVerts >= 0.80f * movedCount)
                    return true;
            }
            return false;
        }

        static bool ClassifyRigidWholeEye(Vector3[] restVerts, Vector3[] deltaV, FaceFixMeshCache c)
        {
            if (!c.hasEyeCenters || c.eyeballVertexCount == 0 || c.maxBlinkMag <= 0f) return false;

            float eyeMoveThresh = 1e-4f * c.localUnitsPerMeter;
            Vector3 eyeL = Vector3.zero, eyeR = Vector3.zero;
            int cEL = 0, cER = 0;
            for (int i = 0; i < restVerts.Length; i++)
            {
                if (!c.isEyeball[i]) continue;
                if (deltaV[i].magnitude <= eyeMoveThresh) continue;
                bool isLeft = Vector3.SqrMagnitude(restVerts[i] - c.leftEyeCenter) <= Vector3.SqrMagnitude(restVerts[i] - c.rightEyeCenter);
                if (isLeft) { eyeL += deltaV[i]; cEL++; }
                else { eyeR += deltaV[i]; cER++; }
            }

            int movedEyeCount = cEL + cER;
            if (movedEyeCount == 0 || movedEyeCount < 0.50f * c.eyeballVertexCount) return false;

            float maxSideEyeMag = Mathf.Max(cEL > 0 ? (eyeL / cEL).magnitude : 0f, cER > 0 ? (eyeR / cER).magnitude : 0f);
            if (maxSideEyeMag <= eyeMoveThresh) return false;

            if (cEL > 0) eyeL /= cEL;
            if (cER > 0) eyeR /= cER;

            float sumEyeVar2 = 0f;
            float sumTot2 = 0f, sumRes2 = 0f, sumW = 0f;
            for (int i = 0; i < restVerts.Length; i++)
            {
                bool isLeft = Vector3.SqrMagnitude(restVerts[i] - c.leftEyeCenter) <= Vector3.SqrMagnitude(restVerts[i] - c.rightEyeCenter);
                Vector3 tSide = isLeft ? eyeL : eyeR;
                if (c.isEyeball[i])
                {
                    if (deltaV[i].magnitude > eyeMoveThresh)
                        sumEyeVar2 += (deltaV[i] - tSide).sqrMagnitude;
                    continue;
                }
                float m = c.eyelidMask[i];
                if (m <= 0.25f) continue;
                sumTot2 += m * deltaV[i].sqrMagnitude;
                sumRes2 += m * (deltaV[i] - tSide).sqrMagnitude;
                sumW += m;
            }

            if (sumW <= 1e-6f) return false;
            float totRms = Mathf.Sqrt(sumTot2 / sumW);
            if (totRms <= 1e-4f * c.localUnitsPerMeter) return false;

            float resRms = Mathf.Sqrt(sumRes2 / sumW);
            float eyeVarRms = Mathf.Sqrt(sumEyeVar2 / Mathf.Max(1, movedEyeCount));
            float resAbsLimit = Mathf.Max(3e-4f * c.localUnitsPerMeter, 0.05f * c.maxBlinkMag);
            return maxSideEyeMag >= 0.50f * totRms
                && eyeVarRms <= 0.20f * maxSideEyeMag
                && resRms <= 0.25f * totRms
                && resRms <= resAbsLimit;
        }

        static void ExcludeSmallEyeComponents(float[] eyeWeightPerVert, float compThresh, FaceFixMeshCache c)
        {
            int wn = c.weldedCount;
            var compId = new int[wn];
            for (int i = 0; i < wn; i++) compId[i] = -1;
            var queue = new Queue<int>();
            var members = new List<int>();
            int maxSmall = Mathf.Max(8, wn / 20);

            for (int seed = 0; seed < wn; seed++)
            {
                if (compId[seed] >= 0) continue;
                members.Clear();
                compId[seed] = seed;
                queue.Enqueue(seed);
                while (queue.Count > 0)
                {
                    int cur = queue.Dequeue();
                    members.Add(cur);
                    var nbrs = c.weldNeighbors[cur];
                    for (int k = 0; k < nbrs.Count; k++)
                    {
                        int nb = nbrs[k];
                        if (compId[nb] < 0) { compId[nb] = seed; queue.Enqueue(nb); }
                    }
                }
                if (members.Count > maxSmall) continue;
                int vTotal = 0, vEye = 0;
                for (int m = 0; m < members.Count; m++)
                {
                    var vList = c.weldToVertices[members[m]];
                    for (int j = 0; j < vList.Count; j++)
                    {
                        vTotal++;
                        if (eyeWeightPerVert[vList[j]] > compThresh) vEye++;
                    }
                }
                if (vTotal > 0 && (float)vEye / vTotal > 0.8f)
                {
                    for (int m = 0; m < members.Count; m++)
                    {
                        var vList = c.weldToVertices[members[m]];
                        for (int j = 0; j < vList.Count; j++)
                        {
                            int vi = vList[j];
                            if (!c.isEyeball[vi]) { c.isEyeball[vi] = true; c.eyeballVertexCount++; }
                        }
                    }
                }
            }
        }

        static HashSet<int> CollectDescriptorBindings(GameObject avatarRoot, SkinnedMeshRenderer smr, FaceFixMeshCache cache, out int blinkIndex)
        {
            blinkIndex = -1;
            var visemes = new HashSet<int>();
            if (avatarRoot == null || smr == null || smr.sharedMesh == null) return visemes;

            int shapeCount = smr.sharedMesh.blendShapeCount;
            foreach (Component comp in avatarRoot.GetComponents<Component>())
            {
                if (comp == null || comp.GetType().Name != "VRCAvatarDescriptor") continue;
                using (var so = new SerializedObject(comp))
                {
                    var eyeMesh = so.FindProperty("customEyeLookSettings.eyelidsSkinnedMesh");
                    var eyeIds = so.FindProperty("customEyeLookSettings.eyelidsBlendshapes");
                    if (eyeMesh != null && eyeMesh.objectReferenceValue == smr && eyeIds != null && eyeIds.isArray && eyeIds.arraySize > 0)
                    {
                        int idx = eyeIds.GetArrayElementAtIndex(0).intValue;
                        if (idx >= 0 && idx < shapeCount) blinkIndex = idx;
                        for (int e = 1; e < Mathf.Min(3, eyeIds.arraySize); e++)
                        {
                            int lookIdx = eyeIds.GetArrayElementAtIndex(e).intValue;
                            if (lookIdx >= 0 && lookIdx < shapeCount && lookIdx != blinkIndex)
                                cache.eyeLookNonClosureIndices.Add(lookIdx);
                        }
                    }

                    var visMesh = so.FindProperty("VisemeSkinnedMesh");
                    var visNames = so.FindProperty("VisemeBlendShapes");
                    if (visMesh != null && visMesh.objectReferenceValue == smr && visNames != null && visNames.isArray)
                    {
                        for (int i = 0; i < visNames.arraySize; i++)
                        {
                            string vn = visNames.GetArrayElementAtIndex(i).stringValue;
                            if (string.IsNullOrEmpty(vn)) continue;
                            int idx = smr.sharedMesh.GetBlendShapeIndex(vn);
                            if (idx >= 0) visemes.Add(idx);
                        }
                    }

                    // VRChat Official Native Face Tracking bindings (VRCSDK 3.9+)
                    var ftEnable = so.FindProperty("enableFaceTracking");
                    if (ftEnable != null && ftEnable.boolValue) cache.hasVrcNativeFt = true;

                    var ftMeshes = so.FindProperty("faceTrackingMeshes");
                    if (ftMeshes != null && ftMeshes.isArray)
                    {
                        for (int i = 0; i < ftMeshes.arraySize; i++)
                        {
                            if (ftMeshes.GetArrayElementAtIndex(i).objectReferenceValue == smr)
                            {
                                cache.smrInVrcNativeFt = true;
                                break;
                            }
                        }
                    }

                    var ftSets = so.FindProperty("faceTrackingBlendshapesSetList");
                    if (ftSets != null && ftSets.isArray)
                    {
                        for (int s = 0; s < ftSets.arraySize; s++)
                        {
                            var setProp = ftSets.GetArrayElementAtIndex(s);
                            var ftNames = setProp.FindPropertyRelative("faceTrackingBlendshapeNames");
                            if (ftNames != null && ftNames.isArray)
                            {
                                for (int k = 0; k < ftNames.arraySize; k++)
                                {
                                    string sn = ftNames.GetArrayElementAtIndex(k).stringValue;
                                    if (string.IsNullOrEmpty(sn)) continue;
                                    int idx = smr.sharedMesh.GetBlendShapeIndex(sn);
                                    if (idx >= 0) cache.nativeFtIndices.Add(idx);
                                }
                            }
                            var ftVisNames = setProp.FindPropertyRelative("visemeBlendshapeNames");
                            if (ftVisNames != null && ftVisNames.isArray)
                            {
                                for (int k = 0; k < ftVisNames.arraySize; k++)
                                {
                                    string vn = ftVisNames.GetArrayElementAtIndex(k).stringValue;
                                    if (string.IsNullOrEmpty(vn)) continue;
                                    int idx = smr.sharedMesh.GetBlendShapeIndex(vn);
                                    if (idx >= 0) visemes.Add(idx);
                                }
                            }
                        }
                    }
                }
            }
            return visemes;
        }

        static bool TryGetBindposePivot(Matrix4x4[] bindposes, int boneIndex, out Vector3 pivot)
        {
            pivot = Vector3.zero;
            if (bindposes == null || boneIndex < 0 || boneIndex >= bindposes.Length) return false;
            Matrix4x4 bp = bindposes[boneIndex];
            if (Mathf.Abs(bp.determinant) <= 1e-12f) return false;
            Vector3 p = bp.inverse.MultiplyPoint3x4(Vector3.zero);
            if (float.IsNaN(p.x) || float.IsNaN(p.y) || float.IsNaN(p.z)
                || float.IsInfinity(p.x) || float.IsInfinity(p.y) || float.IsInfinity(p.z))
                return false;
            pivot = p;
            return true;
        }

        static bool IsComponentActiveUnderAvatar(Component comp, Transform avatarRoot)
        {
            if (comp == null) return false;
            if (comp is Behaviour beh && !beh.enabled) return false;
            if (avatarRoot == null) return comp.gameObject.activeInHierarchy;
            for (Transform t = comp.transform; t != null && t != avatarRoot; t = t.parent)
            {
                if (!t.gameObject.activeSelf) return false;
            }
            return true;
        }

        static bool IsTriturbo(Type type) =>
            type.Name == "EyeTrackingSettingsComponent" || type.Name == "MouthTrackingSettingsComponent"
            || (type.Namespace ?? "").StartsWith("Triturbo.FaceTrackingFramework", StringComparison.Ordinal);

        internal static void CaptureTriturboState(GameObject avatar, SkinnedMeshRenderer smr,
            out HashSet<string> keys, out HashSet<AnimationClip> resetClips)
        {
            string path = AnimationUtility.CalculateTransformPath(smr.transform, avatar.transform);
            keys = null;
            resetClips = null;
            foreach (var component in avatar.GetComponentsInChildren<Component>(true))
            {
                if (!IsComponentActiveUnderAvatar(component, avatar.transform) || !IsTriturbo(component.GetType())) continue;
                if (keys == null) keys = new HashSet<string>(StringComparer.Ordinal);
                if (resetClips == null) resetClips = new HashSet<AnimationClip>();
                CollectTriturboKeys(component, path, keys, resetClips);
            }
        }

        static readonly string[] ResetClipFields =
        {
            "m_ResetClipBoth", "m_ResetClipLeft", "m_ResetClipRight",
            "m_BothSidesClip", "m_LeftSideClip", "m_RightSideClip", "m_ResetClip", "both", "left", "right"
        };

        static void CollectTriturboKeys(Component comp, string smrPath, HashSet<string> keys, HashSet<AnimationClip> resetClips = null)
        {
            using (var so = new SerializedObject(comp))
            {
                var rootReset = so.FindProperty("m_ResetClip")?.objectReferenceValue as AnimationClip;
                if (rootReset != null)
                {
                    CollectClipShapeNames(rootReset, smrPath, keys);
                    resetClips?.Add(rootReset);
                }
                var resetGroups = so.FindProperty("m_ResettingGroups") ?? so.FindProperty("resetGroups");
                if (resetGroups != null && resetGroups.isArray)
                {
                    for (int i = 0; i < resetGroups.arraySize; i++)
                    {
                        var g = resetGroups.GetArrayElementAtIndex(i);
                        foreach (string field in ResetClipFields)
                        {
                            var clip = g.FindPropertyRelative(field)?.objectReferenceValue as AnimationClip;
                            if (clip != null)
                            {
                                CollectClipShapeNames(clip, smrPath, keys);
                                resetClips?.Add(clip);
                            }
                        }
                    }
                }
                // Expression maps contain names without paths; only apply them to their target renderer.
                var body = so.FindProperty("m_BodyName");
                if (body != null && (string.IsNullOrEmpty(body.stringValue) ? "Body" : body.stringValue) != smrPath) return;
                var exprMap = so.FindProperty("m_ExpressionBlendShapes") ?? so.FindProperty("expressionMapping");
                var mapObj = exprMap != null && exprMap.propertyType == SerializedPropertyType.ObjectReference ? exprMap.objectReferenceValue : null;
                if (mapObj != null)
                {
                    using (var mapSo = new SerializedObject(mapObj))
                    {
                        var entries = mapSo.FindProperty("m_ExpressionBlendShapes")
                            ?? mapSo.FindProperty("m_BlendShapes")
                            ?? mapSo.FindProperty("m_Mappings");
                        if (entries != null && entries.isArray)
                        {
                            for (int i = 0; i < entries.arraySize; i++)
                            {
                                var item = entries.GetArrayElementAtIndex(i);
                                foreach (string relName in new[] { "m_Combined", "m_Left", "m_Right", "m_BlendShapeName", "blendShapeName", "m_SourceBlendShape" })
                                {
                                    var sProp = item.FindPropertyRelative(relName);
                                    if (sProp != null && !string.IsNullOrEmpty(sProp.stringValue))
                                        keys.Add(sProp.stringValue);
                                }
                            }
                        }
                    }
                }
            }
        }

        static void DetectThirdPartyFtSystems(GameObject avatarRoot, SkinnedMeshRenderer smr, FaceFixMeshCache cache)
        {
            if (avatarRoot == null || smr == null) return;
            string smrPath = AnimationUtility.CalculateTransformPath(smr.transform, avatarRoot.transform);
            int ftParamHits = 0;

            foreach (Component comp in avatarRoot.GetComponentsInChildren<Component>(true))
            {
                if (!IsComponentActiveUnderAvatar(comp, avatarRoot.transform)) continue;
                Type compType = comp.GetType();
                string tn = compType.Name;
                string ns = compType.Namespace ?? "";
                if (ns.StartsWith("lilMCR.FaceFix", StringComparison.Ordinal)) continue;

                if (tn == "ftSet" || tn == "NativeFTInstaller")
                {
                    cache.hasFermataFt = true;
                    if (tn == "ftSet")
                    {
                        using (var so = new SerializedObject(comp))
                        {
                            var stateProp = so.FindProperty("patchConfigurationState");
                            // 1 = MeshPatch (NDMF patch requiring untouched source FBX vertex hash)
                            if (stateProp != null && stateProp.intValue == 1) cache.hasFermataNdmfMeshPatch = true;
                        }
                    }
                }
                else if (IsTriturbo(compType))
                {
                    cache.hasTriturboFt = true;
                    CollectTriturboKeys(comp, smrPath, cache.triturboManagedModifiers, cache.triturboResetClips);
                }
                else if (tn == "VRCAvatarDescriptor")
                {
                    using (var so = new SerializedObject(comp))
                    {
                        foreach (string layerField in new[] { "baseAnimationLayers", "specialAnimationLayers" })
                        {
                            var layers = so.FindProperty(layerField);
                            if (layers == null || !layers.isArray) continue;
                            for (int i = 0; i < layers.arraySize; i++)
                            {
                                var layer = layers.GetArrayElementAtIndex(i);
                                var isDef = layer.FindPropertyRelative("isDefault");
                                if (isDef != null && isDef.boolValue) continue;
                                var acProp = layer.FindPropertyRelative("animatorController");
                                if (acProp != null) CountFtControllerParams(acProp.objectReferenceValue, ref ftParamHits);
                            }
                        }

                        var expAsset = so.FindProperty("expressionParameters")?.objectReferenceValue;
                        if (expAsset != null)
                        {
                            using (var expSo = new SerializedObject(expAsset))
                            {
                                var epArr = expSo.FindProperty("parameters");
                                if (epArr != null && epArr.isArray)
                                {
                                    for (int i = 0; i < epArr.arraySize; i++)
                                    {
                                        string pn = epArr.GetArrayElementAtIndex(i).FindPropertyRelative("name")?.stringValue;
                                        if (IsFtParameterName(pn)) ftParamHits++;
                                    }
                                }
                            }
                        }
                    }
                }
                else if (tn == "ModularAvatarMergeAnimator")
                {
                    using (var so = new SerializedObject(comp))
                    {
                        var animProp = so.FindProperty("animator");
                        if (animProp != null) CountFtControllerParams(animProp.objectReferenceValue, ref ftParamHits);
                    }
                }
                else if (tn == "ModularAvatarParameters")
                {
                    using (var so = new SerializedObject(comp))
                    {
                        var maArr = so.FindProperty("parameters");
                        if (maArr != null && maArr.isArray)
                        {
                            for (int i = 0; i < maArr.arraySize; i++)
                            {
                                string pn = maArr.GetArrayElementAtIndex(i).FindPropertyRelative("nameOrPrefix")?.stringValue;
                                if (IsFtParameterName(pn)) ftParamHits++;
                            }
                        }
                    }
                }
                else if (tn == "FaceTrackingDataInstaller"
                    || tn.IndexOf("FaceTracking", StringComparison.OrdinalIgnoreCase) >= 0
                    || tn.IndexOf("NativeFT", StringComparison.OrdinalIgnoreCase) >= 0
                    || tn.IndexOf("VRCFT", StringComparison.OrdinalIgnoreCase) >= 0
                    || tn.IndexOf("UnifiedExpressions", StringComparison.OrdinalIgnoreCase) >= 0
                    || tn.IndexOf("FacialTracking", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    cache.hasOtherFtPlugin = true;
                }
            }

            if (ftParamHits >= 2) cache.hasFtFxParameters = true;
        }

        static void CountFtControllerParams(UnityEngine.Object ctrlObj, ref int ftParamHits)
        {
            if (ctrlObj == null) return;
            if (ctrlObj is AnimatorOverrideController aoc) ctrlObj = aoc.runtimeAnimatorController;
            var ac = ctrlObj as AnimatorController;
            if (ac == null) return;
            AnimatorControllerParameter[] ps = ac.parameters;
            for (int p = 0; p < ps.Length; p++)
            {
                if (IsFtParameterName(ps[p].name)) ftParamHits++;
            }
        }

        static bool IsFtParameterName(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            return name.StartsWith("FT/v2/", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("v2/", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("OSCm/", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("VRCFT/", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("VRCFT_", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("SRanipal", StringComparison.OrdinalIgnoreCase);
        }

        static void CollectClipShapeNames(AnimationClip clip, string smrPath, HashSet<string> outNames)
        {
            if (clip == null) return;
            foreach (EditorCurveBinding b in AnimationUtility.GetCurveBindings(clip))
            {
                if (b.type != typeof(SkinnedMeshRenderer)) continue;
                if (!string.Equals(b.path, smrPath, StringComparison.Ordinal)) continue;
                const string prefix = "blendShape.";
                if (b.propertyName != null && b.propertyName.StartsWith(prefix, StringComparison.Ordinal))
                    outNames.Add(b.propertyName.Substring(prefix.Length));
            }
        }

        static bool HasNonZeroBlinkDelta(Mesh mesh, int shapeIdx, FaceFixMeshCache c, Vector3[] deltaV)
        {
            if (shapeIdx < 0 || mesh.GetBlendShapeFrameCount(shapeIdx) <= 0) return false;
            ReadLastFrameDelta(mesh, shapeIdx, deltaV);
            float minThresh = 1e-4f * c.localUnitsPerMeter;
            float minThresh2 = minThresh * minThresh;
            for (int v = 0; v < deltaV.Length; v++)
            {
                if (c.isEyeball[v]) continue;
                if (deltaV[v].sqrMagnitude > minThresh2) return true;
            }
            return false;
        }

        static int ResolveBlinkAnchor(string anchorOverride, Mesh mesh, Vector3[] verts, int descriptorBlinkIdx,
            int fallbackLeftBlink, int fallbackRightBlink, HashSet<int> descriptorVisemes,
            FtStandardRole[] ftRoles, VrcMmdRole[] vrcMmdRoles,
            FaceFixMeshCache c, Vector3[] deltaV)
        {
            if (!string.IsNullOrEmpty(anchorOverride))
            {
                int ov = mesh.GetBlendShapeIndex(anchorOverride);
                if (ov >= 0) return ov;
            }
            if (descriptorBlinkIdx >= 0 && HasNonZeroBlinkDelta(mesh, descriptorBlinkIdx, c, deltaV))
                return descriptorBlinkIdx;

            string[] preferred = { "vrc.blink", "まばたき", "blink", "eye_blink", "eye_blink_1", "eye_close", "eyeclosed" };
            int count = mesh.blendShapeCount;
            for (int p = 0; p < preferred.Length; p++)
            {
                for (int i = 0; i < count; i++)
                {
                    if (string.Equals(mesh.GetBlendShapeName(i), preferred[p], StringComparison.OrdinalIgnoreCase)
                        && HasNonZeroBlinkDelta(mesh, i, c, deltaV))
                        return i;
                }
            }

            // Prefer verified unilateral blink pair (ARKit/SRanipal/Meta/vrc.blink_left+right/MMD winks)
            // over blind geometric search so Angry/BrowLowerer/LookDown never hijacks the anchor.
            if (fallbackLeftBlink >= 0 && fallbackRightBlink >= 0) return -1;

            int bestIdx = -1;
            float bestScore = 0f;
            float searchR = c.hasEyeCenters ? Mathf.Max(c.leftEyeRadius, c.rightEyeRadius) * 4f : float.MaxValue;
            float searchR2 = searchR * searchR;
            float midRight = c.hasEyeCenters ? Vector3.Dot(0.5f * (c.leftEyeCenter + c.rightEyeCenter), c.headRight) : 0f;
            float minDy = 1e-4f * c.localUnitsPerMeter;

            for (int i = 0; i < count; i++)
            {
                if (c.eyeLookNonClosureIndices.Contains(i) || (descriptorVisemes != null && descriptorVisemes.Contains(i))) continue;
                VrcMmdRole vm = vrcMmdRoles != null && i < vrcMmdRoles.Length ? vrcMmdRoles[i] : VrcMmdRole.None;
                if (vm == VrcMmdRole.VrcEyeLookNonClosure || vm == VrcMmdRole.VrcViseme || vm == VrcMmdRole.MmdLipVowel) continue;
                FtStandardRole ftR = ftRoles != null && i < ftRoles.Length ? ftRoles[i] : FtStandardRole.None;
                if (ftR == FtStandardRole.NonClosureUpperOrTongueFt || ftR == FtStandardRole.CorrectiveOrComboFt
                    || ftR == FtStandardRole.MouthAdditiveFt || ftR == FtStandardRole.JawOpenFt
                    || ftR == FtStandardRole.MouthClosureCorrectiveFt || ftR == FtStandardRole.MarkerOrBase) continue;
                if (FaceFixStandardFt.IsMmdNonClosureEffectOrBrow(mesh.GetBlendShapeName(i))) continue;

                ReadLastFrameDelta(mesh, i, deltaV);
                float scoreL = 0f, scoreR = 0f;
                for (int v = 0; v < verts.Length; v++)
                {
                    if (c.isEyeball[v]) continue;
                    float downMag = -Vector3.Dot(deltaV[v], c.headUp);
                    if (downMag <= minDy) continue;
                    if (c.hasEyeCenters)
                    {
                        float dL = Vector3.SqrMagnitude(verts[v] - c.leftEyeCenter);
                        float dR = Vector3.SqrMagnitude(verts[v] - c.rightEyeCenter);
                        if (dL <= searchR2 && dL <= dR) scoreL += downMag;
                        else if (dR <= searchR2 && dR < dL) scoreR += downMag;
                    }
                    else
                    {
                        if (Vector3.Dot(verts[v], c.headRight) <= midRight) scoreL += downMag;
                        else scoreR += downMag;
                    }
                }
                float pairScore = Mathf.Min(scoreL, scoreR);
                if (pairScore > bestScore) { bestScore = pairScore; bestIdx = i; }
            }
            return bestIdx;
        }

        static void ComputeLidHalves(Vector3[] verts, Vector3[] blinkDelta, float[] sideMask, Vector3 headUp, float midUp,
            bool[] isUpper, bool[] isLower, out float restGap)
        {
            float upSum = 0f, upW = 0f, lowSum = 0f, lowW = 0f;
            for (int i = 0; i < verts.Length; i++)
            {
                float w = sideMask[i];
                if (w <= 0.1f) continue;
                float projUp = Vector3.Dot(verts[i], headUp);
                float deltaUp = Vector3.Dot(blinkDelta[i], headUp);
                bool up = projUp >= midUp && deltaUp < -1e-5f;
                bool low = projUp < midUp && deltaUp >= -0.25f * blinkDelta[i].magnitude;
                if (up) { isUpper[i] = true; upSum += projUp * w; upW += w; }
                else if (low) { isLower[i] = true; lowSum += projUp * w; lowW += w; }
            }
            restGap = (upW > 0f && lowW > 0f) ? Mathf.Max(0f, (upSum / upW) - (lowSum / lowW)) : 0f;
        }

        static float ComputeApertureReduction(Vector3[] verts, Vector3[] targetDelta, float[] sideMask, Vector3 headUp,
            bool[] isUpper, bool[] isLower, float restGap)
        {
            if (restGap <= 1e-5f) return 0f;
            float upSum = 0f, upW = 0f, lowSum = 0f, lowW = 0f;
            for (int i = 0; i < verts.Length; i++)
            {
                float w = sideMask[i];
                if (w <= 0.1f) continue;
                float projUp = Vector3.Dot(verts[i] + targetDelta[i], headUp);
                if (isUpper[i]) { upSum += projUp * w; upW += w; }
                else if (isLower[i]) { lowSum += projUp * w; lowW += w; }
            }
            if (upW <= 0f || lowW <= 0f) return 0f;
            float nextGap = (upSum / upW) - (lowSum / lowW);
            return Mathf.Clamp01((restGap - nextGap) / restGap);
        }

        static void ClassifyEyeTarget(Vector3[] verts, Vector3[] blinkDelta, Vector3[] targetDelta, FaceFixMeshCache c,
            bool[] isUpperL, bool[] isLowerL, float restGapL, bool[] isUpperR, bool[] isLowerR, float restGapR,
            float blinkE2L, float blinkE2R, ShapeStaticInfo info)
        {
            float dotL = DotMasked(targetDelta, blinkDelta, c.leftEyeMask);
            float e2L = DotMasked(targetDelta, targetDelta, c.leftEyeMask);
            float dotR = DotMasked(targetDelta, blinkDelta, c.rightEyeMask);
            float e2R = DotMasked(targetDelta, targetDelta, c.rightEyeMask);

            info.cosL = (e2L > 1e-12f && blinkE2L > 1e-12f) ? dotL / Mathf.Sqrt(e2L * blinkE2L) : 0f;
            info.rhoL = blinkE2L > 1e-12f ? dotL / blinkE2L : 0f;
            info.cosR = (e2R > 1e-12f && blinkE2R > 1e-12f) ? dotR / Mathf.Sqrt(e2R * blinkE2R) : 0f;
            info.rhoR = blinkE2R > 1e-12f ? dotR / blinkE2R : 0f;
            info.apertureRedL = ComputeApertureReduction(verts, targetDelta, c.leftEyeMask, c.headUp, isUpperL, isLowerL, restGapL);
            info.apertureRedR = ComputeApertureReduction(verts, targetDelta, c.rightEyeMask, c.headUp, isUpperR, isLowerR, restGapR);

            int lidCount = 0, retractCount = 0;
            float retractThresh = c.hasEyeCenters ? 0.45f * Mathf.Max(c.leftEyeRadius, c.rightEyeRadius) : (0.006f * c.localUnitsPerMeter);
            for (int i = 0; i < verts.Length; i++)
            {
                if (c.eyelidMask[i] <= 0.25f) continue;
                lidCount++;
                if (Vector3.Dot(targetDelta[i], c.headForward) < -retractThresh) retractCount++;
            }
            info.retractRatio = lidCount > 0 ? (float)retractCount / lidCount : 0f;

            bool highL = (info.cosL >= 0.72f && info.rhoL >= 0.55f && info.rhoL <= 1.75f) || (info.apertureRedL >= 0.65f && info.cosL >= 0.35f);
            bool highR = (info.cosR >= 0.72f && info.rhoR >= 0.55f && info.rhoR <= 1.75f) || (info.apertureRedR >= 0.65f && info.cosR >= 0.35f);
            bool bordL = !highL && ((info.cosL >= 0.50f && info.rhoL >= 0.30f) || info.apertureRedL >= 0.45f);
            bool bordR = !highR && ((info.cosR >= 0.50f && info.rhoR >= 0.30f) || info.apertureRedR >= 0.45f);

            if (info.index == c.blinkAnchorIndex)
            {
                info.eyeConfidence = TargetConfidence.High;
                info.side |= c.secondaryBlinkAnchorIndex >= 0 ? TargetSide.Left : TargetSide.Both;
            }
            else if (c.secondaryBlinkAnchorIndex >= 0 && info.index == c.secondaryBlinkAnchorIndex)
            {
                info.eyeConfidence = TargetConfidence.High;
                info.side |= TargetSide.Right;
            }
            else if (highL || highR)
            {
                info.eyeConfidence = TargetConfidence.High;
                if (highL || bordL) info.side |= TargetSide.Left;
                if (highR || bordR) info.side |= TargetSide.Right;
            }
            else if (bordL || bordR)
            {
                info.eyeConfidence = TargetConfidence.Borderline;
                if (bordL) info.side |= TargetSide.Left;
                if (bordR) info.side |= TargetSide.Right;
            }
        }

        static void ClassifyMouthTarget(Vector3[] targetDelta, FaceFixMeshCache c, ShapeStaticInfo info)
        {
            if (c.visemeIndices.Contains(info.index))
            {
                string ln = info.name.ToLowerInvariant();
                if (ln == "vrc.v_sil" || ln == "sil") return;
                info.mouthConfidence = TargetConfidence.High;
                info.side |= TargetSide.Mouth;
                info.mouthEnergyRatio = 1f;
                return;
            }

            if (info.isHideOrRetract || info.isRigidWholeMouth || (c.faceSkinComponent >= 0 && info.coreSkinMouthUnitPeak <= c.mouthThreshold)) return;

            float mouthPeak = MaxMaskedMag(targetDelta, c.mouthMask);
            if (mouthPeak < 0.15f * c.maxVisemeMag) return;

            float mouthE2 = DotMasked(targetDelta, targetDelta, c.mouthMask);
            float totalE2 = 0f;
            for (int i = 0; i < targetDelta.Length; i++) totalE2 += targetDelta[i].sqrMagnitude;
            float ratio = totalE2 > 1e-12f ? mouthE2 / totalE2 : 0f;
            info.mouthEnergyRatio = ratio;

            if (ratio >= 0.50f)
            {
                info.mouthConfidence = TargetConfidence.High;
                info.side |= TargetSide.Mouth;
            }
            else if (ratio >= 0.25f)
            {
                info.mouthConfidence = TargetConfidence.Borderline;
                info.side |= TargetSide.Mouth;
            }
        }

        static void ScanAvatarAnimations(GameObject avatarRoot, SkinnedMeshRenderer smr, HashSet<string> animZero, HashSet<string> animActive,
            Dictionary<string, float> animHeld)
        {
            if (avatarRoot == null || smr == null) return;
            var pathByRoot = new Dictionary<Transform, string>();
            var seen = new HashSet<(AnimationClip clip, Transform root)>();
            List<MacaronCore.ScopedAnimationClip> scopedClips = MacaronCore.CollectAvatarScopedAnimationClips(avatarRoot);
            for (int c = 0; c < scopedClips.Count; c++)
            {
                AnimationClip clip = scopedClips[c].Clip;
                Transform basis = scopedClips[c].PathRoot != null ? scopedClips[c].PathRoot : avatarRoot.transform;
                if (clip == null || !seen.Add((clip, basis))) continue;
                if (smr.transform != basis && !smr.transform.IsChildOf(basis)) continue;
                if (!pathByRoot.TryGetValue(basis, out string smrPath))
                {
                    smrPath = AnimationUtility.CalculateTransformPath(smr.transform, basis);
                    pathByRoot[basis] = smrPath;
                }
                foreach (EditorCurveBinding b in AnimationUtility.GetCurveBindings(clip))
                {
                    if (b.type != typeof(SkinnedMeshRenderer)) continue;
                    if (!string.Equals(b.path, smrPath, StringComparison.Ordinal)) continue;
                    const string prefix = "blendShape.";
                    if (b.propertyName == null || !b.propertyName.StartsWith(prefix, StringComparison.Ordinal)) continue;
                    string shape = b.propertyName.Substring(prefix.Length);
                    bool heldOpen = !animHeld.TryGetValue(shape, out float held) || !float.IsNaN(held);
                    if (!heldOpen && animZero.Contains(shape) && animActive.Contains(shape)) continue;
                    AnimationCurve curve = AnimationUtility.GetEditorCurve(clip, b);
                    if (curve == null || curve.length == 0) continue;
                    for (int k = 0; k < curve.length; k++)
                    {
                        float v = curve[k].value;
                        if (Mathf.Abs(v) <= 0.01f) animZero.Add(shape);
                        if (Mathf.Abs(v) > 0.01f) animActive.Add(shape);
                    }
                    if (!heldOpen || FaceFixAnimPatch.Holds(curve, 0f)) continue;
                    float value = curve[0].value;
                    bool same = FaceFixAnimPatch.Holds(curve, value) && (!animHeld.ContainsKey(shape) || Mathf.Abs(held - value) <= 0.01f);
                    animHeld[shape] = same ? value : float.NaN;
                }
            }
        }

        public static void ReadLastFrameDelta(Mesh mesh, int shapeIndex, Vector3[] dv, Vector3[] dn = null, Vector3[] dt = null)
        {
            int fc = mesh.GetBlendShapeFrameCount(shapeIndex);
            if (fc <= 0)
            {
                Array.Clear(dv, 0, dv.Length);
                if (dn != null) Array.Clear(dn, 0, dn.Length);
                if (dt != null) Array.Clear(dt, 0, dt.Length);
                return;
            }
            mesh.GetBlendShapeFrameVertices(shapeIndex, fc - 1, dv, dn, dt);
        }

        static float DotMasked(Vector3[] a, Vector3[] b, float[] mask)
        {
            float sum = 0f;
            for (int i = 0; i < mask.Length; i++)
            {
                float m = mask[i];
                if (m > 0f) sum += m * Vector3.Dot(a[i], b[i]);
            }
            return sum;
        }

        static float MaxMaskedMag(Vector3[] a, float[] mask)
        {
            float max = 0f;
            for (int i = 0; i < mask.Length; i++)
            {
                if (mask[i] <= 0.1f) continue;
                float m = a[i].magnitude;
                if (m > max) max = m;
            }
            return max;
        }

        static void ComputeEyeSocketStats(Vector3[] deltaV, FaceFixMeshCache c, out float coreEyeUnitPeak, out float eyeSocketEnergyRatio)
        {
            coreEyeUnitPeak = 0f;
            double totalE2 = 0.0;
            double socketE2 = 0.0;

            bool hasCenters = c.hasEyeCenters;
            float sockRadL = hasCenters ? 2.0f * Mathf.Max(0.008f * c.localUnitsPerMeter, c.leftEyeRadius) : 0f;
            float sockRadR = hasCenters ? 2.0f * Mathf.Max(0.008f * c.localUnitsPerMeter, c.rightEyeRadius) : 0f;
            float sockSqL = sockRadL * sockRadL;
            float sockSqR = sockRadR * sockRadR;
            Vector3 eyeL = c.leftEyeCenter;
            Vector3 eyeR = c.rightEyeCenter;
            Vector3[] restVerts = c.restVerts;
            bool[] isEyeball = c.isEyeball;
            float[] eyelidMask = c.eyelidMask;

            for (int v = 0; v < c.vertexCount; v++)
            {
                if (isEyeball[v]) continue;
                float sq = deltaV[v].sqrMagnitude;
                if (sq <= 0f) continue;
                totalE2 += sq;
                float em = eyelidMask[v];
                if (em >= 0.5f)
                {
                    float mag = Mathf.Sqrt(sq);
                    if (mag > coreEyeUnitPeak) coreEyeUnitPeak = mag;
                }
                if (!hasCenters || em > 0.1f
                    || Vector3.SqrMagnitude(restVerts[v] - eyeL) <= sockSqL
                    || Vector3.SqrMagnitude(restVerts[v] - eyeR) <= sockSqR)
                {
                    socketE2 += sq;
                }
            }

            eyeSocketEnergyRatio = !hasCenters ? 1f : (totalE2 > 1e-12 ? (float)(socketE2 / totalE2) : 0f);
        }

        static void ComputeMouthRegionStats(Vector3[] deltaV, FaceFixMeshCache c,
            out float skinMouthUnitPeak, out float coreSkinMouthUnitPeak, out float mouthMaskEnergyRatio, out bool isRigidWholeMouth)
        {
            skinMouthUnitPeak = 0f;
            coreSkinMouthUnitPeak = 0f;
            mouthMaskEnergyRatio = 0f;
            isRigidWholeMouth = false;
            if (c.maxVisemeMag <= 0f || c.mouthMask == null || c.vertexCount == 0) return;

            double totalE2 = 0.0;
            double mouthE2 = 0.0;
            float skinMouthMaxSq = 0f;
            float coreSkinMouthMaxSq = 0f;

            float skinSumW = 0f, skinMovedW = 0f;
            double skinSumTot2 = 0.0;
            Vector3 skinSumV = Vector3.zero;

            float nonSkinSumW = 0f, nonSkinMovedW = 0f;
            double nonSkinSumTot2 = 0.0;
            Vector3 nonSkinSumV = Vector3.zero;

            float moveMinSq = (0.0002f * c.localUnitsPerMeter) * (0.0002f * c.localUnitsPerMeter);
            bool[] isEyeball = c.isEyeball;
            float[] mouthMask = c.mouthMask;
            int[] v2w = c.vertexToWeld;
            int[] weldComp = c.weldComponentId;
            int skinComp = c.faceSkinComponent;
            bool hasSkinComp = skinComp >= 0 && v2w != null && weldComp != null;

            for (int v = 0; v < c.vertexCount; v++)
            {
                if (isEyeball[v]) continue;
                float sq = deltaV[v].sqrMagnitude;
                if (sq > 0f) totalE2 += sq;

                float mm = mouthMask[v];
                if (mm <= 0.1f) continue;
                mouthE2 += mm * sq;

                bool isSkin = !hasSkinComp || weldComp[v2w[v]] == skinComp;
                if (isSkin)
                {
                    if (sq > skinMouthMaxSq) skinMouthMaxSq = sq;
                    if (mm >= 0.75f && sq > coreSkinMouthMaxSq) coreSkinMouthMaxSq = sq;
                }

                if (mm > 0.25f)
                {
                    if (isSkin)
                    {
                        skinSumW += mm;
                        skinSumV += deltaV[v] * mm;
                        skinSumTot2 += mm * sq;
                        if (sq > moveMinSq) skinMovedW += mm;
                    }
                    else
                    {
                        nonSkinSumW += mm;
                        nonSkinSumV += deltaV[v] * mm;
                        nonSkinSumTot2 += mm * sq;
                        if (sq > moveMinSq) nonSkinMovedW += mm;
                    }
                }
            }

            skinMouthUnitPeak = Mathf.Sqrt(skinMouthMaxSq);
            coreSkinMouthUnitPeak = Mathf.Sqrt(coreSkinMouthMaxSq);
            mouthMaskEnergyRatio = totalE2 > 1e-12 ? (float)(mouthE2 / totalE2) : 0f;

            if (skinSumW <= 1e-4f) return;
            Vector3 skinMean = skinSumV / skinSumW;
            float skinMeanMag = skinMean.magnitude;
            float skinTotRms = Mathf.Sqrt((float)(skinSumTot2 / skinSumW));
            if (skinTotRms <= 1e-4f * c.localUnitsPerMeter || skinMeanMag < 0.50f * skinTotRms || skinMovedW < 0.50f * skinSumW)
                return;

            double skinRes2 = 0.0;
            double nonSkinRes2 = 0.0;
            Vector3 nonSkinMean = nonSkinSumW > 1e-4f ? (nonSkinSumV / nonSkinSumW) : Vector3.zero;
            bool checkNonSkin = nonSkinSumW > 1e-4f && nonSkinMovedW >= 0.25f * nonSkinSumW;

            for (int v = 0; v < c.vertexCount; v++)
            {
                if (isEyeball[v]) continue;
                float mm = mouthMask[v];
                if (mm <= 0.25f) continue;
                bool isSkin = !hasSkinComp || weldComp[v2w[v]] == skinComp;
                if (isSkin)
                {
                    skinRes2 += mm * (deltaV[v] - skinMean).sqrMagnitude;
                }
                else if (checkNonSkin)
                {
                    nonSkinRes2 += mm * (deltaV[v] - nonSkinMean).sqrMagnitude;
                }
            }

            float skinResRms = Mathf.Sqrt((float)(skinRes2 / skinSumW));
            if (checkNonSkin)
            {
                float nonSkinMeanMag = nonSkinMean.magnitude;
                float nonSkinTotRms = Mathf.Sqrt((float)(nonSkinSumTot2 / nonSkinSumW));
                float nonSkinResRms = Mathf.Sqrt((float)(nonSkinRes2 / nonSkinSumW));
                float coh = (skinMeanMag > 1e-6f && nonSkinMeanMag > 1e-6f)
                    ? Vector3.Dot(skinMean / skinMeanMag, nonSkinMean / nonSkinMeanMag)
                    : 0f;
                if (skinResRms <= 0.50f * skinTotRms
                    && nonSkinMeanMag >= 0.45f * skinMeanMag
                    && coh >= 0.70f
                    && nonSkinResRms <= 0.50f * nonSkinTotRms)
                {
                    isRigidWholeMouth = true;
                }
            }
            else if (skinMovedW >= 0.75f * skinSumW && skinResRms <= 0.35f * skinTotRms)
            {
                isRigidWholeMouth = true;
            }
        }

        static HashSet<string> ToSet(List<string> list)
        {
            var set = new HashSet<string>(StringComparer.Ordinal);
            if (list != null)
            {
                for (int i = 0; i < list.Count; i++)
                    if (!string.IsNullOrEmpty(list[i])) set.Add(list[i]);
            }
            return set;
        }
    }
}
