using System;
using System.Collections.Generic;
using liltoon_MCR;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace lilMCR.FaceFix
{
    internal sealed class FaceFixBuildResult
    {
        public Mesh mesh;
        public readonly List<int> weightsToZero = new List<int>();
        public int appliedModifierCount;

        public void Destroy()
        {
            if (mesh != null) Object.DestroyImmediate(mesh);
            mesh = null;
        }
    }

    /// <summary>
    /// Rebuilds the face mesh with exact multi-frame BlendShape sampling, per-vertex topological
    /// soft-masked compensation, coordinate-invariant spherical eyeball guard, optional BakeBase,
    /// and optional permanent disk bake.
    /// </summary>
    internal static class FaceFixBuilder
    {
        internal const string PermanentBakeFolder = "Assets/lilMCR/FaceFix";

        public static FaceFixBuildResult Build(SkinnedMeshRenderer smr, MacaronFaceFix comp, FaceFixAnalysis analysis, Mesh sourceMeshOverride = null, float[] weightOverrides = null)
        {
            var result = new FaceFixBuildResult();
            if (smr == null || comp == null || analysis == null || analysis.mesh == null) return result;

            Mesh src = sourceMeshOverride != null ? sourceMeshOverride : analysis.mesh;
            int vCount = src.vertexCount;
            if (vCount == 0 || vCount != analysis.vertexCount) return result;

            var modEyeV = new Vector3[vCount];
            var modEyeN = new Vector3[vCount];
            var modEyeT = new Vector3[vCount];
            var modMouthV = new Vector3[vCount];
            var modMouthN = new Vector3[vCount];
            var modMouthT = new Vector3[vCount];
            Vector3[] modTriturboEyeV = null, modTriturboEyeN = null, modTriturboEyeT = null;
            Vector3[] modTriturboMouthV = null, modTriturboMouthN = null, modTriturboMouthT = null;
            var bakeAllV = new Vector3[vCount];
            var bakeAllN = new Vector3[vCount];
            var bakeAllT = new Vector3[vCount];
            var allSceneDispV = new Vector3[vCount];
            Vector3[] triturboSceneDispV = null;
            var rawEyeModMag = new float[vCount];
            var sceneFrozenVert = new bool[vCount];

            var tmpVA = new Vector3[vCount];
            var tmpNA = new Vector3[vCount];
            var tmpTA = new Vector3[vCount];
            var tmpVB = new Vector3[vCount];
            var tmpNB = new Vector3[vCount];
            var tmpTB = new Vector3[vCount];

            int smrShapeCount = weightOverrides != null
                ? weightOverrides.Length
                : (smr.sharedMesh != null ? smr.sharedMesh.blendShapeCount : 0);
            int sceneLimit = Mathf.Min(src.blendShapeCount, smrShapeCount);
            var sampledSceneShapes = new bool[src.blendShapeCount];

            float lpm = analysis.localUnitsPerMeter;
            Vector3 headForward = analysis.headForward;
            float toggleMinFwd = 0.010f * lpm;
            float hideMoveSq = (5e-4f * lpm) * (5e-4f * lpm);
            float eyeMinMoveSq = (1e-4f * lpm) * (1e-4f * lpm);
            float sockRadL = analysis.hasEyeCenters ? 2.0f * Mathf.Max(0.005f * lpm, analysis.leftEyeRadius) : 0f;
            float sockRadR = analysis.hasEyeCenters ? 2.0f * Mathf.Max(0.005f * lpm, analysis.rightEyeRadius) : 0f;
            float sockSqL = sockRadL * sockRadL;
            float sockSqR = sockRadR * sockRadR;
            Vector3 headRight = analysis.headRight;
            Vector3 headUp = analysis.headUp;
            Vector3 rawEyeL = analysis.cache.rawLeftEyeCenter;
            Vector3 rawEyeR = analysis.cache.rawRightEyeCenter;
            Vector3[] restVerts = analysis.restVerts;
            bool[] isEyeball = analysis.isEyeball;
            float[] eyelidMask = analysis.eyelidMask;
            List<int> frontCapL = null, frontCapR = null;
            if (analysis.hasEyeCenters && analysis.eyeballVertexCount > 0)
                BuildRestFrontEyeCaps(analysis, out frontCapL, out frontCapR);

            bool hasNormalMods = false;
            bool hasNormalEyeMods = false;
            bool hasTriturboMods = false;
            bool hasTriturboEyeMods = false;
            Vector3 eyeScaleDeltaL = Vector3.zero, eyeScaleDeltaR = Vector3.zero;
            Vector3 tritEyeScaleDeltaL = Vector3.zero, tritEyeScaleDeltaR = Vector3.zero;
            for (int i = 0; i < analysis.modifiers.Count; i++)
            {
                ShapeEntryInfo m = analysis.modifiers[i];
                if (m.index < 0 || m.index >= src.blendShapeCount) continue;
                if (Mathf.Approximately(m.sceneWeight, 0f)) continue;

                int fc = src.GetBlendShapeFrameCount(m.index);
                if (fc <= 0) continue;

                if (m.isHideOrRetract && !m.modifierForced)
                {
                    SampleBlendShapeAtWeight(src, m.index, m.sceneWeight, tmpVA, tmpNA, tmpTA, tmpVB, tmpNB, tmpTB);
                    sampledSceneShapes[m.index] = true;
                    for (int v = 0; v < vCount; v++)
                    {
                        Vector3 dv = tmpVA[v];
                        allSceneDispV[v] += dv;
                        if (dv.sqrMagnitude > hideMoveSq) sceneFrozenVert[v] = true;
                    }
                    continue;
                }
                if (!m.effectiveModifier) continue;

                bool addEye = comp.fixEyes && (m.autoEyeModifier || m.modifierForced);
                bool addMouth = comp.fixMouth && (m.autoMouthModifier || m.modifierForced);
                if (!addEye && !addMouth) continue;

                SampleBlendShapeAtWeight(src, m.index, m.sceneWeight, tmpVA, tmpNA, tmpTA, tmpVB, tmpNB, tmpTB);
                sampledSceneShapes[m.index] = true;
                result.appliedModifierCount++;

                EyeAffine affL = default(EyeAffine), affR = default(EyeAffine);
                if (addEye && frontCapL != null && frontCapR != null)
                {
                    ComputeCompositeEyeAffine(m, restVerts, tmpVA, frontCapL, frontCapR, rawEyeL, rawEyeR,
                        headRight, headUp, headForward, lpm, toggleMinFwd, out affL, out affR);
                }

                Vector3[] dstEyeV, dstEyeN, dstEyeT;
                Vector3[] dstMouthV, dstMouthN, dstMouthT;
                bool accumulateBake;
                if (m.triturboNonFtOnly)
                {
                    hasTriturboMods = true;
                    if (triturboSceneDispV == null) triturboSceneDispV = new Vector3[vCount];
                    if (addEye)
                    {
                        hasTriturboEyeMods = true;
                        if (affL.valid && affL.hasScale) tritEyeScaleDeltaL += affL.scale - Vector3.one;
                        if (affR.valid && affR.hasScale) tritEyeScaleDeltaR += affR.scale - Vector3.one;
                        if (modTriturboEyeV == null)
                        {
                            modTriturboEyeV = new Vector3[vCount];
                            modTriturboEyeN = new Vector3[vCount];
                            modTriturboEyeT = new Vector3[vCount];
                        }
                    }
                    if (addMouth && modTriturboMouthV == null)
                    {
                        modTriturboMouthV = new Vector3[vCount];
                        modTriturboMouthN = new Vector3[vCount];
                        modTriturboMouthT = new Vector3[vCount];
                    }
                    dstEyeV = modTriturboEyeV; dstEyeN = modTriturboEyeN; dstEyeT = modTriturboEyeT;
                    dstMouthV = modTriturboMouthV; dstMouthN = modTriturboMouthN; dstMouthT = modTriturboMouthT;
                    accumulateBake = false;
                }
                else
                {
                    hasNormalMods = true;
                    if (addEye)
                    {
                        hasNormalEyeMods = true;
                        if (affL.valid && affL.hasScale) eyeScaleDeltaL += affL.scale - Vector3.one;
                        if (affR.valid && affR.hasScale) eyeScaleDeltaR += affR.scale - Vector3.one;
                    }
                    if (comp.applyMode == MacaronFaceFix.ApplyMode.BakeBase) result.weightsToZero.Add(m.index);
                    dstEyeV = modEyeV; dstEyeN = modEyeN; dstEyeT = modEyeT;
                    dstMouthV = modMouthV; dstMouthN = modMouthN; dstMouthT = modMouthT;
                    accumulateBake = true;
                }

                bool decoupleEyeShift = addEye && (affL.valid || affR.valid);
                int skinCompId = analysis.faceSkinComponent;
                int[] vToWeld = analysis.vertexToWeld;
                int[] weldCompIds = analysis.weldComponentId;
                bool hasSkinComp = skinCompId >= 0 && vToWeld != null && weldCompIds != null;

                for (int v = 0; v < vCount; v++)
                {
                    Vector3 dv = tmpVA[v];
                    Vector3 dn = tmpNA[v];
                    Vector3 dt = tmpTA[v];
                    allSceneDispV[v] += dv;
                    if (m.triturboNonFtOnly) triturboSceneDispV[v] += dv;
                    if (accumulateBake) { bakeAllV[v] += dv; bakeAllN[v] += dn; bakeAllT[v] += dt; }

                    Vector3 eyeDv = dv;
                    bool appliedEyeShift = false;
                    if (addEye && decoupleEyeShift && !isEyeball[v] && dv.sqrMagnitude > eyeMinMoveSq)
                    {
                        Vector3 rv = restVerts[v];
                        float dL2 = Vector3.SqrMagnitude(rv - rawEyeL);
                        float dR2 = Vector3.SqrMagnitude(rv - rawEyeR);
                        bool isLeft = dL2 <= dR2;
                        EyeAffine aff = isLeft ? affL : affR;
                        if (aff.valid)
                        {
                            float distSq = isLeft ? dL2 : dR2;
                            if (aff.hasScale)
                            {
                                float affRad = 4.0f * Mathf.Max(0.012f * lpm, isLeft ? analysis.leftEyeRadius : analysis.rightEyeRadius);
                                if (eyelidMask[v] > 0.02f || !analysis.hasEyeCenters || distSq <= affRad * affRad)
                                {
                                    Vector3 p = rv - (isLeft ? rawEyeL : rawEyeR);
                                    float pR = Vector3.Dot(p, headRight), pU = Vector3.Dot(p, headUp), pF = Vector3.Dot(p, headForward);
                                    float predR = (aff.scale.x - 1f) * pR + aff.trans.x;
                                    float predU = (aff.scale.y - 1f) * pU + aff.trans.y;
                                    float predF = (aff.scale.z - 1f) * pF + aff.trans.z;
                                    float dR = SubtractAffineAxis(Vector3.Dot(dv, headRight), predR);
                                    float dU = SubtractAffineAxis(Vector3.Dot(dv, headUp), predU);
                                    float dF = SubtractAffineAxis(Vector3.Dot(dv, headForward), predF);
                                    eyeDv = headRight * dR + headUp * dU + headForward * dF;
                                    appliedEyeShift = true;
                                }
                            }
                            else
                            {
                                bool inEyeRegion = eyelidMask[v] > 0.05f || !analysis.hasEyeCenters || (isLeft ? distSq <= sockSqL : distSq <= sockSqR);
                                if (inEyeRegion)
                                {
                                    eyeDv -= aff.shift;
                                    appliedEyeShift = true;
                                }
                                else
                                {
                                    float outerRad = 3.0f * Mathf.Max(0.005f * lpm, isLeft ? analysis.leftEyeRadius : analysis.rightEyeRadius);
                                    if (distSq <= outerRad * outerRad)
                                    {
                                        float dR = SubtractAffineAxis(Vector3.Dot(dv, headRight), Vector3.Dot(aff.shift, headRight));
                                        float dU = SubtractAffineAxis(Vector3.Dot(dv, headUp), Vector3.Dot(aff.shift, headUp));
                                        float dF = SubtractAffineAxis(Vector3.Dot(dv, headForward), Vector3.Dot(aff.shift, headForward));
                                        eyeDv = headRight * dR + headUp * dU + headForward * dF;
                                        appliedEyeShift = true;
                                    }
                                }
                            }
                        }
                    }

                    // Per-vertex visibility-toggle guard: keep open/bake pose exact, never invert hidden/popped detached sub-meshes into targets.
                    // Continuous HeadSkin can legally exceed 8mm under large lip pouts/mouth shapes; only treat deep-into-skull skin retractions as hidden.
                    Vector3 toggleVec = appliedEyeShift ? eyeDv : dv;
                    bool isFaceSkin = hasSkinComp && weldCompIds[vToWeld[v]] == skinCompId;
                    if (isFaceSkin)
                    {
                        float deepRetract = 3.5f * toggleMinFwd;
                        if (Vector3.Dot(toggleVec, headForward) < -deepRetract && IsVertexVisibilityToggle(toggleVec, headForward, deepRetract))
                            continue;
                    }
                    else if (IsVertexVisibilityToggle(toggleVec, headForward, toggleMinFwd))
                    {
                        continue;
                    }

                    if (addEye)
                    {
                        rawEyeModMag[v] += dv.magnitude;
                        dstEyeV[v] += eyeDv; dstEyeN[v] += dn; dstEyeT[v] += dt;
                    }
                    if (addMouth)
                    {
                        dstMouthV[v] += dv; dstMouthN[v] += dn; dstMouthT[v] += dt;
                    }
                }
            }

            // Fast path: 0 active modifiers -> skip Mesh clone/rebuild completely
            if (!hasNormalMods && !hasTriturboMods) return result;

            for (int s = 0; s < sceneLimit; s++)
            {
                if (sampledSceneShapes[s]) continue;
                float w = weightOverrides != null ? weightOverrides[s] : smr.GetBlendShapeWeight(s);
                if (Mathf.Abs(w) <= 0.01f) continue;
                if (src.GetBlendShapeFrameCount(s) <= 0) continue;
                SampleBlendShapeAtWeight(src, s, w, tmpVA, tmpNA, tmpTA, tmpVB, tmpNB, tmpTB);
                for (int v = 0; v < vCount; v++) allSceneDispV[v] += tmpVA[v];
            }

            Mesh dst = Object.Instantiate(src);
            dst.name = src.name + "_FaceFix";
            dst.ClearBlendShapes();

            Vector3[] baseVerts = dst.vertices;
            Vector3[] baseNormals = dst.normals;
            Vector4[] baseTangents = dst.tangents;
            bool hasNormals = baseNormals != null && baseNormals.Length == vCount;
            bool hasTangents = baseTangents != null && baseTangents.Length == vCount;
            bool bakedBase = comp.applyMode == MacaronFaceFix.ApplyMode.BakeBase;

            if (bakedBase)
            {
                for (int v = 0; v < vCount; v++)
                {
                    baseVerts[v] += bakeAllV[v];
                    if (hasNormals)
                    {
                        Vector3 n = baseNormals[v] + bakeAllN[v];
                        if (n.sqrMagnitude > 1e-8f) baseNormals[v] = n.normalized;
                    }
                    if (hasTangents)
                    {
                        Vector3 t = new Vector3(baseTangents[v].x, baseTangents[v].y, baseTangents[v].z) + bakeAllT[v];
                        if (t.sqrMagnitude > 1e-8f)
                        {
                            if (hasNormals) t = t - Vector3.Dot(t, baseNormals[v]) * baseNormals[v];
                            if (t.sqrMagnitude > 1e-8f)
                            {
                                t.Normalize();
                                baseTangents[v] = new Vector4(t.x, t.y, t.z, baseTangents[v].w);
                            }
                        }
                    }
                }
                dst.vertices = baseVerts;
                if (hasNormals) dst.normals = baseNormals;
                if (hasTangents) dst.tangents = baseTangents;
            }

            // Fit eyeball spheres at the actual deformed open pose (using all active scene keys, ignoring retracted highlights/pupils).
            EyeSpheres openEyes = new EyeSpheres
            {
                leftCenter = analysis.leftEyeCenter,
                rightCenter = analysis.rightEyeCenter,
                leftRadius = analysis.leftEyeRadius,
                rightRadius = analysis.rightEyeRadius,
            };
            if (analysis.hasEyeCenters && analysis.eyeballVertexCount > 0)
            {
                FaceFixAnalyzer.FitEyeSpheres(analysis.restVerts, allSceneDispV,
                    analysis.cache.rawLeftEyeCenter, analysis.cache.rawRightEyeCenter, analysis.isEyeball,
                    analysis.headRight, analysis.headUp, analysis.headForward, analysis.localUnitsPerMeter,
                    out openEyes.leftCenter, out openEyes.leftRadius, out openEyes.rightCenter, out openEyes.rightRadius);
            }

            MarkSceneCollapsedAndRetractedVerts(src, analysis, allSceneDispV, frontCapL, frontCapR, headForward, toggleMinFwd, sceneFrozenVert);
            for (int v = 0; v < vCount; v++)
            {
                if (!sceneFrozenVert[v]) continue;
                modEyeV[v] = Vector3.zero; modEyeN[v] = Vector3.zero; modEyeT[v] = Vector3.zero;
                modMouthV[v] = Vector3.zero; modMouthN[v] = Vector3.zero; modMouthT[v] = Vector3.zero;
                if (modTriturboEyeV != null) { modTriturboEyeV[v] = Vector3.zero; modTriturboEyeN[v] = Vector3.zero; modTriturboEyeT[v] = Vector3.zero; }
                if (modTriturboMouthV != null) { modTriturboMouthV[v] = Vector3.zero; modTriturboMouthN[v] = Vector3.zero; modTriturboMouthT[v] = Vector3.zero; }
                rawEyeModMag[v] = 0f;
            }

            bool hasOverlayCache = analysis.faceSkinComponent >= 0
                && analysis.faceSkinTriangles != null && analysis.faceSkinTriangles.Length >= 3
                && analysis.faceOverlayVerts != null && analysis.faceOverlayVerts.Length > 0;
            FaceSkinGrid restSkinGrid = null, fixSkinGrid = null;
            Vector3[] restClosedBuf = null, fixClosedBuf = null;
            bool[] ovEligible = null;
            float[] ovDesiredClr = null;
            float[] ovFixClr = null;
            bool[] ovIsCandidate = null;
            bool[] skinVertDirty = null;
            List<int> activeOvVerts = null;
            Vector3[] ovExtraPush = null;
            List<int> ovExtraTouched = null;
            Vector3[] ovTotalPush = null;
            bool[] ovWasPushed = null;
            List<int> ovPushedVerts = null;
            int[] ovWeldVisited = null;
            int ovWeldStamp = 0;
            float[] openSkinClr = null, ftOpenSkinClr = null;
            int[] restOpenHitTri = null;
            Vector3[] restOpenHitBary = null;
            float[] restOpenClr = null;
            if (hasOverlayCache)
            {
                restSkinGrid = new FaceSkinGrid(analysis.faceSkinTriangles, analysis.faceSkinTriFlip, vCount, headRight, headUp, headForward, lpm);
                fixSkinGrid = new FaceSkinGrid(analysis.faceSkinTriangles, analysis.faceSkinTriFlip, vCount, headRight, headUp, headForward, lpm);
                restClosedBuf = new Vector3[vCount];
                fixClosedBuf = new Vector3[vCount];
                ovEligible = new bool[vCount];
                ovDesiredClr = new float[vCount];
                ovFixClr = new float[vCount];
                ovIsCandidate = new bool[vCount];
                skinVertDirty = new bool[vCount];
                activeOvVerts = new List<int>(256);
                ovExtraPush = new Vector3[vCount];
                ovExtraTouched = new List<int>(128);
                ovTotalPush = new Vector3[vCount];
                ovWasPushed = new bool[vCount];
                ovPushedVerts = new List<int>(128);
                ovWeldVisited = new int[analysis.weldedCount];
                openSkinClr = new float[vCount];
                restOpenHitTri = new int[vCount];
                restOpenHitBary = new Vector3[vCount];
                restOpenClr = new float[vCount];
                for (int i = 0; i < vCount; i++)
                {
                    restOpenHitTri[i] = -1;
                    openSkinClr[i] = float.NaN;
                }

                restSkinGrid.Rebuild(restVerts);
                int[] ovVerts = analysis.faceOverlayVerts;
                for (int i = 0; i < ovVerts.Length; i++)
                {
                    int v = ovVerts[i];
                    if (restSkinGrid.TryQueryClearance(restVerts[v], restVerts, 0.0025f * lpm, out float clr, out _, out int hitTri, out Vector3 hitBary))
                    {
                        restOpenHitTri[v] = hitTri;
                        restOpenHitBary[v] = hitBary;
                        restOpenClr[v] = clr;
                    }
                }
                ComputeOpenOverlayClearance(analysis, allSceneDispV, fixSkinGrid, fixClosedBuf, openSkinClr);
            }

            Vector3[] ftSceneDispV = null;
            EyeSpheres ftOpenEyes = openEyes;
            bool ftEyesComputed = false;

            var targetByIndex = new Dictionary<int, ShapeEntryInfo>(analysis.targets.Count);
            for (int i = 0; i < analysis.targets.Count; i++)
            {
                ShapeEntryInfo t = analysis.targets[i];
                if (t.effectiveTarget) targetByIndex[t.index] = t;
            }

            var softMask = new float[vCount];
            var weldMaskA = new float[analysis.weldedCount];
            var weldMaskB = new float[analysis.weldedCount];
            var baseWeldMask = new float[analysis.weldedCount];
            var extRingDist = new int[analysis.weldedCount];
            var mouthWeldFlags = new bool[analysis.weldedCount];
            var extQueue = new Queue<int>();

            int shapeCount = src.blendShapeCount;
            for (int s = 0; s < shapeCount; s++)
            {
                string sName = src.GetBlendShapeName(s);
                int fc = src.GetBlendShapeFrameCount(s);
                bool isTarget = targetByIndex.TryGetValue(s, out ShapeEntryInfo tInfo);

                if (!isTarget || fc == 0)
                {
                    for (int f = 0; f < fc; f++)
                    {
                        src.GetBlendShapeFrameVertices(s, f, tmpVA, tmpNA, tmpTA);
                        dst.AddBlendShapeFrame(sName, src.GetBlendShapeFrameWeight(s, f), tmpVA, tmpNA, tmpTA);
                    }
                    continue;
                }

                bool isFtTarget = tInfo.isStandardFtShape || tInfo.isNativeFtShape;
                bool applyTriturbo = hasTriturboMods && !isFtTarget;
                if (!applyTriturbo && !hasNormalMods)
                {
                    for (int f = 0; f < fc; f++)
                    {
                        src.GetBlendShapeFrameVertices(s, f, tmpVA, tmpNA, tmpTA);
                        dst.AddBlendShapeFrame(sName, src.GetBlendShapeFrameWeight(s, f), tmpVA, tmpNA, tmpTA);
                    }
                    continue;
                }

                bool useEye = comp.fixEyes && ((tInfo.side & TargetSide.Both) != 0 || tInfo.eyeConfidence >= TargetConfidence.Borderline || (tInfo.targetForced && !comp.fixMouth));
                bool useMouth = comp.fixMouth && ((tInfo.side & TargetSide.Mouth) != 0 || tInfo.mouthConfidence >= TargetConfidence.Borderline);
                if (!useEye && !useMouth)
                {
                    useEye = comp.fixEyes;
                    useMouth = comp.fixMouth;
                }

                src.GetBlendShapeFrameVertices(s, fc - 1, tmpVB, tmpNB, tmpTB);
                float maxTargetMag = 0f;
                for (int v = 0; v < vCount; v++)
                {
                    if (useEye && analysis.isEyeball[v]) continue;
                    float m = tmpVB[v].magnitude;
                    if (m > maxTargetMag) maxTargetMag = m;
                }

                if (maxTargetMag <= 1e-6f * analysis.localUnitsPerMeter)
                {
                    for (int f = 0; f < fc; f++)
                    {
                        src.GetBlendShapeFrameVertices(s, f, tmpVA, tmpNA, tmpTA);
                        dst.AddBlendShapeFrame(sName, src.GetBlendShapeFrameWeight(s, f), tmpVA, tmpNA, tmpTA);
                    }
                    continue;
                }

                bool hasActiveEyeMod = hasNormalEyeMods || (applyTriturbo && hasTriturboEyeMods);
                Vector3[] activeTritEyeV = applyTriturbo ? modTriturboEyeV : null;
                Vector3[] activeTritMouthV = applyTriturbo ? modTriturboMouthV : null;
                float[] activeOpenSkinClr = (!applyTriturbo && triturboSceneDispV != null) ? ftOpenSkinClr : openSkinClr;
                if (!applyTriturbo && triturboSceneDispV != null && !ftEyesComputed)
                {
                    ftSceneDispV = new Vector3[vCount];
                    for (int v = 0; v < vCount; v++) ftSceneDispV[v] = allSceneDispV[v] - triturboSceneDispV[v];
                    if (analysis.hasEyeCenters && analysis.eyeballVertexCount > 0)
                    {
                        FaceFixAnalyzer.FitEyeSpheres(analysis.restVerts, ftSceneDispV,
                            analysis.cache.rawLeftEyeCenter, analysis.cache.rawRightEyeCenter, analysis.isEyeball,
                            analysis.headRight, analysis.headUp, analysis.headForward, analysis.localUnitsPerMeter,
                            out ftOpenEyes.leftCenter, out ftOpenEyes.leftRadius, out ftOpenEyes.rightCenter, out ftOpenEyes.rightRadius);
                    }
                    if (hasOverlayCache)
                    {
                        ftOpenSkinClr = new float[vCount];
                        for (int i = 0; i < vCount; i++) ftOpenSkinClr[i] = float.NaN;
                        ComputeOpenOverlayClearance(analysis, ftSceneDispV, fixSkinGrid, fixClosedBuf, ftOpenSkinClr);
                        activeOpenSkinClr = ftOpenSkinClr;
                    }
                    ftEyesComputed = true;
                }

                BuildPerVertexSoftMask(tmpVB, maxTargetMag, comp, analysis, useEye, useMouth, tInfo,
                    hasActiveEyeMod, modEyeV, activeTritEyeV, modMouthV, activeTritMouthV,
                    rawEyeModMag, sceneFrozenVert,
                    hasOverlayCache, restOpenHitTri, restOpenHitBary, restOpenClr, activeOpenSkinClr,
                    weldMaskA, weldMaskB, baseWeldMask, extRingDist, mouthWeldFlags, extQueue, softMask);

                float maxFrameW = src.GetBlendShapeFrameWeight(s, fc - 1);
                if (Mathf.Abs(maxFrameW) <= 1e-4f) maxFrameW = 100f;
                Vector3 totScaleDeltaL = eyeScaleDeltaL + (applyTriturbo ? tritEyeScaleDeltaL : Vector3.zero);
                Vector3 totScaleDeltaR = eyeScaleDeltaR + (applyTriturbo ? tritEyeScaleDeltaR : Vector3.zero);
                Vector3 targetScaleL = new Vector3(
                    Mathf.Clamp(1f + totScaleDeltaL.x, 0.50f, 1.65f),
                    Mathf.Clamp(1f + totScaleDeltaL.y, 0.50f, 1.65f),
                    Mathf.Clamp(1f + totScaleDeltaL.z, 0.50f, 1.65f));
                Vector3 targetScaleR = new Vector3(
                    Mathf.Clamp(1f + totScaleDeltaR.x, 0.50f, 1.65f),
                    Mathf.Clamp(1f + totScaleDeltaR.y, 0.50f, 1.65f),
                    Mathf.Clamp(1f + totScaleDeltaR.z, 0.50f, 1.65f));
                bool hasTargetScale = useEye && analysis.hasEyeCenters
                    && ((targetScaleL - Vector3.one).sqrMagnitude > 1e-6f || (targetScaleR - Vector3.one).sqrMagnitude > 1e-6f);

                for (int f = 0; f < fc; f++)
                {
                    float fw = src.GetBlendShapeFrameWeight(s, f);
                    float fScale = Mathf.Max(0f, fw / maxFrameW);
                    src.GetBlendShapeFrameVertices(s, f, tmpVA, tmpNA, tmpTA);
                    bool runGuard = useEye && comp.eyeballPenetrationGuard && analysis.hasEyeCenters && fScale > 0.25f;
                    bool runOverlayPass = hasOverlayCache && fScale > 0.25f;
                    if (runGuard || runOverlayPass) Array.Copy(tmpVA, tmpVB, vCount);

                    for (int v = 0; v < vCount; v++)
                    {
                        float m = softMask[v];
                        if (m <= 1e-5f) continue;

                        float mouthComboW = 0f;
                        Vector3 compV, compN, compT;
                        if (useEye && !useMouth)
                        {
                            compV = modEyeV[v]; compN = modEyeN[v]; compT = modEyeT[v];
                            if (applyTriturbo && modTriturboEyeV != null)
                            {
                                compV += modTriturboEyeV[v]; compN += modTriturboEyeN[v]; compT += modTriturboEyeT[v];
                            }
                        }
                        else if (useMouth && !useEye)
                        {
                            mouthComboW = 1f;
                            compV = modMouthV[v]; compN = modMouthN[v]; compT = modMouthT[v];
                            if (applyTriturbo && modTriturboMouthV != null)
                            {
                                compV += modTriturboMouthV[v]; compN += modTriturboMouthN[v]; compT += modTriturboMouthT[v];
                            }
                        }
                        else
                        {
                            mouthComboW = EvalMouthComboWeight(v, analysis, modEyeV, activeTritEyeV, modMouthV, activeTritMouthV);
                            if (mouthComboW >= 1f - 1e-4f)
                            {
                                mouthComboW = 1f;
                                compV = modMouthV[v]; compN = modMouthN[v]; compT = modMouthT[v];
                                if (applyTriturbo && modTriturboMouthV != null)
                                {
                                    compV += modTriturboMouthV[v]; compN += modTriturboMouthN[v]; compT += modTriturboMouthT[v];
                                }
                            }
                            else if (mouthComboW <= 1e-4f)
                            {
                                mouthComboW = 0f;
                                compV = modEyeV[v]; compN = modEyeN[v]; compT = modEyeT[v];
                                if (applyTriturbo && modTriturboEyeV != null)
                                {
                                    compV += modTriturboEyeV[v]; compN += modTriturboEyeN[v]; compT += modTriturboEyeT[v];
                                }
                            }
                            else
                            {
                                Vector3 eyeCV = modEyeV[v], eyeCN = modEyeN[v], eyeCT = modEyeT[v];
                                if (applyTriturbo && modTriturboEyeV != null)
                                {
                                    eyeCV += modTriturboEyeV[v]; eyeCN += modTriturboEyeN[v]; eyeCT += modTriturboEyeT[v];
                                }
                                Vector3 mouthCV = modMouthV[v], mouthCN = modMouthN[v], mouthCT = modMouthT[v];
                                if (applyTriturbo && modTriturboMouthV != null)
                                {
                                    mouthCV += modTriturboMouthV[v]; mouthCN += modTriturboMouthN[v]; mouthCT += modTriturboMouthT[v];
                                }
                                compV = Vector3.Lerp(eyeCV, mouthCV, mouthComboW);
                                compN = Vector3.Lerp(eyeCN, mouthCN, mouthComboW);
                                compT = Vector3.Lerp(eyeCT, mouthCT, mouthComboW);
                            }
                        }

                        if (hasTargetScale && mouthComboW < 1f - 1e-4f)
                        {
                            bool isLeft = Vector3.SqrMagnitude(restVerts[v] - rawEyeL) <= Vector3.SqrMagnitude(restVerts[v] - rawEyeR);
                            Vector3 effS = Vector3.Lerp(Vector3.one, isLeft ? targetScaleL : targetScaleR, m * (1f - mouthComboW));
                            tmpVA[v] = ScaleInHeadBasis(tmpVA[v], effS, headRight, headUp, headForward);
                        }

                        float k = m * fScale;
                        tmpVA[v] -= compV * k;
                        tmpNA[v] -= compN * k;
                        tmpTA[v] -= compT * k;
                    }

                    Vector3[] guardSceneDispV = (!applyTriturbo && ftSceneDispV != null) ? ftSceneDispV : allSceneDispV;
                    if (runGuard)
                    {
                        EyeSpheres guardOpenEyes = (!applyTriturbo && ftSceneDispV != null) ? ftOpenEyes : openEyes;
                        EyeSpheres closedEyes = ComputeTargetShiftedEyes(guardOpenEyes, tmpVA, guardSceneDispV, frontCapL, frontCapR, sceneFrozenVert, analysis);
                        EyeSpheres restClosedEyes = new EyeSpheres
                        {
                            leftCenter = analysis.leftEyeCenter + (closedEyes.leftCenter - guardOpenEyes.leftCenter),
                            rightCenter = analysis.rightEyeCenter + (closedEyes.rightCenter - guardOpenEyes.rightCenter),
                            leftRadius = analysis.leftEyeRadius,
                            rightRadius = analysis.rightEyeRadius,
                        };
                        ApplyEyeballPenetrationGuard(baseVerts, guardSceneDispV, bakeAllV, bakedBase, tmpVA, tmpVB, softMask, sceneFrozenVert, comp.eyeballMargin, analysis, guardOpenEyes, closedEyes, restClosedEyes);
                    }

                    if (runOverlayPass)
                    {
                        float ovRetractThresh = analysis.hasEyeCenters
                            ? 0.55f * Mathf.Max(analysis.leftEyeRadius, analysis.rightEyeRadius)
                            : (0.008f * lpm);
                        PreserveOverlaySheetClearance(analysis, guardSceneDispV, tmpVA, tmpVB, sceneFrozenVert, activeOpenSkinClr, restOpenHitTri,
                            ovRetractThresh, restSkinGrid, fixSkinGrid, restClosedBuf, fixClosedBuf,
                            ovEligible, ovDesiredClr, ovFixClr, ovIsCandidate, skinVertDirty, activeOvVerts,
                            ovExtraPush, ovExtraTouched, ovTotalPush, ovWasPushed, ovPushedVerts, ovWeldVisited, ref ovWeldStamp);
                    }

                    dst.AddBlendShapeFrame(sName, fw, tmpVA, tmpNA, tmpTA);
                }
            }

            dst.RecalculateBounds();
            result.mesh = dst;
            return result;
        }

        /// <summary>
        /// Evaluates a BlendShape at an arbitrary weight (matching Unity's piecewise-linear
        /// multi-frame interpolation, plus linear extrapolation outside frame bounds).
        /// Output is written into outV/outN/outT.
        /// </summary>
        static void SampleBlendShapeAtWeight(Mesh mesh, int shapeIndex, float weight,
            Vector3[] outV, Vector3[] outN, Vector3[] outT,
            Vector3[] scratchV, Vector3[] scratchN, Vector3[] scratchT)
        {
            int fc = mesh.GetBlendShapeFrameCount(shapeIndex);
            int n = outV.Length;
            if (fc <= 0)
            {
                Array.Clear(outV, 0, n);
                Array.Clear(outN, 0, n);
                Array.Clear(outT, 0, n);
                return;
            }

            if (fc == 1)
            {
                float w0 = mesh.GetBlendShapeFrameWeight(shapeIndex, 0);
                float k = Mathf.Abs(w0) > 1e-4f ? (weight / w0) : (weight * 0.01f);
                mesh.GetBlendShapeFrameVertices(shapeIndex, 0, outV, outN, outT);
                if (!Mathf.Approximately(k, 1f))
                {
                    for (int v = 0; v < n; v++)
                    {
                        outV[v] *= k;
                        outN[v] *= k;
                        outT[v] *= k;
                    }
                }
                return;
            }

            float firstW = mesh.GetBlendShapeFrameWeight(shapeIndex, 0);
            if (weight <= firstW)
            {
                float k = Mathf.Abs(firstW) > 1e-4f ? (weight / firstW) : 0f;
                mesh.GetBlendShapeFrameVertices(shapeIndex, 0, outV, outN, outT);
                if (!Mathf.Approximately(k, 1f))
                {
                    for (int v = 0; v < n; v++)
                    {
                        outV[v] *= k;
                        outN[v] *= k;
                        outT[v] *= k;
                    }
                }
                return;
            }

            for (int f = 0; f < fc - 1; f++)
            {
                float wa = mesh.GetBlendShapeFrameWeight(shapeIndex, f);
                float wb = mesh.GetBlendShapeFrameWeight(shapeIndex, f + 1);
                if (weight <= wb || f == fc - 2)
                {
                    float span = wb - wa;
                    float t = Mathf.Abs(span) > 1e-4f ? (weight - wa) / span : 1f;
                    mesh.GetBlendShapeFrameVertices(shapeIndex, f, outV, outN, outT);
                    mesh.GetBlendShapeFrameVertices(shapeIndex, f + 1, scratchV, scratchN, scratchT);
                    for (int v = 0; v < n; v++)
                    {
                        outV[v] = Vector3.LerpUnclamped(outV[v], scratchV[v], t);
                        outN[v] = Vector3.LerpUnclamped(outN[v], scratchN[v], t);
                        outT[v] = Vector3.LerpUnclamped(outT[v], scratchT[v], t);
                    }
                    return;
                }
            }
        }

        static void MarkSceneCollapsedAndRetractedVerts(Mesh src, FaceFixAnalysis analysis, Vector3[] allSceneDispV,
            List<int> frontCapL, List<int> frontCapR, Vector3 headForward, float toggleMinFwd, bool[] outFrozen)
        {
            int vCount = outFrozen.Length;
            float lpm = analysis.localUnitsPerMeter;
            Vector3[] restVerts = analysis.restVerts;
            var hasNonDegenTri = new bool[vCount];
            var hasLiveSceneTri = new bool[vCount];
            float minBaseArea = 1e-10f * lpm * lpm;
            const float CollapseAreaRatio = 0.02f;

            int[] cachedTris = analysis.triangles;
            float[] cachedAreas = analysis.restTriAreas;
            if (cachedTris != null && cachedAreas != null && src == analysis.mesh && cachedTris.Length == cachedAreas.Length * 3)
            {
                int triCount = cachedAreas.Length;
                for (int t = 0; t < triCount; t++)
                {
                    int b = t * 3;
                    EvalSceneTriCollapse(cachedTris[b], cachedTris[b + 1], cachedTris[b + 2], cachedAreas[t],
                        minBaseArea, CollapseAreaRatio, restVerts, allSceneDispV, hasNonDegenTri, hasLiveSceneTri);
                }
            }
            else
            {
                int subCount = src.subMeshCount;
                for (int sub = 0; sub < subCount; sub++)
                {
                    int[] tris = src.GetTriangles(sub);
                    for (int t = 0; t + 2 < tris.Length; t += 3)
                    {
                        int i0 = tris[t], i1 = tris[t + 1], i2 = tris[t + 2];
                        float baseArea = 0.5f * Vector3.Cross(restVerts[i1] - restVerts[i0], restVerts[i2] - restVerts[i0]).magnitude;
                        EvalSceneTriCollapse(i0, i1, i2, baseArea,
                            minBaseArea, CollapseAreaRatio, restVerts, allSceneDispV, hasNonDegenTri, hasLiveSceneTri);
                    }
                }
            }

            Vector3 rawL = analysis.cache.rawLeftEyeCenter;
            Vector3 rawR = analysis.cache.rawRightEyeCenter;
            float capHideThresh = -0.5f * toggleMinFwd;
            Vector3 shiftL = (analysis.hasEyeCenters && frontCapL != null)
                ? ComputeCapMedianShift(frontCapL, allSceneDispV, allSceneDispV, outFrozen, headForward, capHideThresh)
                : Vector3.zero;
            Vector3 shiftR = (analysis.hasEyeCenters && frontCapR != null)
                ? ComputeCapMedianShift(frontCapR, allSceneDispV, allSceneDispV, outFrozen, headForward, capHideThresh)
                : Vector3.zero;
            bool[] isEyeball = analysis.isEyeball;
            float minMoveSq = (1e-4f * lpm) * (1e-4f * lpm);
            int skinCompId = analysis.faceSkinComponent;
            int[] vToWeld = analysis.vertexToWeld;
            int[] weldCompIds = analysis.weldComponentId;
            bool hasSkinComp = skinCompId >= 0 && vToWeld != null && weldCompIds != null;

            for (int v = 0; v < vCount; v++)
            {
                if (hasNonDegenTri[v] && !hasLiveSceneTri[v])
                {
                    outFrozen[v] = true;
                    continue;
                }
                if (outFrozen[v] || isEyeball[v]) continue;
                if (allSceneDispV[v].sqrMagnitude <= minMoveSq) continue;
                if (Vector3.Dot(allSceneDispV[v], headForward) >= capHideThresh) continue;

                Vector3 refShift = Vector3.zero;
                if (analysis.hasEyeCenters)
                {
                    bool isLeft = Vector3.SqrMagnitude(restVerts[v] - rawL) <= Vector3.SqrMagnitude(restVerts[v] - rawR);
                    refShift = isLeft ? shiftL : shiftR;
                }
                Vector3 relDisp = allSceneDispV[v] - refShift;
                bool isFaceSkin = hasSkinComp && weldCompIds[vToWeld[v]] == skinCompId;
                float vertToggleThresh = isFaceSkin ? (3.5f * toggleMinFwd) : toggleMinFwd;
                if (Vector3.Dot(relDisp, headForward) < -vertToggleThresh && IsVertexVisibilityToggle(relDisp, headForward, vertToggleThresh))
                    outFrozen[v] = true;
            }
        }

        static void EvalSceneTriCollapse(int i0, int i1, int i2, float baseArea, float minBaseArea, float collapseRatio,
            Vector3[] restVerts, Vector3[] allSceneDispV, bool[] hasNonDegenTri, bool[] hasLiveSceneTri)
        {
            if (baseArea <= minBaseArea) return;
            hasNonDegenTri[i0] = true;
            hasNonDegenTri[i1] = true;
            hasNonDegenTri[i2] = true;

            Vector3 s0 = restVerts[i0] + allSceneDispV[i0];
            Vector3 s1 = restVerts[i1] + allSceneDispV[i1];
            Vector3 s2 = restVerts[i2] + allSceneDispV[i2];
            float sceneArea = 0.5f * Vector3.Cross(s1 - s0, s2 - s0).magnitude;
            if (sceneArea > collapseRatio * baseArea)
            {
                hasLiveSceneTri[i0] = true;
                hasLiveSceneTri[i1] = true;
                hasLiveSceneTri[i2] = true;
            }
        }

        static bool IsVertexVisibilityToggle(Vector3 dv, Vector3 headForward, float minFwd)
        {
            if (dv.sqrMagnitude <= minFwd * minFwd) return false;
            float absFwd = Mathf.Abs(Vector3.Dot(dv, headForward));
            if (absFwd <= minFwd) return false;
            float mag = dv.magnitude;
            return absFwd > 0.48f * mag || absFwd > 1.8f * minFwd;
        }

        static void BuildRestFrontEyeCaps(FaceFixAnalysis analysis, out List<int> frontCapL, out List<int> frontCapR)
        {
            frontCapL = new List<int>();
            frontCapR = new List<int>();
            Vector3[] restVerts = analysis.restVerts;
            bool[] isEyeball = analysis.isEyeball;
            Vector3 rawL = analysis.cache.rawLeftEyeCenter;
            Vector3 rawR = analysis.cache.rawRightEyeCenter;
            Vector3 headForward = analysis.headForward;
            float lpm = analysis.localUnitsPerMeter;

            var sideL = new List<int>();
            var sideR = new List<int>();
            for (int v = 0; v < restVerts.Length; v++)
            {
                if (!isEyeball[v]) continue;
                bool isLeft = Vector3.SqrMagnitude(restVerts[v] - rawL) <= Vector3.SqrMagnitude(restVerts[v] - rawR);
                if (isLeft) sideL.Add(v);
                else sideR.Add(v);
            }

            CollectSideFrontCap(restVerts, sideL, headForward, lpm, analysis.leftEyeRadius, frontCapL);
            CollectSideFrontCap(restVerts, sideR, headForward, lpm, analysis.rightEyeRadius, frontCapR);
        }

        static void CollectSideFrontCap(Vector3[] restVerts, List<int> sideVerts, Vector3 headForward, float lpm, float radius, List<int> outCap)
        {
            if (sideVerts.Count == 0) return;
            var fwds = new List<float>(sideVerts.Count);
            for (int i = 0; i < sideVerts.Count; i++)
                fwds.Add(Vector3.Dot(restVerts[sideVerts[i]], headForward));
            fwds.Sort();
            float frontFwd = fwds[Mathf.Clamp(Mathf.FloorToInt((fwds.Count - 1) * 0.95f), 0, fwds.Count - 1)];
            float capDepth = Mathf.Min(0.020f * lpm, 0.85f * Mathf.Max(0.008f * lpm, radius));
            float minFwd = frontFwd - capDepth;
            for (int i = 0; i < sideVerts.Count; i++)
            {
                int v = sideVerts[i];
                if (Vector3.Dot(restVerts[v], headForward) >= minFwd) outCap.Add(v);
            }
            if (outCap.Count == 0) outCap.AddRange(sideVerts);
        }

        struct EyeAffine
        {
            public bool valid;
            public bool hasScale;
            public Vector3 scale;
            public Vector3 trans;
            public Vector3 shift;
        }

        static float SubtractAffineAxis(float d, float pred)
        {
            if (pred > 0f && d > 0f) return d - Mathf.Min(d, pred);
            if (pred < 0f && d < 0f) return d - Mathf.Max(d, pred);
            return d;
        }

        static Vector3 ScaleInHeadBasis(Vector3 d, Vector3 scale, Vector3 headRight, Vector3 headUp, Vector3 headForward)
        {
            return headRight * (Vector3.Dot(d, headRight) * scale.x)
                + headUp * (Vector3.Dot(d, headUp) * scale.y)
                + headForward * (Vector3.Dot(d, headForward) * scale.z);
        }

        static float FitScaleAxis(double sumP, double sumD, double sumP2, double sumPD, int count, float varMin, out float trans)
        {
            double invN = 1.0 / count;
            double mx = sumP * invN;
            double my = sumD * invN;
            double varx = sumP2 * invN - mx * mx;
            double cov = sumPD * invN - mx * my;
            double slope = varx > varMin ? Mathf.Clamp((float)(cov / varx), -0.55f, 0.85f) : 0.0;
            trans = (float)(my - slope * mx);
            return (float)(1.0 + slope);
        }

        static void ComputeCompositeEyeAffine(ShapeEntryInfo m, Vector3[] restVerts, Vector3[] dispV,
            List<int> frontCapL, List<int> frontCapR, Vector3 pivotL, Vector3 pivotR,
            Vector3 headRight, Vector3 headUp, Vector3 headForward, float lpm, float toggleMinFwd,
            out EyeAffine affL, out EyeAffine affR)
        {
            affL = default(EyeAffine);
            affR = default(EyeAffine);

            // Never decouple genuine blink-like eyelid closure shapes.
            float signedBlinkCos = m.sceneWeight >= 0f
                ? Mathf.Max(m.cosL, m.cosR)
                : Mathf.Max(-m.cosL, -m.cosR);
            if (signedBlinkCos >= 0.75f) return;

            EvalSideEyeAffine(restVerts, dispV, frontCapL, pivotL, headRight, headUp, headForward, lpm, toggleMinFwd, out affL);
            EvalSideEyeAffine(restVerts, dispV, frontCapR, pivotR, headRight, headUp, headForward, lpm, toggleMinFwd, out affR);
        }

        static void EvalSideEyeAffine(Vector3[] restVerts, Vector3[] dispV, List<int> frontCap, Vector3 pivot,
            Vector3 headRight, Vector3 headUp, Vector3 headForward, float lpm, float toggleMinFwd, out EyeAffine aff)
        {
            aff = default(EyeAffine);
            if (frontCap == null || frontCap.Count < 8) return;

            float minMoveSq = (1e-4f * lpm) * (1e-4f * lpm);
            int nonToggleCount = 0;
            int activeCount = 0;
            Vector3 sum = Vector3.zero;
            double sumPR = 0, sumDR = 0, sumP2R = 0, sumPDR = 0;
            double sumPU = 0, sumDU = 0, sumP2U = 0, sumPDU = 0;
            double sumPF = 0, sumDF = 0, sumP2F = 0, sumPDF = 0;

            for (int i = 0; i < frontCap.Count; i++)
            {
                int v = frontCap[i];
                Vector3 dv = dispV[v];
                if (IsVertexVisibilityToggle(dv, headForward, toggleMinFwd)) continue;
                nonToggleCount++;
                if (dv.sqrMagnitude > minMoveSq)
                {
                    sum += dv;
                    activeCount++;
                }

                Vector3 p = restVerts[v] - pivot;
                float pR = Vector3.Dot(p, headRight), dR = Vector3.Dot(dv, headRight);
                float pU = Vector3.Dot(p, headUp), dU = Vector3.Dot(dv, headUp);
                float pF = Vector3.Dot(p, headForward), dF = Vector3.Dot(dv, headForward);
                sumPR += pR; sumDR += dR; sumP2R += pR * pR; sumPDR += pR * dR;
                sumPU += pU; sumDU += dU; sumP2U += pU * pU; sumPDU += pU * dU;
                sumPF += pF; sumDF += dF; sumP2F += pF * pF; sumPDF += pF * dF;
            }

            if (nonToggleCount < 8 || activeCount < 4 || activeCount * 2 < nonToggleCount) return;

            float varMin = (0.002f * lpm) * (0.002f * lpm);
            float sR = FitScaleAxis(sumPR, sumDR, sumP2R, sumPDR, nonToggleCount, varMin, out float tR);
            float sU = FitScaleAxis(sumPU, sumDU, sumP2U, sumPDU, nonToggleCount, varMin, out float tU);
            float sF = FitScaleAxis(sumPF, sumDF, sumP2F, sumPDF, nonToggleCount, varMin, out float tF);

            double errSq = 0.0, refSq = 0.0;
            for (int i = 0; i < frontCap.Count; i++)
            {
                int v = frontCap[i];
                Vector3 dv = dispV[v];
                if (IsVertexVisibilityToggle(dv, headForward, toggleMinFwd)) continue;
                Vector3 p = restVerts[v] - pivot;
                Vector3 pred = headRight * ((sR - 1f) * Vector3.Dot(p, headRight) + tR)
                    + headUp * ((sU - 1f) * Vector3.Dot(p, headUp) + tU)
                    + headForward * ((sF - 1f) * Vector3.Dot(p, headForward) + tF);
                errSq += (dv - pred).sqrMagnitude;
                refSq += dv.sqrMagnitude;
            }

            float r2 = refSq > 1e-12 ? (float)(1.0 - errSq / refSq) : 0f;
            float scaleDev = Mathf.Max(Mathf.Abs(sR - 1f), Mathf.Max(Mathf.Abs(sU - 1f), Mathf.Abs(sF - 1f)));
            float minRefMeanSq = (0.0005f * lpm) * (0.0005f * lpm);
            if (scaleDev >= 0.025f && r2 >= 0.78f && (refSq / nonToggleCount) > minRefMeanSq)
            {
                aff.valid = true;
                aff.hasScale = true;
                aff.scale = new Vector3(sR, sU, sF);
                aff.trans = new Vector3(tR, tU, tF);
                return;
            }

            Vector3 mean = sum / activeCount;
            float shiftMag = mean.magnitude;
            if (shiftMag <= 0.0010f * lpm) return;

            float sumVarSq = 0f;
            for (int i = 0; i < frontCap.Count; i++)
            {
                Vector3 dv = dispV[frontCap[i]];
                if (IsVertexVisibilityToggle(dv, headForward, toggleMinFwd)) continue;
                if (dv.sqrMagnitude <= minMoveSq) continue;
                sumVarSq += (dv - mean).sqrMagnitude;
            }
            float varRms = Mathf.Sqrt(sumVarSq / activeCount);
            if (varRms <= 0.48f * shiftMag)
            {
                aff.valid = true;
                aff.hasScale = false;
                aff.scale = Vector3.one;
                aff.shift = mean;
            }
        }

        static float EvalMouthComboWeight(int v, FaceFixAnalysis analysis,
            Vector3[] modEyeV, Vector3[] modTritEyeV, Vector3[] modMouthV, Vector3[] modTritMouthV)
        {
            float mm = analysis.mouthMask[v];
            float em = analysis.eyelidMask[v];
            if (mm > 0f || em > 0f) return mm / (mm + em);

            if (analysis.hasEyeCenters)
            {
                Vector3 p = analysis.restVerts[v];
                Vector3 dl = p - analysis.leftEyeCenter;
                Vector3 dr = p - analysis.rightEyeCenter;
                bool useL = dl.sqrMagnitude <= dr.sqrMagnitude;
                Vector3 rel = useL ? dl : dr;
                float r = Mathf.Max(0.005f * analysis.localUnitsPerMeter, useL ? analysis.leftEyeRadius : analysis.rightEyeRadius);
                float dist = rel.magnitude;
                float relUp = Vector3.Dot(rel, analysis.headUp);
                float radialW = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(1.6f * r, 2.4f * r, dist));
                float belowW = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-1.0f * r, -1.8f * r, relUp));
                return Mathf.Max(radialW, belowW);
            }

            Vector3 eyeV = modEyeV != null ? modEyeV[v] : Vector3.zero;
            if (modTritEyeV != null) eyeV += modTritEyeV[v];
            Vector3 mouthV = modMouthV != null ? modMouthV[v] : Vector3.zero;
            if (modTritMouthV != null) mouthV += modTritMouthV[v];
            float eye2 = eyeV.sqrMagnitude;
            float mouth2 = mouthV.sqrMagnitude;
            float sum2 = eye2 + mouth2;
            return sum2 > 1e-12f ? mouth2 / sum2 : 0f;
        }

        static Vector3 EvalEffectiveModifierV(int v, bool useEye, bool useMouth, FaceFixAnalysis analysis,
            Vector3[] modEyeV, Vector3[] modTritEyeV, Vector3[] modMouthV, Vector3[] modTritMouthV)
        {
            if (useMouth && !useEye)
            {
                Vector3 mv = modMouthV != null ? modMouthV[v] : Vector3.zero;
                if (modTritMouthV != null) mv += modTritMouthV[v];
                return mv;
            }
            if (!useMouth)
            {
                Vector3 ev = modEyeV != null ? modEyeV[v] : Vector3.zero;
                if (modTritEyeV != null) ev += modTritEyeV[v];
                return ev;
            }

            float mouthW = EvalMouthComboWeight(v, analysis, modEyeV, modTritEyeV, modMouthV, modTritMouthV);
            Vector3 eyeComp = modEyeV != null ? modEyeV[v] : Vector3.zero;
            if (modTritEyeV != null) eyeComp += modTritEyeV[v];
            if (mouthW <= 1e-4f) return eyeComp;

            Vector3 mouthComp = modMouthV != null ? modMouthV[v] : Vector3.zero;
            if (modTritMouthV != null) mouthComp += modTritMouthV[v];
            if (mouthW >= 1f - 1e-4f) return mouthComp;
            return Vector3.Lerp(eyeComp, mouthComp, mouthW);
        }

        static void BuildPerVertexSoftMask(Vector3[] targetDelta, float maxMag, MacaronFaceFix comp,
            FaceFixAnalysis analysis, bool useEye, bool useMouth, ShapeEntryInfo tInfo,
            bool hasActiveEyeMod, Vector3[] modEyeV, Vector3[] modTriturboEyeV,
            Vector3[] modMouthV, Vector3[] modTriturboMouthV,
            float[] rawEyeModMag, bool[] sceneFrozenVert,
            bool hasOverlayCache, int[] restOpenHitTri, Vector3[] restOpenHitBary, float[] restOpenClr, float[] openSkinClr,
            float[] weldA, float[] weldB, float[] baseWeld, int[] ringDist, bool[] mouthWeldFlags, Queue<int> bfsQueue, float[] outMask)
        {
            float lpm = analysis.localUnitsPerMeter;
            float eps0 = Mathf.Max(1e-5f * lpm, Mathf.Min(0.0008f * lpm, 0.04f * maxMag));
            float eps1 = Mathf.Max(eps0 + 1e-5f * lpm, Mathf.Min(0.0040f * lpm, 0.18f * maxMag));
            float mouthEps0 = Mathf.Max(1e-5f * lpm, Mathf.Min(0.0005f * lpm, 0.02f * maxMag));
            float mouthEps1 = Mathf.Max(mouthEps0 + 1e-5f * lpm, Mathf.Min(0.0065f * lpm, 0.30f * maxMag));
            float retractThresh = analysis.hasEyeCenters
                ? 0.55f * Mathf.Max(analysis.leftEyeRadius, analysis.rightEyeRadius)
                : (0.008f * lpm);

            bool pureEye = useEye && !useMouth;
            bool pureMouth = useMouth && !useEye;

            Array.Clear(weldA, 0, weldA.Length);
            for (int u = 0; u < analysis.weldedCount; u++)
            {
                var vList = analysis.weldToVertices[u];
                float best = 0f;
                for (int j = 0; j < vList.Count; j++)
                {
                    int v = vList[j];
                    if (sceneFrozenVert[v] || (useEye && analysis.isEyeball[v])) continue;
                    float mag = targetDelta[v].magnitude;
                    // Every lower limit is above zero, so an unmoved vertex always gets a zero mask.
                    if (mag == 0f) continue;
                    float m;
                    float mw = -1f;
                    if (pureEye)
                    {
                        m = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(eps0, eps1, mag));
                    }
                    else if (pureMouth)
                    {
                        m = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(mouthEps0, mouthEps1, mag));
                    }
                    else
                    {
                        mw = EvalMouthComboWeight(v, analysis, modEyeV, modTriturboEyeV, modMouthV, modTriturboMouthV);
                        float vEps0 = Mathf.Lerp(eps0, mouthEps0, mw);
                        float vEps1 = Mathf.Lerp(eps1, mouthEps1, mw);
                        m = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(vEps0, vEps1, mag));
                    }
                    if (useEye && (!useMouth || !(mw >= 0.5f)))
                    {
                        float fwdProj = Vector3.Dot(targetDelta[v], analysis.headForward);
                        if (fwdProj < -retractThresh && -fwdProj > 0.60f * mag)
                        {
                            float damp = 1f - Mathf.Clamp01((-fwdProj - retractThresh) / retractThresh);
                            m *= damp;
                        }
                    }
                    if (m > best) best = m;
                }
                weldA[u] = best;
            }
            Array.Copy(weldA, baseWeld, analysis.weldedCount);

            if (useMouth && useEye)
            {
                for (int u = 0; u < analysis.weldedCount; u++)
                {
                    var vList = analysis.weldToVertices[u];
                    bool hasEyeSocketVert = false;
                    float mwSum = 0f;
                    int mwCount = 0;
                    for (int j = 0; j < vList.Count; j++)
                    {
                        int v = vList[j];
                        if (analysis.isEyeball[v] || analysis.eyelidMask[v] > 0.1f)
                        {
                            hasEyeSocketVert = true;
                            break;
                        }
                        mwSum += EvalMouthComboWeight(v, analysis, modEyeV, modTriturboEyeV, modMouthV, modTriturboMouthV);
                        mwCount++;
                    }
                    mouthWeldFlags[u] = !hasEyeSocketVert && mwCount > 0 && (mwSum / mwCount) >= 0.5f;
                }
            }

            int rings = Mathf.Clamp(comp.maskSmoothRings, 0, 4);
            // A weld with a zero mask and only zero neighbours stays zero, so each pass only visits the moved welds and one more ring around them.
            var active = new List<int>();
            var isActive = new bool[analysis.weldedCount];
            int lastRing = 0;
            for (int u = 0; u < analysis.weldedCount; u++)
            {
                if (weldA[u] != 0f) { isActive[u] = true; active.Add(u); }
            }
            if (useEye)
            {
                for (int r = 0; r < rings; r++)
                {
                    AddNextRing(analysis.weldNeighbors, active, isActive, ref lastRing);
                    for (int i = 0; i < active.Count; i++)
                    {
                        int u = active[i];
                        if (useMouth && mouthWeldFlags[u]) { weldB[u] = weldA[u]; continue; }
                        if (weldA[u] >= 0.99f) { weldB[u] = 1f; continue; }
                        if (!useMouth && analysis.hasEyeCenters && baseWeld[u] < 1e-4f)
                        {
                            var vList = analysis.weldToVertices[u];
                            int v0 = vList[0];
                            for (int j = 0; j < vList.Count; j++)
                            {
                                if (!analysis.isEyeball[vList[j]]) { v0 = vList[j]; break; }
                            }
                            Vector3 rv = analysis.restVerts[v0];
                            Vector3 dl = rv - analysis.leftEyeCenter;
                            Vector3 dr = rv - analysis.rightEyeCenter;
                            bool isL = dl.sqrMagnitude <= dr.sqrMagnitude;
                            Vector3 rel = isL ? dl : dr;
                            float sideR = Mathf.Max(0.005f * lpm, isL ? analysis.leftEyeRadius : analysis.rightEyeRadius);
                            bool inSocket = rel.sqrMagnitude <= (2.2f * sideR) * (2.2f * sideR)
                                && Vector3.Dot(rel, analysis.headUp) >= -1.55f * sideR
                                && Vector3.Dot(rel, analysis.headForward) >= -0.35f * sideR;
                            if (!inSocket) { weldB[u] = weldA[u]; continue; }
                        }
                        var nbrs = analysis.weldNeighbors[u];
                        if (nbrs.Count == 0) { weldB[u] = weldA[u]; continue; }
                        float sum = weldA[u];
                        for (int k = 0; k < nbrs.Count; k++) sum += weldA[nbrs[k]];
                        float avg = sum / (nbrs.Count + 1);
                        weldB[u] = Mathf.Max(weldA[u], avg * 0.85f);
                    }
                    for (int i = 0; i < active.Count; i++) weldA[active[i]] = weldB[active[i]];
                }
            }

            if (useMouth && rings > 0)
            {
                SmoothMouthSoftMask(analysis, baseWeld, weldA, weldB, Mathf.Max(4, rings * 2 + 2), useEye, mouthWeldFlags, active, isActive, lastRing);
            }

            if (useEye && analysis.hasEyeCenters && hasActiveEyeMod
                && (tInfo.eyeConfidence >= TargetConfidence.Borderline || tInfo.targetForced))
            {
                ExtendLowerLidAndCornerMask(targetDelta, maxMag, retractThresh, tInfo.side,
                    modEyeV, modTriturboEyeV, rawEyeModMag, sceneFrozenVert, useMouth, analysis, baseWeld, ringDist, bfsQueue, weldA);
            }

            if (hasOverlayCache)
            {
                SyncOverlaySoftMask(targetDelta, retractThresh, useEye, useMouth,
                    modEyeV, modTriturboEyeV, modMouthV, modTriturboMouthV, sceneFrozenVert,
                    analysis, restOpenHitTri, restOpenHitBary, restOpenClr, openSkinClr, weldA);
            }

            for (int v = 0; v < outMask.Length; v++)
            {
                if (sceneFrozenVert[v] || (useEye && analysis.isEyeball[v])) outMask[v] = 0f;
                else outMask[v] = weldA[analysis.vertexToWeld[v]];
            }
        }

        static void AddNextRing(List<int>[] neighbors, List<int> active, bool[] isActive, ref int lastRing)
        {
            int end = active.Count;
            for (int i = lastRing; i < end; i++)
            {
                var nbrs = neighbors[active[i]];
                for (int k = 0; k < nbrs.Count; k++)
                {
                    int n = nbrs[k];
                    if (!isActive[n]) { isActive[n] = true; active.Add(n); }
                }
            }
            lastRing = end;
        }

        static void SmoothMouthSoftMask(FaceFixAnalysis analysis, float[] baseWeld, float[] weldA, float[] weldB,
            int iterations, bool comboMode, bool[] isMouthWeld, List<int> active, bool[] isActive, int lastRing)
        {
            if (active.Count == 0 || iterations <= 0) return;
            bool[] isEyeball = analysis.isEyeball;
            float[] eyelidMask = analysis.eyelidMask;

            for (int it = 0; it < iterations; it++)
            {
                AddNextRing(analysis.weldNeighbors, active, isActive, ref lastRing);
                for (int i = 0; i < active.Count; i++)
                {
                    int u = active[i];
                    if (comboMode && !isMouthWeld[u])
                    {
                        weldB[u] = weldA[u];
                        continue;
                    }
                    if (baseWeld[u] >= 0.90f)
                    {
                        weldB[u] = baseWeld[u];
                        continue;
                    }

                    bool isEyeBarrier = false;
                    var vList = analysis.weldToVertices[u];
                    for (int j = 0; j < vList.Count; j++)
                    {
                        int v = vList[j];
                        if (isEyeball[v] || eyelidMask[v] > 0.1f)
                        {
                            isEyeBarrier = true;
                            break;
                        }
                    }
                    if (isEyeBarrier)
                    {
                        weldB[u] = 0f;
                        continue;
                    }

                    var nbrs = analysis.weldNeighbors[u];
                    if (nbrs.Count == 0)
                    {
                        weldB[u] = weldA[u];
                        continue;
                    }
                    float sum = 0f;
                    for (int k = 0; k < nbrs.Count; k++) sum += weldA[nbrs[k]];
                    weldB[u] = 0.5f * weldA[u] + 0.5f * (sum / nbrs.Count);
                }
                for (int i = 0; i < active.Count; i++) weldA[active[i]] = weldB[active[i]];
            }
        }

        static void ExtendLowerLidAndCornerMask(Vector3[] targetDelta, float maxTargetMag, float retractThresh, TargetSide targetSide,
            Vector3[] modEyeV, Vector3[] modTriturboEyeV, float[] rawEyeModMag, bool[] sceneFrozenVert, bool useMouth,
            FaceFixAnalysis analysis, float[] baseWeld, int[] ringDist, Queue<int> bfsQueue, float[] weldA)
        {
            const int MaxExtendRings = 4;
            int wn = analysis.weldedCount;
            if (wn == 0) return;

            bool doLeft = (targetSide & TargetSide.Left) != 0;
            bool doRight = (targetSide & TargetSide.Right) != 0;
            Vector3 leftC = analysis.leftEyeCenter;
            Vector3 rightC = analysis.rightEyeCenter;
            Vector3[] restVerts = analysis.restVerts;
            bool[] isEyeball = analysis.isEyeball;
            float[] mouthMask = analysis.mouthMask;
            Vector3 headUp = analysis.headUp;
            Vector3 headRight = analysis.headRight;
            Vector3 headFwd = analysis.headForward;
            float lpm = analysis.localUnitsPerMeter;

            if (!doLeft && !doRight)
            {
                for (int u = 0; u < wn; u++)
                {
                    if (baseWeld[u] < 0.25f) continue;
                    int rep = FindRepresentativeEyeSkinVertex(u, analysis, targetDelta, retractThresh, sceneFrozenVert, useMouth);
                    if (rep < 0) continue;
                    if (Vector3.SqrMagnitude(restVerts[rep] - leftC) <= Vector3.SqrMagnitude(restVerts[rep] - rightC)) doLeft = true;
                    else doRight = true;
                }
            }

            float modEps0 = 0.00025f * lpm;
            float modEps1 = 0.0010f * lpm;
            float coreDownThresh = Mathf.Max(0.0015f * lpm, 0.18f * maxTargetMag);
            var closedUps = new List<float>(128);
            var closedDists = new List<float>(128);
            var closedRights = new List<float>(128);
            var closedFwds = new List<float>(128);

            for (int sideIdx = 0; sideIdx < 2; sideIdx++)
            {
                bool isLeftSide = sideIdx == 0;
                if (isLeftSide ? !doLeft : !doRight) continue;

                Vector3 eyeC = isLeftSide ? leftC : rightC;
                Vector3 otherC = isLeftSide ? rightC : leftC;
                float r = Mathf.Max(0.005f * lpm, isLeftSide ? analysis.leftEyeRadius : analysis.rightEyeRadius);

                for (int u = 0; u < wn; u++) ringDist[u] = -1;
                bfsQueue.Clear();
                closedUps.Clear();
                closedDists.Clear();
                closedRights.Clear();
                closedFwds.Clear();

                int seedCount = 0;
                float blinkMinRight = float.MaxValue, blinkMaxRight = float.MinValue;
                float blinkMinFwd = float.MaxValue, blinkMaxFwd = float.MinValue;
                float seedMaxDistSq = (3.0f * r) * (3.0f * r);

                for (int u = 0; u < wn; u++)
                {
                    if (baseWeld[u] < 0.25f) continue;
                    int rep = FindRepresentativeEyeSkinVertex(u, analysis, targetDelta, retractThresh, sceneFrozenVert, useMouth);
                    if (rep < 0) continue;
                    Vector3 rel = restVerts[rep] - eyeC;
                    if (rel.sqrMagnitude > seedMaxDistSq) continue;
                    if (rel.sqrMagnitude > Vector3.SqrMagnitude(restVerts[rep] - otherC)) continue;

                    ringDist[u] = 0;
                    bfsQueue.Enqueue(u);
                    seedCount++;

                    float rr = Vector3.Dot(rel, headRight);
                    float rf = Vector3.Dot(rel, headFwd);
                    if (rr < blinkMinRight) blinkMinRight = rr;
                    if (rr > blinkMaxRight) blinkMaxRight = rr;
                    if (rf < blinkMinFwd) blinkMinFwd = rf;
                    if (rf > blinkMaxFwd) blinkMaxFwd = rf;

                    if (baseWeld[u] >= 0.45f && -Vector3.Dot(targetDelta[rep], headUp) >= coreDownThresh && rf > -0.25f * r)
                    {
                        Vector3 pc = rel + targetDelta[rep];
                        float pcf = Vector3.Dot(pc, headFwd);
                        if (pcf > -0.25f * r)
                        {
                            closedUps.Add(Vector3.Dot(pc, headUp));
                            closedDists.Add(pc.magnitude);
                            closedRights.Add(Vector3.Dot(pc, headRight));
                            closedFwds.Add(pcf);
                        }
                    }
                }

                if (seedCount < 3) continue;

                float closedLowUp = -0.88f * r;
                float closedMaxDist = r;
                float coreMinR = blinkMinRight;
                float coreMaxR = blinkMaxRight;
                float coreMinF = blinkMinFwd;
                float coreMaxF = blinkMaxFwd;
                float effR = r;
                if (closedUps.Count >= 4)
                {
                    closedUps.Sort();
                    closedDists.Sort();
                    closedRights.Sort();
                    closedFwds.Sort();
                    int cn = closedUps.Count;
                    closedLowUp = closedUps[Mathf.FloorToInt((cn - 1) * 0.05f)];
                    closedMaxDist = closedDists[Mathf.FloorToInt((cn - 1) * 0.95f)];
                    coreMinR = closedRights[Mathf.FloorToInt((cn - 1) * 0.02f)];
                    coreMaxR = closedRights[Mathf.FloorToInt((cn - 1) * 0.98f)];
                    coreMinF = closedFwds[Mathf.FloorToInt((cn - 1) * 0.05f)];
                    coreMaxF = closedFwds[Mathf.FloorToInt((cn - 1) * 0.95f)];
                    effR = Mathf.Clamp(Mathf.Max(r, Mathf.Max(0.5f * (coreMaxR - coreMinR), -closedLowUp)), r, 2.0f * r);
                }

                float closedFloor = Mathf.Min(-0.88f * r, closedLowUp);
                float baseClosedDist = Mathf.Max(r, closedMaxDist);

                float connDistFull = Mathf.Max(1.18f * r, baseClosedDist + 0.08f * effR);
                float connDistLimit = Mathf.Max(1.42f * r, baseClosedDist + 0.30f * effR);
                float connUpFull = closedFloor - 0.12f * effR;
                float connUpMin = closedFloor - 0.35f * effR;
                float connUpMax = 0.22f * effR;
                float connRightMin = coreMinR - 0.12f * effR;
                float connRightMax = coreMaxR + 0.12f * effR;
                float connFwdMin = Mathf.Min(-0.10f * effR, coreMinF - 0.22f * effR);
                float connFwdMax = coreMaxF + 0.22f * effR;

                while (bfsQueue.Count > 0)
                {
                    int cur = bfsQueue.Dequeue();
                    int nextRing = ringDist[cur] + 1;
                    if (nextRing > MaxExtendRings) continue;

                    var nbrs = analysis.weldNeighbors[cur];
                    for (int k = 0; k < nbrs.Count; k++)
                    {
                        int nb = nbrs[k];
                        if (ringDist[nb] >= 0) continue;
                        int rep = FindRepresentativeEyeSkinVertex(nb, analysis, targetDelta, retractThresh, sceneFrozenVert, useMouth);
                        if (rep < 0) continue;
                        Vector3 rel = restVerts[rep] - eyeC;
                        if (rel.sqrMagnitude > Vector3.SqrMagnitude(restVerts[rep] - otherC)) continue;
                        if (rel.sqrMagnitude > connDistLimit * connDistLimit) continue;

                        float ru = Vector3.Dot(rel, headUp);
                        if (ru < connUpMin || ru > connUpMax) continue;
                        float rr = Vector3.Dot(rel, headRight);
                        if (rr < connRightMin || rr > connRightMax) continue;
                        float rf = Vector3.Dot(rel, headFwd);
                        if (rf < connFwdMin || rf > connFwdMax) continue;

                        ringDist[nb] = nextRing;
                        bfsQueue.Enqueue(nb);
                    }
                }

                float discDistFull = Mathf.Max(1.12f * r, baseClosedDist + 0.04f * effR);
                float discDistLimit = Mathf.Max(1.32f * r, baseClosedDist + 0.20f * effR);
                float discUpFull = closedFloor - 0.10f * effR;
                float discUpMin = closedFloor - 0.25f * effR;
                float discUpMax = 0.15f * effR;
                float discRightMin = coreMinR - 0.08f * effR;
                float discRightMax = coreMaxR + 0.08f * effR;
                float discFwdMin = Mathf.Min(-0.15f * effR, coreMinF - 0.22f * effR);
                float discFwdMax = coreMaxF + 0.22f * effR;

                for (int u = 0; u < wn; u++)
                {
                    if (ringDist[u] == 0 || weldA[u] >= 0.99f) continue;

                    bool isConnected = ringDist[u] > 0;
                    int rep = FindRepresentativeEyeSkinVertex(u, analysis, targetDelta, retractThresh, sceneFrozenVert, useMouth);
                    if (rep < 0) continue;

                    Vector3 rel = restVerts[rep] - eyeC;
                    if (rel.sqrMagnitude > Vector3.SqrMagnitude(restVerts[rep] - otherC)) continue;

                    float distLimit = isConnected ? connDistLimit : discDistLimit;
                    if (rel.sqrMagnitude > distLimit * distLimit) continue;

                    float dist = rel.magnitude;
                    float ru = Vector3.Dot(rel, headUp);
                    float rr = Vector3.Dot(rel, headRight);
                    float rf = Vector3.Dot(rel, headFwd);

                    float upMin = isConnected ? connUpMin : discUpMin;
                    float upMax = isConnected ? connUpMax : discUpMax;
                    if (ru < upMin || ru > upMax) continue;

                    float rightMin = isConnected ? connRightMin : discRightMin;
                    float rightMax = isConnected ? connRightMax : discRightMax;
                    if (rr < rightMin || rr > rightMax) continue;

                    float fwdMin = isConnected ? connFwdMin : discFwdMin;
                    float fwdMax = isConnected ? connFwdMax : discFwdMax;
                    if (rf < fwdMin || rf > fwdMax) continue;

                    float effEyeMag = 0f;
                    var vList = analysis.weldToVertices[u];
                    for (int j = 0; j < vList.Count; j++)
                    {
                        int v = vList[j];
                        if (sceneFrozenVert[v] || isEyeball[v]) continue;
                        if (useMouth && (mouthMask[v] > 0.1f || mouthMask[v] > analysis.eyelidMask[v])) continue;
                        float tMag = targetDelta[v].magnitude;
                        float tFwd = Vector3.Dot(targetDelta[v], headFwd);
                        if (tFwd < -retractThresh && -tFwd > 0.60f * tMag) continue;
                        Vector3 ev = modEyeV != null ? modEyeV[v] : Vector3.zero;
                        if (modTriturboEyeV != null) ev += modTriturboEyeV[v];
                        float em = Mathf.Min(rawEyeModMag[v], ev.magnitude);
                        if (em > effEyeMag) effEyeMag = em;
                    }
                    if (effEyeMag <= modEps0) continue;

                    float modW = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(modEps0, modEps1, effEyeMag));
                    float ringW = isConnected ? (ringDist[u] <= 2 ? 1f : (ringDist[u] == 3 ? 0.65f : 0.35f)) : 1f;
                    float upTopW = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.05f * effR, upMax, ru));
                    float upBotW = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(upMin, isConnected ? connUpFull : discUpFull, ru));
                    float distW = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(isConnected ? connDistFull : discDistFull, distLimit, dist));
                    float horizMargin = isConnected ? 0.12f * effR : 0.08f * effR;
                    float horizOut = Mathf.Max(0f, Mathf.Max(coreMinR - rr, rr - coreMaxR));
                    float horizW = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0f, horizMargin, horizOut));

                    float extW = modW * ringW * upTopW * upBotW * distW * horizW;
                    if (extW > weldA[u]) weldA[u] = extW;
                }
            }
        }

        static int FindRepresentativeEyeSkinVertex(int weldIdx, FaceFixAnalysis analysis, Vector3[] targetDelta,
            float retractThresh, bool[] sceneFrozenVert, bool useMouth)
        {
            var vList = analysis.weldToVertices[weldIdx];
            bool[] isEyeball = analysis.isEyeball;
            float[] mouthMask = analysis.mouthMask;
            Vector3 headFwd = analysis.headForward;
            for (int j = 0; j < vList.Count; j++)
            {
                int v = vList[j];
                if (sceneFrozenVert[v] || isEyeball[v]) continue;
                if (useMouth && (mouthMask[v] > 0.1f || mouthMask[v] > analysis.eyelidMask[v])) continue;
                float tMag = targetDelta[v].magnitude;
                float tFwd = Vector3.Dot(targetDelta[v], headFwd);
                if (tFwd < -retractThresh && -tFwd > 0.60f * tMag) continue;
                return v;
            }
            return -1;
        }

        struct EyeSpheres
        {
            public Vector3 leftCenter, rightCenter;
            public float leftRadius, rightRadius;
        }

        static EyeSpheres ComputeTargetShiftedEyes(EyeSpheres openEyes, Vector3[] frameV, Vector3[] activeSceneDispV,
            List<int> frontCapL, List<int> frontCapR, bool[] sceneFrozenVert, FaceFixAnalysis analysis)
        {
            if (!analysis.hasEyeCenters || analysis.isEyeball == null) return openEyes;
            float hideThresh = -0.008f * analysis.localUnitsPerMeter;
            Vector3 headFwd = analysis.headForward;

            if (frontCapL != null && frontCapL.Count > 0)
                openEyes.leftCenter += ComputeCapMedianShift(frontCapL, frameV, activeSceneDispV, sceneFrozenVert, headFwd, hideThresh);
            if (frontCapR != null && frontCapR.Count > 0)
                openEyes.rightCenter += ComputeCapMedianShift(frontCapR, frameV, activeSceneDispV, sceneFrozenVert, headFwd, hideThresh);

            if ((frontCapL == null || frontCapL.Count == 0) && (frontCapR == null || frontCapR.Count == 0))
            {
                Vector3[] restVerts = analysis.restVerts;
                Vector3 rawL = analysis.cache.rawLeftEyeCenter;
                Vector3 rawR = analysis.cache.rawRightEyeCenter;
                var fbL = new List<int>();
                var fbR = new List<int>();
                for (int v = 0; v < restVerts.Length; v++)
                {
                    if (!analysis.isEyeball[v]) continue;
                    if (Vector3.SqrMagnitude(restVerts[v] - rawL) <= Vector3.SqrMagnitude(restVerts[v] - rawR)) fbL.Add(v);
                    else fbR.Add(v);
                }
                openEyes.leftCenter += ComputeCapMedianShift(fbL, frameV, activeSceneDispV, sceneFrozenVert, headFwd, hideThresh);
                openEyes.rightCenter += ComputeCapMedianShift(fbR, frameV, activeSceneDispV, sceneFrozenVert, headFwd, hideThresh);
            }

            return openEyes;
        }

        static Vector3 ComputeCapMedianShift(List<int> capVerts, Vector3[] frameV, Vector3[] activeSceneDispV,
            bool[] sceneFrozenVert, Vector3 headFwd, float hideThresh)
        {
            if (capVerts == null || capVerts.Count == 0) return Vector3.zero;
            var xs = new List<float>(capVerts.Count);
            var ys = new List<float>(capVerts.Count);
            var zs = new List<float>(capVerts.Count);
            for (int i = 0; i < capVerts.Count; i++)
            {
                int v = capVerts[i];
                if (sceneFrozenVert[v]) continue;
                if (Vector3.Dot(activeSceneDispV[v], headFwd) < hideThresh) continue;
                if (Vector3.Dot(frameV[v], headFwd) < hideThresh) continue;
                Vector3 d = frameV[v];
                xs.Add(d.x);
                ys.Add(d.y);
                zs.Add(d.z);
            }
            if (xs.Count == 0) return Vector3.zero;
            xs.Sort();
            ys.Sort();
            zs.Sort();
            int mid = xs.Count / 2;
            if ((xs.Count & 1) == 1) return new Vector3(xs[mid], ys[mid], zs[mid]);
            return new Vector3(0.5f * (xs[mid - 1] + xs[mid]), 0.5f * (ys[mid - 1] + ys[mid]), 0.5f * (zs[mid - 1] + zs[mid]));
        }

        static void ApplyEyeballPenetrationGuard(Vector3[] baseVerts, Vector3[] activeSceneDispV, Vector3[] bakeAllV, bool bakedBase,
            Vector3[] frameV, Vector3[] origFrameV, float[] softMask, bool[] sceneFrozenVert, float marginMeters, FaceFixAnalysis analysis,
            EyeSpheres openEyes, EyeSpheres closedEyes, EyeSpheres restClosedEyes)
        {
            float margin = marginMeters * analysis.localUnitsPerMeter;
            float minMove = 1e-4f * analysis.localUnitsPerMeter;
            float minMoveSq = minMove * minMove;

            for (int v = 0; v < baseVerts.Length; v++)
            {
                if (analysis.isEyeball[v] || sceneFrozenVert[v] || softMask[v] <= 0.10f) continue;
                if (frameV[v].sqrMagnitude <= minMoveSq) continue;

                // Exact open-pose vertex position regardless of whether non-FT modifiers were baked.
                Vector3 pOpen = bakedBase
                    ? (baseVerts[v] + activeSceneDispV[v] - bakeAllV[v])
                    : (baseVerts[v] + activeSceneDispV[v]);
                float dL2 = Vector3.SqrMagnitude(pOpen - openEyes.leftCenter);
                float dR2 = Vector3.SqrMagnitude(pOpen - openEyes.rightCenter);
                bool useLeft = dL2 <= dR2;
                Vector3 cOpen = useLeft ? openEyes.leftCenter : openEyes.rightCenter;
                Vector3 cClosed = useLeft ? closedEyes.leftCenter : closedEyes.rightCenter;
                float r = useLeft ? openEyes.leftRadius : openEyes.rightRadius;

                float openDist = Vector3.Distance(pOpen, cOpen);
                if (openDist > r * 2.5f || openDist <= 1e-6f * analysis.localUnitsPerMeter) continue;
                if (Vector3.Dot(pOpen - cOpen, analysis.headForward) <= -0.15f * openDist) continue;

                float safeR = Mathf.Min(r + margin, openDist);
                if (origFrameV != null)
                {
                    Vector3 pRestClosed = analysis.restVerts[v] + origFrameV[v];
                    Vector3 cRestClosed = useLeft ? restClosedEyes.leftCenter : restClosedEyes.rightCenter;
                    float restR = useLeft ? restClosedEyes.leftRadius : restClosedEyes.rightRadius;
                    float restClosedDist = Vector3.Distance(pRestClosed, cRestClosed);
                    float radScale = restR > 1e-5f * analysis.localUnitsPerMeter
                        ? Mathf.Clamp(r / restR, 0.5f, 2.0f)
                        : 1f;
                    float authoredSafeR = restClosedDist * radScale;
                    if (authoredSafeR < safeR) safeR = authoredSafeR;
                }
                if (safeR <= 1e-5f * analysis.localUnitsPerMeter) continue;

                Vector3 pClosed = pOpen + frameV[v];
                Vector3 dir = pClosed - cClosed;
                float dist = dir.magnitude;
                if (dist >= safeR || dist <= 1e-6f * analysis.localUnitsPerMeter) continue;

                // Only guard the front eyeball hemisphere so eye-corner wrap around the socket is untouched.
                if (Vector3.Dot(dir, analysis.headForward) <= 0.15f * dist) continue;

                float guardW = Mathf.Clamp01((softMask[v] - 0.10f) / 0.25f);
                Vector3 pushed = cClosed + dir * (safeR / dist);
                frameV[v] = Vector3.Lerp(frameV[v], pushed - pOpen, guardW);
            }
        }

        static void SyncOverlaySoftMask(Vector3[] targetDelta, float retractThresh, bool useEye, bool useMouth,
            Vector3[] modEyeV, Vector3[] modTritEyeV, Vector3[] modMouthV, Vector3[] modTritMouthV,
            bool[] sceneFrozenVert, FaceFixAnalysis analysis,
            int[] restOpenHitTri, Vector3[] restOpenHitBary, float[] restOpenClr, float[] openSkinClr, float[] weldA)
        {
            int[] ovVerts = analysis.faceOverlayVerts;
            int[] skinTris = analysis.faceSkinTriangles;
            int[] vToWeld = analysis.vertexToWeld;
            bool[] isEyeball = analysis.isEyeball;
            Vector3 headFwd = analysis.headForward;
            float lpm = analysis.localUnitsPerMeter;
            float minRestClr = 0.00001f * lpm;
            float maxRestClr = 0.0020f * lpm;
            float minOpenClr = -0.0005f * lpm;
            float minTargetTol = 0.0012f * lpm;
            float minSkinModMag = 0.00025f * lpm;
            float minModTol = 0.0005f * lpm;

            for (int i = 0; i < ovVerts.Length; i++)
            {
                int v = ovVerts[i];
                if (sceneFrozenVert[v] || (useEye && isEyeball[v])) continue;
                int hTri = restOpenHitTri[v];
                if (hTri < 0) continue;
                float rClr = restOpenClr[v];
                if (rClr < minRestClr || rClr > maxRestClr) continue;
                float oClr = openSkinClr[v];
                if (!float.IsNaN(oClr) && oClr < minOpenClr) continue;

                int tBase = hTri * 3;
                int a = skinTris[tBase], b = skinTris[tBase + 1], c = skinTris[tBase + 2];
                Vector3 bary = restOpenHitBary[v];
                float skinMask = bary.x * weldA[vToWeld[a]] + bary.y * weldA[vToWeld[b]] + bary.z * weldA[vToWeld[c]];
                int wv = vToWeld[v];
                if (skinMask <= weldA[wv] + 0.02f) continue;

                Vector3 td = targetDelta[v];
                float tFwd = Vector3.Dot(td, headFwd);
                if (tFwd < -retractThresh && -tFwd > 0.55f * td.magnitude) continue;
                Vector3 skinTargetV = bary.x * targetDelta[a] + bary.y * targetDelta[b] + bary.z * targetDelta[c];
                if ((td - skinTargetV).magnitude > Mathf.Max(minTargetTol, 0.45f * skinTargetV.magnitude)) continue;

                Vector3 modV = EvalEffectiveModifierV(v, useEye, useMouth, analysis, modEyeV, modTritEyeV, modMouthV, modTritMouthV);
                Vector3 modA = EvalEffectiveModifierV(a, useEye, useMouth, analysis, modEyeV, modTritEyeV, modMouthV, modTritMouthV);
                Vector3 modB = EvalEffectiveModifierV(b, useEye, useMouth, analysis, modEyeV, modTritEyeV, modMouthV, modTritMouthV);
                Vector3 modC = EvalEffectiveModifierV(c, useEye, useMouth, analysis, modEyeV, modTritEyeV, modMouthV, modTritMouthV);
                Vector3 skinModV = bary.x * modA + bary.y * modB + bary.z * modC;
                float skinModMag = skinModV.magnitude;
                if (skinModMag <= minSkinModMag) continue;
                if ((modV - skinModV).magnitude > Mathf.Max(minModTol, 0.45f * skinModMag)) continue;

                if (skinMask > weldA[wv]) weldA[wv] = skinMask;
            }
        }

        static void ComputeOpenOverlayClearance(FaceFixAnalysis analysis, Vector3[] sceneDispV,
            FaceSkinGrid skinGrid, Vector3[] poseBuf, float[] outClr)
        {
            float lpm = analysis.localUnitsPerMeter;
            Vector3[] restVerts = analysis.restVerts;
            int[] skinVerts = skinGrid.UniqueSkinVerts;
            for (int i = 0; i < skinVerts.Length; i++)
            {
                int v = skinVerts[i];
                poseBuf[v] = restVerts[v] + sceneDispV[v];
            }
            int[] ovVerts = analysis.faceOverlayVerts;
            for (int i = 0; i < ovVerts.Length; i++)
            {
                int v = ovVerts[i];
                poseBuf[v] = restVerts[v] + sceneDispV[v];
            }
            skinGrid.Rebuild(poseBuf);
            float maxDist = 0.005f * lpm;
            for (int i = 0; i < ovVerts.Length; i++)
            {
                int v = ovVerts[i];
                if (skinGrid.TryQueryClearance(poseBuf[v], poseBuf, maxDist, out float clr, out _, out _, out _))
                    outClr[v] = clr;
            }
        }

        static void PreserveOverlaySheetClearance(FaceFixAnalysis analysis, Vector3[] activeSceneDispV,
            Vector3[] frameV, Vector3[] origFrameV, bool[] sceneFrozenVert, float[] openSkinClr, int[] restOpenHitTri, float retractThresh,
            FaceSkinGrid restSkinGrid, FaceSkinGrid fixSkinGrid, Vector3[] restClosedBuf, Vector3[] fixClosedBuf,
            bool[] ovEligible, float[] ovDesiredClr, float[] ovFixClr, bool[] ovIsCandidate, bool[] skinVertDirty, List<int> activeOvVerts,
            Vector3[] ovExtraPush, List<int> ovExtraTouched,
            Vector3[] ovTotalPush, bool[] ovWasPushed, List<int> ovPushedVerts, int[] ovWeldVisited, ref int ovWeldStamp)
        {
            float lpm = analysis.localUnitsPerMeter;
            Vector3[] restVerts = analysis.restVerts;
            bool[] isEyeball = analysis.isEyeball;
            Vector3 headR = analysis.headRight;
            Vector3 headU = analysis.headUp;
            Vector3 headFwd = analysis.headForward;
            int[] skinVerts = restSkinGrid.UniqueSkinVerts;
            int[] ovVerts = analysis.faceOverlayVerts;

            float devEpsSq = (0.00002f * lpm) * (0.00002f * lpm);
            float origMoveMinSq = (0.0005f * lpm) * (0.0005f * lpm);
            float dirtyMinR = float.MaxValue, dirtyMaxR = float.MinValue;
            float dirtyMinU = float.MaxValue, dirtyMaxU = float.MinValue;
            int dirtySkinCount = 0;
            for (int i = 0; i < skinVerts.Length; i++)
            {
                int v = skinVerts[i];
                Vector3 fV = frameV[v];
                Vector3 oV = origFrameV[v];
                Vector3 fixP = restVerts[v] + activeSceneDispV[v] + fV;
                fixClosedBuf[v] = fixP;
                restClosedBuf[v] = restVerts[v] + oV;
                bool isDirty = (fV.sqrMagnitude > devEpsSq || oV.sqrMagnitude > devEpsSq)
                    && (activeSceneDispV[v] + fV - oV).sqrMagnitude > devEpsSq;
                skinVertDirty[v] = isDirty;
                if (isDirty)
                {
                    dirtySkinCount++;
                    float r = Vector3.Dot(fixP, headR);
                    float u = Vector3.Dot(fixP, headU);
                    if (r < dirtyMinR) dirtyMinR = r;
                    if (r > dirtyMaxR) dirtyMaxR = r;
                    if (u < dirtyMinU) dirtyMinU = u;
                    if (u > dirtyMaxU) dirtyMaxU = u;
                }
            }

            float minClr = 0.00001f * lpm;
            float maxRestClr = 0.0025f * lpm;
            float maxFixQuery = 0.0045f * lpm;
            float minOpenClr = -0.0005f * lpm;
            float epsClr = 1e-6f * lpm;
            float maxVertPush = 0.005f * lpm;

            int dirtyOvCount = 0;
            for (int i = 0; i < ovVerts.Length; i++)
            {
                int v = ovVerts[i];
                ovEligible[v] = false;
                ovIsCandidate[v] = false;
                if (ovWasPushed[v]) { ovWasPushed[v] = false; ovTotalPush[v] = Vector3.zero; }
                if (sceneFrozenVert[v] || isEyeball[v]) continue;

                Vector3 origD = origFrameV[v];
                float fwd = Vector3.Dot(origD, headFwd);
                if (fwd < -retractThresh && -fwd > 0.55f * origD.magnitude) continue;

                float oClr = openSkinClr[v];
                if (!float.IsNaN(oClr) && oClr < minOpenClr) continue;
                if (restOpenHitTri[v] < 0 && origD.sqrMagnitude <= origMoveMinSq) continue;

                Vector3 fV = frameV[v];
                if ((fV.sqrMagnitude > devEpsSq || origD.sqrMagnitude > devEpsSq)
                    && (activeSceneDispV[v] + fV - origD).sqrMagnitude > devEpsSq)
                {
                    dirtyOvCount++;
                    Vector3 fixP = restVerts[v] + activeSceneDispV[v] + fV;
                    fixClosedBuf[v] = fixP;
                    restClosedBuf[v] = restVerts[v] + origD;
                    ovIsCandidate[v] = true;
                    float r = Vector3.Dot(fixP, headR);
                    float u = Vector3.Dot(fixP, headU);
                    if (r < dirtyMinR) dirtyMinR = r;
                    if (r > dirtyMaxR) dirtyMaxR = r;
                    if (u < dirtyMinU) dirtyMinU = u;
                    if (u > dirtyMaxU) dirtyMaxU = u;
                }
            }
            if (dirtySkinCount == 0 && dirtyOvCount == 0) return;

            float filterPad = 0.008f * lpm;
            fixSkinGrid.Rebuild(fixClosedBuf, true, dirtyMinR - filterPad, dirtyMaxR + filterPad, dirtyMinU - filterPad, dirtyMaxU + filterPad);
            if (dirtySkinCount > 0) fixSkinGrid.MarkDirtySkinCells(skinVertDirty);

            activeOvVerts.Clear();
            ovPushedVerts.Clear();
            for (int i = 0; i < ovVerts.Length; i++)
            {
                int v = ovVerts[i];
                if (ovIsCandidate[v])
                {
                    activeOvVerts.Add(v);
                    continue;
                }
                if (dirtySkinCount == 0 || sceneFrozenVert[v] || isEyeball[v]) continue;

                Vector3 origD = origFrameV[v];
                float fwd = Vector3.Dot(origD, headFwd);
                if (fwd < -retractThresh && -fwd > 0.55f * origD.magnitude) continue;
                float oClr = openSkinClr[v];
                if (!float.IsNaN(oClr) && oClr < minOpenClr) continue;
                if (restOpenHitTri[v] < 0 && origD.sqrMagnitude <= origMoveMinSq) continue;

                Vector3 fixP = restVerts[v] + activeSceneDispV[v] + frameV[v];
                float pr = Vector3.Dot(fixP, headR);
                float pu = Vector3.Dot(fixP, headU);
                if (!fixSkinGrid.IsNearDirtySkinCell(pr, pu)) continue;

                fixClosedBuf[v] = fixP;
                restClosedBuf[v] = restVerts[v] + origD;
                ovIsCandidate[v] = true;
                activeOvVerts.Add(v);
            }
            if (activeOvVerts.Count == 0) return;

            bool restGridBuilt = false;
            int eligibleCount = 0;
            float safeMinClr = 0.0005f * lpm;

            // Pass A: query fixed pose first, then rebuild rest grid lazily only if near/behind skin.
            for (int i = 0; i < activeOvVerts.Count; i++)
            {
                int v = activeOvVerts[i];
                if (!fixSkinGrid.TryQueryClearance(fixClosedBuf[v], fixClosedBuf, maxFixQuery, out float fixClr, out Vector3 fixN, out _, out _))
                    continue;
                if (fixClr > maxRestClr) continue;

                float oClr = openSkinClr[v];
                if (!float.IsNaN(oClr) && oClr >= minClr && fixClr >= oClr - epsClr && fixClr >= safeMinClr)
                    continue;
                ovFixClr[v] = fixClr;

                if (!restGridBuilt)
                {
                    float rMinR = float.MaxValue, rMaxR = float.MinValue;
                    float rMinU = float.MaxValue, rMaxU = float.MinValue;
                    for (int j = 0; j < activeOvVerts.Count; j++)
                    {
                        Vector3 rp = restClosedBuf[activeOvVerts[j]];
                        float rr = Vector3.Dot(rp, headR);
                        float ru = Vector3.Dot(rp, headU);
                        if (rr < rMinR) rMinR = rr;
                        if (rr > rMaxR) rMaxR = rr;
                        if (ru < rMinU) rMinU = ru;
                        if (ru > rMaxU) rMaxU = ru;
                    }
                    restSkinGrid.Rebuild(restClosedBuf, true, rMinR - filterPad, rMaxR + filterPad, rMinU - filterPad, rMaxU + filterPad);
                    restGridBuilt = true;
                }
                if (!restSkinGrid.TryQueryClearance(restClosedBuf[v], restClosedBuf, 0.003f * lpm, out float restClr, out _, out _, out _))
                    continue;
                if (restClr < minClr || restClr > maxRestClr) continue;

                float desiredClr = (!float.IsNaN(oClr) && oClr >= minClr) ? Mathf.Min(restClr, oClr) : restClr;
                ovEligible[v] = true;
                ovDesiredClr[v] = desiredClr;
                eligibleCount++;

                if (fixClr < desiredClr - epsClr)
                {
                    float push = Mathf.Min(desiredClr - fixClr, maxVertPush);
                    Vector3 d = fixN * push;
                    frameV[v] += d;
                    fixClosedBuf[v] += d;
                    ovFixClr[v] = fixClr + push;
                    ovTotalPush[v] = d;
                    ovWasPushed[v] = true;
                    ovPushedVerts.Add(v);
                }
            }

            // Pass B: guard triangle edge midpoints and centroid with fast sagitta bound.
            for (int i = 0; i < ovExtraTouched.Count; i++) ovExtraPush[ovExtraTouched[i]] = Vector3.zero;
            ovExtraTouched.Clear();

            int[] ovTris = analysis.faceOverlayTriangles;
            if (restGridBuilt && eligibleCount >= 3 && ovTris != null && ovTris.Length >= 3)
            {
                float midRiskThresh = 0.00008f * lpm;
                float midFixRange = 0.005f * lpm;
                float midRestRange = 0.003f * lpm;
                float maxMidPush = 0.003f * lpm;
                float invCurvDenom = 1f / (0.032f * lpm);
                float sagittaPad = 0.00012f * lpm;

                for (int t = 0; t + 2 < ovTris.Length; t += 3)
                {
                    int a = ovTris[t], b = ovTris[t + 1], c = ovTris[t + 2];
                    if (!ovEligible[a] || !ovEligible[b] || !ovEligible[c]) continue;

                    float abSq = (fixClosedBuf[b] - fixClosedBuf[a]).sqrMagnitude;
                    float bcSq = (fixClosedBuf[c] - fixClosedBuf[b]).sqrMagnitude;
                    float caSq = (fixClosedBuf[a] - fixClosedBuf[c]).sqrMagnitude;

                    if (0.5f * (ovFixClr[a] + ovFixClr[b]) <= abSq * invCurvDenom + sagittaPad)
                        CheckOverlaySubPoint(a, b, -1, ovDesiredClr[a], ovDesiredClr[b], 0f,
                            restClosedBuf, fixClosedBuf, restSkinGrid, fixSkinGrid,
                            midRiskThresh, midFixRange, midRestRange, minClr, epsClr, maxMidPush, ovExtraPush, ovExtraTouched);
                    if (0.5f * (ovFixClr[b] + ovFixClr[c]) <= bcSq * invCurvDenom + sagittaPad)
                        CheckOverlaySubPoint(b, c, -1, ovDesiredClr[b], ovDesiredClr[c], 0f,
                            restClosedBuf, fixClosedBuf, restSkinGrid, fixSkinGrid,
                            midRiskThresh, midFixRange, midRestRange, minClr, epsClr, maxMidPush, ovExtraPush, ovExtraTouched);
                    if (0.5f * (ovFixClr[c] + ovFixClr[a]) <= caSq * invCurvDenom + sagittaPad)
                        CheckOverlaySubPoint(c, a, -1, ovDesiredClr[c], ovDesiredClr[a], 0f,
                            restClosedBuf, fixClosedBuf, restSkinGrid, fixSkinGrid,
                            midRiskThresh, midFixRange, midRestRange, minClr, epsClr, maxMidPush, ovExtraPush, ovExtraTouched);

                    float maxEdgeSq = Mathf.Max(abSq, Mathf.Max(bcSq, caSq));
                    if (((ovFixClr[a] + ovFixClr[b] + ovFixClr[c]) / 3f) <= maxEdgeSq * invCurvDenom + sagittaPad)
                        CheckOverlaySubPoint(a, b, c, ovDesiredClr[a], ovDesiredClr[b], ovDesiredClr[c],
                            restClosedBuf, fixClosedBuf, restSkinGrid, fixSkinGrid,
                            midRiskThresh, midFixRange, midRestRange, minClr, epsClr, maxMidPush, ovExtraPush, ovExtraTouched);
                }

                for (int i = 0; i < ovExtraTouched.Count; i++)
                {
                    int u = ovExtraTouched[i];
                    Vector3 d = ovExtraPush[u];
                    if (d.sqrMagnitude <= 0f) continue;
                    frameV[u] += d;
                    fixClosedBuf[u] += d;
                    ovTotalPush[u] += d;
                    if (!ovWasPushed[u])
                    {
                        ovWasPushed[u] = true;
                        ovPushedVerts.Add(u);
                    }
                }
            }

            // Pass C: keep UV-seam weld twins aligned so thin sheets never tear across seams.
            if (ovPushedVerts.Count > 0)
            {
                if (++ovWeldStamp == int.MaxValue) { Array.Clear(ovWeldVisited, 0, ovWeldVisited.Length); ovWeldStamp = 1; }
                int[] vToWeld = analysis.vertexToWeld;
                List<int>[] weldToVerts = analysis.weldToVertices;
                for (int i = 0; i < ovPushedVerts.Count; i++)
                {
                    int w = vToWeld[ovPushedVerts[i]];
                    if (ovWeldVisited[w] == ovWeldStamp) continue;
                    ovWeldVisited[w] = ovWeldStamp;

                    List<int> siblings = weldToVerts[w];
                    if (siblings.Count <= 1) continue;

                    int bestV = -1;
                    float bestSq = 0f;
                    for (int j = 0; j < siblings.Count; j++)
                    {
                        int sv = siblings[j];
                        if (!ovWasPushed[sv]) continue;
                        float sq = ovTotalPush[sv].sqrMagnitude;
                        if (sq > bestSq) { bestSq = sq; bestV = sv; }
                    }
                    if (bestV < 0) continue;

                    Vector3 targetPush = ovTotalPush[bestV];
                    for (int j = 0; j < siblings.Count; j++)
                    {
                        int sv = siblings[j];
                        if (sv == bestV || sceneFrozenVert[sv] || isEyeball[sv]) continue;
                        Vector3 curPush = ovWasPushed[sv] ? ovTotalPush[sv] : Vector3.zero;
                        Vector3 delta = targetPush - curPush;
                        if (delta.sqrMagnitude > 1e-14f)
                            frameV[sv] += delta;
                    }
                }
            }
        }

        static void CheckOverlaySubPoint(int i0, int i1, int i2, float clr0, float clr1, float clr2,
            Vector3[] restClosedBuf, Vector3[] fixClosedBuf, FaceSkinGrid restSkinGrid, FaceSkinGrid fixSkinGrid,
            float riskThresh, float fixRange, float restRange, float minClr, float epsClr, float maxPush,
            Vector3[] extraPush, List<int> extraTouched)
        {
            bool isTri = i2 >= 0;
            Vector3 midFix = isTri
                ? (fixClosedBuf[i0] + fixClosedBuf[i1] + fixClosedBuf[i2]) / 3f
                : 0.5f * (fixClosedBuf[i0] + fixClosedBuf[i1]);
            if (!fixSkinGrid.TryQueryClearance(midFix, fixClosedBuf, fixRange, out float fixMidClr, out Vector3 fixMidN, out _, out _))
                return;
            if (fixMidClr >= riskThresh) return;

            Vector3 midRest = isTri
                ? (restClosedBuf[i0] + restClosedBuf[i1] + restClosedBuf[i2]) / 3f
                : 0.5f * (restClosedBuf[i0] + restClosedBuf[i1]);
            if (!restSkinGrid.TryQueryClearance(midRest, restClosedBuf, restRange, out float restMidClr, out _, out _, out _))
                return;
            if (restMidClr < minClr) return;

            float avgEndDesired = isTri ? ((clr0 + clr1 + clr2) / 3f) : (0.5f * (clr0 + clr1));
            float desiredMidClr = Mathf.Min(restMidClr, avgEndDesired);
            if (fixMidClr >= desiredMidClr - epsClr) return;

            float push = Mathf.Min(desiredMidClr - fixMidClr, maxPush);
            Vector3 cand = fixMidN * push;
            AccumulateMaxPush(i0, cand, extraPush, extraTouched);
            AccumulateMaxPush(i1, cand, extraPush, extraTouched);
            if (isTri) AccumulateMaxPush(i2, cand, extraPush, extraTouched);
        }

        static void AccumulateMaxPush(int v, Vector3 cand, Vector3[] extraPush, List<int> extraTouched)
        {
            float oldSq = extraPush[v].sqrMagnitude;
            if (cand.sqrMagnitude <= oldSq) return;
            if (oldSq <= 0f) extraTouched.Add(v);
            extraPush[v] = cand;
        }

        sealed class FaceSkinGrid
        {
            readonly int[] skinTris;
            readonly bool[] skinFlip;
            readonly int triCount;
            readonly Vector3 headR, headU, headF;
            readonly float lpm;
            readonly Vector3[] smoothNormals;
            readonly bool[] vertTouched;
            readonly int[] touchedSkinVerts;
            readonly int[] triStamp;
            readonly int[] cellHead;
            readonly int[] dirtyCellStamp = new int[80 * 80];
            readonly float[] triMinR;
            readonly float[] triMaxR;
            readonly float[] triMinU;
            readonly float[] triMaxU;
            int[] triEntryTri;
            int[] triEntryNext;
            int entryCount;
            int touchedSkinCount;
            int curStamp;
            int curDirtyCellStamp;
            // Cross products are areas in mesh units: scale the limits and never use Vector3.Normalize on them
            // (it returns zero below 1e-5, i.e. for lids with ~1 mm edges and for x100-armature meshes).
            readonly float minCrossMag, minCrossSq, minNormalMag;
            float cellSize, minR, minU;
            int gridW, gridH;

            public readonly int[] UniqueSkinVerts;

            public FaceSkinGrid(int[] skinTris, bool[] skinFlip, int vertCount,
                Vector3 headR, Vector3 headU, Vector3 headF, float lpm)
            {
                this.skinTris = skinTris;
                this.skinFlip = skinFlip;
                triCount = skinTris.Length / 3;
                this.headR = headR;
                this.headU = headU;
                this.headF = headF;
                this.lpm = lpm;
                minCrossMag = 1e-7f * lpm * lpm;
                minCrossSq = 1e-16f * lpm * lpm * lpm * lpm;
                minNormalMag = 1e-6f * lpm * lpm;

                smoothNormals = new Vector3[vertCount];
                vertTouched = new bool[vertCount];
                touchedSkinVerts = new int[skinTris.Length];
                triStamp = new int[triCount];
                cellHead = new int[80 * 80];
                triMinR = new float[triCount];
                triMaxR = new float[triCount];
                triMinU = new float[triCount];
                triMaxU = new float[triCount];
                int initCap = Mathf.Max(64, triCount * 2);
                triEntryTri = new int[initCap];
                triEntryNext = new int[initCap];

                var seen = new bool[vertCount];
                var uList = new List<int>(skinTris.Length / 2);
                for (int i = 0; i < skinTris.Length; i++)
                {
                    int v = skinTris[i];
                    if (!seen[v]) { seen[v] = true; uList.Add(v); }
                }
                UniqueSkinVerts = uList.ToArray();
            }

            public void Rebuild(Vector3[] verts)
            {
                Rebuild(verts, false, 0f, 0f, 0f, 0f);
            }

            public void Rebuild(Vector3[] verts, bool useFilter, float filtMinR, float filtMaxR, float filtMinU, float filtMaxU)
            {
                for (int i = 0; i < touchedSkinCount; i++)
                {
                    int v = touchedSkinVerts[i];
                    smoothNormals[v] = Vector3.zero;
                    vertTouched[v] = false;
                }
                touchedSkinCount = 0;
                gridW = 0;
                gridH = 0;
                entryCount = 0;
                if (triCount == 0) return;

                minR = float.MaxValue;
                minU = float.MaxValue;
                float maxR = float.MinValue, maxU = float.MinValue;

                for (int t = 0; t < triCount; t++)
                {
                    int b = t * 3;
                    int i0 = skinTris[b], i1 = skinTris[b + 1], i2 = skinTris[b + 2];
                    Vector3 v0 = verts[i0], v1 = verts[i1], v2 = verts[i2];
                    float r0 = Vector3.Dot(v0, headR), r1 = Vector3.Dot(v1, headR), r2 = Vector3.Dot(v2, headR);
                    float u0 = Vector3.Dot(v0, headU), u1 = Vector3.Dot(v1, headU), u2 = Vector3.Dot(v2, headU);
                    float tMinR = Mathf.Min(r0, Mathf.Min(r1, r2));
                    float tMaxR = Mathf.Max(r0, Mathf.Max(r1, r2));
                    float tMinU = Mathf.Min(u0, Mathf.Min(u1, u2));
                    float tMaxU = Mathf.Max(u0, Mathf.Max(u1, u2));
                    if (useFilter && (tMaxR < filtMinR || tMinR > filtMaxR || tMaxU < filtMinU || tMinU > filtMaxU))
                    {
                        triMinR[t] = float.MaxValue;
                        continue;
                    }

                    Vector3 cross = Vector3.Cross(v1 - v0, v2 - v0);
                    float sq = cross.sqrMagnitude;
                    if (sq <= minCrossSq)
                    {
                        triMinR[t] = float.MaxValue;
                        continue;
                    }
                    if (skinFlip != null && t < skinFlip.Length && skinFlip[t]) cross = -cross;

                    triMinR[t] = tMinR;
                    triMaxR[t] = tMaxR;
                    triMinU[t] = tMinU;
                    triMaxU[t] = tMaxU;

                    AccumulateNormal(i0, cross, r0, u0, ref maxR, ref maxU);
                    AccumulateNormal(i1, cross, r1, u1, ref maxR, ref maxU);
                    AccumulateNormal(i2, cross, r2, u2, ref maxR, ref maxU);
                }

                if (touchedSkinCount == 0) return;
                for (int i = 0; i < touchedSkinCount; i++)
                {
                    int v = touchedSkinVerts[i];
                    float mag = smoothNormals[v].magnitude;
                    if (mag > minNormalMag) smoothNormals[v] /= mag;
                    else smoothNormals[v] = headF;
                }

                float spanR = Mathf.Max(1e-4f * lpm, maxR - minR);
                float spanU = Mathf.Max(1e-4f * lpm, maxU - minU);
                float maxSpan = Mathf.Max(spanR, spanU);
                cellSize = Mathf.Max(0.006f * lpm, maxSpan / 64f);
                gridW = Mathf.Clamp(Mathf.CeilToInt(spanR / cellSize) + 1, 1, 80);
                gridH = Mathf.Clamp(Mathf.CeilToInt(spanU / cellSize) + 1, 1, 80);
                int totalCells = gridW * gridH;
                for (int i = 0; i < totalCells; i++) cellHead[i] = -1;

                float invCell = 1f / cellSize;
                for (int t = 0; t < triCount; t++)
                {
                    float tMinR = triMinR[t];
                    if (tMinR == float.MaxValue) continue;
                    int b = t * 3;
                    Vector3 v0 = verts[skinTris[b]], v1 = verts[skinTris[b + 1]], v2 = verts[skinTris[b + 2]];
                    Vector3 cross = Vector3.Cross(v1 - v0, v2 - v0);
                    float sq = cross.sqrMagnitude;
                    if (sq <= minCrossSq) { triMinR[t] = float.MaxValue; continue; }
                    if (skinFlip != null && t < skinFlip.Length && skinFlip[t]) cross = -cross;
                    if (Vector3.Dot(cross, headF) < -0.25f * Mathf.Sqrt(sq)) { triMinR[t] = float.MaxValue; continue; }

                    int x0 = Mathf.Clamp(Mathf.FloorToInt((tMinR - minR) * invCell), 0, gridW - 1);
                    int x1 = Mathf.Clamp(Mathf.FloorToInt((triMaxR[t] - minR) * invCell), 0, gridW - 1);
                    int y0 = Mathf.Clamp(Mathf.FloorToInt((triMinU[t] - minU) * invCell), 0, gridH - 1);
                    int y1 = Mathf.Clamp(Mathf.FloorToInt((triMaxU[t] - minU) * invCell), 0, gridH - 1);

                    for (int cy = y0; cy <= y1; cy++)
                    {
                        int row = cy * gridW;
                        for (int cx = x0; cx <= x1; cx++)
                            PushTriEntry(row + cx, t);
                    }
                }
            }

            void AccumulateNormal(int v, Vector3 weightedNormal, float pr, float pu, ref float maxR, ref float maxU)
            {
                smoothNormals[v] += weightedNormal;
                if (vertTouched[v]) return;
                vertTouched[v] = true;
                touchedSkinVerts[touchedSkinCount++] = v;
                if (pr < minR) minR = pr;
                if (pr > maxR) maxR = pr;
                if (pu < minU) minU = pu;
                if (pu > maxU) maxU = pu;
            }

            void PushTriEntry(int cellIdx, int triIdx)
            {
                if (entryCount >= triEntryTri.Length)
                {
                    int newCap = triEntryTri.Length * 2;
                    Array.Resize(ref triEntryTri, newCap);
                    Array.Resize(ref triEntryNext, newCap);
                }
                int idx = entryCount++;
                triEntryTri[idx] = triIdx;
                triEntryNext[idx] = cellHead[cellIdx];
                cellHead[cellIdx] = idx;
            }

            public void MarkDirtySkinCells(bool[] skinVertDirty)
            {
                if (gridW <= 0 || gridH <= 0) return;
                if (++curDirtyCellStamp == int.MaxValue) { Array.Clear(dirtyCellStamp, 0, dirtyCellStamp.Length); curDirtyCellStamp = 1; }
                int stamp = curDirtyCellStamp;
                float invCell = 1f / cellSize;

                for (int t = 0; t < triCount; t++)
                {
                    float tMinR = triMinR[t];
                    if (tMinR == float.MaxValue) continue;
                    int b = t * 3;
                    if (!skinVertDirty[skinTris[b]] && !skinVertDirty[skinTris[b + 1]] && !skinVertDirty[skinTris[b + 2]]) continue;

                    int x0 = Mathf.Clamp(Mathf.FloorToInt((tMinR - minR) * invCell) - 1, 0, gridW - 1);
                    int x1 = Mathf.Clamp(Mathf.FloorToInt((triMaxR[t] - minR) * invCell) + 1, 0, gridW - 1);
                    int y0 = Mathf.Clamp(Mathf.FloorToInt((triMinU[t] - minU) * invCell) - 1, 0, gridH - 1);
                    int y1 = Mathf.Clamp(Mathf.FloorToInt((triMaxU[t] - minU) * invCell) + 1, 0, gridH - 1);
                    for (int cy = y0; cy <= y1; cy++)
                    {
                        int row = cy * gridW;
                        for (int cx = x0; cx <= x1; cx++) dirtyCellStamp[row + cx] = stamp;
                    }
                }
            }

            public bool IsNearDirtySkinCell(float pr, float pu)
            {
                if (gridW <= 0 || gridH <= 0 || curDirtyCellStamp == 0) return false;
                int cx = Mathf.FloorToInt((pr - minR) / cellSize);
                int cy = Mathf.FloorToInt((pu - minU) / cellSize);
                if (cx < 0 || cx >= gridW || cy < 0 || cy >= gridH) return false;
                return dirtyCellStamp[cy * gridW + cx] == curDirtyCellStamp;
            }

            public bool TryQueryClearance(Vector3 p, Vector3[] verts, float maxAbsDist,
                out float signedClr, out Vector3 outNormal, out int hitTriIdx, out Vector3 hitBary)
            {
                signedClr = 0f;
                outNormal = headF;
                hitTriIdx = -1;
                hitBary = Vector3.zero;
                if (gridW <= 0 || gridH <= 0) return false;

                if (++curStamp == int.MaxValue) { Array.Clear(triStamp, 0, triStamp.Length); curStamp = 1; }
                int stamp = curStamp;

                float pr = Vector3.Dot(p, headR);
                float pu = Vector3.Dot(p, headU);
                float maxSearch = maxAbsDist * 1.15f + 0.0005f * lpm;
                float bestSq = maxSearch * maxSearch;
                float minTangBase = 0.00045f * lpm;
                int cellRad = Mathf.Clamp(Mathf.CeilToInt(maxSearch / cellSize), 1, 2);
                int cxCenter = Mathf.Clamp(Mathf.FloorToInt((pr - minR) / cellSize), 0, gridW - 1);
                int cyCenter = Mathf.Clamp(Mathf.FloorToInt((pu - minU) / cellSize), 0, gridH - 1);
                int x0 = Mathf.Max(0, cxCenter - cellRad), x1 = Mathf.Min(gridW - 1, cxCenter + cellRad);
                int y0 = Mathf.Max(0, cyCenter - cellRad), y1 = Mathf.Min(gridH - 1, cyCenter + cellRad);

                for (int cy = y0; cy <= y1; cy++)
                {
                    int row = cy * gridW;
                    for (int cx = x0; cx <= x1; cx++)
                    {
                        for (int e = cellHead[row + cx]; e >= 0; e = triEntryNext[e])
                        {
                            int t = triEntryTri[e];
                            if (triStamp[t] == stamp) continue;
                            triStamp[t] = stamp;

                            if (pr < triMinR[t] - maxSearch || pr > triMaxR[t] + maxSearch
                                || pu < triMinU[t] - maxSearch || pu > triMaxU[t] + maxSearch) continue;

                            int b = t * 3;
                            int ia = skinTris[b], ib = skinTris[b + 1], ic = skinTris[b + 2];
                            Vector3 va = verts[ia], vb = verts[ib], vc = verts[ic];
                            Vector3 cp = ClosestPointOnTriangle(p, va, vb, vc, out Vector3 bary);
                            Vector3 diff = p - cp;
                            float d2 = diff.sqrMagnitude;
                            if (d2 >= bestSq) continue;

                            Vector3 nOut = bary.x * smoothNormals[ia] + bary.y * smoothNormals[ib] + bary.z * smoothNormals[ic];
                            if (nOut.sqrMagnitude > 1e-12f) nOut.Normalize();
                            else
                            {
                                Vector3 cross = Vector3.Cross(vb - va, vc - va);
                                if (skinFlip != null && t < skinFlip.Length && skinFlip[t]) cross = -cross;
                                float mag = cross.magnitude;
                                nOut = mag > minCrossMag ? cross / mag : headF;
                            }

                            float nDist = Vector3.Dot(diff, nOut);
                            if (Mathf.Abs(nDist) > maxAbsDist) continue;
                            float tangSq = (diff - nDist * nOut).sqrMagnitude;
                            float maxTang = Mathf.Max(minTangBase, 0.35f * Mathf.Abs(nDist));
                            if (tangSq > maxTang * maxTang) continue;

                            bestSq = d2;
                            signedClr = nDist;
                            outNormal = nOut;
                            hitTriIdx = t;
                            hitBary = bary;
                        }
                    }
                }
                return hitTriIdx >= 0;
            }

            static Vector3 ClosestPointOnTriangle(Vector3 p, Vector3 a, Vector3 b, Vector3 c, out Vector3 bary)
            {
                Vector3 ab = b - a, ac = c - a, ap = p - a;
                float d1 = Vector3.Dot(ab, ap), d2 = Vector3.Dot(ac, ap);
                if (d1 <= 0f && d2 <= 0f) { bary = new Vector3(1f, 0f, 0f); return a; }

                Vector3 bp = p - b;
                float d3 = Vector3.Dot(ab, bp), d4 = Vector3.Dot(ac, bp);
                if (d3 >= 0f && d4 <= d3) { bary = new Vector3(0f, 1f, 0f); return b; }

                float vc = d1 * d4 - d3 * d2;
                if (vc <= 0f && d1 >= 0f && d3 <= 0f)
                {
                    float v = d1 / (d1 - d3);
                    bary = new Vector3(1f - v, v, 0f);
                    return a + v * ab;
                }

                Vector3 cp = p - c;
                float d5 = Vector3.Dot(ab, cp), d6 = Vector3.Dot(ac, cp);
                if (d6 >= 0f && d5 <= d6) { bary = new Vector3(0f, 0f, 1f); return c; }

                float vb = d5 * d2 - d1 * d6;
                if (vb <= 0f && d2 >= 0f && d6 <= 0f)
                {
                    float w = d2 / (d2 - d6);
                    bary = new Vector3(1f - w, 0f, w);
                    return a + w * ac;
                }

                float va = d3 * d6 - d5 * d4;
                if (va <= 0f && (d4 - d3) >= 0f && (d5 - d6) >= 0f)
                {
                    float w = (d4 - d3) / ((d4 - d3) + (d5 - d6));
                    bary = new Vector3(0f, 1f - w, w);
                    return b + w * (c - b);
                }

                float denom = 1f / (va + vb + vc);
                float bv = vb * denom;
                float bw = vc * denom;
                bary = new Vector3(1f - bv - bw, bv, bw);
                return a + ab * bv + ac * bw;
            }
        }

        public static bool BakePermanentAsset(GameObject avatarRoot, MacaronFaceFix comp, out string assetPathOrError)
        {
            assetPathOrError = null;
            if (comp == null || comp.faceRenderer == null || comp.faceRenderer.sharedMesh == null)
            {
                assetPathOrError = FaceFixText.T("無法建立修復後網格，請檢查臉部網格與設定。");
                return false;
            }

            // Without the original there is nothing to bake from: the baked mesh already holds the repair.
            if (OriginalIsLost(comp))
            {
                assetPathOrError = FaceFixText.T(OriginalLostText);
                return false;
            }

            var smr = comp.faceRenderer;
            bool wasBakedActive = comp.IsPermanentBakeActive;
            Mesh sourceMesh = wasBakedActive && comp.originalMeshBackup != null
                ? comp.originalMeshBackup
                : smr.sharedMesh;

            if (!EditorUtility.IsPersistent(sourceMesh))
            {
                assetPathOrError = FaceFixText.T("目前臉部套用的是暫時預覽網格，請先關閉其他工具預覽後再執行永久燒入。");
                return false;
            }

            // Compute effective source weights without mutating smr before Undo.RecordObject.
            int sc = sourceMesh.blendShapeCount;
            var effectiveWeights = new float[sc];
            Mesh currentMesh = smr.sharedMesh;
            if (currentMesh == sourceMesh)
            {
                int limit = Mathf.Min(sc, currentMesh.blendShapeCount);
                for (int i = 0; i < limit; i++) effectiveWeights[i] = smr.GetBlendShapeWeight(i);
            }
            else if (currentMesh != null)
            {
                int curCount = currentMesh.blendShapeCount;
                var curMap = new Dictionary<string, int>(curCount, StringComparer.Ordinal);
                for (int i = 0; i < curCount; i++)
                {
                    string n = currentMesh.GetBlendShapeName(i);
                    if (!curMap.ContainsKey(n)) curMap[n] = i;
                }
                for (int i = 0; i < sc; i++)
                {
                    if (curMap.TryGetValue(sourceMesh.GetBlendShapeName(i), out int curIdx))
                        effectiveWeights[i] = smr.GetBlendShapeWeight(curIdx);
                }
            }

            bool restorePrevWeights = wasBakedActive && comp.originalMeshBackup != null
                && comp.originalBakedWeights != null && comp.originalBakedWeights.Count > 0;
            if (restorePrevWeights)
            {
                for (int i = 0; i < comp.originalBakedWeights.Count; i++)
                {
                    int idx = sourceMesh.GetBlendShapeIndex(comp.originalBakedWeights[i].name);
                    if (idx >= 0 && idx < sc) effectiveWeights[idx] = comp.originalBakedWeights[i].weight;
                }
            }

            FaceFixAnalysis analysis = FaceFixAnalyzer.Analyze(avatarRoot, comp, smr, sourceMesh, bypassCache: true, weightOverrides: effectiveWeights);
            FaceFixBuildResult built = Build(smr, comp, analysis, sourceMesh, weightOverrides: effectiveWeights);
            if (built == null || built.mesh == null || built.appliedModifierCount == 0)
            {
                bool noModifiers = built != null && built.appliedModifierCount == 0;
                built?.Destroy();
                assetPathOrError = FaceFixText.T(noModifiers
                    ? "沒有已啟用的改編鍵，無需建立永久燒入網格。"
                    : "無法建立修復後網格，請檢查臉部網格與設定。");
                return false;
            }

            MacaronCore.EnsureFolder(PermanentBakeFolder);
            string avName = MacaronCore.SafeFileName(avatarRoot != null ? avatarRoot.name : "Avatar");
            string mName = MacaronCore.SafeFileName(sourceMesh.name);
            string path = AssetDatabase.GenerateUniqueAssetPath($"{PermanentBakeFolder}/{avName}_{mName}_FaceFix.asset");

            AssetDatabase.CreateAsset(built.mesh, path);
            AssetDatabase.SaveAssets();
            Mesh persistedMesh = AssetDatabase.LoadAssetAtPath<Mesh>(path) ?? built.mesh;

            List<MacaronFaceFix.SavedWeight> prevSavedWeights = restorePrevWeights
                ? new List<MacaronFaceFix.SavedWeight>(comp.originalBakedWeights)
                : null;

            Undo.IncrementCurrentGroup();
            int undoGroup = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("lilMCR Face Fix Permanent Bake");
            FaceFixMeshAssetJanitor.Register(path, undoGroup);
            Undo.RecordObject(comp, "lilMCR Face Fix Permanent Bake");
            Undo.RecordObject(smr, "lilMCR Face Fix Permanent Bake");

            if (!wasBakedActive) comp.originalMeshBackup = sourceMesh;
            comp.permanentBakedMesh = persistedMesh;
            if (comp.originalBakedWeights == null) comp.originalBakedWeights = new List<MacaronFaceFix.SavedWeight>();
            else comp.originalBakedWeights.Clear();

            smr.sharedMesh = persistedMesh;
            // Restore previously baked-out weights so modifiers no longer baked in BakeBase (or when switching to NonDestructive) keep their original values.
            if (prevSavedWeights != null)
            {
                for (int i = 0; i < prevSavedWeights.Count; i++)
                {
                    int idx = persistedMesh.GetBlendShapeIndex(prevSavedWeights[i].name);
                    if (idx >= 0) smr.SetBlendShapeWeight(idx, prevSavedWeights[i].weight);
                }
            }
            if (comp.applyMode == MacaronFaceFix.ApplyMode.BakeBase)
            {
                for (int i = 0; i < built.weightsToZero.Count; i++)
                {
                    int srcIdx = built.weightsToZero[i];
                    string sName = sourceMesh.GetBlendShapeName(srcIdx);
                    comp.originalBakedWeights.Add(new MacaronFaceFix.SavedWeight
                    {
                        name = sName,
                        weight = effectiveWeights[srcIdx]
                    });
                    int dstIdx = persistedMesh.GetBlendShapeIndex(sName);
                    if (dstIdx >= 0) smr.SetBlendShapeWeight(dstIdx, 0f);
                }
            }

            if (PrefabUtility.IsPartOfPrefabInstance(comp))
                PrefabUtility.RecordPrefabInstancePropertyModifications(comp);
            if (PrefabUtility.IsPartOfPrefabInstance(smr))
                PrefabUtility.RecordPrefabInstancePropertyModifications(smr);
            EditorUtility.SetDirty(comp);
            EditorUtility.SetDirty(smr);
            Undo.CollapseUndoOperations(undoGroup);

            FaceFixMeshAssetJanitor.AfterOperation();
            assetPathOrError = path;
            return true;
        }

        internal const string OriginalLostText = "找不到原始 Mesh（檔案已刪除或改名），無法還原或重新燒入。請先在臉部 Renderer 指定原始 Mesh。";

        static bool OriginalIsLost(MacaronFaceFix comp) => comp.IsPermanentBakeActive && comp.originalMeshBackup == null;

        /// <summary>False when nothing was restored because the original mesh does not exist any more.</summary>
        public static bool RestorePermanentAsset(MacaronFaceFix comp)
        {
            if (comp == null || comp.faceRenderer == null || OriginalIsLost(comp)) return false;
            var smr = comp.faceRenderer;

            Undo.IncrementCurrentGroup();
            int undoGroup = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("lilMCR Face Fix Restore Mesh");
            Undo.RecordObject(comp, "lilMCR Face Fix Restore Mesh");
            Undo.RecordObject(smr, "lilMCR Face Fix Restore Mesh");

            if (comp.originalMeshBackup != null)
            {
                smr.sharedMesh = comp.originalMeshBackup;
                if (comp.originalBakedWeights != null)
                {
                    for (int i = 0; i < comp.originalBakedWeights.Count; i++)
                    {
                        int idx = comp.originalMeshBackup.GetBlendShapeIndex(comp.originalBakedWeights[i].name);
                        if (idx >= 0) smr.SetBlendShapeWeight(idx, comp.originalBakedWeights[i].weight);
                    }
                }
            }
            comp.permanentBakedMesh = null;
            if (comp.originalBakedWeights != null) comp.originalBakedWeights.Clear();
            if (PrefabUtility.IsPartOfPrefabInstance(comp))
                PrefabUtility.RecordPrefabInstancePropertyModifications(comp);
            if (PrefabUtility.IsPartOfPrefabInstance(smr))
                PrefabUtility.RecordPrefabInstancePropertyModifications(smr);
            EditorUtility.SetDirty(comp);
            EditorUtility.SetDirty(smr);
            Undo.CollapseUndoOperations(undoGroup);

            FaceFixMeshAssetJanitor.AfterOperation();
            return true;
        }
    }

    /// <summary>
    /// Moves permanent Face Fix mesh assets to the OS trash once Ctrl+Z has undone the bake that created them and they
    /// can no longer be redone. Only an undo of that bake marks an asset, and only if it leaves every loaded renderer
    /// and MacaronFaceFix component without it; the next permanent bake or restore operation (which clears Unity's redo
    /// stack) removes it, unless a Prefab or an unloaded scene still references it. A mesh that is merely out of use
    /// (its scene was closed, its object deleted, a later bake replaced it) is never marked.
    /// </summary>
    [InitializeOnLoad]
    internal static class FaceFixMeshAssetJanitor
    {
        private const string StateKey = "lilMCR.FaceFix.CreatedMeshAssets";

        [Serializable]
        private sealed class Entry
        {
            public string path;
            public string guid;
            public int undoGroup;   // undo group of the bake that created the asset
            public bool inUse;
            public bool undone;
        }

        [Serializable]
        private sealed class State
        {
            public List<Entry> entries = new List<Entry>();
        }

        static FaceFixMeshAssetJanitor()
        {
#if UNITY_2022_2_OR_NEWER
            Undo.undoRedoEvent -= OnUndoRedo;
            Undo.undoRedoEvent += OnUndoRedo;
            EditorSceneManager.sceneClosed -= OnSceneClosed;
            EditorSceneManager.sceneClosed += OnSceneClosed;
            EditorSceneManager.sceneOpened -= OnSceneOpened;
            EditorSceneManager.sceneOpened += OnSceneOpened;
            EditorSceneManager.newSceneCreated -= OnNewSceneCreated;
            EditorSceneManager.newSceneCreated += OnNewSceneCreated;
            AssemblyReloadEvents.beforeAssemblyReload -= Unsubscribe;
            AssemblyReloadEvents.beforeAssemblyReload += Unsubscribe;
#endif
        }

#if UNITY_2022_2_OR_NEWER
        private static void Unsubscribe()
        {
            Undo.undoRedoEvent -= OnUndoRedo;
            EditorSceneManager.sceneClosed -= OnSceneClosed;
            EditorSceneManager.sceneOpened -= OnSceneOpened;
            EditorSceneManager.newSceneCreated -= OnNewSceneCreated;
        }

        private static void OnSceneClosed(Scene scene) { RefreshUsage(); }
        private static void OnSceneOpened(Scene scene, OpenSceneMode mode) { RefreshUsage(); }
        private static void OnNewSceneCreated(Scene scene, NewSceneSetup setup, NewSceneMode mode) { RefreshUsage(); }
#endif

        // SessionState survives script reloads, matching the Unity Undo history it tracks.
        private static State Load()
        {
            string json = SessionState.GetString(StateKey, string.Empty);
            State s = string.IsNullOrEmpty(json) ? null : JsonUtility.FromJson<State>(json);
            if (s == null) s = new State();
            if (s.entries == null) s.entries = new List<Entry>();
            return s;
        }

        private static void Save(State s)
        {
            SessionState.SetString(StateKey, JsonUtility.ToJson(s));
        }

        private static bool IsOwnedPath(string path)
        {
            return !string.IsNullOrEmpty(path)
                && path.StartsWith(FaceFixBuilder.PermanentBakeFolder + "/", StringComparison.Ordinal)
                && path.EndsWith(".asset", StringComparison.OrdinalIgnoreCase);
        }

        internal static void Register(string path, int undoGroup)
        {
            if (!IsOwnedPath(path)) return;
            string guid = AssetDatabase.AssetPathToGUID(path);
            if (string.IsNullOrEmpty(guid)) return;
            State s = Load();
            for (int i = 0; i < s.entries.Count; i++)
            {
                if (string.Equals(s.entries[i].path, path, StringComparison.Ordinal))
                {
                    if (!string.Equals(s.entries[i].guid, guid, StringComparison.OrdinalIgnoreCase))
                    {
                        s.entries[i].guid = guid;
                        s.entries[i].undoGroup = undoGroup;
                        s.entries[i].inUse = false;
                        s.entries[i].undone = false;
                        Save(s);
                    }
                    return;
                }
            }
            s.entries.Add(new Entry { path = path, guid = guid, undoGroup = undoGroup });
            Save(s);
        }

        private static bool MatchesTrackedGuid(Entry e)
        {
            if (e == null || string.IsNullOrEmpty(e.path) || string.IsNullOrEmpty(e.guid)) return false;
            string currentGuid = AssetDatabase.AssetPathToGUID(e.path);
            return !string.IsNullOrEmpty(currentGuid)
                && string.Equals(currentGuid, e.guid, StringComparison.OrdinalIgnoreCase);
        }

        internal static void AfterOperation()
        {
            State s = Load();
            if (s.entries.Count == 0) return;
            HashSet<string> used = CollectUsedMeshPaths();
            var deletable = new List<string>();
            for (int i = s.entries.Count - 1; i >= 0; i--)
            {
                Entry e = s.entries[i];
                if (e == null || !IsOwnedPath(e.path) || !MatchesTrackedGuid(e) || AssetDatabase.LoadAssetAtPath<Mesh>(e.path) == null)
                {
                    s.entries.RemoveAt(i);
                    continue;
                }
                bool inUse = used.Contains(e.path);
                if (e.undone && !inUse)
                {
                    // Still tracked: it goes once the scene has been saved without it.
                    if (MacaronCore.IsReferencedBySavedOpenScene(e.path)) continue;
                    deletable.Add(e.path);
                    s.entries.RemoveAt(i);
                    continue;
                }
                e.inUse = inUse;
                e.undone = false;
            }
            if (deletable.Count > 0)
            {
                // Only loaded objects were checked above. A Prefab or an unloaded scene may still reference the mesh:
                // any externally referenced asset is kept and no longer tracked.
                HashSet<string> external = MacaronCore.FindExternallyReferencedAssets(null, deletable);
                for (int i = 0; i < deletable.Count; i++)
                {
                    string path = deletable[i];
                    if (external.Contains(path)) continue;
                    AssetDatabase.MoveAssetToTrash(path);
                }
            }
            Save(s);
        }

#if UNITY_2022_2_OR_NEWER
        private static void OnUndoRedo(in UndoRedoInfo info)
        {
            State s = Load();
            if (s.entries.Count == 0) return;
            HashSet<string> used = CollectUsedMeshPaths();
            for (int i = s.entries.Count - 1; i >= 0; i--)
            {
                Entry e = s.entries[i];
                if (e == null || !MatchesTrackedGuid(e))
                {
                    s.entries.RemoveAt(i);
                    continue;
                }
                bool inUse = used.Contains(e.path);
                if (inUse || (info.isRedo && info.undoGroup == e.undoGroup)) e.undone = false;
                else if (!info.isRedo && e.inUse && info.undoGroup == e.undoGroup) e.undone = true;
                e.inUse = inUse;
            }
            Save(s);
        }

        // Meshes leave and enter use with their scene. The next undo must not take that change for its own.
        private static void RefreshUsage()
        {
            State s = Load();
            if (s.entries.Count == 0) return;
            HashSet<string> used = CollectUsedMeshPaths();
            foreach (Entry e in s.entries)
            {
                if (e == null) continue;
                e.inUse = used.Contains(e.path);
                if (e.inUse) e.undone = false;
            }
            Save(s);
        }
#endif

        // Preview copies (NDMF, Edge Fade) still hold the old mesh while the undo event is raised.
        private static bool IsPreviewCopy(Component c)
        {
            return (c.gameObject.hideFlags & HideFlags.DontSaveInEditor) != 0;
        }

        private static HashSet<string> CollectUsedMeshPaths()
        {
            var used = new HashSet<string>(StringComparer.Ordinal);
            foreach (SkinnedMeshRenderer r in Resources.FindObjectsOfTypeAll<SkinnedMeshRenderer>())
                AddPath(used, r != null && !IsPreviewCopy(r) ? r.sharedMesh : null);
            foreach (MeshFilter f in Resources.FindObjectsOfTypeAll<MeshFilter>())
                AddPath(used, f != null && !IsPreviewCopy(f) ? f.sharedMesh : null);
            foreach (MacaronFaceFix ff in Resources.FindObjectsOfTypeAll<MacaronFaceFix>())
            {
                if (ff == null) continue;
                AddPath(used, ff.permanentBakedMesh);
                AddPath(used, ff.originalMeshBackup);
            }
            return used;
        }

        private static void AddPath(HashSet<string> used, Mesh mesh)
        {
            if (mesh == null) return;
            string p = AssetDatabase.GetAssetPath(mesh);
            if (!string.IsNullOrEmpty(p)) used.Add(p);
        }
    }
}
